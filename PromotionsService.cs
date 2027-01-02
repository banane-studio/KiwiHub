using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KiwiHub;

public sealed class PromoStoreDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class PromoDealDto
{
    public string GameId { get; set; } = "";
    public string Title { get; set; } = "";
    public int? SteamAppId { get; set; }
    public string StoreId { get; set; } = "";
    public string Store { get; set; } = "";
    public decimal Price { get; set; }
    public decimal RegularPrice { get; set; }
    public string Currency { get; set; } = "USD";
    public int DiscountPercent { get; set; }
    public decimal? Rating { get; set; }
    public string Thumb { get; set; } = "";
    public string Url { get; set; } = "";
    public bool InLibrary { get; set; }
}

public sealed class PromoCatalogRequest
{
    public string Query { get; set; } = "";
    public string StoreId { get; set; } = "";
    public decimal? MaxPrice { get; set; }
    public int MinDiscount { get; set; }
    public decimal MinRating { get; set; }
    public string Sort { get; set; } = "popularity";
    public int Page { get; set; }
    public int PageSize { get; set; } = 24;
}

public sealed class PromoCatalogResultDto
{
    public string Status { get; set; } = "disabled";
    public string Message { get; set; } = "";
    public string Provider { get; set; } = "cheapshark";
    public string ProviderLabel { get; set; } = "CheapShark";
    public string Attribution { get; set; } = "Prix fournis par CheapShark";
    public string Currency { get; set; } = "USD";
    public List<PromoDealDto> Deals { get; set; } = new();
    public List<PromoStoreDto> Stores { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
    public bool HasMore { get; set; }
    public bool FromCache { get; set; }
    public string FetchedAtUtc { get; set; } = "";
}

public sealed class PromoGameDetailDto
{
    public string Status { get; set; } = "disabled";
    public string Message { get; set; } = "";
    public string Provider { get; set; } = "cheapshark";
    public string ProviderLabel { get; set; } = "CheapShark";
    public string Attribution { get; set; } = "Prix fournis par CheapShark";
    public string GameId { get; set; } = "";
    public string Title { get; set; } = "";
    public int? SteamAppId { get; set; }
    public string Thumb { get; set; } = "";
    public string Currency { get; set; } = "USD";
    public decimal? HistoricalLow { get; set; }
    public string HistoricalLowCurrency { get; set; } = "";
    public List<PriceOfferDto> Offers { get; set; } = new();
    public bool InLibrary { get; set; }
    public bool FromCache { get; set; }
    public string FetchedAtUtc { get; set; } = "";
}

public sealed class PriceWatchItemDto
{
    public string GameId { get; set; } = "";
    public string Title { get; set; } = "";
    public int? SteamAppId { get; set; }
    public string Thumb { get; set; } = "";
    public decimal? TargetPrice { get; set; }
    public decimal? LastPrice { get; set; }
    public decimal? RegularPrice { get; set; }
    public int? DiscountPercent { get; set; }
    public string Store { get; set; } = "";
    public bool BelowTarget { get; set; }
    public DateTime? AddedAtUtc { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
}

public sealed class PriceWatchStateDto
{
    public string Status { get; set; } = "ok";
    public string Message { get; set; } = "";
    public List<PriceWatchItemDto> Items { get; set; } = new();
    public int BadgeCount { get; set; }
    public bool CheckedNow { get; set; }
    public int CheckedCount { get; set; }
    public string LastCheckUtc { get; set; } = "";
}

public sealed class PriceWatchFile
{
    public int Version { get; set; } = 1;
    public DateTime? LastCheckUtc { get; set; }
    public List<PriceWatchItemDto> Items { get; set; } = new();
}

/// <summary>Liste de suivi persistee dans le dossier de donnees KiwiHub (jamais settings.json).</summary>
public static class PriceWatchlistStore
{
    public const int MaxItems = 100;
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    public static string FilePath => Path.Combine(AppPaths.Root, "price-watchlist.json");

    public static T Read<T>(Func<PriceWatchFile, T> reader)
    {
        lock (Sync) return reader(LoadUnlocked());
    }

