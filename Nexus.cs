using System.ComponentModel;
using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KiwiHub;

/// <summary>Erreur de l'API Nexus Mods (message deja formule en francais, sans secret).</summary>
public sealed class NexusApiException : Exception
{
    public int StatusCode { get; }
    public TimeSpan? RetryAfter { get; }
    public NexusApiException(string message, int statusCode = 0, TimeSpan? retryAfter = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
        RetryAfter = retryAfter;
    }
}

/// <summary>Le telechargement direct Nexus est refuse (403) : il faut passer par nxm://.</summary>
public sealed class NexusNxmRequiredException : Exception
{
    public NexusNxmRequiredException(string message) : base(message) { }
}

public sealed class NexusQuotaSnapshot
{
    public int? HourlyRemaining { get; set; }
    public int? HourlyLimit { get; set; }
    public int? DailyRemaining { get; set; }
    public int? DailyLimit { get; set; }
    public string HourlyReset { get; set; } = "";
    public string DailyReset { get; set; } = "";
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class NexusGameInfo
{
    public string Id { get; set; } = "";
    public string DomainName { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class NexusKeyCheck
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
}

public sealed class NexusDirectLinkResult
{
    public bool Direct { get; set; }
    public bool RequiresNxm { get; set; }
    public string Url { get; set; } = "";
    public DateTimeOffset? ExpiresAt { get; set; }
}

/// <summary>Lien nxm:// recu du site Nexus Mods. Le parser ne conserve jamais la cle en clair dans les logs.</summary>
public sealed class NexusNxmLink
{
    public string GameDomain { get; init; } = "";
    public string ModId { get; init; } = "";
    public string FileId { get; init; } = "";
    public string Key { get; init; } = "";
    public long ExpiresUnix { get; init; }
    public string UserId { get; init; } = "";

    public bool IsExpired(DateTimeOffset now) => ExpiresUnix > 0 && now.ToUnixTimeSeconds() >= ExpiresUnix;
    public override string ToString() => $"nxm://{GameDomain}/mods/{ModId}/files/{FileId}";

    public static bool TryParse(string? raw, out NexusNxmLink? link, out string error)
    {
        link = null;
        error = "";
        var value = (raw ?? "").Trim().Trim('"');
        if (value.Length == 0) { error = "Lien nxm vide."; return false; }
        if (!value.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase)) { error = "Lien nxm invalide (schema nxm:// attendu)."; return false; }
        if (value.Any(char.IsControl)) { error = "Lien nxm invalide (caracteres de controle)."; return false; }
        var rest = value[6..];
        var q = rest.IndexOf('?');
        var pathPart = q >= 0 ? rest[..q] : rest;
        var query = q >= 0 ? rest[(q + 1)..] : "";
        pathPart = pathPart.TrimStart('/');
        var slash = pathPart.IndexOf('/');
        if (slash <= 0) { error = "Lien nxm invalide (jeu ou chemin absent)."; return false; }
        string domain;
        string path;
        try
        {
            domain = Uri.UnescapeDataString(pathPart[..slash]).Trim().ToLowerInvariant();
            path = Uri.UnescapeDataString(pathPart[slash..]);
        }
        catch { error = "Lien nxm invalide (encodage)."; return false; }
        if (!NexusSource.IsValidDomain(domain)) { error = "Lien nxm invalide (domaine de jeu invalide)."; return false; }
        var m = Regex.Match(path, @"^/mods/(\d+)/files/(\d+)/?$", RegexOptions.IgnoreCase);
        if (!m.Success) { error = "Lien nxm invalide (format attendu : nxm://jeu/mods/{modId}/files/{fileId})."; return false; }
        var modId = m.Groups[1].Value;
        var fileId = m.Groups[2].Value;
        var queryMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            try
            {
                var k = Uri.UnescapeDataString(part[..eq]).Trim();
                var v = Uri.UnescapeDataString(part[(eq + 1)..]);
                if (k.Length > 0) queryMap[k] = v;
            }
            catch { error = "Lien nxm invalide (parametres)."; return false; }
        }
        if (!queryMap.TryGetValue("key", out var key) || string.IsNullOrWhiteSpace(key))
        {
            error = "Lien nxm incomplet : parametre key absent.";
            return false;
        }
        if (!queryMap.TryGetValue("expires", out var expiresRaw) || !long.TryParse(expiresRaw, out var expires) || expires <= 0)
        {
            error = "Lien nxm incomplet : parametre expires absent ou invalide.";
            return false;
        }
        queryMap.TryGetValue("user_id", out var userId);
        link = new NexusNxmLink { GameDomain = domain, ModId = modId, FileId = fileId, Key = key.Trim(), ExpiresUnix = expires, UserId = (userId ?? "").Trim() };
        return true;
    }
}

/// <summary>Stockage DPAPI (CurrentUser) de la cle API Nexus : jamais en clair dans settings.json ni dans les logs.</summary>
public static class NexusKeyStore
{
    private static string? _cached;
    private static bool _loaded;
    private static string? _loadedRoot;
    private static readonly object Sync = new();

    private static string KeyFile => Path.Combine(AppPaths.Root, "secrets", "nexus.dpapi");

    private static void EnsureLoaded()
    {
        lock (Sync)
        {
            var root = AppPaths.Root;
            if (_loaded && string.Equals(_loadedRoot, root, StringComparison.OrdinalIgnoreCase)) return;
            _loadedRoot = root;
            _loaded = true;
            _cached = ReadFile(KeyFile);
        }
    }

    public static string? GetKey()
    {
        EnsureLoaded();
        lock (Sync) return _cached;
    }

    public static bool HasKey => !string.IsNullOrWhiteSpace(GetKey());

    public static void Save(string? key)
    {
        var value = (key ?? "").Trim();
        if (value.Length == 0) throw new InvalidOperationException("Cle API Nexus vide.");
        var encrypted = Protect(Encoding.UTF8.GetBytes(value));
        var file = KeyFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, file, true);
        lock (Sync) { _cached = value; _loaded = true; _loadedRoot = AppPaths.Root; }
    }

    public static void Delete()
    {
        try { if (File.Exists(KeyFile)) File.Delete(KeyFile); } catch { }
        lock (Sync) { _cached = null; _loaded = true; _loadedRoot = AppPaths.Root; }
    }

    internal static void ResetCacheForTests()
    {
        lock (Sync) { _cached = null; _loaded = false; _loadedRoot = null; }
    }

    private static string? ReadFile(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var bytes = File.ReadAllBytes(file);
            var plain = Unprotect(bytes);
            var value = Encoding.UTF8.GetString(plain).Trim();
            return value.Length == 0 ? null : value;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Cle API Nexus illisible (DPAPI) : " + (ex is Win32Exception ? "dechiffrement refuse" : ex.GetType().Name));
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int CryptProtectUiForbidden = 0x1;

    private static byte[] Protect(byte[] data) => Transform(data, true);

    private static byte[] Unprotect(byte[] data) => Transform(data, false);

    private static byte[] Transform(byte[] data, bool protect)
    {
        var inPtr = Marshal.AllocHGlobal(data.Length);
        DataBlob outBlob = default;
        try
        {
            Marshal.Copy(data, 0, inPtr, data.Length);
            var inBlob = new DataBlob { cbData = data.Length, pbData = inPtr };
            bool ok = protect
                ? CryptProtectData(ref inBlob, "KiwiHub Nexus API key", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            Marshal.FreeHGlobal(inPtr);
        }
    }
}

/// <summary>Declaration du protocole nxm:// dans HKCU (sans droits administrateur).</summary>
public static class NexusProtocolRegistry
{
    public const string ProtocolName = "nxm";
    public const string CommandKeyPath = @"Software\Classes\nxm\shell\open\command";

    public static string CommandFor(string exePath) => "\"" + Path.GetFullPath(exePath) + "\" \"%1\"";

    public static string CurrentCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(CommandKeyPath, false);
            return (key?.GetValue("") as string ?? "").Trim();
        }
        catch { return ""; }
    }

    public static bool IsOurs(string? command, string exePath)
    {
        if (string.IsNullOrWhiteSpace(command) || string.IsNullOrWhiteSpace(exePath)) return false;
        var cmd = command.Trim();
        string first;
        if (cmd.StartsWith('"'))
        {
            var end = cmd.IndexOf('"', 1);
            first = end > 1 ? cmd[1..end] : "";
        }
        else
        {
            var sp = cmd.IndexOf(' ');
            first = sp > 0 ? cmd[..sp] : cmd;
        }
        if (first.Length == 0) return false;
        try { return Path.GetFullPath(first).Equals(Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public static string DescribeHandler(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "(aucun)";
        var cmd = command.Trim();
        string first = cmd;
        if (cmd.StartsWith('"'))
        {
            var end = cmd.IndexOf('"', 1);
            if (end > 1) first = cmd[1..end];
        }
        else
        {
            var sp = cmd.IndexOf(' ');
            if (sp > 0) first = cmd[..sp];
        }
        try { return Path.GetFileNameWithoutExtension(first) + " (" + first + ")"; }
        catch { return cmd.Length > 120 ? cmd[..120] + "..." : cmd; }
    }

    public static void Register(string exePath)
    {
        using var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\nxm", true)
                         ?? throw new InvalidOperationException("Impossible d'enregistrer le protocole nxm:// dans HKCU.");
        root.SetValue("", "URL:NXM Protocol");
        root.SetValue("URL Protocol", "");
        using var cmd = root.CreateSubKey(@"shell\open\command", true)
                        ?? throw new InvalidOperationException("Impossible d'enregistrer la commande nxm:// dans HKCU.");
        cmd.SetValue("", CommandFor(exePath));
    }
}

/// <summary>Nom de mutex/pipe par utilisateur pour l'instance unique et la transmission des liens nxm://.</summary>
public static class NexusIpc
{
    public static string UserTag()
    {
        var raw = Environment.UserName + "|" + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        return hash[..16];
    }

    public static string MutexName => "Local\\KiwiHub.UI." + UserTag();
    public static string PipeName => "KiwiHub.Nxm." + UserTag();

    public static bool Send(string raw, int timeoutMs = 2000)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            using var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine(raw.Trim());
            return true;
        }
        catch { return false; }
    }
}

