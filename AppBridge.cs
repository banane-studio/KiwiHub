using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace KiwiHub;

/// <summary>Actions cote hote (dialogues natifs, ouverture de dossiers/URL) utilisees par le pont.</summary>
public interface IBridgeHost
{
    string? PickExe(string? current);
    string? PickFolder(string? start);
    string? PickSaveZip(string suggestedName);
    string? PickOpenZip();
    string? PickModFile();
    string[] PickModFiles() => Array.Empty<string>();
    string? PickSaveShare(string suggestedName);
    string? PickOpenShare();
    void OpenFolder(string path);
    void OpenUrl(string url);
    Task<bool> ClearWebView2CacheAsync();
    bool ConfirmExecutableChange(string? previousExe, string newExe);
    bool ConfirmLaunchArgsChange(string gameName, string previousModdedArgs, string newModdedArgs, string previousVanillaArgs, string newVanillaArgs);
    bool ConfirmNxmTakeover(string currentHandler);
    bool ConfirmInstallerLaunch(string fileName, string sha256) => false;
    void LaunchInstaller(string path) { }

    // Bibliotheque multi-lanceurs : lancement via protocole whitelist ou executable externe.
    bool LaunchProtocolUri(string uri) => false;
    bool LaunchExecutableFile(string exe, string? workingDirectory = null) => false;

    // Module Web (navigateur isole, sans pont vers l'UI)
    Task<WebStateDto> WebOpenAsync(string url);
    WebStateDto WebBack();
    WebStateDto WebForward();
    WebStateDto WebReload();
    void WebSetBounds(double x, double y, double width, double height, double scale);
    WebStateDto WebHide();
    WebStateDto WebShow() => WebGetState();
    WebStateDto WebGoHome() => WebHide();
    void WebRelease() { }
    void WebDisable();
    WebStateDto WebGetState();
    void CloseForUpdate() { }
}

// ---------------------------------------------------------------------------
// DTO echanges avec l'interface web (camelCase)
// ---------------------------------------------------------------------------

public sealed class ProfileInfoDto
{
    public string Name { get; set; } = "";
    public int Mods { get; set; }
    public int Enabled { get; set; }
    public bool Active { get; set; }
}

public sealed class SourceInfoDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class GameInfoDto
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public bool ExeExists { get; set; }
    public string Kind { get; set; } = "thunderstore";
    public string LoaderId { get; set; } = "None";
    public string LoaderName { get; set; } = "";
    public string Community { get; set; } = "";
    public string Origin { get; set; } = "";
    public string OriginLabel { get; set; } = "";
    public string Engine { get; set; } = "";
    public string EngineLabel { get; set; } = "";
    public string AntiCheat { get; set; } = "";
    public int? SteamAppId { get; set; }
    public int SteamMode { get; set; }
    public string MinecraftLoader { get; set; } = "Fabric";
    public string MinecraftVersion { get; set; } = "";
    public string MinecraftLaunchVersion { get; set; } = "";
    public string MinecraftUsername { get; set; } = "";
    public int MinecraftMemoryMb { get; set; }
    public string MinecraftJavaPath { get; set; } = "";
    public string MinecraftJvmArgs { get; set; } = "";
    public string ModrinthProjectType { get; set; } = "mod";
    public string NexusGameDomain { get; set; } = "";
    public int? CurseForgeGameId { get; set; }
    public int? CurseForgeClassId { get; set; }
    public string LaunchModdedArgs { get; set; } = "";
    public string LaunchVanillaArgs { get; set; } = "";
    public string ProfileRoot { get; set; } = "";
    public string? LastProfile { get; set; }
    public List<ProfileInfoDto> Profiles { get; set; } = new();
    public string? ActiveProfile { get; set; }
    public List<SourceInfoDto> Sources { get; set; } = new();
    public bool IsMinecraft { get; set; }
    public bool IsModdable { get; set; }
    public string ArtworkDataUrl { get; set; } = "";
}

public sealed class SettingsInfoDto
{
    public bool AutoScan { get; set; }
    public bool AutoCheckUpdates { get; set; }
    public bool AutoCheckAppUpdates { get; set; }
    public string? LastSeenAppNotesVersion { get; set; }
    public string? LastAppUpdateCheckUtc { get; set; }
    public bool CfKeySet { get; set; }
    public bool NexusKeySet { get; set; }
    public string NexusKeyState { get; set; } = "missing";
    public string NexusDownloadMode { get; set; } = "unknown";
    public string Version { get; set; } = "";
    public string DataRoot { get; set; } = "";
    public string LogFile { get; set; } = "";
    public int ScanCacheCount { get; set; }
    public int IgnoredCount { get; set; }
    public string? LastDeepScan { get; set; }
    public bool WorldBackups { get; set; } = true;
    public int WorldBackupKeep { get; set; } = 5;
    public int WorldBackupMaxMb { get; set; } = 500;
    public List<SourceInfoDto> ModSources { get; set; } = new();
    public bool PriceEnabled { get; set; }
    public string PriceCountry { get; set; } = "FR";
    public List<string> PriceProviderOrder { get; set; } = new() { "cheapshark", "steam", "itad" };
    public bool PriceSteamEnabled { get; set; } = true;
    public bool ItadKeySet { get; set; }
}

public sealed class AppStateDto
{
    public string Version { get; set; } = "";
    public List<GameInfoDto> Games { get; set; } = new();
    public string? ActiveGameKey { get; set; }
    public string? ActiveProfile { get; set; }
    public List<string> Favorites { get; set; } = new();
    public SettingsInfoDto Settings { get; set; } = new();
    public List<ModuleInfoDto> Modules { get; set; } = new();
    public WebPrefsDto WebPrefs { get; set; } = new();
    public string ReleaseNotes { get; set; } = "";
}

