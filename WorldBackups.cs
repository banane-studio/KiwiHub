using System.IO.Compression;
using System.Text.Json;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// DTOs : sauvegardes de mondes Minecraft
// ---------------------------------------------------------------------------

public sealed class WorldBackupDto
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public long Size { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public sealed class WorldInfoDto
{
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime ModifiedUtc { get; set; }
    public long Size { get; set; }
    public string LastBackupUtc { get; set; } = "";
    public int BackupCount { get; set; }
    public long BackupBytes { get; set; }
    public bool ModifiedSinceBackup { get; set; }
    public List<WorldBackupDto> Backups { get; set; } = new();
}

public sealed class WorldsDto
{
    public string GameKey { get; set; } = "";
    public string Profile { get; set; } = "";
    public string SavesDir { get; set; } = "";
    public string BackupsRoot { get; set; } = "";
    public bool AutoBackup { get; set; }
    public int Keep { get; set; }
    public int MaxMb { get; set; }
    public long BackupBytes { get; set; }
    public List<WorldInfoDto> Worlds { get; set; } = new();
    public string Message { get; set; } = "";
}

public sealed class WorldBackupActionResultDto
{
    public bool Ok { get; set; } = true;
    public string Message { get; set; } = "";
    public int Created { get; set; }
    public int Skipped { get; set; }
    public List<string> Errors { get; set; } = new();
    public WorldsDto Data { get; set; } = new();
}

// ---------------------------------------------------------------------------
// Sauvegardes zip des mondes du profil (saves\<monde>) avec rotation
// ---------------------------------------------------------------------------

public static class WorldBackups
{
    public const int DefaultKeep = 5;
    public const int DefaultMaxMb = 500;

    private static string Safe(string s) => HttpDownloader.SafeFileName(s);

    public static string WorldsRoot(string gameKey) => Path.Combine(AppPaths.Root, "backups", "worlds", Safe(gameKey));

    public static string WorldBackupsDir(string gameKey, string profile, string world) =>
        Path.Combine(WorldsRoot(gameKey), Safe(profile), Safe(world));

    public static long DirSize(string dir)
    {
        try
        {
            long total = 0;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
            }
            return total;
        }
        catch { return 0; }
    }

    private static DateTime MaxModifiedUtc(string worldDir)
    {
        var max = Directory.GetLastWriteTimeUtc(worldDir);
        try
        {
            foreach (var f in Directory.EnumerateFiles(worldDir, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(f).Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var t = File.GetLastWriteTimeUtc(f);
                    if (t > max) max = t;
                }
                catch { }
            }
        }
        catch { }
        return max;
    }

    private static List<FileInfo> ListBackups(string worldBackupDir)
    {
        if (!Directory.Exists(worldBackupDir)) return new List<FileInfo>();
        try
        {
            return new DirectoryInfo(worldBackupDir).GetFiles("*.zip")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch { return new List<FileInfo>(); }
    }

    private static DateTime? LatestBackupUtc(string worldBackupDir)
    {
        var list = ListBackups(worldBackupDir);
        return list.Count > 0 ? list[0].LastWriteTimeUtc : null;
    }

    public static bool IsModifiedSinceBackup(string gameKey, string profile, string worldDir)
    {
        var latest = LatestBackupUtc(WorldBackupsDir(gameKey, profile, Path.GetFileName(worldDir)));
        if (latest == null) return true;
        return MaxModifiedUtc(worldDir) > latest.Value.AddSeconds(1);
    }

    private static void Prune(string worldBackupDir, int keep)
    {
        keep = Math.Clamp(keep, 1, 100);
        var list = ListBackups(worldBackupDir);
        for (int i = keep; i < list.Count; i++)
        {
            try { list[i].Delete(); } catch (Exception ex) { AppPaths.Log("Rotation sauvegarde monde : " + ex.Message); }
        }
    }

    private static string CreateZip(string worldDir, string worldBackupDir, string label = "")
    {
        Directory.CreateDirectory(worldBackupDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + (label.Length > 0 ? "-" + label : "");
        var zipPath = Path.Combine(worldBackupDir, stamp + ".zip");
        int n = 2;
        while (File.Exists(zipPath)) { zipPath = Path.Combine(worldBackupDir, stamp + "-" + n + ".zip"); n++; }
        var part = zipPath + ".part";
        try
        {
            using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
            {
                foreach (var f in Directory.EnumerateFiles(worldDir, "*", SearchOption.AllDirectories))
                {
                    if (Path.GetFileName(f).Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
                    var rel = Path.GetRelativePath(worldDir, f).Replace('\\', '/');
                    try { zip.CreateEntryFromFile(f, rel, CompressionLevel.Fastest); }
                    catch (Exception ex) { AppPaths.Log("Sauvegarde monde : fichier ignoré " + rel + " (" + ex.Message + ")"); }
                }
            }
            File.Move(part, zipPath, true);
            try { File.SetLastWriteTimeUtc(zipPath, DateTime.UtcNow); } catch { }
            return zipPath;
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
        }
    }

    /// <summary>Sauvegarde les mondes du profil (tous ou un seul). onlyModified ignore les mondes inchangés depuis la dernière sauvegarde.</summary>
    public static (int Created, int Skipped, List<string> Errors) BackupWorlds(string gameKey, string profile, string profileDir, int keep, int maxMb, bool onlyModified, string? onlyWorld = null, Action<string>? step = null)
    {
        int created = 0, skipped = 0;
        var errors = new List<string>();
        var saves = Path.Combine(profileDir, "saves");
        if (!Directory.Exists(saves)) return (0, 0, errors);
        foreach (var worldDir in new DirectoryInfo(saves).GetDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(onlyWorld) && !worldDir.Name.Equals(onlyWorld.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var wbDir = WorldBackupsDir(gameKey, profile, worldDir.Name);
            try
            {
                var size = DirSize(worldDir.FullName);
                if (maxMb > 0 && size > maxMb * 1024L * 1024L)
                {
                    skipped++;
                    errors.Add($"{worldDir.Name} : trop volumineux ({size / 1024.0 / 1024.0:0.0} Mo, limite {maxMb} Mo)");
                    continue;
                }
                if (onlyModified && !IsModifiedSinceBackup(gameKey, profile, worldDir.FullName)) { skipped++; continue; }
                step?.Invoke($"Sauvegarde du monde « {worldDir.Name} »…");
                CreateZip(worldDir.FullName, wbDir);
                Prune(wbDir, keep);
                created++;
            }
            catch (Exception ex)
            {
                errors.Add($"{worldDir.Name} : {ex.Message}");
                AppPaths.Log($"Sauvegarde monde {worldDir.Name} : {ex.Message}");
            }
        }
        return (created, skipped, errors);
    }

    private static FileInfo RequireBackup(string gameKey, string profile, string world, string name)
    {
        if (string.IsNullOrWhiteSpace(world) || string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Sauvegarde introuvable.");
        var clean = Path.GetFileName(name);
        if (!clean.Equals(name, StringComparison.OrdinalIgnoreCase) || !clean.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Nom de sauvegarde invalide.");
        var dir = WorldBackupsDir(gameKey, profile, world);
        var info = new FileInfo(Path.Combine(dir, clean));
        if (!info.Exists || !info.DirectoryName!.Equals(Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Sauvegarde introuvable : " + name);
        return info;
    }

    /// <summary>Restaure une sauvegarde : le monde courant est d'abord sauvegardé, puis le zip est extrait dans saves\&lt;monde&gt;.</summary>
    public static string Restore(string gameKey, string profile, string profileDir, string world, string backupName, int keep, Action<string>? step = null)
    {
        var backup = RequireBackup(gameKey, profile, world, backupName);
        var saves = Path.Combine(profileDir, "saves");
        Directory.CreateDirectory(saves);
        var worldDir = Path.Combine(saves, Path.GetFileName(world));
        var wbDir = WorldBackupsDir(gameKey, profile, world);
        if (Directory.Exists(worldDir))
        {
            step?.Invoke("Sauvegarde du monde actuel avant restauration…");
            try { CreateZip(worldDir, wbDir, "avant-restauration"); } catch (Exception ex) { AppPaths.Log("Sauvegarde de sécurité avant restauration : " + ex.Message); }
        }
        step?.Invoke("Restauration du monde « " + world + " »…");
        using var zip = ZipFile.OpenRead(backup.FullName);
        var tmpDir = Path.Combine(saves, ".kiwihub-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            foreach (var e in zip.Entries)
            {
                if (string.IsNullOrEmpty(e.Name) || e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) continue;
                var target = JavaRuntimes.SafeTarget(tmpDir, e.FullName);
                if (target == null) throw new InvalidOperationException("Chemin refusé dans la sauvegarde : " + e.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
            }
            if (Directory.Exists(worldDir)) Directory.Delete(worldDir, true);
            Directory.Move(tmpDir, worldDir);
        }
        catch
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            throw;
        }
        Prune(wbDir, keep);
        AppPaths.Log($"Monde restauré : {profile}/{world} depuis {backupName}");
        return $"Monde « {world} » restauré depuis la sauvegarde du {backup.LastWriteTime:dd/MM/yyyy HH:mm}.";
    }

    public static void DeleteBackup(string gameKey, string profile, string world, string name)
    {
        var info = RequireBackup(gameKey, profile, world, name);
        info.Delete();
        AppPaths.Log($"Sauvegarde de monde supprimée : {profile}/{world}/{name}");
    }

    public static WorldsDto Build(string gameKey, string profile, string profileDir, bool auto, int keep, int maxMb)
    {
        var dto = new WorldsDto
        {
            GameKey = gameKey,
            Profile = profile,
            AutoBackup = auto,
            Keep = keep,
            MaxMb = maxMb,
            SavesDir = Path.Combine(profileDir, "saves"),
            BackupsRoot = Path.Combine(WorldsRoot(gameKey), Safe(profile))
        };
        if (Directory.Exists(dto.SavesDir))
        {
            foreach (var d in new DirectoryInfo(dto.SavesDir).GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc))
            {
                var backups = ListBackups(WorldBackupsDir(gameKey, profile, d.Name));
                var info = new WorldInfoDto
                {
                    Folder = d.Name,
                    Name = d.Name,
                    ModifiedUtc = d.LastWriteTimeUtc,
                    Size = DirSize(d.FullName),
                    Backups = backups.Select(b => new WorldBackupDto { Name = b.Name, World = d.Name, Size = b.Length, CreatedUtc = b.LastWriteTimeUtc }).ToList()
                };
                info.BackupCount = info.Backups.Count;
                info.BackupBytes = info.Backups.Sum(b => b.Size);
                if (backups.Count > 0)
                {
                    info.LastBackupUtc = backups[0].LastWriteTimeUtc.ToString("o");
                    info.ModifiedSinceBackup = MaxModifiedUtc(d.FullName) > backups[0].LastWriteTimeUtc.AddSeconds(1);
                }
                else info.ModifiedSinceBackup = true;
                dto.Worlds.Add(info);
            }
        }
        dto.BackupBytes = dto.Worlds.Sum(w => w.BackupBytes);
        try
        {
            if (Directory.Exists(dto.BackupsRoot))
                dto.BackupBytes = new DirectoryInfo(dto.BackupsRoot).GetFiles("*.zip", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch { }
        if (!Directory.Exists(dto.SavesDir)) dto.Message = "Aucun dossier saves\\ dans ce profil : lance le jeu et crée un monde pour commencer.";
        else if (dto.Worlds.Count == 0) dto.Message = "Aucun monde sauvegardé dans saves\\ pour l'instant.";
        return dto;
    }
}

// ---------------------------------------------------------------------------
// Pont : commandes de sauvegarde des mondes
// ---------------------------------------------------------------------------

public sealed partial class AppBridge
{
    private WorldsDto WorldsDtoFor(GameConfig g, string profile)
    {
        var dir = ProfileManager.Dir(g, profile);
        return WorldBackups.Build(g.Key, profile, dir, _settings.WorldBackups, _settings.WorldBackupKeep, _settings.WorldBackupMaxMb);
    }

    private WorldsDto WorldsBackupsList()
    {
        var g = ActiveGame();
        if (g == null) throw new InvalidOperationException("Aucun jeu sélectionné.");
        if (!g.IsMinecraft) throw new InvalidOperationException("Les sauvegardes de mondes sont réservées à Minecraft.");
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
        return WorldsDtoFor(g, pname);
    }

    private WorldBackupActionResultDto WorldBackupNow(string world)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("Les sauvegardes de mondes sont réservées à Minecraft.");
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
        var dir = ProfileManager.Dir(g, pname);
        var step = new ProgressProxy<string>(s => Event("mcProgress", new { active = true, title = "Sauvegarde des mondes", step = s }));
        (int Created, int Skipped, List<string> Errors) res;
        try { res = WorldBackups.BackupWorlds(g.Key, pname, dir, _settings.WorldBackupKeep, _settings.WorldBackupMaxMb, onlyModified: false, onlyWorld: world, step: step.Report); }
        finally { Event("mcProgress", new { active = false, title = "", step = "" }); }
        var msg = res.Created > 0 ? $"{res.Created} sauvegarde(s) créée(s)." : "Aucune sauvegarde créée.";
        if (res.Errors.Count > 0) msg += " " + string.Join(" | ", res.Errors.Take(3));
        return new WorldBackupActionResultDto { Ok = res.Created > 0 && res.Errors.Count == 0, Message = msg, Created = res.Created, Skipped = res.Skipped, Errors = res.Errors, Data = WorldsDtoFor(g, pname) };
    }

    private WorldBackupActionResultDto WorldBackupRestore(string world, string name)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("Les sauvegardes de mondes sont réservées à Minecraft.");
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
        var dir = ProfileManager.Dir(g, pname);
        var step = new ProgressProxy<string>(s => Event("mcProgress", new { active = true, title = "Restauration du monde", step = s }));
        string msg;
        try { msg = WorldBackups.Restore(g.Key, pname, dir, world, name, _settings.WorldBackupKeep, step.Report); }
        finally { Event("mcProgress", new { active = false, title = "", step = "" }); }
        return new WorldBackupActionResultDto { Ok = true, Message = msg, Data = WorldsDtoFor(g, pname) };
    }

    private WorldBackupActionResultDto WorldBackupDelete(string world, string name)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("Les sauvegardes de mondes sont réservées à Minecraft.");
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
        WorldBackups.DeleteBackup(g.Key, pname, world, name);
        return new WorldBackupActionResultDto { Ok = true, Message = "Sauvegarde supprimée.", Data = WorldsDtoFor(g, pname) };
    }
}
