using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KiwiHub;

public sealed class SteamGameInfo
{
    public int AppId { get; set; }
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string InstallDir { get; set; } = "";
    public override string ToString() => $"{Name} ({AppId})";
}

/// <summary>Detection d'un jeu Unity (Mono / IL2CPP), de sa version, de Steam et des jeux de la bibliotheque Steam.</summary>
public static class GameDetector
{
    private static readonly Regex UnityVersionRegex = new(@"(?<!\d)((?:20\d\d|6000)\.\d+\.\d+[abfp]\d+)(?!\w)", RegexOptions.Compiled);

    public static GameDetection DetectFromExe(string? exePath)
    {
        var result = new GameDetection { Exe = exePath ?? "" };
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return result;
        var exeDir = Path.GetDirectoryName(exePath)!;
        result.Name = Path.GetFileNameWithoutExtension(exePath);
        result.Unity = DetectUnity(exePath, exeDir);
        result.Engine = DetectEngineName(exePath, exeDir, result.Unity);
        if (result.Unity.IsUnity)
            result.SuggestedLoader = result.Unity.Backend == "Mono" ? Loaders.BepInExMono.Id : Loaders.BepInExIL2CPP.Id;
        else
            result.SuggestedLoader = Loaders.None.Id;
        // Dossier MelonLoader deja present dans le jeu (ex. Schedule I) : c'est le loader utilise par ce jeu.
        if (result.Unity.IsUnity && Directory.Exists(Path.Combine(exeDir, "MelonLoader")))
            result.SuggestedLoader = Loaders.MelonLoader.Id;

        result.HasSteamApi = File.Exists(Path.Combine(exeDir, "steam_api64.dll")) || File.Exists(Path.Combine(exeDir, "steam_api.dll"));
        var appIdFile = Path.Combine(exeDir, "steam_appid.txt");
        if (File.Exists(appIdFile))
        {
            try
            {
                if (int.TryParse(File.ReadAllText(appIdFile).Trim(), out var id) && id > 0) result.SteamAppId = id;
            }
            catch { }
        }
        result.SuggestedSteamMode = (result.HasSteamApi || result.SteamAppId != null) ? SteamMode.Auto : SteamMode.Never;
        result.AntiCheat = DetectAntiCheat(exeDir);
        return result;
    }

    /// <summary>Moteur du jeu : Unity, Unreal, GameMaker, Godot ou Inconnu.</summary>
    public static string DetectEngineName(string exePath, string? exeDir = null, DetectedUnity? unity = null)
    {
        exeDir ??= Path.GetDirectoryName(exePath) ?? "";
        unity ??= DetectUnity(exePath, exeDir);
        if (unity.IsUnity) return "Unity";
        if (IsUnrealExe(exePath, exeDir)) return "Unreal";
        try
        {
            if (File.Exists(Path.Combine(exeDir, "data.win"))) return "GameMaker";
            if (Directory.Exists(exeDir) && Directory.EnumerateFiles(exeDir, "*.pck").Any()) return "Godot";
        }
        catch { }
        return "Inconnu";
    }

