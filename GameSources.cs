using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KiwiHub;

/// <summary>Sources de jeux : launchers (Steam, Epic, Ubisoft, Rockstar, GOG, EA...), registre Windows, Xbox, Minecraft.</summary>
public static class GameSources
{
    public static string OriginLabel(string? source) => (source ?? "").ToLowerInvariant() switch
    {
        "steam" => "Steam",
        "epic" => "Epic Games",
        "ubisoft" => "Ubisoft Connect",
        "rockstar" => "Rockstar",
        "gog" => "GOG",
        "ea" => "EA",
        "battlenet" => "Battle.net",
        "xbox" => "Xbox / Microsoft",
        "amazon" => "Amazon Games",
        "itch" => "itch.io",
        "minecraft" => "Minecraft",
        "registry" => "Hors launcher",
        "disk" => "Hors launcher",
        _ => "Manuel"
    };

    /// <summary>Priorite des sources lors du dedoublonnage (la plus haute gagne).</summary>
    public static int SourceRank(string? source) => (source ?? "").ToLowerInvariant() switch
    {
        "steam" => 100,
        "epic" => 95,
        "ubisoft" => 90,
        "rockstar" => 85,
        "gog" => 80,
        "ea" => 75,
        "battlenet" => 70,
        "xbox" => 68,
        "amazon" => 66,
        "itch" => 64,
        "minecraft" => 60,
        "registry" => 40,
        "disk" => 10,
        _ => 0
    };

    public static string NormalizeExe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try { return Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\').ToLowerInvariant(); }
        catch { return path.Trim().Trim('"').ToLowerInvariant(); }
    }

    public static string NormalizeDir(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try { return Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\'); }
        catch { return path.Trim().Trim('"').TrimEnd('\\'); }
    }

    /// <summary>Toutes les sources rapides (sans scan disque) : launchers, registre, Xbox, Minecraft.</summary>
    public static List<DetectedGame> DetectAll()
    {
        var list = new List<DetectedGame>();
        AddSafe(list, SteamGames);
        AddSafe(list, EpicGames);
        AddSafe(list, UbisoftGames);
        AddSafe(list, RockstarGames);
        AddSafe(list, GogGames);
        AddSafe(list, EaGames);
        AddSafe(list, XboxGames);
        AddSafe(list, UninstallRegistryGames);
        AddSafe(list, MinecraftGame);
        return list;
    }

    private static void AddSafe(List<DetectedGame> list, Func<List<DetectedGame>> detect)
    {
        try { list.AddRange(detect()); }
        catch (Exception ex) { AppPaths.Log("Detection " + detect.Method.Name + " : " + ex.Message); }
    }

    // ---- Steam ----

    private static List<DetectedGame> SteamGames() =>
        GameDetector.FindSteamGames()
            .Where(g => !IsNonGameName(g.Name))
            .Select(g => new DetectedGame
            {
                Name = GameDetector.CleanGameName(g.Name),
                Exe = g.Exe,
                InstallDir = g.InstallDir,
                Source = "steam",
                SteamAppId = g.AppId
            }).ToList();

    // ---- Epic Games ----

    private static List<DetectedGame> EpicGames()
    {
        var list = new List<DetectedGame>();
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) return list;
        foreach (var file in SafeFiles(dir, "*.item"))
        {
            try
            {
                var g = ParseEpicManifest(File.ReadAllText(file));
                if (g != null) list.Add(g);
            }
            catch (Exception ex) { AppPaths.Log("Manifeste Epic illisible (" + Path.GetFileName(file) + ") : " + ex.Message); }
        }
        return list;
    }

