using System.Text;
using System.Text.Json;

namespace KiwiHub;

public sealed class NexusProtocolStatusDto
{
    public bool Registered { get; set; }
    public bool IsOurs { get; set; }
    public string Handler { get; set; } = "";
    public string Command { get; set; } = "";
}

public sealed class NexusQuotaDto
{
    public int? HourlyRemaining { get; set; }
    public int? HourlyLimit { get; set; }
    public int? DailyRemaining { get; set; }
    public int? DailyLimit { get; set; }
    public string HourlyReset { get; set; } = "";
    public string DailyReset { get; set; } = "";
    public string UpdatedAtUtc { get; set; } = "";
}

public sealed class NexusStatusDto
{
    public bool KeySet { get; set; }
    public bool KeyValid { get; set; }
    public string KeyState { get; set; } = "missing";
    public string DownloadMode { get; set; } = "unknown";
    public string Message { get; set; } = "";
    public NexusProtocolStatusDto Protocol { get; set; } = new();
    public NexusQuotaDto Quota { get; set; } = new();
}

public sealed class NexusGameDto
{
    public string Id { get; set; } = "";
    public string DomainName { get; set; } = "";
    public string Name { get; set; } = "";
    public string MatchedGameKey { get; set; } = "";
    public string MatchedGameName { get; set; } = "";
}

public sealed class NexusGamesDto
{
    public bool Ok { get; set; }
    public string Error { get; set; } = "";
    public List<NexusGameDto> Games { get; set; } = new();
}

public sealed class NexusNxmResultDto
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public string ModName { get; set; } = "";
    public string Version { get; set; } = "";
    public string GameKey { get; set; } = "";
    public string Profile { get; set; } = "";
    public AppStateDto? State { get; set; }
}

public sealed partial class AppBridge
{
    private string _nexusStatusMessage = "";
    private readonly Queue<string> _nexusNxmQueue = new();
    private bool _nexusUiReady;
    private int _nexusNxmProcessing;

