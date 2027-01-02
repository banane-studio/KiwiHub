using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KiwiHub;

/// <summary>Jeu detecte dans un lanceur externe (lecture seule, aucun compte ni identifiant de connexion).</summary>
public sealed class LauncherGame
{
    public string Launcher { get; set; } = "";
    public string Id { get; set; } = "";
    public string CatalogItemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string InstallDir { get; set; } = "";
    public string Exe { get; set; } = "";
}

/// <summary>Entree de registre abstraite ou testable (lecture seule).</summary>
public sealed record LauncherRegistryEntry(string Key, string Name, string InstallDir);

/// <summary>Validation stricte des identifiants et liste blanche fermee des protocoles de lanceurs.</summary>
public static class LauncherProtocol
{
    public const string Steam = "steam";
    public const string Epic = "epic";
    public const string Ubisoft = "ubisoft";
    public const string Rockstar = "rockstar";
    public const string Ea = "ea";

    public static readonly IReadOnlyList<string> SupportedLaunchers = new[] { Steam, Epic, Ubisoft, Rockstar, Ea };
    public static readonly IReadOnlyList<string> AllowedSchemes = new[] { "steam", "com.epicgames.launcher", "uplay" };

    public static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        foreach (var c in id)
        {
            if (c >= 'a' && c <= 'z') continue;
            if (c >= 'A' && c <= 'Z') continue;
            if (c >= '0' && c <= '9') continue;
            if (c == '-') continue;
            return false;
        }
        return true;
    }

    public static bool IsSteamAppId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 10) return false;
        foreach (var c in id) if (c < '0' || c > '9') return false;
        return int.TryParse(id, out var value) && value > 0;
    }

    public static bool IsProtocolLauncher(string? launcher) => launcher is Steam or Epic or Ubisoft;

    public static bool TrySteamRun(string? appId, out string uri)
    {
        uri = "";
        if (!IsSteamAppId(appId)) return false;
        uri = "steam://run/" + appId;
        return IsWhitelistedProtocolUri(uri, out _);
    }

    public static bool TrySteamInstall(string? appId, out string uri)
    {
        uri = "";
        if (!IsSteamAppId(appId)) return false;
        uri = "steam://install/" + appId;
        return IsWhitelistedProtocolUri(uri, out _);
    }

    public static bool TryEpicLaunch(string? appName, string? catalogItemId, out string uri)
    {
        uri = "";
        var id = IsValidId(appName) ? appName : (IsValidId(catalogItemId) ? catalogItemId : null);
        if (id == null) return false;
        uri = "com.epicgames.launcher://apps/" + id + "?action=launch&silent=true";
        return IsWhitelistedProtocolUri(uri, out _);
    }

    public static bool TryUbisoftLaunch(string? id, out string uri)
    {
        uri = "";
        if (!IsValidId(id)) return false;
        uri = "uplay://launch/" + id + "/0";
        return IsWhitelistedProtocolUri(uri, out _);
    }

    public static bool TryBuildLaunch(string? launcher, string? appName, string? catalogItemId, out string uri, out string reason)
    {
        uri = "";
        reason = "";
        switch ((launcher ?? "").ToLowerInvariant())
        {
            case Steam:
                if (TrySteamRun(appName, out uri)) return true;
                reason = "Identifiant Steam invalide.";
                return false;
            case Epic:
                if (TryEpicLaunch(appName, catalogItemId, out uri)) return true;
                reason = "Identifiant Epic Games invalide.";
                return false;
            case Ubisoft:
                if (TryUbisoftLaunch(appName, out uri)) return true;
                reason = "Identifiant Ubisoft Connect invalide.";
                return false;
            case Rockstar:
            case Ea:
                reason = "Protocole de lancement non verifie pour ce lanceur.";
                return false;
            default:
                reason = "Lanceur non pris en charge.";
                return false;
        }
    }

    /// <summary>Verifie qu'une URI de protocole correspond exactement a l'une des formes autorisees.</summary>
    public static bool IsWhitelistedProtocolUri(string? uri, out string scheme)
    {
        scheme = "";
        if (string.IsNullOrWhiteSpace(uri) || uri.Length > 200 || uri != uri.Trim()) return false;
        if (uri.Any(char.IsControl)) return false;
        const string steamRun = "steam://run/";
        const string steamInstall = "steam://install/";
        const string epicPrefix = "com.epicgames.launcher://apps/";
        const string epicSuffix = "?action=launch&silent=true";
        const string uplayPrefix = "uplay://launch/";
        if (uri.StartsWith(steamRun, StringComparison.Ordinal) && IsSteamAppId(uri[steamRun.Length..]))
        {
            scheme = "steam";
            return true;
        }
        if (uri.StartsWith(steamInstall, StringComparison.Ordinal) && IsSteamAppId(uri[steamInstall.Length..]))
        {
            scheme = "steam";
            return true;
        }
        if (uri.StartsWith(epicPrefix, StringComparison.Ordinal) && uri.EndsWith(epicSuffix, StringComparison.Ordinal))
        {
            var id = uri[epicPrefix.Length..^epicSuffix.Length];
            if (IsValidId(id))
            {
                scheme = "com.epicgames.launcher";
                return true;
            }
        }
        if (uri.StartsWith(uplayPrefix, StringComparison.Ordinal) && uri.EndsWith("/0", StringComparison.Ordinal))
        {
            var id = uri[uplayPrefix.Length..^2];
            if (IsValidId(id))
            {
                scheme = "uplay";
                return true;
            }
        }
        return false;
    }
}

