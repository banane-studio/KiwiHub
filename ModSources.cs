using System.Net;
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
    CatalogSearchCapabilities Capabilities { get; }
    Task<CatalogResult> SearchAsync(GameConfig game, CatalogSearchRequest request, CancellationToken ct = default);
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
    public static readonly NexusSource Nexus = new();
    public static readonly IReadOnlyList<IModSource> All = new IModSource[] { Thunderstore, Modrinth, CurseForge, Nexus };

    public static IModSource? Get(string? id) =>
        All.FirstOrDefault(s => s.Id.Equals(id ?? "", StringComparison.OrdinalIgnoreCase));

    public static string DisplayName(string? id) => id?.ToLowerInvariant() switch
    {
        "thunderstore" => "Thunderstore",
        "modrinth" => "Modrinth",
        "curseforge" => "CurseForge",
        "nexus" => "Nexus Mods",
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
        if (Nexus.Supports(game)) list.Add(Nexus);
        return list;
    }
}

/// <summary>Verification des empreintes : seuls SHA-1 et SHA-512 sont acceptes.</summary>
public static class HashVerifier
{
    public static bool IsSupportedAlgorithm(string? algo)
    {
        if (string.IsNullOrWhiteSpace(algo)) return false;
        var a = algo.Trim();
        return a.Equals("sha1", StringComparison.OrdinalIgnoreCase) || a.Equals("sha512", StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasVerifiableHash(IReadOnlyDictionary<string, string>? hashes)
    {
        if (hashes == null || hashes.Count == 0) return false;
        foreach (var (algo, expected) in hashes)
            if (IsSupportedAlgorithm(algo) && !string.IsNullOrWhiteSpace(expected)) return true;
        return false;
    }

    public static bool HashesMatch(string path, IReadOnlyDictionary<string, string>? hashes, string context = "verification")
    {
        var fileName = Path.GetFileName(path);
        try
        {
            if (!HasVerifiableHash(hashes))
            {
                AppPaths.Log($"Empreinte refusee ({context}) pour {fileName} : aucun hash verifiable sha1/sha512.");
                return false;
            }
            using var fs = File.OpenRead(path);
            foreach (var (algo, expected) in hashes!)
            {
                if (!IsSupportedAlgorithm(algo) || string.IsNullOrWhiteSpace(expected)) continue;
                fs.Position = 0;
                var algoName = algo.Trim().ToLowerInvariant();
                string actual = algoName == "sha1"
                    ? Convert.ToHexString(SHA1.HashData(fs)).ToLowerInvariant()
                    : Convert.ToHexString(SHA512.HashData(fs)).ToLowerInvariant();
                if (!actual.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    AppPaths.Log($"Empreinte {algoName.ToUpperInvariant()} invalide ({context}) pour {fileName}.");
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.Log($"Empreinte illisible ({context}) pour {fileName} : {ex.Message}");
            return false;
        }
    }
}

/// <summary>Telechargements HTTPS avec progression, taille max et verification de hash.</summary>
public static class HttpDownloader
{
    public const long HardMaxDownloadBytes = 2L * 1024 * 1024 * 1024;
    /// <summary>Plafond par defaut de toute reponse texte/JSON d'API (16 Mo).</summary>
    public const long MaxTextResponseBytes = 16L * 1024 * 1024;
    /// <summary>Plafond du catalogue Thunderstore par communaute (valheim : ~181 Mo de JSON public, mesure).</summary>
    public const long MaxThunderstorePackageBytes = 256L * 1024 * 1024;
    private const long HardMaxTextResponseBytes = 512L * 1024 * 1024;
    private const int MaxRedirects = 5;

    public static readonly HttpClient Http = CreateClient(true);
    internal static readonly HttpClient HttpNoRedirect = CreateClient(false);

    private static HttpClient CreateClient(bool allowAutoRedirect)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = allowAutoRedirect };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("KiwiHub/" + AppBridge.AppVersion);
        return c;
    }

    public static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct = default, Action<HttpRequestMessage>? configure = null)
    {
        var text = await GetApiTextAsync(url, ct, configure);
        return JsonDocument.Parse(text);
    }

    public static Task<string> GetStringAsync(string url, CancellationToken ct = default, Action<HttpRequestMessage>? configure = null, long maxBytes = MaxTextResponseBytes)
        => GetApiTextAsync(url, ct, configure, maxBytes);

    private static Task<string> GetApiTextAsync(string url, CancellationToken ct, Action<HttpRequestMessage>? configure, long maxBytes = MaxTextResponseBytes)
        => GetApiTextAsync(url, ct, configure, maxBytes, Http);

    /// <summary>Point d'injection utilise uniquement par les auto-tests (simulation sans reseau). Toujours null en usage normal.</summary>
    internal static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? TestSenderOverride;

    /// <summary>Point d'injection de telechargement utilise uniquement par les auto-tests (simulation sans reseau).</summary>
    internal static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? TestDownloadSenderOverride;

    private static async Task<string> GetApiTextAsync(string url, CancellationToken ct, Action<HttpRequestMessage>? configure, long maxBytes, HttpClient client)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("URL d'API invalide.");
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        configure?.Invoke(req);
        using var resp = TestSenderOverride != null
            ? await TestSenderOverride(req, ct)
            : await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        return await ReadTextBoundedAsync(resp, maxBytes, uri, ct);
    }