    private static string NormalizeGameKeyName(string? name)
    {
        var s = (name ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private NexusStatusDto NexusStatus()
    {
        var cmd = NexusProtocolRegistry.CurrentCommand();
        var exe = Environment.ProcessPath ?? "";
        var ours = cmd.Length > 0 && exe.Length > 0 && NexusProtocolRegistry.IsOurs(cmd, exe);
        var quota = ModSources.Nexus.LastQuota;
        return new NexusStatusDto
        {
            KeySet = NexusKeyStore.HasKey,
            KeyValid = _nexusKeyState == "valid",
            KeyState = _nexusKeyState,
            DownloadMode = _nexusDownloadMode,
            Message = _nexusStatusMessage,
            Protocol = new NexusProtocolStatusDto
            {
                Registered = cmd.Length > 0,
                IsOurs = ours,
                Handler = NexusProtocolRegistry.DescribeHandler(cmd),
                Command = cmd.Length > 0 ? "(commande enregistrée)" : ""
            },
            Quota = new NexusQuotaDto
            {
                HourlyRemaining = quota.HourlyRemaining,
                HourlyLimit = quota.HourlyLimit,
                DailyRemaining = quota.DailyRemaining,
                DailyLimit = quota.DailyLimit,
                HourlyReset = quota.HourlyReset,
                DailyReset = quota.DailyReset,
                UpdatedAtUtc = quota.UpdatedAtUtc == default ? "" : quota.UpdatedAtUtc.ToString("o")
            }
        };
    }

    private async Task<NexusStatusDto> SaveNexusKeyAsync(string key)
    {
        var value = (key ?? "").Trim();
        if (value.Length == 0)
        {
            NexusKeyStore.Delete();
            _nexusKeyState = "missing";
            _nexusDownloadMode = "unknown";
            _nexusStatusMessage = "Clé API Nexus supprimée.";
            Save();
            return NexusStatus();
        }
        var check = await ModSources.Nexus.VerifyKeyAsync(value);
        if (!check.Ok)
        {
            _nexusKeyState = "invalid";
            _nexusStatusMessage = check.Message;
            throw new InvalidOperationException(check.Message);
        }
        NexusKeyStore.Save(value);
        _nexusKeyState = "valid";
        _nexusDownloadMode = "unknown";
        _nexusStatusMessage = "Clé API Nexus valide et enregistrée (DPAPI).";
        Save();
        return NexusStatus();
    }

    private async Task<NexusStatusDto> VerifyNexusKeyAsync()
    {
        if (!NexusKeyStore.HasKey)
        {
            _nexusKeyState = "missing";
            _nexusStatusMessage = "Aucune clé API Nexus enregistrée.";
            throw new InvalidOperationException(_nexusStatusMessage);
        }
        var check = await ModSources.Nexus.VerifyKeyAsync();
        _nexusKeyState = check.Ok ? "valid" : "invalid";
        _nexusStatusMessage = check.Message;
        if (!check.Ok) throw new InvalidOperationException(check.Message);
        return NexusStatus();
    }

    private async Task<NexusGamesDto> NexusGamesAsync()
    {
        try
        {
            var games = await ModSources.Nexus.ListGamesAsync(false);
            var dto = new NexusGamesDto { Ok = true };
            foreach (var ng in games)
            {
                var matched = _settings.Games.FirstOrDefault(g =>
                    (!string.IsNullOrWhiteSpace(g.NexusGameDomain) && g.NexusGameDomain.Equals(ng.DomainName, StringComparison.OrdinalIgnoreCase))
                    || NormalizeGameKeyName(g.Name) == NormalizeGameKeyName(ng.Name)
                    || (!string.IsNullOrWhiteSpace(g.Community) && g.Community.Equals(ng.DomainName, StringComparison.OrdinalIgnoreCase)));
                dto.Games.Add(new NexusGameDto
                {
                    Id = ng.Id,
                    DomainName = ng.DomainName,
                    Name = ng.Name,
                    MatchedGameKey = matched?.Key ?? "",
                    MatchedGameName = matched?.Name ?? ""
                });
            }
            return dto;
        }
        catch (Exception ex)
        {
            return new NexusGamesDto { Ok = false, Error = ex.Message };
        }
    }

    private NexusStatusDto NexusRegisterProtocol()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de l'exécutable KiwiHub introuvable.");
        var current = NexusProtocolRegistry.CurrentCommand();
        if (current.Length > 0 && !NexusProtocolRegistry.IsOurs(current, exe))
        {
            var handler = NexusProtocolRegistry.DescribeHandler(current);
            if (!_host.ConfirmNxmTakeover(handler))
            {
                _nexusStatusMessage = "Gestionnaire nxm:// actuel conservé : " + handler;
                return NexusStatus();
            }
        }
        NexusProtocolRegistry.Register(exe);
        _nexusStatusMessage = "KiwiHub enregistré comme gestionnaire des liens nxm:// (HKCU, sans droits admin).";
        AppPaths.Log("Protocole nxm:// enregistre pour KiwiHub (HKCU)");
        return NexusStatus();
    }

    public void QueueNexusNxm(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        lock (_nexusNxmQueue) _nexusNxmQueue.Enqueue(raw.Trim());
        if (_nexusUiReady) _ = ProcessNexusNxmQueueAsync();
    }

    private SimpleResultDto NexusUiReady()
    {
        _nexusUiReady = true;
        _ = ProcessNexusNxmQueueAsync();
        return new SimpleResultDto { Ok = true, Message = "" };
    }

    private async Task ProcessNexusNxmQueueAsync()
    {
        if (Interlocked.Exchange(ref _nexusNxmProcessing, 1) != 0) return;
        try
        {
            while (true)
            {
                string? raw = null;
                lock (_nexusNxmQueue)
                {
                    if (_nexusNxmQueue.Count > 0) raw = _nexusNxmQueue.Dequeue();
                }
                if (raw == null) break;
                await HandleNexusNxmAsync(raw);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _nexusNxmProcessing, 0);
            bool more;
            lock (_nexusNxmQueue) more = _nexusNxmQueue.Count > 0;
            if (more && _nexusUiReady) _ = ProcessNexusNxmQueueAsync();
        }
    }

    private async Task HandleNexusNxmAsync(string raw)
    {
        NexusNxmResultDto result;
        try
        {
            if (!NexusNxmLink.TryParse(raw, out var link, out var parseError) || link == null)
                throw new NexusApiException(parseError, 400);
            var game = _settings.Games.FirstOrDefault(g => g.NexusGameDomain.Equals(link.GameDomain, StringComparison.OrdinalIgnoreCase))
                       ?? throw new NexusApiException($"Aucun jeu KiwiHub n'est associé au domaine Nexus « {link.GameDomain} ». Configure le domaine dans Réglages du jeu (saisie manuelle possible) puis relance le lien.", 0);
            if (!NexusKeyStore.HasKey)
                throw new NexusApiException("Clé API Nexus absente : renseigne-la dans Réglages avant d'utiliser un lien nxm://.", 401);
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                throw new NexusApiException("Une installation est déjà en cours : réessaie le lien nxm:// dans un instant.", 0);
            try
            {
                _settings.LastGameKey = game.Key;
                NormalizeActiveProfile(game);
                var direct = ActiveProfileDir(game);
                if (string.IsNullOrWhiteSpace(direct) || !Directory.Exists(direct))
                {
                    var list = ProfileManager.List(game);
                    if (list.Count == 0) ProfileManager.Create(game, "default");
                    game.LastProfile = ProfileManager.List(game).FirstOrDefault() ?? "default";
                    Save();
                }
                var profileDir = EnsureProfileDir(game);
                var profileName = Path.GetFileName(profileDir);
                double pct = 0;
                var step = new ProgressProxy<string>(s => Event("installProgress", new InstallProgressDto { Active = true, Title = "Téléchargement Nexus", Mod = link.GameDomain, Step = s, Percent = pct * 100 }));
                var percent = new ProgressProxy<double>(p =>
                {
                    pct = p <= 0 ? 0 : Math.Min(1, p);
                    Event("installProgress", new InstallProgressDto { Active = true, Title = "Téléchargement Nexus", Mod = link.GameDomain, Step = "Téléchargement…", Percent = pct * 100 });
                });
                Event("installProgress", new InstallProgressDto { Active = true, Title = "Téléchargement Nexus", Mod = link.GameDomain, Step = "Résolution du fichier Nexus…", Percent = 0 });
                var (mod, ver) = await ModSources.Nexus.ResolveNxmAsync(game, link, CancellationToken.None);
                _nexusDownloadMode = "nxm";
                await ModManager.InstallAsync(game, profileDir, ModSources.Nexus, new List<CatalogMod> { mod }, mod, step, CancellationToken.None, percent, knownPackageVersion: ver);
                result = new NexusNxmResultDto
                {
                    Ok = true,
                    ModName = mod.Name,
                    Version = ver.Version,
                    GameKey = game.Key,
                    Profile = profileName,
                    Message = $"Mod Nexus « {mod.Name} » {ver.Version} installé dans le profil « {profileName} ».",
                    State = BuildState()
                };
                AppPaths.Log($"Nexus nxm installe : {mod.Name} {ver.Version} (jeu {game.Key}, profil {profileName})");
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
                Event("installProgress", new InstallProgressDto { Active = false });
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lien nxm refuse : " + ex.Message);
            result = new NexusNxmResultDto { Ok = false, Message = ex.Message, State = BuildState() };
        }
        Event("nexusNxmResult", result);
    }
}
