using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KiwiHub;

public sealed class JavaRuntimeFile
{
    public string Component { get; set; } = "";
    public int Major { get; set; }
    public string Version { get; set; } = "";
    public string Dir { get; set; } = ""; // relatif a .minecraft\runtime
    public DateTime InstalledAtUtc { get; set; }
    public int Files { get; set; }
}

public sealed class JavaInstallProgress
{
    public bool Active { get; set; } = true;
    public int Major { get; set; }
    public string Component { get; set; } = "";
    public string Step { get; set; } = "";
    public double Percent { get; set; }
    public bool Done { get; set; }
    public string? Error { get; set; }
}

public sealed class MojangRuntimeInfo
{
    public string Component { get; set; } = "";
    public string Name { get; set; } = "";
    public string ManifestUrl { get; set; } = "";
}

/// <summary>Gestion des runtimes Java pour Minecraft : installation en un clic des runtimes officiels Mojang
/// (8, 16, 17, 21, 25) depuis le manifeste java-runtime, verification SHA-1, suivi des runtimes installes par KiwiHub
/// (runtimes.json) et desinstallation propre de ceux-ci uniquement.</summary>
public static class JavaRuntimes
{
    public const string AllManifestUrl = "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";
    public const string Platform = "windows-x64";
    public static readonly int[] SupportedMajors = { 8, 16, 17, 21, 25 };

    /// <summary>Surcharges pour les tests (dossier runtime / cache / manifeste).</summary>
    public static string? RuntimeDirOverride { get; set; }
    public static string? ManagedFileOverride { get; set; }
    public static string? AllManifestUrlOverride { get; set; }
    public static TimeSpan CacheTtl { get; set; } = TimeSpan.FromHours(24);

    private static string RuntimeDir => RuntimeDirOverride ?? Path.Combine(MinecraftLauncher.MinecraftDir(), "runtime");
    private static string ManagedFile => ManagedFileOverride ?? Path.Combine(MinecraftLauncher.MinecraftDir(), "kiwihub-runtimes.json");
    private static string AllCacheFile => Path.Combine(AppPaths.Root, "cache", "java_runtime_all.json");
    private static string AllUrl => AllManifestUrlOverride ?? AllManifestUrl;

    // -----------------------------------------------------------------------
    // Correspondance majeur <-> composant Mojang
    // -----------------------------------------------------------------------

    public static string ComponentForMajor(int major) => major switch
    {
        8 => "jre-legacy",
        16 => "java-runtime-alpha",
        17 => "java-runtime-gamma",
        21 => "java-runtime-delta",
        25 => "java-runtime-epsilon",
        _ => ""
    };

    public static int MajorForComponent(string? component) => (component ?? "").Trim().ToLowerInvariant() switch
    {
        "jre-legacy" => 8,
        "java-runtime-alpha" => 16,
        "java-runtime-beta" or "java-runtime-gamma" or "java-runtime-gamma-snapshot" => 17,
        "java-runtime-delta" => 21,
        "java-runtime-epsilon" => 25,
        _ => 0
    };

    // -----------------------------------------------------------------------
    // Runtimes installes par KiwiHub (runtimes.json)
    // -----------------------------------------------------------------------

    private static readonly object ManagedLock = new();

