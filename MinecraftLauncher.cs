using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KiwiHub;

public sealed class McVersionInfo
{
    public string Id { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "Vanilla";
    public bool IsModded { get; set; }
    public int JavaMajor { get; set; }
    public string JavaComponent { get; set; } = "";
    public string Folder { get; set; } = "";
    public string LoaderLabel => Loader;
}

public sealed class McJavaInfo
{
    public int Major { get; set; }
    public string Path { get; set; } = "";
    public string Source { get; set; } = "";
    public string Version { get; set; } = "";
    public string Component { get; set; } = "";
    public bool Managed { get; set; }
    public string Label => $"Java {Major}" + (Version.Length > 0 ? " " + Version : "") + (Source.Length > 0 ? " — " + Source : "");
}

public sealed class McLaunchPlan
{
    public string FileName { get; set; } = "";
    public List<string> Args { get; set; } = new();
    public string WorkingDirectory { get; set; } = "";
    public string VersionId { get; set; } = "";
    public string MainClass { get; set; } = "";
    public int JavaMajor { get; set; }
    public int ClasspathCount { get; set; }
    public string DisplayCommand { get; set; } = "";
    public List<string> Notes { get; set; } = new();
    public int DownloadedFiles { get; set; }
}

/// <summary>Lanceur Minecraft direct : versions installees (.minecraft\versions), Forge / NeoForge / Fabric / OptiFine / vanilla,
/// Java detecte (runtime Mojang + JDK systeme), bibliotheques/fichiers manquants telecharges, partie isolee dans le dossier du profil.</summary>
public static class MinecraftLauncher
{
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public const long MaxMcDownloadBytes = ModManager.MaxZipEntryBytes;
    public const long MaxAssetIndexBytes = 16L * 1024 * 1024;
    /// <summary>Hotes Mojang et Maven des loaders utilises par les JSON de version et les telechargements du lanceur.</summary>
    public static readonly IReadOnlySet<string> DownloadHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "piston-meta.mojang.com", "piston-data.mojang.com", "launchermeta.mojang.com", "launcher.mojang.com",
        "libraries.minecraft.net", "resources.download.minecraft.net",
        "maven.fabricmc.net", "maven.minecraftforge.net", "maven.neoforged.net"
    };

    /// <summary>Dossier .minecraft (surchargeable pour les tests : DirOverride ou variable KIWIHUB_MC_DIR).</summary>
    public static string? DirOverride { get; set; }

