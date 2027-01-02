using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KiwiHub;

/// <summary>Reglages et constantes des prix (pays, ordre des fournisseurs, attribution).</summary>
public static class PriceSettings
{
    public const string DefaultCountry = "FR";
    public static readonly string[] ProviderIds = { "cheapshark", "steam", "itad" };
    public static readonly string[] SupportedCountries =
    {
        "FR", "BE", "CH", "CA", "LU", "DE", "ES", "IT", "GB", "US", "NL", "PT", "AT", "IE", "AU", "JP", "BR", "PL", "SE", "DK", "NO", "FI", "CZ", "SK"
    };

    public static string NormalizeCountry(string? raw)
    {
        var value = (raw ?? "").Trim().ToUpperInvariant();
        return SupportedCountries.Contains(value, StringComparer.Ordinal) ? value : DefaultCountry;
    }

    public static List<string> NormalizeProviderOrder(IEnumerable<string>? raw)
    {
        var result = new List<string>();
        if (raw != null)
        {
            foreach (var item in raw)
            {
                var id = (item ?? "").Trim().ToLowerInvariant();
                if (ProviderIds.Contains(id, StringComparer.Ordinal) && !result.Contains(id, StringComparer.Ordinal)) result.Add(id);
            }
        }
        foreach (var id in ProviderIds)
            if (!result.Contains(id, StringComparer.Ordinal)) result.Add(id);
        return result;
    }

    public static string ProviderLabel(string? id) => (id ?? "").Trim().ToLowerInvariant() switch
    {
        "cheapshark" => "CheapShark",
        "steam" => "Steam",
        "itad" => "IsThereAnyDeal",
        _ => ""
    };

    public static string Attribution(string? id) => (id ?? "").Trim().ToLowerInvariant() switch
    {
        "cheapshark" => "Prix fournis par CheapShark",
        "steam" => "Prix fournis par Steam",
        "itad" => "Prix fournis par IsThereAnyDeal",
        _ => ""
    };
}

/// <summary>Filtre des revendeurs de cles (offres retirees avant affichage).</summary>
public static class PriceFilters
{
    private static readonly string[] ResellerKeywords =
    {
        "instantgaming", "g2a", "kinguin", "eneba", "cdkeys", "gamivo", "k4g", "g2play",
        "hrkgame", "realdr", "difmark", "gamekeyfox", "mmoga", "dodishop"
    };

    public static bool IsResellerStore(string? storeName)
    {
        var normalized = Normalize(storeName);
        if (normalized.Length == 0) return false;
        foreach (var keyword in ResellerKeywords)
            if (normalized.Contains(keyword, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }
}

/// <summary>Validation stricte des liens d'offre : HTTPS, port 443 uniquement, hote en liste blanche exacte.</summary>
public static class PriceLinks
{
    public static readonly IReadOnlySet<string> CheapSharkHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "www.cheapshark.com", "cheapshark.com"
    };

    public static readonly IReadOnlySet<string> SteamHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "store.steampowered.com"
    };

    public static readonly IReadOnlySet<string> ItadOfferHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "store.steampowered.com", "www.gog.com", "gog.com", "www.fanatical.com", "www.greenmangaming.com",
        "www.humblebundle.com", "store.epicgames.com", "www.gamesplanet.com", "www.gamersgate.com",
        "www.wingamestore.com", "www.gamestop.com", "www.voidu.com", "www.gamebillet.com", "www.dlgamer.com"
    };

    public static IReadOnlySet<string>? HostsFor(string? provider) => (provider ?? "").Trim().ToLowerInvariant() switch
    {
        "cheapshark" => CheapSharkHosts,
        "steam" => SteamHosts,
        "itad" => ItadOfferHosts,
        _ => null
    };

    public static bool TryValidate(string? raw, string? provider, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var url = raw.Trim();
        if (url.Length > 2048) return false;
        foreach (var c in url)
            if (char.IsControl(c)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)) return false;
        if (!parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(parsed.UserInfo)) return false;
        if (parsed.Port != 443) return false;
        var hosts = HostsFor(provider);
        if (hosts == null) return false;
        // Egalite exacte de l'hote : jamais EndsWith/Contains.
        if (!hosts.Contains(parsed.Host)) return false;
        uri = parsed;
        return true;
    }

    /// <summary>Lien de redirection officiel CheapShark : https://www.cheapshark.com/redirect?dealID={dealID}.</summary>
    public static string BuildCheapSharkRedirect(string? dealId)
    {
        // Le dealID fourni par CheapShark est deja encode pour une URL : on ne le re-encode pas.
        var id = (dealId ?? "").Trim();
        if (id.Length == 0 || id.Length > 256 || !IsSafeAlreadyEncoded(id)) return "";
        var url = "https://www.cheapshark.com/redirect?dealID=" + id;
        return TryValidate(url, "cheapshark", out _) ? url : "";
    }

    private static bool IsSafeAlreadyEncoded(string value)
    {
        foreach (var c in value)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                || c == '%' || c == '-' || c == '_' || c == '.' || c == '~' || c == '+';
            if (!ok) return false;
        }
        return true;
    }

    public static string BuildSteamStoreUrl(int appId)
    {
        if (appId <= 0) return "";
        var url = $"https://store.steampowered.com/app/{appId}/";
        return TryValidate(url, "steam", out _) ? url : "";
    }
}

