using System.Diagnostics;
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

    internal static bool LaunchHelper(int pid, string target, string newExe, string oldExe, string sha256, out string error)
    {
        error = "";
        if (HelperLauncherOverride != null) return HelperLauncherOverride(pid, target, newExe, oldExe, sha256);
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) { error = "Executable courant introuvable."; return false; }
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory
            };
            foreach (var arg in new[]
            {
                "--apply-update", "--pid=" + pid.ToString(), "--target=" + target, "--new=" + newExe,
                "--old=" + oldExe, "--sha256=" + sha256, "--relaunch"
            }) psi.ArgumentList.Add(arg);
            if (Process.Start(psi) == null) { error = "Processus auxiliaire non demarre."; return false; }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Processus auxiliaire : attend la fermeture de KiwiHub, remplace l'exe, restaure l'ancien en cas d'echec, relance.</summary>
    public static int RunHelper(string[] args)
    {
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
            if (!ApplyFiles(target, newExe, oldExe, out var err))
            {
                AppPaths.Log("Mise a jour : remplacement echoue, ancienne version restauree : " + err);
                return 1;
            }
            AppPaths.Log("Mise a jour : executable remplace, ancienne version conservee dans " + Path.GetFileName(oldExe) + ".");
            if (map.ContainsKey("relaunch"))
            {
                try
                {
                    var psi = new ProcessStartInfo { FileName = target, UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target) ?? "" };
                    Process.Start(psi);
                }
                catch (Exception ex) { AppPaths.Log("Mise a jour : relance impossible : " + ex.Message); }
            }
            return 0;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Mise a jour : processus auxiliaire en erreur : " + ex.Message);
            return 1;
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
