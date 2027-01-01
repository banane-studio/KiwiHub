using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// DTOs des outils 0.9 (diagnostic, mods detectes, corbeille, stats)
// ---------------------------------------------------------------------------

public sealed class DoctorActionDto
{
    public string Label { get; set; } = "";
    public string Action { get; set; } = "";
}

public sealed class DoctorCheckDto
{
    public string Id { get; set; } = "";
    public string Level { get; set; } = "ok"; // ok | warn | error
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Fix { get; set; } // clean_missing | enable_deps | install_deps
    public List<string> Items { get; set; } = new();
    public List<DoctorActionDto> Actions { get; set; } = new();
}

public sealed class DoctorPayloadDto
{
    public string GameKey { get; set; } = "";
    public string GameName { get; set; } = "";
    public string Profile { get; set; } = "";
    public int Ok { get; set; }
    public int Warn { get; set; }
    public int Error { get; set; }
    public List<DoctorCheckDto> Checks { get; set; } = new();
}

public sealed class DoctorFixResultDto
{
    public List<string> Messages { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public DoctorPayloadDto Doctor { get; set; } = new();
    public AppStateDto State { get; set; } = new();
}

public sealed class LooseModDto
{
    public string FileName { get; set; } = "";
    public string Name { get; set; } = "";
    public string Id { get; set; } = "";
    public string Version { get; set; } = "";
    public string Loader { get; set; } = "";
    public string Authors { get; set; } = "";
    public List<string> Dependencies { get; set; } = new();
    public long Size { get; set; }
}

public sealed class LooseModsPayloadDto
{
    public List<LooseModDto> Mods { get; set; } = new();
    public int TotalJars { get; set; }
    public int Tracked { get; set; }
    public string Dir { get; set; } = "";
}

public sealed class AdoptResultDto
{
    public List<string> Adopted { get; set; } = new();
    public string? Error { get; set; }
    public LooseModsPayloadDto Loose { get; set; } = new();
    public InstalledPayloadDto Installed { get; set; } = new();
}

public sealed class TrashEntryDto
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string GameKey { get; set; } = "";
    public string GameName { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Label { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public long Size { get; set; }
}

public sealed class TrashListDto
{
    public List<TrashEntryDto> Entries { get; set; } = new();
    public long TotalBytes { get; set; }
}

public sealed class TrashModHistoryDto
{
    public string Id { get; set; } = "";
    public string Source { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class TrashRestoreDto
{
    public string Message { get; set; } = "";
    public TrashListDto Trash { get; set; } = new();
    public AppStateDto State { get; set; } = new();
    public InstalledPayloadDto Installed { get; set; } = new();
}

public sealed class StatsDto
{
    public string DataRoot { get; set; } = "";
    public long CacheBytes { get; set; }
    public long CatalogCacheBytes { get; set; }
    public long WebView2Bytes { get; set; }
    public long TrashBytes { get; set; }
    public long BackupsBytes { get; set; }
    public long OldBackupsBytes { get; set; }
    public long ProfilesBytes { get; set; }
    public long LogBytes { get; set; }
    public int TrashCount { get; set; }
    public int OldBackups { get; set; }
    public int Games { get; set; }
    public int Profiles { get; set; }
    public int InstalledMods { get; set; }
}

public sealed class ImportDropResultDto
{
    public List<string> Imported { get; set; } = new();
    public string? Error { get; set; }
    public AppStateDto State { get; set; } = new();
}

// ---------------------------------------------------------------------------
// Corbeille KiwiHub (profils et mods supprimes, restaurables 7 jours)
// ---------------------------------------------------------------------------

public static class TrashStore
{
    public sealed class Entry
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = ""; // profile | mod
        public string GameKey { get; set; } = "";
        public string GameName { get; set; } = "";
        public string Profile { get; set; } = "";
        public string Label { get; set; } = "";
        public DateTime CreatedAtUtc { get; set; }
        public string Zip { get; set; } = "";
        public string Meta { get; set; } = "";
        public long Size { get; set; }
    }

    public static TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);
    private static readonly object Sync = new();

    private static string Dir => Path.Combine(AppPaths.Root, "trash");
    private static string IndexFile => Path.Combine(Dir, "index.json");

    private static List<Entry> LoadRaw()
    {
        try
        {
            if (File.Exists(IndexFile))
                return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(IndexFile), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        }
        catch (Exception ex) { AppPaths.Log("Corbeille : index illisible : " + ex.Message); }
        return new();
    }

    private static void SaveRaw(List<Entry> list)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(IndexFile, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
    }

    private static void Purge(List<Entry> list)
    {
        var cutoff = DateTime.UtcNow - Retention;
        var old = list.Where(e => e.CreatedAtUtc < cutoff).ToList();
        foreach (var e in old)
        {
            try { var z = Path.Combine(Dir, e.Zip); if (File.Exists(z)) File.Delete(z); } catch { }
            list.Remove(e);
        }
    }

    public static List<Entry> List()
    {
        lock (Sync)
        {
            var list = LoadRaw();
            int before = list.Count;
            Purge(list);
            if (list.Count != before) { try { SaveRaw(list); } catch { } }
            return list.OrderByDescending(e => e.CreatedAtUtc).ToList();
        }
    }

    /// <summary>Versions precedentes de mods conservees dans la corbeille pour un jeu et un profil donnes (pour le retour arriere).</summary>
    public static List<(Entry Entry, InstalledMod Mod)> ListModHistory(string gameKey, string profile)
    {
        var result = new List<(Entry, InstalledMod)>();
        foreach (var e in List())
        {
            if (e.Kind != "mod" || !e.GameKey.Equals(gameKey, StringComparison.OrdinalIgnoreCase) || !e.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrWhiteSpace(e.Meta)) continue;
            try
            {
                var mod = JsonSerializer.Deserialize<InstalledMod>(e.Meta, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (mod != null) { mod.Normalize(); result.Add((e, mod)); }
            }
            catch { }
        }
        return result;
    }

    private static Entry? Add(Entry e, List<(string Abs, string Rel)> files, string rootDir)
    {
        if (files.Count == 0) return null;
        Directory.CreateDirectory(Dir);
        var zipPath = Path.Combine(Dir, e.Zip);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (abs, rel) in files)
            {
                var norm = rel.Replace('\\', '/');
                if (!added.Add(norm) || !File.Exists(abs)) continue;
                try { zip.CreateEntryFromFile(abs, norm, CompressionLevel.Optimal); } catch (Exception ex) { AppPaths.Log("Corbeille : " + rel + " : " + ex.Message); }
            }
        }
        e.Size = new FileInfo(zipPath).Length;
        if (e.Size < 100) { try { File.Delete(zipPath); } catch { } return null; }
        lock (Sync)
        {
            var list = LoadRaw();
            Purge(list);
            list.Add(e);
            SaveRaw(list);
        }
        AppPaths.Log($"Corbeille : {e.Kind} « {e.Label} » ({e.Size} octets)");
        return e;
    }

    private static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];

