using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace KiwiHub;

public sealed class InjectionEntry
{
    public string Path { get; set; } = "";
    public string Kind { get; set; } = "file"; // file | junction
    public bool Existed { get; set; }
    public bool Written { get; set; } = true;
    public string? BackupRel { get; set; }
}

public sealed class InjectionManifest
{
    public string GameKey { get; set; } = "";
    public string GameDir { get; set; } = "";
    public string BackupDir { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<InjectionEntry> Entries { get; set; } = new();
}

/// <summary>
/// Injection Doorstop dans le dossier du jeu avec sauvegarde automatique, manifeste et retrait/restauration.
/// Aucune ecriture n'a lieu sans sauvegarde prealable des fichiers existants qui seraient modifies.
/// Les fichiers existants differents hors BepInEx\core (Doorstop deja installe) sont conserves tels quels.
/// </summary>
public static class InjectionManager
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string BackupRoot(GameConfig game) => Path.Combine(AppPaths.Root, "backups", HttpDownloader.SafeFileName(game.Key));
    public static string ManifestFile(GameConfig game) => Path.Combine(BackupRoot(game), "injection.json");

    public static InjectionManifest? LoadManifest(GameConfig game)
    {
        try
        {
            var file = ManifestFile(game);
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<InjectionManifest>(File.ReadAllText(file, Encoding.UTF8));
        }
        catch (Exception ex) { AppPaths.Log("Manifeste injection illisible : " + ex.Message); return null; }
    }

