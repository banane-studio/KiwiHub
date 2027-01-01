using System.Text.Json;

namespace KiwiHub;

public sealed class AppUpdateDto
{
    public bool Checked { get; set; }
    public bool Available { get; set; }
    public string? LatestVersion { get; set; }
    public string Notes { get; set; } = "";
    public string AssetName { get; set; } = "";
    public long AssetSize { get; set; }
    public bool Downloadable { get; set; }
    public bool Downloaded { get; set; }
    public string Message { get; set; } = "";
}

public sealed partial class AppBridge
{
    private AppUpdateInfo? _lastUpdate;
    private bool _updateDownloaded;
    private string? _stagedUpdatePath;
    private static readonly TimeSpan AppUpdateMinInterval = TimeSpan.FromHours(24);

    private static AppUpdateDto ToUpdateDto(AppUpdateInfo info, bool downloaded = false) => new()
    {
        Checked = info.Checked,
        Available = info.Available,
        LatestVersion = info.LatestVersion,
        Notes = info.Notes,
        AssetName = info.AssetName,
        AssetSize = info.AssetSize,
        Downloadable = info.Downloadable,
        Downloaded = downloaded,
        Message = info.Message
    };

    private async Task<AppUpdateDto> CheckAppUpdateAsync(JsonElement a)
    {
        bool auto = ArgBool(a, "auto");
        if (auto)
        {
            if (!_settings.AutoCheckAppUpdates) return new AppUpdateDto { Checked = false };
            var last = _settings.LastAppUpdateCheckUtc;
            if (last.HasValue && DateTime.UtcNow - last.Value < AppUpdateMinInterval && DateTime.UtcNow >= last.Value)
                return new AppUpdateDto { Checked = false };
        }

        _settings.LastAppUpdateCheckUtc = DateTime.UtcNow;
        Save();
        try
        {
            _lastUpdate = await AppUpdater.CheckAsync(AppVersion);
            if (_lastUpdate.Available && !_lastUpdate.Downloadable)
                AppPaths.Log("MAJ KiwiHub : asset ou empreinte SHA256 inutilisable, telechargement refuse.");
            if (_lastUpdate.Available)
            {
                _updateDownloaded = false;
                _stagedUpdatePath = null;
            }
            return ToUpdateDto(_lastUpdate);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Verification MAJ KiwiHub indisponible : " + ex.Message);
            return new AppUpdateDto { Checked = true, Available = false, Message = auto ? "" : "Verification impossible pour le moment." };
        }
    }

    private async Task<AppUpdateDto> DownloadAppUpdateAsync()
    {
        var info = _lastUpdate;
        if (info == null || !info.Available) throw new InvalidOperationException("Aucune mise a jour disponible.");
        if (!info.Downloadable) throw new InvalidOperationException(string.IsNullOrWhiteSpace(info.Message) ? "Telechargement de la mise a jour refuse." : info.Message);
        var dest = Path.Combine(AppUpdater.ExeDir, AppUpdater.StagedFileName);
        try
        {
            await AppUpdater.DownloadAssetAsync(info, dest);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Telechargement MAJ KiwiHub refuse : " + ex.Message);
            throw new InvalidOperationException(ex.Message, ex);
        }
        _stagedUpdatePath = dest;
        _updateDownloaded = true;
        return ToUpdateDto(info, downloaded: true);
    }

    private SimpleResultDto ApplyAppUpdate()
    {
        var info = _lastUpdate;
        if (!_updateDownloaded || info == null || string.IsNullOrWhiteSpace(_stagedUpdatePath) || !info.Downloadable)
            throw new InvalidOperationException("Aucune mise a jour telechargee a installer.");
        if (!File.Exists(_stagedUpdatePath))
        {
            _updateDownloaded = false;
            throw new InvalidOperationException("Fichier de mise a jour introuvable : telecharge-le a nouveau.");
        }
        var actual = AppUpdater.Sha256File(_stagedUpdatePath);
        if (!string.Equals(actual, info.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(_stagedUpdatePath); } catch { }
            _updateDownloaded = false;
            throw new InvalidOperationException("Empreinte SHA256 du fichier telecharge invalide : installation refusee.");
        }
        var target = Path.Combine(AppUpdater.ExeDir, "KiwiHub.exe");
        var old = Path.Combine(AppUpdater.ExeDir, AppUpdater.OldFileName);
        if (!AppUpdater.LaunchHelper(Environment.ProcessId, target, _stagedUpdatePath, old, info.Sha256, out var launchError))
            throw new InvalidOperationException("Impossible de lancer l'installation : " + launchError);
        _host.CloseForUpdate();
        return new SimpleResultDto { Ok = true, Message = "Installation lancee : KiwiHub va se fermer puis redemarrer." };
    }

    private AppStateDto MarkAppNotesSeen()
    {
        _settings.LastSeenAppNotesVersion = AppVersion;
        Save();
        return BuildState();
    }
}
