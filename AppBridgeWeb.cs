using System.Text.Json;

namespace KiwiHub;

public sealed class WebRecentItemDto
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Domain { get; set; } = "";
}

public sealed class WebStateDto
{
    public bool Enabled { get; set; } = true;
    public bool Created { get; set; }
    public bool Visible { get; set; }
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public bool CanGoBack { get; set; }
    public bool CanGoForward { get; set; }
    public bool Loading { get; set; }
    public string Error { get; set; } = "";
    public int BlockedRequests { get; set; }
    public List<WebRecentItemDto> Recent { get; set; } = new();
}

public sealed class WebPrefsDto
{
    public string TrackingLevel { get; set; } = WebPrivacy.DefaultLevel;
    public bool AdBlockEnabled { get; set; } = true;
    public bool KeepWebPageInBackground { get; set; } = true;
    public List<string> FavoriteGames { get; set; } = new();
}

/// <summary>
/// Commandes du cadre de modules et du module Web. Toute URL nxm:// est transmise
/// telle quelle au flux existant (QueueNexusNxm) sans etre loggee ni exposee a l'UI.
/// </summary>
public sealed partial class AppBridge
{
    public bool IsModuleEnabled(string id) => ModuleRegistry.IsEnabled(_settings, id);

    private void EnsureWebModuleEnabled()
    {
        if (!ModuleRegistry.IsEnabled(_settings, ModuleRegistry.WebId))
            throw new InvalidOperationException("Module Web desactive.");
    }

    private object ModulesList() => new ModuleListDto { Modules = BuildModules() };

    private List<ModuleInfoDto> BuildModules() => ModuleRegistry.All.Select(m => new ModuleInfoDto
    {
        Id = m.Id,
        Name = m.Name,
        Version = m.Version,
        Description = m.Description,
        Permissions = m.Permissions.ToList(),
        Entry = m.Entry,
        Menu = m.Menu == null ? null : new ModuleMenuDto { Id = m.Menu.Id, Label = m.Menu.Label, Icon = m.Menu.Icon, Order = m.Menu.Order },
        BuiltIn = true,
        Enabled = ModuleRegistry.IsEnabled(_settings, m.Id)
    }).ToList();

    private AppStateDto SetModuleEnabled(JsonElement a)
    {
        var id = ArgStr(a, "id").Trim();
        var desc = ModuleRegistry.Find(id) ?? throw new InvalidOperationException("Module inconnu.");
        if (!TryArgBool(a, "enabled", out var enabled)) throw new InvalidOperationException("Parametre enabled manquant.");
        ModuleRegistry.SetEnabled(_settings, desc.Id, enabled);
        if (!enabled && desc.Id.Equals(ModuleRegistry.WebId, StringComparison.OrdinalIgnoreCase))
            _host.WebDisable();
        Save();
        return BuildState();
    }

    private static bool TryArgBool(JsonElement a, string name, out bool value)
    {
        value = false;
        if (!a.TryGetProperty(name, out var el)) return false;
        if (el.ValueKind == JsonValueKind.True) { value = true; return true; }
        if (el.ValueKind == JsonValueKind.False) { value = false; return true; }
        return false;
    }

    private WebStateDto DisabledWebState() => new()
    {
        Enabled = false,
        Created = false,
        Visible = false,
        Url = "",
        Title = "",
        CanGoBack = false,
        CanGoForward = false,
        Loading = false,
        Error = ""
    };

    private WebStateDto SanitizeWebState(WebStateDto? state)
    {
        var enabled = ModuleRegistry.IsEnabled(_settings, ModuleRegistry.WebId);
        if (state == null) return enabled ? new WebStateDto { Enabled = true } : DisabledWebState();
        var safeUrl = "";
        if (enabled && !string.IsNullOrWhiteSpace(state.Url) && ModuleWebPolicy.IsAllowed(state.Url)) safeUrl = state.Url.Trim();
        var recent = new List<WebRecentItemDto>();
        if (enabled && state.Recent != null)
        {
            foreach (var item in state.Recent)
            {
                if (recent.Count >= 20) break;
                if (item == null || string.IsNullOrWhiteSpace(item.Url) || !ModuleWebPolicy.IsAllowed(item.Url)) continue;
                if (!Uri.TryCreate(item.Url.Trim(), UriKind.Absolute, out var u)) continue;
                if (recent.Any(r => r.Url.Equals(u.AbsoluteUri, StringComparison.OrdinalIgnoreCase))) continue;
                recent.Add(new WebRecentItemDto
                {
                    Url = u.AbsoluteUri,
                    Title = CleanText(item.Title, 160),
                    Domain = u.Host
                });
            }
        }
        return new WebStateDto
        {
            Enabled = enabled,
            Created = enabled && state.Created,
            Visible = enabled && state.Created && state.Visible,
            Url = safeUrl,
            Title = CleanText(state.Title, 160),
            CanGoBack = enabled && state.CanGoBack,
            CanGoForward = enabled && state.CanGoForward,
            Loading = enabled && state.Loading,
            Error = enabled ? CleanText(state.Error, 200) : "",
            BlockedRequests = enabled ? Math.Max(0, state.BlockedRequests) : 0,
            Recent = recent
        };
    }