/// <summary>Detection en lecture seule des jeux installes dans les lanceurs externes. Aucune ecriture, aucun compte.</summary>
public static class LauncherDetection
{
    public static List<LauncherGame> DetectAll()
    {
        var list = new List<LauncherGame>();
        AddSafe(list, DetectSteam);
        AddSafe(list, () => DetectEpic(DefaultEpicManifestDir()));
        AddSafe(list, () => DetectUbisoftFromEntries(DetectUbisoftFromRegistry()));
        AddSafe(list, () => DetectRockstarFromEntries(DetectRockstarFromRegistry()));
        AddSafe(list, () => DetectEaFromEntries(DetectEaFromRegistry()));
        return list;
    }

    private static void AddSafe(List<LauncherGame> list, Func<List<LauncherGame>> detect)
    {
        try { list.AddRange(detect()); }
        catch (Exception ex) { AppPaths.Log("Detection bibliotheque (" + detect.Method.Name + ") : " + ex.GetType().Name); }
    }

    // ---- Steam ----

    public static List<LauncherGame> DetectSteam() => DetectSteamFromRoots(DefaultSteamRoots());

    private static List<string> DefaultSteamRoots()
    {
        var roots = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string sp && sp.Length > 0)
            {
                var p = GameSources.NormalizeDir(sp.Replace('/', '\\'));
                if (p.Length > 0 && Directory.Exists(p)) roots.Add(p);
            }
        }
        catch { }
        foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            if (string.IsNullOrWhiteSpace(pf)) continue;
            var p = Path.Combine(pf, "Steam");
            if (Directory.Exists(p) && !roots.Contains(p, StringComparer.OrdinalIgnoreCase)) roots.Add(p);
        }
        return roots;
    }

    /// <summary>Analyse des racines Steam (dossiers contenant steamapps/libraryfolders.vdf). Lecture seule.</summary>
    public static List<LauncherGame> DetectSteamFromRoots(IEnumerable<string>? roots)
    {
        var result = new List<LauncherGame>();
        var libraries = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawRoot in roots ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(rawRoot)) continue;
            string root;
            try { root = GameSources.NormalizeDir(rawRoot); } catch { continue; }
            if (root.Length == 0 || !Directory.Exists(root)) continue;
            if (!libraries.Contains(root, StringComparer.OrdinalIgnoreCase)) libraries.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            string text;
            try { text = File.ReadAllText(vdf); } catch { continue; }
            var matches = Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            var foundPaths = new List<string>();
            foreach (Match m in matches)
            {
                var p = m.Groups[1].Value.Replace("\\\\", "\\");
                if (p.Length > 0) foundPaths.Add(p);
            }
            if (foundPaths.Count == 0)
            {
                // Ancien format : "1" "D:\\SteamLibrary"
                foreach (Match m in Regex.Matches(text, "\"\\d+\"\\s+\"([^\"]+)\""))
                {
                    var p = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (Path.IsPathFullyQualified(p)) foundPaths.Add(p);
                }
            }
            foreach (var p in foundPaths)
            {
                string lib;
                try { lib = GameSources.NormalizeDir(p); } catch { continue; }
                if (lib.Length == 0 || !Directory.Exists(lib)) continue;
                if (!libraries.Contains(lib, StringComparer.OrdinalIgnoreCase)) libraries.Add(lib);
            }
        }

        foreach (var lib in libraries)
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            string[] acfs;
            try { acfs = Directory.GetFiles(apps, "appmanifest_*.acf"); } catch { continue; }
            Array.Sort(acfs, StringComparer.OrdinalIgnoreCase);
            foreach (var acf in acfs)
            {
                string text;
                try { text = File.ReadAllText(acf); } catch { continue; }
                var appIdM = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"");
                var nameM = Regex.Match(text, "\"name\"\\s+\"([^\"]*)\"");
                var dirM = Regex.Match(text, "\"installdir\"\\s+\"([^\"]*)\"");
                if (!appIdM.Success || !dirM.Success) continue;
                var appId = appIdM.Groups[1].Value;
                var installDirName = dirM.Groups[1].Value.Trim();
                if (!LauncherProtocol.IsSteamAppId(appId) || !IsSafeFolderSegment(installDirName)) continue;
                string installDir;
                try { installDir = GameSources.NormalizeDir(Path.Combine(apps, "common", installDirName)); } catch { continue; }
                if (installDir.Length == 0 || !Directory.Exists(installDir)) continue;
                if (!seenIds.Add(appId)) continue;
                var rawName = nameM.Success && nameM.Groups[1].Value.Trim().Length > 0 ? nameM.Groups[1].Value.Trim() : installDirName;
                if (GameSources.IsNonGameName(rawName)) continue;
                string exe = "";
                try
                {
                    var likely = GameDetector.FindLikelyExe(installDir, rawName, installDirName, 2);
                    if (!string.IsNullOrWhiteSpace(likely)) exe = likely!;
                }
                catch { }
                result.Add(new LauncherGame
                {
                    Launcher = LauncherProtocol.Steam,
                    Id = appId,
                    Name = GameDetector.CleanGameName(rawName),
                    InstallDir = installDir,
                    Exe = exe
                });
            }
        }
        return result.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsSafeFolderSegment(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200) return false;
        var n = name.Trim();
        if (n != name || n == "." || n == "..") return false;
        if (n.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return false;
        if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        return string.Equals(Path.GetFileName(n), n, StringComparison.Ordinal);
    }

    // ---- Epic Games ----

    public static string DefaultEpicManifestDir() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Epic", "EpicGamesLauncher", "Data", "Manifests");

    public static LauncherGame? ParseEpicManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        string Str(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        var name = Str("DisplayName");
        var rawLoc = Str("InstallLocation");
        var launch = Str("LaunchExecutable");
        var appName = Str("AppName");
        var catalogItemId = Str("CatalogItemId");
        if (name.Length == 0 || rawLoc.Length == 0 || GameSources.IsNonGameName(name)) return null;
        string loc;
        try { loc = GameSources.NormalizeDir(rawLoc); } catch { return null; }
        if (loc.Length == 0 || !Directory.Exists(loc)) return null;

        string exe = "";
        if (launch.Length > 0)
        {
            try
            {
                var cand = Path.GetFullPath(Path.Combine(loc, launch.Replace('/', '\\')));
                if (cand.StartsWith(loc + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(cand) && !GameDetector.IsExcludedExe(cand)) exe = cand;
            }
            catch { }
        }
        if (exe.Length == 0)
        {
            try
            {
                var likely = GameDetector.FindLikelyExe(loc, name, null, 3);
                if (!string.IsNullOrWhiteSpace(likely)) exe = likely!;
            }
            catch { }
        }
        return new LauncherGame
        {
            Launcher = LauncherProtocol.Epic,
            Id = LauncherProtocol.IsValidId(appName) ? appName : "",
            CatalogItemId = LauncherProtocol.IsValidId(catalogItemId) ? catalogItemId : "",
            Name = GameDetector.CleanGameName(name),
            InstallDir = loc,
            Exe = exe
        };
    }

    public static List<LauncherGame> DetectEpic(string manifestDir)
    {
        var result = new List<LauncherGame>();
        if (string.IsNullOrWhiteSpace(manifestDir) || !Directory.Exists(manifestDir)) return result;
        string[] files;
        try { files = Directory.GetFiles(manifestDir, "*.item"); } catch { return result; }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            try
            {
                var game = ParseEpicManifest(File.ReadAllText(file));
                if (game != null) result.Add(game);
            }
            catch { AppPaths.Log("Manifeste Epic ignore (illisible ou invalide)."); }
        }
        return result;
    }

    // ---- Entrees de registre (Ubisoft, Rockstar, EA) ----

    private static List<LauncherRegistryEntry> RegistryEntries(string subKey, string? nameValue, string dirValue, string? fallbackValue = null, bool registryRoot = false)
    {
        var entries = new List<LauncherRegistryEntry>();
        var views = new[] { RegistryView.Registry64, RegistryView.Registry32 };
        var paths = registryRoot ? new[] { subKey, @"SOFTWARE\WOW6432Node\" + subKey["SOFTWARE\\".Length..] } : new[] { subKey };
        foreach (var view in views)
        {
            foreach (var path in paths)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var root = baseKey.OpenSubKey(path);
                    if (root == null) continue;
                    foreach (var subName in root.GetSubKeyNames())
                    {
                        using var k = root.OpenSubKey(subName);
                        if (k == null) continue;
                        var dir = RegStr(k, dirValue);
                        if (dir.Length == 0 && fallbackValue != null) dir = RegStr(k, fallbackValue);
                        var name = nameValue != null ? RegStr(k, nameValue) : "";
                        entries.Add(new LauncherRegistryEntry(subName, name, dir));
                    }
                }
                catch { }
            }
        }
        return entries;
    }

    private static string RegStr(RegistryKey k, string name)
    {
        try { return k.GetValue(name) as string ?? ""; } catch { return ""; }
    }

    private static List<LauncherRegistryEntry> DetectEaFromRegistry() => RegistryEntries(@"SOFTWARE\EA Games", "DisplayName", "Install Dir", fallbackValue: "InstallLocation", registryRoot: true);

    private static List<LauncherRegistryEntry> DetectUbisoftFromRegistry() => RegistryEntries(@"SOFTWARE\Ubisoft\Launcher\Installs", "GameName", "InstallDir", registryRoot: true);

    private static List<LauncherRegistryEntry> DetectRockstarFromRegistry() => RegistryEntries(@"SOFTWARE\Rockstar Games", null, "InstallFolder", fallbackValue: "InstallFolder64", registryRoot: true);

    private static string CleanDir(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        try
        {
            var dir = GameSources.NormalizeDir(raw);
            return dir.Length > 0 && Directory.Exists(dir) ? dir : "";
        }
        catch { return ""; }
    }

    public static List<LauncherGame> DetectUbisoftFromEntries(IEnumerable<LauncherRegistryEntry>? entries)
    {
        var result = new List<LauncherGame>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries ?? Array.Empty<LauncherRegistryEntry>())
        {
            if (e == null) continue;
            var dir = CleanDir(e.InstallDir);
            if (dir.Length == 0 || !seen.Add(GameSources.NormalizeDir(dir).ToLowerInvariant())) continue;
            var folder = Path.GetFileName(dir.TrimEnd('\\'));
            var rawName = !string.IsNullOrWhiteSpace(e.Name) ? e.Name.Trim() : folder;
            if (rawName.Length == 0 || GameSources.IsNonGameName(rawName)) continue;
            var exe = "";
            try
            {
                var likely = GameDetector.FindLikelyExe(dir, rawName, folder, 4);
                if (!string.IsNullOrWhiteSpace(likely)) exe = likely!;
            }
            catch { }
            var id = e.Key != null ? e.Key.Trim() : "";
            result.Add(new LauncherGame
            {
                Launcher = LauncherProtocol.Ubisoft,
                Id = LauncherProtocol.IsValidId(id) ? id : "",
                Name = GameDetector.CleanGameName(rawName),
                InstallDir = dir,
                Exe = exe
            });
        }
        return result;
    }

    public static List<LauncherGame> DetectRockstarFromEntries(IEnumerable<LauncherRegistryEntry>? entries)
    {
        var result = new List<LauncherGame>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries ?? Array.Empty<LauncherRegistryEntry>())
        {
            if (e == null) continue;
            var dir = CleanDir(e.InstallDir);
            if (dir.Length == 0 || !seen.Add(GameSources.NormalizeDir(dir).ToLowerInvariant())) continue;
            var rawName = !string.IsNullOrWhiteSpace(e.Name) ? e.Name.Trim() : (e.Key ?? "").Trim();
            if (rawName.Length == 0 || GameSources.IsNonGameName(rawName)) continue;
            var exe = "";
            try
            {
                var likely = GameDetector.FindLikelyExe(dir, rawName, null, 3);
                if (!string.IsNullOrWhiteSpace(likely)) exe = likely!;
            }
            catch { }
            // Aucun protocole public de lancement direct n'est active pour Rockstar : l'identifiant n'est pas conserve.
            result.Add(new LauncherGame
            {
                Launcher = LauncherProtocol.Rockstar,
                Id = "",
                Name = GameDetector.CleanGameName(rawName),
                InstallDir = dir,
                Exe = exe
            });
        }
        return result;
    }

    public static List<LauncherGame> DetectEaFromEntries(IEnumerable<LauncherRegistryEntry>? entries)
    {
        var result = new List<LauncherGame>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries ?? Array.Empty<LauncherRegistryEntry>())
        {
            if (e == null) continue;
            var dir = CleanDir(e.InstallDir);
            if (dir.Length == 0 || !seen.Add(GameSources.NormalizeDir(dir).ToLowerInvariant())) continue;
            var folder = Path.GetFileName(dir.TrimEnd('\\'));
            var rawName = !string.IsNullOrWhiteSpace(e.Name) ? e.Name.Trim() : (!string.IsNullOrWhiteSpace(e.Key) ? e.Key.Trim() : folder);
            if (rawName.Length == 0 || GameSources.IsNonGameName(rawName)) continue;
            var exe = "";
            try
            {
                var likely = GameDetector.FindLikelyExe(dir, rawName, null, 3);
                if (!string.IsNullOrWhiteSpace(likely)) exe = likely!;
            }
            catch { }
            // Protocole EA non verifie : lancement par executable direct uniquement.
            result.Add(new LauncherGame
            {
                Launcher = LauncherProtocol.Ea,
                Id = "",
                Name = GameDetector.CleanGameName(rawName),
                InstallDir = dir,
                Exe = exe
            });
        }
        return result;
    }
}