    /// <summary>Analyse un manifeste Epic (.item). Retourne null si ce n'est pas un jeu (plugin, outil, exe absent).</summary>
    public static DetectedGame? ParseEpicManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string Str(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        var name = Str("DisplayName");
        var loc = NormalizeDir(Str("InstallLocation"));
        var launch = Str("LaunchExecutable");
        if (name.Length == 0 || loc.Length == 0 || !Directory.Exists(loc) || IsNonGameName(name)) return null;

        string? exe = null;
        if (launch.Length > 0)
        {
            try
            {
                var cand = Path.GetFullPath(Path.Combine(loc, launch.Replace('/', '\\')));
                if (cand.StartsWith(loc + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(cand) && !GameDetector.IsExcludedExe(cand))
                    exe = cand;
            }
            catch { }
        }
        exe ??= GameDetector.FindLikelyExe(loc, name, null, 3);
        if (exe == null) return null;
        return new DetectedGame { Name = GameDetector.CleanGameName(name), Exe = exe, InstallDir = loc, Source = "epic" };
    }

    // ---- Ubisoft Connect ----

    private static List<DetectedGame> UbisoftGames()
    {
        var list = new List<DetectedGame>();
        foreach (var (view, sub) in new[]
                 {
                     (RegistryView.Registry64, @"SOFTWARE\Ubisoft\Launcher\Installs"),
                     (RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs"),
                     (RegistryView.Registry32, @"SOFTWARE\Ubisoft\Launcher\Installs")
                 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var root = baseKey.OpenSubKey(sub);
                if (root == null) continue;
                foreach (var subName in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(subName);
                    if (k == null) continue;
                    var dir = NormalizeDir(RegStr(k, "InstallDir"));
                    if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                    var folderName = Path.GetFileName(dir);
                    var name = RegStr(k, "GameName");
                    if (name.Length == 0) name = folderName;
                    var exe = GameDetector.FindLikelyExe(dir, name, folderName, 4);
                    if (exe == null) continue;
                    list.Add(new DetectedGame { Name = GameDetector.CleanGameName(name), Exe = exe, InstallDir = dir, Source = "ubisoft" });
                }
            }
            catch { }
        }
        return list;
    }

    // ---- Rockstar ----

    private static List<DetectedGame> RockstarGames()
    {
        var list = new List<DetectedGame>();
        foreach (var (view, sub) in new[]
                 {
                     (RegistryView.Registry64, @"SOFTWARE\Rockstar Games"),
                     (RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Rockstar Games"),
                     (RegistryView.Registry32, @"SOFTWARE\Rockstar Games")
                 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var root = baseKey.OpenSubKey(sub);
                if (root == null) continue;
                foreach (var subName in root.GetSubKeyNames())
                {
                    if (IsNonGameName(subName)) continue;
                    using var k = root.OpenSubKey(subName);
                    if (k == null) continue;
                    var dir = NormalizeDir(RegStr(k, "InstallFolder"));
                    if (dir.Length == 0) dir = NormalizeDir(RegStr(k, "InstallFolder64"));
                    if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                    var exe = GameDetector.FindLikelyExe(dir, subName, null, 3);
                    if (exe == null) continue;
                    list.Add(new DetectedGame { Name = GameDetector.CleanGameName(subName), Exe = exe, InstallDir = dir, Source = "rockstar" });
                }
            }
            catch { }
        }
        return list;
    }

    // ---- GOG ----

    private static List<DetectedGame> GogGames()
    {
        var list = new List<DetectedGame>();
        foreach (var (view, sub) in new[]
                 {
                     (RegistryView.Registry64, @"SOFTWARE\WOW6432Node\GOG.com\Games"),
                     (RegistryView.Registry64, @"SOFTWARE\GOG.com\Games"),
                     (RegistryView.Registry32, @"SOFTWARE\GOG.com\Games")
                 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var root = baseKey.OpenSubKey(sub);
                if (root == null) continue;
                foreach (var subName in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(subName);
                    if (k == null) continue;
                    var dir = NormalizeDir(RegStr(k, "path"));
                    if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                    var name = RegStr(k, "gameName");
                    if (name.Length == 0) name = Path.GetFileName(dir);
                    string? exe = null;
                    var rel = RegStr(k, "exe");
                    if (rel.Length > 0)
                    {
                        try
                        {
                            var cand = Path.GetFullPath(Path.Combine(dir, rel.Replace('/', '\\')));
                            if (cand.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(cand) && !GameDetector.IsExcludedExe(cand)) exe = cand;
                        }
                        catch { }
                    }
                    exe ??= GameDetector.FindLikelyExe(dir, name, null, 3);
                    if (exe == null) continue;
                    list.Add(new DetectedGame { Name = GameDetector.CleanGameName(name), Exe = exe, InstallDir = dir, Source = "gog" });
                }
            }
            catch { }
        }
        return list;
    }

    // ---- EA (EA app / Origin) ----

    private static List<DetectedGame> EaGames()
    {
        var list = new List<DetectedGame>();
        foreach (var (view, sub) in new[]
                 {
                     (RegistryView.Registry64, @"SOFTWARE\WOW6432Node\EA Games"),
                     (RegistryView.Registry64, @"SOFTWARE\EA Games"),
                     (RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Origin Games"),
                     (RegistryView.Registry32, @"SOFTWARE\EA Games"),
                     (RegistryView.Registry32, @"SOFTWARE\Origin Games")
                 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var root = baseKey.OpenSubKey(sub);
                if (root == null) continue;
                foreach (var subName in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(subName);
                    if (k == null) continue;
                    var dir = NormalizeDir(RegStr(k, "Install Dir"));
                    if (dir.Length == 0) dir = NormalizeDir(RegStr(k, "InstallLocation"));
                    if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                    var name = RegStr(k, "DisplayName");
                    if (name.Length == 0) name = subName;
                    var exe = GameDetector.FindLikelyExe(dir, name, null, 3);
                    if (exe == null) continue;
                    list.Add(new DetectedGame { Name = GameDetector.CleanGameName(name), Exe = exe, InstallDir = dir, Source = "ea" });
                }
            }
            catch { }
        }
        return list;
    }

    // ---- Xbox / Microsoft Store (dossiers *:\XboxGames) ----

    private static List<DetectedGame> XboxGames()
    {
        var list = new List<DetectedGame>();
        foreach (var root in GameScanner.AllScanRoots())
        {
            var dir = Path.Combine(root, "XboxGames");
            if (!Directory.Exists(dir)) continue;
            foreach (var sub in SafeDirs(dir))
            {
                var name = Path.GetFileName(sub);
                if (name.Length == 0 || IsNonGameName(name)) continue;
                string? exe = null;
                var content = Path.Combine(sub, "Content");
                if (Directory.Exists(content))
                {
                    var cands = SafeFiles(content, "*.exe").Where(f => !GameDetector.IsExcludedExe(f)).ToList();
                    exe = cands.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? cands.FirstOrDefault();
                }
                exe ??= GameDetector.FindLikelyExe(sub, name, null, 4);
                if (exe == null) continue;
                // Filtre : seulement les jeux d'un moteur reconnu (evite applis et launchers).
                if (GameDetector.DetectEngineName(exe) == "Inconnu") continue;
                list.Add(new DetectedGame { Name = GameDetector.CleanGameName(name), Exe = exe, InstallDir = NormalizeDir(sub), Source = "xbox" });
            }
        }
        return list;
    }

    // ---- Registre Windows (desinstalleurs) : filet de securite pour les jeux d'un moteur reconnu ----

    private static List<DetectedGame> UninstallRegistryGames()
    {
        var list = new List<DetectedGame>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (root == null) continue;
                foreach (var subName in root.GetSubKeyNames())
                {
                    try
                    {
                        using var k = root.OpenSubKey(subName);
                        if (k == null) continue;
                        var name = RegStr(k, "DisplayName");
                        if (name.Length == 0 || IsNonGameName(name)) continue;
                        if (RegFlag(k, "SystemComponent") || RegStr(k, "ParentKeyName").Length > 0) continue;
                        var loc = NormalizeDir(RegStr(k, "InstallLocation"));
                        string? exe = null;
                        if (loc.Length > 0 && Directory.Exists(loc)) exe = GameDetector.FindLikelyExe(loc, name, null, 2);
                        if (exe == null)
                        {
                            var icon = CleanExeFromIcon(RegStr(k, "DisplayIcon"));
                            if (icon.Length > 0 && File.Exists(icon) && !GameDetector.IsExcludedExe(icon)) exe = icon;
                        }
                        if (exe == null) continue;
                        // Filtre : seulement les jeux d'un moteur reconnu (evite navigateurs, outils, drivers...).
                        if (GameDetector.DetectEngineName(exe) == "Inconnu") continue;
                        var publisher = RegStr(k, "Publisher");
                        var installDir = loc.Length > 0 ? loc : (Path.GetDirectoryName(exe) ?? "");
                        list.Add(new DetectedGame
                        {
                            Name = GameDetector.CleanGameName(name),
                            Exe = exe,
                            InstallDir = installDir,
                            Source = SourceForPublisher(publisher)
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }
        return list;
    }

    private static string SourceForPublisher(string publisher)
    {
        var p = (publisher ?? "").ToLowerInvariant();
        if (p.Contains("ubisoft")) return "ubisoft";
        if (p.Contains("electronic arts")) return "ea";
        if (p.Contains("rockstar")) return "rockstar";
        if (p.Contains("blizzard")) return "battlenet";
        if (p.Contains("gog")) return "gog";
        if (p.Contains("amazon")) return "amazon";
        if (p.Contains("itch")) return "itch";
        if (p.Contains("xbox") || p.Contains("microsoft studios")) return "xbox";
        return "registry";
    }

    // ---- Minecraft (Java) ----

    private static List<DetectedGame> MinecraftGame()
    {
        var list = new List<DetectedGame>();
        var mcDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
        var versionsDir = Path.Combine(mcDir, "versions");
        if (!Directory.Exists(versionsDir)) return list;

        string? exe = null;
        foreach (var c in new[]
                 {
                     @"C:\XboxGames\Minecraft Launcher\Content\Minecraft.exe",
                     @"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe",
                     @"C:\Program Files\Minecraft Launcher\MinecraftLauncher.exe",
                     Path.Combine(mcDir, "MinecraftLauncher.exe")
                 })
        {
            if (File.Exists(c)) { exe = c; break; }
        }
        if (exe == null) return list;

        var version = "";
        try
        {
            version = Directory.GetDirectories(versionsDir)
                .Select(d => Path.GetFileName(d) ?? "")
                .Where(v => Regex.IsMatch(v, @"^\d+\.\d+(\.\d+)?$"))
                .OrderByDescending(v => v, Comparer<string>.Create(CompareMcVersions))
                .FirstOrDefault() ?? "";
        }
        catch { }

        list.Add(new DetectedGame
        {
            Name = "Minecraft",
            Exe = exe,
            InstallDir = NormalizeDir(mcDir),
            Source = "minecraft",
            Kind = "minecraft",
            Engine = "Minecraft",
            SuggestedLoader = Loaders.MinecraftMods.Id,
            MinecraftVersion = version
        });
        return list;
    }

    private static int CompareMcVersions(string a, string b)
    {
        var pa = a.Split('.'); var pb = b.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int x = i < pa.Length && int.TryParse(pa[i], out var ix) ? ix : 0;
            int y = i < pb.Length && int.TryParse(pb[i], out var iy) ? iy : 0;
            if (x != y) return x.CompareTo(y);
        }
        return a.Length.CompareTo(b.Length);
    }

    // ---- Aides ----

    public static bool IsNonGameName(string? raw)
    {
        var n = (raw ?? "").Trim().ToLowerInvariant();
        if (n.Length == 0) return true;
        return n.Contains("plugin") || n.Contains("quixel") || n.Contains("redistributable") || n.Contains("runtime")
            || n.Contains(" sdk") || n.Contains("driver") || n.Contains("update for") || n.Contains("hotfix")
            || n.Contains("language pack") || n.Contains("launcher") || n.Contains("social club") || n.Contains("service")
            || n.Contains("game save") || n == "gamesave" || n.Contains("framework") || n.Contains("visual c++")
            || n.Contains(".net ") || n == "spacewar" || n.Contains("steamworks");
    }

    private static string CleanExeFromIcon(string icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return "";
        var s = icon.Trim();
        var comma = s.LastIndexOf(',');
        if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out _)) s = s[..comma];
        s = s.Trim().Trim('"');
        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : "";
    }

    private static string RegStr(RegistryKey key, string name)
    {
        try { return (key.GetValue(name) as string)?.Trim().Trim('"') ?? ""; }
        catch { return ""; }
    }

    private static bool RegFlag(RegistryKey key, string name)
    {
        try
        {
            var v = key.GetValue(name);
            return v switch
            {
                int i => i == 1,
                long l => l == 1,
                string s => s.Trim() == "1",
                _ => false
            };
        }
        catch { return false; }
    }

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.GetFiles(dir, pattern); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.GetDirectories(dir); }
        catch { return Array.Empty<string>(); }
    }
}