    public static Entry? AddProfile(GameConfig game, string profile, string profileDir)
    {
        try
        {
            if (!Directory.Exists(profileDir)) return null;
            var root = Path.GetFullPath(profileDir);
            var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => (f, Path.GetRelativePath(root, f))).ToList();
            if (files.Count == 0) return null;
            var id = NewId();
            return Add(new Entry { Id = id, Kind = "profile", GameKey = game.Key, GameName = game.Name, Profile = profile, Label = $"Profil « {profile} » — {game.Name}", CreatedAtUtc = DateTime.UtcNow, Zip = id + ".zip" }, files, root);
        }
        catch (Exception ex) { AppPaths.Log("Corbeille profil : " + ex.Message); return null; }
    }

    public static Entry? AddMod(GameConfig game, string profile, string profileDir, InstalledMod mod)
    {
        try
        {
            var files = new List<(string, string)>();
            foreach (var raw in mod.Files)
            {
                var rel = ModManager.SafeRelative(raw);
                if (rel == null) { AppPaths.Log("Corbeille mod : chemin refuse " + raw); continue; }
                var active = Path.Combine(profileDir, rel);
                var parked = Path.Combine(profileDir, ModManager.DisabledDir, rel);
                if (!ModManager.Inside(profileDir, active) || !ModManager.Inside(profileDir, parked)) { AppPaths.Log("Corbeille mod : chemin hors profil " + raw); continue; }
                if (File.Exists(active)) files.Add((active, rel));
                else if (File.Exists(parked)) files.Add((parked, rel));
            }
            if (files.Count == 0) return null;
            var id = NewId();
            return Add(new Entry
            {
                Id = id, Kind = "mod", GameKey = game.Key, GameName = game.Name, Profile = profile,
                Label = $"{mod.Name} {mod.VersionNumber} — {game.Name} / {profile}", CreatedAtUtc = DateTime.UtcNow, Zip = id + ".zip",
                Meta = JsonSerializer.Serialize(mod)
            }, files, profileDir);
        }
        catch (Exception ex) { AppPaths.Log("Corbeille mod : " + ex.Message); return null; }
    }

    private static void ExtractZip(string zipPath, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) continue;
            var dest = JavaRuntimes.SafeTarget(targetDir, entry.FullName);
            if (dest == null) { AppPaths.Log("Corbeille : entree refusee " + entry.FullName); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, true);
        }
    }

    /// <summary>Restaure une entree. Retourne (message, nom de profil restaure pour un profil, mod restaure pour un mod).</summary>
    public static (string Message, string? Profile, InstalledMod? Mod) Restore(Entry e, AppSettings settings)
    {
        var game = settings.Games.FirstOrDefault(g => g.Key == e.GameKey);
        var zipPath = Path.Combine(Dir, e.Zip);
        if (!File.Exists(zipPath)) throw new InvalidOperationException("Archive de la corbeille introuvable.");
        if (e.Kind == "profile")
        {
            if (game == null) throw new InvalidOperationException("Le jeu d'origine n'existe plus dans KiwiHub : impossible de restaurer ce profil.");
            var existing = ProfileManager.List(game);
            var baseName = e.Profile;
            var name = baseName;
            if (existing.Contains(name, StringComparer.OrdinalIgnoreCase) || Directory.Exists(ProfileManager.Dir(game, name))) name = baseName + " (restauré)";
            int i = 2;
            while (existing.Contains(name, StringComparer.OrdinalIgnoreCase) || Directory.Exists(ProfileManager.Dir(game, name)))
            {
                if (ProfileManager.ValidateName(baseName + $" (restauré {i})") == null) name = baseName + $" (restauré {i})";
                i++;
            }
            var target = ProfileManager.Dir(game, name);
            ExtractZip(zipPath, target);
            lock (Sync)
            {
                var list = LoadRaw();
                list.RemoveAll(x => x.Id == e.Id);
                SaveRaw(list);
                try { File.Delete(zipPath); } catch { }
            }
            return ($"Profil « {name} » restauré.", name, null);
        }
        if (game == null) throw new InvalidOperationException("Le jeu d'origine n'existe plus dans KiwiHub : impossible de restaurer ce mod.");
        var profiles = ProfileManager.List(game);
        if (!profiles.Contains(e.Profile)) throw new InvalidOperationException($"Le profil « {e.Profile} » n'existe plus : restaure d'abord le profil ou recrée-le.");
        var dir = ProfileManager.Dir(game, e.Profile);
        var meta = string.IsNullOrWhiteSpace(e.Meta) ? null : JsonSerializer.Deserialize<InstalledMod>(e.Meta, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (meta != null)
        {
            meta.Normalize();
            // Retour a une version precedente : retirer proprement la version actuellement installee avant de reextraire l'ancienne.
            var current = InstalledStore.Load(dir).FirstOrDefault(m => m.Source.Equals(meta.Source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(meta.EffectiveProjectId, StringComparison.OrdinalIgnoreCase));
            if (current != null)
            {
                try { ModManager.Uninstall(dir, current); } catch (Exception ex) { AppPaths.Log("Retour version : desinstallation de la version actuelle : " + ex.Message); }
            }
        }
        ExtractZip(zipPath, dir);
        if (meta != null)
        {
            var mods = InstalledStore.Load(dir);
            mods.RemoveAll(m => m.Source.Equals(meta.Source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(meta.EffectiveProjectId, StringComparison.OrdinalIgnoreCase));
            var restored = new InstalledMod
            {
                Namespace = meta.Namespace, Name = meta.Name, FullName = meta.FullName, ProjectId = meta.ProjectId, VersionNumber = meta.VersionNumber,
                Source = meta.Source, DownloadUrl = meta.DownloadUrl, FileId = meta.FileId ?? "", Author = meta.Author ?? "", PageUrl = meta.PageUrl ?? "",
                Dependencies = meta.Dependencies.ToList(), Files = meta.Files.ToList(),
                Enabled = true, InstalledAt = meta.InstalledAt, Pinned = meta.Pinned
            };
            mods.Add(restored);
            InstalledStore.Save(dir, mods);
            if (!meta.Enabled) ModManager.SetEnabled(dir, restored, false);
        }
        lock (Sync)
        {
            var list = LoadRaw();
            list.RemoveAll(x => x.Id == e.Id);
            SaveRaw(list);
            try { File.Delete(zipPath); } catch { }
        }
        return ($"Mod « {meta?.Name ?? e.Label} » restauré dans le profil « {e.Profile} ».", null, meta);
    }

    public static void Empty()
    {
        lock (Sync)
        {
            var list = LoadRaw();
            foreach (var e in list) { try { var z = Path.Combine(Dir, e.Zip); if (File.Exists(z)) File.Delete(z); } catch { } }
            SaveRaw(new List<Entry>());
        }
    }

    public static long TotalBytes()
    {
        try { return Directory.Exists(Dir) ? Directory.GetFiles(Dir).Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).Sum(f => new FileInfo(f).Length) : 0; }
        catch { return 0; }
    }
}

// ---------------------------------------------------------------------------
// Lecture des metadonnees d'un jar de mod Minecraft (mods.toml, fabric.mod.json, quilt.mod.json, mcmod.info)
// ---------------------------------------------------------------------------

public static class LooseModScanner
{
    public static LooseModDto ParseJar(string jarPath)
    {
        var fileName = Path.GetFileName(jarPath);
        var dto = new LooseModDto { FileName = fileName, Name = "", Version = "", Loader = "", Id = "" };
        try { dto.Size = new FileInfo(jarPath).Length; } catch { }
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            string? Read(string name, int max = 250_000)
            {
                var e = zip.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals(name, StringComparison.OrdinalIgnoreCase));
                if (e == null) return null;
                using var s = e.Open();
                using var ms = new MemoryStream();
                var buf = new byte[8192];
                int n, total = 0;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    total += n;
                    if (total >= max) break;
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }

            var toml = Read("META-INF/mods.toml");
            if (toml != null)
            {
                dto.Loader = toml.Contains("neoforge", StringComparison.OrdinalIgnoreCase) ? "NeoForge" : "Forge";
                var modIds = Regex.Matches(toml, @"(?m)^\s*modId\s*=\s*""([^""]+)""").Select(m => m.Groups[1].Value).ToList();
                dto.Id = modIds.FirstOrDefault() ?? "";
                dto.Name = Regex.Match(toml, @"(?m)^\s*displayName\s*=\s*""([^""]+)""") is { Success: true } dn ? dn.Groups[1].Value : "";
                var ver = Regex.Match(toml, @"(?m)^\s*version\s*=\s*""([^""]+)""");
                dto.Version = ver.Success && !ver.Groups[1].Value.Contains("${") ? ver.Groups[1].Value : "";
                if (dto.Version.Length == 0 && dto.Id.Length > 0)
                {
                    var mv = Regex.Match(toml, @"(?s)\[\[mods\]\].*?modId\s*=\s*""" + Regex.Escape(dto.Id) + @""".*?version\s*=\s*""([^""]+)""");
                    if (mv.Success && !mv.Groups[1].Value.Contains("${")) dto.Version = mv.Groups[1].Value;
                }
                var au = Regex.Match(toml, @"(?m)^\s*authors\s*=\s*""([^""]+)""");
                if (au.Success) dto.Authors = au.Groups[1].Value;
                dto.Dependencies = modIds.Skip(1).Where(x => !x.Equals(dto.Id, StringComparison.OrdinalIgnoreCase) && !IsVanillaDep(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (dto.Dependencies.Count == 0)
                    dto.Dependencies = Regex.Matches(toml, @"(?m)^\s*modId\s*=\s*""([^""]+)""").Select(m => m.Groups[1].Value)
                        .Where(x => !x.Equals(dto.Id, StringComparison.OrdinalIgnoreCase) && !IsVanillaDep(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            else
            {
                var fabric = Read("fabric.mod.json");
                var quilt = Read("quilt.mod.json");
                var legacy = Read("mcmod.info");
                if (fabric != null)
                {
                    dto.Loader = "Fabric";
                    using var doc = JsonDocument.Parse(fabric);
                    var r = doc.RootElement;
                    dto.Id = JStr(r, "id");
                    dto.Name = JStr(r, "name");
                    dto.Version = JStr(r, "version");
                    if (r.TryGetProperty("authors", out var aus) && aus.ValueKind == JsonValueKind.Array)
                    {
                        var names = new List<string>();
                        foreach (var a in aus.EnumerateArray())
                        {
                            if (a.ValueKind == JsonValueKind.String) names.Add(a.GetString() ?? "");
                            else if (a.ValueKind == JsonValueKind.Object) names.Add(JStr(a, "name"));
                        }
                        dto.Authors = string.Join(", ", names.Where(x => x.Length > 0));
                    }
                    if (r.TryGetProperty("depends", out var deps) && deps.ValueKind == JsonValueKind.Object)
                        dto.Dependencies = deps.EnumerateObject().Select(p => p.Name).Where(x => !IsVanillaDep(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }
                else if (quilt != null)
                {
                    dto.Loader = "Quilt";
                    using var doc = JsonDocument.Parse(quilt);
                    var r = doc.RootElement;
                    if (r.TryGetProperty("quilt_loader", out var ql) && ql.ValueKind == JsonValueKind.Object)
                    {
                        dto.Id = JStr(ql, "id");
                        dto.Version = JStr(ql, "version");
                    }
                    if (r.TryGetProperty("metadata", out var md) && md.ValueKind == JsonValueKind.Object) dto.Name = JStr(md, "name");
                }
                else if (legacy != null)
                {
                    dto.Loader = "Forge (legacy)";
                    try
                    {
                        using var doc = JsonDocument.Parse(legacy);
                        var r = doc.RootElement;
                        JsonElement first;
                        if (r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0) first = r[0];
                        else if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("modList", out var ml) && ml.ValueKind == JsonValueKind.Array && ml.GetArrayLength() > 0) first = ml[0];
                        else first = default;
                        if (first.ValueKind == JsonValueKind.Object)
                        {
                            dto.Id = JStr(first, "modid");
                            dto.Name = JStr(first, "name");
                            dto.Version = JStr(first, "version");
                            if (first.TryGetProperty("authorList", out var al) && al.ValueKind == JsonValueKind.Array) dto.Authors = string.Join(", ", al.EnumerateArray().Select(x => x.GetString() ?? ""));
                            else dto.Authors = JStr(first, "authorList");
                            if (first.TryGetProperty("dependencies", out var dl) && dl.ValueKind == JsonValueKind.Array)
                                dto.Dependencies = dl.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0 && !IsVanillaDep(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        }
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex) { AppPaths.Log("Lecture jar " + fileName + " : " + ex.Message); }

        // Replis : nom depuis le fichier, version depuis le nom de fichier
        if (dto.Version.Length == 0 || dto.Version.Contains("${"))
        {
            var m = Regex.Match(fileName, @"(?i)(\d+(?:\.\d+)+[A-Za-z0-9._+-]*)");
            dto.Version = m.Success ? m.Groups[1].Value : "";
        }
        if (dto.Name.Length == 0 || dto.Name.Contains("${"))
        {
            var baseName = Regex.Replace(Path.GetFileNameWithoutExtension(fileName), @"[-_ ]v?\d+(\.\d+)+.*$", "");
            dto.Name = dto.Id.Length > 0 ? dto.Id : (baseName.Length > 0 ? baseName : Path.GetFileNameWithoutExtension(fileName));
        }
        if (dto.Id.Length == 0) dto.Id = Path.GetFileNameWithoutExtension(fileName);
        return dto;
    }

    private static bool IsVanillaDep(string id) => id.Equals("forge", StringComparison.OrdinalIgnoreCase) || id.Equals("neoforge", StringComparison.OrdinalIgnoreCase)
        || id.Equals("minecraft", StringComparison.OrdinalIgnoreCase) || id.Equals("java", StringComparison.OrdinalIgnoreCase) || id.Equals("fabricloader", StringComparison.OrdinalIgnoreCase) || id.StartsWith("fabric-", StringComparison.OrdinalIgnoreCase);

    private static string JStr(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}

// ---------------------------------------------------------------------------
// Outils du pont : diagnostic de profil, mods detectes, corbeille, stats, rapport
// ---------------------------------------------------------------------------

public sealed partial class AppBridge
{
    private static string NormRel(string rel) => rel.Replace('/', '\\').TrimStart('\\').ToLowerInvariant();

    private static bool ModFileMissing(string dir, string raw)
    {
        var rel = ModManager.SafeRelative(raw);
        if (rel == null) { AppPaths.Log("Docteur : chemin refuse " + raw); return true; }
        var active = Path.Combine(dir, rel);
        var parked = Path.Combine(dir, ModManager.DisabledDir, rel);
        if (!ModManager.Inside(dir, active) || !ModManager.Inside(dir, parked)) { AppPaths.Log("Docteur : chemin hors profil " + raw); return true; }
        return !File.Exists(active) && !File.Exists(parked);
    }

    /// <summary>Quand un profil porte des metadonnees (modpack / instance), le jeu suit sa version Minecraft et son loader
    /// (catalogue, Reglages, Diagnostic) ; le lancement utilise aussi ProfileMeta directement.</summary>
    private static void SyncGameFromProfileMeta(GameConfig g, string profileDir)
    {
        if (!g.IsMinecraft || string.IsNullOrWhiteSpace(profileDir)) return;
        var meta = ProfileMeta.Load(profileDir);
        if (meta == null || meta.IsEmpty) return;
        if (!string.IsNullOrWhiteSpace(meta.LaunchVersion)) g.MinecraftLaunchVersion = meta.LaunchVersion.Trim();
        if (!string.IsNullOrWhiteSpace(meta.McVersion)) g.MinecraftVersion = meta.McVersion.Trim();
        if (!string.IsNullOrWhiteSpace(meta.Loader)) g.MinecraftLoader = meta.Loader.Trim();
    }

    // -----------------------------------------------------------------------
    // Verrouillage (pin) et installation d'une version precise
    // -----------------------------------------------------------------------

    private InstalledPayloadDto SetPinned(JsonElement a)
    {
        var g = NeedGame();
        var dir = NeedProfileDir(g);
        bool pinned = ArgBool(a, "pinned");
        var mods = InstalledStore.Load(dir);
        int n = 0;
        foreach (var (source, projectId) in ArgModKeys(a, "mods"))
        {
            var mod = mods.FirstOrDefault(m => m.Source.Equals(source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(projectId, StringComparison.OrdinalIgnoreCase));
            if (mod == null) continue;
            mod.Pinned = pinned;
            n++;
        }
        InstalledStore.Save(dir, mods);
        AppPaths.Log($"{(pinned ? "Verrouille" : "Deverrouille")} : {n} mod(s) dans {Path.GetFileName(dir)}");
        return BuildInstalled();
    }

    private async Task<InstallResultDto> InstallVersionAsync(GameConfig game, string sourceId, string modId, string version)
    {
        var source = ModSources.Get(sourceId) ?? throw new InvalidOperationException("Source de mods inconnue.");
        var profileDir = EnsureProfileDir(game);
        List<CatalogMod> catalog;
        lock (_sync)
        {
            catalog = _catalogResult != null && _catalogGameKey == game.Key && _catalogSourceId == source.Id ? _catalogResult.Mods : new List<CatalogMod>();
        }
        var mod = catalog.FirstOrDefault(x => x.Id.Equals(modId, StringComparison.OrdinalIgnoreCase)) ?? await source.GetModAsync(game, modId) ?? throw new InvalidOperationException("Mod introuvable : " + modId);
        if (mod.Versions.Count == 0) { try { await source.GetVersionsAsync(game, mod); } catch (Exception ex) { AppPaths.Log($"Versions {mod.Id} : {ex.Message}"); } }
        var ver = mod.Versions.FirstOrDefault(v => v.Version.Equals(version, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException($"Version « {version} » introuvable pour {mod.Name}.");
        var compat = source.CompatibilityError(game, mod, ver);
        if (compat != null) throw new InvalidOperationException(compat);
        double pct = 0;
        var title = $"Installation de {mod.Name} {ver.Version}";
        var step = new ProgressProxy<string>(s => Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = mod.Name, Step = s, Percent = pct * 100 }));
        var percent = new ProgressProxy<double>(p =>
        {
            pct = p <= 0 ? 0 : Math.Min(1, p);
            Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = mod.Name, Step = "Téléchargement…", Percent = pct * 100 });
        });
        Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = mod.Name, Step = "Préparation…", Percent = 0 });
        var installed = new List<string>();
        var errors = new List<string>();
        try
        {
            var done = await ModManager.InstallAsync(game, profileDir, source, catalog, mod, step, default, percent, knownPackageVersion: ver);
            installed.AddRange(done);
        }
        catch (Exception ex)
        {
            errors.Add($"{mod.Name} : {ex.Message}");
            AppPaths.Log("Installation version " + mod.Id + " " + ver.Version + " : " + ex);
        }
        return new InstallResultDto { Installed = installed, Errors = errors, State = BuildState() };
    }

    // -----------------------------------------------------------------------
    // Diagnostic de profil (Mod Doctor)
    // -----------------------------------------------------------------------

    private sealed class DepIssues
    {
        public List<(IModSource Src, string Id, string Label)> Missing { get; } = new();
        public List<InstalledMod> Disabled { get; } = new();
        public Dictionary<string, List<CatalogMod>> Catalogs { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private DepIssues FindDepIssues(GameConfig game, string dir, List<InstalledMod> mods)
    {
        var issues = new DepIssues();
        foreach (var m in mods.Where(x => x.Enabled))
        {
            if (m.Dependencies.Count == 0) continue;
            var src = ModSources.Get(m.Source);
            if (src == null || !src.Supports(game)) continue;
            if (!issues.Catalogs.TryGetValue(src.Id, out var cat))
            {
                lock (_sync) { cat = _catalogResult != null && _catalogGameKey == game.Key && _catalogSourceId == src.Id ? _catalogResult.Mods : new List<CatalogMod>(); }
                issues.Catalogs[src.Id] = cat;
            }
            foreach (var raw in m.Dependencies)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string depId = raw;
                try { depId = src.ResolveDependencyId(cat, raw) ?? raw; } catch { }
                bool IsDep(InstalledMod i) => i.Source.Equals(m.Source, StringComparison.OrdinalIgnoreCase)
                    && (i.EffectiveProjectId.Equals(depId, StringComparison.OrdinalIgnoreCase)
                        || (m.Source.Equals("thunderstore", StringComparison.OrdinalIgnoreCase) && raw.StartsWith(i.EffectiveProjectId + "-", StringComparison.OrdinalIgnoreCase)));
                var inst = mods.FirstOrDefault(IsDep);
                if (inst == null)
                {
                    if (!issues.Missing.Any(x => x.Src.Id == src.Id && x.Id.Equals(depId, StringComparison.OrdinalIgnoreCase)))
                        issues.Missing.Add((src, depId, $"{m.Name} → {depId}"));
                }
                else if (!inst.Enabled && !issues.Disabled.Contains(inst)) issues.Disabled.Add(inst);
            }
        }
        return issues;
    }

    private async Task<DoctorPayloadDto> DoctorAsync()
    {
        var g = NeedGame();
        var pname = ActiveProfileName(g, true);
        var dir = pname == null ? null : ProfileManager.Dir(g, pname);
        var checks = new List<DoctorCheckDto>();
        void Add(string id, string level, string title, string detail = "", string? fix = null, List<string>? items = null, List<DoctorActionDto>? actions = null) =>
            checks.Add(new DoctorCheckDto { Id = id, Level = level, Title = title, Detail = detail, Fix = fix, Items = items ?? new(), Actions = actions ?? new() });

        if (g.IsMinecraft)
        {
            var versions = MinecraftLauncher.GetVersions();
            var javas = MinecraftLauncher.GetJavas();
            var meta = dir == null ? null : ProfileMeta.Load(dir);
            var selId = !string.IsNullOrWhiteSpace(meta?.LaunchVersion) ? meta!.LaunchVersion.Trim() : (g.MinecraftLaunchVersion ?? "").Trim();
            var sel = versions.FirstOrDefault(v => v.Id.Equals(selId, StringComparison.OrdinalIgnoreCase));
            if (selId.Length == 0) Add("mc_version", "error", "Aucune version Minecraft choisie", "Choisis la version à lancer (Forge, NeoForge, Fabric, OptiFine ou vanilla) dans Réglages → Minecraft.");
            else if (sel == null) Add("mc_version", "error", "Version Minecraft introuvable", $"« {selId} » n'existe pas dans .minecraft\\versions.");
            else
            {
                Add("mc_version", "ok", "Version Minecraft", $"{sel.Id}" + (sel.McVersion.Length > 0 ? $" (MC {sel.McVersion})" : "") + $" — {sel.Loader}.");
                if (!sel.IsModded) Add("mc_modded", "warn", "Version vanilla choisie", "Les mods du profil ne seront pas chargés avec une version vanilla.");
                var jreq = javas.FirstOrDefault(j => j.Major == sel.JavaMajor);
                if (jreq == null)
                    Add("java", "error", $"Java {sel.JavaMajor} manquant", $"Requis pour « {sel.Id} » (Java détecté : {(javas.Count == 0 ? "aucun" : string.Join(", ", javas.Select(j => "Java " + j.Major).Distinct()))}). Installe-le depuis l'onglet Java.");
                else
                    Add("java", "ok", $"Java {sel.JavaMajor} présent", $"Java {jreq.Version} ({jreq.Source}).");
                if (!string.IsNullOrWhiteSpace(g.MinecraftJavaPath))
                {
                    var pref = javas.FirstOrDefault(j => j.Path.Equals(g.MinecraftJavaPath.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (pref == null) Add("java_forced", "warn", "Java forcé introuvable", "Le Java choisi pour ce jeu est introuvable : le lancement échouera. Choisis « Automatique » dans Réglages → Minecraft.");
                    else if (pref.Major != sel.JavaMajor) Add("java_forced", "warn", "Java forcé incompatible", $"Java {pref.Major} choisi mais Java {sel.JavaMajor} est requis pour « {sel.Id} ».");
                    else Add("java_forced", "ok", "Java forcé", $"Java {pref.Version} ({pref.Source}).");
                }
            }
        }
        else
        {
            if (!File.Exists(g.Exe)) Add("exe", "error", "Exécutable introuvable", g.Exe);
            else Add("exe", "ok", "Exécutable", g.Exe);
            var anti = string.IsNullOrWhiteSpace(g.AntiCheat) ? GameDetector.DetectAntiCheat(Path.GetDirectoryName(g.Exe) ?? "") : g.AntiCheat;
            if (anti.Length > 0) Add("anticheat", "warn", $"Anti-triche détecté ({anti})", "Le modding peut être bloqué ou entraîner un bannissement.");
        }

        if (dir == null || !Directory.Exists(dir))
        {
            Add("profile", "error", "Aucun profil", "Crée un profil pour installer et organiser des mods.");
        }
        else
        {
            var layout = Loaders.For(g);
            var mods = InstalledStore.Load(dir);
            var active = mods.Where(m => m.Enabled).ToList();
            if (!g.IsMinecraft && layout.InjectsGameDir)
            {
                var lst = UnityLoaders.Check(g, pname ?? "", dir);
                if (lst.Status == "ok") Add("loader", "ok", "Loader installé", $"{layout.DisplayName}" + (lst.InstalledVersion.Length > 0 ? $" {lst.InstalledVersion}" : "") + " — complet et injecté dans le dossier du jeu.");
                else if (lst.Status == "missing") Add("loader", "error", $"Loader {layout.DisplayName} absent", "Le loader n'est pas installé dans le profil : installe-le depuis Mods installés → Loader du profil (ou le pack loader du catalogue).");
                else if (lst.Status == "mismatch") Add("loader", "error", $"Mauvais loader ({(lst.VariantName.Length > 0 ? lst.VariantName : UnityLoaders.DisplayNameOf(lst.DetectedLoader))})", lst.Message);
                else Add("loader", "warn", $"Loader {layout.DisplayName} incomplet", lst.Message + " Répare-le depuis Mods installés → Loader du profil.");
            }
            else if (!g.IsMinecraft && layout.Id != Loaders.None.Id)
            {
                if (!LaunchCheck.HasLoader(dir, layout)) Add("loader", "error", $"Loader {layout.DisplayName} absent", "Le loader n'est pas installé dans le profil : installe le pack loader depuis le catalogue (Découvrir).");
                else Add("loader", "ok", "Loader installé", layout.DisplayName);
            }
            if (mods.Count == 0) Add("mods", "warn", "Profil vide", "Aucun mod installé dans ce profil.");
            else if (active.Count == 0) Add("mods", "warn", "Aucun mod actif", "Tous les mods du profil sont désactivés : le jeu se lancera sans mods.");
            else Add("mods", "ok", "Mods actifs", $"{active.Count} mod(s) actif(s) sur {mods.Count}.");

            bool FileMissing(string rel) => ModFileMissing(dir, rel);
            var missingAll = active.Where(m => m.Files.Count > 0 && m.Files.All(FileMissing)).ToList();
            var partial = active.Where(m => m.Files.Count > 0 && m.Files.Any(FileMissing) && !missingAll.Contains(m)).ToList();
            if (missingAll.Count > 0) Add("files", "error", $"{missingAll.Count} mod(s) sans fichiers", "Fichiers introuvables dans le profil (installation incomplète ou fichiers supprimés) : nettoie ces entrées ou réinstalle les mods.", "clean_missing", missingAll.Select(m => m.Name).ToList());
            else if (partial.Count > 0) Add("files", "warn", "Fichiers de mods manquants", string.Join(", ", partial.Select(m => $"{m.Name} ({m.Files.Count(FileMissing)} fichier(s))")));
            else if (active.Count > 0) Add("files", "ok", "Fichiers des mods", "Tous les fichiers des mods actifs sont présents.");

            if (active.Count > 0)
            {
                var issues = FindDepIssues(g, dir, mods);
                if (issues.Disabled.Count > 0) Add("deps_disabled", "warn", $"{issues.Disabled.Count} dépendance(s) désactivée(s)", string.Join(", ", issues.Disabled.Select(d => d.Name)) + " — requise(s) par un mod actif.", "enable_deps", issues.Disabled.Select(d => d.Name).ToList());
                if (issues.Missing.Count > 0) Add("deps_missing", "warn", $"{issues.Missing.Count} dépendance(s) manquante(s)", string.Join(", ", issues.Missing.Select(d => d.Label)), "install_deps", issues.Missing.Select(d => d.Id).ToList());
                else if (issues.Disabled.Count == 0) Add("deps", "ok", "Dépendances", "Aucune dépendance manquante ou désactivée.");
            }

            if (active.Count > 1)
            {
                static string ModLabel(InstalledMod m) => string.IsNullOrWhiteSpace(m.VersionNumber) ? m.Name : $"{m.Name} {m.VersionNumber}";
                var indexed = mods.Select((m, i) => (Mod: m, Index: i)).Where(x => x.Mod.Enabled).ToList();
                var conflictItems = new List<string>();
                var involved = new HashSet<int>();

                var idGroups = indexed
                    .Where(x => !string.IsNullOrWhiteSpace(x.Mod.EffectiveProjectId))
                    .GroupBy(x => x.Mod.EffectiveProjectId.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Where(gr => gr.Count() > 1)
                    .ToList();
                foreach (var gr in idGroups)
                {
                    var members = gr.ToList();
                    conflictItems.Add($"Identifiant « {gr.Key} » en double : {string.Join(" / ", members.Select(x => ModLabel(x.Mod)))}");
                    foreach (var x in members) involved.Add(x.Index);
                }

                var fileGroups = indexed
                    .SelectMany(x => x.Mod.Files.Select(f => (Rel: f.Replace('/', '\\'), Mod: x.Mod, x.Index)))
                    .Where(t => t.Rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || t.Rel.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                    .GroupBy(t => t.Rel, StringComparer.OrdinalIgnoreCase)
                    .Select(gr => new { Rel = gr.Key, Providers = gr.GroupBy(t => t.Index).Select(g => g.First()).ToList() })
                    .Where(gr => gr.Providers.Count > 1)
                    .OrderBy(gr => gr.Rel, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var gr in fileGroups)
                {
                    conflictItems.Add($"Fichier « {gr.Rel} » fourni par : {string.Join(" / ", gr.Providers.Select(p => ModLabel(p.Mod)))}");
                    foreach (var p in gr.Providers) involved.Add(p.Index);
                }

                if (conflictItems.Count > 0)
                {
                    var actions = involved.OrderBy(i => i).Select(i => new DoctorActionDto
                    {
                        Label = "Désactiver " + ModLabel(mods[i]),
                        Action = "disable:" + i
                    }).ToList();
                    Add("conflicts", "warn", $"{conflictItems.Count} conflit(s) entre mods actifs",
                        "Plusieurs mods actifs fournissent le même fichier DLL/jar ou partagent le même identifiant : désactive l'un des deux (aucune action automatique).",
                        null, conflictItems, actions);
                }
                else
                {
                    Add("conflicts", "ok", "Conflits entre mods", "Aucun fichier DLL/jar partagé ni doublon d'identifiant entre les mods actifs.");
                }
            }
        }

        return new DoctorPayloadDto
        {
            GameKey = g.Key,
            GameName = g.Name,
            Profile = pname ?? "",
            Ok = checks.Count(c => c.Level == "ok"),
            Warn = checks.Count(c => c.Level == "warn"),
            Error = checks.Count(c => c.Level == "error"),
            Checks = checks
        };
    }

    private async Task<DoctorFixResultDto> DoctorFixAsync(List<string> actions)
    {
        var g = NeedGame();
        var dir = EnsureProfileDir(g);
        var pname = Path.GetFileName(dir);
        var messages = new List<string>();
        var errors = new List<string>();
        foreach (var act in actions.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (act == "clean_missing")
                {
                    var mods = InstalledStore.Load(dir);
                    bool FileMissing(string rel) => ModFileMissing(dir, rel);
                    var bad = mods.Where(m => m.Enabled && m.Files.Count > 0 && m.Files.All(FileMissing)).ToList();
                    foreach (var b in bad) { TrashStore.AddMod(g, pname, dir, b); ModManager.Uninstall(dir, b); mods.Remove(b); }
                    messages.Add(bad.Count == 0 ? "Aucune entrée sans fichiers à nettoyer." : $"{bad.Count} entrée(s) sans fichiers retirée(s) de la liste (fichier .jar absent du disque).");
                }
                else if (act == "enable_deps")
                {
                    var mods = InstalledStore.Load(dir);
                    var issues = FindDepIssues(g, dir, mods);
                    foreach (var d in issues.Disabled) { ModManager.SetEnabled(dir, d, true); }
                    messages.Add(issues.Disabled.Count == 0 ? "Aucune dépendance désactivée à réactiver." : $"{issues.Disabled.Count} dépendance(s) réactivée(s) : {string.Join(", ", issues.Disabled.Select(d => d.Name))}.");
                }
                else if (act == "install_deps")
                {
                    var mods = InstalledStore.Load(dir);
                    var issues = FindDepIssues(g, dir, mods);
                    if (issues.Missing.Count == 0) messages.Add("Aucune dépendance manquante à installer.");
                    int installedDeps = 0;
                    foreach (var (src, depId, label) in issues.Missing)
                    {
                        try
                        {
                            var cat = issues.Catalogs.TryGetValue(src.Id, out var c) ? c : new List<CatalogMod>();
                            var mod = cat.FirstOrDefault(x => x.Id.Equals(depId, StringComparison.OrdinalIgnoreCase));
                            if (mod == null) mod = await src.GetModAsync(g, depId);
                            if (mod == null) { errors.Add($"{depId} : introuvable dans {src.DisplayName}"); continue; }
                            var latest = await LatestAsync(g, src, mod);
                            var compat = src.CompatibilityError(g, mod, latest);
                            if (compat != null) { errors.Add($"{mod.Name} : {compat}"); continue; }
                            double pct = 0;
                            var step = new ProgressProxy<string>(s => Event("installProgress", new InstallProgressDto { Active = true, Title = "Réparation — dépendances", Mod = mod.Name, Step = s, Percent = pct * 100 }));
                            var percent = new ProgressProxy<double>(p =>
                            {
                                pct = p <= 0 ? 0 : Math.Min(1, p);
                                Event("installProgress", new InstallProgressDto { Active = true, Title = "Réparation — dépendances", Mod = mod.Name, Step = "Téléchargement…", Percent = pct * 100 });
                            });
                            Event("installProgress", new InstallProgressDto { Active = true, Title = "Réparation — dépendances", Mod = mod.Name, Step = "Préparation…", Percent = 0 });
                            await ModManager.InstallAsync(g, dir, src, cat, mod, step, default, percent);
                            installedDeps++;
                        }
                        catch (Exception ex) { errors.Add($"{label} : {ex.Message}"); }
                    }
                    messages.Add(installedDeps == 0 ? "Aucune dépendance installée." : $"{installedDeps} dépendance(s) installée(s).");
                }
                else if (act.StartsWith("disable:", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(act[8..], out var idx)) { errors.Add("Action de désactivation invalide : " + act); }
                    else
                    {
                        var mods = InstalledStore.Load(dir);
                        if (idx < 0 || idx >= mods.Count) { errors.Add($"Mod à désactiver introuvable (index {idx})."); }
                        else if (!mods[idx].Enabled) { messages.Add($"{mods[idx].Name} est déjà désactivé."); }
                        else
                        {
                            var target = mods[idx];
                            if (ModManager.DisableAt(dir, idx)) messages.Add($"Mod désactivé : {target.Name}.");
                            else errors.Add($"Désactivation impossible : {target.Name}.");
                        }
                    }
                }
            }
            catch (Exception ex) { errors.Add($"{act} : {ex.Message}"); }
        }
        var doc = await DoctorAsync();
        return new DoctorFixResultDto { Messages = messages, Errors = errors, Doctor = doc, State = BuildState() };
    }

    // -----------------------------------------------------------------------
    // Mods detectes dans mods\ (non geres par KiwiHub)
    // -----------------------------------------------------------------------

    private LooseModsPayloadDto ScanLooseMods()
    {
        var g = NeedGame();
        var dto = new LooseModsPayloadDto();
        var dir = ActiveProfileDir(g);
        if (dir == null || !Directory.Exists(dir)) return dto;
        var layout = Loaders.For(g);
        if (!layout.IsMinecraft) return dto;
        var modsDir = Path.Combine(dir, layout.PluginDir);
        dto.Dir = modsDir;
        if (!Directory.Exists(modsDir)) return dto;
        var tracked = new HashSet<string>(InstalledStore.Load(dir).SelectMany(m => m.Files).Select(NormRel), StringComparer.OrdinalIgnoreCase);
        foreach (var jar in Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            dto.TotalJars++;
            var rel = Path.Combine(layout.PluginDir, Path.GetFileName(jar));
            if (tracked.Contains(NormRel(rel))) { dto.Tracked++; continue; }
            dto.Mods.Add(LooseModScanner.ParseJar(jar));
        }
        return dto;
    }

    private AdoptResultDto AdoptLooseMods(List<string> files)
    {
        var g = NeedGame();
        var dir = EnsureProfileDir(g);
        var layout = Loaders.For(g);
        if (!layout.IsMinecraft) throw new InvalidOperationException("La détection automatique des mods est disponible pour Minecraft (dossier mods\\).");
        var modsDir = Path.Combine(dir, layout.PluginDir);
        var mods = InstalledStore.Load(dir);
        var tracked = new HashSet<string>(mods.SelectMany(m => m.Files).Select(NormRel), StringComparer.OrdinalIgnoreCase);
        var adopted = new List<string>();
        var errors = new List<string>();
        foreach (var raw in files)
        {
            var fileName = HttpDownloader.SafeFileName(Path.GetFileName(raw ?? ""));
            if (!fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) continue;
            var full = JavaRuntimes.SafeTarget(modsDir, fileName);
            if (full == null || !File.Exists(full)) { errors.Add(fileName + " : introuvable"); continue; }
            var rel = Path.Combine(layout.PluginDir, fileName);
            if (!tracked.Add(NormRel(rel))) continue;
            var meta = LooseModScanner.ParseJar(full);
            var projId = "local-" + HttpDownloader.SafeFileName(meta.Id).ToLowerInvariant();
            mods.RemoveAll(m => m.Source == "local" && m.EffectiveProjectId.Equals(projId, StringComparison.OrdinalIgnoreCase));
            mods.Add(new InstalledMod
            {
                Namespace = "local",
                Name = meta.Name,
                FullName = projId,
                ProjectId = projId,
                VersionNumber = meta.Version.Length > 0 ? meta.Version : "local",
                Source = "local",
                Dependencies = new List<string>(),
                Files = new List<string> { rel },
                Enabled = true,
                InstalledAt = DateTime.Now
            });
            adopted.Add($"{meta.Name} {meta.Version}".Trim());
        }
        if (adopted.Count > 0)
        {
            InstalledStore.Save(dir, mods);
            AppPaths.Log($"Mods detectes ajoutes : {string.Join(", ", adopted)}");
        }
        return new AdoptResultDto { Adopted = adopted, Error = errors.Count > 0 ? string.Join("\n", errors) : null, Loose = ScanLooseMods(), Installed = BuildInstalled() };
    }

    // -----------------------------------------------------------------------
    // Corbeille (commandes)
    // -----------------------------------------------------------------------

    private static TrashListDto BuildTrashList()
    {
        var entries = TrashStore.List();
        return new TrashListDto
        {
            Entries = entries.Select(e => new TrashEntryDto { Id = e.Id, Kind = e.Kind, GameKey = e.GameKey, GameName = e.GameName, Profile = e.Profile, Label = e.Label, CreatedAtUtc = e.CreatedAtUtc, Size = e.Size }).ToList(),
            TotalBytes = entries.Sum(e => e.Size)
        };
    }

    private List<TrashModHistoryDto> TrashModHistory()
    {
        var g = ActiveGame();
        if (g == null) return new List<TrashModHistoryDto>();
        var pname = ActiveProfileName(g, true);
        if (pname == null) return new List<TrashModHistoryDto>();
        return TrashStore.ListModHistory(g.Key, pname)
            .Select(x => new TrashModHistoryDto { Id = x.Entry.Id, Source = x.Mod.Source, ProjectId = x.Mod.EffectiveProjectId, Name = x.Mod.Name, Version = x.Mod.VersionNumber, CreatedAtUtc = x.Entry.CreatedAtUtc })
            .ToList();
    }

    private TrashRestoreDto RestoreTrash(string id)
    {
        var entry = TrashStore.List().FirstOrDefault(e => e.Id == id) ?? throw new InvalidOperationException("Élément introuvable dans la corbeille (peut-être expiré après 7 jours).");
        var (message, profile, _) = TrashStore.Restore(entry, _settings);
        if (profile != null)
        {
            var g = _settings.Games.FirstOrDefault(x => x.Key == entry.GameKey);
            if (g != null) { g.LastProfile = profile; Save(); }
        }
        return new TrashRestoreDto { Message = message, Trash = BuildTrashList(), State = BuildState(), Installed = BuildInstalled() };
    }

    // -----------------------------------------------------------------------
    // Statistiques, entretien, rapport de diagnostic
    // -----------------------------------------------------------------------

    private static long DirBytes(string dir)
    {
        try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch { return 0; } }) : 0; }
        catch { return 0; }
    }

    private static List<DirectoryInfo> OldBackupDirs()
    {
        var result = new List<DirectoryInfo>();
        try
        {
            var root = Path.Combine(AppPaths.Root, "backups");
            if (!Directory.Exists(root)) return result;
            foreach (var gameDir in Directory.GetDirectories(root))
            {
                var subs = Directory.GetDirectories(gameDir).Select(d => new DirectoryInfo(d)).Where(d => Regex.IsMatch(d.Name, @"^\d{8}-\d{6}$")).OrderByDescending(d => d.Name).ToList();
                result.AddRange(subs.Skip(1)); // garde le backup le plus recent par jeu
            }
        }
        catch { }
        return result;
    }

    private StatsDto BuildStats()
    {
        var root = AppPaths.Root;
        var trash = TrashStore.List();
        var oldBackups = OldBackupDirs();
        var games = _settings.Games;
        int profiles = games.Sum(g => ProfileManager.List(g).Count);
        int installed = 0;
        foreach (var g in games)
            foreach (var p in ProfileManager.List(g))
                try { installed += InstalledStore.Load(ProfileManager.Dir(g, p)).Count; } catch { }
        return new StatsDto
        {
            DataRoot = root,
            CacheBytes = DirBytes(Path.Combine(root, "cache")),
            CatalogCacheBytes = DirBytes(Path.Combine(root, "cache", "catalog")),
            WebView2Bytes = DirBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KiwiHub", "WebView2")),
            TrashBytes = trash.Sum(e => e.Size),
            TrashCount = trash.Count,
            BackupsBytes = DirBytes(Path.Combine(root, "backups")),
            OldBackupsBytes = oldBackups.Sum(d => DirBytes(d.FullName)),
            OldBackups = oldBackups.Count,
            ProfilesBytes = DirBytes(Path.Combine(root, "profiles")) + games.Where(g => !string.IsNullOrWhiteSpace(g.ProfileRoot)).Sum(g => DirBytes(g.ProfileRoot!)),
            LogBytes = new[] { Path.Combine(root, "kiwihub.log"), Path.Combine(root, "kiwihub.log.1") }.Where(File.Exists).Sum(f => new FileInfo(f).Length),
            Games = games.Count,
            Profiles = profiles,
            InstalledMods = installed
        };
    }

    private StatsDto CleanStats(string what)
    {
        if (what == "cache")
        {
            try
            {
                var dir = Path.Combine(AppPaths.Root, "cache", "catalog");
                if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir)) { try { File.Delete(f); } catch { } }
                AppPaths.Log("Entretien : cache des catalogues vide");
            }
            catch (Exception ex) { AppPaths.Log("Nettoyage cache : " + ex.Message); }
        }
        else if (what == "trash")
        {
            TrashStore.Empty();
            AppPaths.Log("Entretien : corbeille videe");
        }
        else if (what == "backups")
        {
            foreach (var d in OldBackupDirs()) { try { d.Delete(true); } catch (Exception ex) { AppPaths.Log("Nettoyage backup " + d.Name + " : " + ex.Message); } }
            AppPaths.Log("Entretien : anciens backups d'injection supprimes (dernier conserve par jeu)");
        }
        return BuildStats();
    }

    private async Task<StatsDto> CleanWebView2Async()
    {
        var ok = await _host.ClearWebView2CacheAsync();
        if (!ok) throw new InvalidOperationException("Nettoyage du cache WebView2 impossible (interface non initialisée).");
        AppPaths.Log("Entretien : cache WebView2 vide");
        return BuildStats();
    }

    private string DiagnosticReport(string zipPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub — rapport de diagnostic");
        sb.AppendLine("Date : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("Version : " + AppVersion);
        sb.AppendLine("OS : " + Environment.OSVersion + " (" + (Environment.Is64BitOperatingSystem ? "x64" : "x86") + ")");
        sb.AppendLine("Données : " + AppPaths.Root + (AppPaths.IsPortable ? " (portable)" : ""));
        sb.AppendLine("Paramètres : " + AppPaths.SettingsFile);
        sb.AppendLine();
        sb.AppendLine("== Jeux configurés ==");
        foreach (var g in _settings.Games)
        {
            var layout = Loaders.For(g);
            var profiles = ProfileManager.List(g);
            sb.AppendLine($"- {g.Name} [{g.Key}] type={g.Kind} loader={layout.Id} exe={(File.Exists(g.Exe) ? "present" : "absent")} communaute={g.Community} steam={g.SteamAppId} mode={g.SteamMode} profils={(profiles.Count == 0 ? "aucun" : string.Join(", ", profiles))} actif={g.LastProfile}");
            if (g.IsMinecraft)
                sb.AppendLine($"    Minecraft : launch={g.MinecraftLaunchVersion} mc={g.MinecraftVersion} loader={g.MinecraftLoader} projet={g.ModrinthProjectType} memoire={g.MinecraftMemoryMb} Mo java={(g.MinecraftJavaPath.Length > 0 ? g.MinecraftJavaPath : "auto")} jvmArgs={(g.MinecraftJvmArgs.Length > 0 ? g.MinecraftJvmArgs : "(aucun)")}");
            foreach (var p in profiles)
            {
                var dir = ProfileManager.Dir(g, p);
                try
                {
                    var mods = InstalledStore.Load(dir);
                    sb.AppendLine($"    profil « {p} » : {mods.Count(m => m.Enabled)} actif(s) / {mods.Count} mod(s) · loader={(g.IsMinecraft ? "n/a" : LaunchCheck.HasLoader(dir, layout).ToString())}");
                }
                catch { }
            }
        }
        sb.AppendLine();
        sb.AppendLine("== Java détecté ==");
        foreach (var j in MinecraftLauncher.GetJavas())
            sb.AppendLine($"- Java {j.Major} {j.Version} [{j.Source}]{(j.Managed ? " (géré par KiwiHub)" : "")}{(j.Component.Length > 0 ? " composant=" + j.Component : "")} : {j.Path}");
        var mcDir = MinecraftLauncher.MinecraftDir();
        var versions = MinecraftLauncher.GetVersions();
        var javas = MinecraftLauncher.GetJavas();
        var missingJava = versions.Where(v => javas.All(j => j.Major != v.JavaMajor)).ToList();
        sb.AppendLine($"Minecraft : {versions.Count} version(s) dans {mcDir} ; Java manquant pour : {(missingJava.Count == 0 ? "aucune" : string.Join(", ", missingJava.Select(v => $"{v.Id} (Java {v.JavaMajor})")))}");
        sb.AppendLine($"Versions moddees : {versions.Count(v => v.IsModded)} ; Java requis : {(versions.Count == 0 ? "-" : string.Join(", ", versions.GroupBy(v => v.JavaMajor).Select(x => $"Java {x.Key}: {x.Count()}")))}");

        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
        if (File.Exists(zipPath)) File.Delete(zipPath);
        int entries = 0;
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            void AddText(string name, string text)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(text);
                entries++;
            }
            AddText("rapport.txt", sb.ToString());

            // settings.json sans la cle API
            try
            {
                var node = JsonNode.Parse(File.ReadAllText(AppPaths.SettingsFile)) as JsonObject;
                if (node != null)
                {
                    node.Remove("CurseForgeApiKey");
                    node.Remove("curseForgeApiKey");
                    AddText("settings.sans-cle.json", node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
            }
            catch (Exception ex) { AddText("settings.sans-cle.json", "(illisible : " + ex.Message + ")"); }

            // journal (derniers 400 Ko)
            try
            {
                var log = Path.Combine(AppPaths.Root, "kiwihub.log");
                if (File.Exists(log))
                {
                    var text = File.ReadAllText(log);
                    AddText("kiwihub.log", text.Length > 400_000 ? text[^400_000..] : text);
                }
            }
            catch { }

            // resultats des auto-tests
            try
            {
                foreach (var f in Directory.GetFiles(AppPaths.Root, "selftest*.txt"))
                {
                    try { AddText("selftests/" + Path.GetFileName(f), File.ReadAllText(f)); } catch { }
                }
            }
            catch { }

            // dernier log Minecraft du profil actif (200 dernieres lignes)
            try
            {
                var g = ActiveGame();
                if (g != null && g.IsMinecraft)
                {
                    var pname = ActiveProfileName(g, false);
                    var dir = pname == null ? null : ProfileManager.Dir(g, pname);
                    var latest = dir == null ? null : Path.Combine(dir, "logs", "latest.log");
                    if (latest != null && File.Exists(latest))
                    {
                        var lines = File.ReadAllLines(latest);
                        AddText("minecraft-latest.log", string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 200))));
                    }
                }
            }
            catch { }
        }
        AppPaths.Log("Rapport de diagnostic : " + zipPath + $" ({entries} fichiers)");
        return $"{entries} fichiers inclus";
    }
}