/// <summary>Localisation des executables des lanceurs pour l'action « Ouvrir dans le lanceur ».</summary>
public static class LauncherPaths
{
    public static Dictionary<string, string> DetectAll()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var launcher in LauncherProtocol.SupportedLaunchers)
        {
            var path = FindLauncherExe(launcher);
            if (!string.IsNullOrWhiteSpace(path)) map[launcher] = path!;
        }
        return map;
    }

    public static string? FindLauncherExe(string? launcher)
    {
        try
        {
            switch ((launcher ?? "").ToLowerInvariant())
            {
                case LauncherProtocol.Steam:
                    return FirstExisting(SteamCandidates());
                case LauncherProtocol.Epic:
                    return FirstExisting(UnderProgramFiles("Epic Games\\Launcher\\Portal\\Binaries\\Win32\\EpicGamesLauncher.exe").Concat(UnderProgramFiles("Epic Games\\Launcher\\Portal\\Binaries\\Win64\\EpicGamesLauncher.exe")));
                case LauncherProtocol.Ubisoft:
                    return FirstExisting(UnderProgramFilesX86("Ubisoft\\Ubisoft Game Launcher\\UbisoftConnect.exe"));
                case LauncherProtocol.Ea:
                    return FirstExisting(UnderProgramFiles("Electronic Arts\\EA Desktop\\EA Desktop\\EAapp.exe").Concat(UnderProgramFilesX86("Origin\\Origin.exe")).ToArray());
                case LauncherProtocol.Rockstar:
                    return FirstExisting(RockstarCandidates());
                default:
                    return null;
            }
        }
        catch { return null; }
    }

    private static IEnumerable<string> SteamCandidates()
    {
        string? fromRegistry = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string sp && sp.Length > 0)
            {
                var dir = GameSources.NormalizeDir(sp.Replace('/', '\\'));
                if (dir.Length > 0) fromRegistry = Path.Combine(dir, "steam.exe");
            }
        }
        catch { }
        if (!string.IsNullOrWhiteSpace(fromRegistry)) yield return fromRegistry!;
        foreach (var p in UnderProgramFilesX86("Steam\\steam.exe").Concat(UnderProgramFiles("Steam\\steam.exe"))) yield return p;
    }

    private static IEnumerable<string> RockstarCandidates()
    {
        var found = new List<string>();
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                foreach (var sub in new[] { @"SOFTWARE\Rockstar Games\Launcher", @"SOFTWARE\WOW6432Node\Rockstar Games\Launcher" })
                {
                    try
                    {
                        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                        using var key = baseKey.OpenSubKey(sub);
                        if (key == null) continue;
                        foreach (var valueName in new[] { "InstallFolder", "InstallFolder64", "path" })
                        {
                            if (key.GetValue(valueName) is not string raw || raw.Length == 0) continue;
                            var dir = GameSources.NormalizeDir(raw.Replace('/', '\\'));
                            if (dir.Length > 0) found.Add(Path.Combine(dir, "Launcher.exe"));
                        }
                    }
                    catch { }
                }
            }
        }
        foreach (var p in found) yield return p;
        foreach (var p in UnderProgramFiles("Rockstar Games\\Launcher\\Launcher.exe")) yield return p;
    }

    private static IEnumerable<string> UnderProgramFiles(string relative)
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(pf)) yield return Path.Combine(pf, relative);
    }

    private static IEnumerable<string> UnderProgramFilesX86(string relative)
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(pf)) yield return Path.Combine(pf, relative);
    }

    private static string? FirstExisting(IEnumerable<string> candidates)
    {
        foreach (var c in candidates)
        {
            try { if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c; } catch { }
        }
        return null;
    }
}

