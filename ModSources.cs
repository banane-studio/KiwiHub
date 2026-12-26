using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KiwiHub;

public interface IModSource
{
    string Id { get; }
    string DisplayName { get; }
    bool Supports(GameConfig game);
    Task<CatalogResult> GetCatalogAsync(GameConfig game, bool force, CancellationToken ct = default);
    Task<List<CatalogVersion>> GetVersionsAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default);
    Task<CatalogMod?> GetModAsync(GameConfig game, string id, CancellationToken ct = default);
    string? ResolveDependencyId(List<CatalogMod> catalog, string dependency);
    Task<ModDetails> GetDetailsAsync(GameConfig game, CatalogMod mod, CatalogVersion? version, CancellationToken ct = default);
    Task<string> DownloadAsync(CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress = null, CancellationToken ct = default);
    string? CompatibilityError(GameConfig game, CatalogMod mod, CatalogVersion? version);
    Task<CatalogVersion?> GetLatestVersionAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default);
}

/// <summary>Choisit la version de jeu (Minecraft) la plus pertinente parmi une liste de tags.</summary>
public static class GameVersionPick
{
    public static bool LooksLikeVersion(string s) => s.Length > 0 && char.IsDigit(s[0]) && s.Contains('.');

    public static string Best(IEnumerable<string> tags, string wanted)
    {
        string best = "";
        foreach (var raw in tags)
        {
            var g = raw.Trim();
            if (!LooksLikeVersion(g)) continue;
            if (wanted.Length > 0 && g.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return g;
            if (best.Length == 0 || Compare(g, best) > 0) best = g;
        }
        return best;
    }

    private static int Compare(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int ia = i < pa.Length && int.TryParse(pa[i], out var x) ? x : 0;
            int ib = i < pb.Length && int.TryParse(pb[i], out var y) ? y : 0;
            if (ia != ib) return ia.CompareTo(ib);
        }
        return a.Length.CompareTo(b.Length);
    }
}

public static class ModSources
{
    public static readonly ThunderstoreSource Thunderstore = new();
    public static readonly ModrinthSource Modrinth = new();
    public static readonly CurseForgeSource CurseForge = new();
    public static readonly IReadOnlyList<IModSource> All = new IModSource[] { Thunderstore, Modrinth, CurseForge };

    public static IModSource? Get(string? id) =>
        All.FirstOrDefault(s => s.Id.Equals(id ?? "", StringComparison.OrdinalIgnoreCase));

    public static string DisplayName(string? id) => id?.ToLowerInvariant() switch
    {
        "thunderstore" => "Thunderstore",
        "modrinth" => "Modrinth",
        "curseforge" => "CurseForge",
        "local" => "Local",
        _ => id ?? ""
    };

    public static List<IModSource> ForGame(GameConfig game)
    {
        var list = new List<IModSource>();
        if (game.IsMinecraft)
        {
            list.Add(Modrinth);
            list.Add(CurseForge);
        }
        else if (!string.IsNullOrWhiteSpace(game.Community))
        {
            list.Add(Thunderstore);
        }
        return list;
    }
}