/// <summary>Conversion BBCode Nexus en Markdown sans HTML brut ni scripts, images limitees aux domaines Nexus.</summary>
public static class NexusContent
{
    public static bool IsNexusImageUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)) return false;
        var host = uri.Host;
        return host.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSafeExternalLink(string? raw)
    {
        return BridgeSecurity.TryGetSafeHttpUri(raw, out _, out _);
    }

    private static string CleanUrl(string raw)
    {
        return raw.Trim().Replace("(", "%28").Replace(")", "%29").Replace(" ", "%20");
    }

    public static string BbCodeToSafeMarkdown(string? bbcode)
    {
        if (string.IsNullOrWhiteSpace(bbcode)) return "";
        var s = bbcode.Replace("\r\n", "\n").Replace('\r', '\n');
        s = Regex.Replace(s, @"<script\b[^>]*>.*?</script\s*>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<style\b[^>]*>.*?</style\s*>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<(?:iframe|object|embed|form|input|button|link|meta)\b[^>]*>.*?</(?:iframe|object|embed|form)\s*>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        for (int i = 0; i < 3; i++) s = Regex.Replace(s, @"<[^>]*>", "");
        s = Regex.Replace(s, @"\[code\](.*?)\[/code\]", m => "\n```\n" + m.Groups[1].Value + "\n```\n", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"\[img(?:=[^\]]*)?\](.*?)\[/img\]", m =>
        {
            var u = WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
            return IsNexusImageUrl(u) ? "\n![image](" + CleanUrl(u) + ")\n" : "";
        }, RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"\[url=([^\]]+)\](.*?)\[/url\]", m =>
        {
            var u = WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
            var text = Regex.Replace(m.Groups[2].Value, @"\[/?[a-z0-9*]+(?:=[^\]]*)?\]", "", RegexOptions.IgnoreCase).Trim();
            if (text.Length == 0) text = u;
            return IsSafeExternalLink(u) ? "[" + text.Replace("]", "") + "](" + CleanUrl(u) + ")" : text;
        }, RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"\[url\](.*?)\[/url\]", m =>
        {
            var u = WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
            return IsSafeExternalLink(u) ? "[" + u + "](" + CleanUrl(u) + ")" : u;
        }, RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"\[b\]", "**", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/b\]", "**", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[i\]", "*", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/i\]", "*", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[u\]", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/u\]", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[s\]", "~~", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/s\]", "~~", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[heading\]", "\n### ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/heading\]", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[h([1-6])\]", "\n" + "### ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/h[1-6]\]", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[quote(?:=[^\]]*)?\]", "\n> ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/quote\]", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[list(?:=[^\]]*)?\]", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/list\]", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[\*\]", "- ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[/?(?:center|left|right|color|size|font|spoiler|media|youtube|size|indent|table|tr|td|th|hr|br|line|pre|code|b|i|u|s|img|url|list|quote|heading|h[1-6]|fill|bg|img|noparse|plain|php|html|xml|md|spoiler|offtopic|member|user|email|attach|collapse|acronym|abbr|anchor|forum|quote|report)[^\]]*\]", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[[a-z0-9_*]+(?:=[^\]]*)?\]", "", RegexOptions.IgnoreCase);
        s = s.Replace("<", "&lt;").Replace(">", "&gt;");
        s = Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
        return s;
    }
}

public sealed class NexusSource : IModSource
{
    public const string SourceId = "nexus";
    public string Id => SourceId;
    public string DisplayName => "Nexus Mods";
    public override string ToString() => DisplayName;

