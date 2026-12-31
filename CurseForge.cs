using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace KiwiHub;

public sealed class CurseForgeSource : IModSource
{
    public string Id => "curseforge";
    public string DisplayName => "CurseForge";
    public override string ToString() => DisplayName;
    public static readonly IReadOnlySet<string> DownloadHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "edge.forgecdn.net", "mediafilez.forgecdn.net", "media.forgecdn.net"
    };
    private const string Base = "https://api.curseforge.com/v1";
    private const int PageSize = 50;
    private const int MaxPages = 5;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);

    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? _sender;
    public CurseForgeSource(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null) => _sender = sender;

    private static string _apiKey = "";
    public static void SetApiKey(string? key) => _apiKey = (key ?? "").Trim();
    public static bool HasApiKey => _apiKey.Length > 0;

    private sealed class CfCache
    {
        public int TotalHits { get; set; }
        public List<CatalogMod> Mods { get; set; } = new();
    }

    public bool Supports(GameConfig game) => game.IsMinecraft;

    public bool HasKey => HasApiKey;

    public CatalogSearchCapabilities Capabilities => new()
    {
        ServerSearch = true,
        SortFields = new() { "downloads", "name", "updated", "newest", "popularity", "rating" },
        SortDirection = true,
        Categories = true,
        ExcludeCategories = false,
        Loaders = true,
        ContentTypes = true,
        MinDownloads = false,
        Freshness = false,
        MaxCategories = 10
    };

    private readonly object _searchSync = new();
    private readonly Dictionary<string, (DateTimeOffset At, CatalogResult Result)> _searchCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DateTimeOffset At, List<CatalogCategoryOption> Items)> _categoryCache = new(StringComparer.Ordinal);

    private static int ClassIdForContentType(string? contentType, GameConfig game) => (contentType ?? "").Trim().ToLowerInvariant() switch
    {
        "mod" => 6,
        "modpack" => 4471,
        "shader" => 6552,
        "resourcepack" => 12,
        _ => ClassId(game)
    };

    private static string? LoaderName(string? loader) => (loader ?? "").Trim().ToLowerInvariant() switch
    {
        "forge" => "Forge",
        "fabric" => "Fabric",
        "quilt" => "Quilt",
        "neoforge" => "NeoForge",
        _ => null
    };

    private async Task<List<CatalogCategoryOption>> GetCategoriesAsync(GameConfig game, int classId, CancellationToken ct)
    {
        var key = GameId(game) + ":" + classId;
        lock (_searchSync)
            if (_categoryCache.TryGetValue(key, out var cc) && DateTimeOffset.UtcNow - cc.At < TimeSpan.FromHours(6)) return cc.Items;
        using var doc = await GetJsonAsync($"{Base}/categories?gameId={GameId(game)}&classId={classId}", ct);
        var list = new List<CatalogCategoryOption>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var c in data.EnumerateArray())
            {
                var id = Long(c, "id").ToString();
                var name = Str(c, "name");
                if (id != "0" && name.Length > 0) list.Add(new CatalogCategoryOption { Id = id, Name = name });
            }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        lock (_searchSync) _categoryCache[key] = (DateTimeOffset.UtcNow, list);
        return list;
    }

    public async Task<CatalogResult> SearchAsync(GameConfig game, CatalogSearchRequest request, CancellationToken ct = default)
    {
        if (!HasApiKey) throw new InvalidOperationException("Cle API CurseForge absente. Renseigne-la dans Reglages (champ masque).");
        var req = (request ?? new CatalogSearchRequest()).Clone();
        int page = Math.Max(1, req.Page);
        int pageSize = Math.Clamp(req.PageSize, 1, 50);
        int classId = ClassIdForContentType(req.ContentTypes.FirstOrDefault(), game);
        string cacheKey = JsonSerializer.Serialize(req) + "|" + GameId(game) + "|" + classId + "|" + game.MinecraftVersion;
        lock (_searchSync)
            if (_searchCache.TryGetValue(cacheKey, out var hit) && DateTimeOffset.UtcNow - hit.At < TimeSpan.FromMinutes(2)) return hit.Result;

        var sortField = (req.Sort ?? "downloads").ToLowerInvariant() switch
        {
            "name" => 4,
            "updated" => 3,
            "newest" => 11,
            "popularity" => 2,
            "rating" => 12,
            _ => 6
        };
        var url = $"{Base}/mods/search?gameId={GameId(game)}&classId={classId}&index={(page - 1) * pageSize}&pageSize={pageSize}&sortField={sortField}&sortOrder={(req.Descending ? "desc" : "asc")}";
        var ver = (game.MinecraftVersion ?? "").Trim();
        if (ver.Length > 0 && req.ContentTypes.FirstOrDefault() is not ("modpack" or "shader" or "resourcepack")) url += "&gameVersion=" + Uri.EscapeDataString(ver);
        var loaders = req.Loaders.Select(LoaderName).Where(x => x != null).Distinct().ToList();
        if (loaders.Count == 1) url += "&modLoaderType=" + (loaders[0] == "Forge" ? 1 : loaders[0] == "Fabric" ? 4 : loaders[0] == "Quilt" ? 5 : 6);
        else if (loaders.Count > 1) url += "&modLoaderTypes=" + Uri.EscapeDataString(string.Join(",", loaders));
        else if (LoaderType(game) is int lt) url += "&modLoaderType=" + lt;
        if (!string.IsNullOrWhiteSpace(req.Query)) url += "&searchFilter=" + Uri.EscapeDataString(req.Query.Trim());
        if (req.Categories.Count > 0)
        {
            var ids = req.Categories.Where(x => long.TryParse(x, out _)).Distinct().Take(10).ToList();
            if (ids.Count > 0) url += "&categoryIds=" + Uri.EscapeDataString(string.Join(",", ids));
        }

        using var doc = await GetJsonAsync(url, ct);
        var root = doc.RootElement;
        int total = 0;
        if (root.TryGetProperty("pagination", out var pag) && pag.TryGetProperty("totalCount", out var tc) && tc.TryGetInt32(out var totalCount)) total = totalCount;
        var mods = new List<CatalogMod>();
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var m in data.EnumerateArray()) mods.Add(ParseMod(m));
        List<CatalogCategoryOption> cats;
        try { cats = await GetCategoriesAsync(game, classId, ct); } catch { cats = new(); }
        var result = new CatalogResult
        {
            Mods = mods,
            TotalHits = total,
            Page = page,
            PageSize = pageSize,
            HasMore = page * pageSize < total && mods.Count > 0,
            CategoryOptions = cats,
            Message = $"{mods.Count} sur {total} mod(s) - CurseForge ({game.MinecraftLoader} {game.MinecraftVersion})".Replace("  ", " ").Replace(" )", ")")
        };
        lock (_searchSync)
        {
            if (_searchCache.Count >= 64) _searchCache.Clear();
            _searchCache[cacheKey] = (DateTimeOffset.UtcNow, result);
        }
        return result;
    }

    private static int GameId(GameConfig game) => game.CurseForgeGameId is > 0 ? game.CurseForgeGameId!.Value : 432;
    private static int ClassId(GameConfig game) => game.CurseForgeClassId is > 0 ? game.CurseForgeClassId!.Value : 6;

    private static int? LoaderType(GameConfig game) => (game.MinecraftLoader ?? "").Trim().ToLowerInvariant() switch
    {
        "forge" => 1,
        "fabric" => 4,
        "quilt" => 5,
        "neoforge" => 6,
        _ => null
    };

    private static string CacheFile(GameConfig game)
    {
        var loader = (game.MinecraftLoader ?? "").ToLowerInvariant();
        var ver = (game.MinecraftVersion ?? "").Replace(" ", "");
        return Path.Combine(AppPaths.Root, "cache", "catalog",
            $"curseforge_{HttpDownloader.SafeFileName(game.Key)}_{GameId(game)}_{ClassId(game)}_{HttpDownloader.SafeFileName(loader)}_{HttpDownloader.SafeFileName(ver)}.json");
    }

    private static void Configure(HttpRequestMessage req)
    {
        req.Headers.TryAddWithoutValidation("x-api-key", _apiKey);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        if (!HasApiKey) throw new InvalidOperationException("Cle API CurseForge absente. Renseigne-la dans Reglages (champ masque).");
        try
        {
            if (_sender == null) return await HttpDownloader.GetJsonAsync(url, ct, Configure);
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
            Configure(req);
            using var resp = await _sender(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} pour api.curseforge.com");
            return JsonDocument.Parse(text);
        }
        catch (HttpRequestException ex) { throw new InvalidOperationException(HttpDownloader.FriendlyHttpError("CurseForge", ex)); }
    }

    public async Task<CatalogResult> GetCatalogAsync(GameConfig game, bool force, CancellationToken ct = default)
    {
        var file = CacheFile(game);
        if (!force && File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < CacheTtl)
        {
            try
            {
                var cached = JsonSerializer.Deserialize<CfCache>(await File.ReadAllTextAsync(file, ct));
                if (cached != null)
                    return new CatalogResult { Mods = cached.Mods, TotalHits = cached.TotalHits, FromCache = true, Message = $"{cached.Mods.Count} sur {cached.TotalHits} mods - CurseForge ({game.MinecraftLoader} {game.MinecraftVersion}, cache)".Replace("  ", " ").Replace(" )", ")") };
            }
            catch { }
        }

        if (!HasApiKey)
        {
            if (File.Exists(file))
            {
                var cached = JsonSerializer.Deserialize<CfCache>(await File.ReadAllTextAsync(file, ct)) ?? new();
                return new CatalogResult
                {
                    Mods = cached.Mods, TotalHits = cached.TotalHits, FromCache = true, Stale = true, Offline = true,
                    Message = $"{cached.Mods.Count} mods - cache CurseForge (cle API absente)"
                };
            }
            throw new InvalidOperationException("Cle API CurseForge absente. Renseigne-la dans Reglages (champ masque).");
        }

        try
        {
            var all = new List<CatalogMod>();
            int total = 0;
            for (int page = 0; page < MaxPages; page++)
            {
                var offset = page * PageSize;
                var url = $"{Base}/mods/search?gameId={GameId(game)}&classId={ClassId(game)}&index={offset}&pageSize={PageSize}&sortField=6&sortOrder=desc";
                var ver = (game.MinecraftVersion ?? "").Trim();
                if (ver.Length > 0) url += "&gameVersion=" + Uri.EscapeDataString(ver);
                if (LoaderType(game) is int lt) url += "&modLoaderType=" + lt;

                using var doc = await GetJsonAsync(url, ct);
                var root = doc.RootElement;
                if (root.TryGetProperty("pagination", out var pag) && pag.TryGetProperty("totalCount", out var tc) && tc.TryGetInt32(out var totalCount))
                    total = totalCount;
                if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) break;
                int count = 0;
                foreach (var m in data.EnumerateArray())
                {
                    count++;
                    all.Add(ParseMod(m));
                }
                if (count < PageSize) break;
            }

            var payload = new CfCache { TotalHits = total, Mods = all };
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(payload), ct);
            return new CatalogResult
            {
                Mods = all, TotalHits = total,
                Message = $"{all.Count} sur {total} mods - CurseForge ({game.MinecraftLoader} {game.MinecraftVersion})".Replace("  ", " ").Replace(" )", ")")
            };
        }
        catch (Exception ex) when (File.Exists(file))
        {
            AppPaths.Log("Catalogue CurseForge hors-ligne, repli cache : " + ex.Message);
            var cached = JsonSerializer.Deserialize<CfCache>(await File.ReadAllTextAsync(file, ct)) ?? new();
            return new CatalogResult
            {
                Mods = cached.Mods, TotalHits = cached.TotalHits, FromCache = true, Stale = true, Offline = true,
                Message = $"{cached.Mods.Count} mods — cache hors-ligne CurseForge"
            };
        }
    }

    private static CatalogMod ParseMod(JsonElement m)
    {
        var categories = new List<string>();
        if (m.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Array)
            foreach (var c in cats.EnumerateArray())
            {
                var n = Str(c, "name");
                if (n.Length > 0) categories.Add(n);
            }

        var gvs = new List<string>();
        if (m.TryGetProperty("latestFilesIndexes", out var idx) && idx.ValueKind == JsonValueKind.Array)
            foreach (var i in idx.EnumerateArray())
            {
                var gv = Str(i, "gameVersion");
                if (gv.Length > 0 && !gvs.Contains(gv)) gvs.Add(gv);
            }

        var author = "";
        if (m.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
            foreach (var a in authors.EnumerateArray()) { author = Str(a, "name"); if (author.Length > 0) break; }

        var icon = "";
        if (m.TryGetProperty("logo", out var logo) && logo.ValueKind == JsonValueKind.Object)
        {
            icon = Str(logo, "thumbnailUrl");
            if (icon.Length == 0) icon = Str(logo, "url");
        }

        var pageUrl = "";
        if (m.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Object)
            pageUrl = Str(links, "websiteUrl");

        var id = Long(m, "id").ToString();
        return new CatalogMod
        {
            SourceId = "curseforge",
            Id = id,
            Slug = Str(m, "slug"),
            Name = Str(m, "name"),
            Author = author,
            Summary = Str(m, "summary"),
            IconUrl = icon,
            PageUrl = pageUrl,
            Downloads = Long(m, "downloadCount"),
            Created = Date(m, "dateCreated"),
            Updated = Date(m, "dateModified"),
            Categories = categories,
            GameVersions = gvs,
            Nsfw = categories.Any(c => c.Equals("nsfw", StringComparison.OrdinalIgnoreCase) || c.Contains("adult", StringComparison.OrdinalIgnoreCase))
        };
    }

    public async Task<List<CatalogVersion>> GetVersionsAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default)
    {
        if (mod.Versions.Count > 0) return mod.Versions;
        if (!long.TryParse(mod.Id, out var modId)) return new List<CatalogVersion>();

        var url = $"{Base}/mods/{modId}/files?index=0&pageSize=50";
        var ver = (game.MinecraftVersion ?? "").Trim();
        if (ver.Length > 0) url += "&gameVersion=" + Uri.EscapeDataString(ver);
        if (LoaderType(game) is int lt) url += "&modLoaderType=" + lt;

        using var doc = await GetJsonAsync(url, ct);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return new List<CatalogVersion>();

        var loaderName = (game.MinecraftLoader ?? "").Trim();
        var list = new List<CatalogVersion>();
        foreach (var f in data.EnumerateArray())
        {
            var fileId = Long(f, "id");
            var fileName = Str(f, "fileName");
            if (fileName.Length == 0) continue;
            var display = Str(f, "displayName");
            var gameVersions = new List<string>();
            if (f.TryGetProperty("gameVersions", out var gvEl) && gvEl.ValueKind == JsonValueKind.Array)
                foreach (var x in gvEl.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String) gameVersions.Add(x.GetString() ?? "");

            var fileLoader = gameVersions.FirstOrDefault(g => g.Equals("Fabric", StringComparison.OrdinalIgnoreCase) || g.Equals("Forge", StringComparison.OrdinalIgnoreCase)
                                                               || g.Equals("NeoForge", StringComparison.OrdinalIgnoreCase) || g.Equals("Quilt", StringComparison.OrdinalIgnoreCase)) ?? "";
            var fileGameVersion = GameVersionPick.Best(gameVersions, ver);

            var deps = new List<string>();
            if (f.TryGetProperty("dependencies", out var depsEl) && depsEl.ValueKind == JsonValueKind.Array)
                foreach (var d in depsEl.EnumerateArray())
                {
                    if (Long(d, "relationType") == 3)
                    {
                        var depId = Long(d, "modId");
                        if (depId > 0) deps.Add(depId.ToString());
                    }
                }

            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (f.TryGetProperty("hashes", out var hh) && hh.ValueKind == JsonValueKind.Array)
                foreach (var h in hh.EnumerateArray())
                {
                    var algo = Long(h, "algo");
                    var val = Str(h, "value");
                    if (val.Length == 0) continue;
                    if (algo == 1) hashes["sha1"] = val;
                    else if (algo == 2) hashes["md5"] = val;
                }

            var dl = Str(f, "downloadUrl");
            if (dl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) dl = "https://" + dl[7..];

            list.Add(new CatalogVersion
            {
                Version = CompactVersion(display, fileName),
                VersionId = fileId.ToString(),
                CurseFileId = fileId.ToString(),
                ProjectId = mod.Id,
                FileName = fileName,
                FileSize = Long(f, "fileLength"),
                DateCreated = Date(f, "fileDate"),
                DownloadUrl = dl,
                Dependencies = deps,
                Hashes = hashes,
                Loader = fileLoader,
                GameVersion = fileGameVersion,
                ManualUrl = mod.PageUrl
            });
        }

        // Preferer les versions compatibles avec le loader configure, puis les plus recentes.
        if (loaderName.Length > 0)
        {
            var matching = list.Where(v => v.Loader.Length == 0 || v.Loader.Equals(loaderName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matching.Count > 0) list = matching;
        }
        list = list.OrderBy(v => ReleaseRank(v)).ThenByDescending(v => v.DateCreated).ToList();
        mod.Versions = list;
        if (list.Count > 0) mod.LatestVersionLabel = list[0].Version;
        return list;
    }

    /// <summary>Fichier precis d'un mod CurseForge (modpacks .zip) : GET /mods/{modId}/files/{fileId}.</summary>
    public async Task<CatalogVersion?> GetFileAsync(GameConfig game, string projectId, string fileId, CancellationToken ct = default)
    {
        if (!HasApiKey) throw new InvalidOperationException("Cle API CurseForge absente : renseigne-la dans Reglages pour telecharger un modpack CurseForge.");
        using var doc = await GetJsonAsync($"{Base}/mods/{Uri.EscapeDataString(projectId)}/files/{Uri.EscapeDataString(fileId)}", ct);
        if (!doc.RootElement.TryGetProperty("data", out var f) || f.ValueKind != JsonValueKind.Object) return null;
        var fileName = Str(f, "fileName");
        if (fileName.Length == 0) return null;
        var display = Str(f, "displayName");
        var gameVersions = new List<string>();
        if (f.TryGetProperty("gameVersions", out var gvEl) && gvEl.ValueKind == JsonValueKind.Array)
            foreach (var x in gvEl.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String) gameVersions.Add(x.GetString() ?? "");
        var ver = (game.MinecraftVersion ?? "").Trim();
        var fileLoader = gameVersions.FirstOrDefault(g => g.Equals("Fabric", StringComparison.OrdinalIgnoreCase) || g.Equals("Forge", StringComparison.OrdinalIgnoreCase)
                                                           || g.Equals("NeoForge", StringComparison.OrdinalIgnoreCase) || g.Equals("Quilt", StringComparison.OrdinalIgnoreCase)) ?? "";
        var deps = new List<string>();
        if (f.TryGetProperty("dependencies", out var depsEl) && depsEl.ValueKind == JsonValueKind.Array)
            foreach (var d in depsEl.EnumerateArray())
                if (Long(d, "relationType") == 3)
                {
                    var depId = Long(d, "modId");
                    if (depId > 0) deps.Add(depId.ToString());
                }
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (f.TryGetProperty("hashes", out var hh) && hh.ValueKind == JsonValueKind.Array)
            foreach (var h in hh.EnumerateArray())
            {
                var algo = Long(h, "algo");
                var val = Str(h, "value");
                if (val.Length == 0) continue;
                if (algo == 1) hashes["sha1"] = val;
                else if (algo == 2) hashes["md5"] = val;
            }
        var dl = Str(f, "downloadUrl");
        if (dl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) dl = "https://" + dl[7..];
        var fid = Long(f, "id");
        return new CatalogVersion
        {
            Version = CompactVersion(display, fileName),
            VersionId = fid > 0 ? fid.ToString() : fileId,
            CurseFileId = fid > 0 ? fid.ToString() : fileId,
            ProjectId = projectId,
            FileName = fileName,
            FileSize = Long(f, "fileLength"),
            DateCreated = Date(f, "fileDate"),
            DownloadUrl = dl,
            Dependencies = deps,
            Hashes = hashes,
            Loader = fileLoader,
            GameVersion = GameVersionPick.Best(gameVersions, ver),
            ManualUrl = "https://www.curseforge.com/projects/" + projectId
        };
    }

    private static int ReleaseRank(CatalogVersion v) => 0; // tri par date apres filtrage serveur (release/beta/alpha confondus)

    // "19.76.1.484 for Fabric 1.21.1" -> "19.76.1.484" ; repli sur le nom de fichier sans extension.
    private static string CompactVersion(string display, string fileName)
    {
        if (display.Length == 0) return Path.GetFileNameWithoutExtension(fileName);
        var cut = display.IndexOf(" for ", StringComparison.OrdinalIgnoreCase);
        var label = cut > 0 ? display[..cut].Trim() : display.Trim();
        return label.Length > 0 ? label : Path.GetFileNameWithoutExtension(fileName);
    }

    public async Task<CatalogMod?> GetModAsync(GameConfig game, string id, CancellationToken ct = default)
    {
        try
        {
            using var doc = await GetJsonAsync($"{Base}/mods/{Uri.EscapeDataString(id)}", ct);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                return ParseMod(data);
            return null;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Mod CurseForge introuvable " + id + " : " + ex.Message);
            return null;
        }
    }

    public async Task<CatalogVersion?> GetLatestVersionAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default)
    {
        if (mod.Latest != null) return mod.Latest;
        var list = await GetVersionsAsync(game, mod, ct);
        return list.FirstOrDefault();
    }

    public string? ResolveDependencyId(List<CatalogMod> catalog, string dependency)
    {
        var found = catalog.FirstOrDefault(m => m.Id.Equals(dependency, StringComparison.OrdinalIgnoreCase));
        return found?.Id ?? dependency;
    }

    public async Task<ModDetails> GetDetailsAsync(GameConfig game, CatalogMod mod, CatalogVersion? version, CancellationToken ct = default)
    {
        var ver = version?.Version ?? mod.LatestVersionLabel;
        if (ver.Length == 0)
        {
            var latest = await GetLatestVersionAsync(game, mod, ct);
            ver = latest?.Version ?? "latest";
        }
        if (DetailsCache.TryGet(Id, mod.Id, ver, out var cached)) return cached;

        var details = new ModDetails { ShortDescription = mod.Summary, SourceUrl = mod.PageUrl };
        try
        {
            using var doc = await GetJsonAsync($"{Base}/mods/{Uri.EscapeDataString(mod.Id)}", ct);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                var html = Str(data, "description");
                var md = HtmlToMarkdown.Convert(html);
                var shots = new List<ModImage>();
                if (data.TryGetProperty("screenshots", out var sc) && sc.ValueKind == JsonValueKind.Array)
                    foreach (var s in sc.EnumerateArray())
                    {
                        var u = Str(s, "url");
                        if (u.Length == 0) u = Str(s, "thumbnailUrl");
                        if (u.Length == 0) continue;
                        shots.Add(new ModImage { Url = u, Caption = Str(s, "title") });
                    }
                details.Images = shots;
                details.Markdown = !string.IsNullOrWhiteSpace(md) ? md : mod.Summary;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Description CurseForge indisponible pour " + mod.Id + " : " + ex.Message);
            details.Markdown = mod.Summary;
        }

        if (string.IsNullOrWhiteSpace(details.Markdown)) details.Markdown = mod.Summary;
        DetailsCache.Save(Id, mod.Id, ver, details);
        return details;
    }

    public Task<string> DownloadAsync(CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress = null, CancellationToken ct = default)
        => DownloadCoreAsync(version, fileName, expectedSize, progress, ct, 0);

    internal Task<string> DownloadLimitedAsync(CatalogVersion version, string fileName, long expectedSize, long maxBytes, IProgress<double>? progress = null, CancellationToken ct = default)
        => DownloadCoreAsync(version, fileName, expectedSize, progress, ct, maxBytes);

    private async Task<string> DownloadCoreAsync(CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress, CancellationToken ct, long maxBytes)
    {
        try
        {
            var url = version.DownloadUrl;
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(version.ProjectId) || string.IsNullOrWhiteSpace(version.CurseFileId))
                    throw new InvalidOperationException("URL de telechargement CurseForge indisponible.");
                using var doc = await GetJsonAsync($"{Base}/mods/{Uri.EscapeDataString(version.ProjectId)}/files/{Uri.EscapeDataString(version.CurseFileId)}/download-url", ct);
                url = doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
            }
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("URL de telechargement CurseForge refusee ou absente.");
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                AppPaths.Log("CurseForge telechargement refuse pour " + fileName + " : URL invalide.");
                throw new InvalidOperationException("URL de telechargement CurseForge refusee (URL invalide).");
            }
            if (!HttpDownloader.IsAllowedHttpsUri(uri, DownloadHosts, out var why))
            {
                AppPaths.Log("CurseForge telechargement refuse pour " + fileName + " : " + why + ".");
                throw new InvalidOperationException("URL de telechargement CurseForge refusee (" + why + ").");
            }
            return await HttpDownloader.DownloadAsync(url, fileName, expectedSize, version.Hashes, progress, ct, DownloadHosts, maxBytes);
        }
        catch (Exception ex)
        {
            var page = string.IsNullOrWhiteSpace(version.ManualUrl) ? "la page CurseForge du mod" : version.ManualUrl;
            throw new InvalidOperationException($"Telechargement CurseForge impossible pour {fileName} ({ex.Message}). Telecharge-le manuellement depuis {page} puis importe-le via Mods locaux.");
        }
    }

    public string? CompatibilityError(GameConfig game, CatalogMod mod, CatalogVersion? version)
    {
        if (version == null) return null;
        var loader = (game.MinecraftLoader ?? "").Trim();
        if (loader.Length > 0 && version.Loader.Length > 0 && !version.Loader.Equals(loader, StringComparison.OrdinalIgnoreCase))
            return $"{mod.Name} {version.Version} cible {version.Loader}, pas {loader}.";
        var ver = (game.MinecraftVersion ?? "").Trim();
        if (ver.Length > 0 && version.GameVersion.Length > 0 && !version.GameVersion.Equals(ver, StringComparison.OrdinalIgnoreCase))
            return $"{mod.Name} {version.Version} cible Minecraft {version.GameVersion}, pas {ver}.";
        return null;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static long Long(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        return 0;
    }

    private static DateTime Date(JsonElement e, string name)
    {
        var s = Str(e, name);
        return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d : DateTime.MinValue;
    }
}
