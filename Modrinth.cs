using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace KiwiHub;

public sealed class ModrinthSource : IModSource
{
    public string Id => "modrinth";
    public string DisplayName => "Modrinth";
    public override string ToString() => DisplayName;
    public static readonly IReadOnlySet<string> DownloadHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "cdn.modrinth.com", "github.com", "raw.githubusercontent.com", "gitlab.com",
        "release-assets.githubusercontent.com", "objects.githubusercontent.com"
    };
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan SearchCacheTtl = TimeSpan.FromMinutes(2);
    private const int PageSize = 100;
    private const int MaxPages = 5; // 500 mods les plus telecharges pour le loader/version choisis

    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? _sender;
    private readonly object _searchSync = new();
    private readonly Dictionary<string, (DateTimeOffset At, CatalogResult Result)> _searchCache = new(StringComparer.Ordinal);

    public ModrinthSource(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sender = null) => _sender = sender;

    public bool Supports(GameConfig game) => game.IsMinecraft;

    public CatalogSearchCapabilities Capabilities => new()
    {
        ServerSearch = true,
        SortFields = new() { "downloads", "follows", "newest", "updated" },
        SortDirection = false,
        Categories = true,
        ExcludeCategories = true,
        Loaders = true,
        ContentTypes = true,
        MinDownloads = true,
        Freshness = true
    };

    private sealed class ModrinthCache
    {
        public int TotalHits { get; set; }
        public List<CatalogMod> Mods { get; set; } = new();
    }

    private static string CacheFile(GameConfig game)
    {
        var loader = (game.MinecraftLoader ?? "").ToLowerInvariant();
        var ver = (game.MinecraftVersion ?? "").Replace(" ", "");
        var type = (game.ModrinthProjectType ?? "mod").ToLowerInvariant();
        return Path.Combine(AppPaths.Root, "cache", "catalog", $"modrinth_{HttpDownloader.SafeFileName(game.Key)}_{type}_{loader}_{HttpDownloader.SafeFileName(ver)}.json");
    }

    private static string ProjectType(GameConfig game) =>
        string.IsNullOrWhiteSpace(game.ModrinthProjectType) ? "mod" : game.ModrinthProjectType.Trim().ToLowerInvariant();

    private static string Loader(GameConfig game) => (game.MinecraftLoader ?? "").Trim().ToLowerInvariant();

    public async Task<CatalogResult> GetCatalogAsync(GameConfig game, bool force, CancellationToken ct = default)
    {
        var file = CacheFile(game);
        if (!force && File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < CacheTtl)
        {
            try
            {
                var cached = JsonSerializer.Deserialize<ModrinthCache>(await File.ReadAllTextAsync(file, ct));
                if (cached != null)
                    return new CatalogResult { Mods = cached.Mods, TotalHits = cached.TotalHits, FromCache = true, Message = $"{cached.Mods.Count} sur {cached.TotalHits} mods - Modrinth ({game.MinecraftLoader} {game.MinecraftVersion}, cache)".Replace("  ", " ").Replace(" )", ")").Replace(", cache)", ", cache)") };
            }
            catch { }
        }

        try
        {
            var all = new List<CatalogMod>();
            int total = 0;
            for (int page = 0; page < MaxPages; page++)
            {
                var offset = page * PageSize;
                var url = BuildSearchUrl(game, offset);
                using var doc = await HttpDownloader.GetJsonAsync(url, ct);
                var root = doc.RootElement;
                if (page == 0 && root.TryGetProperty("total_hits", out var th)) total = th.GetInt32();
                if (!root.TryGetProperty("hits", out var hits)) break;
                int count = 0;
                foreach (var h in hits.EnumerateArray())
                {
                    count++;
                    all.Add(ParseHit(h));
                }
                if (count < PageSize) break;
            }
            var payload = new ModrinthCache { TotalHits = total, Mods = all };
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(payload), ct);
            return new CatalogResult
            {
                Mods = all, TotalHits = total,
                Message = $"{all.Count} sur {total} mods - Modrinth ({game.MinecraftLoader} {game.MinecraftVersion})".Replace("  ", " ").Replace(" )", ")")
            };
        }
        catch (Exception ex) when (File.Exists(file))
        {
            AppPaths.Log("Catalogue Modrinth hors-ligne, repli cache : " + ex.Message);
            var cached = JsonSerializer.Deserialize<ModrinthCache>(await File.ReadAllTextAsync(file, ct)) ?? new();
            return new CatalogResult
            {
                Mods = cached.Mods, TotalHits = cached.TotalHits, FromCache = true, Stale = true, Offline = true,
                Message = $"{cached.Mods.Count} mods - hors-ligne Modrinth"
            };
        }
    }

    private static string BuildSearchUrl(GameConfig game, int offset)
    {
        var facets = new List<string[]> { new[] { "project_type:" + ProjectType(game) } };
        var loader = Loader(game);
        if (loader.Length > 0) facets.Add(new[] { "categories:" + loader });
        var ver = (game.MinecraftVersion ?? "").Trim();
        if (ver.Length > 0) facets.Add(new[] { "versions:" + ver });
        var facetsJson = JsonSerializer.Serialize(facets);
        return $"https://api.modrinth.com/v2/search?query=&facets={Uri.EscapeDataString(facetsJson)}&limit={PageSize}&offset={offset}&index=downloads";
    }

    private static CatalogMod ParseHit(JsonElement h)
    {
        var projectId = Str(h, "project_id");
        var slug = Str(h, "slug");
        var ptype = Str(h, "project_type");
        if (ptype.Length == 0) ptype = "mod";
        var categories = StrList(h, "categories");
        var versions = StrList(h, "versions");
        if (versions.Count > 60) versions = versions.Skip(versions.Count - 60).ToList();
        return new CatalogMod
        {
            SourceId = "modrinth",
            Id = projectId,
            Slug = slug,
            Name = Str(h, "title"),
            Author = Str(h, "author"),
            Summary = Str(h, "description"),
            IconUrl = Str(h, "icon_url"),
            PageUrl = $"https://modrinth.com/{ptype}/{slug}",
            Downloads = Long(h, "downloads"),
            Created = Date(h, "date_created"),
            Updated = Date(h, "date_modified"),
            Categories = categories,
            GameVersions = versions,
            Nsfw = categories.Any(c => c.Equals("nsfw", StringComparison.OrdinalIgnoreCase)),
            ServerUnsupported = Str(h, "server_side").Equals("unsupported", StringComparison.OrdinalIgnoreCase)
        };
    }

    private static string BuildQueryUrl(GameConfig game, CatalogSearchRequest request, int limit, int offset)
    {
        var facets = new List<string[]>();
        var ptype = request.ContentTypes.Count > 0 ? request.ContentTypes[0].Trim().ToLowerInvariant() : ProjectType(game);
        if (ptype.Length > 0) facets.Add(new[] { "project_type:" + ptype });
        var loaders = request.Loaders.Select(l => l.Trim().ToLowerInvariant()).Where(l => l.Length > 0).Distinct().ToList();
        if (loaders.Count > 0) facets.Add(loaders.Select(l => "categories:" + l).ToArray());
        var ver = (game.MinecraftVersion ?? "").Trim();
        if (ver.Length > 0) facets.Add(new[] { "versions:" + ver });
        var cats = request.Categories.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (cats.Count > 0) facets.Add(cats.Select(c => "categories:" + c).ToArray());
        foreach (var ex in request.ExcludeCategories.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            facets.Add(new[] { "categories!=" + ex });
        if (request.MinDownloads > 0) facets.Add(new[] { "downloads>=" + request.MinDownloads });
        if (request.UpdatedWithinDays > 0)
        {
            var since = DateTimeOffset.UtcNow.AddDays(-request.UpdatedWithinDays).ToUnixTimeSeconds();
            facets.Add(new[] { "modified_timestamp>=" + since });
        }
        var index = (request.Sort ?? "").Trim().ToLowerInvariant() switch
        {
            "follows" => "follows",
            "newest" => "newest",
            "updated" => "updated",
            _ => "downloads"
        };
        var q = (request.Query ?? "").Trim();
        return $"https://api.modrinth.com/v2/search?query={Uri.EscapeDataString(q)}&facets={Uri.EscapeDataString(JsonSerializer.Serialize(facets))}&limit={limit}&offset={offset}&index={index}";
    }

    /// <summary>Recherche serveur Modrinth (facets, tri, pagination) avec cache memoire court.</summary>
    public async Task<CatalogResult> SearchAsync(GameConfig game, CatalogSearchRequest request, CancellationToken ct = default)
    {
        request ??= new CatalogSearchRequest();
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize <= 0 ? 24 : request.PageSize, 1, 60);
        var offset = (page - 1) * size;
        var url = BuildQueryUrl(game, request, size, offset);
        var cacheKey = game.Key + "|" + url;
        lock (_searchSync)
        {
            if (_searchCache.TryGetValue(cacheKey, out var hit) && DateTimeOffset.UtcNow - hit.At < SearchCacheTtl)
            {
                var copy = new CatalogResult
                {
                    Mods = hit.Result.Mods, TotalHits = hit.Result.TotalHits, Page = page, PageSize = size, HasMore = hit.Result.HasMore,
                    FromCache = true, Message = hit.Result.Message + " (cache)"
                };
                return copy;
            }
        }
        var sender = _sender ?? ((req, token) => HttpDownloader.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token));
        string text;
        try { text = await HttpDownloader.GetStringWithSenderAsync(url, sender, HttpDownloader.MaxTextResponseBytes, ct); }
        catch (HttpRequestException ex) { throw new InvalidOperationException(HttpDownloader.FriendlyHttpError("Modrinth", ex)); }
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Reponse Modrinth invalide.");
        int total = root.TryGetProperty("total_hits", out var th) && th.TryGetInt32(out var n) ? n : 0;
        var mods = new List<CatalogMod>();
        if (root.TryGetProperty("hits", out var hits) && hits.ValueKind == JsonValueKind.Array)
            foreach (var h in hits.EnumerateArray()) mods.Add(ParseHit(h));
        var result = new CatalogResult
        {
            Mods = mods, TotalHits = total, Page = page, PageSize = size, HasMore = offset + mods.Count < total,
            Message = $"{total} mod(s) - Modrinth ({game.MinecraftLoader} {game.MinecraftVersion})".Replace("  ", " ").Replace(" )", ")")
        };
        lock (_searchSync)
        {
            if (_searchCache.Count > 64) _searchCache.Clear();
            _searchCache[cacheKey] = (DateTimeOffset.UtcNow, result);
        }
        return result;
    }

    public async Task<List<CatalogVersion>> GetVersionsAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default)
    {
        if (mod.Versions.Count > 0) return mod.Versions;

        var query = new List<string>();
        var loader = Loader(game);
        if (loader.Length > 0) query.Add("loaders=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { loader })));
        var ver = (game.MinecraftVersion ?? "").Trim();
        if (ver.Length > 0) query.Add("game_versions=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { ver })));
        var url = $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(mod.Id)}/version" + (query.Count > 0 ? "?" + string.Join("&", query) : "");

        using var doc = await HttpDownloader.GetJsonAsync(url, ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<CatalogVersion>();
        var list = new List<CatalogVersion>();
        foreach (var v in doc.RootElement.EnumerateArray())
        {
            var file = default(JsonElement);
            bool hasFile = false;
            if (v.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in files.EnumerateArray())
                {
                    if (!hasFile) { file = f; hasFile = true; }
                    if (f.TryGetProperty("primary", out var pr) && pr.ValueKind == JsonValueKind.True) { file = f; break; }
                }
            }
            if (!hasFile) continue;

            var deps = new List<string>();
            if (v.TryGetProperty("dependencies", out var depsEl) && depsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var d in depsEl.EnumerateArray())
                {
                    var type = Str(d, "dependency_type");
                    if (!type.Equals("required", StringComparison.OrdinalIgnoreCase)) continue;
                    var pid = Str(d, "project_id");
                    if (pid.Length > 0) deps.Add(pid);
                }
            }

            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (file.TryGetProperty("hashes", out var hh) && hh.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in hh.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) hashes[p.Name.ToLowerInvariant()] = p.Value.GetString() ?? "";
            }

            var loaders = StrList(v, "loaders");
            var gvs = StrList(v, "game_versions");
            list.Add(new CatalogVersion
            {
                Version = Str(v, "version_number"),
                VersionId = Str(v, "id"),
                DownloadUrl = Str(file, "url"),
                FileName = Str(file, "filename"),
                FileSize = Long(file, "size"),
                DateCreated = Date(v, "date_published"),
                Dependencies = deps,
                Hashes = hashes,
                Loader = loaders.FirstOrDefault() ?? "",
                GameVersion = GameVersionPick.Best(gvs, ver)
            });
        }

        list = list.OrderByDescending(v => v.DateCreated).ToList();
        mod.Versions = list;
        if (list.Count > 0) mod.LatestVersionLabel = list[0].Version;
        return list;
    }

    /// <summary>Version precise par identifiant Modrinth (partage de profil) : ne depend pas des filtres loader/version du jeu.</summary>
    public async Task<CatalogVersion?> GetVersionByIdAsync(string versionId, GameConfig game, CancellationToken ct = default)
    {
        try
        {
            using var doc = await HttpDownloader.GetJsonAsync($"https://api.modrinth.com/v2/version/{Uri.EscapeDataString(versionId)}", ct);
            var v = doc.RootElement;
            if (v.ValueKind != JsonValueKind.Object) return null;
            var file = default(JsonElement);
            bool hasFile = false;
            if (v.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in files.EnumerateArray())
                {
                    if (!hasFile) { file = f; hasFile = true; }
                    if (f.TryGetProperty("primary", out var pr) && pr.ValueKind == JsonValueKind.True) { file = f; break; }
                }
            }
            if (!hasFile) return null;
            var deps = new List<string>();
            if (v.TryGetProperty("dependencies", out var depsEl) && depsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var d in depsEl.EnumerateArray())
                {
                    var type = Str(d, "dependency_type");
                    if (!type.Equals("required", StringComparison.OrdinalIgnoreCase)) continue;
                    var pid = Str(d, "project_id");
                    if (pid.Length > 0) deps.Add(pid);
                }
            }
            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (file.TryGetProperty("hashes", out var hh) && hh.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in hh.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) hashes[p.Name.ToLowerInvariant()] = p.Value.GetString() ?? "";
            }
            var loaders = StrList(v, "loaders");
            var gvs = StrList(v, "game_versions");
            var loader = Loader(game);
            var mcVer = (game.MinecraftVersion ?? "").Trim();
            return new CatalogVersion
            {
                Version = Str(v, "version_number"),
                VersionId = Str(v, "id"),
                DownloadUrl = Str(file, "url"),
                FileName = Str(file, "filename"),
                FileSize = Long(file, "size"),
                DateCreated = Date(v, "date_published"),
                Dependencies = deps,
                Hashes = hashes,
                Loader = loaders.FirstOrDefault() ?? "",
                GameVersion = GameVersionPick.Best(gvs, mcVer),
                ProjectId = Str(v, "project_id")
            };
        }
        catch (Exception ex)
        {
            AppPaths.Log("Version Modrinth introuvable " + versionId + " : " + ex.Message);
            return null;
        }
    }

    public async Task<CatalogMod?> GetModAsync(GameConfig game, string id, CancellationToken ct = default)
    {
        try
        {
            using var doc = await HttpDownloader.GetJsonAsync($"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(id)}", ct);
            var p = doc.RootElement;
            var ptype = Str(p, "project_type");
            if (ptype.Length == 0) ptype = "mod";
            var slug = Str(p, "slug");
            var categories = StrList(p, "categories");
            var versions = StrList(p, "game_versions");
            if (versions.Count > 60) versions = versions.Skip(versions.Count - 60).ToList();
            return new CatalogMod
            {
                SourceId = "modrinth",
                Id = Str(p, "id"),
                Slug = slug,
                Name = Str(p, "title"),
                Author = "Modrinth",
                Summary = Str(p, "description"),
                IconUrl = Str(p, "icon_url"),
                PageUrl = $"https://modrinth.com/{ptype}/{slug}",
                Downloads = Long(p, "downloads"),
                Created = Date(p, "published"),
                Updated = Date(p, "updated"),
                Categories = categories,
                GameVersions = versions,
                Nsfw = categories.Any(c => c.Equals("nsfw", StringComparison.OrdinalIgnoreCase))
            };
        }
        catch (Exception ex)
        {
            AppPaths.Log("Projet Modrinth introuvable " + id + " : " + ex.Message);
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
            using var doc = await HttpDownloader.GetJsonAsync($"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(mod.Id)}", ct);
            var p = doc.RootElement;
            var body = Str(p, "body");
            var gallery = new List<ModImage>();
            if (p.TryGetProperty("gallery", out var gal) && gal.ValueKind == JsonValueKind.Array)
            {
                foreach (var g in gal.EnumerateArray())
                {
                    var raw = Str(g, "raw_url");
                    if (raw.Length == 0) raw = Str(g, "url");
                    if (raw.Length == 0) continue;
                    gallery.Add(new ModImage { Url = raw, Caption = Str(g, "title") });
                }
            }
            details.Images = gallery;

            details.Markdown = !string.IsNullOrWhiteSpace(body) ? body.Trim() : mod.Summary;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Description Modrinth indisponible pour " + mod.Id + " : " + ex.Message);
            details.Markdown = mod.Summary;
        }

        if (string.IsNullOrWhiteSpace(details.Markdown)) details.Markdown = mod.Summary;
        DetailsCache.Save(Id, mod.Id, ver, details);
        return details;
    }

    public Task<string> DownloadAsync(CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress = null, CancellationToken ct = default)
        => HttpDownloader.DownloadAsync(version.DownloadUrl, fileName, expectedSize, version.Hashes, progress, ct, DownloadHosts);

    public string? CompatibilityError(GameConfig game, CatalogMod mod, CatalogVersion? version)
    {
        if (version == null) return null;
        var loader = Loader(game);
        if (loader.Length > 0 && version.Loader.Length > 0 && !version.Loader.Equals(loader, StringComparison.OrdinalIgnoreCase))
            return $"{mod.Name} {version.Version} cible {version.Loader}, pas {game.MinecraftLoader}.";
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

    private static List<string> StrList(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var x in arr.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String) list.Add(x.GetString() ?? "");
        return list;
    }
}