    /// <summary>Lecture texte/JSON plafonnee (Content-Length et flux), refus journalise au-dela de maxBytes.</summary>
    private static async Task<string> ReadTextBoundedAsync(HttpResponseMessage resp, long maxBytes, Uri uri, CancellationToken ct)
    {
        var limit = maxBytes > 0 ? Math.Min(maxBytes, HardMaxTextResponseBytes) : MaxTextResponseBytes;
        var declared = resp.Content.Headers.ContentLength;
        if (declared is long d && d > limit)
        {
            AppPaths.Log($"Reponse trop volumineuse ({uri.Host}, {d} octets, limite {limit}).");
            throw new InvalidOperationException($"Reponse trop volumineuse ({uri.Host}, {d} octets, limite {limit}).");
        }
        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream((int)Math.Min(limit, 65536));
        var buffer = new byte[81920];
        long total = 0;
        int n;
        while ((n = await input.ReadAsync(buffer, ct)) > 0)
        {
            total += n;
            if (total > limit)
            {
                AppPaths.Log($"Reponse trop volumineuse ({uri.Host}, plus de {limit} octets).");
                throw new InvalidOperationException($"Reponse trop volumineuse ({uri.Host}, plus de {limit} octets).");
            }
            ms.Write(buffer, 0, n);
        }
        var text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour {uri.Host} ({Short(text)})");
        return text;
    }

    /// <summary>Traduit une erreur HTTP d'API en message clair, sans exposer de secret ni le corps brut.</summary>
    internal static string FriendlyHttpError(string source, HttpRequestException ex)
    {
        var m = System.Text.RegularExpressions.Regex.Match(ex.Message ?? "", @"HTTP (\d{3})");
        var code = m.Success ? m.Groups[1].Value : "";
        if (code == "401" || code == "403") return $"Cle API {source} refusee (HTTP {code}). Verifie ta cle dans Reglages.";
        if (code == "429") return $"Limite de requetes {source} atteinte (HTTP 429). Reessaie plus tard.";
        if (code.Length > 0) return $"Erreur {source} (HTTP {code}).";
        return $"Erreur reseau {source} : {ex.Message}";
    }

    /// <summary>Lecture texte d'API avec plafond explicite et emetteur simule (tests sans reseau).</summary>
    internal static async Task<string> GetStringWithSenderAsync(string url, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sender,
        long maxBytes = MaxTextResponseBytes, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("URL d'API invalide.");
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        using var resp = await sender(req, ct);
        return await ReadTextBoundedAsync(resp, maxBytes, uri, ct);
    }

