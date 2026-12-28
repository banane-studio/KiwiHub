using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// DTOs : modpacks (.mrpack, instances), assistant de crash, console de jeu
// ---------------------------------------------------------------------------

public sealed class PackImportResultDto
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public string Profile { get; set; } = "";
    public string PackName { get; set; } = "";
    public string PackVersion { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string LaunchVersion { get; set; } = "";
    public bool LaunchVersionFound { get; set; }
    public int Mods { get; set; }
    public List<string> Errors { get; set; } = new();
    public AppStateDto State { get; set; } = new();
    public InstalledPayloadDto Installed { get; set; } = new();
}

public sealed class CrashLogDto
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public long Size { get; set; }
}

public sealed class CrashSuspectDto
{
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Version { get; set; } = "";
    public int Hits { get; set; }
    public bool InError { get; set; }
    public List<string> Files { get; set; } = new();
}

public sealed class CrashReportDto
{
    public bool Found { get; set; }
    public string Summary { get; set; } = "";
    public string Message { get; set; } = "";
    public List<CrashLogDto> Logs { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<CrashSuspectDto> Suspects { get; set; } = new();
    public List<string> Notes { get; set; } = new();
}

public sealed class GameLogLineDto
{
    public long N { get; set; }
    public string Text { get; set; } = "";
    public string Level { get; set; } = "info";
}

public sealed class GameStatusDto
{
    public bool Running { get; set; }
    public string? Game { get; set; }
    public string? Profile { get; set; }
    public bool HasConsole { get; set; }
    public int? ExitCode { get; set; }
    public string? LogFile { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public List<GameLogLineDto> Tail { get; set; } = new();
}

// ---------------------------------------------------------------------------

public sealed partial class AppBridge
{
    private int _packBusy;
    private CancellationTokenSource? _packCts;

    private Process? _gameProcess;
    private CancellationTokenSource? _gameWatchCts;
    private readonly object _gameLogLock = new();
    private readonly List<GameLogLineDto> _gameLog = new();
    private long _gameLogSeq;
    private GameStatusDto _gameStatus = new();

    private static string JStr(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string HashOf(string path, string algo)
    {
        using var fs = File.OpenRead(path);
        return algo switch
        {
            "sha1" => Convert.ToHexString(SHA1.HashData(fs)).ToLowerInvariant(),
            "sha512" => Convert.ToHexString(SHA512.HashData(fs)).ToLowerInvariant(),
            _ => Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant()
        };
    }

    internal const int MaxPackJsonBytes = 4 * 1024 * 1024;
    internal const int MaxMrpackManifestFiles = 1000;
    internal const int MaxCurseForgeManifestFiles = 500;
    internal const long MaxPackFileBytes = ModManager.MaxZipEntryBytes;
    internal const long MaxPackImportTotalBytes = ModManager.MaxZipTotalBytes;

    internal static bool HashesMatchFile(string path, IReadOnlyDictionary<string, string>? hashes, string context = "import")
        => HashVerifier.HashesMatch(path, hashes, context);

    internal static async Task<JsonDocument> ReadPackJsonLimitedAsync(ZipArchiveEntry entry, int maxBytes, string label, CancellationToken ct)
    {
        if (entry.Length > maxBytes)
        {
            var msg = $"{label} trop volumineux ({entry.Length} octets, limite {maxBytes}).";
            AppPaths.Log("Import refuse : " + msg);
            throw new InvalidOperationException(msg);
        }
        using var ms = new MemoryStream();
        using (var s = entry.Open())
        {
            var buffer = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(buffer, ct)) > 0)
            {
                if (ms.Length + n > maxBytes)
                {
                    var msg = $"{label} trop volumineux (limite {maxBytes} octets).";
                    AppPaths.Log("Import refuse : " + msg);
                    throw new InvalidOperationException(msg);
                }
                await ms.WriteAsync(buffer.AsMemory(0, n), ct);
            }
        }
        ms.Position = 0;
        try { return await JsonDocument.ParseAsync(ms, cancellationToken: ct); }
        catch (JsonException ex)
        {
            var msg = $"{label} illisible : {ex.Message}";
            AppPaths.Log("Import refuse : " + msg);
            throw new InvalidOperationException(msg);
        }
    }

