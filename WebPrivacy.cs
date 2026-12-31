using Microsoft.Web.WebView2.Core;

namespace KiwiHub;

/// <summary>
/// Politique de confidentialite du module Web : niveaux de protection contre les traqueurs
/// et liste courte de domaines publicitaires/traqueurs bloques par WebResourceRequested.
/// Fonctions pures, testables sans WebView2.
/// </summary>
public static class WebPrivacy
{
    public const string DefaultLevel = "balanced";
    public const int MaxFavorites = 100;

    public static readonly IReadOnlyList<string> Levels = new[] { "off", "basic", "balanced", "strict" };

    // Liste courte et maintenable, inspiree des listes publiques EasyList / uBlock Origin
    // (filtres reseau tiers) et de la documentation WebView2 sur WebResourceRequested.
    // Volontairement limitee aux regies et traqueurs connus : a completer avec prudence,
    // sans jamais bloquer les domaines essentiels ci-dessous.
    private static readonly string[] AdAndTrackerDomains =
    {
        "doubleclick.net",
        "googlesyndication.com",
        "googleadservices.com",
        "adservice.google.com",
        "google-analytics.com",
        "googletagmanager.com",
        "googletagservices.com",
        "2o7.net",
        "omtrdc.net",
        "demdex.net",
        "everesttech.net",
        "amazon-adsystem.com",
        "adsrvr.org",
        "adnxs.com",
        "rubiconproject.com",
        "pubmatic.com",
        "openx.net",
        "casalemedia.com",
        "criteo.com",
        "criteo.net",
        "taboola.com",
        "outbrain.com",
        "hotjar.com",
        "mixpanel.com",
        "segment.io",
        "segment.com",
        "amplitude.com",
        "fullstory.com",
        "mouseflow.com",
        "crazyegg.com",
        "posthog.com",
        "plausible.io",
        "matomo.cloud",
        "scorecardresearch.com",
        "quantserve.com",
        "clarity.ms",
        "nr-data.net",
        "bat.bing.com",
        "ads-twitter.com",
        "analytics.twitter.com",
        "moatads.com",
        "adsafeprotected.com",
        "doubleverify.com",
        "krxd.net"
    };

    // Toujours laisses passer : les quatre domaines de la liste blanche du module
    // (dont users.nexusmods.com et l'OAuth Nexus), et les CDN necessaires aux pages.
    private static readonly string[] EssentialDomains =
    {
        "nexusmods.com",
        "users.nexusmods.com",
        "oauth.nexusmods.com",
        "thunderstore.io",
        "modrinth.com",
        "curseforge.com",
        "challenges.cloudflare.com",
        "cdn.jsdelivr.net",
        "cdnjs.cloudflare.com",
        "fonts.googleapis.com",
        "fonts.gstatic.com"
    };

    public static IReadOnlyList<string> BlockedTrackerDomains => AdAndTrackerDomains;
    public static IReadOnlyList<string> AlwaysAllowedDomains => EssentialDomains;

    public static bool TryNormalizeLevel(string? raw, out string level)
    {
        level = (raw ?? "").Trim().ToLowerInvariant();
        if (!Levels.Contains(level, StringComparer.Ordinal))
        {
            level = "";
            return false;
        }
        return true;
    }

    public static string NormalizeLevel(string? raw) => TryNormalizeLevel(raw, out var level) ? level : DefaultLevel;

    /// <summary>Mappe le niveau stocke dans settings.json vers l'enum WebView2 (valeur par defaut : equilibree).</summary>
    public static CoreWebView2TrackingPreventionLevel ToWebViewLevel(string? raw) => NormalizeLevel(raw) switch
    {
        "off" => CoreWebView2TrackingPreventionLevel.None,
        "basic" => CoreWebView2TrackingPreventionLevel.Basic,
        "strict" => CoreWebView2TrackingPreventionLevel.Strict,
        _ => CoreWebView2TrackingPreventionLevel.Balanced
    };

    public static bool IsEssentialHost(string? host)
    {
        var h = NormalizeHost(host);
        return h.Length > 0 && EssentialDomains.Any(d => MatchesDomain(h, d));
    }

    public static bool IsTrackerHost(string? host)
    {
        var h = NormalizeHost(host);
        return h.Length > 0 && AdAndTrackerDomains.Any(d => MatchesDomain(h, d));
    }

    /// <summary>
    /// Indique si une requete http(s) doit etre bloquee par le bloqueur de publicites.
    /// Les domaines essentiels (liste blanche, connexion Nexus, CDN) ne sont jamais bloques.
    /// </summary>
    public static bool ShouldBlock(string? rawUrl, bool adBlockEnabled)
    {
        if (!adBlockEnabled || string.IsNullOrWhiteSpace(rawUrl)) return false;
        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        var host = NormalizeHost(uri.Host);
        if (host.Length == 0 || host.Length > 253) return false;
        // Adresses IP / hotes locaux : jamais concernes par la liste de domaines.
        if (!host.Contains('.')) return false;
        if (IsEssentialHost(host)) return false;
        return IsTrackerHost(host);
    }

    /// <summary>Nettoie une liste de cles de jeux favorites (ordre conserve, doublons retires).</summary>
    public static List<string> NormalizeFavoriteKeys(IEnumerable<string>? raw, IEnumerable<string>? validGameKeys = null)
    {
        var result = new List<string>();
        if (raw == null) return result;
        Dictionary<string, string>? canonical = null;
        if (validGameKeys != null)
        {
            canonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in validGameKeys)
            {
                var k = (key ?? "").Trim();
                if (k.Length > 0 && !canonical.ContainsKey(k)) canonical[k] = k;
            }
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in raw)
        {
            var key = (item ?? "").Trim();
            if (key.Length == 0 || key.Length > 120) continue;
            if (canonical != null)
            {
                if (!canonical.TryGetValue(key, out var mapped)) continue;
                key = mapped;
            }
            if (seen.Add(key)) result.Add(key);
            if (result.Count >= MaxFavorites) break;
        }
        return result;
    }

    private static string NormalizeHost(string? host)
    {
        var h = (host ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        if (h.StartsWith("www.", StringComparison.Ordinal)) return h; // le suffixe .domaine matche deja www
        return h;
    }

    private static bool MatchesDomain(string host, string domain)
    {
        return host.Equals(domain, StringComparison.Ordinal) || host.EndsWith("." + domain, StringComparison.Ordinal);
    }
}