/// <summary>Telechargements HTTPS avec progression, taille max et verification de hash.</summary>
public static class HttpDownloader
{
    public static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("KiwiHub/0.15");
        return c;
    }

    public static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct = default, Action<HttpRequestMessage>? configure = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        configure?.Invoke(req);
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour {new Uri(url).Host} ({Short(text)})");
        return JsonDocument.Parse(text);
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default, Action<HttpRequestMessage>? configure = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        configure?.Invoke(req);
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour {new Uri(url).Host} ({Short(text)})");
        return text;
    }

    private static string Short(string s) => s.Length <= 160 ? s.Replace("\r", " ").Replace("\n", " ") : s[..160].Replace("\r", " ").Replace("\n", " ");

    public static string SafeFileName(string name)
    {
        var safe = string.Join("_", (name ?? "").Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (safe.Length == 0) safe = "download.bin";
        if (safe.Length > 180) safe = safe[^180..];
        return safe;
    }

    public static string DownloadsDir => Path.Combine(AppPaths.Root, "cache", "downloads");

    public static async Task<string> DownloadAsync(string url, string fileName, long expectedSize,
        IReadOnlyDictionary<string, string>? hashes = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("URL de telechargement refusee (HTTPS uniquement).");

        Directory.CreateDirectory(DownloadsDir);
        var safe = SafeFileName(fileName);
        var path = Path.Combine(DownloadsDir, safe);

        if (File.Exists(path) && new FileInfo(path).Length > 0 && (expectedSize <= 0 || new FileInfo(path).Length == expectedSize) && HashesMatch(path, hashes))
        {
            progress?.Report(1.0);
            return path;
        }

        var tmp = path + ".part";
        try
        {
            using var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour le telechargement de {safe}.");
            var total = resp.Content.Headers.ContentLength ?? (expectedSize > 0 ? expectedSize : -1);
            await using (var input = await resp.Content.ReadAsStreamAsync(ct))
            await using (var output = File.Create(tmp))
            {
                var buffer = new byte[81920];
                long readTotal = 0;
                int n;
                var lastReport = DateTime.UtcNow;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    readTotal += n;
                    if (readTotal > 2L * 1024 * 1024 * 1024)
                        throw new InvalidOperationException("Fichier trop volumineux (limite 2 Go).");
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    if (total > 0 && readTotal > total + 1024 * 1024)
                        throw new InvalidOperationException($"Taille depassee pour {safe}.");
                    if (progress != null && (DateTime.UtcNow - lastReport).TotalMilliseconds > 150)
                    {
                        lastReport = DateTime.UtcNow;
                        progress.Report(total > 0 ? Math.Min(0.99, (double)readTotal / total) : 0);
                    }
                }
            }

            var len = new FileInfo(tmp).Length;
            if (expectedSize > 0 && len != expectedSize)
                throw new InvalidOperationException($"Taille inattendue ({len} au lieu de {expectedSize}) pour {safe}.");
            if (!HashesMatch(tmp, hashes))
                throw new InvalidOperationException($"Empreinte SHA1/MD5 invalide pour {safe}.");

            File.Move(tmp, path, true);
            progress?.Report(1.0);
            return path;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static bool HashesMatch(string path, IReadOnlyDictionary<string, string>? hashes)
    {
        if (hashes == null || hashes.Count == 0) return true;
        using var fs = File.OpenRead(path);
        foreach (var (algo, expected) in hashes)
        {
            if (string.IsNullOrWhiteSpace(expected)) continue;
            HashAlgorithm? h = algo.ToLowerInvariant() switch
            {
                "sha1" => SHA1.Create(),
                "md5" => MD5.Create(),
                "sha512" => SHA512.Create(),
                _ => null
            };
            if (h == null) continue;
            using (h)
            {
                var actual = Convert.ToHexString(h.ComputeHash(fs)).ToLowerInvariant();
                if (!actual.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
            }
            fs.Position = 0;
        }
        return true;
    }
}

/// <summary>Cache disque des descriptions detaillees (markdown + galerie), TTL 7 jours.</summary>
public static class DetailsCache
{
    private static readonly TimeSpan Ttl = TimeSpan.FromDays(7);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    private static string FileFor(string source, string id, string version)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("v2|" + source + "|" + id + "|" + version))).ToLowerInvariant();
        return Path.Combine(AppPaths.Root, "cache", "details", source, key + ".json");
    }

    public static bool TryGet(string source, string id, string version, out ModDetails details)
    {
        details = new ModDetails();
        try
        {
            var file = FileFor(source, id, version);
            if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > Ttl) return false;
            var d = JsonSerializer.Deserialize<ModDetails>(File.ReadAllText(file, Encoding.UTF8));
            if (d == null) return false;
            details = d;
            return true;
        }
        catch { return false; }
    }

    public static void Save(string source, string id, string version, ModDetails details)
    {
        try
        {
            var file = FileFor(source, id, version);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(details, Options), Encoding.UTF8);
        }
        catch (Exception ex) { AppPaths.Log("Cache description : " + ex.Message); }
    }
}