public sealed class PriceLookupTarget
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public int? SteamAppId { get; set; }
}

public sealed class PriceOfferDto
{
    public string Store { get; set; } = "";
    public decimal Price { get; set; }
    public decimal RegularPrice { get; set; }
    public string Currency { get; set; } = "";
    public int DiscountPercent { get; set; }
    public string Url { get; set; } = "";
}

public sealed class PriceResultDto
{
    public string Status { get; set; } = "disabled";
    public string Message { get; set; } = "";
    public string Provider { get; set; } = "";
    public string ProviderLabel { get; set; } = "";
    public string Attribution { get; set; } = "";
    public string GameTitle { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal? HistoricalLow { get; set; }
    public string HistoricalLowCurrency { get; set; } = "";
    public List<PriceOfferDto> Offers { get; set; } = new();
    public bool FromCache { get; set; }
    public string FetchedAtUtc { get; set; } = "";
}

/// <summary>Fournisseurs remplacables par les auto-tests (aucun reseau reel dans les tests).</summary>
public sealed class PriceEnvironment
{
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? Sender { get; set; }
    public Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;
    public Func<TimeSpan, Task> Delay { get; set; } = ts => Task.Delay(ts);
    public TimeSpan CheapSharkInterval { get; set; } = TimeSpan.FromMilliseconds(1500);
    public TimeSpan SteamInterval { get; set; } = TimeSpan.FromMilliseconds(1500);
    public TimeSpan ItadInterval { get; set; } = TimeSpan.FromMilliseconds(700);
}

internal sealed class PriceHttpException : Exception
{
    public int Status { get; }
    public TimeSpan? RetryAfter { get; }
    public PriceHttpException(int status, TimeSpan? retryAfter) : base("HTTP " + status)
    {
        Status = status;
        RetryAfter = retryAfter;
    }
}

internal sealed class PriceUnavailableException : Exception
{
    public PriceUnavailableException() : base("Fournisseur temporairement indisponible.") { }
}

/// <summary>
/// Prix et promotions : CheapShark (sans cle, principal), Steam (secondaire, ID Steam requis), IsThereAnyDeal (cle personnelle DPAPI).
/// Cache local 6 h dans le dossier de donnees KiwiHub (jamais settings.json), files d'attente espacees par fournisseur.
/// </summary>
public sealed partial class PriceService
{
    public static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);
    private const int MaxCacheEntries = 200;
    private const long MaxResponseBytes = 2L * 1024 * 1024;

    private static readonly HttpClient SharedHttp = CreateHttp();
    private static readonly JsonSerializerOptions CacheJson = new() { PropertyNameCaseInsensitive = true };