    private static bool IsUnrealExe(string exePath, string exeDir)
    {
        var name = Path.GetFileName(exePath);
        if (name.Contains("-Win64-Shipping", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            if (exeDir.EndsWith(Path.Combine("Binaries", "Win64"), StringComparison.OrdinalIgnoreCase))
            {
                var gameRoot = Directory.GetParent(Path.GetDirectoryName(exeDir)!)?.Parent?.FullName;
                if (gameRoot != null && Directory.Exists(Path.Combine(gameRoot, "Content", "Paks"))) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>Detecte un anti-triche connu dans le dossier du jeu (EAC, BattlEye, GameGuard, Vanguard).</summary>
    public static string DetectAntiCheat(string? exeDir)
    {
        if (string.IsNullOrWhiteSpace(exeDir) || !Directory.Exists(exeDir)) return "";
        try
        {
            if (Directory.Exists(Path.Combine(exeDir, "EasyAntiCheat"))
                || File.Exists(Path.Combine(exeDir, "EasyAntiCheat.exe"))
                || File.Exists(Path.Combine(exeDir, "EasyAntiCheat_EOS.exe"))
                || File.Exists(Path.Combine(exeDir, "start_protected_game.exe")))
                return "Easy Anti-Cheat";
            if (Directory.Exists(Path.Combine(exeDir, "BattlEye"))
                || File.Exists(Path.Combine(exeDir, "BEService.exe"))
                || File.Exists(Path.Combine(exeDir, "BEService_x64.exe"))
                || File.Exists(Path.Combine(exeDir, "BEClient_x64.dll"))
                || File.Exists(Path.Combine(exeDir, "BEClient.dll")))
                return "BattlEye";
            if (File.Exists(Path.Combine(exeDir, "GameGuard.des")) || Directory.Exists(Path.Combine(exeDir, "GameGuard")))
                return "GameGuard";
            if (File.Exists(Path.Combine(exeDir, "vgc.exe")) || File.Exists(Path.Combine(exeDir, "vgk.sys")))
                return "Vanguard";
            foreach (var sub in Directory.EnumerateDirectories(exeDir))
            {
                var n = Path.GetFileName(sub).ToLowerInvariant();
                if (n == "easyanticheat") return "Easy Anti-Cheat";
                if (n == "battleye") return "BattlEye";
                if (n == "gameguard") return "GameGuard";
            }
        }
        catch { }
        return "";
    }

    public static DetectedUnity DetectUnity(string exePath, string? exeDir = null)
    {
        var info = new DetectedUnity();
        exeDir ??= Path.GetDirectoryName(exePath) ?? "";
        if (!Directory.Exists(exeDir)) return info;
        var baseName = Path.GetFileNameWithoutExtension(exePath);

        var dataDir = Path.Combine(exeDir, baseName + "_Data");
        if (!Directory.Exists(dataDir))
        {
            try
            {
                dataDir = Directory.GetDirectories(exeDir, "*_Data")
                    .FirstOrDefault(d => File.Exists(Path.Combine(d, "globalgamemanagers"))
                                      || Directory.Exists(Path.Combine(d, "Managed"))
                                      || Directory.Exists(Path.Combine(d, "il2cpp_data"))) ?? "";
            }
            catch { dataDir = ""; }
        }
        if (dataDir.Length == 0) return info;

        info.DataDir = dataDir;
        bool hasGameAssembly = File.Exists(Path.Combine(exeDir, "GameAssembly.dll"));
        bool hasIl2CppData = Directory.Exists(Path.Combine(dataDir, "il2cpp_data"));
        bool hasManaged = File.Exists(Path.Combine(dataDir, "Managed", "Assembly-CSharp.dll"));
        bool hasMono = Directory.Exists(Path.Combine(exeDir, "MonoBleedingEdge"));
        bool hasUnityPlayer = File.Exists(Path.Combine(exeDir, "UnityPlayer.dll"));
        bool isUnity = hasUnityPlayer || File.Exists(Path.Combine(dataDir, "globalgamemanagers")) || hasManaged || hasIl2CppData || hasGameAssembly;
        info.IsUnity = isUnity;
        if (!isUnity) return info;

        if (hasGameAssembly || hasIl2CppData) info.Backend = "IL2CPP";
        else if (hasManaged || hasMono) info.Backend = "Mono";
        else info.Backend = "IL2CPP";

        info.Version = ReadUnityVersion(dataDir, exeDir);
        return info;
    }

    private static string ReadUnityVersion(string dataDir, string exeDir)
    {
        foreach (var candidate in new[]
                 {
                     Path.Combine(dataDir, "globalgamemanagers"),
                     Path.Combine(dataDir, "globalgamemanagers.assets"),
                     Path.Combine(exeDir, "UnityPlayer.dll")
                 })
        {
            var v = FindVersionInFile(candidate, 48 * 1024 * 1024);
            if (v.Length > 0) return v;
        }
        return "";
    }

    private static string FindVersionInFile(string file, long maxBytes)
    {
        try
        {
            if (!File.Exists(file)) return "";
            using var fs = File.OpenRead(file);
            var limit = Math.Min(fs.Length, maxBytes);
            var buf = new byte[1024 * 1024 + 64];
            long pos = 0;
            int carry = 0;
            while (pos < limit)
            {
                int toRead = (int)Math.Min(buf.Length - carry, limit - pos);
                if (toRead <= 0) break;
                int n = fs.Read(buf, carry, toRead);
                if (n <= 0) break;
                int total = carry + n;
                var text = Encoding.ASCII.GetString(buf, 0, total);
                var m = UnityVersionRegex.Match(text);
                if (m.Success) return m.Groups[1].Value;
                // conserve la fin du bloc pour ne pas couper une version a cheval
                carry = Math.Min(63, total);
                Buffer.BlockCopy(buf, total - carry, buf, 0, carry);
                pos += n;
            }
        }
        catch { }
        return "";
    }

    // ---- Bibliotheque Steam ----

    public static List<SteamGameInfo> FindSteamGames()
    {
        var results = new List<SteamGameInfo>();
        var steamRoots = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string sp && sp.Length > 0) steamRoots.Add(sp.Replace('/', '\\'));
        }
        catch { }
        foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            var p = Path.Combine(pf, "Steam");
            if (Directory.Exists(p) && !steamRoots.Any(r => r.Equals(p, StringComparison.OrdinalIgnoreCase))) steamRoots.Add(p);
        }

        var libraries = new List<string>();
        foreach (var root in steamRoots)
        {
            if (!libraries.Contains(root, StringComparer.OrdinalIgnoreCase)) libraries.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                var text = File.ReadAllText(vdf);
                foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
                {
                    var p = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(p) && !libraries.Contains(p, StringComparer.OrdinalIgnoreCase)) libraries.Add(p);
                }
            }
            catch { }
        }

