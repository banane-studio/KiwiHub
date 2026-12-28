using System.IO.Compression;
using System.Text.Json;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// Modpacks CurseForge (.zip) : manifest.json + overrides + fichiers via l'API
// ---------------------------------------------------------------------------

public sealed partial class AppBridge
{
    private static string JsonIdOf(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return "";
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetInt64(out var n) ? n.ToString() : v.GetRawText();
        if (v.ValueKind == JsonValueKind.String) return (v.GetString() ?? "").Trim();
        return "";
    }

    private async Task<PackImportResultDto> ImportCurseForgeZipAsync(string zipPath)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("Les modpacks CurseForge (.zip) sont réservés à Minecraft : sélectionne ton jeu Minecraft puis réessaie.");
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) throw new InvalidOperationException("Fichier introuvable : " + zipPath);
        if (Interlocked.CompareExchange(ref _packBusy, 1, 0) != 0) throw new InvalidOperationException("Un import est déjà en cours.");
        _packCts = new CancellationTokenSource();
        var ct = _packCts.Token;
        var errors = new List<string>();
        try
        {
            ZipArchive zip;
            try { zip = ZipFile.OpenRead(zipPath); } catch { throw new InvalidOperationException("Archive .zip illisible."); }
            using (zip)
            {
                var manEntry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Ce fichier n'est pas un modpack CurseForge : manifest.json introuvable.");
                var doc = await ReadPackJsonLimitedAsync(manEntry, MaxPackJsonBytes, "manifest.json", ct);
                using (doc)
                {
                    var root = doc.RootElement;
                    var mtype = JStr(root, "manifestType");
                    if (mtype.Length > 0 && !mtype.Equals("minecraftModpack", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Ce fichier n'est pas un modpack CurseForge (manifestType = " + mtype + ").");
                    var packName = JStr(root, "name"); if (packName.Length == 0) packName = Path.GetFileNameWithoutExtension(zipPath);
                    var packVersion = JStr(root, "version");
                    var mcVersion = "";
                    var loader = "Vanilla";
                    if (root.TryGetProperty("minecraft", out var mcEl) && mcEl.ValueKind == JsonValueKind.Object)
                    {
                        mcVersion = JStr(mcEl, "version");
                        string? bestId = null;
                        if (mcEl.TryGetProperty("modLoaders", out var mls) && mls.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var ml in mls.EnumerateArray())
                            {
                                var id = JStr(ml, "id");
                                if (id.Length == 0) continue;
                                bool primary = ml.TryGetProperty("primary", out var pr) && pr.ValueKind == JsonValueKind.True;
                                if (bestId == null || primary) bestId = id;
                                if (primary) break;
                            }
                        }
                        if (!string.IsNullOrWhiteSpace(bestId))
                        {
                            var lid = bestId!.Trim();
                            var dash = lid.IndexOf('-');
                            var prefix = (dash > 0 ? lid[..dash] : lid).ToLowerInvariant();
                            loader = prefix switch
                            {
                                "forge" => "Forge",
                                "neoforge" => "NeoForge",
                                "fabric" => "Fabric",
                                "quilt" => "Quilt",
                                _ => "Vanilla"
                            };
                        }
                    }
                    var overridesName = JStr(root, "overrides"); if (overridesName.Length == 0) overridesName = "overrides";
                    var overridesPrefix = overridesName.Replace('\\', '/').Trim('/') + "/";
                    var fileList = new List<(string ProjectId, string FileId)>();
                    if (root.TryGetProperty("files", out var flEl) && flEl.ValueKind == JsonValueKind.Array)
                    {
                        int manifestFileEntries = 0;
                        foreach (var fe in flEl.EnumerateArray())
                        {
                            manifestFileEntries++;
                            if (manifestFileEntries > MaxCurseForgeManifestFiles)
                            {
                                var limitMsg = $"Le manifeste CurseForge contient trop de fichiers (plus de {MaxCurseForgeManifestFiles}).";
                                AppPaths.Log("Import curseforge refuse : " + limitMsg);
                                throw new InvalidOperationException(limitMsg);
                            }
                            var pid = JsonIdOf(fe, "projectID"); if (pid.Length == 0) pid = JsonIdOf(fe, "projectId");
                            var fid = JsonIdOf(fe, "fileID"); if (fid.Length == 0) fid = JsonIdOf(fe, "fileId");
                            if (pid.Length == 0 || fid.Length == 0) continue;
                            fileList.Add((pid, fid));
                        }
                    }

                    var versions = MinecraftLauncher.GetVersions();
                    var match = versions.FirstOrDefault(v => v.McVersion.Equals(mcVersion, StringComparison.OrdinalIgnoreCase) && LoaderMatchesPack(v.Loader, loader) && (loader != "Vanilla" || v.Loader == "Vanilla"));
                    var baseName = SanitizeProfileName(packName + (packVersion.Length > 0 && !packName.Contains(packVersion, StringComparison.OrdinalIgnoreCase) ? " " + packVersion : ""));
                    var name = AllocProfileName(g, baseName);
                    var dir = ProfileManager.Dir(g, name);
                    Directory.CreateDirectory(dir);
                    Directory.CreateDirectory(Path.Combine(dir, "mods"));
                    Directory.CreateDirectory(Path.Combine(dir, "config"));

                    var cf = ModSources.Get("curseforge") as CurseForgeSource;
                    int total = fileList.Count, done = 0, okCount = 0;
                    long importedBytes = 0;
                    foreach (var (projectId, fileId) in fileList)
                    {
                        ct.ThrowIfCancellationRequested();
                        done++;
                        try
                        {
                            if (cf == null) throw new InvalidOperationException("source CurseForge indisponible");
                            var ver = await cf.GetFileAsync(g, projectId, fileId, ct) ?? throw new InvalidOperationException("fichier introuvable sur CurseForge");
                            var fileName = HttpDownloader.SafeFileName(ver.FileName);
                            var rel = Path.Combine("mods", fileName);
                            var target = JavaRuntimes.SafeTarget(dir, rel) ?? throw new InvalidOperationException("nom de fichier refusé");
                            if (ver.FileSize > MaxPackFileBytes) throw new InvalidOperationException($"fichier trop volumineux ({ver.FileSize} octets, limite {MaxPackFileBytes})");
                            if (!HashVerifier.HasVerifiableHash(ver.Hashes)) throw new InvalidOperationException("aucune empreinte SHA1/SHA512 vérifiable fournie");
                            var remaining = MaxPackImportTotalBytes - importedBytes;
                            if (remaining <= 0) throw new InvalidOperationException("limite totale de l'import atteinte");
                            if (ver.FileSize > remaining) throw new InvalidOperationException($"fichier trop volumineux pour le budget restant ({ver.FileSize} > {remaining} octets)");
                            Event("installProgress", new InstallProgressDto { Active = true, Title = "Import du modpack", Mod = packName, Step = $"Téléchargement {done}/{total} : {fileName}", Percent = total > 0 ? (done - 1) * 100.0 / total : 0 });
                            if (File.Exists(target))
                            {
                                var cachedLen = new FileInfo(target).Length;
                                if (cachedLen > 0 && cachedLen <= MaxPackFileBytes && cachedLen <= remaining
                                    && (ver.FileSize <= 0 || cachedLen == ver.FileSize)
                                    && HashesMatchFile(target, ver.Hashes, "import curseforge " + fileName))
                                {
                                    importedBytes += cachedLen;
                                    okCount++;
                                    continue;
                                }
                            }
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            var cached = await cf.DownloadLimitedAsync(ver, fileName, ver.FileSize, Math.Min(MaxPackFileBytes, remaining), null, ct);
                            var got = new FileInfo(cached).Length;
                            if (ver.FileSize > 0 && got != ver.FileSize) throw new InvalidOperationException($"taille inattendue ({got} au lieu de {ver.FileSize})");
                            if (got > MaxPackFileBytes || got > remaining) throw new InvalidOperationException("fichier trop volumineux pour l'import");
                            if (!HashesMatchFile(cached, ver.Hashes, "import curseforge " + fileName)) throw new InvalidOperationException("empreinte SHA-1/SHA-512 invalide ou absente");
                            File.Copy(cached, target, true);
                            importedBytes += got;
                            okCount++;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            errors.Add($"projet {projectId} / fichier {fileId} : {ex.Message}");
                            AppPaths.Log($"curseforge zip {projectId}/{fileId} : {ex.Message}");
                        }
                    }
                    if (total > 0 && okCount == 0)
                    {
                        try { Directory.Delete(dir, true); } catch { }
                        throw new InvalidOperationException("Aucun fichier du modpack n'a pu être téléchargé : " + string.Join(" | ", errors.Take(3)));
                    }

                    int ovCount = ExtractPackOverrides(zip, dir, new[] { overridesPrefix }, ref importedBytes, errors, ct, "curseforge zip");

                    var modsCount = await RegisterPackModsAsync(dir, ct);
                    var meta = new ProfileMeta { LaunchVersion = match?.Id ?? "", McVersion = mcVersion, Loader = loader, PackName = packName, PackVersion = packVersion, Source = "curseforgezip", ImportedAtUtc = DateTime.UtcNow };
                    ProfileMeta.Save(dir, meta);
                    g.LastProfile = name;
                    SyncGameFromProfileMeta(g, dir);
                    Save();
                    var msg = $"Modpack CurseForge « {packName} » importé dans le profil « {name} » : {okCount}/{total} fichier(s), {modsCount} mod(s), {ovCount} override(s).";
                    if (match == null && mcVersion.Length > 0)
                        msg += $" Version introuvable pour Minecraft {mcVersion} ({loader}) : installe cette version (ou un loader équivalent), puis choisis-la dans Réglages → Minecraft.";
                    AppPaths.Log("curseforge zip importe : " + msg);
                    return new PackImportResultDto { Ok = errors.Count == 0, Message = msg, Profile = name, PackName = packName, PackVersion = packVersion, McVersion = mcVersion, Loader = loader, LaunchVersion = match?.Id ?? "", LaunchVersionFound = match != null, Mods = modsCount, Errors = errors, State = BuildState(), Installed = BuildInstalled() };
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _packBusy, 0);
            try { _packCts?.Dispose(); } catch { }
            _packCts = null;
            Event("installProgress", new InstallProgressDto { Active = false });
        }
    }
}
