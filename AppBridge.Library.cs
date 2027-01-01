using System.Text.Json;

namespace KiwiHub;

public sealed partial class AppBridge
{
    /// <summary>Fournisseurs de detection (remplaces uniquement par les auto-tests).</summary>
    public LibraryEnvironment LibraryEnv { get; set; } = new();

    private List<string> FavoriteValidKeys() => _settings.Games.Select(g => g.Key)
        .Concat(GameLibrary.LibraryFavoriteKeys(_settings.WebFavoriteGames))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    private LibraryDto BuildLibraryState() => BuildLibrary(out _);

    private LibraryDto BuildLibrary(out Dictionary<string, string> launcherExes)
    {
        var env = LibraryEnv ?? new LibraryEnvironment();
        List<LauncherGame> detected;
        try { detected = env.DetectGames() ?? new List<LauncherGame>(); }
        catch (Exception ex)
        {
            AppPaths.Log("Detection bibliotheque : " + ex.GetType().Name);
            detected = new List<LauncherGame>();
        }
        try { launcherExes = env.DetectLauncherExes() ?? new Dictionary<string, string>(); }
        catch (Exception ex)
        {
            AppPaths.Log("Detection lanceurs : " + ex.GetType().Name);
            launcherExes = new Dictionary<string, string>();
        }
        IReadOnlySet<int>? owned = null;
        try { owned = env.OwnedSteamAppIds(); }
        catch { owned = null; }
        return GameLibrary.Build(_settings, detected, launcherExes, owned);
    }

    private LibraryEntryDto? FindLibraryEntry(string? key, out LibraryDto library, out Dictionary<string, string> launcherExes)
    {
        library = BuildLibrary(out launcherExes);
        var k = (key ?? "").Trim();
        if (k.Length == 0) return null;
        return library.Entries.FirstOrDefault(e => e.Key.Equals(k, StringComparison.OrdinalIgnoreCase));
    }

    private LibraryActionResultDto LibraryLaunchCommand(JsonElement a)
    {
        var entry = FindLibraryEntry(ArgStr(a, "key"), out _, out _);
        if (entry == null) return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Jeu introuvable dans la bibliothèque." };
        if (!entry.CanLaunch) return new LibraryActionResultDto { Ok = false, Status = "unsupported", Message = entry.LaunchReason };

        if (entry.LaunchMethod == "game")
        {
            var g = _settings.Games.FirstOrDefault(x => x.Key.Equals(entry.Key, StringComparison.OrdinalIgnoreCase));
            if (g == null) return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Jeu introuvable dans KiwiHub." };
            try
            {
                var res = LaunchConfigured(g, false, ArgBool(a, "force"), "");
                if (res.Launched)
                    return new LibraryActionResultDto { Ok = true, Status = "launched", Message = "Lancé.", Command = res.Command ?? "" };
                if (!string.IsNullOrWhiteSpace(res.Error))
                    return new LibraryActionResultDto { Ok = false, Status = "error", Message = res.Error! };
                if (res.Problems != null && res.Problems.Count > 0)
                    return new LibraryActionResultDto { Ok = false, Status = "error", Message = string.Join(" ", res.Problems) };
                return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Lancement impossible." };
            }
            catch (Exception ex)
            {
                return new LibraryActionResultDto { Ok = false, Status = "error", Message = ex.Message };
            }
        }

        if (entry.LaunchMethod == "protocol")
        {
            if (!LauncherProtocol.IsWhitelistedProtocolUri(entry.LaunchUri, out _))
                return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Protocole de lancement refusé." };
            bool ok;
            try { ok = _host.LaunchProtocolUri(entry.LaunchUri); }
            catch { ok = false; }
            return ok
                ? new LibraryActionResultDto { Ok = true, Status = "launched", Message = "Lancé via " + entry.LauncherLabel + "." }
                : new LibraryActionResultDto { Ok = false, Status = "error", Message = "Impossible de lancer via " + entry.LauncherLabel + "." };
        }

        if (entry.LaunchMethod == "exe")
        {
            if (!BridgeSecurity.IsSafeExecutablePath(entry.LaunchExe, out var safeExe))
                return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Exécutable refusé." };
            bool ok;
            try { ok = _host.LaunchExecutableFile(safeExe, entry.LaunchWorkDir); }
            catch { ok = false; }
            return ok
                ? new LibraryActionResultDto { Ok = true, Status = "launched", Message = "Lancé." }
                : new LibraryActionResultDto { Ok = false, Status = "error", Message = "Impossible de lancer l'exécutable." };
        }

        return new LibraryActionResultDto { Ok = false, Status = "unsupported", Message = entry.LaunchReason };
    }

