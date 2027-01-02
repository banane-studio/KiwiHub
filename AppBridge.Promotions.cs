using System.Globalization;
using System.Text.Json;

namespace KiwiHub;

public sealed partial class AppBridge
{
    private async Task<PromoCatalogResultDto> PromotionsCatalogCommandAsync(JsonElement a)
    {
        var request = new PromoCatalogRequest
        {
            Query = ArgStr(a, "query"),
            StoreId = ArgStr(a, "storeId"),
            MaxPrice = OptionalDecimalArg(a, "maxPrice", false),
            MinDiscount = ArgInt(a, "minDiscount"),
            MinRating = OptionalDecimalArg(a, "minRating", false) ?? 0m,
            Sort = ArgStr(a, "sort"),
            Page = ArgInt(a, "page"),
            PageSize = ArgInt(a, "pageSize", 24)
        };
        var result = await Prices.GetPromotionsAsync(_settings, request);
        if (result.Status == "ok" && result.Deals.Count > 0)
        {
            var (steamIds, titles) = BuildPromoLibrarySnapshot();
            foreach (var deal in result.Deals) deal.InLibrary = PromoMatchesLibrary(deal.SteamAppId, deal.Title, steamIds, titles);
        }
        return result;
    }

    private async Task<PromoGameDetailDto> PromotionsGameCommandAsync(JsonElement a)
    {
        var result = await Prices.GetPromotionGameAsync(_settings, ArgStr(a, "gameId"));
        if (result.Status is "ok" or "no_offer")
        {
            var (steamIds, titles) = BuildPromoLibrarySnapshot();
            result.InLibrary = PromoMatchesLibrary(result.SteamAppId, result.Title, steamIds, titles);
        }
        return result;
    }

    private async Task<PriceWatchStateDto> PromotionsWatchCheckCommandAsync() => await Prices.CheckWatchlistAsync(_settings);

    private PriceWatchStateDto PromotionsWatchAddCommand(JsonElement a)
    {
        var target = OptionalDecimalArg(a, "targetPrice", true);
        return Prices.AddWatchItem(_settings, ArgStr(a, "gameId"), ArgStr(a, "title"), ArgNullableInt(a, "steamAppId"), ArgStr(a, "thumb"), target);
    }

    private PriceWatchStateDto PromotionsWatchRemoveCommand(JsonElement a) => Prices.RemoveWatchItem(_settings, ArgStr(a, "gameId"));

    private (HashSet<int> SteamIds, HashSet<string> Titles) BuildPromoLibrarySnapshot()
    {
        var steamIds = new HashSet<int>();
        var titles = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? name, int? steamId)
        {
            if (steamId is int sid && sid > 0) steamIds.Add(sid);
            var normalized = PriceService.NormalizeTitle(name);
            if (normalized.Length > 0) titles.Add(normalized);
        }
        foreach (var game in _settings.Games) Add(game.Name, game.SteamAppId);
        try
        {
            var library = BuildLibrary(out _);
            foreach (var entry in library.Entries) Add(entry.Name, entry.SteamAppId);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Promotions : lecture bibliotheque impossible (" + ex.GetType().Name + ").");
        }
        return (steamIds, titles);
    }

    private static bool PromoMatchesLibrary(int? steamId, string? title, HashSet<int> steamIds, HashSet<string> titles)
    {
        if (steamId is int sid && sid > 0 && steamIds.Contains(sid)) return true;
        var normalized = PriceService.NormalizeTitle(title);
        return normalized.Length > 0 && titles.Contains(normalized);
    }

    private static decimal? OptionalDecimalArg(JsonElement e, string name, bool strict)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var num)) return num;
        if (v.ValueKind == JsonValueKind.String)
        {
            var raw = (v.GetString() ?? "").Trim();
            if (raw.Length == 0) return null;
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }
        if (strict) throw new InvalidOperationException("Prix cible invalide.");
        return null;
    }
}