    private const string ApiBase = "https://api.nexusmods.com/v3";
    private const string GraphQlUrl = "https://api.nexusmods.com/v2/graphql";
    private const long MaxApiBytes = 16L * 1024 * 1024;
    public static readonly IReadOnlySet<string> DownloadHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "files.nexus-cdn.com"
    };
    private static readonly TimeSpan CatalogTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan DetailsTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan GamesTtl = TimeSpan.FromHours(1);
    private static readonly TimeSpan ModPayloadTtl = TimeSpan.FromMinutes(2);

    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? _sender;
    private readonly Func<string?> _keyProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private static readonly HttpClient RealHttp = new(new HttpClientHandler()) { Timeout = TimeSpan.FromMinutes(5) };
    private readonly object _sync = new();
    private readonly Dictionary<string, string> _preparedLinks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTimeOffset At, NexusModPayload Payload)> _payloadCache = new(StringComparer.OrdinalIgnoreCase);
    private NexusQuotaSnapshot _quota = new();
    private static readonly HashSet<string> LoggedCdnHosts = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CdnLogSync = new();

    public NexusSource(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null,
        Func<string?>? keyProvider = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _sender = sender;
        _keyProvider = keyProvider ?? NexusKeyStore.GetKey;
        _delay = delay ?? Task.Delay;
    }

    public NexusQuotaSnapshot LastQuota
    {
        get { lock (_sync) return _quota; }
    }

    public static bool IsValidDomain(string? domain) =>
        !string.IsNullOrWhiteSpace(domain) && Regex.IsMatch(domain.Trim(), "^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.IgnoreCase);

    public bool Supports(GameConfig game) => IsValidDomain(game.NexusGameDomain);

    public bool HasKey => !string.IsNullOrWhiteSpace(_keyProvider());

    public CatalogSearchCapabilities Capabilities => new()
    {
        ServerSearch = true,
        SortFields = new() { "downloads", "updated", "newest", "endorsements", "size" },
        SortDirection = true,
        Categories = false,
        ExcludeCategories = false,
        Loaders = false,
        ContentTypes = false,
        MinDownloads = true,
        Freshness = true
    };

    private readonly object _searchSync = new();
    private readonly Dictionary<string, (DateTimeOffset At, CatalogResult Result)> _searchCache = new(StringComparer.Ordinal);

    public async Task<CatalogResult> SearchAsync(GameConfig game, CatalogSearchRequest request, CancellationToken ct = default)
    {
        var domain = DomainFor(game);
        if (!HasKey) throw new NexusApiException("Cle API Nexus absente. Renseigne-la dans Reglages (stockage securise DPAPI).", 401);
        var req = (request ?? new CatalogSearchRequest()).Clone();
        int page = Math.Max(1, req.Page);
        int pageSize = Math.Clamp(req.PageSize, 1, 50);
        var query = (req.Query ?? "").Trim();
        if (query.Length == 1)
            return new CatalogResult { Page = page, PageSize = pageSize, HasMore = false, Message = "Saisissez au moins 2 caracteres pour rechercher sur Nexus Mods." };
        string cacheKey = JsonSerializer.Serialize(req) + "|" + domain;
        lock (_searchSync)
            if (_searchCache.TryGetValue(cacheKey, out var hit) && DateTimeOffset.UtcNow - hit.At < TimeSpan.FromMinutes(2)) return hit.Result;

        var field = (req.Sort ?? "downloads").ToLowerInvariant() switch
        {
            "updated" => "updated",
            "newest" => "new",
            "endorsements" => "endorsements",
            "size" => "size",
            _ => "downloads"
        };
        var filters = new Dictionary<string, object?> { ["games"] = new[] { domain } };
        if (req.MinDownloads > 0) filters["download_count"] = new Dictionary<string, object?> { ["min"] = req.MinDownloads };
        if (req.UpdatedWithinDays > 0) filters["updated_at"] = new Dictionary<string, object?> { ["gte"] = DateTime.UtcNow.AddDays(-req.UpdatedWithinDays).ToString("o") };
        var bodyObj = new Dictionary<string, object?>
        {
            ["filters"] = filters,
            ["sort"] = new Dictionary<string, object?> { ["field"] = field, ["direction"] = req.Descending ? "desc" : "asc" },
            ["pagination"] = new Dictionary<string, object?> { ["type"] = "page", ["page"] = page, ["page_size"] = pageSize }
        };
        if (query.Length >= 2) bodyObj["query"] = query;
        using var doc = await PostJsonAsync("/mods/search", JsonSerializer.Serialize(bodyObj), true, ct);
        var root = doc.RootElement;
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("mods", out var mods) || mods.ValueKind != JsonValueKind.Array)
            throw new NexusApiException("Reponse de recherche Nexus inattendue.", 0);
        var list = new List<CatalogMod>();
        foreach (var m in mods.EnumerateArray())
        {
            var parsed = ParseSearchMod(m, domain);
            if (parsed.Id.Length > 0) list.Add(parsed);
        }
        int total = 0;
        if (root.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            if (meta.TryGetProperty("total_count", out var t1) && t1.TryGetInt32(out var n1)) total = n1;
            else if (meta.TryGetProperty("total", out var t2) && t2.TryGetInt32(out var n2)) total = n2;
        }
        if (total == 0 && data.TryGetProperty("total_count", out var t3) && t3.TryGetInt32(out var n3)) total = n3;
        bool hasMore = total > 0 ? page * pageSize < total : list.Count >= pageSize;
        var result = new CatalogResult
        {
            Mods = list,
            TotalHits = total > 0 ? total : list.Count,
            Page = page,
            PageSize = pageSize,
            HasMore = hasMore,
            Message = total > 0 ? $"{list.Count} sur {total} mod(s) - Nexus Mods ({domain})" : $"{list.Count} mod(s) - Nexus Mods ({domain})"
        };
        lock (_searchSync)
        {
            if (_searchCache.Count >= 64) _searchCache.Clear();
            _searchCache[cacheKey] = (DateTimeOffset.UtcNow, result);
        }
        return result;
    }

    private static string DomainFor(GameConfig game)
    {
        var domain = (game.NexusGameDomain ?? "").Trim().ToLowerInvariant();
        if (!IsValidDomain(domain)) throw new InvalidOperationException("Domaine de jeu Nexus non configuré pour ce jeu (Réglages du jeu → champ Nexus ou saisie manuelle).");
        return domain;
    }

    private string RequireKey()
    {
        var key = (_keyProvider() ?? "").Trim();
        if (key.Length == 0) throw new NexusApiException("Clé API Nexus absente. Renseigne-la dans Réglages (champ masqué, stockage DPAPI).", 401);
        return key;
    }

    private static string PageUrl(string domain, string scopedId) => $"https://www.nexusmods.com/{domain}/mods/{scopedId}";

    private static string CatalogCacheFile(GameConfig game, string domain) =>
        Path.Combine(AppPaths.Root, "cache", "catalog", $"nexus_{HttpDownloader.SafeFileName(game.Key)}_{HttpDownloader.SafeFileName(domain)}.json");

    private static string DetailsCacheFile(string domain, string modId, string version)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"nexus|{domain}|{modId}|{version}"))).ToLowerInvariant();
        return Path.Combine(AppPaths.Root, "cache", "nexus", "details", hash + ".json");
    }

    private static string GamesCacheFile => Path.Combine(AppPaths.Root, "cache", "nexus", "games.json");

    private static bool TryReadCache<T>(string file, TimeSpan ttl, out T? value)
    {
        value = default;
        try
        {
            if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > ttl) return false;
            value = JsonSerializer.Deserialize<T>(File.ReadAllText(file, Encoding.UTF8), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return value != null;
        }
        catch { return false; }
    }

    private static void WriteCache<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value), Encoding.UTF8);
            File.Move(tmp, file, true);
        }
        catch (Exception ex) { AppPaths.Log("Cache Nexus : " + ex.Message); }
    }

    private static string SafeUrlForLog(string url)
    {
        try
        {
            var u = new Uri(url);
            return u.Scheme + "://" + u.Host + u.AbsolutePath;
        }
        catch { return "(url)"; }
    }

    private void UpdateQuota(HttpResponseHeaders headers)
    {
        try
        {
            var q = new NexusQuotaSnapshot { UpdatedAtUtc = DateTimeOffset.UtcNow };
            lock (_sync)
            {
                q.HourlyRemaining = _quota.HourlyRemaining; q.HourlyLimit = _quota.HourlyLimit;
                q.DailyRemaining = _quota.DailyRemaining; q.DailyLimit = _quota.DailyLimit;
                q.HourlyReset = _quota.HourlyReset; q.DailyReset = _quota.DailyReset;
            }
            static string? H(HttpResponseHeaders h, string name) => h.TryGetValues(name, out var vals) ? vals.FirstOrDefault() : null;
            static int? I(string? s) => int.TryParse(s, out var n) ? n : null;
            var v = H(headers, "X-RL-Hourly-Remaining"); if (v != null) q.HourlyRemaining = I(v);
            v = H(headers, "X-RL-Hourly-Limit"); if (v != null) q.HourlyLimit = I(v);
            v = H(headers, "X-RL-Daily-Remaining"); if (v != null) q.DailyRemaining = I(v);
            v = H(headers, "X-RL-Daily-Limit"); if (v != null) q.DailyLimit = I(v);
            v = H(headers, "X-RL-Hourly-Reset"); if (v != null) q.HourlyReset = v;
            v = H(headers, "X-RL-Daily-Reset"); if (v != null) q.DailyReset = v;
            q.UpdatedAtUtc = DateTimeOffset.UtcNow;
            lock (_sync) _quota = q;
        }
        catch { }
    }

    private sealed class RawHttp
    {
        public HttpStatusCode Status { get; set; }
        public string Body { get; set; } = "";
        public HttpResponseHeaders Headers { get; set; } = null!;
        public string Url { get; set; } = "";
        public TimeSpan? RetryAfter { get; set; }
    }

    private HttpRequestMessage MakeRequest(HttpMethod method, string url, string? body, string? key)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("Application-Name", "KiwiHub");
        req.Headers.TryAddWithoutValidation("Application-Version", AppBridge.AppVersion);
        req.Headers.TryAddWithoutValidation("User-Agent", "KiwiHub/" + AppBridge.AppVersion);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (!string.IsNullOrWhiteSpace(key)) req.Headers.TryAddWithoutValidation("apikey", key);
        if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return req;
    }

    private static async Task<string> ReadBoundedAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var declared = resp.Content.Headers.ContentLength;
        if (declared is long d && d > MaxApiBytes) throw new NexusApiException("Réponse API Nexus trop volumineuse.", 0);
        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream(declared is > 0 and <= MaxApiBytes ? (int)declared : 4096);
        var buffer = new byte[81920];
        long total = 0;
        int n;
        while ((n = await input.ReadAsync(buffer, ct)) > 0)
        {
            total += n;
            if (total > MaxApiBytes) throw new NexusApiException("Réponse API Nexus trop volumineuse.", 0);
            ms.Write(buffer, 0, n);
        }
        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static string ProblemDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return "";
            var detail = r.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
            var title = r.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
            var msg = !string.IsNullOrWhiteSpace(detail) ? detail : title;
            if (msg.Length > 240) msg = msg[..240] + "...";
            return msg;
        }
        catch { return ""; }
    }

    private NexusApiException ErrorFor(HttpStatusCode status, string body, TimeSpan? retryAfter = null)
    {
        var code = (int)status;
        var detail = ProblemDetail(body);
        var suffix = detail.Length > 0 ? " Détail Nexus : " + detail : "";
        return code switch
        {
            400 => new NexusApiException("Requête Nexus invalide (400)." + suffix, code),
            401 => new NexusApiException("Clé API Nexus invalide ou absente (401). Vérifie-la dans Réglages." + suffix, code),
            403 => new NexusApiException("Accès refusé par Nexus (403)." + (detail.Length > 0 ? " " + detail : " Le contenu est peut-être réservé aux adultes, en quarantaine ou indisponible pour ce compte."), code),
            404 => new NexusApiException("Ressource Nexus introuvable (404)." + suffix, code),
            410 => new NexusApiException("Lien de téléchargement Nexus expiré (410) : relance le téléchargement depuis la page Nexus." + suffix, code),
            429 => BuildQuotaError(retryAfter, detail),
            451 => new NexusApiException("Contenu adulte Nexus inaccessible (451) : vérifie tes préférences de contenu et ta vérification d'âge sur nexusmods.com." + suffix, code),
            _ => new NexusApiException($"Erreur API Nexus (HTTP {code})." + suffix, code)
        };
    }

    private NexusApiException BuildQuotaError(TimeSpan? retryAfter, string detail = "")
    {
        NexusQuotaSnapshot q;
        lock (_sync) q = _quota;
        var parts = new List<string>();
        if (q.HourlyRemaining is int hr) parts.Add($"requêtes/heure restantes : {hr}");
        if (q.DailyRemaining is int dr) parts.Add($"requêtes/jour restantes : {dr}");
        if (q.HourlyReset.Length > 0) parts.Add("reset horaire : " + q.HourlyReset);
        if (q.DailyReset.Length > 0) parts.Add("reset quotidien : " + q.DailyReset);
        if (retryAfter is TimeSpan ts) parts.Add("réessayer dans " + Math.Max(1, (int)Math.Ceiling(ts.TotalSeconds)) + " s");
        var extra = parts.Count > 0 ? " (" + string.Join(", ", parts) + ")" : "";
        var detailMsg = detail.Length > 0 ? " Détail Nexus : " + detail : "";
        return new NexusApiException("Limite de requêtes Nexus atteinte (429) : quota horaire/journalier dépassé." + extra + "." + detailMsg, 429, retryAfter);
    }

    private async Task<RawHttp> SendRawAsync(HttpMethod method, string url, string? body, bool auth, string? keyOverride, CancellationToken ct)
    {
        var key = "";
        if (auth)
        {
            key = (keyOverride ?? RequireKey()).Trim();
            if (key.Length == 0) throw new NexusApiException("Clé API Nexus absente. Renseigne-la dans Réglages.", 401);
        }
        for (int attempt = 0; ; attempt++)
        {
            using var req = MakeRequest(method, url, body, auth ? key : null);
            using var resp = _sender != null
                ? await _sender(req, ct)
                : await RealHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            UpdateQuota(resp.Headers);
            var text = await ReadBoundedAsync(resp, ct);
            TimeSpan? retryAfter = null;
            if (resp.Headers.RetryAfter != null)
            {
                if (resp.Headers.RetryAfter.Delta is TimeSpan delta) retryAfter = delta;
                else if (resp.Headers.RetryAfter.Date is DateTimeOffset date) retryAfter = date - DateTimeOffset.UtcNow;
                if (retryAfter is TimeSpan ra && ra < TimeSpan.Zero) retryAfter = TimeSpan.Zero;
            }
            var status = resp.StatusCode;
            if ((status == HttpStatusCode.TooManyRequests || (int)status >= 500) && attempt < 2)
            {
                var delay = retryAfter ?? TimeSpan.FromMilliseconds(400 * Math.Pow(2, attempt));
                if (status == HttpStatusCode.TooManyRequests && delay > TimeSpan.FromSeconds(10))
                    throw BuildQuotaError(delay, ProblemDetail(text));
                if (delay < TimeSpan.FromMilliseconds(50)) delay = TimeSpan.FromMilliseconds(50);
                AppPaths.Log($"Nexus {status} sur {SafeUrlForLog(url)} : nouvelle tentative dans {(int)delay.TotalMilliseconds} ms.");
                await _delay(delay, ct);
                continue;
            }
            return new RawHttp { Status = status, Body = text, Headers = resp.Headers, Url = url, RetryAfter = retryAfter };
        }
    }

    private static JsonDocument ParseBody(RawHttp raw)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(raw.Body) ? "{}" : raw.Body); }
        catch (JsonException ex) { throw new NexusApiException("Réponse JSON Nexus illisible.", (int)raw.Status, null, ex); }
    }

    private JsonDocument GetJson(string pathOrUrl, bool auth, string? keyOverride, CancellationToken ct)
    {
        var url = pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? pathOrUrl : ApiBase + pathOrUrl;
        var raw = SendRawAsync(HttpMethod.Get, url, null, auth, keyOverride, ct).GetAwaiter().GetResult();
        if ((int)raw.Status < 200 || (int)raw.Status >= 300) throw ErrorFor(raw.Status, raw.Body, raw.RetryAfter);
        return ParseBody(raw);
    }

    private async Task<JsonDocument> GetJsonAsync(string pathOrUrl, bool auth, CancellationToken ct, string? keyOverride = null)
    {
        var url = pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? pathOrUrl : ApiBase + pathOrUrl;
        var raw = await SendRawAsync(HttpMethod.Get, url, null, auth, keyOverride, ct);
        if ((int)raw.Status < 200 || (int)raw.Status >= 300) throw ErrorFor(raw.Status, raw.Body, raw.RetryAfter);
        return ParseBody(raw);
    }

    private async Task<JsonDocument> PostJsonAsync(string pathOrUrl, string jsonBody, bool auth, CancellationToken ct, string? keyOverride = null)
    {
        var url = pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? pathOrUrl : ApiBase + pathOrUrl;
        var raw = await SendRawAsync(HttpMethod.Post, url, jsonBody, auth, keyOverride, ct);
        if ((int)raw.Status < 200 || (int)raw.Status >= 300) throw ErrorFor(raw.Status, raw.Body, raw.RetryAfter);
        return ParseBody(raw);
    }

    // ---- Authentification / statut ----

    public async Task<NexusKeyCheck> VerifyKeyAsync(string? keyOverride = null, CancellationToken ct = default)
    {
        var key = (keyOverride ?? _keyProvider() ?? "").Trim();
        if (key.Length == 0) return new NexusKeyCheck { Ok = false, Message = "Clé API Nexus absente." };
        try
        {
            using var doc = await GetJsonAsync("/content-settings", true, ct, key);
            return new NexusKeyCheck { Ok = true, Message = "Clé API Nexus valide." };
        }
        catch (NexusApiException ex) when (ex.StatusCode is 401 or 403)
        {
            return new NexusKeyCheck { Ok = false, Message = ex.StatusCode == 401 ? "Clé API Nexus invalide (401)." : "Clé API Nexus refusée (403)." };
        }
    }

    // ---- Jeux Nexus (GraphQL v2) ----

    public async Task<List<NexusGameInfo>> ListGamesAsync(bool force = false, CancellationToken ct = default)
    {
        if (!force && TryReadCache<List<NexusGameInfo>>(GamesCacheFile, GamesTtl, out var cached) && cached != null) return cached;
        try
        {
            // Une seule page (100 jeux les plus telecharges) : paginer les ~6000 jeux Nexus
            // ferait des dizaines d'appels API et depasserait le quota pour une simple liste d'aide.
            var result = new List<NexusGameInfo>();
            var body = JsonSerializer.Serialize(new
            {
                query = "query NexusGames($count:Int!){games(sort:[{downloads:{direction:DESC}}],offset:0,count:$count){nodes{id domainName name} totalCount}}",
                variables = new { count = 100 }
            });
            using (var doc = await PostJsonAsync(GraphQlUrl, body, false, ct))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
                {
                    var em = errors[0].TryGetProperty("message", out var me) && me.ValueKind == JsonValueKind.String ? me.GetString() ?? "" : "erreur GraphQL";
                    throw new NexusApiException("Liste des jeux Nexus indisponible (" + em + "). Saisis le game_domain à la main dans les réglages du jeu.", 0);
                }
                if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                    || !data.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Object)
                    throw new NexusApiException("Liste des jeux Nexus indisponible (réponse inattendue). Saisis le game_domain à la main.", 0);
                if (games.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var node in nodes.EnumerateArray())
                    {
                        var id = node.TryGetProperty("id", out var idEl) ? idEl.ToString() ?? "" : "";
                        var domainName = Str(node, "domainName").Trim().ToLowerInvariant();
                        var name = Str(node, "name").Trim();
                        if (domainName.Length == 0) continue;
                        result.Add(new NexusGameInfo { Id = id, DomainName = domainName, Name = name });
                    }
                }
            }
            if (result.Count == 0) throw new NexusApiException("Liste des jeux Nexus vide ou indisponible. Saisis le game_domain à la main.", 0);
            WriteCache(GamesCacheFile, result);
            return result;
        }
        catch (NexusApiException)
        {
            if (TryReadCache<List<NexusGameInfo>>(GamesCacheFile, TimeSpan.FromDays(7), out var stale) && stale != null && stale.Count > 0) return stale;
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            if (TryReadCache<List<NexusGameInfo>>(GamesCacheFile, TimeSpan.FromDays(7), out var stale) && stale != null && stale.Count > 0) return stale;
            throw new NexusApiException("Liste des jeux Nexus indisponible (" + ex.Message + "). Saisis le game_domain à la main dans les réglages du jeu.", 0, null, ex);
        }
    }

    public NexusKeyCheck VerifyKey(string? keyOverride = null, CancellationToken ct = default) => VerifyKeyAsync(keyOverride, ct).GetAwaiter().GetResult();

    // ---- Catalogue ----

    private sealed class NexusCatalogCache
    {
        public int TotalHits { get; set; }
        public List<CatalogMod> Mods { get; set; } = new();
    }

    private static string Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ValueKind == JsonValueKind.Number ? v.ToString() : "";
    }

    private static long Long(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var ls)) return ls;
        return 0;
    }

    private static bool Bool(JsonElement e, string name, bool def = false)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return def;
        return v.ValueKind == JsonValueKind.True ? true : v.ValueKind == JsonValueKind.False ? false : def;
    }

    private static DateTime Date(JsonElement e, string name)
    {
        var s = Str(e, name);
        return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d : DateTime.MinValue;
    }

    private static string SafeIcon(string? raw) => NexusContent.IsNexusImageUrl(raw) ? raw!.Trim() : "";

    private static CatalogMod ParseSearchMod(JsonElement m, string domainFallback)
    {
        var game = m.TryGetProperty("game", out var ge) && ge.ValueKind == JsonValueKind.Object ? ge : default;
        var domain = Str(game, "domain_name");
        if (domain.Length == 0) domain = domainFallback;
        var scoped = Str(m, "game_scoped_id");
        var author = "";
        if (m.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.Object) author = Str(a, "name");
        if (author.Length == 0) author = Str(m, "author");
        var categories = new List<string>();
        if (m.TryGetProperty("category", out var cat) && cat.ValueKind == JsonValueKind.Object)
        {
            var cn = Str(cat, "name");
            if (cn.Length > 0) categories.Add(cn);
        }
        var icon = SafeIcon(Str(m, "thumbnail_url"));
        if (icon.Length == 0) icon = SafeIcon(Str(m, "picture_url"));
        return new CatalogMod
        {
            SourceId = SourceId,
            Id = scoped,
            SourceUid = Str(m, "id"),
            Name = Str(m, "name"),
            Author = author,
            Summary = Str(m, "summary"),
            IconUrl = icon,
            PageUrl = PageUrl(domain, scoped),
            Downloads = Long(m, "downloads"),
            Created = Date(m, "created_at"),
            Updated = Date(m, "updated_at"),
            Categories = categories,
            Nsfw = Bool(m, "adult") || Bool(m, "adult_content"),
            LatestVersionLabel = Str(m, "version")
        };
    }

    private async Task<List<CatalogMod>> SearchModsAsync(string domain, string? query, string sortField, int pageSize, int maxPages, CancellationToken ct)
    {
        var list = new List<CatalogMod>();
        string? cursor = null;
        for (int page = 0; page < maxPages; page++)
        {
            var bodyObj = new Dictionary<string, object?>
            {
                ["filters"] = new Dictionary<string, object?> { ["games"] = new[] { domain } },
                ["sort"] = new Dictionary<string, object?> { ["field"] = sortField, ["direction"] = "desc" },
                ["pagination"] = new Dictionary<string, object?> { ["type"] = "cursor", ["page_size"] = Math.Clamp(pageSize, 1, 100) }
            };
            if (!string.IsNullOrWhiteSpace(query) && query.Trim().Length >= 2) bodyObj["query"] = query.Trim();
            if (!string.IsNullOrWhiteSpace(cursor)) ((Dictionary<string, object?>)bodyObj["pagination"]!)["cursor"] = cursor;
            var body = JsonSerializer.Serialize(bodyObj);
            try
            {
                using var doc = await PostJsonAsync("/mods/search", body, true, ct);
                var root = doc.RootElement;
                if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                    || !data.TryGetProperty("mods", out var mods) || mods.ValueKind != JsonValueKind.Array)
                    throw new NexusApiException("Réponse de recherche Nexus inattendue (endpoint Experimental susceptible d'avoir changé).", 0);
                foreach (var m in mods.EnumerateArray())
                {
                    var parsed = ParseSearchMod(m, domain);
                    if (parsed.Id.Length > 0) list.Add(parsed);
                }
                cursor = null;
                if (root.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
                    cursor = Str(meta, "next_cursor");
                if (string.IsNullOrWhiteSpace(cursor)) break;
            }
            catch (NexusApiException)
            {
                throw;
            }
        }
        return list;
    }

    private async Task<List<string>> GetTrendingScopedIdsAsync(string domain, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync($"/games/{Uri.EscapeDataString(domain)}/trending-mods", false, ct);
            var ids = new List<string>();
            var root = doc.RootElement;
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("mods", out var mods) && mods.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in mods.EnumerateArray())
                {
                    var url = Str(m, "mod_page_url");
                    var match = Regex.Match(url, @"/mods/(\d+)(?:[/?#]|$)");
                    if (match.Success) ids.Add(match.Groups[1].Value);
                }
            }
            return ids;
        }
        catch (NexusApiException ex) when (ex.StatusCode == 404)
        {
            throw new NexusApiException("Jeu Nexus introuvable (domaine « " + domain + " »). Vérifie le game_domain dans les réglages du jeu.", 404);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Tendances Nexus indisponibles : " + ex.Message);
            return new List<string>();
        }
    }

    public async Task<CatalogResult> GetCatalogAsync(GameConfig game, bool force, CancellationToken ct = default)
    {
        var domain = DomainFor(game);
        var file = CatalogCacheFile(game, domain);
        if (!force && TryReadCache<NexusCatalogCache>(file, CatalogTtl, out var cached) && cached != null)
            return new CatalogResult { Mods = cached.Mods, TotalHits = cached.TotalHits, FromCache = true, Message = $"{cached.Mods.Count} sur {cached.TotalHits} mods - Nexus Mods ({domain}, cache)" };
        if (string.IsNullOrWhiteSpace(_keyProvider()))
        {
            if (TryReadCache<NexusCatalogCache>(file, TimeSpan.FromDays(7), out var staleNoKey) && staleNoKey != null)
                return new CatalogResult { Mods = staleNoKey.Mods, TotalHits = staleNoKey.TotalHits, FromCache = true, Stale = true, Offline = true, Message = $"{staleNoKey.Mods.Count} mods - cache Nexus (clé API absente)" };
            throw new NexusApiException("Clé API Nexus absente. Renseigne-la dans Réglages (stockage sécurisé DPAPI).", 401);
        }
        try
        {
            var trending = await GetTrendingScopedIdsAsync(domain, ct);
            var popular = await SearchModsAsync(domain, null, "downloads", 50, 2, ct);
            var recent = await SearchModsAsync(domain, null, "new", 25, 1, ct);
            var byId = new Dictionary<string, CatalogMod>(StringComparer.OrdinalIgnoreCase);
            var ordered = new List<CatalogMod>();
            void Add(CatalogMod m)
            {
                if (string.IsNullOrWhiteSpace(m.Id) || byId.ContainsKey(m.Id)) return;
                byId[m.Id] = m;
                ordered.Add(m);
            }
            foreach (var t in trending)
                if (byId.TryGetValue(t, out var tm)) { /* place en tete plus bas */ }
            var trendingMods = trending.Select(id => popular.Concat(recent).FirstOrDefault(x => x.Id == id)).Where(x => x != null).Select(x => x!).ToList();
            foreach (var tm in trendingMods) Add(tm);
            foreach (var m in popular) Add(m);
            foreach (var m in recent) Add(m);
            var total = popular.Count + recent.Count;
            var payload = new NexusCatalogCache { TotalHits = total, Mods = ordered };
            WriteCache(file, payload);
            return new CatalogResult { Mods = ordered, TotalHits = total, Message = $"{ordered.Count} mods - Nexus Mods ({domain})" };
        }
        catch (Exception ex)
        {
            if (TryReadCache<NexusCatalogCache>(file, TimeSpan.FromDays(7), out var stale) && stale != null)
            {
                AppPaths.Log("Catalogue Nexus hors-ligne, repli cache : " + ex.Message);
                return new CatalogResult { Mods = stale.Mods, TotalHits = stale.TotalHits, FromCache = true, Stale = true, Offline = true, Message = $"{stale.Mods.Count} mods - cache hors-ligne Nexus" };
            }
            throw;
        }
    }

    public async Task<CatalogMod?> GetModAsync(GameConfig game, string id, CancellationToken ct = default)
    {
        var domain = DomainFor(game);
        if (string.IsNullOrWhiteSpace(id)) return null;
        try
        {
            var payload = await FetchModPayloadAsync(domain, id, ct);
            return payload.Mod;
        }
        catch (NexusApiException ex) when (ex.StatusCode == 404) { return null; }
    }

    private sealed class NexusModPayload
    {
        public CatalogMod Mod { get; set; } = new();
        public string Description { get; set; } = "";
        public List<ModImage> Images { get; set; } = new();
        public string MainFileVersionScopedId { get; set; } = "";
        public string MainFileVersionId { get; set; } = "";
    }

    private async Task<NexusModPayload> FetchModPayloadAsync(string domain, string modId, CancellationToken ct)
    {
        var cacheKey = domain + "|" + modId;
        lock (_sync)
        {
            if (_payloadCache.TryGetValue(cacheKey, out var pc) && DateTimeOffset.UtcNow - pc.At < ModPayloadTtl) return pc.Payload;
        }
        using var doc = await GetJsonAsync($"/games/{Uri.EscapeDataString(domain)}/mods/{Uri.EscapeDataString(modId)}", true, ct);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            throw new NexusApiException("Détail du mod Nexus indisponible (endpoint Experimental susceptible d'avoir changé).", 0);
        var scoped = Str(data, "game_scoped_id");
        if (scoped.Length == 0) scoped = modId;
        var composite = Str(data, "id");
        var author = Str(data, "author");
        if (author.Length == 0 && data.TryGetProperty("uploader", out var upl) && upl.ValueKind == JsonValueKind.Object) author = Str(upl, "name");
        var icon = "";
        var images = new List<ModImage>();
        void AddImage(JsonElement img, string caption)
        {
            var url = Str(img, "url");
            if (!NexusContent.IsNexusImageUrl(url)) return;
            if (icon.Length == 0) icon = url;
            images.Add(new ModImage { Url = url, Caption = caption });
        }
        if (data.TryGetProperty("primary_image", out var pi) && pi.ValueKind == JsonValueKind.Object) AddImage(pi, Str(pi, "caption"));
        if (data.TryGetProperty("gallery_images", out var gal) && gal.ValueKind == JsonValueKind.Array)
            foreach (var g in gal.EnumerateArray())
            {
                var cap = Str(g, "caption");
                if (cap.Length == 0) cap = Str(g, "title");
                if (cap.Length == 0) cap = Str(g, "alt");
                AddImage(g, cap);
            }
        var version = Str(data, "version");
        var mod = new CatalogMod
        {
            SourceId = SourceId,
            Id = scoped,
            SourceUid = composite,
            Name = Str(data, "name"),
            Author = author,
            Summary = "",
            IconUrl = icon,
            PageUrl = PageUrl(domain, scoped),
            Downloads = data.TryGetProperty("stats", out var st) && st.ValueKind == JsonValueKind.Object ? Long(st, "downloads") : Long(data, "downloads"),
            Created = Date(data, "created_at"),
            Updated = Date(data, "updated_at"),
            Nsfw = Bool(data, "adult_content") || Bool(data, "adult"),
            LatestVersionLabel = version
        };
        if (data.TryGetProperty("category", out var cat) && cat.ValueKind == JsonValueKind.Object)
        {
            var cn = Str(cat, "name");
            if (cn.Length > 0) mod.Categories.Add(cn);
        }
        var mainScoped = ""; var mainId = "";
        if (data.TryGetProperty("main_file_version", out var mfv) && mfv.ValueKind == JsonValueKind.Object)
        {
            mainScoped = Str(mfv, "game_scoped_id");
            mainId = Str(mfv, "id");
        }
        var payload = new NexusModPayload
        {
            Mod = mod,
            Description = Str(data, "description"),
            Images = images,
            MainFileVersionScopedId = mainScoped,
            MainFileVersionId = mainId
        };
        lock (_sync) _payloadCache[cacheKey] = (DateTimeOffset.UtcNow, payload);
        return payload;
    }

    private sealed class NexusVersionInfo
    {
        public string Id { get; set; } = "";
        public string GameScopedId { get; set; } = "";
        public string FileUid { get; set; } = "";
        public string FileName { get; set; } = "";
        public string Version { get; set; } = "";
        public string Name { get; set; } = "";
        public long SizeBytes { get; set; }
        public DateTime UploadedAt { get; set; }
        public string Category { get; set; } = "";
        public bool SupportsModManagers { get; set; } = true;
        public string SecurityScanStatus { get; set; } = "";
        public string Description { get; set; } = "";
    }

    private static NexusVersionInfo ParseFileVersion(JsonElement e)
    {
        var info = new NexusVersionInfo
        {
            Id = Str(e, "id"),
            GameScopedId = Str(e, "game_scoped_id"),
            Version = Str(e, "version"),
            Name = Str(e, "name"),
            SizeBytes = Long(e, "size_in_bytes"),
            UploadedAt = Date(e, "uploaded_at"),
            Category = Str(e, "category"),
            SupportsModManagers = Bool(e, "supports_mod_managers", true),
            SecurityScanStatus = Str(e, "security_scan_status"),
            Description = Str(e, "description")
        };
        if (info.Version.Length == 0) info.Version = info.Name;
        if (e.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.Object)
        {
            info.FileUid = Str(f, "id");
            info.FileName = Str(f, "name");
        }
        if (info.FileName.Length == 0) info.FileName = info.Name;
        return info;
    }

    private async Task<NexusVersionInfo> GetFileVersionAsync(string domain, string fileId, CancellationToken ct)
    {
        using var doc = await GetJsonAsync($"/games/{Uri.EscapeDataString(domain)}/mod-file-versions/{Uri.EscapeDataString(fileId)}", true, ct);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            throw new NexusApiException("Version de fichier Nexus indisponible (endpoint Experimental susceptible d'avoir changé).", 0);
        var info = ParseFileVersion(data);
        if (info.GameScopedId.Length == 0) info.GameScopedId = fileId;
        return info;
    }

    public async Task<List<CatalogVersion>> GetVersionsAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default)
    {
        if (mod.Versions.Count > 0) return mod.Versions;
        var domain = DomainFor(game);
        var payload = await FetchModPayloadAsync(domain, mod.Id, ct);
        mod.SourceUid = payload.Mod.SourceUid;
        if (mod.Author.Length == 0) mod.Author = payload.Mod.Author;
        if (mod.IconUrl.Length == 0) mod.IconUrl = payload.Mod.IconUrl;
        if (string.IsNullOrWhiteSpace(payload.MainFileVersionScopedId)) return mod.Versions;
        var mainInfo = await GetFileVersionAsync(domain, payload.MainFileVersionScopedId, ct);
        if (string.IsNullOrWhiteSpace(mainInfo.FileUid)) return mod.Versions;
        using var doc = await GetJsonAsync($"/mod-files/{Uri.EscapeDataString(mainInfo.FileUid)}/versions", true, ct);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("versions", out var versions) || versions.ValueKind != JsonValueKind.Array)
            throw new NexusApiException("Versions du fichier Nexus indisponibles (endpoint Experimental susceptible d'avoir changé).", 0);
        var list = new List<CatalogVersion>();
        foreach (var v in versions.EnumerateArray())
        {
            var info = ParseFileVersion(v);
            if (info.GameScopedId.Length == 0 || info.FileUid.Length == 0) continue;
            var scan = info.SecurityScanStatus.ToLowerInvariant();
            var cat = info.Category.ToLowerInvariant();
            if (scan.Length > 0 && scan != "cleared") continue;
            if (cat is "removed" or "archived" or "old_version") continue;
            if (!info.SupportsModManagers) continue;
            var fileName = string.IsNullOrWhiteSpace(info.FileName) ? $"{HttpDownloader.SafeFileName(mod.Name)}-{info.Version}.zip" : info.FileName;
            list.Add(new CatalogVersion
            {
                Version = info.Version,
                VersionId = info.Id,
                FileId = info.GameScopedId,
                FileName = HttpDownloader.SafeFileName(fileName),
                FileSize = info.SizeBytes,
                DateCreated = info.UploadedAt,
                Description = info.Description,
                ProjectId = mod.Id,
                GameDomain = domain,
                ManualUrl = mod.PageUrl,
                SupportsModManagers = info.SupportsModManagers,
                SecurityScanStatus = info.SecurityScanStatus
            });
        }
        mod.Versions = list.OrderByDescending(v => v.DateCreated).ToList();
        if (mod.Versions.Count > 0) mod.LatestVersionLabel = mod.Versions[0].Version;
        return mod.Versions;
    }

    public async Task<CatalogVersion?> GetLatestVersionAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default)
    {
        if (mod.Latest != null && mod.Versions.Count > 0) return mod.Latest;
        var list = await GetVersionsAsync(game, mod, ct);
        return list.FirstOrDefault();
    }

    public string? ResolveDependencyId(List<CatalogMod> catalog, string dependency) => dependency;

    public async Task<ModDetails> GetDetailsAsync(GameConfig game, CatalogMod mod, CatalogVersion? version, CancellationToken ct = default)
    {
        var domain = DomainFor(game);
        var verLabel = version?.Version ?? mod.LatestVersionLabel;
        if (verLabel.Length == 0) verLabel = "latest";
        var cacheFile = DetailsCacheFile(domain, mod.Id, verLabel);
        if (TryReadCache<ModDetails>(cacheFile, DetailsTtl, out var cached) && cached != null) return cached;
        var payload = await FetchModPayloadAsync(domain, mod.Id, ct);
        var details = new ModDetails
        {
            ShortDescription = mod.Summary,
            SourceUrl = mod.PageUrl,
            Markdown = NexusContent.BbCodeToSafeMarkdown(payload.Description),
            Images = payload.Images.ToList()
        };
        if (string.IsNullOrWhiteSpace(details.Markdown)) details.Markdown = mod.Summary;
        WriteCache(cacheFile, details);
        return details;
    }

    public string? CompatibilityError(GameConfig game, CatalogMod mod, CatalogVersion? version)
    {
        if (version == null) return null;
        if (string.IsNullOrWhiteSpace(game.NexusGameDomain)) return "Domaine de jeu Nexus non configuré pour ce jeu.";
        if (!string.IsNullOrWhiteSpace(version.GameDomain) && !version.GameDomain.Equals(game.NexusGameDomain, StringComparison.OrdinalIgnoreCase))
            return $"Ce fichier Nexus cible {version.GameDomain}, pas {game.NexusGameDomain}.";
        if (!version.SupportsModManagers) return "Ce fichier Nexus n'autorise pas l'installation par un gestionnaire de mods.";
        if (!string.IsNullOrWhiteSpace(version.SecurityScanStatus) && !version.SecurityScanStatus.Equals("cleared", StringComparison.OrdinalIgnoreCase))
            return $"Fichier Nexus non téléchargeable (scan de sécurité : {version.SecurityScanStatus}).";
        return null;
    }

    // ---- Telechargement ----

    private static string LinkKey(CatalogVersion v) => (v.GameDomain ?? "") + "|" + (v.FileId ?? "") + "|" + (v.VersionId ?? "") + "|" + (v.Version ?? "");

    private void StorePreparedLink(CatalogVersion v, string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        lock (_sync) _preparedLinks[LinkKey(v)] = url;
    }

    private string? TakePreparedLink(CatalogVersion v)
    {
        var key = LinkKey(v);
        lock (_sync)
        {
            if (_preparedLinks.TryGetValue(key, out var url)) { _preparedLinks.Remove(key); return url; }
        }
        return null;
    }

    private static string? FirstDownloadUrl(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array) return null;
        foreach (var l in links.EnumerateArray())
        {
            var u = Str(l, "url");
            if (!string.IsNullOrWhiteSpace(u)) return u.Trim();
        }
        return null;
    }

    private static string ValidateSignedDownloadUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new NexusApiException("Lien de téléchargement Nexus refuse : URL invalide.", 0);
        if (!HttpDownloader.IsAllowedHttpsUri(uri, DownloadHosts, out var why))
            throw new NexusApiException("Lien de téléchargement Nexus refuse : " + why + ". Seul l'hôte officiel files.nexus-cdn.com est autorisé.", 0);
        LogCdnHostOnce(uri.Host);
        return url;
    }

    private static void LogCdnHostOnce(string host)
    {
        lock (CdnLogSync)
        {
            if (!LoggedCdnHosts.Add(host)) return;
        }
        AppPaths.Log("Nexus CDN hote : " + host);
    }

    private async Task<NexusDirectLinkResult> RequestDownloadLinkAsync(string domain, string fileId, string? nxmKey, long? nxmExpires, CancellationToken ct)
    {
        var url = $"{ApiBase}/games/{Uri.EscapeDataString(domain)}/mod-file-versions/{Uri.EscapeDataString(fileId)}/download-link";
        if (!string.IsNullOrWhiteSpace(nxmKey) && nxmExpires is long exp)
            url += "?key=" + Uri.EscapeDataString(nxmKey) + "&expires=" + exp.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var raw = await SendRawAsync(HttpMethod.Get, url, null, true, null, ct);
        var code = (int)raw.Status;
        if (code == 200)
        {
            using var doc = ParseBody(raw);
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : default;
            var link = FirstDownloadUrl(data);
            if (string.IsNullOrWhiteSpace(link))
                throw new NexusApiException("Réponse Nexus sans lien de téléchargement (endpoint Experimental susceptible d'avoir changé).", 0);
            DateTimeOffset? expires = null;
            var expStr = data.ValueKind == JsonValueKind.Object ? Str(data, "expires_at") : "";
            if (DateTimeOffset.TryParse(expStr, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var e)) expires = e;
            return new NexusDirectLinkResult { Direct = true, Url = ValidateSignedDownloadUrl(link), ExpiresAt = expires };
        }
        if (code == 403 && string.IsNullOrWhiteSpace(nxmKey))
            return new NexusDirectLinkResult { Direct = false, RequiresNxm = true };
        if (code == 403)
            throw new NexusApiException("Lien nxm refusé (403) : fichier indisponible, en quarantaine, modéré ou non autorisé pour ce compte." + (ProblemDetail(raw.Body).Length > 0 ? " Détail Nexus : " + ProblemDetail(raw.Body) : ""), 403);
        if (code == 410)
            throw new NexusApiException("Lien nxm expiré (410) : relance le téléchargement depuis la page Nexus.", 410);
        if (code == 400 && !string.IsNullOrWhiteSpace(nxmKey))
            throw new NexusApiException("Lien nxm invalide ou clé de téléchargement refusée (400) : relance-le depuis la page Nexus.", 400);
        throw ErrorFor(raw.Status, raw.Body, raw.RetryAfter);
    }

    /// <summary>Essaie le telechargement direct sans key/expires. 200 = direct, 403 = nxm requis (jamais affiche "Premium").</summary>
    internal async Task<NexusDirectLinkResult> ProbeDirectDownloadAsync(string domain, string fileId, CancellationToken ct = default)
    {
        return await RequestDownloadLinkAsync(domain, fileId, null, null, ct);
    }

    private async Task<string> DownloadSignedAsync(string url, CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress, CancellationToken ct)
    {
        ValidateSignedDownloadUrl(url);
        if (version.FileSize <= 0 && expectedSize > 0) version.FileSize = expectedSize;
        var path = await HttpDownloader.DownloadPublishedWithoutHashesAsync(url, fileName, expectedSize, DownloadHosts, progress, ct);
        version.DownloadUrl = ""; // jamais de lien signe persiste dans installed.json
        return path;
    }

    public async Task<string> DownloadAsync(CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(version.GameDomain) || string.IsNullOrWhiteSpace(version.FileId))
            throw new NexusApiException("Téléchargement Nexus impossible : identifiants de fichier absents.", 0);
        var prepared = TakePreparedLink(version);
        if (!string.IsNullOrWhiteSpace(prepared))
            return await DownloadSignedAsync(prepared, version, fileName, expectedSize, progress, ct);
        NexusDirectLinkResult result;
        try
        {
            result = await ProbeDirectDownloadAsync(version.GameDomain, version.FileId, ct);
        }
        catch (NexusNxmRequiredException) { result = new NexusDirectLinkResult { RequiresNxm = true }; }
        if (result.RequiresNxm || !result.Direct || string.IsNullOrWhiteSpace(result.Url))
        {
            var page = string.IsNullOrWhiteSpace(version.ManualUrl) ? "la page du mod sur nexusmods.com" : version.ManualUrl;
            throw new NexusNxmRequiredException($"Téléchargement direct indisponible pour « {version.Version} » (403). Pour un compte gratuit, ouvre {page}, clique sur « Télécharger avec le gestionnaire de mods » (nxm://) puis laisse KiwiHub finir l'installation. Si le fichier est en quarantaine ou modéré, il n'est pas téléchargeable.");
        }
        return await DownloadSignedAsync(result.Url, version, fileName, expectedSize, progress, ct);
    }

    /// <summary>Résout un lien nxm:// : vérifie que le fileId appartient bien au mod, puis obtient le lien signé via key+expires.</summary>
    public async Task<(CatalogMod Mod, CatalogVersion Version)> ResolveNxmAsync(GameConfig game, NexusNxmLink link, CancellationToken ct = default)
    {
        var domain = DomainFor(game);
        if (!domain.Equals(link.GameDomain, StringComparison.OrdinalIgnoreCase))
            throw new NexusApiException($"Lien nxm pour le jeu « {link.GameDomain} », mais le jeu configuré cible « {domain} ».", 400);
        if (link.IsExpired(DateTimeOffset.UtcNow))
            throw new NexusApiException("Lien nxm expiré (expires dépassé) : relance le téléchargement depuis la page Nexus.", 410);
        var versionInfo = await GetFileVersionAsync(domain, link.FileId, ct);
        if (!versionInfo.GameScopedId.Equals(link.FileId, StringComparison.OrdinalIgnoreCase))
            throw new NexusApiException("Lien nxm incohérent : l'identifiant de fichier retourné par Nexus ne correspond pas au fileId du lien.", 400);
        var scan = versionInfo.SecurityScanStatus.ToLowerInvariant();
        if (scan == "quarantined")
            throw new NexusApiException("Fichier Nexus en quarantaine : téléchargement refusé.", 403);
        if (scan.Length > 0 && scan != "cleared")
            throw new NexusApiException($"Scan de sécurité Nexus non validé (statut : {versionInfo.SecurityScanStatus}) : téléchargement refusé.", 403);
        if (!versionInfo.SupportsModManagers)
            throw new NexusApiException("Ce fichier Nexus n'autorise pas l'installation par un gestionnaire de mods.", 403);
        var cat = versionInfo.Category.ToLowerInvariant();
        if (cat is "removed" or "archived")
            throw new NexusApiException($"Fichier Nexus retiré ou archivé (catégorie : {versionInfo.Category}) : téléchargement refusé.", 403);

        var payload = await FetchModPayloadAsync(domain, link.ModId, ct);
        if (!payload.Mod.Id.Equals(link.ModId, StringComparison.OrdinalIgnoreCase))
            throw new NexusApiException("Lien nxm incohérent : le modId du lien ne correspond pas au mod retourné par Nexus.", 400);
        var composite = payload.Mod.SourceUid;
        if (string.IsNullOrWhiteSpace(composite))
            throw new NexusApiException("Lien nxm impossible à vérifier : identifiant interne du mod Nexus absent.", 0);
        bool belongs = false;
        using (var filesDoc = await GetJsonAsync($"/mods/{Uri.EscapeDataString(composite)}/files", true, ct))
        {
            if (filesDoc.RootElement.TryGetProperty("data", out var fd) && fd.ValueKind == JsonValueKind.Object
                && fd.TryGetProperty("mod_files", out var mfs) && mfs.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in mfs.EnumerateArray())
                {
                    if (Str(f, "id").Equals(versionInfo.FileUid, StringComparison.OrdinalIgnoreCase)) { belongs = true; break; }
                }
            }
        }
        if (!belongs)
            throw new NexusApiException($"Le fichier nxm (fileId {link.FileId}) n'appartient pas au mod {link.ModId} d'après la liste officielle des fichiers Nexus.", 400);
        var linkResult = await RequestDownloadLinkAsync(domain, link.FileId, link.Key, link.ExpiresUnix, ct);
        if (!linkResult.Direct || string.IsNullOrWhiteSpace(linkResult.Url))
            throw new NexusApiException("Lien nxm accepté mais aucun lien signé retourné par Nexus.", 0);
        var fileName = string.IsNullOrWhiteSpace(versionInfo.FileName) ? $"{HttpDownloader.SafeFileName(payload.Mod.Name)}-{versionInfo.Version}.zip" : versionInfo.FileName;
        var ver = new CatalogVersion
        {
            Version = versionInfo.Version,
            VersionId = versionInfo.Id,
            FileId = link.FileId,
            FileName = HttpDownloader.SafeFileName(fileName),
            FileSize = versionInfo.SizeBytes,
            DateCreated = versionInfo.UploadedAt,
            Description = versionInfo.Description,
            ProjectId = payload.Mod.Id,
            GameDomain = domain,
            ManualUrl = payload.Mod.PageUrl,
            SupportsModManagers = versionInfo.SupportsModManagers,
            SecurityScanStatus = versionInfo.SecurityScanStatus,
            DownloadUrl = ""
        };
        StorePreparedLink(ver, linkResult.Url);
        payload.Mod.Versions = new List<CatalogVersion> { ver };
        payload.Mod.LatestVersionLabel = ver.Version;
        return (payload.Mod, ver);
    }
}
