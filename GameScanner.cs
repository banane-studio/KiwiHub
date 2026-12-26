using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KiwiHub;

/// <summary>Scan des jeux : launchers (rapide) + disques (profond), fusion, moteur, anti-triche, communaute Thunderstore.</summary>
public static class GameScanner
{
    public sealed class Options
    {
        public bool IncludeDeep { get; set; } = true;
        public IReadOnlyList<string>? Roots { get; set; }
        public IReadOnlyList<DetectedGame>? Cached { get; set; }
        public IProgress<ScanProgress>? Progress { get; set; }
    }

    public sealed class ScanResult
    {
        public List<DetectedGame> All { get; set; } = new();
        public bool DeepScanned { get; set; }
        public int DirsScanned { get; set; }
        public TimeSpan Duration { get; set; }
    }

    /// <summary>Tous les disques prets (fixes et amovibles).</summary>
    public static List<string> AllScanRoots()
    {
        var roots = new List<string>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady) continue;
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                var r = d.RootDirectory.FullName;
                if (Directory.Exists(r) && !roots.Contains(r, StringComparer.OrdinalIgnoreCase)) roots.Add(r);
            }
        }
        catch { }
        return roots;
    }

    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "WinSxS", "WindowsApps", "ProgramData", "AppData",
        "$WinREAgent", "Recovery", "PerfLogs", "MSOCache", "Config.Msi", "Documents and Settings", "OneDriveTemp",
        "node_modules", ".git", ".svn", ".vs", "__pycache__", "cache", "temp", "tmp", "logs",
        "_CommonRedist", "Redistributable", "Redistributables", "BepInEx", "MelonLoader", "Mods", "plugins", "Managed",
        "StreamingAssets", "MonoBleedingEdge", "Content", "D3D12", "Unity", "UnrealEngine",
        "Program Files", "Program Files (x86)", "Program Files (Arm)"
    };

    // -----------------------------------------------------------------------
    // Scan complet (launchers + cache + disques)
    // -----------------------------------------------------------------------

    public static ScanResult Scan(Options opts, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var found = new List<DetectedGame>();
        found.AddRange(GameSources.DetectAll());
        if (opts.Cached != null)
        {
            foreach (var c in opts.Cached)
                if (!string.IsNullOrWhiteSpace(c.Exe) && File.Exists(c.Exe)) found.Add(c);
        }

        int dirs = 0;
        bool deep = false;
        if (opts.IncludeDeep)
        {
            var roots = (opts.Roots ?? AllScanRoots()).ToList();
            var disk = ScanDeep(roots, opts.Progress, out dirs, ct);
            found.AddRange(disk);
            deep = true;
        }

        var merged = Merge(found);
        foreach (var g in merged)
            if (!g.Analyzed) Enrich(g);

        return new ScanResult { All = merged, DeepScanned = deep, DirsScanned = dirs, Duration = sw.Elapsed };
    }

    /// <summary>Fusionne les detections par executable normalise (la source la plus prioritaire gagne).</summary>
    public static List<DetectedGame> Merge(IEnumerable<DetectedGame> items)
    {
        var byExe = new Dictionary<string, DetectedGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in items)
        {
            var key = GameSources.NormalizeExe(g.Exe);
            if (key.Length == 0) continue;
            if (!byExe.TryGetValue(key, out var cur)) { byExe[key] = g; continue; }
            if (GameSources.SourceRank(g.Source) > GameSources.SourceRank(cur.Source))
            {
                FillMissing(g, cur);
                byExe[key] = g;
            }
            else FillMissing(cur, g);
        }
        return byExe.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void FillMissing(DetectedGame target, DetectedGame other)
    {
        if (string.IsNullOrWhiteSpace(target.Name)) target.Name = other.Name;
        if (string.IsNullOrWhiteSpace(target.InstallDir)) target.InstallDir = other.InstallDir;
        if (target.SteamAppId == null) target.SteamAppId = other.SteamAppId;
        if (target.Kind == "thunderstore" && other.Kind != "thunderstore") target.Kind = other.Kind;
        if ((target.Engine ?? "").Length == 0 || target.Engine == "Inconnu") target.Engine = other.Engine;
        if (string.IsNullOrEmpty(target.Backend)) target.Backend = other.Backend;
        if (string.IsNullOrEmpty(target.UnityVersion)) target.UnityVersion = other.UnityVersion;
        if (string.IsNullOrEmpty(target.MinecraftVersion)) target.MinecraftVersion = other.MinecraftVersion;
        if (string.IsNullOrEmpty(target.Community)) target.Community = other.Community;
        if (string.IsNullOrEmpty(target.AntiCheat)) target.AntiCheat = other.AntiCheat;
        if (target.SuggestedLoader == Loaders.None.Id && other.SuggestedLoader != Loaders.None.Id) target.SuggestedLoader = other.SuggestedLoader;
        if (!target.HasSteamApi) target.HasSteamApi = other.HasSteamApi;
        if (!target.Analyzed) target.Analyzed = other.Analyzed;
    }

    /// <summary>Complete un jeu detecte : moteur, backend, loader conseille, anti-triche, nom lisible.</summary>
    public static void Enrich(DetectedGame g)
    {
        try
        {
            if (g.IsMinecraft)
            {
                g.Engine = "Minecraft";
                g.SuggestedLoader = Loaders.MinecraftMods.Id;
                g.Analyzed = true;
                return;
            }
            if (!File.Exists(g.Exe)) { g.Analyzed = true; return; }
            if (string.IsNullOrWhiteSpace(g.InstallDir)) g.InstallDir = Path.GetDirectoryName(g.Exe) ?? "";
            var det = GameDetector.DetectFromExe(g.Exe);
            if (det.Engine.Length > 0) g.Engine = det.Engine;
            g.Backend = det.Unity.Backend;
            g.UnityVersion = det.Unity.Version;
            if (g.Engine == "Unity" && det.Unity.IsUnity) g.SuggestedLoader = det.SuggestedLoader;
            else if (g.Engine != "Unity" && !g.IsMinecraft) g.SuggestedLoader = Loaders.None.Id;
            if (g.IsMinecraft) g.SuggestedLoader = Loaders.MinecraftMods.Id;
            if (!g.HasSteamApi) g.HasSteamApi = det.HasSteamApi;
            if (g.SteamAppId == null && det.SteamAppId is int sid) g.SteamAppId = sid;
            if (string.IsNullOrEmpty(g.AntiCheat)) g.AntiCheat = det.AntiCheat;
            if (string.IsNullOrEmpty(g.Community) && !g.IsMinecraft)
                g.Community = MatchCommunity(g.Name, KnownCommunities);
            if ((g.Name ?? "").Trim().Length == 0)
                g.Name = GameDetector.CleanGameName(Path.GetFileNameWithoutExtension(g.Exe));
            if (string.Equals(g.Source, "disk", StringComparison.OrdinalIgnoreCase))
            {
                var dirName = GameDetector.CleanGameName(Path.GetFileName(g.InstallDir.TrimEnd('\\')));
                var exeName = GameDetector.CleanGameName(Path.GetFileNameWithoutExtension(g.Exe));
                // "SonsOfTheForest.exe" dans "Sons Of The Forest" -> nom lisible du dossier
                if (exeName.Length >= 4 && !exeName.Contains(' ') && dirName.Contains(' ')
                    && string.Equals(exeName.Replace(" ", ""), dirName.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                    exeName = dirName;
                bool genericExe = exeName.Length < 3
                    || exeName.Contains("-Win64-Shipping", StringComparison.OrdinalIgnoreCase)
                    || exeName.Equals("game", StringComparison.OrdinalIgnoreCase)
                    || exeName.Equals("client", StringComparison.OrdinalIgnoreCase)
                    || exeName.Equals("win64", StringComparison.OrdinalIgnoreCase);
                bool genericDir = dirName.Length < 2 || dirName.Equals("Win64", StringComparison.OrdinalIgnoreCase) || dirName.All(char.IsDigit);
                g.Name = genericExe ? (genericDir ? exeName : dirName) : exeName;
                if (g.Name.Length == 0) g.Name = dirName.Length > 0 ? dirName : exeName;
            }
        }
        catch (Exception ex) { AppPaths.Log("Analyse jeu " + g.Exe + " : " + ex.Message); }
        g.Analyzed = true;
    }

    /// <summary>Jeux nouveaux (ni deja configures, ni ignores).</summary>
    public static List<DetectedGame> MergeCandidates(IEnumerable<DetectedGame> found, IEnumerable<GameConfig> existing, IEnumerable<string> ignored)
    {
        var known = new HashSet<string>(existing.Select(g => GameSources.NormalizeExe(g.Exe)).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);
        var skip = new HashSet<string>(ignored.Select(GameSources.NormalizeExe).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<DetectedGame>();
        foreach (var g in found)
        {
            var k = GameSources.NormalizeExe(g.Exe);
            if (k.Length == 0 || known.Contains(k) || skip.Contains(k) || !seen.Add(k)) continue;
            if (string.IsNullOrWhiteSpace(g.Name)) g.Name = GameDetector.CleanGameName(Path.GetFileNameWithoutExtension(g.Exe));
            if (string.IsNullOrWhiteSpace(g.InstallDir)) g.InstallDir = Path.GetDirectoryName(g.Exe) ?? "";
            list.Add(g);
        }
        return list.OrderByDescending(g => g.IsModdable).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public sealed class CandidateGroup
    {
        public DetectedGame Game { get; set; } = new();
        public List<string> Duplicates { get; set; } = new();
    }

    /// <summary>Identite logique d'un jeu (communaute Thunderstore ou type Minecraft) pour dedoublonner les copies.</summary>
    public static string GameIdentity(GameConfig g)
    {
        if (g.IsMinecraft) return "minecraft";
        if (!string.IsNullOrWhiteSpace(g.Community)) return "ts:" + g.Community.Trim().ToLowerInvariant();
        return "name:" + NormalizeCommunityText(g.Name).Replace(" ", "");
    }

    public static string GameIdentity(DetectedGame g)
    {
        if (g.IsMinecraft) return "minecraft";
        if (!string.IsNullOrWhiteSpace(g.Community)) return "ts:" + g.Community.Trim().ToLowerInvariant();
        return "name:" + NormalizeCommunityText(g.Name).Replace(" ", "");
    }

    /// <summary>Nombre minimum de vrais mods (hors loaders et gestionnaires de mods) pour qu'une communaute soit proposee.</summary>
    public const int MinRealMods = 5;

    /// <summary>Ne garde que les jeux reellement moddables (Unity + catalogue Thunderstore avec assez de vrais mods, ou Minecraft),
    /// sans anti-triche, sans doublon des jeux deja configures ni entre candidats (copies F:, G:, test...).</summary>
    public static List<CandidateGroup> SelectModdableCandidates(List<DetectedGame> candidates, IEnumerable<GameConfig> existing)
    {
        var known = new HashSet<string>(existing.Select(GameIdentity), StringComparer.OrdinalIgnoreCase);
        var eligible = candidates
            .Where(g => g.IsModdable && g.AntiCheat.Length == 0 && (g.IsMinecraft || (!string.IsNullOrWhiteSpace(g.Community) && g.RealMods >= MinRealMods)))
            .ToList();
        var groups = new List<CandidateGroup>();
        foreach (var grp in eligible.GroupBy(GameIdentity, StringComparer.OrdinalIgnoreCase))
        {
            if (known.Contains(grp.Key)) continue;
            var ordered = grp.OrderByDescending(g => GameSources.SourceRank(g.Source)).ThenBy(g => g.Exe.Length).ToList();
            var group = new CandidateGroup { Game = ordered[0] };
            for (int i = 1; i < ordered.Count; i++) group.Duplicates.Add(ordered[i].Exe);
            groups.Add(group);
        }
        return groups.OrderBy(g => g.Game.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // -----------------------------------------------------------------------
    // Scan disque
    // -----------------------------------------------------------------------

    public static List<DetectedGame> ScanDeep(IReadOnlyList<string> roots, IProgress<ScanProgress>? progress, out int dirsScanned, CancellationToken ct = default)
    {
        var walker = new DiskWalker(progress, ct);
        try
        {
            var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, roots.Count)) };
            Parallel.ForEach(roots, options, root =>
            {
                try { if (Directory.Exists(root)) walker.Walk(root); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { AppPaths.Log("Scan disque " + root + " : " + ex.Message); }
            });
        }
        catch (AggregateException ex) when (ex.InnerException is OperationCanceledException oce)
        {
            throw oce;
        }
        dirsScanned = walker.Dirs;
        progress?.Report(new ScanProgress { CurrentDir = "", Dirs = walker.Dirs, Found = walker.Games });
        return walker.Found;
    }

    private sealed class DiskWalker
    {
        private const int MaxDepth = 6;
        private readonly ConcurrentBag<DetectedGame> _found = new();
        private readonly IProgress<ScanProgress>? _progress;
        private readonly CancellationToken _ct;
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private int _dirs;
        private int _games;
        private long _lastReport;

        public DiskWalker(IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            _progress = progress;
            _ct = ct;
        }

        public int Dirs => Volatile.Read(ref _dirs);
        public int Games => Volatile.Read(ref _games);
        public List<DetectedGame> Found => _found.ToList();

        public void Walk(string root)
        {
            var stack = new Stack<(string Dir, int Depth)>();
            stack.Push((root, 0));
            while (stack.Count > 0)
            {
                _ct.ThrowIfCancellationRequested();
                var (dir, depth) = stack.Pop();
                var game = TryDetect(dir);
                if (game != null)
                {
                    _found.Add(game);
                    Interlocked.Increment(ref _games);
                    // Sous un jeu detecte on ne descend pas, sauf a la racine ou au 1er niveau
                    // (un dossier de jeux comme "F:\jeux crack" peut contenir un exe isole et d'autres jeux).
                    if (depth > 1) continue;
                }
                if (depth >= MaxDepth) continue;
                IEnumerable<DirectoryInfo> subs;
                try { subs = new DirectoryInfo(dir).EnumerateDirectories(); }
                catch { continue; }
                foreach (var sub in subs)
                {
                    try
                    {
                        if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (sub.Name.StartsWith('.')) continue;
                        if (sub.Name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase)) continue;
                        if (SkipDirNames.Contains(sub.Name)) continue;
                        stack.Push((sub.FullName, depth + 1));
                    }
                    catch { }
                }
            }
        }

        private void Report(string dir)
        {
            int d = Interlocked.Increment(ref _dirs);
            if (_progress == null) return;
            long now = _sw.ElapsedMilliseconds;
            var last = Interlocked.Read(ref _lastReport);
            if (now - last < 200) return;
            if (Interlocked.CompareExchange(ref _lastReport, now, last) != last) return;
            _progress.Report(new ScanProgress { CurrentDir = dir, Dirs = d, Found = Games });
        }

        private DetectedGame? TryDetect(string dir)
        {
            Report(dir);
            DirectoryInfo di;
            try { di = new DirectoryInfo(dir); } catch { return null; }
            var files = new List<string>();
            var dataPrefix = "";
            var hasDataDir = false;
            try
            {
                foreach (var info in di.EnumerateFileSystemInfos())
                {
                    if (info is DirectoryInfo d)
                    {
                        if (d.Name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
                        {
                            hasDataDir = true;
                            if (dataPrefix.Length == 0) dataPrefix = d.Name[..^5];
                        }
                    }
                    else if (info is FileInfo) files.Add(info.Name);
                }
            }
            catch { return null; }
            if (files.Count == 0) return null;

            var exes = files.Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                .Select(f => Path.Combine(dir, f))
                .Where(p => !GameDetector.IsExcludedExe(p)).ToList();

            var unrealExe = exes.FirstOrDefault(e => Path.GetFileName(e).Contains("-Win64-Shipping", StringComparison.OrdinalIgnoreCase));
            if (unrealExe != null)
                return new DetectedGame { Exe = unrealExe, InstallDir = UnrealInstallDir(dir) ?? dir, Source = "disk" };

            if (exes.Count == 0) return null;
            bool unityPlayer = files.Any(f => f.Equals("UnityPlayer.dll", StringComparison.OrdinalIgnoreCase));
            bool gameAssembly = files.Any(f => f.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
            bool dataWin = files.Any(f => f.Equals("data.win", StringComparison.OrdinalIgnoreCase));
            bool pck = files.Any(f => f.EndsWith(".pck", StringComparison.OrdinalIgnoreCase));
            if (!unityPlayer && !hasDataDir && !gameAssembly && !dataWin && !pck) return null;

            var exe = exes.FirstOrDefault(e => dataPrefix.Length > 0 && Path.GetFileNameWithoutExtension(e).Equals(dataPrefix, StringComparison.OrdinalIgnoreCase))
                      ?? exes.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e).Equals(di.Name, StringComparison.OrdinalIgnoreCase))
                      ?? exes[0];
            return new DetectedGame { Exe = exe, InstallDir = dir, Source = "disk" };
        }
    }

    private static string? UnrealInstallDir(string exeDir)
    {
        try
        {
            var d = new DirectoryInfo(exeDir);
            if (!d.Name.Equals("Win64", StringComparison.OrdinalIgnoreCase)) return null;
            var binaries = d.Parent;
            if (binaries == null || !binaries.Name.Equals("Binaries", StringComparison.OrdinalIgnoreCase)) return null;
            var root = binaries.Parent;
            if (root == null) return null;
            if (root.Name.Equals("Engine", StringComparison.OrdinalIgnoreCase)) root = root.Parent;
            return root?.FullName;
        }
        catch { return null; }
    }

    // -----------------------------------------------------------------------
    // Communautes Thunderstore
    // -----------------------------------------------------------------------

    private static readonly List<CommunityInfo> KnownCommunities = new()
    {
        new CommunityInfo { Identifier = "sons-of-the-forest", Name = "Sons Of The Forest" },
        new CommunityInfo { Identifier = "content-warning", Name = "Content Warning" },
        new CommunityInfo { Identifier = "schedule-i", Name = "Schedule I" },
        new CommunityInfo { Identifier = "gang-beasts", Name = "Gang Beasts" },
        new CommunityInfo { Identifier = "raft", Name = "Raft" },
        new CommunityInfo { Identifier = "how-to-fish", Name = "How to Fish" }
    };

    private static readonly Regex NonAlnum = new(@"[^a-z0-9]+", RegexOptions.Compiled);

    public static string NormalizeCommunityText(string? s)
    {
        var t = (s ?? "").Trim().ToLowerInvariant();
        try { t = t.Normalize(NormalizationForm.FormD); } catch { }
        var sb = new StringBuilder(t.Length);
        foreach (var ch in t)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>Associe un nom de jeu a une communaute Thunderstore (nom exact, identifiant, ou forme compacte).</summary>
    public static string MatchCommunity(string? name, IReadOnlyList<CommunityInfo> communities)
    {
        if (string.IsNullOrWhiteSpace(name) || communities.Count == 0) return "";
        var candidates = new List<string>();
        var clean = GameDetector.CleanGameName(name);
        if (clean.Length > 0) candidates.Add(clean);
        var raw = (name ?? "").Trim();
        if (raw.Length > 0 && !raw.Equals(clean, StringComparison.OrdinalIgnoreCase)) candidates.Add(raw);

        foreach (var cand in candidates)
        {
            var norm = NormalizeCommunityText(cand);
            if (norm.Length < 3) continue;
            var compact = norm.Replace(" ", "");
            string? compactHit = null;
            foreach (var c in communities)
            {
                foreach (var t in new[] { c.Name, c.Identifier })
                {
                    var cn = NormalizeCommunityText(t);
                    if (cn.Length == 0) continue;
                    if (cn == norm) return c.Identifier;
                    if (compact.Length >= 4 && compactHit == null && cn.Replace(" ", "") == compact) compactHit = c.Identifier;
                }
            }
            if (compactHit != null) return compactHit;
        }
        return "";
    }

    /// <summary>Associe les candidats a leur communaute Thunderstore et verifie le loader conseille (avec cache).</summary>
    public static async Task PrepareCandidatesAsync(List<DetectedGame> candidates, Action<string>? status = null, CancellationToken ct = default)
    {
        if (candidates.Count == 0) return;
        List<CommunityInfo> communities;
        try { communities = await ThunderstoreSource.GetCommunitiesAsync(false, ct); }
        catch (Exception ex)
        {
            AppPaths.Log("Communautes Thunderstore indisponibles pour le scan : " + ex.Message);
            communities = KnownCommunities;
        }
        if (communities.Count == 0) communities = KnownCommunities;

        foreach (var c in candidates)
        {
            if (c.IsMinecraft || c.Community.Length > 0) continue;
            c.Community = MatchCommunity(c.Name, communities);
            if (c.Community.Length == 0)
                c.Community = MatchCommunity(Path.GetFileNameWithoutExtension(c.Exe), communities);
        }

        var withCommunity = candidates.Where(c => c.Community.Length > 0).ToList();
        if (withCommunity.Count == 0) return;
        int done = 0;
        using var gate = new SemaphoreSlim(4);
        var tasks = withCommunity.Select(async c =>
        {
            await gate.WaitAsync(ct);
            try
            {
                status?.Invoke($"Vérification du catalogue {c.Community}…");
                var (ok, count, loader, realMods) = await ThunderstoreSource.LookupCommunityAsync(c.Community, ct);
                if (!ok || count == 0) { c.Community = ""; return; }
                c.RealMods = realMods;
                if (!string.IsNullOrWhiteSpace(loader) && c.Engine == "Unity") c.SuggestedLoader = loader!;
                int d = Interlocked.Increment(ref done);
                status?.Invoke($"Catalogues vérifiés : {d}/{withCommunity.Count}");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { AppPaths.Log("Lookup communauté " + c.Community + " : " + ex.Message); }
            finally { gate.Release(); }
        }).ToList();
        await Task.WhenAll(tasks);
    }
}
