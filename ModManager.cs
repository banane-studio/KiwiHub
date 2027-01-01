using System.IO.Compression;
using System.Text.Json;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace KiwiHub;

public static class ModManager
{
    public const string DisabledDir = ".disabled";
    public const int MaxZipEntries = 20000;
    public const long MaxZipTotalBytes = 2L * 1024 * 1024 * 1024;
    public const long MaxZipEntryBytes = 512L * 1024 * 1024;
    public const long MaxZipRatioBytes = 64L * 1024 * 1024;
    public const long MaxZipRatio = 200;

    public static bool AllowedTopLevel(string rel) => Loaders.BepInExIL2CPP.IsAllowed(rel) || Loaders.BepInExMono.IsAllowed(rel);

    internal static string? SafeRelative(string entryName)
    {
        var raw = (entryName ?? "").Replace('\\', '/');
        // Refuse les chemins absolus (racine, lecteur Windows, UNC) avant toute normalisation.
        if (raw.Length == 0 || raw.StartsWith('/') || raw.Contains(':')) return null;
        var parts = raw.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p == ".." || p == ".")) return null;
        return string.Join('\\', parts);
    }

    private static string Full(string root, string rel) => Path.GetFullPath(Path.Combine(root, rel));

    internal static bool Inside(string root, string path)
    {
        var r = Path.GetFullPath(root).TrimEnd('\\') + '\\';
        return Path.GetFullPath(path).StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMetadata(string rel) =>
        !rel.Contains('\\') && (rel.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)
            || rel.Equals("icon.png", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".md", StringComparison.OrdinalIgnoreCase));

    internal static void CheckArchiveLimits(ZipArchive zip, long alreadyUsed = 0)
    {
        if (zip.Entries.Count > MaxZipEntries)
            throw new InvalidOperationException($"Archive trop volumineuse (plus de {MaxZipEntries} entrees).");
        long declared = alreadyUsed;
        foreach (var e in zip.Entries)
        {
            if (string.IsNullOrEmpty(e.Name)) continue;
            if (e.Length > MaxZipEntryBytes)
                throw new InvalidOperationException("Archive refusee : fichier decompresse trop volumineux (" + e.Name + ").");
            declared += e.Length;
            if (declared > MaxZipTotalBytes)
                throw new InvalidOperationException("Archive refusee : taille decompressee superieure a 2 Go.");
            if (e.CompressedLength > 0 && e.Length > MaxZipRatioBytes && e.Length / Math.Max(1, e.CompressedLength) > MaxZipRatio)
                throw new InvalidOperationException("Archive refusee : taux de compression anormal (zip-bomb) sur " + e.Name + ".");
        }
    }

    internal static long CopyEntryLimited(ZipArchiveEntry entry, string dest, long remainingTotal)
    {
        long written = 0;
        using var input = entry.Open();
        using var output = File.Create(dest);
        var buffer = new byte[81920];
        int n;
        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            written += n;
            if (written > MaxZipEntryBytes)
                throw new InvalidOperationException("Archive refusee : fichier decompresse trop volumineux (" + entry.FullName + ").");
            if (written > remainingTotal)
                throw new InvalidOperationException("Archive refusee : taille decompressee superieure a 2 Go.");
            output.Write(buffer, 0, n);
        }
        return written;
    }

    // Dossiers racine utilises par les mods BepInEx 5 sur Thunderstore (plugins/, patchers/, ...) -> BepInEx\...
    private static readonly string[] BepInExRootDirs = { "plugins", "patchers", "config", "monomod", "core" };

    /// <summary>Convertit un chemin relatif de zip vers le chemin cible du layout (mappe plugins/ -> BepInEx\plugins pour BepInEx).</summary>
    private static string MapEntry(LoaderLayout layout, string rel)
    {
        if (!layout.IsBepInEx) return rel;
        foreach (var dir in BepInExRootDirs)
            if (rel.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
                return Path.Combine("BepInEx", rel);
        return rel;
    }

    private static bool IsKnownTop(LoaderLayout layout, string top)
    {
        if (layout.AllowedTopLevel.Any(a => a.Equals(top, StringComparison.OrdinalIgnoreCase))) return true;
        return layout.IsBepInEx && BepInExRootDirs.Any(d => d.Equals(top, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Extrait un zip vers destRoot selon le layout (liste blanche, zip-slip, limites anti zip-bomb, dossier racine unique retire).</summary>
    public static List<string> ExtractZip(string zipPath, string destRoot, LoaderLayout? layout = null, string? flatDirName = null)
    {
        layout ??= Loaders.BepInExIL2CPP;
        var files = new List<string>();
        Directory.CreateDirectory(destRoot);

        using var zip = ZipFile.OpenRead(zipPath);
        CheckArchiveLimits(zip);

        // Beaucoup de packs (BepInExPack, etc.) ont un dossier racine unique a retirer.
        // On ne le retire que si le contenu restant contient bien un dossier/fichier reconnu par le layout
        // (sinon un dossier de donnees comme Models/ serait perdu).
        var relNames = zip.Entries.Select(e => e.FullName.Replace('\\', '/').TrimStart('/').Replace('/', '\\'))
            .Where(n => n.Length > 0 && !n.EndsWith('\\')).ToList();
        var dirTops = relNames.Where(n => n.Contains('\\')).Select(n => n.Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? strip = null;
        if (dirTops.Count == 1 && !IsKnownTop(layout, dirTops[0]))
        {
            var prefix = dirTops[0] + "\\";
            bool revealsKnown = relNames.Any(n =>
            {
                if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
                var inner = n[prefix.Length..];
                if (inner.Length == 0 || (!inner.Contains('\\') && IsMetadata(inner))) return false;
                return layout.IsAllowed(MapEntry(layout, inner));
            });
            if (revealsKnown) strip = prefix;
        }

        // MelonLoader : un sous-dossier direct de Mods\ n'est scanne que s'il contient manifest.json.
        // On conserve donc le manifest.json racine des mods "flat" (pas celui du pack loader, qui contient MelonLoader\).
        bool keepManifest = layout.Id == Loaders.MelonLoader.Id && flatDirName != null
            && !relNames.Any(n => layout.IsAllowed(MapEntry(layout, n)));

        long totalActual = 0;
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue; // dossier
            var name = entry.FullName.Replace('\\', '/');
            if (strip != null && name.StartsWith(strip.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) name = name[strip.Length..];
            var rel = SafeRelative(name);
            if (rel == null)
            {
                AppPaths.Log("Entree zip refusee : " + entry.FullName);
                throw new InvalidOperationException("Chemin dangereux dans l'archive : " + entry.FullName);
            }
            if (!rel.Contains('\\') && !(keepManifest && rel.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)) && IsMetadata(rel)) continue;
            rel = MapEntry(layout, rel);
            if (!layout.IsAllowed(rel))
            {
                // Mod "flat" Thunderstore : DLL/dossiers de donnees hors structure -> dossier du mod dans le dossier plugins du layout
                if (flatDirName != null)
                    rel = Path.Combine(layout.FlatDir(flatDirName), rel);
                else
                    continue;
            }

            var dest = Full(destRoot, rel);
            if (!Inside(destRoot, dest)) throw new InvalidOperationException("Chemin hors du dossier cible : " + rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            try
            {
                totalActual += CopyEntryLimited(entry, dest, MaxZipTotalBytes - totalActual);
            }
            catch
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                throw;
            }
            files.Add(rel);
        }
        return files;
    }

    internal static long CopyStreamLimited(Stream input, string dest, string entryName, long remainingTotal)
    {
        long written = 0;
        using (input)
        using (var output = File.Create(dest))
        {
            var buffer = new byte[81920];
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                written += n;
                if (written > MaxZipEntryBytes)
                    throw new InvalidOperationException("Archive refusee : fichier decompresse trop volumineux (" + entryName + ").");
                if (written > remainingTotal)
                    throw new InvalidOperationException("Archive refusee : taille decompressee superieure a 2 Go.");
                output.Write(buffer, 0, n);
            }
        }
        return written;
    }

    /// <summary>Extrait une archive 7z/RAR avec les memes limites et protections que les ZIP (zip-slip, zip-bomb, liste blanche).</summary>
    internal static List<string> ExtractSevenZipOrRar(string archivePath, ModPackageKind kind, string destRoot, LoaderLayout? layout, string? flatDirName)
    {
        layout ??= Loaders.BepInExIL2CPP;
        var label = ModPackages.TypeLabel(kind);
        var files = new List<string>();
        Directory.CreateDirectory(destRoot);

        using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions { LeaveStreamOpen = false });
        if (archive.IsEncrypted)
            throw new ModPackageFormatException(label, $"Archive chiffrée non prise en charge (type détecté : {label}).");
        var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
        if (entries.Count > MaxZipEntries)
            throw new InvalidOperationException($"Archive trop volumineuse (plus de {MaxZipEntries} entrees).");
        if (entries.Any(e => e.IsEncrypted))
            throw new ModPackageFormatException(label, $"Archive chiffrée non prise en charge (type détecté : {label}).");
        long declared = 0;
        foreach (var e in entries)
        {
            if (e.Size > MaxZipEntryBytes)
                throw new InvalidOperationException("Archive refusee : fichier decompresse trop volumineux (" + e.Key + ").");
            declared += e.Size;
            if (declared > MaxZipTotalBytes)
                throw new InvalidOperationException("Archive refusee : taille decompressee superieure a 2 Go.");
            if (e.CompressedSize > 0 && e.Size > MaxZipRatioBytes && e.Size / Math.Max(1, e.CompressedSize) > MaxZipRatio)
                throw new InvalidOperationException("Archive refusee : taux de compression anormal (zip-bomb) sur " + e.Key + ".");
        }

        var relNames = entries.Select(e => (e.Key ?? "").Replace('\\', '/').TrimStart('/').Replace('/', '\\'))
            .Where(n => n.Length > 0 && !n.EndsWith('\\')).ToList();
        var dirTops = relNames.Where(n => n.Contains('\\')).Select(n => n.Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? strip = null;
        if (dirTops.Count == 1 && !IsKnownTop(layout, dirTops[0]))
        {
            var prefix = dirTops[0] + "\\";
            bool revealsKnown = relNames.Any(n =>
            {
                if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
                var inner = n[prefix.Length..];
                if (inner.Length == 0 || (!inner.Contains('\\') && IsMetadata(inner))) return false;
                return layout.IsAllowed(MapEntry(layout, inner));
            });
            if (revealsKnown) strip = prefix;
        }
        bool keepManifest = layout.Id == Loaders.MelonLoader.Id && flatDirName != null
            && !relNames.Any(n => layout.IsAllowed(MapEntry(layout, n)));

        long totalActual = 0;
        foreach (var entry in entries)
        {
            var name = (entry.Key ?? "").Replace('\\', '/');
            if (strip != null && name.StartsWith(strip.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) name = name[strip.Length..];
            var rel = SafeRelative(name);
            if (rel == null)
            {
                AppPaths.Log("Entree archive refusee (" + label + ")");
                throw new InvalidOperationException("Chemin dangereux dans l'archive (" + label + ").");
            }
            if (!rel.Contains('\\') && !(keepManifest && rel.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)) && IsMetadata(rel)) continue;
            rel = MapEntry(layout, rel);
            if (!layout.IsAllowed(rel))
            {
                if (flatDirName != null) rel = Path.Combine(layout.FlatDir(flatDirName), rel);
                else continue;
            }
            var dest = Full(destRoot, rel);
            if (!Inside(destRoot, dest)) throw new InvalidOperationException("Chemin hors du dossier cible : " + rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            try
            {
                totalActual += CopyStreamLimited(entry.OpenEntryStream(), dest, entry.Key ?? rel, MaxZipTotalBytes - totalActual);
            }
            catch
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                throw;
            }
            files.Add(rel);
        }
        return files;
    }

    /// <summary>Extrait une archive ZIP/7z/RAR vers destRoot ; toute archive invalide produit un message clair avec le type detecte.</summary>
    internal static List<string> ExtractPackage(string archivePath, ModPackageKind kind, string destRoot, LoaderLayout? layout = null, string? flatDirName = null)
    {
        layout ??= Loaders.BepInExIL2CPP;
        var label = ModPackages.TypeLabel(kind);
        try
        {
            return kind switch
            {
                ModPackageKind.Zip => ExtractZip(archivePath, destRoot, layout, flatDirName),
                ModPackageKind.SevenZip or ModPackageKind.Rar => ExtractSevenZipOrRar(archivePath, kind, destRoot, layout, flatDirName),
                _ => throw new ModPackageFormatException(label, $"Mod téléchargé mais format non pris en charge / archive invalide (type détecté : {label}).")
            };
        }
        catch (ModPackageFormatException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            throw new ModPackageFormatException(label, $"Mod téléchargé mais format non pris en charge / archive invalide (type détecté : {label}). Détail : {ex.Message}");
        }
    }

    internal static List<string> ArchiveEntryNames(string archivePath)
    {
        using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions { LeaveStreamOpen = false });
        return archive.Entries.Where(e => !e.IsDirectory)
            .Select(e => (e.Key ?? "").Replace('\\', '/').TrimStart('/').Replace('/', '\\'))
            .Where(n => n.Length > 0 && !n.EndsWith('\\')).ToList();
    }

    private static List<string> CopyArchiveFilesByName(string archivePath, string destRoot, string destRelDir, string[] exts, string noMatchError)
    {
        var files = new List<string>();
        Directory.CreateDirectory(destRoot);
        using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions { LeaveStreamOpen = false });
        var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
        if (entries.Count > MaxZipEntries)
            throw new InvalidOperationException($"Archive trop volumineuse (plus de {MaxZipEntries} entrees).");
        long total = 0;
        foreach (var e in entries)
        {
            var fn = Path.GetFileName((e.Key ?? "").Replace('\\', '/'));
            if (string.IsNullOrEmpty(fn) || !exts.Any(x => fn.EndsWith(x, StringComparison.OrdinalIgnoreCase))) continue;
            if (e.Size > MaxZipEntryBytes)
                throw new InvalidOperationException("Archive refusee : fichier decompresse trop volumineux (" + e.Key + ").");
            var safeName = HttpDownloader.SafeFileName(fn);
            var rel = Path.Combine(destRelDir, safeName);
            var dest = Full(destRoot, rel);
            if (!Inside(destRoot, dest)) throw new InvalidOperationException("Chemin hors du profil : " + rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            total += CopyStreamLimited(e.OpenEntryStream(), dest, e.Key ?? rel, MaxZipTotalBytes - total);
            files.Add(rel);
        }
        if (files.Count == 0) throw new InvalidOperationException(noMatchError);
        return files;
    }

    public static List<string> TopLevelZipEntries(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        CheckArchiveLimits(zip);
        return zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
    }

    public static string? ResolveDependencyId(IModSource source, List<CatalogMod> catalog, string dep) =>
        source.ResolveDependencyId(catalog, dep);

    public static async Task<List<string>> InstallAsync(
        GameConfig game,
        string profileDir,
        IModSource source,
        List<CatalogMod> catalog,
        CatalogMod package,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        IProgress<double>? percent = null,
        bool injectGameDir = true,
        CatalogVersion? knownPackageVersion = null)
    {
        var plan = new List<(CatalogMod Mod, CatalogVersion Ver)>();
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        async Task VisitAsync(CatalogMod mod, CatalogVersion? known)
        {
            if (visited.Contains(mod.Id) || !visiting.Add(mod.Id)) return;
            var ver = known ?? mod.Latest;
            if (ver == null)
            {
                var versions = await source.GetVersionsAsync(game, mod, ct);
                ver = versions.FirstOrDefault();
            }
            if (ver != null)
            {
                foreach (var dep in ver.Dependencies)
                {
                    var depId = source.ResolveDependencyId(catalog, dep);
                    if (string.IsNullOrWhiteSpace(depId)) continue;
                    if (depId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    var depMod = catalog.FirstOrDefault(m => m.Id.Equals(depId, StringComparison.OrdinalIgnoreCase));
                    if (depMod == null) depMod = await source.GetModAsync(game, depId, ct);
                    if (depMod == null) continue;
                    await VisitAsync(depMod, null);
                }
            }
            visiting.Remove(mod.Id);
            if (ver != null && visited.Add(mod.Id)) plan.Add((mod, ver));
        }

        await VisitAsync(package, knownPackageVersion ?? package.Latest);

        // Verification de compatibilite AVANT toute ecriture
        foreach (var (mod, ver) in plan)
        {
            var error = source.CompatibilityError(game, mod, ver);
            if (error != null) throw new InvalidOperationException(error);
        }

        var log = new List<string>();
        foreach (var (mod, ver) in plan)
        {
            progress?.Report($"Installation de {mod.Name} {ver.Version}…");
            percent?.Report(0);
            await InstallOneAsync(game, profileDir, source, mod, ver, progress, ct, percent, injectGameDir);
            log.Add($"{mod.Name} {ver.Version}");
        }
        return log;
    }

    public static async Task InstallOneAsync(GameConfig game, string profileDir, IModSource source, CatalogMod mod, CatalogVersion ver,
        IProgress<string>? progress = null, CancellationToken ct = default, IProgress<double>? percent = null, bool injectGameDir = true)
    {
        var mods = InstalledStore.Load(profileDir);
        var existing = mods.FirstOrDefault(m => m.Source.Equals(source.Id, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
        if (existing != null && existing.VersionNumber == ver.Version) { percent?.Report(1); return; }
        TrashStore.Entry? nexusBackup = null;
        bool isNexus = source.Id.Equals("nexus", StringComparison.OrdinalIgnoreCase);
        if (existing != null)
        {
            // Conserver l'ancienne version dans la corbeille pour permettre un retour arriere manuel (toutes sources).
            nexusBackup = TrashStore.AddMod(game, Path.GetFileName(profileDir), profileDir, existing);
            Uninstall(profileDir, existing);
        }

        var layout = Loaders.For(game);
        try
        {
            var fileName = string.IsNullOrWhiteSpace(ver.FileName) ? $"{mod.Id}-{ver.Version}.bin" : ver.FileName;
            var progressPct = progress == null && percent == null ? null : new Progress<double>(p =>
            {
                percent?.Report(p);
                progress?.Report($"Téléchargement de {mod.Name}… {p * 100:0} %");
            });
            var zipPath = await source.DownloadAsync(ver, fileName, ver.FileSize, progressPct, ct);

            List<string> files;
            var isMinecraft = layout.IsMinecraft;
            if (isMinecraft)
            {
                files = InstallMinecraftFile(zipPath, fileName, profileDir, layout);
            }
            else
            {
                var kind = ModPackages.Detect(zipPath);
                if (kind == ModPackageKind.Installer)
                {
                    var artifact = ModPackages.StoreInstaller(zipPath, fileName);
                    AppPaths.Log($"Installeur détecté pour {mod.Name} : conservé dans downloads ({artifact.FileName}, {artifact.SizeBytes} octets), aucun lancement automatique.");
                    throw new InstallerDetectedException(artifact);
                }
                if (kind == ModPackageKind.Html)
                {
                    ModPackages.DeleteQuietly(zipPath);
                    throw new ModPackageFormatException(ModPackages.TypeHtml, "Téléchargement invalide : page HTML reçue au lieu d'un mod (type détecté : HTML).", "invalid");
                }
                if (kind == ModPackageKind.Empty)
                {
                    ModPackages.DeleteQuietly(zipPath);
                    throw new ModPackageFormatException(ModPackages.TypeEmpty, "Téléchargement invalide : fichier vide (type détecté : VIDE).", "invalid");
                }
                if (kind == ModPackageKind.Unknown)
                {
                    ModPackages.DeleteQuietly(zipPath);
                    throw new ModPackageFormatException(ModPackages.TypeUnknown, "Mod téléchargé mais format non pris en charge / archive invalide (type détecté : INCONNU).");
                }
                try
                {
                    files = ExtractPackage(zipPath, kind, profileDir, layout, flatDirName: mod.Name);
                }
                catch (ModPackageFormatException)
                {
                    ModPackages.DeleteQuietly(zipPath);
                    throw;
                }
                if (files.Count == 0)
                    throw new ModPackageFormatException(ModPackages.TypeLabel(kind),
                        $"Mod téléchargé mais format non pris en charge / archive invalide (type détecté : {ModPackages.TypeLabel(kind)}). Aucun fichier installable dans {mod.Name} {ver.Version} (structure inattendue).");
            }

            if (files.Count == 0)
                throw new InvalidOperationException($"Aucun fichier installable dans {mod.Name} {ver.Version} (structure inattendue).");

            mods = InstalledStore.Load(profileDir);
            mods.Add(new InstalledMod
            {
                Namespace = source.Id == "thunderstore" ? mod.Author : source.Id,
                Name = mod.Name,
                FullName = mod.Id,
                ProjectId = mod.Id,
                VersionNumber = ver.Version,
                Source = source.Id,
                DownloadUrl = isNexus ? "" : ver.DownloadUrl,
                FileId = ver.FileId ?? "",
                Author = mod.Author ?? "",
                PageUrl = mod.PageUrl ?? "",
                Dependencies = ver.Dependencies.ToList(),
                Files = files,
                Enabled = true,
                InstalledAt = DateTime.Now
            });
            InstalledStore.Save(profileDir, mods);
            AppPaths.Log($"Installe : {mod.Name} {ver.Version} ({source.Id}, {files.Count} fichiers)");
        }
        catch (Exception ex) when (isNexus && nexusBackup != null)
        {
            try
            {
                var rollbackSettings = new AppSettings { Games = new List<GameConfig> { game }, LastGameKey = game.Key };
                var restored = TrashStore.Restore(nexusBackup, rollbackSettings);
                AppPaths.Log($"Rollback Nexus : {existing?.Name} {existing?.VersionNumber} restaure ({ex.Message})");
                if (restored.Mod == null) AppPaths.Log("Rollback Nexus : entree installee non retrouvee dans la corbeille.");
            }
            catch (Exception rex) { AppPaths.Log("Rollback Nexus impossible : " + rex.Message); }
            throw;
        }

        if (injectGameDir && layout.InjectsGameDir && Loaders.IsLoaderPackage(mod))
        {
            try { InjectionManager.EnsureDoorstop(game, profileDir, layout); }
            catch (Exception ex) { AppPaths.Log("Injection loader impossible : " + ex.Message); }
        }
    }

    private static List<string> InstallMinecraftFile(string downloadedPath, string fileName, string profileDir, LoaderLayout layout)
    {
        var safe = HttpDownloader.SafeFileName(string.IsNullOrWhiteSpace(fileName) ? Path.GetFileName(downloadedPath) : fileName);
        var ext = Path.GetExtension(safe).ToLowerInvariant();
        if (ext == ".zip")
        {
            try
            {
                var entries = TopLevelZipEntries(downloadedPath);
                var looksLikeArchive = entries.Any(e =>
                {
                    var first = e.Replace('\\', '/').Split('/')[0];
                    return first.Equals("mods", StringComparison.OrdinalIgnoreCase) || first.Equals("config", StringComparison.OrdinalIgnoreCase)
                        || first.Equals("resourcepacks", StringComparison.OrdinalIgnoreCase) || first.Equals("shaderpacks", StringComparison.OrdinalIgnoreCase);
                });
                if (looksLikeArchive)
                {
                    var extracted = ExtractZip(downloadedPath, profileDir, layout);
                    if (extracted.Count > 0) return extracted;
                }
            }
            catch (InvalidOperationException) { throw; }
            catch { }
        }

        var rel = Path.Combine(layout.PluginDir, safe);
        var dest = Full(profileDir, rel);
        if (!Inside(profileDir, dest)) throw new InvalidOperationException("Chemin hors du profil : " + rel);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(downloadedPath, dest, true);
        return new List<string> { rel };
    }

    public static void Uninstall(string profileDir, InstalledMod mod)
    {
        var mods = InstalledStore.Load(profileDir);
        bool IsTarget(InstalledMod m) => m.Source.Equals(mod.Source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(mod.EffectiveProjectId, StringComparison.OrdinalIgnoreCase);
        var others = mods.Where(m => !IsTarget(m)).ToList();
        var shared = new HashSet<string>(others.SelectMany(m => m.Files).Select(r => SafeRelative(r) ?? r), StringComparer.OrdinalIgnoreCase);
        var disabledRoot = Path.Combine(profileDir, DisabledDir);

        foreach (var raw in mod.Files)
        {
            var rel = SafeRelative(raw);
            if (rel == null) { AppPaths.Log("Desinstallation : chemin refuse " + raw); continue; }
            if (shared.Contains(rel)) continue;
            var active = Full(profileDir, rel);
            var parked = Full(disabledRoot, rel);
            if (!Inside(profileDir, active) || !Inside(disabledRoot, parked)) { AppPaths.Log("Desinstallation : chemin hors profil " + raw); continue; }
            foreach (var candidate in new[] { active, parked })
            {
                try { if (File.Exists(candidate)) File.Delete(candidate); } catch (Exception ex) { AppPaths.Log("Suppression impossible " + candidate + " : " + ex.Message); }
            }
        }
        PruneEmptyDirs(profileDir);
        PruneEmptyDirs(disabledRoot);

        mods.RemoveAll(IsTarget);
        InstalledStore.Save(profileDir, mods);
        AppPaths.Log($"Desinstalle : {mod.Name} {mod.VersionNumber} ({mod.Source})");
    }

    public static void SetEnabled(string profileDir, InstalledMod mod, bool enabled)
    {
        if (mod.Enabled == enabled) return;
        var mods = InstalledStore.Load(profileDir);
        bool IsTarget(InstalledMod m) => m.Source.Equals(mod.Source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(mod.EffectiveProjectId, StringComparison.OrdinalIgnoreCase);
        var others = mods.Where(m => !IsTarget(m)).ToList();
        var shared = new HashSet<string>(others.SelectMany(m => m.Files).Select(r => SafeRelative(r) ?? r), StringComparer.OrdinalIgnoreCase);
        var disabledRoot = Path.Combine(profileDir, DisabledDir);

        foreach (var raw in mod.Files)
        {
            var rel = SafeRelative(raw);
            if (rel == null) { AppPaths.Log("Activation/desactivation : chemin refuse " + raw); continue; }
            if (shared.Contains(rel)) continue;
            var active = Full(profileDir, rel);
            var parked = Full(disabledRoot, rel);
            if (!Inside(profileDir, active) || !Inside(disabledRoot, parked)) { AppPaths.Log("Activation/desactivation : chemin hors profil " + raw); continue; }
            if (enabled && File.Exists(parked))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(active)!);
                File.Move(parked, active, true);
            }
            else if (!enabled && File.Exists(active))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(parked)!);
                File.Move(active, parked, true);
            }
        }
        if (enabled) PruneEmptyDirs(disabledRoot);

        mod.Enabled = enabled;
        var stored = mods.FirstOrDefault(IsTarget);
        if (stored != null) stored.Enabled = enabled;
        InstalledStore.Save(profileDir, mods);
    }

    /// <summary>Desactive l'entree installee a l'index donne (cible les doublons d'identifiant sans ambiguite).</summary>
    public static bool DisableAt(string profileDir, int index)
    {
        var mods = InstalledStore.Load(profileDir);
        if (index < 0 || index >= mods.Count) return false;
        var mod = mods[index];
        if (!mod.Enabled) return false;
        var others = mods.Where((_, i) => i != index).ToList();
        var shared = new HashSet<string>(others.SelectMany(m => m.Files).Select(r => SafeRelative(r) ?? r), StringComparer.OrdinalIgnoreCase);
        var disabledRoot = Path.Combine(profileDir, DisabledDir);
        foreach (var raw in mod.Files)
        {
            var rel = SafeRelative(raw);
            if (rel == null) { AppPaths.Log("Desactivation : chemin refuse " + raw); continue; }
            if (shared.Contains(rel)) continue;
            var active = Full(profileDir, rel);
            var parked = Full(disabledRoot, rel);
            if (!Inside(profileDir, active) || !Inside(disabledRoot, parked)) { AppPaths.Log("Desactivation : chemin hors profil " + raw); continue; }
            if (!File.Exists(active)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(parked)!);
            File.Move(active, parked, true);
        }
        mods[index].Enabled = false;
        InstalledStore.Save(profileDir, mods);
        AppPaths.Log($"Desactive : {mod.Name} {mod.VersionNumber} ({mod.Source})");
        return true;
    }

    private static void PruneEmptyDirs(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try { if (!Directory.Exists(dir)) continue; if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        }
    }

    public static InstalledMod ImportLocal(string profileDir, string path, LoaderLayout? layout = null, IProgress<string>? progress = null)
    {
        layout ??= Loaders.BepInExIL2CPP;
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Fichier introuvable", path);
        var name = Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/'));
        if (Directory.Exists(path)) name = new DirectoryInfo(path).Name;
        var fullName = "local-" + name;
        if (File.Exists(path) && (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".7z", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".rar", StringComparison.OrdinalIgnoreCase))
            && ModPackages.Detect(path) == ModPackageKind.Installer)
            throw new InvalidOperationException("Les exécutables (.exe) ne sont jamais lancés ni importés.");

        var mods = InstalledStore.Load(profileDir);
        var existing = mods.FirstOrDefault(m => m.Source == "local" && m.FullName.Equals(fullName, StringComparison.OrdinalIgnoreCase));
        if (existing != null) Uninstall(profileDir, existing);

        var files = new List<string>();
        if (File.Exists(path) && Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            var entries = TopLevelZipEntries(path);
            if (layout.IsMinecraft)
            {
                bool hasLayout = entries.Any(e => layout.IsAllowed(e));
                if (hasLayout)
                {
                    files = ExtractZip(path, profileDir, layout);
                }
                else
                {
                    using var zip = ZipFile.OpenRead(path);
                    foreach (var e in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(e.Name)) continue;
                        if (!e.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && !e.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                        var safeName = HttpDownloader.SafeFileName(e.Name);
                        var rel = Path.Combine(layout.PluginDir, safeName);
                        var dest = Full(profileDir, rel);
                        if (!Inside(profileDir, dest)) throw new InvalidOperationException("Chemin hors du profil : " + rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        CopyEntryLimited(e, dest, MaxZipTotalBytes);
                        files.Add(rel);
                    }
                    if (files.Count == 0) throw new InvalidOperationException("Archive sans .jar ni dossier mods/config.");
                }
            }
            else
            {
                var hasBepInEx = layout.IsBepInEx && entries.Any(e => e.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase));
                if (hasBepInEx || entries.Any(e => layout.IsAllowed(e)))
                {
                    files = ExtractZip(path, profileDir, layout, flatDirName: name);
                }
                else
                {
                    using var zip = ZipFile.OpenRead(path);
                    var dlls = zip.Entries.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (dlls.Count == 0) throw new InvalidOperationException("Archive sans DLL ni dossier BepInEx.");
                    foreach (var e in dlls)
                    {
                        var fileName = Path.GetFileName(e.Name);
                        var rel = Path.Combine(layout.FlatDir(name), fileName);
                        var dest = Full(profileDir, rel);
                        if (!Inside(profileDir, dest)) throw new InvalidOperationException("Chemin hors du profil : " + rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        CopyEntryLimited(e, dest, MaxZipTotalBytes);
                        files.Add(rel);
                    }
                }
            }
        }
        else if (File.Exists(path) && (Path.GetExtension(path).Equals(".7z", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".rar", StringComparison.OrdinalIgnoreCase)))
        {
            var kind = ModPackages.Detect(path);
            if (kind == ModPackageKind.Installer)
                throw new InvalidOperationException("Les exécutables (.exe) ne sont jamais lancés ni importés.");
            if (kind is not (ModPackageKind.Zip or ModPackageKind.SevenZip or ModPackageKind.Rar))
                throw new InvalidOperationException("Archive invalide ou illisible (formats acceptés : ZIP, 7z, RAR).");
            var label = ModPackages.TypeLabel(kind);
            List<string> entryNames;
            try { entryNames = ArchiveEntryNames(path); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                throw new ModPackageFormatException(label, $"Archive {label} illisible ou corrompue.");
            }
            if (layout.IsMinecraft)
            {
                if (entryNames.Any(e => layout.IsAllowed(e)))
                    files = ExtractPackage(path, kind, profileDir, layout);
                else
                    files = CopyArchiveFilesByName(path, profileDir, layout.PluginDir, new[] { ".jar", ".zip" },
                        $"Archive {label} sans .jar ni dossier mods/config.");
            }
            else
            {
                bool hasBepInEx = entryNames.Any(e => e.StartsWith("BepInEx\\", StringComparison.OrdinalIgnoreCase));
                if (hasBepInEx || entryNames.Any(e => layout.IsAllowed(e)))
                    files = ExtractPackage(path, kind, profileDir, layout, flatDirName: name);
                else
                    files = CopyArchiveFilesByName(path, profileDir, layout.FlatDir(name), new[] { ".dll" },
                        $"Archive {label} sans DLL ni dossier BepInEx.");
            }
        }
        else if (File.Exists(path) && (Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase) || (layout.IsMinecraft && Path.GetExtension(path).Equals(".jar", StringComparison.OrdinalIgnoreCase))))
        {
            var rel = layout.IsMinecraft ? Path.Combine(layout.PluginDir, HttpDownloader.SafeFileName(Path.GetFileName(path))) : Path.Combine(layout.FlatDir(name), Path.GetFileName(path));
            var dest = Full(profileDir, rel);
            if (!Inside(profileDir, dest)) throw new InvalidOperationException("Chemin hors du profil : " + rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(path, dest, true);
            files.Add(rel);
        }
        else if (Directory.Exists(path))
        {
            foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                var relFrom = Path.GetRelativePath(path, file);
                var rel = layout.IsAllowed(relFrom) ? relFrom : Path.Combine(layout.FlatDir(name), relFrom);
                var dest = Full(profileDir, rel);
                if (!Inside(profileDir, dest)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, true);
                files.Add(rel);
            }
        }
        else if (File.Exists(path) && Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Les exécutables (.exe) ne sont jamais lancés ni importés. Utilise l'archive du mod (ZIP, 7z, RAR) ou sa DLL.");
        else throw new InvalidOperationException("Format non pris en charge (formats acceptés : .zip, .7z, .rar, .dll, dossier" + (layout.IsMinecraft ? ", .jar" : "") + "). Les exécutables (.exe) ne sont jamais lancés.");

        var mod = new InstalledMod
        {
            Namespace = "local",
            Name = name,
            FullName = fullName,
            ProjectId = fullName,
            VersionNumber = "local",
            Source = "local",
            Files = files,
            Enabled = true,
            InstalledAt = DateTime.Now
        };
        mods = InstalledStore.Load(profileDir);
        mods.Add(mod);
        InstalledStore.Save(profileDir, mods);
        AppPaths.Log($"Import local : {name} ({files.Count} fichiers)");
        return mod;
    }

    public static CatalogVersion? LatestFor(List<CatalogMod>? catalog, InstalledMod mod) =>
        catalog?.FirstOrDefault(m => m.SourceId.Equals(mod.Source, StringComparison.OrdinalIgnoreCase) && m.Id.Equals(mod.EffectiveProjectId, StringComparison.OrdinalIgnoreCase))?.Latest;

    public static void ExportProfile(string profileDir, string zipFile)
    {
        if (File.Exists(zipFile)) File.Delete(zipFile);
        ZipFile.CreateFromDirectory(profileDir, zipFile, CompressionLevel.Optimal, includeBaseDirectory: true);
    }

    private static void ValidateInstalledManifest(string profileRoot, string manifestPath)
    {
        if (!File.Exists(manifestPath)) return;
        List<InstalledMod>? list;
        try
        {
            list = JsonSerializer.Deserialize<List<InstalledMod>>(File.ReadAllText(manifestPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("installed.json illisible : " + ex.Message);
        }
        if (list == null) return;
        var disabledRoot = Path.Combine(profileRoot, DisabledDir);
        foreach (var mod in list)
        {
            if (mod.Files == null) continue;
            foreach (var raw in mod.Files)
            {
                var rel = SafeRelative(raw);
                if (rel == null) throw new InvalidOperationException("installed.json refuse : chemin invalide (" + raw + ").");
                if (!Inside(profileRoot, Full(profileRoot, rel)) || !Inside(disabledRoot, Full(disabledRoot, rel)))
                    throw new InvalidOperationException("installed.json refuse : chemin hors du profil (" + raw + ").");
            }
        }
    }

    public static void ImportProfile(string zipFile, string targetProfileDir)
    {
        Directory.CreateDirectory(targetProfileDir);
        using var zip = ZipFile.OpenRead(zipFile);
        CheckArchiveLimits(zip);

        // Determine si le zip contient un dossier racine unique
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        var nonEmpty = names.Where(n => n.Length > 0).ToList();
        var tops = nonEmpty.Where(n => n.Contains('/')).Select(n => n.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var stripTop = tops.Count == 1 && nonEmpty.All(n => n.Contains('/')) && !nonEmpty.Any(n => n.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase) || n.StartsWith("mods/", StringComparison.OrdinalIgnoreCase));
        var temp = Path.Combine(Path.GetTempPath(), "kiwihub-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            long totalActual = 0;
            foreach (var e in zip.Entries)
            {
                if (string.IsNullOrEmpty(e.Name)) continue;
                var n = e.FullName.Replace('\\', '/');
                if (stripTop) n = n[(n.IndexOf('/') + 1)..];
                var rel = SafeRelative(n);
                if (rel == null) throw new InvalidOperationException("Archive dangereuse : " + e.FullName);
                var dest = Full(temp, rel);
                if (!Inside(temp, dest)) throw new InvalidOperationException("Chemin hors cible : " + rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                totalActual += CopyEntryLimited(e, dest, MaxZipTotalBytes - totalActual);
            }
            ValidateInstalledManifest(temp, Path.Combine(temp, "installed.json"));
            foreach (var file in Directory.GetFiles(temp, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(temp, file);
                var dest = Full(targetProfileDir, rel);
                if (!Inside(targetProfileDir, dest)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, true);
            }
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }
}