    private LibraryActionResultDto LibraryOpenFolderCommand(JsonElement a)
    {
        var entry = FindLibraryEntry(ArgStr(a, "key"), out _, out _);
        if (entry == null) return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Jeu introuvable dans la bibliothèque." };
        if (!entry.CanOpenFolder || !BridgeSecurity.IsSafeFolderPath(entry.InstallDir))
            return new LibraryActionResultDto { Ok = false, Status = "unsupported", Message = entry.OpenFolderReason };
        try
        {
            _host.OpenFolder(Path.GetFullPath(entry.InstallDir));
            return new LibraryActionResultDto { Ok = true, Status = "opened", Message = "Dossier d'installation ouvert." };
        }
        catch
        {
            return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Impossible d'ouvrir le dossier." };
        }
    }

    private LibraryActionResultDto LibraryOpenInLauncherCommand(JsonElement a)
    {
        var entry = FindLibraryEntry(ArgStr(a, "key"), out _, out var launcherExes);
        if (entry == null) return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Jeu introuvable dans la bibliothèque." };
        if (!entry.CanOpenInLauncher)
            return new LibraryActionResultDto { Ok = false, Status = "unsupported", Message = entry.OpenInLauncherReason };
        if (!launcherExes.TryGetValue(entry.Launcher, out var rawExe) || !BridgeSecurity.IsSafeExecutablePath(rawExe, out var launcherExe))
            return new LibraryActionResultDto { Ok = false, Status = "unsupported", Message = "Lanceur introuvable sur ce PC." };
        bool ok;
        try { ok = _host.LaunchExecutableFile(launcherExe, Path.GetDirectoryName(launcherExe) ?? ""); }
        catch { ok = false; }
        return ok
            ? new LibraryActionResultDto { Ok = true, Status = "opened", Message = entry.LauncherLabel + " ouvert." }
            : new LibraryActionResultDto { Ok = false, Status = "error", Message = "Impossible d'ouvrir " + entry.LauncherLabel + "." };
    }

    private LibraryActionResultDto LibraryInstallCommand(JsonElement a)
    {
        var entry = FindLibraryEntry(ArgStr(a, "key"), out _, out _);
        if (entry == null) return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Jeu introuvable dans la bibliothèque." };
        if (!entry.CanInstall) return new LibraryActionResultDto { Ok = false, Status = "unsupported", Message = entry.InstallReason };
        if (entry.SteamAppId is not int steamId || !LauncherProtocol.TrySteamInstall(steamId.ToString(), out var installUri))
            return new LibraryActionResultDto { Ok = false, Status = "unsupported", Message = "Installation indisponible." };
        if (!LauncherProtocol.IsWhitelistedProtocolUri(installUri, out _))
            return new LibraryActionResultDto { Ok = false, Status = "error", Message = "Protocole d'installation refusé." };
        bool ok;
        try { ok = _host.LaunchProtocolUri(installUri); }
        catch { ok = false; }
        return ok
            ? new LibraryActionResultDto { Ok = true, Status = "launched", Message = "Installation Steam lancée." }
            : new LibraryActionResultDto { Ok = false, Status = "error", Message = "Impossible de lancer l'installation Steam." };
    }

    private AppStateDto LibrarySetFavoriteCommand(JsonElement a)
    {
        var key = ArgStr(a, "key").Trim();
        if (!TryArgBool(a, "favorite", out var favorite)) throw new InvalidOperationException("Parametre favorite manquant.");
        var library = BuildLibraryState();
        var entry = library.Entries.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Jeu inconnu.");
        var valid = _settings.Games.Select(g => g.Key)
            .Concat(library.Entries.Select(e => e.Key))
            .Concat(GameLibrary.LibraryFavoriteKeys(_settings.WebFavoriteGames))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var list = WebPrivacy.NormalizeFavoriteKeys(_settings.WebFavoriteGames, valid);
        list.RemoveAll(k => k.Equals(entry.Key, StringComparison.OrdinalIgnoreCase));
        if (favorite) list.Add(entry.Key);
        _settings.WebFavoriteGames = WebPrivacy.NormalizeFavoriteKeys(list, valid);
        Save();
        return BuildState();
    }
}