    /// <summary>Lecture texte/JSON HTTPS controlee (allowlist + redirections max 5 + plafond).</summary>
    internal static async Task<string> GetTextControlledAsync(string url, IReadOnlySet<string>? allowedHosts, long maxBytes, CancellationToken ct = default,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("URL de telechargement refusee (URL invalide).");
        using var resp = await SendNoRedirectAsync(uri, allowedHosts, ct, sender);
        return await ReadTextBoundedAsync(resp, maxBytes, uri, ct);
    }

    internal static async Task<JsonDocument> GetJsonControlledAsync(string url, IReadOnlySet<string>? allowedHosts, long maxBytes, CancellationToken ct = default,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null)
        => JsonDocument.Parse(await GetTextControlledAsync(url, allowedHosts, maxBytes, ct, sender));

    private static string Short(string s) => s.Length <= 160 ? s.Replace("\r", " ").Replace("\n", " ") : s[..160].Replace("\r", " ").Replace("\n", " ");

    internal static bool TryNormalizeMd5(string? value, out string md5)
    {
        md5 = "";
        var v = (value ?? "").Trim().Trim('"');
        if (v.Length != 32) return false;
        foreach (var c in v)
            if (!Uri.IsHexDigit(c)) return false;
        md5 = v.ToLowerInvariant();
        return true;
    }

    private static bool TryParseMd5Tag(string? tag, out string md5)
    {
        md5 = "";
        var v = (tag ?? "").Trim();
        if (v.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) v = v[2..].Trim();
        return TryNormalizeMd5(v, out md5);
    }

    internal static string Md5Hex(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(MD5.HashData(fs)).ToLowerInvariant();
    }

    public static string SafeFileName(string name)
    {
        var safe = string.Join("_", (name ?? "").Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (safe.Length == 0) safe = "download.bin";
        if (safe.Length > 180) safe = safe[^180..];
        return safe;
    }

    public static string DownloadsDir => Path.Combine(AppPaths.Root, "cache", "downloads");

    internal static bool IsAllowedHttpsUri(Uri? uri, IReadOnlySet<string>? allowedHosts, out string reason)
    {
        if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            reason = "URL non HTTPS";
            return false;
        }
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            reason = "URL avec identifiants refusee";
            return false;
        }
        if (uri.Port != 443)
        {
            reason = "port non autorisé (" + uri.Port + ")";
            return false;
        }
        var hostAllowed = false;
        if (allowedHosts != null)
        {
            foreach (var host in allowedHosts)
            {
                if (string.Equals(host, uri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    hostAllowed = true;
                    break;
                }
            }
        }
        if (allowedHosts != null && !hostAllowed)
        {
            reason = "hôte non autorisé (" + uri.Host + ")";
            return false;
        }
        reason = "";
        return true;
    }