    private static HttpClient CreateHttp()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KiwiHub/" + AppBridge.AppVersion + " (prix; contact: KiwiHub)");
        return client;
    }

    private sealed class RateGate
    {
        public readonly SemaphoreSlim Semaphore = new(1, 1);
        public DateTime NextAllowedUtc = DateTime.MinValue;
        public DateTime CooldownUntilUtc = DateTime.MinValue;
    }

    private readonly Dictionary<string, RateGate> _gates = new(StringComparer.Ordinal);
    private readonly object _gateSync = new();
    private readonly object _storesSync = new();
    private Dictionary<string, string>? _cheapSharkStores;
    private DateTime _cheapSharkStoresAtUtc = DateTime.MinValue;

    public PriceEnvironment Env { get; }

    public PriceService(PriceEnvironment? env = null) => Env = env ?? new PriceEnvironment();

    public static string CacheDirectory => Path.Combine(AppPaths.Root, "price-cache");
    private static string StoresCacheFile => Path.Combine(CacheDirectory, "cheapshark-stores.json");

    public static PriceResultDto DisabledResult() => new()
    {
        Status = "disabled",
        Message = "Prix et promotions désactivés"
    };

    public static PriceResultDto NoKeyResult() => BaseResult("itad", "no_key", "Clé IsThereAnyDeal non renseignée");

    private static PriceResultDto BaseResult(string provider, string status, string message = "") => new()
    {
        Status = status,
        Message = message,
        Provider = provider,
        ProviderLabel = PriceSettings.ProviderLabel(provider),
        Attribution = PriceSettings.Attribution(provider)
    };

    private RateGate GateFor(string provider)
    {
        lock (_gateSync)
        {
            if (_gates.TryGetValue(provider, out var gate)) return gate;
            gate = new RateGate();
            _gates[provider] = gate;
            return gate;
        }
    }

    private TimeSpan IntervalFor(string provider) => provider switch
    {
        "cheapshark" => Env.CheapSharkInterval,
        "steam" => Env.SteamInterval,
        "itad" => Env.ItadInterval,
        _ => TimeSpan.FromMilliseconds(1500)
    };

    /// <summary>Espacement strict des requetes par fournisseur (file d'attente + delai minimal + cooldown 429).</summary>
    private async Task<(string Body, int Status)> SendRateLimitedAsync(string provider, HttpMethod method, string url, string? itadKey, string? jsonBody, CancellationToken ct, Action<HttpResponseMessage>? onResponse = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("URL d'API de prix invalide.");
        var gate = GateFor(provider);
        var interval = IntervalFor(provider);
        await gate.Semaphore.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = Env.UtcNow();
            if (now < gate.CooldownUntilUtc) throw new PriceUnavailableException();
            var wait = gate.NextAllowedUtc - now;
            if (wait > TimeSpan.Zero)
            {
                await Env.Delay(wait).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                now = Env.UtcNow();
                if (now < gate.NextAllowedUtc) now = gate.NextAllowedUtc;
            }
            gate.NextAllowedUtc = now + interval;
            try
            {
                return await SendOnceAsync(provider, method, uri, itadKey, jsonBody, ct, onResponse).ConfigureAwait(false);
            }
            catch (PriceHttpException ex) when (ex.Status == 429)
            {
                var cooldown = ex.RetryAfter ?? TimeSpan.FromSeconds(60);
                if (cooldown < TimeSpan.FromSeconds(5)) cooldown = TimeSpan.FromSeconds(5);
                if (cooldown > TimeSpan.FromMinutes(5)) cooldown = TimeSpan.FromMinutes(5);
                gate.CooldownUntilUtc = now + cooldown;
                throw new PriceUnavailableException();
            }
        }
        finally
        {
            gate.Semaphore.Release();
        }
    }

    private async Task<(string Body, int Status)> SendOnceAsync(string provider, HttpMethod method, Uri uri, string? itadKey, string? jsonBody, CancellationToken ct, Action<HttpResponseMessage>? onResponse = null)
    {
        using var req = new HttpRequestMessage(method, uri);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (provider == "itad" && !string.IsNullOrEmpty(itadKey))
            req.Headers.TryAddWithoutValidation("ITAD-API-Key", itadKey);
        if (jsonBody != null) req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        using var resp = Env.Sender != null
            ? await Env.Sender(req, ct).ConfigureAwait(false)
            : await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        onResponse?.Invoke(resp);
        int status = (int)resp.StatusCode;
        if (status == 429)
        {
            TimeSpan? retryAfter = null;
            var ra = resp.Headers.RetryAfter;
            if (ra != null)
            {
                if (ra.Delta is TimeSpan delta) retryAfter = delta;
                else if (ra.Date is DateTimeOffset date) retryAfter = date - DateTimeOffset.UtcNow;
            }
            throw new PriceHttpException(status, retryAfter);
        }
        string body = "";
        if (resp.IsSuccessStatusCode)
        {
            var declared = resp.Content.Headers.ContentLength;
            if (declared is long d && d > MaxResponseBytes)
            {
                AppPaths.Log("Prix " + provider + " : reponse trop volumineuse.");
                throw new InvalidOperationException("Reponse trop volumineuse.");
            }
            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[16384];
            long total = 0;
            int n;
            while ((n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                total += n;
                if (total > MaxResponseBytes)
                {
                    AppPaths.Log("Prix " + provider + " : reponse trop volumineuse.");
                    throw new InvalidOperationException("Reponse trop volumineuse.");
                }
                ms.Write(buffer, 0, n);
            }
            body = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            if (body.Length > 0 && body[0] == '\uFEFF') body = body[1..];
        }
        if (!resp.IsSuccessStatusCode) throw new PriceHttpException(status, null);
        return (body, status);
    }

    private async Task<JsonDocument> GetJsonAsync(string provider, string url, string? itadKey, CancellationToken ct, HttpMethod? method = null, string? jsonBody = null, Action<HttpResponseMessage>? onResponse = null)
    {
        var (body, _) = await SendRateLimitedAsync(provider, method ?? HttpMethod.Get, url, itadKey, jsonBody, ct, onResponse).ConfigureAwait(false);
        return JsonDocument.Parse(body);
    }

    private PriceResultDto Unavailable(string provider)
    {
        var result = BaseResult(provider, "unavailable", "Prix indisponible pour le moment");
        result.FetchedAtUtc = Env.UtcNow().ToString("o");
        return result;
    }

    /// <summary>Recherche le meilleur prix courant via le premier fournisseur actif dans l'ordre configure.</summary>
    public async Task<PriceResultDto> GetAsync(AppSettings settings, PriceLookupTarget target, CancellationToken ct = default)
    {
        if (!settings.PriceEnabled) return DisabledResult();
        var order = PriceSettings.NormalizeProviderOrder(settings.PriceProviderOrder);
        var steamId = target.SteamAppId is int sid && sid > 0 ? sid : (int?)null;
        var name = (target.Name ?? "").Trim();
        string provider = "";
        foreach (var candidate in order)
        {
            if (candidate == "steam")
            {
                if (!settings.PriceSteamEnabled || steamId == null) continue;
                provider = "steam";
                break;
            }
            if (candidate == "itad")
            {
                // ITAD est prioritaire mais inactif sans cle : message explicite, aucun repli silencieux.
                provider = "itad";
                break;
            }
            provider = "cheapshark";
            break;
        }
        if (provider.Length == 0) provider = "cheapshark";
        string? itadKey = null;
        if (provider == "itad")
        {
            itadKey = (ItadKeyStore.GetKey() ?? "").Trim();
            if (itadKey.Length == 0) return NoKeyResult();
        }
        if (provider != "steam" && name.Length == 0)
        {
            return BaseResult(provider, "not_found", "Jeu non trouvé");
        }
        var country = PriceSettings.NormalizeCountry(settings.PriceCountry);
        bool useSteamId = steamId != null && (provider == "steam" || provider == "itad" || provider == "cheapshark");
        string identity = useSteamId ? "sid:" + steamId!.Value.ToString(CultureInfo.InvariantCulture) : "title:" + NormalizeTitle(name);
        string cacheKey = provider + "|" + country + "|" + identity;

        if (TryReadCache(cacheKey, out var cached))
        {
            cached.FromCache = true;
            return cached;
        }
        PriceResultDto result;
        try
        {
            result = provider switch
            {
                "steam" => await LookupSteamAsync(settings, target, ct).ConfigureAwait(false),
                "itad" => await LookupItadAsync(settings, target, itadKey!, ct).ConfigureAwait(false),
                _ => await LookupCheapSharkAsync(target, ct).ConfigureAwait(false)
            };
        }
        catch (PriceUnavailableException)
        {
            result = Unavailable(provider);
        }
        catch (PriceHttpException ex) when (ex.Status == 404)
        {
            // CheapShark renvoie 404 avec [] quand aucun jeu ne correspond : aucun prix, message "Jeu non trouvé".
            result = WithTitle(BaseResult(provider, "not_found", "Jeu non trouvé"), name);
        }
        catch (PriceHttpException ex)
        {
            AppPaths.Log("Prix " + provider + " : HTTP " + ex.Status + ".");
            result = Unavailable(provider);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            result = Unavailable(provider);
        }
        catch (HttpRequestException)
        {
            result = Unavailable(provider);
        }
        catch (TaskCanceledException)
        {
            result = Unavailable(provider);
        }
        catch (JsonException)
        {
            AppPaths.Log("Prix " + provider + " : reponse JSON invalide.");
            result = Unavailable(provider);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppPaths.Log("Prix " + provider + " : " + ex.GetType().Name + ".");
            result = Unavailable(provider);
        }
        result.FetchedAtUtc = Env.UtcNow().ToString("o");
        if (result.Status is "ok" or "not_found" or "no_offer")
            WriteCache(cacheKey, result);
        return result;
    }

    // -----------------------------------------------------------------------
    // Cache local 6 h (dossier price-cache, jamais settings.json)
    // -----------------------------------------------------------------------

    private sealed class PriceCacheFile
    {
        public string CacheKey { get; set; } = "";
        public DateTime StoredAtUtc { get; set; }
        public PriceResultDto Result { get; set; } = new();
    }

    private static string CacheFileFor(string cacheKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey))).ToLowerInvariant();
        return Path.Combine(CacheDirectory, "prix-" + hash + ".json");
    }

    private bool TryReadCache(string cacheKey, out PriceResultDto result)
    {
        result = null!;
        try
        {
            var file = CacheFileFor(cacheKey);
            if (!File.Exists(file)) return false;
            var entry = JsonSerializer.Deserialize<PriceCacheFile>(File.ReadAllText(file, Encoding.UTF8), CacheJson);
            if (entry?.Result == null || !string.Equals(entry.CacheKey, cacheKey, StringComparison.Ordinal)) return false;
            var now = Env.UtcNow();
            var age = now - entry.StoredAtUtc;
            if (age < TimeSpan.Zero || age >= CacheTtl) return false;
            result = entry.Result;
            result.FromCache = false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void WriteCache(string cacheKey, PriceResultDto result)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            var copy = JsonSerializer.Deserialize<PriceResultDto>(JsonSerializer.Serialize(result)) ?? result;
            copy.FromCache = false;
            var entry = new PriceCacheFile { CacheKey = cacheKey, StoredAtUtc = Env.UtcNow(), Result = copy };
            var file = CacheFileFor(cacheKey);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entry), Encoding.UTF8);
            File.Move(tmp, file, true);
            PruneCache();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Cache des prix : ecriture impossible (" + ex.GetType().Name + ").");
        }
    }

    private static void PruneCache()
    {
        try
        {
            var files = new DirectoryInfo(CacheDirectory).GetFiles("*.json")
                .Where(f => f.Name.StartsWith("prix-", StringComparison.Ordinal) || f.Name.StartsWith("promo-", StringComparison.Ordinal))
                .ToArray();
            if (files.Length <= MaxCacheEntries) return;
            foreach (var old in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxCacheEntries))
            {
                try { old.Delete(); } catch { }
            }
        }
        catch { }
    }

    /// <summary>Vide le cache local des prix (fichiers du dossier price-cache uniquement).</summary>
    public int ClearCache()
    {
        int removed = 0;
        lock (_storesSync)
        {
            _cheapSharkStores = null;
            _cheapSharkStoresAtUtc = DateTime.MinValue;
        }
        try
        {
            if (!Directory.Exists(CacheDirectory)) return 0;
            foreach (var name in new[] { "prix-*.json", "prix-*.json.tmp", "promo-*.json", "promo-*.json.tmp", "cheapshark-stores.json" })
            {
                foreach (var file in Directory.GetFiles(CacheDirectory, name))
                {
                    try { File.Delete(file); removed++; } catch { }
                }
            }
        }
        catch { }
        return removed;
    }

    // -----------------------------------------------------------------------
    // CheapShark (sans cle, prix en USD)
    // -----------------------------------------------------------------------

    private async Task<PriceResultDto> LookupCheapSharkAsync(PriceLookupTarget target, CancellationToken ct)
    {
        const string provider = "cheapshark";
        const string baseUrl = "https://www.cheapshark.com/api/1.0";
        var steamId = target.SteamAppId is int sid && sid > 0 ? sid : (int?)null;
        string? gameId = null;
        string gameTitle = target.Name;

        if (steamId != null)
        {
            var url = baseUrl + "/games?steamAppID=" + steamId.Value.ToString(CultureInfo.InvariantCulture);
            using var doc = await GetJsonAsync(provider, url, null, ct).ConfigureAwait(false);
            gameId = ExtractCheapSharkGameId(doc.RootElement, steamId.Value, out var matchedTitle);
            if (gameId != null && matchedTitle.Length > 0) gameTitle = matchedTitle;
        }
        else
        {
            var query = Uri.EscapeDataString(gameTitle);
            if (query.Length == 0) return BaseResult(provider, "not_found", "Jeu non trouvé");
            var url = baseUrl + "/games?title=" + query + "&limit=10";
            using var doc = await GetJsonAsync(provider, url, null, ct).ConfigureAwait(false);
            gameId = PickCheapSharkTitleMatch(doc.RootElement, gameTitle, out var matchedTitle);
            if (gameId != null && matchedTitle.Length > 0) gameTitle = matchedTitle;
        }
        if (string.IsNullOrEmpty(gameId) || !IsSafeId(gameId))
            return WithTitle(BaseResult(provider, "not_found", "Jeu non trouvé"), target.Name);

        string detailUrl = baseUrl + "/games?id=" + Uri.EscapeDataString(gameId);
        using var detail = await GetJsonAsync(provider, detailUrl, null, ct).ConfigureAwait(false);
        var root = detail.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return BaseResult(provider, "not_found", "Jeu non trouvé");

        string title = gameTitle;
        if (root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            var t = Str(info, "title");
            if (t.Length > 0) title = t;
        }

        decimal? historical = null;
        if (root.TryGetProperty("cheapestPriceEver", out var cheapEver) && cheapEver.ValueKind == JsonValueKind.Object
            && TryDecimal(cheapEver, "price", out var cheapVal) && cheapVal > 0)
            historical = cheapVal;

        var stores = await GetCheapSharkStoresAsync(ct).ConfigureAwait(false);
        var offers = new List<PriceOfferDto>();
        if (root.TryGetProperty("deals", out var dealsEl) && dealsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var deal in dealsEl.EnumerateArray())
            {
                if (deal.ValueKind != JsonValueKind.Object) continue;
                var storeId = Str(deal, "storeID");
                if (storeId.Length == 0 || !stores.TryGetValue(storeId, out var storeName)) continue;
                if (PriceFilters.IsResellerStore(storeName)) continue;
                if (!TryDecimal(deal, "price", out var price) || price < 0) continue;
                if (!TryDecimal(deal, "normalPrice", out var regular)) regular = price;
                double savings = 0;
                if (TryDecimal(deal, "savings", out var sav)) savings = (double)sav;
                int discount = (int)Math.Round(Math.Clamp(savings, 0, 100), MidpointRounding.AwayFromZero);
                if (discount == 0 && regular > price && regular > 0)
                    discount = (int)Math.Round((double)((regular - price) / regular) * 100, MidpointRounding.AwayFromZero);
                var dealId = Str(deal, "dealID");
                var offerUrl = PriceLinks.BuildCheapSharkRedirect(dealId);
                offers.Add(new PriceOfferDto
                {
                    Store = storeName,
                    Price = price,
                    RegularPrice = regular,
                    Currency = "USD",
                    DiscountPercent = Math.Clamp(discount, 0, 100),
                    Url = offerUrl
                });
            }
        }
        offers = SortOffers(offers);
        if (offers.Count == 0)
        {
            var empty = BaseResult(provider, "no_offer", "Aucune offre disponible");
            empty.GameTitle = title;
            if (historical != null) SetHistorical(empty, historical.Value, "USD");
            return empty;
        }
        var result = BaseResult(provider, "ok");
        result.GameTitle = title;
        result.Currency = offers[0].Currency;
        result.Offers = offers;
        if (historical != null) SetHistorical(result, historical.Value, "USD");
        return result;
    }

    private static PriceResultDto WithTitle(PriceResultDto result, string title)
    {
        result.GameTitle = title;
        return result;
    }

    private static void SetHistorical(PriceResultDto result, decimal amount, string currency)
    {
        result.HistoricalLow = amount;
        result.HistoricalLowCurrency = currency;
    }

    private static bool IsSafeId(string value)
    {
        if (value.Length == 0 || value.Length > 64) return false;
        foreach (var c in value)
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
        return true;
    }

    private static string? ExtractCheapSharkGameId(JsonElement root, int steamId, out string title)
    {
        title = "";
        string sid = steamId.ToString(CultureInfo.InvariantCulture);
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var itemSteam = Str(item, "steamAppID");
                if (itemSteam.Length > 0 && itemSteam != sid) continue;
                var id = Str(item, "gameID");
                if (id.Length == 0) continue;
                title = Str(item, "title");
                return id;
            }
            return null;
        }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("gameID", out _))
        {
            var itemSteam = Str(root, "steamAppID");
            if (itemSteam.Length > 0 && itemSteam != sid) return null;
            title = Str(root, "title");
            return Str(root, "gameID");
        }
        return null;
    }

    private static string? PickCheapSharkTitleMatch(JsonElement root, string queryTitle, out string matchedTitle)
    {
        matchedTitle = "";
        var items = new List<(string Id, string Title)>();
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var id = Str(item, "gameID");
                var title = Str(item, "title");
                if (id.Length > 0 && title.Length > 0) items.Add((id, title));
            }
        }
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("gameID", out _))
        {
            var id = Str(root, "gameID");
            var title = Str(root, "title");
            if (id.Length > 0 && title.Length > 0) items.Add((id, title));
        }
        var query = NormalizeTitle(queryTitle);
        if (query.Length == 0) return null;
        var exact = items.Where(x => NormalizeTitle(x.Title) == query).ToList();
        if (exact.Count > 0)
        {
            matchedTitle = exact[0].Title;
            return exact[0].Id;
        }
        var near = items.Where(x => IsValidatedNearTitle(query, NormalizeTitle(x.Title))).ToList();
        if (near.Count == 1)
        {
            matchedTitle = near[0].Title;
            return near[0].Id;
        }
        return null;
    }

    private static readonly HashSet<string> TitleQualifiers = new(StringComparer.Ordinal)
    {
        "edition", "deluxe", "definitive", "ultimate", "enhanced", "remastered", "complete",
        "goty", "game", "of", "the", "year", "standard", "digital", "gold", "premium", "bundle"
    };

    /// <summary>Rapprochement de titre volontairement conservateur : egalite apres normalisation, ou qualificatifs d'edition uniquement.</summary>
    internal static bool IsValidatedNearTitle(string queryNormalized, string candidateNormalized)
    {
        if (queryNormalized.Length == 0 || candidateNormalized.Length == 0) return false;
        if (queryNormalized == candidateNormalized) return true;
        // Titre d'un seul mot : seule l'egalite exacte est acceptee (aucun rapprochement hasardeux).
        if (!queryNormalized.Contains(' ') || !candidateNormalized.Contains(' ')) return false;
        var q = queryNormalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var c = candidateNormalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Le titre candidat contient toute la requete, et ses jetons en plus sont seulement des qualificatifs d'edition.
        if (q.Length <= c.Length && q.All(t => c.Contains(t)) && c.Where(t => !q.Contains(t)).All(t => TitleQualifiers.Contains(t)))
            return true;
        // La requete contient tout le titre candidat, avec seulement des qualificatifs en plus cote requete.
        if (c.Length <= q.Length && c.All(t => q.Contains(t)) && q.Where(t => !c.Contains(t)).All(t => TitleQualifiers.Contains(t)))
            return true;
        return false;
    }

    internal static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var decomposed = title.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        bool pendingSpace = false;
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSpace && sb.Length > 0) sb.Append(' ');
                pendingSpace = false;
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                pendingSpace = true;
            }
        }
        return sb.ToString();
    }

    private async Task<Dictionary<string, string>> GetCheapSharkStoresAsync(CancellationToken ct)
    {
        lock (_storesSync)
        {
            if (_cheapSharkStores != null && Env.UtcNow() - _cheapSharkStoresAtUtc < TimeSpan.FromHours(24))
                return _cheapSharkStores;
        }
        using var doc = await GetJsonAsync("cheapshark", "https://www.cheapshark.com/api/1.0/stores", null, ct).ConfigureAwait(false);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("Liste des magasins CheapShark invalide.");
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var store in doc.RootElement.EnumerateArray())
        {
            if (store.ValueKind != JsonValueKind.Object) continue;
            var id = Str(store, "storeID");
            var name = Str(store, "storeName");
            if (id.Length == 0 || name.Length == 0) continue;
            if (store.TryGetProperty("isActive", out var activeEl))
            {
                bool active = true;
                if (activeEl.ValueKind == JsonValueKind.Number && activeEl.TryGetInt32(out var activeNum)) active = activeNum != 0;
                else if (activeEl.ValueKind == JsonValueKind.String) active = !string.Equals(activeEl.GetString(), "0", StringComparison.Ordinal);
                else if (activeEl.ValueKind == JsonValueKind.False) active = false;
                if (!active) continue;
            }
            if (PriceFilters.IsResellerStore(name)) continue;
            if (!IsSafeId(id)) continue;
            map[id] = name;
        }
        lock (_storesSync)
        {
            _cheapSharkStores = map;
            _cheapSharkStoresAtUtc = Env.UtcNow();
        }
        return map;
    }

    // -----------------------------------------------------------------------
    // Steam (API publique non officielle, tolerance aux erreurs, ID Steam requis)
    // -----------------------------------------------------------------------

    private async Task<PriceResultDto> LookupSteamAsync(AppSettings settings, PriceLookupTarget target, CancellationToken ct)
    {
        const string provider = "steam";
        int steamId = target.SteamAppId is int sid && sid > 0 ? sid : 0;
        if (steamId <= 0) return WithTitle(BaseResult(provider, "not_found", "Jeu non trouvé"), target.Name);
        string cc = PriceSettings.NormalizeCountry(settings.PriceCountry).ToLowerInvariant();
        string sidText = steamId.ToString(CultureInfo.InvariantCulture);
        string baseUrl = "https://store.steampowered.com/api/appdetails?appids=" + sidText + "&cc=" + Uri.EscapeDataString(cc) + "&l=fr";
        string url = baseUrl + "&filters=price_overview";
        using var doc = await GetJsonAsync(provider, url, null, ct).ConfigureAwait(false);
        var parsed = ParseSteamResponse(doc.RootElement, sidText, out bool success, out bool free, out var offer, out var title);
        if (!success)
            return BaseResult(provider, "not_found", "Jeu non trouvé");
        if (parsed == null && !free)
        {
            // Certaines reponses filtrees reviennent vides : second essai sans filtre (meme file d'attente espacee).
            using var full = await GetJsonAsync(provider, baseUrl, null, ct).ConfigureAwait(false);
            var parsedFull = ParseSteamResponse(full.RootElement, sidText, out bool success2, out bool free2, out var offer2, out var title2);
            if (!success2) return BaseResult(provider, "not_found", "Jeu non trouvé");
            parsed = parsedFull;
            free = free2;
            offer = offer2;
            title = title2;
        }
        var result = BaseResult(provider, "ok");
        result.GameTitle = title.Length > 0 ? title : target.Name;
        if (free)
        {
            var freeResult = BaseResult(provider, "no_offer", "Jeu gratuit");
            freeResult.GameTitle = result.GameTitle;
            return freeResult;
        }
        if (offer == null)
        {
            var none = BaseResult(provider, "no_offer", "Prix indisponible");
            none.GameTitle = result.GameTitle;
            return none;
        }
        offer.Url = PriceLinks.BuildSteamStoreUrl(steamId);
        result.Currency = offer.Currency;
        result.Offers = new List<PriceOfferDto> { offer };
        return result;
    }

    private static PriceOfferDto? ParseSteamResponse(JsonElement root, string sid, out bool success, out bool free, out PriceOfferDto? offer, out string title)
    {
        success = false; free = false; offer = null; title = "";
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(sid, out var app) || app.ValueKind != JsonValueKind.Object)
            return null;
        success = app.TryGetProperty("success", out var succ) && succ.ValueKind == JsonValueKind.True;
        if (!success) return null;
        if (!app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
        title = Str(data, "name");
        free = data.TryGetProperty("is_free", out var freeEl) && freeEl.ValueKind == JsonValueKind.True;
        if (!data.TryGetProperty("price_overview", out var po) || po.ValueKind != JsonValueKind.Object)
            return null;
        decimal final = 0, initial = 0;
        if (TryDecimal(po, "final", out var finalEl)) final = finalEl;
        if (TryDecimal(po, "initial", out var initialEl)) initial = initialEl;
        if (final <= 0 && initial <= 0) return null;
        // Steam exprime les montants en centimes (entiers).
        final /= 100m;
        initial /= 100m;
        int discount = 0;
        if (TryDecimal(po, "discount_percent", out var disc)) discount = (int)Math.Round(disc, MidpointRounding.AwayFromZero);
        if (discount == 0 && initial > final && initial > 0)
            discount = (int)Math.Round((double)((initial - final) / initial) * 100, MidpointRounding.AwayFromZero);
        var currency = Str(po, "currency");
        if (currency.Length == 0) currency = "EUR";
        offer = new PriceOfferDto
        {
            Store = "Steam",
            Price = final,
            RegularPrice = initial > 0 ? initial : final,
            Currency = currency,
            DiscountPercent = Math.Clamp(discount, 0, 100),
            Url = ""
        };
        return offer;
    }

    // -----------------------------------------------------------------------
    // IsThereAnyDeal (cle personnelle DPAPI uniquement, en-tete ITAD-API-Key, jamais dans l'URL)
    // -----------------------------------------------------------------------

    private async Task<PriceResultDto> LookupItadAsync(AppSettings settings, PriceLookupTarget target, string key, CancellationToken ct)
    {
        const string provider = "itad";
        var name = (target.Name ?? "").Trim();
        int steamId = target.SteamAppId is int sid && sid > 0 ? sid : 0;
        string lookupUrl = steamId > 0
            ? "https://api.isthereanydeal.com/games/lookup/v1?appid=" + steamId.ToString(CultureInfo.InvariantCulture)
            : "https://api.isthereanydeal.com/games/lookup/v1?title=" + Uri.EscapeDataString(name);
        using var lookup = await GetJsonAsync(provider, lookupUrl, key, ct).ConfigureAwait(false);
        var lookupRoot = lookup.RootElement;
        if (lookupRoot.ValueKind != JsonValueKind.Object || !(lookupRoot.TryGetProperty("found", out var found) && found.ValueKind == JsonValueKind.True))
            return WithTitle(BaseResult(provider, "not_found", "Jeu non trouvé"), name);
        if (!lookupRoot.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object)
            return WithTitle(BaseResult(provider, "not_found", "Jeu non trouvé"), name);
        var gameId = Str(game, "id");
        if (!IsUuidLike(gameId))
            return WithTitle(BaseResult(provider, "not_found", "Jeu non trouvé"), name);
        string title = Str(game, "title");
        if (title.Length == 0) title = name;
        string cc = PriceSettings.NormalizeCountry(settings.PriceCountry);
        string pricesUrl = "https://api.isthereanydeal.com/games/prices/v3?country=" + Uri.EscapeDataString(cc);
        string body = "[\"" + gameId + "\"]";
        using var prices = await GetJsonAsync(provider, pricesUrl, key, ct, HttpMethod.Post, body).ConfigureAwait(false);
        if (prices.RootElement.ValueKind != JsonValueKind.Array)
            return WithTitle(BaseResult(provider, "no_offer", "Aucune offre disponible"), title);
        JsonElement entry = default;
        bool foundEntry = false;
        foreach (var item in prices.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (Str(item, "id") == gameId) { entry = item; foundEntry = true; break; }
        }
        if (!foundEntry && prices.RootElement.GetArrayLength() > 0 && prices.RootElement[0].ValueKind == JsonValueKind.Object)
        {
            entry = prices.RootElement[0];
            foundEntry = true;
        }
        if (!foundEntry) return WithTitle(BaseResult(provider, "not_found", "Jeu non trouvé"), title);

        decimal? historical = null;
        string histCurrency = "";
        if (entry.TryGetProperty("historyLow", out var hist) && hist.ValueKind == JsonValueKind.Object
            && hist.TryGetProperty("all", out var all) && all.ValueKind == JsonValueKind.Object)
        {
            // Format ITAD v3 : historyLow.all est directement un objet prix {amount, amountInt, currency} (ou null).
            // Tolerance : certains exemples imbriquent {price:{amount,currency}}.
            var priceObj = all.TryGetProperty("price", out var nested) && nested.ValueKind == JsonValueKind.Object ? nested : all;
            if (TryDecimal(priceObj, "amount", out var histAmount) && histAmount > 0)
            {
                historical = histAmount;
                histCurrency = Str(priceObj, "currency");
            }
        }
        var offers = new List<PriceOfferDto>();
        if (entry.TryGetProperty("deals", out var deals) && deals.ValueKind == JsonValueKind.Array)
        {
            foreach (var deal in deals.EnumerateArray())
            {
                if (deal.ValueKind != JsonValueKind.Object) continue;
                string shopName = "";
                if (deal.TryGetProperty("shop", out var shop) && shop.ValueKind == JsonValueKind.Object)
                {
                    shopName = Str(shop, "title");
                    if (shopName.Length == 0) shopName = Str(shop, "name");
                }
                if (shopName.Length == 0) continue;
                if (PriceFilters.IsResellerStore(shopName)) continue;
                if (!deal.TryGetProperty("price", out var priceEl) || priceEl.ValueKind != JsonValueKind.Object) continue;
                if (!TryDecimal(priceEl, "amount", out var amount) || amount < 0) continue;
                var currency = Str(priceEl, "currency");
                decimal regular = amount;
                if (deal.TryGetProperty("regular", out var regEl) && regEl.ValueKind == JsonValueKind.Object && TryDecimal(regEl, "amount", out var regAmount))
                    regular = regAmount;
                int cut = 0;
                if (TryDecimal(deal, "cut", out var cutEl)) cut = (int)Math.Round(cutEl, MidpointRounding.AwayFromZero);
                if (cut == 0 && regular > amount && regular > 0)
                    cut = (int)Math.Round((double)((regular - amount) / regular) * 100, MidpointRounding.AwayFromZero);
                // URL fournie telle quelle (les parametres d'affiliation eventuels ne sont jamais retires) ; bouton masque si hors liste blanche.
                var rawUrl = Str(deal, "url").Trim();
                var safeUrl = PriceLinks.TryValidate(rawUrl, "itad", out _) ? rawUrl : "";
                offers.Add(new PriceOfferDto
                {
                    Store = shopName,
                    Price = amount,
                    RegularPrice = regular,
                    Currency = currency,
                    DiscountPercent = Math.Clamp(cut, 0, 100),
                    Url = safeUrl
                });
            }
        }
        offers = SortOffers(offers);
        var result = BaseResult(provider, "ok");
        result.GameTitle = title;
        if (historical != null) SetHistorical(result, historical.Value, histCurrency);
        if (offers.Count == 0)
        {
            var none = BaseResult(provider, "no_offer", "Aucune offre disponible");
            none.GameTitle = title;
            if (result.HistoricalLow != null)
            {
                none.HistoricalLow = result.HistoricalLow;
                none.HistoricalLowCurrency = result.HistoricalLowCurrency;
            }
            return none;
        }
        if (result.Currency.Length == 0) result.Currency = offers[0].Currency;
        else result.Currency = offers[0].Currency;
        result.Offers = offers;
        return result;
    }

    private static bool IsUuidLike(string value)
    {
        if (value.Length != 36) return false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (i == 8 || i == 13 || i == 18 || i == 23)
            {
                if (c != '-') return false;
            }
            else if (!Uri.IsHexDigit(c)) return false;
        }
        return true;
    }

    private static List<PriceOfferDto> SortOffers(List<PriceOfferDto> offers)
        => offers.OrderBy(o => o.Price).ThenBy(o => o.Store, StringComparer.OrdinalIgnoreCase).ToList();

    // -----------------------------------------------------------------------
    // Lecture JSON tolerante
    // -----------------------------------------------------------------------

    private static string Str(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => ""
        };
    }

    private static bool TryDecimal(JsonElement e, string name, out decimal value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var v)) return false;
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetDecimal(out value);
        if (v.ValueKind == JsonValueKind.String)
            return decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        return false;
    }
}
