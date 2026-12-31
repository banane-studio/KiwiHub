namespace KiwiHub;

public enum WebUrlKind
{
    Blocked,
    Allowed,
    External,
    Nxm
}

/// <summary>
/// Politique d'URL du module Web. Aucune raison retournee ne contient l'URL brute
/// (les liens nxm:// peuvent contenir une cle et ne doivent jamais etre logges).
/// </summary>
public static class ModuleWebPolicy
{
    private static readonly string[] AllowedRootDomains =
    {
        "nexusmods.com",
        "thunderstore.io",
        "modrinth.com",
        "curseforge.com"
    };

    public static IReadOnlyList<string> AllowedDomains => AllowedRootDomains;

    /// <summary>Complete une saisie sans schema (ex. nexusmods.com) en https://, sans toucher aux schemas explicites.</summary>
    public static string? NormalizeInput(string? raw)
    {
        var value = (raw ?? "").Trim();
        if (value.Length == 0) return null;
        if (value.Contains("://", StringComparison.Ordinal)) return value;
        var colon = value.IndexOf(':');
        var slash = value.IndexOf('/');
        if (colon > 0 && (slash < 0 || colon < slash)) return value; // schema explicite (nxm:, javascript:, file:...) : laisse la politique decider
        return "https://" + value;
    }

    public static bool IsAllowed(string? raw) => Classify(raw, out _, out _) == WebUrlKind.Allowed;

    public static bool IsAllowedHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.Trim().ToLowerInvariant();
        foreach (var root in AllowedRootDomains)
        {
            if (h.Equals(root, StringComparison.Ordinal)) return true;
            if (h.EndsWith("." + root, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    public static WebUrlKind Classify(string? raw, out Uri? uri, out string reason)
    {
        uri = null;
        reason = "";
        if (string.IsNullOrWhiteSpace(raw)) { reason = "URL vide"; return WebUrlKind.Blocked; }
        var value = raw.Trim();
        if (value.Length > 4096) { reason = "URL trop longue"; return WebUrlKind.Blocked; }
        if (HasControlOrSpace(value) || value.Contains('\\')) { reason = "URL invalide"; return WebUrlKind.Blocked; }

        var colon = value.IndexOf(':');
        if (colon <= 0) { reason = "schema absent"; return WebUrlKind.Blocked; }
        var scheme = value[..colon].ToLowerInvariant();

        if (scheme == "nxm")
        {
            if (!value.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase) || value.Length <= "nxm://".Length)
            {
                reason = "lien nxm invalide";
                return WebUrlKind.Blocked;
            }
            return WebUrlKind.Nxm;
        }

        if (scheme != "http" && scheme != "https") { reason = "schema non autorise"; return WebUrlKind.Blocked; }
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed)) { reason = "URL invalide"; return WebUrlKind.Blocked; }
        if (!string.IsNullOrEmpty(parsed.UserInfo) || AuthorityHasUserInfo(value)) { reason = "identifiants refuses"; return WebUrlKind.Blocked; }
        if (parsed.HostNameType != UriHostNameType.Dns) { reason = "adresse IP ou hote refuse"; return WebUrlKind.Blocked; }
        if (string.IsNullOrWhiteSpace(parsed.Host) || parsed.Host.EndsWith(".", StringComparison.Ordinal)) { reason = "domaine invalide"; return WebUrlKind.Blocked; }

        var host = parsed.Host.ToLowerInvariant();
        if (host.Length > 253 || !IsPlainHost(host)) { reason = "domaine invalide"; return WebUrlKind.Blocked; }
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith(".local", StringComparison.Ordinal) || host.EndsWith(".internal", StringComparison.Ordinal) || !host.Contains('.'))
        {
            reason = "domaine local refuse";
            return WebUrlKind.Blocked;
        }
        if (!IsAllowedHost(host) && LooksLikeIpOrNumericHost(host)) { reason = "adresse IP ou hote refuse"; return WebUrlKind.Blocked; }

        if (scheme == "https")
        {
            if (!parsed.IsDefaultPort) { reason = "port refuse"; return WebUrlKind.Blocked; }
            if (IsAllowedHost(host)) { uri = parsed; return WebUrlKind.Allowed; }
            uri = parsed;
            reason = "domaine hors liste blanche";
            return WebUrlKind.External;
        }

        // http n'est jamais charge dans le navigateur integre ; le reste passe par OpenUrl.
        if (!parsed.IsDefaultPort) { reason = "port refuse"; return WebUrlKind.Blocked; }
        uri = parsed;
        reason = "http hors navigateur integre";
        return WebUrlKind.External;
    }

    private static bool HasControlOrSpace(string value)
    {
        foreach (var c in value)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c)) return true;
        }
        return false;
    }

    private static bool AuthorityHasUserInfo(string value)
    {
        var idx = value.IndexOf("://", StringComparison.Ordinal);
        if (idx < 0) return true;
        var start = idx + 3;
        var end = value.IndexOfAny(new[] { '/', '?', '#' }, start);
        var authority = end < 0 ? value[start..] : value[start..end];
        if (authority.Contains('@')) return true;
        // Rejette aussi tout identifiant dans l'hote (ex. https://user@nexusmods.com).
        return false;
    }

    private static bool IsPlainHost(string host)
    {
        if (host.Length == 0) return false;
        var labels = host.Split('.');
        if (labels.Length < 2) return false;
        foreach (var label in labels)
        {
            if (label.Length == 0 || label.Length > 63) return false;
            if (label[0] == '-' || label[^1] == '-') return false;
            foreach (var c in label)
            {
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) return false;
            }
        }
        // TLD entierement numerique = adresse IP/quirk (ex. 127.0.0.1 ou 2130706433).
        var last = labels[^1];
        bool allDigits = last.All(c => c >= '0' && c <= '9');
        return !allDigits;
    }

    private static bool LooksLikeIpOrNumericHost(string host)
    {
        // Deja couvert par IsPlainHost (TLD numerique), garde une ceinture de securite.
        return host.Split('.').All(l => l.Length > 0 && l.All(c => c >= '0' && c <= '9'));
    }
}