        foreach (var lib in libraries)
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            IEnumerable<string> acfs;
            try { acfs = Directory.GetFiles(apps, "appmanifest_*.acf"); } catch { continue; }
            foreach (var acf in acfs)
            {
                try
                {
                    var text = File.ReadAllText(acf);
                    var appIdM = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"");
                    var nameM = Regex.Match(text, "\"name\"\\s+\"([^\"]+)\"");
                    var dirM = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"");
                    if (!appIdM.Success || !dirM.Success) continue;
                    var installDir = Path.Combine(apps, "common", dirM.Groups[1].Value);
                    if (!Directory.Exists(installDir)) continue;
                    var name = nameM.Success ? nameM.Groups[1].Value : dirM.Groups[1].Value;
                    var exe = FindLikelyExe(installDir, name, dirM.Groups[1].Value, 2);
                    if (exe == null) continue;
                    results.Add(new SteamGameInfo
                    {
                        AppId = int.Parse(appIdM.Groups[1].Value),
                        Name = name,
                        Exe = exe,
                        InstallDir = installDir
                    });
                }
                catch { }
            }
        }
        return results.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Cherche l'executable le plus probable d'un jeu dans un dossier (profondeur limitee).</summary>
    public static string? FindLikelyExe(string folder, string? name = null, string? installDir = null, int maxDepth = 2)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
            var candidates = new List<string>();
            void Walk(string dir, int depth)
            {
                if (depth > maxDepth) return;
                try { foreach (var f in Directory.GetFiles(dir, "*.exe")) candidates.Add(f); } catch { }
                if (depth == maxDepth) return;
                try { foreach (var d in Directory.GetDirectories(dir)) Walk(d, depth + 1); } catch { }
            }
            Walk(folder, 0);

            string? best = null;
            int bestScore = -1;
            foreach (var c in candidates)
            {
                if (IsExcludedExe(c)) continue;
                var dir = Path.GetDirectoryName(c)!;
                var baseName = Path.GetFileNameWithoutExtension(c);
                int score = 0;
                if (Directory.Exists(Path.Combine(dir, baseName + "_Data"))) score += 100;
                if (File.Exists(Path.Combine(dir, "UnityPlayer.dll"))) score += 40;
                if (File.Exists(Path.Combine(dir, "GameAssembly.dll"))) score += 20;
                var flatName = (name ?? "").Replace(" ", "");
                if (flatName.Length > 0 && baseName.Equals(flatName, StringComparison.OrdinalIgnoreCase)) score += 30;
                if (installDir != null && baseName.Equals(installDir.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) score += 30;
                if (name != null && name.Length > 0 && name.Contains(baseName, StringComparison.OrdinalIgnoreCase)) score += 15;
                if (name != null && name.Length > 0 && baseName.Contains(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) score += 15;
                if (dir.Equals(folder, StringComparison.OrdinalIgnoreCase)) score += 10;
                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }
        catch { return null; }
    }

    /// <summary>Vrai si l'executable est un outil annexe (crash handler, desinstalleur, launcher, anti-triche...).</summary>
    public static bool IsExcludedExe(string path)
    {
        var n = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return n.Length == 0
            || n.StartsWith("unitycrashhandler") || n.Contains("unins") || n.Contains("redist") || n.Contains("vcredist")
            || n.Contains("dxsetup") || n.Contains("crashhandler") || n.Contains("crashreport") || n.Contains("easyanticheat")
            || n.StartsWith("eac_") || n.Contains("battleye") || n.StartsWith("beservice") || n == "start_protected_game"
            || n.Contains("touchup") || n.Contains("cleanup") || n.Contains("dotnet") || n == "steam"
            || n.Contains("launcher") || n.Contains("updater") || n.Contains("setup") || n.Contains("install")
            || n.Contains("helper") || n.Contains("subprocess") || n.Contains("repair") || n == "unrealcefsubprocess"
            || n.Contains("editor") || n.Contains("server");
    }

    /// <summary>Nom de jeu lisible a partir d'un nom de dossier ou d'exe ("Gang.Beasts.Build.15116041" -> "Gang Beasts").</summary>
    public static string CleanGameName(string raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0) return "";
        s = Regex.Replace(s, @"[._]+", " ");
        s = Regex.Replace(s, @"\s{2,}", " ");
        s = Regex.Replace(s, @"\s*\((?:Build|build|v|V)[^)]*\)", "");
        s = Regex.Replace(s, @"\s+Build\.?\s*\d+.*$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+v\d+[.\s]\d+.*$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+By\s+\S.*$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s{2,}", " ").Trim(' ', '-', '_');
        return s;
    }
}
