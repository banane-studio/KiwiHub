using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace KiwiHub;

public static class AppPaths
{
    private static string? _root;
    private static readonly string RoamingRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KiwiHub");

    /// <summary>Mode portable : fichier "portable.txt" a cote de l'exe (ou variable KIWIHUB_PORTABLE=1) -> donnees dans KiwiHubData\ a cote de l'exe.</summary>
    public static string? RootOverride { get; set; } // tests uniquement

    public static string Root => RootOverride ?? (_root ??= ResolveRoot(AppContext.BaseDirectory));

    public static string ResolveRoot(string baseDir)
    {
        bool portable = File.Exists(Path.Combine(baseDir, "portable.txt"))
            || Environment.GetEnvironmentVariable("KIWIHUB_PORTABLE") == "1";
        return portable ? Path.Combine(baseDir, "KiwiHubData") : RoamingRoot;
    }

    public static bool IsPortable => !Root.Equals(RoamingRoot, StringComparison.OrdinalIgnoreCase);
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string LogFile => Path.Combine(Root, "kiwihub.log");
    public static string ProfilesRoot(string gameKey) => Path.Combine(Root, "profiles", gameKey);
    public static string BackupsRoot => Path.Combine(Root, "backups");
    public static string ExportsDir => Path.Combine(Root, "exports");

    public static void Ensure() => Directory.CreateDirectory(Root);

    private const long MaxLogBytes = 1L * 1024 * 1024; // rotation simple au-dela de 1 Mo

    public static void Log(string message)
    {
        try
        {
            Ensure();
            var info = new FileInfo(LogFile);
            if (info.Exists && info.Length > MaxLogBytes)
            {
                var old = LogFile + ".1";
                try
                {
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(LogFile, old);
                }
                catch { }
            }
            File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch
        {
            // ignore logging failures
        }
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };
        // Ancien champ en clair conserve uniquement en lecture pour la migration DPAPI ; jamais reserialise.
        options.TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                static typeInfo =>
                {
                    if (typeInfo.Type != typeof(AppSettings)) return;
                    foreach (var property in typeInfo.Properties)
                    {
                        if (string.Equals(property.Name, "CurseForgeApiKey", StringComparison.OrdinalIgnoreCase))
                            property.ShouldSerialize = static (_, _) => false;
                    }
                }
            }
        };
        return options;
    }

    public static AppSettings Load()
    {
        AppPaths.Ensure();
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8);
                int version = 0;
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    foreach (var p in doc.RootElement.EnumerateObject())
                    {
                        if (p.NameEquals("Version") || p.Name.Equals("Version", StringComparison.OrdinalIgnoreCase))
                        {
                            if (p.Value.ValueKind == JsonValueKind.Number) version = p.Value.GetInt32();
                            break;
                        }
                    }
                }
                catch { }

                if (version < 2)
                {
                    var backup = Path.Combine(AppPaths.Root, "settings.v1.bak.json");
                    if (!File.Exists(backup)) File.Copy(AppPaths.SettingsFile, backup, true);
                    AppPaths.Log("Migration settings.json v" + version + " -> v2 (sauvegarde : " + backup + ")");
                }

                var loaded = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (loaded is { Games.Count: > 0 })
                {
                    bool keyChanged = MigrateCurseForgeKey(loaded, out bool keyMigrationFailed);
                    bool changed = Migrate(loaded);
                    if ((changed || keyChanged) && !keyMigrationFailed) Save(loaded);
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lecture settings.json impossible : " + ex.Message);
        }

        var settings = CreateDefault();
        Save(settings);
        return settings;
    }

    /// <summary>Chiffre une ancienne cle CurseForge en clair (DPAPI) apres sauvegarde settings.json.bak, puis retire la valeur du fichier. Idempotent.</summary>
    private static bool MigrateCurseForgeKey(AppSettings s, out bool failed)
    {
        failed = false;
        var legacy = (s.CurseForgeApiKey ?? "").Trim();
        if (legacy.Length == 0)
        {
            if (s.CurseForgeApiKey == null) return false;
            s.CurseForgeApiKey = null;
            return true;
        }
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".bak", true);
            CurseForgeKeyStore.Save(legacy);
            s.CurseForgeApiKey = null;
            AppPaths.Log("Migration settings.json : cle API CurseForge chiffree (DPAPI), sauvegarde settings.json.bak, valeur en clair retiree.");
            return true;
        }
        catch (Exception ex)
        {
            s.CurseForgeApiKey = null;
            failed = true;
            AppPaths.Log("Migration cle API CurseForge impossible (DPAPI) : " + ex.GetType().Name);
            return false;
        }
    }

    private static bool Migrate(AppSettings s)
    {
        bool changed = false;
        if (s.Version < 2) { s.Version = 2; changed = true; }
        if (s.Version < 3) { s.Version = 3; changed = true; }
        if (s.Links == null) { s.Links = new(); changed = true; }
        if (s.ScanIgnored == null) { s.ScanIgnored = new(); changed = true; }
        if (s.ScanCache == null) { s.ScanCache = new(); changed = true; }
        if (s.Favorites == null) { s.Favorites = new(); changed = true; }
        if (s.Modules == null) { s.Modules = new(); changed = true; }
        var webLevel = WebPrivacy.NormalizeLevel(s.WebTrackingLevel);
        if (!string.Equals(s.WebTrackingLevel, webLevel, StringComparison.Ordinal)) { s.WebTrackingLevel = webLevel; changed = true; }
        if (s.WebFavoriteGames == null) { s.WebFavoriteGames = new(); changed = true; }
        var priceCountry = PriceSettings.NormalizeCountry(s.PriceCountry);
        if (!string.Equals(s.PriceCountry, priceCountry, StringComparison.Ordinal)) { s.PriceCountry = priceCountry; changed = true; }
        var priceOrder = PriceSettings.NormalizeProviderOrder(s.PriceProviderOrder);
        if (s.PriceProviderOrder == null || !priceOrder.SequenceEqual(s.PriceProviderOrder, StringComparer.Ordinal)) { s.PriceProviderOrder = priceOrder; changed = true; }

        foreach (var g in s.Games)
        {
            if (string.IsNullOrWhiteSpace(g.Loader))
            {
                g.Loader = Loaders.InferFromDoorstop(g.DoorstopFiles ?? new List<string>());
                changed = true;
            }
            if (string.IsNullOrWhiteSpace(g.Kind)) { g.Kind = "thunderstore"; changed = true; }
            if (g.DoorstopFiles == null) { g.DoorstopFiles = new(); changed = true; }
            if (g.LaunchModdedArgs == null) { g.LaunchModdedArgs = ""; changed = true; }
            if (g.LaunchVanillaArgs == null) { g.LaunchVanillaArgs = ""; changed = true; }
            if (string.IsNullOrWhiteSpace(g.ModrinthProjectType)) { g.ModrinthProjectType = "mod"; changed = true; }
            if (string.IsNullOrWhiteSpace(g.MinecraftLoader)) { g.MinecraftLoader = "Fabric"; changed = true; }
            if (g.Origin == null) { g.Origin = ""; changed = true; }
            if (g.Engine == null) { g.Engine = ""; changed = true; }
            if (g.AntiCheat == null) { g.AntiCheat = ""; changed = true; }
            if (g.MinecraftLaunchVersion == null) { g.MinecraftLaunchVersion = ""; changed = true; }
            if (g.MinecraftUsername == null) { g.MinecraftUsername = ""; changed = true; }
            if (g.MinecraftJavaPath == null) { g.MinecraftJavaPath = ""; changed = true; }
            if (g.MinecraftJvmArgs == null) { g.MinecraftJvmArgs = ""; changed = true; }
            // Anciens jeux (v0.6) sans moteur renseigne : detection unique (lecture seule de l'exe).
            if (string.IsNullOrWhiteSpace(g.Engine) && !string.IsNullOrWhiteSpace(g.Exe) && File.Exists(g.Exe))
            {
                try
                {
                    var det = GameDetector.DetectFromExe(g.Exe);
                    if (!string.IsNullOrWhiteSpace(det.Engine)) g.Engine = det.Engine;
                    if (string.IsNullOrWhiteSpace(g.AntiCheat)) g.AntiCheat = det.AntiCheat;
                    changed = true;
                }
                catch { }
            }
            if (g.IsMinecraft && !g.Loader.Equals(Loaders.MinecraftMods.Id, StringComparison.OrdinalIgnoreCase))
            {
                g.Loader = Loaders.MinecraftMods.Id;
                changed = true;
            }
            // Sons Of The Forest existe sur Nexus Mods : liaison automatique si aucun domaine n'est configure.
            if (string.IsNullOrWhiteSpace(g.NexusGameDomain)
                && (g.Key.Equals("sotf", StringComparison.OrdinalIgnoreCase)
                    || (g.Community ?? "").Equals("sons-of-the-forest", StringComparison.OrdinalIgnoreCase)
                    || (g.Name ?? "").Equals("Sons Of The Forest", StringComparison.OrdinalIgnoreCase)))
            {
                g.NexusGameDomain = "sonsoftheforest";
                changed = true;
            }
        }

        var validWebFavorites = s.Games.Select(g => g.Key).Concat(GameLibrary.LibraryFavoriteKeys(s.WebFavoriteGames));
        var normalizedWebFavorites = WebPrivacy.NormalizeFavoriteKeys(s.WebFavoriteGames, validWebFavorites);
        if (s.WebFavoriteGames == null || !normalizedWebFavorites.SequenceEqual(s.WebFavoriteGames, StringComparer.Ordinal))
        {
            s.WebFavoriteGames = normalizedWebFavorites;
            changed = true;
        }

        // Jeux ajoutes automatiquement une seule fois s'ils sont presents sur la machine (jamais dupliques).
        foreach (var added in BuiltInGames())
        {
            bool exists = s.Games.Any(g => g.Key.Equals(added.Key, StringComparison.OrdinalIgnoreCase)
                || (added.Key == "content-warning" && (g.Key.Equals("cw", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(g.Community, added.Community, StringComparison.OrdinalIgnoreCase)))
                || (!string.IsNullOrWhiteSpace(g.Community) && g.Community.Equals(added.Community, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(added.Community)));
            if (exists || !File.Exists(added.Exe)) continue;
            s.Games.Add(added);
            changed = true;
        }
        return changed;
    }

    /// <summary>Jeux connus de KiwiHub (ajoutes a settings.json s'ils sont installes).</summary>
    public static List<GameConfig> BuiltInGames() => new()
    {
        DefaultContentWarning(),
        DefaultScheduleI(),
        DefaultGangBeasts(),
        DefaultRaft(),
        DefaultHowToFish()
    };

    public static void Save(AppSettings settings)
    {
        try
        {
            AppPaths.Ensure();
            var json = JsonSerializer.Serialize(settings, Options);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, AppPaths.SettingsFile, true);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Ecriture settings.json impossible : " + ex.Message);
        }
    }

    private static AppSettings CreateDefault()
    {
        var sotfTmm = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Thunderstore Mod Manager", "DataFolder", "SonsOfTheForest", "profiles");

        var game = new GameConfig
        {
            Key = "sotf",
            Name = "Sons Of The Forest",
            Exe = DetectExe(new[]
            {
                @"C:\Jeux\Sons Of The Forest\SonsOfTheForest.exe",
                @"C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest\SonsOfTheForest.exe"
            }),
            Community = "sons-of-the-forest",
            NexusGameDomain = "sonsoftheforest",
            Loader = Loaders.BepInExIL2CPP.Id,
            SteamAppId = 1326470,
            LaunchModdedArgs = "--doorstop-enabled true --doorstop-target-assembly \"{profile}\\BepInEx\\core\\BepInEx.Unity.IL2CPP.dll\"",
            LaunchVanillaArgs = "--doorstop-enabled false",
            DoorstopFiles = new List<string> { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "baselib.dll", "dotnet" },
            ProfileRoot = Directory.Exists(sotfTmm) ? sotfTmm : null,
            LastProfile = Directory.Exists(Path.Combine(sotfTmm, "test")) ? "test" : null
        };

        var games = new List<GameConfig> { game };
        var cw = DefaultContentWarning();
        if (File.Exists(cw.Exe)) games.Add(cw);

        return new AppSettings
        {
            Version = 2,
            Games = games,
            LastGameKey = game.Key
        };
    }

    private static GameConfig DefaultContentWarning()
    {
        var tmm = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Thunderstore Mod Manager", "DataFolder", "ContentWarning", "profiles");
        return new GameConfig
        {
            Key = "content-warning",
            Name = "Content Warning",
            Exe = DetectExe(new[] { @"C:\Jeux\Content Warning\Content Warning.exe" }),
            Community = "content-warning",
            Loader = Loaders.BepInExMono.Id,
            SteamAppId = null,
            SteamMode = SteamMode.Never,
            LaunchModdedArgs = "",
            LaunchVanillaArgs = "--doorstop-enabled false",
            DoorstopFiles = new List<string> { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" },
            ProfileRoot = Directory.Exists(tmm) ? tmm : null,
            LastProfile = Directory.Exists(Path.Combine(tmm, "Default")) ? "Default" : null
        };
    }

    private static GameConfig DefaultScheduleI() => new()
    {
        Key = "schedule-i",
        Name = "Schedule I",
        Exe = DetectExe(new[] { @"C:\Jeux\Schedule I\Schedule I.exe" }),
        Community = "schedule-i",
        Loader = Loaders.MelonLoader.Id,
        SteamAppId = null,
        SteamMode = SteamMode.Never,
        LaunchModdedArgs = "--melonloader.basedir \"{profile}\" --melonloader.nosfmanifest",
        LaunchVanillaArgs = "--no-mods",
        DoorstopFiles = new List<string> { "winhttp.dll" }
    };

    private static GameConfig DefaultGangBeasts() => new()
    {
        Key = "gang-beasts",
        Name = "Gang Beasts",
        Exe = DetectExe(new[] { @"C:\Jeux\Gang Beasts\Gang Beasts.exe" }),
        Community = "gang-beasts",
        Loader = Loaders.MelonLoader.Id,
        SteamAppId = null,
        SteamMode = SteamMode.Never,
        LaunchModdedArgs = "--melonloader.basedir \"{profile}\" --melonloader.nosfmanifest",
        LaunchVanillaArgs = "--no-mods",
        DoorstopFiles = new List<string> { "winhttp.dll" }
    };

    private static GameConfig DefaultRaft() => new()
    {
        Key = "raft",
        Name = "Raft",
        Exe = DetectExe(new[] { @"C:\Jeux\Raft\Raft.exe" }),
        Community = "raft",
        Loader = Loaders.BepInExMono.Id,
        SteamAppId = 648800,
        SteamMode = SteamMode.Never,
        LaunchModdedArgs = "",
        LaunchVanillaArgs = "--doorstop-enabled false",
        DoorstopFiles = new List<string> { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" }
    };

    private static GameConfig DefaultHowToFish() => new()
    {
        Key = "how-to-fish",
        Name = "How to Fish",
        Exe = DetectExe(new[] { @"C:\Jeux\How to Fish\How to Fish.exe" }),
        Community = "how-to-fish",
        Loader = Loaders.BepInExMono.Id,
        SteamAppId = null,
        SteamMode = SteamMode.Never,
        LaunchModdedArgs = "",
        LaunchVanillaArgs = "--doorstop-enabled false",
        DoorstopFiles = new List<string> { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" }
    };

    private static string DetectExe(string[] candidates)
    {
        foreach (var candidate in candidates)
            if (File.Exists(candidate))
                return candidate;
        return candidates[0];
    }

    /// <summary>Construit une configuration de jeu a partir d'un jeu detecte (cle unique, loader, arguments, origine).</summary>
    public static GameConfig FromDetected(DetectedGame d, IEnumerable<GameConfig> existing)
    {
        var others = existing.ToList();
        bool mc = d.IsMinecraft;
        var layout = mc ? Loaders.MinecraftMods : Loaders.Get(d.SuggestedLoader);
        var name = (d.Name ?? "").Trim();
        if (name.Length == 0) name = GameDetector.CleanGameName(Path.GetFileNameWithoutExtension(d.Exe));
        if (name.Length == 0) name = "Jeu";
        bool steam = string.Equals(d.Source, "steam", StringComparison.OrdinalIgnoreCase);
        var game = new GameConfig
        {
            Key = UniqueKey(SlugifyKey(name), others),
            Name = name,
            Exe = d.Exe,
            Kind = mc ? "minecraft" : "thunderstore",
            Loader = layout.Id,
            Community = mc ? "" : (d.Community ?? ""),
            SteamAppId = d.SteamAppId,
            SteamMode = steam && d.SteamAppId != null ? SteamMode.Auto : SteamMode.Never,
            LaunchModdedArgs = layout.DefaultModdedArgs,
            LaunchVanillaArgs = layout.DefaultVanillaArgs,
            DoorstopFiles = layout.DoorstopFiles.ToList(),
            Origin = d.Source ?? "",
            Engine = d.Engine ?? "",
            AntiCheat = d.AntiCheat ?? ""
        };
        if (mc) game.MinecraftVersion = d.MinecraftVersion ?? "";
        return game;
    }

    public static string UniqueKey(string baseKey, IEnumerable<GameConfig> existing)
    {
        var used = new HashSet<string>(existing.Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(baseKey)) return baseKey;
        for (int i = 2; i < 10000; i++)
        {
            var k = baseKey + "-" + i;
            if (!used.Contains(k)) return k;
        }
        return baseKey + "-" + Guid.NewGuid().ToString("N")[..6];
    }

    public static string SlugifyKey(string? name)
    {
        // "UnityMono" -> "Unity-Mono" avant normalisation (cles lisibles pour les jeux detectes)
        var s = System.Text.RegularExpressions.Regex.Replace((name ?? "").Trim(), "(?<=[a-z0-9])(?=[A-Z])", "-").ToLowerInvariant();
        try { s = s.Normalize(System.Text.NormalizationForm.FormD); } catch { }
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var key = sb.ToString().Trim('-');
        if (key.Length == 0) key = "jeu";
        if (key.Length > 48) key = key[..48].Trim('-');
        return key;
    }
}

public static class ProfileManager
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>Retourne null si le nom est valide, sinon un message d'erreur.</summary>
    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Nom de profil vide.";
        var n = name.Trim();
        if (n.Length > 64) return "Nom de profil trop long (64 caracteres max).";
        if (n == "." || n == "..") return "Nom de profil invalide.";
        if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "Nom de profil invalide (caracteres interdits).";
        if (n.Contains('/') || n.Contains('\\')) return "Nom de profil invalide (pas de separateur de chemin).";
        if (n.EndsWith(' ') || n.EndsWith('.')) return "Nom de profil invalide (ne doit pas finir par un espace ou un point).";
        if (Reserved.Contains(n.Split('.')[0])) return "Nom de profil reserve par Windows.";
        return null;
    }

    public static string RootFor(GameConfig game) =>
        string.IsNullOrWhiteSpace(game.ProfileRoot) ? AppPaths.ProfilesRoot(game.Key) : game.ProfileRoot!;

    public static List<string> List(GameConfig game)
    {
        var root = RootFor(game);
        if (!Directory.Exists(root)) return new List<string>();
        try
        {
            return Directory.GetDirectories(root)
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch { return new List<string>(); }
    }

    public static string Dir(GameConfig game, string profile)
    {
        var error = ValidateName(profile);
        if (error != null) throw new InvalidOperationException(error);
        var root = Path.GetFullPath(RootFor(game));
        var dir = Path.GetFullPath(Path.Combine(root, profile.Trim()));
        if (!dir.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Chemin de profil hors du dossier autorise.");
        return dir;
    }

    public static void Create(GameConfig game, string name)
    {
        Directory.CreateDirectory(Dir(game, name));
    }

    public static void Duplicate(GameConfig game, string source, string target)
    {
        var src = Dir(game, source);
        var dst = Dir(game, target);
        CopyDirectory(src, dst);
    }

    public static void Delete(GameConfig game, string name) => Directory.Delete(Dir(game, name), true);

    public static void Rename(GameConfig game, string source, string target) => Directory.Move(Dir(game, source), Dir(game, target));

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, target));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, target), true);
    }
}

public static class Launcher
{
    public static string ResolveArgs(GameConfig game, string profileDir, bool vanilla)
    {
        var layout = Loaders.For(game);
        if (vanilla)
        {
            var template = string.IsNullOrWhiteSpace(game.LaunchVanillaArgs) ? layout.DefaultVanillaArgs : game.LaunchVanillaArgs;
            return template.Replace("{profile}", profileDir);
        }
        var modded = string.IsNullOrWhiteSpace(game.LaunchModdedArgs) ? layout.DefaultModdedArgs : game.LaunchModdedArgs;
        return modded.Replace("{profile}", profileDir);
    }

    public static string Describe(GameConfig game, string profileDir, bool vanilla)
    {
        var args = ResolveArgs(game, profileDir, vanilla);
        return string.IsNullOrWhiteSpace(args) ? $"\"{game.Exe}\"" : $"\"{game.Exe}\" {args}";
    }

    public static void EnsureSteam(GameConfig game)
    {
        if (game.SteamMode == SteamMode.Never) return;
        if (game.SteamMode == SteamMode.Auto && game.SteamAppId is not int) return;
        if (Process.GetProcessesByName("steam").Length > 0) return;

        string? steamExe = null;
        foreach (var candidate in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steam.exe"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam", "steam.exe")
                 })
        {
            if (File.Exists(candidate)) { steamExe = candidate; break; }
        }

        if (steamExe == null)
        {
            AppPaths.Log("Steam introuvable, lancement sans Steam.");
            return;
        }

        AppPaths.Log(game.SteamAppId is int id ? $"Demarrage de Steam (appid {id})." : "Demarrage de Steam.");
        Process.Start(new ProcessStartInfo { FileName = steamExe, Arguments = "-silent", UseShellExecute = true });
        Thread.Sleep(6000);
    }

    public static Process? Launch(GameConfig game, string profileDir, bool vanilla)
    {
        if (!BridgeSecurity.IsSafeExecutablePath(game.Exe, out var exeFull))
            throw new InvalidOperationException("Executable de jeu refuse (chemin absolu .exe existant requis) : " + game.Exe);
        var args = ResolveArgs(game, profileDir, vanilla);
        if (!BridgeSecurity.IsSafeLaunchArgs(args))
            throw new InvalidOperationException("Arguments de lancement refuses (caracteres de controle ou longueur excessive).");
        EnsureSteam(game);
        var workDir = Path.GetDirectoryName(exeFull) ?? Environment.CurrentDirectory;
        AppPaths.Log($"Lancement : \"{exeFull}\" {args}");
        return Process.Start(new ProcessStartInfo
        {
            FileName = exeFull,
            Arguments = args,
            WorkingDirectory = workDir,
            UseShellExecute = false
        });
    }
}

/// <summary>Verifications faites avant un lancement modde (loader, mods, anti-triche).</summary>
public static class LaunchCheck
{
    /// <summary>Liste des problemes a confirmer avant de lancer ; vide = lancement direct.</summary>
    public static List<string> Problems(GameConfig game, string? profileDir, bool vanilla)
    {
        var list = new List<string>();
        if (vanilla) return list;
        if (!game.IsMinecraft)
        {
            if (!File.Exists(game.Exe)) { list.Add("Exécutable introuvable : " + game.Exe); return list; }
            var exeDir = Path.GetDirectoryName(game.Exe) ?? "";
            var anti = string.IsNullOrWhiteSpace(game.AntiCheat) ? GameDetector.DetectAntiCheat(exeDir) : game.AntiCheat;
            if (anti.Length > 0) list.Add($"Anti-triche détecté ({anti}) : le modding peut être bloqué ou entraîner un bannissement.");
        }
        if (string.IsNullOrWhiteSpace(profileDir) || !Directory.Exists(profileDir))
        {
            list.Add("Aucun profil sélectionné.");
            return list;
        }
        var layout = Loaders.For(game);
        var active = InstalledStore.Load(profileDir).Where(m => m.Enabled).ToList();
        if (layout.Id == Loaders.None.Id)
        {
            list.Add("Aucun outil de mods (loader) n'est configuré pour ce jeu : il se lancera sans mods.");
            return list;
        }
        if (layout.IsMinecraft)
        {
            if (active.Count == 0) list.Add("Aucun mod actif dans ce profil : Minecraft se lancera sans mods.");
            return list;
        }
        if (!HasLoader(profileDir, layout))
        {
            var det = UnityLoaders.DetectVariant(profileDir);
            var found = det.Variant.Length > 0 ? $" (variante détectée : {UnityLoaders.VariantName(det.Variant)})" : "";
            list.Add($"Le loader {layout.DisplayName} est absent ou incomplet dans le profil « {Path.GetFileName(profileDir)} »{found} : installe ou répare le pack depuis Mods installés (le lancement reste possible).");
        }
        if (active.Count == 0) list.Add("Aucun mod actif dans ce profil : le jeu se lancera sans mods.");
        else
        {
            int missing = active.Sum(m => m.Files.Count(f => !File.Exists(Path.Combine(profileDir, f))));
            if (missing > 0) list.Add($"{missing} fichier(s) de mods introuvables dans le profil (installation incomplète).");
        }
        return list;
    }

    /// <summary>Vrai si le profil contient une variante de loader complete (BepInEx 5/6 Mono, BepInEx 6 IL2CPP, MelonLoader).</summary>
    public static bool HasLoader(string profileDir, LoaderLayout layout)
    {
        try
        {
            if (!layout.InjectsGameDir) return true;
            return UnityLoaders.IsComplete(profileDir, layout);
        }
        catch { return false; }
    }
}

public static class SelfTest
{
    public static int Run(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub selftest");
        sb.AppendLine("settings: " + AppPaths.SettingsFile + " (v" + settings.Version + ")");
        sb.AppendLine("donnees: " + AppPaths.Root + (AppPaths.IsPortable ? " (mode portable)" : " (mode normal)"));

        sb.AppendLine("validation profils: " + (ProfileManager.ValidateName("ok") == null && ProfileManager.ValidateName("..\\evil") != null && ProfileManager.ValidateName("a/b") != null ? "OK" : "ECHEC"));

        foreach (var game in settings.Games)
        {
            var layout = Loaders.For(game);
            sb.AppendLine($"game: {game.Name} ({game.Key}) kind={game.Kind} loader={layout.Id} ({layout.DisplayName})");
            sb.AppendLine($"  exe: {game.Exe} exists={File.Exists(game.Exe)}");
            sb.AppendLine($"  community: {game.Community} steamAppId: {game.SteamAppId} steamMode: {game.SteamMode}");
            if (game.IsMinecraft)
                sb.AppendLine($"  minecraft: loader={game.MinecraftLoader} version={game.MinecraftVersion} projectType={game.ModrinthProjectType} cf={game.CurseForgeGameId}/{game.CurseForgeClassId}");
            var det = GameDetector.DetectFromExe(game.Exe);
            if (File.Exists(game.Exe))
                sb.AppendLine($"  detection: unity={det.Unity.IsUnity} backend={det.Unity.Backend} version={det.Unity.Version} engine={det.Engine} suggestedLoader={det.SuggestedLoader} steamApi={det.HasSteamApi} suggestedSteam={det.SuggestedSteamMode} appId={det.SteamAppId} antiCheat={(det.AntiCheat.Length > 0 ? det.AntiCheat : "aucun")}");
            else
                sb.AppendLine("  detection: exe introuvable");
            sb.AppendLine($"  origine: {GameSources.OriginLabel(game.Origin)} engine: {(game.Engine.Length > 0 ? game.Engine : "?")} favori: non");

            var root = ProfileManager.RootFor(game);
            sb.AppendLine($"  profiles root: {root} exists={Directory.Exists(root)}");

            var profiles = ProfileManager.List(game);
            sb.AppendLine("  profiles: " + (profiles.Count == 0 ? "(aucun)" : string.Join(", ", profiles)));

            var profile = game.LastProfile != null && profiles.Contains(game.LastProfile)
                ? game.LastProfile
                : profiles.FirstOrDefault();

            if (profile != null)
            {
                sb.AppendLine($"  selected profile: {profile}");
                sb.AppendLine("  modded:  " + Launcher.Describe(game, ProfileManager.Dir(game, profile), false));
                sb.AppendLine("  vanilla: " + Launcher.Describe(game, ProfileManager.Dir(game, profile), true));
            }

            var manifest = InjectionManager.LoadManifest(game);
            sb.AppendLine(manifest == null
                ? "  injection: aucune"
                : $"  injection: {manifest.Entries.Count} element(s), ecrits={manifest.Entries.Count(e => e.Written)}, sauvegarde={manifest.BackupDir}");
        }

        sb.AppendLine("sources: " + string.Join(", ", ModSources.All.Select(s => s.Id)));
        sb.AppendLine($"scan: auto={settings.AutoScan} caches={settings.ScanCache.Count} ignores={settings.ScanIgnored.Count} dernierScanProfond={(settings.LastDeepScanUtc?.ToString("u") ?? "jamais")} favoris={settings.Favorites.Count}");
        if (settings.Favorites.Count > 0) sb.AppendLine("  favoris: " + string.Join(", ", settings.Favorites));
        sb.AppendLine("CurseForge cle API: " + (CurseForgeKeyStore.HasKey ? "presente (masquee, DPAPI)" : "absente"));
        sb.AppendLine("RESULTAT : SUCCES");
        var text = sb.ToString();
        Console.Write(text);
        try { File.WriteAllText(Path.Combine(AppPaths.Root, "selftest.txt"), text, Encoding.UTF8); } catch { }
        return 0;
    }

    private static void Check(StringBuilder sb, ref int errors, string name, bool ok, string detail = "")
    {
        if (!ok) errors++;
        sb.AppendLine($"[{(ok ? "OK" : "ECHEC")}] {name} {(detail.Length > 0 ? "— " + detail : "")}".TrimEnd());
    }

    public static async Task<int> RunInstall(AppSettings settings)
    {
        var sb = new StringBuilder();
        var errors = 0;
        var game = settings.Games.FirstOrDefault(g => g.Key.Equals("sotf", StringComparison.OrdinalIgnoreCase)) ?? settings.Games.First();
        var profile = Path.Combine(AppPaths.Root, "selftest-profile");
        try
        {
            if (Directory.Exists(profile)) Directory.Delete(profile, true);
            Directory.CreateDirectory(profile);

            var result = await ModSources.Thunderstore.GetCatalogAsync(game, true);
            var catalog = result.Mods;
            Check(sb, ref errors, "catalogue", catalog.Count > 0, $"{catalog.Count} paquets");

            var nebula = catalog.FirstOrDefault(p => p.Name.Equals("Nebula_Menu", StringComparison.OrdinalIgnoreCase));
            Check(sb, ref errors, "paquet Nebula_Menu trouve", nebula != null, nebula?.DisplayVersion ?? "");
            if (nebula == null) return Finish(sb, errors, "selftest-install.txt");

            var progress = new Progress<string>(s => sb.AppendLine("  .. " + s));
            var done = await ModManager.InstallAsync(game, profile, ModSources.Thunderstore, catalog, nebula, progress);
            Check(sb, ref errors, "installation + dependances", done.Count >= 2, string.Join(", ", done));

            var mods = InstalledStore.Load(profile);
            var bep = mods.FirstOrDefault(m => m.Name.Contains("BepInEx", StringComparison.OrdinalIgnoreCase));
            var nm = mods.FirstOrDefault(m => m.Name.Equals("Nebula_Menu", StringComparison.OrdinalIgnoreCase));
            Check(sb, ref errors, "BepInEx installe", bep != null, bep?.VersionNumber ?? "");
            Check(sb, ref errors, "Nebula installe", nm != null, nm?.VersionNumber ?? "");
            Check(sb, ref errors, "core BepInEx present", File.Exists(Path.Combine(profile, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll")));
            Check(sb, ref errors, "NebulaMenu.dll present", nm != null && nm.Files.Any(f => f.EndsWith("NebulaMenu.dll", StringComparison.OrdinalIgnoreCase)));
            Check(sb, ref errors, "fichiers listes presents", mods.SelectMany(m => m.Files).All(f => File.Exists(Path.Combine(profile, f))));

            if (nm != null)
            {
                ModManager.SetEnabled(profile, nm, false);
                Check(sb, ref errors, "desactivation deplace les fichiers", !File.Exists(Path.Combine(profile, nm.Files[0])) &&
                      File.Exists(Path.Combine(profile, ".disabled", nm.Files[0])));
                Check(sb, ref errors, "installed.json reflete desactive", !InstalledStore.Load(profile).First(m => m.FullName == nm.FullName).Enabled);
                var nm2 = InstalledStore.Load(profile).First(m => m.FullName == nm.FullName);
                ModManager.SetEnabled(profile, nm2, true);
                Check(sb, ref errors, "reactivation restaure les fichiers", File.Exists(Path.Combine(profile, nm.Files[0])));
            }

            // Description detaillee Thunderstore (README officiel + cache)
            var details = await ModSources.Thunderstore.GetDetailsAsync(game, nebula, null);
            Check(sb, ref errors, "description detaillee Thunderstore", details.Markdown.Length > 200, $"{details.Markdown.Length} caracteres");

            // Zip-slip
            var evil = Path.Combine(Path.GetTempPath(), "kiwihub-evil-" + Guid.NewGuid().ToString("N") + ".zip");
            using (var zip = System.IO.Compression.ZipFile.Open(evil, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("BepInEx/../../evil.txt");
                await using var w = new StreamWriter(entry.Open());
                await w.WriteAsync("x");
            }
            var rejected = false;
            try { ModManager.ExtractZip(evil, profile); } catch (InvalidOperationException) { rejected = true; }
            Check(sb, ref errors, "zip-slip refuse", rejected);
            Check(sb, ref errors, "evil.txt non cree hors profil", !File.Exists(Path.Combine(profile, "..", "evil.txt")));
            try { File.Delete(evil); } catch { }

            // Import local dll
            var fakeDll = Path.Combine(Path.GetTempPath(), "KiwiTestMod-" + Guid.NewGuid().ToString("N") + ".dll");
            await File.WriteAllBytesAsync(fakeDll, new byte[] { 0x4D, 0x5A });
            var local = ModManager.ImportLocal(profile, fakeDll, Loaders.For(game));
            Check(sb, ref errors, "import local dll", local.Files.Count == 1 && File.Exists(Path.Combine(profile, local.Files[0])), local.Files.FirstOrDefault() ?? "");
            ModManager.Uninstall(profile, InstalledStore.Load(profile).First(m => m.FullName == local.FullName));
            Check(sb, ref errors, "desinstallation locale nettoie", !File.Exists(Path.Combine(profile, local.Files[0])));
            try { File.Delete(fakeDll); } catch { }

            // Desinstallation Nebula
            if (nm != null)
            {
                var nmNow = InstalledStore.Load(profile).First(m => m.FullName == nm.FullName);
                ModManager.Uninstall(profile, nmNow);
                Check(sb, ref errors, "desinstallation Nebula", !InstalledStore.Load(profile).Any(m => m.FullName == nm.FullName));
                Check(sb, ref errors, "DLL Nebula supprimee", !File.Exists(Path.Combine(profile, nm.Files[0])));
                Check(sb, ref errors, "BepInEx intact apres desinstallation", File.Exists(Path.Combine(profile, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll")));
            }

            // Export / import profil
            var exportZip = Path.Combine(Path.GetTempPath(), "kiwihub-export-" + Guid.NewGuid().ToString("N") + ".zip");
            ModManager.ExportProfile(profile, exportZip);
            var imported = Path.Combine(AppPaths.Root, "selftest-imported");
            if (Directory.Exists(imported)) Directory.Delete(imported, true);
            ModManager.ImportProfile(exportZip, imported);
            Check(sb, ref errors, "export/import profil", File.Exists(Path.Combine(imported, "installed.json")) &&
                  File.Exists(Path.Combine(imported, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll")));
            try { File.Delete(exportZip); } catch { }
            try { Directory.Delete(imported, true); } catch { }

            // Dry-run SOTF
            var cmd = Launcher.Describe(game, profile, false);
            Check(sb, ref errors, "dry-run SOTF", cmd.Contains("--doorstop-target-assembly") && cmd.Contains(profile), cmd);
        }
        catch (Exception ex)
        {
            errors++;
            sb.AppendLine("[EXCEPTION] " + ex);
        }
        finally
        {
            try { InjectionManager.RestoreInjection(game); } catch { }
            try { if (Directory.Exists(profile)) Directory.Delete(profile, true); } catch { }
        }

        return Finish(sb, errors, "selftest-install.txt");
    }

    public static async Task<int> RunCw(AppSettings settings)
    {
        var sb = new StringBuilder();
        var errors = 0;
        var game = settings.Games.FirstOrDefault(g => g.Key.Equals("content-warning", StringComparison.OrdinalIgnoreCase)
            || g.Community.Equals("content-warning", StringComparison.OrdinalIgnoreCase));
        var profile = Path.Combine(AppPaths.Root, "selftest-cw-profile");
        string? gameDir = null;
        string? originalPreloaderHash = null;
        bool hadWinhttp = false, hadDoorstop = false, hadVersion = false, hadPluginsDir = false, hadCoreDir = false;

        try
        {
            if (game == null) { Check(sb, ref errors, "jeu Content Warning configure", false, "absent de settings.json"); return Finish(sb, errors, "selftest-cw.txt"); }
            Check(sb, ref errors, "jeu Content Warning configure", true, $"{game.Key} / {game.Loader} / {game.Community}");
            Check(sb, ref errors, "executable CW present", File.Exists(game.Exe), game.Exe);
            gameDir = Path.GetDirectoryName(game.Exe);
            if (gameDir == null || !Directory.Exists(gameDir)) { Check(sb, ref errors, "dossier du jeu", false); return Finish(sb, errors, "selftest-cw.txt"); }

            // Detection
            var det = GameDetector.DetectFromExe(game.Exe);
            Check(sb, ref errors, "detection Unity Mono", det.Unity.IsUnity && det.Unity.Backend == "Mono", $"version={det.Unity.Version} backend={det.Unity.Backend}");
            Check(sb, ref errors, "loader suggere BepInExMono", det.SuggestedLoader == Loaders.BepInExMono.Id, det.SuggestedLoader);
            Check(sb, ref errors, "Steam suggere Jamais (pas de steam_api)", det.SuggestedSteamMode == SteamMode.Never && !det.HasSteamApi);
            Check(sb, ref errors, "layout BepInEx 5 Mono", Loaders.For(game).Id == Loaders.BepInExMono.Id);

            // Validation des noms de profils (anti-traversee)
            Check(sb, ref errors, "nom profil '..\\evil' refuse", ProfileManager.ValidateName("..\\evil") != null);
            bool threw = false;
            try { ProfileManager.Dir(game, "..\\evil"); } catch (InvalidOperationException) { threw = true; }
            Check(sb, ref errors, "Dir() bloque la traversee", threw);

            // Etat initial du dossier du jeu
            var preloader = Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.dll");
            hadWinhttp = File.Exists(Path.Combine(gameDir, "winhttp.dll"));
            hadDoorstop = File.Exists(Path.Combine(gameDir, "doorstop_config.ini"));
            hadVersion = File.Exists(Path.Combine(gameDir, ".doorstop_version"));
            hadPluginsDir = Directory.Exists(Path.Combine(gameDir, "BepInEx", "plugins"));
            hadCoreDir = Directory.Exists(Path.Combine(gameDir, "BepInEx", "core"));
            if (File.Exists(preloader)) originalPreloaderHash = HashFile(preloader);
            Check(sb, ref errors, "etat initial CW releve", true,
                $"preloader={(originalPreloaderHash != null ? "present" : "absent")} winhttp={hadWinhttp} doorstop={hadDoorstop} plugins={hadPluginsDir}");

            if (Directory.Exists(profile)) Directory.Delete(profile, true);
            Directory.CreateDirectory(profile);

            // Catalogue content-warning + BepInExPack 5.4.2305
            var result = await ModSources.Thunderstore.GetCatalogAsync(game, true);
            var catalog = result.Mods;
            Check(sb, ref errors, "catalogue content-warning", catalog.Count > 1000, $"{catalog.Count} paquets");
            var bep = catalog.FirstOrDefault(m => m.Id.Equals("BepInEx-BepInExPack", StringComparison.OrdinalIgnoreCase));
            Check(sb, ref errors, "pack BepInEx-BepInExPack 5.4.2305", bep?.Latest?.Version == "5.4.2305", bep?.Latest?.Version ?? "absent");

            // Compatibilite : un pack IL2CPP doit etre refuse sur CW (Mono)
            var fakeIl2Cpp = new CatalogMod { Id = "BepInEx-BepInExPack_IL2CPP", Name = "BepInExPack_IL2CPP" };
            Check(sb, ref errors, "pack IL2CPP refuse sur BepInExMono", Loaders.CompatibilityError(game, fakeIl2Cpp, null) != null);

            // Un mod de reference avec dependance BepInEx
            var mod = catalog.FirstOrDefault(m => m.Id.Equals("RugbugRedfern-MyceliumNetworking", StringComparison.OrdinalIgnoreCase))
                      ?? catalog.FirstOrDefault(m => !Loaders.IsLoaderPackage(m) && m.Latest != null && m.Latest.Dependencies.Any(d => d.StartsWith("BepInEx-BepInExPack-", StringComparison.OrdinalIgnoreCase)));
            Check(sb, ref errors, "mod de reference trouve", mod != null, mod?.Id ?? "");
            if (mod == null) return Finish(sb, errors, "selftest-cw.txt");

            var progress = new Progress<string>(s => sb.AppendLine("  .. " + s));
            var done = await ModManager.InstallAsync(game, profile, ModSources.Thunderstore, catalog, mod, progress);
            Check(sb, ref errors, "installation BepInExPack 5.4.2305 + mod", done.Count >= 2 && done.Any(d => d.Contains("5.4.2305")), string.Join(", ", done));

            var mods = InstalledStore.Load(profile);
            var bepInst = mods.FirstOrDefault(m => m.Name.Contains("BepInEx", StringComparison.OrdinalIgnoreCase));
            var modInst = mods.FirstOrDefault(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
            Check(sb, ref errors, "BepInEx 5.4.2305 installe dans le profil", bepInst?.VersionNumber == "5.4.2305", bepInst?.VersionNumber ?? "");
            Check(sb, ref errors, "mod installe dans le profil", modInst != null, modInst?.VersionNumber ?? "");
            Check(sb, ref errors, "core BepInEx 5 present (profil)", File.Exists(Path.Combine(profile, "BepInEx", "core", "BepInEx.Preloader.dll")));
            Check(sb, ref errors, "aucun dotnet/ ni interop dans le profil Mono",
                !Directory.Exists(Path.Combine(profile, "dotnet")) && !Directory.Exists(Path.Combine(profile, "BepInEx", "interop")));
            Check(sb, ref errors, "fichiers listes presents", mods.SelectMany(m => m.Files).All(f => File.Exists(Path.Combine(profile, f))));
            var modFile = modInst?.Files.FirstOrDefault();
            Check(sb, ref errors, "plugin du mod sous BepInEx\\plugins", modFile != null && modFile.StartsWith(Path.Combine("BepInEx", "plugins"), StringComparison.OrdinalIgnoreCase), modFile ?? "");

            // Injection dans le dossier du jeu + sauvegarde
            Check(sb, ref errors, "winhttp.dll injecte dans le jeu", File.Exists(Path.Combine(gameDir, "winhttp.dll")));
            Check(sb, ref errors, "doorstop_config.ini injecte dans le jeu", File.Exists(Path.Combine(gameDir, "doorstop_config.ini")));
            Check(sb, ref errors, ".doorstop_version injecte dans le jeu", File.Exists(Path.Combine(gameDir, ".doorstop_version")));
            Check(sb, ref errors, "BepInEx\\core complet dans le jeu", File.Exists(preloader) && File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.xml")));
            var pluginsLink = Path.Combine(gameDir, "BepInEx", "plugins");
            Check(sb, ref errors, "jonction BepInEx\\plugins vers le profil", Directory.Exists(pluginsLink) && (File.GetAttributes(pluginsLink) & FileAttributes.ReparsePoint) != 0);
            var manifest = InjectionManager.LoadManifest(game);
            Check(sb, ref errors, "manifeste d'injection ecrit", manifest != null && manifest.Entries.Count > 0, $"{manifest?.Entries.Count ?? 0} elements");
            if (originalPreloaderHash != null)
            {
                Check(sb, ref errors, "sauvegarde du Preloader.dll d'origine", manifest != null && manifest.Entries.Any(e => e.BackupRel != null && e.Path.EndsWith("BepInEx.Preloader.dll", StringComparison.OrdinalIgnoreCase)),
                    manifest?.BackupDir ?? "");
            }

            // Activer / desactiver / desinstaller
            if (modInst != null && modFile != null)
            {
                ModManager.SetEnabled(profile, modInst, false);
                Check(sb, ref errors, "desactivation deplace les fichiers", !File.Exists(Path.Combine(profile, modFile)) && File.Exists(Path.Combine(profile, ".disabled", modFile)));
                var again = InstalledStore.Load(profile).First(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
                ModManager.SetEnabled(profile, again, true);
                Check(sb, ref errors, "reactivation restaure les fichiers", File.Exists(Path.Combine(profile, modFile)));
                var now = InstalledStore.Load(profile).First(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
                ModManager.Uninstall(profile, now);
                Check(sb, ref errors, "desinstallation du mod", !InstalledStore.Load(profile).Any(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase)) && !File.Exists(Path.Combine(profile, modFile)));
                Check(sb, ref errors, "BepInEx intact apres desinstallation", File.Exists(Path.Combine(profile, "BepInEx", "core", "BepInEx.Preloader.dll")));
            }

            // Dry-run
            var modded = Launcher.Describe(game, profile, false);
            var vanilla = Launcher.Describe(game, profile, true);
            Check(sb, ref errors, "dry-run CW modde", modded == $"\"{game.Exe}\"", modded);
            Check(sb, ref errors, "dry-run CW vanilla", vanilla == $"\"{game.Exe}\" --doorstop-enabled false", vanilla);

            // Restauration du dossier du jeu
            var restored = InjectionManager.RestoreInjection(game);
            Check(sb, ref errors, "restauration injection", restored > 0, $"{restored} elements");
            Check(sb, ref errors, "winhttp.dll retire du jeu", !File.Exists(Path.Combine(gameDir, "winhttp.dll")));
            Check(sb, ref errors, "doorstop_config.ini retire du jeu", !File.Exists(Path.Combine(gameDir, "doorstop_config.ini")));
            Check(sb, ref errors, "jonction plugins retiree", !Directory.Exists(pluginsLink));
            Check(sb, ref errors, "BepInEx\\core hors Preloader retire", !File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.xml")));
            Check(sb, ref errors, "Preloader.dll d'origine restaure", File.Exists(preloader) && originalPreloaderHash != null && HashFile(preloader) == originalPreloaderHash);
            Check(sb, ref errors, "aucun manifeste actif apres restauration", InjectionManager.LoadManifest(game) == null);
            Check(sb, ref errors, "etat du dossier jeu identique a l'origine",
                File.Exists(Path.Combine(gameDir, "winhttp.dll")) == hadWinhttp
                && File.Exists(Path.Combine(gameDir, "doorstop_config.ini")) == hadDoorstop
                && File.Exists(Path.Combine(gameDir, ".doorstop_version")) == hadVersion
                && Directory.Exists(pluginsLink) == hadPluginsDir
                && Directory.Exists(Path.Combine(gameDir, "BepInEx", "core")) == hadCoreDir);
        }
        catch (Exception ex)
        {
            errors++;
            sb.AppendLine("[EXCEPTION] " + ex);
        }
        finally
        {
            if (game != null)
            {
                try { if (InjectionManager.LoadManifest(game) != null) InjectionManager.RestoreInjection(game); } catch { }
            }
            try { if (Directory.Exists(profile)) Directory.Delete(profile, true); } catch { }
        }

        return Finish(sb, errors, "selftest-cw.txt");
    }

    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> _report;
        public SyncProgress(Action<T> report) => _report = report;
        public void Report(T value) => _report(value);
    }

    /// <summary>Selftest Minecraft : Modrinth (catalogue, versions, installation mods\, description, progression), CurseForge hors cle, mode portable.</summary>
    public static async Task<int> RunMinecraft(AppSettings settings)
    {
        var sb = new StringBuilder();
        var errors = 0;
        var profile = Path.Combine(AppPaths.Root, "selftest-mc-profile");
        var imported = Path.Combine(AppPaths.Root, "selftest-mc-imported");
        var hardenedTmp = Path.Combine(Path.GetTempPath(), "kiwihub-mc-hard-" + Guid.NewGuid().ToString("N"));
        var game = new GameConfig
        {
            Key = "selftest-minecraft",
            Name = "Minecraft (selftest)",
            Kind = "minecraft",
            Loader = Loaders.MinecraftMods.Id,
            MinecraftLoader = "Fabric",
            MinecraftVersion = "1.21.1",
            ModrinthProjectType = "mod",
            CurseForgeGameId = 432,
            CurseForgeClassId = 6,
            SteamMode = SteamMode.Never
        };

        try
        {
            if (Directory.Exists(profile)) Directory.Delete(profile, true);
            Directory.CreateDirectory(profile);

            // Mode portable (resolution du dossier de donnees)
            var fakeBase = Path.Combine(Path.GetTempPath(), "kiwihub-portable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fakeBase);
            var normalRoot = AppPaths.ResolveRoot(fakeBase);
            File.WriteAllText(Path.Combine(fakeBase, "portable.txt"), "");
            var portableRoot = AppPaths.ResolveRoot(fakeBase);
            Check(sb, ref errors, "mode normal -> %APPDATA%\\KiwiHub", normalRoot.EndsWith(Path.Combine("Roaming", "KiwiHub"), StringComparison.OrdinalIgnoreCase), normalRoot);
            Check(sb, ref errors, "mode portable -> KiwiHubData a cote de l'exe", portableRoot.Equals(Path.Combine(fakeBase, "KiwiHubData"), StringComparison.OrdinalIgnoreCase), portableRoot);
            try { Directory.Delete(fakeBase, true); } catch { }

            var layout = Loaders.For(game);
            Check(sb, ref errors, "layout Minecraft mods/ + config/", layout.IsMinecraft && layout.PluginDir == "mods" && layout.ConfigDir == "config");

            // ---- Tache 6 : telechargements Minecraft et chemins de version durcis (sans reseau reel) ----
            {
                bool LogHas(string s) => File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains(s);
                Directory.CreateDirectory(hardenedTmp);
                var expectedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "piston-meta.mojang.com", "piston-data.mojang.com", "launchermeta.mojang.com", "launcher.mojang.com", "libraries.minecraft.net", "resources.download.minecraft.net",
                  "maven.fabricmc.net", "maven.minecraftforge.net", "maven.neoforged.net" };
                bool hostsOk = MinecraftLauncher.DownloadHosts.Count == expectedHosts.Count && expectedHosts.All(MinecraftLauncher.DownloadHosts.Contains);

                int mcCalls = 0;
                Task<HttpResponseMessage> NeverMc(HttpRequestMessage req, CancellationToken _)
                {
                    mcCalls++;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) });
                }
                var dlDir = Path.Combine(hardenedTmp, "downloads");
                string errHttp = "", errHost = "";
                try { await HttpDownloader.DownloadToPathAsync("http://libraries.minecraft.net/x.jar", Path.Combine(dlDir, "http.jar"), 1024, null, MinecraftLauncher.DownloadHosts, NeverMc, default, "http.jar"); } catch (Exception ex) { errHttp = ex.Message; }
                try { await HttpDownloader.DownloadToPathAsync("https://evil.example.com/x.jar", Path.Combine(dlDir, "host.jar"), 1024, null, MinecraftLauncher.DownloadHosts, NeverMc, default, "host.jar"); } catch (Exception ex) { errHost = ex.Message; }
                Check(sb, ref errors, "telechargements Minecraft : http et hote inconnu refuses sans appel reseau + journal",
                    hostsOk && errHttp.Contains("non HTTPS") && errHost.Contains("hôte non autorisé") && mcCalls == 0 && !Directory.Exists(dlDir)
                    && LogHas("Telechargement refuse pour host.jar (evil.example.com)"), $"hosts={hostsOk} http={errHttp} host={errHost} calls={mcCalls}");

                var libBody = Encoding.UTF8.GetBytes("minecraft-library-content");
                var libSha1 = Convert.ToHexString(SHA1.HashData(libBody)).ToLowerInvariant();
                Task<HttpResponseMessage> LibOk(HttpRequestMessage req, CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(libBody) });
                var okFile = Path.Combine(dlDir, "lib-ok.jar");
                await HttpDownloader.DownloadToPathAsync("https://libraries.minecraft.net/com/example/lib.jar", okFile, 1024, new Dictionary<string, string> { ["sha1"] = libSha1 }, MinecraftLauncher.DownloadHosts, LibOk, default, "lib-ok.jar");
                bool okDownload = File.Exists(okFile) && File.ReadAllBytes(okFile).SequenceEqual(libBody);
                var badHashFile = Path.Combine(dlDir, "lib-badhash.jar");
                string errBadHash = "";
                try { await HttpDownloader.DownloadToPathAsync("https://libraries.minecraft.net/com/example/bad.jar", badHashFile, 1024, new Dictionary<string, string> { ["sha1"] = new string('0', 40) }, MinecraftLauncher.DownloadHosts, LibOk, default, "lib-badhash.jar"); } catch (Exception ex) { errBadHash = ex.Message; }
                var bigFile = Path.Combine(dlDir, "lib-big.jar");
                string errBig = "";
                try { await HttpDownloader.DownloadToPathAsync("https://libraries.minecraft.net/com/example/big.jar", bigFile, 8, null, MinecraftLauncher.DownloadHosts, LibOk, default, "lib-big.jar"); } catch (Exception ex) { errBig = ex.Message; }
                Check(sb, ref errors, "telechargements Minecraft : hash faux refuse, fichier trop gros refuse, cas normal accepte + journal",
                    okDownload && errBadHash.Contains("Empreinte") && errBig.Contains("trop volumineux") && !File.Exists(badHashFile) && !File.Exists(badHashFile + ".part") && !File.Exists(bigFile)
                    && LogHas("Empreinte SHA1/SHA512 invalide pour lib-badhash.jar") && LogHas("Telechargement refuse pour lib-big.jar : fichier trop volumineux"),
                    $"ok={okDownload} badHash={errBadHash} big={errBig}");

                // ---- Tache 6b : hotes Maven des loaders (Fabric, Forge, NeoForge) ajoutes a l'allowlist (sans reseau reel) ----
                foreach (var loaderHost in new[] { "maven.fabricmc.net", "maven.minecraftforge.net", "maven.neoforged.net" })
                {
                    var hostOkFile = Path.Combine(dlDir, "loader-" + loaderHost + "-ok.jar");
                    await HttpDownloader.DownloadToPathAsync("https://" + loaderHost + "/com/example/loader.jar", hostOkFile, 1024,
                        new Dictionary<string, string> { ["sha1"] = libSha1 }, MinecraftLauncher.DownloadHosts, LibOk, default, "loader-" + loaderHost + "-ok.jar");
                    bool hostOk = File.Exists(hostOkFile) && File.ReadAllBytes(hostOkFile).SequenceEqual(libBody);
                    var hostBadFile = Path.Combine(dlDir, "loader-" + loaderHost + "-badhash.jar");
                    string hostBadErr = "";
                    try { await HttpDownloader.DownloadToPathAsync("https://" + loaderHost + "/com/example/bad.jar", hostBadFile, 1024,
                        new Dictionary<string, string> { ["sha1"] = new string('0', 40) }, MinecraftLauncher.DownloadHosts, LibOk, default, "loader-" + loaderHost + "-badhash.jar"); } catch (Exception ex) { hostBadErr = ex.Message; }
                    Check(sb, ref errors, "telechargement loader " + loaderHost + " : sha1 correct accepte, sha1 faux refuse",
                        hostOk && hostBadErr.Contains("Empreinte") && !File.Exists(hostBadFile) && !File.Exists(hostBadFile + ".part"),
                        $"ok={hostOk} badHash={hostBadErr}");
                }

                var libRoot = Path.Combine(hardenedTmp, "libraries");
                Directory.CreateDirectory(libRoot);
                var escapeLib = Path.Combine(hardenedTmp, "escape-lib.txt");
                var badLib1 = MinecraftLauncher.ResolveLibraryPath(libRoot, "..\\escape-lib.txt");
                var badLib2 = MinecraftLauncher.ResolveLibraryPath(libRoot, "../../x");
                var badLibAbs = MinecraftLauncher.ResolveLibraryPath(libRoot, escapeLib);
                var goodLib = MinecraftLauncher.ResolveLibraryPath(libRoot, "com/example/lib/1.0/lib-1.0.jar");
                Check(sb, ref errors, "chemins de bibliotheques : traversee ..\\..\\x et chemin absolu refuses, rien ecrit hors librariesDir + journal",
                    badLib1 == null && badLib2 == null && badLibAbs == null && goodLib != null && ModManager.Inside(libRoot, goodLib!) && !File.Exists(escapeLib)
                    && LogHas("MC lib : chemin refuse"), $"bad1={badLib1 ?? "null"} bad2={badLib2 ?? "null"} abs={badLibAbs ?? "null"} good={goodLib}");

                var assetsRoot = Path.Combine(hardenedTmp, "assets");
                var badIdx = MinecraftLauncher.ResolveAssetIndexPath(assetsRoot, "..\\..\\x");
                var badIdx2 = MinecraftLauncher.ResolveAssetIndexPath(assetsRoot, "../../x");
                var goodIdx = MinecraftLauncher.ResolveAssetIndexPath(assetsRoot, "1.19");
                var goodHash = new string('a', 40);
                var goodObj = MinecraftLauncher.ResolveAssetObjectPath(assetsRoot, goodHash);
                var badObj = MinecraftLauncher.ResolveAssetObjectPath(assetsRoot, "..\\..\\x");
                var badObj2 = MinecraftLauncher.ResolveAssetObjectPath(assetsRoot, "../../x");
                Check(sb, ref errors, "chemins assets : index et hash avec traversee refuses, chemins valides acceptes + journal",
                    badIdx == null && badIdx2 == null && goodIdx != null && goodIdx!.EndsWith(Path.Combine("indexes", "1.19.json"), StringComparison.OrdinalIgnoreCase)
                    && goodObj != null && ModManager.Inside(Path.Combine(assetsRoot, "objects"), goodObj!) && badObj == null && badObj2 == null
                    && LogHas("MC assets : chemin d'index refuse") && LogHas("MC assets : hash refuse"), $"idx={goodIdx} obj={goodObj ?? "null"}");

                var mockMc = Path.Combine(hardenedTmp, "mc");
                var badVerPath = MinecraftLauncher.ResolveVersionJsonPath(mockMc, "..\\..\\x");
                var badVerPath2 = MinecraftLauncher.ResolveVersionJsonPath(mockMc, "..\\1.19.2");
                var badVerJar = MinecraftLauncher.ResolveVersionJarPath(mockMc, "..\\..\\x");
                var goodVerPath = MinecraftLauncher.ResolveVersionJsonPath(mockMc, "1.19.2");
                Check(sb, ref errors, "chemins versions : id avec traversee refuse, id valide accepte + journal",
                    badVerPath == null && badVerPath2 == null && badVerJar == null && goodVerPath != null && ModManager.Inside(Path.Combine(mockMc, "versions"), goodVerPath!)
                    && LogHas("MC versions : nom refuse"), $"bad={badVerPath ?? "null"} good={goodVerPath}");
            }

            // --- Modrinth ---
            var result = await ModSources.Modrinth.GetCatalogAsync(game, true);
            Check(sb, ref errors, "catalogue Modrinth", result.Mods.Count > 0, result.Message);
            var sodium = result.Mods.FirstOrDefault(m => string.Equals(m.Slug, "sodium", StringComparison.OrdinalIgnoreCase))
                         ?? result.Mods.FirstOrDefault(m => m.Name.Contains("Sodium", StringComparison.OrdinalIgnoreCase));
            Check(sb, ref errors, "mod de reference trouve (Sodium)", sodium != null, sodium?.Name ?? "");
            if (sodium == null) return Finish(sb, errors, "selftest-mc.txt");

            var versions = await ModSources.Modrinth.GetVersionsAsync(game, sodium);
            var latest = versions.FirstOrDefault();
            Check(sb, ref errors, "versions Modrinth + hash + URL https",
                latest != null && latest.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && latest.Hashes.ContainsKey("sha512") && latest.FileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase),
                $"{versions.Count} versions, derniere {latest?.Version} ({latest?.FileName})");

            var badVer = new CatalogVersion { Version = "0", Loader = "Forge", GameVersion = "1.20.1" };
            var compat = ModSources.Modrinth.CompatibilityError(game, sodium, badVer);
            Check(sb, ref errors, "incompatibilite loader/version signalee", compat != null, compat ?? "");

            var progressLines = new List<string>();
            var progress = new SyncProgress<string>(s => { progressLines.Add(s); sb.AppendLine("  .. " + s); });
            double maxPct = 0;
            var percent = new SyncProgress<double>(p => { if (p > maxPct) maxPct = p; });
            var done = await ModManager.InstallAsync(game, profile, ModSources.Modrinth, result.Mods, sodium, progress, default, percent);
            Check(sb, ref errors, "installation Modrinth + dependances", done.Count >= 1 && done.Any(d => d.StartsWith(sodium.Name, StringComparison.OrdinalIgnoreCase)), string.Join(", ", done));
            Check(sb, ref errors, "progression telechargement rapportee", maxPct >= 0.99 && progressLines.Any(l => l.Contains("%")), $"max={maxPct * 100:0} %");

            var mods = InstalledStore.Load(profile);
            var sodiumInstalled = mods.FirstOrDefault(m => m.Source == "modrinth" && m.EffectiveProjectId == sodium.Id);
            Check(sb, ref errors, "Sodium installe dans installed.json", sodiumInstalled != null, sodiumInstalled?.VersionNumber ?? "");
            Check(sb, ref errors, "fichiers .jar dans mods\\", mods.Count > 0 && mods.SelectMany(m => m.Files).All(f => f.StartsWith("mods\\", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(profile, f))),
                string.Join(", ", mods.SelectMany(m => m.Files).Take(4)));
            Check(sb, ref errors, "aucun BepInEx dans le profil Minecraft", !Directory.Exists(Path.Combine(profile, "BepInEx")));

            // Description detaillee officielle (body + galerie, en cache)
            var details = await ModSources.Modrinth.GetDetailsAsync(game, sodium, null);
            Check(sb, ref errors, "description detaillee Modrinth", details.Markdown.Length > 200, $"{details.Markdown.Length} caracteres, {details.Images.Count} image(s)");
            Check(sb, ref errors, "description Modrinth en cache", DetailsCache.TryGet("modrinth", sodium.Id, sodium.DisplayVersion, out _));

            // Export / import profil Minecraft
            var exportZip = Path.Combine(Path.GetTempPath(), "kiwihub-mc-export-" + Guid.NewGuid().ToString("N") + ".zip");
            ModManager.ExportProfile(profile, exportZip);
            if (Directory.Exists(imported)) Directory.Delete(imported, true);
            ModManager.ImportProfile(exportZip, imported);
            Check(sb, ref errors, "export/import profil Minecraft",
                File.Exists(Path.Combine(imported, "installed.json"))
                && Directory.Exists(Path.Combine(imported, "mods"))
                && Directory.GetFiles(Path.Combine(imported, "mods"), "*.jar").Length > 0);
            try { File.Delete(exportZip); } catch { }
            try { Directory.Delete(imported, true); } catch { }

            // Desactivation / reactivation / desinstallation
            if (sodiumInstalled != null)
            {
                ModManager.SetEnabled(profile, sodiumInstalled, false);
                Check(sb, ref errors, "desactivation deplace les .jar", sodiumInstalled.Files.All(f => !File.Exists(Path.Combine(profile, f)) && File.Exists(Path.Combine(profile, ".disabled", f))));
                var again = InstalledStore.Load(profile).First(m => m.Source == "modrinth" && m.EffectiveProjectId == sodium.Id);
                ModManager.SetEnabled(profile, again, true);
                Check(sb, ref errors, "reactivation restaure les .jar", sodiumInstalled.Files.All(f => File.Exists(Path.Combine(profile, f))));

                foreach (var m in InstalledStore.Load(profile).Where(m => m.Source == "modrinth").ToList())
                    ModManager.Uninstall(profile, m);
                Check(sb, ref errors, "desinstallation Modrinth nettoie mods\\", !InstalledStore.Load(profile).Any(m => m.Source == "modrinth")
                      && !sodiumInstalled.Files.Any(f => File.Exists(Path.Combine(profile, f))));
            }

            // Import local .jar
            var fakeJar = Path.Combine(Path.GetTempPath(), "KiwiTestMod-" + Guid.NewGuid().ToString("N") + ".jar");
            await File.WriteAllBytesAsync(fakeJar, new byte[] { 0x50, 0x4B, 0x03, 0x04 });
            var local = ModManager.ImportLocal(profile, fakeJar, layout);
            Check(sb, ref errors, "import local .jar -> mods\\", local.Files.Count == 1 && local.Files[0].StartsWith("mods\\", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(profile, local.Files[0])), local.Files.FirstOrDefault() ?? "");
            ModManager.Uninstall(profile, InstalledStore.Load(profile).First(m => m.FullName == local.FullName));
            Check(sb, ref errors, "desinstallation locale .jar", !File.Exists(Path.Combine(profile, local.Files[0])));
            try { File.Delete(fakeJar); } catch { }

            // --- CurseForge hors cle (aucun appel reseau) ---
            CurseForgeSource.SetApiKey("");
            string cfCatalogError = "";
            try { await ModSources.CurseForge.GetCatalogAsync(game, true); } catch (Exception ex) { cfCatalogError = ex.Message; }
            Check(sb, ref errors, "CurseForge sans cle : message explicite", cfCatalogError.Contains("Cle API CurseForge absente", StringComparison.OrdinalIgnoreCase), cfCatalogError);

            var manualVer = new CatalogVersion { FileName = "exemple.jar", ProjectId = "1", CurseFileId = "1", ManualUrl = "https://www.curseforge.com/minecraft/mc-mods/exemple" };
            string cfDlError = "";
            try { await ModSources.CurseForge.DownloadAsync(manualVer, "exemple.jar", 0); } catch (Exception ex) { cfDlError = ex.Message; }
            Check(sb, ref errors, "CurseForge repli manuel (URL + page du mod)", cfDlError.Contains("manuellement", StringComparison.OrdinalIgnoreCase) && cfDlError.Contains("curseforge.com", StringComparison.OrdinalIgnoreCase), cfDlError);

            var cfManualCompat = ModSources.CurseForge.CompatibilityError(game, sodium, badVer);
            Check(sb, ref errors, "CurseForge incompatibilite loader/version signalee", cfManualCompat != null, cfManualCompat ?? "");
        }
        catch (Exception ex)
        {
            errors++;
            sb.AppendLine("[EXCEPTION] " + ex);
        }
        finally
        {
            CurseForgeSource.SetApiKey(CurseForgeKeyStore.GetKey());
            try { if (Directory.Exists(profile)) Directory.Delete(profile, true); } catch { }
            try { if (Directory.Exists(imported)) Directory.Delete(imported, true); } catch { }
            try { if (Directory.Exists(hardenedTmp)) Directory.Delete(hardenedTmp, true); } catch { }
        }

        return Finish(sb, errors, "selftest-mc.txt");
    }

    private sealed record GameSpec(string Key, string LoaderId, string LoaderPackId, string LoaderVersion, string[] PreferredMods, int MinCatalog);

    /// <summary>Selftest des 4 jeux ajoutes (Schedule I, Gang Beasts, Raft, How to Fish) : catalogue, installation loader + mod + dependances, injection/restauration. Ne lance aucun jeu.</summary>
    public static async Task<int> RunGames(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub selftest-games");
        var errors = 0;
        var specs = new[]
        {
            new GameSpec("schedule-i", Loaders.MelonLoader.Id, "LavaGang-MelonLoader", "0.7.5", new[] { "DooDesch-TightBeam", "WoodStudios-Christmas_in_Hyland_Point" }, 500),
            new GameSpec("gang-beasts", Loaders.MelonLoader.Id, "LavaGang-MelonLoader", "0.7.5", new[] { "ManexDude-RemoveSharksAndBirds", "KillerTank-WavesAcrossAllMaps" }, 50),
            new GameSpec("raft", Loaders.BepInExMono.Id, "BepInEx-BepInExPack", "5.4.2305", new[] { "100B-RaftDurability" }, 4),
            new GameSpec("how-to-fish", Loaders.BepInExMono.Id, "BepInEx-BepInExPack", "5.4.2305", new[] { "AviDKaos-BetterShop" }, 200)
        };

        foreach (var spec in specs)
        {
            sb.AppendLine("=== " + spec.Key + " ===");
            var game = settings.Games.FirstOrDefault(g => g.Key.Equals(spec.Key, StringComparison.OrdinalIgnoreCase));
            if (game == null)
            {
                Check(sb, ref errors, "jeu configure dans settings.json", false, "absent");
                continue;
            }

            var profile = Path.Combine(AppPaths.Root, "selftest-games-" + spec.Key);
            string? gameDir = null;
            bool hadWinhttp = false, hadDoorstop = false, hadVersion = false, hadBepInEx = false, hadMelon = false, hadPluginsLink = false;
            int melonFilesBefore = 0;
            try
            {
                Check(sb, ref errors, "jeu configure", true, $"{game.Key} / loader={game.Loader} / communaute={game.Community} / steam={game.SteamMode}");
                var layout = Loaders.For(game);
                bool melon = layout.Id == Loaders.MelonLoader.Id;
                Check(sb, ref errors, "layout " + spec.LoaderId, layout.Id == spec.LoaderId, layout.Id);
                Check(sb, ref errors, "executable present", File.Exists(game.Exe), game.Exe);
                gameDir = Path.GetDirectoryName(game.Exe);
                if (gameDir == null || !Directory.Exists(gameDir)) { Check(sb, ref errors, "dossier du jeu", false); continue; }

                var det = GameDetector.DetectFromExe(game.Exe);
                var expectedBackend = melon ? "IL2CPP" : "Mono";
                Check(sb, ref errors, "detection Unity " + expectedBackend, det.Unity.IsUnity && det.Unity.Backend == expectedBackend, $"version={det.Unity.Version} backend={det.Unity.Backend} suggere={det.SuggestedLoader} steamApi={det.HasSteamApi}");

                hadWinhttp = File.Exists(Path.Combine(gameDir, "winhttp.dll"));
                hadDoorstop = File.Exists(Path.Combine(gameDir, "doorstop_config.ini"));
                hadVersion = File.Exists(Path.Combine(gameDir, ".doorstop_version"));
                hadBepInEx = Directory.Exists(Path.Combine(gameDir, "BepInEx"));
                hadMelon = Directory.Exists(Path.Combine(gameDir, "MelonLoader"));
                var pluginsLink = Path.Combine(gameDir, "BepInEx", "plugins");
                hadPluginsLink = Directory.Exists(pluginsLink) && (File.GetAttributes(pluginsLink) & FileAttributes.ReparsePoint) != 0;
                if (hadMelon) melonFilesBefore = Directory.GetFiles(Path.Combine(gameDir, "MelonLoader"), "*", SearchOption.AllDirectories).Length;
                Check(sb, ref errors, "etat initial du dossier jeu releve", true, $"winhttp={hadWinhttp} doorstop={hadDoorstop} bepinex={hadBepInEx} melonloader={hadMelon}({melonFilesBefore} fichiers)");

                if (Directory.Exists(profile)) Directory.Delete(profile, true);
                Directory.CreateDirectory(profile);

                // Catalogue + pack loader + mod de reference
                var result = await ModSources.Thunderstore.GetCatalogAsync(game, true);
                var catalog = result.Mods;
                Check(sb, ref errors, "catalogue " + game.Community, catalog.Count >= spec.MinCatalog, $"{catalog.Count} paquets");
                var loaderPack = catalog.FirstOrDefault(m => m.Id.Equals(spec.LoaderPackId, StringComparison.OrdinalIgnoreCase));
                Check(sb, ref errors, $"pack {spec.LoaderPackId} {spec.LoaderVersion}", loaderPack?.Latest?.Version == spec.LoaderVersion, loaderPack?.Latest?.Version ?? "absent");
                if (loaderPack == null) continue;

                var mod = spec.PreferredMods.Select(id => catalog.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(m => m?.Latest != null)
                          ?? catalog.FirstOrDefault(m => !Loaders.IsLoaderPackage(m) && m.Latest != null && m.Latest.FileSize > 0 && m.Latest.FileSize < 4_000_000
                              && m.Latest.Dependencies.Any(d => d.StartsWith(spec.LoaderPackId + "-", StringComparison.OrdinalIgnoreCase)));
                Check(sb, ref errors, "mod de reference avec dependance loader", mod != null, mod?.Latest != null ? $"{mod.Id} {mod.Latest.Version} [{string.Join(", ", mod.Latest.Dependencies)}]" : "");
                if (mod == null) continue;

                var fakeOtherPack = melon
                    ? new CatalogMod { Id = "BepInEx-BepInExPack", Name = "BepInExPack" }
                    : new CatalogMod { Id = "BepInEx-BepInExPack_IL2CPP", Name = "BepInExPack_IL2CPP" };
                Check(sb, ref errors, "pack incompatible refuse", Loaders.CompatibilityError(game, fakeOtherPack, null) != null);

                var progress = new Progress<string>(s => { });
                var done = await ModManager.InstallAsync(game, profile, ModSources.Thunderstore, catalog, mod, progress);
                Check(sb, ref errors, "installation loader + mod + dependances", done.Count >= 2 && done.Any(d => d.Contains(spec.LoaderVersion, StringComparison.OrdinalIgnoreCase)), string.Join(", ", done));

                var mods = InstalledStore.Load(profile);
                var loaderInst = mods.FirstOrDefault(m => m.EffectiveProjectId.Equals(spec.LoaderPackId, StringComparison.OrdinalIgnoreCase));
                var modInst = mods.FirstOrDefault(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
                Check(sb, ref errors, "pack loader installe", loaderInst?.VersionNumber == spec.LoaderVersion, loaderInst?.VersionNumber ?? "absent");
                Check(sb, ref errors, "mod installe", modInst != null, modInst?.VersionNumber ?? "absent");
                Check(sb, ref errors, "fichiers listes presents", mods.All(m => m.Files.All(f => File.Exists(Path.Combine(profile, f)))));

                var coreRel = melon ? Path.Combine("MelonLoader", "net6", "MelonLoader.dll") : Path.Combine("BepInEx", "core", "BepInEx.Preloader.dll");
                if (melon)
                {
                    Check(sb, ref errors, "MelonLoader core + proxy dans le profil", File.Exists(Path.Combine(profile, coreRel)) && File.Exists(Path.Combine(profile, "winhttp.dll")));
                    Check(sb, ref errors, "MelonLoader du jeu non modifie par l'installation", Directory.Exists(Path.Combine(gameDir, "MelonLoader")) == hadMelon
                        && (!hadMelon || Directory.GetFiles(Path.Combine(gameDir, "MelonLoader"), "*", SearchOption.AllDirectories).Length == melonFilesBefore));
                    Check(sb, ref errors, "mods sous Mods\\", modInst != null && modInst.Files.Count > 0 && modInst.Files.All(f => f.StartsWith("Mods\\", StringComparison.OrdinalIgnoreCase)),
                        string.Join(", ", modInst?.Files.Take(4) ?? new List<string>()));
                    Check(sb, ref errors, "DLL du mod presente sous Mods\\", modInst != null && modInst.Files.Any(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)));
                    bool usesFlat = modInst != null && modInst.Files.Any(f => f.StartsWith(Path.Combine("Mods", mod.Name) + "\\", StringComparison.OrdinalIgnoreCase));
                    if (usesFlat)
                        Check(sb, ref errors, "manifest.json conserve pour Mods\\<mod>", File.Exists(Path.Combine(profile, "Mods", mod.Name, "manifest.json")));
                }
                else
                {
                    Check(sb, ref errors, "BepInEx 5 core dans le profil", File.Exists(Path.Combine(profile, coreRel)));
                    Check(sb, ref errors, "aucun dotnet/ ni interop dans le profil Mono", !Directory.Exists(Path.Combine(profile, "dotnet")) && !Directory.Exists(Path.Combine(profile, "BepInEx", "interop")));
                    Check(sb, ref errors, "mods sous BepInEx\\plugins ou patchers", modInst != null && modInst.Files.Count > 0
                        && modInst.Files.All(f => f.StartsWith(Path.Combine("BepInEx", "plugins"), StringComparison.OrdinalIgnoreCase) || f.StartsWith(Path.Combine("BepInEx", "patchers"), StringComparison.OrdinalIgnoreCase)),
                        string.Join(", ", modInst?.Files.Take(4) ?? new List<string>()));
                    if (mod.Id.Equals("100B-RaftDurability", StringComparison.OrdinalIgnoreCase))
                        Check(sb, ref errors, "RaftDurability : plugins + patchers mappes", File.Exists(Path.Combine(profile, "BepInEx", "plugins", "RaftDurability.dll")) && File.Exists(Path.Combine(profile, "BepInEx", "patchers", "RaftDurability.Patcher.dll")));
                    if (mod.Id.Equals("AviDKaos-BetterShop", StringComparison.OrdinalIgnoreCase))
                        Check(sb, ref errors, "BetterShop : plugins\\FastBuy\\FastBuy.dll", File.Exists(Path.Combine(profile, "BepInEx", "plugins", "FastBuy", "FastBuy.dll")));
                }

                // Injection dans le dossier du jeu (sans lancer le jeu)
                Check(sb, ref errors, "winhttp.dll injecte dans le jeu", File.Exists(Path.Combine(gameDir, "winhttp.dll")));
                var manifest = InjectionManager.LoadManifest(game);
                Check(sb, ref errors, "manifeste d'injection ecrit", manifest != null && manifest.Entries.Count > 0, $"{manifest?.Entries.Count ?? 0} elements");
                if (melon)
                {
                    Check(sb, ref errors, "seul le proxy winhttp.dll est injecte", manifest != null && manifest.Entries.Count == 1 && manifest.Entries[0].Path.Equals("winhttp.dll", StringComparison.OrdinalIgnoreCase)
                        && manifest.Entries[0].Written && !manifest.Entries[0].Existed);
                    Check(sb, ref errors, "MelonLoader du jeu intact apres injection", Directory.Exists(Path.Combine(gameDir, "MelonLoader")) == hadMelon
                        && (!hadMelon || Directory.GetFiles(Path.Combine(gameDir, "MelonLoader"), "*", SearchOption.AllDirectories).Length == melonFilesBefore));
                }
                else
                {
                    Check(sb, ref errors, "doorstop_config.ini injecte dans le jeu", File.Exists(Path.Combine(gameDir, "doorstop_config.ini")));
                    Check(sb, ref errors, ".doorstop_version injecte dans le jeu", File.Exists(Path.Combine(gameDir, ".doorstop_version")));
                    Check(sb, ref errors, "BepInEx\\core complet dans le jeu", File.Exists(Path.Combine(gameDir, coreRel)) && File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.xml")));
                    Check(sb, ref errors, "jonction BepInEx\\plugins vers le profil", Directory.Exists(pluginsLink) && (File.GetAttributes(pluginsLink) & FileAttributes.ReparsePoint) != 0
                        && Path.GetFullPath(Path.Combine(profile, "BepInEx", "plugins")).Equals(Directory.ResolveLinkTarget(pluginsLink, true)?.FullName ?? "", StringComparison.OrdinalIgnoreCase),
                        Directory.ResolveLinkTarget(pluginsLink, true)?.FullName ?? "");
                }

                // Activer / desactiver / desinstaller
                if (modInst != null && modInst.Files.Count > 0)
                {
                    var modFile = modInst.Files[0];
                    ModManager.SetEnabled(profile, modInst, false);
                    Check(sb, ref errors, "desactivation deplace les fichiers", !File.Exists(Path.Combine(profile, modFile)) && File.Exists(Path.Combine(profile, ".disabled", modFile)));
                    var again = InstalledStore.Load(profile).First(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
                    ModManager.SetEnabled(profile, again, true);
                    Check(sb, ref errors, "reactivation restaure les fichiers", File.Exists(Path.Combine(profile, modFile)));
                    var now = InstalledStore.Load(profile).First(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase));
                    ModManager.Uninstall(profile, now);
                    Check(sb, ref errors, "desinstallation du mod", !InstalledStore.Load(profile).Any(m => m.EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase)) && !File.Exists(Path.Combine(profile, modFile)));
                    Check(sb, ref errors, "loader intact apres desinstallation", File.Exists(Path.Combine(profile, coreRel)));
                }

                // Dry-run (aucun lancement)
                var modded = Launcher.Describe(game, profile, false);
                var vanilla = Launcher.Describe(game, profile, true);
                if (melon)
                {
                    Check(sb, ref errors, "dry-run modde", modded == $"\"{game.Exe}\" --melonloader.basedir \"{profile}\" --melonloader.nosfmanifest", modded);
                    Check(sb, ref errors, "dry-run vanilla", vanilla == $"\"{game.Exe}\" --no-mods", vanilla);
                }
                else
                {
                    Check(sb, ref errors, "dry-run modde", modded == $"\"{game.Exe}\"", modded);
                    Check(sb, ref errors, "dry-run vanilla", vanilla == $"\"{game.Exe}\" --doorstop-enabled false", vanilla);
                }

                // Restauration complete du dossier du jeu
                var restored = InjectionManager.RestoreInjection(game);
                Check(sb, ref errors, "restauration injection", restored > 0, $"{restored} elements");
                Check(sb, ref errors, "winhttp.dll retire du jeu", File.Exists(Path.Combine(gameDir, "winhttp.dll")) == hadWinhttp);
                Check(sb, ref errors, "aucun manifeste actif apres restauration", InjectionManager.LoadManifest(game) == null);
                bool linkNow = Directory.Exists(pluginsLink) && (File.GetAttributes(pluginsLink) & FileAttributes.ReparsePoint) != 0;
                Check(sb, ref errors, "etat du dossier jeu identique a l'origine",
                    File.Exists(Path.Combine(gameDir, "winhttp.dll")) == hadWinhttp
                    && File.Exists(Path.Combine(gameDir, "doorstop_config.ini")) == hadDoorstop
                    && File.Exists(Path.Combine(gameDir, ".doorstop_version")) == hadVersion
                    && Directory.Exists(Path.Combine(gameDir, "BepInEx")) == hadBepInEx
                    && Directory.Exists(Path.Combine(gameDir, "MelonLoader")) == hadMelon
                    && linkNow == hadPluginsLink
                    && (hadMelon == false || Directory.GetFiles(Path.Combine(gameDir, "MelonLoader"), "*", SearchOption.AllDirectories).Length == melonFilesBefore)
                    && !File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.xml")));
            }
            catch (Exception ex)
            {
                errors++;
                sb.AppendLine("[EXCEPTION] " + ex);
            }
            finally
            {
                try { if (InjectionManager.LoadManifest(game) != null) InjectionManager.RestoreInjection(game); } catch { }
                try { if (Directory.Exists(profile)) Directory.Delete(profile, true); } catch { }
            }
        }

        return Finish(sb, errors, "selftest-games.txt");
    }

    /// <summary>Rapport de scan complet de la machine (lecture seule) : duree, jeux trouves par source et par moteur.</summary>
    public static Task<int> RunScanReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub scan-report");
        var result = GameScanner.Scan(new GameScanner.Options { IncludeDeep = true });
        sb.AppendLine($"duree: {result.Duration.TotalSeconds:0.0}s dossiers={result.DirsScanned}");
        sb.AppendLine($"jeux: {result.All.Count}");
        foreach (var grp in result.All.GroupBy(g => g.Source).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  source {grp.Key}: {grp.Count()}");
        foreach (var grp in result.All.GroupBy(g => g.Engine).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  moteur {grp.Key}: {grp.Count()}");
        sb.AppendLine("liste:");
        foreach (var g in result.All.OrderBy(g => g.Source).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine($"  {g.Name} [{g.Source} | {g.Engine} {g.Backend} | loader={g.SuggestedLoader} | {g.ModdingStatus}] {g.Exe}");
        var text = sb.ToString();
        Console.Write(text);
        try { File.WriteAllText(Path.Combine(AppPaths.Root, "scan-report.txt"), text, Encoding.UTF8); } catch { }
        return Task.FromResult(0);
    }

    /// <summary>Selftest detection : fixtures Unity/Unreal/Godot/GameMaker, manifeste Epic, fusion, communautes, config, pre-verification, puis scan reel en lecture seule.</summary>
    public static async Task<int> RunScan(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub selftest-scan");
        var errors = 0;
        var fixture = Path.Combine(Path.GetTempPath(), "kiwihub-scan-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(fixture);
            string Touch(params string[] parts)
            {
                var p = Path.Combine(new[] { fixture }.Concat(parts).ToArray());
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllText(p, "x");
                return p;
            }

            // --- Fixtures de jeux ---
            var monoExe = Touch("UnityMono", "UnityMono.exe");
            Touch("UnityMono", "UnityPlayer.dll");
            Touch("UnityMono", "UnityMono_Data", "Managed", "Assembly-CSharp.dll");
            Touch("UnityMono", "MonoBleedingEdge", "mono.exe");
            var il2Exe = Touch("UnityIl2", "UnityIl2.exe");
            Touch("UnityIl2", "UnityPlayer.dll");
            Touch("UnityIl2", "GameAssembly.dll");
            Touch("UnityIl2", "UnityIl2_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
            Touch("UnityIl2", "EasyAntiCheat", "EasyAntiCheat.exe");
            var unrealExe = Touch("UnrealGame", "UnrealGame", "Binaries", "Win64", "UnrealGame-Win64-Shipping.exe");
            Touch("UnrealGame", "UnrealGame", "Content", "Paks", "UnrealGame-Windows.pak");
            var godotExe = Touch("GodotGame", "GodotGame.exe");
            Touch("GodotGame", "GodotGame.pck");
            var gmExe = Touch("GameMakerGame", "GameMakerGame.exe");
            Touch("GameMakerGame", "data.win");
            Touch("Tools", "readme.txt");
            Touch("Tools", "cleaner.exe");
            Touch("Windows", "Hidden.exe"); // dossier exclu du scan
            Touch("Windows", "UnityPlayer.dll");
            Touch("Windows", "Hidden_Data", "Managed", "Assembly-CSharp.dll");

            var raw = GameScanner.ScanDeep(new[] { fixture }, null, out var dirs);
            var found = GameScanner.Merge(raw);
            foreach (var g in found) GameScanner.Enrich(g);
            var byExe = found.ToDictionary(g => GameSources.NormalizeExe(g.Exe));
            DetectedGame? Find(string exe) => byExe.TryGetValue(GameSources.NormalizeExe(exe), out var g) ? g : null;

            Check(sb, ref errors, "scan profond : 5 jeux trouves", found.Count == 5, $"{found.Count} trouve(s), {dirs} dossiers");
            var mono = Find(monoExe);
            Check(sb, ref errors, "Unity Mono detecte", mono != null && mono.Engine == "Unity" && mono.Backend == "Mono" && mono.SuggestedLoader == Loaders.BepInExMono.Id && mono.Name == "UnityMono",
                mono == null ? "absent" : $"{mono.Engine} {mono.Backend} {mono.SuggestedLoader} nom={mono.Name}");
            var il2 = Find(il2Exe);
            Check(sb, ref errors, "Unity IL2CPP detecte", il2 != null && il2.Engine == "Unity" && il2.Backend == "IL2CPP" && il2.SuggestedLoader == Loaders.BepInExIL2CPP.Id,
                il2 == null ? "absent" : $"{il2.Engine} {il2.Backend} {il2.SuggestedLoader}");
            Check(sb, ref errors, "anti-triche Easy Anti-Cheat detecte", il2 != null && il2.AntiCheat == "Easy Anti-Cheat" && il2.ModdingStatus.StartsWith("Anti-triche"), il2?.AntiCheat ?? "");
            var unreal = Find(unrealExe);
            Check(sb, ref errors, "Unreal detecte (non moddable, UE4SS 0.7)", unreal != null && unreal.Engine == "Unreal" && unreal.SuggestedLoader == Loaders.None.Id && !unreal.IsModdable && unreal.Name == "UnrealGame",
                unreal == null ? "absent" : $"{unreal.Engine} {unreal.SuggestedLoader} nom={unreal.Name} dossier={unreal.InstallDir}");
            var godot = Find(godotExe);
            Check(sb, ref errors, "Godot detecte", godot != null && godot.Engine == "Godot" && godot.SuggestedLoader == Loaders.None.Id, godot?.Engine ?? "absent");
            var gm = Find(gmExe);
            Check(sb, ref errors, "GameMaker detecte", gm != null && gm.Engine == "GameMaker" && gm.SuggestedLoader == Loaders.None.Id, gm?.Engine ?? "absent");
            Check(sb, ref errors, "dossier Windows ignore", found.All(g => !g.Exe.Contains("Hidden.exe", StringComparison.OrdinalIgnoreCase)));
            Check(sb, ref errors, "outil sans moteur ignore", found.All(g => !g.Exe.Contains("cleaner.exe", StringComparison.OrdinalIgnoreCase)));

            Check(sb, ref errors, "nettoyage des noms de dossiers",
                GameDetector.CleanGameName("Gang.Beasts.Build.15116041") == "Gang Beasts"
                && GameDetector.CleanGameName("Schedule I (v0.4.6f13)") == "Schedule I"
                && GameDetector.CleanGameName("Raft v1.09 By STG GEGE") == "Raft"
                && GameDetector.CleanGameName("Sons Of The Forest (Build 03102025)") == "Sons Of The Forest"
                && GameDetector.CleanGameName("How to Fish (v1.0.10)") == "How to Fish"
                && GameDetector.CleanGameName("Thief.Simulator.2.v1.27c") == "Thief Simulator 2",
                string.Join(" | ", new[] { "Gang.Beasts.Build.15116041", "Raft v1.09 By STG GEGE", "Thief.Simulator.2.v1.27c" }.Select(GameDetector.CleanGameName)));

            var steamWins = GameScanner.Merge(new[]
            {
                new DetectedGame { Exe = monoExe, Name = "Unity Mono", Source = "disk" },
                new DetectedGame { Exe = monoExe, Name = "Unity Mono", Source = "steam", SteamAppId = 1234 }
            });
            Check(sb, ref errors, "fusion : la source launcher gagne", steamWins.Count == 1 && steamWins[0].Source == "steam" && steamWins[0].SteamAppId == 1234,
                steamWins.Count == 1 ? steamWins[0].Source : "?");

            var epicJson = System.Text.Json.JsonSerializer.Serialize(new { DisplayName = "Test Epic Game", InstallLocation = Path.Combine(fixture, "UnityMono"), LaunchExecutable = "UnityMono.exe" });
            var epic = GameSources.ParseEpicManifest(epicJson);
            Check(sb, ref errors, "manifeste Epic : jeu accepte", epic != null && epic.Name == "Test Epic Game" && GameSources.NormalizeExe(epic.Exe) == GameSources.NormalizeExe(monoExe), epic?.Exe ?? "absent");
            var fabJson = System.Text.Json.JsonSerializer.Serialize(new { DisplayName = "Fab UE Plugin", InstallLocation = Path.Combine(fixture, "Tools"), LaunchExecutable = "" });
            Check(sb, ref errors, "manifeste Epic : plugin ignore", GameSources.ParseEpicManifest(fabJson) == null);

            var comms = new List<CommunityInfo>
            {
                new() { Identifier = "gang-beasts", Name = "Gang Beasts" },
                new() { Identifier = "schedule-i", Name = "Schedule I" },
                new() { Identifier = "sons-of-the-forest", Name = "Sons Of The Forest" }
            };
            Check(sb, ref errors, "communaute : nom exact", GameScanner.MatchCommunity("Gang Beasts", comms) == "gang-beasts");
            Check(sb, ref errors, "communaute : nom compact", GameScanner.MatchCommunity("SonsOfTheForest", comms) == "sons-of-the-forest");
            Check(sb, ref errors, "communaute : dossier nettoye", GameScanner.MatchCommunity("Schedule I (v0.4.6f13)", comms) == "schedule-i");
            Check(sb, ref errors, "communaute : inconnue -> vide", GameScanner.MatchCommunity("Jeu Inconnu XYZ", comms) == "");

            var existing = new List<GameConfig>();
            var cfgMono = SettingsStore.FromDetected(mono!, existing);
            existing.Add(cfgMono);
            Check(sb, ref errors, "config depuis detection : cle/loader/origine",
                cfgMono.Key == "unity-mono" && cfgMono.Loader == Loaders.BepInExMono.Id && cfgMono.SteamMode == SteamMode.Never && cfgMono.Origin == "disk" && cfgMono.LaunchVanillaArgs == "--doorstop-enabled false",
                $"{cfgMono.Key} {cfgMono.Loader} {cfgMono.SteamMode}");
            var cfgMono2 = SettingsStore.FromDetected(mono!, existing);
            Check(sb, ref errors, "cle unique en cas de doublon", cfgMono2.Key == "unity-mono-2", cfgMono2.Key);
            var cfgMc = SettingsStore.FromDetected(new DetectedGame { Name = "Minecraft", Exe = monoExe, Source = "minecraft", Kind = "minecraft", Engine = "Minecraft", SuggestedLoader = Loaders.MinecraftMods.Id, MinecraftVersion = "1.21" }, existing);
            Check(sb, ref errors, "config Minecraft detectee", cfgMc.IsMinecraft && cfgMc.Loader == Loaders.MinecraftMods.Id && cfgMc.MinecraftVersion == "1.21" && cfgMc.Community == "",
                $"{cfgMc.Kind} {cfgMc.Loader} {cfgMc.MinecraftVersion}");
            var steamCfg = SettingsStore.FromDetected(new DetectedGame { Name = "Test Steam", Exe = monoExe, Source = "steam", SteamAppId = 480, Engine = "Unity", SuggestedLoader = Loaders.BepInExMono.Id, Community = "gang-beasts" }, existing);
            Check(sb, ref errors, "config Steam : appid + mode Auto + catalogue", steamCfg.SteamMode == SteamMode.Auto && steamCfg.SteamAppId == 480 && steamCfg.Community == "gang-beasts",
                $"{steamCfg.SteamMode} {steamCfg.SteamAppId} {steamCfg.Community}");

            var cands = GameScanner.MergeCandidates(found, new[] { cfgMono }, new[] { GameSources.NormalizeExe(godotExe) });
            Check(sb, ref errors, "candidats : configures et ignores exclus",
                cands.Count == 3 && cands.All(c => c.Engine != "Godot") && cands.All(c => !GameSources.NormalizeExe(c.Exe).Equals(GameSources.NormalizeExe(monoExe), StringComparison.OrdinalIgnoreCase)),
                $"{cands.Count} candidat(s)");

            // Filtre 0.7 : uniquement les jeux moddables (Unity + catalogue, ou Minecraft), sans anti-triche, doublons regroupes
            var sMono = new DetectedGame { Name = "Unity Mono", Exe = monoExe, Source = "disk", Engine = "Unity", Backend = "Mono", SuggestedLoader = Loaders.BepInExMono.Id, Community = "communaute-a", RealMods = 12 };
            var sMono2 = new DetectedGame { Name = "Unity Mono", Exe = @"G:\copie\UnityMono.exe", Source = "disk", Engine = "Unity", Backend = "Mono", SuggestedLoader = Loaders.BepInExMono.Id, Community = "communaute-a", RealMods = 12 };
            var sSteam = new DetectedGame { Name = "Unity Mono", Exe = @"C:\Steam\UnityMono.exe", Source = "steam", Engine = "Unity", Backend = "Mono", SuggestedLoader = Loaders.BepInExMono.Id, Community = "communaute-a", RealMods = 12 };
            var sFew = new DetectedGame { Name = "Peu De Mods", Exe = @"C:\Jeux\Tests\PeuDeMods.exe", Engine = "Unity", Backend = "IL2CPP", SuggestedLoader = Loaders.MelonLoader.Id, Community = "communaute-faible", RealMods = 1 };
            var sNoCat = new DetectedGame { Name = "Sans Catalogue", Exe = @"C:\Jeux\Tests\SansCatalogue.exe", Engine = "Unity", SuggestedLoader = Loaders.BepInExMono.Id, Community = "" };
            var sAc = new DetectedGame { Name = "AntiCheat", Exe = @"C:\Jeux\Tests\AntiCheat.exe", Engine = "Unity", SuggestedLoader = Loaders.BepInExIL2CPP.Id, Community = "communaute-b", AntiCheat = "Easy Anti-Cheat" };
            var sUnreal = new DetectedGame { Name = "UnrealGame", Exe = unrealExe, Engine = "Unreal", SuggestedLoader = Loaders.None.Id, Community = "bigfoot" };
            var sMc = new DetectedGame { Name = "Minecraft", Exe = monoExe, Kind = "minecraft", Engine = "Minecraft", SuggestedLoader = Loaders.MinecraftMods.Id };
            var sExisting = new DetectedGame { Name = "Deja Configure", Exe = @"C:\Jeux\Tests\DejaConfigure.exe", Engine = "Unity", SuggestedLoader = Loaders.BepInExMono.Id, Community = "communaute-c" };
            var groups = GameScanner.SelectModdableCandidates(new List<DetectedGame> { sMono, sMono2, sSteam, sFew, sNoCat, sAc, sUnreal, sMc, sExisting },
                new[] { new GameConfig { Key = "deja", Name = "Deja Configure", Community = "communaute-c" } });
            var gMono = groups.FirstOrDefault(g => g.Game.Community == "communaute-a");
            Check(sb, ref errors, "moddables : Unity+catalogue (assez de vrais mods) et Minecraft seulement (Unreal, anti-triche, sans catalogue, catalogue trop pauvre, deja configure exclus)",
                groups.Count == 2 && gMono != null && groups.Any(g => g.Game.IsMinecraft) && groups.All(g => g.Game.Engine != "Unreal" && g.Game.AntiCheat.Length == 0 && !g.Game.Community.Equals("communaute-b", StringComparison.OrdinalIgnoreCase) && !g.Game.Community.Equals("communaute-c", StringComparison.OrdinalIgnoreCase) && !g.Game.Community.Equals("communaute-faible", StringComparison.OrdinalIgnoreCase)),
                string.Join(", ", groups.Select(g => g.Game.Name)));
            Check(sb, ref errors, "moddables : doublons regroupes (Steam prioritaire, 2 copies en doublons)",
                gMono != null && gMono.Game.Source == "steam" && gMono.Duplicates.Count == 2,
                gMono == null ? "absent" : $"source={gMono.Game.Source} doublons={gMono.Duplicates.Count}");

            // --- Pre-verification de lancement ---
            var profile = Path.Combine(fixture, "profile");
            Directory.CreateDirectory(profile);
            var fakeGame = new GameConfig { Key = "t", Name = "Test", Exe = monoExe, Loader = Loaders.BepInExMono.Id, DoorstopFiles = Loaders.BepInExMono.DoorstopFiles.ToList() };
            var p1 = LaunchCheck.Problems(fakeGame, profile, false);
            Check(sb, ref errors, "pre-verification : loader absent signale", p1.Any(p => p.Contains("loader", StringComparison.OrdinalIgnoreCase) && p.Contains("BepInEx 5 Mono")), string.Join(" | ", p1));
            Check(sb, ref errors, "pre-verification : aucun mod actif signale", p1.Any(p => p.Contains("Aucun mod actif")), "");
            Directory.CreateDirectory(Path.Combine(profile, "BepInEx", "core"));
            File.WriteAllText(Path.Combine(profile, "BepInEx", "core", "BepInEx.Preloader.dll"), "x");
            File.WriteAllText(Path.Combine(profile, "BepInEx", "core", "BepInEx.dll"), "x");
            File.WriteAllText(Path.Combine(profile, "winhttp.dll"), "x");
            File.WriteAllText(Path.Combine(profile, "doorstop_config.ini"), "target_assembly=BepInEx\\core\\BepInEx.Preloader.dll\n");
            Directory.CreateDirectory(Path.Combine(profile, "BepInEx", "plugins"));
            InstalledStore.Save(profile, new List<InstalledMod>
            {
                new() { Namespace = "T", Name = "Mod", FullName = "T-Mod", ProjectId = "T-Mod", VersionNumber = "1.0.0", Source = "thunderstore", Files = new List<string> { Path.Combine("BepInEx", "plugins", "Mod.dll") }, Enabled = true }
            });
            var p2 = LaunchCheck.Problems(fakeGame, profile, false);
            Check(sb, ref errors, "pre-verification : fichier de mod introuvable signale", p2.Count == 1 && p2[0].Contains("introuvable"), string.Join(" | ", p2));
            File.WriteAllText(Path.Combine(profile, "BepInEx", "plugins", "Mod.dll"), "x");
            var p3 = LaunchCheck.Problems(fakeGame, profile, false);
            Check(sb, ref errors, "pre-verification : tout est bon -> aucun probleme", p3.Count == 0, string.Join(" | ", p3));

            // --- Machine reelle (lecture seule) ---
            var fast = GameScanner.Merge(GameSources.DetectAll());
            var summary = string.Join(", ", fast.GroupBy(g => g.Source).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}:{g.Count()}"));
            Check(sb, ref errors, "machine : sources rapides sans erreur", true, $"{fast.Count} jeu(x) — {summary}");
            string[] notGames = { "Brave", "Google Chrome", "Notepad++", "WinRAR", "EA app", "Rockstar Games Launcher", "Ubisoft Connect", "Epic Games Launcher", "Steam", "NVIDIA Pilote graphique 576.52", "MSI Center SDK" };
            Check(sb, ref errors, "machine : aucun outil evident detecte", fast.All(g => !notGames.Any(n => g.Name.Equals(n, StringComparison.OrdinalIgnoreCase))),
                string.Join(" | ", fast.Select(g => g.Name)));
            if (GameDetector.FindSteamGames().Count > 0)
                Check(sb, ref errors, "machine : jeux Steam detectes", fast.Any(g => g.Source == "steam"), $"{fast.Count(g => g.Source == "steam")} Steam");
            foreach (var g in fast) sb.AppendLine($"  machine: {g.Name} [{g.Source}] {g.Exe}");

            var jeuxRoot = @"C:\Jeux";
            if (Directory.Exists(jeuxRoot))
            {
                var sw = Stopwatch.StartNew();
                var realRaw = GameScanner.ScanDeep(new[] { jeuxRoot }, null, out var jeuxDirs);
                sw.Stop();
                var realFound = GameScanner.Merge(realRaw);
                foreach (var g in realFound) GameScanner.Enrich(g);
                Check(sb, ref errors, "reel : scan de C:\\Jeux", realFound.Count >= 10, $"{realFound.Count} jeu(x) en {sw.Elapsed.TotalSeconds:0.0}s ({jeuxDirs} dossiers)");
                Check(sb, ref errors, "reel : moteurs Unity et Unreal presents",
                    realFound.Any(g => g.Engine == "Unity") && realFound.Any(g => g.Engine == "Unreal"),
                    string.Join(", ", realFound.GroupBy(g => g.Engine).Select(g => $"{g.Key}:{g.Count()}")));
                Check(sb, ref errors, "reel : Schedule I, Raft, Gang Beasts trouves",
                    realFound.Any(g => g.Exe.EndsWith(@"\Schedule I\Schedule I.exe", StringComparison.OrdinalIgnoreCase))
                    && realFound.Any(g => g.Name.Equals("Raft", StringComparison.OrdinalIgnoreCase))
                    && realFound.Any(g => g.Name.Equals("Gang Beasts", StringComparison.OrdinalIgnoreCase)),
                    string.Join(" | ", realFound.Select(g => g.Name).Take(30)));

                var realCands = GameScanner.MergeCandidates(realFound, Array.Empty<GameConfig>(), Array.Empty<string>());
                await GameScanner.PrepareCandidatesAsync(realCands);
                var gb = realCands.FirstOrDefault(g => g.Name.Equals("Gang Beasts", StringComparison.OrdinalIgnoreCase));
                Check(sb, ref errors, "reel : Gang Beasts -> catalogue gang-beasts + MelonLoader", gb != null && gb.Community == "gang-beasts" && gb.SuggestedLoader == Loaders.MelonLoader.Id,
                    gb == null ? "absent" : $"{gb.Community} / {gb.SuggestedLoader}");
                var s1 = realCands.FirstOrDefault(g => g.Name.Equals("Schedule I", StringComparison.OrdinalIgnoreCase));
                Check(sb, ref errors, "reel : Schedule I -> catalogue schedule-i + MelonLoader", s1 != null && s1.Community == "schedule-i" && s1.SuggestedLoader == Loaders.MelonLoader.Id,
                    s1 == null ? "absent" : $"{s1.Community} / {s1.SuggestedLoader}");
                var realGroups = GameScanner.SelectModdableCandidates(realCands, Array.Empty<GameConfig>());
                var insideLookup = await ThunderstoreSource.LookupCommunityAsync("inside-the-backrooms");
                var insideCand = new DetectedGame { Name = "Inside the Backrooms", Exe = @"C:\Jeux\Tests\InsideTheBackrooms.exe", Engine = "Unity", Backend = "IL2CPP", SuggestedLoader = Loaders.MelonLoader.Id, Community = "inside-the-backrooms", RealMods = insideLookup.RealMods };
                var insideGroups = GameScanner.SelectModdableCandidates(new List<DetectedGame> { insideCand }, Array.Empty<GameConfig>());
                Check(sb, ref errors, "reel : communautes trop pauvres exclues (Inside the Backrooms : 4 paquets dont 1 seul mod)",
                    insideLookup.Ok && insideLookup.Count <= 6 && insideLookup.RealMods <= 2 && insideGroups.Count == 0
                    && realGroups.Any(g => g.Game.Name.Equals("Gang Beasts", StringComparison.OrdinalIgnoreCase)),
                    string.Join(", ", realGroups.Select(g => g.Game.Name)) + $" | inside-the-backrooms count={insideLookup.Count} realMods={insideLookup.RealMods} retenu={insideGroups.Count > 0}");
                foreach (var g in realFound)
                    sb.AppendLine($"  reel: {g.Name} [{g.Engine} {g.Backend}] {g.Source} -> {g.SuggestedLoader} / {g.Community}{(g.AntiCheat.Length > 0 ? " / anti-triche " + g.AntiCheat : "")} | {g.Exe}");
            }
            else
            {
                sb.AppendLine("  (C:\\Jeux absent : scan reel ignore)");
            }
        }
        catch (Exception ex)
        {
            errors++;
            sb.AppendLine("[EXCEPTION] " + ex);
        }
        finally
        {
            try { if (Directory.Exists(fixture)) Directory.Delete(fixture, true); } catch { }
        }
        return Finish(sb, errors, "selftest-scan.txt");
    }

    private sealed class BridgeTestHost : IBridgeHost
    {
        public string? NextExe = null, NextFolder = null, NextSaveZip = null, NextOpenZip = null, NextModFile = null, NextSaveShare = null, NextOpenShare = null, LastOpenedFolder = null, LastOpenedUrl = null;
        public string[] NextModFiles = Array.Empty<string>();
        public string? PickExe(string? current) => NextExe;
        public string? PickFolder(string? start) => NextFolder;
        public string? PickSaveZip(string suggestedName) => NextSaveZip;
        public string? PickOpenZip() => NextOpenZip;
        public string? PickModFile() => NextModFile;
        public string[] PickModFiles() => NextModFiles;
        public string? PickSaveShare(string suggestedName) => NextSaveShare;
        public string? PickOpenShare() => NextOpenShare;
        public void OpenFolder(string path) => LastOpenedFolder = path;
        public void OpenUrl(string url) => LastOpenedUrl = url;
        public bool NextConfirmExe = false, NextConfirmArgs = false, NextConfirmNxm = false;
        public int ConfirmExeCalls, ConfirmArgsCalls, ConfirmNxmCalls;
        public bool ConfirmExecutableChange(string? previousExe, string newExe) { ConfirmExeCalls++; return NextConfirmExe; }
        public bool ConfirmLaunchArgsChange(string gameName, string previousModdedArgs, string newModdedArgs, string previousVanillaArgs, string newVanillaArgs) { ConfirmArgsCalls++; return NextConfirmArgs; }
        public bool ConfirmNxmTakeover(string currentHandler) { ConfirmNxmCalls++; return NextConfirmNxm; }
        public bool NextConfirmInstaller = false;
        public int ConfirmInstallerCalls, LaunchInstallerCalls;
        public string LastInstallerName = "", LastInstallerSha = "", LastLaunchedInstaller = "";
        public bool ConfirmInstallerLaunch(string fileName, string sha256) { ConfirmInstallerCalls++; LastInstallerName = fileName; LastInstallerSha = sha256; return NextConfirmInstaller; }
        public void LaunchInstaller(string path) { LaunchInstallerCalls++; LastLaunchedInstaller = path; }
        public string LastLaunchedProtocol = "", LastLaunchedExe = "", LastExternalWorkDir = "";
        public int ProtocolLaunchCalls, ExternalExeCalls;
        public bool NextProtocolLaunchOk = true, NextExternalExeOk = true;
        public bool LaunchProtocolUri(string uri) { ProtocolLaunchCalls++; LastLaunchedProtocol = uri; return NextProtocolLaunchOk; }
        public bool LaunchExecutableFile(string exe, string? workingDirectory = null) { ExternalExeCalls++; LastLaunchedExe = exe; LastExternalWorkDir = workingDirectory ?? ""; return NextExternalExeOk; }
        public int WebView2Clears;
        public Task<bool> ClearWebView2CacheAsync() { WebView2Clears++; return Task.FromResult(true); }

        // Module Web : compteurs pour verifier qu'aucun chargement n'a lieu quand le module est desactive.
        public string LastWebOpenedUrl = "";
        public int WebOpenCalls, WebBackCalls, WebForwardCalls, WebReloadCalls, WebBoundsCalls, WebHideCalls, WebDisableCalls, WebShowCalls, WebGoHomeCalls, WebReleaseCalls;
        public WebStateDto SimulatedWebState = new();
        public Task<WebStateDto> WebOpenAsync(string url)
        {
            WebOpenCalls++;
            LastWebOpenedUrl = url;
            SimulatedWebState = new WebStateDto { Enabled = true, Created = true, Visible = true, Url = url };
            return Task.FromResult(SimulatedWebState);
        }
        public WebStateDto WebBack() { WebBackCalls++; return SimulatedWebState; }
        public WebStateDto WebForward() { WebForwardCalls++; return SimulatedWebState; }
        public WebStateDto WebReload() { WebReloadCalls++; return SimulatedWebState; }
        public void WebSetBounds(double x, double y, double width, double height, double scale) { WebBoundsCalls++; }
        public WebStateDto WebHide() { WebHideCalls++; SimulatedWebState.Visible = false; return SimulatedWebState; }
        public WebStateDto WebShow() { WebShowCalls++; if (SimulatedWebState.Created) SimulatedWebState.Visible = true; return SimulatedWebState; }
        public WebStateDto WebGoHome() { WebGoHomeCalls++; SimulatedWebState.Visible = false; SimulatedWebState.Url = ""; SimulatedWebState.Title = ""; return SimulatedWebState; }
        public void WebRelease() { WebReleaseCalls++; SimulatedWebState = new WebStateDto(); }
        public void WebDisable() { WebDisableCalls++; SimulatedWebState = new WebStateDto(); }
        public WebStateDto WebGetState() => SimulatedWebState;
        public int CloseForUpdateCalls;
        public void CloseForUpdate() => CloseForUpdateCalls++;
    }

    private sealed class FailingNexusSource : IModSource
    {
        public string Id => "nexus";
        public string DisplayName => "Nexus Mods";
        public bool Supports(GameConfig game) => true;
        public CatalogSearchCapabilities Capabilities => new();
        public Task<CatalogResult> SearchAsync(GameConfig game, CatalogSearchRequest request, CancellationToken ct = default) => GetCatalogAsync(game, false, ct);
        public Task<CatalogResult> GetCatalogAsync(GameConfig game, bool force, CancellationToken ct = default) => Task.FromResult(new CatalogResult());
        public Task<List<CatalogVersion>> GetVersionsAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default) => Task.FromResult(new List<CatalogVersion>());
        public Task<CatalogMod?> GetModAsync(GameConfig game, string id, CancellationToken ct = default) => Task.FromResult<CatalogMod?>(null);
        public string? ResolveDependencyId(List<CatalogMod> catalog, string dependency) => dependency;
        public Task<ModDetails> GetDetailsAsync(GameConfig game, CatalogMod mod, CatalogVersion? version, CancellationToken ct = default) => Task.FromResult(new ModDetails());
        public Task<string> DownloadAsync(CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress = null, CancellationToken ct = default) => throw new InvalidOperationException("telechargement Nexus simule en echec");
        public string? CompatibilityError(GameConfig game, CatalogMod mod, CatalogVersion? version) => null;
        public Task<CatalogVersion?> GetLatestVersionAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default) => Task.FromResult<CatalogVersion?>(null);
    }

    private static HttpResponseMessage TestJsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK, int? retryAfterSeconds = null)
    {
        var resp = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (retryAfterSeconds is int seconds) resp.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        return resp;
    }

    /// <summary>Routeur HTTP simule des auto-tests de prix : cle = chemin + requete, aucune requete reelle.</summary>
    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> TestPriceRouter(
        Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> routes, List<string> seen)
    {
        return (req, ct) =>
        {
            var uri = req.RequestUri!;
            lock (seen) seen.Add(uri.Host + uri.PathAndQuery);
            return Task.FromResult(routes.TryGetValue(uri.PathAndQuery, out var handler)
                ? handler(req)
                : TestJsonResponse("{}", HttpStatusCode.NotFound));
        };
    }

    private static string TestRequestBody(HttpRequestMessage req)
        => req.Content == null ? "" : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();

    /// <summary>Selftest du pont UI (AppBridge) : etat, profils persistants, catalogue, details, installation, actions en lot, lancement (sans lancer de jeu), edition de jeux.</summary>
    public static async Task<int> RunBridge(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub selftest-bridge");
        var errors = 0;
        var testRoot = Path.Combine(Path.GetTempPath(), "kiwihub-bridge-" + Guid.NewGuid().ToString("N"));
        var fakeGame = Path.Combine(testRoot, "fakegame");
        var fakeExe = Path.Combine(fakeGame, "Raft.exe");
        try
        {
            Directory.CreateDirectory(testRoot);
            AppPaths.RootOverride = Path.Combine(testRoot, "data");
            Directory.CreateDirectory(AppPaths.RootOverride);
            var json = System.Text.Json.JsonSerializer.Serialize(settings);
            var copy = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Directory.CreateDirectory(fakeGame);
            File.WriteAllText(fakeExe, "dummy");
            var profilesRoot = Path.Combine(testRoot, "profiles");
            copy.Games.Clear();
            copy.Games.Add(new GameConfig
            {
                Key = "bridge-test", Name = "Raft (test pont)", Exe = fakeExe, Community = "raft", Loader = Loaders.BepInExMono.Id,
                Kind = "thunderstore", SteamMode = SteamMode.Never, Origin = "disk", Engine = "Unity",
                LaunchVanillaArgs = "--doorstop-enabled false", DoorstopFiles = Loaders.BepInExMono.DoorstopFiles.ToList(), ProfileRoot = profilesRoot
            });
            copy.LastGameKey = "bridge-test";
            copy.Favorites.Clear(); copy.ScanIgnored.Clear(); copy.ScanCache.Clear(); copy.LastDeepScanUtc = null; copy.AutoScan = true;

            var host = new BridgeTestHost();
            var sent = new List<string>();
            var bridge = new AppBridge(copy, host, m => { lock (sent) sent.Add(m); }, _ => { });
            int seq = 0;

            async Task<string> RawCall(string cmd, object? args)
            {
                lock (sent) sent.Clear();
                var req = System.Text.Json.JsonSerializer.Serialize(new { id = (++seq).ToString(), cmd, args = args ?? new { } });
                await bridge.HandleMessageAsync(req);
                lock (sent) return sent.Last();
            }
            async Task<JsonElement> Call(string cmd, object? args = null)
            {
                using var doc = JsonDocument.Parse(await RawCall(cmd, args));
                var root = doc.RootElement.Clone();
                if (!root.GetProperty("ok").GetBoolean()) throw new InvalidOperationException(root.TryGetProperty("error", out var er) ? er.GetString() ?? "erreur" : "erreur");
                return root.GetProperty("data").Clone();
            }
            async Task<string> CallError(string cmd, object? args = null)
            {
                using var doc = JsonDocument.Parse(await RawCall(cmd, args));
                var root = doc.RootElement;
                return root.GetProperty("ok").GetBoolean() ? "" : (root.TryGetProperty("error", out var er) ? er.GetString() ?? "" : "");
            }
            bool HasEvent(string name) { lock (sent) return sent.Any(m => m.Contains($"\"event\":\"{name}\"", StringComparison.Ordinal)); }
            static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static bool IsNull(JsonElement e, string name) => !e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null;
            static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
            static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
            static int Len(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.GetArrayLength() : -1;

            var st = await Call("init");
            Check(sb, ref errors, "init : version 0.22.1, 1 jeu, aucun profil", Str(st, "version") == "0.22.1" && Len(st, "games") == 1 && IsNull(st, "activeProfile"), $"version={Str(st, "version")} jeux={Len(st, "games")}");
            bool acuDefault = st.GetProperty("settings").TryGetProperty("autoCheckUpdates", out var acuEl) && acuEl.ValueKind == JsonValueKind.False;
            Check(sb, ref errors, "reglage autoCheckUpdates desactive par defaut", acuDefault);

            // --- Cle API CurseForge : migration DPAPI, sauvegarde, idempotence, aucun secret en clair ---
            {
                const string cfLegacySecret = "cf-legacy-secret-migration-0191";
                CurseForgeKeyStore.ResetCacheForTests();
                CurseForgeKeyStore.Delete();
                var legacyPath = AppPaths.SettingsFile;
                var legacyJson = JsonSerializer.Serialize(new { Version = 3, Games = copy.Games, CurseForgeApiKey = cfLegacySecret });
                File.WriteAllText(legacyPath, legacyJson, Encoding.UTF8);
                var migrated = SettingsStore.Load();
                string settingsRaw = File.ReadAllText(legacyPath, Encoding.UTF8);
                string backupPath = legacyPath + ".bak";
                string backupRaw = File.Exists(backupPath) ? File.ReadAllText(backupPath, Encoding.UTF8) : "";
                string cfKeyFile = Path.Combine(AppPaths.Root, "secrets", "curseforge.dpapi");
                bool cfEncrypted = File.Exists(cfKeyFile) && !Encoding.UTF8.GetString(File.ReadAllBytes(cfKeyFile)).Contains(cfLegacySecret, StringComparison.Ordinal);
                CurseForgeKeyStore.ResetCacheForTests();
                bool cfRoundTrip = CurseForgeKeyStore.GetKey() == cfLegacySecret;
                DateTime backupStamp = File.Exists(backupPath) ? File.GetLastWriteTimeUtc(backupPath) : DateTime.MinValue;
                var again = SettingsStore.Load();
                bool cfIdempotent = again.CurseForgeApiKey == null && CurseForgeKeyStore.GetKey() == cfLegacySecret
                    && File.Exists(backupPath) && File.GetLastWriteTimeUtc(backupPath) == backupStamp
                    && !File.ReadAllText(legacyPath, Encoding.UTF8).Contains(cfLegacySecret, StringComparison.Ordinal);
                Check(sb, ref errors, "CurseForge migration cle en clair -> DPAPI + settings.json.bak, champ retire, idempotente",
                    migrated.CurseForgeApiKey == null && cfEncrypted && cfRoundTrip && cfIdempotent
                    && backupRaw.Contains(cfLegacySecret, StringComparison.Ordinal)
                    && !settingsRaw.Contains(cfLegacySecret, StringComparison.Ordinal)
                    && !settingsRaw.Contains("CurseForgeApiKey", StringComparison.OrdinalIgnoreCase),
                    $"chiffre={cfEncrypted} allerRetour={cfRoundTrip} idempotente={cfIdempotent}");
                bool logLeakMigr = File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains(cfLegacySecret, StringComparison.Ordinal);
                Check(sb, ref errors, "CurseForge migration : aucune cle dans les logs", !logLeakMigr);
                const string cfRuntimeSecret = "cf-runtime-secret-bridge-0191";
                var savedState = await RawCall("saveSettings", new { curseForgeKey = cfRuntimeSecret });
                string cfLogRaw = File.Exists(AppPaths.LogFile) ? File.ReadAllText(AppPaths.LogFile) : "";
                bool runtimeOk = CurseForgeKeyStore.GetKey() == cfRuntimeSecret && savedState.Contains("\"cfKeySet\":true", StringComparison.Ordinal)
                    && !savedState.Contains(cfRuntimeSecret, StringComparison.Ordinal) && !cfLogRaw.Contains(cfRuntimeSecret, StringComparison.Ordinal);
                string clearProbeValue = "valeur-sonde-" + "0191";
                var clearProbe = new AppSettings { Games = copy.Games, CurseForgeApiKey = clearProbeValue };
                SettingsStore.Save(clearProbe);
                string probeRaw = File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8);
                bool saveNeverClear = !probeRaw.Contains(clearProbeValue, StringComparison.Ordinal)
                    && !probeRaw.Contains("CurseForgeApiKey", StringComparison.OrdinalIgnoreCase);
                Check(sb, ref errors, "CurseForge : cle runtime via DPAPI, etat sans secret, Save n'ecrit jamais en clair",
                    runtimeOk && saveNeverClear, $"runtime={runtimeOk} saveSansClair={saveNeverClear}");
                CurseForgeSource.SetApiKey("");
                CurseForgeKeyStore.Delete();
                CurseForgeKeyStore.ResetCacheForTests();
                try { File.Delete(legacyPath); File.Delete(backupPath); } catch { }
            }

            // --- Cadre de modules + module Web (testes sans WebView2 reel) ---
            var webModule = st.GetProperty("modules").EnumerateArray().FirstOrDefault(m => Str(m, "id") == "web");
            var webPerms = webModule.ValueKind == JsonValueKind.Object && webModule.TryGetProperty("permissions", out var wpEl) && wpEl.ValueKind == JsonValueKind.Array
                ? wpEl.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new List<string>();
            Check(sb, ref errors, "module Web livre, actif par defaut, menu et permissions",
                webModule.ValueKind == JsonValueKind.Object && Bool(webModule, "enabled") && Bool(webModule, "builtIn") &&
                Str(webModule, "name") == "Web" && Str(webModule, "version") == "0.22.1" && Str(webModule, "entry") == "web" &&
                webModule.TryGetProperty("menu", out var wmEl) && Str(wmEl, "label") == "Web" && Str(wmEl, "icon") == "globe" && Int(wmEl, "order") == 15 &&
                webPerms.SequenceEqual(new[] { "browser", "external-open", "nxm-handoff" }),
                webModule.ValueKind == JsonValueKind.Object ? $"{Str(webModule, "id")} enabled={Bool(webModule, "enabled")} perms={string.Join(",", webPerms)}" : "absent");
            var modList = await Call("modulesList");
            Check(sb, ref errors, "modulesList : seul le module embarque Web existe", Len(modList, "modules") == 1 && Str(modList.GetProperty("modules")[0], "id") == "web");
            Check(sb, ref errors, "registre : aucun module externe ou inconnu", ModuleRegistry.Find("web") != null && ModuleRegistry.Find("inconnu") == null && ModuleRegistry.All.Count == 1);

            var wState = await Call("webState");
            Check(sb, ref errors, "webState initial : actif, aucune WebView2 creee, aucune requete", Bool(wState, "enabled") && !Bool(wState, "created") && !Bool(wState, "visible") && host.WebOpenCalls == 0 && host.LastOpenedUrl == null);

            // Politique de liste blanche : domaine exact ou sous-domaine precede d'un point, HTTPS uniquement.
            var allowedUrls = new[]
            {
                "https://nexusmods.com/", "https://www.nexusmods.com/raft", "https://users.nexusmods.com/auth/login",
                "https://thunderstore.io/c/raft/", "https://modrinth.com/mod/fabric-api", "https://www.curseforge.com/minecraft"
            };
            Check(sb, ref errors, "liste blanche : domaines officiels et sous-domaines acceptes", allowedUrls.All(u => ModuleWebPolicy.Classify(u, out _, out _) == WebUrlKind.Allowed), string.Join(" | ", allowedUrls.Where(u => !ModuleWebPolicy.IsAllowed(u))));
            // Pieges de liste blanche : jamais Allowed (http:// et domaines externes passent par OpenUrl, pas le WebView2).
            var notAllowedUrls = new[]
            {
                "https://evilnexusmods.com/", "https://nexusmods.com.autre.site/", "https://nexusmods.com.evil.example/",
                "http://nexusmods.com/", "http://www.nexusmods.com/", "http://nexusmods.com.evil.example/"
            };
            var leakedAllowed = notAllowedUrls.Where(u => ModuleWebPolicy.Classify(u, out _, out _) == WebUrlKind.Allowed).ToList();
            Check(sb, ref errors, "liste blanche : evilnexusmods, suffixe .autre.site et http:// refuses (jamais Allowed)", leakedAllowed.Count == 0, string.Join(" | ", leakedAllowed));
            Check(sb, ref errors, "http:// refuse dans le navigateur integre (jamais Allowed)", ModuleWebPolicy.Classify("http://nexusmods.com/", out _, out _) == WebUrlKind.External && ModuleWebPolicy.Classify("http://127.0.0.1/", out _, out _) == WebUrlKind.Blocked);
            var blockedUrls = new[]
            {
                "https://user@nexusmods.com/", "https://user:pass@nexusmods.com/", "https://nexusmods.com@evil.com/",
                "https://127.0.0.1/", "https://[::1]/", "https://192.168.1.10/", "https://2130706433/",
                "ftp://nexusmods.com/", "javascript:alert(1)", "file:///C:/Windows/win.ini", "data:text/html,x", "//nexusmods.com/x",
                "https://nexusmods.com:8443/", "https://nexusmods.com./", "https://nexusmods.com%2eevil.com/", "https://localhost/",
                "https://nexusmods.com/\nsecret"
            };
            var leakedBlocked = blockedUrls.Where(u => ModuleWebPolicy.Classify(u, out _, out _) != WebUrlKind.Blocked).ToList();
            Check(sb, ref errors, "liste blanche : userinfo, IP, ports, schemas inconnus refuses (Blocked)", leakedBlocked.Count == 0, string.Join(" | ", leakedBlocked));
            Check(sb, ref errors, "domaines externes https/http -> External (OpenUrl)", ModuleWebPolicy.Classify("https://example.com/page", out _, out _) == WebUrlKind.External && ModuleWebPolicy.Classify("http://example.com/page", out _, out _) == WebUrlKind.External);

            // Navigation autorisee -> WebView2 du module (mock), evenement webState.
            var rawOpen = await RawCall("webOpen", new { url = "https://www.nexusmods.com/raft" });
            Check(sb, ref errors, "webOpen autorise : WebView2 module demandee + webState emis",
                rawOpen.Contains("\"ok\":true", StringComparison.Ordinal) && host.WebOpenCalls == 1 && host.LastWebOpenedUrl == "https://www.nexusmods.com/raft" && HasEvent("webState"), rawOpen);
            var wOpened = await Call("webState");
            Check(sb, ref errors, "webState apres ouverture : URL autorisee exposee", Bool(wOpened, "created") && Bool(wOpened, "visible") && Str(wOpened, "url") == "https://www.nexusmods.com/raft", Str(wOpened, "url"));
            var wNav = await Call("webNavigate", new { url = "www.modrinth.com/mod/sodium" });
            Check(sb, ref errors, "webNavigate : saisie sans schema completee en https", host.WebOpenCalls == 2 && host.LastWebOpenedUrl == "https://www.modrinth.com/mod/sodium" && Str(wNav, "url") == "https://www.modrinth.com/mod/sodium", host.LastWebOpenedUrl);

            // URL externe -> OpenUrl, jamais dans le WebView2 du module.
            var beforeOpenCalls = host.WebOpenCalls;
            var wExt = await Call("webOpen", new { url = "https://example.com/telechargement" });
            Check(sb, ref errors, "webOpen externe : OpenUrl appele, pas de WebView2 module", host.LastOpenedUrl == "https://example.com/telechargement" && host.WebOpenCalls == beforeOpenCalls && Str(wExt, "url") == "https://www.modrinth.com/mod/sodium", $"{host.LastOpenedUrl}");
            // evilnexusmods.com : jamais dans le WebView2, redirige vers le navigateur par defaut (OpenUrl).
            var wEvil = await Call("webNavigate", new { url = "evilnexusmods.com/secret?x=1" });
            Check(sb, ref errors, "evilnexusmods : refuse dans le WebView2, ouvert via OpenUrl", host.LastOpenedUrl == "https://evilnexusmods.com/secret?x=1" && host.WebOpenCalls == beforeOpenCalls && Str(wEvil, "url") == "https://www.modrinth.com/mod/sodium", $"{host.LastOpenedUrl}");
            var beforeOpenUrl = host.LastOpenedUrl;
            var blockedErr = await CallError("webNavigate", new { url = "https://127.0.0.1/secret?x=1" });
            Check(sb, ref errors, "webNavigate bloque : erreur generique sans URL brute", blockedErr.Length > 0 && !blockedErr.Contains("127.0.0.1", StringComparison.Ordinal) && !blockedErr.Contains("secret", StringComparison.Ordinal) && host.WebOpenCalls == beforeOpenCalls && host.LastOpenedUrl == beforeOpenUrl, blockedErr);
            var blockedHost = await CallError("webOpen", new { url = "https://user:pass@nexusmods.com/" });
            Check(sb, ref errors, "webOpen userinfo refuse sans appel hote", blockedHost.Length > 0 && host.LastOpenedUrl == beforeOpenUrl && host.WebOpenCalls == beforeOpenCalls, blockedHost);

            // nxm:// : transmis brut au flux existant, jamais logue ni expose.
            _ = await Call("nexusUiReady");
            const string secretKey = "SECRET-NXM-KEY-123";
            const string nxmUrl = "nxm://domaine-absent-test/mods/42/files/99?key=" + secretKey + "&expires=1999999999&user_id=7";
            int beforeNxmOpen = host.WebOpenCalls;
            string? beforeNxmExt = host.LastOpenedUrl;
            lock (sent) sent.Clear();
            var nxmRaw = await RawCall("webOpen", new { url = nxmUrl });
            for (int i = 0; i < 30; i++)
            {
                bool done; lock (sent) done = sent.Any(m => m.Contains("\"event\":\"nexusNxmResult\"", StringComparison.Ordinal));
                if (done) break;
                await Task.Delay(20);
            }
            string sentJoined; lock (sent) sentJoined = string.Join("\n", sent);
            string logText = "";
            try { if (File.Exists(AppPaths.LogFile)) logText = File.ReadAllText(AppPaths.LogFile); } catch { }
            Check(sb, ref errors, "nxm:// : transmis au flux existant sans WebView2 ni OpenUrl",
                host.WebOpenCalls == beforeNxmOpen && host.LastOpenedUrl == beforeNxmExt && sentJoined.Contains("\"event\":\"nexusNxmResult\"", StringComparison.Ordinal),
                $"open={host.WebOpenCalls} ext={host.LastOpenedUrl} result={sentJoined.Contains("nexusNxmResult", StringComparison.Ordinal)}");
            Check(sb, ref errors, "nxm:// : cle et parametres absents des evenements, erreurs, etat et journal",
                !sentJoined.Contains(secretKey, StringComparison.Ordinal) && !sentJoined.Contains("expires=", StringComparison.Ordinal) && !sentJoined.Contains("user_id=", StringComparison.Ordinal) &&
                !sentJoined.Contains(nxmUrl, StringComparison.Ordinal) && !logText.Contains(secretKey, StringComparison.Ordinal) && !logText.Contains("expires=", StringComparison.Ordinal) && !logText.Contains("nxm://", StringComparison.Ordinal),
                "fuite nxm detectee");
            var wAfterNxm = await Call("webState");
            Check(sb, ref errors, "nxm:// : jamais expose comme URL courante", !Str(wAfterNxm, "url").StartsWith("nxm", StringComparison.OrdinalIgnoreCase) && !wAfterNxm.ToString().Contains(secretKey, StringComparison.Ordinal));

            // Desactivation : aucune commande Web, aucune WebView2, aucune requete.
            var stDisabled = await Call("setModuleEnabled", new { id = "web", enabled = false });
            var webDisabled = stDisabled.GetProperty("modules").EnumerateArray().FirstOrDefault(m => Str(m, "id") == "web");
            Check(sb, ref errors, "desactivation module Web : etat mis a jour + WebView2 detruite", webDisabled.ValueKind == JsonValueKind.Object && !Bool(webDisabled, "enabled") && host.WebDisableCalls == 1 && copy.Modules != null && copy.Modules.TryGetValue("web", out var savedOn) && !savedOn);
            int callsBeforeDisabled = host.WebOpenCalls, backBefore = host.WebBackCalls, fwdBefore = host.WebForwardCalls, reloadBefore = host.WebReloadCalls, hideBefore = host.WebHideCalls;
            var errDisabledOpen = await CallError("webOpen", new { url = "https://www.nexusmods.com/" });
            var errDisabledNav = await CallError("webNavigate", new { url = "https://modrinth.com/" });
            var errDisabledBack = await CallError("webBack");
            var errDisabledForward = await CallError("webForward");
            var errDisabledReload = await CallError("webReload");
            var errDisabledState = await CallError("webState");
            var disabledHide = await Call("webHide");
            _ = await Call("webSetBounds", new { x = 0, y = 0, width = 10, height = 10, scale = 1 });
            Check(sb, ref errors, "module Web desactive : toutes les commandes refusees, aucun chargement",
                errDisabledOpen.Contains("desactive", StringComparison.Ordinal) && errDisabledNav.Length > 0 && errDisabledBack.Length > 0 && errDisabledForward.Length > 0 && errDisabledReload.Length > 0 && errDisabledState.Length > 0 &&
                !Bool(disabledHide, "enabled") && host.WebOpenCalls == callsBeforeDisabled && host.WebBackCalls == backBefore && host.WebForwardCalls == fwdBefore && host.WebReloadCalls == reloadBefore && host.WebHideCalls == hideBefore,
                $"open={errDisabledOpen} nav={errDisabledNav} back={errDisabledBack}");
            var stRe = await Call("init");
            var reModule = stRe.GetProperty("modules").EnumerateArray().FirstOrDefault(m => Str(m, "id") == "web");
            Check(sb, ref errors, "module Web desactive : init le montre inactif", reModule.ValueKind == JsonValueKind.Object && !Bool(reModule, "enabled"));
            _ = await Call("setModuleEnabled", new { id = "web", enabled = true });
            var afterRe = await Call("webOpen", new { url = "https://thunderstore.io/" });
            Check(sb, ref errors, "reactivation module Web : navigation a nouveau possible", host.WebOpenCalls == callsBeforeDisabled + 1 && host.LastWebOpenedUrl == "https://thunderstore.io/" && Str(afterRe, "url") == "https://thunderstore.io/");
            var unknownModuleErr = await CallError("setModuleEnabled", new { id = "module-externe", enabled = false });
            Check(sb, ref errors, "module inconnu refuse", unknownModuleErr.Length > 0, unknownModuleErr);
            var stReset = await Call("setModuleEnabled", new { id = "web", enabled = true });
            _ = stReset;

            // --- Confidentialite du module Web + favoris de jeux (testes sans WebView2 reel) ---
            {
                var prefsDefault = await Call("webPrefs");
                Check(sb, ref errors, "webPrefs : niveau equilibre et bloqueur actif par defaut, aucun favori",
                    Str(prefsDefault, "trackingLevel") == "balanced" && Bool(prefsDefault, "adBlockEnabled") && Len(prefsDefault, "favoriteGames") == 0,
                    $"{Str(prefsDefault, "trackingLevel")} adblock={Bool(prefsDefault, "adBlockEnabled")} favoris={Len(prefsDefault, "favoriteGames")}");

                Check(sb, ref errors, "bloqueur : domaines publicitaires et traqueurs bloques",
                    WebPrivacy.ShouldBlock("https://ad.doubleclick.net/ads.js", true) &&
                    WebPrivacy.ShouldBlock("https://doubleclick.net/x", true) &&
                    WebPrivacy.ShouldBlock("https://www.googletagmanager.com/gtm.js", true) &&
                    WebPrivacy.ShouldBlock("https://www.google-analytics.com/g/collect", true) &&
                    !WebPrivacy.ShouldBlock("https://ad.doubleclick.net/ads.js", false));
                var neverBlocked = new[]
                {
                    "https://www.nexusmods.com/sonsoftheforest", "https://users.nexusmods.com/auth/login",
                    "https://oauth.nexusmods.com/auth", "https://thunderstore.io/c/raft/", "https://modrinth.com/",
                    "https://www.curseforge.com/minecraft", "https://cdn.jsdelivr.net/npm/x.js",
                    "https://challenges.cloudflare.com/turnstile", "https://doubleclick.net.evil.example/x"
                };
                var wronglyBlocked = neverBlocked.Where(u => WebPrivacy.ShouldBlock(u, true)).ToList();
                Check(sb, ref errors, "bloqueur : liste blanche, connexion Nexus, CDN et suffixes deguises jamais bloques",
                    wronglyBlocked.Count == 0, string.Join(" | ", wronglyBlocked));

                bool levelsOk =
                    WebPrivacy.ToWebViewLevel("off") == Microsoft.Web.WebView2.Core.CoreWebView2TrackingPreventionLevel.None &&
                    WebPrivacy.ToWebViewLevel("basic") == Microsoft.Web.WebView2.Core.CoreWebView2TrackingPreventionLevel.Basic &&
                    WebPrivacy.ToWebViewLevel("balanced") == Microsoft.Web.WebView2.Core.CoreWebView2TrackingPreventionLevel.Balanced &&
                    WebPrivacy.ToWebViewLevel("strict") == Microsoft.Web.WebView2.Core.CoreWebView2TrackingPreventionLevel.Strict &&
                    WebPrivacy.ToWebViewLevel("invalide") == Microsoft.Web.WebView2.Core.CoreWebView2TrackingPreventionLevel.Balanced &&
                    WebPrivacy.NormalizeLevel(" STRICT ") == "strict" && WebPrivacy.NormalizeLevel("") == "balanced" &&
                    WebPrivacy.TryNormalizeLevel("turbo", out _) == false;
                Check(sb, ref errors, "niveaux de protection : off/basic/balanced/strict mappes correctement, valeurs invalides -> equilibre", levelsOk);

                var favsSaved = await Call("webSetFavoriteGame", new { key = "bridge-test", favorite = true });
                bool favAdded = Len(favsSaved.GetProperty("webPrefs"), "favoriteGames") == 1 && favsSaved.GetProperty("webPrefs").GetProperty("favoriteGames")[0].GetString() == "bridge-test" && copy.WebFavoriteGames.Contains("bridge-test");
                var favsAgain = await Call("webSetFavoriteGame", new { key = "bridge-test", favorite = true });
                bool favNoDup = Len(favsAgain.GetProperty("webPrefs"), "favoriteGames") == 1;
                var favsInit = await Call("init");
                bool favInInit = Len(favsInit.GetProperty("webPrefs"), "favoriteGames") == 1;
                SettingsStore.Save(copy);
                var favsReloaded = SettingsStore.Load();
                bool favPersisted = favsReloaded.WebFavoriteGames.Count == 1 && favsReloaded.WebFavoriteGames[0] == "bridge-test";
                Check(sb, ref errors, "favoris de jeux : ajout sans doublon, conserves par init et persistes dans settings", favAdded && favNoDup && favInInit && favPersisted,
                    $"added={favAdded} nodup={favNoDup} init={favInInit} disque={favPersisted}");
                var favUnknownErr = await CallError("webSetFavoriteGame", new { key = "jeu-inexistant", favorite = true });
                Check(sb, ref errors, "favoris de jeux : jeu inconnu refuse", favUnknownErr.Length > 0 && copy.WebFavoriteGames.Count == 1, favUnknownErr);

                var privacySavedRaw = await RawCall("saveWebPrivacy", new { trackingLevel = "strict", adBlockEnabled = false });
                using (var privDoc = JsonDocument.Parse(privacySavedRaw))
                {
                    var privRoot = privDoc.RootElement;
                    var privData = privRoot.GetProperty("data");
                    var privPrefs = privData.GetProperty("webPrefs");
                    Check(sb, ref errors, "saveWebPrivacy : niveau strict + bloqueur desactive enregistres et renvoyes dans l'etat",
                        privRoot.GetProperty("ok").GetBoolean() && Str(privPrefs, "trackingLevel") == "strict" && !Bool(privPrefs, "adBlockEnabled") &&
                        copy.WebTrackingLevel == "strict" && !copy.WebAdBlockEnabled,
                        $"{Str(privPrefs, "trackingLevel")} adblock={Bool(privPrefs, "adBlockEnabled")}");
                }
                SettingsStore.Save(copy);
                var privacyReloaded = SettingsStore.Load();
                Check(sb, ref errors, "saveWebPrivacy : preferences persistees dans settings.json",
                    privacyReloaded.WebTrackingLevel == "strict" && !privacyReloaded.WebAdBlockEnabled && privacyReloaded.WebFavoriteGames.Count == 1,
                    $"{privacyReloaded.WebTrackingLevel} adblock={privacyReloaded.WebAdBlockEnabled}");
                var badLevelErr = await CallError("saveWebPrivacy", new { trackingLevel = "turbo", adBlockEnabled = true });
                var badBoolErr = await CallError("saveWebPrivacy", new { trackingLevel = "basic" });
                Check(sb, ref errors, "saveWebPrivacy : niveau invalide et booleen manquant refuses sans modifier les prefs",
                    badLevelErr.Contains("invalide", StringComparison.OrdinalIgnoreCase) && badBoolErr.Length > 0 && copy.WebTrackingLevel == "strict" && !copy.WebAdBlockEnabled,
                    $"{badLevelErr} | {badBoolErr}");
                var favRemoved = await Call("webSetFavoriteGame", new { key = "bridge-test", favorite = false });
                Check(sb, ref errors, "favoris de jeux : retrait effectif", Len(favRemoved.GetProperty("webPrefs"), "favoriteGames") == 0 && copy.WebFavoriteGames.Count == 0);
                var favsNormalized = WebPrivacy.NormalizeFavoriteKeys(new[] { " bridge-test ", "BRIDGE-TEST", "", "inconnu", "bridge-test" }, new[] { "bridge-test" });
                Check(sb, ref errors, "favoris de jeux : normalisation (doublons, casse, cles inconnues)", favsNormalized.SequenceEqual(new[] { "bridge-test" }), string.Join(",", favsNormalized));

                var privacyStateRaw = await RawCall("init", null);
                bool noApiKeyField = !privacyStateRaw.Contains("curseForgeApiKey", StringComparison.OrdinalIgnoreCase) && !privacyStateRaw.Contains("nexusApiKey", StringComparison.OrdinalIgnoreCase);
                bool noSecretValue = string.IsNullOrEmpty(copy.CurseForgeApiKey) || !privacyStateRaw.Contains(copy.CurseForgeApiKey!, StringComparison.Ordinal);
                string logLeak = "";
                try { if (File.Exists(AppPaths.LogFile)) logLeak = File.ReadAllText(AppPaths.LogFile); } catch { }
                bool noSecretInLog = string.IsNullOrEmpty(copy.CurseForgeApiKey) || !logLeak.Contains(copy.CurseForgeApiKey!, StringComparison.Ordinal);
                Check(sb, ref errors, "confidentialite : aucune cle API exposee dans l'etat, les reponses ni les logs",
                    noApiKeyField && noSecretValue && noSecretInLog && !privacySavedRaw.Contains("curseForgeApiKey", StringComparison.OrdinalIgnoreCase),
                    $"champ={!noApiKeyField} etat={!noSecretValue} log={!noSecretInLog}");
            }

            st = await Call("createProfile", new { name = "test" });
            Check(sb, ref errors, "creation de profil -> actif", Str(st, "activeProfile") == "test" && Directory.Exists(Path.Combine(profilesRoot, "test")), Str(st, "activeProfile"));
            st = await Call("duplicateProfile", new { source = "test", name = "copie" });
            Check(sb, ref errors, "duplication de profil -> actif", Str(st, "activeProfile") == "copie" && Directory.Exists(Path.Combine(profilesRoot, "copie")), Str(st, "activeProfile"));
            st = await Call("renameProfile", new { source = "copie", target = "renomme" });
            Check(sb, ref errors, "renommage du profil actif", Str(st, "activeProfile") == "renomme" && Directory.Exists(Path.Combine(profilesRoot, "renomme")) && !Directory.Exists(Path.Combine(profilesRoot, "copie")), Str(st, "activeProfile"));
            st = await Call("selectProfile", new { profile = "test" });
            st = await Call("init");
            Check(sb, ref errors, "profil actif persistant (relecture etat)", Str(st, "activeProfile") == "test" && Len(st.GetProperty("games")[0], "profiles") == 2, Str(st, "activeProfile"));
            var errProfile = await CallError("selectProfile", new { profile = "inexistant" });
            Check(sb, ref errors, "profil inexistant refuse", errProfile.Length > 0, errProfile);

            // Catalogue + details + installation
            var cat = await Call("loadCatalog", new { sourceId = "thunderstore", force = false });
            Check(sb, ref errors, "catalogue Raft via pont", Len(cat, "mods") >= 4 && Str(cat, "sourceId") == "thunderstore", Str(cat, "message"));
            var det = await Call("loadDetails", new { sourceId = "thunderstore", modId = "BepInEx-BepInExPack" });
            Check(sb, ref errors, "details BepInExPack (version 5.4.2305, description)", Str(det, "latestVersion") == "5.4.2305" && Str(det, "markdown").Length > 50 && Len(det, "versions") >= 1 && Bool(det, "compatible"),
                $"v={Str(det, "latestVersion")} md={Str(det, "markdown").Length} versions={Len(det, "versions")}");
            var detMod = await Call("loadDetails", new { sourceId = "thunderstore", modId = "SolomonsTriad-RaftAdminMenu" });
            Check(sb, ref errors, "dependance BepInExPack listee", detMod.TryGetProperty("dependencies", out var dEl) && dEl.GetArrayLength() == 1 && Str(dEl[0], "name").Contains("BepInEx", StringComparison.OrdinalIgnoreCase), detMod.TryGetProperty("dependencies", out var dd) && dd.GetArrayLength() > 0 ? Str(dd[0], "name") : "aucune");

            var inst = await Call("install", new { sourceId = "thunderstore", modIds = new[] { "BepInEx-BepInExPack", "SolomonsTriad-RaftAdminMenu" } });
            Check(sb, ref errors, "installation en lot via pont (2 mods)", Len(inst, "installed") >= 2 && Len(inst, "errors") == 0, $"installes={Len(inst, "installed")} erreurs={Len(inst, "errors")}");
            Check(sb, ref errors, "evenement installProgress emis", HasEvent("installProgress"));
            var stAfter = inst.GetProperty("state");
            var profs = stAfter.GetProperty("games")[0].GetProperty("profiles");
            int modsInTest = -1;
            foreach (var p in profs.EnumerateArray()) if (Str(p, "name") == "test") modsInTest = Int(p, "mods");
            Check(sb, ref errors, "profil test : 2 mods comptes dans l'etat", modsInTest == 2, modsInTest.ToString());
            Check(sb, ref errors, "fichiers installes + injection dossier jeu factice", File.Exists(Path.Combine(profilesRoot, "test", "installed.json")) && File.Exists(Path.Combine(profilesRoot, "test", "BepInEx", "core", "BepInEx.Preloader.dll")) && File.Exists(Path.Combine(fakeGame, "winhttp.dll")),
                $"installed.json={File.Exists(Path.Combine(profilesRoot, "test", "installed.json"))} winhttp={File.Exists(Path.Combine(fakeGame, "winhttp.dll"))}");

            var instList = await Call("installed");
            Check(sb, ref errors, "liste des installes (2 actifs)", Len(instList, "mods") == 2 && Str(instList, "profile") == "test", $"mods={Len(instList, "mods")} profil={Str(instList, "profile")}");
            await Call("setEnabled", new { mods = new[] { new { source = "thunderstore", projectId = "SolomonsTriad-RaftAdminMenu" } }, enabled = false });
            instList = await Call("installed");
            bool disabled = false; bool otherEnabled = false;
            foreach (var m in instList.GetProperty("mods").EnumerateArray())
            {
                if (Str(m, "projectId") == "SolomonsTriad-RaftAdminMenu") disabled = !Bool(m, "enabled");
                if (Str(m, "projectId") == "BepInEx-BepInExPack") otherEnabled = Bool(m, "enabled");
            }
            Check(sb, ref errors, "desactivation ciblee (RaftAdminMenu off, BepInEx on)", disabled && otherEnabled);
            await Call("setEnabled", new { mods = new[] { new { source = "thunderstore", projectId = "SolomonsTriad-RaftAdminMenu" } }, enabled = true });
            instList = await Call("installed");
            bool enabledAgain = false;
            foreach (var m in instList.GetProperty("mods").EnumerateArray()) if (Str(m, "projectId") == "SolomonsTriad-RaftAdminMenu") enabledAgain = Bool(m, "enabled");
            Check(sb, ref errors, "reactivation", enabledAgain);

            var upd = await Call("checkUpdates");
            Check(sb, ref errors, "verification des MAJ (a jour)", Len(upd, "updates") == 0 && Int(upd, "checked") >= 2, $"checked={Int(upd, "checked")} updates={Len(upd, "updates")}");

            var descMod = await Call("describe", new { vanilla = false });
            var descVan = await Call("describe", new { vanilla = true });
            Check(sb, ref errors, "commande moddee / vanilla", Str(descVan, "command").EndsWith("--doorstop-enabled false") && !Str(descMod, "command").Contains("--doorstop-enabled false"), Str(descVan, "command"));

            // Desinstallation de tout
            var keys = new List<object>();
            foreach (var m in instList.GetProperty("mods").EnumerateArray()) keys.Add(new { source = Str(m, "source"), projectId = Str(m, "projectId") });
            var stUn = await Call("uninstall", new { mods = keys.ToArray() });
            int modsAfterUninstall = -1;
            foreach (var p in stUn.GetProperty("games")[0].GetProperty("profiles").EnumerateArray()) if (Str(p, "name") == "test") modsAfterUninstall = Int(p, "mods");
            Check(sb, ref errors, "desinstallation de tous les mods via pont", modsAfterUninstall == 0, modsAfterUninstall.ToString());

            // Pre-verification : profil vide -> pas de lancement, problemes renvoyes
            var launch = await Call("launch", new { vanilla = false, force = false });
            Check(sb, ref errors, "pre-verification : lancement modde bloque (profil vide)", !Bool(launch, "launched") && Len(launch, "problems") >= 1, launch.TryGetProperty("problems", out var lp) && lp.ValueKind == JsonValueKind.Array ? string.Join(" | ", lp.EnumerateArray().Select(x => x.GetString())) : "");

            // Export / import / suppression de profil
            var zip = Path.Combine(testRoot, "export-test.zip");
            host.NextSaveZip = zip;
            var exp = await Call("exportProfile", new { name = "test" });
            Check(sb, ref errors, "export profil .zip", File.Exists(zip) && Bool(exp, "ok"), zip);
            host.NextOpenZip = zip;
            var pick = await Call("pickProfileZip");
            host.NextOpenZip = null;
            var stImp = await Call("importProfile", new { path = Str(pick, "message"), name = "importe" });
            Check(sb, ref errors, "import profil .zip -> actif", Str(stImp, "activeProfile") == "importe" && Directory.Exists(Path.Combine(profilesRoot, "importe")), Str(stImp, "activeProfile"));
            var stDel = await Call("deleteProfile", new { name = "importe" });
            var activeAfterDelete = Str(stDel, "activeProfile");
            Check(sb, ref errors, "suppression profil -> repli sur un profil existant", (activeAfterDelete == "renomme" || activeAfterDelete == "test") && !Directory.Exists(Path.Combine(profilesRoot, "importe")), activeAfterDelete);

            // saveGame / selectGame / removeGame
            var game2 = new
            {
                name = "Test Pont 2", kind = "thunderstore", loaderId = Loaders.BepInExMono.Id, exe = fakeExe, community = "raft",
                minecraftLoader = "Fabric", minecraftVersion = "", modrinthProjectType = "mod", curseForgeGameId = (int?)432, curseForgeClassId = (int?)6,
                steamAppId = (int?)null, steamMode = 2, launchModdedArgs = "", launchVanillaArgs = "--doorstop-enabled false", profileRoot = profilesRoot,
                origin = "", engine = "", antiCheat = ""
            };
            host.NextConfirmArgs = true;
            var stG = await Call("saveGame", new { originalKey = (string?)null, game = game2 });
            host.NextConfirmArgs = false;
            Check(sb, ref errors, "ajout de jeu via pont (cle unique)", Len(stG, "games") == 2 && Str(stG, "activeGameKey") == "test-pont-2", Str(stG, "activeGameKey"));
            var stRm = await Call("removeGame", new { key = "test-pont-2" });
            Check(sb, ref errors, "retrait du jeu", Len(stRm, "games") == 1 && Str(stRm, "activeGameKey") == "bridge-test", Str(stRm, "activeGameKey"));

            // ---- Tache 7a : saveGame refuse un executable non autorise, confirmation native, PickExe, arguments modifies ----
            {
                object MakeGame(string nm, string ex, string modded, string vanilla) => new
                {
                    name = nm, kind = "thunderstore", loaderId = Loaders.BepInExMono.Id, exe = ex, community = "raft",
                    minecraftLoader = "Fabric", minecraftVersion = "", modrinthProjectType = "mod", curseForgeGameId = (int?)432, curseForgeClassId = (int?)6,
                    steamAppId = (int?)null, steamMode = 2, launchModdedArgs = modded, launchVanillaArgs = vanilla, profileRoot = profilesRoot,
                    origin = "", engine = "", antiCheat = ""
                };
                var evilDir = Path.Combine(testRoot, "evil");
                Directory.CreateDirectory(evilDir);
                var evilExe = Path.Combine(evilDir, "calc-copy.exe");
                File.WriteAllText(evilExe, "dummy");
                host.NextConfirmExe = false;
                int callsBefore = host.ConfirmExeCalls;
                var errEvilExe = await CallError("saveGame", new { originalKey = (string?)null, game = MakeGame("Jeu Pirate", evilExe, "", "") });
                var stAfterEvil = await Call("init");
                bool evilRefused = errEvilExe.Contains("non autoris") && Len(stAfterEvil, "games") == 1 && host.ConfirmExeCalls == callsBefore + 1
                                   && copy.Games.Count == 1 && copy.Games.All(g => !g.Exe.Equals(evilExe, StringComparison.OrdinalIgnoreCase));
                Check(sb, ref errors, "saveGame refuse un exe non autorise (absent du scan, non choisi via PickExe, confirmation native refusee)", evilRefused, errEvilExe);

                // Modifier l'exe d'un jeu existant vers un chemin inconnu est aussi refuse tant que la confirmation native est refusee.
                var errChangeExe = await CallError("saveGame", new { originalKey = "bridge-test", game = MakeGame("Raft (test pont)", evilExe, "", "--doorstop-enabled false") });
                var stAfterChange = await Call("init");
                bool changeRefused = errChangeExe.Contains("non autoris") && JsonDocument.Parse(stAfterChange.GetRawText()).RootElement.GetProperty("games")[0].GetProperty("exe").GetString() == fakeExe;
                Check(sb, ref errors, "saveGame refuse de changer l'exe d'un jeu vers un exe non autorise (hote inchange)", changeRefused, errChangeExe);

                // Arguments de lancement modifies sans confirmation native -> refuses.
                int argsCallsBefore = host.ConfirmArgsCalls;
                var errArgs = await CallError("saveGame", new { originalKey = "bridge-test", game = MakeGame("Raft (test pont)", fakeExe, "--inject=evil", "--doorstop-enabled false") });
                var stAfterArgs = await Call("init");
                bool argsRefused = errArgs.Contains("Arguments") && host.ConfirmArgsCalls == argsCallsBefore + 1
                                   && JsonDocument.Parse(stAfterArgs.GetRawText()).RootElement.GetProperty("games")[0].GetProperty("launchModdedArgs").GetString() == "";
                Check(sb, ref errors, "saveGame refuse des arguments de lancement modifies sans confirmation native", argsRefused, errArgs);

                // Confirmation native acceptee -> exe autorise.
                host.NextConfirmExe = true;
                var stConfirmed = await Call("saveGame", new { originalKey = (string?)null, game = MakeGame("Jeu Confirme", evilExe, "", "") });
                host.NextConfirmExe = false;
                bool confirmedKey = Str(stConfirmed, "activeGameKey") == "jeu-confirme" && Len(stConfirmed, "games") == 2;
                var stAfterConfirm = await Call("removeGame", new { key = "jeu-confirme" });
                Check(sb, ref errors, "saveGame accepte un exe inconnu apres confirmation par la boite de dialogue native", confirmedKey && Len(stAfterConfirm, "games") == 1, Str(stConfirmed, "activeGameKey"));

                // PickExe (dialogue natif) -> chemin retenu comme autorise sans nouvelle confirmation.
                var pickedDir = Path.Combine(testRoot, "picked");
                Directory.CreateDirectory(pickedDir);
                var pickedExe = Path.Combine(pickedDir, "JeuChoisi.exe");
                File.WriteAllText(pickedExe, "dummy");
                host.NextExe = pickedExe;
                var browse = await Call("browseExe", new { current = "" });
                host.NextExe = null;
                host.NextConfirmExe = false;
                int callsPicked = host.ConfirmExeCalls;
                var stPicked = await Call("saveGame", new { originalKey = (string?)null, game = MakeGame("Jeu Choisi", pickedExe, "", "") });
                bool pickedOk = Bool(browse, "ok") && Str(browse, "message") == pickedExe && Str(stPicked, "activeGameKey") == "jeu-choisi" && host.ConfirmExeCalls == callsPicked && Len(stPicked, "games") == 2;
                var stAfterPicked = await Call("removeGame", new { key = "jeu-choisi" });
                Check(sb, ref errors, "saveGame accepte un exe choisi via PickExe (dialogue natif) sans confirmation supplementaire", pickedOk && Len(stAfterPicked, "games") == 1, Str(browse, "message"));

                // Jeu detecte par le scan (ScanCache) -> exe autorise.
                var detectedDir = Path.Combine(testRoot, "detected");
                Directory.CreateDirectory(detectedDir);
                var detectedExe = Path.Combine(detectedDir, "DetectedGame.exe");
                File.WriteAllText(detectedExe, "dummy");
                copy.ScanCache.Add(new DetectedGame { Name = "Detected Game", Exe = detectedExe, Source = "disk", Engine = "Unity", SuggestedLoader = Loaders.BepInExMono.Id, Community = "raft" });
                int callsDetected = host.ConfirmExeCalls;
                var stDetected = await Call("saveGame", new { originalKey = (string?)null, game = MakeGame("Jeu Detecte", detectedExe, "", "") });
                bool detectedOk = Str(stDetected, "activeGameKey") == "jeu-detecte" && host.ConfirmExeCalls == callsDetected && Len(stDetected, "games") == 2;
                var stAfterDetected = await Call("removeGame", new { key = "jeu-detecte" });
                copy.ScanCache.RemoveAll(d => string.Equals(d.Exe, detectedExe, StringComparison.OrdinalIgnoreCase));
                Check(sb, ref errors, "saveGame accepte un exe detecte par le scan (ScanCache) sans confirmation", detectedOk && Len(stAfterDetected, "games") == 1, Str(stDetected, "activeGameKey"));

                // Arguments confirmes par la boite native -> acceptes.
                host.NextConfirmArgs = true;
                var stArgsOk = await Call("saveGame", new { originalKey = "bridge-test", game = MakeGame("Raft (test pont)", fakeExe, "", "--doorstop-enabled false --test-confirm") });
                host.NextConfirmArgs = false;
                string savedVanilla = "";
                foreach (var gg in stArgsOk.GetProperty("games").EnumerateArray()) if (Str(gg, "key") == "bridge-test") savedVanilla = Str(gg, "launchVanillaArgs");
                Check(sb, ref errors, "saveGame accepte des arguments modifies apres confirmation native", savedVanilla == "--doorstop-enabled false --test-confirm", savedVanilla);
                // Restaure les arguments d'origine du jeu de test.
                host.NextConfirmArgs = true;
                await Call("saveGame", new { originalKey = "bridge-test", game = MakeGame("Raft (test pont)", fakeExe, "", "--doorstop-enabled false") });
                host.NextConfirmArgs = false;
            }

            // Minecraft : liste des versions, saveGame (version lancee / pseudo / memoire), describe et pre-verification (aucun jeu lance)
            var mcVers = await Call("minecraftVersions");
            Check(sb, ref errors, "minecraftVersions : versions et Java listes", Len(mcVers, "versions") > 0 && Len(mcVers, "javas") > 0 && !string.IsNullOrWhiteSpace(Str(mcVers, "mcDir")),
                $"versions={Len(mcVers, "versions")} java={Len(mcVers, "javas")} dir={Str(mcVers, "mcDir")}");
            var mcJavas = MinecraftLauncher.GetJavas().Select(j => j.Major).ToHashSet();
            var mcPick = MinecraftLauncher.GetVersions().FirstOrDefault(v => v.IsModded && mcJavas.Contains(v.JavaMajor));
            if (mcPick != null)
            {
                var mcGame = new
                {
                    name = "Minecraft (test pont)", kind = "minecraft", loaderId = Loaders.MinecraftMods.Id, exe = Path.Combine(fakeGame, "Minecraft.exe"), community = "",
                    minecraftLoader = "Forge", minecraftVersion = "", minecraftLaunchVersion = mcPick.Id, minecraftUsername = "TestPont", minecraftMemoryMb = 3072,
                    modrinthProjectType = "mod", curseForgeGameId = (int?)null, curseForgeClassId = (int?)null,
                    steamAppId = (int?)null, steamMode = 0, launchModdedArgs = "", launchVanillaArgs = "", profileRoot = profilesRoot,
                    origin = "", engine = "", antiCheat = ""
                };
                var stMc = await Call("saveGame", new { originalKey = (string?)null, game = mcGame });
                JsonElement? mcEl = null;
                foreach (var g in stMc.GetProperty("games").EnumerateArray()) if (Str(g, "kind") == "minecraft") mcEl = g.Clone();
                var mcKey = mcEl is { } me ? Str(me, "key") : "";
                var expectedLoader = MinecraftLauncher.CatalogLoader(mcPick) ?? "Forge";
                Check(sb, ref errors, "saveGame Minecraft : version lancee, pseudo, memoire, version + loader catalogue synchronises",
                    mcEl != null && Str(mcEl.Value, "minecraftLaunchVersion") == mcPick.Id && Str(mcEl.Value, "minecraftUsername") == "TestPont" && Int(mcEl.Value, "minecraftMemoryMb") == 3072
                    && Str(mcEl.Value, "minecraftVersion") == mcPick.McVersion && Str(mcEl.Value, "minecraftLoader") == expectedLoader && mcKey.Length > 0,
                    mcEl == null ? "jeu absent" : $"{mcKey} v={Str(mcEl.Value, "minecraftVersion")} loader={Str(mcEl.Value, "minecraftLoader")} launch={Str(mcEl.Value, "minecraftLaunchVersion")} mem={Int(mcEl.Value, "minecraftMemoryMb")}");
                var descMc = await Call("describe", new { vanilla = false });
                var cmdMc = Str(descMc, "command");
                Check(sb, ref errors, "describe Minecraft : commande Java directe (javaw, -cp, classe principale, --gameDir)",
                    cmdMc.Contains("javaw.exe", StringComparison.OrdinalIgnoreCase) && cmdMc.Contains(" -cp ", StringComparison.Ordinal) && cmdMc.Contains("--gameDir", StringComparison.Ordinal) && cmdMc.Contains(mcPick.Id, StringComparison.OrdinalIgnoreCase),
                    cmdMc.Length > 200 ? cmdMc[..200] + "…" : cmdMc);
                var launchMc = await Call("launch", new { vanilla = false, force = false });
                Check(sb, ref errors, "pre-verification Minecraft : profil sans mods -> lancement bloque, aucun processus Java demarre",
                    !Bool(launchMc, "launched") && Len(launchMc, "problems") >= 1,
                    launchMc.TryGetProperty("problems", out var mcp) && mcp.ValueKind == JsonValueKind.Array ? string.Join(" | ", mcp.EnumerateArray().Select(x => x.GetString())) : "");

                if (mcKey.Length > 0)
                {
                    // ---- Outils 0.9 ----
                    // Java : liste des majors / runtimes
                    var jl = await Call("javaList");
                    bool jlOk = Len(jl, "majors") >= 5 && Len(jl, "runtimes") > 0 && Str(jl, "mcDir").Length > 0 && Int(jl, "mcVersions") > 0
                        && jl.GetProperty("majors").EnumerateArray().Any(x => Int(x, "major") == 21 && Str(x, "component") == "java-runtime-delta");
                    Check(sb, ref errors, "javaList : majors 8/16/17/21/25, runtimes detectes, versions MC", jlOk, $"majors={Len(jl, "majors")} runtimes={Len(jl, "runtimes")} mcVersions={Int(jl, "mcVersions")}");

                    // Profil neuf pour les outils
                    var stMcProf = await Call("createProfile", new { name = "Outils" });
                    var mcProfileDir = Path.Combine(profilesRoot, "Outils");
                    var modsDir = Path.Combine(mcProfileDir, "mods");
                    Directory.CreateDirectory(modsDir);
                    void MakeJar(string file, Dictionary<string, string> entries)
                    {
                        using var zip = System.IO.Compression.ZipFile.Open(Path.Combine(modsDir, file), System.IO.Compression.ZipArchiveMode.Create);
                        foreach (var kv in entries)
                        {
                            var e = zip.CreateEntry(kv.Key);
                            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                            w.Write(kv.Value);
                        }
                    }
                    void MakeJarIn(string fullPath, Dictionary<string, string> entries)
                    {
                        using var zip = System.IO.Compression.ZipFile.Open(fullPath, System.IO.Compression.ZipArchiveMode.Create);
                        foreach (var kv in entries)
                        {
                            var e = zip.CreateEntry(kv.Key);
                            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                            w.Write(kv.Value);
                        }
                    }
                    MakeJar("mymod-1.2.3.jar", new Dictionary<string, string> { ["fabric.mod.json"] = "{\"schemaVersion\":1,\"id\":\"mymod\",\"name\":\"My Mod\",\"version\":\"1.2.3\",\"authors\":[\"Tester\"],\"depends\":{\"minecraft\":\"1.19.2\",\"fabricloader\":\">=0.14\"}}" });
                    MakeJar("forgemod-2.0.0.jar", new Dictionary<string, string> { ["META-INF/mods.toml"] = "modLoader=\"javafml\"\nloaderVersion=\"[43,)\"\nlicense=\"MIT\"\n[[mods]]\nmodId=\"forgemod\"\nversion=\"2.0.0\"\ndisplayName=\"Forge Mod\"\nauthors=\"Tester\"\n[[dependencies.forgemod]]\nmodId=\"forge\"\nmandatory=true\n[[dependencies.forgemod]]\nmodId=\"minecraft\"\nmandatory=true\n[[dependencies.forgemod]]\nmodId=\"forgelib\"\nmandatory=true\n" });

                    // Mods detectes dans mods\
                    var loose = await Call("scanLooseMods");
                    JsonElement? fabricLoose = null, forgeLoose = null;
                    foreach (var lm in loose.GetProperty("mods").EnumerateArray())
                    {
                        if (Str(lm, "fileName") == "mymod-1.2.3.jar") fabricLoose = lm.Clone();
                        if (Str(lm, "fileName") == "forgemod-2.0.0.jar") forgeLoose = lm.Clone();
                    }
                    Check(sb, ref errors, "scanLooseMods : jars non geres detectes (Fabric + Forge, metadonnees, deps)",
                        Int(loose, "totalJars") == 2 && Int(loose, "tracked") == 0 && Len(loose, "mods") == 2
                        && fabricLoose != null && Str(fabricLoose.Value, "name") == "My Mod" && Str(fabricLoose.Value, "version") == "1.2.3" && Str(fabricLoose.Value, "loader") == "Fabric" && Len(fabricLoose.Value, "dependencies") == 0
                        && forgeLoose != null && Str(forgeLoose.Value, "name") == "Forge Mod" && Str(forgeLoose.Value, "id") == "forgemod" && Str(forgeLoose.Value, "loader") == "Forge" && Len(forgeLoose.Value, "dependencies") == 1,
                        fabricLoose == null || forgeLoose == null ? "jar non detecte" : $"{Str(fabricLoose.Value, "name")} {Str(fabricLoose.Value, "version")} [{Str(fabricLoose.Value, "loader")}] ; {Str(forgeLoose.Value, "name")} {Str(forgeLoose.Value, "version")} [{Str(forgeLoose.Value, "loader")}] deps={string.Join(",", forgeLoose.Value.GetProperty("dependencies").EnumerateArray().Select(x => x.GetString()))}");
                    var adopted = await Call("adoptLooseMods", new { files = new[] { "mymod-1.2.3.jar", "forgemod-2.0.0.jar" } });
                    Check(sb, ref errors, "adoptLooseMods : 2 mods ajoutes (source local), plus de jar non gere",
                        Len(adopted, "adopted") == 2 && Int(adopted.GetProperty("loose"), "mods") == 0 && Int(adopted.GetProperty("loose"), "tracked") == 2
                        && adopted.GetProperty("installed").GetProperty("mods").EnumerateArray().Any(x => Str(x, "name") == "My Mod" && Str(x, "source") == "local" && Str(x, "version") == "1.2.3"),
                        string.Join(", ", adopted.GetProperty("adopted").EnumerateArray().Select(x => x.GetString())));
                    var instAfterAdopt = await Call("installed");
                    string fabricProj = "";
                    foreach (var x in instAfterAdopt.GetProperty("mods").EnumerateArray()) if (Str(x, "name") == "My Mod") fabricProj = Str(x, "projectId");

                    // Verrouillage
                    var pinnedPayload = await Call("setPinned", new { mods = new[] { new { source = "local", projectId = fabricProj } }, pinned = true });
                    bool isPinned = pinnedPayload.GetProperty("mods").EnumerateArray().Any(x => Str(x, "projectId") == fabricProj && Bool(x, "pinned"));
                    var unpinnedPayload = await Call("setPinned", new { mods = new[] { new { source = "local", projectId = fabricProj } }, pinned = false });
                    bool isUnpinned = unpinnedPayload.GetProperty("mods").EnumerateArray().Any(x => Str(x, "projectId") == fabricProj && !Bool(x, "pinned"));
                    Check(sb, ref errors, "setPinned : verrouiller / deverrouiller un mod", isPinned && isUnpinned, fabricProj);

                    // Doctor : etat sain
                    var doc = await Call("doctor");
                    bool docHealthy = Len(doc, "checks") >= 4 && doc.GetProperty("checks").EnumerateArray().Any(x => Str(x, "id") == "java" && Str(x, "level") == "ok") && Int(doc, "error") == 0;
                    Check(sb, ref errors, "doctor : Java + version + fichiers OK sans erreur", docHealthy, $"ok={Int(doc, "ok")} warn={Int(doc, "warn")} error={Int(doc, "error")}");

                    // Doctor : fichier manquant -> clean_missing
                    var ghostMods = InstalledStore.Load(mcProfileDir);
                    ghostMods.Add(new InstalledMod { Namespace = "local", Name = "Fantome", FullName = "local-fantome", ProjectId = "local-fantome", VersionNumber = "0.1", Source = "local", Files = new List<string> { Path.Combine("mods", "fantome.jar") }, Enabled = true });
                    InstalledStore.Save(mcProfileDir, ghostMods);
                    var doc2 = await Call("doctor");
                    bool ghostReported = doc2.GetProperty("checks").EnumerateArray().Any(x => Str(x, "id") == "files" && Str(x, "level") == "error" && Str(x, "fix") == "clean_missing");
                    var fixedDoc = await Call("doctorFix", new { actions = new[] { "clean_missing" } });
                    bool ghostRemoved = !InstalledStore.Load(mcProfileDir).Any(m => m.Name == "Fantome") && fixedDoc.GetProperty("doctor").GetProperty("checks").EnumerateArray().All(x => !(Str(x, "id") == "files" && Str(x, "level") == "error"));
                    Check(sb, ref errors, "doctor + doctorFix clean_missing : mod sans fichier signale puis retire", ghostReported && ghostRemoved,
                        string.Join(" | ", fixedDoc.GetProperty("messages").EnumerateArray().Select(x => x.GetString())));

                    // Doctor : conflits reels (fichier DLL/jar partage + doublon d'identifiant)
                    Directory.CreateDirectory(modsDir);
                    foreach (var fn in new[] { "shared.jar", "conf-a.jar", "conf-b.jar", "dup1.jar", "dup2.jar" })
                        File.WriteAllText(Path.Combine(modsDir, fn), "jar");
                    InstalledMod MakeConflictMod(string name, string id, string version, string[] files) => new()
                    {
                        Namespace = "local", Name = name, FullName = "local-" + id, ProjectId = id, VersionNumber = version,
                        Source = "local", Files = files.Select(f => Path.Combine("mods", f)).ToList(), Enabled = true
                    };
                    var conflictMods = InstalledStore.Load(mcProfileDir);
                    conflictMods.Add(MakeConflictMod("ConfA", "conf-a", "1.0", new[] { "shared.jar", "conf-a.jar" }));
                    conflictMods.Add(MakeConflictMod("ConfB", "conf-b", "2.0", new[] { "shared.jar", "conf-b.jar" }));
                    conflictMods.Add(MakeConflictMod("Dup1", "dup-mod", "1.0", new[] { "dup1.jar" }));
                    conflictMods.Add(MakeConflictMod("Dup2", "dup-mod", "2.0", new[] { "dup2.jar" }));
                    InstalledStore.Save(mcProfileDir, conflictMods);
                    var docConf = await Call("doctor");
                    bool confFound = false, confOk = false;
                    string confDetail = "";
                    foreach (var x in docConf.GetProperty("checks").EnumerateArray())
                    {
                        if (Str(x, "id") != "conflicts") continue;
                        confFound = true;
                        var list = x.GetProperty("items").EnumerateArray().Select(i => i.GetString() ?? "").ToList();
                        int acts = Len(x, "actions");
                        confOk = Str(x, "level") == "warn" && IsNull(x, "fix") && acts == 4 && list.Any(s => s.Contains("shared.jar")) && list.Any(s => s.Contains("dup-mod"));
                        confDetail = $"level={Str(x, "level")} actions={acts} items={string.Join(" | ", list)}";
                    }
                    Check(sb, ref errors, "doctor : conflits fichiers DLL/jar + doublon d'identifiant (actions manuelles, pas de fix auto)", confFound && confOk, confDetail);

                    var byIndex = InstalledStore.Load(mcProfileDir);
                    int idxDup1 = byIndex.FindIndex(m => m.Name == "Dup1");
                    int idxConfA = byIndex.FindIndex(m => m.Name == "ConfA");
                    var fixDup = await Call("doctorFix", new { actions = new[] { "disable:" + idxDup1 } });
                    var afterDup = InstalledStore.Load(mcProfileDir);
                    bool dup1Off = !afterDup.First(m => m.Name == "Dup1").Enabled && afterDup.First(m => m.Name == "Dup2").Enabled
                        && !File.Exists(Path.Combine(modsDir, "dup1.jar")) && File.Exists(Path.Combine(mcProfileDir, ModManager.DisabledDir, "mods", "dup1.jar"));
                    bool dupConflictGone = fixDup.GetProperty("doctor").GetProperty("checks").EnumerateArray().Any(x => Str(x, "id") == "conflicts"
                        && Len(x, "actions") == 2 && x.GetProperty("items").EnumerateArray().All(i => !(i.GetString() ?? "").Contains("dup-mod")));
                    Check(sb, ref errors, "doctorFix disable : doublon d'identifiant -> un seul mod desactive, fichier parque, autre conflit conserve", dup1Off && dupConflictGone,
                        $"idx={idxDup1} msg={string.Join(" | ", fixDup.GetProperty("messages").EnumerateArray().Select(x => x.GetString()))}");

                    var fixA = await Call("doctorFix", new { actions = new[] { "disable:" + idxConfA } });
                    var afterA = InstalledStore.Load(mcProfileDir);
                    bool confAOff = !afterA.First(m => m.Name == "ConfA").Enabled && afterA.First(m => m.Name == "ConfB").Enabled
                        && File.Exists(Path.Combine(modsDir, "shared.jar")) && !File.Exists(Path.Combine(modsDir, "conf-a.jar"))
                        && File.Exists(Path.Combine(mcProfileDir, ModManager.DisabledDir, "mods", "conf-a.jar"));
                    bool noConflict = fixA.GetProperty("doctor").GetProperty("checks").EnumerateArray().Any(x => Str(x, "id") == "conflicts" && Str(x, "level") == "ok" && Len(x, "actions") == 0);
                    Check(sb, ref errors, "doctorFix disable : fichier partage -> mod desactive, fichier partage laisse pour l'autre mod, conflit resolu", confAOff && noConflict,
                        $"idx={idxConfA} msg={string.Join(" | ", fixA.GetProperty("messages").EnumerateArray().Select(x => x.GetString()))}");

                    var cleanedMods = InstalledStore.Load(mcProfileDir).Where(m => m.Name != "ConfA" && m.Name != "ConfB" && m.Name != "Dup1" && m.Name != "Dup2").ToList();
                    InstalledStore.Save(mcProfileDir, cleanedMods);
                    foreach (var fn in new[] { "shared.jar", "conf-a.jar", "conf-b.jar", "dup1.jar", "dup2.jar" })
                    {
                        var activeFile = Path.Combine(modsDir, fn);
                        var parkedFile = Path.Combine(mcProfileDir, ModManager.DisabledDir, "mods", fn);
                        if (File.Exists(activeFile)) File.Delete(activeFile);
                        if (File.Exists(parkedFile)) File.Delete(parkedFile);
                    }

                    // Corbeille : desinstallation -> conservation -> restauration (fichier + liste)
                    await Call("uninstall", new { mods = new[] { new { source = "local", projectId = fabricProj } } });
                    bool fileGone = !File.Exists(Path.Combine(modsDir, "mymod-1.2.3.jar"));
                    var trash1 = await Call("trashList");
                    string trashId = "";
                    foreach (var x in trash1.GetProperty("entries").EnumerateArray()) if (Str(x, "kind") == "mod" && Str(x, "label").Contains("My Mod", StringComparison.OrdinalIgnoreCase)) trashId = Str(x, "id");
                    var restored = trashId.Length > 0 ? await Call("trashRestore", new { id = trashId }) : default;
                    bool modRestored = trashId.Length > 0 && File.Exists(Path.Combine(modsDir, "mymod-1.2.3.jar")) && InstalledStore.Load(mcProfileDir).Any(m => m.Name == "My Mod" && m.Files.Contains(Path.Combine("mods", "mymod-1.2.3.jar")));
                    Check(sb, ref errors, "corbeille : mod desinstalle -> conserve -> restaure (fichier + liste)", fileGone && trashId.Length > 0 && modRestored,
                        $"fileGone={fileGone} trashId={trashId} " + (trashId.Length > 0 ? Str(restored, "message") : "entree absente"));

                    // Corbeille : suppression d'un profil -> restauration
                    await Call("createProfile", new { name = "ASupprimer" });
                    File.WriteAllText(Path.Combine(profilesRoot, "ASupprimer", "installed.json"), "[]");
                    await Call("deleteProfile", new { name = "ASupprimer" });
                    var trash2 = await Call("trashList");
                    string profTrashId = "";
                    foreach (var x in trash2.GetProperty("entries").EnumerateArray()) if (Str(x, "kind") == "profile" && Str(x, "label").Contains("ASupprimer")) profTrashId = Str(x, "id");
                    var restoredP = profTrashId.Length > 0 ? await Call("trashRestore", new { id = profTrashId }) : default;
                    var restoredState = profTrashId.Length > 0 ? restoredP.GetProperty("state") : default;
                    bool profileRestored = profTrashId.Length > 0 && Str(restoredState, "activeProfile") == "ASupprimer" && File.Exists(Path.Combine(profilesRoot, "ASupprimer", "installed.json"));
                    Check(sb, ref errors, "corbeille : profil supprime -> restaure et reactive", profTrashId.Length > 0 && profileRestored,
                        $"trashId={profTrashId} active={Str(restoredState, "activeProfile")} " + (profTrashId.Length > 0 ? Str(restoredP, "message") : "entree absente"));

                    // Stats + entretien + rapport de diagnostic
                    var stats = await Call("stats");
                    Check(sb, ref errors, "stats : stockage et contenu calcules", Int(stats, "games") >= 2 && Int(stats, "profiles") >= 2 && Int(stats, "installedMods") >= 1, $"jeux={Int(stats, "games")} profils={Int(stats, "profiles")} mods={Int(stats, "installedMods")}");
                    long wvBytes = -1;
                    bool hasWvStat = stats.TryGetProperty("webView2Bytes", out var wvEl) && wvEl.ValueKind == JsonValueKind.Number && wvEl.TryGetInt64(out wvBytes) && wvBytes >= 0;
                    var cleanedWv = await Call("cleanWebView2");
                    bool cleanWvOk = hasWvStat && host.WebView2Clears == 1 && cleanedWv.TryGetProperty("webView2Bytes", out _);
                    Check(sb, ref errors, "entretien : cache WebView2 mesure + cleanWebView2 (hote mock)", cleanWvOk, $"taille={wvBytes} appels={host.WebView2Clears}");
                    var diagZip = Path.Combine(testRoot, "diagnostic.zip");
                    host.NextSaveZip = diagZip;
                    var diagRes = await Call("exportDiagnostic");
                    host.NextSaveZip = null;
                    bool diagOk = Bool(diagRes, "ok") && File.Exists(diagZip);
                    if (diagOk)
                    {
                        using var dz = System.IO.Compression.ZipFile.OpenRead(diagZip);
                        var entry = dz.GetEntry("rapport.txt");
                        if (entry != null)
                        {
                            using var sr = new StreamReader(entry.Open());
                            var txt = sr.ReadToEnd();
                            diagOk = txt.Contains("KiwiHub — rapport de diagnostic") && txt.Contains("== Java détecté ==");
                        }
                        else diagOk = false;
                    }
                    Check(sb, ref errors, "exportDiagnostic : rapport .zip (rapport.txt, Java, versions)", diagOk, Str(diagRes, "message"));

                    // Glisser-deposer : import d'un .jar via le pont
                    var dropJar = Path.Combine(testRoot, "dropmod-3.0.0.jar");
                    MakeJarIn(dropJar, new Dictionary<string, string> { ["fabric.mod.json"] = "{\"schemaVersion\":1,\"id\":\"dropmod\",\"name\":\"Drop Mod\",\"version\":\"3.0.0\"}" });
                    var dropRes = await Call("importDropped", new { name = "dropmod-3.0.0.jar", dataBase64 = Convert.ToBase64String(File.ReadAllBytes(dropJar)) });
                    Check(sb, ref errors, "importDropped : .jar depose importe dans le profil actif", Len(dropRes, "imported") == 1 && File.Exists(Path.Combine(profilesRoot, "ASupprimer", "mods", "dropmod-3.0.0.jar")),
                        string.Join(", ", dropRes.GetProperty("imported").EnumerateArray().Select(x => x.GetString())));
                    string errDrop = "";
                    try { await Call("importDropped", new { name = "note.txt", dataBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("x")) }); } catch (Exception ex) { errDrop = ex.Message; }
                    Check(sb, ref errors, "importDropped : extension refusee", errDrop.Contains("non pris en charge"), errDrop);

                    // ---- Outils 0.10 a 0.12 : configs, packs, crash, collections, mrpack, predownload, recherche, loaders, migration, comparaison ----
                    var cfgDir = Path.Combine(profilesRoot, "ASupprimer", "config");
                    Directory.CreateDirectory(cfgDir);
                    File.WriteAllText(Path.Combine(cfgDir, "test-pack.toml"), "valeur = 1\n", new UTF8Encoding(false));
                    var cl = await Call("configList");
                    var crc = await Call("configRead", new { rel = "test-pack.toml" });
                    await Call("configSave", new { rel = "test-pack.toml", text = "valeur = 2\n" });
                    bool fileSaved = File.ReadAllText(Path.Combine(cfgDir, "test-pack.toml")).Contains("valeur = 2") && File.Exists(Path.Combine(cfgDir, "test-pack.toml.bak")) && File.ReadAllText(Path.Combine(cfgDir, "test-pack.toml.bak")).Contains("valeur = 1");
                    var crs = await Call("configRestore", new { rel = "test-pack.toml" });
                    bool fileRestored = File.ReadAllText(Path.Combine(cfgDir, "test-pack.toml")).Contains("valeur = 1") && Str(crs, "text").Contains("valeur = 1");
                    Check(sb, ref errors, "configs : liste, lecture, enregistrement (.bak), restauration", Len(cl, "files") >= 1 && Str(crc, "text").Contains("valeur = 1") && fileSaved && fileRestored, $"fichiers={Len(cl, "files")} rel={Str(crc, "rel")}");

                    var rpDir = Path.Combine(profilesRoot, "ASupprimer", "resourcepacks");
                    Directory.CreateDirectory(rpDir);
                    File.WriteAllText(Path.Combine(rpDir, "pack-test.zip"), "zip");
                    var pl = await Call("packsList");
                    var pd = await Call("packDelete", new { kind = "resource", name = "pack-test.zip" });
                    Check(sb, ref errors, "packs : resource pack liste puis supprime", Len(pl, "resourcepacks") == 1 && Len(pd, "resourcepacks") == 0 && !File.Exists(Path.Combine(rpDir, "pack-test.zip")), $"avant={Len(pl, "resourcepacks")} apres={Len(pd, "resourcepacks")}");

                    var logDir = Path.Combine(profilesRoot, "ASupprimer", "logs");
                    Directory.CreateDirectory(logDir);
                    File.WriteAllText(Path.Combine(logDir, "latest.log"), "[12:00:00] [main/INFO] Starting\n[12:00:01] [main/ERROR] Failed to load mod file mods\\dropmod-3.0.0.jar\njava.lang.NoClassDefFoundError: dropmod/Main\n", new UTF8Encoding(false));
                    var crash = await Call("crashAnalyze");
                    bool crashOk = Bool(crash, "found") && crash.GetProperty("suspects").EnumerateArray().Any(x => Str(x, "name").Contains("dropmod", StringComparison.OrdinalIgnoreCase) && Bool(x, "inError")) && crash.GetProperty("errors").GetArrayLength() >= 1;
                    Check(sb, ref errors, "crashAnalyze : erreur detectee, mod cite (dropmod) dans une erreur", crashOk, Str(crash, "summary") + " | suspects=" + string.Join(",", crash.GetProperty("suspects").EnumerateArray().Select(x => Str(x, "name") + ":" + Bool(x, "inError"))));

                    var colSave = await Call("collectionSave", new { name = "Test Ferrite", sourceId = "modrinth", items = new[] { new { sourceId = "modrinth", modId = "uXXizFIs", name = "FerriteCore" } } });
                    var colApply = await Call("collectionApply", new { name = "Test Ferrite" });
                    bool colApplied = Len(colApply, "installed") >= 1 && InstalledStore.Load(Path.Combine(profilesRoot, "ASupprimer")).Any(m => m.Name.Contains("FerriteCore"));
                    var colDel = await Call("collectionDelete", new { name = "Test Ferrite" });
                    Check(sb, ref errors, "collections : enregistrer, appliquer (installe FerriteCore), supprimer", colSave.GetArrayLength() == 1 && colApplied && colDel.GetArrayLength() == 0,
                        $"enregistrees={colSave.GetArrayLength()} installees={(Len(colApply, "installed"))} restantes={colDel.GetArrayLength()}");

                    string mcUrl = "https://cdn.modrinth.com/data/uXXizFIs/versions/CtXsUUz6/ferritecore-5.0.3-forge.jar";
                    string mcSha1 = "59245ec84ca1e3639237f5a04fe6f7556a9ec2bb", mcSha512 = "dd553aad3900f01a9924e906516ec6a74e671319e091bd9b37974e2cf11b00d5cfb1faa6a883c5c413d966696ed5e1d987de3d9cbe862ae9f13f48463d0f16b7";
                    string MakeMrpack(string file, string sha1, string sha512, string relPath, bool withOverride = true)
                    {
                        var idx = "{\"formatVersion\":1,\"game\":\"minecraft\",\"versionId\":\"test-1.0\",\"name\":\"Pack Test Kiwi\",\"files\":[{\"path\":\"" + relPath + "\",\"hashes\":{\"sha1\":\"" + sha1 + "\",\"sha512\":\"" + sha512 + "\"},\"env\":{\"client\":\"required\",\"server\":\"required\"},\"downloads\":[\"" + mcUrl + "\"],\"fileSize\":116824}],\"dependencies\":{\"minecraft\":\"1.19.2\",\"forge\":\"43.2.8\"}}";
                        using var z = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create);
                        var e = z.CreateEntry("modrinth.index.json");
                        using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(idx);
                        if (withOverride)
                        {
                            var o = z.CreateEntry("overrides/config/pack-test.toml");
                            using var w2 = new StreamWriter(o.Open(), new UTF8Encoding(false));
                            w2.Write("pack = true\n");
                        }
                        return file;
                    }
                    var expForge1192 = MinecraftLauncher.GetVersions().FirstOrDefault(v => v.McVersion == "1.19.2" && v.Loader is "Forge" or "Forge (legacy)");
                    var impOk = await Call("importMrpack", new { path = MakeMrpack(Path.Combine(testRoot, "pack-ok.mrpack"), mcSha1, mcSha512, "mods/ferritecore-5.0.3-forge.jar") });
                    var packProfile = Str(impOk, "profile");
                    var packDir = Path.Combine(profilesRoot, packProfile);
                    bool impOkCheck = Bool(impOk, "ok") && Bool(impOk, "launchVersionFound") && expForge1192 != null && Str(impOk, "launchVersion") == expForge1192.Id && packProfile.Length > 0
                        && File.Exists(Path.Combine(packDir, "mods", "ferritecore-5.0.3-forge.jar")) && File.Exists(Path.Combine(packDir, "config", "pack-test.toml")) && File.Exists(Path.Combine(packDir, "kiwihub-profile.json"))
                        && InstalledStore.Load(packDir).Any(m => m.Source == "modrinth" && m.Name.Contains("FerriteCore"));
                    var packMods = InstalledStore.Load(packDir);
                    Check(sb, ref errors, "import .mrpack : profil dedie, mod reconnu Modrinth, overrides, meta (version Forge 1.19.2)", impOkCheck,
                        Str(impOk, "message") + $" | launch={Str(impOk, "launchVersion")} (attendu {expForge1192?.Id}) found={Bool(impOk, "launchVersionFound")} mods=" + string.Join(",", packMods.Select(m => m.Source + ":" + m.Name + ":" + m.VersionNumber)));
                    var errBad = await CallError("importMrpack", new { path = MakeMrpack(Path.Combine(testRoot, "pack-bad.mrpack"), new string('0', 40), mcSha512, "mods/mauvais.jar", false) });
                    Check(sb, ref errors, "import .mrpack : hash altere refuse (profil non cree, erreur claire)", errBad.Contains("empreinte") && !Directory.Exists(Path.Combine(profilesRoot, "Pack Test Kiwi test-1.0 (2)")), errBad);
                    var errTrav = await CallError("importMrpack", new { path = MakeMrpack(Path.Combine(testRoot, "pack-trav.mrpack"), mcSha1, mcSha512, "../evil.jar", false) });
                    Check(sb, ref errors, "import .mrpack : chemin interdit (../evil.jar) refuse", errTrav.Contains("chemin refusé") && !File.Exists(Path.Combine(profilesRoot, "evil.jar")) && !File.Exists(Path.Combine(testRoot, "evil.jar")), errTrav);
                    var outMr = Path.Combine(AppPaths.ExportsDir, "export-test.mrpack");
                    var expMr = await Call("exportMrpack", new { path = "export-test.mrpack" });
                    bool expOk = File.Exists(outMr);
                    string expDetail = "";
                    if (expOk)
                    {
                        using var ez = System.IO.Compression.ZipFile.OpenRead(outMr);
                        var ie = ez.GetEntry("modrinth.index.json");
                        if (ie != null)
                        {
                            using var sr = new StreamReader(ie.Open());
                            var txt = sr.ReadToEnd();
                            expOk = txt.Contains("ferritecore-5.0.3-forge.jar") && txt.Contains(mcSha1) && txt.Contains("\"forge\"") && txt.Contains("43.2.") && ez.GetEntry("overrides/mods/ferritecore-5.0.3-forge.jar") == null && ez.GetEntry("overrides/config/pack-test.toml") != null;
                            expDetail = txt.Contains(mcSha1) ? "hash + deps Forge OK" : "index incomplet";
                        }
                        else { expOk = false; expDetail = "index absent"; }
                    }
                    Check(sb, ref errors, "export .mrpack : index (fichier Modrinth + hash + dependances Forge) + overrides config", expOk, expDetail + " | " + Str(expMr, "message").Replace("\n", " "));

                    // Refus : chemins pieges dans installed.json (traversee, absolu, Modrinth mods/../..)
                    {
                        var outsideRel = Path.Combine(testRoot, "x.txt");
                        var outsideAbs = Path.Combine(testRoot, "abs-secret.txt");
                        File.WriteAllText(outsideRel, "secret-rel", new UTF8Encoding(false));
                        File.WriteAllText(outsideAbs, "secret-abs", new UTF8Encoding(false));
                        var savedPackMods = InstalledStore.Load(packDir);
                        bool docEvilFlags = false;
                        bool evilOk = false;
                        bool logged = false;
                        string evilDetail = "";
                        try
                        {
                            var evilMods = InstalledStore.Load(packDir);
                            evilMods.Add(new InstalledMod { Source = "local", Name = "Traversee", FullName = "evil-traversee", ProjectId = "evil-traversee", VersionNumber = "1", Files = new List<string> { "..\\..\\x.txt" } });
                            evilMods.Add(new InstalledMod { Source = "local", Name = "Absolu", FullName = "evil-absolu", ProjectId = "evil-absolu", VersionNumber = "1", Files = new List<string> { outsideAbs } });
                            evilMods.Add(new InstalledMod { Source = "modrinth", Name = "Modrinth Traversee", FullName = "evil-modrinth", ProjectId = "evil-modrinth", VersionNumber = "1", DownloadUrl = "https://example.invalid/evil.jar", Files = new List<string> { "mods\\..\\..\\..\\x.txt" } });
                            InstalledStore.Save(packDir, evilMods);

                            var docEvil = await Call("doctor");
                            docEvilFlags = docEvil.GetProperty("checks").EnumerateArray().Any(x => Str(x, "id") == "files" && Str(x, "level") == "error" && Str(x, "fix") == "clean_missing");

                            var outEvil = Path.Combine(AppPaths.ExportsDir, "export-evil.mrpack");
                            var expEvil = await Call("exportMrpack", new { path = "export-evil.mrpack" });
                            if (File.Exists(outEvil))
                            {
                                using var ez = System.IO.Compression.ZipFile.OpenRead(outEvil);
                                var ie = ez.GetEntry("modrinth.index.json");
                                string idxTxt = "";
                                if (ie != null) { using var sr = new StreamReader(ie.Open()); idxTxt = sr.ReadToEnd(); }
                                bool cleanEntries = ez.Entries.All(e => !e.FullName.Contains("x.txt", StringComparison.OrdinalIgnoreCase) && !e.FullName.Contains("abs-secret", StringComparison.OrdinalIgnoreCase) && !e.FullName.Contains("..", StringComparison.Ordinal));
                                bool cleanIndex = idxTxt.Length > 0 && !idxTxt.Contains("x.txt", StringComparison.OrdinalIgnoreCase) && !idxTxt.Contains("abs-secret", StringComparison.OrdinalIgnoreCase) && !idxTxt.Contains("evil-", StringComparison.OrdinalIgnoreCase) && idxTxt.Contains("ferritecore-5.0.3-forge.jar");
                                bool cleanOverride = ez.GetEntry("overrides/config/pack-test.toml") != null;
                                bool noSecret = true;
                                foreach (var en in ez.Entries)
                                {
                                    if (en.Length <= 0 || en.Length > 100000) continue;
                                    using var s = en.Open();
                                    using var r = new StreamReader(s);
                                    var content = r.ReadToEnd();
                                    if (content.Contains("secret-rel") || content.Contains("secret-abs")) noSecret = false;
                                }
                                evilOk = cleanEntries && cleanIndex && cleanOverride && noSecret;
                                evilDetail = $"entrees={string.Join(",", ez.Entries.Select(e => e.FullName))} | indexClean={cleanIndex} override={cleanOverride} sansSecret={noSecret} | {Str(expEvil, "message").Replace("\n", " ")}";
                            }
                            else evilDetail = "archive absente";
                            logged = File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains("Export mrpack : chemin refuse ");
                        }
                        catch (Exception ex) { evilDetail = ex.Message; }
                        finally { InstalledStore.Save(packDir, savedPackMods); }
                        Check(sb, ref errors, "export .mrpack ignore chemins pieges (../.., absolu, Modrinth mods/../..) et journalise", evilOk && logged, evilDetail);
                        Check(sb, ref errors, "doctor : chemins pieges traites comme fichiers manquants", docEvilFlags);
                    }

                    var pre = await Call("predownload", new { sourceId = "modrinth", modIds = new[] { "uXXizFIs" } });
                    Check(sb, ref errors, "predownload : fichier mis en cache hors-ligne", Int(pre, "files") >= 1 && Int(pre, "bytes") > 0, Str(pre, "message"));

                    var gsr = await Call("globalSearch", new { q = "Ferrite" });
                    bool gsOk = gsr.GetProperty("groups").EnumerateArray().Any(gr => Str(gr, "label").StartsWith("Modrinth") && gr.GetProperty("items").EnumerateArray().Any(it => Str(it, "name").Contains("Ferrite", StringComparison.OrdinalIgnoreCase) && Str(it, "sourceId") == "modrinth"));
                    Check(sb, ref errors, "globalSearch : Modrinth interroge et resultats groupes", gsOk, string.Join(" ; ", gsr.GetProperty("groups").EnumerateArray().Select(gr => Str(gr, "label") + ":" + gr.GetProperty("items").GetArrayLength())));

                    var lvF = await Call("loaderVersions", new { loader = "Fabric", mcVersion = "1.21" });
                    var lvG = await Call("loaderVersions", new { loader = "Forge", mcVersion = "1.20.1" });
                    var lvN = await Call("loaderVersions", new { loader = "NeoForge", mcVersion = "1.20.1" });
                    Check(sb, ref errors, "loaderVersions : Fabric (1.21) + Forge (1.20.1), NeoForge refuse pour 1.20.1", Len(lvF, "versions") > 0 && Len(lvG, "versions") > 0 && Str(lvN, "error").Contains("1.20.2"), $"fabric={Len(lvF, "versions")} ({Str(lvF, "versions")})" );

                    var altForge = MinecraftLauncher.GetVersions().FirstOrDefault(v => v.IsModded && v.McVersion == "1.19.2" && v.Loader == "Forge" && v.Id != mcPick.Id);
                    if (altForge != null)
                    {
                        var mig = await Call("migratePreview", new { targetMc = "1.19.2", targetLoader = "Forge", targetLaunchVersion = altForge.Id });
                        bool migOk = Str(mig, "error") == "" && mig.GetProperty("compatible").EnumerateArray().Any(x => Str(x, "name").Contains("FerriteCore"));
                        Check(sb, ref errors, "migratePreview : FerriteCore compatible pour " + altForge.Id, migOk, $"compatibles={mig.GetProperty("compatible").GetArrayLength()} incompatibles={mig.GetProperty("incompatible").GetArrayLength()} locaux={mig.GetProperty("local").GetArrayLength()}");
                    }
                    var cmp = await Call("profileCompare", new { a = "renomme", b = "test" });
                    Check(sb, ref errors, "profileCompare : comparaison de deux profils", Str(cmp, "profileA") == "renomme" && Str(cmp, "profileB") == "test", $"communs={Int(cmp, "common")}");

                    // ---- Outils 0.13 : sauvegardes de mondes ----
                    await Call("selectProfile", new { profile = "ASupprimer" });
                    var savesDir = Path.Combine(profilesRoot, "ASupprimer", "saves", "Mon Monde");
                    Directory.CreateDirectory(Path.Combine(savesDir, "region"));
                    File.WriteAllText(Path.Combine(savesDir, "level.dat"), "niveau-v1", new UTF8Encoding(false));
                    File.WriteAllBytes(Path.Combine(savesDir, "region", "r.0.0.mca"), new byte[] { 1, 2, 3, 4 });
                    File.WriteAllText(Path.Combine(savesDir, "session.lock"), "verrou");
                    var wl = await Call("worldsBackups");
                    bool wlOk = Len(wl, "worlds") == 1 && Str(wl.GetProperty("worlds")[0], "folder") == "Mon Monde" && Bool(wl.GetProperty("worlds")[0], "modifiedSinceBackup")
                                && Int(wl.GetProperty("worlds")[0], "backupCount") == 0 && Int(wl, "keep") >= 1;
                    Check(sb, ref errors, "worldsBackups : monde liste, modifie, sans sauvegarde", wlOk, $"mondes={Len(wl, "worlds")} msg={Str(wl, "message")}");
                    var wb1 = await Call("worldBackupNow");
                    var wlAfter1 = wb1.GetProperty("data").GetProperty("worlds")[0];
                    var wbWorldDir = Path.Combine(AppPaths.Root, "backups", "worlds", mcKey, "ASupprimer", "Mon Monde");
                    bool wb1Ok = Int(wb1, "created") == 1 && Int(wlAfter1, "backupCount") == 1 && !Bool(wlAfter1, "modifiedSinceBackup") && Directory.Exists(wbWorldDir) && Directory.GetFiles(wbWorldDir, "*.zip").Length == 1;
                    string zipCheck = "";
                    if (wb1Ok)
                    {
                        using var zz = System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(wbWorldDir, "*.zip")[0]);
                        bool hasLevel = zz.GetEntry("level.dat") != null;
                        bool hasRegion = zz.GetEntry("region/r.0.0.mca") != null;
                        bool noLock = zz.GetEntry("session.lock") == null;
                        wb1Ok = hasLevel && hasRegion && noLock;
                        zipCheck = $"level={hasLevel} region={hasRegion} sansLock={noLock}";
                    }
                    Check(sb, ref errors, "worldBackupNow : archive zip creee (hors profil, sans session.lock)", wb1Ok, $"{Str(wb1, "message")} {zipCheck}");

                    File.WriteAllText(Path.Combine(savesDir, "level.dat"), "niveau-v2", new UTF8Encoding(false));
                    var wb2 = await Call("worldBackupNow", new { world = "Mon Monde" });
                    var wlAfter2 = wb2.GetProperty("data").GetProperty("worlds")[0];
                    string oldBackup = "";
                    foreach (var b in wlAfter2.GetProperty("backups").EnumerateArray()) oldBackup = Str(b, "name");
                    bool wb2Ok = Int(wb2, "created") == 1 && Int(wlAfter2, "backupCount") == 2 && oldBackup.EndsWith(".zip");
                    var wbr = oldBackup.Length > 0 ? await Call("worldBackupRestore", new { world = "Mon Monde", name = oldBackup }) : default;
                    bool restoreOk = oldBackup.Length > 0 && File.ReadAllText(Path.Combine(savesDir, "level.dat")) == "niveau-v1" && File.Exists(Path.Combine(savesDir, "region", "r.0.0.mca"));
                    var wlAfterRestore = oldBackup.Length > 0 ? wbr.GetProperty("data").GetProperty("worlds")[0] : default;
                    bool safetyOk = false;
                    if (oldBackup.Length > 0)
                        foreach (var b in wlAfterRestore.GetProperty("backups").EnumerateArray())
                            if (Str(b, "name").Contains("avant-restauration")) safetyOk = true;
                    Check(sb, ref errors, "worldBackupRestore : monde restaure (v1) + sauvegarde de securite du monde courant", wb2Ok && restoreOk && safetyOk && Int(wlAfterRestore, "backupCount") == 3,
                        $"{Str(wbr, "message")} niveau={File.ReadAllText(Path.Combine(savesDir, "level.dat"))} backups={Int(wlAfterRestore, "backupCount")} securite={safetyOk}");

                    await Call("saveSettings", new { worldBackupKeep = 2, worldBackupMaxMb = 500, worldBackups = true });
                    await Call("worldBackupNow", new { world = "Mon Monde" });
                    var wbRot = await Call("worldBackupNow", new { world = "Mon Monde" });
                    var wlRot = wbRot.GetProperty("data").GetProperty("worlds")[0];
                    var stRot = await Call("init");
                    bool rotOk = Int(wlRot, "backupCount") == 2 && Int(stRot.GetProperty("settings"), "worldBackupKeep") == 2 && Bool(stRot.GetProperty("settings"), "worldBackups");
                    Check(sb, ref errors, "rotation : 2 archives conservees (worldBackupKeep=2) et reglages persistes", rotOk, $"backups={Int(wlRot, "backupCount")} keep={Int(stRot.GetProperty("settings"), "worldBackupKeep")}");

                    await Call("saveSettings", new { worldBackupMaxMb = 1 });
                    var bigFile = Path.Combine(savesDir, "region", "gros.mca");
                    File.WriteAllBytes(bigFile, new byte[2 * 1024 * 1024]);
                    var wbBig = await Call("worldBackupNow", new { world = "Mon Monde" });
                    bool bigOk = Int(wbBig, "created") == 0 && Len(wbBig, "errors") >= 1;
                    File.Delete(bigFile);
                    await Call("saveSettings", new { worldBackupKeep = 5, worldBackupMaxMb = 500 });
                    Check(sb, ref errors, "limite de taille : monde trop volumineux ignore avec message", bigOk, Str(wbBig, "message"));
                    var newestName = "";
                    foreach (var b in wlRot.GetProperty("backups").EnumerateArray()) { newestName = Str(b, "name"); break; }
                    var wbd = await Call("worldBackupDelete", new { world = "Mon Monde", name = newestName });
                    Check(sb, ref errors, "worldBackupDelete : sauvegarde supprimee", Int(wbd.GetProperty("data").GetProperty("worlds")[0], "backupCount") == 1, newestName);

                    // Refus : noms de monde dangereux (traversee, separateurs, absolu, reserves Windows, point/espace final)
                    {
                        var profRefus = Path.Combine(profilesRoot, "ASupprimer");
                        var savesRefus = Path.Combine(profRefus, "saves");
                        var sentinelleSaves = Path.Combine(savesRefus, "sentinelle-saves.txt");
                        var sentinelleProfil = Path.Combine(profRefus, "sentinelle-hors-saves.txt");
                        File.WriteAllText(sentinelleSaves, "saves-intact", new UTF8Encoding(false));
                        File.WriteAllText(sentinelleProfil, "profil-intact", new UTF8Encoding(false));
                        var mondeAbsolu = Path.Combine(testRoot, "monde-absolu");
                        Directory.CreateDirectory(mondeAbsolu);
                        var temoinAbsolu = Path.Combine(mondeAbsolu, "temoin.txt");
                        File.WriteAllText(temoinAbsolu, "absolu-intact", new UTF8Encoding(false));
                        var wbDirRefus = Path.Combine(AppPaths.Root, "backups", "worlds", mcKey, "ASupprimer", "Mon Monde");
                        var validBackup = Directory.Exists(wbDirRefus) ? (Directory.GetFiles(wbDirRefus, "*.zip").Select(Path.GetFileName).FirstOrDefault() ?? "") : "";
                        int zipsAvant = Directory.Exists(wbDirRefus) ? Directory.GetFiles(wbDirRefus, "*.zip").Length : 0;
                        var badWorlds = new[]
                        {
                            ".", "..", "..\\x", "x/y", "C:\\Windows", mondeAbsolu, "CON", "nul.txt", "Monde.", "Monde "
                        };
                        var nonRefuses = new List<string>();
                        foreach (var bw in badWorlds)
                        {
                            var eNow = await CallError("worldBackupNow", new { world = bw });
                            var eRest = await CallError("worldBackupRestore", new { world = bw, name = validBackup });
                            var eDel = await CallError("worldBackupDelete", new { world = bw, name = validBackup });
                            if (!eNow.Contains("monde", StringComparison.OrdinalIgnoreCase)) nonRefuses.Add($"now '{bw}'='{eNow}'");
                            if (!eRest.Contains("monde", StringComparison.OrdinalIgnoreCase)) nonRefuses.Add($"restore '{bw}'='{eRest}'");
                            if (!eDel.Contains("monde", StringComparison.OrdinalIgnoreCase)) nonRefuses.Add($"delete '{bw}'='{eDel}'");
                        }
                        var directErrors = new[] { ".", "..", "..\\x", Path.Combine(testRoot, "monde-absolu"), "CON", "nul.txt", "Monde.", "Monde ", "x/y" }
                            .Where(w => WorldBackups.ValidateWorldName(w) == null).ToList();
                        bool refusOk = nonRefuses.Count == 0 && directErrors.Count == 0 && validBackup.Length > 0;
                        Check(sb, ref errors, "worldBackups : noms de monde dangereux refuses par Now/Restore/Delete et ValidateWorldName", refusOk,
                            $"backup={validBackup} nonRefuses=[{string.Join(" | ", nonRefuses.Take(6))}] directsAcceptes=[{string.Join(" | ", directErrors)}]");

                        int zipsApres = Directory.Exists(wbDirRefus) ? Directory.GetFiles(wbDirRefus, "*.zip").Length : 0;
                        var backupsRefusDirs = Path.Combine(AppPaths.Root, "backups", "worlds", mcKey, "ASupprimer");
                        var dirsBackups = Directory.Exists(backupsRefusDirs) ? Directory.GetDirectories(backupsRefusDirs).Select(Path.GetFileName).OrderBy(x => x).ToList() : new List<string?>();
                        bool mondeIntact = File.Exists(Path.Combine(savesRefus, "Mon Monde", "level.dat")) && File.Exists(Path.Combine(savesRefus, "Mon Monde", "region", "r.0.0.mca"));
                        bool rienExtrait = Directory.GetDirectories(savesRefus, ".kiwihub-restore-*").Length == 0
                            && Directory.GetFiles(mondeAbsolu).Length == 1
                            && File.ReadAllText(temoinAbsolu) == "absolu-intact";
                        bool rienSupprime = File.Exists(sentinelleSaves) && File.ReadAllText(sentinelleSaves) == "saves-intact"
                            && File.Exists(sentinelleProfil) && File.ReadAllText(sentinelleProfil) == "profil-intact"
                            && mondeIntact && rienExtrait && zipsAvant == zipsApres && dirsBackups.Count == 1 && dirsBackups[0] == "Mon Monde";
                        bool refusLog = File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains("Monde refuse :");
                        Check(sb, ref errors, "worldBackups : refus sans suppression ni extraction hors saves, journalise", rienSupprime && refusLog,
                            $"zips={zipsAvant}->{zipsApres} sentinelles={File.Exists(sentinelleSaves) && File.Exists(sentinelleProfil)} monde={mondeIntact} extrait={rienExtrait} dirs=[{string.Join(",", dirsBackups)}] log={refusLog}");
                    }

                    // ---- Outils 0.13 : partage leger de profil (code KH1 + fichier) ----
                    var expLocal = await Call("profileShareExport", new { includeConfigs = false });
                    bool expLocalOk = Bool(expLocal, "ok") && Int(expLocal, "excludedLocal") >= 1 && !Str(expLocal, "json").Contains("\"source\": \"local\"");
                    Check(sb, ref errors, "profileShareExport : mods locaux non partageables signales et exclus", expLocalOk, $"locauxExclus={Int(expLocal, "excludedLocal")} mods={Int(expLocal, "mods")}");
                    await Call("selectProfile", new { profile = packProfile });
                    var expShare = await Call("profileShareExport", new { includeConfigs = true });
                    bool expShareOk = Bool(expShare, "ok") && Str(expShare, "code").StartsWith("KH1:") && Bool(expShare, "codeUsable")
                                      && Str(expShare, "json").Contains("kiwihub-profile") && Str(expShare, "json").Contains("config/pack-test.toml") && Int(expShare, "configs") >= 1 && Int(expShare, "mods") >= 1;
                    Check(sb, ref errors, "profileShareExport : code KH1 + JSON leger (mods, configs)", expShareOk, $"code={Int(expShare, "codeLength")} car. mods={Int(expShare, "mods")} configs={Int(expShare, "configs")} msg={Str(expShare, "message")}");
                    var shareFile = Path.Combine(AppPaths.ExportsDir, "partage.kiwiprofile");
                    var expFile = await Call("profileShareExport", new { includeConfigs = true, path = "partage.kiwiprofile" });
                    Check(sb, ref errors, "profileShareExport (fichier .kiwiprofile) : fichier ecrit dans exports sans chemin absolu", Bool(expFile, "ok") && File.Exists(shareFile) && Str(expFile, "filePath") == shareFile && !File.ReadAllText(shareFile).Contains(testRoot) && !File.ReadAllText(shareFile).Contains(profilesRoot), Str(expFile, "message"));

                    // ---- Tache 7a : chemins libres refuses pour les 3 exports, fichier hors exports intact, remplacement via temporaire ----
                    {
                        var exportsDir = Path.GetFullPath(AppPaths.ExportsDir);
                        var sentMr = Path.Combine(testRoot, "hors-exports.mrpack");
                        var sentSrv = Path.Combine(testRoot, "hors-exports-serveur.mrpack");
                        var sentShare = Path.Combine(testRoot, "hors-exports.kiwiprofile");
                        File.WriteAllText(sentMr, "sentinel-mrpack", new UTF8Encoding(false));
                        File.WriteAllText(sentSrv, "sentinel-serveur", new UTF8Encoding(false));
                        File.WriteAllText(sentShare, "sentinel-partage", new UTF8Encoding(false));
                        var evilMr = new[] { sentMr, "..\\x.mrpack", "sous\\x.mrpack", "C:\\Windows\\Temp\\evil.mrpack" };
                        var evilSrv = new[] { sentSrv, "..\\x", "sous\\x.mrpack", "C:\\Windows\\Temp\\evil-serveur.mrpack" };
                        var evilShare = new[] { sentShare, "..\\x", "sous\\x.kiwiprofile", "C:\\Windows\\Temp\\evil.kiwiprofile" };
                        var acceptedMr = new List<string>();
                        foreach (var ep in evilMr)
                        {
                            var err = await CallError("exportMrpack", new { path = ep });
                            if (err.Length == 0 || !err.Contains("refuse")) acceptedMr.Add(ep + " => " + err);
                        }
                        var acceptedSrv = new List<string>();
                        foreach (var ep in evilSrv)
                        {
                            var err = await CallError("exportServerPack", new { path = ep });
                            if (err.Length == 0 || !err.Contains("refuse")) acceptedSrv.Add(ep + " => " + err);
                        }
                        var acceptedShare = new List<string>();
                        foreach (var ep in evilShare)
                        {
                            var err = await CallError("profileShareExport", new { includeConfigs = false, path = ep });
                            if (err.Length == 0 || !err.Contains("refuse")) acceptedShare.Add(ep + " => " + err);
                        }
                        bool sentinelsIntact = File.ReadAllText(sentMr) == "sentinel-mrpack" && File.ReadAllText(sentSrv) == "sentinel-serveur" && File.ReadAllText(sentShare) == "sentinel-partage";
                        Check(sb, ref errors, "exportMrpack : chemin libre refuse (hors exports, traversee, sous-dossier, absolu), fichier hors exports intact", acceptedMr.Count == 0 && sentinelsIntact, string.Join(" | ", acceptedMr));
                        Check(sb, ref errors, "exportServerPack : chemin libre refuse (hors exports, traversee, sous-dossier, absolu), fichier hors exports intact", acceptedSrv.Count == 0 && sentinelsIntact, string.Join(" | ", acceptedSrv));
                        Check(sb, ref errors, "profileShareExport : chemin libre refuse (hors exports, traversee, sous-dossier, absolu), fichier hors exports intact", acceptedShare.Count == 0 && sentinelsIntact, string.Join(" | ", acceptedShare));

                        // Remplacement d'un fichier existant dans exports via temporaire, sans .tmp residuel.
                        var replaceMr = Path.Combine(exportsDir, "remplace.mrpack");
                        Directory.CreateDirectory(exportsDir);
                        File.WriteAllText(replaceMr, "ancien-mrpack", new UTF8Encoding(false));
                        var repMr = await Call("exportMrpack", new { path = "remplace.mrpack" });
                        bool repMrOk = Bool(repMr, "ok") && File.Exists(replaceMr) && new FileInfo(replaceMr).Length > 100;
                        if (repMrOk) { try { using var z = System.IO.Compression.ZipFile.OpenRead(replaceMr); repMrOk = z.GetEntry("modrinth.index.json") != null; } catch { repMrOk = false; } }
                        var replaceShare = Path.Combine(exportsDir, "remplace.kiwiprofile");
                        File.WriteAllText(replaceShare, "ancien-partage", new UTF8Encoding(false));
                        var repShare = await Call("profileShareExport", new { includeConfigs = false, path = "remplace.kiwiprofile" });
                        bool repShareOk = Bool(repShare, "ok") && File.Exists(replaceShare) && File.ReadAllText(replaceShare).TrimStart().StartsWith("{");
                        bool noTmp = Directory.Exists(exportsDir) && Directory.GetFiles(exportsDir, "*.tmp", SearchOption.TopDirectoryOnly).Length == 0;
                        Check(sb, ref errors, "exports : fichier existant dans exports remplace via temporaire (zip/json valides, aucun .tmp)", repMrOk && repShareOk && noTmp, $"mr={repMrOk} share={repShareOk} tmp={!noTmp}");

                        // Dialogue natif : chemin choisi par l'utilisateur accepte (hors exports) et remplacement atomique.
                        var dialogMr = Path.Combine(testRoot, "dialogue-export.mrpack");
                        File.WriteAllText(dialogMr, "ancien-dialogue", new UTF8Encoding(false));
                        host.NextSaveZip = dialogMr;
                        var dlgMr = await Call("exportMrpack");
                        host.NextSaveZip = null;
                        var dialogSrv = Path.Combine(testRoot, "dialogue-serveur.mrpack");
                        host.NextSaveZip = dialogSrv;
                        var dlgSrv = await Call("exportServerPack");
                        host.NextSaveZip = null;
                        var dialogShare = Path.Combine(testRoot, "dialogue-partage.kiwiprofile");
                        File.WriteAllText(dialogShare, "ancien-dialogue-share", new UTF8Encoding(false));
                        host.NextSaveShare = dialogShare;
                        var dlgShare = await Call("profileShareExport", new { includeConfigs = false, saveFile = true });
                        host.NextSaveShare = null;
                        bool dialogOk = Bool(dlgMr, "ok") && File.Exists(dialogMr) && new FileInfo(dialogMr).Length > 100
                                        && Bool(dlgSrv, "ok") && File.Exists(dialogSrv) && new FileInfo(dialogSrv).Length > 100
                                        && Bool(dlgShare, "ok") && Str(dlgShare, "filePath") == dialogShare && File.ReadAllText(dialogShare).TrimStart().StartsWith("{");
                        Check(sb, ref errors, "exports : chemin du dialogue natif accepte (mrpack, pack serveur, partage), fichier existant remplace", dialogOk, $"mr={Bool(dlgMr, "ok")} srv={Bool(dlgSrv, "ok")} share={Bool(dlgShare, "ok")}");
                        Check(sb, ref errors, "exports : fichiers hors exports toujours intacts apres tests", File.ReadAllText(sentMr) == "sentinel-mrpack" && File.ReadAllText(sentSrv) == "sentinel-serveur" && File.ReadAllText(sentShare) == "sentinel-partage");
                    }

                    var prevShare = await Call("profileSharePreview", new { code = Str(expShare, "code") });
                    bool prevOk = Bool(prevShare, "compatible") && Str(prevShare, "game") == "minecraft" && Str(prevShare, "mcVersion") == "1.19.2" && Int(prevShare, "resolvable") >= 1 && Int(prevShare, "unresolved") == 0
                                  && prevShare.GetProperty("mods").EnumerateArray().Any(m => Str(m, "name").Contains("FerriteCore") && Str(m, "status") == "ok" && Str(m, "version") == "5.0.3-forge");
                    Check(sb, ref errors, "profileSharePreview : FerriteCore 5.0.3-forge resolu, configs listees", prevOk, $"prets={Int(prevShare, "resolvable")} problemes={Int(prevShare, "unresolved")} configs={Int(prevShare, "configs")}");
                    var impShare = await Call("profileShareImport", new { code = Str(expShare, "code"), name = "PartageTest", includeConfigs = true });
                    var shareDir = Path.Combine(profilesRoot, "PartageTest");
                    bool impShareOk = Bool(impShare, "ok") && Str(impShare, "profile") == "PartageTest" && Int(impShare, "installed") >= 1 && Int(impShare, "configs") >= 1
                                      && File.Exists(Path.Combine(shareDir, "mods", "ferritecore-5.0.3-forge.jar")) && File.Exists(Path.Combine(shareDir, "config", "pack-test.toml"))
                                      && File.ReadAllText(Path.Combine(shareDir, "config", "pack-test.toml")).Contains("pack = true")
                                      && File.Exists(Path.Combine(shareDir, "kiwihub-profile.json")) && File.ReadAllText(Path.Combine(shareDir, "kiwihub-profile.json")).Contains("1.19.2")
                                      && InstalledStore.Load(shareDir).Any(m => m.Name.Contains("FerriteCore") && m.VersionNumber == "5.0.3-forge");
                    Check(sb, ref errors, "profileShareImport : profil recree (mod telecharge, config, meta 1.19.2)", impShareOk, Str(impShare, "message") + " err=" + string.Join(" | ", impShare.GetProperty("errors").EnumerateArray().Select(x => x.GetString())));
                    var prevShareFile = await Call("profileSharePreview", new { path = shareFile });
                    var errShare = await CallError("profileSharePreview", new { code = Str(expShare, "code").Length > 8 ? Str(expShare, "code")[..^6] + "AAAAAA" : "KH1:xxxx" });
                    Check(sb, ref errors, "partage : fichier .kiwiprofile analysable, code altere refuse", Bool(prevShareFile, "compatible") && errShare.Length > 0 && errShare.Contains("altéré"), $"fichierCompatible={Bool(prevShareFile, "compatible")} erreur={errShare}");

                    // ---- Outils 0.14 : modpacks CurseForge (.zip) ----
                    void MakeCfZip(string file, string manifestJson, bool withOverrides = true, bool withManifest = true)
                    {
                        using var z = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create);
                        if (withManifest)
                        {
                            var e = z.CreateEntry("manifest.json");
                            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                            w.Write(manifestJson);
                        }
                        if (withOverrides)
                        {
                            var o = z.CreateEntry("overrides/config/cf-test.toml");
                            using var w2 = new StreamWriter(o.Open(), new UTF8Encoding(false));
                            w2.Write("cf = true\n");
                        }
                    }
                    var cfOkZip = Path.Combine(testRoot, "cf-ok.zip");
                    MakeCfZip(cfOkZip, "{\"manifestType\":\"minecraftModpack\",\"manifestVersion\":1,\"name\":\"Pack CF Test\",\"version\":\"1.0\",\"author\":\"Test\",\"minecraft\":{\"version\":\"1.19.2\",\"modLoaders\":[{\"id\":\"forge-43.2.8\",\"primary\":true}]},\"files\":[],\"overrides\":\"overrides\"}");
                    var cfImp = await Call("importCurseForgeZip", new { path = cfOkZip });
                    var cfProfile = Str(cfImp, "profile");
                    var cfDir = Path.Combine(profilesRoot, cfProfile);
                    bool cfOk = Bool(cfImp, "ok") && cfProfile.Length > 0 && Str(cfImp, "mcVersion") == "1.19.2" && Str(cfImp, "loader") == "Forge" && Str(cfImp, "packName") == "Pack CF Test"
                                && File.Exists(Path.Combine(cfDir, "config", "cf-test.toml")) && File.Exists(Path.Combine(cfDir, "kiwihub-profile.json")) && File.ReadAllText(Path.Combine(cfDir, "kiwihub-profile.json")).Contains("curseforgezip");
                    Check(sb, ref errors, "importCurseForgeZip : manifest + overrides -> profil dedie, meta Forge 1.19.2", cfOk, Str(cfImp, "message") + $" profil={cfProfile}");

                    var cfBadType = Path.Combine(testRoot, "cf-badtype.zip");
                    MakeCfZip(cfBadType, "{\"manifestType\":\"otherPack\",\"name\":\"X\"}", false);
                    string errCfType = "";
                    try { await Call("importCurseForgeZip", new { path = cfBadType }); } catch (Exception ex) { errCfType = ex.Message; }
                    var cfNoMan = Path.Combine(testRoot, "cf-noman.zip");
                    MakeCfZip(cfNoMan, "", false, false);
                    string errCfNoMan = "";
                    try { await Call("importCurseForgeZip", new { path = cfNoMan }); } catch (Exception ex) { errCfNoMan = ex.Message; }
                    var cfBadFile = Path.Combine(testRoot, "cf-badfile.zip");
                    MakeCfZip(cfBadFile, "{\"manifestType\":\"minecraftModpack\",\"name\":\"Pack CF Bad\",\"version\":\"1.0\",\"minecraft\":{\"version\":\"1.19.2\",\"modLoaders\":[{\"id\":\"forge-43.2.8\",\"primary\":true}]},\"files\":[{\"projectID\":1,\"fileID\":1,\"required\":true}],\"overrides\":\"overrides\"}", false);
                    string errCfFile = "";
                    try { await Call("importCurseForgeZip", new { path = cfBadFile }); } catch (Exception ex) { errCfFile = ex.Message; }
                    Check(sb, ref errors, "importCurseForgeZip : manifestType invalide, manifest absent, fichier introuvable -> erreurs claires sans profil",
                        errCfType.Contains("manifestType") && errCfNoMan.Contains("manifest.json") && errCfFile.Contains("Aucun fichier du modpack") && !Directory.Exists(Path.Combine(profilesRoot, "Pack CF Bad 1.0")),
                        $"{errCfType} | {errCfNoMan} | {errCfFile}");

                    // ---- Durcissement 0.15 : hashes stricts, plafonds et allowlists (sans reseau reel) ----
                    {
                        bool LogHas(string s) => File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains(s);
                        var hashFile = Path.Combine(testRoot, "hash-test.bin");
                        var hashContent = Encoding.UTF8.GetBytes("kiwihub-hash-test");
                        File.WriteAllBytes(hashFile, hashContent);
                        var goodSha1 = Convert.ToHexString(SHA1.HashData(hashContent)).ToLowerInvariant();
                        var goodSha512 = Convert.ToHexString(SHA512.HashData(hashContent)).ToLowerInvariant();
                        var badSha1 = new string('0', 40);
                        bool emptyNo = !HashVerifier.HashesMatch(hashFile, new Dictionary<string, string>(), "test hash");
                        bool blankNo = !HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["sha1"] = " ", ["sha512"] = "" }, "test hash");
                        bool unknownNo = !HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["blake2b"] = goodSha1 }, "test hash");
                        bool sha1Yes = HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["sha1"] = goodSha1 }, "test hash");
                        bool sha1CaseYes = HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["SHA1"] = goodSha1.ToUpperInvariant() }, "test hash");
                        bool sha1No = !HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["sha1"] = badSha1 }, "test hash");
                        bool sha512OnlyYes = HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["sha512"] = goodSha512 }, "test hash");
                        bool sha1BadSha512GoodNo = !HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["sha1"] = badSha1, ["sha512"] = goodSha512 }, "test hash");
                        bool unknownWithSha512Yes = HashVerifier.HashesMatch(hashFile, new Dictionary<string, string> { ["blake2b"] = "zzz", ["sha512"] = goodSha512 }, "test hash");
                        bool wrappersNo = !AppBridge.HashesMatchFile(hashFile, new Dictionary<string, string> { ["blake2b"] = goodSha1 }, "test hash")
                            && !HttpDownloader.HashesMatch(hashFile, new Dictionary<string, string>(), "test hash");
                        bool wrappersYes = AppBridge.HashesMatchFile(hashFile, new Dictionary<string, string> { ["sha1"] = goodSha1 }, "test hash")
                            && HttpDownloader.HashesMatch(hashFile, new Dictionary<string, string> { ["sha512"] = goodSha512 }, "test hash");
                        Check(sb, ref errors, "hashes stricts : vide/valeurs vides/algo inconnu refuses, sha1 correct accepte, sha1 faux refuse, sha512 seul accepte, casse ignoree",
                            emptyNo && blankNo && unknownNo && sha1Yes && sha1CaseYes && sha1No && sha512OnlyYes && sha1BadSha512GoodNo && unknownWithSha512Yes && wrappersNo && wrappersYes && LogHas("aucun hash verifiable sha1/sha512"),
                            $"empty={emptyNo} blank={blankNo} unknown={unknownNo} sha1={sha1Yes} case={sha1CaseYes} bad={sha1No} sha512={sha512OnlyYes} mixBad={sha1BadSha512GoodNo} unknown+512={unknownWithSha512Yes} wrappersNo={wrappersNo} wrappersYes={wrappersYes}");

                        // ---- Tache 6 : plafond des reponses texte/JSON d'API (simule, sans reseau) ----
                        {
                            var apiOkBody = "{\"ok\":true}";
                            Task<HttpResponseMessage> ApiSmall(HttpRequestMessage req, CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(apiOkBody, Encoding.UTF8, "application/json") });
                            var apiOk = await HttpDownloader.GetStringWithSenderAsync("https://api.modrinth.com/v2/test", ApiSmall);
                            Task<HttpResponseMessage> ApiBig(HttpRequestMessage req, CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[200]) });
                            string apiBigMsg = "";
                            try { await HttpDownloader.GetStringWithSenderAsync("https://api.modrinth.com/v2/test", ApiBig, 64); } catch (InvalidOperationException ex) { apiBigMsg = ex.Message; }
                            var overDefault = new byte[(int)HttpDownloader.MaxTextResponseBytes + 1];
                            Task<HttpResponseMessage> ApiHuge(HttpRequestMessage req, CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(overDefault)) });
                            string apiHugeMsg = "";
                            try { await HttpDownloader.GetStringWithSenderAsync("https://api.modrinth.com/v2/test", ApiHuge); } catch (InvalidOperationException ex) { apiHugeMsg = ex.Message; }
                            Check(sb, ref errors, "lectures JSON/texte d'API : plafond 16 Mo, corps trop gros refuse + journal, cas normal accepte",
                                HttpDownloader.MaxTextResponseBytes == 16L * 1024 * 1024 && apiOk == apiOkBody && apiBigMsg.Contains("trop volumineuse")
                                && apiHugeMsg.Contains("trop volumineuse") && LogHas("Reponse trop volumineuse (api.modrinth.com"),
                                $"max={HttpDownloader.MaxTextResponseBytes} big={apiBigMsg} huge={apiHugeMsg}");
                        }

                        string staleHash = "";
                        bool dlEmptyRefused = false, dlUnknownRefused = false, dlHostRefused = false;
                        try { await HttpDownloader.DownloadAsync("https://cdn.modrinth.com/test/never.jar", "never-empty.jar", 0, new Dictionary<string, string>(), null, default, ModrinthSource.DownloadHosts); }
                        catch (InvalidOperationException ex) { staleHash = ex.Message; dlEmptyRefused = ex.Message.Contains("Empreinte"); }
                        try { await HttpDownloader.DownloadAsync("https://cdn.modrinth.com/test/never.jar", "never-unknown.jar", 0, new Dictionary<string, string> { ["blake2b"] = "abc" }, null, default, ModrinthSource.DownloadHosts); }
                        catch (InvalidOperationException ex) { dlUnknownRefused = ex.Message.Contains("Empreinte"); }
                        try { await HttpDownloader.DownloadAsync("https://evil.example.com/x.jar", "never-host.jar", 0, new Dictionary<string, string> { ["sha1"] = goodSha1 }, null, default, ModrinthSource.DownloadHosts); }
                        catch (InvalidOperationException ex) { dlHostRefused = ex.Message.Contains("hôte non autorisé"); }
                        Check(sb, ref errors, "telechargeur partage : hash vide/inconnu et hote non autorise refuses avant tout reseau + journal",
                            dlEmptyRefused && dlUnknownRefused && dlHostRefused && LogHas("Telechargement refuse pour never-empty.jar")
                            && LogHas("Telechargement refuse pour never-unknown.jar") && LogHas("evil.example.com"),
                            $"empty={dlEmptyRefused} unknown={dlUnknownRefused} host={dlHostRefused} detail={staleHash}");

                        // ---- Tache 5b : releases GitHub (release-assets / objects) dans l'allowlist Modrinth (simule, sans reseau) ----
                        var expectedGhHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        { "cdn.modrinth.com", "github.com", "raw.githubusercontent.com", "gitlab.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com" };
                        var ghHostsOk = ModrinthSource.DownloadHosts.Count == expectedGhHosts.Count && expectedGhHosts.All(ModrinthSource.DownloadHosts.Contains);

                        var relBytes = Encoding.UTF8.GetBytes("github-release-content-v1");
                        var relSha1 = Convert.ToHexString(SHA1.HashData(relBytes)).ToLowerInvariant();
                        var ghReleaseUrl = "https://github.com/KiwiHub/test/releases/download/v1/test-mod.jar";
                        var ghAssetUrl = "https://release-assets.githubusercontent.com/github-production-release-asset/1/test-mod.jar?X-Amz=1";
                        var ghHits = new List<string>();
                        Task<HttpResponseMessage> FakeGh(HttpRequestMessage req, CancellationToken _)
                        {
                            ghHits.Add(req.RequestUri!.AbsoluteUri);
                            if (req.RequestUri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(ghAssetUrl) } });
                            if (req.RequestUri.Host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(relBytes) });
                            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                        }
                        var ghDl = await HttpDownloader.DownloadWithSenderAsync(ghReleaseUrl, "gh-release-ok.jar", 0,
                            new Dictionary<string, string> { ["sha1"] = relSha1 }, ModrinthSource.DownloadHosts, FakeGh);
                        var ghDlOk = File.Exists(ghDl) && File.ReadAllBytes(ghDl).SequenceEqual(relBytes)
                            && ghHits.Count == 2 && ghHits[1].StartsWith("https://release-assets.githubusercontent.com/", StringComparison.Ordinal);

                        var ghBadHash = false;
                        try
                        {
                            await HttpDownloader.DownloadWithSenderAsync(ghReleaseUrl, "gh-release-badhash.jar", 0,
                                new Dictionary<string, string> { ["sha1"] = badSha1 }, ModrinthSource.DownloadHosts, FakeGh);
                        }
                        catch (InvalidOperationException ex) { ghBadHash = ex.Message.Contains("empreinte"); }

                        int ghNoHashCalls = 0;
                        Task<HttpResponseMessage> CountingGh(HttpRequestMessage req, CancellationToken _)
                        {
                            ghNoHashCalls++;
                            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(relBytes) });
                        }
                        var ghNoHash = false;
                        try
                        {
                            await HttpDownloader.DownloadWithSenderAsync("https://release-assets.githubusercontent.com/never-nohash.jar", "gh-release-nohash.jar", 0,
                                new Dictionary<string, string>(), ModrinthSource.DownloadHosts, CountingGh);
                        }
                        catch (InvalidOperationException ex) { ghNoHash = ex.Message.Contains("Empreinte"); }
                        ghNoHash = ghNoHash && ghNoHashCalls == 0;

                        var objBytes = Encoding.UTF8.GetBytes("github-objects-content-v1");
                        var objSha512 = Convert.ToHexString(SHA512.HashData(objBytes)).ToLowerInvariant();
                        var ghObjUrl = "https://github.com/KiwiHub/test/releases/download/v1/obj.jar";
                        var ghObjAsset = "https://objects.githubusercontent.com/github-production-release-asset/2/obj.jar";
                        Task<HttpResponseMessage> FakeObjects(HttpRequestMessage req, CancellationToken _)
                        {
                            if (req.RequestUri!.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(ghObjAsset) } });
                            if (req.RequestUri.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(objBytes) });
                            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                        }
                        var objDl = await HttpDownloader.DownloadWithSenderAsync(ghObjUrl, "gh-objects-ok.jar", 0,
                            new Dictionary<string, string> { ["sha512"] = objSha512 }, ModrinthSource.DownloadHosts, FakeObjects);
                        var objDlOk = File.Exists(objDl) && File.ReadAllBytes(objDl).SequenceEqual(objBytes);

                        int evilHops = 0;
                        Task<HttpResponseMessage> RedirectEvil(HttpRequestMessage req, CancellationToken _)
                        {
                            evilHops++;
                            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://evil.example.com/release.jar") } });
                        }
                        var ghEvilMsg = "";
                        try
                        {
                            await HttpDownloader.DownloadWithSenderAsync(ghReleaseUrl, "gh-redirect-evil.jar", 0,
                                new Dictionary<string, string> { ["sha1"] = relSha1 }, ModrinthSource.DownloadHosts, RedirectEvil);
                        }
                        catch (InvalidOperationException ex) { ghEvilMsg = ex.Message; }
                        var ghEvilRefused = ghEvilMsg.Contains("hôte non autorisé") && ghEvilMsg.Contains("evil.example.com") && evilHops == 1;

                        int httpHops = 0;
                        Task<HttpResponseMessage> RedirectHttp(HttpRequestMessage req, CancellationToken _)
                        {
                            httpHops++;
                            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://release-assets.githubusercontent.com/insecure.jar") } });
                        }
                        var ghHttpMsg = "";
                        try
                        {
                            await HttpDownloader.DownloadWithSenderAsync(ghReleaseUrl, "gh-redirect-http.jar", 0,
                                new Dictionary<string, string> { ["sha1"] = relSha1 }, ModrinthSource.DownloadHosts, RedirectHttp);
                        }
                        catch (InvalidOperationException ex) { ghHttpMsg = ex.Message; }
                        var ghHttpRefused = ghHttpMsg.Contains("non HTTPS") && httpHops == 1;

                        int loopHops = 0;
                        Task<HttpResponseMessage> RedirectLoop(HttpRequestMessage req, CancellationToken _)
                        {
                            loopHops++;
                            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(ghReleaseUrl + "?hop=" + loopHops) } });
                        }
                        var ghLoopMsg = "";
                        try
                        {
                            await HttpDownloader.DownloadWithSenderAsync(ghReleaseUrl, "gh-redirect-loop.jar", 0,
                                new Dictionary<string, string> { ["sha1"] = relSha1 }, ModrinthSource.DownloadHosts, RedirectLoop);
                        }
                        catch (InvalidOperationException ex) { ghLoopMsg = ex.Message; }
                        var ghLoopRefused = ghLoopMsg.Contains("Trop de redirections") && loopHops == 6;

                        Check(sb, ref errors, "allowlist Modrinth + releases GitHub : release-assets et objects acceptes en HTTPS avec hash sha1/sha512, redirection vers hote non liste ou http refusee, max 5 sauts",
                            ghHostsOk && ghDlOk && ghBadHash && ghNoHash && objDlOk && ghEvilRefused && ghHttpRefused && ghLoopRefused
                            && LogHas("evil.example.com") && LogHas("non HTTPS") && LogHas("trop de redirections (max 5)"),
                            $"hosts={ghHostsOk} release={ghDlOk} badHash={ghBadHash} noHash={ghNoHash} objects={objDlOk} evil={ghEvilRefused} http={ghHttpRefused} loop={ghLoopRefused} hops={evilHops}/{httpHops}/{loopHops}");

                        void MakePackZip(string file, string indexJson)
                        {
                            using var z = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create);
                            var e = z.CreateEntry("modrinth.index.json");
                            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                            w.Write(indexJson);
                        }
                        string PackEntry(string rel, string hashesJson, long fileSize, string url) =>
                            "{\"path\":\"" + rel + "\",\"hashes\":" + hashesJson + ",\"env\":{\"client\":\"required\",\"server\":\"required\"},\"downloads\":[\"" + url + "\"],\"fileSize\":" + fileSize + "}";
                        string PackIndex(string name, string versionId, string filesJson) =>
                            "{\"formatVersion\":1,\"game\":\"minecraft\",\"versionId\":\"" + versionId + "\",\"name\":\"" + name + "\",\"files\":" + filesJson + ",\"dependencies\":{\"minecraft\":\"1.19.2\",\"forge\":\"43.2.8\"}}";

                        var emptyHashZip = Path.Combine(testRoot, "pack-hash-empty.mrpack");
                        MakePackZip(emptyHashZip, PackIndex("Pack Hash Empty", "t1", "[" + PackEntry("mods/hash-empty.dat", "{}", 5, "https://cdn.modrinth.com/test/hash-empty.dat") + "]"));
                        var errHashEmpty = await CallError("importMrpack", new { path = emptyHashZip });
                        Check(sb, ref errors, "import .mrpack : hashes vides refuses, fichier ignore + journal, sans profil",
                            errHashEmpty.Contains("Aucun fichier du modpack") && errHashEmpty.Contains("empreinte") && LogHas("hash-empty.dat") && LogHas("aucune empreinte") && !Directory.Exists(Path.Combine(profilesRoot, "Pack Hash Empty t1")), errHashEmpty);

                        var blankHashZip = Path.Combine(testRoot, "pack-hash-blank.mrpack");
                        MakePackZip(blankHashZip, PackIndex("Pack Hash Blank", "t1", "[" + PackEntry("mods/hash-blank.dat", "{\"sha1\":\" \",\"sha512\":\"\"}", 5, "https://cdn.modrinth.com/test/hash-blank.dat") + "]"));
                        var errHashBlank = await CallError("importMrpack", new { path = blankHashZip });
                        Check(sb, ref errors, "import .mrpack : valeurs de hash vides refusees + journal",
                            errHashBlank.Contains("Aucun fichier du modpack") && errHashBlank.Contains("empreinte") && LogHas("hash-blank.dat"), errHashBlank);

                        var unknownHashZip = Path.Combine(testRoot, "pack-hash-unknown.mrpack");
                        MakePackZip(unknownHashZip, PackIndex("Pack Hash Unknown", "t1", "[" + PackEntry("mods/hash-unknown.dat", "{\"blake2b\":\"" + goodSha1 + "\"}", 5, "https://cdn.modrinth.com/test/hash-unknown.dat") + "]"));
                        var errHashUnknown = await CallError("importMrpack", new { path = unknownHashZip });
                        Check(sb, ref errors, "import .mrpack : algorithme inconnu seul refuse + journal",
                            errHashUnknown.Contains("Aucun fichier du modpack") && errHashUnknown.Contains("empreinte") && LogHas("hash-unknown.dat"), errHashUnknown);

                        var cacheDir = HttpDownloader.DownloadsDir;
                        Directory.CreateDirectory(cacheDir);
                        var contentSha1 = Encoding.UTF8.GetBytes("sha1-seul-contenu");
                        var sha1Only = Convert.ToHexString(SHA1.HashData(contentSha1)).ToLowerInvariant();
                        File.WriteAllBytes(Path.Combine(cacheDir, "cache-sha1-ok.dat"), contentSha1);
                        var sha1Zip = Path.Combine(testRoot, "pack-sha1-ok.mrpack");
                        MakePackZip(sha1Zip, PackIndex("Pack Hash Sha1", "t1", "[" + PackEntry("mods/cache-sha1-ok.dat", "{\"sha1\":\"" + sha1Only + "\"}", contentSha1.Length, "https://cdn.modrinth.com/test/cache-sha1-ok.dat") + "]"));
                        var impSha1 = await Call("importMrpack", new { path = sha1Zip });
                        var sha1Profile = Str(impSha1, "profile");
                        Check(sb, ref errors, "import .mrpack : sha1 seul correct accepte via cache (sans reseau) et override/import ok",
                            Bool(impSha1, "ok") && sha1Profile.Length > 0 && File.Exists(Path.Combine(profilesRoot, sha1Profile, "mods", "cache-sha1-ok.dat")),
                            Str(impSha1, "message") + " profil=" + sha1Profile);

                        var contentSha512 = Encoding.UTF8.GetBytes("sha512-seul-contenu");
                        var sha512Only = Convert.ToHexString(SHA512.HashData(contentSha512)).ToLowerInvariant();
                        File.WriteAllBytes(Path.Combine(cacheDir, "cache-sha512-ok.dat"), contentSha512);
                        var sha512Zip = Path.Combine(testRoot, "pack-sha512-ok.mrpack");
                        MakePackZip(sha512Zip, PackIndex("Pack Hash Sha512", "t1", "[" + PackEntry("mods/cache-sha512-ok.dat", "{\"sha512\":\"" + sha512Only + "\"}", contentSha512.Length, "https://cdn.modrinth.com/test/cache-sha512-ok.dat") + "]"));
                        var impSha512 = await Call("importMrpack", new { path = sha512Zip });
                        var sha512Profile = Str(impSha512, "profile");
                        Check(sb, ref errors, "import .mrpack : sha512 seul correct accepte via cache (sans reseau)",
                            Bool(impSha512, "ok") && sha512Profile.Length > 0 && File.Exists(Path.Combine(profilesRoot, sha512Profile, "mods", "cache-sha512-ok.dat")),
                            Str(impSha512, "message") + " profil=" + sha512Profile);

                        var many = new StringBuilder();
                        many.Append('[');
                        for (int i = 0; i < AppBridge.MaxMrpackManifestFiles + 1; i++)
                        {
                            if (i > 0) many.Append(',');
                            many.Append(PackEntry("mods/many-" + i + ".dat", "{\"sha1\":\"" + goodSha1 + "\"}", 5, "https://cdn.modrinth.com/test/many.dat"));
                        }
                        many.Append(']');
                        var manyZip = Path.Combine(testRoot, "pack-too-many.mrpack");
                        MakePackZip(manyZip, PackIndex("Pack Too Many", "t1", many.ToString()));
                        var errMany = await CallError("importMrpack", new { path = manyZip });
                        Check(sb, ref errors, "import .mrpack : manifeste avec trop de fichiers refuse + journal, sans profil",
                            errMany.Contains("trop de fichiers") && LogHas("Import mrpack refuse") && LogHas("plus de " + AppBridge.MaxMrpackManifestFiles) && !Directory.Exists(Path.Combine(profilesRoot, "Pack Too Many t1")), errMany);

                        var hugeZip = Path.Combine(testRoot, "pack-json-huge.mrpack");
                        MakePackZip(hugeZip, PackIndex("Pack Json Huge", "t1", "[]") + new string(' ', AppBridge.MaxPackJsonBytes + 128));
                        var errHuge = await CallError("importMrpack", new { path = hugeZip });
                        Check(sb, ref errors, "import .mrpack : modrinth.index.json trop grand refuse + journal, sans profil",
                            errHuge.Contains("trop volumineux") && LogHas("modrinth.index.json trop volumineux") && !Directory.Exists(Path.Combine(profilesRoot, "Pack Json Huge t1")), errHuge);

                        var httpUrlZip = Path.Combine(testRoot, "pack-http-url.mrpack");
                        MakePackZip(httpUrlZip, PackIndex("Pack Http Url", "t1", "[" + PackEntry("mods/http-url.dat", "{\"sha1\":\"" + goodSha1 + "\"}", 5, "http://cdn.modrinth.com/test/http-url.dat") + "]"));
                        var errHttp = await CallError("importMrpack", new { path = httpUrlZip });
                        Check(sb, ref errors, "import .mrpack : URL http:// refusee + journal, sans profil",
                            errHttp.Contains("non HTTPS") && LogHas("http-url.dat") && LogHas("non HTTPS") && !Directory.Exists(Path.Combine(profilesRoot, "Pack Http Url t1")), errHttp);

                        var evilHostZip = Path.Combine(testRoot, "pack-evil-host.mrpack");
                        MakePackZip(evilHostZip, PackIndex("Pack Evil Host", "t1", "[" + PackEntry("mods/evil-host.dat", "{\"sha1\":\"" + goodSha1 + "\"}", 5, "https://evil.example.com/test/evil-host.dat") + "]"));
                        var errHost = await CallError("importMrpack", new { path = evilHostZip });
                        Check(sb, ref errors, "import .mrpack : hote non autorise refuse + journal, sans profil",
                            errHost.Contains("hôte non autorisé") && errHost.Contains("evil.example.com") && LogHas("evil-host.dat") && LogHas("hôte non autorisé") && !Directory.Exists(Path.Combine(profilesRoot, "Pack Evil Host t1")), errHost);

                        var cfManyManifest = "{\"manifestType\":\"minecraftModpack\",\"manifestVersion\":1,\"name\":\"Pack CF Many\",\"version\":\"1.0\",\"minecraft\":{\"version\":\"1.19.2\",\"modLoaders\":[{\"id\":\"forge-43.2.8\",\"primary\":true}]},\"files\":[";
                        var cfManyFiles = new StringBuilder(cfManyManifest);
                        for (int i = 1; i <= AppBridge.MaxCurseForgeManifestFiles + 1; i++)
                        {
                            if (i > 1) cfManyFiles.Append(',');
                            cfManyFiles.Append("{\"projectID\":").Append(i).Append(",\"fileID\":").Append(i).Append(",\"required\":true}");
                        }
                        cfManyFiles.Append("],\"overrides\":\"overrides\"}");
                        var cfManyZip = Path.Combine(testRoot, "cf-too-many.zip");
                        MakeCfZip(cfManyZip, cfManyFiles.ToString(), false);
                        var errCfMany = await CallError("importCurseForgeZip", new { path = cfManyZip });
                        Check(sb, ref errors, "importCurseForgeZip : manifeste avec trop de fichiers refuse + journal, sans profil",
                            errCfMany.Contains("trop de fichiers") && LogHas("Import curseforge refuse") && LogHas("plus de " + AppBridge.MaxCurseForgeManifestFiles) && !Directory.Exists(Path.Combine(profilesRoot, "Pack CF Many 1.0")), errCfMany);

                        var cfHugeZip = Path.Combine(testRoot, "cf-json-huge.zip");
                        MakeCfZip(cfHugeZip, "{\"manifestType\":\"minecraftModpack\",\"name\":\"Pack CF Huge\",\"version\":\"1.0\",\"files\":[]}" + new string(' ', AppBridge.MaxPackJsonBytes + 128), false);
                        var errCfHuge = await CallError("importCurseForgeZip", new { path = cfHugeZip });
                        Check(sb, ref errors, "importCurseForgeZip : manifest.json trop grand refuse + journal, sans profil",
                            errCfHuge.Contains("trop volumineux") && LogHas("manifest.json trop volumineux") && !Directory.Exists(Path.Combine(profilesRoot, "Pack CF Huge 1.0")), errCfHuge);
                    }

                    var stMcRm = await Call("removeGame", new { key = mcKey });
                    Check(sb, ref errors, "retrait du jeu Minecraft", Len(stMcRm, "games") == 1 && Str(stMcRm, "activeGameKey") == "bridge-test", Str(stMcRm, "activeGameKey"));
                }
            }

            // ---- Outils 0.14 : loaders Unity par profil (BepInExPack / MelonLoader) ----
            await Call("selectProfile", new { profile = "test" });
            var uls = await Call("unityLoaderStatus");
            Check(sb, ref errors, "unityLoaderStatus : BepInEx 5 Mono absent d'un profil vide", Bool(uls, "applicable") && Str(uls, "loaderId") == "BepInExMono" && Str(uls, "status") == "missing" && Str(uls, "packageId") == "BepInEx-BepInExPack",
                $"status={Str(uls, "status")} msg={Str(uls, "message")}");
            var ulv = await Call("unityLoaderVersions");
            Check(sb, ref errors, "unityLoaderVersions : versions officielles BepInExPack listees", Len(ulv, "versions") >= 1 && Str(ulv, "latestVersion").Length > 0, $"latest={Str(ulv, "latestVersion")} n={Len(ulv, "versions")} err={Str(ulv, "error")}");
            var testProfileDir = Path.Combine(profilesRoot, "test");
            Directory.CreateDirectory(Path.Combine(testProfileDir, "BepInEx", "config"));
            File.WriteAllText(Path.Combine(testProfileDir, "BepInEx", "config", "keep.cfg"), "garder = oui\n", new UTF8Encoding(false));
            var uli = await Call("unityLoaderInstall", new { action = "repair" });
            bool uliOk = Bool(uli, "ok") && Str(uli, "version").Length > 0 && Str(uli.GetProperty("status"), "status") == "ok"
                         && File.Exists(Path.Combine(testProfileDir, "BepInEx", "core", "BepInEx.Preloader.dll")) && File.Exists(Path.Combine(testProfileDir, "BepInEx", "core", "BepInEx.dll"))
                         && File.Exists(Path.Combine(fakeGame, "winhttp.dll")) && File.Exists(Path.Combine(testProfileDir, "BepInEx", "config", "keep.cfg"));
            Check(sb, ref errors, "unityLoaderInstall (reparer) : BepInExPack installe, injecte dans le jeu factice, config conservee", uliOk,
                Str(uli, "message") + " err=" + string.Join(" | ", uli.GetProperty("errors").EnumerateArray().Select(x => x.GetString())));
            File.Delete(Path.Combine(testProfileDir, "BepInEx", "core", "BepInEx.dll"));
            var ulsMissing = await Call("unityLoaderStatus");
            bool incompleteOk = Str(ulsMissing, "status") == "incomplete" && ulsMissing.GetProperty("missingFiles").EnumerateArray().Any(x => (x.GetString() ?? "").Contains("BepInEx.dll"));
            Check(sb, ref errors, "unityLoaderStatus : fichier coeur supprime -> incomplete + fichier manquant liste", incompleteOk, Str(ulsMissing, "message"));
            var uli2 = await Call("unityLoaderInstall", new { action = "repair" });
            Check(sb, ref errors, "unityLoaderInstall (reparer) : fichier manquant restaure, statut ok", Bool(uli2, "ok") && Str(uli2.GetProperty("status"), "status") == "ok", Str(uli2, "message"));
            var ulv2 = await Call("unityLoaderVersions");
            var ulVersions = ulv2.GetProperty("versions");
            if (Len(ulv2, "versions") >= 2)
            {
                string olderVer = ulVersions[ulVersions.GetArrayLength() - 1].GetString() ?? "";
                var ulOld = await Call("unityLoaderInstall", new { action = "update", version = olderVer });
                var ulv3 = await Call("unityLoaderVersions");
                bool updateProposed = Bool(ulOld, "ok") && Str(ulOld, "version") == olderVer && Str(ulOld.GetProperty("status"), "installedVersion") == olderVer && Bool(ulv3, "updateAvailable");
                var ulNew = await Call("unityLoaderInstall", new { action = "update" });
                var ulv4 = await Call("unityLoaderVersions");
                bool updated = Bool(ulNew, "ok") && Str(ulNew, "version") == Str(ulv2, "latestVersion") && Str(ulNew.GetProperty("status"), "status") == "ok" && !Bool(ulv4, "updateAvailable");
                Check(sb, ref errors, "unityLoaderInstall (update) : ancienne version -> MAJ proposee -> derniere version installee", updateProposed && updated,
                    $"ancienne={olderVer} proposee={updateProposed} okOld={Bool(ulOld, "ok")} vOld={Str(ulOld, "version")} instOld={Str(ulOld.GetProperty("status"), "installedVersion")} statusOld={Str(ulOld.GetProperty("status"), "status")} msgOld={Str(ulOld.GetProperty("status"), "message")} errOld={string.Join(" | ", ulOld.GetProperty("errors").EnumerateArray().Select(x => x.GetString()))} maj={Bool(ulv3, "updateAvailable")} derniere={Str(ulNew, "version")} aJour={!Bool(ulv4, "updateAvailable")}");
            }
            var ulf = await Call("unityLoaderStatus");
            Check(sb, ref errors, "unityLoaderStatus : etat final complet", Str(ulf, "status") == "ok" && Str(ulf, "installedVersion").Length > 0, $"v={Str(ulf, "installedVersion")} msg={Str(ulf, "message")}");

            // ---- 0.20.4 : verification du loader par variante reelle (BepInEx 5, BepInEx 6 Mono, BepInEx 6 IL2CPP) ----
            {
                var simRoot = Path.Combine(testRoot, "loader-variants");
                var simGameDir = Path.Combine(simRoot, "game");
                Directory.CreateDirectory(simGameDir);
                File.WriteAllText(Path.Combine(simGameDir, "Game.exe"), "dummy");
                GameConfig SimGame(string loaderId) => new() { Key = "sim-" + loaderId, Name = "Sim " + loaderId, Exe = Path.Combine(simGameDir, "Game.exe"), Loader = loaderId, ProfileRoot = Path.Combine(simRoot, "profiles") };

                string MakeVariantProfile(string name, string variant)
                {
                    var dir = Path.Combine(simRoot, "profiles", name);
                    Directory.CreateDirectory(dir);
                    void Put(string rel, string content = "stub")
                    {
                        var f = Path.Combine(dir, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                        File.WriteAllText(f, content);
                    }
                    if (variant == "be6-il2cpp")
                    {
                        Put("BepInEx\\core\\BepInEx.Core.dll");
                        Put("BepInEx\\core\\BepInEx.Preloader.Core.dll");
                        Put("BepInEx\\core\\BepInEx.Unity.IL2CPP.dll");
                        Put("dotnet\\coreclr.dll");
                        Put("dotnet\\hostpolicy.dll");
                        Put("winhttp.dll");
                        Put("doorstop_config.ini", "[General]\ntarget_assembly=BepInEx\\core\\BepInEx.Unity.IL2CPP.dll\n[Il2Cpp]\ncoreclr_path=dotnet\\coreclr.dll\ncorlib_dir=dotnet\n");
                    }
                    else if (variant == "be6-mono")
                    {
                        Put("BepInEx\\core\\BepInEx.Core.dll");
                        Put("BepInEx\\core\\BepInEx.Preloader.Core.dll");
                        Put("BepInEx\\core\\BepInEx.Unity.Mono.dll");
                        Put("BepInEx\\core\\BepInEx.Unity.Mono.Preloader.dll");
                        Put("winhttp.dll");
                        Put("doorstop_config.ini", "[General]\ntarget_assembly=BepInEx\\core\\BepInEx.Unity.Mono.Preloader.dll\n");
                    }
                    else if (variant == "be5")
                    {
                        Put("BepInEx\\core\\BepInEx.dll");
                        Put("BepInEx\\core\\BepInEx.Preloader.dll");
                        Put("winhttp.dll");
                        Put("doorstop_config.ini", "[General]\ntarget_assembly = BepInEx\\core\\BepInEx.Preloader.dll\n");
                    }
                    return dir;
                }
                void InjectToGame(string profileDir, string gameDir)
                {
                    foreach (var f in new[] { "winhttp.dll", "doorstop_config.ini" })
                        File.Copy(Path.Combine(profileDir, f), Path.Combine(gameDir, f), true);
                    foreach (var sub in new[] { "BepInEx", "dotnet" })
                    {
                        var src = Path.Combine(profileDir, sub);
                        if (!Directory.Exists(src)) continue;
                        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                        {
                            var dst = Path.Combine(gameDir, sub, Path.GetRelativePath(src, f));
                            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                            File.Copy(f, dst, true);
                        }
                    }
                }
                void ClearInjection(string gameDir)
                {
                    foreach (var f in new[] { "winhttp.dll", "doorstop_config.ini" })
                        try { File.Delete(Path.Combine(gameDir, f)); } catch { }
                    foreach (var d in new[] { "BepInEx", "dotnet" })
                        try { if (Directory.Exists(Path.Combine(gameDir, d))) Directory.Delete(Path.Combine(gameDir, d), true); } catch { }
                }

                var gIl2 = SimGame(Loaders.BepInExIL2CPP.Id);
                var p6i = MakeVariantProfile("be6il2cpp", "be6-il2cpp");
                InjectToGame(p6i, simGameDir);
                var st6i = UnityLoaders.Check(gIl2, "be6il2cpp", p6i);
                Check(sb, ref errors, "BepInEx 6 IL2CPP complet : statut ok, variante bepinex6-il2cpp, aucune exigence BepInEx 5",
                    st6i.Status == "ok" && st6i.Variant == UnityLoaders.VariantBepInEx6Il2Cpp && st6i.MissingFiles.Count == 0 && st6i.DoorstopMissing.Count == 0 && st6i.InvalidFiles.Count == 0,
                    $"status={st6i.Status} variant={st6i.Variant} missing={string.Join(",", st6i.MissingFiles)} msg={st6i.Message}");

                File.Delete(Path.Combine(p6i, "BepInEx", "core", "BepInEx.Core.dll"));
                var st6iMissing = UnityLoaders.Check(gIl2, "be6il2cpp", p6i);
                bool missingCoreOk = st6iMissing.Status == "incomplete"
                    && st6iMissing.MissingFiles.Any(f => f.EndsWith("BepInEx.Core.dll"))
                    && !st6iMissing.MissingFiles.Any(f => f.EndsWith("BepInEx.dll") || f.EndsWith("BepInEx.Preloader.dll"))
                    && !st6iMissing.Message.Contains("BepInEx.dll") && !st6iMissing.Message.Contains("BepInEx.Preloader.dll");
                Check(sb, ref errors, "BepInEx 6 IL2CPP : BepInEx.Core.dll supprime -> incomplete + nom exact, jamais BepInEx.dll/BepInEx.Preloader.dll", missingCoreOk, st6iMissing.Message);
                File.WriteAllText(Path.Combine(p6i, "BepInEx", "core", "BepInEx.Core.dll"), "stub");

                File.Delete(Path.Combine(p6i, "dotnet", "coreclr.dll"));
                var st6iNoClr = UnityLoaders.Check(gIl2, "be6il2cpp", p6i);
                Check(sb, ref errors, "BepInEx 6 IL2CPP : runtime dotnet\\coreclr.dll manquant -> incomplete cible",
                    st6iNoClr.Status == "incomplete" && st6iNoClr.MissingFiles.Any(f => f.Contains("dotnet\\coreclr.dll") || f.Contains("dotnet\\hostpolicy.dll")), st6iNoClr.Message);
                File.WriteAllText(Path.Combine(p6i, "dotnet", "coreclr.dll"), "stub");

                File.WriteAllText(Path.Combine(p6i, "doorstop_config.ini"), "[General]\ntarget_assembly=BepInEx\\core\\BepInEx.Preloader.dll\n");
                var st6iBadIni = UnityLoaders.Check(gIl2, "be6il2cpp", p6i);
                Check(sb, ref errors, "BepInEx 6 IL2CPP : doorstop_config.ini ciblant BepInEx 5 -> incomplete + invalidFiles",
                    st6iBadIni.Status == "incomplete" && st6iBadIni.InvalidFiles.Contains("doorstop_config.ini") && st6iBadIni.Variant == UnityLoaders.VariantBepInEx6Il2Cpp, st6iBadIni.Message);
                File.WriteAllText(Path.Combine(p6i, "doorstop_config.ini"), "[General]\ntarget_assembly=BepInEx\\core\\BepInEx.Unity.IL2CPP.dll\n[Il2Cpp]\ncoreclr_path=dotnet\\coreclr.dll\ncorlib_dir=dotnet\n");

                ClearInjection(simGameDir);
                var st6iNoInject = UnityLoaders.Check(gIl2, "be6il2cpp", p6i);
                bool hasLoader6i = LaunchCheck.HasLoader(p6i, Loaders.BepInExIL2CPP);
                Check(sb, ref errors, "BepInEx 6 IL2CPP : profil complet mais injection absente -> incomplete (doorstopMissing) et HasLoader non bloquant",
                    st6iNoInject.Status == "incomplete" && st6iNoInject.DoorstopMissing.Count > 0 && hasLoader6i,
                    $"status={st6iNoInject.Status} doorstop={string.Join(",", st6iNoInject.DoorstopMissing)} hasLoader={hasLoader6i}");
                var problemsNoInject = LaunchCheck.Problems(gIl2, p6i, false);
                Check(sb, ref errors, "BepInEx 6 IL2CPP : lancement non bloque par une injection absente (avertissement seulement)",
                    LaunchCheck.HasLoader(p6i, Loaders.BepInExIL2CPP) && !problemsNoInject.Any(p => p.Contains("absent ou incomplet")), string.Join(" | ", problemsNoInject));

                // EnsureDoorstop remplace un doorstop_config.ini jeu errone (cible BepInEx 5) par celui du profil.
                var simGame2 = Path.Combine(simRoot, "game2");
                Directory.CreateDirectory(simGame2);
                File.WriteAllText(Path.Combine(simGame2, "Game.exe"), "dummy");
                File.WriteAllText(Path.Combine(simGame2, "doorstop_config.ini"), "[General]\ntarget_assembly=BepInEx\\core\\BepInEx.Preloader.dll\n");
                File.WriteAllText(Path.Combine(simGame2, "winhttp.dll"), "ancien");
                var gIl2b = new GameConfig { Key = "sim-il2b", Name = "Sim IL2CPP 2", Exe = Path.Combine(simGame2, "Game.exe"), Loader = Loaders.BepInExIL2CPP.Id, ProfileRoot = Path.Combine(simRoot, "profiles") };
                bool inj = InjectionManager.EnsureDoorstop(gIl2b, p6i, Loaders.BepInExIL2CPP);
                var gameIniTarget = UnityLoaders.ReadDoorstopTarget(Path.Combine(simGame2, "doorstop_config.ini"));
                Check(sb, ref errors, "EnsureDoorstop : doorstop_config.ini jeu errone remplace par la cible BepInEx 6 IL2CPP du profil (sauvegarde) et runtime dotnet copie",
                    inj && gameIniTarget.EndsWith("BepInEx\\core\\BepInEx.Unity.IL2CPP.dll", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(Path.Combine(simGame2, "dotnet", "coreclr.dll")) && File.Exists(Path.Combine(simGame2, "dotnet", "hostpolicy.dll"))
                    && File.ReadAllText(Path.Combine(simGame2, "doorstop_config.ini")).Contains("BepInEx.Unity.IL2CPP.dll", StringComparison.Ordinal),
                    $"inj={inj} cible={gameIniTarget}");
                var st6iInjected = UnityLoaders.Check(gIl2b, "be6il2cpp", p6i);
                Check(sb, ref errors, "BepInEx 6 IL2CPP apres EnsureDoorstop : statut ok", st6iInjected.Status == "ok", st6iInjected.Message);

                // BepInEx 6 Mono dans un layout Mono
                var gMono = SimGame(Loaders.BepInExMono.Id);
                var p6m = MakeVariantProfile("be6mono", "be6-mono");
                InjectToGame(p6m, simGameDir);
                var st6m = UnityLoaders.Check(gMono, "be6mono", p6m);
                Check(sb, ref errors, "BepInEx 6 Mono : statut ok, variante bepinex6-mono, aucun faux fichier BepInEx 5 exige",
                    st6m.Status == "ok" && st6m.Variant == UnityLoaders.VariantBepInEx6Mono && st6m.MissingFiles.Count == 0 && st6m.InvalidFiles.Count == 0, $"{st6m.Status} {st6m.Variant} {st6m.Message}");
                // Suppression d'un fichier coeur Mono 6 -> incomplete cible
                File.Delete(Path.Combine(p6m, "BepInEx", "core", "BepInEx.Unity.Mono.dll"));
                var st6mMissing = UnityLoaders.Check(gMono, "be6mono", p6m);
                Check(sb, ref errors, "BepInEx 6 Mono : BepInEx.Unity.Mono.dll supprime -> incomplete (pas BepInEx.dll)",
                    st6mMissing.Status == "incomplete" && st6mMissing.MissingFiles.Any(f => f.EndsWith("BepInEx.Unity.Mono.dll")) && !st6mMissing.Message.Contains("BepInEx.Preloader.dll") && !st6mMissing.Message.Contains("BepInEx.dll"), st6mMissing.Message);
                File.WriteAllText(Path.Combine(p6m, "BepInEx", "core", "BepInEx.Unity.Mono.dll"), "stub");

                // BepInEx 5 Mono
                var p5 = MakeVariantProfile("be5", "be5");
                ClearInjection(simGameDir);
                InjectToGame(p5, simGameDir);
                var st5 = UnityLoaders.Check(gMono, "be5", p5);
                Check(sb, ref errors, "BepInEx 5 Mono : statut ok, variante bepinex5-mono", st5.Status == "ok" && st5.Variant == UnityLoaders.VariantBepInEx5Mono, $"{st5.Status} {st5.Variant} {st5.Message}");

                // Mauvais loader : BepInEx 5 dans un layout IL2CPP, BepInEx 6 Mono dans un layout IL2CPP
                var st5InIl2 = UnityLoaders.Check(gIl2, "be5", p5);
                var st6mInIl2 = UnityLoaders.Check(gIl2, "be6mono", p6m);
                Check(sb, ref errors, "Mauvais loader : BepInEx 5 ou BepInEx 6 Mono dans un jeu IL2CPP -> mismatch",
                    st5InIl2.Status == "mismatch" && st6mInIl2.Status == "mismatch", $"{st5InIl2.Status} / {st6mInIl2.Status}");
                var st5InMono = UnityLoaders.Check(gMono, "be5", p5);
                Check(sb, ref errors, "BepInEx 5 Mono accepte dans un layout BepInEx Mono", st5InMono.Status == "ok", st5InMono.Message);

                // BepInEx 6 IL2CPP sans DLL specifique : variante coeur partiel -> incomplete cible
                var p6partial = MakeVariantProfile("be6partiel", "be6-il2cpp");
                File.Delete(Path.Combine(p6partial, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll"));
                var st6partial = UnityLoaders.Check(gIl2, "be6partiel", p6partial);
                Check(sb, ref errors, "BepInEx 6 IL2CPP sans BepInEx.Unity.IL2CPP.dll : incomplete cible (variante coeur)",
                    st6partial.Status == "incomplete" && st6partial.MissingFiles.Any(f => f.EndsWith("BepInEx.Unity.IL2CPP.dll")) && !st6partial.Message.Contains("BepInEx.Preloader.dll"), st6partial.Message);
                Check(sb, ref errors, "HasLoader refuse un profil BepInEx 6 IL2CPP incomplet", !LaunchCheck.HasLoader(p6partial, Loaders.BepInExIL2CPP));
            }

            // ---- 0.20.4 : gestionnaire de fichiers du module Mods locaux ----
            {
                var lfRoot = Path.Combine(testProfileDir, "BepInEx", "plugins");
                Directory.CreateDirectory(lfRoot);

                var lfList0 = await Call("localFilesList");
                Check(sb, ref errors, "localFilesList : racine BepInEx\\plugins du profil actif, entrees exposees",
                    Bool(lfList0, "ok") && Bool(lfList0, "exists") && Str(lfList0, "root") == "BepInEx\\plugins" && Str(lfList0, "profile") == "test",
                    $"root={Str(lfList0, "root")} ok={Bool(lfList0, "ok")}");

                var mk = await Call("localFilesMkdir", new { parent = "", name = "MonDossier", conflict = "" });
                Check(sb, ref errors, "localFilesMkdir : dossier cree dans la racine", Bool(mk, "ok") && Directory.Exists(Path.Combine(lfRoot, "MonDossier")), Str(mk, "message"));
                var mkAgain = await Call("localFilesMkdir", new { parent = "", name = "MonDossier", conflict = "" });
                Check(sb, ref errors, "localFilesMkdir : doublon -> conflit sans ecrasement", Bool(mkAgain, "conflict") && Str(mkAgain, "conflictPath") == "MonDossier" && !Bool(mkAgain, "ok"), Str(mkAgain, "message"));
                var mkKeep = await Call("localFilesMkdir", new { parent = "", name = "MonDossier", conflict = "keepBoth" });
                Check(sb, ref errors, "localFilesMkdir : keepBoth -> « MonDossier (2) »",
                    Bool(mkKeep, "ok") && Str(mkKeep, "path") == "MonDossier (2)" && Directory.Exists(Path.Combine(lfRoot, "MonDossier (2)")), Str(mkKeep, "path"));

                var evilNames = new[] { "../evade", "..\\evade", "a/b", "a\\b", "CON", "NUL.txt", "COM1", "LPT9", "a:b", "nom.", "nom ", "x*y", "x?y", "a\u0001b", new string('a', 130) };
                var acceptedEvil = new List<string>();
                foreach (var nm in evilNames)
                {
                    var r = await Call("localFilesMkdir", new { parent = "", name = nm, conflict = "keepBoth" });
                    if (Bool(r, "ok")) acceptedEvil.Add(nm);
                }
                Check(sb, ref errors, "localFiles : noms interdits, reserves Windows, caracteres speciaux et trop longs refuses", acceptedEvil.Count == 0, string.Join(" | ", acceptedEvil));

                var badPaths = new[] { "../outside", "..\\outside", "C:\\Windows", "\\\\serveur\\partage", "/etc", "MonDossier/../../x", "a//b", "MonDossier\\..\\..\\x", "\\\\?\\C:\\Windows" };
                var acceptedBadPaths = new List<string>();
                foreach (var bp in badPaths)
                {
                    var r = await Call("localFilesRename", new { path = bp, newName = "x", conflict = "replace" });
                    if (Bool(r, "ok") || Str(r, "message").Length == 0) acceptedBadPaths.Add(bp);
                }
                Check(sb, ref errors, "localFiles : chemins .., absolus, UNC, lecteurs et prefixes refuses (jamais hors racine)", acceptedBadPaths.Count == 0, string.Join(" | ", acceptedBadPaths));
                Check(sb, ref errors, "localFiles : aucun dossier cree hors de la racine", !Directory.Exists(Path.Combine(testProfileDir, "BepInEx", "outside")) && !Directory.Exists(Path.Combine(testRoot, "outside")));

                // Jonction Windows (mklink /J, sans privileges admin) : signalee isLink, non traversee, operations refusees.
                var junction = Path.Combine(lfRoot, "LienTest");
                var junctionTarget = Path.Combine(testRoot, "cible-jonction");
                Directory.CreateDirectory(junctionTarget);
                File.WriteAllText(Path.Combine(junctionTarget, "secret-jonction.txt"), "ne pas lister");
                bool junctionMade = false;
                try
                {
                    var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{junctionTarget}\"")
                    { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(5000);
                    junctionMade = Directory.Exists(junction);
                }
                catch { junctionMade = false; }
                if (junctionMade)
                {
                    var listLink = await Call("localFilesList");
                    var entriesLink = listLink.GetProperty("entries").EnumerateArray().ToList();
                    bool listedAsLink = entriesLink.Any(e => Str(e, "name") == "LienTest" && Bool(e, "isLink"));
                    bool traversed = entriesLink.Any(e => Str(e, "path").StartsWith("LienTest\\", StringComparison.OrdinalIgnoreCase));
                    var rLink = await Call("localFilesRename", new { path = "LienTest", newName = "LienTest2", conflict = "replace" });
                    var rLinkChild = await Call("localFilesRename", new { path = "LienTest\\secret-jonction.txt", newName = "x.txt", conflict = "replace" });
                    Check(sb, ref errors, "localFiles : jonction signalee isLink, contenu non traverse, renommage/suppression refuses",
                        listedAsLink && !traversed && !Bool(rLink, "ok") && !Bool(rLinkChild, "ok") && Directory.Exists(junction) && File.Exists(Path.Combine(junctionTarget, "secret-jonction.txt")),
                        $"link={listedAsLink} traverse={traversed} msg={Str(rLink, "message")} / {Str(rLinkChild, "message")}");
                    try { Directory.Delete(junction); } catch { }
                }
                else sb.AppendLine("  (jonction non testee : mklink /J indisponible)");

                // Ajout DLL puis operations de fichiers
                var dllSrc = Path.Combine(testRoot, "ModMaison.dll");
                File.WriteAllText(dllSrc, "stub-dll-content");
                var impDll = await Call("importLocalPath", new { path = dllSrc });
                Check(sb, ref errors, "importLocalPath DLL : mod local importe dans BepInEx\\plugins\\ModMaison\\ModMaison.dll",
                    Len(impDll, "imported") == 1 && IsNull(impDll, "error") && File.Exists(Path.Combine(lfRoot, "ModMaison", "ModMaison.dll")), Str(impDll, "error"));
                var listDll = await Call("localFilesList");
                bool listedDll = listDll.GetProperty("entries").EnumerateArray().Any(e => Str(e, "path") == "ModMaison\\ModMaison.dll" && Bool(e, "isDir") == false && Str(e, "kind") == "dll" && !Bool(e, "disabled"));
                Check(sb, ref errors, "localFilesList : DLL importee listee (chemin relatif, type, etat actif)", listedDll);

                // Copie interne + suffixes (2), (3)...
                var cp1 = await Call("localFilesCopy", new { paths = new[] { "ModMaison\\ModMaison.dll" }, dest = "MonDossier", conflict = "" });
                var cp2 = await Call("localFilesCopy", new { paths = new[] { "ModMaison\\ModMaison.dll" }, dest = "MonDossier", conflict = "keepBoth" });
                var cpConflict = await Call("localFilesCopy", new { paths = new[] { "ModMaison\\ModMaison.dll" }, dest = "MonDossier", conflict = "" });
                Check(sb, ref errors, "localFilesCopy : copie, keepBoth -> « ModMaison (2).dll », doublon -> conflit sans ecrasement",
                    Bool(cp1, "ok") && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison.dll"))
                    && Bool(cp2, "ok") && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison (2).dll"))
                    && Bool(cpConflict, "conflict") && Str(cpConflict, "conflictPath") == "MonDossier\\ModMaison.dll" && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison.dll")),
                    $"{Str(cp1, "message")} | {Str(cp2, "message")} | {Str(cpConflict, "message")}");

                // Renommage : conflit Annuler -> rien; keepBoth -> (3); replace -> remplace explicitement
                var rnConflict = await Call("localFilesRename", new { path = "MonDossier\\ModMaison (2).dll", newName = "ModMaison.dll", conflict = "" });
                bool rnNoChange = Bool(rnConflict, "conflict") && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison (2).dll")) && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison.dll"));
                var rnKeep = await Call("localFilesRename", new { path = "MonDossier\\ModMaison (2).dll", newName = "ModMaison.dll", conflict = "keepBoth" });
                bool rnKeepOk = Bool(rnKeep, "ok") && Str(rnKeep, "path") == "MonDossier\\ModMaison (3).dll" && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison (3).dll"));
                var rnReplace = await Call("localFilesRename", new { path = "MonDossier\\ModMaison (3).dll", newName = "ModMaison.dll", conflict = "replace" });
                bool rnReplaceOk = Bool(rnReplace, "ok") && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison.dll")) && !File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison (3).dll"));
                Check(sb, ref errors, "localFilesRename : conflit (Annuler/Conserver les deux/Remplacer) sans ecrasement silencieux", rnNoChange && rnKeepOk && rnReplaceOk,
                    $"{Str(rnConflict, "message")} | {Str(rnKeep, "path")} | {Str(rnReplace, "message")}");

                // Deplacement, deplacement dans lui-meme refuse
                var mkSub = await Call("localFilesMkdir", new { parent = "MonDossier (2)", name = "Sous", conflict = "" });
                var mv = await Call("localFilesMove", new { paths = new[] { "MonDossier\\ModMaison.dll" }, dest = "MonDossier (2)", conflict = "" });
                var mvSame = await Call("localFilesMove", new { paths = new[] { "MonDossier (2)\\ModMaison.dll" }, dest = "MonDossier (2)", conflict = "" });
                var mvIntoItself = await Call("localFilesMove", new { paths = new[] { "MonDossier (2)" }, dest = "MonDossier (2)\\Sous", conflict = "keepBoth" });
                Check(sb, ref errors, "localFilesMove : deplacement, meme dossier sans effet, dossier dans lui-meme refuse",
                    Bool(mkSub, "ok") && Bool(mv, "ok") && File.Exists(Path.Combine(lfRoot, "MonDossier (2)", "ModMaison.dll")) && !File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison.dll"))
                    && Bool(mvSame, "ok") && Int(mvSame, "affected") == 0 && !Bool(mvIntoItself, "ok")
                    , $"{Str(mv, "message")} | {Str(mvSame, "message")} | {Str(mvIntoItself, "message")}");

                // Activer / desactiver un fichier et un dossier
                var dis = await Call("localFilesSetEnabled", new { paths = new[] { "MonDossier (2)\\ModMaison.dll" }, enabled = false, conflict = "" });
                bool disOk = Bool(dis, "ok") && File.Exists(Path.Combine(lfRoot, "MonDossier (2)", "ModMaison.dll.disabled")) && !File.Exists(Path.Combine(lfRoot, "MonDossier (2)", "ModMaison.dll"));
                var listDis = await Call("localFilesList");
                bool disListed = listDis.GetProperty("entries").EnumerateArray().Any(e => Str(e, "path") == "MonDossier (2)\\ModMaison.dll.disabled" && Bool(e, "disabled"));
                var ena = await Call("localFilesSetEnabled", new { paths = new[] { "MonDossier (2)\\ModMaison.dll.disabled" }, enabled = true, conflict = "" });
                bool enaOk = Bool(ena, "ok") && File.Exists(Path.Combine(lfRoot, "MonDossier (2)", "ModMaison.dll")) && !File.Exists(Path.Combine(lfRoot, "MonDossier (2)", "ModMaison.dll.disabled"));
                Check(sb, ref errors, "localFilesSetEnabled fichier : desactiver -> .dll.disabled (liste disabled), activer -> .dll", disOk && disListed && enaOk, $"{Str(dis, "message")} | {Str(ena, "message")}");

                var disDir = await Call("localFilesSetEnabled", new { paths = new[] { "ModMaison" }, enabled = false, conflict = "" });
                bool disDirOk = Bool(disDir, "ok") && File.Exists(Path.Combine(lfRoot, "ModMaison", "ModMaison.dll.disabled")) && Int(disDir, "affected") == 1;
                var enaDir = await Call("localFilesSetEnabled", new { paths = new[] { "ModMaison" }, enabled = true, conflict = "" });
                bool enaDirOk = Bool(enaDir, "ok") && File.Exists(Path.Combine(lfRoot, "ModMaison", "ModMaison.dll"));
                Check(sb, ref errors, "localFilesSetEnabled dossier : .dll internes renommes .dll.disabled puis restaures", disDirOk && enaDirOk, $"{Str(disDir, "message")} | {Str(enaDir, "message")}");

                // Conflit a l'activation : un fichier actif du meme nom existe -> conflit sans ecrasement silencieux
                var cp3 = await Call("localFilesCopy", new { paths = new[] { "ModMaison\\ModMaison.dll" }, dest = "MonDossier", conflict = "" });
                var cp4 = await Call("localFilesCopy", new { paths = new[] { "MonDossier\\ModMaison.dll" }, dest = "MonDossier", conflict = "keepBoth" });
                var dis2 = await Call("localFilesSetEnabled", new { paths = new[] { "MonDossier\\ModMaison (2).dll" }, enabled = false, conflict = "" });
                var cp5 = await Call("localFilesCopy", new { paths = new[] { "MonDossier\\ModMaison.dll" }, dest = "MonDossier", conflict = "keepBoth" });
                var enaConflict = await Call("localFilesSetEnabled", new { paths = new[] { "MonDossier\\ModMaison (2).dll.disabled" }, enabled = true, conflict = "" });
                bool enaConflictOk = Bool(cp3, "ok") && Bool(cp4, "ok") && Bool(dis2, "ok") && Bool(cp5, "ok") && Bool(enaConflict, "conflict")
                    && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison (2).dll.disabled")) && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison (2).dll"))
                    && File.Exists(Path.Combine(lfRoot, "MonDossier", "ModMaison.dll"));
                Check(sb, ref errors, "localFilesSetEnabled : conflit d'activation sans ecrasement silencieux", enaConflictOk, $"{Str(enaConflict, "message")}");

                // Copie vers soi-meme : conflit, jamais de remplacement de soi-meme
                var cpSelf = await Call("localFilesCopy", new { paths = new[] { "ModMaison\\ModMaison.dll" }, dest = "ModMaison", conflict = "replace" });
                Check(sb, ref errors, "localFilesCopy : copier un fichier sur lui-meme avec replace -> refuse sans perte",
                    !Bool(cpSelf, "ok") && File.Exists(Path.Combine(lfRoot, "ModMaison", "ModMaison.dll")), Str(cpSelf, "message"));

                // Reveal : dossier confine, chemin hors racine refuse et aucun appel hote
                host.LastOpenedFolder = null;
                await Call("localFilesReveal", new { path = "MonDossier" });
                bool revealOk = host.LastOpenedFolder == Path.Combine(lfRoot, "MonDossier");
                host.LastOpenedFolder = null;
                var revealBad = await CallError("localFilesReveal", new { path = "..\\..\\.." });
                bool revealBadOk = revealBad.Length > 0 && host.LastOpenedFolder == null;
                Check(sb, ref errors, "localFilesReveal : ouvre le dossier dans l'Explorateur, refuse tout chemin hors racine", revealOk && revealBadOk, $"folder={host.LastOpenedFolder} bad={revealBad}");

                // Import 7z et RAR (fixtures minuscules embarquees) + JAR Minecraft + EXE jamais lance
                var fx7z = Path.Combine(testRoot, "Fixture7z.7z");
                File.WriteAllBytes(fx7z, Convert.FromBase64String("N3q8ryccAAR2B+w2nwAAAAAAAAAiAAAAAAAAAJq+ZhwBABdraXdpLW54bS1maXh0dXJlLXBheWxvYWQAAACBMweuD8/Hr2gP6+qcvzY9/nXb5igBE5gAiblUDHyEIDg/3VMCY3W/YMnPcbmGUOaZ3dTlGXFHc25/KZBJGKMsuAcHSfhIuisClX8bh+TQ4hAjMNuJU19b+oVDpyeY9FNV2Ve5Nl1pjJT4bbtEZmP2Bmi4aFjm3LTBUESR9X2WSQAXBhwBCYCDAAcLAQABIwMBAQVdABAAAAyA0goB4R8RugAA"));
                var fxRar = Path.Combine(testRoot, "FixtureRar.rar");
                File.WriteAllBytes(fxRar, Convert.FromBase64String("UmFyIRoHAQAzkrXlCgEFBgAFAQGAgAAEpf0IOgIDC5gABJgAIJ60cpuAAAAeQmVwSW5FeC9wbHVnaW5zL054bUZpeHR1cmUuZGxsCgMCNRP7EAGa3QFraXdpLW54bS1maXh0dXJlLXBheWxvYWQ7kbv8JQIDCwABABCAAAAPQmVwSW5FeC9wbHVnaW5zCgMCNRP7EAGa3QF5IVdgHQIDCwABABCAAAAHQmVwSW5FeAoDAqA5+hABmt0BHXdWUQMFBAA="));
                var imp7z = await Call("importLocalPath", new { path = fx7z });
                var impRar = await Call("importLocalPath", new { path = fxRar });
                Check(sb, ref errors, "import local 7z et RAR : archives extraites dans BepInEx\\plugins du profil",
                    Len(imp7z, "imported") == 1 && IsNull(imp7z, "error") && Len(impRar, "imported") == 1 && IsNull(impRar, "error") && File.Exists(Path.Combine(lfRoot, "NxmFixture.dll")),
                    $"7z={Str(imp7z, "error")} rar={Str(impRar, "error")}");

                var exePath = Path.Combine(testRoot, "EvilInstaller.exe");
                File.WriteAllBytes(exePath, Encoding.ASCII.GetBytes("MZfake"));
                var impExe = await Call("importLocalPath", new { path = exePath });
                string impExeErr = Str(impExe, "error");
                var dropExeErr = await CallError("importDropped", new { name = "EvilInstaller.exe", dataBase64 = Convert.ToBase64String(Encoding.ASCII.GetBytes("MZfake")) });
                bool exeRefused = Len(impExe, "imported") == 0 && impExeErr.Contains("exécutables") && impExeErr.Contains("jamais") && dropExeErr.Contains("exécutables") && dropExeErr.Contains("jamais");
                Check(sb, ref errors, "EXE : jamais lance ni importe (fichier ou glisser-deposer), message clair", exeRefused, $"imp={impExeErr} drop={dropExeErr}");

                var dllB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("stub-dropped"));
                var drop7z = await Call("importDropped", new { name = "ModDepose.7z", dataBase64 = Convert.ToBase64String(File.ReadAllBytes(fx7z)) });
                var dropDir = await Call("importDroppedFolder", new { name = "DossierDepose", files = new[] { new { path = "sous\\DllDeposee.dll", dataBase64 = dllB64 } } });
                bool dropOk = Len(drop7z, "imported") == 1 && IsNull(drop7z, "error") && Len(dropDir, "imported") == 1 && File.Exists(Path.Combine(lfRoot, "DossierDepose", "sous", "DllDeposee.dll"));
                Check(sb, ref errors, "glisser-deposer : archive 7z et dossier (structure conservee) importes comme mods locaux", dropOk, $"{Str(drop7z, "error")} | {Str(dropDir, "error")}");
                var dropFolderTraversal = await CallError("importDroppedFolder", new { name = "DossierEvil", files = new[] { new { path = "..\\evade.dll", dataBase64 = dllB64 } } });
                Check(sb, ref errors, "glisser-deposer dossier : chemin .. refuse", dropFolderTraversal.Contains("refusé"), dropFolderTraversal);

                var jarSrc = Path.Combine(testRoot, "ModJar.jar");
                File.WriteAllText(jarSrc, "stub-jar");
                var impJarNonMc = await Call("importLocalPath", new { path = jarSrc });
                Check(sb, ref errors, "import local .jar refuse hors Minecraft", Len(impJarNonMc, "imported") == 0 && Str(impJarNonMc, "error").Length > 0, Str(impJarNonMc, "error"));

                // Fichier verrouille : message clair, original intact
                var lockFile = Path.Combine(lfRoot, "MonDossier", "Verrou.dll");
                File.Copy(dllSrc, lockFile, true);
                using (var fsLock = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var rl = await Call("localFilesRename", new { path = "MonDossier\\Verrou.dll", newName = "Verrou2.dll", conflict = "" });
                    var dl = await Call("localFilesDelete", new { paths = new[] { "MonDossier\\Verrou.dll" } });
                    string rnMsg = Str(rl, "message"), dlMsg = Str(dl, "message");
                    Check(sb, ref errors, "fichier verrouille : renommage et suppression refuses avec message clair (jeu en cours), fichier intact",
                        !Bool(rl, "ok") && rnMsg.Contains("verrouillé") && !Bool(dl, "ok") && (dlMsg.Contains("verrouillé") || dlMsg.Contains("jeu en cours")) && File.Exists(lockFile),
                        $"rename={rnMsg} delete={dlMsg} exists={File.Exists(lockFile)}");
                }

                // Ajout via dialogue hote (multi-selection simulee) + validation du mode
                host.NextModFiles = new[] { fx7z };
                var pickAdd = await Call("localFilesPickAdd", new { mode = "files" });
                host.NextModFiles = Array.Empty<string>();
                var badMode = await CallError("localFilesPickAdd", new { mode = "exe" });
                Check(sb, ref errors, "localFilesPickAdd : ajout de fichiers via l'hote (multi-selection) + mode invalide refuse",
                    Len(pickAdd, "imported") == 1 && IsNull(pickAdd, "error") && badMode.Contains("invalide"), $"{Str(pickAdd, "error")} | {badMode}");

                // Suppression vers la Corbeille Windows
                var trashFile = Path.Combine(lfRoot, "MonDossier", "VersCorbeille.dll");
                File.Copy(dllSrc, trashFile, true);
                var delOne = await Call("localFilesDelete", new { paths = new[] { "MonDossier\\VersCorbeille.dll" } });
                var trashDir = Path.Combine(lfRoot, "DossierCorbeille");
                Directory.CreateDirectory(trashDir);
                File.WriteAllText(Path.Combine(trashDir, "x.txt"), "x");
                var delDir = await Call("localFilesDelete", new { paths = new[] { "DossierCorbeille" } });
                Check(sb, ref errors, "localFilesDelete : fichier et dossier envoyes a la Corbeille Windows (disparus de la racine)",
                    Bool(delOne, "ok") && !File.Exists(trashFile) && Bool(delDir, "ok") && !Directory.Exists(trashDir), $"{Str(delOne, "message")} | {Str(delDir, "message")}");

                // Nouvelles commandes hors module Web (second WebView2 sans pont) et hors commandes web
                var isWebMethod = typeof(AppBridge).GetMethod("IsWebCommand", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                bool lfNotWeb = isWebMethod != null && !(bool)(isWebMethod.Invoke(null, new object[] { "localFilesList" }) ?? true)
                    && !(bool)(isWebMethod.Invoke(null, new object[] { "localFilesDelete" }) ?? true);
                Check(sb, ref errors, "localFiles* : commandes du pont principal uniquement, absentes des commandes du module Web", lfNotWeb);
            }

            // Reglages + erreurs
            var stSet = await Call("saveSettings", new { autoScan = false, autoCheckUpdates = true });
            bool setOk = !Bool(stSet.GetProperty("settings"), "autoScan") && Bool(stSet.GetProperty("settings"), "autoCheckUpdates");
            Check(sb, ref errors, "saveSettings autoScan=false + autoCheckUpdates=true", setOk);
            stSet = await Call("saveSettings", new { autoScan = true, autoCheckUpdates = false });
            bool setOff = Bool(stSet.GetProperty("settings"), "autoScan") && !Bool(stSet.GetProperty("settings"), "autoCheckUpdates");
            Check(sb, ref errors, "saveSettings autoScan=true + autoCheckUpdates=false", setOff);
            var errCmd = await CallError("commande-inconnue");
            Check(sb, ref errors, "commande inconnue -> erreur propre", errCmd.Length > 0, errCmd);

            // ---- Tache 7a : OpenUrl http/https uniquement, OpenFolder dossiers existants uniquement ----
            {
                host.LastOpenedUrl = null;
                var badUrls = new[] { @"C:\Windows\System32\calc.exe", "file:///", @"\\serveur\partage\calc.exe", "file://serveur/partage/calc.exe" };
                var badUrlAccepted = new List<string>();
                foreach (var bu in badUrls)
                {
                    var errUrl = await CallError("openUrl", new { url = bu });
                    if (errUrl.Length == 0 || !errUrl.Contains("refus") || host.LastOpenedUrl != null) badUrlAccepted.Add(bu + " => " + errUrl);
                }
                Check(sb, ref errors, "openUrl refuse chemin local, file:///, chemin UNC et file:// serveur (aucun appel a l'hote)", badUrlAccepted.Count == 0, string.Join(" | ", badUrlAccepted));
                await Call("openUrl", new { url = "https://thunderstore.io/" });
                Check(sb, ref errors, "openUrl accepte https et transmet a l'hote", host.LastOpenedUrl == "https://thunderstore.io/", host.LastOpenedUrl ?? "");

                bool exeRefusedAsFolder = !BridgeSecurity.IsSafeFolderPath(fakeExe) && !BridgeSecurity.IsSafeFolderPath(@"C:\Windows\System32\calc.exe");
                bool dirAcceptedAsFolder = BridgeSecurity.IsSafeFolderPath(fakeGame);
                host.LastOpenedFolder = null;
                await Call("openGameFolder", new { key = "bridge-test" });
                bool bridgeFolderOk = host.LastOpenedFolder == fakeGame && !BridgeSecurity.IsSafeFolderPath(fakeExe);
                await Call("openDataFolder");
                bool dataFolderOk = host.LastOpenedFolder == AppPaths.Root;
                Check(sb, ref errors, "openFolder refuse un .exe (fichier) et n'accepte que des dossiers existants", exeRefusedAsFolder && dirAcceptedAsFolder && bridgeFolderOk && dataFolderOk,
                    $"refusExe={exeRefusedAsFolder} dossier={dirAcceptedAsFolder} jeu={host.LastOpenedFolder} data={dataFolderOk}");
            }

            // ---- Tache Nexus : client simule, sans reseau ----
            {
                HttpResponseMessage NResp(string json, HttpStatusCode code = HttpStatusCode.OK, Action<HttpResponseMessage>? headers = null)
                {
                    var r = new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                    headers?.Invoke(r);
                    return r;
                }
                var nxGame = new GameConfig { Key = "bridge-test", Name = "Skyrim test", NexusGameDomain = "skyrimspecialedition" };
                const string searchJson = """{"data":{"mods":[{"id":"7318624273618","game_scoped_id":"12604","game":{"id":"1704","domain_name":"skyrimspecialedition","name":"Skyrim Special Edition"},"name":"Test Mod","summary":"Resume Nexus","version":"1.2","author":{"id":"42","name":"Auteur Nexus"},"category":{"id":"7","name":"Gameplay"},"thumbnail_url":"https://staticdelivery.nexusmods.com/mods/1/images/a.jpg","downloads":42,"unique_downloads":30,"file_size_kilobytes":12,"created_at":"2026-01-02T03:04:05Z","updated_at":"2026-02-03T04:05:06Z","adult":false,"supports_vortex":true}]},"meta":{"type":"cursor","page_size":50,"next_cursor":null,"total_count":1}}""";
                const string modDetailJson = """{"data":{"id":"7318624273618","game_scoped_id":"12604","game_id":"1704","name":"Test Mod","description":"[b]Gras[/b] [url=https://example.com/page]lien[/url] [url=javascript:alert(1)]bad[/url] [img]https://staticdelivery.nexusmods.com/mods/1/images/a.jpg[/img] [img]https://evil.example/x.jpg[/img] <script>alert(1)</script>","version":"1.2","author":"Auteur Nexus","adult_content":false,"uploader":{"id":"42","name":"Auteur Nexus"},"category":{"id":"7","name":"Gameplay"},"stats":{"downloads":42,"unique_downloads":30,"views":100,"endorsements":5},"tags":[],"primary_image":{"url":"https://staticdelivery.nexusmods.com/mods/1/images/a.jpg"},"gallery_images":[{"url":"https://evil.example/gal.jpg","caption":"evil"},{"url":"https://staticdelivery.nexusmods.com/mods/1/images/b.jpg","caption":"bonne"}],"main_file_version":{"id":"vid-555","game_scoped_id":"555","is_primary":true,"supports_mod_managers":true,"count":1}}}""";
                const string version555Json = """{"data":{"id":"vid-555","file":{"id":"777","name":"testmod-1.2.zip"},"position":"1","game_scoped_id":"555","name":"Test Mod 1.2","version":"1.2","category":"main","uploaded_at":"2026-02-03T04:05:06Z","manifest_url":null,"is_primary":true,"supports_mod_managers":true,"security_scan_status":"cleared","size_in_bytes":1234}}""";
                const string versionsJson = """{"data":{"versions":[{"id":"vid-555","file":{"id":"777","name":"testmod-1.2.zip"},"position":"1","game_scoped_id":"555","name":"Test Mod 1.2","version":"1.2","category":"main","uploaded_at":"2026-02-03T04:05:06Z","manifest_url":null,"supports_mod_managers":true,"security_scan_status":"cleared","size_in_bytes":1234,"stats":{},"description":"ok"},{"id":"vid-556","file":{"id":"777","name":"testmod-1.1.zip"},"position":"2","game_scoped_id":"556","name":"Test Mod 1.1","version":"1.1","category":"old_version","uploaded_at":"2026-01-01T00:00:00Z","manifest_url":null,"supports_mod_managers":true,"security_scan_status":"quarantined","size_in_bytes":1000,"stats":{},"description":"bad"}]}}""";
                const string filesJson = """{"data":{"mod_files":[{"id":"777","name":"testmod-1.2.zip","is_active":true,"versions_count":1}]}}""";
                const string linkJson = """{"data":{"links":[{"name":"CDN","short_name":"cdn","url":"https://files.nexus-cdn.com/signed/testmod-1.2.zip"}],"expires_at":"2026-12-31T23:00:00Z"}}""";
                const string gamesGqlJson = """{"data":{"games":{"totalCount":1,"nodes":[{"id":"1704","domainName":"skyrimspecialedition","name":"Skyrim Special Edition"}]}}}""";

                var seen = new List<(string Method, string Url, string? Key, string? AppName, string? AppVersion, string? Ua, string? Body)>();
                Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sender = async (req, ct) =>
                {
                    var path = req.RequestUri!.AbsolutePath;
                    string? body = req.Content != null ? await req.Content.ReadAsStringAsync(ct) : null;
                    string? H(string n) => req.Headers.TryGetValues(n, out var vals) ? vals.FirstOrDefault() : null;
                    seen.Add((req.Method.Method, req.RequestUri.ToString(), H("apikey"), H("Application-Name"), H("Application-Version"), H("User-Agent"), body));
                    if (path == "/v3/content-settings") return NResp("""{"data":{"adult":false}}""");
                    if (path == "/v3/games/skyrimspecialedition/trending-mods") return NResp("""{"data":{"mods":[{"name":"Test Mod","mod_page_url":"https://www.nexusmods.com/skyrimspecialedition/mods/12604"}]}}""");
                    if (path == "/v3/mods/search") return NResp(searchJson);
                    if (path == "/v3/games/skyrimspecialedition/mods/12604") return NResp(modDetailJson);
                    if (path == "/v3/games/skyrimspecialedition/mod-file-versions/555") return NResp(version555Json);
                    if (path == "/v3/mod-files/777/versions") return NResp(versionsJson);
                    if (path == "/v3/mods/7318624273618/files") return NResp(filesJson);
                    if (path == "/v3/games/skyrimspecialedition/mod-file-versions/555/download-link") return NResp(linkJson);
                    if (path == "/v2/graphql") return NResp(gamesGqlJson);
                    return NResp("""{"title":"Not Found","detail":"absent"}""", HttpStatusCode.NotFound);
                };
                var delays = new List<TimeSpan>();
                var nx = new NexusSource(sender, () => "cle-simulee", (ts, _) => { delays.Add(ts); return Task.CompletedTask; });

                // Parsing nxm://
                var nxValid = NexusNxmLink.TryParse("nxm://SkyrimSpecialEdition/mods/12604/files/555?key=abc%2B123&expires=4102444800&user_id=42", out var nxLink, out var nxErr);
                bool nxLinkOk = nxValid && nxLink != null && nxLink.GameDomain == "skyrimspecialedition" && nxLink.ModId == "12604" && nxLink.FileId == "555"
                                && nxLink.Key == "abc+123" && nxLink.UserId == "42" && !nxLink.IsExpired(DateTimeOffset.FromUnixTimeSeconds(1700000000)) && !nxLink.ToString().Contains("abc");
                bool nxBad = !NexusNxmLink.TryParse("https://skyrimspecialedition/mods/12604/files/555?key=k&expires=1", out _, out _)
                             && !NexusNxmLink.TryParse("nxm://skyrimspecialedition/mods/abc/files/555?key=k&expires=9999999999", out _, out _)
                             && !NexusNxmLink.TryParse("nxm://skyrimspecialedition/mods/12604/files/555?expires=9999999999", out _, out _);
                bool nxExpired = NexusNxmLink.TryParse("nxm://skyrimspecialedition/mods/12604/files/555?key=k&expires=1", out var nxOld, out _) && nxOld != null && nxOld.IsExpired(DateTimeOffset.FromUnixTimeSeconds(1700000000));
                Check(sb, ref errors, "Nexus nxm : parsing valide, rejet schema/format/key absente, expiration detectee", nxLinkOk && nxBad && nxExpired, nxErr);

                // DPAPI key storage (fichier chiffre, jamais en clair)
                NexusKeyStore.ResetCacheForTests();
                const string nxSecret = "nexus-secret-key-xyz";
                NexusKeyStore.Save(nxSecret);
                var nxKeyFile = Path.Combine(AppPaths.Root, "secrets", "nexus.dpapi");
                bool nxEncrypted = File.Exists(nxKeyFile) && !Encoding.UTF8.GetString(File.ReadAllBytes(nxKeyFile)).Contains(nxSecret);
                NexusKeyStore.ResetCacheForTests();
                bool nxRoundTrip = NexusKeyStore.GetKey() == nxSecret && !File.ReadAllText(AppPaths.LogFile).Contains(nxSecret);
                NexusKeyStore.Delete(); NexusKeyStore.ResetCacheForTests();
                Check(sb, ref errors, "Nexus cle API : stockage DPAPI chiffre, aller-retour, jamais en clair dans le fichier ni les logs", nxEncrypted && nxRoundTrip && NexusKeyStore.GetKey() == null);

                // Cle + catalogue + details + versions + credits + images Nexus uniquement + BBCode assaini
                seen.Clear();
                var keyCheck = await nx.VerifyKeyAsync("cle-simulee");
                var nxCatRes = await nx.GetCatalogAsync(nxGame, true);
                var nxCatMod = nxCatRes.Mods.FirstOrDefault();
                var nxVersions = nxCatMod != null ? await nx.GetVersionsAsync(nxGame, nxCatMod) : new List<CatalogVersion>();
                var nxDet = nxCatMod != null ? await nx.GetDetailsAsync(nxGame, nxCatMod, nxVersions.FirstOrDefault()) : new ModDetails();
                bool creditOk = keyCheck.Ok && nxCatRes.Mods.Count == 1 && nxCatMod != null && nxCatMod.Author == "Auteur Nexus"
                                && nxCatMod.PageUrl == "https://www.nexusmods.com/skyrimspecialedition/mods/12604"
                                && nxCatMod.IconUrl == "https://staticdelivery.nexusmods.com/mods/1/images/a.jpg"
                                && nxVersions.Count == 1 && nxVersions[0].FileId == "555" && nxVersions[0].FileName == "testmod-1.2.zip" && nxVersions[0].GameDomain == "skyrimspecialedition"
                                && nxDet.Images.Count == 2 && nxDet.Images.All(i => NexusContent.IsNexusImageUrl(i.Url))
                                && nxDet.Markdown.Contains("**Gras**") && nxDet.Markdown.Contains("https://example.com/page")
                                && nxDet.Markdown.Contains("staticdelivery.nexusmods.com") && !nxDet.Markdown.Contains("javascript:alert")
                                && !nxDet.Markdown.Contains("evil.example") && !nxDet.Markdown.Contains("<script")
                                && seen.Any(s => s.Url.Contains("/v3/mods/search") && s.Method == "POST" && s.Key == "cle-simulee" && s.AppName == "KiwiHub" && s.AppVersion == "0.22.1" && (s.Ua ?? "").StartsWith("KiwiHub/0.22"));
                Check(sb, ref errors, "Nexus : catalogue/recherche, credits + page, versions, details BBCode sans script, images/liens limites a Nexus, en-tetes AUP", creditOk,
                    $"mods={nxCatRes.Mods.Count} author={nxCatMod?.Author} versions={nxVersions.Count} images={nxDet.Images.Count} md={nxDet.Markdown.Length}");

                // 451 contenu adulte + 401 cle invalide
                var nx451 = new NexusSource((req, ct) => Task.FromResult(NResp("""{"title":"Unavailable For Legal Reasons","detail":"age verification required"}""", (HttpStatusCode)451)), () => "cle-simulee");
                string err451 = "";
                try { await nx451.GetModAsync(nxGame, "12604"); } catch (Exception ex) { err451 = ex.Message; }
                var nx401 = new NexusSource((req, ct) => Task.FromResult(NResp("""{"title":"Unauthorized","detail":"invalid key"}""", HttpStatusCode.Unauthorized)), () => "super-secret-key");
                var chk401 = await nx401.VerifyKeyAsync("super-secret-key");
                bool adultOk = err451.Contains("Contenu adulte") && err451.Contains("451") && !chk401.Ok && chk401.Message.Contains("invalide") && !chk401.Message.Contains("super-secret-key");
                Check(sb, ref errors, "Nexus : 451 contenu adulte et 401 cle invalide -> messages clairs sans fuite de cle", adultOk, err451 + " | " + chk401.Message);

                // Direct 200 vs 403 -> nxm (pas de libelle Premium)
                var nxDirect = new NexusSource((req, ct) => Task.FromResult(NResp(linkJson)), () => "cle-simulee");
                var direct = await nxDirect.ProbeDirectDownloadAsync("skyrimspecialedition", "555");
                var nxNxmOnly = new NexusSource((req, ct) => Task.FromResult(NResp("""{"title":"Forbidden"}""", HttpStatusCode.Forbidden)), () => "cle-simulee");
                var freeProbe = await nxNxmOnly.ProbeDirectDownloadAsync("skyrimspecialedition", "555");
                string nxmRequiredMsg = "";
                try { await nxNxmOnly.DownloadAsync(new CatalogVersion { Version = "1.2", FileId = "555", GameDomain = "skyrimspecialedition", ManualUrl = "https://www.nexusmods.com/skyrimspecialedition/mods/12604" }, "x.zip", 10); } catch (Exception ex) { nxmRequiredMsg = ex.Message; }
                Check(sb, ref errors, "Nexus : 200 sans cle = direct ; 403 = bascule nxm:// (aucun statut Premium affirme)", direct.Direct && direct.Url.Contains("files.nexus-cdn.com") && freeProbe.RequiresNxm && !freeProbe.Direct && nxmRequiredMsg.Contains("nxm://") && nxmRequiredMsg.Contains("gestionnaire de mods"),
                    $"direct={direct.Direct} nxm={freeProbe.RequiresNxm} msg={nxmRequiredMsg}");

                // Liste blanche CDN Nexus : hote exact, HTTPS, refus des redirects, aucun parametre signe dans les messages
                async Task<string> RefusLienNexus(string url)
                {
                    var json = "{\"data\":{\"links\":[{\"url\":\"" + url + "\"}],\"expires_at\":\"2027-01-01T00:00:00Z\"}}";
                    var src = new NexusSource((req, ct) => Task.FromResult(NResp(json)), () => "cle-simulee");
                    try { await src.ProbeDirectDownloadAsync("skyrimspecialedition", "555"); return "ACCEPTE"; }
                    catch (Exception ex) { return ex.Message; }
                }
                var refusAutre = await RefusLienNexus("https://evil.example/files.nexus-cdn.com/test.zip?key=secret&expires=1&user_id=42");
                var refusHttp = await RefusLienNexus("http://files.nexus-cdn.com/test.zip?key=secret");
                var refusIp = await RefusLienNexus("https://203.0.113.7/test.zip");
                var refusSousDomaine = await RefusLienNexus("https://cdn.files.nexus-cdn.com/test.zip");
                var refusChemin = await RefusLienNexus("https://evil.example/files.nexus-cdn.com/test.zip");
                string refusRedirect = "";
                try
                {
                    using var redir = new HttpResponseMessage(HttpStatusCode.Found) { RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://files.nexus-cdn.com/start") };
                    redir.Headers.Location = new Uri("https://evil.example/next?key=secret&expires=1");
                    await HttpDownloader.SendNoRedirectAsync(new Uri("https://files.nexus-cdn.com/start?key=secret"), NexusSource.DownloadHosts, CancellationToken.None,
                        (req, ct) => Task.FromResult(redir));
                    refusRedirect = "ACCEPTE";
                }
                catch (Exception ex) { refusRedirect = ex.Message; }
                bool cdnOk = direct.Direct && direct.Url.StartsWith("https://files.nexus-cdn.com/", StringComparison.Ordinal)
                    && refusAutre.Contains("non autoris") && refusAutre.Contains("evil.example") && !refusAutre.Contains("secret")
                    && refusHttp.Contains("HTTPS") && refusIp.Contains("non autoris")
                    && refusSousDomaine.Contains("non autoris") && refusChemin.Contains("non autoris")
                    && refusRedirect.Contains("non autoris") && refusRedirect.Contains("evil.example") && !refusRedirect.Contains("secret");
                Check(sb, ref errors, "Nexus CDN : seul files.nexus-cdn.com en HTTPS est accepte ; autre hote, http, IP, sous-domaine, domaine dans le chemin et redirection refuses sans parametre signe", cdnOk,
                    $"direct={direct.Direct} autre={refusAutre} http={refusHttp} ip={refusIp} sous={refusSousDomaine} chemin={refusChemin} redirect={refusRedirect}");

                // Quotas 429 + retry/backoff, quota long sans attente, headers X-RL
                int rlCalls = 0;
                var nxRetry = new NexusSource((req, ct) =>
                {
                    rlCalls++;
                    if (rlCalls == 1)
                    {
                        return Task.FromResult(NResp("""{"title":"Rate limit"}""", HttpStatusCode.TooManyRequests, r =>
                        {
                            r.Headers.TryAddWithoutValidation("Retry-After", "1");
                            r.Headers.TryAddWithoutValidation("X-RL-Daily-Remaining", "10");
                            r.Headers.TryAddWithoutValidation("X-RL-Hourly-Remaining", "2");
                        }));
                    }
                    return Task.FromResult(NResp("""{"data":{}}"""));
                }, () => "cle-simulee", (ts, _) => { delays.Add(ts); return Task.CompletedTask; });
                delays.Clear();
                var chkRetry = await nxRetry.VerifyKeyAsync("cle-simulee");
                bool retryOk = chkRetry.Ok && rlCalls == 2 && delays.Count == 1 && delays[0].TotalSeconds >= 1 && nxRetry.LastQuota.DailyRemaining == 10 && nxRetry.LastQuota.HourlyRemaining == 2;
                var nxQuotaLong = new NexusSource((req, ct) => Task.FromResult(NResp("""{"title":"Rate limit"}""", HttpStatusCode.TooManyRequests, r =>
                {
                    r.Headers.TryAddWithoutValidation("Retry-After", "120");
                    r.Headers.TryAddWithoutValidation("X-RL-Daily-Remaining", "0");
                })), () => "cle-simulee", (ts, _) => { delays.Add(ts); return Task.CompletedTask; });
                string quotaMsg = "";
                try { await nxQuotaLong.VerifyKeyAsync("cle-simulee"); } catch (Exception ex) { quotaMsg = ex.Message; }
                bool quotaOk = quotaMsg.Contains("Limite de requêtes Nexus") && quotaMsg.Contains("429") && quotaMsg.Contains("requêtes/jour restantes : 0") && quotaMsg.Contains("120 s");
                Check(sb, ref errors, "Nexus : 429 quota -> retry avec backoff si court, message clair + headers X-RL si long", retryOk && quotaOk, $"retry={retryOk} calls={rlCalls} delays={delays.Count} quota={quotaMsg}");

                // Resolution nxm : correspondance mod/fichier verifiee, requete avec key+expires, rejet si fichier d'un autre mod
                var nxmGood = new NexusSource(sender, () => "cle-simulee");
                seen.Clear();
                var (nxmMod, nxmVer) = await nxmGood.ResolveNxmAsync(nxGame, nxLink!);
                bool nxmQueryOk = seen.Any(s => s.Url.Contains("/v3/games/skyrimspecialedition/mod-file-versions/555/download-link") && s.Url.Contains("key=abc%2B123") && s.Url.Contains("expires=4102444800") && s.Key == "cle-simulee");
                bool nxmResolveOk = nxmMod.Id == "12604" && nxmVer.FileId == "555" && nxmVer.Version == "1.2" && nxmQueryOk;
                var nxmWrong = new NexusSource((req, ct) =>
                {
                    var path = req.RequestUri!.AbsolutePath;
                    if (path == "/v3/games/skyrimspecialedition/mod-file-versions/555") return Task.FromResult(NResp(version555Json));
                    if (path == "/v3/games/skyrimspecialedition/mods/12604") return Task.FromResult(NResp(modDetailJson));
                    if (path == "/v3/mods/7318624273618/files") return Task.FromResult(NResp("""{"data":{"mod_files":[{"id":"999","name":"autre.zip"}]}}"""));
                    if (path.EndsWith("/download-link")) return Task.FromResult(NResp(linkJson));
                    return Task.FromResult(NResp("""{"title":"Not Found"}""", HttpStatusCode.NotFound));
                }, () => "cle-simulee");
                string nxmMismatch = "";
                try { await nxmWrong.ResolveNxmAsync(nxGame, nxLink!); } catch (Exception ex) { nxmMismatch = ex.Message; }
                var nxm410 = new NexusSource((req, ct) =>
                {
                    var path = req.RequestUri!.AbsolutePath;
                    if (path == "/v3/games/skyrimspecialedition/mod-file-versions/555") return Task.FromResult(NResp(version555Json));
                    if (path == "/v3/games/skyrimspecialedition/mods/12604") return Task.FromResult(NResp(modDetailJson));
                    if (path == "/v3/mods/7318624273618/files") return Task.FromResult(NResp(filesJson));
                    return Task.FromResult(NResp("""{"title":"Gone","detail":"expired"}""", HttpStatusCode.Gone));
                }, () => "cle-simulee");
                string err410 = "";
                try { await nxm410.ResolveNxmAsync(nxGame, nxLink!); } catch (Exception ex) { err410 = ex.Message; }
                bool nxmErrorsOk = nxmMismatch.Contains("n'appartient pas") && err410.Contains("expiré") && err410.Contains("410");
                Check(sb, ref errors, "Nexus nxm : fichier verifie comme appartenant au mod, key+expires transmis, erreurs claires si autre mod / lien expire (410)", nxmResolveOk && nxmErrorsOk,
                    $"resolve={nxmResolveOk} mismatch={nxmMismatch} 410={err410}");

                // GraphQL games + fallback saisie manuelle (erreur explicite)
                var nxGqlErr = new NexusSource((req, ct) => Task.FromResult(NResp("""{"errors":[{"message":"boom"}]}""")), () => "cle-simulee");
                string gqlErr = "";
                try { await nxGqlErr.ListGamesAsync(true); } catch (Exception ex) { gqlErr = ex.Message; }
                var nxGql = new NexusSource((req, ct) => Task.FromResult(NResp(gamesGqlJson)), () => "cle-simulee");
                var gamesList = await nxGql.ListGamesAsync(true);
                Check(sb, ref errors, "Nexus GraphQL games : liste lue, erreur explicite avec repli saisie manuelle du game_domain", gamesList.Count == 1 && gamesList[0].DomainName == "skyrimspecialedition" && gamesList[0].Name == "Skyrim Special Edition" && gqlErr.Contains("game_domain") && gqlErr.Contains("main"),
                    $"games={gamesList.Count} err={gqlErr}");
                int nxGqlCalls = 0;
                string nxGqlQuery = "";
                var nxBig = new NexusSource((req, ct) =>
                {
                    Interlocked.Increment(ref nxGqlCalls);
                    nxGqlQuery = req.Content == null ? "" : req.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult();
                    return Task.FromResult(NResp("""{"data":{"games":{"nodes":[{"id":"1704","domainName":"skyrimspecialedition","name":"Skyrim Special Edition"}],"totalCount":6100}}}"""));
                }, () => "cle-simulee");
                var bigList = await nxBig.ListGamesAsync(true);
                Check(sb, ref errors, "Nexus GraphQL games : une seule page (1 appel API) meme si totalCount=6100, tri telechargements",
                    nxGqlCalls == 1 && bigList.Count == 1 && nxGqlQuery.Contains("downloads") && nxGqlQuery.Contains("\"count\":100"),
                    $"calls={nxGqlCalls} games={bigList.Count}");

                // saveGame accepte le game_domain manuel et rejette un domaine invalide
                var nxManual = await Call("saveGame", new { originalKey = (string?)null, game = new { name = "Jeu Nexus Manuel", kind = "thunderstore", loaderId = Loaders.BepInExMono.Id, exe = fakeExe, community = "raft", minecraftLoader = "Fabric", minecraftVersion = "", modrinthProjectType = "mod", nexusGameDomain = "SkyrimSpecialEdition", curseForgeGameId = (int?)432, curseForgeClassId = (int?)6, steamAppId = (int?)null, steamMode = 2, launchModdedArgs = "", launchVanillaArgs = "", profileRoot = profilesRoot, origin = "", engine = "", antiCheat = "" } });
                var nxManualKey = Str(nxManual, "activeGameKey");
                var nxManualGame = nxManual.GetProperty("games").EnumerateArray().FirstOrDefault(g => Str(g, "key") == nxManualKey);
                bool manualOk = nxManualGame.ValueKind == JsonValueKind.Object && Str(nxManualGame, "nexusGameDomain") == "skyrimspecialedition"
                                && nxManualGame.GetProperty("sources").EnumerateArray().Any(s => Str(s, "id") == "nexus");
                var errNxDomain = await CallError("saveGame", new { originalKey = (string?)null, game = new { name = "Jeu Nexus Invalide", kind = "thunderstore", loaderId = Loaders.BepInExMono.Id, exe = fakeExe, community = "raft", minecraftLoader = "Fabric", minecraftVersion = "", modrinthProjectType = "mod", nexusGameDomain = "bad domain!", curseForgeGameId = (int?)432, curseForgeClassId = (int?)6, steamAppId = (int?)null, steamMode = 2, launchModdedArgs = "", launchVanillaArgs = "", profileRoot = profilesRoot, origin = "", engine = "", antiCheat = "" } });
                if (nxManualKey.Length > 0) await Call("removeGame", new { key = nxManualKey });
                Check(sb, ref errors, "Nexus : game_domain manuel normalise et source Nexus ajoutee ; domaine invalide refuse", manualOk && errNxDomain.Contains("Nexus"), $"key={nxManualKey} err={errNxDomain}");

                // Backup TrashStore + rollback uniquement pour Nexus
                var rbDir = Path.Combine(profilesRoot, "RollbackNexus");
                Directory.CreateDirectory(Path.Combine(rbDir, "mods"));
                File.WriteAllText(Path.Combine(rbDir, "mods", "old.jar"), "old-nx");
                InstalledStore.Save(rbDir, new List<InstalledMod> { new() { Source = "nexus", ProjectId = "m1", Name = "Old Nexus", VersionNumber = "1.0", FileId = "1", Files = new List<string> { "mods\\old.jar" }, Enabled = true } });
                var rbGame = new GameConfig { Key = "bridge-test", Name = "Raft (test pont)", Exe = fakeExe, ProfileRoot = profilesRoot };
                var rbMod = new CatalogMod { SourceId = "nexus", Id = "m1", Name = "Old Nexus" };
                var rbVer = new CatalogVersion { Version = "2.0", FileId = "2", FileName = "new.zip", FileSize = 10, GameDomain = "skyrimspecialedition" };
                bool rbThrew = false;
                try { await ModManager.InstallOneAsync(rbGame, rbDir, new FailingNexusSource(), rbMod, rbVer, injectGameDir: false); }
                catch { rbThrew = true; }
                var rbMods = InstalledStore.Load(rbDir);
                bool rbOk = rbThrew && File.Exists(Path.Combine(rbDir, "mods", "old.jar")) && File.ReadAllText(Path.Combine(rbDir, "mods", "old.jar")) == "old-nx"
                            && rbMods.Any(m => m.VersionNumber == "1.0" && m.FileId == "1") && !rbMods.Any(m => m.VersionNumber == "2.0");
                Check(sb, ref errors, "Nexus : backup TrashStore avant remplacement + rollback restaure l'ancienne version si le telechargement echoue", rbOk, $"threw={rbThrew} mods={rbMods.Count}");

                // ---- Recherche serveur, filtres et tri par source (simules, sans reseau) ----
                var mcMrGame = new GameConfig { Key = "mc-search-test", Name = "Minecraft test", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id, MinecraftLoader = "Fabric", MinecraftVersion = "1.20.1", ModrinthProjectType = "mod" };
                var mcCfGame = new GameConfig { Key = "mc-search-test", Name = "Minecraft test", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id, MinecraftLoader = "Forge", MinecraftVersion = "1.19.2", ModrinthProjectType = "mod", CurseForgeGameId = 432, CurseForgeClassId = 6 };
                {
                    var mrUrls = new List<string>();
                    Task<HttpResponseMessage> MrSender(HttpRequestMessage req, CancellationToken _) { mrUrls.Add(req.RequestUri!.AbsoluteUri); return Task.FromResult(NResp("""{"hits":[{"project_id":"p1","slug":"s1","title":"Sodium","description":"d","author":"a","icon_url":"","downloads":10,"date_created":"2026-01-01T00:00:00Z","date_modified":"2026-02-01T00:00:00Z","categories":["fabric"],"versions":["1.20.1"],"project_type":"mod"}],"total_hits":30,"offset":10,"limit":10}""")); }
                    var mr = new ModrinthSource(MrSender);
                    var mrRes = await mr.SearchAsync(mcMrGame, new CatalogSearchRequest { Query = "sodium", Sort = "updated", Descending = false, Categories = new() { "optimization" }, ExcludeCategories = new() { "cursed" }, Loaders = new() { "fabric" }, ContentTypes = new() { "shader" }, MinDownloads = 50, UpdatedWithinDays = 30, Page = 2, PageSize = 10 });
                    var mrUrl = Uri.UnescapeDataString(mrUrls.LastOrDefault() ?? "");
                    bool mrOk = mrRes.Mods.Count == 1 && mrRes.TotalHits == 30 && mrRes.Page == 2 && mrRes.PageSize == 10 && mrRes.HasMore
                        && mrUrl.Contains("query=sodium") && mrUrl.Contains("index=updated") && mrUrl.Contains("offset=10") && mrUrl.Contains("limit=10")
                        && mrUrl.Contains("categories:optimization") && mrUrl.Contains("categories!=cursed") && mrUrl.Contains("downloads\\u003E=50") && mrUrl.Contains("modified_timestamp\\u003E=") && mrUrl.Contains("project_type:shader") && mrUrl.Contains("categories:fabric");
                    Check(sb, ref errors, "Modrinth : recherche serveur (facets categories/loaders/type/seuil/fraicheur, tri, pagination)", mrOk, mrUrl);

                    var mrErrMessages = new Dictionary<HttpStatusCode, string>();
                    foreach (var code in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests })
                    {
                        var mrBad = new ModrinthSource((req, _) => Task.FromResult(NResp("{}", code)));
                        try { await mrBad.SearchAsync(mcMrGame, new CatalogSearchRequest { Query = "zzz" }); mrErrMessages[code] = "ACCEPTE"; }
                        catch (Exception ex) { mrErrMessages[code] = ex.Message; }
                    }
                    var mrEmpty = new ModrinthSource((req, _) => Task.FromResult(NResp("""{"hits":[],"total_hits":0}""")));
                    var mrEmptyRes = await mrEmpty.SearchAsync(mcMrGame, new CatalogSearchRequest { Query = "introuvable" });
                    bool mrErrOk = mrErrMessages[HttpStatusCode.Unauthorized].Contains("401") && mrErrMessages[HttpStatusCode.Unauthorized].Contains("refusee")
                        && mrErrMessages[HttpStatusCode.Forbidden].Contains("403") && mrErrMessages[HttpStatusCode.TooManyRequests].Contains("429") && mrErrMessages[HttpStatusCode.TooManyRequests].Contains("Limite")
                        && mrEmptyRes.Mods.Count == 0 && !mrEmptyRes.HasMore && mrEmptyRes.TotalHits == 0;
                    Check(sb, ref errors, "Modrinth : 401/403/429 -> messages clairs ; resultats vides geres", mrErrOk, string.Join(" | ", mrErrMessages.Values));
                }
                {
                    bool hadCfKey = CurseForgeSource.HasApiKey;
                    string savedCfKey = CurseForgeKeyStore.GetKey() ?? "";
                    CurseForgeSource.SetApiKey("");
                    string cfNoKey = "";
                    try { await new CurseForgeSource((req, _) => Task.FromResult(NResp("{}"))).SearchAsync(mcCfGame, new CatalogSearchRequest { Query = "jei" }); } catch (Exception ex) { cfNoKey = ex.Message; }
                    Check(sb, ref errors, "CurseForge : cle absente -> message clair sans appel API", cfNoKey.Contains("absente"), cfNoKey);
                    {
                        CurseForgeSource.SetApiKey("cle-simulee");
                        try
                        {
                            var cfUrls = new List<string>();
                            Task<HttpResponseMessage> CfSender(HttpRequestMessage req, CancellationToken _)
                            {
                                var u = req.RequestUri!.AbsoluteUri;
                                cfUrls.Add(u);
                                if (u.Contains("/categories")) return Task.FromResult(NResp("""{"data":[{"id":101,"name":"API"},{"id":102,"name":"Magic"}]}"""));
                                return Task.FromResult(NResp("""{"data":[{"id":238222,"name":"JEI","slug":"jei","summary":"s","downloadCount":500,"dateCreated":"2026-01-01T00:00:00Z","dateModified":"2026-02-01T00:00:00Z","categories":[{"name":"API"}],"authors":[{"name":"mezz"}],"latestFilesIndexes":[{"gameVersion":"1.19.2"}],"links":{"websiteUrl":"https://www.curseforge.com/minecraft/mc-mods/jei"}}],"pagination":{"totalCount":30}}"""));
                            }
                            var cf = new CurseForgeSource(CfSender);
                            var cfRes = await cf.SearchAsync(mcCfGame, new CatalogSearchRequest { Query = "jei", Sort = "rating", Descending = false, Categories = new() { "101", "102" }, ExcludeCategories = new() { "ignored" }, Loaders = new() { "forge" }, ContentTypes = new() { "mod" }, MinDownloads = 100, UpdatedWithinDays = 30, Page = 2, PageSize = 10 });
                            var cfUrl = cfUrls.FirstOrDefault(u => u.Contains("/mods/search")) ?? "";
                            bool cfOk = cfRes.Mods.Count == 1 && cfRes.Mods[0].Name == "JEI" && cfRes.TotalHits == 30 && cfRes.Page == 2 && cfRes.HasMore
                                && cfUrl.Contains("index=10") && cfUrl.Contains("pageSize=10") && cfUrl.Contains("sortField=12") && cfUrl.Contains("sortOrder=asc")
                                && cfUrl.Contains("searchFilter=jei") && cfUrl.Contains("categoryIds=101%2C102") && cfUrl.Contains("modLoaderType=1") && cfUrl.Contains("gameVersion=1.19.2")
                                && cfRes.CategoryOptions.Count == 2 && !cfUrls.Any(u => u.Contains("ignored"));
                            Check(sb, ref errors, "CurseForge : recherche serveur (tri, sens, categories max, loader, type, pagination, options categories)", cfOk, cfUrl);

                            CurseForgeSource.SetApiKey("cle-simulee-2");
                            var cfErrMessages = new Dictionary<HttpStatusCode, string>();
                            foreach (var code in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests })
                            {
                                var cfBad = new CurseForgeSource((req, _) => Task.FromResult(NResp("{}", code)));
                                try { await cfBad.SearchAsync(mcCfGame, new CatalogSearchRequest { Query = "jei2", Page = 1 }); cfErrMessages[code] = "ACCEPTE"; }
                                catch (Exception ex) { cfErrMessages[code] = ex.Message; }
                            }
                            var cfEmpty = new CurseForgeSource((req, _) =>
                            {
                                if (req.RequestUri!.AbsoluteUri.Contains("/categories")) return Task.FromResult(NResp("""{"data":[]}"""));
                                return Task.FromResult(NResp("""{"data":[],"pagination":{"totalCount":0}}"""));
                            });
                            var cfEmptyRes = await cfEmpty.SearchAsync(mcCfGame, new CatalogSearchRequest { Query = "introuvable", Page = 1 });
                            bool cfErrOk = cfErrMessages[HttpStatusCode.Unauthorized].Contains("401") && cfErrMessages[HttpStatusCode.Unauthorized].Contains("refusee")
                                && cfErrMessages[HttpStatusCode.Forbidden].Contains("403") && cfErrMessages[HttpStatusCode.TooManyRequests].Contains("429") && cfErrMessages[HttpStatusCode.TooManyRequests].Contains("Limite")
                                && cfEmptyRes.Mods.Count == 0 && !cfEmptyRes.HasMore && !cfErrMessages.Values.Any(m => m.Contains("cle-simulee-2"));
                            Check(sb, ref errors, "CurseForge : 401/403/429 -> messages clairs sans cle ; resultats vides geres", cfErrOk, string.Join(" | ", cfErrMessages.Values));
                        }
                        finally { CurseForgeSource.SetApiKey(hadCfKey ? savedCfKey : ""); }
                    }
                }
                {
                    var nxSearchBodies = new List<string>();
                    Task<HttpResponseMessage> NxSearchSender(HttpRequestMessage req, CancellationToken _)
                    {
                        nxSearchBodies.Add(req.Content == null ? "" : req.Content.ReadAsStringAsync(_).GetAwaiter().GetResult());
                        return Task.FromResult(NResp(searchJson));
                    }
                    var nxSearch = new NexusSource(NxSearchSender, () => "cle-simulee");
                    var nxSearchRes = await nxSearch.SearchAsync(nxGame, new CatalogSearchRequest { Query = "dragon", Sort = "endorsements", Descending = false, MinDownloads = 10, UpdatedWithinDays = 30, Page = 2, PageSize = 5 });
                    var nxBody = nxSearchBodies.LastOrDefault() ?? "";
                    bool nxSearchOk = nxSearchRes.Mods.Count == 1 && nxSearchRes.Page == 2 && nxSearchRes.PageSize == 5
                        && nxBody.Contains("\"field\":\"endorsements\"") && nxBody.Contains("\"direction\":\"asc\"") && nxBody.Contains("\"type\":\"page\"") && nxBody.Contains("\"page\":2") && nxBody.Contains("\"page_size\":5")
                        && nxBody.Contains("download_count") && nxBody.Contains("updated_at") && nxBody.Contains("\"query\":\"dragon\"");
                    Check(sb, ref errors, "Nexus : recherche serveur (tri, sens, seuil telechargements, fraicheur, pagination page)", nxSearchOk, nxBody);

                    int nxShortCalls = 0;
                    var nxShort = new NexusSource((req, _) => { nxShortCalls++; return Task.FromResult(NResp(searchJson)); }, () => "cle-simulee");
                    var nxShortRes = await nxShort.SearchAsync(nxGame, new CatalogSearchRequest { Query = "a" });
                    string nxNoKey = "";
                    try { await new NexusSource((req, _) => Task.FromResult(NResp(searchJson)), () => "").SearchAsync(nxGame, new CatalogSearchRequest { Query = "dragon" }); } catch (Exception ex) { nxNoKey = ex.Message; }
                    Check(sb, ref errors, "Nexus : requete d'un caractere -> message sans appel API ; cle absente -> message clair", nxShortCalls == 0 && nxShortRes.Mods.Count == 0 && nxShortRes.Message.Contains("2 caracteres") && nxNoKey.Contains("absente"), $"calls={nxShortCalls} msg={nxShortRes.Message} key={nxNoKey}");

                    var nxErrMessages = new Dictionary<HttpStatusCode, string>();
                    foreach (var code in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests })
                    {
                        var nxSearchBad = new NexusSource((req, _) => Task.FromResult(NResp("""{"title":"err"}""", code, r => { if (code == HttpStatusCode.TooManyRequests) r.Headers.TryAddWithoutValidation("Retry-After", "120"); })), () => "cle-simulee", (ts, _) => Task.CompletedTask);
                        try { await nxSearchBad.SearchAsync(nxGame, new CatalogSearchRequest { Query = "dragon2", Page = 1 }); nxErrMessages[code] = "ACCEPTE"; }
                        catch (Exception ex) { nxErrMessages[code] = ex.Message; }
                    }
                    var nxEmpty = new NexusSource((req, _) => Task.FromResult(NResp("""{"data":{"mods":[]},"meta":{"total_count":0}}""")), () => "cle-simulee");
                    var nxEmptyRes = await nxEmpty.SearchAsync(nxGame, new CatalogSearchRequest { Query = "introuvable", Page = 1 });
                    bool nxErrOk = nxErrMessages[HttpStatusCode.Unauthorized].Contains("401") && nxErrMessages[HttpStatusCode.Forbidden].Contains("403")
                        && nxErrMessages[HttpStatusCode.TooManyRequests].Contains("429") && nxErrMessages[HttpStatusCode.TooManyRequests].Contains("Limite")
                        && nxEmptyRes.Mods.Count == 0 && !nxEmptyRes.HasMore;
                    Check(sb, ref errors, "Nexus : 401/403/429 -> messages clairs ; resultats vides geres", nxErrOk, string.Join(" | ", nxErrMessages.Values));
                }
                {
                    var tsCache = ThunderstoreSource.CatalogCacheFile("testcom");
                    Directory.CreateDirectory(Path.GetDirectoryName(tsCache)!);
                    File.WriteAllText(tsCache, """[{"name":"Alpha","full_name":"Owner-Alpha","owner":"Owner","package_url":"https://thunderstore.io/c/testcom/p/Owner/Alpha/","description":"alpha tool","date_updated":"2026-12-01T00:00:00Z","versions":[{"version_number":"1.0.0","download_url":"https://thunderstore.io/package/download/Owner/Alpha/1.0.0/","dependencies":[],"description":"a","icon":"","downloads":100,"date_created":"2026-11-01T00:00:00Z","file_size":100,"is_active":true,"website_url":""}],"has_nsfw_content":false,"categories":["Tools"]},{"name":"Beta","full_name":"Owner-Beta","owner":"Owner","package_url":"https://thunderstore.io/c/testcom/p/Owner/Beta/","description":"beta mod","date_updated":"2026-12-20T00:00:00Z","versions":[{"version_number":"2.0.0","download_url":"https://thunderstore.io/package/download/Owner/Beta/2.0.0/","dependencies":[],"description":"b","icon":"","downloads":500,"date_created":"2026-12-01T00:00:00Z","file_size":200,"is_active":true,"website_url":""}],"has_nsfw_content":false,"categories":["Mods"]}]""", Encoding.UTF8);
                    var tsGame = new GameConfig { Key = "ts-search-test", Name = "Jeu Thunderstore", Community = "testcom" };
                    var ts = new ThunderstoreSource();
                    var ts1 = await ts.SearchAsync(tsGame, new CatalogSearchRequest { Query = "beta", MinDownloads = 100, Page = 1, PageSize = 24 });
                    var ts2 = await ts.SearchAsync(tsGame, new CatalogSearchRequest { Sort = "name", Descending = true, Page = 1, PageSize = 1 });
                    var ts3 = await ts.SearchAsync(tsGame, new CatalogSearchRequest { ExcludeCategories = new() { "Mods" }, UpdatedWithinDays = 60, Page = 1, PageSize = 24 });
                    bool tsOk = ts1.Mods.Count == 1 && ts1.Mods[0].Name == "Beta" && ts2.Mods.Count == 1 && ts2.Mods[0].Name == "Beta" && ts2.HasMore && ts2.TotalHits == 2
                        && ts3.Mods.Count == 1 && ts3.Mods[0].Name == "Alpha" && ts1.CategoryOptions.Count == 2;
                    Check(sb, ref errors, "Thunderstore : recherche locale (texte, seuil, categories exclues, fraicheur, tri, pagination)", tsOk, $"q={ts1.Mods.Count} tri={ts2.Mods.FirstOrDefault()?.Name} excl={ts3.Mods.Count}");
                }
                {
                    // Recherche universelle : une source en erreur ou sans cle n'empeche pas les autres groupes (simule, sans reseau)
                    bool previousCf = CurseForgeSource.HasApiKey;
                    string previousCfKey = CurseForgeKeyStore.GetKey() ?? "";
                    {
                        var mcKey = "";
                        try
                        {
                            var added = await Call("saveGame", new { originalKey = (string?)null, game = new { name = "Minecraft Recherche Test", kind = "minecraft", loaderId = Loaders.MinecraftMods.Id, exe = fakeExe, community = "", minecraftLoader = "Fabric", minecraftVersion = "1.20.1", modrinthProjectType = "mod", nexusGameDomain = "skyrimspecialedition", curseForgeGameId = (int?)432, curseForgeClassId = (int?)6, steamAppId = (int?)null, steamMode = 2, launchModdedArgs = "", launchVanillaArgs = "", profileRoot = profilesRoot, origin = "", engine = "", antiCheat = "" } });
                            mcKey = Str(added, "activeGameKey");
                            CurseForgeSource.SetApiKey("cle-simulee");
                            HttpDownloader.TestSenderOverride = (req, _) =>
                            {
                                var host = req.RequestUri!.Host.ToLowerInvariant();
                                if (host == "api.modrinth.com") return Task.FromResult(NResp("""{"hits":[{"project_id":"p9","slug":"s9","title":"Sodium Plus","description":"d","author":"a","icon_url":"","downloads":1,"date_created":"2026-01-01T00:00:00Z","date_modified":"2026-02-01T00:00:00Z","categories":["fabric"],"versions":["1.20.1"],"project_type":"mod"}],"total_hits":1}"""));
                                return Task.FromResult(NResp("""{"title":"boom"}""", HttpStatusCode.InternalServerError));
                            };
                            var gs = await Call("globalSearch", new { q = "sodium" });
                            bool gsHasModrinth = gs.TryGetProperty("groups", out var gg) && gg.ValueKind == JsonValueKind.Array && gg.EnumerateArray().Any(g => Str(g, "label").StartsWith("Modrinth"));
                            bool gsHasCfError = gs.TryGetProperty("errors", out var ee) && ee.ValueKind == JsonValueKind.Array && ee.EnumerateArray().Any(e => e.GetString()!.Contains("CurseForge"));
                            Check(sb, ref errors, "Recherche universelle : source en erreur (CurseForge 500) -> avertissement dans Errors, groupe Modrinth conserve", gsHasModrinth && gsHasCfError, gs.ToString());
                        }
                        catch (Exception ex) { Check(sb, ref errors, "Recherche universelle : source en erreur -> avertissement sans bloquer les autres", false, ex.Message); }
                        finally { HttpDownloader.TestSenderOverride = null; CurseForgeSource.SetApiKey(previousCf ? previousCfKey : ""); if (mcKey.Length > 0) await Call("removeGame", new { key = mcKey }); }
                    }
                }
                {
                    // Retour a la version precedente : sauvegarde corbeille, version actuelle retiree, ancienne restauree
                    var rbGame2 = copy.Games[0];
                    var rbName = "RollbackLocal";
                    var rbDir2 = Path.Combine(profilesRoot, rbName);
                    Directory.CreateDirectory(Path.Combine(rbDir2, "mods"));
                    File.WriteAllText(Path.Combine(rbDir2, "mods", "a.txt"), "old-local");
                    var oldMod = new InstalledMod { Source = "local", FullName = "local-a", ProjectId = "local-a", Name = "Mod Local", VersionNumber = "1.0", Files = new List<string> { "mods\\a.txt" }, Enabled = true };
                    var saved = TrashStore.AddMod(rbGame2, rbName, rbDir2, oldMod);
                    ModManager.Uninstall(rbDir2, oldMod);
                    Directory.CreateDirectory(Path.Combine(rbDir2, "mods"));
                    File.WriteAllText(Path.Combine(rbDir2, "mods", "b.txt"), "new-local");
                    InstalledStore.Save(rbDir2, new List<InstalledMod> { new() { Source = "local", FullName = "local-a", ProjectId = "local-a", Name = "Mod Local", VersionNumber = "2.0", Files = new List<string> { "mods\\b.txt" }, Enabled = true } });
                    var hist = TrashStore.ListModHistory(rbGame2.Key, rbName);
                    string restoreMsg = "";
                    if (hist.Count > 0) restoreMsg = TrashStore.Restore(hist[0].Entry, new AppSettings { Games = new List<GameConfig> { rbGame2 } }).Message;
                    var afterRollback = InstalledStore.Load(rbDir2);
                    bool rollbackOk = saved != null && hist.Count == 1 && hist[0].Mod.VersionNumber == "1.0"
                        && File.Exists(Path.Combine(rbDir2, "mods", "a.txt")) && File.ReadAllText(Path.Combine(rbDir2, "mods", "a.txt")) == "old-local"
                        && !File.Exists(Path.Combine(rbDir2, "mods", "b.txt"))
                        && afterRollback.Count == 1 && afterRollback[0].VersionNumber == "1.0";
                    Check(sb, ref errors, "Retour version precedente : corbeille listee, version actuelle retiree, ancienne version restauree", rollbackOk, $"hist={hist.Count} mods={afterRollback.Count} msg={restoreMsg}");
                }
            }

            // ---- 0.20.0 : Thunderstore MD5, mises a jour KiwiHub (simulees, sans reseau) ----
            {
                // Thunderstore : MD5 d'API / ETag / cache / absence
                var tsHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cdn.test" };
                byte[] tsPayload = Encoding.UTF8.GetBytes("thunderstore-md5-payload-020");
                string tsMd5 = Convert.ToHexString(MD5.HashData(tsPayload)).ToLowerInvariant();
                string tsUrl = "https://cdn.test/pkg.zip";
                HttpResponseMessage TsResp(byte[] data, string? etag = null)
                {
                    var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
                    if (etag != null) r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"" + etag + "\"");
                    return r;
                }
                var parsedTs = ThunderstoreSource.ParseCatalog("""[{"name":"Pkg","full_name":"Owner-Pkg","owner":"Owner","package_url":"https://thunderstore.io/c/raft/p/Owner/Pkg/","description":"d","date_updated":"2026-12-01T00:00:00Z","versions":[{"version_number":"1.0.0","download_url":"https://cdn.test/pkg.zip","dependencies":[],"description":"","icon":"","downloads":0,"date_created":"2026-11-01T00:00:00Z","file_size":30,"is_active":true,"website_url":"","md5":"__MD5__"}]}]""".Replace("__MD5__", tsMd5.ToUpperInvariant()));
                Check(sb, ref errors, "Thunderstore : md5 de l'API normalise dans le catalogue",
                    parsedTs.Count == 1 && parsedTs[0].Latest != null && parsedTs[0].Latest!.Hashes.TryGetValue("md5", out var parsedMd5) && parsedMd5 == tsMd5,
                    parsedTs.FirstOrDefault()?.Latest is { } pv && pv.Hashes.TryGetValue("md5", out var pm) ? pm : "absent");

                int tsCalls = 0;
                var md5GoodPath = await HttpDownloader.DownloadPublishedWithMd5Async(tsUrl, "md5-good.zip", tsPayload.Length, tsMd5, tsHosts,
                    sender: (_, _) => { tsCalls++; return Task.FromResult(TsResp(tsPayload, tsMd5)); });
                bool md5GoodOk = File.Exists(md5GoodPath) && File.ReadAllBytes(md5GoodPath).SequenceEqual(tsPayload)
                    && HttpDownloader.Md5Hex(md5GoodPath) == tsMd5 && File.Exists(md5GoodPath + ".md5")
                    && !File.Exists(md5GoodPath + ".part") && tsCalls == 1;
                Check(sb, ref errors, "Thunderstore MD5 : hash API correct accepte, sidecar .md5 ecrit, aucun .part", md5GoodOk, $"calls={tsCalls}");

                int tsCallsBeforeCache = tsCalls;
                var md5Cached = await HttpDownloader.DownloadPublishedWithMd5Async(tsUrl, "md5-good.zip", tsPayload.Length, tsMd5, tsHosts,
                    sender: (_, _) => { tsCalls++; return Task.FromResult(TsResp(tsPayload, tsMd5)); });
                bool md5CacheHit = md5Cached == md5GoodPath && tsCalls == tsCallsBeforeCache;
                File.WriteAllBytes(md5GoodPath, new byte[tsPayload.Length]);
                var md5Refetched = await HttpDownloader.DownloadPublishedWithMd5Async(tsUrl, "md5-good.zip", tsPayload.Length, tsMd5, tsHosts,
                    sender: (_, _) => { tsCalls++; return Task.FromResult(TsResp(tsPayload, null)); });
                bool md5CacheVerified = md5Refetched == md5GoodPath && tsCalls == tsCallsBeforeCache + 1 && File.ReadAllBytes(md5GoodPath).SequenceEqual(tsPayload);
                Check(sb, ref errors, "Thunderstore MD5 : cache verifie (reutilise si valide, retéléchargé si altere)", md5CacheHit && md5CacheVerified,
                    $"hit={md5CacheHit} retelecharge={md5CacheVerified} calls={tsCalls}");

                string md5BadMsg = "";
                string md5BadPath = Path.Combine(HttpDownloader.DownloadsDir, "md5-bad.zip");
                try
                {
                    await HttpDownloader.DownloadPublishedWithMd5Async(tsUrl, "md5-bad.zip", tsPayload.Length, new string('0', 32), tsHosts,
                        sender: (_, _) => Task.FromResult(TsResp(tsPayload, null)));
                }
                catch (InvalidOperationException ex) { md5BadMsg = ex.Message; }
                bool md5BadClean = md5BadMsg.Contains("MD5 invalide") && !File.Exists(md5BadPath) && !File.Exists(md5BadPath + ".part") && !File.Exists(md5BadPath + ".md5");
                Check(sb, ref errors, "Thunderstore MD5 : hash different refuse, message clair, fichier et temporaire supprimes", md5BadClean, md5BadMsg);

                string md5CdnMsg = "";
                string md5CdnPath = Path.Combine(HttpDownloader.DownloadsDir, "md5-cdn.zip");
                try
                {
                    await HttpDownloader.DownloadPublishedWithMd5Async(tsUrl, "md5-cdn.zip", tsPayload.Length, new string('0', 32), tsHosts,
                        sender: (_, _) => Task.FromResult(TsResp(tsPayload, tsMd5)));
                }
                catch (InvalidOperationException ex) { md5CdnMsg = ex.Message; }
                Check(sb, ref errors, "Thunderstore MD5 : ETag CDN different de l'API -> refus avant ecriture",
                    md5CdnMsg.Contains("CDN differente") && !File.Exists(md5CdnPath) && !File.Exists(md5CdnPath + ".part"), md5CdnMsg);

                var md5EtagPath = await HttpDownloader.DownloadPublishedWithMd5Async(tsUrl, "md5-etag.zip", tsPayload.Length, null, tsHosts,
                    sender: (_, _) => Task.FromResult(TsResp(tsPayload, tsMd5)));
                bool md5EtagOk = File.Exists(md5EtagPath) && File.Exists(md5EtagPath + ".md5") && File.ReadAllText(md5EtagPath + ".md5").Trim().ToLowerInvariant() == tsMd5;
                Check(sb, ref errors, "Thunderstore MD5 : ETag CDN seul verifie et memorise", md5EtagOk);

                var md5NonePath = await HttpDownloader.DownloadPublishedWithMd5Async(tsUrl, "md5-none.zip", tsPayload.Length, null, tsHosts,
                    sender: (_, _) => Task.FromResult(TsResp(tsPayload, null)));
                bool md5NoneOk = File.Exists(md5NonePath) && !File.Exists(md5NonePath + ".md5") && !File.Exists(md5NonePath + ".part");
                Check(sb, ref errors, "Thunderstore MD5 : absent (API et CDN) -> telechargement accepte sans verification", md5NoneOk);

                // Mises a jour KiwiHub : API GitHub, digest, liste blanche, plafond
                byte[] upPayload = Encoding.UTF8.GetBytes("kiwihub-update-payload-020");
                string upSha = Convert.ToHexString(SHA256.HashData(upPayload)).ToLowerInvariant();
                const string upAssetUrl = "https://github.com/banane-studio/KiwiHub/releases/download/v9.9.9/KiwiHub.exe";
                HttpResponseMessage JsonResp(string body, HttpStatusCode code = HttpStatusCode.OK) =>
                    new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                HttpResponseMessage BytesResp(byte[] data)
                {
                    var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
                    r.Content.Headers.ContentLength = data.Length;
                    return r;
                }
                string ReleaseJson(string tag, bool prerel = false, bool draft = false, string? digest = null,
                    string assetName = "KiwiHub.exe", string? url = null, long? size = null, string body = "Notes **test**")
                {
                    url ??= upAssetUrl;
                    var digestJson = digest == null ? "null" : JsonSerializer.Serialize(digest);
                    return "{" +
                        "\"tag_name\":" + JsonSerializer.Serialize(tag) + "," +
                        "\"draft\":" + (draft ? "true" : "false") + "," +
                        "\"prerelease\":" + (prerel ? "true" : "false") + "," +
                        "\"body\":" + JsonSerializer.Serialize(body) + "," +
                        "\"html_url\":" + JsonSerializer.Serialize("https://github.com/banane-studio/KiwiHub/releases/tag/" + tag) + "," +
                        "\"assets\":[{\"name\":" + JsonSerializer.Serialize(assetName) + ",\"size\":" + (size ?? upPayload.Length) +
                        ",\"digest\":" + digestJson + ",\"browser_download_url\":" + JsonSerializer.Serialize(url) + "}]}";
                }
                string goodDigest = "sha256:" + upSha;

                var apiSeen = new List<string>();
                int apiCalls = 0;
                var goodRelease = ReleaseJson("v9.9.9", digest: goodDigest);
                Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> releaseSender = (req, _) =>
                {
                    apiCalls++;
                    apiSeen.Add(req.RequestUri!.Host + req.RequestUri.AbsolutePath + " auth=" + (req.Headers.Authorization != null));
                    return Task.FromResult(JsonResp(goodRelease));
                };
                var upNew = await AppUpdater.CheckAsync("0.20.0", releaseSender);
                Check(sb, ref errors, "MAJ KiwiHub : release stable plus recente detectee, notes et asset valide",
                    upNew.Checked && upNew.Available && upNew.LatestVersion == "9.9.9" && upNew.Notes == "Notes **test**"
                    && upNew.AssetName == "KiwiHub.exe" && upNew.AssetSize == upPayload.Length && upNew.Sha256 == upSha && upNew.Downloadable,
                    $"v={upNew.LatestVersion} dispo={upNew.Available} dl={upNew.Downloadable} msg={upNew.Message}");
                Check(sb, ref errors, "MAJ KiwiHub : API officielle uniquement, sans jeton (en-tete Authorization absent)",
                    apiCalls == 1 && apiSeen.Count == 1 && apiSeen[0].StartsWith("api.github.com/repos/banane-studio/KiwiHub/releases/latest", StringComparison.Ordinal) && apiSeen[0].EndsWith("auth=False", StringComparison.Ordinal),
                    string.Join(" | ", apiSeen));

                var upSame = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.20.0", digest: goodDigest))));
                var upOld = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.19.1", digest: goodDigest))));
                var upPre = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", prerel: true, digest: goodDigest))));
                var upDraft = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", draft: true, digest: goodDigest))));
                var upBeta = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9-beta", digest: goodDigest))));
                Check(sb, ref errors, "MAJ KiwiHub : meme version, ancienne, prerelease, brouillon et tag non stable ignores",
                    !upSame.Available && !upOld.Available && !upPre.Available && !upDraft.Available && !upBeta.Available,
                    $"same={upSame.Available} old={upOld.Available} pre={upPre.Available} draft={upDraft.Available} beta={upBeta.Available}");

                var upNoDigest = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: null))));
                var upBadDigest = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: "sha256:abc"))));
                var upWrongAlgo = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: "md5:" + tsMd5))));
                Check(sb, ref errors, "MAJ KiwiHub : digest absent, invalide ou mauvais algorithme -> telechargement refuse",
                    upNoDigest.Available && !upNoDigest.Downloadable && upNoDigest.Message.Contains("SHA256")
                    && upBadDigest.Available && !upBadDigest.Downloadable && upBadDigest.Message.Contains("SHA256")
                    && upWrongAlgo.Available && !upWrongAlgo.Downloadable && upWrongAlgo.Message.Contains("SHA256"),
                    $"{upNoDigest.Message} | {upBadDigest.Message}");

                var upNoAsset = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: goodDigest, assetName: "Autre.exe"))));
                var upTooBig = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: goodDigest, size: AppUpdater.MaxUpdateBytes + 1))));
                var upZeroSize = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: goodDigest, size: 0))));
                Check(sb, ref errors, "MAJ KiwiHub : asset absent, taille nulle ou hors plafond -> telechargement refuse",
                    upNoAsset.Available && !upNoAsset.Downloadable && upNoAsset.Message.Contains("Aucun asset")
                    && upTooBig.Available && !upTooBig.Downloadable && upTooBig.Message.Contains("Taille")
                    && upZeroSize.Available && !upZeroSize.Downloadable && upZeroSize.Message.Contains("Taille"),
                    $"{upNoAsset.Message} | {upTooBig.Message}");

                var upHostBad = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: goodDigest, url: "https://evil.example/KiwiHub.exe"))));
                var upHttpBad = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: goodDigest, url: "http://github.com/banane-studio/KiwiHub/releases/download/v9.9.9/KiwiHub.exe"))));
                var upUserBad = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v9.9.9", digest: goodDigest, url: "https://user:pass@github.com/banane-studio/KiwiHub/releases/download/v9.9.9/KiwiHub.exe"))));
                Check(sb, ref errors, "MAJ KiwiHub : URL d'asset hors hotes autorises, http ou avec identifiants refusee",
                    upHostBad.Available && !upHostBad.Downloadable && upHostBad.Message.Contains("non autorisee")
                    && upHttpBad.Available && !upHttpBad.Downloadable && upHttpBad.Message.Contains("non autorisee")
                    && upUserBad.Available && !upUserBad.Downloadable && upUserBad.Message.Contains("identifiants"),
                    $"{upHostBad.Message} | {upHttpBad.Message} | {upUserBad.Message}");

                // 0.20.1 : redirection officielle GitHub release-assets.githubusercontent.com + hotes usurpes / port
                string upReleaseAssetUrl = "https://release-assets.githubusercontent.com/github-production-release-asset/asset?X-Amz=1";
                var up201 = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.20.1", digest: goodDigest, url: upReleaseAssetUrl))));
                Check(sb, ref errors, "MAJ KiwiHub : 0.20.0 detecte la release 0.20.1 servie par release-assets.githubusercontent.com",
                    up201.Checked && up201.Available && up201.LatestVersion == "0.20.1" && up201.Downloadable && up201.Sha256 == upSha,
                    $"v={up201.LatestVersion} dispo={up201.Available} dl={up201.Downloadable} msg={up201.Message}");

                var upEvilPrefix = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.20.1", digest: goodDigest, url: "https://evil-githubusercontent.com/KiwiHub.exe"))));
                var upEvilSuffix = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.20.1", digest: goodDigest, url: "https://githubusercontent.com.evil.com/KiwiHub.exe"))));
                var upEvilTwin = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.20.1", digest: goodDigest, url: "https://release-assets.githubusercontent.com.evil.com/KiwiHub.exe"))));
                var upPortBad = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.20.1", digest: goodDigest, url: "https://github.com:8443/banane-studio/KiwiHub/releases/download/v0.20.1/KiwiHub.exe"))));
                var upReleaseHttp = await AppUpdater.CheckAsync("0.20.0", (_, _) => Task.FromResult(JsonResp(ReleaseJson("v0.20.1", digest: goodDigest, url: "http://release-assets.githubusercontent.com/KiwiHub.exe"))));
                Check(sb, ref errors, "MAJ KiwiHub : hotes usurpes (evil-githubusercontent.com, githubusercontent.com.evil.com), http et port inattendu refuses",
                    !upEvilPrefix.Downloadable && !upEvilSuffix.Downloadable && !upEvilTwin.Downloadable && !upPortBad.Downloadable && !upReleaseHttp.Downloadable
                    && upPortBad.Message.Contains("port"),
                    $"{upEvilPrefix.Message} | {upEvilSuffix.Message} | {upEvilTwin.Message} | {upPortBad.Message} | {upReleaseHttp.Message}");

                string allowPosReason = "";
                bool allowPos = AppUpdater.AssetHosts.Contains("github.com") && AppUpdater.AssetHosts.Contains("objects.githubusercontent.com")
                    && AppUpdater.AssetHosts.Contains("release-assets.githubusercontent.com") && AppUpdater.AssetHosts.Count == 3
                    && HttpDownloader.IsAllowedHttpsUri(new Uri("https://github.com/banane-studio/KiwiHub/releases/download/v0.20.1/KiwiHub.exe"), AppUpdater.AssetHosts, out _)
                    && HttpDownloader.IsAllowedHttpsUri(new Uri("https://objects.githubusercontent.com/asset"), AppUpdater.AssetHosts, out _)
                    && HttpDownloader.IsAllowedHttpsUri(new Uri(upReleaseAssetUrl), AppUpdater.AssetHosts, out allowPosReason);
                Check(sb, ref errors, "Liste blanche MAJ : les 3 hotes officiels (dont release-assets) sont acceptes en HTTPS",
                    allowPos, allowPosReason);

                string allowBad1 = "", allowBad2 = "", allowBad3 = "", allowBad4 = "", allowBad5 = "", allowBad6 = "";
                bool allowNeg = !HttpDownloader.IsAllowedHttpsUri(new Uri("https://evil-githubusercontent.com/KiwiHub.exe"), AppUpdater.AssetHosts, out allowBad1)
                    && !HttpDownloader.IsAllowedHttpsUri(new Uri("https://githubusercontent.com.evil.com/KiwiHub.exe"), AppUpdater.AssetHosts, out allowBad2)
                    && !HttpDownloader.IsAllowedHttpsUri(new Uri("https://release-assets.githubusercontent.com.evil.com/KiwiHub.exe"), AppUpdater.AssetHosts, out allowBad3)
                    && !HttpDownloader.IsAllowedHttpsUri(new Uri("http://github.com/KiwiHub.exe"), AppUpdater.AssetHosts, out allowBad4)
                    && !HttpDownloader.IsAllowedHttpsUri(new Uri("https://github.com:8443/KiwiHub.exe"), AppUpdater.AssetHosts, out allowBad5)
                    && !HttpDownloader.IsAllowedHttpsUri(new Uri("https://user@github.com/KiwiHub.exe"), AppUpdater.AssetHosts, out allowBad6)
                    && allowBad1.Contains("non autoris") && allowBad2.Contains("non autoris") && allowBad3.Contains("non autoris")
                    && allowBad4.Contains("HTTPS") && allowBad5.Contains("port") && allowBad6.Contains("identifiants");
                Check(sb, ref errors, "Liste blanche MAJ : suffixes usurpes, http, port inattendu et identifiants refuses (egalite stricte)",
                    allowNeg, $"{allowBad1} | {allowBad2} | {allowBad3} | {allowBad4} | {allowBad5} | {allowBad6}");

                int apiRedirectCalls = 0;
                string apiRedirectMsg = "";
                try
                {
                    await AppUpdater.CheckAsync("0.20.0", (_, _) =>
                    {
                        apiRedirectCalls++;
                        var rr = new HttpResponseMessage(HttpStatusCode.Found);
                        rr.Headers.Location = new Uri("https://evil.example/release.json");
                        return Task.FromResult(rr);
                    });
                }
                catch (InvalidOperationException ex) { apiRedirectMsg = ex.Message; }
                Check(sb, ref errors, "MAJ KiwiHub : redirection de l'API vers un autre hote refusee sans la suivre",
                    apiRedirectCalls == 1 && apiRedirectMsg.Contains("refusee"), $"calls={apiRedirectCalls} msg={apiRedirectMsg}");

                // Telechargement direct verifie SHA256 (sans bridge)
                string directDir = Path.Combine(testRoot, "update-direct");
                Directory.CreateDirectory(directDir);
                var directGood = Path.Combine(directDir, "KiwiHub.exe");
                string directErr = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directGood, AppUpdater.MaxUpdateBytes, upSha, upPayload.Length, AppUpdater.AssetHosts,
                        (_, _) => Task.FromResult(BytesResp(upPayload)));
                }
                catch (Exception ex) { directErr = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : SHA256 correct -> fichier ecrit, aucun .part",
                    directErr == "" && File.Exists(directGood) && File.ReadAllBytes(directGood).SequenceEqual(upPayload) && !File.Exists(directGood + ".part"), directErr);

                var directBad = Path.Combine(directDir, "bad.exe");
                string directBadMsg = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directBad, AppUpdater.MaxUpdateBytes, new string('0', 64), upPayload.Length, AppUpdater.AssetHosts,
                        (_, _) => Task.FromResult(BytesResp(upPayload)));
                }
                catch (Exception ex) { directBadMsg = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : SHA256 different -> refus, fichier et .part absents",
                    directBadMsg.Contains("SHA256 invalide") && !File.Exists(directBad) && !File.Exists(directBad + ".part"), directBadMsg);

                var directNoSha = Path.Combine(directDir, "nosha.exe");
                int noShaCalls = 0;
                string directNoShaMsg = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directNoSha, AppUpdater.MaxUpdateBytes, "", upPayload.Length, AppUpdater.AssetHosts,
                        (_, _) => { noShaCalls++; return Task.FromResult(BytesResp(upPayload)); });
                }
                catch (Exception ex) { directNoShaMsg = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : SHA256 absent -> refus immediat sans requete",
                    directNoShaMsg.Contains("SHA256") && noShaCalls == 0 && !File.Exists(directNoSha) && !File.Exists(directNoSha + ".part"), directNoShaMsg);

                var directBig = Path.Combine(directDir, "big.exe");
                int bigCalls = 0;
                string directBigMsg = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directBig, 4, upSha, 4, AppUpdater.AssetHosts,
                        (_, _) => { bigCalls++; return Task.FromResult(BytesResp(upPayload)); });
                }
                catch (Exception ex) { directBigMsg = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : plafond de taille depasse -> refus, aucun fichier ni .part",
                    directBigMsg.Length > 0 && !File.Exists(directBig) && !File.Exists(directBig + ".part") && bigCalls == 1, directBigMsg);

                var directRedirBad = Path.Combine(directDir, "redir-bad.exe");
                int redirBadCalls = 0;
                string directRedirBadMsg = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directRedirBad, AppUpdater.MaxUpdateBytes, upSha, upPayload.Length, AppUpdater.AssetHosts,
                        (req, _) =>
                        {
                            redirBadCalls++;
                            if (req.RequestUri!.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                            {
                                var rr = new HttpResponseMessage(HttpStatusCode.Found);
                                rr.Headers.Location = new Uri("https://evil-githubusercontent.com/asset");
                                return Task.FromResult(rr);
                            }
                            return Task.FromResult(BytesResp(upPayload));
                        });
                }
                catch (Exception ex) { directRedirBadMsg = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : redirection vers un hote non autorise refusee, non suivie, .part supprime",
                    redirBadCalls == 1 && directRedirBadMsg.Contains("refusee") && !File.Exists(directRedirBad) && !File.Exists(directRedirBad + ".part"),
                    $"calls={redirBadCalls} msg={directRedirBadMsg}");

                var directRedirOk = Path.Combine(directDir, "redir-ok.exe");
                int redirOkCalls = 0;
                string directRedirOkErr = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directRedirOk, AppUpdater.MaxUpdateBytes, upSha, upPayload.Length, AppUpdater.AssetHosts,
                        (req, _) =>
                        {
                            redirOkCalls++;
                            if (req.RequestUri!.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                            {
                                var rr = new HttpResponseMessage(HttpStatusCode.Found);
                                rr.Headers.Location = new Uri("https://objects.githubusercontent.com/asset");
                                return Task.FromResult(rr);
                            }
                            return Task.FromResult(BytesResp(upPayload));
                        });
                }
                catch (Exception ex) { directRedirOkErr = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : redirection HTTPS vers objects.githubusercontent.com autorisee",
                    directRedirOkErr == "" && redirOkCalls == 2 && File.Exists(directRedirOk) && !File.Exists(directRedirOk + ".part"), directRedirOkErr);

                var directRedirRelease = Path.Combine(directDir, "redir-release-assets.exe");
                int redirReleaseCalls = 0;
                string directRedirReleaseErr = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directRedirRelease, AppUpdater.MaxUpdateBytes, upSha, upPayload.Length, AppUpdater.AssetHosts,
                        (req, _) =>
                        {
                            redirReleaseCalls++;
                            if (req.RequestUri!.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                            {
                                var rr = new HttpResponseMessage(HttpStatusCode.Found);
                                rr.Headers.Location = new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/asset?X-Amz=1");
                                return Task.FromResult(rr);
                            }
                            if (req.RequestUri!.Host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                                return Task.FromResult(BytesResp(upPayload));
                            throw new InvalidOperationException("hote inattendu " + req.RequestUri!.Host);
                        });
                }
                catch (Exception ex) { directRedirReleaseErr = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : redirection GitHub vers release-assets.githubusercontent.com suivie et SHA256 verifie",
                    directRedirReleaseErr == "" && redirReleaseCalls == 2 && File.Exists(directRedirRelease)
                    && File.ReadAllBytes(directRedirRelease).SequenceEqual(upPayload) && !File.Exists(directRedirRelease + ".part"),
                    $"calls={redirReleaseCalls} err={directRedirReleaseErr}");

                var directRedirLoop = Path.Combine(directDir, "redir-loop.exe");
                int redirLoopCalls = 0;
                string directRedirLoopMsg = "";
                try
                {
                    await HttpDownloader.DownloadToPathVerifiedSha256Async(upAssetUrl, directRedirLoop, AppUpdater.MaxUpdateBytes, upSha, upPayload.Length, AppUpdater.AssetHosts,
                        (_, _) =>
                        {
                            redirLoopCalls++;
                            var rr = new HttpResponseMessage(HttpStatusCode.Found);
                            rr.Headers.Location = new Uri("https://objects.githubusercontent.com/asset");
                            return Task.FromResult(rr);
                        });
                }
                catch (Exception ex) { directRedirLoopMsg = ex.Message; }
                Check(sb, ref errors, "MAJ telechargement : plus de 5 redirections -> refus, .part supprime",
                    redirLoopCalls == 6 && directRedirLoopMsg.Contains("redirection") && !File.Exists(directRedirLoop) && !File.Exists(directRedirLoop + ".part"),
                    $"calls={redirLoopCalls} msg={directRedirLoopMsg}");

                // Remplacement : ApplyFiles (succes + echec sans toucher a l'ancienne version) et RunHelper
                string repDir = Path.Combine(testRoot, "update-replace");
                Directory.CreateDirectory(repDir);
                string repTarget = Path.Combine(repDir, "KiwiHub.exe");
                string repNew = Path.Combine(repDir, AppUpdater.StagedFileName);
                string repOld = Path.Combine(repDir, AppUpdater.OldFileName);
                File.WriteAllText(repTarget, "ancienne-version");
                File.WriteAllBytes(repNew, upPayload);
                bool repOk = AppUpdater.ApplyFiles(repTarget, repNew, repOld, out var repErr);
                bool repContent = File.ReadAllBytes(repTarget).SequenceEqual(upPayload) && File.ReadAllText(repOld) == "ancienne-version" && !File.Exists(repNew);
                Check(sb, ref errors, "MAJ remplacement : nouvel exe en place, ancienne version conservee dans KiwiHub.exe.old",
                    repOk && repErr == "" && repContent, $"ok={repOk} err={repErr} contenu={repContent}");

                string failDir = Path.Combine(testRoot, "update-fail");
                Directory.CreateDirectory(failDir);
                string failTarget = Path.Combine(failDir, "KiwiHub.exe");
                string failNew = Path.Combine(failDir, AppUpdater.StagedFileName);
                string failOldDir = Path.Combine(failDir, AppUpdater.OldFileName);
                Directory.CreateDirectory(failOldDir);
                File.WriteAllText(failTarget, "ancienne-version");
                File.WriteAllText(failNew, "nouvelle-version");
                bool failOk = AppUpdater.ApplyFiles(failTarget, failNew, failOldDir, out var failErr);
                Check(sb, ref errors, "MAJ remplacement : echec -> ancienne version intacte et erreur claire",
                    !failOk && failErr.Length > 0 && File.ReadAllText(failTarget) == "ancienne-version" && File.Exists(failNew), failErr);

                string restoreDir = Path.Combine(testRoot, "update-restore");
                Directory.CreateDirectory(restoreDir);
                string rsTarget = Path.Combine(restoreDir, "KiwiHub.exe");
                string rsNew = Path.Combine(restoreDir, AppUpdater.StagedFileName);
                string rsOld = Path.Combine(restoreDir, AppUpdater.OldFileName);
                File.WriteAllText(rsTarget, "ancienne-version-restauree");
                File.WriteAllText(rsNew, "nouvelle-version-a-restaurer");
                bool rsOk;
                string rsErr;
                AppUpdater.TestAfterBackupHook = t => { File.WriteAllText(t, "contenu-corrompu"); throw new IOException("echec simule apres sauvegarde"); };
                try { rsOk = AppUpdater.ApplyFiles(rsTarget, rsNew, rsOld, out rsErr); }
                finally { AppUpdater.TestAfterBackupHook = null; }
                Check(sb, ref errors, "MAJ remplacement : echec apres sauvegarde .old -> restauration de l'ancienne version",
                    !rsOk && rsErr.Contains("echec simule") && File.ReadAllText(rsTarget) == "ancienne-version-restauree"
                    && File.ReadAllText(rsOld) == "ancienne-version-restauree" && File.Exists(rsNew),
                    $"ok={rsOk} err={rsErr} cible={File.ReadAllText(rsTarget)}");

                string hrDir = Path.Combine(testRoot, "update-helper-restore");
                Directory.CreateDirectory(hrDir);
                string hrTarget = Path.Combine(hrDir, "KiwiHub.exe");
                string hrNew = Path.Combine(hrDir, AppUpdater.StagedFileName);
                string hrOld = Path.Combine(hrDir, AppUpdater.OldFileName);
                byte[] hrNewBytes = Encoding.UTF8.GetBytes("nouvelle-version-helper-restauree");
                string hrNewSha = Convert.ToHexString(SHA256.HashData(hrNewBytes)).ToLowerInvariant();
                File.WriteAllText(hrTarget, "ancienne-version-helper-restauree");
                File.WriteAllBytes(hrNew, hrNewBytes);
                int hrRc;
                AppUpdater.TestAfterBackupHook = t => { File.WriteAllText(t, "contenu-corrompu"); throw new IOException("echec simule helper"); };
                try { hrRc = AppUpdater.RunHelper(new[] { "--target=" + hrTarget, "--new=" + hrNew, "--old=" + hrOld, "--sha256=" + hrNewSha }); }
                finally { AppUpdater.TestAfterBackupHook = null; }
                Check(sb, ref errors, "MAJ helper : echec pendant le remplacement -> restauration depuis .old, code d'erreur",
                    hrRc != 0 && File.ReadAllText(hrTarget) == "ancienne-version-helper-restauree" && File.ReadAllText(hrOld) == "ancienne-version-helper-restauree",
                    $"rc={hrRc} cible={File.ReadAllText(hrTarget)}");

                string helperDir = Path.Combine(testRoot, "update-helper");
                Directory.CreateDirectory(helperDir);
                string hTarget = Path.Combine(helperDir, "KiwiHub.exe");
                string hNew = Path.Combine(helperDir, AppUpdater.StagedFileName);
                string hOld = Path.Combine(helperDir, AppUpdater.OldFileName);
                byte[] newExeBytes = Encoding.UTF8.GetBytes("nouvelle-version-helper");
                string newExeSha = Convert.ToHexString(SHA256.HashData(newExeBytes)).ToLowerInvariant();
                File.WriteAllText(hTarget, "ancienne-version-helper");
                File.WriteAllBytes(hNew, newExeBytes);
                int hRc = AppUpdater.RunHelper(new[] { "--target=" + hTarget, "--new=" + hNew, "--old=" + hOld, "--sha256=" + newExeSha });
                Check(sb, ref errors, "MAJ helper : SHA256 valide -> remplacement, ancienne sauvegarde, code 0",
                    hRc == 0 && File.ReadAllBytes(hTarget).SequenceEqual(newExeBytes) && File.ReadAllText(hOld) == "ancienne-version-helper" && !File.Exists(hNew),
                    $"rc={hRc}");

                string h2Target = Path.Combine(helperDir, "bad-target.exe");
                string h2New = Path.Combine(helperDir, "bad-new.exe");
                File.WriteAllText(h2Target, "ancienne-version-2");
                File.WriteAllBytes(h2New, newExeBytes);
                int h2Rc = AppUpdater.RunHelper(new[] { "--target=" + h2Target, "--new=" + h2New, "--sha256=" + new string('0', 64) });
                Check(sb, ref errors, "MAJ helper : SHA256 invalide -> remplacement annule, code d'erreur, cible inchangee",
                    h2Rc == 4 && File.ReadAllText(h2Target) == "ancienne-version-2" && File.Exists(h2New), $"rc={h2Rc}");

                // 0.20.2 : helper copie dans un dossier temporaire dedie, chemin/hash verifies, nettoyage, restauration + relance
                string hRoot = Path.GetFullPath(AppUpdater.HelperTempRoot);
                string goodHelperCandidate = Path.Combine(hRoot, Guid.NewGuid().ToString("N"), AppUpdater.HelperFileName);
                bool helperPathOk = AppUpdater.IsExpectedHelperPath(goodHelperCandidate)
                    && !AppUpdater.IsExpectedHelperPath(Path.Combine(helperDir, AppUpdater.HelperFileName))
                    && !AppUpdater.IsExpectedHelperPath(Path.Combine(hRoot, AppUpdater.HelperFileName))
                    && !AppUpdater.IsExpectedHelperPath(Path.Combine(hRoot, Guid.NewGuid().ToString("N"), "Autre.exe"))
                    && !AppUpdater.IsExpectedHelperPath(Path.Combine(hRoot, Guid.NewGuid().ToString("N"), "sous", AppUpdater.HelperFileName))
                    && !AppUpdater.IsPathInsideDirectory(goodHelperCandidate, helperDir);
                Check(sb, ref errors, "MAJ helper 0.20.2 : chemin attendu uniquement dans le dossier temporaire dedie (jamais dossier KiwiHub)", helperPathOk,
                    $"candidat={goodHelperCandidate}");

                string wrongSelfTarget = Path.Combine(helperDir, "self-check-target.exe");
                File.WriteAllText(wrongSelfTarget, "ancienne-version-self");
                int wrongSelfRc = AppUpdater.RunHelper(new[] { "--target=" + wrongSelfTarget, "--new=" + h2New, "--sha256=" + newExeSha, "--self-sha256=" + new string('a', 64) });
                Check(sb, ref errors, "MAJ helper 0.20.2 : helper hors dossier temporaire dedie refuse (chemin ou empreinte inattendu), cible intacte",
                    wrongSelfRc == 5 && File.ReadAllText(wrongSelfTarget) == "ancienne-version-self", $"rc={wrongSelfRc}");

                string procDir = Path.Combine(testRoot, "update-helper-proc");
                Directory.CreateDirectory(procDir);
                File.WriteAllText(Path.Combine(procDir, "portable.txt"), "");
                string procTarget = Path.Combine(procDir, "KiwiHub.exe");
                string procNew = Path.Combine(procDir, AppUpdater.StagedFileName);
                string procOld = Path.Combine(procDir, AppUpdater.OldFileName);
                byte[] procNewBytes = Encoding.UTF8.GetBytes("nouvelle-version-helper-processus-reel");
                string procSha = Convert.ToHexString(SHA256.HashData(procNewBytes)).ToLowerInvariant();
                File.WriteAllText(procTarget, "ancienne-version-helper-processus-reel");
                File.WriteAllBytes(procNew, procNewBytes);
                AppUpdater.LastPreparedHelperPath = null;
                bool procLaunched = AppUpdater.LaunchHelper(0, procTarget, procNew, procOld, procSha, out var procLaunchErr, relaunch: false);
                string? prepared = AppUpdater.LastPreparedHelperPath;
                string preparedDir = prepared != null ? Path.GetDirectoryName(prepared) ?? "" : "";
                bool procPreparedOk = procLaunched && !string.IsNullOrEmpty(prepared) && AppUpdater.IsExpectedHelperPath(prepared)
                    && !AppUpdater.IsPathInsideDirectory(prepared, procDir) && Directory.Exists(preparedDir);
                bool procReplaced = false;
                for (int i = 0; i < 75; i++)
                {
                    try
                    {
                        if (File.Exists(procTarget) && File.ReadAllBytes(procTarget).SequenceEqual(procNewBytes) && File.Exists(procOld)
                            && File.ReadAllText(procOld) == "ancienne-version-helper-processus-reel" && !File.Exists(procNew))
                        { procReplaced = true; break; }
                    }
                    catch { }
                    await Task.Delay(200);
                }
                Check(sb, ref errors, "MAJ helper 0.20.2 : processus reel lance depuis la copie temporaire dediee, remplacement effectue, .old conservee",
                    procPreparedOk && procReplaced, $"launch={procLaunched} err={procLaunchErr} prepared={prepared} replaced={procReplaced}");
                bool procCleaned = false;
                if (preparedDir.Length > 0)
                {
                    for (int i = 0; i < 75; i++)
                    {
                        if (!Directory.Exists(preparedDir)) { procCleaned = true; break; }
                        await Task.Delay(200);
                    }
                }
                Check(sb, ref errors, "MAJ helper 0.20.2 : dossier temporaire du helper nettoye apres usage",
                    procCleaned, $"dir={preparedDir} existe={Directory.Exists(preparedDir)}");

                string rfDir = Path.Combine(testRoot, "update-helper-fail-relaunch");
                Directory.CreateDirectory(rfDir);
                string rfTarget = Path.Combine(rfDir, "KiwiHub.exe");
                string rfNew = Path.Combine(rfDir, AppUpdater.StagedFileName);
                string rfOld = Path.Combine(rfDir, AppUpdater.OldFileName);
                byte[] rfNewBytes = Encoding.UTF8.GetBytes("nouvelle-version-echec-relance");
                string rfSha = Convert.ToHexString(SHA256.HashData(rfNewBytes)).ToLowerInvariant();
                File.WriteAllText(rfTarget, "ancienne-version-a-relancer");
                File.WriteAllBytes(rfNew, rfNewBytes);
                var rfRelaunched = new List<string>();
                var rfNotices = new List<string>();
                int rfRc;
                try
                {
                    AppUpdater.TestRelaunchOverride = t => { rfRelaunched.Add(t); return true; };
                    AppUpdater.TestFailureNoticeHook = m => rfNotices.Add(m);
                    AppUpdater.TestAfterBackupHook = t => { File.WriteAllText(t, "contenu-corrompu"); throw new IOException("echec simule relance"); };
                    rfRc = AppUpdater.RunHelper(new[] { "--target=" + rfTarget, "--new=" + rfNew, "--old=" + rfOld, "--sha256=" + rfSha, "--relaunch" });
                }
                finally
                {
                    AppUpdater.TestAfterBackupHook = null;
                    AppUpdater.TestRelaunchOverride = null;
                    AppUpdater.TestFailureNoticeHook = null;
                }
                string failedMarker = Path.Combine(AppPaths.Root, AppUpdater.UpdateFailedFileName);
                bool rfOk = rfRc == 1 && File.ReadAllText(rfTarget) == "ancienne-version-a-relancer" && File.ReadAllText(rfOld) == "ancienne-version-a-relancer"
                    && rfRelaunched.Count == 1 && rfRelaunched[0] == rfTarget
                    && rfNotices.Count == 1 && rfNotices[0].Contains("échoué") && rfNotices[0].Contains("restaurée et relancée") && rfNotices[0].Contains("echec simule relance")
                    && File.Exists(failedMarker) && File.ReadAllText(failedMarker).Contains("restaurée et relancée");
                Check(sb, ref errors, "MAJ helper 0.20.2 : echec -> ancienne version restauree, relancee, message clair utilisateur",
                    rfOk, $"rc={rfRc} relances={rfRelaunched.Count} notices={rfNotices.Count} msg={rfNotices.FirstOrDefault()}");

                // Commandes du pont : notes de version, verification 24 h / desactivation / silence, telechargement et installation
                string updateDir = Path.Combine(testRoot, "update-bridge");
                Directory.CreateDirectory(updateDir);
                string stagedPath = Path.Combine(updateDir, AppUpdater.StagedFileName);
                string targetPath = Path.Combine(updateDir, "KiwiHub.exe");
                string oldPath = Path.Combine(updateDir, AppUpdater.OldFileName);
                var helperCalls = new List<(int Pid, string Target, string NewExe, string OldExe, string Sha)>();
                AppUpdater.ExeDirOverride = updateDir;
                AppUpdater.HelperLauncherOverride = (pid, target, newExe, oldExe, sha2) =>
                {
                    helperCalls.Add((pid, target, newExe, oldExe, sha2));
                    return true;
                };
                string senderMode = "release";
                int assetCalls = 0;
                int bridgeApiCalls = 0;
                var bridgeRequestSeen = new List<string>();
                AppUpdater.TestSenderOverride = (req, _) =>
                {
                    if (senderMode == "offline") { bridgeApiCalls++; throw new HttpRequestException("reseau indisponible"); }
                    var host = req.RequestUri!.Host;
                    bridgeRequestSeen.Add(host + " auth=" + (req.Headers.Authorization != null));
                    if (host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
                    {
                        bridgeApiCalls++;
                        return Task.FromResult(JsonResp(goodRelease));
                    }
                    if (host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                    {
                        var rr = new HttpResponseMessage(HttpStatusCode.Found);
                        rr.Headers.Location = new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/asset?X-Amz=1");
                        return Task.FromResult(rr);
                    }
                    if (host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                    {
                        assetCalls++;
                        byte[] data = senderMode == "download-bad" ? Enumerable.Repeat((byte)'X', upPayload.Length).ToArray() : upPayload;
                        return Task.FromResult(BytesResp(data));
                    }
                    throw new InvalidOperationException("hote inattendu " + host);
                };
                try
                {
                    copy.AutoCheckAppUpdates = true;
                    copy.LastAppUpdateCheckUtc = null;
                    copy.LastSeenAppNotesVersion = null;
                    var upInit = await Call("init");
                    var upInitSettings = upInit.GetProperty("settings");
                    bool upStateDefaults = Str(upInit, "releaseNotes").Contains("## Nouveautés", StringComparison.Ordinal)
                        && Bool(upInitSettings, "autoCheckAppUpdates") && IsNull(upInitSettings, "lastSeenAppNotesVersion") && IsNull(upInitSettings, "lastAppUpdateCheckUtc");
                    Check(sb, ref errors, "MAJ pont init : notes de version exposees, verification active par defaut, aucun marqueur vu", upStateDefaults,
                        $"notes={Str(upInit, "releaseNotes").Length} auto={Bool(upInitSettings, "autoCheckAppUpdates")}");

                    var upSeenState = await Call("markAppNotesSeen");
                    var upSeenSettings = upSeenState.GetProperty("settings");
                    var persistSent = new List<string>();
                    var persistBridge = new AppBridge(copy, host, m => { lock (persistSent) persistSent.Add(m); });
                    await persistBridge.HandleMessageAsync(JsonSerializer.Serialize(new { id = "persist-1", cmd = "markAppNotesSeen", args = new { } }));
                    var upSeenReload = SettingsStore.Load();
                    Check(sb, ref errors, "MAJ notes : markAppNotesSeen mémorise la version vue dans les reglages (persistant)",
                        Str(upSeenSettings, "lastSeenAppNotesVersion") == "0.22.1" && copy.LastSeenAppNotesVersion == "0.22.1" && upSeenReload.LastSeenAppNotesVersion == "0.22.1",
                        $"etat={Str(upSeenSettings, "lastSeenAppNotesVersion")} disque={upSeenReload.LastSeenAppNotesVersion}");

                    string rawCheck = await RawCall("checkAppUpdate", new { auto = true });
                    JsonElement au1;
                    using (var upDoc = JsonDocument.Parse(rawCheck)) au1 = upDoc.RootElement.GetProperty("data").Clone();
                    bool au1Ok = Bool(au1, "checked") && Bool(au1, "available") && Str(au1, "latestVersion") == "9.9.9"
                        && Str(au1, "notes") == "Notes **test**" && Str(au1, "assetName") == "KiwiHub.exe" && Int(au1, "assetSize") == upPayload.Length
                        && Bool(au1, "downloadable") && !Bool(au1, "downloaded") && bridgeApiCalls == 1;
                    bool auStamp = copy.LastAppUpdateCheckUtc.HasValue && (DateTime.UtcNow - copy.LastAppUpdateCheckUtc.Value).TotalSeconds < 15;
                    bool auNoLeak = !rawCheck.Contains(upAssetUrl, StringComparison.Ordinal) && !rawCheck.Contains(upSha, StringComparison.Ordinal)
                        && !rawCheck.Contains("browser_download_url", StringComparison.Ordinal) && !rawCheck.Contains("digest", StringComparison.OrdinalIgnoreCase);
                    Check(sb, ref errors, "MAJ pont : verification auto -> banniere disponible, date memorisee, URL/SHA256 absents de la reponse",
                        au1Ok && auStamp && auNoLeak, $"api={bridgeApiCalls} stamp={auStamp} fuite={!auNoLeak} msg={Str(au1, "message")}");

                    var au2 = await Call("checkAppUpdate", new { auto = true });
                    Check(sb, ref errors, "MAJ pont : deuxieme verification auto dans les 24 h ignoree (aucun appel API)",
                        !Bool(au2, "checked") && !Bool(au2, "available") && bridgeApiCalls == 1, $"api={bridgeApiCalls}");

                    var au3 = await Call("checkAppUpdate", new { auto = false });
                    Check(sb, ref errors, "MAJ pont : verification manuelle hors delai 24 h autorisee",
                        Bool(au3, "checked") && Bool(au3, "available") && bridgeApiCalls == 2, $"api={bridgeApiCalls}");

                    var stOff = await Call("saveSettings", new { autoCheckAppUpdates = false });
                    bool offSaved = !Bool(stOff.GetProperty("settings"), "autoCheckAppUpdates") && !copy.AutoCheckAppUpdates;
                    var auDisabled = await Call("checkAppUpdate", new { auto = true });
                    var auManualDisabled = await Call("checkAppUpdate", new { auto = false });
                    Check(sb, ref errors, "MAJ pont : reglage desactive -> verification auto ignoree, verification manuelle toujours possible",
                        offSaved && !Bool(auDisabled, "checked") && Bool(auManualDisabled, "checked") && Bool(auManualDisabled, "available") && bridgeApiCalls == 3,
                        $"enregistre={offSaved} api={bridgeApiCalls}");
                    _ = await Call("saveSettings", new { autoCheckAppUpdates = true });

                    copy.LastAppUpdateCheckUtc = DateTime.UtcNow.AddHours(-25);
                    var auAfter24 = await Call("checkAppUpdate", new { auto = true });
                    Check(sb, ref errors, "MAJ pont : verification auto a nouveau autorisee apres 24 h",
                        Bool(auAfter24, "checked") && Bool(auAfter24, "available") && bridgeApiCalls == 4
                        && copy.LastAppUpdateCheckUtc.HasValue && (DateTime.UtcNow - copy.LastAppUpdateCheckUtc.Value).TotalSeconds < 15,
                        $"api={bridgeApiCalls}");

                    copy.LastAppUpdateCheckUtc = null;
                    senderMode = "offline";
                    string rawOffline = await RawCall("checkAppUpdate", new { auto = true });
                    JsonElement auOffline;
                    using (var offDoc = JsonDocument.Parse(rawOffline)) auOffline = offDoc.RootElement.GetProperty("data").Clone();
                    var auOfflineManual = await Call("checkAppUpdate", new { auto = false });
                    Check(sb, ref errors, "MAJ pont : reseau indisponible -> silence en auto, message sobre en manuel",
                        Bool(auOffline, "checked") && !Bool(auOffline, "available") && Str(auOffline, "message") == ""
                        && !Bool(auOfflineManual, "available") && Str(auOfflineManual, "message").Contains("impossible"),
                        $"auto='{Str(auOffline, "message")}' manuel='{Str(auOfflineManual, "message")}'");

                    senderMode = "release";
                    copy.LastAppUpdateCheckUtc = null;
                    var auReady = await Call("checkAppUpdate", new { auto = false });
                    Check(sb, ref errors, "MAJ pont : nouvelle verification prete pour telechargement", Bool(auReady, "downloadable"));

                    senderMode = "download-bad";
                    string errBadDl = await CallError("downloadAppUpdate");
                    Check(sb, ref errors, "MAJ pont : SHA256 du telechargement invalide -> refus clair, .new et .part supprimes",
                        errBadDl.Contains("SHA256") && !File.Exists(stagedPath) && !File.Exists(stagedPath + ".part") && assetCalls == 1,
                        $"err={errBadDl} assets={assetCalls}");

                    senderMode = "download-good";
                    string rawDl = await RawCall("downloadAppUpdate", null);
                    JsonElement dlData;
                    using (var dlDoc = JsonDocument.Parse(rawDl)) dlData = dlDoc.RootElement.GetProperty("data").Clone();
                    bool dlOk = Bool(dlData, "downloaded") && File.Exists(stagedPath) && File.ReadAllBytes(stagedPath).SequenceEqual(upPayload)
                        && !File.Exists(stagedPath + ".part") && assetCalls == 2
                        && !rawDl.Contains(upAssetUrl, StringComparison.Ordinal) && !rawDl.Contains(upSha, StringComparison.Ordinal);
                    Check(sb, ref errors, "MAJ pont : telechargement verifie -> KiwiHub.exe.new pret, aucune URL/SHA256 exposee", dlOk, $"assets={assetCalls}");

                    File.WriteAllText(stagedPath, "fichier-altere");
                    int closeBeforeTamper = host.CloseForUpdateCalls;
                    string errTamper = await CallError("applyAppUpdate");
                    Check(sb, ref errors, "MAJ pont : fichier telecharge altere -> installation refusee, fermeture non declenchee, .new supprime",
                        errTamper.Contains("SHA256") && host.CloseForUpdateCalls == closeBeforeTamper && helperCalls.Count == 0 && !File.Exists(stagedPath),
                        $"err={errTamper} closes={host.CloseForUpdateCalls}");

                    _ = await Call("downloadAppUpdate");
                    File.WriteAllText(targetPath, "ancienne-version-bridge");
                    string rawApply = await RawCall("applyAppUpdate", null);
                    using (var apDoc = JsonDocument.Parse(rawApply))
                    {
                        var apRoot = apDoc.RootElement;
                        bool applyOk = apRoot.GetProperty("ok").GetBoolean();
                        bool helperCaptured = helperCalls.Count == 1 && helperCalls[0].Pid == Environment.ProcessId
                            && helperCalls[0].Target == targetPath && helperCalls[0].NewExe == stagedPath
                            && helperCalls[0].OldExe == oldPath && helperCalls[0].Sha == upSha;
                        Check(sb, ref errors, "MAJ pont : installation confirmee -> helper lance (pid, cibles, SHA256), fermeture demandee",
                            applyOk && helperCaptured && host.CloseForUpdateCalls == closeBeforeTamper + 1,
                            $"ok={applyOk} helper={helperCalls.Count} closes={host.CloseForUpdateCalls}");
                    }
                    bool simApplied = AppUpdater.ApplyFiles(targetPath, stagedPath, oldPath, out var simErr);
                    Check(sb, ref errors, "MAJ pont : remplacement simule par le helper -> nouvelle version en place, .old conservee",
                        simApplied && simErr == "" && File.ReadAllBytes(targetPath).SequenceEqual(upPayload)
                        && File.ReadAllText(oldPath) == "ancienne-version-bridge" && !File.Exists(stagedPath), simErr);

                    Check(sb, ref errors, "MAJ pont : aucune requete avec jeton (Authorization absent) et aucun secret dans le journal",
                        bridgeRequestSeen.All(r => r.EndsWith("auth=False", StringComparison.Ordinal))
                        && !bridgeRequestSeen.Any(r => r.Contains("evil", StringComparison.OrdinalIgnoreCase))
                        && !(File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains("Authorization", StringComparison.OrdinalIgnoreCase)),
                        string.Join(" | ", bridgeRequestSeen.Distinct()));
                }
                finally
                {
                    AppUpdater.TestSenderOverride = null;
                    AppUpdater.TestAfterBackupHook = null;
                    AppUpdater.ExeDirOverride = null;
                    AppUpdater.HelperLauncherOverride = null;
                    HttpDownloader.TestSenderOverride = null;
                    copy.AutoCheckAppUpdates = true;
                }
            }

            // ---- 0.20.3 : packages NXM (ZIP/7z/RAR/installeur/HTML/tronque), zip-slip, plafond et installeur non lance automatiquement ----
            {
                var pkgRoot = Path.Combine(testRoot, "packages-0203");
                Directory.CreateDirectory(pkgRoot);
                byte[] zipBytes = Convert.FromBase64String("UEsDBBQAAAAIAEOAIV6etHKbGgAAABgAAAAeAAAAQmVwSW5FeC9wbHVnaW5zL054bUZpeHR1cmUuZGxsy84sz9TNq8jVTcusKCktStUtSKzMyU9MAQBQSwECFAAUAAAACABDgCFenrRymxoAAAAYAAAAHgAAAAAAAAAAAAAAgAEAAAAAQmVwSW5FeC9wbHVnaW5zL054bUZpeHR1cmUuZGxsUEsFBgAAAAABAAEATAAAAFYAAAAAAA==");
                byte[] sevenZipBytes = Convert.FromBase64String("N3q8ryccAAR2B+w2nwAAAAAAAAAiAAAAAAAAAJq+ZhwBABdraXdpLW54bS1maXh0dXJlLXBheWxvYWQAAACBMweuD8/Hr2gP6+qcvzY9/nXb5igBE5gAiblUDHyEIDg/3VMCY3W/YMnPcbmGUOaZ3dTlGXFHc25/KZBJGKMsuAcHSfhIuisClX8bh+TQ4hAjMNuJU19b+oVDpyeY9FNV2Ve5Nl1pjJT4bbtEZmP2Bmi4aFjm3LTBUESR9X2WSQAXBhwBCYCDAAcLAQABIwMBAQVdABAAAAyA0goB4R8RugAA");
                byte[] rarBytes = Convert.FromBase64String("UmFyIRoHAQAzkrXlCgEFBgAFAQGAgAAEpf0IOgIDC5gABJgAIJ60cpuAAAAeQmVwSW5FeC9wbHVnaW5zL054bUZpeHR1cmUuZGxsCgMCNRP7EAGa3QFraXdpLW54bS1maXh0dXJlLXBheWxvYWQ7kbv8JQIDCwABABCAAAAPQmVwSW5FeC9wbHVnaW5zCgMCNRP7EAGa3QF5IVdgHQIDCwABABCAAAAHQmVwSW5FeAoDAqA5+hABmt0BHXdWUQMFBAA=");
                byte[] mzBytes = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0x69, 0x6E, 0x73, 0x74, 0x61, 0x6C, 0x6C, 0x65, 0x72, 0x2D, 0x66, 0x69, 0x78, 0x74, 0x75, 0x72, 0x65 };
                byte[] htmlBytes = Encoding.UTF8.GetBytes("\uFEFF  <!DOCTYPE html><html><body>Page de telechargement</body></html>");
                byte[] unknownBytes = Encoding.UTF8.GetBytes("simple texte qui n'est ni une archive ni un installeur");
                string WritePkg(string name, byte[] data) { var p = Path.Combine(pkgRoot, name); File.WriteAllBytes(p, data); return p; }
                var fZip = WritePkg("fixture.zip", zipBytes);
                var f7z = WritePkg("fixture.7z", sevenZipBytes);
                var fRar = WritePkg("fixture.rar", rarBytes);
                var fMz = WritePkg("fixture.exe", mzBytes);
                var fHtml = WritePkg("fixture.html", htmlBytes);
                var fEmpty = WritePkg("vide.bin", Array.Empty<byte>());
                var fUnknown = WritePkg("inconnu.bin", unknownBytes);
                bool detectOk = ModPackages.Detect(fZip) == ModPackageKind.Zip && ModPackages.Detect(f7z) == ModPackageKind.SevenZip
                    && ModPackages.Detect(fRar) == ModPackageKind.Rar && ModPackages.Detect(fMz) == ModPackageKind.Installer
                    && ModPackages.Detect(fHtml) == ModPackageKind.Html && ModPackages.Detect(fEmpty) == ModPackageKind.Empty
                    && ModPackages.Detect(fUnknown) == ModPackageKind.Unknown && ModPackages.Detect(Path.Combine(pkgRoot, "absent.bin")) == ModPackageKind.Empty;
                Check(sb, ref errors, "NXM packages : type reel detecte par octets (ZIP, 7Z, RAR, EXE MZ, HTML, vide, inconnu, absent)",
                    detectOk, $"zip={ModPackages.Detect(fZip)} 7z={ModPackages.Detect(f7z)} rar={ModPackages.Detect(fRar)} mz={ModPackages.Detect(fMz)} html={ModPackages.Detect(fHtml)} vide={ModPackages.Detect(fEmpty)} inconnu={ModPackages.Detect(fUnknown)}");

                bool TryExtractPkg(ModPackageKind kind, byte[] data, string tag, out string detail)
                {
                    var ext = kind == ModPackageKind.SevenZip ? ".7z" : kind == ModPackageKind.Rar ? ".rar" : ".zip";
                    var arc = WritePkg("arc-" + tag + ext, data);
                    var dest = Path.Combine(pkgRoot, "out-" + tag);
                    try
                    {
                        var files = ModManager.ExtractPackage(arc, kind, dest);
                        var target = Path.Combine(dest, "BepInEx", "plugins", "NxmFixture.dll");
                        bool ok = files.Count > 0 && File.Exists(target) && File.ReadAllText(target) == "kiwi-nxm-fixture-payload";
                        detail = ok ? "" : "files=" + string.Join(",", files) + " target=" + File.Exists(target);
                        return ok;
                    }
                    catch (Exception ex) { detail = ex.Message; return false; }
                }
                bool exZipOk = TryExtractPkg(ModPackageKind.Zip, zipBytes, "zip", out var exZipMsg);
                bool ex7zOk = TryExtractPkg(ModPackageKind.SevenZip, sevenZipBytes, "7z", out var ex7zMsg);
                bool exRarOk = TryExtractPkg(ModPackageKind.Rar, rarBytes, "rar", out var exRarMsg);
                Check(sb, ref errors, "NXM packages : extraction ZIP, 7z et RAR via SharpCompress (meme contenu BepInEx/plugins)",
                    exZipOk && ex7zOk && exRarOk, $"zip={exZipOk} {exZipMsg} | 7z={ex7zOk} {ex7zMsg} | rar={exRarOk} {exRarMsg}");

                var evilZip = Path.Combine(pkgRoot, "evil.zip");
                using (var z = System.IO.Compression.ZipFile.Open(evilZip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var e = z.CreateEntry("../outside-0203.txt");
                    using (var w = new StreamWriter(e.Open())) w.Write("evil");
                    var safe = z.CreateEntry("BepInEx/plugins/Ok.dll");
                    using (var w2 = new StreamWriter(safe.Open())) w2.Write("ok");
                }
                var evilDest = Path.Combine(pkgRoot, "out-evil");
                string zipSlipMsg = "";
                try { ModManager.ExtractZip(evilZip, evilDest); } catch (Exception ex) { zipSlipMsg = ex.Message; }
                bool zipSlipOk = zipSlipMsg.Contains("dangereux") && !File.Exists(Path.Combine(pkgRoot, "outside-0203.txt"))
                    && ModManager.SafeRelative("../outside-0203.txt") == null && ModManager.SafeRelative("/abs-outside.txt") == null
                    && ModManager.SafeRelative("C:\\outside.txt") == null && ModManager.SafeRelative("..\\outside.txt") == null;
                Check(sb, ref errors, "NXM packages : zip-slip (../, chemin absolu, lecteur) refuse et rien hors de la cible",
                    zipSlipOk, zipSlipMsg);

                var badZip = WritePkg("corrompu.zip", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE });
                string badArcMsg = "";
                try { ModManager.ExtractPackage(badZip, ModPackageKind.Zip, Path.Combine(pkgRoot, "out-bad")); badArcMsg = "ACCEPTE"; }
                catch (ModPackageFormatException ex) { badArcMsg = ex.Message; }
                catch (Exception ex) { badArcMsg = ex.Message; }
                Check(sb, ref errors, "NXM packages : archive ZIP corrompue -> format non pris en charge / archive invalide avec type",
                    badArcMsg.Contains("format non pris en charge") && badArcMsg.Contains("ZIP"), badArcMsg);

                var capZip = Path.Combine(pkgRoot, "trop-entrees.zip");
                using (var z = System.IO.Compression.ZipFile.Open(capZip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    for (int i = 0; i < ModManager.MaxZipEntries + 1; i++) z.CreateEntry("f" + i + ".txt");
                }
                string capMsg = "";
                try { ModManager.ExtractZip(capZip, Path.Combine(pkgRoot, "out-cap")); capMsg = "ACCEPTE"; }
                catch (Exception ex) { capMsg = ex.Message; }
                Check(sb, ref errors, "NXM packages : plafond de 20000 entrees refuse (ZIP surcharge)",
                    capMsg.Contains("20000"), capMsg);

                var dlFolder = ModPackages.DownloadsFolder;
                Directory.CreateDirectory(dlFolder);
                var man1 = Path.Combine(dlFolder, "manuel-installeur.zip");
                File.WriteAllBytes(man1, mzBytes);
                var art1 = ModPackages.StoreInstaller(man1, "manuel-installeur.zip");
                var art2 = ModPackages.StoreInstaller(art1.Path, art1.FileName);
                var man3 = Path.Combine(dlFolder, "manuel-installeur.bin");
                File.WriteAllBytes(man3, mzBytes);
                var art3 = ModPackages.StoreInstaller(man3, "manuel-installeur.bin");
                var mzSha = Convert.ToHexString(SHA256.HashData(mzBytes)).ToLowerInvariant();
                bool storeOk = art1.FileName == "manuel-installeur.exe" && art1.Path == Path.Combine(dlFolder, "manuel-installeur.exe")
                    && !File.Exists(man1) && art1.Sha256 == mzSha && art1.SizeBytes == mzBytes.Length
                    && art2.Path == art1.Path && art2.FileName == "manuel-installeur.exe"
                    && art3.FileName == "manuel-installeur (2).exe" && art3.Path == Path.Combine(dlFolder, "manuel-installeur (2).exe");
                Check(sb, ref errors, "NXM packages : installeur conserve dans downloads en .exe force, SHA256, sans renommage inutile ni ecrasement",
                    storeOk, $"art1={art1.FileName} art2={art2.FileName} art3={art3.FileName} sha={art1.Sha256}");

                string truncDetail = "";
                bool truncDirectOk = false;
                var oldDlSender = HttpDownloader.TestDownloadSenderOverride;
                HttpDownloader.TestDownloadSenderOverride = (req, ct) =>
                {
                    var c = new ByteArrayContent(zipBytes, 0, 5);
                    c.Headers.ContentLength = zipBytes.Length;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = c });
                };
                try
                {
                    await HttpDownloader.DownloadPublishedWithoutHashesAsync("https://files.nexus-cdn.com/signed/direct-trunc.zip", "direct-trunc.zip", zipBytes.Length, NexusSource.DownloadHosts, null, default);
                    truncDetail = "ACCEPTE";
                }
                catch (InvalidDownloadException ex)
                {
                    truncDirectOk = ex.Message.Contains("tronqué") && !File.Exists(Path.Combine(dlFolder, "direct-trunc.zip.part")) && !File.Exists(Path.Combine(dlFolder, "direct-trunc.zip"));
                    truncDetail = ex.Message;
                }
                catch (Exception ex) { truncDetail = ex.GetType().Name + ": " + ex.Message; }
                finally { HttpDownloader.TestDownloadSenderOverride = oldDlSender; }
                Check(sb, ref errors, "NXM telechargement : Content-Length annonce superieur au flux recu -> fichier tronque refuse et .part supprime",
                    truncDirectOk, truncDetail);

                // Pipeline NXM complet simule (API Nexus + CDN factices), sans reseau ni lancement reel.
                string oldNxmDomain = copy.Games[0].NexusGameDomain ?? "";
                var oldNxOverride = AppBridge.TestNexusSourceOverride;
                var oldCdnOverride = HttpDownloader.TestDownloadSenderOverride;
                try
                {
                    const string testApiKey = "NEXUS-CLE-API-TEST-0203";
                    const string testNxmKey = "SECRET-NXM-KEY-0203";
                    NexusKeyStore.Save(testApiKey);
                    NexusKeyStore.ResetCacheForTests();
                    copy.Games[0].NexusGameDomain = "skyrimspecialedition";
                    byte[] cdnBytes = zipBytes;
                    long cdnDeclared = zipBytes.Length;
                    int cdnTruncateTo = 0;
                    string cdnFileName = "testmod-1.2.zip";
                    long versionSize = zipBytes.Length;
                    string versionLabel = "1.2";
                    int apiDownloadLinks = 0;
                    const string nxModJson = """{"data":{"id":"7318624273618","game_scoped_id":"12604","name":"Test Mod Nxm","version":"1.2","author":"Auteur Nexus","uploader":{"name":"Auteur Nexus"},"stats":{"downloads":42}}}""";
                    const string nxFilesJson = """{"data":{"mod_files":[{"id":"777","name":"testmod-1.2.zip","is_active":true}]}}""";
                    const string nxLinkJson = """{"data":{"links":[{"name":"CDN","short_name":"cdn","url":"https://files.nexus-cdn.com/signed/testmod-1.2.zip"}],"expires_at":"2030-01-01T00:00:00Z"}}""";
                    HttpResponseMessage NRespJson(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                    string VersionJson() => JsonSerializer.Serialize(new
                    {
                        data = new
                        {
                            id = "vid-555",
                            file = new { id = "777", name = cdnFileName },
                            position = "1",
                            game_scoped_id = "555",
                            name = "Test Mod " + versionLabel,
                            version = versionLabel,
                            category = "main",
                            uploaded_at = "2026-02-03T04:05:06Z",
                            manifest_url = (string?)null,
                            is_primary = true,
                            supports_mod_managers = true,
                            security_scan_status = "cleared",
                            size_in_bytes = versionSize
                        }
                    });
                    var nxTest = new NexusSource((req, ct) =>
                    {
                        var path = req.RequestUri!.AbsolutePath;
                        if (path == "/v3/games/skyrimspecialedition/mod-file-versions/555") return Task.FromResult(NRespJson(VersionJson()));
                        if (path == "/v3/games/skyrimspecialedition/mods/12604") return Task.FromResult(NRespJson(nxModJson));
                        if (path == "/v3/mods/7318624273618/files") return Task.FromResult(NRespJson(nxFilesJson));
                        if (path == "/v3/games/skyrimspecialedition/mod-file-versions/555/download-link") { apiDownloadLinks++; return Task.FromResult(NRespJson(nxLinkJson)); }
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"title\":\"Not Found\"}", Encoding.UTF8, "application/json") });
                    }, () => testApiKey);
                    AppBridge.TestNexusSourceOverride = nxTest;
                    HttpDownloader.TestDownloadSenderOverride = (req, ct) =>
                    {
                        var body = cdnTruncateTo > 0 ? new ByteArrayContent(cdnBytes, 0, Math.Min(cdnTruncateTo, cdnBytes.Length)) : new ByteArrayContent(cdnBytes);
                        body.Headers.ContentLength = cdnDeclared;
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
                    };

                    bool InstalledNxm(string expectedVersion)
                    {
                        foreach (var manifest in Directory.EnumerateFiles(profilesRoot, "installed.json", SearchOption.AllDirectories))
                        {
                            var dir = Path.GetDirectoryName(manifest) ?? "";
                            if (File.Exists(Path.Combine(dir, "BepInEx", "plugins", "NxmFixture.dll"))
                                && InstalledStore.Load(dir).Any(m => m.Source == "nexus" && m.VersionNumber == expectedVersion && m.Name == "Test Mod Nxm"))
                                return true;
                        }
                        return false;
                    }

                    var nxmTranscript = new StringBuilder();
                    async Task<JsonElement> RunNxmAsync()
                    {
                        const string nxmUrl = "nxm://skyrimspecialedition/mods/12604/files/555?key=SECRET-NXM-KEY-0203&expires=4102444800&user_id=42";
                        _ = await RawCall("webOpen", new { url = nxmUrl });
                        string found = "";
                        for (int i = 0; i < 800; i++)
                        {
                            lock (sent) found = sent.FirstOrDefault(m => m.Contains("\"event\":\"nexusNxmResult\"", StringComparison.Ordinal)) ?? "";
                            if (found.Length > 0) break;
                            await Task.Delay(15);
                        }
                        string all; lock (sent) all = string.Join("\n", sent);
                        lock (nxmTranscript) { nxmTranscript.AppendLine(all); if (found.Length > 0) nxmTranscript.AppendLine(found); }
                        if (found.Length == 0) return default;
                        using var doc = JsonDocument.Parse(found);
                        return doc.RootElement.TryGetProperty("data", out var data) ? data.Clone() : default;
                    }

                    cdnBytes = zipBytes; cdnDeclared = zipBytes.Length; cdnTruncateTo = 0; cdnFileName = "testmod-zip-1.2.zip"; versionSize = zipBytes.Length; versionLabel = "1.2";
                    var dZip = await RunNxmAsync();
                    bool nxmZipOk = dZip.ValueKind == JsonValueKind.Object && Bool(dZip, "ok") && Str(dZip, "errorKind") == ""
                        && Str(dZip, "message").Contains("installé") && InstalledNxm("1.2");
                    Check(sb, ref errors, "NXM pipeline : ZIP valide installe dans le profil (evenement nexusNxmResult ok)", nxmZipOk,
                        dZip.ValueKind == JsonValueKind.Object ? $"ok={Bool(dZip, "ok")} err={Str(dZip, "message")}" : "aucun evenement");

                    cdnBytes = sevenZipBytes; cdnDeclared = sevenZipBytes.Length; cdnTruncateTo = 0; cdnFileName = "testmod-7z-1.3.7z"; versionSize = sevenZipBytes.Length; versionLabel = "1.3";
                    var d7z = await RunNxmAsync();
                    bool nxm7zOk = d7z.ValueKind == JsonValueKind.Object && Bool(d7z, "ok") && InstalledNxm("1.3");
                    Check(sb, ref errors, "NXM pipeline : archive 7z installee dans le profil", nxm7zOk,
                        d7z.ValueKind == JsonValueKind.Object ? $"ok={Bool(d7z, "ok")} err={Str(d7z, "message")}" : "aucun evenement");

                    cdnBytes = rarBytes; cdnDeclared = rarBytes.Length; cdnTruncateTo = 0; cdnFileName = "testmod-rar-1.4.rar"; versionSize = rarBytes.Length; versionLabel = "1.4";
                    var dRar = await RunNxmAsync();
                    bool nxmRarOk = dRar.ValueKind == JsonValueKind.Object && Bool(dRar, "ok") && InstalledNxm("1.4");
                    Check(sb, ref errors, "NXM pipeline : archive RAR installee dans le profil", nxmRarOk,
                        dRar.ValueKind == JsonValueKind.Object ? $"ok={Bool(dRar, "ok")} err={Str(dRar, "message")}" : "aucun evenement");

                    cdnBytes = htmlBytes; cdnDeclared = htmlBytes.Length; cdnTruncateTo = 0; cdnFileName = "page-html-2.1.zip"; versionSize = htmlBytes.Length; versionLabel = "2.1";
                    var dHtml = await RunNxmAsync();
                    bool nxmHtmlOk = dHtml.ValueKind == JsonValueKind.Object && !Bool(dHtml, "ok") && Str(dHtml, "errorKind") == "invalid"
                        && Str(dHtml, "message").Contains("Téléchargement invalide") && Str(dHtml, "message").Contains("HTML")
                        && !File.Exists(Path.Combine(dlFolder, "page-html-2.1.zip"));
                    Check(sb, ref errors, "NXM pipeline : page HTML -> Telechargement invalide, temporaire supprime, jamais d'installation",
                        nxmHtmlOk, dHtml.ValueKind == JsonValueKind.Object ? $"kind={Str(dHtml, "errorKind")} msg={Str(dHtml, "message")}" : "aucun evenement");

                    cdnBytes = zipBytes; cdnDeclared = zipBytes.Length; cdnTruncateTo = 5; cdnFileName = "tronque-2.2.zip"; versionSize = zipBytes.Length; versionLabel = "2.2";
                    var dTrunc = await RunNxmAsync();
                    bool nxmTruncOk = dTrunc.ValueKind == JsonValueKind.Object && !Bool(dTrunc, "ok") && Str(dTrunc, "errorKind") == "invalid"
                        && Str(dTrunc, "message").Contains("tronqué") && !File.Exists(Path.Combine(dlFolder, "tronque-2.2.zip"))
                        && !File.Exists(Path.Combine(dlFolder, "tronque-2.2.zip.part"));
                    Check(sb, ref errors, "NXM pipeline : fichier tronque (Content-Length) -> Telechargement invalide et aucun temporaire restant",
                        nxmTruncOk, dTrunc.ValueKind == JsonValueKind.Object ? $"kind={Str(dTrunc, "errorKind")} msg={Str(dTrunc, "message")}" : "aucun evenement");

                    cdnBytes = unknownBytes; cdnDeclared = unknownBytes.Length; cdnTruncateTo = 0; cdnFileName = "inconnu-2.3.zip"; versionSize = unknownBytes.Length; versionLabel = "2.3";
                    var dUnknown = await RunNxmAsync();
                    bool nxmUnknownOk = dUnknown.ValueKind == JsonValueKind.Object && !Bool(dUnknown, "ok") && Str(dUnknown, "errorKind") == "format"
                        && Str(dUnknown, "message").Contains("format non pris en charge") && Str(dUnknown, "message").Contains("INCONNU")
                        && !File.Exists(Path.Combine(dlFolder, "inconnu-2.3.zip"));
                    Check(sb, ref errors, "NXM pipeline : format inconnu -> message format non pris en charge avec type, fichier supprime",
                        nxmUnknownOk, dUnknown.ValueKind == JsonValueKind.Object ? $"kind={Str(dUnknown, "errorKind")} msg={Str(dUnknown, "message")}" : "aucun evenement");

                    cdnBytes = mzBytes; cdnDeclared = mzBytes.Length; cdnTruncateTo = 0; cdnFileName = "installeur-2.0.zip"; versionSize = mzBytes.Length; versionLabel = "2.0";
                    var dInst = await RunNxmAsync();
                    JsonElement instDto = default;
                    if (dInst.ValueKind == JsonValueKind.Object && dInst.TryGetProperty("installer", out var instEl) && instEl.ValueKind == JsonValueKind.Object) instDto = instEl;
                    string instName = instDto.ValueKind == JsonValueKind.Object ? Str(instDto, "fileName") : "";
                    string instSha = instDto.ValueKind == JsonValueKind.Object ? Str(instDto, "sha256") : "";
                    long instSize = instDto.ValueKind == JsonValueKind.Object && instDto.TryGetProperty("sizeBytes", out var sizeEl) ? sizeEl.GetInt64() : -1;
                    string instPath = Path.Combine(dlFolder, instName);
                    bool instFileOk = instName.Length > 0 && File.Exists(instPath);
                    string instFileSha = instFileOk ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(instPath))).ToLowerInvariant() : "";
                    bool nxmInstallerOk = dInst.ValueKind == JsonValueKind.Object && !Bool(dInst, "ok") && Str(dInst, "errorKind") == "installer"
                        && Str(dInst, "message").Contains("Installeur détecté") && Str(dInst, "message").Contains("aucun lancement automatique")
                        && instName == "installeur-2.0.exe" && !File.Exists(Path.Combine(dlFolder, "installeur-2.0.zip"))
                        && instSize == mzBytes.Length && instSha == mzSha && instFileSha == mzSha
                        && host.ConfirmInstallerCalls == 0 && host.LaunchInstallerCalls == 0;
                    Check(sb, ref errors, "NXM pipeline : installeur MZ (meme annonce .zip) conserve en .exe dans downloads avec SHA256, aucun lancement automatique ni confirmation",
                        nxmInstallerOk, $"name={instName} size={instSize} sha={instSha} fileSha={instFileSha} confirm={host.ConfirmInstallerCalls} launch={host.LaunchInstallerCalls}");

                    host.LastOpenedFolder = null;
                    var openDlRes = await Call("openModDownloadsFolder");
                    bool openDlOk = Bool(openDlRes, "ok") && host.LastOpenedFolder == dlFolder;
                    Check(sb, ref errors, "NXM installeur : Ouvrir le dossier ouvre le dossier downloads de KiwiHub", openDlOk, host.LastOpenedFolder ?? "(vide)");

                    File.AppendAllText(instPath, "x");
                    int confirmBeforeTamper = host.ConfirmInstallerCalls;
                    string tamperMsg = await CallError("runPendingInstaller");
                    File.WriteAllBytes(instPath, mzBytes);
                    bool tamperOk = tamperMsg.Contains("modifié") && host.ConfirmInstallerCalls == confirmBeforeTamper && host.LaunchInstallerCalls == 0;
                    Check(sb, ref errors, "NXM installeur : fichier altere apres detection -> lancement refuse sans confirmation", tamperOk, tamperMsg);

                    host.NextConfirmInstaller = false;
                    var cancelRes = await Call("runPendingInstaller");
                    bool cancelOk = !Bool(cancelRes, "ok") && Str(cancelRes, "message").Contains("annulé") && host.ConfirmInstallerCalls == confirmBeforeTamper + 1 && host.LaunchInstallerCalls == 0;
                    Check(sb, ref errors, "NXM installeur : confirmation refusee -> aucun lancement", cancelOk,
                        $"ok={Bool(cancelRes, "ok")} msg={Str(cancelRes, "message")} confirm={host.ConfirmInstallerCalls} launch={host.LaunchInstallerCalls}");

                    host.NextConfirmInstaller = true;
                    var launchRes = await Call("runPendingInstaller");
                    bool launchOk = Bool(launchRes, "ok") && host.ConfirmInstallerCalls == confirmBeforeTamper + 2 && host.LaunchInstallerCalls == 1
                        && host.LastLaunchedInstaller == instPath && host.LastInstallerName == instName && host.LastInstallerSha == mzSha;
                    string afterLaunchMsg = await CallError("runPendingInstaller");
                    host.NextConfirmInstaller = false;
                    Check(sb, ref errors, "NXM installeur : confirmation explicite -> un seul lancement, puis plus aucun installeur en attente",
                        launchOk && afterLaunchMsg.Contains("Aucun installeur en attente"), $"launch={host.LaunchInstallerCalls} msg={afterLaunchMsg}");

                    string eventsAll; lock (nxmTranscript) eventsAll = nxmTranscript.ToString();
                    string logAll = "";
                    try { if (File.Exists(AppPaths.LogFile)) logAll = File.ReadAllText(AppPaths.LogFile); } catch { }
                    var webStateAfterNxm = await Call("webState");
                    string webStateRaw = webStateAfterNxm.GetRawText();
                    string[] forbidden = { testApiKey, testNxmKey, "expires=", "user_id=", "nxm://skyrimspecialedition", "nxm://domaine-absent-test", "https://files.nexus-cdn.com/signed/", "signed/testmod" };
                    var leaked = forbidden.Where(f => eventsAll.Contains(f, StringComparison.Ordinal) || logAll.Contains(f, StringComparison.Ordinal)
                        || webStateRaw.Contains(f, StringComparison.Ordinal)).ToList();
                    string leakDetail = leaked.Count > 0 ? "fuite: " + string.Join(", ", leaked) : $"links={apiDownloadLinks} leaked=0";
                    Check(sb, ref errors, "NXM pipeline : aucune cle API/nxm, aucun parametre signe ni URL signee dans les evenements, messages, etat Web et journal",
                        leaked.Count == 0 && apiDownloadLinks >= 7 && !Str(webStateAfterNxm, "url").StartsWith("nxm", StringComparison.OrdinalIgnoreCase),
                        leakDetail);
                }
                finally
                {
                    AppBridge.TestNexusSourceOverride = oldNxOverride;
                    HttpDownloader.TestDownloadSenderOverride = oldCdnOverride;
                    copy.Games[0].NexusGameDomain = oldNxmDomain;
                    host.NextConfirmInstaller = false;
                    NexusKeyStore.Delete();
                    NexusKeyStore.ResetCacheForTests();
                }
            }

            // ---- 0.20.3 : page Web conservee en arriere-plan, retour accueil, pages recentes et reglage (hote simule) ----
            {
                bool keepDefault = Bool(await Call("webPrefs"), "keepWebPageInBackground");
                Check(sb, ref errors, "Web : conservation de la page en arriere-plan activee par defaut", keepDefault);

                const string keptUrl = "https://www.nexusmods.com/skyrimspecialedition";
                _ = await Call("webOpen", new { url = keptUrl });
                int keepHideBefore = host.WebHideCalls;
                _ = await Call("webHide");
                var hiddenState = await Call("webState");
                bool hideKeptOk = host.WebHideCalls == keepHideBefore + 1 && Bool(hiddenState, "created") && !Bool(hiddenState, "visible")
                    && Str(hiddenState, "url") == keptUrl && host.WebReleaseCalls == 0;
                Check(sb, ref errors, "Web : changement d'onglet (webHide) masque sans detruire la page ni perdre l'URL",
                    hideKeptOk, $"created={Bool(hiddenState, "created")} visible={Bool(hiddenState, "visible")} url={Str(hiddenState, "url")} release={host.WebReleaseCalls}");

                int showBefore = host.WebShowCalls;
                _ = await Call("webShow");
                var shownState = await Call("webState");
                bool showRestoredOk = host.WebShowCalls == showBefore + 1 && Bool(shownState, "created") && Bool(shownState, "visible")
                    && Str(shownState, "url") == keptUrl;
                Check(sb, ref errors, "Web : retour sur l'onglet (webShow) reaffiche la meme page sans rechargement",
                    showRestoredOk, $"show={host.WebShowCalls} visible={Bool(shownState, "visible")} url={Str(shownState, "url")}");

                int homeBefore = host.WebGoHomeCalls;
                _ = await Call("webGoHome");
                var homeState = await Call("webState");
                bool goHomeOk = host.WebGoHomeCalls == homeBefore + 1 && Bool(homeState, "created") && !Bool(homeState, "visible")
                    && Str(homeState, "url") == "" && host.WebReleaseCalls == 0;
                Check(sb, ref errors, "Web : bouton Accueil (webGoHome) masque et vide l'URL sans detruire WebView2",
                    goHomeOk, $"home={host.WebGoHomeCalls} created={Bool(homeState, "created")} url={Str(homeState, "url")}");

                var recentSeed = new List<WebRecentItemDto>
                {
                    new() { Url = "https://evil.example/phish", Title = "Site non autorise", Domain = "evil.example" },
                    new() { Url = "https://www.nexusmods.com/skyrimspecialedition/mods/1", Title = "Nexus " + new string('A', 300) + "\u0001", Domain = "" },
                    new() { Url = "https://www.nexusmods.com/skyrimspecialedition/mods/1", Title = "Doublon", Domain = "" }
                };
                for (int i = 0; i < 25; i++)
                    recentSeed.Add(new WebRecentItemDto { Url = "https://modrinth.com/mod/p" + i, Title = "Page " + i, Domain = "faux.example" });
                host.SimulatedWebState.Recent = recentSeed;
                var recState = await Call("webState");
                var recItems = recState.TryGetProperty("recent", out var recEl) && recEl.ValueKind == JsonValueKind.Array ? recEl.EnumerateArray().ToList() : new List<JsonElement>();
                bool recUrlsOk = recItems.All(x => Uri.TryCreate(Str(x, "url"), UriKind.Absolute, out var u) && ModuleWebPolicy.IsAllowed(Str(x, "url")));
                bool recDomainsOk = recItems.All(x => { var u = new Uri(Str(x, "url")); return Str(x, "domain") == u.Host; });
                bool recUnique = recItems.Select(x => Str(x, "url")).Distinct().Count() == recItems.Count;
                bool recTitlesOk = recItems.All(x => Str(x, "title").Length <= 160 && !Str(x, "title").Contains('\u0001'));
                bool recOk = recItems.Count == 20 && recUrlsOk && recDomainsOk && recUnique && recTitlesOk
                    && !recItems.Any(x => Str(x, "url").Contains("evil.example")) && Str(recItems[0], "url") == "https://www.nexusmods.com/skyrimspecialedition/mods/1"
                    && Str(recItems[0], "domain") == "www.nexusmods.com";
                Check(sb, ref errors, "Web : pages recentes filtrees (HTTPS autorise, 20 max, dedoublonnees, domaine seul, titre borne, aucun controle)",
                    recOk, $"count={recItems.Count} urls={recUrlsOk} domains={recDomainsOk} unique={recUnique} titles={recTitlesOk}");

                int releaseBeforeOff = host.WebReleaseCalls;
                _ = await Call("saveWebPrivacy", new { trackingLevel = "strict", adBlockEnabled = false, keepWebPageInBackground = false });
                var prefsOff = await Call("webPrefs");
                var releasedState = await Call("webState");
                bool offOk = !Bool(prefsOff, "keepWebPageInBackground") && !copy.KeepWebPageInBackground
                    && host.WebReleaseCalls == releaseBeforeOff + 1 && !Bool(releasedState, "created") && Str(releasedState, "url") == "";
                Check(sb, ref errors, "Web : reglage conservation desactive -> memoire liberee, page detruite, preference appliquee",
                    offOk, $"pref={Bool(prefsOff, "keepWebPageInBackground")} memoire={copy.KeepWebPageInBackground} release={host.WebReleaseCalls} created={Bool(releasedState, "created")}");

                int releaseBeforeHideOff = host.WebReleaseCalls;
                _ = await Call("webHide");
                var hideOffState = await Call("webState");
                bool hideOffOk = host.WebReleaseCalls == releaseBeforeHideOff + 1 && !Bool(hideOffState, "created") && Str(hideOffState, "url") == "";
                Check(sb, ref errors, "Web : conservation desactivee -> webHide libere aussi la page et revient a l'accueil",
                    hideOffOk, $"release={host.WebReleaseCalls} created={Bool(hideOffState, "created")}");

                string badKeepMsg = await CallError("saveWebPrivacy", new { trackingLevel = "balanced", adBlockEnabled = true, keepWebPageInBackground = "oui" });
                bool badKeepOk = badKeepMsg.Length > 0 && !copy.KeepWebPageInBackground;
                int releaseBeforeOn = host.WebReleaseCalls;
                _ = await Call("saveWebPrivacy", new { trackingLevel = "balanced", adBlockEnabled = true, keepWebPageInBackground = true });
                var prefsOn = await Call("webPrefs");
                bool onOk = badKeepOk && Bool(prefsOn, "keepWebPageInBackground") && copy.KeepWebPageInBackground && host.WebReleaseCalls == releaseBeforeOn;
                Check(sb, ref errors, "Web : conservation reactivee (sans liberation) et type invalide refuse",
                    onOk, $"bad={badKeepMsg} pref={Bool(prefsOn, "keepWebPageInBackground")} memoire={copy.KeepWebPageInBackground} release={host.WebReleaseCalls - releaseBeforeOn}");

                _ = await Call("webOpen", new { url = "https://thunderstore.io/" });
                int disableBefore = host.WebDisableCalls;
                _ = await Call("setModuleEnabled", new { id = "web", enabled = false });
                var disabledWebHide = await Call("webHide");
                bool moduleOffOk = host.WebDisableCalls == disableBefore + 1 && !Bool(disabledWebHide, "enabled") && !Bool(disabledWebHide, "created")
                    && !host.SimulatedWebState.Created && (disabledWebHide.TryGetProperty("recent", out var disRec) && disRec.ValueKind == JsonValueKind.Array && disRec.GetArrayLength() == 0);
                _ = await Call("setModuleEnabled", new { id = "web", enabled = true });
                Check(sb, ref errors, "Web : module desactive -> WebView2 detruite, etat desactive et pages recentes videes",
                    moduleOffOk, $"disable={host.WebDisableCalls - disableBefore} enabled={Bool(disabledWebHide, "enabled")} created={Bool(disabledWebHide, "created")}");

                var keepHostSim = new BridgeTestHost();
                var keepBridgeSentSim = new List<string>();
                var keepBridgeSim = new AppBridge(copy, keepHostSim, m => { lock (keepBridgeSentSim) keepBridgeSentSim.Add(m); });
                await keepBridgeSim.HandleMessageAsync(JsonSerializer.Serialize(new { id = "keep-off", cmd = "saveWebPrivacy", args = new { trackingLevel = "strict", adBlockEnabled = false, keepWebPageInBackground = false } }));
                bool keepDiskOff = !SettingsStore.Load().KeepWebPageInBackground && keepHostSim.WebReleaseCalls == 1;
                await keepBridgeSim.HandleMessageAsync(JsonSerializer.Serialize(new { id = "keep-on", cmd = "saveWebPrivacy", args = new { trackingLevel = "balanced", adBlockEnabled = true, keepWebPageInBackground = true } }));
                bool keepDiskOn = SettingsStore.Load().KeepWebPageInBackground && keepHostSim.WebReleaseCalls == 1 && copy.KeepWebPageInBackground;
                Check(sb, ref errors, "Web : reglage de conservation persiste dans settings.json (desactive puis reactive)",
                    keepDiskOff && keepDiskOn, $"off={keepDiskOff} on={keepDiskOn}");
            }

            // Refus : chemins hors profil (installed.json, corbeille)
            {
                var secRoot = Path.Combine(testRoot, "securite");
                var secProfile = Path.Combine(secRoot, "profil");
                Directory.CreateDirectory(secProfile);
                var outside = Path.Combine(secRoot, "outside.txt");
                File.WriteAllText(outside, "hors profil");
                var insideFile = Path.Combine(secProfile, "mods", "ok.dll");
                Directory.CreateDirectory(Path.GetDirectoryName(insideFile)!);
                File.WriteAllText(insideFile, "mod");

                var evil = new InstalledMod { Source = "local", FullName = "evil", ProjectId = "evil", Name = "evil", Files = new List<string> { "..\\outside.txt", "mods\\..\\..\\outside.txt", "mods\\ok.dll" } };
                ModManager.Uninstall(secProfile, evil);
                Check(sb, ref errors, "Uninstall ignore les chemins hors profil (outside conserve, ok.dll supprime)", File.Exists(outside) && !File.Exists(insideFile));

                Directory.CreateDirectory(Path.GetDirectoryName(insideFile)!);
                File.WriteAllText(insideFile, "mod");
                ModManager.SetEnabled(secProfile, evil, false);
                Check(sb, ref errors, "SetEnabled ignore les chemins hors profil (outside conserve, ok.dll deplace)", File.Exists(outside) && !File.Exists(insideFile) && File.Exists(Path.Combine(secProfile, ".disabled", "mods", "ok.dll")));
                ModManager.SetEnabled(secProfile, evil, true);
                Check(sb, ref errors, "SetEnabled (reactivation) ignore les chemins hors profil", File.Exists(outside) && File.Exists(insideFile));

                InstalledStore.Save(secProfile, new List<InstalledMod> { new() { Source = "local", FullName = "evil2", ProjectId = "evil2", Name = "evil2", Files = new List<string> { "..\\outside.txt", "mods\\ok.dll" } } });
                var disableOk = ModManager.DisableAt(secProfile, 0);
                Check(sb, ref errors, "DisableAt ignore les chemins hors profil (outside conserve, ok.dll deplace)", disableOk && File.Exists(outside) && File.Exists(Path.Combine(secProfile, ".disabled", "mods", "ok.dll")));

                var badZip = Path.Combine(secRoot, "bad-installed.zip");
                using (var z = System.IO.Compression.ZipFile.Open(badZip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var entry = z.CreateEntry("installed.json");
                    using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    w.Write("[{\"Namespace\":\"local\",\"Name\":\"x\",\"FullName\":\"x\",\"ProjectId\":\"x\",\"Source\":\"local\",\"Files\":[\"..\\\\outside.txt\"]}]");
                }
                var importBad = Path.Combine(secRoot, "import-bad");
                bool impRejected = false;
                try { ModManager.ImportProfile(badZip, importBad); } catch (InvalidOperationException) { impRejected = true; }
                Check(sb, ref errors, "ImportProfile refuse installed.json avec chemin hors profil", impRejected && File.Exists(outside) && !File.Exists(Path.Combine(importBad, "installed.json")),
                    $"rejet={impRejected} outside={File.Exists(outside)} manifest={File.Exists(Path.Combine(importBad, "installed.json"))}");

                int trashBefore = TrashStore.List().Count;
                var trashEntry = TrashStore.AddMod(copy.Games[0], "test", secProfile, new InstalledMod { Source = "local", FullName = "evil3", ProjectId = "evil3", Name = "evil3", VersionNumber = "1", Files = new List<string> { "..\\outside.txt" } });
                Check(sb, ref errors, "TrashStore.AddMod ignore les chemins hors profil", trashEntry == null && TrashStore.List().Count == trashBefore && File.Exists(outside));
            }

            // Liaison Nexus de Sons Of The Forest + capacites de filtres utilisees par l'UI
            {
                var previousRoot = AppPaths.RootOverride;
                var migrateRoot = Path.Combine(testRoot, "migration-nexus");
                AppPaths.RootOverride = migrateRoot;
                Directory.CreateDirectory(migrateRoot);
                var sotfConfig = new GameConfig { Key = "sotf", Name = "Sons Of The Forest", Community = "sons-of-the-forest", Loader = Loaders.BepInExIL2CPP.Id };
                SettingsStore.Save(new AppSettings { Games = new List<GameConfig> { sotfConfig } });
                var migrated = SettingsStore.Load();
                var sotf = migrated.Games.FirstOrDefault(g => g.Key == "sotf");
                bool sotfDomain = sotf != null && sotf.NexusGameDomain == "sonsoftheforest";
                bool sotfSources = sotf != null && ModSources.ForGame(sotf).Any(s => s.Id == "nexus") && ModSources.ForGame(sotf).Any(s => s.Id == "thunderstore");
                var raftConfig = new GameConfig { Key = "raft", Name = "Raft", Community = "raft" };
                bool raftUnlinked = !ModSources.ForGame(raftConfig).Any(s => s.Id == "nexus");
                var tsCaps = ModSources.Thunderstore.Capabilities;
                var mrCaps = ModSources.Modrinth.Capabilities;
                var nxCaps = ModSources.Nexus.Capabilities;
                bool capsOk = !tsCaps.Loaders && !tsCaps.ContentTypes && !nxCaps.Loaders && !nxCaps.ContentTypes && mrCaps.Loaders && mrCaps.ContentTypes;
                Check(sb, ref errors, "Nexus : liaison auto Sons Of The Forest (sonsoftheforest) ; Raft sans Nexus ; filtres charges seulement si la source les gere",
                    sotfDomain && sotfSources && raftUnlinked && capsOk,
                    $"sotf={sotf?.NexusGameDomain} sources={sotfSources} raftNexus={!raftUnlinked} caps={capsOk}");
                AppPaths.RootOverride = previousRoot;
            }

            // ---- 0.21.0 : bibliotheque multi-lanceurs (detection simulee, lecture seule, protocoles whitelist) ----
            {
                var libRoot = Path.Combine(testRoot, "library-synthetic");
                var steamRoot = Path.Combine(libRoot, "steam-root");
                var steamLib2 = Path.Combine(libRoot, "steam-lib2");
                var steamApps1 = Path.Combine(steamRoot, "steamapps");
                var steamApps2 = Path.Combine(steamLib2, "steamapps");
                var gameOneDir = Path.Combine(steamApps1, "common", "Game One");
                var gameTwoDir = Path.Combine(steamApps2, "common", "Second Game");
                Directory.CreateDirectory(gameOneDir);
                Directory.CreateDirectory(gameTwoDir);
                var gameOneExe = Path.Combine(gameOneDir, "GameOne.exe");
                var gameTwoExe = Path.Combine(gameTwoDir, "SecondGame.exe");
                File.WriteAllText(gameOneExe, "MZ-dummy");
                File.WriteAllText(gameTwoExe, "MZ-dummy");

                var nonGameDir = Path.Combine(steamApps1, "common", "Steamworks Shared");
                Directory.CreateDirectory(nonGameDir);
                File.WriteAllText(Path.Combine(steamApps1, "appmanifest_228980.acf"), "\"AppState\"\n{\n\t\"appid\"\t\"228980\"\n\t\"name\"\t\"Steamworks Common Redistributables\"\n\t\"installdir\"\t\"Steamworks Shared\"\n}\n");
                File.WriteAllText(Path.Combine(steamApps1, "appmanifest_1001.acf"), "\"AppState\"\n{\n\t\"appid\"\t\"1001\"\n\t\"name\"\t\"Game One\"\n\t\"installdir\"\t\"Game One\"\n\t\"SecretNote\"\t\"LIB-STEAM-SECRET-9271\"\n}\n");
                File.WriteAllText(Path.Combine(steamApps1, "appmanifest_3003.acf"), "\"AppState\"\n{\n\t\"appid\"\t\"3003\"\n\t\"name\"\t\"Traversal Test\"\n\t\"installdir\"\t\"..\\..\\evil\"\n}\n");
                File.WriteAllText(Path.Combine(steamApps1, "appmanifest_9999.acf"), "\"AppState\"\n{\n\t\"appid\"\t\"9999&calc\"\n\t\"name\"\t\"Bad AppId\"\n\t\"installdir\"\t\"Second Game\"\n}\n");
                File.WriteAllText(Path.Combine(steamApps2, "appmanifest_2002.acf"), "\"AppState\"\n{\n\t\"appid\"\t\"2002\"\n\t\"name\"\t\"Second Game\"\n\t\"installdir\"\t\"Second Game\"\n}\n");
                var vdfText = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + steamRoot.Replace("\\", "\\\\") + "\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"" + steamLib2.Replace("\\", "\\\\") + "\"\n\t}\n}\n";
                File.WriteAllText(Path.Combine(steamApps1, "libraryfolders.vdf"), vdfText);

                var epicDir = Path.Combine(libRoot, "epic-manifests");
                var epicAlphaDir = Path.Combine(libRoot, "epic-alpha");
                var epicBetaDir = Path.Combine(libRoot, "epic-beta");
                var epicToolDir = Path.Combine(libRoot, "epic-tool");
                Directory.CreateDirectory(epicDir);
                Directory.CreateDirectory(epicAlphaDir);
                Directory.CreateDirectory(epicBetaDir);
                Directory.CreateDirectory(epicToolDir);
                var epicAlphaExe = Path.Combine(epicAlphaDir, "GameAlpha.exe");
                File.WriteAllText(epicAlphaExe, "MZ-dummy");
                static string EscJson(string s) => s.Replace("\\", "\\\\");
                File.WriteAllText(Path.Combine(epicDir, "alpha.item"), "{ \"DisplayName\": \"Epic Game Alpha\", \"InstallLocation\": \"" + EscJson(epicAlphaDir) + "\", \"LaunchExecutable\": \"GameAlpha.exe\", \"AppName\": \"Alpha-App-1\", \"CatalogItemId\": \"cat-123\", \"SecretToken\": \"LIB-EPIC-SECRET-9271\" }");
                File.WriteAllText(Path.Combine(epicDir, "beta.item"), "{ \"DisplayName\": \"Epic Game Beta\", \"InstallLocation\": \"" + EscJson(epicBetaDir) + "\", \"AppName\": \"bad&app\", \"CatalogItemId\": \"cat-456\" }");
                File.WriteAllText(Path.Combine(epicDir, "tool.item"), "{ \"DisplayName\": \"Epic Games Launcher\", \"InstallLocation\": \"" + EscJson(epicToolDir) + "\", \"AppName\": \"Launcher-App\", \"CatalogItemId\": \"tool-cat\" }");
                File.WriteAllText(Path.Combine(epicDir, "broken.item"), "{ not json LIB-BAD-MARKER-9271");

                var ubisoftDir = Path.Combine(libRoot, "ubisoft-game");
                var ubisoftToolDir = Path.Combine(libRoot, "ubisoft-tool");
                var rockstarDir = Path.Combine(libRoot, "rockstar-game");
                var eaDir = Path.Combine(libRoot, "ea-game");
                var eaNoExeDir = Path.Combine(libRoot, "ea-noexe");
                Directory.CreateDirectory(ubisoftDir);
                Directory.CreateDirectory(ubisoftToolDir);
                Directory.CreateDirectory(rockstarDir);
                Directory.CreateDirectory(eaDir);
                Directory.CreateDirectory(eaNoExeDir);
                File.WriteAllText(Path.Combine(ubisoftDir, "UbisoftGame.exe"), "MZ-dummy");
                File.WriteAllText(Path.Combine(rockstarDir, "RockstarTest.exe"), "MZ-dummy");
                var eaExe = Path.Combine(eaDir, "EaTest.exe");
                File.WriteAllText(eaExe, "MZ-dummy");

                var launcherDir = Path.Combine(libRoot, "launchers");
                Directory.CreateDirectory(launcherDir);
                var fakeSteamLauncher = Path.Combine(launcherDir, "steam.exe");
                var fakeUbisoftLauncher = Path.Combine(launcherDir, "UbisoftConnect.exe");
                File.WriteAllText(fakeSteamLauncher, "MZ-dummy");
                File.WriteAllText(fakeUbisoftLauncher, "MZ-dummy");
                var launcherExes = new Dictionary<string, string> { ["steam"] = fakeSteamLauncher, ["ubisoft"] = fakeUbisoftLauncher };

                string SnapshotDir(string root)
                {
                    var sb2 = new StringBuilder();
                    try
                    {
                        foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) sb2.Append("D|").Append(d).Append('\n');
                        foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                        {
                            var fi = new FileInfo(f);
                            sb2.Append("F|").Append(f).Append('|').Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('|').Append(Convert.ToBase64String(File.ReadAllBytes(f))).Append('\n');
                        }
                    }
                    catch { }
                    return sb2.ToString();
                }

                var snapBefore = SnapshotDir(libRoot);
                var detectedSteam = LauncherDetection.DetectSteamFromRoots(new[] { steamRoot });
                var detectedEpic = LauncherDetection.DetectEpic(epicDir);
                var detectedUbisoft = LauncherDetection.DetectUbisoftFromEntries(new[]
                {
                    new LauncherRegistryEntry("635", "Ubisoft Test Game", ubisoftDir),
                    new LauncherRegistryEntry("bad&id", "Doublon", ubisoftDir),
                    new LauncherRegistryEntry("999", "Social Club", ubisoftToolDir)
                });
                var detectedRockstar = LauncherDetection.DetectRockstarFromEntries(new[]
                {
                    new LauncherRegistryEntry("Grand Theft Auto Test", "", rockstarDir),
                    new LauncherRegistryEntry("Launcher", "", launcherDir)
                });
                var detectedEa = LauncherDetection.DetectEaFromEntries(new[]
                {
                    new LauncherRegistryEntry("12345", "EA Test Game", eaDir),
                    new LauncherRegistryEntry("Social Club", "EA Service", ubisoftToolDir)
                });
                var detectedEaNoExe = LauncherDetection.DetectEaFromEntries(new[] { new LauncherRegistryEntry("777", "EA Sans Exe", eaNoExeDir) });

                Check(sb, ref errors, "bibliotheque Steam : libraryfolders.vdf multi-bibliotheques + appmanifest, IDs valides, jeux non-jeux et traversee ignores",
                    detectedSteam.Count == 2 && detectedSteam.Any(g => g.Id == "1001" && GameLibrary.NormalizeDirKey(g.InstallDir) == GameLibrary.NormalizeDirKey(gameOneDir))
                    && detectedSteam.Any(g => g.Id == "2002" && GameLibrary.NormalizeDirKey(g.InstallDir) == GameLibrary.NormalizeDirKey(gameTwoDir))
                    && !detectedSteam.Any(g => g.Name.Contains("Steamworks", StringComparison.OrdinalIgnoreCase) || g.Name.Contains("Traversal", StringComparison.OrdinalIgnoreCase) || g.Name.Contains("Bad AppId", StringComparison.OrdinalIgnoreCase)),
                    $"nb={detectedSteam.Count} ids={string.Join(",", detectedSteam.Select(g => g.Id))}");
                Check(sb, ref errors, "bibliotheque Epic : manifestes locaux, AppName + CatalogItemId, identifiant invalide non conserve, outils et manifeste casse ignores",
                    detectedEpic.Count == 2
                    && detectedEpic.Any(g => g.Id == "Alpha-App-1" && g.CatalogItemId == "cat-123" && g.Exe == epicAlphaExe && g.Name == "Epic Game Alpha")
                    && detectedEpic.Any(g => g.Id == "" && g.CatalogItemId == "cat-456" && g.Name == "Epic Game Beta")
                    && !detectedEpic.Any(g => g.Name.Contains("Launcher", StringComparison.OrdinalIgnoreCase)),
                    $"nb={detectedEpic.Count} ids={string.Join(",", detectedEpic.Select(g => g.Id + "/" + g.CatalogItemId))}");
                Check(sb, ref errors, "bibliotheque Ubisoft : identifiant de registre valide, doublon de dossier et nom non-jeu ignores",
                    detectedUbisoft.Count == 1 && detectedUbisoft[0].Id == "635" && detectedUbisoft[0].Launcher == "ubisoft" && !string.IsNullOrWhiteSpace(detectedUbisoft[0].Exe),
                    $"nb={detectedUbisoft.Count} id={(detectedUbisoft.Count > 0 ? detectedUbisoft[0].Id : "")}");
                Check(sb, ref errors, "bibliotheque Rockstar : detection par dossier, aucun protocole active, lanceur non-jeu ignore",
                    detectedRockstar.Count == 1 && detectedRockstar[0].Id == "" && detectedRockstar[0].Launcher == "rockstar" && !string.IsNullOrWhiteSpace(detectedRockstar[0].Exe),
                    $"nb={detectedRockstar.Count}");
                Check(sb, ref errors, "bibliotheque EA : detection par dossier, exe optionnel, identifiant de protocole non conserve",
                    detectedEa.Count == 1 && detectedEa[0].Id == "" && detectedEa[0].Launcher == "ea" && !string.IsNullOrWhiteSpace(detectedEa[0].Exe)
                    && detectedEaNoExe.Count == 1 && string.IsNullOrWhiteSpace(detectedEaNoExe[0].Exe),
                    $"nb={detectedEa.Count} sansExe={detectedEaNoExe.Count}");

                // Protocoles : liste blanche fermee + validation stricte des identifiants
                var badIds = new[] { "480&calc", "../480", "48 0", "480\n", "480/../1", "a.b", "a_b", "é480", new string('1', 65) };
                bool allBadSteamRejected = badIds.All(id => !LauncherProtocol.TrySteamRun(id, out var u) && u.Length == 0 && !LauncherProtocol.IsSteamAppId(id));
                bool badUbiEpicRejected = !LauncherProtocol.TryUbisoftLaunch("635&calc", out _) && !LauncherProtocol.TryEpicLaunch("a?x=1", "cat&x", out _)
                    && !LauncherProtocol.TryEpicLaunch("", "", out _) && !LauncherProtocol.TryEpicLaunch("a/b", "c d", out _);
                Check(sb, ref errors, "bibliotheque : identifiants invalides (injection, chemins, espaces, controles, trop longs) refuses avant toute URL",
                    allBadSteamRejected && badUbiEpicRejected);
                string steamRunUri = "", steamInstallUri = "", epicUri = "", epicFallbackUri = "", ubiUri = "";
                bool builtProtocols = LauncherProtocol.TrySteamRun("480", out steamRunUri) && steamRunUri == "steam://run/480"
                    && LauncherProtocol.TrySteamInstall("480", out steamInstallUri) && steamInstallUri == "steam://install/480"
                    && LauncherProtocol.TryEpicLaunch("Alpha-App-1", "cat-123", out epicUri) && epicUri == "com.epicgames.launcher://apps/Alpha-App-1?action=launch&silent=true"
                    && LauncherProtocol.TryEpicLaunch("", "cat-456", out epicFallbackUri) && epicFallbackUri == "com.epicgames.launcher://apps/cat-456?action=launch&silent=true"
                    && LauncherProtocol.TryUbisoftLaunch("635", out ubiUri) && ubiUri == "uplay://launch/635/0";
                Check(sb, ref errors, "bibliotheque : protocoles verifies construits exactement (Steam run/install, Epic AppName/CatalogItemId, Ubisoft)",
                    builtProtocols, $"steam={steamRunUri} epic={epicUri} ubi={ubiUri}");
                bool badLaunchers = LauncherProtocol.TryBuildLaunch("ea", "123", "", out _, out var eaReason) == false && eaReason.Length > 0
                    && LauncherProtocol.TryBuildLaunch("rockstar", "gta", "", out _, out var rsReason) == false && rsReason.Length > 0
                    && LauncherProtocol.TryBuildLaunch("steam", "480&calc", "", out _, out _) == false;
                Check(sb, ref errors, "bibliotheque : protocoles EA et Rockstar non verifies refuses, identifiant Steam invalide refuse", badLaunchers, eaReason);
                var whitelistRejects = new[]
                {
                    "http://evil.example/run/480", "steam://run/480&calc", "steam://run/480/../1", "steam://open/480", "steam://install/480/extra",
                    "STEAM://run/480", "com.epicgames.launcher://apps/a?action=launch&silent=false", "com.epicgames.launcher://apps/a.b?action=launch&silent=true",
                    "uplay://launch/635/1", "uplay://launch/635/0/extra", "com.epicgames.launcher://apps/ok?action=launch&silent=true&x=1",
                    "steam://run/480\n", " steam://run/480", "steam://run/", "steam://run/99999999999", "uplay://launch/bad&id/0", "rockstar://launch/gta", "origin2://game/launch?offerIds=1"
                };
                bool whitelistOk = whitelistRejects.All(u => !LauncherProtocol.IsWhitelistedProtocolUri(u, out _))
                    && LauncherProtocol.IsWhitelistedProtocolUri("steam://run/480", out var scheme1) && scheme1 == "steam"
                    && LauncherProtocol.IsWhitelistedProtocolUri("steam://install/480", out scheme1) && scheme1 == "steam"
                    && LauncherProtocol.IsWhitelistedProtocolUri("com.epicgames.launcher://apps/Alpha-App-1?action=launch&silent=true", out var scheme2) && scheme2 == "com.epicgames.launcher"
                    && LauncherProtocol.IsWhitelistedProtocolUri("uplay://launch/635/0", out var scheme3) && scheme3 == "uplay";
                Check(sb, ref errors, "bibliotheque : liste blanche fermee (steam, com.epicgames.launcher, uplay uniquement), formes strictes, aucun autre schema",
                    whitelistOk);

                // Fusion bibliotheque : jeux configures + detection, dedoublonnage par dossier normalise
                var cfgSteam = new GameConfig
                {
                    Key = "steamfit", Name = "Game One (KiwiHub)", Exe = gameOneExe, Origin = "steam", SteamAppId = 1001,
                    Kind = "thunderstore", SteamMode = SteamMode.Never, Loader = Loaders.None.Id, ProfileRoot = Path.Combine(testRoot, "profiles-steamfit")
                };
                var cfgEpic = new GameConfig
                {
                    Key = "epicfit", Name = "Epic Game Alpha (KiwiHub)", Exe = epicAlphaExe, Origin = "epic",
                    Kind = "thunderstore", SteamMode = SteamMode.Never, Loader = Loaders.None.Id, ProfileRoot = Path.Combine(testRoot, "profiles-epicfit")
                };
                Directory.CreateDirectory(cfgSteam.ProfileRoot!);
                var steamProfileDir = ProfileManager.Dir(cfgSteam, "Test");
                InstalledStore.Save(steamProfileDir, new List<InstalledMod> { new() { Source = "local", FullName = "mod-test", ProjectId = "mod-test", Name = "mod-test", VersionNumber = "1", Files = new List<string> { "mods\\mod-test.dll" } } });
                cfgSteam.LastProfile = "Test";
                copy.Games.Add(cfgSteam);
                copy.Games.Add(cfgEpic);
                copy.WebFavoriteGames = new List<string> { "bridge-test", "lib:steam:2002", "lib:epic:cat-456", "inconnu", "lib:bad key!" };
                var allDetected = new List<LauncherGame>();
                allDetected.AddRange(detectedSteam);
                allDetected.AddRange(detectedEpic);
                allDetected.AddRange(detectedUbisoft);
                allDetected.AddRange(detectedRockstar);
                allDetected.AddRange(detectedEa);
                var ownedIds = new HashSet<int> { 2002 };
                var libModel = GameLibrary.Build(copy, allDetected, launcherExes, ownedIds);
                LibraryEntryDto? LibEntry(LibraryDto d, string key) => d.Entries.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                var eSteamFit = LibEntry(libModel, "steamfit");
                var eSecond = LibEntry(libModel, "lib:steam:2002");
                var eEpicFit = LibEntry(libModel, "epicfit");
                var eEpicBeta = LibEntry(libModel, "lib:epic:cat-456");
                var eUbisoft = LibEntry(libModel, "lib:ubisoft:635");
                var eRockstar = libModel.Entries.FirstOrDefault(e => e.Launcher == "rockstar");
                var eEa = libModel.Entries.FirstOrDefault(e => e.Launcher == "ea");
                var eBridgeCfg = LibEntry(libModel, "bridge-test");
                var dirKeys = libModel.Entries.Where(e => !string.IsNullOrWhiteSpace(e.InstallDir)).Select(e => GameLibrary.NormalizeDirKey(e.InstallDir)).ToList();
                Check(sb, ref errors, "bibliotheque : fusion sans doublon par dossier normalise (casse, jeu configure + detection, 8 entrees uniques)",
                    libModel.Entries.Count == 8 && libModel.Total == 8 && libModel.Entries.Select(e => e.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 8
                    && dirKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == dirKeys.Count
                    && eSteamFit != null && eSteamFit.IsConfigured && eSteamFit.Name == "Game One (KiwiHub)" && eSteamFit.Launcher == "steam"
                    && !libModel.Entries.Any(e => e.Key == "lib:steam:1001")
                    && eEpicFit != null && eEpicFit.IsConfigured && eEpicFit.Launcher == "epic" && !libModel.Entries.Any(e => e.Key == "lib:epic:alpha-app-1")
                    && eSteamFit.Mods == 1 && eSteamFit.ActiveProfile == "Test"
                    && eBridgeCfg != null && eBridgeCfg.IsConfigured && eBridgeCfg.Launcher == "manual",
                    $"nb={libModel.Entries.Count} uniques={libModel.Entries.Select(e => e.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count()} dirs={dirKeys.Count}/{dirKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count()} mods={eSteamFit?.Mods} profil={eSteamFit?.ActiveProfile} bridge={eBridgeCfg?.Launcher}");
                Check(sb, ref errors, "bibliotheque : capacites par jeu (protocol Steam/Epic/Ubisoft, exe direct Rockstar/EA, configure KiwiHub)",
                    eSteamFit != null && eSteamFit.CanLaunch && eSteamFit.LaunchMethod == "game"
                    && eSecond != null && eSecond.CanLaunch && eSecond.LaunchMethod == "protocol" && eSecond.LaunchUri == "steam://run/2002"
                    && eEpicFit != null && eEpicFit.CanLaunch && eEpicFit.LaunchMethod == "game"
                    && eEpicBeta != null && eEpicBeta.CanLaunch && eEpicBeta.LaunchMethod == "protocol" && eEpicBeta.LaunchUri == "com.epicgames.launcher://apps/cat-456?action=launch&silent=true"
                    && eUbisoft != null && eUbisoft.CanLaunch && eUbisoft.LaunchMethod == "protocol" && eUbisoft.LaunchUri == "uplay://launch/635/0"
                    && eRockstar != null && eRockstar.CanLaunch && eRockstar.LaunchMethod == "exe" && !string.IsNullOrWhiteSpace(eRockstar.LaunchExe)
                    && eEa != null && eEa.CanLaunch && eEa.LaunchMethod == "exe" && eEa.LaunchExe == eaExe,
                    $"steamfit={eSteamFit?.LaunchMethod} second={eSecond?.LaunchMethod}/{eSecond?.LaunchUri} epic={eEpicBeta?.LaunchUri} ubi={eUbisoft?.LaunchUri} rs={eRockstar?.LaunchMethod} ea={eEa?.LaunchMethod}");
                var noOwnedLib = GameLibrary.Build(copy, allDetected, launcherExes, null);
                var eSecondNoOwned = LibEntry(noOwnedLib, "lib:steam:2002");
                var emptyOwnedLib = GameLibrary.Build(copy, allDetected, launcherExes, new HashSet<int>());
                var eSecondEmptyOwned = LibEntry(emptyOwnedLib, "lib:steam:2002");
                Check(sb, ref errors, "bibliotheque : installation Steam seulement avec liste locale des jeux possedes (synthetique), sinon masquee/refusee",
                    eSecond != null && eSecond.CanInstall && eSecond.InstallReason.Length > 0
                    && eSteamFit != null && !eSteamFit.CanInstall && eSteamFit.InstallReason.Length > 0
                    && eUbisoft != null && !eUbisoft.CanInstall
                    && eSecondNoOwned != null && !eSecondNoOwned.CanInstall && eSecondNoOwned.InstallReason.Contains("indisponible", StringComparison.OrdinalIgnoreCase)
                    && eSecondEmptyOwned != null && !eSecondEmptyOwned.CanInstall);
                var eEaNoExe = GameLibrary.Build(new AppSettings(), new[] { new LauncherGame { Launcher = "ea", Name = "EA Sans Exe", InstallDir = eaNoExeDir } }, launcherExes, null).Entries.FirstOrDefault();
                var eRockNoExe = GameLibrary.Build(new AppSettings(), new[] { new LauncherGame { Launcher = "rockstar", Name = "Rockstar Sans Exe", InstallDir = ubisoftToolDir } }, launcherExes, null).Entries.FirstOrDefault();
                Check(sb, ref errors, "bibliotheque : jeu sans protocole verifie et sans executable marque « non pris en charge » (raison claire)",
                    eEaNoExe != null && !eEaNoExe.CanLaunch && eEaNoExe.LaunchMethod == "none" && eEaNoExe.Status == "unsupported" && eEaNoExe.LaunchReason.Contains("non verifie", StringComparison.OrdinalIgnoreCase)
                    && eRockNoExe != null && !eRockNoExe.CanLaunch && eRockNoExe.LaunchReason.Contains("non verifie", StringComparison.OrdinalIgnoreCase),
                    $"ea={eEaNoExe?.Status}/{eEaNoExe?.LaunchReason} rockstar={eRockNoExe?.Status}");
                Check(sb, ref errors, "bibliotheque : favoris existants (jeux configures + cles lib:) reconnus, cles inconnues ou invalides ignorees",
                    eBridgeCfg != null && eBridgeCfg.Favorite && eSecond != null && eSecond.Favorite && eEpicBeta != null && eEpicBeta.Favorite
                    && eSteamFit != null && !eSteamFit.Favorite
                    && GameLibrary.LibraryFavoriteKeys(new[] { "lib:steam:2002", "LIB:STEAM:2002", "lib:bad key!", "bridge-test", "lib:" }).SequenceEqual(new[] { "lib:steam:2002" }));
                var invalidDetected = new[] { new LauncherGame { Launcher = "steam", Id = "480&calc", Name = "Injection Test", InstallDir = eaNoExeDir, Exe = "" } };
                var libInvalid = GameLibrary.Build(new AppSettings(), invalidDetected, launcherExes, ownedIds);
                var invEntry = libInvalid.Entries.FirstOrDefault();
                var invJson = JsonSerializer.Serialize(libInvalid);
                Check(sb, ref errors, "bibliotheque : identifiant detecte invalide -> aucun lancement, aucune URL, identifiant brut absent de l'etat",
                    invEntry != null && !invEntry.CanLaunch && invEntry.LaunchMethod == "none" && invEntry.LaunchUri == "" && invEntry.LaunchReason.Length > 0
                    && !invJson.Contains("480&calc", StringComparison.Ordinal) && !invEntry.LaunchReason.Contains("480&calc", StringComparison.Ordinal),
                    $"etat={invEntry?.Status} raison={invEntry?.LaunchReason}");

                // Commandes du pont avec hote simule (aucun processus lance)
                var oldLibEnv = bridge.LibraryEnv;
                try
                {
                    copy.WebFavoriteGames.Clear();
                    bridge.LibraryEnv = new LibraryEnvironment
                    {
                        DetectGames = () => allDetected,
                        DetectLauncherExes = () => launcherExes,
                        OwnedSteamAppIds = () => ownedIds
                    };
                    async Task<JsonElement> LibCmd(string cmd, object? args = null) => await Call(cmd, args);
                    JsonElement? LibEntryJson(JsonElement lb, string key)
                    {
                        foreach (var x in lb.GetProperty("entries").EnumerateArray())
                            if (Str(x, "key") == key) return x;
                        return null;
                    }
                    var lb1 = await LibCmd("library");
                    var lbSteamFit = LibEntryJson(lb1, "steamfit");
                    var lbSecond = LibEntryJson(lb1, "lib:steam:2002");
                    var lbEpicBeta = LibEntryJson(lb1, "lib:epic:cat-456");
                    var lbUbi = LibEntryJson(lb1, "lib:ubisoft:635");
                    var lbEa = lb1.GetProperty("entries").EnumerateArray().FirstOrDefault(x => Str(x, "launcher") == "ea");
                    var lbRock = lb1.GetProperty("entries").EnumerateArray().FirstOrDefault(x => Str(x, "launcher") == "rockstar");
                    Check(sb, ref errors, "library : etat complet via le pont (8 entrees, lanceurs detectes, aucune ecriture dans les dossiers lanceurs)",
                        Len(lb1, "entries") == 8 && Int(lb1, "total") == 8
                        && lbSteamFit.HasValue && Bool(lbSteamFit.Value, "isConfigured") && Bool(lbSteamFit.Value, "canLaunch")
                        && lbSecond.HasValue && Str(lbSecond.Value, "launchMethod") == "protocol" && Bool(lbSecond.Value, "canInstall")
                        && lbUbi.HasValue && Str(lbUbi.Value, "launchMethod") == "protocol" && lbEa.ValueKind == JsonValueKind.Object && lbRock.ValueKind == JsonValueKind.Object
                        && lb1.GetProperty("launchers").EnumerateArray().Any(l => Str(l, "id") == "steam" && Bool(l, "detected") && Bool(l, "supported") && Bool(l, "protocol"))
                        && lb1.GetProperty("launchers").EnumerateArray().Any(l => Str(l, "id") == "ea" && !Bool(l, "protocol")),
                        $"entrees={Len(lb1, "entries")} total={Int(lb1, "total")} steamfit={lbSteamFit?.GetProperty("launchMethod").GetString()} second={lbSecond?.GetProperty("launchMethod").GetString()}");

                    host.LastLaunchedProtocol = "";
                    int protoBefore = host.ProtocolLaunchCalls;
                    var rSteam = await LibCmd("libraryLaunch", new { key = "lib:steam:2002" });
                    Check(sb, ref errors, "libraryLaunch Steam (jeu detecte non configure) : protocole steam://run/2002 via l'hote",
                        Bool(rSteam, "ok") && Str(rSteam, "status") == "launched" && host.LastLaunchedProtocol == "steam://run/2002" && host.ProtocolLaunchCalls == protoBefore + 1,
                        $"status={Str(rSteam, "status")} uri={host.LastLaunchedProtocol}");
                    var rEpic = await LibCmd("libraryLaunch", new { key = "lib:epic:cat-456" });
                    var epicProtocolSent = host.LastLaunchedProtocol;
                    var rUbi = await LibCmd("libraryLaunch", new { key = "lib:ubisoft:635" });
                    Check(sb, ref errors, "libraryLaunch Epic (CatalogItemId valide) et Ubisoft : protocoles exacts via l'hote",
                        Bool(rEpic, "ok") && epicProtocolSent == "com.epicgames.launcher://apps/cat-456?action=launch&silent=true"
                        && Bool(rUbi, "ok") && host.LastLaunchedProtocol == "uplay://launch/635/0" && host.ProtocolLaunchCalls == protoBefore + 3,
                        $"epic={Str(rEpic, "status")}/{epicProtocolSent} ubi={Str(rUbi, "status")} dernier={host.LastLaunchedProtocol}");
                    int exeBefore = host.ExternalExeCalls;
                    var rEa = await LibCmd("libraryLaunch", new { key = Str(lbEa, "key") });
                    var eaExeSent = host.LastLaunchedExe;
                    var rRock = await LibCmd("libraryLaunch", new { key = Str(lbRock, "key") });
                    Check(sb, ref errors, "libraryLaunch EA et Rockstar (protocole non verifie) : executable direct valide via l'hote",
                        Bool(rEa, "ok") && host.ExternalExeCalls == exeBefore + 2 && eaExeSent == eaExe
                        && Bool(rRock, "ok") && host.LastLaunchedExe.EndsWith("RockstarTest.exe", StringComparison.OrdinalIgnoreCase)
                        && host.ProtocolLaunchCalls == protoBefore + 3,
                        $"ea={Str(rEa, "status")}/{eaExeSent} rock={Str(rRock, "status")}/{host.LastLaunchedExe}");

                    var oldOpened = host.LastOpenedFolder;
                    var rFolder = await LibCmd("libraryOpenFolder", new { key = "lib:ubisoft:635" });
                    var rFolderBad = await LibCmd("libraryOpenFolder", new { key = "inconnu" });
                    Check(sb, ref errors, "libraryOpenFolder : dossier du jeu valide, cle inconnue refusee",
                        Bool(rFolder, "ok") && Str(rFolder, "status") == "opened" && host.LastOpenedFolder == ubisoftDir
                        && !Bool(rFolderBad, "ok") && Str(rFolderBad, "status") == "error" && host.LastOpenedFolder == ubisoftDir,
                        $"status={Str(rFolder, "status")} dossier={host.LastOpenedFolder}");

                    var rOpenLauncher = await LibCmd("libraryOpenInLauncher", new { key = "lib:ubisoft:635" });
                    Check(sb, ref errors, "libraryOpenInLauncher : executable du lanceur localise et valide via l'hote",
                        Bool(rOpenLauncher, "ok") && Str(rOpenLauncher, "status") == "opened" && host.LastLaunchedExe == fakeUbisoftLauncher,
                        $"status={Str(rOpenLauncher, "status")} exe={host.LastLaunchedExe}");
                    var rOpenLauncherMissing = await LibCmd("libraryOpenInLauncher", new { key = "epicfit" });
                    Check(sb, ref errors, "libraryOpenInLauncher : lanceur introuvable -> non pris en charge, aucun appel hote",
                        !Bool(rOpenLauncherMissing, "ok") && Str(rOpenLauncherMissing, "status") == "unsupported" && host.LastLaunchedExe == fakeUbisoftLauncher,
                        $"status={Str(rOpenLauncherMissing, "status")} msg={Str(rOpenLauncherMissing, "message")}");

                    host.LastLaunchedProtocol = "";
                    int protoInstallBefore = host.ProtocolLaunchCalls;
                    var rInstall = await LibCmd("libraryInstall", new { key = "lib:steam:2002" });
                    ownedIds.Clear();
                    var lbNoOwned = await LibCmd("library");
                    var lbSecondNoOwned = LibEntryJson(lbNoOwned, "lib:steam:2002");
                    var rInstallRefused = await LibCmd("libraryInstall", new { key = "lib:steam:2002" });
                    Check(sb, ref errors, "libraryInstall : steam://install/2002 seulement avec liste locale possedee, sinon non pris en charge sans appel hote",
                        Bool(rInstall, "ok") && Str(rInstall, "status") == "launched" && host.LastLaunchedProtocol == "steam://install/2002" && host.ProtocolLaunchCalls == protoInstallBefore + 1
                        && lbSecondNoOwned.HasValue && !Bool(lbSecondNoOwned.Value, "canInstall")
                        && !Bool(rInstallRefused, "ok") && Str(rInstallRefused, "status") == "unsupported" && host.ProtocolLaunchCalls == protoInstallBefore + 1,
                        $"install={Str(rInstall, "status")} sansListe={lbSecondNoOwned?.GetProperty("canInstall")} refus={Str(rInstallRefused, "status")}");
                    ownedIds.Add(2002);

                    // Favoris : mecanisme existant WebFavoriteGames, cles lib: conservees
                    var favAdd = await LibCmd("librarySetFavorite", new { key = "lib:steam:2002", favorite = true });
                    var favAddWeb = await LibCmd("webSetFavoriteGame", new { key = "bridge-test", favorite = true });
                    var favRemoveWeb = await LibCmd("webSetFavoriteGame", new { key = "bridge-test", favorite = false });
                    var favBad = await CallError("librarySetFavorite", new { key = "inconnu", favorite = true });
                    var favListAfterRemoveWeb = favRemoveWeb.GetProperty("webPrefs").GetProperty("favoriteGames").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                    Check(sb, ref errors, "favoris bibliotheque : ajout d'une cle lib:, conservee avec les favoris Web existants, cle inconnue refusee",
                        favAdd.GetProperty("webPrefs").GetProperty("favoriteGames").EnumerateArray().Any(x => x.GetString() == "lib:steam:2002") && copy.WebFavoriteGames.Contains("lib:steam:2002")
                        && favAddWeb.GetProperty("webPrefs").GetProperty("favoriteGames").EnumerateArray().Select(x => x.GetString() ?? "").OrderBy(x => x).SequenceEqual(new[] { "bridge-test", "lib:steam:2002" })
                        && favListAfterRemoveWeb.SequenceEqual(new[] { "lib:steam:2002" }) && copy.WebFavoriteGames.SequenceEqual(new[] { "lib:steam:2002" })
                        && favBad.Length > 0,
                        $"ajout={copy.WebFavoriteGames.Count} apresRetraitWeb={string.Join(",", favListAfterRemoveWeb)} erreur={favBad}");
                    var favRemove = await LibCmd("librarySetFavorite", new { key = "lib:steam:2002", favorite = false });
                    Check(sb, ref errors, "favoris bibliotheque : retrait effectif de la cle lib:",
                        !favRemove.GetProperty("webPrefs").GetProperty("favoriteGames").EnumerateArray().Any() && copy.WebFavoriteGames.Count == 0,
                        $"restants={copy.WebFavoriteGames.Count}");

                    // Identifiant injecte dans un manifeste simule : refus, aucune fuite etat/journal
                    bridge.LibraryEnv = new LibraryEnvironment
                    {
                        DetectGames = () => new List<LauncherGame>(invalidDetected),
                        DetectLauncherExes = () => launcherExes,
                        OwnedSteamAppIds = () => null
                    };
                    var invRaw = await RawCall("library", null);
                    var invLaunch = await LibCmd("libraryLaunch", new { key = invEntry!.Key });
                    Check(sb, ref errors, "bibliotheque : identifiant injecte -> libraryLaunch non pris en charge, aucune fuite dans l'etat ni le journal",
                        !Bool(invLaunch, "ok") && Str(invLaunch, "status") == "unsupported"
                        && !invRaw.Contains("480&calc", StringComparison.Ordinal)
                        && !(File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains("480&calc", StringComparison.Ordinal)),
                        $"status={Str(invLaunch, "status")}");

                    var snapAfter = SnapshotDir(libRoot);
                    Check(sb, ref errors, "bibliotheque : aucune ecriture (contenu, taille, horodatage) dans les dossiers de lanceurs simules",
                        snapBefore == snapAfter && snapBefore.Length > 0);
                    var logRaw = File.Exists(AppPaths.LogFile) ? File.ReadAllText(AppPaths.LogFile) : "";
                    var stateRaw = JsonSerializer.Serialize(lb1);
                    bool secretsLeak = logRaw.Contains("LIB-STEAM-SECRET-9271", StringComparison.Ordinal) || logRaw.Contains("LIB-EPIC-SECRET-9271", StringComparison.Ordinal)
                        || logRaw.Contains("LIB-BAD-MARKER-9271", StringComparison.Ordinal) || stateRaw.Contains("LIB-STEAM-SECRET-9271", StringComparison.Ordinal)
                        || stateRaw.Contains("LIB-EPIC-SECRET-9271", StringComparison.Ordinal) || stateRaw.Contains("LIB-BAD-MARKER-9271", StringComparison.Ordinal);
                    Check(sb, ref errors, "bibliotheque : aucune donnee secrete des manifestes dans l'etat ou les journaux",
                        !secretsLeak, $"etat={stateRaw.Length}o journal={logRaw.Length}o");
                }
                finally
                {
                    bridge.LibraryEnv = oldLibEnv;
                    copy.Games.Remove(cfgSteam);
                    copy.Games.Remove(cfgEpic);
                    copy.WebFavoriteGames.Clear();
                }
            }

            // ---- 0.22.0 : prix et promotions (fournisseurs simules, aucun appel reseau reel) ----
            {
                var prInit = await Call("init");
                var prInitSettings = prInit.GetProperty("settings");
                bool prDefaults = !Bool(prInitSettings, "priceEnabled")
                    && Str(prInitSettings, "priceCountry") == "FR"
                    && Bool(prInitSettings, "priceSteamEnabled")
                    && !Bool(prInitSettings, "itadKeySet")
                    && prInitSettings.GetProperty("priceProviderOrder").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "cheapshark", "steam", "itad" });
                Check(sb, ref errors, "prix : desactives par defaut, pays FR, ordre CheapShark/Steam/ITAD, aucune cle ITAD", prDefaults,
                    $"enabled={Bool(prInitSettings, "priceEnabled")} pays={Str(prInitSettings, "priceCountry")}");

                var prDisabled = await Call("priceGet", new { key = "bridge-test" });
                Check(sb, ref errors, "prix : desactives -> statut disabled, aucun reseau",
                    Str(prDisabled, "status") == "disabled" && !Directory.Exists(PriceService.CacheDirectory),
                    $"status={Str(prDisabled, "status")}");

                var prSet = await Call("saveSettings", new { priceEnabled = true, priceCountry = "be", priceProviderOrder = new[] { "itad", "inconnu", "steam", "itad" }, priceSteamEnabled = false });
                var prSetS = prSet.GetProperty("settings");
                var prOrderSaved = prSetS.GetProperty("priceProviderOrder").EnumerateArray().Select(x => x.GetString()).ToArray();
                Check(sb, ref errors, "prix : reglages enregistres, pays normalise BE, ordre prioritaire normalise (inconnu retire, doublon retire, CheapShark complete)",
                    Bool(prSetS, "priceEnabled") && Str(prSetS, "priceCountry") == "BE" && !Bool(prSetS, "priceSteamEnabled")
                    && prOrderSaved.SequenceEqual(new[] { "itad", "steam", "cheapshark" }),
                    $"pays={Str(prSetS, "priceCountry")} ordre={string.Join(",", prOrderSaved)}");

                // ITAD prioritaire sans cle : message explicite, aucun appel reseau, aucun repli silencieux.
                int prNoKeyCalls = 0;
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = (req, ct) => { prNoKeyCalls++; return Task.FromResult(TestJsonResponse("{}")); },
                    Delay = _ => Task.CompletedTask
                });
                var prNoKey = await Call("priceGet", new { key = "bridge-test" });
                Check(sb, ref errors, "prix ITAD sans cle : statut no_key, message 'Clé IsThereAnyDeal non renseignée', aucun appel reseau",
                    Str(prNoKey, "status") == "no_key" && Str(prNoKey, "message") == "Clé IsThereAnyDeal non renseignée"
                    && Str(prNoKey, "provider") == "itad" && prNoKeyCalls == 0,
                    $"status={Str(prNoKey, "status")} appels={prNoKeyCalls}");

                // Cle ITAD : cycle DPAPI, aucune fuite en clair, suppression.
                ItadKeyStore.ResetCacheForTests();
                ItadKeyStore.Delete();
                const string prItadSecret = "itad-secret-test-9271";
                string prItadFile = Path.Combine(AppPaths.Root, "secrets", "isthereanydeal.dpapi");
                var prKeySaveRaw = await RawCall("saveSettings", new { itadKey = prItadSecret });
                bool prKeySaveState = prKeySaveRaw.Contains("\"itadKeySet\":true", StringComparison.Ordinal) && !prKeySaveRaw.Contains(prItadSecret, StringComparison.Ordinal);
                bool prKeyDpapi = ItadKeyStore.GetKey() == prItadSecret && File.Exists(prItadFile)
                    && !Encoding.UTF8.GetString(File.ReadAllBytes(prItadFile)).Contains(prItadSecret, StringComparison.Ordinal);
                System.Threading.Thread.Sleep(30);
                string prSettingsAfterKey = File.Exists(AppPaths.SettingsFile) ? File.ReadAllText(AppPaths.SettingsFile) : "";
                string prLogAfterKey = File.Exists(AppPaths.LogFile) ? File.ReadAllText(AppPaths.LogFile) : "";
                Check(sb, ref errors, "prix ITAD : cle chiffree DPAPI (secrets/isthereanydeal.dpapi), etat/settings/journal sans clair",
                    prKeySaveState && prKeyDpapi && !prSettingsAfterKey.Contains(prItadSecret, StringComparison.Ordinal) && !prSettingsAfterKey.Contains("itadKey", StringComparison.OrdinalIgnoreCase)
                    && !prLogAfterKey.Contains(prItadSecret, StringComparison.Ordinal),
                    $"etat={prKeySaveState} dpapi={prKeyDpapi} settingsClair={prSettingsAfterKey.Contains(prItadSecret, StringComparison.Ordinal)}");

                var prKeyDelRaw = await RawCall("saveSettings", new { itadKey = "" });
                Check(sb, ref errors, "prix ITAD : suppression de la cle -> fichier DPAPI retire, etat itadKeySet=false",
                    prKeyDelRaw.Contains("\"itadKeySet\":false", StringComparison.Ordinal) && ItadKeyStore.GetKey() == null && !File.Exists(prItadFile),
                    $"fichier={File.Exists(prItadFile)}");
                var prKeyAgain = await Call("saveSettings", new { itadKey = prItadSecret });
                Check(sb, ref errors, "prix ITAD : cle de nouveau enregistree pour les tests simules", Bool(prKeyAgain.GetProperty("settings"), "itadKeySet"));

                // --- CheapShark : reponse simulee, tri, filtre revendeur, lien de redirection, cache 6 h, espacement ---
                var prCheapSet = await Call("saveSettings", new { priceEnabled = true, priceProviderOrder = new[] { "cheapshark", "steam", "itad" }, priceCountry = "FR", priceSteamEnabled = true });
                var prClock = new DateTime(2027, 1, 2, 3, 0, 0, DateTimeKind.Utc);
                var prRequests = new List<string>();
                var prDelays = new List<TimeSpan>();
                var prRoutes = new Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>>(StringComparer.Ordinal)
                {
                    ["/api/1.0/games?steamAppID=424242"] = _ => TestJsonResponse("""[{"gameID":"777","steamAppID":"424242","title":"Jeu Test"}]"""),
                    ["/api/1.0/games?id=777"] = _ => TestJsonResponse("""{"info":{"title":"Jeu Test","steamAppID":"424242"},"cheapestPriceEver":{"price":"4.99","date":1700000000},"deals":[{"storeID":"1","dealID":"dealA","price":"9.99","retailPrice":"19.99","savings":"50.000000"},{"storeID":"2","dealID":"dealB","price":"12.50","retailPrice":"16.66","savings":"25.0"},{"storeID":"88","dealID":"dealG2A","price":"5.00","retailPrice":"19.99","savings":"75.0"},{"storeID":"99","dealID":"dealUnknown","price":"1.00","retailPrice":"19.99","savings":"95.0"}]}"""),
                    ["/api/1.0/stores"] = _ => TestJsonResponse("""[{"storeID":"1","storeName":"Steam"},{"storeID":"2","storeName":"GamersGate"},{"storeID":"88","storeName":"G2A"}]"""),
                    ["/api/1.0/games?title=Jeu%20Test&limit=10"] = _ => TestJsonResponse("""[{"gameID":"777","steamAppID":null,"title":"Jeu Test"},{"gameID":"779","title":"Autre Jeu"}]"""),
                    ["/api/1.0/games?title=Ambigu%20Test&limit=10"] = _ => TestJsonResponse("""[{"gameID":"780","title":"Ambigu Test Deluxe Edition"},{"gameID":"781","title":"Ambigu Test Ultimate Edition"}]"""),
                    ["/api/1.0/games?title=Jeu%20Inconnu&limit=10"] = _ => TestJsonResponse("[]"),
                    ["/api/1.0/games?steamAppID=55555555"] = _ => TestJsonResponse("[]")
                };
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = TestPriceRouter(prRoutes, prRequests),
                    UtcNow = () => prClock,
                    Delay = ts => { prDelays.Add(ts); prClock = prClock.Add(ts); return Task.CompletedTask; },
                    CheapSharkInterval = TimeSpan.FromMilliseconds(1500),
                    SteamInterval = TimeSpan.FromMilliseconds(1500),
                    ItadInterval = TimeSpan.FromMilliseconds(700)
                });
                var prCheap = await Call("priceGet", new { key = "lib:test", name = "Jeu Test", steamAppId = 424242 });
                var prOffers = prCheap.GetProperty("offers");
                bool prCheapOk = Str(prCheap, "status") == "ok" && Str(prCheap, "provider") == "cheapshark"
                    && Str(prCheap, "attribution") == "Prix fournis par CheapShark" && Str(prCheap, "currency") == "USD"
                    && prCheap.GetProperty("historicalLow").GetDecimal() == 4.99m
                    && Len(prCheap, "offers") == 2
                    && Str(prOffers[0], "store") == "Steam" && prOffers[0].GetProperty("price").GetDecimal() == 9.99m
                    && Int(prOffers[0], "discountPercent") == 50
                    && Str(prOffers[0], "url") == "https://www.cheapshark.com/redirect?dealID=dealA"
                    && Str(prOffers[1], "store") == "GamersGate" && prOffers[1].GetProperty("price").GetDecimal() == 12.50m
                    && Int(prOffers[1], "discountPercent") == 25
                    && Str(prOffers[1], "url") == "https://www.cheapshark.com/redirect?dealID=dealB"
                    && !prCheap.ToString().Contains("G2A", StringComparison.Ordinal) && prRequests.All(r => r.StartsWith("www.cheapshark.com/", StringComparison.Ordinal));
                Check(sb, ref errors, "prix CheapShark : offres triees par prix, revendeur G2A filtre, magasin inconnu ignore, historique 4.99 USD, lien redirect dealID",
                    prCheapOk, $"status={Str(prCheap, "status")} offres={Len(prCheap, "offers")} req={string.Join(" | ", prRequests)}");
                var prStoredClock = prClock;
                Check(sb, ref errors, "prix CheapShark : lien 'Voir l'offre' = https://www.cheapshark.com/redirect?dealID=... (aucun parametre d'affiliation)",
                    Str(prOffers[0], "url") == "https://www.cheapshark.com/redirect?dealID=dealA" && PriceLinks.BuildCheapSharkRedirect("a&b=c") == "" && PriceLinks.BuildCheapSharkRedirect("abc") == "https://www.cheapshark.com/redirect?dealID=abc");

                int prReqAfterFirst = prRequests.Count;
                var prCacheHit = await Call("priceGet", new { key = "lib:test", name = "Jeu Test", steamAppId = 424242 });
                Check(sb, ref errors, "prix : cache local 6 h -> seconde recherche servie par le cache sans requete",
                    Bool(prCacheHit, "fromCache") && Str(prCacheHit, "status") == "ok" && Len(prCacheHit, "offers") == 2 && prRequests.Count == prReqAfterFirst,
                    $"fromCache={Bool(prCacheHit, "fromCache")} req={prRequests.Count}/{prReqAfterFirst}");
                prClock = prStoredClock.AddHours(6).AddMinutes(-1);
                var prCacheStill = await Call("priceGet", new { key = "lib:test", name = "Jeu Test", steamAppId = 424242 });
                Check(sb, ref errors, "prix : cache toujours valide a 5 h 59 (6 h non ecoulees)",
                    Bool(prCacheStill, "fromCache") && prRequests.Count == prReqAfterFirst);
                bool prCacheLocation = Directory.GetFiles(PriceService.CacheDirectory, "prix-*.json").Length > 0
                    && Path.GetFullPath(PriceService.CacheDirectory).StartsWith(Path.GetFullPath(AppPaths.Root), StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFullPath(PriceService.CacheDirectory).Equals(Path.GetFullPath(Path.GetDirectoryName(AppPaths.SettingsFile) ?? ""), StringComparison.OrdinalIgnoreCase)
                    && !(File.Exists(AppPaths.SettingsFile) && File.ReadAllText(AppPaths.SettingsFile).Contains("dealA", StringComparison.Ordinal));
                Check(sb, ref errors, "prix : cache stocke dans price-cache du dossier de donnees KiwiHub, jamais dans settings.json", prCacheLocation, PriceService.CacheDirectory);
                prClock = prStoredClock.AddHours(6).AddSeconds(1);
                var prExpired = await Call("priceGet", new { key = "lib:test", name = "Jeu Test", steamAppId = 424242 });
                Check(sb, ref errors, "prix : apres 6 h, cache expire -> nouvelle requete reseau",
                    !Bool(prExpired, "fromCache") && Str(prExpired, "status") == "ok" && prRequests.Count > prReqAfterFirst,
                    $"fromCache={Bool(prExpired, "fromCache")} req={prRequests.Count}");
                Check(sb, ref errors, "prix : file d'attente espacee par fournisseur (delais de 1,5 s entre requetes CheapShark)",
                    prDelays.Count >= 3 && prDelays.All(d => d == TimeSpan.FromMilliseconds(1500)),
                    $"delais={string.Join(",", prDelays.Select(d => d.TotalMilliseconds))}");

                // Recherche par titre : exacte, ambiguë (Jeu non trouvé), inconnue.
                int prReqBeforeTitle = prRequests.Count;
                var prTitle = await Call("priceGet", new { key = "lib:title", name = "Jeu Test" });
                Check(sb, ref errors, "prix CheapShark : recherche par titre exacte validee, details recuperes",
                    Str(prTitle, "status") == "ok" && Str(prTitle, "gameTitle") == "Jeu Test" && prRequests.Count > prReqBeforeTitle,
                    $"status={Str(prTitle, "status")} req={prRequests.Count}");
                int prReqBeforeAmbiguous = prRequests.Count;
                var prAmbiguous = await Call("priceGet", new { key = "lib:amb", name = "Ambigu Test" });
                bool prAmbiguousOk = Str(prAmbiguous, "status") == "not_found" && Str(prAmbiguous, "message") == "Jeu non trouvé"
                    && prRequests.Count == prReqBeforeAmbiguous + 1 && !prRequests.Skip(prReqBeforeAmbiguous).Any(r => r.Contains("/games?id=", StringComparison.Ordinal));
                Check(sb, ref errors, "prix CheapShark : deux titres proches ambigus -> 'Jeu non trouvé', aucune offre devinee",
                    prAmbiguousOk, $"status={Str(prAmbiguous, "status")} req={string.Join(" | ", prRequests.Skip(prReqBeforeAmbiguous))}");
                var prUnknown = await Call("priceGet", new { key = "lib:unk", name = "Jeu Inconnu" });
                var prSteamUnknown = await Call("priceGet", new { key = "lib:unk2", name = "Jeu Test", steamAppId = 55555555 });
                Check(sb, ref errors, "prix CheapShark : titre inconnu et identifiant Steam absent -> 'Jeu non trouvé'",
                    Str(prUnknown, "status") == "not_found" && Str(prUnknown, "message") == "Jeu non trouvé"
                    && Str(prSteamUnknown, "status") == "not_found" && Str(prSteamUnknown, "message") == "Jeu non trouvé",
                    $"titre={Str(prUnknown, "status")} steam={Str(prSteamUnknown, "status")}");

                Check(sb, ref errors, "prix : filtre revendeurs de cles (Instant Gaming, G2A, Kinguin, Eneba, CDKeys, Gamivo, K4G, MMOGA...) et magasins officiels conserves",
                    new[] { "Instant Gaming", "instant-gaming", "G2A.COM", "Kinguin", "Eneba", "CDKeys", "Gamivo", "K4G.com", "G2Play", "HRK Game", "MMOGA" }.All(PriceFilters.IsResellerStore)
                    && new[] { "Steam", "GamersGate", "GreenManGaming", "Fanatical", "GOG", "Humble Store", "Epic Games Store" }.All(n => !PriceFilters.IsResellerStore(n)));
                Check(sb, ref errors, "prix : normalisation et rapprochement de titres prudents (Raft(TM), qualificatifs d'edition, suites refusees)",
                    PriceService.NormalizeTitle("Raft™") == "raft" && PriceService.NormalizeTitle("Sons Of The Forest") == "sons of the forest"
                    && PriceService.IsValidatedNearTitle("test game", "test game deluxe edition")
                    && !PriceService.IsValidatedNearTitle("test game", "test game 2")
                    && !PriceService.IsValidatedNearTitle("raft", "raft survival")
                    && !PriceService.IsValidatedNearTitle("test", "test deluxe edition"));

                // Limite de debit 429 : cooldown respecte, aucune seconde requete, statut discret.
                int pr429Calls = 0;
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = (req, ct) => { pr429Calls++; return Task.FromResult(TestJsonResponse("{}", (HttpStatusCode)429, 30)); },
                    UtcNow = () => prClock,
                    Delay = _ => Task.CompletedTask
                });
                var pr429First = await Call("priceGet", new { key = "lib:429", name = "Rate Limit Game", steamAppId = 991122 });
                var pr429Second = await Call("priceGet", new { key = "lib:429", name = "Rate Limit Game", steamAppId = 991122 });
                Check(sb, ref errors, "prix : HTTP 429 -> indisponible discret, aucune nouvelle requete pendant le cooldown",
                    Str(pr429First, "status") == "unavailable" && Str(pr429Second, "status") == "unavailable" && pr429Calls == 1,
                    $"appels={pr429Calls} statuts={Str(pr429First, "status")}/{Str(pr429Second, "status")}");
                int pr500Calls = 0;
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = (req, ct) => { pr500Calls++; return Task.FromResult(TestJsonResponse("{}", HttpStatusCode.InternalServerError)); },
                    UtcNow = () => prClock,
                    Delay = _ => Task.CompletedTask
                });
                var pr500 = await Call("priceGet", new { key = "lib:500", name = "Erreur Serveur", steamAppId = 991123 });
                Check(sb, ref errors, "prix : erreur HTTP fournisseur -> statut unavailable silencieux, rien en cache",
                    Str(pr500, "status") == "unavailable" && pr500Calls == 1
                    && !Directory.GetFiles(PriceService.CacheDirectory, "prix-*.json").Any(f => File.ReadAllText(f).Contains("Erreur Serveur", StringComparison.Ordinal)),
                    $"status={Str(pr500, "status")}");

                // --- Steam : secondaire, ID Steam requis, pays, repli sans filtre, gratuit / introuvable ---
                await Call("saveSettings", new { priceEnabled = true, priceProviderOrder = new[] { "steam", "cheapshark", "itad" }, priceCountry = "BE", priceSteamEnabled = true });
                var prSteamClock = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
                var prSteamReq = new List<string>();
                var prSteamRoutes = new Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>>(StringComparer.Ordinal)
                {
                    ["/api/appdetails?appids=730&cc=be&l=fr&filters=price_overview"] = _ => TestJsonResponse("""{"730":{"success":true,"data":{"name":"Test Steam","price_overview":{"currency":"EUR","initial":5999,"final":2999,"discount_percent":50,"initial_formatted":"59,99€","final_formatted":"29,99€"}}}}"""),
                    ["/api/appdetails?appids=730&cc=fr&l=fr&filters=price_overview"] = _ => TestJsonResponse("""{"730":{"success":true,"data":{"name":"Test Steam","price_overview":{"currency":"EUR","initial":5999,"final":2999,"discount_percent":50,"initial_formatted":"59,99€","final_formatted":"29,99€"}}}}"""),
                    ["/api/appdetails?appids=731&cc=fr&l=fr&filters=price_overview"] = _ => TestJsonResponse("""{"731":{"success":true,"data":[]}}"""),
                    ["/api/appdetails?appids=731&cc=fr&l=fr"] = _ => TestJsonResponse("""{"731":{"success":true,"data":{"name":"Retour Steam","price_overview":{"currency":"EUR","initial":2000,"final":1000,"discount_percent":50}}}}"""),
                    ["/api/appdetails?appids=732&cc=fr&l=fr&filters=price_overview"] = _ => TestJsonResponse("""{"732":{"success":false}}"""),
                    ["/api/appdetails?appids=733&cc=fr&l=fr&filters=price_overview"] = _ => TestJsonResponse("""{"733":{"success":true,"data":{"name":"Jeu Gratuit","is_free":true}}}""")
                };
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = TestPriceRouter(prSteamRoutes, prSteamReq),
                    UtcNow = () => prSteamClock,
                    Delay = _ => Task.CompletedTask,
                    SteamInterval = TimeSpan.FromMilliseconds(1500)
                });
                var prSteam = await Call("priceGet", new { key = "lib:steam", name = "Test Steam", steamAppId = 730 });
                var prSteamOffer = Len(prSteam, "offers") > 0 ? prSteam.GetProperty("offers")[0] : default;
                bool prSteamOk = Str(prSteam, "status") == "ok" && Str(prSteam, "provider") == "steam"
                    && Str(prSteam, "attribution") == "Prix fournis par Steam" && Str(prSteam, "currency") == "EUR"
                    && Len(prSteam, "offers") == 1 && Str(prSteamOffer, "store") == "Steam"
                    && prSteamOffer.GetProperty("price").GetDecimal() == 29.99m && prSteamOffer.GetProperty("regularPrice").GetDecimal() == 59.99m
                    && Int(prSteamOffer, "discountPercent") == 50 && Str(prSteamOffer, "url") == "https://store.steampowered.com/app/730/"
                    && prSteamReq.Count == 1 && prSteamReq.All(r => r.StartsWith("store.steampowered.com/", StringComparison.Ordinal))
                    && prSteamReq[0].Contains("cc=be", StringComparison.Ordinal);
                Check(sb, ref errors, "prix Steam : ID Steam connu -> prix EUR, remise, lien magasin officiel, aucun appel CheapShark",
                    prSteamOk, $"status={Str(prSteam, "status")} req={string.Join(" | ", prSteamReq)}");
                var prSteamCached = await Call("priceGet", new { key = "lib:steam", name = "Test Steam", steamAppId = 730 });
                await Call("saveSettings", new { priceCountry = "FR" });
                var prSteamFr = await Call("priceGet", new { key = "lib:steam", name = "Test Steam", steamAppId = 730 });
                Check(sb, ref errors, "prix Steam : cache par pays, changement BE -> FR declenche une requete cc=fr",
                    Bool(prSteamCached, "fromCache") && !Bool(prSteamFr, "fromCache") && Str(prSteamFr, "status") == "ok"
                    && prSteamReq.Count == 2 && prSteamReq[1].Contains("cc=fr", StringComparison.Ordinal),
                    $"req={string.Join(" | ", prSteamReq)}");

                var prSteamFallback = await Call("priceGet", new { key = "lib:steam2", name = "Retour Steam", steamAppId = 731 });
                Check(sb, ref errors, "prix Steam : reponse filtree vide -> second essai sans filtre, meme file espacee",
                    Str(prSteamFallback, "status") == "ok" && prSteamFallback.GetProperty("offers")[0].GetProperty("price").GetDecimal() == 10m
                    && Str(prSteamFallback.GetProperty("offers")[0], "currency") == "EUR"
                    && prSteamReq.Count(r => r.Contains("appids=731", StringComparison.Ordinal)) == 2,
                    $"status={Str(prSteamFallback, "status")}");
                var prSteamNotFound = await Call("priceGet", new { key = "lib:steam3", name = "Absent Steam", steamAppId = 732 });
                var prSteamFree = await Call("priceGet", new { key = "lib:steam4", name = "Jeu Gratuit", steamAppId = 733 });
                Check(sb, ref errors, "prix Steam : appid introuvable -> 'Jeu non trouvé' ; jeu gratuit -> 'Jeu gratuit'",
                    Str(prSteamNotFound, "status") == "not_found" && Str(prSteamNotFound, "message") == "Jeu non trouvé"
                    && Str(prSteamFree, "status") == "no_offer" && Str(prSteamFree, "message") == "Jeu gratuit",
                    $"absent={Str(prSteamNotFound, "status")} gratuit={Str(prSteamFree, "status")}");

                // Steam desactive -> repli sur le fournisseur suivant (CheapShark), un seul fournisseur actif par recherche.
                await Call("saveSettings", new { priceEnabled = true, priceProviderOrder = new[] { "steam", "cheapshark", "itad" }, priceCountry = "FR", priceSteamEnabled = false });
                var prFallbackReq = new List<string>();
                var prFallbackRoutes = new Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>>(StringComparer.Ordinal)
                {
                    ["/api/1.0/games?steamAppID=730"] = _ => TestJsonResponse("""[{"gameID":"778","steamAppID":"730","title":"Test Steam"}]"""),
                    ["/api/1.0/games?id=778"] = _ => TestJsonResponse("""{"info":{"title":"Test Steam"},"cheapestPriceEver":{"price":"4.99","date":1700000000},"deals":[{"storeID":"1","dealID":"deal730","price":"9.99","retailPrice":"19.99","savings":"50.0"}]}"""),
                    ["/api/1.0/stores"] = _ => TestJsonResponse("""[{"storeID":"1","storeName":"Steam"}]""")
                };
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = TestPriceRouter(prFallbackRoutes, prFallbackReq),
                    UtcNow = () => prSteamClock,
                    Delay = _ => Task.CompletedTask
                });
                var prSteamOff = await Call("priceGet", new { key = "lib:steamoff", name = "Test Steam", steamAppId = 730 });
                Check(sb, ref errors, "prix : Steam desactive -> fournisseur suivant (CheapShark) seul interroge",
                    Str(prSteamOff, "status") == "ok" && Str(prSteamOff, "provider") == "cheapshark"
                    && prFallbackReq.Count > 0 && prFallbackReq.All(r => r.StartsWith("www.cheapshark.com/", StringComparison.Ordinal)),
                    $"provider={Str(prSteamOff, "provider")} req={string.Join(" | ", prFallbackReq)}");
                await Call("saveSettings", new { priceEnabled = true, priceProviderOrder = new[] { "steam", "cheapshark", "itad" }, priceCountry = "FR", priceSteamEnabled = true });
                int prNoIdCalls = 0;
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = (req, ct) => { prNoIdCalls++; return Task.FromResult(TestJsonResponse("{}", HttpStatusCode.NotFound)); },
                    UtcNow = () => prSteamClock,
                    Delay = _ => Task.CompletedTask
                });
                var prNoSteamId = await Call("priceGet", new { key = "lib:noid", name = "Sans Identifiant Steam" });
                Check(sb, ref errors, "prix : Steam prioritaire sans ID Steam -> ignore, repli CheapShark, jamais d'appel Steam",
                    Str(prNoSteamId, "provider") == "cheapshark" && prNoIdCalls == 1,
                    $"provider={Str(prNoSteamId, "provider")} appels={prNoIdCalls}");

                // --- IsThereAnyDeal : cle en en-tete, UUID en corps, filtre revendeur, URL d'affiliation conservee, lien invalide masque ---
                await Call("saveSettings", new { priceEnabled = true, priceProviderOrder = new[] { "itad", "cheapshark", "steam" }, priceCountry = "FR", priceSteamEnabled = true });
                const string prItadUuid = "018f5f6e-1111-4222-8333-444444444444";
                var prItadSeen = new List<string>();
                var prItadHeaders = new List<string>();
                var prItadBodies = new List<string>();
                Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> prItadSender = (req, ct) =>
                {
                    var uri = req.RequestUri!;
                    lock (prItadSeen) { prItadSeen.Add(uri.Host + uri.PathAndQuery); }
                    if (req.Method == HttpMethod.Post) lock (prItadBodies) prItadBodies.Add(TestRequestBody(req));
                    if (req.Headers.TryGetValues("ITAD-API-Key", out var keyValues)) lock (prItadHeaders) prItadHeaders.AddRange(keyValues);
                    if (uri.PathAndQuery == "/games/lookup/v1?appid=730")
                        return Task.FromResult(TestJsonResponse("""{"found":true,"game":{"id":"018f5f6e-1111-4222-8333-444444444444","title":"Test ITAD"}}"""));
                    if (uri.PathAndQuery == "/games/prices/v3?country=FR" && req.Method == HttpMethod.Post)
                        return Task.FromResult(TestJsonResponse("""
                        [{"id":"018f5f6e-1111-4222-8333-444444444444","historyLow":{"all":{"amount":4.99,"currency":"EUR"}},"deals":[
                          {"shop":{"id":"1","title":"Kinguin"},"price":{"amount":2.99,"currency":"EUR"},"regular":{"amount":9.99,"currency":"EUR"},"cut":70,"url":"https://www.kinguin.net/catalog/test"},
                          {"shop":{"id":"2","title":"GOG"},"price":{"amount":9.99,"currency":"EUR"},"regular":{"amount":19.99,"currency":"EUR"},"cut":50,"url":"https://www.gog.com/game/test?ttag=abc123"},
                          {"shop":{"id":"3","title":"Steam"},"price":{"amount":7.99,"currency":"EUR"},"regular":{"amount":15.99,"currency":"EUR"},"cut":50,"url":"https://store.steampowered.com/app/730/?snr=affiliate"},
                          {"shop":{"id":"4","title":"Boutique Piege"},"price":{"amount":8.50,"currency":"EUR"},"regular":{"amount":10.00,"currency":"EUR"},"cut":15,"url":"https://store.steampowered.com.evil.example/app/730"}
                        ]}]
                        """));
                    if (uri.PathAndQuery == "/games/lookup/v1?appid=555")
                        return Task.FromResult(TestJsonResponse("""{"found":false}"""));
                    return Task.FromResult(TestJsonResponse("{}", HttpStatusCode.NotFound));
                };
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = prItadSender,
                    UtcNow = () => prSteamClock,
                    Delay = _ => Task.CompletedTask,
                    ItadInterval = TimeSpan.FromMilliseconds(700)
                });
                var prItad = await Call("priceGet", new { key = "lib:itad", name = "Test ITAD", steamAppId = 730 });
                var prItadOffers = Len(prItad, "offers") == 3 ? prItad.GetProperty("offers") : default;
                bool prItadOk = Str(prItad, "status") == "ok" && Str(prItad, "provider") == "itad"
                    && Str(prItad, "attribution") == "Prix fournis par IsThereAnyDeal" && Str(prItad, "gameTitle") == "Test ITAD"
                    && prItad.GetProperty("historicalLow").GetDecimal() == 4.99m && Str(prItad, "historicalLowCurrency") == "EUR"
                    && Len(prItad, "offers") == 3
                    && Str(prItadOffers[0], "store") == "Steam" && prItadOffers[0].GetProperty("price").GetDecimal() == 7.99m
                    && Str(prItadOffers[0], "url") == "https://store.steampowered.com/app/730/?snr=affiliate"
                    && Str(prItadOffers[1], "store") == "Boutique Piege" && prItadOffers[1].GetProperty("price").GetDecimal() == 8.50m
                    && Str(prItadOffers[1], "url") == ""
                    && Str(prItadOffers[2], "store") == "GOG" && prItadOffers[2].GetProperty("price").GetDecimal() == 9.99m
                    && Str(prItadOffers[2], "url") == "https://www.gog.com/game/test?ttag=abc123"
                    && !prItad.ToString().Contains("Kinguin", StringComparison.Ordinal)
                    && prItadSeen.Count == 2 && prItadSeen.All(r => r.StartsWith("api.isthereanydeal.com/", StringComparison.Ordinal) && !r.Contains(prItadSecret, StringComparison.Ordinal))
                    && prItadHeaders.Count == 2 && prItadHeaders.All(h => h == prItadSecret)
                    && prItadBodies.Count == 1 && prItadBodies[0] == "[\"" + prItadUuid + "\"]";
                Check(sb, ref errors, "prix ITAD : lookup + POST prices, cle en en-tete ITAD-API-Key (jamais dans l'URL), UUID en corps, tri, filtre Kinguin, historique, attribution",
                    prItadOk, $"status={Str(prItad, "status")} offres={Len(prItad, "offers")} vus={string.Join(" | ", prItadSeen)}");
                Check(sb, ref errors, "prix ITAD : URL d'affiliation conservee telle quelle ; lien hors liste blanche (evil.example) omis -> bouton masque",
                    Str(prItadOffers[2], "url") == "https://www.gog.com/game/test?ttag=abc123" && Str(prItadOffers[1], "url") == "" && Str(prItadOffers[0], "url") == "https://store.steampowered.com/app/730/?snr=affiliate");
                string prCacheAll = string.Join("\n", Directory.GetFiles(PriceService.CacheDirectory, "prix-*.json").Select(File.ReadAllText));
                bool prItadLeak = prCacheAll.Contains(prItadSecret, StringComparison.Ordinal)
                    || (File.Exists(AppPaths.SettingsFile) && File.ReadAllText(AppPaths.SettingsFile).Contains(prItadSecret, StringComparison.Ordinal))
                    || (File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains(prItadSecret, StringComparison.Ordinal))
                    || prItad.ToString().Contains(prItadSecret, StringComparison.Ordinal);
                Check(sb, ref errors, "prix ITAD : aucune fuite de la cle dans l'etat, le cache, settings.json ou le journal", !prItadLeak);
                var prItadNotFound = await Call("priceGet", new { key = "lib:itad2", name = "Absent ITAD", steamAppId = 555 });
                Check(sb, ref errors, "prix ITAD : lookup found=false -> 'Jeu non trouvé'",
                    Str(prItadNotFound, "status") == "not_found" && Str(prItadNotFound, "message") == "Jeu non trouvé",
                    $"status={Str(prItadNotFound, "status")}");

                // --- Validation stricte des liens (https, hote exact, port, userinfo) et ouverture navigateur par defaut ---
                string[] prValidLinks =
                {
                    "https://www.cheapshark.com/redirect?dealID=dealA",
                    "https://store.steampowered.com/app/730/"
                };
                string[] prInvalidLinks =
                {
                    "http://www.cheapshark.com/redirect?dealID=dealA",
                    "https://evilcheapshark.com/redirect?dealID=dealA",
                    "https://cheapshark.com.evil.example/redirect?dealID=dealA",
                    "https://www.cheapshark.com.evil.example/redirect?dealID=dealA",
                    "https://www.cheapshark.com:8443/redirect?dealID=dealA",
                    "https://www.cheapshark.com:444/redirect?dealID=dealA",
                    "https://user:pass@www.cheapshark.com/redirect?dealID=dealA",
                    "https://www.cheapshark.com@evil.example/redirect?dealID=dealA",
                    "https://g2a.com/game/x",
                    "javascript:alert(1)",
                    "file:///C:/Windows/win.ini",
                    "https://127.0.0.1/redirect",
                    "https://www.cheapshark.com.evil.example/"
                };
                Check(sb, ref errors, "prix : validation de liens https valides (CheapShark, Steam) acceptee",
                    PriceLinks.TryValidate(prValidLinks[0], "cheapshark", out _) && PriceLinks.TryValidate(prValidLinks[1], "steam", out _)
                    && PriceLinks.TryValidate("https://www.gog.com/game/test?ttag=abc", "itad", out _));
                Check(sb, ref errors, "prix : validation de liens refuse http, hote hors liste, suffixe evil, port inattendu, userinfo, schema inconnu, fournisseur inconnu",
                    prInvalidLinks.All(u => !PriceLinks.TryValidate(u, "cheapshark", out _))
                    && !PriceLinks.TryValidate("https://www.gog.com/game/test", "cheapshark", out _)
                    && !PriceLinks.TryValidate("https://example.com/x", "itad", out _)
                    && !PriceLinks.TryValidate("https://www.cheapshark.com/redirect?dealID=x", "inconnu", out _));

                string? prOpenBefore = host.LastOpenedUrl;
                int prWebBefore = host.WebOpenCalls;
                string prLastWebBefore = host.LastWebOpenedUrl;
                var prOpenOk = await Call("priceOpenOffer", new { url = prValidLinks[0], provider = "cheapshark" });
                Check(sb, ref errors, "prix : 'Voir l'offre' valide -> OpenUrl navigateur par defaut, jamais WebView2",
                    Bool(prOpenOk, "ok") && host.LastOpenedUrl == prValidLinks[0] && host.WebOpenCalls == prWebBefore && host.LastWebOpenedUrl == prLastWebBefore,
                    $"url={host.LastOpenedUrl}");
                string? prOpenAfterValid = host.LastOpenedUrl;
                int prOpenFailures = 0;
                string prLastOpenError = "";
                foreach (var bad in prInvalidLinks)
                {
                    var err = await CallError("priceOpenOffer", new { url = bad, provider = "cheapshark" });
                    if (err.Length == 0 || !err.Contains("refus", StringComparison.OrdinalIgnoreCase) || err.Contains("evil", StringComparison.OrdinalIgnoreCase)) prOpenFailures++;
                    prLastOpenError = err;
                }
                var prWrongProviderErr = await CallError("priceOpenOffer", new { url = "https://www.gog.com/game/test", provider = "cheapshark" });
                Check(sb, ref errors, "prix : 'Voir l'offre' refuse http, hote usurpe, port, userinfo et mauvais fournisseur ; hote jamais appele, erreur generique",
                    prOpenFailures == 0 && prWrongProviderErr.Length > 0 && host.LastOpenedUrl == prOpenAfterValid && host.WebOpenCalls == prWebBefore,
                    $"echecs={prOpenFailures} dernier={prLastOpenError}");

                var prClear = await Call("priceClearCache");
                Check(sb, ref errors, "prix : vider le cache supprime uniquement les fichiers du cache des prix",
                    Bool(prClear, "ok") && Int(prClear, "count") > 0 && Directory.GetFiles(PriceService.CacheDirectory, "prix-*.json").Length == 0
                    && File.Exists(AppPaths.SettingsFile) && Directory.Exists(Path.Combine(AppPaths.Root, "price-cache")),
                    $"supprimes={Int(prClear, "count")}");

                // Nettoyage : cle ITAD supprimee, prix desactives, service reel restaure.
                await Call("saveSettings", new { priceEnabled = false, priceCountry = "FR", priceProviderOrder = new[] { "cheapshark", "steam", "itad" }, priceSteamEnabled = true, itadKey = "" });
                bool prCleanup = ItadKeyStore.GetKey() == null && !File.Exists(prItadFile) && !copy.PriceEnabled && copy.PriceCountry == "FR";
                Check(sb, ref errors, "prix : nettoyage final (cle ITAD supprimee, prix desactives, pays FR)", prCleanup,
                    $"fichier={File.Exists(prItadFile)} enabled={copy.PriceEnabled}");
                bridge.Prices = new PriceService();
            }

            // ---- 0.22.1 : catalogue de promotions, fiche jeu et liste de suivi (CheapShark simule, aucun appel reseau reel) ----
            {
                var pmDisabled = await Call("promotionsCatalog", new { pageSize = 24 });
                var pmGameDisabled = await Call("promotionsGame", new { gameId = "100" });
                var pmWatchDisabled = await Call("promotionsWatchCheck");
                var pmWatchAddDisabled = await Call("promotionsWatchAdd", new { gameId = "100", title = "Jeu Test", targetPrice = 8 });
                Check(sb, ref errors, "promotions : desactivees -> catalogue, fiche et suivi en statut disabled, aucun reseau, aucun fichier de suivi",
                    Str(pmDisabled, "status") == "disabled" && Str(pmDisabled, "message") == "Prix et promotions désactivés"
                    && Str(pmGameDisabled, "status") == "disabled" && Str(pmGameDisabled, "message") == "Prix et promotions désactivés"
                    && Str(pmWatchDisabled, "status") == "disabled" && Int(pmWatchDisabled, "badgeCount") == 0
                    && Str(pmWatchAddDisabled, "status") == "disabled" && Len(pmWatchAddDisabled, "items") == 0
                    && !File.Exists(PriceWatchlistStore.FilePath),
                    $"catalogue={Str(pmDisabled, "status")} fiche={Str(pmGameDisabled, "status")} suivi={Str(pmWatchDisabled, "status")} fichier={File.Exists(PriceWatchlistStore.FilePath)}");

                const string pmSecret = "promo-secret-test-9271";
                var pmEnabled = await Call("saveSettings", new { priceEnabled = true, priceCountry = "FR", priceProviderOrder = new[] { "cheapshark", "steam", "itad" }, priceSteamEnabled = true, itadKey = pmSecret });
                string pmItadFile = Path.Combine(AppPaths.Root, "secrets", "isthereanydeal.dpapi");
                Check(sb, ref errors, "promotions : activation des prix et cle ITAD chiffree DPAPI, aucun secret dans l'etat",
                    Bool(pmEnabled.GetProperty("settings"), "priceEnabled") && Bool(pmEnabled.GetProperty("settings"), "itadKeySet")
                    && ItadKeyStore.GetKey() == pmSecret && File.Exists(pmItadFile)
                    && !pmEnabled.ToString().Contains(pmSecret, StringComparison.Ordinal),
                    $"enabled={Bool(pmEnabled.GetProperty("settings"), "priceEnabled")} cle={ItadKeyStore.GetKey() == pmSecret}");

                var pmOldLibEnv = bridge.LibraryEnv;
                var pmClock = new DateTime(2027, 1, 2, 4, 0, 0, DateTimeKind.Utc);
                var pmRequests = new List<string>();
                var pmDelays = new List<TimeSpan>();
                string pmStoresJson = """
                    [{"storeID":"1","storeName":"Steam","isActive":1},
                     {"storeID":"2","storeName":"GamersGate","isActive":1},
                     {"storeID":"7","storeName":"Boutique Test","isActive":1},
                     {"storeID":"88","storeName":"G2A","isActive":1},
                     {"storeID":"15","storeName":"Instant Gaming","isActive":1},
                     {"storeID":"3","storeName":"Ancien Magasin","isActive":0}]
                    """;
                string pmDealA = """{"gameID":"100","title":"Jeu Test","steamAppID":"424242","storeID":"1","salePrice":"9.99","normalPrice":"19.99","savings":"50.0","dealRating":"8.5","dealID":"dealA","thumb":"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/424242/header.jpg"}""";
                string pmDealB = """{"gameID":"200","title":"Autre Jeu","steamAppID":null,"storeID":"2","salePrice":"4.99","normalPrice":"19.99","savings":"75.0","dealRating":"6.0","dealID":"dealB","thumb":"https://evil.example/p.jpg"}""";
                string pmDealReseller = """{"gameID":"300","title":"Jeu Revendeur","storeID":"88","salePrice":"1.00","normalPrice":"20.00","savings":"95.0","dealRating":"9.9","dealID":"dealRes"}""";
                string pmDealInactive = """{"gameID":"301","title":"Jeu Ancien","storeID":"3","salePrice":"2.00","normalPrice":"20.00","savings":"90.0","dealRating":"9.0","dealID":"dealOld"}""";
                string pmDealE = """{"gameID":"400","title":"Petit Jeu","storeID":"7","salePrice":"15.00","normalPrice":"20.00","savings":"25.0","dealRating":"5.0","dealID":"dealE"}""";
                string pmDealF = """{"gameID":"500","title":"Jeu Test","storeID":"7","salePrice":"18.00","normalPrice":"20.00","savings":"10.0","dealRating":"4.0","dealID":"dealF"}""";
                string pmDealBadId = """{"gameID":"../x","title":"Indesirable","storeID":"1","salePrice":"1.00","normalPrice":"20.00","savings":"95.0","dealRating":"9.0","dealID":"dealBad"}""";
                string pmDealsPage0 = "[" + string.Join(",", pmDealA, pmDealB, pmDealReseller, pmDealInactive, pmDealE, pmDealF, pmDealBadId) + "]";
                string pmDealFilterOk = """{"gameID":"100","title":"Jeu Test","storeID":"1","salePrice":"9.99","normalPrice":"19.99","savings":"50.0","dealRating":"8.5","dealID":"dealA"}""";
                string pmDealTooHigh = """{"gameID":"110","title":"Jeu Test","storeID":"1","salePrice":"16.99","normalPrice":"19.99","savings":"15.0","dealRating":"8.0","dealID":"dealH"}""";
                string pmDealLowDiscount = """{"gameID":"111","title":"Jeu Test","storeID":"1","salePrice":"9.99","normalPrice":"19.99","savings":"20.0","dealRating":"8.0","dealID":"dealD"}""";
                string pmDealLowRating = """{"gameID":"112","title":"Jeu Test","storeID":"1","salePrice":"8.99","normalPrice":"19.99","savings":"55.0","dealRating":"5.0","dealID":"dealR"}""";
                string pmDealsFiltered = "[" + string.Join(",", pmDealFilterOk, pmDealTooHigh, pmDealLowDiscount, pmDealLowRating) + "]";
                string pmGame100 = """
                    {"info":{"title":"Jeu Test","steamAppID":"424242","thumb":"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/424242/header.jpg"},
                     "cheapestPriceEver":{"price":"4.99"},
                     "deals":[{"storeID":"1","dealID":"dealA","price":"9.99","retailPrice":"19.99","savings":"50.0"},
                              {"storeID":"2","dealID":"dealB","price":"5.99","retailPrice":"19.99","savings":"70.0"},
                              {"storeID":"88","dealID":"dealRes","price":"1.00","retailPrice":"19.99","savings":"95.0"}]}
                    """;
                HttpResponseMessage PmPage(string json, int totalPages)
                {
                    var resp = TestJsonResponse(json);
                    resp.Headers.TryAddWithoutValidation("X-Total-Page-Count", totalPages.ToString());
                    return resp;
                }
                var pmRoutes = new Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>>(StringComparer.Ordinal)
                {
                    ["/api/1.0/stores"] = _ => TestJsonResponse(pmStoresJson),
                    ["/api/1.0/deals?pageNumber=0&pageSize=24&sortBy=DealRating&desc=1"] = _ => PmPage(pmDealsPage0, 3),
                    ["/api/1.0/deals?pageNumber=1&pageSize=24&sortBy=DealRating&desc=1"] = _ => PmPage("[" + pmDealA + "]", 3),
                    ["/api/1.0/deals?pageNumber=2&pageSize=24&sortBy=DealRating&desc=1"] = _ => PmPage("[" + pmDealB + "]", 3),
                    ["/api/1.0/deals?pageNumber=0&pageSize=10&storeID=1&upperPrice=15&title=Jeu%20Test&sortBy=Price&desc=0"] = _ => PmPage(pmDealsFiltered, 5),
                    ["/api/1.0/deals?pageNumber=0&pageSize=24&sortBy=Savings&desc=1"] = _ => PmPage("[]", 0),
                    ["/api/1.0/deals?pageNumber=0&pageSize=24&sortBy=Recent&desc=1"] = _ => PmPage("[]", 0),
                    ["/api/1.0/games?id=100"] = _ => TestJsonResponse(pmGame100),
                    ["/api/1.0/games?id=998"] = _ => TestJsonResponse("{}", HttpStatusCode.InternalServerError)
                };
                for (int pmId = 101; pmId <= 107; pmId++)
                {
                    var gid = pmId.ToString();
                    pmRoutes["/api/1.0/games?id=" + gid] = _ => TestJsonResponse(
                        "{\"info\":{\"title\":\"Jeu " + gid + "\",\"steamAppID\":\"424242\"},\"cheapestPriceEver\":{\"price\":\"4.99\"},\"deals\":["
                        + "{\"storeID\":\"2\",\"price\":\"9.99\",\"retailPrice\":\"19.99\",\"savings\":\"50.0\",\"dealID\":\"deal" + gid + "\"},"
                        + "{\"storeID\":\"88\",\"price\":\"1.00\",\"retailPrice\":\"19.99\",\"savings\":\"95.0\",\"dealID\":\"bad" + gid + "\"}]}");
                }
                var pmLibDir = Path.Combine(testRoot, "LibJeuTest");
                Directory.CreateDirectory(pmLibDir);
                bridge.LibraryEnv = new LibraryEnvironment
                {
                    DetectGames = () => new List<LauncherGame> { new() { Launcher = "steam", Id = "424242", Name = "Jeu Test", InstallDir = pmLibDir } },
                    DetectLauncherExes = () => new Dictionary<string, string>(),
                    OwnedSteamAppIds = () => null
                };
                bridge.Prices = new PriceService(new PriceEnvironment
                {
                    Sender = TestPriceRouter(pmRoutes, pmRequests),
                    UtcNow = () => pmClock,
                    Delay = ts => { pmDelays.Add(ts); pmClock = pmClock.Add(ts); return Task.CompletedTask; },
                    CheapSharkInterval = TimeSpan.FromMilliseconds(1500)
                });
                try
                {
                    string pmLogBefore = File.Exists(AppPaths.LogFile) ? File.ReadAllText(AppPaths.LogFile) : "";
                    var pmCatalog = await Call("promotionsCatalog", new { pageSize = 24 });
                    var pmDeals = pmCatalog.GetProperty("deals");
                    JsonElement? PmDeal(string gameId)
                    {
                        foreach (var d in pmDeals.EnumerateArray()) if (Str(d, "gameId") == gameId) return d;
                        return null;
                    }
                    var pmDealAEl = PmDeal("100");
                    var pmDealBEl = PmDeal("200");
                    var pmDealEEl = PmDeal("400");
                    var pmDealFEl = PmDeal("500");
                    var pmStores = pmCatalog.GetProperty("stores").EnumerateArray().Select(x => Str(x, "name")).ToArray();
                    var pmGameJson = pmCatalog.ToString();
                    Check(sb, ref errors, "promotions : offres du moment (statut ok, USD, attribution, 4 offres valides, pagination X-Total-Page-Count)",
                        Str(pmCatalog, "status") == "ok" && Str(pmCatalog, "provider") == "cheapshark"
                        && Str(pmCatalog, "attribution") == "Prix fournis par CheapShark" && Str(pmCatalog, "currency") == "USD"
                        && Len(pmCatalog, "deals") == 4 && Int(pmCatalog, "totalPages") == 3 && Bool(pmCatalog, "hasMore")
                        && Int(pmCatalog, "page") == 0 && Int(pmCatalog, "pageSize") == 24,
                        $"status={Str(pmCatalog, "status")} offres={Len(pmCatalog, "deals")} pages={Int(pmCatalog, "totalPages")}");
                    Check(sb, ref errors, "promotions : boutiques issues de /stores, revendeurs (G2A, Instant Gaming) et boutique inactive exclus",
                        pmStores.Length == 3 && pmStores.Contains("Steam") && pmStores.Contains("GamersGate") && pmStores.Contains("Boutique Test")
                        && !pmGameJson.Contains("G2A", StringComparison.OrdinalIgnoreCase) && !pmGameJson.Contains("Instant Gaming", StringComparison.OrdinalIgnoreCase)
                        && !pmGameJson.Contains("Ancien Magasin", StringComparison.OrdinalIgnoreCase) && !pmGameJson.Contains("Revendeur", StringComparison.OrdinalIgnoreCase),
                        $"boutiques={string.Join(",", pmStores)}");
                    Check(sb, ref errors, "promotions : offres correctement mappees (prix, prix normal, remise, note, vignette valide sinon vide, lien redirect)",
                        pmDealAEl.HasValue && Str(pmDealAEl.Value, "title") == "Jeu Test" && pmDealAEl.Value.GetProperty("price").GetDecimal() == 9.99m
                        && pmDealAEl.Value.GetProperty("regularPrice").GetDecimal() == 19.99m && Int(pmDealAEl.Value, "discountPercent") == 50
                        && pmDealAEl.Value.GetProperty("rating").GetDecimal() == 8.5m
                        && Str(pmDealAEl.Value, "thumb") == "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/424242/header.jpg"
                        && Str(pmDealAEl.Value, "url") == "https://www.cheapshark.com/redirect?dealID=dealA"
                        && pmDealBEl.HasValue && Str(pmDealBEl.Value, "thumb") == "" && Int(pmDealBEl.Value, "discountPercent") == 75
                        && !pmDeals.EnumerateArray().Any(d => Str(d, "gameId") == "300" || Str(d, "gameId") == "301" || Str(d, "gameId") == "../x"),
                        $"A={(pmDealAEl.HasValue ? Str(pmDealAEl.Value, "url") : "absent")} B={(pmDealBEl.HasValue ? Str(pmDealBEl.Value, "thumb") : "absent")}");
                    Check(sb, ref errors, "promotions : marque 'Dans ma bibliotheque' par id Steam ou titre exact, sans compte",
                        pmDealAEl.HasValue && Bool(pmDealAEl.Value, "inLibrary") && pmDealFEl.HasValue && Bool(pmDealFEl.Value, "inLibrary")
                        && pmDealBEl.HasValue && !Bool(pmDealBEl.Value, "inLibrary") && pmDealEEl.HasValue && !Bool(pmDealEEl.Value, "inLibrary"),
                        $"A={(pmDealAEl.HasValue && Bool(pmDealAEl.Value, "inLibrary"))} B={(pmDealBEl.HasValue && Bool(pmDealBEl.Value, "inLibrary"))} F={(pmDealFEl.HasValue && Bool(pmDealFEl.Value, "inLibrary"))}");
                    Check(sb, ref errors, "promotions : vignettes HTTPS validees (http, hote usurpe, port, userinfo refuses)",
                        PriceService.TryValidatePromoThumb("https://shared.fastly.steamstatic.com/a.jpg", out _)
                        && !PriceService.TryValidatePromoThumb("http://shared.fastly.steamstatic.com/a.jpg", out _)
                        && !PriceService.TryValidatePromoThumb("https://shared.fastly.steamstatic.com.evil.example/a.jpg", out _)
                        && !PriceService.TryValidatePromoThumb("https://shared.fastly.steamstatic.com:8443/a.jpg", out _)
                        && !PriceService.TryValidatePromoThumb("https://user@shared.fastly.steamstatic.com/a.jpg", out _));

                    int pmReqAfterFirst = pmRequests.Count;
                    Check(sb, ref errors, "promotions : premiere requete /deals = sortBy=DealRating&desc=1 (popularite), /stores puis /deals",
                        pmRequests.Any(r => r == "www.cheapshark.com/api/1.0/stores")
                        && pmRequests.Any(r => r == "www.cheapshark.com/api/1.0/deals?pageNumber=0&pageSize=24&sortBy=DealRating&desc=1"),
                        string.Join(" | ", pmRequests));
                    var pmCatalogCache = await Call("promotionsCatalog", new { pageSize = 24 });
                    Check(sb, ref errors, "promotions : cache local 6 h -> seconde demande servie par le cache sans requete",
                        Bool(pmCatalogCache, "fromCache") && Str(pmCatalogCache, "status") == "ok" && Len(pmCatalogCache, "deals") == 4 && pmRequests.Count == pmReqAfterFirst,
                        $"fromCache={Bool(pmCatalogCache, "fromCache")} req={pmRequests.Count}/{pmReqAfterFirst}");
                    pmClock = pmClock.Add(TimeSpan.FromHours(6).Add(TimeSpan.FromMinutes(1)));
                    var pmCatalogExpired = await Call("promotionsCatalog", new { pageSize = 24 });
                    Check(sb, ref errors, "promotions : cache expire apres 6 h -> nouvelle requete /deals",
                        !Bool(pmCatalogExpired, "fromCache") && pmRequests.Count == pmReqAfterFirst + 1,
                        $"fromCache={Bool(pmCatalogExpired, "fromCache")} req={pmRequests.Count}");

                    var pmFiltered = await Call("promotionsCatalog", new { query = "Jeu Test", storeId = "1", maxPrice = 15, minDiscount = 30, minRating = 7, sort = "price", page = 0, pageSize = 10 });
                    var pmFilteredDeals = pmFiltered.GetProperty("deals");
                    Check(sb, ref errors, "promotions : recherche + filtres (boutique, prix max, remise min, note min) + tri prix -> une seule offre valide, parametres transmis",
                        Str(pmFiltered, "status") == "ok" && Len(pmFiltered, "deals") == 1
                        && Str(pmFilteredDeals[0], "gameId") == "100"
                        && pmRequests.Contains("www.cheapshark.com/api/1.0/deals?pageNumber=0&pageSize=10&storeID=1&upperPrice=15&title=Jeu%20Test&sortBy=Price&desc=0")
                        && Int(pmFiltered, "totalPages") == 5 && Bool(pmFiltered, "hasMore"),
                        $"offres={Len(pmFiltered, "deals")} req={string.Join(" | ", pmRequests.Where(r => r.Contains("/deals?")))}");

                    int pmReqBeforeStore = pmRequests.Count;
                    var pmResellerStore = await Call("promotionsCatalog", new { storeId = "88", pageSize = 24 });
                    Check(sb, ref errors, "promotions : boutique revendeuse absente de la liste -> resultat vide sans requete /deals",
                        Str(pmResellerStore, "status") == "ok" && Len(pmResellerStore, "deals") == 0 && Len(pmResellerStore, "stores") == 3
                        && pmRequests.Count == pmReqBeforeStore,
                        $"offres={Len(pmResellerStore, "deals")} req={pmRequests.Count}/{pmReqBeforeStore}");

                    await Call("promotionsCatalog", new { sort = "discount", pageSize = 24 });
                    await Call("promotionsCatalog", new { sort = "recent", pageSize = 24 });
                    var pmPage1 = await Call("promotionsCatalog", new { page = 1, pageSize = 24 });
                    var pmPage2 = await Call("promotionsCatalog", new { page = 2, pageSize = 24 });
                    Check(sb, ref errors, "promotions : tris remise/recence et pagination par lots (hasMore vrai page 1, faux page 2)",
                        pmRequests.Contains("www.cheapshark.com/api/1.0/deals?pageNumber=0&pageSize=24&sortBy=Savings&desc=1")
                        && pmRequests.Contains("www.cheapshark.com/api/1.0/deals?pageNumber=0&pageSize=24&sortBy=Recent&desc=1")
                        && Int(pmPage1, "page") == 1 && Bool(pmPage1, "hasMore") && Len(pmPage1, "deals") == 1
                        && Int(pmPage2, "page") == 2 && !Bool(pmPage2, "hasMore") && Len(pmPage2, "deals") == 1,
                        $"page1={Int(pmPage1, "page")}/{Bool(pmPage1, "hasMore")} page2={Int(pmPage2, "page")}/{Bool(pmPage2, "hasMore")}");
                    Check(sb, ref errors, "promotions : espacement des requetes CheapShark (intervalle 1,5 s)",
                        pmDelays.Any(d => d >= TimeSpan.FromMilliseconds(1500)),
                        string.Join(",", pmDelays.Select(d => d.TotalMilliseconds)));

                    // Fiche d'offre d'un jeu : toutes les boutiques triees par prix, historique, marque bibliotheque.
                    var pmGame = await Call("promotionsGame", new { gameId = "100" });
                    var pmGameOffers = pmGame.GetProperty("offers");
                    Check(sb, ref errors, "promotions : fiche jeu (toutes boutiques triees par prix, revendeur exclu, historique 4.99 USD, dans ma bibliotheque)",
                        Str(pmGame, "status") == "ok" && Str(pmGame, "gameId") == "100" && Str(pmGame, "title") == "Jeu Test"
                        && Str(pmGame, "attribution") == "Prix fournis par CheapShark" && Str(pmGame, "currency") == "USD"
                        && pmGame.GetProperty("historicalLow").GetDecimal() == 4.99m && Bool(pmGame, "inLibrary")
                        && Len(pmGame, "offers") == 2
                        && Str(pmGameOffers[0], "store") == "GamersGate" && pmGameOffers[0].GetProperty("price").GetDecimal() == 5.99m
                        && Str(pmGameOffers[0], "url") == "https://www.cheapshark.com/redirect?dealID=dealB"
                        && Str(pmGameOffers[1], "store") == "Steam" && pmGameOffers[1].GetProperty("price").GetDecimal() == 9.99m
                        && !pmGame.ToString().Contains("G2A", StringComparison.OrdinalIgnoreCase),
                        $"status={Str(pmGame, "status")} offres={Len(pmGame, "offers")} jeu={Str(pmGame, "title")}");
                    int pmReqAfterGame = pmRequests.Count;
                    var pmGameCached = await Call("promotionsGame", new { gameId = "100" });
                    Check(sb, ref errors, "promotions : fiche jeu en cache 6 h, marque bibliotheque recalculee, aucune requete",
                        Bool(pmGameCached, "fromCache") && Bool(pmGameCached, "inLibrary") && pmRequests.Count == pmReqAfterGame,
                        $"fromCache={Bool(pmGameCached, "fromCache")} req={pmRequests.Count}/{pmReqAfterGame}");
                    var pmGameInvalid = await Call("promotionsGame", new { gameId = "../x" });
                    var pmGameMissing = await Call("promotionsGame", new { gameId = "999" });
                    var pmGameError = await Call("promotionsGame", new { gameId = "998" });
                    Check(sb, ref errors, "promotions : fiche jeu identifiant invalide/404 -> not_found 'Jeu non trouvé', erreur serveur -> unavailable discret",
                        Str(pmGameInvalid, "status") == "not_found" && Str(pmGameInvalid, "message") == "Jeu non trouvé"
                        && Str(pmGameMissing, "status") == "not_found" && Str(pmGameMissing, "message") == "Jeu non trouvé"
                        && Str(pmGameError, "status") == "unavailable" && Str(pmGameError, "message") == "Prix indisponible pour le moment",
                        $"invalide={Str(pmGameInvalid, "status")} 404={Str(pmGameMissing, "status")} 500={Str(pmGameError, "status")}");

                    // Liste de suivi : fichier separe, cible, verification 6 h par lots de 6, badge.
                    var pmWatchAdded = await Call("promotionsWatchAdd", new { gameId = "100", title = "Jeu Test", steamAppId = 424242, thumb = "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/424242/header.jpg", targetPrice = 8 });
                    var pmWatchItem0 = pmWatchAdded.GetProperty("items")[0];
                    Check(sb, ref errors, "promotions : ajout au suivi -> fichier separe dans le dossier de donnees, cible enregistree, aucun chemin dans l'etat",
                        Str(pmWatchAdded, "status") == "ok" && Str(pmWatchAdded, "message") == "Jeu ajouté à la liste de suivi."
                        && Len(pmWatchAdded, "items") == 1 && Str(pmWatchItem0, "gameId") == "100"
                        && pmWatchItem0.GetProperty("targetPrice").GetDecimal() == 8m
                        && File.Exists(PriceWatchlistStore.FilePath) && Path.GetDirectoryName(PriceWatchlistStore.FilePath) == AppPaths.Root
                        && !pmWatchAdded.ToString().Contains(AppPaths.Root, StringComparison.OrdinalIgnoreCase),
                        $"items={Len(pmWatchAdded, "items")} fichier={File.Exists(PriceWatchlistStore.FilePath)}");
                    var pmWatchUpdated = await Call("promotionsWatchAdd", new { gameId = "100", title = "Jeu Test", steamAppId = 424242, targetPrice = 4 });
                    Check(sb, ref errors, "promotions : mise a jour d'un jeu suivi -> cible modifiee, pas de doublon",
                        Str(pmWatchUpdated, "message") == "Prix cible mis à jour." && Len(pmWatchUpdated, "items") == 1
                        && pmWatchUpdated.GetProperty("items")[0].GetProperty("targetPrice").GetDecimal() == 4m
                        && Int(pmWatchUpdated, "badgeCount") == 0,
                        $"message={Str(pmWatchUpdated, "message")} items={Len(pmWatchUpdated, "items")}");
                    await Call("promotionsWatchAdd", new { gameId = "100", title = "Jeu Test", steamAppId = 424242, targetPrice = 8 });
                    for (int pmId = 101; pmId <= 107; pmId++)
                        await Call("promotionsWatchAdd", new { gameId = pmId.ToString(), title = "Jeu " + pmId, steamAppId = 424242, targetPrice = 1 });
                    var pmWatchAfterAdds = await Call("promotionsWatchAdd", new { gameId = "100", title = "Jeu Test", steamAppId = 424242, targetPrice = 8 });
                    int pmWatchItems = Len(pmWatchAfterAdds, "items");
                    string pmSettingsRaw = File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8);
                    string pmWatchFileRaw = File.ReadAllText(PriceWatchlistStore.FilePath, Encoding.UTF8);
                    Check(sb, ref errors, "promotions : liste de suivi dans price-watchlist.json (hors settings.json), 8 jeux, aucun secret ni chemin dans le fichier",
                        pmWatchItems == 8 && File.Exists(PriceWatchlistStore.FilePath)
                        && Path.GetDirectoryName(PriceWatchlistStore.FilePath) == AppPaths.Root
                        && !pmSettingsRaw.Contains("watchlist", StringComparison.OrdinalIgnoreCase) && !pmSettingsRaw.Contains("Jeu 107", StringComparison.Ordinal)
                        && pmWatchFileRaw.Contains("Jeu 107", StringComparison.Ordinal) && !pmWatchFileRaw.Contains(pmSecret, StringComparison.Ordinal)
                        && !pmWatchFileRaw.Contains(AppPaths.Root, StringComparison.OrdinalIgnoreCase),
                        $"items={pmWatchItems} settingsWatch={pmSettingsRaw.Contains("watchlist", StringComparison.OrdinalIgnoreCase)}");

                    int pmGameReqBefore = pmRequests.Count(r => r.Contains("/api/1.0/games?id="));
                    var pmWatchChecked = await Call("promotionsWatchCheck");
                    var pmWatchItemsArr = pmWatchChecked.GetProperty("items");
                    int pmCheckedFlags = pmWatchItemsArr.EnumerateArray().Count(x => !IsNull(x, "lastCheckedUtc"));
                    var pmWatched100 = pmWatchItemsArr.EnumerateArray().FirstOrDefault(x => Str(x, "gameId") == "100");
                    int pmGameReqAfter = pmRequests.Count(r => r.Contains("/api/1.0/games?id="));
                    Check(sb, ref errors, "promotions : verification du suivi par lots limites (6 jeux), prix actualise, badge sous cible",
                        Bool(pmWatchChecked, "checkedNow") && Int(pmWatchChecked, "checkedCount") == 6
                        && pmCheckedFlags == 6 && Int(pmWatchChecked, "badgeCount") == 1
                        && pmGameReqAfter - pmGameReqBefore == 6
                        && pmWatched100.ValueKind == JsonValueKind.Object && Bool(pmWatched100, "belowTarget")
                        && pmWatched100.GetProperty("lastPrice").GetDecimal() == 5.99m && Str(pmWatched100, "store") == "GamersGate",
                        $"checked={Int(pmWatchChecked, "checkedCount")} flags={pmCheckedFlags} badge={Int(pmWatchChecked, "badgeCount")} req={(pmGameReqAfter - pmGameReqBefore)}");
                    var pmWatchAgain = await Call("promotionsWatchCheck");
                    Check(sb, ref errors, "promotions : suivi deja verifie il y a moins de 6 h -> aucune requete, badge conserve",
                        !Bool(pmWatchAgain, "checkedNow") && Int(pmWatchAgain, "checkedCount") == 0
                        && Int(pmWatchAgain, "badgeCount") == 1 && pmRequests.Count(r => r.Contains("/api/1.0/games?id=")) == pmGameReqAfter,
                        $"checkedNow={Bool(pmWatchAgain, "checkedNow")} badge={Int(pmWatchAgain, "badgeCount")} req={pmRequests.Count(r => r.Contains("/api/1.0/games?id="))}/{pmGameReqAfter}");
                    pmClock = pmClock.Add(TimeSpan.FromHours(6).Add(TimeSpan.FromMinutes(1)));
                    var pmWatchNext = await Call("promotionsWatchCheck");
                    Check(sb, ref errors, "promotions : apres 6 h, nouvelle verification par lot de 6 sans tache de fond",
                        Bool(pmWatchNext, "checkedNow") && Int(pmWatchNext, "checkedCount") == 6,
                        $"checkedNow={Bool(pmWatchNext, "checkedNow")} checked={Int(pmWatchNext, "checkedCount")}");
                    var pmWatchRemoved = await Call("promotionsWatchRemove", new { gameId = "101" });
                    var pmWatchRemoveAgain = await Call("promotionsWatchRemove", new { gameId = "101" });
                    Check(sb, ref errors, "promotions : retrait du suivi et jeu absent -> messages clairs, liste a 7 jeux",
                        Str(pmWatchRemoved, "message") == "Jeu retiré de la liste de suivi." && Len(pmWatchRemoved, "items") == 7
                        && Str(pmWatchRemoveAgain, "message") == "Jeu absent de la liste de suivi." && Len(pmWatchRemoveAgain, "items") == 7,
                        $"retire={Len(pmWatchRemoved, "items")} absent={Str(pmWatchRemoveAgain, "message")}");
                    var pmWatchLower = await Call("promotionsWatchAdd", new { gameId = "100", title = "Jeu Test", targetPrice = 4 });
                    var pmWatched100Lower = pmWatchLower.GetProperty("items").EnumerateArray().FirstOrDefault(x => Str(x, "gameId") == "100");
                    Check(sb, ref errors, "promotions : cible abaissee sous le dernier prix -> badge retire, cible conservee",
                        pmWatched100Lower.ValueKind == JsonValueKind.Object && !Bool(pmWatched100Lower, "belowTarget") && Int(pmWatchLower, "badgeCount") == 0
                        && pmWatched100Lower.GetProperty("targetPrice").GetDecimal() == 4m,
                        $"badge={Int(pmWatchLower, "badgeCount")} items={Len(pmWatchLower, "items")}");
                    var pmTargetErr = await CallError("promotionsWatchAdd", new { gameId = "100", title = "Jeu Test", targetPrice = "abc" });
                    Check(sb, ref errors, "promotions : cible invalide refusee avec message clair",
                        pmTargetErr == "Prix cible invalide.", $"erreur={pmTargetErr}");

                    // Validation des liens a l'ouverture, navigateur par defaut uniquement, aucun secret/chemin dans les reponses ou le journal.
                    string pmPromoUrl = "https://www.cheapshark.com/redirect?dealID=dealA";
                    string? pmOpenBefore = host.LastOpenedUrl;
                    var pmOpen = await Call("priceOpenOffer", new { url = pmPromoUrl, provider = "cheapshark" });
                    int pmBadOpen = 0;
                    string[] pmBadLinks =
                    {
                        "http://www.cheapshark.com/redirect?dealID=dealA",
                        "https://www.cheapshark.com.evil.example/redirect?dealID=dealA",
                        "https://www.cheapshark.com:8443/redirect?dealID=dealA",
                        "https://user@www.cheapshark.com/redirect?dealID=dealA",
                        "https://evil.example/redirect?dealID=dealA"
                    };
                    foreach (var pmBad in pmBadLinks)
                    {
                        var pmErr = await CallError("priceOpenOffer", new { url = pmBad, provider = "cheapshark" });
                        if (pmErr.Length == 0 || host.LastOpenedUrl != pmPromoUrl || pmErr.Contains("evil", StringComparison.OrdinalIgnoreCase)) pmBadOpen++;
                    }
                    Check(sb, ref errors, "promotions : 'Voir l'offre' ouvre le navigateur par defaut, refuse http, hote usurpe, port, userinfo et hote hors liste",
                        Bool(pmOpen, "ok") && host.LastOpenedUrl == pmPromoUrl && pmBadOpen == 0,
                        $"url={host.LastOpenedUrl} refus={pmBadOpen}");

                    string pmLogRaw = File.Exists(AppPaths.LogFile) ? File.ReadAllText(AppPaths.LogFile) : "";
                    string pmLogDelta = pmLogRaw.StartsWith(pmLogBefore, StringComparison.Ordinal) ? pmLogRaw[pmLogBefore.Length..] : pmLogRaw;
                    string pmSettingsNow = File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8);
                    Check(sb, ref errors, "promotions : aucune fuite de cle, chemin ou secret dans l'etat, le suivi, settings.json ou le journal",
                        !pmCatalog.ToString().Contains(pmSecret, StringComparison.Ordinal) && !pmGame.ToString().Contains(pmSecret, StringComparison.Ordinal)
                        && !pmWatchLower.ToString().Contains(pmSecret, StringComparison.Ordinal) && !pmWatchLower.ToString().Contains(AppPaths.Root, StringComparison.OrdinalIgnoreCase)
                        && !pmLogDelta.Contains(pmSecret, StringComparison.Ordinal) && !pmLogDelta.Contains(testRoot, StringComparison.OrdinalIgnoreCase)
                        && !pmSettingsNow.Contains(pmSecret, StringComparison.Ordinal) && !pmWatchFileRaw.Contains(pmSecret, StringComparison.Ordinal)
                        && !pmWatchFileRaw.Contains(testRoot, StringComparison.OrdinalIgnoreCase),
                        "fuiteSecret=" + (pmLogDelta.Contains(pmSecret, StringComparison.Ordinal) || pmSettingsNow.Contains(pmSecret, StringComparison.Ordinal))
                        + " fuiteChemin=" + (pmLogDelta.Contains(testRoot, StringComparison.OrdinalIgnoreCase) || pmWatchLower.ToString().Contains(AppPaths.Root, StringComparison.OrdinalIgnoreCase) || pmWatchFileRaw.Contains(testRoot, StringComparison.OrdinalIgnoreCase)));

                    // Limite de debit : HTTP 429 + Retry-After -> message discret, cooldown sans nouvelle requete.
                    var pm429Clock = new DateTime(2027, 1, 2, 5, 0, 0, DateTimeKind.Utc);
                    var pm429Req = new List<string>();
                    var pm429Service = new PriceService(new PriceEnvironment
                    {
                        Sender = TestPriceRouter(new Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>>(StringComparer.Ordinal)
                        {
                            ["/api/1.0/stores"] = _ => TestJsonResponse(pmStoresJson),
                            ["/api/1.0/deals?pageNumber=0&pageSize=24&sortBy=Recent&desc=1"] = _ => TestJsonResponse("{}", (HttpStatusCode)429, 30)
                        }, pm429Req),
                        UtcNow = () => pm429Clock,
                        Delay = ts => { pm429Clock = pm429Clock.Add(ts); return Task.CompletedTask; },
                        CheapSharkInterval = TimeSpan.FromMilliseconds(1500)
                    });
                    var pm429First = await pm429Service.GetPromotionsAsync(copy, new PromoCatalogRequest { Sort = "recent", PageSize = 24 });
                    int pm429Deals = pm429Req.Count(r => r.Contains("/api/1.0/deals?"));
                    var pm429Second = await pm429Service.GetPromotionsAsync(copy, new PromoCatalogRequest { Sort = "recent", PageSize = 24 });
                    Check(sb, ref errors, "promotions : HTTP 429 + Retry-After -> etat indisponible discret puis cooldown sans nouvelle requete",
                        pm429First.Status == "unavailable" && pm429First.Message == "Prix indisponible pour le moment"
                        && pm429Second.Status == "unavailable" && pm429Deals == 1 && pm429Req.Count(r => r.Contains("/api/1.0/deals?")) == 1,
                        $"status={pm429First.Status} req={pm429Req.Count(r => r.Contains("/api/1.0/deals?"))}/{pm429Deals}");
                }
                finally
                {
                    bridge.LibraryEnv = pmOldLibEnv;
                    bridge.Prices = new PriceService();
                    await Call("saveSettings", new { priceEnabled = false, priceCountry = "FR", priceProviderOrder = new[] { "cheapshark", "steam", "itad" }, priceSteamEnabled = true, itadKey = "" });
                }
                Check(sb, ref errors, "promotions : nettoyage final (prix desactives, cle ITAD supprimee, service restaure)",
                    !copy.PriceEnabled && ItadKeyStore.GetKey() == null && !File.Exists(pmItadFile),
                    $"enabled={copy.PriceEnabled} fichier={File.Exists(pmItadFile)}");
            }

            // Restauration injection dossier jeu factice
            var rest = await Call("restoreInjection");
            Check(sb, ref errors, "restauration injection (dossier factice propre)", Bool(rest, "ok") && Int(rest, "count") > 0 && !File.Exists(Path.Combine(fakeGame, "winhttp.dll")), $"count={Int(rest, "count")}");
        }
        catch (Exception ex)
        {
            errors++;
            sb.AppendLine("[EXCEPTION] " + ex);
        }
        finally
        {
            try
            {
                var fakeCfg = new GameConfig { Key = "bridge-test", Exe = fakeExe };
                if (InjectionManager.LoadManifest(fakeCfg) != null) InjectionManager.RestoreInjection(fakeCfg);
            }
            catch { }
            AppPaths.RootOverride = null;
            try { if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true); } catch { }
        }
        return Finish(sb, errors, "selftest-bridge.txt");
    }

    private static string SafeTestFileName(string s) => string.Join("_", s.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Selftest lanceur Minecraft : versions installees, Java detecte, resolution de commande (Forge/NeoForge/Fabric/legacy/vanilla) sans lancer le jeu.</summary>
    public static Task<int> RunMinecraftLaunch(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub selftest-minecraft");
        var errors = 0;
        var tmp = Path.Combine(Path.GetTempPath(), "kiwihub-mclaunch-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var mcDir = MinecraftLauncher.MinecraftDir();
            var versions = MinecraftLauncher.GetVersions();
            var javas = MinecraftLauncher.GetJavas();
            sb.AppendLine($"  .minecraft: {mcDir} (versions={versions.Count})");
            sb.AppendLine("  java detectes: " + string.Join(", ", javas.Select(j => j.Major + " (" + j.Source + ")").Distinct()));
            Check(sb, ref errors, "versions Minecraft listees", versions.Count > 0, $"{versions.Count} version(s)");
            Check(sb, ref errors, "Java detecte", javas.Count > 0, string.Join(", ", javas.Select(j => j.Major).Distinct()));
            Check(sb, ref errors, "UUID hors-ligne", System.Text.RegularExpressions.Regex.IsMatch(MinecraftLauncher.OfflineUuid("TestJoueur"), "^[0-9a-f]{8}-[0-9a-f]{4}-3[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$"), MinecraftLauncher.OfflineUuid("TestJoueur"));

            var javaMajors = javas.Select(j => j.Major).ToHashSet();
            int planned = 0, skippedJava = 0;
            var problems = new List<string>();
            foreach (var v in versions)
            {
                if (!javaMajors.Contains(v.JavaMajor)) { skippedJava++; continue; }
                var game = new GameConfig { Key = "mc-selftest", Name = "Minecraft", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id, MinecraftLaunchVersion = v.Id, MinecraftUsername = "TestJoueur", MinecraftMemoryMb = 4096 };
                var dir = Path.Combine(tmp, "profile-" + SafeTestFileName(v.Id));
                try
                {
                    var plan = MinecraftLauncher.Resolve(game, dir, false);
                    bool ok = File.Exists(plan.FileName) && plan.Args.Count > 10 && plan.WorkingDirectory == dir && plan.MainClass.Length > 0 && plan.ClasspathCount > 0
                        && plan.Args.Contains("-Xmx4096M") && plan.Args.Contains("--gameDir") && plan.Args.Contains("--username") && plan.Args.Contains("TestJoueur");
                    if (!ok) problems.Add($"{v.Id}: plan incomplet (args={plan.Args.Count}, cp={plan.ClasspathCount})");
                    planned++;
                }
                catch (Exception ex) { problems.Add($"{v.Id}: {ex.Message}"); }
            }
            Check(sb, ref errors, "resolution des versions avec Java dispo (Forge/NeoForge/Fabric/OptiFine/vanilla)", problems.Count == 0 && planned > 0,
                $"{planned} version(s) resolue(s), {skippedJava} ignoree(s) faute de Java, erreurs={problems.Count}" + (problems.Count > 0 ? " : " + string.Join(" | ", problems.Take(4)) : ""));

            var derived = versions.ToDictionary(v => v.Id, v => v.McVersion, StringComparer.OrdinalIgnoreCase);
            var packs = new[] { "ForgeOptiFine 1.19.2", "bah oui dcp", "CARFTOWN RP", "DeceasedCraft - Urban Zombie Apocalypse DeceasedCraft-5.5.5", "From the Fog Reimagined FTFReimagined-3.2" };
            bool packsOk = derived.TryGetValue("ForgeOptiFine 1.19.2", out var dForge) && dForge == "1.19.2"
                && (!derived.TryGetValue("bah oui dcp", out var d1) || d1 == "1.19.2")
                && (!derived.TryGetValue("CARFTOWN RP", out var d2) || d2 == "1.19.2")
                && (!derived.TryGetValue("DeceasedCraft - Urban Zombie Apocalypse DeceasedCraft-5.5.5", out var d3) || d3 == "1.18.2")
                && (!derived.TryGetValue("From the Fog Reimagined FTFReimagined-3.2", out var d4) || d4 == "1.20.1");
            Check(sb, ref errors, "versions MC derivees (ForgeOptiFine 1.19.2, modpacks Forge 1.19.2 / 1.18.2 / 1.20.1)", packsOk,
                string.Join(", ", packs.Where(derived.ContainsKey).Select(id => id + "=" + derived[id])));

            var forge = versions.FirstOrDefault(v => v.Id.Equals("ForgeOptiFine 1.19.2", StringComparison.OrdinalIgnoreCase));
            if (forge != null)
            {
                var game = new GameConfig { Key = "mc-selftest", Name = "Minecraft", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id, MinecraftLaunchVersion = forge.Id, MinecraftUsername = "Notch", MinecraftMemoryMb = 3072 };
                var dir = Path.Combine(tmp, "profile-forge");
                var plan = MinecraftLauncher.Resolve(game, dir, false);
                Check(sb, ref errors, "Forge 1.19.2 : BootstrapLauncher + module path + gameDir profil", plan.MainClass.Contains("BootstrapLauncher") && plan.DisplayCommand.Contains("bootstraplauncher") && plan.DisplayCommand.Contains(dir) && plan.JavaMajor == 17,
                    $"main={plan.MainClass} java={plan.JavaMajor} cp={plan.ClasspathCount}");
            }
            var legacy = versions.FirstOrDefault(v => v.Id.Equals("Forge 1.7.10", StringComparison.OrdinalIgnoreCase));
            if (legacy != null)
            {
                var game = new GameConfig { Key = "mc-selftest", Name = "Minecraft", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id, MinecraftLaunchVersion = legacy.Id, MinecraftUsername = "Notch" };
                var dir = Path.Combine(tmp, "profile-legacy");
                var plan = MinecraftLauncher.Resolve(game, dir, false);
                Check(sb, ref errors, "Forge 1.7.10 (legacy) : LaunchWrapper + Java 8 + arguments", plan.MainClass.Contains("launchwrapper") && plan.JavaMajor == 8 && plan.Args.Contains("--username") && plan.Args.Contains("Notch") && plan.Args.Contains("--gameDir") && plan.Args.Contains(dir),
                    $"main={plan.MainClass} java={plan.JavaMajor} args={plan.Args.Count}");
            }
            var anyModded = versions.FirstOrDefault(v => v.IsModded && javaMajors.Contains(v.JavaMajor));
            if (anyModded != null)
            {
                var game = new GameConfig { Key = "mc-selftest", Name = "Minecraft", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id, MinecraftLaunchVersion = anyModded.Id, MinecraftUsername = "Notch" };
                var dir = Path.Combine(tmp, "profile-vanilla");
                try
                {
                    var plan = MinecraftLauncher.Resolve(game, dir, true);
                    var targetVer = versions.First(v => v.Id.Equals(plan.VersionId, StringComparison.OrdinalIgnoreCase));
                    Check(sb, ref errors, "Lancer sans mods : version vanilla ciblee", targetVer.Loader == "Vanilla" && targetVer.McVersion == anyModded.McVersion, $"version moddee={anyModded.Id} ({anyModded.McVersion}) -> vanilla={plan.VersionId}");
                }
                catch (Exception ex) { Check(sb, ref errors, "Lancer sans mods : version vanilla ciblee", false, ex.Message); }
            }
            string errNoVer = "";
            try { MinecraftLauncher.Resolve(new GameConfig { Key = "mc-selftest", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id }, Path.Combine(tmp, "p2"), false); }
            catch (Exception ex) { errNoVer = ex.Message; }
            Check(sb, ref errors, "version non choisie : message explicite", errNoVer.Contains("Choisis la version Minecraft"), errNoVer);
        }
        catch (Exception ex) { errors++; sb.AppendLine("[EXCEPTION] " + ex); }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } }
        return Task.FromResult(Finish(sb, errors, "selftest-minecraft.txt"));
    }

    /// <summary>Selftest du module Java : correspondances majeur/composant, chemins surs, SHA-1, manifeste officiel Mojang,
    /// installation reelle des runtimes manquants (21 delta, 25 epsilon) et detection par version de Minecraft.</summary>
    public static async Task<int> RunJava(AppSettings settings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KiwiHub selftest-java");
        var errors = 0;
        var tmp = Path.Combine(Path.GetTempPath(), "kiwihub-java-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);

            // 1) Correspondances majeur <-> composant Mojang
            var map = new (int Major, string Comp)[] { (8, "jre-legacy"), (16, "java-runtime-alpha"), (17, "java-runtime-gamma"), (21, "java-runtime-delta"), (25, "java-runtime-epsilon") };
            bool mapOk = map.All(m => JavaRuntimes.ComponentForMajor(m.Major) == m.Comp && JavaRuntimes.MajorForComponent(m.Comp) == m.Major)
                && JavaRuntimes.MajorForComponent("java-runtime-beta") == 17 && JavaRuntimes.MajorForComponent("java-runtime-gamma-snapshot") == 17
                && JavaRuntimes.ComponentForMajor(11) == "";
            Check(sb, ref errors, "correspondance majeur <-> composant Mojang (8, 16, 17, 21, 25)", mapOk,
                string.Join(", ", map.Select(m => m.Major + "=" + m.Comp)));

            // 2) Chemins surs (anti-traversee)
            var baseDir = Path.Combine(tmp, "rt");
            Directory.CreateDirectory(baseDir);
            Check(sb, ref errors, "chemins du manifeste : bin/javaw.exe accepte, traversee/absolu/lecteur refuses",
                JavaRuntimes.SafeTarget(baseDir, "bin/javaw.exe") != null
                && JavaRuntimes.SafeTarget(baseDir, "../evil.exe") == null
                && JavaRuntimes.SafeTarget(baseDir, "bin/../../evil.exe") == null
                && JavaRuntimes.SafeTarget(baseDir, "C:\\Windows\\evil.exe") == null
                && JavaRuntimes.SafeTarget(baseDir, "/etc/passwd") == null
                && JavaRuntimes.SafeTarget(baseDir, "bin\\javaw.exe") != null
                && JavaRuntimes.SafeRel("") == null,
                "bin/javaw.exe, bin\\javaw.exe OK ; ../evil.exe, bin/../../evil.exe, C:\\Windows\\evil.exe, /etc/passwd refuses");

            // 3) Verification SHA-1
            var abc = Path.Combine(tmp, "abc.txt");
            File.WriteAllText(abc, "abc");
            Check(sb, ref errors, "SHA-1 : empreinte valide acceptee, empreinte alteree refusee",
                JavaRuntimes.Sha1Match(abc, "a9993e364706816aba3e25717850c26c9cd0d89d") && !JavaRuntimes.Sha1Match(abc, "0000000000000000000000000000000000000000") && !JavaRuntimes.Sha1Match(abc, ""),
                "abc -> a9993e36…");

            // 3b) Telechargements Java durcis (sans reseau reel)
            {
                bool LogHas(string s) => File.Exists(AppPaths.LogFile) && File.ReadAllText(AppPaths.LogFile).Contains(s);
                var expectedJavaHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "launchermeta.mojang.com", "piston-meta.mojang.com", "piston-data.mojang.com" };
                bool javaHostsOk = JavaRuntimes.DownloadHosts.Count == expectedJavaHosts.Count && expectedJavaHosts.All(JavaRuntimes.DownloadHosts.Contains)
                    && JavaRuntimes.MaxManifestBytes == 4L * 1024 * 1024 && JavaRuntimes.MaxRuntimeFileBytes == ModManager.MaxZipEntryBytes;
                int javaCalls = 0;
                Task<HttpResponseMessage> NeverJava(HttpRequestMessage req, CancellationToken _)
                {
                    javaCalls++;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) });
                }
                var jDestBase = Path.Combine(tmp, "dl-java");
                string jHttp = "", jHost = "", jManHttp = "", jManHost = "";
                try { await HttpDownloader.DownloadToPathAsync("http://piston-data.mojang.com/v1/x.jar", Path.Combine(jDestBase, "http.jar"), 1024, null, JavaRuntimes.DownloadHosts, NeverJava, default, "http.jar"); } catch (Exception ex) { jHttp = ex.Message; }
                try { await HttpDownloader.DownloadToPathAsync("https://evil.example.com/x.jar", Path.Combine(jDestBase, "host.jar"), 1024, null, JavaRuntimes.DownloadHosts, NeverJava, default, "host.jar"); } catch (Exception ex) { jHost = ex.Message; }
                try { await HttpDownloader.GetTextControlledAsync("http://piston-meta.mojang.com/manifest.json", JavaRuntimes.DownloadHosts, 1024, default, NeverJava); } catch (Exception ex) { jManHttp = ex.Message; }
                try { await HttpDownloader.GetTextControlledAsync("https://evil.example.com/manifest.json", JavaRuntimes.DownloadHosts, 1024, default, NeverJava); } catch (Exception ex) { jManHost = ex.Message; }
                Check(sb, ref errors, "telechargements Java : http et hote inconnu refuses sans appel reseau + journal",
                    javaHostsOk && jHttp.Contains("non HTTPS") && jHost.Contains("hôte non autorisé") && jManHttp.Contains("non HTTPS") && jManHost.Contains("hôte non autorisé")
                    && javaCalls == 0 && !Directory.Exists(jDestBase) && LogHas("evil.example.com") && LogHas("non HTTPS"),
                    $"hosts={javaHostsOk} http={jHttp} host={jHost} manHttp={jManHttp} manHost={jManHost} calls={javaCalls}");

                var manifestOkBody = Encoding.UTF8.GetBytes("{\"files\":{}}");
                var manifestBigBody = Encoding.UTF8.GetBytes(new string('x', 200));
                Task<HttpResponseMessage> ManifestOk(HttpRequestMessage req, CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestOkBody) });
                Task<HttpResponseMessage> ManifestBig(HttpRequestMessage req, CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBigBody) });
                var manOk = await HttpDownloader.GetTextControlledAsync("https://piston-meta.mojang.com/manifest.json", JavaRuntimes.DownloadHosts, 1024, default, ManifestOk);
                string manBig = "";
                try { await HttpDownloader.GetTextControlledAsync("https://piston-meta.mojang.com/manifest.json", JavaRuntimes.DownloadHosts, 64, default, ManifestBig); } catch (Exception ex) { manBig = ex.Message; }
                bool manifestOkCase = manOk == "{\"files\":{}}" && manBig.Contains("trop volumineuse") && LogHas("Reponse trop volumineuse (piston-meta.mojang.com");

                var javaBody = Encoding.UTF8.GetBytes("java-runtime-file-content");
                var javaSha1 = Convert.ToHexString(SHA1.HashData(javaBody)).ToLowerInvariant();
                Task<HttpResponseMessage> JavaBody(HttpRequestMessage req, CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(javaBody) });
                var jOkPath = Path.Combine(jDestBase, "ok.bin");
                await HttpDownloader.DownloadToPathAsync("https://piston-data.mojang.com/v1/objects/ok", jOkPath, 1024, new Dictionary<string, string> { ["sha1"] = javaSha1 }, JavaRuntimes.DownloadHosts, JavaBody, default, "ok.bin");
                bool jOk = File.Exists(jOkPath) && File.ReadAllBytes(jOkPath).SequenceEqual(javaBody);
                var jBadPath = Path.Combine(jDestBase, "badhash.bin");
                string jBadHash = "";
                try { await HttpDownloader.DownloadToPathAsync("https://piston-data.mojang.com/v1/objects/bad", jBadPath, 1024, new Dictionary<string, string> { ["sha1"] = new string('0', 40) }, JavaRuntimes.DownloadHosts, JavaBody, default, "badhash.bin"); } catch (Exception ex) { jBadHash = ex.Message; }
                var jBigPath = Path.Combine(jDestBase, "toobig.bin");
                string jBig = "";
                try { await HttpDownloader.DownloadToPathAsync("https://piston-data.mojang.com/v1/objects/big", jBigPath, 8, null, JavaRuntimes.DownloadHosts, JavaBody, default, "toobig.bin"); } catch (Exception ex) { jBig = ex.Message; }
                Check(sb, ref errors, "telechargements Java : manifeste trop gros refuse, hash faux refuse, fichier trop gros refuse, cas normal accepte + journal",
                    manifestOkCase && jOk && jBadHash.Contains("Empreinte") && jBig.Contains("trop volumineux") && !File.Exists(jBadPath) && !File.Exists(jBadPath + ".part") && !File.Exists(jBigPath)
                    && LogHas("Empreinte SHA1/SHA512 invalide pour badhash.bin") && LogHas("Telechargement refuse pour toobig.bin : fichier trop volumineux"),
                    $"manifest={manifestOkCase} ok={jOk} badHash={jBadHash} big={jBig}");
            }

            // 4) Manifeste officiel Mojang (all.json)
            Dictionary<string, MojangRuntimeInfo> all = new();
            string fetchError = "";
            try { all = await JavaRuntimes.GetAllAsync(false); }
            catch (Exception ex) { fetchError = ex.Message; }
            bool allOk = fetchError.Length == 0 && map.All(m => all.TryGetValue(m.Comp, out var inf) && inf.ManifestUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && inf.Name.Length > 0);
            Check(sb, ref errors, "manifeste officiel Mojang (windows-x64) : 5 runtimes avec URL et version", allOk,
                fetchError.Length > 0 ? fetchError : string.Join(" | ", map.Select(m => all.TryGetValue(m.Comp, out var inf) ? $"{m.Comp}={inf.Name}" : m.Comp + "=absent")));

            // 5) Versions de Minecraft : Java requis et composant issus des JSON
            var versions = MinecraftLauncher.GetVersions();
            var v121 = versions.FirstOrDefault(v => v.Id == "1.21");
            var v265 = versions.FirstOrDefault(v => v.Id == "26.4.1");
            var v1192 = versions.FirstOrDefault(v => v.Id == "1.19.2");
            Check(sb, ref errors, "JSON de versions : Java requis + composant (1.21 -> 21/delta, 26.4.1 -> 25/epsilon, 1.19.2 -> 17/gamma)",
                v121 != null && v121.JavaMajor == 21 && v121.JavaComponent == "java-runtime-delta"
                && v265 != null && v265.JavaMajor == 25 && v265.JavaComponent == "java-runtime-epsilon"
                && v1192 != null && v1192.JavaMajor == 17 && v1192.JavaComponent.StartsWith("java-runtime-", StringComparison.OrdinalIgnoreCase),
                $"1.21={v121?.JavaMajor}/{v121?.JavaComponent} ; 26.4.1={v265?.JavaMajor}/{v265?.JavaComponent} ; 1.19.2={v1192?.JavaMajor}/{v1192?.JavaComponent}");

            // 6) Major non fourni par Mojang
            string errMajor = "";
            try { await JavaRuntimes.InstallAsync(11); } catch (Exception ex) { errMajor = ex.Message; }
            Check(sb, ref errors, "majeur non fourni (11) refuse proprement", errMajor.Contains("n'est pas fourni"), errMajor);

            // 7) Installation reelle des runtimes manquants (21 delta, 25 epsilon) puis detection
            var javasBefore = MinecraftLauncher.GetJavas();
            var availMajors = javasBefore.Select(j => j.Major).ToHashSet();
            var installedNow = new List<int>();
            foreach (var major in new[] { 21, 25 })
            {
                if (availMajors.Contains(major)) continue;
                var last = new JavaInstallProgress();
                var prox = new SelfTestProgress(p => last = p);
                try
                {
                    var entry = await JavaRuntimes.InstallAsync(major, prox);
                    installedNow.Add(major);
                    Check(sb, ref errors, $"installation Java {major} (Mojang {entry.Component} {entry.Version})", entry.Major == major && entry.Files > 50 && last.Done && File.Exists(Path.Combine(JavaRuntimes.RuntimeDirOverride ?? Path.Combine(MinecraftLauncher.MinecraftDir(), "runtime"), entry.Dir, "bin", "javaw.exe")),
                        $"{entry.Files} fichiers, progression {last.Percent:0} %, {entry.Dir}");
                }
                catch (Exception ex) { Check(sb, ref errors, $"installation Java {major}", false, ex.Message); }
            }
            if (installedNow.Count == 0) sb.AppendLine("  (Java 21 et 25 deja presents : installation reelle sautee)");

            var javasAfter = MinecraftLauncher.GetJavas();
            var managedComps = JavaRuntimes.ManagedComponents();
            bool has21 = javasAfter.Any(j => j.Major == 21), has25 = javasAfter.Any(j => j.Major == 25);
            Check(sb, ref errors, "Java 21 et 25 detectes apres installation (runtime Mojang)", has21 && has25,
                string.Join(", ", javasAfter.Select(j => $"{j.Major} {j.Version} [{j.Source}]{(j.Managed ? " (géré)" : "")}").Distinct()));
            Check(sb, ref errors, "runtimes.json : composants gérés par KiwiHub", managedComps.Contains("java-runtime-delta") && managedComps.Contains("java-runtime-epsilon"), string.Join(", ", managedComps));
            Check(sb, ref errors, "toutes les versions installees ont leur Java requis",
                versions.All(v => javasAfter.Any(j => j.Major == v.JavaMajor)),
                string.Join(", ", versions.Where(v => javasAfter.All(j => j.Major != v.JavaMajor)).Select(v => v.Id + " (Java " + v.JavaMajor + ")")));

            // 8) Java force par jeu : chemin valide -> utilise ; Java d'un autre majeur -> message clair
            var java17ForForce = javasAfter.FirstOrDefault(j => j.Major == 17);
            if (java17ForForce != null && v1192 != null)
            {
                var gameForce = new GameConfig { Key = "mc-java-force", Name = "Minecraft", Kind = "minecraft", Loader = Loaders.MinecraftMods.Id, MinecraftLaunchVersion = "1.19.2", MinecraftUsername = "TestJava", MinecraftMemoryMb = 2048, MinecraftJavaPath = java17ForForce.Path, MinecraftJvmArgs = "-XX:+UseG1GC -XX:MaxGCPauseMillis=50" };
                try
                {
                    var plan = MinecraftLauncher.Resolve(gameForce, Path.Combine(tmp, "profile-force"), false);
                    Check(sb, ref errors, "Java force par jeu + arguments JVM personnalises", plan.FileName.Equals(java17ForForce.Path, StringComparison.OrdinalIgnoreCase) && plan.JavaMajor == 17 && plan.Args.Contains("-XX:+UseG1GC") && plan.Args.Contains("-XX:MaxGCPauseMillis=50"),
                        $"java={plan.JavaMajor} args={plan.Args.Count}");
                }
                catch (Exception ex) { Check(sb, ref errors, "Java force par jeu + arguments JVM personnalises", false, ex.Message); }

                var bad = gameForce.Clone();
                bad.MinecraftJavaPath = Path.Combine(tmp, "introuvable", "javaw.exe");
                string errBad = "";
                try { MinecraftLauncher.Resolve(bad, Path.Combine(tmp, "p-bad"), false); } catch (Exception ex) { errBad = ex.Message; }
                Check(sb, ref errors, "Java force introuvable refuse avec message clair", errBad.Contains("introuvable") && errBad.Contains("Automatique"), errBad);

                var java8 = javasAfter.FirstOrDefault(j => j.Major == 8);
                if (java8 != null)
                {
                    var bad2 = gameForce.Clone();
                    bad2.MinecraftJavaPath = java8.Path;
                    string errBad2 = "";
                    try { MinecraftLauncher.Resolve(bad2, Path.Combine(tmp, "p-bad2"), false); } catch (Exception ex) { errBad2 = ex.Message; }
                    Check(sb, ref errors, "Java force incompatible (8 pour 1.19.2) refuse avec message clair", errBad2.Contains("ne correspond pas à Java 17"), errBad2);
                }
            }

            // 9) Desinstallation : refuse un Java non gere par KiwiHub
            string errUn = "";
            try { JavaRuntimes.Uninstall(11); } catch (Exception ex) { errUn = ex.Message; }
            Check(sb, ref errors, "desinstallation d'un Java non gere refusee", errUn.Contains("reste manuelle"), errUn);
        }
        catch (Exception ex) { errors++; sb.AppendLine("[EXCEPTION] " + ex); }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } }
        return Finish(sb, errors, "selftest-java.txt");
    }

    private sealed class SelfTestProgress : IProgress<JavaInstallProgress>
    {
        private readonly Action<JavaInstallProgress> _cb;
        public SelfTestProgress(Action<JavaInstallProgress> cb) => _cb = cb;
        public void Report(JavaInstallProgress value) => _cb(value);
    }

    private static string HashFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    private static int Finish(StringBuilder sb, int errors, string file)
    {
        sb.AppendLine(errors == 0 ? "RESULTAT : SUCCES" : $"RESULTAT : {errors} ECHEC(S)");
        var text = sb.ToString();
        Console.Write(text);
        try { File.WriteAllText(Path.Combine(AppPaths.Root, file), text, Encoding.UTF8); } catch { }
        return errors == 0 ? 0 : 1;
    }
}