    public static string MinecraftDir()
    {
        if (!string.IsNullOrWhiteSpace(DirOverride)) return DirOverride!;
        var env = Environment.GetEnvironmentVariable("KIWIHUB_MC_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
    }

    // -----------------------------------------------------------------------
    // Versions installees
    // -----------------------------------------------------------------------

    public static List<McVersionInfo> GetVersions()
    {
        var list = new List<McVersionInfo>();
        var dir = Path.Combine(MinecraftDir(), "versions");
        if (!Directory.Exists(dir)) return list;
        foreach (var vdir in SafeDirs(dir))
        {
            var id = Path.GetFileName(vdir);
            var json = Path.Combine(vdir, id + ".json");
            if (!File.Exists(json)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(json), Lenient);
                var root = doc.RootElement;
                var info = Describe(root, id);
                info.Folder = vdir;
                list.Add(info);
            }
            catch (Exception ex) { AppPaths.Log("Version MC illisible " + id + " : " + ex.Message); }
        }
        return list.OrderByDescending(v => v.IsModded).ThenBy(v => v.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static McVersionInfo Describe(JsonElement root, string folderId)
    {
        var id = Str(root, "id");
        if (id.Length == 0) id = folderId;
        var mainClass = Str(root, "mainClass");
        var inherits = Str(root, "inheritsFrom");
        var loader = "Vanilla";
        var lower = id.ToLowerInvariant();
        if (mainClass.Contains("fabric", StringComparison.OrdinalIgnoreCase) || lower.StartsWith("fabric-loader") || lower.Contains("fabric-loader")) loader = "Fabric";
        else if (mainClass.Contains("quilt", StringComparison.OrdinalIgnoreCase) || lower.Contains("quilt-loader")) loader = "Quilt";
        else if (mainClass.Contains("bootstraplauncher", StringComparison.OrdinalIgnoreCase))
            loader = (lower.Contains("neoforge") || LibrariesContain(root, "neoforged")) ? "NeoForge" : "Forge";
        else if (mainClass.Contains("minecraftforge", StringComparison.OrdinalIgnoreCase)) loader = "Forge";
        else if (mainClass.Contains("launchwrapper", StringComparison.OrdinalIgnoreCase))
            loader = lower.Contains("forge") ? "Forge (legacy)" : (lower.Contains("optifine") ? "OptiFine (legacy)" : "Legacy");
        else if (lower.Contains("optifine")) loader = "OptiFine";

        var mc = inherits.Length > 0 ? inherits : DeriveMcVersion(id, root);
        int javaMajor = (int)Math.Round(Num(root, "javaVersion", "majorVersion"));
        if (javaMajor <= 0) javaMajor = InferJavaMajor(mc);
        var javaComp = "";
        if (root.TryGetProperty("javaVersion", out var jv) && jv.ValueKind == JsonValueKind.Object && jv.TryGetProperty("component", out var jc) && jc.ValueKind == JsonValueKind.String)
            javaComp = jc.GetString() ?? "";
        return new McVersionInfo
        {
            Id = folderId,
            McVersion = mc,
            Loader = loader,
            IsModded = loader != "Vanilla",
            JavaMajor = javaMajor,
            JavaComponent = javaComp
        };
    }

    private static bool LibrariesContain(JsonElement root, string needle)
    {
        if (!root.TryGetProperty("libraries", out var libs) || libs.ValueKind != JsonValueKind.Array) return false;
        foreach (var lib in libs.EnumerateArray())
            if (Str(lib, "name").Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string DeriveMcVersion(string id, JsonElement root)
    {
        // 1) arguments.game : "--fml.mcVersion" "<version>" (Forge / NeoForge modernes)
        if (root.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object && args.TryGetProperty("game", out var gameArgs) && gameArgs.ValueKind == JsonValueKind.Array)
        {
            string? prev = null;
            foreach (var entry in gameArgs.EnumerateArray())
            {
                var values = new List<string>();
                if (entry.ValueKind == JsonValueKind.String) values.Add(entry.GetString() ?? "");
                else if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("values", out var vals))
                {
                    if (vals.ValueKind == JsonValueKind.String) values.Add(vals.GetString() ?? "");
                    else if (vals.ValueKind == JsonValueKind.Array)
                        foreach (var v in vals.EnumerateArray()) if (v.ValueKind == JsonValueKind.String) values.Add(v.GetString() ?? "");
                }
                foreach (var v in values)
                {
                    if (prev == "--fml.mcVersion" && v.Length > 0) return v;
                    prev = v;
                }
            }
        }
        // 2) bibliotheques Forge / NeoForge / OptiFine (versions moddees anciennes ou sans --fml.mcVersion)
        if (root.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array)
        {
            foreach (var lib in libs.EnumerateArray())
            {
                var name = Str(lib, "name");
                var fm = Regex.Match(name, @"^net\.minecraftforge:forge:(\d+\.\d+(?:\.\d+)?)-", RegexOptions.IgnoreCase);
                if (fm.Success) return fm.Groups[1].Value;
                var nm = Regex.Match(name, @"^net\.neoforged:neoforge:(\d+)\.(\d+)\.", RegexOptions.IgnoreCase);
                if (nm.Success)
                {
                    var major = nm.Groups[1].Value;
                    var minor = nm.Groups[2].Value;
                    return minor == "0" ? $"1.{major}" : $"1.{major}.{minor}";
                }
                var om = Regex.Match(name, @"^optifine:OptiFine:(?:OptiFine-)?(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                if (om.Success) return om.Groups[1].Value;
            }
        }
        // 3) id : version 1.x(.y) uniquement (evite de confondre un numero de modpack comme -5.5.5 avec MC), ou snapshot 23w42a
        var m = Regex.Match(id, @"(?<![\d.])(1\.\d+(?:\.\d+)?)(?![\d.])");
        if (m.Success) return m.Groups[1].Value;
        if (Regex.IsMatch(id, @"^\d{2}w\d{2}[a-z]$")) return id;
        // 4) index d'assets (ex. "1.18")
        var ai = Str(root, "assets");
        if (Regex.IsMatch(ai, @"^1\.\d+(\.\d+)?$")) return ai;
        if (root.TryGetProperty("assetIndex", out var aie) && aie.ValueKind == JsonValueKind.Object)
        {
            var aid = Str(aie, "id");
            if (Regex.IsMatch(aid, @"^1\.\d+(\.\d+)?$")) return aid;
        }
        return "";
    }

    private static int InferJavaMajor(string mc)
    {
        if (string.IsNullOrWhiteSpace(mc)) return 8;
        var parts = mc.Split('.');
        if (!int.TryParse(parts[0], out var a)) return 8;
        if (a != 1) return a >= 26 ? 25 : 21;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out var b) ? b : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out var c) ? c : 0;
        if (minor < 17) return 8;
        if (minor == 17) return 16;
        if (minor < 20) return 17;
        if (minor == 20 && patch <= 4) return 17;
        return 21;
    }

    // -----------------------------------------------------------------------
    // Java
    // -----------------------------------------------------------------------

    /// <summary>Lit JAVA_VERSION dans le fichier "release" d'un runtime (ex. "17.0.15" ou "1.8.0_461").</summary>
    public static string ReadJavaRelease(string home, out int major)
    {
        major = 0;
        try
        {
            var release = Path.Combine(home, "release");
            if (!File.Exists(release)) return "";
            foreach (var line in File.ReadLines(release))
            {
                if (!line.StartsWith("JAVA_VERSION=", StringComparison.OrdinalIgnoreCase)) continue;
                var v = line[(line.IndexOf('=') + 1)..].Trim().Trim('"');
                if (v.StartsWith("1.8")) major = 8;
                else
                {
                    var m = Regex.Match(v, @"^(\d+)");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out var ma)) major = ma;
                }
                return v;
            }
        }
        catch { }
        return "";
    }