    public static List<JavaRuntimeFile> LoadManaged()
    {
        lock (ManagedLock)
        {
            try
            {
                // fichier partage avec .minecraft ; repli sur l'ancien emplacement (%APPDATA%\KiwiHub\runtimes.json)
                var candidates = new[]
                {
                    ManagedFile,
                    Path.Combine(AppPaths.Root, "runtimes.json"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KiwiHub", "runtimes.json")
                };
                var file = candidates.FirstOrDefault(File.Exists) ?? ManagedFile;
                if (File.Exists(file))
                    return JsonSerializer.Deserialize<List<JavaRuntimeFile>>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            }
            catch (Exception ex) { AppPaths.Log("runtimes.json illisible : " + ex.Message); }
            return new();
        }
    }

    public static HashSet<string> ManagedComponents() => LoadManaged().Select(m => m.Component).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static void SaveManagedEntry(JavaRuntimeFile entry)
    {
        lock (ManagedLock)
        {
            var list = LoadManaged();
            list.RemoveAll(m => m.Component.Equals(entry.Component, StringComparison.OrdinalIgnoreCase));
            list.Add(entry);
            Directory.CreateDirectory(Path.GetDirectoryName(ManagedFile)!);
            File.WriteAllText(ManagedFile, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
    }

    // -----------------------------------------------------------------------
    // Manifeste officiel Mojang (windows-x64)
    // -----------------------------------------------------------------------

    public static async Task<Dictionary<string, MojangRuntimeInfo>> GetAllAsync(bool force, CancellationToken ct = default)
    {
        string? cachedText = null;
        if (!force && File.Exists(AllCacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(AllCacheFile) < CacheTtl)
        {
            try { cachedText = await File.ReadAllTextAsync(AllCacheFile, ct); } catch { cachedText = null; }
        }
        if (cachedText != null)
        {
            var parsed = ParseAll(cachedText);
            if (parsed.Count > 0) return parsed;
        }
        try
        {
            var text = await HttpDownloader.GetStringAsync(AllUrl, ct);
            var parsed = ParseAll(text);
            if (parsed.Count == 0) throw new InvalidOperationException("Manifeste des runtimes Mojang vide ou inattendu.");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AllCacheFile)!);
                await File.WriteAllTextAsync(AllCacheFile, text, ct);
            }
            catch { }
            return parsed;
        }
        catch when (File.Exists(AllCacheFile))
        {
            var text = await File.ReadAllTextAsync(AllCacheFile, ct);
            return ParseAll(text);
        }
    }

    public static Dictionary<string, MojangRuntimeInfo> ParseAll(string json)
    {
        var result = new Dictionary<string, MojangRuntimeInfo>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty(Platform, out var win) || win.ValueKind != JsonValueKind.Object) return result;
        foreach (var p in win.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() == 0) continue;
            var first = p.Value[0];
            var info = new MojangRuntimeInfo { Component = p.Name };
            if (first.TryGetProperty("version", out var ver) && ver.ValueKind == JsonValueKind.Object && ver.TryGetProperty("name", out var vn) && vn.ValueKind == JsonValueKind.String)
                info.Name = vn.GetString() ?? "";
            if (first.TryGetProperty("manifest", out var man) && man.ValueKind == JsonValueKind.Object && man.TryGetProperty("url", out var mu) && mu.ValueKind == JsonValueKind.String)
                info.ManifestUrl = mu.GetString() ?? "";
            if (info.ManifestUrl.Length > 0) result[p.Name] = info;
        }
        return result;
    }

    // -----------------------------------------------------------------------
    // Chemins surs (anti-traversee)
    // -----------------------------------------------------------------------

    /// <summary>Normalise un chemin relatif du manifeste ; null si absolu, vide, avec "..", lecteur ou caractere interdit.</summary>
    public static string? SafeRel(string? rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) return null;
        var r = rel.Replace('\\', '/').Trim();
        if (r.StartsWith('/') || r.Contains(':') || r.Contains('\0')) return null;
        var parts = r.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        foreach (var seg in parts)
        {
            if (seg == "." || seg == "..") return null;
            if (seg.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        }
        return string.Join(Path.DirectorySeparatorChar, parts);
    }

    public static string? SafeTarget(string baseDir, string? rel)
    {
        var safe = SafeRel(rel);
        if (safe == null) return null;
        var root = Path.GetFullPath(baseDir);
        var full = Path.GetFullPath(Path.Combine(root, safe));
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    public static bool Sha1Match(string path, string expected)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(expected)) return false;
            using var fs = File.OpenRead(path);
            var actual = Convert.ToHexString(SHA1.HashData(fs)).ToLowerInvariant();
            return actual.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // -----------------------------------------------------------------------
    // Installation / desinstallation
    // -----------------------------------------------------------------------

    public static async Task<JavaRuntimeFile> InstallAsync(int major, IProgress<JavaInstallProgress>? progress = null, CancellationToken ct = default)
    {
        var component = ComponentForMajor(major);
        if (component.Length == 0)
            throw new InvalidOperationException($"Java {major} n'est pas fourni par les runtimes officiels Mojang (versions gérées : 8, 16, 17, 21, 25).");
        progress?.Report(new JavaInstallProgress { Major = major, Component = component, Step = "Lecture du manifeste Mojang…", Percent = 0 });
        var all = await GetAllAsync(false, ct);
        if (!all.TryGetValue(component, out var info))
            throw new InvalidOperationException($"Runtime Mojang introuvable dans le manifeste officiel : {component}.");
        using var mdoc = await HttpDownloader.GetJsonAsync(info.ManifestUrl, ct);
        var files = new List<(string Rel, string Url, string Sha1, long Size)>();
        if (mdoc.RootElement.TryGetProperty("files", out var fobj) && fobj.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in fobj.EnumerateObject())
            {
                var rel = p.Name;
                if (SafeRel(rel) == null) { AppPaths.Log("Runtime Java : chemin ignoré " + rel); continue; }
                var v = p.Value;
                if (v.ValueKind != JsonValueKind.Object) continue;
                if (v.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && !(t.GetString() ?? "").Equals("file", StringComparison.OrdinalIgnoreCase)) continue;
                if (!v.TryGetProperty("downloads", out var dls) || dls.ValueKind != JsonValueKind.Object || !dls.TryGetProperty("raw", out var raw) || raw.ValueKind != JsonValueKind.Object) continue;
                var url = raw.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
                var sha1 = raw.TryGetProperty("sha1", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
                long size = raw.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out var sv) ? sv : 0;
                if (url.Length == 0) continue;
                files.Add((rel, url, sha1, size));
            }
        }
        if (files.Count == 0) throw new InvalidOperationException("Manifeste Mojang vide pour " + component + ".");

        var baseDir = Path.Combine(RuntimeDir, component, "windows", component);
        Directory.CreateDirectory(baseDir);
        long total = files.Sum(f => Math.Max(0, f.Size));
        long done = 0;
        int downloaded = 0;
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            var dest = SafeTarget(baseDir, f.Rel) ?? throw new InvalidOperationException("Chemin de fichier refusé dans le manifeste : " + f.Rel);
            bool ok = File.Exists(dest) && new FileInfo(dest).Length == f.Size && Sha1Match(dest, f.Sha1);
            if (!ok)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                var tmp = dest + ".part";
                try
                {
                    using (var resp = await HttpDownloader.Http.GetAsync(new Uri(f.Url), HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour {f.Rel}");
                        await using var input = await resp.Content.ReadAsStreamAsync(ct);
                        await using var output = File.Create(tmp);
                        await input.CopyToAsync(output, ct);
                    }
                    if (!Sha1Match(tmp, f.Sha1))
                        throw new InvalidOperationException("Empreinte SHA-1 invalide pour " + f.Rel + " (téléchargement altéré ou incomplet).");
                    File.Move(tmp, dest, true);
                    downloaded++;
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }
            done += Math.Max(0, f.Size);
            progress?.Report(new JavaInstallProgress { Major = major, Component = component, Step = $"Téléchargement : {f.Rel}", Percent = total > 0 ? Math.Min(99, done * 100.0 / total) : 50 });
        }

        var javaw = Path.Combine(baseDir, "bin", "javaw.exe");
        if (!File.Exists(javaw)) throw new InvalidOperationException("javaw.exe introuvable après l'installation de " + component + ".");
        var detected = MinecraftLauncher.DetectJavaMajor(javaw);
        if (detected != major) throw new InvalidOperationException($"Le runtime installé ({component}) est en Java {detected} au lieu de Java {major}.");

        var entry = new JavaRuntimeFile
        {
            Component = component,
            Major = major,
            Version = info.Name,
            Dir = Path.Combine(component, "windows", component),
            InstalledAtUtc = DateTime.UtcNow,
            Files = files.Count
        };
        SaveManagedEntry(entry);
        AppPaths.Log($"Java {major} installe : Mojang {component} {info.Name} ({files.Count} fichiers, {downloaded} telecharges) dans {baseDir}");
        progress?.Report(new JavaInstallProgress { Major = major, Component = component, Step = "Installation terminée", Percent = 100, Done = true });
        return entry;
    }

    public static string Uninstall(int major)
    {
        var component = ComponentForMajor(major);
        var list = LoadManaged();
        var entry = list.FirstOrDefault(m => m.Major == major || m.Component.Equals(component, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
            throw new InvalidOperationException($"Java {major} n'a pas été installé par KiwiHub : sa désinstallation reste manuelle.");
        var dir = Path.Combine(RuntimeDir, entry.Component);
        var root = Path.GetFullPath(RuntimeDir);
        var full = Path.GetFullPath(dir);
        if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Dossier de runtime invalide.");
        if (Directory.Exists(full)) Directory.Delete(full, true);
        list.RemoveAll(m => m.Component.Equals(entry.Component, StringComparison.OrdinalIgnoreCase));
        lock (ManagedLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ManagedFile)!);
            File.WriteAllText(ManagedFile, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        AppPaths.Log($"Java {major} desinstalle ({entry.Component}, {entry.Version})");
        return $"Java {major} ({entry.Version}) désinstallé.";
    }
}