public sealed class CatalogItemDto
{
    public string SourceId { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Summary { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public DateTime Updated { get; set; }
    public DateTime Created { get; set; }
    public long Downloads { get; set; }
    public List<string> Categories { get; set; } = new();
    public bool Deprecated { get; set; }
    public bool Nsfw { get; set; }
    public bool ServerUnsupported { get; set; }
    public List<string> GameVersions { get; set; } = new();
    public string Version { get; set; } = "";
    public long FileSize { get; set; }
    public bool Incompatible { get; set; }
    public string Compatibility { get; set; } = "";
}

public sealed class CatalogPayloadDto
{
    public string GameKey { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string Message { get; set; } = "";
    public bool Offline { get; set; }
    public bool FromCache { get; set; }
    public bool Stale { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 24;
    public int TotalHits { get; set; }
    public bool HasMore { get; set; }
    public bool NeedsKey { get; set; }
    public string SettingsTarget { get; set; } = "";
    public CatalogSearchCapabilities? Capabilities { get; set; }
    public List<CatalogCategoryOptionDto> CategoryOptions { get; set; } = new();
    public List<CatalogItemDto> Mods { get; set; } = new();
}

public sealed class CatalogCategoryOptionDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class ModVersionDto
{
    public string Version { get; set; } = "";
    public DateTime Date { get; set; }
    public long Size { get; set; }
    public string GameVersion { get; set; } = "";
}

public sealed class DependencyDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Installed { get; set; }
    public string Version { get; set; } = "";
}

public sealed class ModDetailsDto
{
    public string ModId { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string Markdown { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public List<ModImage> Images { get; set; } = new();
    public List<ModVersionDto> Versions { get; set; } = new();
    public string LatestVersion { get; set; } = "";
    public List<DependencyDto> Dependencies { get; set; } = new();
    public bool Compatible { get; set; } = true;
    public string Compatibility { get; set; } = "";
    public string PageUrl { get; set; } = "";
}

public sealed class InstalledItemDto
{
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Source { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string Version { get; set; } = "";
    public string FileId { get; set; } = "";
    public string Author { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public bool Enabled { get; set; }
    public bool Pinned { get; set; }
    public List<string> Files { get; set; } = new();
    public DateTime InstalledAt { get; set; }
}

public sealed class InstalledPayloadDto
{
    public List<InstalledItemDto> Mods { get; set; } = new();
    public string? Profile { get; set; }
    public string? PackName { get; set; }
    public string? PackVersion { get; set; }
    public string? LaunchVersion { get; set; }
}

public sealed class UpdateInfoDto
{
    public string Source { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Name { get; set; } = "";
    public string InstalledVersion { get; set; } = "";
    public string LatestVersion { get; set; } = "";
}

public sealed class UpdatesPayloadDto
{
    public List<UpdateInfoDto> Updates { get; set; } = new();
    public int Checked { get; set; }
    public List<string> Errors { get; set; } = new();
}

public sealed class UpdateAllResultDto
{
    public int Updated { get; set; }
    public List<string> Errors { get; set; } = new();
    public AppStateDto State { get; set; } = new();
}

public sealed class DetectedGameDto
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string InstallDir { get; set; } = "";
    public string Source { get; set; } = "";
    public string OriginLabel { get; set; } = "";
    public string Kind { get; set; } = "thunderstore";
    public string Engine { get; set; } = "";
    public string EngineLabel { get; set; } = "";
    public string LoaderId { get; set; } = "None";
    public string LoaderName { get; set; } = "";
    public string Community { get; set; } = "";
    public string AntiCheat { get; set; } = "";
    public string ModdingStatus { get; set; } = "";
    public bool IsModdable { get; set; }
    public List<string> Duplicates { get; set; } = new();
    public int? SteamAppId { get; set; }
    public string MinecraftVersion { get; set; } = "";
}

public sealed class ScanCandidatesDto
{
    public List<DetectedGameDto> Candidates { get; set; } = new();
    public int TotalFound { get; set; }
    public bool DeepScanned { get; set; }
    public double DurationSeconds { get; set; }
    public int Dirs { get; set; }
}

public sealed class ScanProgressDto
{
    public string Phase { get; set; } = "scan";
    public string Text { get; set; } = "";
    public int Dirs { get; set; }
    public int Found { get; set; }
}

public sealed class InstallProgressDto
{
    public bool Active { get; set; }
    public string? Title { get; set; }
    public string? Mod { get; set; }
    public string? Step { get; set; }
    public double Percent { get; set; }
}

public sealed class LaunchDto
{
    public bool Launched { get; set; }
    public bool Blocking { get; set; }
    public List<string>? Problems { get; set; }
    public string? Command { get; set; }
    public string? Error { get; set; }
}

public sealed class InstallResultDto
{
    public List<string> Installed { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public AppStateDto State { get; set; } = new();
}

public sealed class ImportResultDto
{
    public List<string> Imported { get; set; } = new();
    public string? Error { get; set; }
    public AppStateDto State { get; set; } = new();
}

public sealed class DetectExeDto
{
    public bool Exists { get; set; }
    public string Name { get; set; } = "";
    public string Engine { get; set; } = "Inconnu";
    public string EngineLabel { get; set; } = "";
    public string Backend { get; set; } = "";
    public string UnityVersion { get; set; } = "";
    public string SuggestedLoader { get; set; } = "None";
    public string SuggestedLoaderName { get; set; } = "";
    public bool HasSteamApi { get; set; }
    public int? SteamAppId { get; set; }
    public string AntiCheat { get; set; } = "";
}

public sealed class VerifyCommunityDto
{
    public bool Ok { get; set; }
    public int Count { get; set; }
    public string Message { get; set; } = "";
    public string? SuggestedLoader { get; set; }
    public string? SuggestedLoaderName { get; set; }
}

public sealed class SimpleResultDto
{
    public bool Ok { get; set; } = true;
    public string Message { get; set; } = "";
    public int Count { get; set; }
}

// ---------------------------------------------------------------------------

/// <summary>Cœur de l'application expose a l'interface web : etat, catalogue, profils, installation, lancement.</summary>
public sealed partial class AppBridge
{
    public const string AppVersion = "0.22.1";

    private static readonly JsonSerializerOptions JsonOut = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    private static readonly JsonSerializerOptions JsonIn = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppSettings _settings;
    private readonly IBridgeHost _host;
    private readonly Action<string> _send;
    private readonly Action<AppSettings> _save;
    private PriceService _prices = new();

    /// <summary>Service des prix (remplacable dans les auto-tests par un service simule, sans reseau).</summary>
    public PriceService Prices { get => _prices; set => _prices = value; }

    private readonly object _sync = new();
    private readonly Dictionary<string, CatalogVersion?> _latestCache = new(StringComparer.OrdinalIgnoreCase);
    private CatalogResult? _catalogResult;
    private string? _catalogGameKey;
    private string? _catalogSourceId;
    private CancellationTokenSource? _catalogCts;
    private readonly Dictionary<string, GameScanner.CandidateGroup> _pendingScan = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pickedExes = new(StringComparer.OrdinalIgnoreCase);
    private string _nexusKeyState = NexusKeyStore.HasKey ? "unverified" : "missing";
    private string _nexusDownloadMode = "unknown";
    private static readonly string[] MrpackExportExtensions = { ".mrpack", ".zip" };
    private static readonly string[] ShareExportExtensions = { ".kiwiprofile" };

    private int _busy;
    private int _scanning;
    private int _javaBusy;
    private CancellationTokenSource? _javaCts;

    public AppBridge(AppSettings settings, IBridgeHost host, Action<string> send, Action<AppSettings>? save = null)
    {
        _settings = settings;
        _host = host;
        _send = send;
        _save = save ?? SettingsStore.Save;
        // Cle API CurseForge stockee chiffree par DPAPI (secrets\curseforge.dpapi), jamais dans settings.json.
        CurseForgeSource.SetApiKey(CurseForgeKeyStore.GetKey());
    }

    // -----------------------------------------------------------------------
    // Entree des messages
    // -----------------------------------------------------------------------

    public async Task HandleMessageAsync(string raw)
    {
        string id = "";
        string cmd = "";
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            id = ArgStr(root, "id");
            cmd = ArgStr(root, "cmd");
            var args = root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Object ? a.Clone() : default;
            var data = await DispatchAsync(cmd, args);
            SendRaw(JsonSerializer.Serialize(new { id, ok = true, data }, JsonOut));
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException) AppPaths.Log($"UI {cmd} : {ex}");
            var message = ex is OperationCanceledException ? "Opération annulée." : ex.Message;
            try { SendRaw(JsonSerializer.Serialize(new { id, ok = false, error = message }, JsonOut)); } catch { }
        }
    }

    public void EmitEvent(string name, object data) => Event(name, data);

    private void SendRaw(string json)
    {
        try { _send(json); }
        catch (Exception ex) { AppPaths.Log("Envoi UI : " + ex.Message); }
    }

    private void Event(string name, object data) => SendRaw(JsonSerializer.Serialize(new { @event = name, data }, JsonOut));

    private async Task<object> DispatchAsync(string cmd, JsonElement a)
    {
        if (cmd.StartsWith("localFiles", StringComparison.Ordinal))
            return await DispatchLocalFilesAsync(cmd, a);
        switch (cmd)
        {
            case "init":
                return BuildState();

            case "selectGame":
            {
                var key = ArgStr(a, "key");
                var g = _settings.Games.FirstOrDefault(x => x.Key == key) ?? throw new InvalidOperationException("Jeu introuvable.");
                _settings.LastGameKey = g.Key;
                NormalizeActiveProfile(g);
                Save();
                return BuildState();
            }

            case "selectProfile":
            {
                var g = ActiveGame() ?? throw new InvalidOperationException("Aucun jeu sélectionné.");
                var p = ArgStr(a, "profile");
                if (!ProfileManager.List(g).Contains(p)) throw new InvalidOperationException("Profil introuvable.");
                g.LastProfile = p;
                SyncGameFromProfileMeta(g, ProfileManager.Dir(g, p));
                Save();
                return BuildState();
            }

            case "createProfile":
            {
                var g = NeedGame();
                var name = ValidateNewProfile(g, ArgStr(a, "name"));
                ProfileManager.Create(g, name);
                g.LastProfile = name;
                Save();
                return BuildState();
            }

            case "duplicateProfile":
            {
                var g = NeedGame();
                var source = ArgStr(a, "source");
                if (!ProfileManager.List(g).Contains(source)) throw new InvalidOperationException("Profil source introuvable.");
                var name = ValidateNewProfile(g, ArgStr(a, "name"));
                ProfileManager.Duplicate(g, source, name);
                g.LastProfile = name;
                Save();
                return BuildState();
            }

            case "renameProfile":
            {
                var g = NeedGame();
                var source = ArgStr(a, "source");
                var target = ArgStr(a, "target").Trim();
                if (!ProfileManager.List(g).Contains(source)) throw new InvalidOperationException("Profil introuvable.");
                if (source == target) return BuildState();
                var err = ProfileManager.ValidateName(target);
                if (err != null) throw new InvalidOperationException(err);
                if (Directory.Exists(ProfileManager.Dir(g, target))) throw new InvalidOperationException("Ce profil existe déjà.");
                ProfileManager.Rename(g, source, target);
                if (g.LastProfile == source) g.LastProfile = target;
                Save();
                return BuildState();
            }

            case "deleteProfile":
            {
                var g = NeedGame();
                var name = ArgStr(a, "name");
                if (!ProfileManager.List(g).Contains(name)) throw new InvalidOperationException("Profil introuvable.");
                TrashStore.AddProfile(g, name, ProfileManager.Dir(g, name));
                ProfileManager.Delete(g, name);
                if (g.LastProfile == name) g.LastProfile = null;
                NormalizeActiveProfile(g);
                Save();
                return BuildState();
            }

            case "exportProfile":
            {
                var g = NeedGame();
                var name = ArgStr(a, "name");
                if (!ProfileManager.List(g).Contains(name)) throw new InvalidOperationException("Profil introuvable.");
                var path = _host.PickSaveZip($"{g.Key}-{name}.zip");
                if (string.IsNullOrWhiteSpace(path)) return new SimpleResultDto { Ok = false, Message = "" };
                ModManager.ExportProfile(ProfileManager.Dir(g, name), path);
                return new SimpleResultDto { Ok = true, Message = path };
            }

            case "pickProfileZip":
            {
                var path = _host.PickOpenZip();
                if (string.IsNullOrWhiteSpace(path)) return new SimpleResultDto { Ok = false, Message = "" };
                return new SimpleResultDto { Ok = true, Message = path };
            }

            case "importProfile":
            {
                var g = NeedGame();
                var path = ArgStr(a, "path");
                if (!File.Exists(path)) throw new InvalidOperationException("Archive introuvable.");
                var name = ValidateNewProfile(g, ArgStr(a, "name"));
                ModManager.ImportProfile(path, ProfileManager.Dir(g, name));
                g.LastProfile = name;
                Save();
                return BuildState();
            }

            case "openProfileFolder":
            {
                var g = NeedGame();
                var name = ArgStr(a, "name");
                if (!ProfileManager.List(g).Contains(name)) throw new InvalidOperationException("Profil introuvable.");
                SafeOpenFolder(ProfileManager.Dir(g, name));
                return new SimpleResultDto();
            }

            case "installed":
                return BuildInstalled();

            case "setEnabled":
            {
                var g = NeedGame();
                var dir = NeedProfileDir(g);
                var enabled = ArgBool(a, "enabled");
                var mods = InstalledStore.Load(dir);
                foreach (var (source, projectId) in ArgModKeys(a, "mods"))
                {
                    var mod = mods.FirstOrDefault(m => m.Source.Equals(source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(projectId, StringComparison.OrdinalIgnoreCase));
                    if (mod != null) ModManager.SetEnabled(dir, mod, enabled);
                }
                return BuildState();
            }

            case "uninstall":
            {
                var g = NeedGame();
                var dir = NeedProfileDir(g);
                var mods = InstalledStore.Load(dir);
                var pname = Path.GetFileName(dir);
                foreach (var (source, projectId) in ArgModKeys(a, "mods"))
                {
                    var mod = mods.FirstOrDefault(m => m.Source.Equals(source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(projectId, StringComparison.OrdinalIgnoreCase));
                    if (mod != null)
                    {
                        TrashStore.AddMod(g, pname, dir, mod);
                        ModManager.Uninstall(dir, mod);
                        mods.Remove(mod);
                    }
                }
                return BuildState();
            }

            case "setPinned":
                return SetPinned(a);

            case "installVersion":
            {
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                try
                {
                    var g = NeedGame();
                    return await InstallVersionAsync(g, ArgStr(a, "sourceId"), ArgStr(a, "modId"), ArgStr(a, "version"));
                }
                finally { Interlocked.Exchange(ref _busy, 0); Event("installProgress", new InstallProgressDto { Active = false }); }
            }

            case "doctor":
                return await DoctorAsync();

            case "doctorFix":
                return await DoctorFixAsync(ArgStrList(a, "actions"));

            case "scanLooseMods":
                return ScanLooseMods();

            case "adoptLooseMods":
                return AdoptLooseMods(ArgStrList(a, "files"));

            case "trashList":
                return BuildTrashList();

            case "trashRestore":
                return RestoreTrash(ArgStr(a, "id"));
            case "trashModHistory":
                return TrashModHistory();

            case "trashEmpty":
                TrashStore.Empty();
                return BuildTrashList();

            case "stats":
                return BuildStats();

            case "cleanCache":
                return CleanStats("cache");

            case "cleanTrash":
                return CleanStats("trash");

            case "cleanBackups":
                return CleanStats("backups");

            case "cleanWebView2":
                return await CleanWebView2Async();

            case "exportDiagnostic":
            {
                var path = _host.PickSaveZip($"KiwiHub-diagnostic-{DateTime.Now:yyyyMMdd-HHmm}.zip");
                if (string.IsNullOrWhiteSpace(path)) return new SimpleResultDto { Ok = false, Message = "" };
                var info = DiagnosticReport(path);
                return new SimpleResultDto { Ok = true, Message = path + " (" + info + ")" };
            }

            case "importDropped":
            {
                var name = HttpDownloader.SafeFileName(ArgStr(a, "name"));
                var b64 = ArgStr(a, "dataBase64");
                var ext = Path.GetExtension(name).ToLowerInvariant();
                if (ext != ".zip" && ext != ".7z" && ext != ".rar" && ext != ".jar" && ext != ".dll")
                    throw new InvalidOperationException(ext == ".exe"
                        ? "Les exécutables (.exe) ne sont jamais lancés ni importés. Utilise l'archive du mod (ZIP, 7z, RAR) ou sa DLL."
                        : "Fichier non pris en charge (formats acceptés : .zip, .7z, .rar, .jar, .dll).");
                byte[] bytes;
                try { bytes = Convert.FromBase64String(b64); } catch { throw new InvalidOperationException("Fichier illisible."); }
                if (bytes.Length == 0) throw new InvalidOperationException("Fichier vide.");
                if (bytes.Length > 128 * 1024 * 1024) throw new InvalidOperationException("Fichier trop volumineux (128 Mo max par glisser-déposer).");
                var tmpDir = Path.Combine(Path.GetTempPath(), "kiwihub-drop-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmpDir);
                var tmpFile = Path.Combine(tmpDir, name);
                File.WriteAllBytes(tmpFile, bytes);
                try
                {
                    var res = await ImportLocalPathsAsync(new[] { tmpFile });
                    return new ImportDropResultDto { Imported = res.Imported, Error = res.Error, State = res.State };
                }
                finally { try { Directory.Delete(tmpDir, true); } catch { } }
            }

            case "importDroppedFolder":
            {
                var folderName = ArgStr(a, "name");
                if (!LocalFiles.IsSafeName(folderName, out var safeFolder, out _)) throw new InvalidOperationException("Nom de dossier invalide.");
                if (!a.TryGetProperty("files", out var filesEl) || filesEl.ValueKind != JsonValueKind.Array || filesEl.GetArrayLength() == 0)
                    throw new InvalidOperationException("Dossier vide.");
                if (filesEl.GetArrayLength() > 300) throw new InvalidOperationException("Dossier trop volumineux (300 fichiers max par glisser-déposer).");
                var tmpRoot = Path.Combine(Path.GetTempPath(), "kiwihub-drop-" + Guid.NewGuid().ToString("N"));
                var baseDir = Path.Combine(tmpRoot, safeFolder);
                long total = 0;
                try
                {
                    Directory.CreateDirectory(baseDir);
                    foreach (var f in filesEl.EnumerateArray())
                    {
                        if (!LocalFiles.TryDropRelative(ArgStr(f, "path"), out var safeRel)) throw new InvalidOperationException("Chemin de dossier refusé.");
                        byte[] bytes;
                        try { bytes = Convert.FromBase64String(ArgStr(f, "dataBase64")); } catch { throw new InvalidOperationException("Fichier illisible."); }
                        total += bytes.Length;
                        if (total > 64L * 1024 * 1024) throw new InvalidOperationException("Dossier trop volumineux (64 Mo max par glisser-déposer).");
                        var dest = Path.Combine(baseDir, safeRel);
                        if (!ModManager.Inside(baseDir, dest)) throw new InvalidOperationException("Chemin de dossier refusé.");
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.WriteAllBytes(dest, bytes);
                    }
                    if (total == 0) throw new InvalidOperationException("Dossier vide.");
                    var res = await ImportLocalPathsAsync(new[] { baseDir });
                    return new ImportDropResultDto { Imported = res.Imported, Error = res.Error, State = res.State };
                }
                finally { try { Directory.Delete(tmpRoot, true); } catch { } }
            }

            case "importLocalFile":
                return await ImportLocalAsync(useFolder: false);
            case "importLocalFolder":
                return await ImportLocalAsync(useFolder: true);

            case "importLocalPath":
            {
                var path = ArgStr(a, "path");
                if (!File.Exists(path) && !Directory.Exists(path)) throw new InvalidOperationException("Fichier ou dossier introuvable.");
                return await ImportLocalPathsAsync(new[] { path });
            }

            case "loadCatalog":
            {
                var g = NeedGame();
                CatalogSearchRequest? search = null;
                var rawSearch = ArgStr(a, "search");
                if (!string.IsNullOrWhiteSpace(rawSearch))
                {
                    try { search = JsonSerializer.Deserialize<CatalogSearchRequest>(rawSearch, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
                    catch { throw new InvalidOperationException("Filtres de recherche invalides."); }
                }
                return await LoadCatalogAsync(g, ArgStr(a, "sourceId"), ArgBool(a, "force"), search);
            }

            case "loadDetails":
            {
                var g = NeedGame();
                return await LoadDetailsAsync(g, ArgStr(a, "sourceId"), ArgStr(a, "modId"));
            }

            case "install":
            {
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                try
                {
                    var g = NeedGame();
                    var sourceId = ArgStr(a, "sourceId");
                    var modIds = ArgStrList(a, "modIds");
                    return await InstallAsync(g, sourceId, modIds);
                }
                finally { Interlocked.Exchange(ref _busy, 0); Event("installProgress", new InstallProgressDto { Active = false }); }
            }

            case "checkUpdates":
            {
                var g = ActiveGame();
                if (g == null) return new UpdatesPayloadDto();
                var pname = ActiveProfileName(g, true);
                if (pname == null) return new UpdatesPayloadDto();
                return await CheckUpdatesAsync(g, ProfileManager.Dir(g, pname), true);
            }

            case "updateAll":
            {
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                try { return await UpdateAllAsync(); }
                finally { Interlocked.Exchange(ref _busy, 0); Event("installProgress", new InstallProgressDto { Active = false }); }
            }

            case "launch":
            {
                var g = NeedGame();
                return LaunchConfigured(g, ArgBool(a, "vanilla"), ArgBool(a, "force"), ArgStr(a, "world"));
            }

            case "importMrpack":
                return await ImportMrpackAsync(ArgStr(a, "path"));

            case "exportMrpack":
            {
                var g2 = NeedGame();
                var pname2 = ActiveProfileName(g2, true) ?? throw new InvalidOperationException("Aucun profil à exporter.");
                var rawPath = ArgStr(a, "path");
                string zip;
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    zip = _host.PickSaveZip($"{g2.Key}-{pname2}.mrpack") ?? "";
                    if (string.IsNullOrWhiteSpace(zip)) return new SimpleResultDto { Ok = false, Message = "" };
                    zip = NormalizeDialogExportPath(zip, "Export mrpack");
                }
                else
                {
                    zip = ResolveRendererExportPath(rawPath, MrpackExportExtensions, "Export mrpack");
                }
                return ExportMrpack(zip, server: ArgBool(a, "server"));
            }

            case "importInstance":
                return await ImportInstanceAsync(ArgStr(a, "path"));

            case "pickFolder":
            {
                var picked = _host.PickFolder(ArgStr(a, "start"));
                return new SimpleResultDto { Ok = !string.IsNullOrWhiteSpace(picked), Message = picked ?? "" };
            }

            case "packCancel":
                try { _packCts?.Cancel(); } catch { }
                return new SimpleResultDto { Ok = true, Message = "Annulation demandée." };

            case "crashAnalyze":
                return CrashAnalyze();

            case "gameStatus":
                return GameStatus();

            case "gameStop":
                return new { stopped = GameStop() };

            case "loaderVersions":
                return await LoaderVersionsAsync(ArgStr(a, "loader"), ArgStr(a, "mcVersion"));

            case "loaderInstall":
            {
                if (Interlocked.CompareExchange(ref _packBusy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                _packCts = new CancellationTokenSource();
                var pct = _packCts.Token;
                try { return await LoaderInstallAsync(ArgStr(a, "loader"), ArgStr(a, "mcVersion"), ArgStr(a, "loaderVersion"), pct); }
                finally
                {
                    Interlocked.Exchange(ref _packBusy, 0);
                    try { _packCts?.Dispose(); } catch { }
                    _packCts = null;
                    Event("installProgress", new InstallProgressDto { Active = false });
                }
            }

            case "migratePreview":
                return await MigrationPreviewAsync(ArgStr(a, "targetMc"), ArgStr(a, "targetLoader"), ArgStr(a, "targetLaunchVersion"));

            case "migrateCreate":
            {
                if (Interlocked.CompareExchange(ref _packBusy, 1, 0) != 0) throw new InvalidOperationException("Une opération est déjà en cours.");
                try { return await MigrationCreateAsync(ArgStr(a, "sourceProfile"), ArgStr(a, "targetMc"), ArgStr(a, "targetLoader"), ArgStr(a, "targetLaunchVersion"), ArgStr(a, "name")); }
                finally { Interlocked.Exchange(ref _packBusy, 0); }
            }

            case "collectionsList":
                return CollectionsFor(ActiveGame());

            case "collectionSave":
            {
                var items = new List<(string, string, string)>();
                if (a.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    foreach (var it in arr.EnumerateArray())
                        items.Add((ArgStr(it, "sourceId"), ArgStr(it, "modId"), ArgStr(it, "name")));
                return CollectionSave(ArgStr(a, "name"), ArgStr(a, "sourceId"), items);
            }

            case "collectionApply":
            {
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                try { return await CollectionApplyAsync(ArgStr(a, "name")); }
                finally { Interlocked.Exchange(ref _busy, 0); Event("installProgress", new InstallProgressDto { Active = false }); }
            }

            case "collectionDelete":
                return CollectionDelete(ArgStr(a, "name"));

            case "globalSearch":
                return await GlobalSearchAsync(ArgStr(a, "q"));

            case "scanExternalProfiles":
                return ScanExternalProfiles();

            case "importExternalProfile":
            {
                string? gk = a.TryGetProperty("gameKey", out var gkEl) && gkEl.ValueKind == JsonValueKind.String ? gkEl.GetString() : null;
                return await ImportExternalProfileAsync(ArgStr(a, "path"), gk);
            }

            case "profileCompare":
                return ProfileCompare(ArgStr(a, "a"), ArgStr(a, "b"));

            case "profileMerge":
            {
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                try { return await ProfileMergeAsync(ArgStr(a, "from"), ArgStr(a, "to")); }
                finally { Interlocked.Exchange(ref _busy, 0); Event("installProgress", new InstallProgressDto { Active = false }); }
            }

            case "configList":
                return ConfigList();

            case "configRead":
                return ConfigRead(ArgStr(a, "rel"));

            case "configSave":
                return ConfigSave(ArgStr(a, "rel"), ArgStr(a, "text"));

            case "configRestore":
                return ConfigRestore(ArgStr(a, "rel"));

            case "packsList":
                return PacksList();

            case "packImport":
                return PackImport(ArgStr(a, "kind"));

            case "packDelete":
                return PackDelete(ArgStr(a, "kind"), ArgStr(a, "name"));

            case "packsOpenFolder":
            {
                var pf = PackFolder(ArgStr(a, "kind"));
                Directory.CreateDirectory(pf);
                SafeOpenFolder(pf);
                return new SimpleResultDto { Ok = true, Message = pf };
            }

            case "predownload":
            {
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                try { return await PredownloadAsync(ArgStr(a, "sourceId"), ArgStrList(a, "modIds")); }
                finally { Interlocked.Exchange(ref _busy, 0); Event("installProgress", new InstallProgressDto { Active = false }); }
            }

            case "mcWorlds":
                return McWorlds();

            case "worldsBackups":
                return WorldsBackupsList();

            case "worldBackupNow":
                return WorldBackupNow(ArgStr(a, "world"));

            case "worldBackupRestore":
                return WorldBackupRestore(ArgStr(a, "world"), ArgStr(a, "name"));

            case "worldBackupDelete":
                return WorldBackupDelete(ArgStr(a, "world"), ArgStr(a, "name"));

            case "worldsOpenFolder":
            {
                var gW = NeedGame();
                var pW = ActiveProfileName(gW, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
                var dirW = Path.Combine(WorldBackups.WorldsRoot(gW.Key), HttpDownloader.SafeFileName(pW));
                Directory.CreateDirectory(dirW);
                SafeOpenFolder(dirW);
                return new SimpleResultDto { Ok = true, Message = dirW };
            }

            case "profileShareExport":
                return ProfileShareExport(ArgBool(a, "includeConfigs"), ArgBool(a, "saveFile"), ArgStr(a, "path"));

            case "profileSharePreview":
                return await ProfileSharePreviewAsync(ArgStr(a, "code"), ArgStr(a, "path"));

            case "profileShareImport":
            {
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("Une installation est déjà en cours.");
                try { return await ProfileShareImportAsync(ArgStr(a, "code"), ArgStr(a, "path"), ArgStr(a, "name"), ArgBool(a, "includeConfigs", true)); }
                finally { Interlocked.Exchange(ref _busy, 0); Event("installProgress", new InstallProgressDto { Active = false }); }
            }

            case "pickShareFile":
            {
                var sp = _host.PickOpenShare();
                return new SimpleResultDto { Ok = !string.IsNullOrWhiteSpace(sp), Message = sp ?? "" };
            }

            case "unityLoaderStatus":
                return UnityLoaderStatusForActive();

            case "unityLoaderVersions":
                return await UnityLoaderVersionsAsync();

            case "unityLoaderInstall":
            {
                if (Interlocked.CompareExchange(ref _packBusy, 1, 0) != 0) throw new InvalidOperationException("Une opération est déjà en cours.");
                try { return await UnityLoaderInstallAsync(ArgStr(a, "action"), ArgStr(a, "version")); }
                finally { Interlocked.Exchange(ref _packBusy, 0); }
            }

            case "importCurseForgeZip":
                return await ImportCurseForgeZipAsync(ArgStr(a, "path"));

            case "createPlayShortcut":
                return CreatePlayShortcut(ArgStr(a, "profile"));

            case "exportServerPack":
            {
                var gs = NeedGame();
                var pns = ActiveProfileName(gs, true) ?? throw new InvalidOperationException("Aucun profil à exporter.");
                var rawZ = ArgStr(a, "path");
                string zs;
                if (string.IsNullOrWhiteSpace(rawZ))
                {
                    zs = _host.PickSaveZip($"{gs.Key}-{pns}-serveur.mrpack") ?? "";
                    if (string.IsNullOrWhiteSpace(zs)) return new SimpleResultDto { Ok = false, Message = "" };
                    zs = NormalizeDialogExportPath(zs, "Export pack serveur");
                }
                else
                {
                    zs = ResolveRendererExportPath(rawZ, MrpackExportExtensions, "Export pack serveur");
                }
                return ExportMrpack(zs, server: true);
            }

            case "describe":
            {
                var g = NeedGame();
                bool vanilla = ArgBool(a, "vanilla");
                if (g.IsMinecraft) return DescribeMinecraft(g, vanilla);
                var dir = ActiveProfileDir(g) ?? "";
                return new LaunchDto
                {
                    Launched = false,
                    Command = Launcher.Describe(g, dir, vanilla),
                    Problems = LaunchCheck.Problems(g, dir.Length > 0 ? dir : null, vanilla)
                };
            }

            case "minecraftVersions":
                return MinecraftVersionsInfo();

            case "javaList":
                return JavaList();

            case "javaInstall":
            {
                if (Interlocked.CompareExchange(ref _javaBusy, 1, 0) != 0) throw new InvalidOperationException("Une installation de Java est déjà en cours.");
                _javaCts = new CancellationTokenSource();
                var javaCt = _javaCts.Token;
                try
                {
                    var major = ArgInt(a, "major", 0);
                    return await JavaInstallCommand(major, javaCt);
                }
                finally
                {
                    Interlocked.Exchange(ref _javaBusy, 0);
                    try { _javaCts?.Dispose(); } catch { }
                    _javaCts = null;
                }
            }

            case "javaCancel":
                try { _javaCts?.Cancel(); } catch { }
                return new SimpleResultDto { Ok = true, Message = "Annulation demandée." };

            case "javaUninstall":
            {
                var major = ArgInt(a, "major", 0);
                var msg = JavaRuntimes.Uninstall(major);
                return JavaList(msg);
            }

            case "javaOpenFolder":
            {
                var comp = JavaRuntimes.ComponentForMajor(ArgInt(a, "major", 0));
                var rtDir = Path.Combine(MinecraftLauncher.MinecraftDir(), "runtime", comp);
                if (comp.Length == 0 || !Directory.Exists(rtDir)) throw new InvalidOperationException("Dossier du runtime introuvable : " + rtDir);
                SafeOpenFolder(rtDir);
                return new SimpleResultDto { Ok = true, Message = rtDir };
            }

            case "gameCatalog":
            {
                var communities = await ThunderstoreSource.GetCommunitiesAsync(false);
                var configured = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in _settings.Games)
                    if (!g.IsMinecraft && !string.IsNullOrWhiteSpace(g.Community)) configured[g.Community.Trim().ToLowerInvariant()] = g.Key;
                var dto = new GameCatalogDto();
                foreach (var c in communities.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
                    dto.Items.Add(new GameCatalogItemDto { Identifier = c.Identifier, Name = c.Name, ConfiguredKey = configured.TryGetValue(c.Identifier.ToLowerInvariant(), out var k) ? k : null });
                return dto;
            }

            case "scanGames":
                return await ScanGamesAsync(ArgBool(a, "force"));

            case "applyScan":
                return ApplyScan(a);

            case "removeGame":
            case "deleteGame":
            {
                var key = ArgStr(a, "key");
                var g = _settings.Games.FirstOrDefault(x => x.Key == key);
                if (g != null)
                {
                    _settings.Games.Remove(g);
                    if (_settings.LastGameKey == key) _settings.LastGameKey = _settings.Games.FirstOrDefault()?.Key;
                    Save();
                }
                return BuildState();
            }

            case "browseExe":
            {
                var picked = _host.PickExe(ArgStr(a, "current"));
                if (!string.IsNullOrWhiteSpace(picked))
                {
                    var norm = GameSources.NormalizeExe(picked);
                    if (norm.Length > 0) _pickedExes.Add(norm);
                }
                return new SimpleResultDto { Ok = !string.IsNullOrWhiteSpace(picked), Message = picked ?? "" };
            }

            case "pickFile":
            {
                var path = _host.PickFolder(ArgStr(a, "start"));
                return new SimpleResultDto { Ok = !string.IsNullOrWhiteSpace(path), Message = path ?? "" };
            }

            case "detectExe":
                return DetectExe(ArgStr(a, "exe"));

            case "verifyCommunity":
                return await VerifyCommunityAsync(ArgStr(a, "slug"));

            case "communities":
            {
                var list = await ThunderstoreSource.GetCommunitiesAsync(false);
                return list.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(c => new CommunityOptionDto { Identifier = c.Identifier, Name = c.Name }).ToList();
            }

            case "saveGame":
                return SaveGame(a);

            case "nexusStatus":
                return NexusStatus();

            case "saveNexusKey":
                return await SaveNexusKeyAsync(ArgStr(a, "key"));

            case "nexusVerifyKey":
                return await VerifyNexusKeyAsync();

            case "nexusGames":
                return await NexusGamesAsync();

            case "nexusRegisterProtocol":
                return NexusRegisterProtocol();

            case "nexusUiReady":
                return NexusUiReady();

            case "saveSettings":
            {
                if (a.TryGetProperty("autoScan", out var auto) && (auto.ValueKind == JsonValueKind.True || auto.ValueKind == JsonValueKind.False))
                    _settings.AutoScan = auto.GetBoolean();
                if (a.TryGetProperty("autoCheckUpdates", out var acu) && (acu.ValueKind == JsonValueKind.True || acu.ValueKind == JsonValueKind.False))
                    _settings.AutoCheckUpdates = acu.GetBoolean();
                if (a.TryGetProperty("autoCheckAppUpdates", out var acau) && (acau.ValueKind == JsonValueKind.True || acau.ValueKind == JsonValueKind.False))
                    _settings.AutoCheckAppUpdates = acau.GetBoolean();
                if (a.TryGetProperty("curseForgeKey", out var keyEl) && keyEl.ValueKind == JsonValueKind.String)
                {
                    var key = (keyEl.GetString() ?? "").Trim();
                    if (key.Length == 0) CurseForgeKeyStore.Delete();
                    else CurseForgeKeyStore.Save(key);
                    _settings.CurseForgeApiKey = null;
                    CurseForgeSource.SetApiKey(CurseForgeKeyStore.GetKey());
                }
                if (a.TryGetProperty("worldBackups", out var wbEl) && (wbEl.ValueKind == JsonValueKind.True || wbEl.ValueKind == JsonValueKind.False))
                    _settings.WorldBackups = wbEl.GetBoolean();
                if (a.TryGetProperty("worldBackupKeep", out var wbkEl) && wbkEl.ValueKind == JsonValueKind.Number && wbkEl.TryGetInt32(out var wbk))
                    _settings.WorldBackupKeep = Math.Clamp(wbk, 1, 30);
                if (a.TryGetProperty("worldBackupMaxMb", out var wbmEl) && wbmEl.ValueKind == JsonValueKind.Number && wbmEl.TryGetInt32(out var wbm))
                    _settings.WorldBackupMaxMb = Math.Clamp(wbm, 0, 20000);
                if (a.TryGetProperty("priceEnabled", out var pEnabledEl) && (pEnabledEl.ValueKind == JsonValueKind.True || pEnabledEl.ValueKind == JsonValueKind.False))
                    _settings.PriceEnabled = pEnabledEl.GetBoolean();
                if (a.TryGetProperty("priceSteamEnabled", out var pSteamEl) && (pSteamEl.ValueKind == JsonValueKind.True || pSteamEl.ValueKind == JsonValueKind.False))
                    _settings.PriceSteamEnabled = pSteamEl.GetBoolean();
                if (a.TryGetProperty("priceCountry", out var pCountryEl) && pCountryEl.ValueKind == JsonValueKind.String)
                    _settings.PriceCountry = PriceSettings.NormalizeCountry(pCountryEl.GetString());
                if (a.TryGetProperty("priceProviderOrder", out var pOrderEl) && pOrderEl.ValueKind == JsonValueKind.Array)
                {
                    var order = new List<string>();
                    foreach (var item in pOrderEl.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.String) order.Add(item.GetString() ?? "");
                    _settings.PriceProviderOrder = PriceSettings.NormalizeProviderOrder(order);
                }
                if (a.TryGetProperty("itadKey", out var itadKeyEl) && itadKeyEl.ValueKind == JsonValueKind.String)
                {
                    var itadKey = (itadKeyEl.GetString() ?? "").Trim();
                    try
                    {
                        if (itadKey.Length == 0) ItadKeyStore.Delete();
                        else ItadKeyStore.Save(itadKey);
                    }
                    catch
                    {
                        // Ne jamais journaliser la cle ni l'exception DPAPI brute.
                        AppPaths.Log("Cle API IsThereAnyDeal : enregistrement DPAPI impossible (" + (itadKey.Length == 0 ? "suppression" : "ecriture") + ").");
                        throw new InvalidOperationException("Clé API IsThereAnyDeal refusée.");
                    }
                }
                Save();
                return BuildState();
            }

            case "setFavorite":
            {
                var favKey = ArgStr(a, "sourceId") + "|" + ArgStr(a, "modId");
                bool favorite = ArgBool(a, "favorite");
                int idx = _settings.Favorites.FindIndex(f => f.Equals(favKey, StringComparison.OrdinalIgnoreCase));
                if (favorite && idx < 0) _settings.Favorites.Add(favKey);
                else if (!favorite && idx >= 0) _settings.Favorites.RemoveAt(idx);
                Save();
                return BuildState();
            }

            case "openLog":
                // OpenUrl n'accepte plus de chemin local : on ouvre le dossier qui contient le journal.
                SafeOpenFolder(AppPaths.Root);
                return new SimpleResultDto();

            case "openDataFolder":
                SafeOpenFolder(AppPaths.Root);
                return new SimpleResultDto();

            case "openUrl":
            {
                var url = ArgStr(a, "url");
                if (!BridgeSecurity.TryGetSafeHttpUri(url, out _, out var urlReason))
                {
                    AppPaths.Log("Ouverture URL refusee : " + urlReason + ".");
                    throw new InvalidOperationException("URL refusee : " + urlReason + ".");
                }
                _host.OpenUrl(url.Trim());
                return new SimpleResultDto();
            }

            case "openGameFolder":
            {
                var g = _settings.Games.FirstOrDefault(x => x.Key == ArgStr(a, "key")) ?? ActiveGame();
                if (g != null && !string.IsNullOrWhiteSpace(g.Exe)) SafeOpenFolder(Path.GetDirectoryName(g.Exe) ?? "");
                return new SimpleResultDto();
            }

            case "openModDownloadsFolder":
                return OpenModDownloadsFolder();

            case "runPendingInstaller":
                return RunPendingInstaller();

            case "restoreInjection":
            {
                var g = NeedGame();
                var count = InjectionManager.RestoreInjection(g);
                return new SimpleResultDto { Ok = count > 0, Count = count, Message = count > 0 ? $"{count} élément(s) restauré(s)." : "Aucune injection KiwiHub à retirer pour ce jeu." };
            }

            case "cleanInterop":
            {
                var g = NeedGame();
                var layout = Loaders.For(g);
                if (string.IsNullOrWhiteSpace(layout.InteropDir)) return new SimpleResultDto { Ok = false, Message = "Ce loader n'utilise pas de dossier interop." };
                var pname = ActiveProfileName(g, true);
                if (pname == null) return new SimpleResultDto { Ok = false, Message = "Aucun profil sélectionné." };
                var interop = Path.Combine(ProfileManager.Dir(g, pname), layout.InteropDir);
                if (!Directory.Exists(interop)) return new SimpleResultDto { Ok = false, Message = "Pas de dossier interop dans ce profil (rien à faire)." };
                Directory.Delete(interop, true);
                return new SimpleResultDto { Ok = true, Message = "Dossier interop supprimé. Il sera régénéré au prochain lancement." };
            }

            case "checkAppUpdate":
                return await CheckAppUpdateAsync(a);

            case "downloadAppUpdate":
                return await DownloadAppUpdateAsync();

            case "applyAppUpdate":
                return ApplyAppUpdate();

            case "markAppNotesSeen":
                return MarkAppNotesSeen();

            case "library":
                return BuildLibraryState();

            case "libraryLaunch":
                return LibraryLaunchCommand(a);

            case "libraryOpenFolder":
                return LibraryOpenFolderCommand(a);

            case "libraryOpenInLauncher":
                return LibraryOpenInLauncherCommand(a);

            case "libraryInstall":
                return LibraryInstallCommand(a);

            case "librarySetFavorite":
                return LibrarySetFavoriteCommand(a);

            case "priceGet":
            {
                var key = ArgStr(a, "key");
                var g = _settings.Games.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                var name = g?.Name ?? ArgStr(a, "name");
                int? steamId = g?.SteamAppId;
                if (steamId == null && a.TryGetProperty("steamAppId", out var sidEl))
                {
                    if (sidEl.ValueKind == JsonValueKind.Number && sidEl.TryGetInt32(out var sidNum) && sidNum > 0) steamId = sidNum;
                    else if (sidEl.ValueKind == JsonValueKind.String && int.TryParse((sidEl.GetString() ?? "").Trim(), out var sidStr) && sidStr > 0) steamId = sidStr;
                }
                var target = new PriceLookupTarget { Key = g?.Key ?? key, Name = name, SteamAppId = steamId };
                return await Prices.GetAsync(_settings, target);
            }

            case "priceOpenOffer":
            {
                var offerUrl = ArgStr(a, "url");
                var provider = ArgStr(a, "provider").Trim().ToLowerInvariant();
                if (!PriceLinks.TryValidate(offerUrl, provider, out _))
                {
                    AppPaths.Log("Ouverture offre refusee (fournisseur " + (provider.Length > 0 ? provider : "inconnu") + ").");
                    throw new InvalidOperationException("Lien d'offre refuse.");
                }
                // Toujours le navigateur par defaut, jamais le WebView2 du module Web.
                _host.OpenUrl(offerUrl.Trim());
                return new SimpleResultDto();
            }

            case "priceClearCache":
            {
                var removed = Prices.ClearCache();
                return new SimpleResultDto { Ok = true, Count = removed, Message = "Cache des prix vidé." };
            }

            case "promotionsCatalog":
                return await PromotionsCatalogCommandAsync(a);

            case "promotionsGame":
                return await PromotionsGameCommandAsync(a);

            case "promotionsWatchCheck":
                return await PromotionsWatchCheckCommandAsync();

            case "promotionsWatchAdd":
                return PromotionsWatchAddCommand(a);

            case "promotionsWatchRemove":
                return PromotionsWatchRemoveCommand(a);

            default:
                if (IsWebCommand(cmd)) return await DispatchWebAsync(cmd, a);
                throw new InvalidOperationException("Commande inconnue : " + cmd);
        }
    }

    // -----------------------------------------------------------------------
    // Etat
    // -----------------------------------------------------------------------

    private GameConfig NeedGame() => ActiveGame() ?? throw new InvalidOperationException("Aucun jeu sélectionné.");
    private GameConfig? ActiveGame() => _settings.Games.FirstOrDefault(g => g.Key == _settings.LastGameKey) ?? _settings.Games.FirstOrDefault();
    private void Save() { try { _save(_settings); } catch (Exception ex) { AppPaths.Log("Sauvegarde settings : " + ex.Message); } }

    private LaunchDto LaunchConfigured(GameConfig g, bool vanilla, bool force, string? world)
    {
        if (g.IsMinecraft) return LaunchMinecraft(g, vanilla, force, world ?? "");
        // L'autorisation de l'executable est verifiee avant et independamment de force :
        // force=true ne fait que confirmer les avertissements de LaunchCheck (anti-triche, mods...).
        if (!BridgeSecurity.IsSafeExecutablePath(g.Exe, out _)) return new LaunchDto { Launched = false, Error = "Exécutable refusé : " + g.Exe, Blocking = true, Problems = new List<string> { "Exécutable refusé : " + g.Exe } };
        if (!File.Exists(g.Exe)) return new LaunchDto { Launched = false, Error = "Exécutable introuvable : " + g.Exe, Blocking = true, Problems = new List<string> { "Exécutable introuvable : " + g.Exe } };
        string profileDir = vanilla ? (ActiveProfileDir(g) ?? "") : EnsureProfileDir(g);
        var problems = LaunchCheck.Problems(g, profileDir.Length > 0 ? profileDir : null, vanilla);
        if (problems.Count > 0 && !force) return new LaunchDto { Launched = false, Problems = problems };
        var command = Launcher.Describe(g, profileDir, vanilla);
        var proc = Launcher.Launch(g, profileDir, vanilla);
        var unityLog = new[] { Path.Combine(profileDir, "BepInEx", "LogOutput.log"), Path.Combine(profileDir, "MelonLoader", "Latest.log") }.FirstOrDefault(File.Exists)
                       ?? Path.Combine(profileDir, "BepInEx", "LogOutput.log");
        StartGameWatch(proc, g.Name, Path.GetFileName(profileDir), unityLog);
        return new LaunchDto { Launched = true, Command = command };
    }

    private string? NormalizeActiveProfile(GameConfig g)
    {
        var list = ProfileManager.List(g);
        if (g.LastProfile != null && list.Contains(g.LastProfile)) return g.LastProfile;
        var first = list.FirstOrDefault();
        if (g.LastProfile != first)
        {
            g.LastProfile = first;
            Save();
        }
        return first;
    }

    private string? ActiveProfileName(GameConfig g, bool persistFallback) => persistFallback ? NormalizeActiveProfile(g) : (g.LastProfile != null && ProfileManager.List(g).Contains(g.LastProfile) ? g.LastProfile : ProfileManager.List(g).FirstOrDefault());

    private string? ActiveProfileDir(GameConfig g)
    {
        var p = ActiveProfileName(g, true);
        return p == null ? null : ProfileManager.Dir(g, p);
    }

    private string NeedProfileDir(GameConfig g) => ActiveProfileDir(g) ?? throw new InvalidOperationException("Aucun profil sélectionné pour ce jeu.");

    private string EnsureProfileDir(GameConfig g)
    {
        var dir = ActiveProfileDir(g);
        if (dir != null && Directory.Exists(dir)) return dir;
        var list = ProfileManager.List(g);
        var name = list.Count > 0 ? list[0] : "default";
        if (list.Count == 0) ProfileManager.Create(g, name);
        g.LastProfile = name;
        Save();
        return ProfileManager.Dir(g, name);
    }

    private string ValidateNewProfile(GameConfig g, string raw)
    {
        var name = (raw ?? "").Trim();
        var error = ProfileManager.ValidateName(name);
        if (error != null) throw new InvalidOperationException(error);
        if (Directory.Exists(ProfileManager.Dir(g, name))) throw new InvalidOperationException("Ce profil existe déjà.");
        return name;
    }

    public AppStateDto BuildState()
    {
        bool dirty = false;
        if (_settings.Games.Count == 0) _settings.LastGameKey = null;
        else if (_settings.Games.All(g => g.Key != _settings.LastGameKey))
        {
            _settings.LastGameKey = _settings.Games[0].Key;
            dirty = true;
        }

        var games = new List<GameInfoDto>();
        foreach (var g in _settings.Games) games.Add(BuildGameInfo(g, ref dirty));
        if (dirty) Save();
        var active = ActiveGame();
        return new AppStateDto
        {
            Version = AppVersion,
            Games = games,
            ActiveGameKey = active?.Key,
            ActiveProfile = active == null ? null : games.First(x => x.Key == active.Key).ActiveProfile,
            Favorites = _settings.Favorites.ToList(),
            Settings = BuildSettings(),
            Modules = BuildModules(),
            WebPrefs = BuildWebPrefs(),
            ReleaseNotes = ReleaseNotes.Current
        };
    }

    private GameInfoDto BuildGameInfo(GameConfig g, ref bool dirty)
    {
        var layout = Loaders.For(g);
        var list = ProfileManager.List(g);
        string? active = g.LastProfile != null && list.Contains(g.LastProfile) ? g.LastProfile : list.FirstOrDefault();
        if (active != g.LastProfile)
        {
            g.LastProfile = active;
            dirty = true;
        }
        var profiles = new List<ProfileInfoDto>();
        foreach (var name in list)
        {
            List<InstalledMod> mods;
            try { mods = InstalledStore.Load(ProfileManager.Dir(g, name)); }
            catch { mods = new(); }
            profiles.Add(new ProfileInfoDto { Name = name, Mods = mods.Count, Enabled = mods.Count(m => m.Enabled), Active = name == active });
        }
        return new GameInfoDto
        {
            Key = g.Key,
            Name = g.Name,
            Exe = g.Exe,
            ExeExists = File.Exists(g.Exe),
            Kind = g.IsMinecraft ? "minecraft" : "thunderstore",
            LoaderId = layout.Id,
            LoaderName = layout.DisplayName,
            Community = g.Community ?? "",
            Origin = g.Origin ?? "",
            OriginLabel = GameSources.OriginLabel(g.Origin),
            Engine = g.Engine ?? "",
            EngineLabel = string.IsNullOrWhiteSpace(g.Engine) ? "Inconnu" : g.Engine,
            AntiCheat = g.AntiCheat ?? "",
            SteamAppId = g.SteamAppId,
            SteamMode = (int)g.SteamMode,
            MinecraftLoader = g.MinecraftLoader,
            MinecraftVersion = g.MinecraftVersion ?? "",
            MinecraftLaunchVersion = g.MinecraftLaunchVersion ?? "",
            MinecraftUsername = g.MinecraftUsername ?? "",
            MinecraftMemoryMb = g.MinecraftMemoryMb,
            MinecraftJavaPath = g.MinecraftJavaPath ?? "",
            MinecraftJvmArgs = g.MinecraftJvmArgs ?? "",
            ModrinthProjectType = g.ModrinthProjectType ?? "mod",
            NexusGameDomain = g.NexusGameDomain ?? "",
            CurseForgeGameId = g.CurseForgeGameId,
            CurseForgeClassId = g.CurseForgeClassId,
            LaunchModdedArgs = g.LaunchModdedArgs ?? "",
            LaunchVanillaArgs = g.LaunchVanillaArgs ?? "",
            ProfileRoot = g.ProfileRoot ?? "",
            LastProfile = g.LastProfile,
            Profiles = profiles,
            ActiveProfile = active,
            Sources = ModSources.ForGame(g).Select(s => new SourceInfoDto { Id = s.Id, Name = s.DisplayName }).ToList(),
            IsMinecraft = g.IsMinecraft,
            IsModdable = g.IsMinecraft || layout.Id != Loaders.None.Id,
            ArtworkDataUrl = GameArtwork.GetDataUrl(g)
        };
    }

    private SettingsInfoDto BuildSettings() => new()
    {
        AutoScan = _settings.AutoScan,
        AutoCheckUpdates = _settings.AutoCheckUpdates,
        AutoCheckAppUpdates = _settings.AutoCheckAppUpdates,
        LastSeenAppNotesVersion = _settings.LastSeenAppNotesVersion,
        LastAppUpdateCheckUtc = _settings.LastAppUpdateCheckUtc?.ToString("o"),
        CfKeySet = CurseForgeKeyStore.HasKey,
        NexusKeySet = NexusKeyStore.HasKey,
        NexusKeyState = _nexusKeyState,
        NexusDownloadMode = _nexusDownloadMode,
        Version = AppVersion,
        DataRoot = AppPaths.Root,
        LogFile = AppPaths.LogFile,
        ScanCacheCount = _settings.ScanCache.Count,
        IgnoredCount = _settings.ScanIgnored.Count,
        LastDeepScan = _settings.LastDeepScanUtc?.ToString("o"),
        WorldBackups = _settings.WorldBackups,
        WorldBackupKeep = _settings.WorldBackupKeep,
        WorldBackupMaxMb = _settings.WorldBackupMaxMb,
        ModSources = ModSources.All.Select(s => new SourceInfoDto { Id = s.Id, Name = s.DisplayName }).ToList(),
        PriceEnabled = _settings.PriceEnabled,
        PriceCountry = PriceSettings.NormalizeCountry(_settings.PriceCountry),
        PriceProviderOrder = PriceSettings.NormalizeProviderOrder(_settings.PriceProviderOrder),
        PriceSteamEnabled = _settings.PriceSteamEnabled,
        ItadKeySet = ItadKeyStore.HasKey
    };

    private InstalledPayloadDto BuildInstalled()
    {
        var g = ActiveGame();
        if (g == null) return new InstalledPayloadDto();
        var pname = ActiveProfileName(g, true);
        if (pname == null) return new InstalledPayloadDto();
        var dir = ProfileManager.Dir(g, pname);
        var mods = InstalledStore.Load(dir)
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Select(m => new InstalledItemDto
            {
                Name = m.Name,
                FullName = m.FullName,
                ProjectId = m.EffectiveProjectId,
                Source = m.Source,
                SourceName = ModSources.DisplayName(m.Source),
                Version = m.VersionNumber,
                FileId = m.FileId ?? "",
                Author = m.Author ?? "",
                PageUrl = m.PageUrl ?? "",
                Enabled = m.Enabled,
                Pinned = m.Pinned,
                Files = m.Files.ToList(),
                InstalledAt = m.InstalledAt
            }).ToList();
        var meta = ProfileMeta.Load(dir);
        return new InstalledPayloadDto
        {
            Mods = mods,
            Profile = pname,
            PackName = string.IsNullOrWhiteSpace(meta?.PackName) ? null : meta!.PackName,
            PackVersion = string.IsNullOrWhiteSpace(meta?.PackVersion) ? null : meta!.PackVersion,
            LaunchVersion = string.IsNullOrWhiteSpace(meta?.LaunchVersion) ? null : meta!.LaunchVersion
        };
    }

    // -----------------------------------------------------------------------
    // Catalogue et details
    // -----------------------------------------------------------------------

    private CatalogMod? CatalogModFor(GameConfig game, IModSource source, string modId)
    {
        lock (_sync)
        {
            if (_catalogResult != null && _catalogGameKey == game.Key && _catalogSourceId == source.Id)
                return _catalogResult.Mods.FirstOrDefault(m => m.Id.Equals(modId, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    private List<CatalogMod> CatalogFor(GameConfig game, IModSource source)
    {
        lock (_sync)
        {
            if (_catalogResult != null && _catalogGameKey == game.Key && _catalogSourceId == source.Id) return _catalogResult.Mods;
        }
        return new List<CatalogMod>();
    }

    private async Task<CatalogVersion?> LatestAsync(GameConfig game, IModSource source, CatalogMod mod)
    {
        if (mod.Latest != null) return mod.Latest;
        var key = source.Id + "|" + mod.Id;
        lock (_sync)
        {
            if (_latestCache.TryGetValue(key, out var cached)) return cached;
        }
        try { await source.GetVersionsAsync(game, mod, CancellationToken.None); }
        catch (Exception ex) { AppPaths.Log($"Versions {mod.SourceId}/{mod.Id} : {ex.Message}"); }
        var latest = mod.Latest;
        lock (_sync) { _latestCache[key] = latest; }
        return latest;
    }

    private async Task<CatalogPayloadDto> LoadCatalogAsync(GameConfig game, string wantedSource, bool force, CatalogSearchRequest? search = null)
    {
        var sources = ModSources.ForGame(game);
        if (sources.Count == 0)
        {
            return new CatalogPayloadDto
            {
                GameKey = game.Key,
                Message = "Ce jeu n'a pas de catalogue : ajoute une communaute Thunderstore (Modifier le jeu) ou utilise les mods locaux."
            };
        }
        var chosen = sources.FirstOrDefault(s => s.Id.Equals(wantedSource, StringComparison.OrdinalIgnoreCase)) ?? sources[0];
        var req = (search ?? new CatalogSearchRequest()).Clone();
        req.Page = Math.Max(1, req.Page);
        req.PageSize = Math.Clamp(req.PageSize <= 0 ? 24 : req.PageSize, 1, 50);
        if (search == null)
        {
            if (game.IsMinecraft && !string.IsNullOrWhiteSpace(game.MinecraftLoader)) req.Loaders = new() { game.MinecraftLoader.Trim().ToLowerInvariant() };
            if (game.IsMinecraft && !string.IsNullOrWhiteSpace(game.ModrinthProjectType)) req.ContentTypes = new() { game.ModrinthProjectType.Trim().ToLowerInvariant() };
        }
        if (chosen.Id == "curseforge" && !CurseForgeSource.HasApiKey)
        {
            return new CatalogPayloadDto
            {
                GameKey = game.Key, SourceId = chosen.Id, Page = req.Page, PageSize = req.PageSize,
                NeedsKey = true, SettingsTarget = chosen.Id, Capabilities = chosen.Capabilities,
                Message = "Cle API CurseForge absente. Renseigne-la dans Reglages (champ masque) pour rechercher dans le catalogue CurseForge."
            };
        }
        if (chosen.Id == "nexus" && !NexusKeyStore.HasKey)
        {
            return new CatalogPayloadDto
            {
                GameKey = game.Key, SourceId = chosen.Id, Page = req.Page, PageSize = req.PageSize,
                NeedsKey = true, SettingsTarget = chosen.Id, Capabilities = chosen.Capabilities,
                Message = "Cle API Nexus Mods absente. Renseigne-la dans Reglages (champ masque, stockage securise DPAPI) pour rechercher dans le catalogue Nexus."
            };
        }
        _catalogCts?.Cancel();
        _catalogCts?.Dispose();
        _catalogCts = new CancellationTokenSource();
        var ct = _catalogCts.Token;
        var result = search == null ? await chosen.GetCatalogAsync(game, force, ct) : await chosen.SearchAsync(game, req, ct);
        lock (_sync)
        {
            _catalogGameKey = game.Key;
            _catalogSourceId = chosen.Id;
            _catalogResult = result;
            _latestCache.Clear();
        }
        var mods = new List<CatalogItemDto>(result.Mods.Count);
        foreach (var m in result.Mods)
        {
            var latest = m.Latest;
            string? compat = null;
            try { compat = chosen.CompatibilityError(game, m, latest); }
            catch { }
            mods.Add(new CatalogItemDto
            {
                SourceId = chosen.Id,
                Id = m.Id,
                Name = m.Name,
                Author = m.Author,
                Summary = m.Summary ?? "",
                IconUrl = m.IconUrl ?? "",
                PageUrl = m.PageUrl,
                Updated = m.Updated,
                Created = m.Created,
                Downloads = m.Downloads,
                Categories = m.Categories,
                Deprecated = m.Deprecated,
                Nsfw = m.Nsfw,
                ServerUnsupported = m.ServerUnsupported,
                GameVersions = m.GameVersions,
                Version = latest?.Version ?? m.DisplayVersion,
                FileSize = latest?.FileSize ?? 0,
                Incompatible = compat != null,
                Compatibility = compat ?? ""
            });
        }
        return new CatalogPayloadDto
        {
            GameKey = game.Key,
            SourceId = chosen.Id,
            Message = result.Message,
            Offline = result.Offline,
            FromCache = result.FromCache,
            Stale = result.Stale,
            Page = result.Page,
            PageSize = result.PageSize,
            TotalHits = result.TotalHits,
            HasMore = result.HasMore,
            Capabilities = chosen.Capabilities,
            CategoryOptions = result.CategoryOptions.Select(c => new CatalogCategoryOptionDto { Id = c.Id, Name = c.Name }).ToList(),
            Mods = mods
        };
    }

    private async Task<ModDetailsDto> LoadDetailsAsync(GameConfig game, string sourceId, string modId)
    {
        var source = ModSources.Get(sourceId) ?? throw new InvalidOperationException("Source de mods inconnue.");
        var mod = CatalogModFor(game, source, modId) ?? await source.GetModAsync(game, modId) ?? throw new InvalidOperationException("Mod introuvable dans le catalogue.");
        var latest = await LatestAsync(game, source, mod);
        var details = await source.GetDetailsAsync(game, mod, latest);

        var versions = mod.Versions.Take(40).Select(v => new ModVersionDto
        {
            Version = v.Version,
            Date = v.DateCreated,
            Size = v.FileSize,
            GameVersion = v.GameVersion ?? ""
        }).ToList();
        if (versions.Count == 0 && latest != null)
            versions.Add(new ModVersionDto { Version = latest.Version, Date = latest.DateCreated, Size = latest.FileSize, GameVersion = latest.GameVersion ?? "" });

        var catalog = CatalogFor(game, source);
        var installed = new List<InstalledMod>();
        var dir = ActiveProfileDir(game);
        if (dir != null && Directory.Exists(dir)) installed = InstalledStore.Load(dir);

        var deps = new List<DependencyDto>();
        if (latest != null)
        {
            foreach (var raw in latest.Dependencies)
            {
                var resolved = source.ResolveDependencyId(catalog, raw) ?? raw;
                var depMod = catalog.FirstOrDefault(x => x.Id.Equals(resolved, StringComparison.OrdinalIgnoreCase));
                var name = depMod?.Name ?? (source.Id == "thunderstore" ? raw : "#" + resolved);
                bool IsInstalled(InstalledMod i) => i.Source.Equals(source.Id, StringComparison.OrdinalIgnoreCase)
                    && (i.EffectiveProjectId.Equals(resolved, StringComparison.OrdinalIgnoreCase)
                        || (source.Id == "thunderstore" && raw.StartsWith(i.EffectiveProjectId + "-", StringComparison.OrdinalIgnoreCase)));
                var inst = installed.FirstOrDefault(IsInstalled);
                deps.Add(new DependencyDto { Id = resolved, Name = name, Installed = inst != null, Version = inst?.VersionNumber ?? "" });
            }
        }

        string? compat = null;
        try { compat = source.CompatibilityError(game, mod, latest); } catch { }

        return new ModDetailsDto
        {
            ModId = mod.Id,
            SourceId = source.Id,
            Markdown = details.Markdown ?? "",
            SourceUrl = details.SourceUrl ?? mod.PageUrl,
            Images = details.Images ?? new(),
            Versions = versions,
            LatestVersion = latest?.Version ?? mod.DisplayVersion,
            Dependencies = deps,
            Compatible = compat == null,
            Compatibility = compat ?? "",
            PageUrl = mod.PageUrl
        };
    }

    // -----------------------------------------------------------------------
    // Minecraft : versions installees, lancement direct
    // -----------------------------------------------------------------------

    public sealed class McVersionDto
    {
        public string Id { get; set; } = "";
        public string McVersion { get; set; } = "";
        public string Loader { get; set; } = "Vanilla";
        public bool IsModded { get; set; }
        public int JavaMajor { get; set; }
        public string JavaComponent { get; set; } = "";
        public bool JavaAvailable { get; set; }
    }

    public sealed class MinecraftVersionsDto
    {
        public string McDir { get; set; } = "";
        public bool McDirExists { get; set; }
        public List<McVersionDto> Versions { get; set; } = new();
        public List<int> Javas { get; set; } = new();
        public List<JavaRuntimeDto> JavaList { get; set; } = new();
        public int SystemRamMb { get; set; }
        public string DefaultUsername { get; set; } = "";
        public string DefaultLaunchVersion { get; set; } = "";
    }

    private static MinecraftVersionsDto MinecraftVersionsInfo()
    {
        var dir = MinecraftLauncher.MinecraftDir();
        var versions = MinecraftLauncher.GetVersions();
        var javas = MinecraftLauncher.GetJavas();
        var dto = new MinecraftVersionsDto
        {
            McDir = dir,
            McDirExists = Directory.Exists(Path.Combine(dir, "versions")),
            Javas = javas.Select(j => j.Major).Distinct().OrderByDescending(m => m).ToList(),
            JavaList = javas.Select(ToJavaRuntimeDto).ToList(),
            SystemRamMb = SystemRamMb,
            DefaultUsername = MinecraftLauncher.DefaultUsername()
        };
        foreach (var v in versions)
        {
            dto.Versions.Add(new McVersionDto
            {
                Id = v.Id,
                McVersion = v.McVersion,
                Loader = v.Loader,
                IsModded = v.IsModded,
                JavaMajor = v.JavaMajor,
                JavaComponent = v.JavaComponent,
                JavaAvailable = javas.Any(j => j.Major == v.JavaMajor)
            });
        }
        return dto;
    }

    public sealed class JavaRuntimeDto
    {
        public int Major { get; set; }
        public string Version { get; set; } = "";
        public string Path { get; set; } = "";
        public string Source { get; set; } = "";
        public string Component { get; set; } = "";
        public bool Managed { get; set; }
    }

    public sealed class JavaMajorDto
    {
        public int Major { get; set; }
        public string Component { get; set; } = "";
        public bool Required { get; set; }
        public List<string> Versions { get; set; } = new();
        public bool Available { get; set; }
        public bool Managed { get; set; }
        public JavaRuntimeDto? Runtime { get; set; }
    }

    public sealed class JavaListDto
    {
        public string McDir { get; set; } = "";
        public int McVersions { get; set; }
        public int SystemRamMb { get; set; }
        public List<JavaMajorDto> Majors { get; set; } = new();
        public List<JavaRuntimeDto> Runtimes { get; set; } = new();
        public string Message { get; set; } = "";
    }

    private static int SystemRamMb => (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024));

    private JavaListDto JavaList(string message = "")
    {
        var versions = MinecraftLauncher.GetVersions();
        var javas = MinecraftLauncher.GetJavas();
        var dto = new JavaListDto { McDir = MinecraftLauncher.MinecraftDir(), McVersions = versions.Count, SystemRamMb = SystemRamMb, Message = message };
        var majors = new SortedSet<int>(JavaRuntimes.SupportedMajors);
        foreach (var v in versions) majors.Add(v.JavaMajor);
        foreach (var major in majors)
        {
            if (major <= 0) continue;
            var req = versions.Where(v => v.JavaMajor == major).ToList();
            var match = javas.Where(j => j.Major == major).OrderBy(j => j.Managed ? 0 : j.Source == "Minecraft Runtime" ? 1 : j.Source == "JAVA_HOME" ? 2 : 3).FirstOrDefault();
            dto.Majors.Add(new JavaMajorDto
            {
                Major = major,
                Component = JavaRuntimes.ComponentForMajor(major),
                Required = req.Count > 0,
                Versions = req.Select(v => v.Id).ToList(),
                Available = match != null,
                Managed = match?.Managed == true,
                Runtime = match == null ? null : ToJavaRuntimeDto(match)
            });
        }
        dto.Runtimes = javas.Select(ToJavaRuntimeDto).ToList();
        return dto;
    }

    private static JavaRuntimeDto ToJavaRuntimeDto(McJavaInfo j) => new()
    {
        Major = j.Major,
        Version = j.Version,
        Path = j.Path,
        Source = j.Source,
        Component = j.Component,
        Managed = j.Managed
    };

    private async Task<JavaListDto> JavaInstallCommand(int major, CancellationToken ct)
    {
        if (major <= 0) throw new InvalidOperationException("Version de Java invalide.");
        var progress = new ProgressProxy<JavaInstallProgress>(p => Event("javaProgress", p));
        try { await JavaRuntimes.InstallAsync(major, progress, ct); }
        catch (OperationCanceledException)
        {
            Event("javaProgress", new JavaInstallProgress { Active = false, Major = major, Step = "Installation annulée", Error = "Opération annulée." });
            throw;
        }
        catch (Exception ex)
        {
            AppPaths.Log($"Installation Java {major} impossible : {ex.Message}");
            Event("javaProgress", new JavaInstallProgress { Active = false, Major = major, Step = "Échec", Error = ex.Message });
            throw;
        }
        return JavaList($"Java {major} installé.");
    }

    private LaunchDto DescribeMinecraft(GameConfig game, bool vanilla)
    {
        var dir = ActiveProfileDir(game) ?? Path.Combine(Path.GetTempPath(), "kiwihub-mc-describe");
        var problems = new List<string>();
        string? command = null;
        var mcStep = new ProgressProxy<string>(s => Event("mcProgress", new { active = true, title = "Préparation de Minecraft", step = s }));
        try
        {
            var plan = MinecraftLauncher.Resolve(game, dir, vanilla, s => mcStep.Report(s));
            command = plan.DisplayCommand;
            if (!vanilla)
            {
                problems.AddRange(LaunchCheck.Problems(game, ActiveProfileDir(game), false));
                problems.AddRange(plan.Notes);
            }
        }
        catch (Exception ex)
        {
            problems.Add(ex.Message);
        }
        finally { Event("mcProgress", new { active = false, title = "", step = "" }); }
        return new LaunchDto { Launched = false, Command = command, Problems = problems };
    }

    private LaunchDto LaunchMinecraft(GameConfig game, bool vanilla, bool force, string? quickPlayWorld = null)
    {
        string profileDir;
        try { profileDir = EnsureProfileDir(game); }
        catch (Exception ex) { return new LaunchDto { Launched = false, Error = ex.Message, Blocking = true }; }
        var problems = new List<string>();
        string? blockingError = null;
        McLaunchPlan? plan = null;
        var mcStep = new ProgressProxy<string>(s => Event("mcProgress", new { active = true, title = "Préparation de Minecraft", step = s }));
        try
        {
            plan = MinecraftLauncher.Resolve(game, profileDir, vanilla, s => mcStep.Report(s), string.IsNullOrWhiteSpace(quickPlayWorld) ? null : quickPlayWorld);
            if (!vanilla)
            {
                problems.AddRange(LaunchCheck.Problems(game, profileDir, false));
                problems.AddRange(plan.Notes);
            }
        }
        catch (Exception ex) { blockingError = ex.Message; }
        finally { Event("mcProgress", new { active = false, title = "", step = "" }); }
        if (blockingError != null) return new LaunchDto { Launched = false, Error = blockingError, Problems = new List<string> { blockingError }, Blocking = true };
        if (problems.Count > 0 && !force) return new LaunchDto { Launched = false, Problems = problems, Command = plan?.DisplayCommand };
        if (plan == null) return new LaunchDto { Launched = false, Error = "Minecraft ne peut pas être lancé.", Blocking = true };
        if (!vanilla && _settings.WorldBackups && Directory.Exists(Path.Combine(profileDir, "saves")))
        {
            try
            {
                var pname = Path.GetFileName(profileDir);
                var wbStep = new ProgressProxy<string>(s => Event("mcProgress", new { active = true, title = "Sauvegarde des mondes", step = s }));
                var wb = WorldBackups.BackupWorlds(game.Key, pname, profileDir, _settings.WorldBackupKeep, _settings.WorldBackupMaxMb, onlyModified: true, step: wbStep.Report);
                if (wb.Created > 0 || wb.Errors.Count > 0)
                    AppPaths.Log($"Sauvegarde mondes ({pname}) : {wb.Created} créée(s), {wb.Skipped} ignorée(s)" + (wb.Errors.Count > 0 ? " | " + string.Join(" | ", wb.Errors.Take(3)) : ""));
            }
            catch (Exception ex) { AppPaths.Log("Sauvegarde mondes impossible : " + ex.Message); }
            finally { Event("mcProgress", new { active = false, title = "", step = "" }); }
        }
        try
        {
            var launched = MinecraftLauncher.Resolve(game, profileDir, vanilla, null, string.IsNullOrWhiteSpace(quickPlayWorld) ? null : quickPlayWorld);
            AppPaths.Log("Lancement Minecraft (" + launched.VersionId + ", Java " + launched.JavaMajor + ") : " + launched.DisplayCommand);
            var psi = new ProcessStartInfo { FileName = launched.FileName, WorkingDirectory = launched.WorkingDirectory, UseShellExecute = false };
            foreach (var a in launched.Args) psi.ArgumentList.Add(a);
            var proc = Process.Start(psi);
            StartGameWatch(proc, game.Name, Path.GetFileName(profileDir), Path.Combine(profileDir, "logs", "latest.log"));
            return new LaunchDto { Launched = true, Command = launched.DisplayCommand };
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lancement Minecraft : " + ex);
            return new LaunchDto { Launched = false, Error = ex.Message, Blocking = true };
        }
    }

    // -----------------------------------------------------------------------
    // Installation / mises a jour
    // -----------------------------------------------------------------------

    private sealed class ProgressProxy<T> : IProgress<T>
    {
        private readonly Action<T> _cb;
        public ProgressProxy(Action<T> cb) => _cb = cb;
        public void Report(T value) => _cb(value);
    }

    private async Task<InstallResultDto> InstallAsync(GameConfig game, string sourceId, List<string> modIds)
    {
        var source = ModSources.Get(sourceId) ?? throw new InvalidOperationException("Source de mods inconnue.");
        if (modIds.Count == 0) throw new InvalidOperationException("Aucun mod sélectionné.");
        var profileDir = EnsureProfileDir(game);

        List<CatalogMod> catalog;
        lock (_sync)
        {
            catalog = _catalogResult != null && _catalogGameKey == game.Key && _catalogSourceId == source.Id
                ? _catalogResult.Mods
                : new List<CatalogMod>();
        }
        if (catalog.Count == 0 && source.Id == "thunderstore")
        {
            var res = await source.GetCatalogAsync(game, false);
            catalog = res.Mods;
            lock (_sync) { _catalogGameKey = game.Key; _catalogSourceId = source.Id; _catalogResult = res; }
        }

        var mods = new List<CatalogMod>();
        foreach (var id in modIds)
        {
            var m = catalog.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (m == null) m = await source.GetModAsync(game, id);
            if (m == null) throw new InvalidOperationException("Mod introuvable : " + id);
            mods.Add(m);
        }

        var installed = new List<string>();
        var errors = new List<string>();
        int idx = 0;
        foreach (var mod in mods)
        {
            idx++;
            var title = mods.Count > 1 ? $"Installation {idx}/{mods.Count}" : "Installation";
            try
            {
                var latest = await LatestAsync(game, source, mod);
                var compat = source.CompatibilityError(game, mod, latest);
                if (compat != null) { errors.Add($"{mod.Name} : {compat}"); continue; }
                double pct = 0;
                var step = new ProgressProxy<string>(s => Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = mod.Name, Step = s, Percent = pct * 100 }));
                var percent = new ProgressProxy<double>(p =>
                {
                    pct = p <= 0 ? 0 : Math.Min(1, p);
                    Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = mod.Name, Step = "Téléchargement…", Percent = pct * 100 });
                });
                Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = mod.Name, Step = "Préparation…", Percent = 0 });
                var done = await ModManager.InstallAsync(game, profileDir, source, catalog, mod, step, default, percent);
                installed.AddRange(done);
            }
            catch (Exception ex)
            {
                errors.Add($"{mod.Name} : {ex.Message}");
                AppPaths.Log("Installation " + mod.Id + " : " + ex);
            }
        }
        return new InstallResultDto { Installed = installed, Errors = errors, State = BuildState() };
    }

    private async Task<UpdatesPayloadDto> CheckUpdatesAsync(GameConfig game, string dir, bool emitProgress)
    {
        var installed = InstalledStore.Load(dir);
        var updates = new List<UpdateInfoDto>();
        var errors = new List<string>();
        int checkedCount = 0;
        foreach (var m in installed)
        {
            if (m.Source.Equals("local", StringComparison.OrdinalIgnoreCase)) continue;
            if (m.Pinned) continue; // version verrouillee : ignoree par les mises a jour
            var src = ModSources.Get(m.Source);
            if (src == null || !src.Supports(game)) continue;
            try
            {
                if (emitProgress) Event("updatesProgress", new { active = true, text = $"Vérification de {m.Name}…" });
                var catMod = CatalogModFor(game, src, m.EffectiveProjectId) ?? await src.GetModAsync(game, m.EffectiveProjectId);
                if (catMod == null) continue;
                var latest = await src.GetLatestVersionAsync(game, catMod);
                checkedCount++;
                if (latest != null && SemVer.Compare(latest.Version, m.VersionNumber) > 0)
                    updates.Add(new UpdateInfoDto { Source = m.Source, ProjectId = m.EffectiveProjectId, Name = m.Name, InstalledVersion = m.VersionNumber, LatestVersion = latest.Version });
            }
            catch (Exception ex)
            {
                errors.Add($"{m.Name} : {ex.Message}");
                AppPaths.Log("MAJ " + m.Name + " : " + ex.Message);
            }
        }
        if (emitProgress) Event("updatesProgress", new { active = false, text = "" });
        return new UpdatesPayloadDto { Updates = updates, Checked = checkedCount, Errors = errors };
    }

    private async Task<UpdateAllResultDto> UpdateAllAsync()
    {
        var game = NeedGame();
        var pname = ActiveProfileName(game, true);
        if (pname == null) throw new InvalidOperationException("Aucun profil : rien à mettre à jour.");
        var dir = ProfileManager.Dir(game, pname);
        var check = await CheckUpdatesAsync(game, dir, true);
        var errors = new List<string>(check.Errors);
        if (check.Updates.Count == 0) return new UpdateAllResultDto { Updated = 0, Errors = errors, State = BuildState() };

        int idx = 0;
        int updated = 0;
        foreach (var up in check.Updates)
        {
            idx++;
            var title = check.Updates.Count > 1 ? $"Mise à jour {idx}/{check.Updates.Count}" : "Mise à jour";
            try
            {
                var src = ModSources.Get(up.Source);
                if (src == null) continue;
                var catMod = CatalogModFor(game, src, up.ProjectId) ?? await src.GetModAsync(game, up.ProjectId);
                if (catMod == null) { errors.Add(up.Name + " : introuvable dans le catalogue"); continue; }
                var catalog = CatalogFor(game, src);
                if (catalog.Count == 0) catalog = new List<CatalogMod> { catMod };
                double pct = 0;
                var step = new ProgressProxy<string>(s => Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = catMod.Name, Step = s, Percent = pct * 100 }));
                var percent = new ProgressProxy<double>(p =>
                {
                    pct = p <= 0 ? 0 : Math.Min(1, p);
                    Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = catMod.Name, Step = "Téléchargement…", Percent = pct * 100 });
                });
                Event("installProgress", new InstallProgressDto { Active = true, Title = title, Mod = catMod.Name, Step = "Préparation…", Percent = 0 });
                await ModManager.InstallAsync(game, dir, src, catalog, catMod, step, default, percent);
                updated++;
            }
            catch (Exception ex)
            {
                errors.Add($"{up.Name} : {ex.Message}");
                AppPaths.Log("MAJ " + up.Name + " : " + ex);
            }
        }
        return new UpdateAllResultDto { Updated = updated, Errors = errors, State = BuildState() };
    }

    // -----------------------------------------------------------------------
    // Mods locaux
    // -----------------------------------------------------------------------

    private async Task<ImportResultDto> ImportLocalAsync(bool useFolder)
    {
        var path = useFolder ? _host.PickFolder(null) : _host.PickModFile();
        if (string.IsNullOrWhiteSpace(path)) return new ImportResultDto { State = BuildState() };
        return await ImportLocalPathsAsync(new[] { path });
    }

    private async Task<ImportResultDto> ImportLocalPathsAsync(string[] paths)
    {
        var game = NeedGame();
        var dir = EnsureProfileDir(game);
        var layout = Loaders.For(game);
        var imported = new List<string>();
        var errors = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                var mod = await Task.Run(() => ModManager.ImportLocal(dir, path, layout));
                imported.Add($"{mod.Name} ({mod.Files.Count} fichier(s))");
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)} : {ex.Message}");
                AppPaths.Log("Import local : " + ex);
            }
        }
        return new ImportResultDto { Imported = imported, Error = errors.Count > 0 ? string.Join("\n", errors) : null, State = BuildState() };
    }

    // -----------------------------------------------------------------------
    // Scan des jeux
    // -----------------------------------------------------------------------

    private async Task<ScanCandidatesDto> ScanGamesAsync(bool manual)
    {
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0) throw new InvalidOperationException("Une recherche de jeux est déjà en cours.");
        try
        {
            bool deep = manual || _settings.LastDeepScanUtc == null || DateTime.UtcNow - _settings.LastDeepScanUtc.Value > TimeSpan.FromHours(24);
            var cached = _settings.ScanCache.ToList();
            var progress = new ProgressProxy<ScanProgress>(p =>
            {
                string text = p.CurrentDir.Length > 0
                    ? $"Analyse de {ShortPath(p.CurrentDir)}"
                    : "Analyse terminée";
                Event("scanProgress", new ScanProgressDto { Phase = "scan", Text = text, Dirs = p.Dirs, Found = p.Found });
            });
            Event("scanProgress", new ScanProgressDto { Phase = "start", Text = deep ? "Recherche des launchers et analyse des disques…" : "Recherche des launchers…" });
            var ct = CancellationToken.None;
            var result = await Task.Run(() => GameScanner.Scan(new GameScanner.Options
            {
                IncludeDeep = deep,
                Cached = cached,
                Progress = progress
            }, ct), ct);

            var candidates = GameScanner.MergeCandidates(result.All, _settings.Games, _settings.ScanIgnored);
            if (candidates.Count > 0)
            {
                Event("scanProgress", new ScanProgressDto { Phase = "catalog", Text = "Vérification des catalogues Thunderstore…" });
                await GameScanner.PrepareCandidatesAsync(candidates, msg =>
                    Event("scanProgress", new ScanProgressDto { Phase = "catalog", Text = msg }), ct);
            }

            if (result.DeepScanned) _settings.LastDeepScanUtc = DateTime.UtcNow;
            _settings.ScanCache = result.All;

            var groups = GameScanner.SelectModdableCandidates(candidates, _settings.Games);
            _pendingScan.Clear();
            foreach (var grp in groups) _pendingScan[GameSources.NormalizeExe(grp.Game.Exe)] = grp;
            Save();
            AppPaths.Log($"Scan jeux : {result.All.Count} détecté(s), {candidates.Count} nouveau(x), {groups.Count} moddable(s), {result.DirsScanned} dossiers, {result.Duration.TotalSeconds:0.0}s{(result.DeepScanned ? " (profond)" : "")}");

            return new ScanCandidatesDto
            {
                Candidates = groups.Select(ToDetectedDto).ToList(),
                TotalFound = result.All.Count,
                DeepScanned = result.DeepScanned,
                DurationSeconds = result.Duration.TotalSeconds,
                Dirs = result.DirsScanned
            };
        }
        finally { Interlocked.Exchange(ref _scanning, 0); }
    }

    private static DetectedGameDto ToDetectedDto(GameScanner.CandidateGroup grp)
    {
        var g = grp.Game;
        var layout = g.IsMinecraft ? Loaders.MinecraftMods : Loaders.Get(g.SuggestedLoader);
        return new DetectedGameDto
        {
            Name = g.Name,
            Exe = g.Exe,
            InstallDir = g.InstallDir,
            Source = g.Source,
            OriginLabel = g.OriginLabel,
            Kind = g.IsMinecraft ? "minecraft" : "thunderstore",
            Engine = g.Engine,
            EngineLabel = g.EngineLabel,
            LoaderId = layout.Id,
            LoaderName = g.IsMinecraft ? "Minecraft (mods/)" : layout.DisplayName,
            Community = g.Community ?? "",
            AntiCheat = g.AntiCheat ?? "",
            ModdingStatus = g.ModdingStatus,
            IsModdable = g.IsModdable,
            Duplicates = grp.Duplicates.ToList(),
            SteamAppId = g.SteamAppId,
            MinecraftVersion = g.MinecraftVersion ?? ""
        };
    }

    private AppStateDto ApplyScan(JsonElement a)
    {
        var add = ArgStrList(a, "add");
        var ignore = ArgStrList(a, "ignore");
        var duplicates = ArgStrList(a, "duplicates");
        var addSet = new HashSet<string>(add.Select(GameSources.NormalizeExe), StringComparer.OrdinalIgnoreCase);

        int added = 0;
        string firstKey = "";
        foreach (var (key, grp) in _pendingScan)
        {
            if (!addSet.Contains(key)) continue;
            if (_settings.Games.Any(x => GameSources.NormalizeExe(x.Exe).Equals(key, StringComparison.OrdinalIgnoreCase))) continue;
            var cfg = SettingsStore.FromDetected(grp.Game, _settings.Games);
            _settings.Games.Add(cfg);
            if (firstKey.Length == 0) firstKey = cfg.Key;
            added++;
        }

        void IgnoreExe(string exe)
        {
            var k = GameSources.NormalizeExe(exe);
            if (k.Length == 0) return;
            if (_settings.ScanIgnored.Contains(k, StringComparer.OrdinalIgnoreCase)) return;
            if (_settings.Games.Any(x => GameSources.NormalizeExe(x.Exe).Equals(k, StringComparison.OrdinalIgnoreCase))) return;
            _settings.ScanIgnored.Add(k);
        }
        foreach (var exe in ignore) IgnoreExe(exe);
        foreach (var exe in duplicates) IgnoreExe(exe);
        if (added > 0 && firstKey.Length > 0) _settings.LastGameKey = firstKey;
        _pendingScan.Clear();
        Save();
        return BuildState();
    }

    private static string ShortPath(string dir, int max = 44)
    {
        if (string.IsNullOrEmpty(dir) || dir.Length <= max) return dir;
        return "…" + dir[^max..];
    }

    // -----------------------------------------------------------------------
    // Jeux : detection, verification, edition
    // -----------------------------------------------------------------------

    private static DetectExeDto DetectExe(string exe)
    {
        var dto = new DetectExeDto();
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return dto;
        var det = GameDetector.DetectFromExe(exe);
        var layout = Loaders.Get(det.SuggestedLoader);
        dto.Exists = true;
        dto.Name = det.Name;
        dto.Engine = det.Engine;
        dto.EngineLabel = det.Engine == "Unity" ? ("Unity " + det.Unity.Backend).Trim() : det.Engine;
        dto.Backend = det.Unity.Backend;
        dto.UnityVersion = det.Unity.Version;
        dto.SuggestedLoader = det.SuggestedLoader;
        dto.SuggestedLoaderName = layout.DisplayName;
        dto.HasSteamApi = det.HasSteamApi;
        dto.SteamAppId = det.SteamAppId;
        dto.AntiCheat = det.AntiCheat;
        return dto;
    }

    private static async Task<VerifyCommunityDto> VerifyCommunityAsync(string slug)
    {
        slug = (slug ?? "").Trim().ToLowerInvariant();
        if (slug.Length == 0) return new VerifyCommunityDto { Ok = false, Message = "Nom vide." };
        if (!Regex.IsMatch(slug, "^[a-z0-9][a-z0-9_-]{1,63}$"))
            return new VerifyCommunityDto { Ok = false, Message = "Nom invalide (minuscules, chiffres, - et _)." };
        try
        {
            var (ok, count, message, loader) = await ThunderstoreSource.ValidateCommunityAsync(slug);
            AppPaths.Log("Validation communaute " + slug + " : " + message);
            return new VerifyCommunityDto
            {
                Ok = ok,
                Count = count,
                Message = ok ? $"{count} paquets" : "Introuvable",
                SuggestedLoader = loader,
                SuggestedLoaderName = loader == null ? null : Loaders.Get(loader).DisplayName
            };
        }
        catch (Exception ex)
        {
            AppPaths.Log("Validation communaute : " + ex.Message);
            return new VerifyCommunityDto { Ok = false, Message = "Erreur réseau" };
        }
    }

    private void SafeOpenFolder(string? path)
    {
        if (!BridgeSecurity.IsSafeFolderPath(path))
        {
            AppPaths.Log("Ouverture dossier refusee : " + (path ?? "(vide)"));
            return;
        }
        _host.OpenFolder(Path.GetFullPath(path!.Trim().Trim('"')));
    }

    private static string ResolveRendererExportPath(string rawPath, string[] allowedExtensions, string label)
    {
        if (!BridgeSecurity.TryValidateExportFileName(rawPath, allowedExtensions, out var fileName, out var err))
        {
            AppPaths.Log(label + " refuse : " + err + " (" + rawPath + ")");
            throw new InvalidOperationException(label + " refuse : " + err + ".");
        }
        var exportsDir = Path.GetFullPath(AppPaths.ExportsDir);
        Directory.CreateDirectory(exportsDir);
        var target = Path.GetFullPath(Path.Combine(exportsDir, fileName));
        var parent = Path.GetDirectoryName(target) ?? "";
        if (!ModManager.Inside(exportsDir, target)
            || !string.Equals(parent.TrimEnd('\\'), exportsDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            AppPaths.Log(label + " refuse : cible hors du dossier d'exports (" + rawPath + ")");
            throw new InvalidOperationException(label + " refuse : cible hors du dossier d'exports.");
        }
        return target;
    }

    private static string NormalizeDialogExportPath(string dialogPath, string label)
    {
        var target = Path.GetFullPath(dialogPath.Trim().Trim('"'));
        if (Directory.Exists(target))
        {
            AppPaths.Log(label + " refuse : la cible est un dossier (" + target + ")");
            throw new InvalidOperationException(label + " refuse : la cible est un dossier.");
        }
        return target;
    }

    private AppStateDto SaveGame(JsonElement a)
    {
        if (!a.TryGetProperty("game", out var f) || f.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Données du jeu manquantes.");
        var originalKey = ArgStr(a, "originalKey");
        bool isNew = string.IsNullOrWhiteSpace(originalKey);
        GameConfig? existing = isNew ? null : _settings.Games.FirstOrDefault(g => g.Key == originalKey) ?? throw new InvalidOperationException("Jeu introuvable.");
        var name = ArgStr(f, "name").Trim();
        if (name.Length == 0) throw new InvalidOperationException("Le nom du jeu est obligatoire.");
        var exe = ArgStr(f, "exe").Trim();
        bool mc = ArgStr(f, "kind") == "minecraft";
        if (exe.Length == 0 && !mc) throw new InvalidOperationException("Choisis l'exécutable du jeu.");
        var newModdedArgs = ArgStr(f, "launchModdedArgs").Trim();
        var newVanillaArgs = ArgStr(f, "launchVanillaArgs").Trim();
        if (!mc && !string.IsNullOrWhiteSpace(exe))
        {
            var normalized = GameSources.NormalizeExe(exe);
            bool unchanged = existing != null && normalized.Length > 0
                             && normalized.Equals(GameSources.NormalizeExe(existing.Exe), StringComparison.OrdinalIgnoreCase);
            bool detected = _pendingScan.ContainsKey(normalized)
                            || (_settings.ScanCache ?? new List<DetectedGame>()).Any(d => GameSources.NormalizeExe(d.Exe).Equals(normalized, StringComparison.OrdinalIgnoreCase));
            bool picked = _pickedExes.Contains(normalized);
            bool alreadyConfigured = _settings.Games.Any(g => !g.IsMinecraft
                && GameSources.NormalizeExe(g.Exe).Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (!unchanged && !detected && !picked && !alreadyConfigured)
            {
                if (!_host.ConfirmExecutableChange(existing?.Exe, exe))
                {
                    AppPaths.Log("saveGame refuse : executable non autorise (" + exe + ")");
                    throw new InvalidOperationException("Exécutable non autorisé : choisis-le via le dialogue natif ou confirme le changement.");
                }
            }
        }
        if (!BridgeSecurity.IsSafeLaunchArgs(newModdedArgs) || !BridgeSecurity.IsSafeLaunchArgs(newVanillaArgs))
            throw new InvalidOperationException("Arguments de lancement refusés (caractères de contrôle ou longueur excessive).");
        var oldModdedArgs = existing?.LaunchModdedArgs ?? "";
        var oldVanillaArgs = existing?.LaunchVanillaArgs ?? "";
        if (!string.Equals(oldModdedArgs, newModdedArgs, StringComparison.Ordinal)
            || !string.Equals(oldVanillaArgs, newVanillaArgs, StringComparison.Ordinal))
        {
            if (!_host.ConfirmLaunchArgsChange(name, oldModdedArgs, newModdedArgs, oldVanillaArgs, newVanillaArgs))
            {
                AppPaths.Log("saveGame refuse : arguments de lancement non confirmes pour " + name);
                throw new InvalidOperationException("Arguments de lancement non autorisés : confirme le changement dans la boîte de dialogue native.");
            }
        }
        var loaderId = mc ? Loaders.MinecraftMods.Id : ArgStr(f, "loaderId");
        if (!mc && Loaders.All.All(l => !l.Id.Equals(loaderId, StringComparison.OrdinalIgnoreCase) || l.IsMinecraft)) loaderId = Loaders.BepInExIL2CPP.Id;
        var layout = Loaders.Get(loaderId);
        var community = ArgStr(f, "community").Trim().ToLowerInvariant();
        if (!mc && community.Length > 0 && !Regex.IsMatch(community, "^[a-z0-9][a-z0-9_-]{1,63}$"))
            throw new InvalidOperationException("Nom de communauté Thunderstore invalide (minuscules, chiffres, - et _).");

        var game = existing ?? new GameConfig();
        bool loaderChanged = existing == null || existing.Loader != layout.Id || existing.IsMinecraft != mc;
        if (existing == null) game.Key = SettingsStore.UniqueKey(SettingsStore.SlugifyKey(name), _settings.Games);

        game.Name = name;
        game.Kind = mc ? "minecraft" : "thunderstore";
        game.Loader = layout.Id;
        game.Exe = exe;
        game.Community = mc ? "" : community;
        game.MinecraftLoader = string.IsNullOrWhiteSpace(ArgStr(f, "minecraftLoader")) ? "Fabric" : ArgStr(f, "minecraftLoader");
        game.MinecraftLaunchVersion = ArgStr(f, "minecraftLaunchVersion").Trim();
        game.MinecraftUsername = ArgStr(f, "minecraftUsername").Trim();
        game.MinecraftMemoryMb = Math.Clamp(ArgInt(f, "minecraftMemoryMb", 0), 0, 32768);
        game.MinecraftJavaPath = ArgStr(f, "minecraftJavaPath").Trim();
        game.MinecraftJvmArgs = ArgStr(f, "minecraftJvmArgs").Trim();
        var mcCatalogVer = ArgStr(f, "minecraftVersion").Trim();
        if (mc && game.MinecraftLaunchVersion.Length > 0)
        {
            var vInfo = MinecraftLauncher.GetVersions().FirstOrDefault(v => v.Id.Equals(game.MinecraftLaunchVersion, StringComparison.OrdinalIgnoreCase));
            if (vInfo != null && vInfo.McVersion.Length > 0) mcCatalogVer = vInfo.McVersion;
            if (vInfo != null)
            {
                var catalogLoader = MinecraftLauncher.CatalogLoader(vInfo);
                if (catalogLoader != null) game.MinecraftLoader = catalogLoader;
            }
        }
        game.MinecraftVersion = mcCatalogVer;
        game.ModrinthProjectType = string.IsNullOrWhiteSpace(ArgStr(f, "modrinthProjectType")) ? "mod" : ArgStr(f, "modrinthProjectType");
        if (f.TryGetProperty("nexusGameDomain", out var ngEl) && ngEl.ValueKind == JsonValueKind.String)
        {
            var ng = (ngEl.GetString() ?? "").Trim().ToLowerInvariant();
            if (ng.Length > 0 && !NexusSource.IsValidDomain(ng))
                throw new InvalidOperationException("Domaine de jeu Nexus invalide (exemple : skyrimspecialedition, fallout4).");
            game.NexusGameDomain = ng;
        }
        else if (existing == null) game.NexusGameDomain = "";
        game.CurseForgeGameId = ArgNullableInt(f, "curseForgeGameId");
        game.CurseForgeClassId = ArgNullableInt(f, "curseForgeClassId");
        game.SteamAppId = ArgNullableInt(f, "steamAppId");
        game.SteamMode = (SteamMode)Math.Clamp(ArgInt(f, "steamMode", 0), 0, 2);
        game.LaunchModdedArgs = newModdedArgs;
        game.LaunchVanillaArgs = newVanillaArgs;
        var root = ArgStr(f, "profileRoot").Trim();
        game.ProfileRoot = root.Length == 0 ? null : root;
        if (f.TryGetProperty("origin", out var o) && o.ValueKind == JsonValueKind.String) game.Origin = (o.GetString() ?? "").Trim();
        if (f.TryGetProperty("engine", out var en) && en.ValueKind == JsonValueKind.String) game.Engine = (en.GetString() ?? "").Trim();
        if (f.TryGetProperty("antiCheat", out var ac) && ac.ValueKind == JsonValueKind.String) game.AntiCheat = (ac.GetString() ?? "").Trim();
        if (loaderChanged || game.DoorstopFiles == null || game.DoorstopFiles.Count == 0) game.DoorstopFiles = layout.DoorstopFiles.ToList();

        if (existing == null) _settings.Games.Add(game);
        _settings.LastGameKey = game.Key;
        NormalizeActiveProfile(game);
        Save();
        return BuildState();
    }

    // -----------------------------------------------------------------------
    // Aides JSON
    // -----------------------------------------------------------------------

    public sealed class CommunityOptionDto
    {
        public string Identifier { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public sealed class GameCatalogItemDto
    {
        public string Identifier { get; set; } = "";
        public string Name { get; set; } = "";
        public string? ConfiguredKey { get; set; }
    }

    public sealed class GameCatalogDto
    {
        public List<GameCatalogItemDto> Items { get; set; } = new();
    }

    private static string ArgStr(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object) return "";
        if (!e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    private static bool ArgBool(JsonElement e, string name, bool def = false)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return def;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => def
        };
    }

    private static int ArgInt(JsonElement e, string name, int def = 0)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;
        return def;
    }

    private static int? ArgNullableInt(JsonElement e, string name)
    {
        var i = ArgInt(e, name, 0);
        return i > 0 ? i : null;
    }

    private static List<string> ArgStrList(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString() ?? "");
        return list;
    }

    private static List<(string Source, string ProjectId)> ArgModKeys(JsonElement e, string name)
    {
        var list = new List<(string, string)>();
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in v.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            list.Add((ArgStr(item, "source"), ArgStr(item, "projectId")));
        }
        return list;
    }
}
