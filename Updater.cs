using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KiwiHub;

public sealed class AppUpdateInfo
{
    public bool Checked { get; set; }
    public bool Available { get; set; }
    public string CurrentVersion { get; set; } = "";
    public string? LatestVersion { get; set; }
    public string Notes { get; set; } = "";
    public string ReleaseUrl { get; set; } = "";
    public string AssetName { get; set; } = "";
    public string AssetUrl { get; set; } = "";
    public long AssetSize { get; set; }
    public string Digest { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool Downloadable { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>Mises a jour de KiwiHub via l'API publique GitHub Releases (canal stable uniquement, sans jeton).</summary>
public static class AppUpdater
{
    public const string ApiUrl = "https://api.github.com/repos/banane-studio/KiwiHub/releases/latest";
    public const long MaxUpdateBytes = 256L * 1024 * 1024;
    public const string StagedFileName = "KiwiHub.exe.new";
    public const string OldFileName = "KiwiHub.exe.old";
    public const string HelperFileName = "KiwiHub.exe";
    public const string UpdateFailedFileName = "update-failed.txt";

    public static readonly IReadOnlySet<string> ApiHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "api.github.com" };
    public static readonly IReadOnlySet<string> AssetHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"
    };

    private static readonly Regex StableTag = new(@"^v?(\d+(?:\.\d+){1,3})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Sha256Hex = new(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static string? ExeDirOverride { get; set; }
    internal static Func<int, string, string, string, string, bool>? HelperLauncherOverride { get; set; }
    internal static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? TestSenderOverride { get; set; }
    /// <summary>Point d'injection reserve aux auto-tests pour simuler un echec apres la sauvegarde .old.</summary>
    internal static Action<string>? TestAfterBackupHook { get; set; }
    /// <summary>Dernier chemin de copie temporaire du helper prepare (tests).</summary>
    internal static string? LastPreparedHelperPath { get; set; }
    /// <summary>Hooks de test : capture du message d'echec et simulation de la relance.</summary>
    internal static Action<string>? TestFailureNoticeHook { get; set; }
    internal static Func<string, bool>? TestRelaunchOverride { get; set; }

    public static string HelperTempRoot => Path.Combine(Path.GetTempPath(), "KiwiHub", "UpdateHelper");

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    public static string ExeDir => ExeDirOverride ?? Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory) ?? AppContext.BaseDirectory;

    public static bool TryParseStableTag(string? tag, out string version)
    {
        version = "";
        var m = StableTag.Match((tag ?? "").Trim());
        if (!m.Success) return false;
        version = m.Groups[1].Value;
        return true;
    }

    public static bool IsValidSha256(string? value) => !string.IsNullOrWhiteSpace(value) && Sha256Hex.IsMatch(value.Trim());

    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>Interroge l'API publique GitHub. Aucun jeton n'est envoye. Reseau indisponible : exception a gerer par l'appelant.</summary>
    public static async Task<AppUpdateInfo> CheckAsync(string currentVersion,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null, CancellationToken ct = default)
    {
        var info = new AppUpdateInfo { Checked = true, CurrentVersion = currentVersion };
        sender ??= TestSenderOverride;
        var text = await HttpDownloader.GetTextControlledAsync(ApiUrl, ApiHosts, 2L * 1024 * 1024, ct, sender);
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Reponse de mise a jour invalide.");

        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return info;
        if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return info;
        var tag = root.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String ? tagEl.GetString() : null;
        if (!TryParseStableTag(tag, out var latest)) return info;
        if (SemVer.Compare(latest, currentVersion) <= 0) return info;

        info.LatestVersion = latest;
        info.Available = true;
        if (root.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == JsonValueKind.String) info.Notes = bodyEl.GetString() ?? "";
        if (root.TryGetProperty("html_url", out var htmlEl) && htmlEl.ValueKind == JsonValueKind.String) info.ReleaseUrl = htmlEl.GetString() ?? "";

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            info.Message = "Aucun asset KiwiHub.exe dans la release : telechargement refuse.";
            return info;
        }
        JsonElement? asset = null;
        foreach (var item in assets.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            if (string.Equals(name, "KiwiHub.exe", StringComparison.OrdinalIgnoreCase)) { asset = item; break; }
        }
        if (asset == null)
        {
            info.Message = "Aucun asset KiwiHub.exe dans la release : telechargement refuse.";
            return info;
        }
        var a = asset.Value;
        info.AssetName = "KiwiHub.exe";
        info.AssetSize = a.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var size) ? size : 0;
        info.AssetUrl = a.TryGetProperty("browser_download_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
        info.Digest = a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String ? dg.GetString() ?? "" : "";
        if (info.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var hex = info.Digest[7..].Trim();
            if (IsValidSha256(hex)) info.Sha256 = hex.ToLowerInvariant();
        }
        if (info.Sha256.Length == 0)
        {
            info.Message = "Empreinte SHA256 absente pour l'asset KiwiHub.exe : telechargement refuse.";
            return info;
        }
        if (info.AssetSize <= 0 || info.AssetSize > MaxUpdateBytes)
        {
            info.Message = $"Taille de l'asset invalide ou trop volumineuse ({info.AssetSize} octets) : telechargement refuse.";
            return info;
        }
        if (!Uri.TryCreate(info.AssetUrl, UriKind.Absolute, out var assetUri))
        {
            info.Message = "URL de l'asset invalide : telechargement refuse.";
            return info;
        }
        if (!HttpDownloader.IsAllowedHttpsUri(assetUri, AssetHosts, out var why))
        {
            info.Message = "URL de l'asset non autorisee (" + why + ") : telechargement refuse.";
            return info;
        }
        info.Downloadable = true;
        return info;
    }