    private static bool IsRedirect(HttpStatusCode code) =>
        code is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    internal static async Task<HttpResponseMessage> SendNoRedirectAsync(Uri uri, IReadOnlySet<string>? allowedHosts, CancellationToken ct,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null)
    {
        sender ??= (req, token) => HttpNoRedirect.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token);
        var current = uri;
        for (var redirects = 0; ; redirects++)
        {
            if (!IsAllowedHttpsUri(current, allowedHosts, out var why))
            {
                AppPaths.Log($"Telechargement refuse ({current.Host}) : {why}.");
                throw new InvalidOperationException("URL de telechargement refusee : " + why + ".");
            }
            using var req = new HttpRequestMessage(HttpMethod.Get, current);
            var resp = await sender(req, ct);
            if (!IsRedirect(resp.StatusCode)) return resp;
            var loc = resp.Headers.Location;
            if (loc == null) return resp;
            if (redirects >= MaxRedirects)
            {
                resp.Dispose();
                AppPaths.Log($"Telechargement refuse ({current.Host}) : trop de redirections (max {MaxRedirects}).");
                throw new InvalidOperationException($"Trop de redirections pour le telechargement (max {MaxRedirects}).");
            }
            var next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
            resp.Dispose();
            current = next;
        }
    }

    public static Task<string> DownloadAsync(string url, string fileName, long expectedSize,
        IReadOnlyDictionary<string, string>? hashes = null, IProgress<double>? progress = null, CancellationToken ct = default,
        IReadOnlySet<string>? allowedHosts = null, long maxBytes = 0)
        => DownloadCoreAsync(url, fileName, expectedSize, hashes, progress, ct, allowMissingHash: false, allowedHosts, maxBytes);

    internal static Task<string> DownloadPublishedWithoutHashesAsync(string url, string fileName, long expectedSize,
        IReadOnlySet<string>? allowedHosts, IProgress<double>? progress = null, CancellationToken ct = default)
        => DownloadCoreAsync(url, fileName, expectedSize, null, progress, ct, allowMissingHash: true, allowedHosts, 0);

    /// <summary>Thunderstore : verifie le MD5 fourni par l'API ou l'ETag du CDN quand il existe (integrite, pas authenticite).</summary>
    internal static Task<string> DownloadPublishedWithMd5Async(string url, string fileName, long expectedSize, string? expectedMd5,
        IReadOnlySet<string> allowedHosts, IProgress<double>? progress = null, CancellationToken ct = default,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null)
        => DownloadCoreAsync(url, fileName, expectedSize, null, progress, ct, allowMissingHash: true, allowedHosts, 0, sender, expectedMd5, verifyThunderstoreMd5: true);

    /// <summary>Telechargement verifie par SHA256 obligatoire (mise a jour KiwiHub) : redirections controlees, plafond, .part supprime.</summary>
    internal static async Task DownloadToPathVerifiedSha256Async(string url, string destPath, long maxBytes, string expectedSha256,
        long expectedSize, IReadOnlySet<string>? allowedHosts,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null,
        CancellationToken ct = default, string? label = null)
    {
        var name = string.IsNullOrWhiteSpace(label) ? Path.GetFileName(destPath) : label!;
        var sha = (expectedSha256 ?? "").Trim().ToLowerInvariant();
        if (sha.Length != 64 || !sha.All(Uri.IsHexDigit))
        {
            AppPaths.Log($"Telechargement refuse pour {name} : empreinte SHA256 absente ou invalide.");
            throw new InvalidOperationException("Empreinte SHA256 absente ou invalide pour " + name + " : telechargement refuse.");
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            AppPaths.Log($"Telechargement refuse pour {name} : URL invalide.");
            throw new InvalidOperationException("URL de telechargement refusee (URL invalide) pour " + name + ".");
        }
        if (!IsAllowedHttpsUri(uri, allowedHosts, out var why))
        {
            AppPaths.Log($"Telechargement refuse pour {name} ({uri.Host}) : {why}.");
            throw new InvalidOperationException("URL de telechargement refusee (" + why + ") pour " + name + ".");
        }
        var limit = maxBytes > 0 ? Math.Min(maxBytes, HardMaxDownloadBytes) : HardMaxDownloadBytes;
        if (expectedSize > limit || expectedSize > HardMaxDownloadBytes)
        {
            AppPaths.Log($"Telechargement refuse pour {name} : fichier trop volumineux ({expectedSize} octets, limite {limit}).");
            throw new InvalidOperationException($"Fichier trop volumineux pour {name} ({expectedSize} octets, limite {limit}).");
        }
        var tmp = destPath + ".part";
        try
        {
            using var resp = await SendNoRedirectAsync(uri, allowedHosts, ct, sender);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour {name}");
            var declared = resp.Content.Headers.ContentLength;
            if (declared is long d && (d > limit || (expectedSize > 0 && d != expectedSize)))
            {
                AppPaths.Log($"Telechargement refuse pour {name} : taille annoncee {d} (limite {limit}, attendu {expectedSize}).");
                throw new InvalidOperationException($"Taille inattendue ({d} octets) pour {name}.");
            }
            var dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var input = await resp.Content.ReadAsStreamAsync(ct))
            await using (var output = File.Create(tmp))
            {
                var buffer = new byte[81920];
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    total += n;
                    if (total > limit || (expectedSize > 0 && total > expectedSize))
                    {
                        AppPaths.Log($"Telechargement refuse pour {name} : fichier trop volumineux (limite {limit} octets).");
                        throw new InvalidOperationException($"Fichier trop volumineux pour {name} (limite {limit} octets).");
                    }
                    hash.AppendData(buffer, 0, n);
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            if (expectedSize > 0 && total != expectedSize)
            {
                AppPaths.Log($"Telechargement refuse pour {name} : taille {total} au lieu de {expectedSize}.");
                throw new InvalidOperationException($"Taille inattendue ({total} au lieu de {expectedSize}) pour {name}.");
            }
            var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!string.Equals(actual, sha, StringComparison.OrdinalIgnoreCase))
            {
                AppPaths.Log($"Empreinte SHA256 invalide pour {name} : telechargement refuse.");
                throw new InvalidOperationException("Empreinte SHA256 invalide pour " + name + " : telechargement refuse.");
            }
            File.Move(tmp, destPath, true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    internal static bool HashesMatch(string path, IReadOnlyDictionary<string, string>? hashes, string context = "telechargement")
        => HashVerifier.HashesMatch(path, hashes, context);

    internal static Task<string> DownloadWithSenderAsync(string url, string fileName, long expectedSize,
        IReadOnlyDictionary<string, string>? hashes, IReadOnlySet<string>? allowedHosts,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sender, CancellationToken ct = default)
        => DownloadCoreAsync(url, fileName, expectedSize, hashes, null, ct, allowMissingHash: false, allowedHosts, 0, sender);

    /// <summary>Telechargement direct vers un chemin cible : HTTPS + allowlist + redirections controlees,
    /// plafond de taille, verification sha1/sha512 si fourni (hash absent = autorise pour Java/Minecraft).</summary>
    internal static async Task DownloadToPathAsync(string url, string destPath, long maxBytes,
        IReadOnlyDictionary<string, string>? hashes, IReadOnlySet<string>? allowedHosts,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null,
        CancellationToken ct = default, string? label = null)
    {
        var name = string.IsNullOrWhiteSpace(label) ? Path.GetFileName(destPath) : label!;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            AppPaths.Log($"Telechargement refuse pour {name} : URL invalide.");
            throw new InvalidOperationException("URL de telechargement refusee (URL invalide) pour " + name + ".");
        }
        if (!IsAllowedHttpsUri(uri, allowedHosts, out var why))
        {
            AppPaths.Log($"Telechargement refuse pour {name} ({uri.Host}) : {why}.");
            throw new InvalidOperationException("URL de telechargement refusee (" + why + ") pour " + name + ".");
        }
        var verify = hashes != null && hashes.Count > 0;
        if (verify && !HashVerifier.HasVerifiableHash(hashes))
        {
            AppPaths.Log($"Telechargement refuse pour {name} : aucun hash verifiable sha1/sha512.");
            throw new InvalidOperationException("Empreinte SHA1/SHA512 absente ou non supportee pour " + name + ".");
        }
        var limit = maxBytes > 0 ? Math.Min(maxBytes, HardMaxDownloadBytes) : HardMaxDownloadBytes;
        var tmp = destPath + ".part";
        try
        {
            using var resp = await SendNoRedirectAsync(uri, allowedHosts, ct, sender);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour {name}");
            var declared = resp.Content.Headers.ContentLength;
            if (declared is long d && d > limit)
            {
                AppPaths.Log($"Telechargement refuse pour {name} : fichier trop volumineux ({d} octets, limite {limit}).");
                throw new InvalidOperationException($"Fichier trop volumineux pour {name} ({d} octets, limite {limit}).");
            }
            var dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            await using (var input = await resp.Content.ReadAsStreamAsync(ct))
            await using (var output = File.Create(tmp))
            {
                var buffer = new byte[81920];
                long total = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    total += n;
                    if (total > limit)
                    {
                        AppPaths.Log($"Telechargement refuse pour {name} : fichier trop volumineux (limite {limit} octets).");
                        throw new InvalidOperationException($"Fichier trop volumineux pour {name} (limite {limit} octets).");
                    }
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            if (verify && !HashVerifier.HashesMatch(tmp, hashes, "telechargement " + name))
            {
                AppPaths.Log($"Empreinte SHA1/SHA512 invalide pour {name}.");
                throw new InvalidOperationException("Empreinte SHA1/SHA512 invalide pour " + name + ".");
            }
            File.Move(tmp, destPath, true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static async Task<string> DownloadCoreAsync(string url, string fileName, long expectedSize,
        IReadOnlyDictionary<string, string>? hashes, IProgress<double>? progress, CancellationToken ct,
        bool allowMissingHash, IReadOnlySet<string>? allowedHosts, long maxBytes,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null,
        string? expectedMd5 = null, bool verifyThunderstoreMd5 = false)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("URL de telechargement refusee (URL invalide).");
        if (!IsAllowedHttpsUri(uri, allowedHosts, out var why))
        {
            AppPaths.Log($"Telechargement refuse ({uri.Host}) : {why}.");
            throw new InvalidOperationException("URL de telechargement refusee : " + why + ".");
        }

        var safe = SafeFileName(fileName);
        var hasVerifiable = HashVerifier.HasVerifiableHash(hashes);
        if (!allowMissingHash && !hasVerifiable)
        {
            AppPaths.Log($"Telechargement refuse pour {safe} : aucun hash verifiable sha1/sha512.");
            throw new InvalidOperationException($"Empreinte SHA1/SHA512 absente ou non supportee pour {safe}.");
        }
        var mustVerify = !allowMissingHash || hasVerifiable;
        if (allowMissingHash && !hasVerifiable && !verifyThunderstoreMd5)
            AppPaths.Log($"Telechargement sans empreinte publique pour {safe} (source sans hash sha1/sha512).");
        string? md5Expected = null;
        if (verifyThunderstoreMd5 && TryNormalizeMd5(expectedMd5, out var apiMd5)) md5Expected = apiMd5;
        var md5Sidecar = Path.Combine(DownloadsDir, safe + ".md5");

        var hardMax = maxBytes > 0 ? Math.Min(maxBytes, HardMaxDownloadBytes) : HardMaxDownloadBytes;
        if (expectedSize > 0 && expectedSize > hardMax)
            throw new InvalidOperationException($"Fichier trop volumineux ({expectedSize} octets, limite {hardMax}).");

        Directory.CreateDirectory(DownloadsDir);
        var path = Path.Combine(DownloadsDir, safe);

        if (File.Exists(path))
        {
            var existingLen = new FileInfo(path).Length;
            bool cacheOk = existingLen > 0 && existingLen <= hardMax
                && (expectedSize <= 0 || existingLen == expectedSize)
                && (!mustVerify || HashVerifier.HashesMatch(path, hashes, "cache telechargement"));
            if (cacheOk && verifyThunderstoreMd5)
            {
                if (md5Expected != null)
                    cacheOk = string.Equals(Md5Hex(path), md5Expected, StringComparison.OrdinalIgnoreCase);
                else if (File.Exists(md5Sidecar) && TryNormalizeMd5(File.ReadAllText(md5Sidecar), out var cachedMd5))
                    cacheOk = string.Equals(Md5Hex(path), cachedMd5, StringComparison.OrdinalIgnoreCase);
                else
                    cacheOk = false;
            }
            if (cacheOk)
            {
                progress?.Report(1.0);
                return path;
            }
        }

        var tmp = path + ".part";
        try
        {
            using var resp = await SendNoRedirectAsync(uri, allowedHosts, ct, sender ?? TestDownloadSenderOverride);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour le telechargement de {safe}.");
            if (verifyThunderstoreMd5)
            {
                string? etagMd5 = null;
                if (TryParseMd5Tag(resp.Headers.ETag?.Tag, out var tagMd5)) etagMd5 = tagMd5;
                if (md5Expected != null && etagMd5 != null && !string.Equals(md5Expected, etagMd5, StringComparison.OrdinalIgnoreCase))
                {
                    AppPaths.Log($"Empreinte MD5 CDN differente de l'API pour {safe} : telechargement refuse.");
                    throw new InvalidOperationException("Empreinte MD5 du CDN differente de celle de l'API pour " + safe + " : telechargement refuse.");
                }
                if (md5Expected == null) md5Expected = etagMd5;
            }
            var declaredLength = resp.Content.Headers.ContentLength;
            if (declaredLength is long dl && dl < 0)
                throw new InvalidDownloadException("Téléchargement invalide : taille annoncée invalide.");
            var total = declaredLength ?? (expectedSize > 0 ? expectedSize : -1);
            if (total > hardMax)
                throw new InvalidOperationException($"Fichier trop volumineux (limite {hardMax} octets).");
            long readTotal = 0;
            try
            {
                await using var input = await resp.Content.ReadAsStreamAsync(ct);
                await using var output = File.Create(tmp);
                var buffer = new byte[81920];
                int n;
                var lastReport = DateTime.UtcNow;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    readTotal += n;
                    if (readTotal > hardMax)
                        throw new InvalidOperationException($"Fichier trop volumineux (limite {hardMax} octets).");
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
            catch (Exception ex) when ((ex is IOException || ex is HttpRequestException) && ex is not OperationCanceledException)
            {
                throw new InvalidDownloadException($"Téléchargement invalide : téléchargement interrompu ou tronqué ({readTotal} octets reçus).");
            }
            if (declaredLength.HasValue && readTotal != declaredLength.Value)
                throw new InvalidDownloadException($"Téléchargement invalide : fichier tronqué ({readTotal} octets reçus au lieu de {declaredLength.Value} annoncés).");

            var len = new FileInfo(tmp).Length;
            if (expectedSize > 0 && len != expectedSize)
                throw new InvalidDownloadException($"Taille inattendue ({len} au lieu de {expectedSize}) pour {safe}.");
            if (mustVerify && !HashVerifier.HashesMatch(tmp, hashes, "telechargement"))
                throw new InvalidOperationException($"empreinte SHA-1/SHA-512 invalide ou absente pour {safe}.");

            if (verifyThunderstoreMd5)
            {
                if (md5Expected != null)
                {
                    var actualMd5 = Md5Hex(tmp);
                    if (!string.Equals(actualMd5, md5Expected, StringComparison.OrdinalIgnoreCase))
                    {
                        AppPaths.Log($"Empreinte MD5 invalide pour {safe} : telechargement refuse.");
                        try { if (File.Exists(path)) File.Delete(path); if (File.Exists(md5Sidecar)) File.Delete(md5Sidecar); } catch { }
                        throw new InvalidOperationException("Empreinte MD5 invalide pour " + safe + " : telechargement refuse.");
                    }
                    try { File.WriteAllText(md5Sidecar, md5Expected, Encoding.UTF8); } catch { }
                }
                else
                {
                    AppPaths.Log($"Thunderstore : aucun MD5 fourni pour {safe}, telechargement accepte sans verification MD5.");
                    try { if (File.Exists(md5Sidecar)) File.Delete(md5Sidecar); } catch { }
                }
            }

            File.Move(tmp, path, true);
            progress?.Report(1.0);
            return path;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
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