/// <summary>Etat de la bibliotheque unifiee (jeux configures + jeux detectes dans les lanceurs).</summary>
public sealed class LibraryEntryDto
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Launcher { get; set; } = "";
    public string LauncherLabel { get; set; } = "";
    public string InstallDir { get; set; } = "";
    public bool IsConfigured { get; set; }
    public bool IsMinecraft { get; set; }
    public bool IsModdable { get; set; }
    public int Mods { get; set; }
    public string ActiveProfile { get; set; } = "";
    public string ArtworkDataUrl { get; set; } = "";
    public bool Favorite { get; set; }
    public bool CanLaunch { get; set; }
    public string LaunchMethod { get; set; } = "none";
    public string LaunchReason { get; set; } = "";
    public bool CanInstall { get; set; }
    public string InstallReason { get; set; } = "";
    public bool CanOpenFolder { get; set; }
    public string OpenFolderReason { get; set; } = "";
    public bool CanOpenInLauncher { get; set; }
    public string OpenInLauncherReason { get; set; } = "";
    public string Status { get; set; } = "unsupported";
    public string StatusReason { get; set; } = "";

    internal string LaunchUri { get; set; } = "";
    internal string LaunchExe { get; set; } = "";
    internal string LaunchWorkDir { get; set; } = "";
    public int? SteamAppId { get; set; }
}