    /// <summary>Telecharge l'asset deja valide par CheckAsync, avec SHA256 obligatoire et hôtes autorises stricts.</summary>
    public static async Task DownloadAssetAsync(AppUpdateInfo info, string destPath,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null, CancellationToken ct = default)
    {
        sender ??= TestSenderOverride;
        if (!info.Available || !info.Downloadable || !IsValidSha256(info.Sha256))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(info.Message) ? "Telechargement de la mise a jour refuse." : info.Message);
        if (info.AssetSize <= 0 || info.AssetSize > MaxUpdateBytes)
            throw new InvalidOperationException("Taille de la mise a jour invalide ou trop volumineuse : telechargement refuse.");
        var expected = info.Sha256.ToLowerInvariant();
        if (File.Exists(destPath))
        {
            try
            {
                var fi = new FileInfo(destPath);
                if (fi.Length == info.AssetSize && string.Equals(Sha256File(destPath), expected, StringComparison.OrdinalIgnoreCase)) return;
            }
            catch { }
            try { File.Delete(destPath); } catch { }
        }
        await HttpDownloader.DownloadToPathVerifiedSha256Async(info.AssetUrl, destPath, MaxUpdateBytes, expected, info.AssetSize, AssetHosts, sender, ct, "mise a jour KiwiHub");
    }

    internal static bool ApplyFiles(string target, string newExe, string oldExe, out string error)
    {
        error = "";
        if (!File.Exists(newExe)) { error = "Fichier de mise a jour introuvable."; return false; }
        bool hadOld = File.Exists(target);
        try
        {
            if (hadOld) File.Copy(target, oldExe, true);
            TestAfterBackupHook?.Invoke(target);
            File.Move(newExe, target, true);
            if (!File.Exists(target)) throw new IOException("Executable cible absent apres remplacement.");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            if (hadOld && File.Exists(oldExe))
            {
                try { File.Copy(oldExe, target, true); } catch { }
            }
            return false;
        }
    }

    internal static bool IsExpectedHelperPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(HelperTempRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var prefix = root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            var rel = full[prefix.Length..];
            var parts = rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 2 && parts[0].Length > 0 && string.Equals(parts[1], HelperFileName, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    internal static bool IsPathInsideDirectory(string path, string dir)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(dir)) return false;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void TryDeleteHelperDir(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            if (!IsPathInsideDirectory(Path.Combine(dir, HelperFileName), HelperTempRoot)) return;
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch { }
    }

    private static void CleanupStaleHelperDirs(string root)
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddHours(-24);
            foreach (var d in Directory.EnumerateDirectories(root))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(d) < cutoff) Directory.Delete(d, true);
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>Copie l'executable courant dans un dossier temporaire unique dedie au helper, verifie chemin et SHA256.</summary>
    internal static bool PrepareHelperCopy(string sourceExe, string target, out string helperExe, out string helperSha, out string error)
    {
        helperExe = "";
        helperSha = "";
        error = "";
        string? createdDir = null;
        try
        {
            if (string.IsNullOrWhiteSpace(sourceExe) || !File.Exists(sourceExe)) { error = "Executable courant introuvable."; return false; }
            var sourceFull = Path.GetFullPath(sourceExe);
            var targetDir = Path.GetDirectoryName(Path.GetFullPath(target)) ?? "";
            var root = Path.GetFullPath(HelperTempRoot);
            if (targetDir.Length > 0)
            {
                if (string.Equals(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), targetDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
                    || IsPathInsideDirectory(root, targetDir))
                {
                    error = "Dossier temporaire du helper invalide : il ne doit pas se trouver dans le dossier de KiwiHub.";
                    return false;
                }
            }
            Directory.CreateDirectory(root);
            CleanupStaleHelperDirs(root);
            helperSha = Sha256File(sourceFull);
            if (!IsValidSha256(helperSha)) { error = "Empreinte du helper invalide."; helperSha = ""; return false; }
            var dir = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            createdDir = dir;
            var copyPath = Path.Combine(dir, HelperFileName);
            File.Copy(sourceFull, copyPath, false);
            // Builds non single-file (apphost + KiwiHub.dll) : copier les fichiers associes necessaires au helper.
            var sourceDir = Path.GetDirectoryName(sourceFull) ?? "";
            foreach (var sidecar in new[] { "KiwiHub.dll", "KiwiHub.deps.json", "KiwiHub.runtimeconfig.json" })
            {
                var s = Path.Combine(sourceDir, sidecar);
                if (File.Exists(s)) File.Copy(s, Path.Combine(dir, sidecar), false);
            }
            var copiedSha = Sha256File(copyPath);
            bool pathOk = IsExpectedHelperPath(copyPath)
                && (targetDir.Length == 0 || !IsPathInsideDirectory(copyPath, targetDir))
                && !(targetDir.Length > 0 && string.Equals(Path.GetDirectoryName(copyPath), targetDir, StringComparison.OrdinalIgnoreCase));
            if (!pathOk || !string.Equals(copiedSha, helperSha, StringComparison.OrdinalIgnoreCase))
            {
                error = "Chemin ou empreinte du helper inattendu : lancement refuse.";
                TryDeleteHelperDir(dir);
                helperSha = "";
                return false;
            }
            helperExe = copyPath;
            return true;
        }
        catch (Exception ex)
        {
            if (createdDir != null) TryDeleteHelperDir(createdDir);
            error = ex.Message;
            helperExe = "";
            helperSha = "";
            return false;
        }
    }

    internal static bool LaunchHelper(int pid, string target, string newExe, string oldExe, string sha256, out string error, bool relaunch = true)
    {
        error = "";
        if (HelperLauncherOverride != null) return HelperLauncherOverride(pid, target, newExe, oldExe, sha256);
        string? helperDir = null;
        try
        {
            var exe = Environment.ProcessPath;
            if (!PrepareHelperCopy(exe ?? "", target, out var helperExe, out var selfSha, out error)) return false;
            LastPreparedHelperPath = helperExe;
            helperDir = Path.GetDirectoryName(helperExe);
            var targetDir = Path.GetDirectoryName(Path.GetFullPath(target)) ?? "";
            var psi = new ProcessStartInfo
            {
                FileName = helperExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = targetDir.Length > 0 ? targetDir : (helperDir ?? AppContext.BaseDirectory)
            };
            var helperArgs = new List<string>
            {
                "--apply-update", "--pid=" + pid.ToString(), "--target=" + target, "--new=" + newExe,
                "--old=" + oldExe, "--sha256=" + sha256, "--self-sha256=" + selfSha
            };
            if (relaunch) helperArgs.Add("--relaunch");
            foreach (var arg in helperArgs) psi.ArgumentList.Add(arg);
            if (Process.Start(psi) == null) { error = "Processus auxiliaire non demarre."; TryDeleteHelperDir(helperDir ?? ""); return false; }
            return true;
        }
        catch (Exception ex)
        {
            if (helperDir != null) TryDeleteHelperDir(helperDir);
            error = ex.Message;
            return false;
        }
    }

    private static void ConfigureHelperDataRoot(string target)
    {
        try
        {
            var targetDir = Path.GetDirectoryName(Path.GetFullPath(target));
            if (string.IsNullOrWhiteSpace(targetDir)) return;
            if (File.Exists(Path.Combine(targetDir, "portable.txt")) || Environment.GetEnvironmentVariable("KIWIHUB_PORTABLE") == "1")
                AppPaths.RootOverride = Path.Combine(targetDir, "KiwiHubData");
        }
        catch { }
    }

    private static bool TryRelaunch(string target, out string error)
    {
        error = "";
        if (TestRelaunchOverride != null) return TestRelaunchOverride(target);
        try
        {
            if (!File.Exists(target)) { error = "Executable cible introuvable."; return false; }
            var psi = new ProcessStartInfo
            {
                FileName = target,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(target) ?? ""
            };
            if (Process.Start(psi) == null) { error = "Processus non demarre."; return false; }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void NotifyFailure(string text, bool showDialog)
    {
        try
        {
            AppPaths.Ensure();
            File.WriteAllText(Path.Combine(AppPaths.Root, UpdateFailedFileName), text, Encoding.UTF8);
        }
        catch { }
        if (TestFailureNoticeHook != null)
        {
            try { TestFailureNoticeHook(text); } catch { }
            return;
        }
        var capture = Environment.GetEnvironmentVariable("KIWIHUB_UPDATE_FAILURE_NOTICE_FILE");
        if (!string.IsNullOrWhiteSpace(capture))
        {
            try { File.WriteAllText(capture, text, Encoding.UTF8); return; }
            catch { }
        }
        if (!showDialog) return;
        try { MessageBoxW(IntPtr.Zero, text, "KiwiHub - Mise a jour", 0x00000000u | 0x00000030u | 0x00040000u | 0x00010000u); }
        catch { }
    }

    /// <summary>Demande au systeme de supprimer le dossier temporaire unique du helper une fois le processus termine.</summary>
    private static void ScheduleSelfCleanup()
    {
        try
        {
            var self = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(self) || !IsExpectedHelperPath(self)) return;
            var full = Path.GetFullPath(self);
            var dir = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(dir)) return;
            var root = Path.GetFullPath(HelperTempRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parent = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.Equals(parent, root, StringComparison.OrdinalIgnoreCase)) return;
            var cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            if (!File.Exists(cmd)) cmd = "cmd.exe";
            var args = "/d /s /c \"for /l %i in (1,1,20) do @(if exist \"" + dir + "\" (rmdir /s /q \"" + dir + "\" >nul 2>&1 & ping -n 2 127.0.0.1 >nul))\"";
            Process.Start(new ProcessStartInfo
            {
                FileName = cmd,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }

    /// <summary>Processus auxiliaire : attend la fermeture de KiwiHub, remplace l'exe, restaure et relance l'ancien en cas d'echec.</summary>
    public static int RunHelper(string[] args)
    {
        bool selfManaged = false;
        try
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var arg in args)
            {
                if (!arg.StartsWith("--", StringComparison.Ordinal)) continue;
                var idx = arg.IndexOf('=');
                if (idx < 0) map[arg[2..]] = "1";
                else map[arg[2..idx]] = arg[(idx + 1)..];
            }
            if (!map.TryGetValue("target", out var target) || !map.TryGetValue("new", out var newExe))
            {
                AppPaths.Log("Mise a jour : arguments du processus auxiliaire incomplets.");
                return 2;
            }
            var selfPath = Environment.ProcessPath;
            if (map.TryGetValue("self-sha256", out var selfSha))
            {
                var targetDir = Path.GetDirectoryName(Path.GetFullPath(target)) ?? "";
                bool selfOk = !string.IsNullOrWhiteSpace(selfPath) && File.Exists(selfPath)
                    && IsExpectedHelperPath(selfPath)
                    && (targetDir.Length == 0 || !IsPathInsideDirectory(selfPath, targetDir))
                    && IsValidSha256(selfSha)
                    && string.Equals(Sha256File(selfPath), selfSha, StringComparison.OrdinalIgnoreCase);
                if (!selfOk)
                {
                    AppPaths.Log("Mise a jour : processus auxiliaire refuse (chemin ou empreinte inattendu).");
                    return 5;
                }
                ConfigureHelperDataRoot(target);
                selfManaged = true;
            }
            else if (!string.IsNullOrWhiteSpace(selfPath) && File.Exists(selfPath))
            {
                var targetDir = Path.GetDirectoryName(Path.GetFullPath(target)) ?? "";
                var selfDir = Path.GetDirectoryName(Path.GetFullPath(selfPath)) ?? "";
                if (selfDir.Length > 0 && targetDir.Length > 0 && string.Equals(selfDir, targetDir, StringComparison.OrdinalIgnoreCase))
                {
                    AppPaths.Log("Mise a jour : processus auxiliaire refuse : execution depuis le dossier de KiwiHub.");
                    return 5;
                }
            }
            map.TryGetValue("old", out var oldExe);
            if (string.IsNullOrWhiteSpace(oldExe)) oldExe = target + ".old";
            map.TryGetValue("pid", out var pidRaw);
            if (int.TryParse(pidRaw, out var pid) && pid > 0 && !WaitForExit(pid, TimeSpan.FromSeconds(45)))
            {
                AppPaths.Log("Mise a jour : KiwiHub ne s'est pas ferme a temps, remplacement annule.");
                return 3;
            }
            map.TryGetValue("sha256", out var sha);
            if (!IsValidSha256(sha) || !File.Exists(newExe) || !string.Equals(Sha256File(newExe), sha, StringComparison.OrdinalIgnoreCase))
            {
                AppPaths.Log("Mise a jour : empreinte SHA256 du nouvel executable invalide, remplacement annule.");
                return 4;
            }
            bool relaunchWanted = map.ContainsKey("relaunch");
            if (!ApplyFiles(target, newExe, oldExe, out var err))
            {
                AppPaths.Log("Mise a jour : remplacement echoue, ancienne version restauree : " + err);
                bool relaunched = false;
                string relErr = "";
                if (relaunchWanted)
                {
                    relaunched = TryRelaunch(target, out relErr);
                    if (relaunched) AppPaths.Log("Mise a jour : ancienne version restauree et relancee.");
                    else AppPaths.Log("Mise a jour : ancienne version restauree, relance impossible : " + relErr);
                }
                string notice = "La mise à jour de KiwiHub a échoué. "
                    + (relaunched ? "L'ancienne version a été restaurée et relancée."
                        : relaunchWanted ? "L'ancienne version a été restaurée, mais sa relance a échoué : " + relErr + "."
                        : "L'ancienne version a été restaurée.")
                    + "\n\nDétail : " + err;
                NotifyFailure(notice, relaunchWanted);
                return 1;
            }
            AppPaths.Log("Mise a jour : executable remplace, ancienne version conservee dans " + Path.GetFileName(oldExe) + ".");
            if (relaunchWanted)
            {
                if (!TryRelaunch(target, out var relErr)) AppPaths.Log("Mise a jour : relance impossible : " + relErr);
            }
            return 0;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Mise a jour : processus auxiliaire en erreur : " + ex.Message);
            return 1;
        }
        finally
        {
            if (selfManaged) ScheduleSelfCleanup();
        }
    }

    private static bool WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (ArgumentException) { return true; }
        catch (Exception ex)
        {
            AppPaths.Log("Mise a jour : attente du processus parent impossible : " + ex.Message);
            return false;
        }
    }
}