    internal static int ExtractPackOverrides(ZipArchive zip, string dir, IReadOnlyList<string> prefixes,
        ref long usedBytes, List<string> errors, CancellationToken ct, string logPrefix)
    {
        try { ModManager.CheckArchiveLimits(zip, usedBytes); }
        catch (Exception ex)
        {
            errors.Add("overrides ignorés : " + ex.Message);
            AppPaths.Log(logPrefix + " overrides ignores : " + ex.Message);
            return 0;
        }
        int ovCount = 0;
        foreach (var prefix in prefixes)
        {
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var fn = e.FullName.Replace('\\', '/');
                if (!fn.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || fn.EndsWith("/") || fn.EndsWith("\\")) continue;
                var rel = fn[prefix.Length..];
                if (rel.Length == 0) continue;
                var target = JavaRuntimes.SafeTarget(dir, rel);
                if (target == null || IsReservedProfileRel(rel))
                {
                    errors.Add("override ignoré (chemin refusé) : " + rel);
                    AppPaths.Log(logPrefix + " override ignore (chemin refuse) : " + rel);
                    continue;
                }
                try
                {
                    var remaining = MaxPackImportTotalBytes - usedBytes;
                    if (remaining <= 0) throw new InvalidOperationException($"limite totale de {MaxPackImportTotalBytes} octets atteinte");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var tmp = target + ".part";
                    try
                    {
                        long written = ModManager.CopyEntryLimited(e, tmp, remaining);
                        File.Move(tmp, target, true);
                        usedBytes += written;
                        ovCount++;
                    }
                    finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(rel) + " : " + ex.Message);
                    AppPaths.Log(logPrefix + " override ignore " + Path.GetFileName(rel) + " : " + ex.Message);
                }
            }
        }
        return ovCount;
    }

    private static string SanitizeProfileName(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0) return "";
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { ':', '/', '\\', '*', '?', '"', '<', '>', '|' }).ToHashSet();
        var sb = new StringBuilder();
        foreach (var c in s) sb.Append(invalid.Contains(c) ? ' ' : c);
        s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.');
        if (s.Length > 56) s = s[..56].Trim();
        if (s == "." || s == ".." || ProfileManager.ValidateName(s) != null) s = Regex.Replace(s, @"[^A-Za-z0-9 _\-()]", "").Trim();
        if (s.Length == 0 || ProfileManager.ValidateName(s) != null) s = "Modpack";
        return s;
    }

    private static string AllocProfileName(GameConfig g, string baseName)
    {
        var name = baseName;
        int i = 2;
        while (ProfileManager.List(g).Contains(name, StringComparer.OrdinalIgnoreCase) || Directory.Exists(ProfileManager.Dir(g, name)))
        {
            name = baseName + " (" + i + ")";
            if (ProfileManager.ValidateName(name) != null) name = "Modpack (" + i + ")";
            i++;
        }
        return name;
    }

    private static bool IsReservedProfileRel(string rel)
    {
        var r = rel.Replace('\\', '/').TrimStart('/').ToLowerInvariant();
        if (r == "installed.json" || r == "kiwihub-profile.json" || r == "mods.yml") return true;
        foreach (var p in new[] { "natives/", "logs/", "crash-reports/", ".disabled/", ".fabric/", "screenshots/" })
            if (r.StartsWith(p, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool LoaderMatchesPack(string versionLoader, string packLoader)
    {
        if (packLoader.Equals("Forge", StringComparison.OrdinalIgnoreCase)) return versionLoader is "Forge" or "Forge (legacy)";
        return versionLoader.Equals(packLoader, StringComparison.OrdinalIgnoreCase);
    }

    private static string LoaderVersionOf(McVersionInfo ver)
    {
        try
        {
            var jsonPath = Path.Combine(MinecraftLauncher.MinecraftDir(), "versions", ver.Id, ver.Id + ".json");
            if (!File.Exists(jsonPath)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;
            var found = "";
            var prev = "";
            void Check(string s)
            {
                if ((prev == "--fml.forgeVersion" || prev == "--fml.neoForgeVersion") && found.Length == 0) found = s;
                prev = s;
            }
            void Scan(JsonElement args)
            {
                if (args.ValueKind != JsonValueKind.Array) return;
                foreach (var e in args.EnumerateArray())
                {
                    if (e.ValueKind == JsonValueKind.String) Check(e.GetString() ?? "");
                    else if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("values", out var vals))
                    {
                        if (vals.ValueKind == JsonValueKind.String) Check(vals.GetString() ?? "");
                        else if (vals.ValueKind == JsonValueKind.Array) foreach (var v in vals.EnumerateArray()) if (v.ValueKind == JsonValueKind.String) Check(v.GetString() ?? "");
                    }
                }
            }
            if (root.TryGetProperty("arguments", out var args0) && args0.ValueKind == JsonValueKind.Object && args0.TryGetProperty("game", out var ga)) Scan(ga);
            if (found.Length == 0 && root.TryGetProperty("minecraftArguments", out var ma) && ma.ValueKind == JsonValueKind.String)
            {
                var m = Regex.Match(ma.GetString() ?? "", @"--fml\.(?:forge|neoForge)Version\s+(\S+)");
                if (m.Success) found = m.Groups[1].Value;
            }
            if (found.Length > 0) return found;
            var lm = Regex.Match(ver.Id, @"(?:fabric|quilt)-loader-([0-9][^-]+)-", RegexOptions.IgnoreCase);
            if (lm.Success) return lm.Groups[1].Value;
            if (root.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array)
            {
                foreach (var l in libs.EnumerateArray())
                {
                    var name = l.ValueKind == JsonValueKind.Object && l.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                    if (name.StartsWith("net.minecraftforge:forge:", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = name.Split(':');
                        if (parts.Length >= 3)
                        {
                            var rest = parts[2];
                            var mc = ver.McVersion;
                            if (mc.Length > 0 && rest.StartsWith(mc + "-", StringComparison.OrdinalIgnoreCase)) rest = rest[(mc.Length + 1)..];
                            if (mc.Length > 0 && rest.EndsWith("-" + mc, StringComparison.OrdinalIgnoreCase)) rest = rest[..^(mc.Length + 1)];
                            return rest;
                        }
                    }
                    if (name.StartsWith("net.neoforged:neoforge:", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = name.Split(':');
                        if (parts.Length >= 3) return parts[2];
                    }
                }
            }
            return "";
        }
        catch { return ""; }
    }

    // -----------------------------------------------------------------------
    // Modpacks Modrinth (.mrpack) : import / export
    // -----------------------------------------------------------------------

    private async Task<PackImportResultDto> ImportMrpackAsync(string mrpackPath)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("Les modpacks .mrpack sont réservés à Minecraft : sélectionne ton jeu Minecraft puis réessaie.");
        if (!File.Exists(mrpackPath)) throw new InvalidOperationException("Fichier introuvable : " + mrpackPath);
        if (Interlocked.CompareExchange(ref _packBusy, 1, 0) != 0) throw new InvalidOperationException("Un import est déjà en cours.");
        _packCts = new CancellationTokenSource();
        var ct = _packCts.Token;
        var errors = new List<string>();
        try
        {
            ZipArchive zip;
            try { zip = ZipFile.OpenRead(mrpackPath); } catch { throw new InvalidOperationException("Archive .mrpack illisible."); }
            using (zip)
            {
                var idxEntry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals("modrinth.index.json", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Ce fichier n'est pas un modpack Modrinth (.mrpack) : modrinth.index.json introuvable.");
                var doc = await ReadPackJsonLimitedAsync(idxEntry, MaxPackJsonBytes, "modrinth.index.json", ct);
                using (doc)
                {
                    var root = doc.RootElement;
                    if (JStr(root, "game") is { Length: > 0 } pg && !pg.Equals("minecraft", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Ce modpack n'est pas destiné à Minecraft (game = " + pg + ").");
                    var packName = JStr(root, "name"); if (packName.Length == 0) packName = Path.GetFileNameWithoutExtension(mrpackPath);
                    var packVersion = JStr(root, "versionId");
                    var mcVersion = "";
                    var loader = "Vanilla";
                    if (root.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object)
                    {
                        mcVersion = JStr(deps, "minecraft");
                        if (deps.TryGetProperty("neoforge", out _)) loader = "NeoForge";
                        else if (deps.TryGetProperty("forge", out _)) loader = "Forge";
                        else if (deps.TryGetProperty("fabric-loader", out _)) loader = "Fabric";
                        else if (deps.TryGetProperty("quilt-loader", out _)) loader = "Quilt";
                    }
                    var versions = MinecraftLauncher.GetVersions();
                    var match = versions.FirstOrDefault(v => v.McVersion.Equals(mcVersion, StringComparison.OrdinalIgnoreCase) && LoaderMatchesPack(v.Loader, loader) && (loader != "Vanilla" || v.Loader == "Vanilla"));

                    var files = new List<JsonElement>();
                    if (root.TryGetProperty("files", out var fl) && fl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var fe in fl.EnumerateArray())
                        {
                            files.Add(fe);
                            if (files.Count > MaxMrpackManifestFiles)
                            {
                                var limitMsg = $"Le manifeste contient trop de fichiers (plus de {MaxMrpackManifestFiles}).";
                                AppPaths.Log("Import mrpack refuse : " + limitMsg);
                                throw new InvalidOperationException(limitMsg);
                            }
                        }
                    }

                    var baseName = SanitizeProfileName(packName + (packVersion.Length > 0 && !packName.Contains(packVersion, StringComparison.OrdinalIgnoreCase) ? " " + packVersion : ""));
                    var name = AllocProfileName(g, baseName);
                    var dir = ProfileManager.Dir(g, name);
                    Directory.CreateDirectory(dir);
                    Directory.CreateDirectory(Path.Combine(dir, "mods"));
                    Directory.CreateDirectory(Path.Combine(dir, "config"));

                    int total = files.Count, done = 0, okCount = 0;
                    long importedBytes = 0;
                    foreach (var fEl in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        var rel = JStr(fEl, "path");
                        var fileName = Path.GetFileName(rel.Replace('\\', '/'));
                        try
                        {
                            if (fEl.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object && JStr(env, "client").Equals("unsupported", StringComparison.OrdinalIgnoreCase)) { done++; continue; }
                            if (string.IsNullOrWhiteSpace(rel) || fileName.Length == 0) throw new InvalidOperationException("chemin refusé");
                            var target = JavaRuntimes.SafeTarget(dir, rel);
                            if (target == null || IsReservedProfileRel(rel)) throw new InvalidOperationException("chemin refusé");
                            var url = "";
                            if (fEl.TryGetProperty("downloads", out var dls) && dls.ValueKind == JsonValueKind.Array)
                                foreach (var u in dls.EnumerateArray()) if (u.ValueKind == JsonValueKind.String) { url = u.GetString() ?? ""; break; }
                            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("URL de téléchargement absente ou non HTTPS");
                            if (!HttpDownloader.IsAllowedHttpsUri(uri, ModrinthSource.DownloadHosts, out var hostWhy)) throw new InvalidOperationException("URL refusée : " + hostWhy);
                            long size = fEl.TryGetProperty("fileSize", out var fsEl) && fsEl.ValueKind == JsonValueKind.Number && fsEl.TryGetInt64(out var fsz) ? fsz : 0;
                            if (size < 0) size = 0;
                            if (size > MaxPackFileBytes) throw new InvalidOperationException($"fichier trop volumineux ({size} octets, limite {MaxPackFileBytes})");
                            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            if (fEl.TryGetProperty("hashes", out var hs) && hs.ValueKind == JsonValueKind.Object)
                                foreach (var hp in hs.EnumerateObject()) if (hp.Value.ValueKind == JsonValueKind.String) hashes[hp.Name.ToLowerInvariant()] = hp.Value.GetString() ?? "";
                            if (!HashVerifier.HasVerifiableHash(hashes)) throw new InvalidOperationException("aucune empreinte SHA1/SHA512 vérifiable fournie");
                            var remaining = MaxPackImportTotalBytes - importedBytes;
                            if (remaining <= 0) throw new InvalidOperationException("limite totale de l'import atteinte");
                            if (size > remaining) throw new InvalidOperationException($"fichier trop volumineux pour le budget restant ({size} > {remaining} octets)");
                            if (File.Exists(target))
                            {
                                var cachedLen = new FileInfo(target).Length;
                                if (cachedLen > 0 && cachedLen <= MaxPackFileBytes && cachedLen <= remaining
                                    && (size <= 0 || cachedLen == size)
                                    && HashesMatchFile(target, hashes, "import " + fileName))
                                {
                                    importedBytes += cachedLen;
                                    okCount++;
                                    done++;
                                    continue;
                                }
                            }
                            Event("installProgress", new InstallProgressDto { Active = true, Title = "Import du modpack", Mod = packName, Step = $"Téléchargement {done + 1}/{total} : {fileName}", Percent = total > 0 ? done * 100.0 / total : 0 });
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            var maxFileBytes = Math.Min(MaxPackFileBytes, remaining);
                            if (size > 0) maxFileBytes = Math.Min(maxFileBytes, size);
                            var downloaded = await HttpDownloader.DownloadAsync(url, fileName, size, hashes, null, ct, ModrinthSource.DownloadHosts, maxFileBytes);
                            var got = new FileInfo(downloaded).Length;
                            if (size > 0 && got != size) throw new InvalidOperationException($"taille inattendue ({got} au lieu de {size})");
                            if (got > MaxPackFileBytes || got > remaining) throw new InvalidOperationException("fichier trop volumineux pour l'import");
                            File.Copy(downloaded, target, true);
                            importedBytes += got;
                            okCount++;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { errors.Add($"{fileName} : {ex.Message}"); AppPaths.Log("mrpack fichier " + fileName + " : " + ex.Message); }
                        done++;
                    }

                    if (total > 0 && okCount == 0)
                    {
                        try { Directory.Delete(dir, true); } catch { }
                        throw new InvalidOperationException("Aucun fichier du modpack n'a pu être téléchargé : " + string.Join(" | ", errors.Take(3)));
                    }

                    // overrides (surchargent les fichiers du pack)
                    int ovCount = ExtractPackOverrides(zip, dir, new[] { "overrides/", "client-overrides/" }, ref importedBytes, errors, ct, "mrpack");

                    var modsCount = await RegisterPackModsAsync(dir, ct);
                    var meta = new ProfileMeta { LaunchVersion = match?.Id ?? "", McVersion = mcVersion, Loader = loader, PackName = packName, PackVersion = packVersion, Source = "mrpack", ImportedAtUtc = DateTime.UtcNow };
                    ProfileMeta.Save(dir, meta);
                    g.LastProfile = name;
                    SyncGameFromProfileMeta(g, dir);
                    Save();
                    var msg = $"Modpack « {packName} » importé dans le profil « {name} » : {okCount}/{total} fichier(s), {modsCount} mod(s), {ovCount} override(s).";
                    if (match == null && mcVersion.Length > 0)
                        msg += $" Version introuvable pour Minecraft {mcVersion} ({loader}) : installe cette version (ou un loader équivalent), puis choisis-la dans Réglages → Minecraft.";
                    AppPaths.Log("mrpack importe : " + msg);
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

    private SimpleResultDto ExportMrpack(string zipPath, bool server = false)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("L'export .mrpack est réservé à Minecraft.");
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil à exporter.");
        var dir = ProfileManager.Dir(g, pname);
        var meta = ProfileMeta.Load(dir);
        var versions = MinecraftLauncher.GetVersions();
        var launchId = !string.IsNullOrWhiteSpace(meta?.LaunchVersion) ? meta!.LaunchVersion : (g.MinecraftLaunchVersion ?? "");
        var ver = versions.FirstOrDefault(v => v.Id.Equals(launchId, StringComparison.OrdinalIgnoreCase));
        var mcVersion = ver?.McVersion ?? (!string.IsNullOrWhiteSpace(meta?.McVersion) ? meta!.McVersion : (g.MinecraftVersion ?? ""));
        var deps = new Dictionary<string, string>();
        if (mcVersion.Length > 0) deps["minecraft"] = mcVersion;
        if (ver != null)
        {
            var lv = LoaderVersionOf(ver);
            switch (ver.Loader)
            {
                case "Forge": case "Forge (legacy)": if (lv.Length > 0) deps["forge"] = lv; break;
                case "NeoForge": if (lv.Length > 0) deps["neoforge"] = lv; break;
                case "Fabric": if (lv.Length > 0) deps["fabric-loader"] = lv; break;
                case "Quilt": if (lv.Length > 0) deps["quilt-loader"] = lv; break;
            }
        }
        var files = new List<object>();
        var overrideFiles = new List<(string Abs, string Rel)>();
        var mods = InstalledStore.Load(dir);
        foreach (var m in mods.Where(x => x.Enabled))
        {
            if (m.Source.Equals("modrinth", StringComparison.OrdinalIgnoreCase) && m.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && m.Files.Count == 1)
            {
                var raw = m.Files[0];
                var safe = ModManager.SafeRelative(raw);
                if (safe == null) { AppPaths.Log("Export mrpack : chemin refuse " + raw); continue; }
                var abs = Path.Combine(dir, safe);
                if (!ModManager.Inside(dir, abs)) { AppPaths.Log("Export mrpack : chemin hors profil " + raw); continue; }
                var rel = safe.Replace('\\', '/');
                if (rel.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) && File.Exists(abs))
                {
                    files.Add(new Dictionary<string, object?>
                    {
                        ["path"] = rel,
                        ["hashes"] = new Dictionary<string, string> { ["sha1"] = HashOf(abs, "sha1"), ["sha512"] = HashOf(abs, "sha512") },
                        ["env"] = new Dictionary<string, string> { ["client"] = server ? "optional" : "required", ["server"] = "required" },
                        ["downloads"] = new[] { m.DownloadUrl },
                        ["fileSize"] = new FileInfo(abs).Length
                    });
                    continue;
                }
            }
            foreach (var raw in m.Files)
            {
                var safe = ModManager.SafeRelative(raw);
                if (safe == null) { AppPaths.Log("Export mrpack : chemin refuse " + raw); continue; }
                var abs = Path.Combine(dir, safe);
                if (!ModManager.Inside(dir, abs)) { AppPaths.Log("Export mrpack : chemin hors profil " + raw); continue; }
                if (File.Exists(abs)) overrideFiles.Add((abs, safe.Replace('\\', '/')));
            }
        }
        long extraBytes = 0;
        const long maxExtra = 40L * 1024 * 1024;
        foreach (var sub in new[] { "config", "defaultconfigs" })
        {
            var subDir = Path.Combine(dir, sub);
            if (!Directory.Exists(subDir)) continue;
            foreach (var f in Directory.GetFiles(subDir, "*", SearchOption.AllDirectories))
            {
                var len = new FileInfo(f).Length;
                if (extraBytes + len > maxExtra) break;
                extraBytes += len;
                overrideFiles.Add((f, Path.GetRelativePath(dir, f).Replace('\\', '/')));
            }
        }
        var idx = new Dictionary<string, object?>
        {
            ["formatVersion"] = 1,
            ["game"] = "minecraft",
            ["versionId"] = !string.IsNullOrWhiteSpace(meta?.PackVersion) ? meta!.PackVersion : DateTime.Now.ToString("yyyyMMdd-HHmm"),
            ["name"] = (!string.IsNullOrWhiteSpace(meta?.PackName) ? meta!.PackName : $"{g.Name} — {pname}") + (server ? " (serveur)" : ""),
            ["summary"] = server ? "Pack serveur exporté depuis KiwiHub" : "Profil exporté depuis KiwiHub",
            ["files"] = files,
            ["dependencies"] = deps
        };
        int ovAdded = 0;
        BridgeSecurity.WriteFileReplacing(zipPath, tmp =>
        {
            using var zip = ZipFile.Open(tmp, ZipArchiveMode.Create);
            var ie = zip.CreateEntry("modrinth.index.json", CompressionLevel.Optimal);
            using (var w = new StreamWriter(ie.Open(), new UTF8Encoding(false))) w.Write(JsonSerializer.Serialize(idx, new JsonSerializerOptions { WriteIndented = true }));
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, rel) in overrideFiles)
            {
                var safe = ModManager.SafeRelative(rel);
                if (safe == null) { AppPaths.Log("Export mrpack : chemin refuse " + rel); continue; }
                var abs = Path.Combine(dir, safe);
                if (!ModManager.Inside(dir, abs)) { AppPaths.Log("Export mrpack : chemin hors profil " + rel); continue; }
                var entryName = "overrides/" + safe.Replace('\\', '/');
                if (!added.Add(entryName) || !File.Exists(abs)) continue;
                try { zip.CreateEntryFromFile(abs, entryName, CompressionLevel.Optimal); ovAdded++; } catch (Exception ex) { AppPaths.Log("Export mrpack " + rel + " : " + ex.Message); }
            }
        });
        AppPaths.Log($"mrpack exporte : {zipPath} ({files.Count} fichiers Modrinth, {ovAdded} overrides)");
        return new SimpleResultDto { Ok = true, Message = $"{files.Count} fichier(s) Modrinth, {ovAdded} fichier(s) en overrides\n{zipPath}" };
    }

    /// <summary>Reconnait les jars deja presents dans &lt;profil&gt;\mods\ (Modrinth par empreinte SHA-1) et les enregistre dans installed.json (repli : source local).</summary>
    private async Task<int> RegisterPackModsAsync(string dir, CancellationToken ct)
    {
        var modsDir = Path.Combine(dir, "mods");
        var installed = InstalledStore.Load(dir);
        var tracked = new HashSet<string>(installed.SelectMany(m => m.Files).Select(NormRel), StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(modsDir)) { InstalledStore.Save(dir, installed); return 0; }
        var pending = Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly)
            .Where(j => !tracked.Contains(NormRel(Path.Combine("mods", Path.GetFileName(j)))))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (pending.Count == 0) { InstalledStore.Save(dir, installed); return 0; }
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var j in pending) { try { hashes[j] = HashOf(j, "sha1"); } catch { } }
        var byHash = new Dictionary<string, (string ProjectId, string Version, string Url, string Name)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(new { hashes = hashes.Values.Distinct().ToList() }), Encoding.UTF8, "application/json");
            using var resp = await HttpDownloader.Http.PostAsync("https://api.modrinth.com/v2/version_files", content, ct);
            if (resp.IsSuccessStatusCode)
            {
                var txt = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(txt);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var found = new List<(string Hash, string ProjectId, string Version, string Url, string FileName)>();
                    var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in doc.RootElement.EnumerateObject())
                    {
                        var v = p.Value;
                        var pid = JStr(v, "project_id");
                        if (pid.Length == 0) continue;
                        var url = "";
                        if (v.TryGetProperty("files", out var fls) && fls.ValueKind == JsonValueKind.Array)
                            foreach (var f in fls.EnumerateArray()) { var fu = JStr(f, "url"); if (fu.Length > 0) { url = fu; break; } }
                        found.Add((p.Name, pid, JStr(v, "version_number"), url, JStr(v, "name")));
                        ids.Add(pid);
                    }
                    var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (ids.Count > 0)
                    {
                        try
                        {
                            using var pdoc = await HttpDownloader.GetJsonAsync("https://api.modrinth.com/v2/projects?ids=" + Uri.EscapeDataString(JsonSerializer.Serialize(ids.ToList())), ct);
                            if (pdoc.RootElement.ValueKind == JsonValueKind.Array)
                                foreach (var pr in pdoc.RootElement.EnumerateArray())
                                {
                                    var id = JStr(pr, "id"); var title = JStr(pr, "title");
                                    if (id.Length > 0 && title.Length > 0) titles[id] = title;
                                }
                        }
                        catch { }
                    }
                    foreach (var f in found)
                        byHash[f.Hash] = (f.ProjectId, f.Version, f.Url, titles.TryGetValue(f.ProjectId, out var t) ? t : (f.FileName.Length > 0 ? f.FileName : f.ProjectId));
                }
            }
        }
        catch (Exception ex) { AppPaths.Log("Reconnaissance Modrinth impossible : " + ex.Message); }
        foreach (var jar in pending)
        {
            var rel = Path.Combine("mods", Path.GetFileName(jar));
            if (hashes.TryGetValue(jar, out var sha) && byHash.TryGetValue(sha, out var rec))
            {
                installed.Add(new InstalledMod { Namespace = "modrinth", Name = rec.Name, FullName = rec.ProjectId, ProjectId = rec.ProjectId, VersionNumber = rec.Version, Source = "modrinth", DownloadUrl = rec.Url, Files = new List<string> { rel }, Enabled = true, InstalledAt = DateTime.Now });
            }
            else
            {
                var meta = LooseModScanner.ParseJar(jar);
                var pid = "local-" + HttpDownloader.SafeFileName(meta.Id).ToLowerInvariant();
                installed.Add(new InstalledMod { Namespace = "local", Name = meta.Name, FullName = pid, ProjectId = pid, VersionNumber = meta.Version.Length > 0 ? meta.Version : "local", Source = "local", Files = new List<string> { rel }, Enabled = true, InstalledAt = DateTime.Now });
            }
        }
        InstalledStore.Save(dir, installed);
        return pending.Count;
    }

    // -----------------------------------------------------------------------
    // Instances Prism / MultiMC / CurseForge
    // -----------------------------------------------------------------------

    private async Task<PackImportResultDto> ImportInstanceAsync(string folder)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("L'import d'instance est réservé à Minecraft : sélectionne ton jeu Minecraft.");
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) throw new InvalidOperationException("Dossier d'instance introuvable.");
        folder = Path.GetFullPath(folder.TrimEnd('\\', '/'));
        var errors = new List<string>();
        var name = new DirectoryInfo(folder).Name;
        var mcVersion = "";
        var loader = "Vanilla";
        var source = "prism";
        var packVersion = "";
        var mcSub = "";
        var mmc = Path.Combine(folder, "mmc-pack.json");
        var cfi = Path.Combine(folder, "minecraftinstance.json");
        if (File.Exists(mmc))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(mmc));
            if (doc.RootElement.TryGetProperty("components", out var comps) && comps.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in comps.EnumerateArray())
                {
                    var uid = JStr(c, "uid").ToLowerInvariant();
                    var ver = JStr(c, "version");
                    if (uid == "net.minecraft") mcVersion = ver;
                    else if (uid == "net.minecraftforge") { loader = "Forge"; packVersion = ver; }
                    else if (uid.Contains("neoforge")) { loader = "NeoForge"; packVersion = ver; }
                    else if (uid.Contains("fabric-loader")) { loader = "Fabric"; packVersion = ver; }
                    else if (uid.Contains("quilt-loader")) { loader = "Quilt"; packVersion = ver; }
                }
            }
            foreach (var sub in new[] { "minecraft", ".minecraft" }) if (Directory.Exists(Path.Combine(folder, sub))) { mcSub = sub; break; }
            source = "prism";
        }
        else if (File.Exists(cfi))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(cfi));
            var root = doc.RootElement;
            var nm = JStr(root, "name"); if (nm.Length > 0) name = nm;
            mcVersion = JStr(root, "gameVersion");
            if (root.TryGetProperty("baseModLoader", out var bl) && bl.ValueKind == JsonValueKind.Object)
            {
                var ln = JStr(bl, "name").ToLowerInvariant();
                if (ln.StartsWith("forge")) { loader = "Forge"; packVersion = JStr(bl, "forgeVersion"); if (packVersion.Length == 0) packVersion = ln.Replace("forge-", ""); }
                else if (ln.StartsWith("neoforge")) { loader = "NeoForge"; packVersion = ln.Replace("neoforge-", ""); }
                else if (ln.StartsWith("fabric")) { loader = "Fabric"; packVersion = ln.Replace("fabric-", ""); }
                else if (ln.StartsWith("quilt")) { loader = "Quilt"; packVersion = ln.Replace("quilt-", ""); }
            }
            mcSub = Directory.Exists(Path.Combine(folder, "mods")) ? "" : (Directory.Exists(Path.Combine(folder, ".minecraft")) ? ".minecraft" : "");
            source = "curseforge";
        }
        else throw new InvalidOperationException("Dossier non reconnu : ni instance Prism/MultiMC (mmc-pack.json) ni instance CurseForge (minecraftinstance.json).");
        var srcDir = mcSub.Length > 0 ? Path.Combine(folder, mcSub) : folder;
        if (!Directory.Exists(Path.Combine(srcDir, "mods")) && !Directory.Exists(Path.Combine(srcDir, "config")))
            throw new InvalidOperationException("Aucun dossier mods\\ ou config\\ dans cette instance.");
        if (Interlocked.CompareExchange(ref _packBusy, 1, 0) != 0) throw new InvalidOperationException("Un import est déjà en cours.");
        try
        {
            var pname = AllocProfileName(g, SanitizeProfileName(name));
            var dir = ProfileManager.Dir(g, pname);
            Directory.CreateDirectory(dir);
            int copied = 0;
            foreach (var sub in new[] { "mods", "config", "defaultconfigs", "resourcepacks", "shaderpacks", "datapacks" })
            {
                var s = Path.Combine(srcDir, sub);
                if (!Directory.Exists(s)) continue;
                foreach (var f in Directory.GetFiles(s, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(srcDir, f);
                    var target = JavaRuntimes.SafeTarget(dir, rel);
                    if (target == null) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    try { File.Copy(f, target, true); copied++; } catch (Exception ex) { errors.Add(Path.GetFileName(f) + " : " + ex.Message); }
                }
            }
            var versions = MinecraftLauncher.GetVersions();
            var match = versions.FirstOrDefault(v => v.McVersion.Equals(mcVersion, StringComparison.OrdinalIgnoreCase) && LoaderMatchesPack(v.Loader, loader) && (loader != "Vanilla" || v.Loader == "Vanilla"));
            var meta = new ProfileMeta { LaunchVersion = match?.Id ?? "", McVersion = mcVersion, Loader = loader, PackName = name, PackVersion = packVersion, Source = source, ImportedAtUtc = DateTime.UtcNow };
            ProfileMeta.Save(dir, meta);
            var modsCount = await RegisterPackModsAsync(dir, default);
            g.LastProfile = pname;
            SyncGameFromProfileMeta(g, dir);
            Save();
            var msg = $"Instance « {name} » importée dans le profil « {pname} » : {copied} fichier(s), {modsCount} mod(s).";
            if (match == null && mcVersion.Length > 0) msg += $" Version introuvable pour Minecraft {mcVersion} ({loader}).";
            AppPaths.Log(msg);
            return new PackImportResultDto { Ok = errors.Count == 0, Message = msg, Profile = pname, PackName = name, PackVersion = packVersion, McVersion = mcVersion, Loader = loader, LaunchVersion = match?.Id ?? "", LaunchVersionFound = match != null, Mods = modsCount, Errors = errors, State = BuildState(), Installed = BuildInstalled() };
        }
        finally { Interlocked.Exchange(ref _packBusy, 0); }
    }

    // -----------------------------------------------------------------------
    // Assistant de crash : analyse des journaux du profil
    // -----------------------------------------------------------------------

    private static string ReadTextTail(string path, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length > maxBytes) fs.Seek(-maxBytes, SeekOrigin.End);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private static string TrimLine(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private CrashReportDto CrashAnalyze()
    {
        var g = NeedGame();
        var pname = ActiveProfileName(g, true);
        var dir = pname == null ? null : ProfileManager.Dir(g, pname);
        var dto = new CrashReportDto();
        if (dir == null || !Directory.Exists(dir)) { dto.Message = "Aucun profil sélectionné : crée ou choisis un profil d'abord."; return dto; }
        var candidates = new List<(string Name, string Path)>();
        if (g.IsMinecraft)
        {
            candidates.Add(("latest.log", Path.Combine(dir, "logs", "latest.log")));
            try
            {
                var cr = Path.Combine(dir, "crash-reports");
                if (Directory.Exists(cr))
                {
                    var newest = new DirectoryInfo(cr).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                    if (newest != null) candidates.Add(("crash-report", newest.FullName));
                }
            }
            catch { }
        }
        else
        {
            candidates.Add(("BepInEx", Path.Combine(dir, "BepInEx", "LogOutput.log")));
            candidates.Add(("MelonLoader", Path.Combine(dir, "MelonLoader", "Latest.log")));
            candidates.Add(("MelonLoader (profil)", Path.Combine(dir, "Latest.log")));
        }
        var noise = new[] { "Failed to retrieve profile key pair", "OpenGL debug message", "GL error GL_INVALID", "Realms", "Could not authorize you against Realms", "Narrator library", "telemetry", "Error has been generated", "Library not found", "OS must be" };
        bool IsError(string l) => (l.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || l.Contains("FATAL", StringComparison.OrdinalIgnoreCase) || l.Contains("Exception", StringComparison.OrdinalIgnoreCase) || l.Contains("Caused by:", StringComparison.OrdinalIgnoreCase) || l.Contains("A fatal error", StringComparison.OrdinalIgnoreCase)) && !noise.Any(n => l.Contains(n, StringComparison.OrdinalIgnoreCase));
        var textAll = new StringBuilder();
        var errorLines = new List<string>();
        foreach (var (name, path) in candidates)
        {
            try
            {
                if (!File.Exists(path)) continue;
                var text = ReadTextTail(path, 250_000);
                dto.Logs.Add(new CrashLogDto { Name = name, Path = path, Size = new FileInfo(path).Length });
                textAll.AppendLine(text);
                foreach (var raw in text.Split('\n'))
                {
                    var l = raw.Trim().TrimEnd('\r');
                    if (l.Length > 0 && IsError(l) && errorLines.Count < 40 && !errorLines.Contains(l)) errorLines.Add(l);
                }
            }
            catch { }
        }
        if (dto.Logs.Count == 0)
        {
            dto.Found = false;
            dto.Message = "Aucun journal trouvé dans ce profil : lance le jeu une première fois avec KiwiHub, puis relance l'analyse.";
            return dto;
        }
        var full = textAll.ToString();
        var mDesc = Regex.Match(full, @"Description:\s*(.+)");
        if (mDesc.Success) dto.Summary = "Crash report : " + mDesc.Groups[1].Value.Trim();
        else if (errorLines.Count > 0) dto.Summary = TrimLine(errorLines[0], 190);
        else dto.Summary = "Aucune erreur détectée dans les journaux récents.";
        var mods = InstalledStore.Load(dir);
        foreach (var mod in mods)
        {
            var tokens = new List<string>();
            if (mod.Name.Length >= 4) tokens.Add(mod.Name);
            if (mod.EffectiveProjectId.Length >= 4 && !mod.EffectiveProjectId.StartsWith("local-", StringComparison.OrdinalIgnoreCase)) tokens.Add(mod.EffectiveProjectId);
            foreach (var f in mod.Files) { var fn = Path.GetFileNameWithoutExtension(f); if (fn.Length >= 6) tokens.Add(fn); }
            int hits = 0;
            bool inErr = false;
            foreach (var tok in tokens.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                foreach (Match m in Regex.Matches(full, Regex.Escape(tok), RegexOptions.IgnoreCase))
                {
                    hits++;
                    var start = full.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
                    var end = full.IndexOf('\n', m.Index + m.Length); if (end < 0) end = full.Length;
                    if (IsError(full.Substring(start, end - start))) inErr = true;
                }
            }
            if (hits > 0)
                dto.Suspects.Add(new CrashSuspectDto { Name = mod.Name, Source = mod.Source, ProjectId = mod.EffectiveProjectId, Version = mod.VersionNumber, Hits = hits, InError = inErr, Files = mod.Files.ToList() });
        }
        dto.Suspects = dto.Suspects.OrderByDescending(s => s.InError).ThenByDescending(s => s.Hits).Take(8).ToList();
        dto.Errors = errorLines.Take(25).ToList();
        dto.Found = errorLines.Count > 0 || dto.Summary.StartsWith("Crash report");
        if (dto.Found)
        {
            var top = dto.Suspects.FirstOrDefault(s => s.InError) ?? dto.Suspects.FirstOrDefault();
            if (top != null) dto.Notes.Add($"Mod le plus probablement en cause : {top.Name} {top.Version}" + (top.InError ? " (cité dans une ligne d'erreur)." : " (simplement mentionné dans le journal).") + " Désactive-le avec le bouton ci-dessous, puis relance pour confirmer.");
            else dto.Notes.Add("Aucun mod installé n'est cité dans les erreurs : le souci vient peut-être de Java, de la version ou du dossier du jeu. Ouvre « Diagnostic » pour vérifier les prérequis.");
            dto.Notes.Add("Vérifie aussi les mises à jour disponibles et les dépendances (Diagnostic).");
        }
        else if (errorLines.Count == 0) dto.Message = "Aucune erreur ni exception dans les journaux analysés.";
        return dto;
    }

    // -----------------------------------------------------------------------
    // Console de jeu : suivi du processus, tail du journal, arret
    // -----------------------------------------------------------------------

    private GameStatusDto GameStatus()
    {
        lock (_gameLogLock)
        {
            return new GameStatusDto
            {
                Running = _gameStatus.Running,
                Game = _gameStatus.Game,
                Profile = _gameStatus.Profile,
                HasConsole = _gameStatus.HasConsole,
                ExitCode = _gameStatus.ExitCode,
                LogFile = _gameStatus.LogFile,
                StartedAtUtc = _gameStatus.StartedAtUtc,
                Tail = _gameLog.Skip(Math.Max(0, _gameLog.Count - 200)).ToList()
            };
        }
    }

    private static string LogLevel(string line)
    {
        if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || line.Contains("FATAL", StringComparison.OrdinalIgnoreCase) || line.Contains("Exception", StringComparison.OrdinalIgnoreCase) || line.Contains("Caused by:", StringComparison.OrdinalIgnoreCase)) return "error";
        if (line.Contains("WARN", StringComparison.OrdinalIgnoreCase)) return "warn";
        return "info";
    }

    private void StartGameWatch(Process? proc, string game, string profile, string logFile)
    {
        _gameWatchCts?.Cancel();
        try { _gameWatchCts?.Dispose(); } catch { }
        var cts = new CancellationTokenSource();
        _gameWatchCts = cts;
        lock (_gameLogLock)
        {
            _gameLog.Clear();
            _gameLogSeq = 0;
            _gameProcess = proc;
            _gameStatus = new GameStatusDto { Running = true, Game = game, Profile = profile, HasConsole = proc != null, LogFile = logFile, StartedAtUtc = DateTime.UtcNow };
        }
        Event("gameStatus", new { running = true, game, profile, hasConsole = proc != null, logFile });
        long startPos = 0;
        try { if (File.Exists(logFile)) startPos = new FileInfo(logFile).Length; } catch { }
        _ = Task.Run(async () =>
        {
            long pos = startPos;
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    await Task.Delay(450, cts.Token);
                    try
                    {
                        if (File.Exists(logFile))
                        {
                            var fi = new FileInfo(logFile);
                            if (fi.Length < pos) pos = 0;
                            if (fi.Length > pos)
                            {
                                using var fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                                fs.Seek(pos, SeekOrigin.Begin);
                                var buf = new byte[Math.Min(fi.Length - pos, 512 * 1024)];
                                int read = fs.Read(buf, 0, buf.Length);
                                pos += read;
                                var text = Encoding.UTF8.GetString(buf, 0, read);
                                var lines = text.Split('\n');
                                int take = lines.Length - 1;
                                if (!text.EndsWith("\n", StringComparison.Ordinal)) pos -= Encoding.UTF8.GetByteCount(lines[^1]);
                                var added = new List<GameLogLineDto>();
                                for (int i = 0; i < take; i++)
                                {
                                    var line = lines[i].TrimEnd('\r');
                                    if (line.Length == 0) continue;
                                    var gl = new GameLogLineDto { N = ++_gameLogSeq, Text = line, Level = LogLevel(line) };
                                    added.Add(gl);
                                    lock (_gameLogLock) { _gameLog.Add(gl); if (_gameLog.Count > 3000) _gameLog.RemoveRange(0, _gameLog.Count - 3000); }
                                }
                                if (added.Count > 0)
                                    Event("gameLog", new { lines = added.Select(l => new { n = l.N, text = l.Text, level = l.Level }).ToList() });
                            }
                        }
                    }
                    catch { }
                    if (proc != null)
                    {
                        bool exited;
                        int? code = null;
                        try { exited = proc.HasExited; if (exited) code = proc.ExitCode; } catch { exited = true; }
                        if (exited)
                        {
                            try { await Task.Delay(350, cts.Token); } catch (OperationCanceledException) { break; }
                            lock (_gameLogLock) { _gameStatus.Running = false; _gameStatus.ExitCode = code; }
                            Event("gameStatus", new { running = false, game, profile, hasConsole = _gameStatus.HasConsole, exitCode = code, logFile });
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { AppPaths.Log("Console jeu : " + ex.Message); }
        });
    }

    private bool GameStop()
    {
        try
        {
            if (_gameProcess != null && !_gameProcess.HasExited)
            {
                _gameProcess.Kill(entireProcessTree: true);
                AppPaths.Log("Jeu arrêté par l'utilisateur : " + _gameStatus.Game);
                return true;
            }
        }
        catch (Exception ex) { AppPaths.Log("Arrêt du jeu : " + ex.Message); }
        return false;
    }
}
