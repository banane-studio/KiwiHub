using System.Text.Json;

namespace KiwiHub;

public sealed partial class AppBridge
{
    // -----------------------------------------------------------------------
    // Gestionnaire de fichiers du module « Mods locaux »
    // Toutes les commandes sont confinees au dossier des mods du profil actif.
    // -----------------------------------------------------------------------

    private bool GameProcessRunning()
    {
        try { return _gameProcess != null && !_gameProcess.HasExited; }
        catch { return false; }
    }

    private void EnsureGameClosedForFiles(string action)
    {
        if (GameProcessRunning())
            throw new InvalidOperationException("Le jeu est en cours d'exécution : ferme-le avant de " + action + ".");
    }

    private (string Profile, string ProfileDir, LoaderLayout Layout, string Root) LocalFilesContext(bool createRoot)
    {
        var game = NeedGame();
        var profile = ActiveProfileName(game, true) ?? throw new InvalidOperationException("Aucun profil sélectionné pour ce jeu.");
        var profileDir = ProfileManager.Dir(game, profile);
        var layout = Loaders.For(game);
        if (!LocalFiles.TryResolve(profileDir, layout.PluginDir, false, out var root, out _, out var err))
            throw new InvalidOperationException(err);
        if (createRoot)
        {
            if (File.Exists(root)) throw new InvalidOperationException("Le dossier des mods du profil est occupé par un fichier.");
            Directory.CreateDirectory(root);
        }
        return (profile, profileDir, layout, root);
    }

    private async Task<object> DispatchLocalFilesAsync(string cmd, JsonElement a)
    {
        switch (cmd)
        {
            case "localFilesList":
            {
                var game = NeedGame();
                var profile = ActiveProfileName(game, true);
                if (profile == null) return new LocalFilesListDto { Ok = false, Root = Loaders.For(game).PluginDir, Message = "Aucun profil sélectionné pour ce jeu." };
                var dir = ProfileManager.Dir(game, profile);
                var layout = Loaders.For(game);
                return await Task.Run(() => LocalFiles.List(dir, layout, profile));
            }
            case "localFilesMkdir":
            {
                var ctx = LocalFilesContext(createRoot: true);
                return LocalFiles.Mkdir(ctx.Root, ArgStr(a, "parent"), ArgStr(a, "name"), ArgStr(a, "conflict"));
            }
            case "localFilesRename":
            {
                EnsureGameClosedForFiles("renommer ses fichiers");
                var ctx = LocalFilesContext(createRoot: false);
                return LocalFiles.Rename(ctx.Root, ArgStr(a, "path"), ArgStr(a, "newName"), ArgStr(a, "conflict"));
            }
            case "localFilesMove":
            {
                EnsureGameClosedForFiles("déplacer ses fichiers");
                var ctx = LocalFilesContext(createRoot: false);
                return LocalFiles.Move(ctx.Root, ArgStrList(a, "paths"), ArgStr(a, "dest"), ArgStr(a, "conflict"));
            }
            case "localFilesCopy":
            {
                var ctx = LocalFilesContext(createRoot: true);
                return await Task.Run(() => LocalFiles.Copy(ctx.Root, ArgStrList(a, "paths"), ArgStr(a, "dest"), ArgStr(a, "conflict")));
            }
            case "localFilesSetEnabled":
            {
                EnsureGameClosedForFiles("activer ou désactiver ses fichiers");
                var ctx = LocalFilesContext(createRoot: false);
                var enabled = ArgBool(a, "enabled", true);
                return LocalFiles.SetEnabled(ctx.Root, ArgStrList(a, "paths"), enabled, ArgStr(a, "conflict"));
            }
            case "localFilesDelete":
            {
                EnsureGameClosedForFiles("supprimer ses fichiers");
                var ctx = LocalFilesContext(createRoot: false);
                return await Task.Run(() => LocalFiles.Delete(ctx.Root, ArgStrList(a, "paths")));
            }
            case "localFilesReveal":
            {
                var ctx = LocalFilesContext(createRoot: true);
                var raw = ArgStr(a, "path");
                var targetDir = ctx.Root;
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    if (!LocalFiles.TryResolve(ctx.Root, raw, false, out var full, out _, out var err))
                        throw new InvalidOperationException(err);
                    if (Directory.Exists(full)) targetDir = full;
                    else if (File.Exists(full)) targetDir = Path.GetDirectoryName(full) ?? ctx.Root;
                }
                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
                _host.OpenFolder(targetDir);
                return new SimpleResultDto { Ok = true, Message = "" };
            }
            case "localFilesPickAdd":
            {
                var mode = ArgStr(a, "mode");
                if (mode == "files")
                {
                    var picked = _host.PickModFiles();
                    if (picked.Length == 0) return new ImportResultDto { State = BuildState() };
                    return await ImportLocalPathsAsync(picked);
                }
                if (mode == "folder")
                {
                    var folder = _host.PickFolder(null);
                    if (string.IsNullOrWhiteSpace(folder)) return new ImportResultDto { State = BuildState() };
                    return await ImportLocalPathsAsync(new[] { folder });
                }
                throw new InvalidOperationException("Mode d'ajout invalide.");
            }
        }
        throw new InvalidOperationException("Commande de fichiers locaux inconnue.");
    }
}