    private static bool Inside(string root, string path)
    {
        var r = Path.GetFullPath(root).TrimEnd('\\') + '\\';
        return Path.GetFullPath(path).StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return false; }
    }

    private static void DeleteJunction(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return;
            if (IsReparsePoint(path)) Directory.Delete(path, false);
        }
        catch (Exception ex) { AppPaths.Log("Suppression jonction impossible (" + path + ") : " + ex.Message); }
    }

    private static void PruneEmptyParents(string gameDir, string filePath)
    {
        try
        {
            var root = Path.GetFullPath(gameDir).TrimEnd('\\');
            var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            while (!string.IsNullOrEmpty(dir) && dir.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) && Directory.Exists(dir))
            {
                if (Directory.EnumerateFileSystemEntries(dir).Any()) break;
                Directory.Delete(dir, false);
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch { }
    }

    private static bool CreateJunction(string link, string target)
    {
        try
        {
            if (Directory.Exists(link) && !IsReparsePoint(link)) return false;
            if (IsReparsePoint(link)) Directory.Delete(link, false);
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{link}\" \"{target}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            p.WaitForExit(10000);
            return p.ExitCode == 0 && Directory.Exists(link) && IsReparsePoint(link);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Jonction impossible (" + link + ") : " + ex.Message);
            return false;
        }
    }

    private static bool FilesEqual(string a, string b)
    {
        try
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            using var sa = File.OpenRead(a);
            using var sb = File.OpenRead(b);
            var ba = new byte[81920];
            var bb = new byte[81920];
            while (true)
            {
                int na = sa.ReadAtLeast(ba, ba.Length, false);
                int nb = sb.ReadAtLeast(bb, bb.Length, false);
                if (na != nb) return false;
                if (na == 0) return true;
                if (!ba.AsSpan(0, na).SequenceEqual(bb.AsSpan(0, nb))) return false;
            }
        }
        catch { return false; }
    }

    /// <summary>Copie les fichiers Doorstop du profil vers le jeu, apres sauvegarde et retrait de l'injection precedente.</summary>
    public static bool EnsureDoorstop(GameConfig game, string profileDir, LoaderLayout layout)
    {
        if (!layout.InjectsGameDir || layout.DoorstopFiles.Length == 0) return false;
        var gameDir = Path.GetDirectoryName(game.Exe);
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            AppPaths.Log("Injection ignoree : dossier du jeu introuvable pour " + game.Key);
            return false;
        }

        // 1) Fichiers a copier depuis le profil
        var targets = new List<(string Rel, string Source)>();
        foreach (var item in layout.DoorstopFiles)
        {
            var src = Path.Combine(profileDir, item);
            if (Directory.Exists(src))
            {
                foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.Combine(item, Path.GetRelativePath(src, file));
                    targets.Add((rel, file));
                }
            }
            else if (File.Exists(src))
            {
                targets.Add((item, src));
            }
        }
        if (targets.Count == 0)
        {
            AppPaths.Log("Injection ignoree : aucun fichier Doorstop dans le profil " + profileDir);
            return false;
        }

        // 2) Jonctions de dossiers pour BepInEx 5 Mono (plugins/config/patchers du profil)
        var junctions = new List<(string Rel, string Target)>();
        if (layout.Id == Loaders.BepInExMono.Id)
        {
            foreach (var sub in new[] { "plugins", "config", "patchers" })
            {
                var srcDir = Path.Combine(profileDir, "BepInEx", sub);
                try { Directory.CreateDirectory(srcDir); } catch { }
                if (Directory.Exists(srcDir)) junctions.Add((Path.Combine("BepInEx", sub), srcDir));
            }
        }

        var prev = LoadManifest(game);
        var prevByPath = (prev?.Entries ?? new List<InjectionEntry>()).GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);

        var newFilePaths = new HashSet<string>(targets.Select(t => t.Rel), StringComparer.OrdinalIgnoreCase);
        var newJunctionPaths = new HashSet<string>(junctions.Select(j => j.Rel), StringComparer.OrdinalIgnoreCase);

        // 3) Retirer / restaurer ce qui n'est plus injecte
        foreach (var old in prev?.Entries ?? new List<InjectionEntry>())
        {
            bool keep = old.Kind == "junction" ? newJunctionPaths.Contains(old.Path) : newFilePaths.Contains(old.Path);
            if (keep) continue;
            var target = Path.Combine(gameDir, old.Path);
            if (!Inside(gameDir, target)) continue;
            if (old.Kind == "junction")
            {
                if (!old.Existed) { DeleteJunction(target); PruneEmptyParents(gameDir, target); }
            }
            else if (old.Written)
            {
                if (old.Existed) RestoreFile(game, old, target);
                else
                {
                    try { if (File.Exists(target)) File.Delete(target); } catch (Exception ex) { AppPaths.Log("Retrait injection impossible (" + old.Path + ") : " + ex.Message); }
                    PruneEmptyParents(gameDir, target);
                }
            }
        }

        // 4) Decision d'ecriture + sauvegarde des fichiers existants qui vont etre modifies
        string? newBackupName = null;
        string backupRoot = BackupRoot(game);
        var entries = new List<InjectionEntry>();
        var entryByRel = new Dictionary<string, InjectionEntry>(StringComparer.OrdinalIgnoreCase);
        var toCopy = new List<(string Rel, string Source)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rel, src) in targets)
        {
            if (!seen.Add(rel)) continue;
            var target = Path.Combine(gameDir, rel);
            if (!Inside(gameDir, target)) continue;

            InjectionEntry entry;
            if (prevByPath.TryGetValue(rel, out var old) && old.Kind == "file")
            {
                entry = new InjectionEntry { Path = rel, Kind = "file", Existed = old.Existed, Written = old.Written, BackupRel = old.BackupRel };
                if (old.Written) toCopy.Add((rel, src));
            }
            else if (File.Exists(target))
            {
                bool identical = FilesEqual(target, src);
                // Fichiers du loader (coeur BepInEx + fichiers Doorstop a la racine) : remplaces avec sauvegarde,
                // pour qu'une reparation aboutisse a une injection reellement fonctionnelle.
                bool isCore = rel.StartsWith(Path.Combine("BepInEx", "core") + "\\", StringComparison.OrdinalIgnoreCase)
                    || rel.Equals("doorstop_config.ini", StringComparison.OrdinalIgnoreCase)
                    || rel.Equals(".doorstop_version", StringComparison.OrdinalIgnoreCase)
                    || rel.Equals("winhttp.dll", StringComparison.OrdinalIgnoreCase);
                if (identical)
                {
                    entry = new InjectionEntry { Path = rel, Kind = "file", Existed = true, Written = false };
                }
                else if (isCore)
                {
                    newBackupName ??= DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    var backupRel = Path.Combine(newBackupName, rel);
                    var backupPath = Path.Combine(backupRoot, backupRel);
                    Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                    File.Copy(target, backupPath, true);
                    entry = new InjectionEntry { Path = rel, Kind = "file", Existed = true, Written = true, BackupRel = backupRel };
                    toCopy.Add((rel, src));
                }
                else
                {
                    // Doorstop deja en place et different : on ne l'ecrase pas.
                    AppPaths.Log($"Injection : fichier existant conserve tel quel ({rel})");
                    entry = new InjectionEntry { Path = rel, Kind = "file", Existed = true, Written = false };
                }
            }
            else
            {
                entry = new InjectionEntry { Path = rel, Kind = "file", Existed = false, Written = true };
                toCopy.Add((rel, src));
            }
            entries.Add(entry);
            entryByRel[rel] = entry;
        }

        // 5) Jonctions
        var createdJunctions = new List<(string Rel, string Target)>();
        foreach (var (rel, srcDir) in junctions)
        {
            var link = Path.Combine(gameDir, rel);
            if (!Inside(gameDir, link)) continue;
            if (prevByPath.TryGetValue(rel, out var oldJ) && oldJ.Kind == "junction" && oldJ.Existed)
            {
                entries.Add(new InjectionEntry { Path = rel, Kind = "junction", Existed = true, Written = false });
                continue;
            }
            if (Directory.Exists(link) && !IsReparsePoint(link))
            {
                AppPaths.Log("Jonction ignoree : dossier existant dans le jeu (" + rel + ")");
                continue;
            }
            if (CreateJunction(link, srcDir))
            {
                createdJunctions.Add((rel, srcDir));
                entries.Add(new InjectionEntry { Path = rel, Kind = "junction", Existed = false, Written = true });
            }
        }

        // 6) Ecriture des fichiers (le backup existe deja pour tout fichier ecrase)
        int copied = 0;
        foreach (var (rel, src) in toCopy)
        {
            var target = Path.Combine(gameDir, rel);
            if (!Inside(gameDir, target)) continue;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(src, target, true);
                copied++;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Copie Doorstop impossible (" + rel + ") : " + ex.Message);
            }
        }

        // 7) Manifeste
        var manifest = new InjectionManifest
        {
            GameKey = game.Key,
            GameDir = gameDir,
            BackupDir = newBackupName ?? prev?.BackupDir ?? "",
            CreatedAt = DateTime.Now,
            Entries = entries
        };
        Directory.CreateDirectory(backupRoot);
        var json = JsonSerializer.Serialize(manifest, JsonOpts);
        File.WriteAllText(ManifestFile(game), json, Encoding.UTF8);
        if (manifest.BackupDir.Length > 0)
        {
            var bdir = Path.Combine(backupRoot, manifest.BackupDir);
            Directory.CreateDirectory(bdir);
            File.WriteAllText(Path.Combine(bdir, "manifest.json"), json, Encoding.UTF8);
        }
        AppPaths.Log($"Injection Doorstop {game.Key} : {copied} fichier(s) ecrit(s), {createdJunctions.Count} jonction(s), sauvegarde {(newBackupName != null ? newBackupName : "(aucune modification)")}");
        return true;
    }

    private static void RestoreFile(GameConfig game, InjectionEntry entry, string target)
    {
        if (string.IsNullOrWhiteSpace(entry.BackupRel)) return;
        var backupPath = Path.Combine(BackupRoot(game), entry.BackupRel);
        if (File.Exists(backupPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(backupPath, target, true);
        }
    }

    /// <summary>Retire l'injection et restaure l'etat d'origine du dossier du jeu.</summary>
    public static int RestoreInjection(GameConfig game)
    {
        var manifest = LoadManifest(game);
        if (manifest == null) return 0;
        var gameDir = manifest.GameDir;
        int count = 0;
        foreach (var e in manifest.Entries)
        {
            var target = Path.Combine(gameDir, e.Path);
            if (!Inside(gameDir, target)) continue;
            if (e.Kind == "junction")
            {
                if (!e.Existed) { DeleteJunction(target); PruneEmptyParents(gameDir, target); }
            }
            else if (e.Written)
            {
                if (e.Existed) RestoreFile(game, e, target);
                else
                {
                    try { if (File.Exists(target)) File.Delete(target); } catch (Exception ex) { AppPaths.Log("Retrait injection impossible (" + e.Path + ") : " + ex.Message); }
                    PruneEmptyParents(gameDir, target);
                }
            }
            count++;
        }
        try
        {
            var archive = Path.Combine(BackupRoot(game), $"injection.restored-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(ManifestFile(game), archive, true);
        }
        catch { }
        AppPaths.Log($"Injection retablie pour {game.Key} : {count} element(s)");
        return count;
    }
}