    public WebPrefsDto BuildWebPrefs() => new()
    {
        TrackingLevel = WebPrivacy.NormalizeLevel(_settings.WebTrackingLevel),
        AdBlockEnabled = _settings.WebAdBlockEnabled,
        KeepWebPageInBackground = _settings.KeepWebPageInBackground,
        FavoriteGames = WebPrivacy.NormalizeFavoriteKeys(_settings.WebFavoriteGames, _settings.Games.Select(g => g.Key))
    };

    /// <summary>Preferences de confidentialite courantes, lues par l'hote a la creation/rechargement du WebView2.</summary>
    public WebPrefsDto CurrentWebPrefs() => BuildWebPrefs();

    private AppStateDto WebSetFavoriteGameCommand(JsonElement a)
    {
        var key = ArgStr(a, "key").Trim();
        var game = _settings.Games.FirstOrDefault(g => g.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Jeu inconnu.");
        if (!TryArgBool(a, "favorite", out var favorite)) throw new InvalidOperationException("Parametre favorite manquant.");
        var list = WebPrivacy.NormalizeFavoriteKeys(_settings.WebFavoriteGames, _settings.Games.Select(g => g.Key));
        list.RemoveAll(k => k.Equals(game.Key, StringComparison.OrdinalIgnoreCase));
        if (favorite) list.Add(game.Key);
        _settings.WebFavoriteGames = WebPrivacy.NormalizeFavoriteKeys(list, _settings.Games.Select(g => g.Key));
        Save();
        return BuildState();
    }

    private AppStateDto SaveWebPrivacyCommand(JsonElement a)
    {
        if (!WebPrivacy.TryNormalizeLevel(ArgStr(a, "trackingLevel"), out var level))
            throw new InvalidOperationException("Niveau de protection contre les traqueurs invalide.");
        if (!TryArgBool(a, "adBlockEnabled", out var adBlockEnabled))
            throw new InvalidOperationException("Parametre adBlockEnabled manquant.");
        _settings.WebTrackingLevel = level;
        _settings.WebAdBlockEnabled = adBlockEnabled;
        bool keep = _settings.KeepWebPageInBackground;
        if (a.TryGetProperty("keepWebPageInBackground", out var keepEl))
        {
            if (keepEl.ValueKind != JsonValueKind.True && keepEl.ValueKind != JsonValueKind.False)
                throw new InvalidOperationException("Parametre keepWebPageInBackground invalide.");
            keep = keepEl.GetBoolean();
            _settings.KeepWebPageInBackground = keep;
        }
        if (!keep && ModuleRegistry.IsEnabled(_settings, ModuleRegistry.WebId))
            _host.WebRelease();
        Save();
        return BuildState();
    }

    private static string CleanText(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var chars = text.Where(c => !char.IsControl(c)).ToArray();
        var s = new string(chars).Trim();
        return s.Length > max ? s[..max] : s;
    }

    public WebStateDto CurrentModuleWebState()
    {
        if (!ModuleRegistry.IsEnabled(_settings, ModuleRegistry.WebId)) return DisabledWebState();
        try { return SanitizeWebState(_host.WebGetState()); }
        catch { return new WebStateDto { Enabled = true, Error = "Etat du navigateur indisponible." }; }
    }

    /// <summary>Appele par l'hote a chaque changement d'etat du navigateur du module Web.</summary>
    public void NotifyWebState(WebStateDto state)
    {
        var safe = SanitizeWebState(state);
        Event("webState", safe);
    }

    /// <summary>
    /// Route une navigation issue du navigateur du module (redirection, popup, schema externe).
    /// Retourne "allowed", "external", "nxm" ou "blocked". Ne logge jamais l'URL nxm.
    /// </summary>
    public string RouteModuleWebUri(string? raw)
    {
        var kind = ModuleWebPolicy.Classify(raw, out var uri, out _);
        switch (kind)
        {
            case WebUrlKind.Nxm:
                if (!ModuleRegistry.IsEnabled(_settings, ModuleRegistry.WebId)) return "blocked";
                QueueNexusNxm(raw ?? "");
                return "nxm";
            case WebUrlKind.External:
                OpenWebExternal(uri);
                return "external";
            case WebUrlKind.Allowed:
                return "allowed";
            default:
                AppPaths.Log("Navigation module Web refusee par la politique d'URL.");
                return "blocked";
        }
    }

    private void OpenWebExternal(Uri? uri)
    {
        if (uri == null) return;
        if (ModuleWebPolicy.Classify(uri.AbsoluteUri, out _, out _) != WebUrlKind.External) return;
        if (!BridgeSecurity.TryGetSafeHttpUri(uri.AbsoluteUri, out var safe, out _)) return;
        _host.OpenUrl(safe!.AbsoluteUri);
    }

    private WebStateDto WebStateCommand()
    {
        EnsureWebModuleEnabled();
        return CurrentModuleWebState();
    }

    private async Task<WebStateDto> WebOpenCommand(string? raw, bool normalizeInput)
    {
        EnsureWebModuleEnabled();
        var input = normalizeInput ? (ModuleWebPolicy.NormalizeInput(raw) ?? "") : (raw ?? "").Trim();
        var kind = ModuleWebPolicy.Classify(input, out var uri, out _);
        switch (kind)
        {
            case WebUrlKind.Nxm:
                // Transmission brute au flux nxm:// existant, sans navigation ni journalisation.
                QueueNexusNxm(input);
                return CurrentModuleWebState();
            case WebUrlKind.External:
                OpenWebExternal(uri);
                return CurrentModuleWebState();
            case WebUrlKind.Allowed:
            {
                var state = await _host.WebOpenAsync(uri!.AbsoluteUri);
                var safe = SanitizeWebState(state);
                Event("webState", safe);
                return safe;
            }
            default:
                throw new InvalidOperationException("URL refusee par la politique du module Web.");
        }
    }

    private WebStateDto WebBackCommand()
    {
        EnsureWebModuleEnabled();
        var state = SanitizeWebState(_host.WebBack());
        Event("webState", state);
        return state;
    }

    private WebStateDto WebForwardCommand()
    {
        EnsureWebModuleEnabled();
        var state = SanitizeWebState(_host.WebForward());
        Event("webState", state);
        return state;
    }

    private WebStateDto WebReloadCommand()
    {
        EnsureWebModuleEnabled();
        var state = SanitizeWebState(_host.WebReload());
        Event("webState", state);
        return state;
    }

    private WebStateDto WebHideCommand()
    {
        if (!ModuleRegistry.IsEnabled(_settings, ModuleRegistry.WebId)) return DisabledWebState();
        if (!_settings.KeepWebPageInBackground)
        {
            _host.WebRelease();
            var released = CurrentModuleWebState();
            Event("webState", released);
            return released;
        }
        var state = SanitizeWebState(_host.WebHide());
        Event("webState", state);
        return state;
    }

    private WebStateDto WebShowCommand()
    {
        EnsureWebModuleEnabled();
        var state = SanitizeWebState(_host.WebShow());
        Event("webState", state);
        return state;
    }

    private WebStateDto WebGoHomeCommand()
    {
        EnsureWebModuleEnabled();
        var state = SanitizeWebState(_host.WebGoHome());
        Event("webState", state);
        return state;
    }

    private SimpleResultDto WebSetBoundsCommand(JsonElement a)
    {
        if (!ModuleRegistry.IsEnabled(_settings, ModuleRegistry.WebId)) return new SimpleResultDto();
        static double Num(JsonElement el, string name)
        {
            return el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : 0;
        }
        _host.WebSetBounds(Num(a, "x"), Num(a, "y"), Num(a, "width"), Num(a, "height"), Num(a, "scale"));
        return new SimpleResultDto();
    }

    private async Task<object> DispatchWebAsync(string cmd, JsonElement a)
    {
        switch (cmd)
        {
            case "modulesList":
                return ModulesList();

            case "setModuleEnabled":
                return SetModuleEnabled(a);

            case "webState":
                return WebStateCommand();

            case "webOpen":
                return await WebOpenCommand(ArgStr(a, "url"), false);

            case "webNavigate":
                return await WebOpenCommand(ArgStr(a, "url"), true);

            case "webBack":
                return WebBackCommand();

            case "webForward":
                return WebForwardCommand();

            case "webReload":
                return WebReloadCommand();

            case "webHide":
                return WebHideCommand();

            case "webShow":
                return WebShowCommand();

            case "webGoHome":
                return WebGoHomeCommand();

            case "webSetBounds":
                return WebSetBoundsCommand(a);

            case "webPrefs":
                return BuildWebPrefs();

            case "webSetFavoriteGame":
                return WebSetFavoriteGameCommand(a);

            case "saveWebPrivacy":
                return SaveWebPrivacyCommand(a);
        }
        throw new InvalidOperationException("Commande web inconnue.");
    }

    private static bool IsWebCommand(string cmd) => cmd is
        "modulesList" or "setModuleEnabled" or
        "webState" or "webOpen" or "webNavigate" or "webBack" or "webForward" or "webReload" or "webHide" or "webShow" or "webGoHome" or "webSetBounds" or
        "webPrefs" or "webSetFavoriteGame" or "saveWebPrivacy";
}