    public static T Update<T>(Func<PriceWatchFile, T> mutator)
    {
        lock (Sync)
        {
            var file = LoadUnlocked();
            var result = mutator(file);
            SaveUnlocked(file);
            return result;
        }
    }

    private static PriceWatchFile LoadUnlocked()
    {
        try
        {
            if (!File.Exists(FilePath)) return new PriceWatchFile();
            var file = JsonSerializer.Deserialize<PriceWatchFile>(File.ReadAllText(FilePath, Encoding.UTF8), JsonOptions) ?? new PriceWatchFile();
            var clean = new List<PriceWatchItemDto>();
            foreach (var item in file.Items ?? new List<PriceWatchItemDto>())
            {
                if (item == null) continue;
                var id = (item.GameId ?? "").Trim();
                var title = (item.Title ?? "").Trim();
                if (!PriceService.IsSafePromoGameId(id) || title.Length == 0) continue;
                if (clean.Any(x => x.GameId.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
                item.GameId = id;
                item.Title = title.Length > 200 ? title[..200] : title;
                if (item.SteamAppId is int sid && sid <= 0) item.SteamAppId = null;
                if (item.TargetPrice is decimal tp && (tp < 0 || tp > 100000)) item.TargetPrice = null;
                if (item.LastPrice is decimal lp && lp < 0) item.LastPrice = null;
                item.Thumb = PriceService.TryValidatePromoThumb(item.Thumb, out var thumb) ? thumb : "";
                item.Store ??= "";
                clean.Add(item);
            }
            file.Items = clean;
            return file;
        }
        catch
        {
            return new PriceWatchFile();
        }
    }

    private static void SaveUnlocked(PriceWatchFile file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? AppPaths.Root);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(file, JsonOptions), Encoding.UTF8);
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Liste de suivi : ecriture impossible (" + ex.GetType().Name + ").");
            throw new InvalidOperationException("Liste de suivi non enregistrée.");
        }
    }
}

public sealed partial class PriceService
{
    private const string PromoApiBase = "https://www.cheapshark.com/api/1.0";
    private const int WatchBatchLimit = 6;
    private static readonly TimeSpan WatchCheckInterval = TimeSpan.FromHours(6);
    private readonly SemaphoreSlim _watchGate = new(1, 1);
    private static readonly HashSet<string> PromoThumbHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "shared.fastly.steamstatic.com",
        "shared.cloudflare.steamstatic.com",
        "cdn.cloudflare.steamstatic.com",
        "cdn.akamai.steamstatic.com",
        "steamcdn-a.akamaihd.net",
        "store.steampowered.com",
        "store.cloudflare.steamstatic.com"
    };

    private sealed class PromoCacheFile
    {
        public string CacheKey { get; set; } = "";
        public DateTime StoredAtUtc { get; set; }
        public PromoCatalogResultDto? Catalog { get; set; }
        public PromoGameDetailDto? Game { get; set; }
    }

    internal static bool IsSafePromoGameId(string? value)
    {
        var id = (value ?? "").Trim();
        return IsSafeId(id) && id.Length <= 32;
    }