public sealed class LibraryLauncherDto
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Detected { get; set; }
    public bool Supported { get; set; }
    public bool Protocol { get; set; }
    public string Note { get; set; } = "";
}

public sealed class LibraryDto
{
    public List<LibraryEntryDto> Entries { get; set; } = new();
    public List<LibraryLauncherDto> Launchers { get; set; } = new();
    public int Total { get; set; }
}

public sealed class LibraryActionResultDto
{
    public bool Ok { get; set; }
    public string Status { get; set; } = "error";
    public string Message { get; set; } = "";
    public string Command { get; set; } = "";
}

/// <summary>Fournisseurs de detection pour la bibliotheque (remplacables dans les auto-tests).</summary>
public sealed class LibraryEnvironment
{
    public Func<List<LauncherGame>> DetectGames { get; set; } = LauncherDetection.DetectAll;
    public Func<Dictionary<string, string>> DetectLauncherExes { get; set; } = LauncherPaths.DetectAll;
    public Func<IReadOnlySet<int>?> OwnedSteamAppIds { get; set; } = () => null;
}

/// <summary>Fusion sans doublon de la bibliotheque KiwiHub et des jeux detectes dans les lanceurs.</summary>
public static class GameLibrary
{
    public static string NormalizeDirKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            var full = Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\', '/');
            return full.Length == 0 ? "" : full.ToLowerInvariant();
        }
        catch { return ""; }
    }

    public static string NormalizeLauncher(string? launcher)
    {
        var l = (launcher ?? "").Trim().ToLowerInvariant();
        return l switch
        {
            "registry" or "disk" or "" => "manual",
            _ => l
        };
    }

    public static string LauncherLabel(string? launcher)
    {
        var l = NormalizeLauncher(launcher);
        return l switch
        {
            "manual" => "Hors launcher",
            _ => GameSources.OriginLabel(l)
        };
    }

    /// <summary>Cle de favori de bibliotheque (prefixe reserve lib:).</summary>
    public static bool IsLibraryFavoriteKey(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 120) return false;
        if (!key.StartsWith("lib:", StringComparison.Ordinal)) return false;
        if (key.Length <= 5) return false;
        foreach (var c in key)
        {
            if (c >= 'a' && c <= 'z') continue;
            if (c >= '0' && c <= '9') continue;
            if (c == ':' || c == '-') continue;
            return false;
        }
        return true;
    }

    public static List<string> LibraryFavoriteKeys(IEnumerable<string>? raw)
    {
        var result = new List<string>();
        if (raw == null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in raw)
        {
            var k = (item ?? "").Trim();
            if (!IsLibraryFavoriteKey(k)) continue;
            if (seen.Add(k)) result.Add(k);
            if (result.Count >= WebPrivacy.MaxFavorites) break;
        }
        return result;
    }

    private sealed class Builder
    {
        public LauncherGame? Detected;
        public GameConfig? Config;
        public string DirKey = "";
        public string Launcher = "manual";
        public string InstallDir = "";
        public string Exe = "";
    }

    public static LibraryDto Build(AppSettings? settings, IEnumerable<LauncherGame>? detected, IReadOnlyDictionary<string, string>? launcherExes, IReadOnlySet<int>? ownedSteamAppIds)
    {
        settings ??= new AppSettings();
        var exeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (launcherExes != null)
        {
            foreach (var kv in launcherExes)
            {
                if (!LauncherProtocol.SupportedLaunchers.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                if (!BridgeSecurity.IsSafeExecutablePath(kv.Value, out var full)) continue;
                exeMap[kv.Key.ToLowerInvariant()] = full;
            }
        }

        var builders = new List<Builder>();
        var byDir = new Dictionary<string, Builder>(StringComparer.OrdinalIgnoreCase);
        var byLauncherId = new Dictionary<string, Builder>(StringComparer.OrdinalIgnoreCase);
        var detList = (detected ?? Enumerable.Empty<LauncherGame>())
            .Where(g => g != null && !string.IsNullOrWhiteSpace(g.InstallDir))
            .Select(g =>
            {
                string dir;
                try { dir = GameSources.NormalizeDir(g.InstallDir); } catch { dir = ""; }
                return new LauncherGame
                {
                    Launcher = NormalizeLauncher(g.Launcher),
                    Id = g.Id ?? "",
                    CatalogItemId = g.CatalogItemId ?? "",
                    Name = (g.Name ?? "").Trim(),
                    InstallDir = dir,
                    Exe = (g.Exe ?? "").Trim()
                };
            })
            .Where(g => g.InstallDir.Length > 0 && LauncherProtocol.SupportedLaunchers.Contains(g.Launcher, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(g => GameSources.SourceRank(g.Launcher))
            .ToList();

        foreach (var det in detList)
        {
            var dirKey = NormalizeDirKey(det.InstallDir);
            if (dirKey.Length == 0) continue;
            if (byDir.TryGetValue(dirKey, out var existing))
            {
                FillDetected(existing, det);
                continue;
            }
            var rawFolder = "";
            try { rawFolder = Path.GetFileName(det.InstallDir.TrimEnd('\\')); } catch { }
            var b = new Builder
            {
                Detected = det,
                DirKey = dirKey,
                Launcher = det.Launcher.ToLowerInvariant(),
                InstallDir = det.InstallDir,
                Exe = det.Exe
            };
            if (b.Launcher == "manual" || b.Launcher.Length == 0) continue;
            _ = rawFolder;
            builders.Add(b);
            byDir[dirKey] = b;
            IndexLauncherId(byLauncherId, det, b);
        }

        foreach (var cfg in settings.Games)
        {
            if (cfg == null) continue;
            var cfgDir = "";
            if (!string.IsNullOrWhiteSpace(cfg.Exe))
            {
                try
                {
                    var exeFull = Path.GetFullPath(cfg.Exe.Trim().Trim('"'));
                    cfgDir = GameSources.NormalizeDir(Path.GetDirectoryName(exeFull) ?? "");
                }
                catch { cfgDir = ""; }
            }
            var cfgDirKey = NormalizeDirKey(cfgDir);
            Builder? b = null;
            if (cfgDirKey.Length > 0) byDir.TryGetValue(cfgDirKey, out b);
            if (b == null && cfg.SteamAppId is int sid && LauncherProtocol.IsSteamAppId(sid.ToString()))
                byLauncherId.TryGetValue("steam:" + sid, out b);
            if (b != null && b.Config != null) continue; // deja fusionne avec un autre jeu configure : pas de doublon
            if (b == null)
            {
                if (cfgDirKey.Length > 0 && byDir.ContainsKey(cfgDirKey)) continue;
                b = new Builder
                {
                    DirKey = cfgDirKey,
                    Launcher = NormalizeLauncher(cfg.Origin),
                    InstallDir = cfgDir,
                    Exe = (cfg.Exe ?? "").Trim()
                };
                builders.Add(b);
                if (cfgDirKey.Length > 0) byDir[cfgDirKey] = b;
            }
            b.Config = cfg;
            if (string.IsNullOrWhiteSpace(b.Exe) && !string.IsNullOrWhiteSpace(cfg.Exe)) b.Exe = cfg.Exe.Trim();
            if (string.IsNullOrWhiteSpace(b.InstallDir) && cfgDir.Length > 0) b.InstallDir = cfgDir;
            if (b.Detected == null && !LauncherProtocol.SupportedLaunchers.Contains(b.Launcher, StringComparer.OrdinalIgnoreCase)) b.Launcher = NormalizeLauncher(cfg.Origin);
        }

        var entries = new List<LibraryEntryDto>();
        foreach (var b in builders)
        {
            var dto = BuildEntry(b, exeMap, ownedSteamAppIds, out _);
            entries.Add(dto);
        }

        var validFavoriteKeys = settings.Games.Select(g => g.Key)
            .Concat(entries.Select(e => e.Key))
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var favorites = WebPrivacy.NormalizeFavoriteKeys(settings.WebFavoriteGames, validFavoriteKeys);
        var favSet = new HashSet<string>(favorites, StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries) e.Favorite = favSet.Contains(e.Key);

        var ordered = entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Key, StringComparer.OrdinalIgnoreCase).ToList();
        var launcherIds = LauncherProtocol.SupportedLaunchers.ToList();
        foreach (var e in ordered)
        {
            if (!launcherIds.Contains(e.Launcher, StringComparer.OrdinalIgnoreCase)) launcherIds.Add(e.Launcher);
        }
        var launchers = new List<LibraryLauncherDto>();
        foreach (var id in launcherIds)
        {
            var key = id.ToLowerInvariant();
            var supported = LauncherProtocol.SupportedLaunchers.Contains(key, StringComparer.OrdinalIgnoreCase);
            var protocol = LauncherProtocol.IsProtocolLauncher(key);
            launchers.Add(new LibraryLauncherDto
            {
                Id = key,
                Label = LauncherLabel(key),
                Detected = ordered.Any(e => e.Launcher.Equals(key, StringComparison.OrdinalIgnoreCase)) || exeMap.ContainsKey(key),
                Supported = supported,
                Protocol = protocol,
                Note = supported ? LauncherNote(key) : "Lanceur non pris en charge par la detection automatique."
            });
        }

        return new LibraryDto { Entries = ordered, Launchers = launchers, Total = ordered.Count };
    }

    private static void FillDetected(Builder b, LauncherGame det)
    {
        if (b.Detected == null) { b.Detected = det; return; }
        var d = b.Detected;
        if (string.IsNullOrWhiteSpace(d.Id) && !string.IsNullOrWhiteSpace(det.Id)) d.Id = det.Id;
        if (string.IsNullOrWhiteSpace(d.CatalogItemId) && !string.IsNullOrWhiteSpace(det.CatalogItemId)) d.CatalogItemId = det.CatalogItemId;
        if (string.IsNullOrWhiteSpace(d.Name) && !string.IsNullOrWhiteSpace(det.Name)) d.Name = det.Name;
        if (string.IsNullOrWhiteSpace(d.Exe) && !string.IsNullOrWhiteSpace(det.Exe)) d.Exe = det.Exe;
    }

    private static void IndexLauncherId(Dictionary<string, Builder> map, LauncherGame det, Builder b)
    {
        if (!string.IsNullOrWhiteSpace(det.Id))
        {
            var k = det.Launcher.ToLowerInvariant() + ":" + det.Id.ToLowerInvariant();
            if (!map.ContainsKey(k)) map[k] = b;
        }
        if (det.Launcher.Equals(LauncherProtocol.Epic, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(det.CatalogItemId))
        {
            var k = "epic:" + det.CatalogItemId.ToLowerInvariant();
            if (!map.ContainsKey(k)) map[k] = b;
        }
    }

    private static string BuildLibraryKey(string launcher, LauncherGame? det, string dirKey)
    {
        var l = NormalizeLauncher(launcher);
        if (det != null)
        {
            var id = l switch
            {
                LauncherProtocol.Steam or LauncherProtocol.Ubisoft => det.Id,
                LauncherProtocol.Epic => LauncherProtocol.IsValidId(det.Id) ? det.Id : det.CatalogItemId,
                _ => ""
            };
            if (l is LauncherProtocol.Steam or LauncherProtocol.Epic or LauncherProtocol.Ubisoft && LauncherProtocol.IsValidId(id))
                return ("lib:" + l + ":" + id.ToLowerInvariant());
        }
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(dirKey));
        var hash = Convert.ToHexString(bytes, 0, 6).ToLowerInvariant();
        return "lib:" + l + ":d" + hash;
    }

    private static LibraryEntryDto BuildEntry(Builder b, IReadOnlyDictionary<string, string> exeMap, IReadOnlySet<int>? ownedSteamIds, out string dir)
    {
        var det = b.Detected;
        var cfg = b.Config;
        var launcher = b.Launcher.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(launcher)) launcher = "manual";
        dir = b.InstallDir;
        var name = cfg != null && !string.IsNullOrWhiteSpace(cfg.Name) ? cfg.Name.Trim()
            : (det != null && !string.IsNullOrWhiteSpace(det.Name) ? det.Name.Trim() : "");
        if (name.Length == 0)
        {
            try { name = Path.GetFileName((dir ?? "").TrimEnd('\\')); } catch { }
            if (string.IsNullOrWhiteSpace(name)) name = LauncherLabel(launcher);
        }
        var key = cfg != null && !string.IsNullOrWhiteSpace(cfg.Key) ? cfg.Key : BuildLibraryKey(launcher, det, b.DirKey);

        string activeProfile = "";
        int mods = 0;
        bool isMinecraft = false;
        bool isModdable = false;
        var artwork = "";
        if (cfg != null)
        {
            isMinecraft = cfg.IsMinecraft;
            try
            {
                isModdable = isMinecraft || Loaders.For(cfg).Id != Loaders.None.Id;
                var names = ProfileManager.List(cfg);
                activeProfile = cfg.LastProfile != null && names.Contains(cfg.LastProfile) ? cfg.LastProfile : (names.FirstOrDefault() ?? "");
                if (activeProfile.Length > 0)
                    mods = InstalledStore.Load(ProfileManager.Dir(cfg, activeProfile)).Count;
            }
            catch { activeProfile = ""; mods = 0; }
            try { artwork = GameArtwork.GetDataUrl(cfg); } catch { artwork = ""; }
        }

        var dto = new LibraryEntryDto
        {
            Key = key,
            Name = name,
            Launcher = launcher,
            LauncherLabel = LauncherLabel(launcher),
            InstallDir = dir ?? "",
            IsConfigured = cfg != null,
            IsMinecraft = isMinecraft,
            IsModdable = isModdable,
            Mods = mods,
            ActiveProfile = activeProfile,
            ArtworkDataUrl = artwork
        };

        // --- Lancement ---
        var method = "none";
        var reason = "";
        string protocolUri = "";
        string protocolReason = "";
        var protocolOk = false;
        var directExe = "";
        if (det != null)
        {
            if (LauncherProtocol.IsProtocolLauncher(det.Launcher))
            {
                protocolOk = LauncherProtocol.TryBuildLaunch(det.Launcher, det.Id, det.CatalogItemId, out protocolUri, out protocolReason)
                             && LauncherProtocol.IsWhitelistedProtocolUri(protocolUri, out _);
            }
            else
            {
                protocolReason = "Protocole de lancement non verifie pour ce lanceur.";
            }
            if (!string.IsNullOrWhiteSpace(b.Exe) && BridgeSecurity.IsSafeExecutablePath(b.Exe, out var direct))
                directExe = direct;
        }
        var configExeOk = false;
        if (cfg != null)
        {
            if (cfg.IsMinecraft) configExeOk = true;
            else if (!string.IsNullOrWhiteSpace(cfg.Exe) && BridgeSecurity.IsSafeExecutablePath(cfg.Exe, out _)) configExeOk = true;
        }
        if (cfg != null && configExeOk)
        {
            dto.CanLaunch = true;
            method = "game";
            reason = "Lancement depuis KiwiHub" + (activeProfile.Length > 0 ? " avec le profil « " + activeProfile + " »." : ".");
        }
        else if (protocolOk)
        {
            dto.CanLaunch = true;
            method = "protocol";
            reason = "Lancement via " + LauncherLabel(launcher) + " (protocole verifie).";
        }
        else if (directExe.Length > 0)
        {
            dto.CanLaunch = true;
            method = "exe";
            reason = "Lancement direct de l'executable.";
        }
        else
        {
            method = "none";
            if (det != null)
            {
                if (LauncherProtocol.IsProtocolLauncher(det.Launcher))
                    reason = "Identifiant de lancement invalide et executable introuvable.";
                else
                    reason = protocolReason + " Et executable introuvable.";
            }
            else
            {
                reason = "Executable du jeu introuvable.";
            }
        }
        dto.LaunchMethod = method;
        dto.LaunchReason = reason;
        dto.LaunchUri = protocolUri;
        dto.LaunchExe = directExe;
        if (method == "exe" && directExe.Length > 0)
        {
            try { dto.LaunchWorkDir = Path.GetDirectoryName(directExe) ?? ""; } catch { dto.LaunchWorkDir = ""; }
        }
        dto.Status = dto.CanLaunch ? "ready" : "unsupported";
        dto.StatusReason = reason;

        // --- Installation Steam (uniquement si liste locale des jeux possedes fournie) ---
        int? steamId = null;
        if (det != null && LauncherProtocol.IsSteamAppId(det.Id) && int.TryParse(det.Id, out var parsedDet)) steamId = parsedDet;
        else if (cfg?.SteamAppId is int cfgSteam && cfgSteam > 0) steamId = cfgSteam;
        // Expose l'identifiant Steam pour la recherche de prix (jeux configures et detectes, tous lanceurs).
        dto.SteamAppId = steamId;
        if (launcher == LauncherProtocol.Steam && steamId is int ownedId && LauncherProtocol.TrySteamInstall(ownedId.ToString(), out var installUri)
            && LauncherProtocol.IsWhitelistedProtocolUri(installUri, out _)
            && ownedSteamIds != null && ownedSteamIds.Contains(ownedId))
        {
            dto.CanInstall = true;
            dto.InstallReason = "Installation via Steam.";
        }
        else
        {
            dto.CanInstall = false;
            dto.InstallReason = launcher != LauncherProtocol.Steam
                ? "Installation disponible uniquement pour Steam."
                : steamId == null
                    ? "Identifiant Steam invalide."
                    : "Installation indisponible : liste locale des jeux possedes introuvable.";
        }

        // --- Dossier d'installation ---
        dto.CanOpenFolder = !string.IsNullOrWhiteSpace(dto.InstallDir) && BridgeSecurity.IsSafeFolderPath(dto.InstallDir);
        dto.OpenFolderReason = dto.CanOpenFolder ? "Ouvrir le dossier d'installation." : "Dossier d'installation introuvable.";

        // --- Ouvrir dans le lanceur ---
        var known = LauncherProtocol.SupportedLaunchers.Contains(launcher, StringComparer.OrdinalIgnoreCase);
        if (known && exeMap.TryGetValue(launcher, out var lexe) && BridgeSecurity.IsSafeExecutablePath(lexe, out _))
        {
            dto.CanOpenInLauncher = true;
            dto.OpenInLauncherReason = "Ouvrir " + LauncherLabel(launcher) + ".";
        }
        else
        {
            dto.CanOpenInLauncher = false;
            dto.OpenInLauncherReason = !known ? "Lanceur non pris en charge." : "Lanceur introuvable sur ce PC.";
        }
        return dto;
    }

    private static string LauncherNote(string id) => id switch
    {
        LauncherProtocol.Steam => "Lancement via protocole Steam (steam://run). Installation via steam://install uniquement si la liste locale des jeux possedes est disponible.",
        LauncherProtocol.Epic => "Lancement via protocole Epic Games.",
        LauncherProtocol.Ubisoft => "Lancement via protocole Ubisoft Connect.",
        LauncherProtocol.Ea => "Protocole EA non verifie : lancement par executable direct uniquement, sinon jeu non pris en charge.",
        LauncherProtocol.Rockstar => "Protocole Rockstar non verifie : lancement par executable direct uniquement, sinon jeu non pris en charge.",
        _ => "Lanceur non pris en charge par la detection automatique."
    };
}