    public static List<McJavaInfo> GetJavas()
    {
        var result = new List<McJavaInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var managed = JavaRuntimes.ManagedComponents();
        void Add(string? javaw, string source, string component = "")
        {
            if (string.IsNullOrWhiteSpace(javaw) || !File.Exists(javaw)) return;
            var full = Path.GetFullPath(javaw);
            if (!seen.Add(full)) return;
            var dir = Path.GetDirectoryName(full);
            var home = dir == null ? null : Path.GetDirectoryName(dir);
            if (home == null) return;
            var version = ReadJavaRelease(home, out var major);
            if (major <= 0) return;
            bool isManaged = component.Length > 0 && managed.Contains(component);
            result.Add(new McJavaInfo { Major = major, Path = full, Source = isManaged ? "KiwiHub" : source, Version = version, Component = component, Managed = isManaged });
        }

        // 1) Runtimes Mojang dans .minecraft\runtime (dont ceux installes par KiwiHub)
        try
        {
            var rt = Path.Combine(MinecraftDir(), "runtime");
            if (Directory.Exists(rt))
            {
                foreach (var compDir in SafeDirs(rt))
                {
                    var component = Path.GetFileName(compDir);
                    foreach (var release in Directory.EnumerateFiles(compDir, "release", SearchOption.AllDirectories))
                    {
                        var dir = Path.GetDirectoryName(release);
                        if (dir == null) continue;
                        var javaw = Path.Combine(dir, "bin", "javaw.exe");
                        if (File.Exists(javaw)) Add(javaw, "Minecraft Runtime", component);
                    }
                }
            }
        }
        catch { }

        // 2) JDK / JRE systeme installes
        var roots = new List<string>();
        foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            if (string.IsNullOrEmpty(pf)) continue;
            foreach (var vendor in new[] { "Eclipse Adoptium", "Java", "Microsoft", "Zulu", "BellSoft", "Amazon Corretto", "Semeru", "Temurin", "AdoptOpenJDK" })
                roots.Add(Path.Combine(pf, vendor));
        }
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in SafeDirs(root))
                Add(Path.Combine(dir, "bin", "javaw.exe"), "Systeme");
        }

        // 3) JAVA_HOME
        try
        {
            var jh = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrWhiteSpace(jh)) Add(Path.Combine(jh, "bin", "javaw.exe"), "JAVA_HOME");
        }
        catch { }

        return result.OrderByDescending(j => j.Major).ThenBy(j => j.Managed ? 0 : j.Source == "Minecraft Runtime" ? 1 : j.Source == "JAVA_HOME" ? 2 : 3).ThenBy(j => j.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static int DetectJavaMajor(string javawPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(javawPath);
            var home = dir == null ? null : Path.GetDirectoryName(dir);
            if (home != null)
            {
                ReadJavaRelease(home, out var major);
                return major;
            }
        }
        catch { }
        return 0;
    }

    private static McJavaInfo PickJava(int required, List<McJavaInfo> javas, string? preferredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath))
        {
            var pref = javas.FirstOrDefault(j => j.Path.Equals(preferredPath!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (pref == null) throw new InvalidOperationException($"Le Java choisi pour ce jeu est introuvable : {preferredPath}. Choisis « Automatique » dans Réglages → Minecraft ou réinstalle-le.");
            if (pref.Major != required) throw new InvalidOperationException($"Le Java choisi (Java {pref.Major}) ne correspond pas à Java {required} requis par cette version de Minecraft. Choisis « Automatique » ou un Java {required}.");
            return pref;
        }
        var exact = javas.Where(j => j.Major == required).ToList();
        if (exact.Count > 0) return exact.OrderBy(j => j.Managed ? 0 : j.Source == "Minecraft Runtime" ? 1 : j.Source == "JAVA_HOME" ? 2 : 3).First();
        var avail = javas.Count == 0 ? "aucun" : string.Join(", ", javas.Select(j => "Java " + j.Major).Distinct());
        throw new InvalidOperationException($"Java {required} est requis pour cette version de Minecraft (Java détecté : {avail}). Installe Java {required} depuis l'onglet Java de KiwiHub, puis relance le lancement.");
    }

    // -----------------------------------------------------------------------
    // Resolution de la commande
    // -----------------------------------------------------------------------

    private sealed class MergedVersion
    {
        public string Id = "", MainClass = "", Assets = "", InheritsFrom = "", MinecraftArguments = "", Type = "";
        public JsonElement? AssetIndex, ClientDownload;
        public List<JsonElement> Libraries = new();
        public List<JsonElement> JvmArgs = new();
        public List<JsonElement> GameArgs = new();
        public int JavaMajor;
    }

    public static McLaunchPlan Resolve(GameConfig game, string profileDir, bool vanilla, Action<string>? step = null, string? quickPlayWorld = null)
    {
        var mcDir = MinecraftDir();
        var versions = GetVersions();
        if (versions.Count == 0)
            throw new InvalidOperationException("Aucune version Minecraft trouvée dans " + Path.Combine(mcDir, "versions") + " (lance le launcher officiel au moins une fois).");
        var selectedId = (game.MinecraftLaunchVersion ?? "").Trim();
        var profileMeta = ProfileMeta.Load(profileDir);
        if (!string.IsNullOrWhiteSpace(profileMeta?.LaunchVersion)) selectedId = profileMeta!.LaunchVersion.Trim();
        var selected = selectedId.Length > 0 ? versions.FirstOrDefault(v => v.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase)) : null;

        McVersionInfo target;
        var notes = new List<string>();
        if (vanilla)
        {
            var baseVer = selected?.McVersion ?? "";
            if (baseVer.Length == 0 && !string.IsNullOrWhiteSpace(game.MinecraftVersion)) baseVer = game.MinecraftVersion.Trim();
            var candidates = versions.Where(v => v.Loader == "Vanilla").ToList();
            var pick = candidates.FirstOrDefault(v => v.Id.Equals(baseVer, StringComparison.OrdinalIgnoreCase))
                       ?? candidates.FirstOrDefault(v => v.McVersion.Equals(baseVer, StringComparison.OrdinalIgnoreCase) && baseVer.Length > 0)
                       ?? (selected != null && selected.Loader == "Vanilla" ? selected : null)
                       ?? candidates.FirstOrDefault(v => v.McVersion.Equals(game.MinecraftVersion, StringComparison.OrdinalIgnoreCase));
            if (pick == null)
                throw new InvalidOperationException(baseVer.Length > 0
                    ? $"Aucune version vanilla {baseVer} installée dans .minecraft\\versions pour « Lancer sans mods »."
                    : "Aucune version vanilla installée dans .minecraft\\versions pour « Lancer sans mods ».");
            target = pick;
        }
        else
        {
            if (selected == null)
                throw new InvalidOperationException(selectedId.Length == 0
                    ? "Choisis la version Minecraft à lancer dans Réglages → Minecraft (ex. Forge 1.19.2, NeoForge, Fabric, ou une version vanilla)."
                    : $"Version Minecraft introuvable dans .minecraft\\versions : « {selectedId} ».");
            target = selected;
            if (!target.IsModded) notes.Add("La version choisie est vanilla : les mods du profil ne seront pas chargés (choisis une version Forge / NeoForge / Fabric / OptiFine pour modder).");
        }

        step?.Invoke("Préparation de la version " + target.Id + "…");
        var merged = LoadMerged(mcDir, target.Id);
        var javaMajor = merged.JavaMajor > 0 ? merged.JavaMajor : target.JavaMajor;
        if (javaMajor <= 0) javaMajor = InferJavaMajor(target.McVersion);
        var javas = GetJavas();
        var java = PickJava(javaMajor, javas, game.MinecraftJavaPath);
        var username = string.IsNullOrWhiteSpace(game.MinecraftUsername) ? DefaultUsername() : game.MinecraftUsername.Trim();
        if (username.Length > 16) username = username[..16];
        var uuid = OfflineUuid(username);
        var memory = game.MinecraftMemoryMb > 0 ? Math.Clamp(game.MinecraftMemoryMb, 1024, 32768) : 4096;

        var nativesDir = Path.Combine(profileDir, "natives", SafeName(target.Id));
        // dossier recree a chaque lancement : garantit des natives propres a l'architecture (pas de restes x86/arm64)
        try { if (Directory.Exists(nativesDir)) Directory.Delete(nativesDir, true); } catch { }
        Directory.CreateDirectory(nativesDir);
        Directory.CreateDirectory(profileDir);
        var librariesDir = Path.Combine(mcDir, "libraries");
        Directory.CreateDirectory(librariesDir);
        var downloaded = 0;

        var classpath = new List<string>();
        var seenCp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allLibs = merged.Libraries;
        foreach (var lib in allLibs)
        {
            try
            {
                if (lib.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array && rules.GetArrayLength() > 0 && !EvalRules(rules)) continue;
                var name = Str(lib, "name");
                if (name.Length == 0) continue;
                var parts = name.Split(':');
                var classifier = parts.Length >= 4 ? parts[3] : null;
                bool nativeClassifier = classifier != null && classifier.Contains("natives-windows", StringComparison.OrdinalIgnoreCase);
                if (classifier != null && classifier.Contains("natives-", StringComparison.OrdinalIgnoreCase) && !nativeClassifier) continue;
                if (nativeClassifier)
                {
                    // choisit uniquement les natives de l'architecture de la machine (x64, x86 ou arm64) :
                    // les JSON modernes listent natives-windows, natives-windows-arm64 et natives-windows-x86 avec la meme regle "allow windows".
                    var osArch = RuntimeInformation.OSArchitecture;
                    bool isArm = classifier!.Contains("arm64", StringComparison.OrdinalIgnoreCase);
                    bool isX86 = classifier.Contains("x86", StringComparison.OrdinalIgnoreCase);
                    if (isArm && osArch != Architecture.Arm64) continue;
                    if (isX86 && osArch != Architecture.X86) continue;
                    if (!isArm && !isX86 && osArch != Architecture.X64 && osArch != Architecture.Arm64) continue;
                }

                string? path = null, url = null, sha1 = null;
                bool isNative = nativeClassifier;
                string? legacyNativesKey = null;
                if (lib.TryGetProperty("natives", out var nat) && nat.ValueKind == JsonValueKind.Object && nat.TryGetProperty("windows", out var cls) && cls.ValueKind == JsonValueKind.String)
                {
                    legacyNativesKey = cls.GetString()!.Replace("${arch}", Environment.Is64BitOperatingSystem ? "64" : "32");
                    isNative = true;
                    var art = FindClassifier(lib, legacyNativesKey);
                    if (art != null) { path = Str(art.Value, "path"); url = Str(art.Value, "url"); sha1 = Str(art.Value, "sha1"); }
                }
                if (path == null)
                {
                    JsonElement? art = null;
                    if (lib.TryGetProperty("downloads", out var dls) && dls.ValueKind == JsonValueKind.Object && dls.TryGetProperty("artifact", out var a1) && a1.ValueKind == JsonValueKind.Object) art = a1;
                    else if (lib.TryGetProperty("artifact", out var a2) && a2.ValueKind == JsonValueKind.Object) art = a2;
                    if (art != null) { path = Str(art.Value, "path"); url = Str(art.Value, "url"); sha1 = Str(art.Value, "sha1"); }
                }
                if (string.IsNullOrWhiteSpace(path) && parts.Length >= 3)
                {
                    // Repli : coordonnees Maven (group:artifact:version[:classifier])
                    var group = parts[0];
                    var artifact = parts[1];
                    var version = parts[2];
                    var file = artifact + "-" + version + (classifier != null ? "-" + classifier : "") + ".jar";
                    path = string.Join("/", group.Split('.')) + "/" + artifact + "/" + version + "/" + file;
                }
                if (string.IsNullOrWhiteSpace(path)) continue;
                // Natives modernes : le jar natif n'est jamais sur le classpath
                if (isNative && path!.Contains("-natives-", StringComparison.OrdinalIgnoreCase) && !path.Contains("natives-windows", StringComparison.OrdinalIgnoreCase)) continue;
                var dest = ResolveLibraryPath(librariesDir, path!);
                if (dest == null)
                {
                    notes.Add("Bibliothèque ignorée (chemin refusé) : " + name);
                    continue;
                }
                if (!File.Exists(dest) || (!string.IsNullOrEmpty(sha1) && !Sha1Match(dest, sha1)))
                {
                    if (string.IsNullOrWhiteSpace(url)) { notes.Add("Bibliothèque introuvable (pas d'URL) : " + name); continue; }
                    step?.Invoke("Bibliothèque : " + name + "…");
                    Download(url!, dest, sha1, "bibliothèque " + name);
                    downloaded++;
                }
                if (isNative)
                {
                    ExtractNatives(dest, nativesDir, lib);
                }
                else if (seenCp.Add(Path.GetFullPath(dest)))
                {
                    classpath.Add(dest);
                }
            }
            catch (Exception ex)
            {
                notes.Add("Bibliothèque ignorée (" + Str(lib, "name") + ") : " + ex.Message);
                AppPaths.Log("MC lib " + Str(lib, "name") + " : " + ex.Message);
            }
        }

        // Client jar
        var versionsDir = Path.Combine(mcDir, "versions");
        var clientJar = ResolveVersionJarPath(mcDir, target.Id);
        if (clientJar == null)
            throw new InvalidOperationException("Chemin de version refuse : " + target.Id);
        if (!File.Exists(clientJar))
        {
            // eventuel jar de la version parente (heritage)
            var parentId = ReadInheritsFrom(mcDir, target.Id);
            var parentJar = parentId.Length > 0 ? ResolveVersionJarPath(mcDir, parentId) : null;
            if (parentJar == null && parentId.Length > 0)
                AppPaths.Log("MC version parente ignoree (chemin refuse) : " + parentId);
            if (!string.IsNullOrEmpty(parentId) && parentJar != null && File.Exists(parentJar))
            {
                // Forge/NeoForge/Fabric modernes : le jar du jeu doit s'appeler <version_name>.jar dans le dossier de la version
                // (ignoreList -DignoreList=...,${version_name}.jar et module "minecraft") : on copie le jar vanilla parent sous ce nom.
                try
                {
                    step?.Invoke("Préparation du client " + target.Id + "…");
                    Directory.CreateDirectory(Path.GetDirectoryName(clientJar)!);
                    File.Copy(parentJar, clientJar, false);
                    AppPaths.Log("Client jar copié depuis " + parentId + " vers versions\\" + target.Id + "\\" + target.Id + ".jar");
                }
                catch (Exception ex)
                {
                    AppPaths.Log("Copie du client jar impossible (" + ex.Message + "), utilisation du jar parent.");
                    clientJar = parentJar;
                }
            }
            else if (merged.ClientDownload is { } cd && cd.ValueKind == JsonValueKind.Object && Str(cd, "url").Length > 0)
            {
                step?.Invoke("Téléchargement du client " + target.Id + "…");
                Directory.CreateDirectory(Path.GetDirectoryName(clientJar)!);
                Download(Str(cd, "url"), clientJar, Str(cd, "sha1"), "client.jar " + target.Id);
                downloaded++;
            }
        }
        if (File.Exists(clientJar) && seenCp.Add(Path.GetFullPath(clientJar))) classpath.Add(clientJar);

        // Index d'assets + objets manquants
        var assetsDir = Path.Combine(mcDir, "assets");
        var assetIndexId = merged.AssetIndex is { } ai && ai.ValueKind == JsonValueKind.Object ? Str(ai, "id") : merged.Assets;
        string? indexFile = null;
        if (!string.IsNullOrWhiteSpace(assetIndexId))
        {
            indexFile = ResolveAssetIndexPath(assetsDir, assetIndexId);
            if (indexFile == null)
            {
                notes.Add("Index assets ignoré (chemin refusé) : " + assetIndexId);
                assetIndexId = "";
            }
        }
        if (!string.IsNullOrWhiteSpace(assetIndexId) && indexFile != null)
        {
            if (!File.Exists(indexFile) && merged.AssetIndex is { } aidx && aidx.ValueKind == JsonValueKind.Object && Str(aidx, "url").Length > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(indexFile)!);
                Download(Str(aidx, "url"), indexFile, Str(aidx, "sha1"), "index assets " + assetIndexId, MaxAssetIndexBytes);
                downloaded++;
            }
            if (File.Exists(indexFile))
            {
                try
                {
                    using var idxDoc = JsonDocument.Parse(File.ReadAllText(indexFile), Lenient);
                    if (idxDoc.RootElement.TryGetProperty("objects", out var objs) && objs.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var p in objs.EnumerateObject())
                        {
                            var hash = p.Value.TryGetProperty("hash", out var h) ? h.GetString() ?? "" : "";
                            var objPath = ResolveAssetObjectPath(assetsDir, hash);
                            if (objPath == null) continue;
                            var sub = hash[..2];
                            if (File.Exists(objPath)) continue;
                            if (downloaded % 10 == 0) step?.Invoke("Assets : " + p.Name + "…");
                            Directory.CreateDirectory(Path.GetDirectoryName(objPath)!);
                            Download("https://resources.download.minecraft.net/" + sub + "/" + hash, objPath, hash, "asset " + p.Name);
                            downloaded++;
                        }
                    }
                }
                catch (Exception ex) { notes.Add("Index assets illisible : " + ex.Message); }
            }
        }

        var classpathStr = string.Join(Path.PathSeparator, classpath);
        var placeholders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["auth_player_name"] = username,
            ["version_name"] = target.Id,
            ["game_directory"] = profileDir,
            ["assets_root"] = assetsDir,
            ["assets_index_name"] = assetIndexId ?? "",
            ["auth_uuid"] = uuid,
            ["auth_access_token"] = "0",
            ["auth_session"] = "0",
            ["user_type"] = "legacy",
            ["version_type"] = merged.Type.Length > 0 ? merged.Type : "release",
            ["user_properties"] = "{}",
            ["clientid"] = "0",
            ["auth_xuid"] = "0",
            ["natives_directory"] = nativesDir,
            ["launcher_name"] = "KiwiHub",
            ["launcher_version"] = AppBridge.AppVersion,
            ["classpath"] = classpathStr,
            ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["library_directory"] = librariesDir,
            ["resolution_width"] = "854",
            ["resolution_height"] = "480"
        };

        var args = new List<string>();
        args.Add("-Xms512M");
        args.Add($"-Xmx{memory}M");
        if (!string.IsNullOrWhiteSpace(game.MinecraftJvmArgs))
            foreach (var extra in SplitArgs(game.MinecraftJvmArgs)) if (extra.Length > 0) args.Add(extra);
        bool hasLibraryPath = false, hasClasspathArg = false;
        void AddJvmValue(string raw)
        {
            var v = Expand(raw, placeholders);
            if (v.StartsWith("-Djava.library.path=", StringComparison.OrdinalIgnoreCase)) hasLibraryPath = true;
            if (v == "-cp" || v == "-classpath" || v == "--class-path") hasClasspathArg = true;
            if (v.Length > 0) args.Add(v);
        }
        if (merged.JvmArgs.Count > 0)
        {
            foreach (var entry in merged.JvmArgs) AddArgEntry(entry, AddJvmValue);
        }
        if (!hasLibraryPath) args.Add("-Djava.library.path=" + nativesDir);
        if (!hasClasspathArg)
        {
            args.Add("-cp");
            args.Add(classpathStr);
        }
        args.Add(merged.MainClass);

        if (merged.GameArgs.Count > 0)
        {
            foreach (var entry in merged.GameArgs) AddArgEntry(entry, v => args.Add(Expand(v, placeholders)));
        }
        else if (merged.MinecraftArguments.Length > 0)
        {
            foreach (var token in SplitArgs(merged.MinecraftArguments)) args.Add(Expand(token, placeholders));
        }
        else
        {
            foreach (var a in new[] { "--username", username, "--version", target.Id, "--gameDir", profileDir, "--assetsDir", assetsDir, "--assetIndex", assetIndexId ?? "", "--uuid", uuid, "--accessToken", "0", "--userType", "legacy" })
                args.Add(a);
        }
        if (!string.IsNullOrWhiteSpace(quickPlayWorld))
        {
            var mcParts = (target.McVersion ?? "").Split('.');
            bool quickOk = mcParts.Length >= 2 && (mcParts[0] != "1" || (int.TryParse(mcParts[1], out var qMinor) && qMinor >= 20));
            if (quickOk)
            {
                args.Add("--quickPlaySingleplayer");
                args.Add(quickPlayWorld!.Trim());
            }
        }

        var display = "\"" + java.Path + "\" " + string.Join(" ", args.Select(Quote));
        return new McLaunchPlan
        {
            FileName = java.Path,
            Args = args,
            WorkingDirectory = profileDir,
            VersionId = target.Id,
            MainClass = merged.MainClass,
            JavaMajor = javaMajor,
            ClasspathCount = classpath.Count,
            DisplayCommand = display,
            Notes = notes,
            DownloadedFiles = downloaded
        };
    }

    public static McLaunchPlan Launch(GameConfig game, string profileDir, bool vanilla, out Process? process)
    {
        var plan = Resolve(game, profileDir, vanilla);
        AppPaths.Log("Lancement Minecraft (" + plan.VersionId + ", Java " + plan.JavaMajor + ") : " + plan.DisplayCommand);
        var psi = new ProcessStartInfo
        {
            FileName = plan.FileName,
            WorkingDirectory = plan.WorkingDirectory,
            UseShellExecute = false
        };
        foreach (var a in plan.Args) psi.ArgumentList.Add(a);
        process = Process.Start(psi);
        return plan;
    }

    /// <summary>Loader Modrinth/CurseForge correspondant a une version installee (null si la version n'impose pas de loader : vanilla, OptiFine seul, legacy).</summary>
    public static string? CatalogLoader(McVersionInfo v) => v.Loader switch
    {
        "Fabric" => "Fabric",
        "Quilt" => "Quilt",
        "Forge" or "Forge (legacy)" => "Forge",
        "NeoForge" => "NeoForge",
        _ => null
    };

    public static string DefaultUsername()
    {
        var name = Environment.UserName;
        if (string.IsNullOrWhiteSpace(name)) name = "Joueur";
        name = Regex.Replace(name, @"[^A-Za-z0-9_]", "");
        if (name.Length == 0) name = "Joueur";
        return name.Length > 16 ? name[..16] : name;
    }

    public static string OfflineUuid(string username)
    {
        using var md5 = MD5.Create();
        var hash = md5.ComputeHash(Encoding.UTF8.GetBytes("OfflinePlayer:" + username));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    // -----------------------------------------------------------------------
    // Aides JSON / fichiers
    // -----------------------------------------------------------------------

    private static MergedVersion LoadMerged(string mcDir, string id)
    {
        var json = ResolveVersionJsonPath(mcDir, id);
        if (json == null) throw new InvalidOperationException("Chemin de version refuse : " + id);
        if (!File.Exists(json)) throw new InvalidOperationException("Version JSON introuvable : " + json);
        using var doc = JsonDocument.Parse(File.ReadAllText(json), Lenient);
        var root = doc.RootElement;
        var v = new MergedVersion
        {
            Id = Str(root, "id"),
            MainClass = Str(root, "mainClass"),
            Assets = Str(root, "assets"),
            InheritsFrom = Str(root, "inheritsFrom"),
            MinecraftArguments = Str(root, "minecraftArguments"),
            Type = Str(root, "type"),
            JavaMajor = (int)Math.Round(Num(root, "javaVersion", "majorVersion"))
        };
        if (root.TryGetProperty("assetIndex", out var ai) && ai.ValueKind == JsonValueKind.Object) v.AssetIndex = ai.Clone();
        if (root.TryGetProperty("downloads", out var dls) && dls.ValueKind == JsonValueKind.Object && dls.TryGetProperty("client", out var cl) && cl.ValueKind == JsonValueKind.Object) v.ClientDownload = cl.Clone();
        if (root.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array)
            foreach (var l in libs.EnumerateArray()) if (l.ValueKind == JsonValueKind.Object) v.Libraries.Add(l.Clone());
        if (root.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object)
        {
            if (args.TryGetProperty("jvm", out var jvm) && jvm.ValueKind == JsonValueKind.Array) foreach (var e in jvm.EnumerateArray()) v.JvmArgs.Add(e.Clone());
            if (args.TryGetProperty("game", out var game) && game.ValueKind == JsonValueKind.Array) foreach (var e in game.EnumerateArray()) v.GameArgs.Add(e.Clone());
        }
        if (v.InheritsFrom.Length > 0 && !v.InheritsFrom.Equals(id, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var p = LoadMerged(mcDir, v.InheritsFrom);
                var childLibs = v.Libraries;
                v.Libraries = childLibs.Concat(p.Libraries).ToList();
                v.JvmArgs = p.JvmArgs.Concat(v.JvmArgs).ToList();
                v.GameArgs = p.GameArgs.Concat(v.GameArgs).ToList();
                if (v.MainClass.Length == 0) v.MainClass = p.MainClass;
                if (v.Assets.Length == 0) v.Assets = p.Assets;
                if (v.AssetIndex == null) v.AssetIndex = p.AssetIndex;
                if (v.ClientDownload == null) v.ClientDownload = p.ClientDownload;
                if (v.MinecraftArguments.Length == 0) v.MinecraftArguments = p.MinecraftArguments;
                if (v.Type.Length == 0) v.Type = p.Type;
                if (v.JavaMajor <= 0) v.JavaMajor = p.JavaMajor;
            }
            catch (Exception ex) { AppPaths.Log("Version parente " + v.InheritsFrom + " illisible : " + ex.Message); }
        }
        return v;
    }

    private static string ReadInheritsFrom(string mcDir, string id)
    {
        try
        {
            var json = ResolveVersionJsonPath(mcDir, id);
            if (json == null) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(json), Lenient);
            return Str(doc.RootElement, "inheritsFrom");
        }
        catch { return ""; }
    }

    /// <summary>Chemin relatif confine sous root ; null si absolu, lecteur, traversee ou hors dossier.</summary>
    internal static string? SafeChildPath(string root, string? rel)
    {
        if (string.IsNullOrWhiteSpace(rel) || rel.IndexOf('\0') >= 0) return null;
        try
        {
            var fullRoot = Path.GetFullPath(root);
            var full = Path.GetFullPath(Path.Combine(fullRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
            return ModManager.Inside(fullRoot, full) ? full : null;
        }
        catch { return null; }
    }

    internal static string? ResolveLibraryPath(string librariesDir, string? path)
    {
        var dest = SafeChildPath(librariesDir, path);
        if (dest == null) AppPaths.Log("MC lib : chemin refuse (" + path + ")");
        return dest;
    }

    internal static string? ResolveAssetIndexPath(string assetsDir, string? assetIndexId)
    {
        if (string.IsNullOrWhiteSpace(assetIndexId)) return null;
        var dest = SafeChildPath(Path.Combine(assetsDir, "indexes"), assetIndexId + ".json");
        if (dest == null) AppPaths.Log("MC assets : chemin d'index refuse (" + assetIndexId + ")");
        return dest;
    }

    internal static string? ResolveAssetObjectPath(string assetsDir, string? hash)
    {
        if (string.IsNullOrWhiteSpace(hash) || hash.Length != 40 || !hash.All(Uri.IsHexDigit))
        {
            AppPaths.Log("MC assets : hash refuse (" + hash + ")");
            return null;
        }
        var dest = SafeChildPath(Path.Combine(assetsDir, "objects"), hash[..2] + "/" + hash);
        if (dest == null) AppPaths.Log("MC assets : chemin d'objet refuse (" + hash + ")");
        return dest;
    }

    internal static string? ResolveVersionJsonPath(string mcDir, string? id)
    {
        if (!IsSafeSegment(id))
        {
            AppPaths.Log("MC versions : nom refuse (" + id + ")");
            return null;
        }
        return SafeChildPath(Path.Combine(mcDir, "versions"), id + "/" + id + ".json");
    }

    internal static string? ResolveVersionJarPath(string mcDir, string? id)
    {
        if (!IsSafeSegment(id))
        {
            AppPaths.Log("MC versions : nom refuse (" + id + ")");
            return null;
        }
        return SafeChildPath(Path.Combine(mcDir, "versions"), id + "/" + id + ".jar");
    }

    private static bool IsSafeSegment(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || s == "." || s == "..") return false;
        if (s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        return s.IndexOfAny(new[] { '/', '\\', ':' }) < 0;
    }

    private static bool EvalRules(JsonElement rules)
    {
        if (rules.ValueKind != JsonValueKind.Array || rules.GetArrayLength() == 0) return true;
        bool allowed = false;
        foreach (var rule in rules.EnumerateArray())
        {
            bool matches = true;
            if (rule.TryGetProperty("os", out var os) && os.ValueKind == JsonValueKind.Object)
            {
                if (os.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                {
                    var want = (n.GetString() ?? "").ToLowerInvariant();
                    var cur = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";
                    if (want != cur) matches = false;
                }
                if (matches && os.TryGetProperty("version", out var verEl) && verEl.ValueKind == JsonValueKind.String)
                {
                    var pattern = verEl.GetString() ?? "";
                    try { if (!Regex.IsMatch(Environment.OSVersion.Version.ToString(), pattern)) matches = false; }
                    catch { }
                }
                if (matches && os.TryGetProperty("arch", out var archEl) && archEl.ValueKind == JsonValueKind.String)
                {
                    var arch = (archEl.GetString() ?? "").ToLowerInvariant();
                    var osArch = RuntimeInformation.OSArchitecture;
                    bool archOk = arch switch
                    {
                        "x86" or "i386" or "i686" => osArch == Architecture.X86,
                        "x64" or "amd64" or "x86_64" => osArch == Architecture.X64,
                        "arm64" or "aarch64" => osArch == Architecture.Arm64,
                        _ => true
                    };
                    if (!archOk) matches = false;
                }
            }
            if (matches && rule.TryGetProperty("features", out var feat) && feat.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in feat.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.True) { matches = false; break; }
                }
            }
            if (matches && rule.TryGetProperty("action", out var act) && act.ValueKind == JsonValueKind.String)
                allowed = act.GetString()!.Equals("allow", StringComparison.OrdinalIgnoreCase);
        }
        return allowed;
    }

    private static void AddArgEntry(JsonElement entry, Action<string> add)
    {
        if (entry.ValueKind == JsonValueKind.String)
        {
            var s = entry.GetString() ?? "";
            if (s.Length > 0) add(s);
            return;
        }
        if (entry.ValueKind != JsonValueKind.Object) return;
        if (entry.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array && rules.GetArrayLength() > 0 && !EvalRules(rules)) return;
        if (!entry.TryGetProperty("values", out var vals)) return;
        if (vals.ValueKind == JsonValueKind.String)
        {
            var s = vals.GetString() ?? "";
            if (s.Length > 0) add(s);
        }
        else if (vals.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in vals.EnumerateArray())
            {
                var s = v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : BitConverter.ToString(Encoding.UTF8.GetBytes(v.GetRawText())).Replace("-", "%");
                if (s.Length > 0) add(s);
            }
        }
    }

    private static JsonElement? FindClassifier(JsonElement lib, string key)
    {
        if (lib.TryGetProperty("downloads", out var dls) && dls.ValueKind == JsonValueKind.Object && dls.TryGetProperty("classifiers", out var cls) && cls.ValueKind == JsonValueKind.Object && cls.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Object)
            return a;
        if (lib.TryGetProperty("classifies", out var cls2) && cls2.ValueKind == JsonValueKind.Object && cls2.TryGetProperty(key, out var a2) && a2.ValueKind == JsonValueKind.Object)
            return a2;
        return null;
    }

    private static void ExtractNatives(string jar, string nativesDir, JsonElement lib)
    {
        var excludes = new List<string>();
        if (lib.TryGetProperty("extract", out var extNode) && extNode.ValueKind == JsonValueKind.Object && extNode.TryGetProperty("exclude", out var exl) && exl.ValueKind == JsonValueKind.Array)
            foreach (var e in exl.EnumerateArray()) if (e.ValueKind == JsonValueKind.String) excludes.Add(e.GetString() ?? "");
        using var zip = ZipFile.OpenRead(jar);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal)) continue;
            if (excludes.Any(x => x.Length > 0 && entry.FullName.StartsWith(x, StringComparison.OrdinalIgnoreCase))) continue;
            var name = Path.GetFileName(entry.FullName);
            if (name.Length == 0) continue;
            if (!(name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".so", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".jnilib", StringComparison.OrdinalIgnoreCase))) continue;
            var dest = Path.Combine(nativesDir, name);
            if (!ModManager.Inside(nativesDir, dest))
            {
                AppPaths.Log("Extraction native refusee (chemin hors dossier) : " + name);
                continue;
            }
            try
            {
                if (File.Exists(dest) && new FileInfo(dest).Length == entry.Length) continue;
                entry.ExtractToFile(dest, true);
            }
            catch (Exception ex) { AppPaths.Log("Extraction native " + name + " : " + ex.Message); }
        }
    }

    private static void Download(string url, string dest, string? sha1, string label, long maxBytes = MaxMcDownloadBytes)
    {
        var hashes = string.IsNullOrWhiteSpace(sha1) ? null : new Dictionary<string, string> { ["sha1"] = sha1!.Trim() };
        HttpDownloader.DownloadToPathAsync(url, dest, maxBytes, hashes, DownloadHosts, null, default, label).GetAwaiter().GetResult();
        AppPaths.Log("MC telecharge : " + label + " (" + new FileInfo(dest).Length + " octets)");
    }

    private static bool Sha1Match(string path, string expected)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var actual = Convert.ToHexString(SHA1.HashData(fs)).ToLowerInvariant();
            return actual.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string Expand(string s, Dictionary<string, string> map)
    {
        if (!s.Contains("${", StringComparison.Ordinal)) return s;
        return Regex.Replace(s, @"\$\{([a-zA-Z0-9_]+)\}", m => map.TryGetValue(m.Groups[1].Value, out var v) ? v : "");
    }

    private static List<string> SplitArgs(string s)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        foreach (var c in s)
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
                continue;
            }
            sb.Append(c);
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }

    private static string Quote(string s) => s.Length > 0 && (s.Contains(' ') || s.Contains('\t') || s.Contains('"')) ? "\"" + s.Replace("\"", "\\\"") + "\"" : s;

    private static string SafeName(string name)
    {
        var safe = string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        return safe.Length == 0 ? "mc" : safe;
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.GetDirectories(dir); }
        catch { return Array.Empty<string>(); }
    }

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Num(JsonElement e, string parent, string name)
    {
        if (!e.TryGetProperty(parent, out var p) || p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ds)) return ds;
        return 0;
    }
}