    /// <summary>Vignette : HTTPS uniquement, port 443, sans identifiants, hote CDN en liste blanche exacte.</summary>
    public static bool TryValidatePromoThumb(string? raw, out string url)
    {
        url = "";
        var value = (raw ?? "").Trim();
        if (value.Length == 0 || value.Length > 2048) return false;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) || uri.Port != 443) return false;
        if (!PromoThumbHosts.Contains(uri.Host)) return false;
        url = value;
        return true;
    }

    private static string NormalizePromoSort(string? raw) => (raw ?? "").Trim().ToLowerInvariant() switch
    {
        "price" => "price",
        "discount" => "discount",
        "recent" => "recent",
        _ => "popularity"
    };

    private static PromoCatalogRequest NormalizePromoRequest(PromoCatalogRequest? raw)
    {
        var source = raw ?? new PromoCatalogRequest();
        var query = new string((source.Query ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (query.Length > 80) query = query[..80];
        var storeId = (source.StoreId ?? "").Trim();
        if (!IsSafeId(storeId)) storeId = "";
        decimal? maxPrice = source.MaxPrice is decimal mp && mp > 0 ? Math.Min(mp, 100000m) : null;
        var pageSize = source.PageSize <= 0 ? 24 : Math.Clamp(source.PageSize, 1, 60);
        return new PromoCatalogRequest
        {
            Query = query,
            StoreId = storeId,
            MaxPrice = maxPrice,
            MinDiscount = Math.Clamp(source.MinDiscount, 0, 100),
            MinRating = Math.Clamp(source.MinRating, 0, 10),
            Sort = NormalizePromoSort(source.Sort),
            Page = Math.Clamp(source.Page, 0, 10000),
            PageSize = pageSize
        };
    }

    private static PromoCatalogResultDto BasePromoCatalog(string status, string message = "") => new()
    {
        Status = status,
        Message = message,
        Provider = "cheapshark",
        ProviderLabel = PriceSettings.ProviderLabel("cheapshark"),
        Attribution = PriceSettings.Attribution("cheapshark")
    };

    private static PromoGameDetailDto BasePromoGame(string status, string message = "", string gameId = "") => new()
    {
        Status = status,
        Message = message,
        Provider = "cheapshark",
        ProviderLabel = PriceSettings.ProviderLabel("cheapshark"),
        Attribution = PriceSettings.Attribution("cheapshark"),
        GameId = gameId
    };

    private string PromoCacheFileFor(string cacheKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey))).ToLowerInvariant();
        return Path.Combine(CacheDirectory, "promo-" + hash + ".json");
    }

    private bool TryReadPromoCache(string cacheKey, out PromoCacheFile entry)
    {
        entry = null!;
        try
        {
            var file = PromoCacheFileFor(cacheKey);
            if (!File.Exists(file)) return false;
            var parsed = JsonSerializer.Deserialize<PromoCacheFile>(File.ReadAllText(file, Encoding.UTF8), CacheJson);
            if (parsed == null || !string.Equals(parsed.CacheKey, cacheKey, StringComparison.Ordinal)) return false;
            var age = Env.UtcNow() - parsed.StoredAtUtc;
            if (age < TimeSpan.Zero || age >= CacheTtl) return false;
            entry = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void WritePromoCache(string cacheKey, PromoCatalogResultDto? catalog, PromoGameDetailDto? game)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            var entry = new PromoCacheFile { CacheKey = cacheKey, StoredAtUtc = Env.UtcNow() };
            if (catalog != null)
            {
                var copy = JsonSerializer.Deserialize<PromoCatalogResultDto>(JsonSerializer.Serialize(catalog)) ?? catalog;
                copy.FromCache = false;
                entry.Catalog = copy;
            }
            if (game != null)
            {
                var copy = JsonSerializer.Deserialize<PromoGameDetailDto>(JsonSerializer.Serialize(game)) ?? game;
                copy.FromCache = false;
                copy.InLibrary = false;
                entry.Game = copy;
            }
            var file = PromoCacheFileFor(cacheKey);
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

    private static string PromoCacheKey(PromoCatalogRequest request)
    {
        static string Num(decimal? value) => value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "-";
        return "promo-catalog|" + request.PageSize.ToString(CultureInfo.InvariantCulture) + "|" + request.Page.ToString(CultureInfo.InvariantCulture)
            + "|" + request.Sort + "|" + request.StoreId + "|" + Num(request.MaxPrice) + "|" + request.MinDiscount.ToString(CultureInfo.InvariantCulture)
            + "|" + request.MinRating.ToString("0.##", CultureInfo.InvariantCulture) + "|" + request.Query.ToLowerInvariant()
            + "|" + NormalizeTitle(request.Query);
    }

    private static string BuildPromoDealsUrl(PromoCatalogRequest request)
    {
        var sb = new StringBuilder(PromoApiBase).Append("/deals?pageNumber=").Append(request.Page.ToString(CultureInfo.InvariantCulture))
            .Append("&pageSize=").Append(request.PageSize.ToString(CultureInfo.InvariantCulture));
        if (request.StoreId.Length > 0) sb.Append("&storeID=").Append(Uri.EscapeDataString(request.StoreId));
        if (request.MaxPrice is decimal max) sb.Append("&upperPrice=").Append(max.ToString("0.##", CultureInfo.InvariantCulture));
        if (request.Query.Length > 0) sb.Append("&title=").Append(Uri.EscapeDataString(request.Query));
        string sortBy;
        string desc;
        switch (request.Sort)
        {
            case "price": sortBy = "Price"; desc = "0"; break;
            case "discount": sortBy = "Savings"; desc = "1"; break;
            case "recent": sortBy = "Recent"; desc = "1"; break;
            default: sortBy = "DealRating"; desc = "1"; break;
        }
        sb.Append("&sortBy=").Append(sortBy).Append("&desc=").Append(desc);
        return sb.ToString();
    }

    private static bool TryReadInt(JsonElement e, string name, out int value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var v)) return false;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value)) return true;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return true;
        return false;
    }

    private static string BuildPromoThumb(JsonElement obj)
        => TryValidatePromoThumb(Str(obj, "thumb"), out var url) ? url : "";

    private static PromoDealDto? ParsePromoDeal(JsonElement deal, Dictionary<string, string> stores)
    {
        if (deal.ValueKind != JsonValueKind.Object) return null;
        var storeId = Str(deal, "storeID");
        if (storeId.Length == 0 || !stores.TryGetValue(storeId, out var storeName)) return null;
        if (PriceFilters.IsResellerStore(storeName)) return null;
        if (!TryDecimal(deal, "salePrice", out var price) || price < 0) return null;
        if (!TryDecimal(deal, "normalPrice", out var regular) || regular < 0) regular = price;
        double savings = 0;
        if (TryDecimal(deal, "savings", out var sav)) savings = (double)sav;
        int discount = (int)Math.Round(Math.Clamp(savings, 0, 100), MidpointRounding.AwayFromZero);
        if (discount == 0 && regular > price && regular > 0)
            discount = (int)Math.Round((double)((regular - price) / regular) * 100, MidpointRounding.AwayFromZero);
        var gameId = Str(deal, "gameID").Trim();
        if (!IsSafePromoGameId(gameId)) return null;
        var title = Str(deal, "title").Trim();
        if (title.Length == 0) title = Str(deal, "internalName").Trim();
        if (title.Length == 0) return null;
        var dealId = Str(deal, "dealID");
        int? steamId = null;
        if (TryDecimal(deal, "steamAppID", out var steamVal) && steamVal > 0 && steamVal <= int.MaxValue) steamId = (int)steamVal;
        decimal? rating = null;
        if (TryDecimal(deal, "dealRating", out var ratingVal)) rating = Math.Clamp(ratingVal, 0, 10);
        return new PromoDealDto
        {
            GameId = gameId,
            Title = title,
            SteamAppId = steamId,
            StoreId = storeId,
            Store = storeName,
            Price = price,
            RegularPrice = regular,
            Currency = "USD",
            DiscountPercent = Math.Clamp(discount, 0, 100),
            Rating = rating,
            Thumb = BuildPromoThumb(deal),
            Url = PriceLinks.BuildCheapSharkRedirect(dealId)
        };
    }

    /// <summary>Offres du moment et recherche par titre (CheapShark /deals, sans cle, prix en USD).</summary>
    public async Task<PromoCatalogResultDto> GetPromotionsAsync(AppSettings settings, PromoCatalogRequest? request, CancellationToken ct = default)
    {
        if (!settings.PriceEnabled) return BasePromoCatalog("disabled", "Prix et promotions désactivés");
        var req = NormalizePromoRequest(request);
        var cacheKey = PromoCacheKey(req);
        if (TryReadPromoCache(cacheKey, out var cached) && cached.Catalog != null)
        {
            var hit = cached.Catalog;
            hit.FromCache = true;
            return hit;
        }
        try
        {
            var storesMap = await GetCheapSharkStoresAsync(ct).ConfigureAwait(false);
            var stores = storesMap.Select(kv => new PromoStoreDto { Id = kv.Key, Name = kv.Value })
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
            if (req.StoreId.Length > 0 && !storesMap.ContainsKey(req.StoreId))
            {
                var empty = BasePromoCatalog("ok");
                empty.Stores = stores;
                empty.Page = req.Page;
                empty.PageSize = req.PageSize;
                empty.FetchedAtUtc = Env.UtcNow().ToString("o");
                return empty;
            }
            var url = BuildPromoDealsUrl(req);
            int totalPages = -1;
            using var doc = await GetJsonAsync("cheapshark", url, null, ct, onResponse: resp =>
            {
                if (resp.Headers.TryGetValues("X-Total-Page-Count", out var values))
                {
                    var raw = values.FirstOrDefault();
                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0) totalPages = parsed;
                }
            }).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("Reponse /deals invalide.");
            var deals = new List<PromoDealDto>();
            int rawCount = 0;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                rawCount++;
                var deal = ParsePromoDeal(el, storesMap);
                if (deal == null) continue;
                if (req.MaxPrice is decimal maxPrice && deal.Price > maxPrice) continue;
                if (deal.DiscountPercent < req.MinDiscount) continue;
                if ((deal.Rating ?? 0m) < req.MinRating) continue;
                deals.Add(deal);
            }
            var result = BasePromoCatalog("ok");
            result.Stores = stores;
            result.Deals = deals;
            result.Page = req.Page;
            result.PageSize = req.PageSize;
            if (totalPages >= 0)
            {
                result.TotalPages = totalPages;
                result.HasMore = req.Page + 1 < totalPages;
            }
            else
            {
                result.HasMore = rawCount >= req.PageSize;
                result.TotalPages = result.HasMore ? req.Page + 2 : req.Page + 1;
            }
            result.FetchedAtUtc = Env.UtcNow().ToString("o");
            WritePromoCache(cacheKey, result, null);
            return result;
        }
        catch (PriceUnavailableException)
        {
            var unavailable = BasePromoCatalog("unavailable", "Prix indisponible pour le moment");
            unavailable.FetchedAtUtc = Env.UtcNow().ToString("o");
            return unavailable;
        }
        catch (PriceHttpException ex)
        {
            AppPaths.Log("Promotions CheapShark : HTTP " + ex.Status + ".");
            var unavailable = BasePromoCatalog("unavailable", "Prix indisponible pour le moment");
            unavailable.FetchedAtUtc = Env.UtcNow().ToString("o");
            return unavailable;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            var unavailable = BasePromoCatalog("unavailable", "Prix indisponible pour le moment");
            unavailable.FetchedAtUtc = Env.UtcNow().ToString("o");
            return unavailable;
        }
        catch (HttpRequestException)
        {
            var unavailable = BasePromoCatalog("unavailable", "Prix indisponible pour le moment");
            unavailable.FetchedAtUtc = Env.UtcNow().ToString("o");
            return unavailable;
        }
        catch (JsonException)
        {
            AppPaths.Log("Promotions CheapShark : reponse JSON invalide.");
            var unavailable = BasePromoCatalog("unavailable", "Prix indisponible pour le moment");
            unavailable.FetchedAtUtc = Env.UtcNow().ToString("o");
            return unavailable;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppPaths.Log("Promotions CheapShark : " + ex.GetType().Name + ".");
            var unavailable = BasePromoCatalog("unavailable", "Prix indisponible pour le moment");
            unavailable.FetchedAtUtc = Env.UtcNow().ToString("o");
            return unavailable;
        }
    }

    private async Task<PromoGameDetailDto> FetchPromoGameCoreAsync(string gameId, CancellationToken ct)
    {
        var stores = await GetCheapSharkStoresAsync(ct).ConfigureAwait(false);
        using var doc = await GetJsonAsync("cheapshark", PromoApiBase + "/games?id=" + Uri.EscapeDataString(gameId), null, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Fiche de jeu invalide.");
        var title = "";
        int? steamId = null;
        var thumb = "";
        if (root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            title = Str(info, "title").Trim();
            if (TryDecimal(info, "steamAppID", out var sv) && sv > 0 && sv <= int.MaxValue) steamId = (int)sv;
            thumb = BuildPromoThumb(info);
        }
        if (title.Length == 0) title = Str(root, "title").Trim();
        if (thumb.Length == 0) thumb = BuildPromoThumb(root);
        decimal? historical = null;
        if (root.TryGetProperty("cheapestPriceEver", out var cheapEver) && cheapEver.ValueKind == JsonValueKind.Object
            && TryDecimal(cheapEver, "price", out var cheapVal) && cheapVal > 0)
            historical = cheapVal;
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
                if (!TryDecimal(deal, "normalPrice", out var regular) || regular < 0) regular = price;
                double savings = 0;
                if (TryDecimal(deal, "savings", out var sav)) savings = (double)sav;
                int discount = (int)Math.Round(Math.Clamp(savings, 0, 100), MidpointRounding.AwayFromZero);
                if (discount == 0 && regular > price && regular > 0)
                    discount = (int)Math.Round((double)((regular - price) / regular) * 100, MidpointRounding.AwayFromZero);
                var dealId = Str(deal, "dealID");
                offers.Add(new PriceOfferDto
                {
                    Store = storeName,
                    Price = price,
                    RegularPrice = regular,
                    Currency = "USD",
                    DiscountPercent = Math.Clamp(discount, 0, 100),
                    Url = PriceLinks.BuildCheapSharkRedirect(dealId)
                });
            }
        }
        offers = SortOffers(offers);
        if (offers.Count == 0)
        {
            var none = BasePromoGame("no_offer", "Aucune offre disponible", gameId);
            none.Title = title;
            none.SteamAppId = steamId;
            none.Thumb = thumb;
            if (historical != null)
            {
                none.HistoricalLow = historical;
                none.HistoricalLowCurrency = "USD";
            }
            return none;
        }
        var result = BasePromoGame("ok", "", gameId);
        result.Title = title;
        result.SteamAppId = steamId;
        result.Thumb = thumb;
        result.Currency = offers[0].Currency;
        result.Offers = offers;
        if (historical != null)
        {
            result.HistoricalLow = historical;
            result.HistoricalLowCurrency = "USD";
        }
        return result;
    }

    /// <summary>Fiche d'offre d'un jeu : toutes les boutiques triees par prix, plus bas historique si fourni.</summary>
    public async Task<PromoGameDetailDto> GetPromotionGameAsync(AppSettings settings, string? gameId, CancellationToken ct = default)
    {
        if (!settings.PriceEnabled) return BasePromoGame("disabled", "Prix et promotions désactivés", (gameId ?? "").Trim());
        var id = (gameId ?? "").Trim();
        if (!IsSafePromoGameId(id))
        {
            var invalid = BasePromoGame("not_found", "Jeu non trouvé", id);
            invalid.FetchedAtUtc = Env.UtcNow().ToString("o");
            return invalid;
        }
        var cacheKey = "promo-game|" + id;
        if (TryReadPromoCache(cacheKey, out var cached) && cached.Game != null)
        {
            var hit = cached.Game;
            hit.FromCache = true;
            return hit;
        }
        PromoGameDetailDto result;
        try
        {
            result = await FetchPromoGameCoreAsync(id, ct).ConfigureAwait(false);
        }
        catch (PriceUnavailableException)
        {
            result = BasePromoGame("unavailable", "Prix indisponible pour le moment", id);
        }
        catch (PriceHttpException ex) when (ex.Status == 404)
        {
            result = BasePromoGame("not_found", "Jeu non trouvé", id);
        }
        catch (PriceHttpException ex)
        {
            AppPaths.Log("Promotions CheapShark : HTTP " + ex.Status + ".");
            result = BasePromoGame("unavailable", "Prix indisponible pour le moment", id);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            result = BasePromoGame("unavailable", "Prix indisponible pour le moment", id);
        }
        catch (HttpRequestException)
        {
            result = BasePromoGame("unavailable", "Prix indisponible pour le moment", id);
        }
        catch (JsonException)
        {
            AppPaths.Log("Promotions CheapShark : reponse JSON invalide.");
            result = BasePromoGame("unavailable", "Prix indisponible pour le moment", id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppPaths.Log("Promotions CheapShark : " + ex.GetType().Name + ".");
            result = BasePromoGame("unavailable", "Prix indisponible pour le moment", id);
        }
        result.FetchedAtUtc = Env.UtcNow().ToString("o");
        if (result.Status is "ok" or "no_offer" or "not_found")
            WritePromoCache(cacheKey, null, result);
        return result;
    }

    // -----------------------------------------------------------------------
    // Liste de suivi (fichier separe du dossier de donnees, verification 6 h)
    // -----------------------------------------------------------------------

    private static PriceWatchStateDto BuildWatchState(PriceWatchFile file, string status = "ok", string message = "") => new()
    {
        Status = status,
        Message = message,
        Items = file.Items,
        BadgeCount = file.Items.Count(i => i.BelowTarget),
        LastCheckUtc = file.LastCheckUtc?.ToString("o") ?? ""
    };

    private PriceWatchStateDto WatchDisabledState()
    {
        var file = PriceWatchlistStore.Read(f => f);
        var state = BuildWatchState(file, "disabled", "Prix et promotions désactivés");
        state.BadgeCount = 0;
        return state;
    }

    public PriceWatchStateDto AddWatchItem(AppSettings settings, string? gameId, string? title, int? steamAppId, string? thumb, decimal? targetPrice)
    {
        if (!settings.PriceEnabled) return WatchDisabledState();
        var id = (gameId ?? "").Trim();
        if (!IsSafePromoGameId(id)) throw new InvalidOperationException("Identifiant de jeu invalide.");
        var cleanTitle = new string((title ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleanTitle.Length == 0) throw new InvalidOperationException("Titre de jeu manquant.");
        if (cleanTitle.Length > 200) cleanTitle = cleanTitle[..200];
        if (targetPrice is decimal tp && (tp < 0 || tp > 100000)) throw new InvalidOperationException("Prix cible invalide.");
        if (steamAppId is int sid && sid <= 0) steamAppId = null;
        var cleanThumb = TryValidatePromoThumb(thumb, out var thumbs) ? thumbs : "";
        bool existed = false;
        var saved = PriceWatchlistStore.Update(file =>
        {
            var idx = file.Items.FindIndex(x => x.GameId.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                existed = true;
                var item = file.Items[idx];
                item.Title = cleanTitle;
                if (steamAppId.HasValue) item.SteamAppId = steamAppId;
                if (cleanThumb.Length > 0) item.Thumb = cleanThumb;
                item.TargetPrice = targetPrice;
                item.BelowTarget = item.TargetPrice.HasValue && item.LastPrice.HasValue && item.LastPrice.Value <= item.TargetPrice.Value;
            }
            else
            {
                if (file.Items.Count >= PriceWatchlistStore.MaxItems)
                    throw new InvalidOperationException("Liste de suivi pleine (100 jeux maximum).");
                file.Items.Add(new PriceWatchItemDto
                {
                    GameId = id,
                    Title = cleanTitle,
                    SteamAppId = steamAppId,
                    Thumb = cleanThumb,
                    TargetPrice = targetPrice,
                    BelowTarget = false,
                    AddedAtUtc = Env.UtcNow()
                });
            }
            return file;
        });
        var state = BuildWatchState(saved);
        state.Message = existed ? "Prix cible mis à jour." : "Jeu ajouté à la liste de suivi.";
        return state;
    }

    public PriceWatchStateDto RemoveWatchItem(AppSettings settings, string? gameId)
    {
        if (!settings.PriceEnabled) return WatchDisabledState();
        var id = (gameId ?? "").Trim();
        bool removed = false;
        var saved = PriceWatchlistStore.Update(file =>
        {
            removed = file.Items.RemoveAll(x => x.GameId.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            return file;
        });
        var state = BuildWatchState(saved);
        state.Message = removed ? "Jeu retiré de la liste de suivi." : "Jeu absent de la liste de suivi.";
        return state;
    }

    /// <summary>Verification au demarrage / a l'ouverture de la page : au plus une fois par 6 h, lots limites.</summary>
    public async Task<PriceWatchStateDto> CheckWatchlistAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (!settings.PriceEnabled) return WatchDisabledState();
        await _watchGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var snapshot = PriceWatchlistStore.Read(f => f);
            var now = Env.UtcNow();
            var state = BuildWatchState(snapshot);
            if (snapshot.LastCheckUtc is DateTime last)
            {
                var age = now - last;
                if (age >= TimeSpan.Zero && age < WatchCheckInterval) return state;
            }
            var batch = snapshot.Items
                .OrderBy(i => i.LastCheckedUtc ?? DateTime.MinValue)
                .ThenBy(i => i.AddedAtUtc ?? DateTime.MinValue)
                .Take(WatchBatchLimit).ToList();
            var updates = new Dictionary<string, PromoGameDetailDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in batch)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var detail = await FetchPromoGameCoreAsync(item.GameId, ct).ConfigureAwait(false);
                    if (detail.Status is "ok" or "no_offer")
                    {
                        updates[item.GameId] = detail;
                        WritePromoCache("promo-game|" + item.GameId, null, detail);
                    }
                }
                catch (PriceUnavailableException)
                {
                    break;
                }
                catch (PriceHttpException ex) when (ex.Status == 404)
                {
                    updates[item.GameId] = BasePromoGame("not_found", "Jeu non trouvé", item.GameId);
                }
                catch (PriceHttpException ex)
                {
                    AppPaths.Log("Suivi des prix : HTTP " + ex.Status + ".");
                    break;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    break;
                }
                catch (HttpRequestException)
                {
                    break;
                }
                catch (JsonException)
                {
                    AppPaths.Log("Suivi des prix : reponse JSON invalide.");
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    AppPaths.Log("Suivi des prix : " + ex.GetType().Name + ".");
                    break;
                }
            }
            var saved = PriceWatchlistStore.Update(file =>
            {
                foreach (var pair in updates)
                {
                    var item = file.Items.FirstOrDefault(x => x.GameId.Equals(pair.Key, StringComparison.OrdinalIgnoreCase));
                    if (item == null) continue;
                    var detail = pair.Value;
                    if (detail.Status == "ok" && detail.Offers.Count > 0)
                    {
                        var best = detail.Offers[0];
                        item.LastPrice = best.Price;
                        item.RegularPrice = best.RegularPrice;
                        item.DiscountPercent = best.DiscountPercent;
                        item.Store = best.Store;
                        if (string.IsNullOrEmpty(item.Thumb) && detail.Thumb.Length > 0) item.Thumb = detail.Thumb;
                    }
                    else
                    {
                        item.LastPrice = null;
                        item.RegularPrice = null;
                        item.DiscountPercent = null;
                        item.Store = "";
                    }
                    if ((item.SteamAppId is null || item.SteamAppId <= 0) && detail.SteamAppId is int ds && ds > 0) item.SteamAppId = ds;
                    if (string.IsNullOrEmpty(item.Title) && detail.Title.Length > 0) item.Title = detail.Title;
                    item.LastCheckedUtc = now;
                    item.BelowTarget = item.TargetPrice.HasValue && item.LastPrice.HasValue && item.LastPrice.Value <= item.TargetPrice.Value;
                }
                file.LastCheckUtc = now;
                return file;
            });
            state = BuildWatchState(saved);
            state.CheckedNow = true;
            state.CheckedCount = updates.Count;
            return state;
        }
        finally
        {
            _watchGate.Release();
        }
    }
}
