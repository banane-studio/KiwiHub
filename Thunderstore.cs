using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KiwiHub;

public static class SemVer
{
    public static int Compare(string a, string b)
    {
        var pa = Split(a); var pb = Split(b);
        for (int i = 0; i < Math.Max(pa.Parts.Length, pb.Parts.Length); i++)
        {
            int x = i < pa.Parts.Length ? pa.Parts[i] : 0;
            int y = i < pb.Parts.Length ? pb.Parts[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        if (pa.Pre.Length == 0 && pb.Pre.Length == 0) return 0;
        if (pa.Pre.Length == 0) return 1;
        if (pb.Pre.Length == 0) return -1;
        return string.Compare(pa.Pre, pb.Pre, StringComparison.OrdinalIgnoreCase);
    }

    private static (int[] Parts, string Pre) Split(string v)
    {
        var pre = "";
        var dash = v.IndexOf('-');
        if (dash >= 0) { pre = v[(dash + 1)..]; v = v[..dash]; }
        var parts = new List<int>();
        foreach (var token in v.Split('.'))
        {
            if (!int.TryParse(token, out var n)) break;
            parts.Add(n);
        }
        return (parts.ToArray(), pre);
    }
}

public sealed class ThunderstoreSource : IModSource
{
    public string Id => "thunderstore";
    public string DisplayName => "Thunderstore";
    public override string ToString() => DisplayName;
    public static readonly IReadOnlySet<string> DownloadHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "thunderstore.io", "ccdn.thunderstore.io"
    };
    public static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan CommunitiesTtl = TimeSpan.FromDays(7);
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public bool Supports(GameConfig game) => !game.IsMinecraft && !string.IsNullOrWhiteSpace(game.Community);

    public CatalogSearchCapabilities Capabilities => new()
    {
        ServerSearch = false,
        SortFields = new() { "downloads", "name", "updated", "newest", "size" },
        SortDirection = true,
        Categories = true,
        ExcludeCategories = true,
        Loaders = false,
        ContentTypes = false,
        MinDownloads = true,
        Freshness = true
    };

    private sealed class TsVersionDto
    {
        [JsonPropertyName("version_number")] public string VersionNumber { get; set; } = "";
        [JsonPropertyName("download_url")] public string DownloadUrl { get; set; } = "";
        [JsonPropertyName("dependencies")] public List<string> Dependencies { get; set; } = new();
        [JsonPropertyName("description")] public string Description { get; set; } = "";
        [JsonPropertyName("icon")] public string Icon { get; set; } = "";
        [JsonPropertyName("downloads")] public int Downloads { get; set; }
        [JsonPropertyName("date_created")] public DateTime DateCreated { get; set; }
        [JsonPropertyName("file_size")] public long FileSize { get; set; }
        [JsonPropertyName("is_active")] public bool IsActive { get; set; } = true;
        [JsonPropertyName("website_url")] public string WebsiteUrl { get; set; } = "";
        [JsonPropertyName("md5")] public string? Md5 { get; set; }
    }

    private sealed class TsPackageDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("full_name")] public string FullName { get; set; } = "";
        [JsonPropertyName("owner")] public string Owner { get; set; } = "";
        [JsonPropertyName("package_url")] public string PackageUrl { get; set; } = "";
        [JsonPropertyName("description")] public string Description { get; set; } = "";
        [JsonPropertyName("date_updated")] public DateTime DateUpdated { get; set; }
        [JsonPropertyName("versions")] public List<TsVersionDto> Versions { get; set; } = new();
        [JsonPropertyName("has_nsfw_content")] public bool HasNsfw { get; set; }
        [JsonPropertyName("categories")] public List<string> Categories { get; set; } = new();
    }

    public static string CatalogCacheFile(string community) =>
        Path.Combine(AppPaths.Root, "cache", "catalog", "thunderstore_" + HttpDownloader.SafeFileName(community.ToLowerInvariant()) + ".json");

    public static string LegacyCatalogCacheFile(string community) =>
        Path.Combine(AppPaths.Root, "cache", "catalog", HttpDownloader.SafeFileName(community.ToLowerInvariant()) + ".json");

    public async Task<CatalogResult> GetCatalogAsync(GameConfig game, bool force, CancellationToken ct = default)
    {
        var community = (game.Community ?? "").Trim().ToLowerInvariant();
        if (community.Length == 0)
            throw new InvalidOperationException("Aucune communaute Thunderstore configuree pour ce jeu.");

        var file = CatalogCacheFile(community);
        if (!File.Exists(file) && File.Exists(LegacyCatalogCacheFile(community))) file = LegacyCatalogCacheFile(community);

        if (!force && File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < CacheTtl)
        {
            try
            {
                var cached = ParseCatalog(await File.ReadAllTextAsync(file, ct));
                return new CatalogResult { Mods = cached, FromCache = true, Message = $"{cached.Count} paquets - {community} (cache)" };
            }
            catch (Exception ex) { AppPaths.Log("Cache catalogue Thunderstore illisible : " + ex.Message); }
        }

        var url = $"https://thunderstore.io/c/{Uri.EscapeDataString(community)}/api/v1/package/";
        try
        {
            var json = await HttpDownloader.GetStringAsync(url, ct, null, HttpDownloader.MaxThunderstorePackageBytes);
            var list = ParseCatalog(json);
            Directory.CreateDirectory(Path.GetDirectoryName(CatalogCacheFile(community))!);
            await File.WriteAllTextAsync(CatalogCacheFile(community), json, ct);
            return new CatalogResult { Mods = list, Message = $"{list.Count} paquets - {community}" };
        }
        catch (Exception ex) when (File.Exists(file))
        {
            AppPaths.Log("Catalogue Thunderstore hors-ligne, repli cache : " + ex.Message);
            var cached = ParseCatalog(await File.ReadAllTextAsync(file, ct));
            return new CatalogResult
            {
                Mods = cached, FromCache = true, Stale = true, Offline = true,
                Message = $"{cached.Count} paquets - hors-ligne ({community})"
            };
        }
    }

    public static List<CatalogMod> ParseCatalog(string json)
    {
        var dtos = JsonSerializer.Deserialize<List<TsPackageDto>>(json, JsonOpts) ?? new();
        var list = new List<CatalogMod>();
        foreach (var dto in dtos)
        {
            var versions = dto.Versions
                .Where(v => v.IsActive && !string.IsNullOrWhiteSpace(v.DownloadUrl))
                .OrderByDescending(v => v.VersionNumber, Comparer<string>.Create(SemVer.Compare))
                .Select(v =>
                {
                    var cv = new CatalogVersion
                    {
                        Version = v.VersionNumber,
                        DownloadUrl = v.DownloadUrl,
                        FileName = $"{dto.FullName}-{v.VersionNumber}.zip",
                        FileSize = v.FileSize,
                        DateCreated = v.DateCreated,
                        Description = v.Description,
                        Dependencies = v.Dependencies.ToList()
                    };
                    if (HttpDownloader.TryNormalizeMd5(v.Md5, out var md5)) cv.Hashes["md5"] = md5;
                    return cv;
                })
                .ToList();
            if (versions.Count == 0) continue;
            var icon = dto.Versions.OrderByDescending(v => v.VersionNumber, Comparer<string>.Create(SemVer.Compare))
                .Select(v => v.Icon).FirstOrDefault(i => !string.IsNullOrWhiteSpace(i)) ?? "";

            list.Add(new CatalogMod
            {
                SourceId = "thunderstore",
                Id = dto.FullName,
                Name = dto.Name,
                Author = dto.Owner,
                Summary = !string.IsNullOrWhiteSpace(dto.Description) ? dto.Description : (versions.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.Description))?.Description ?? ""),
                IconUrl = icon,
                PageUrl = string.IsNullOrWhiteSpace(dto.PackageUrl) ? $"https://thunderstore.io/c/package/{dto.FullName}/" : dto.PackageUrl,
                Updated = dto.DateUpdated,
                Created = versions[^1].DateCreated,
                Downloads = dto.Versions.Where(v => v.IsActive).Sum(v => (long)v.Downloads),
                Categories = dto.Categories?.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new(),
                Nsfw = dto.HasNsfw,
                Versions = versions,
                LatestVersionLabel = versions[0].Version
            });
        }
        return list;
    }

    private static string FoldSearch(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var norm = s.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var c in norm)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>Recherche/filtres/tri locaux sur le catalogue Thunderstore de la communaute, puis pagination.</summary>
    public async Task<CatalogResult> SearchAsync(GameConfig game, CatalogSearchRequest request, CancellationToken ct = default)
    {
        request ??= new CatalogSearchRequest();
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize <= 0 ? 24 : request.PageSize, 1, 60);
        var all = (await GetCatalogAsync(game, false, ct)).Mods;
        IEnumerable<CatalogMod> q = all;
        var terms = FoldSearch(request.Query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length > 0)
            q = q.Where(m =>
            {
                var hay = FoldSearch(m.Name + " " + m.Author + " " + m.Summary + " " + string.Join(" ", m.Categories));
                return terms.All(t => hay.Contains(t, StringComparison.Ordinal));
            });
        if (request.Categories.Count > 0)
            q = q.Where(m => m.Categories.Any(c => request.Categories.Contains(c, StringComparer.OrdinalIgnoreCase)));
        if (request.ExcludeCategories.Count > 0)
            q = q.Where(m => !m.Categories.Any(c => request.ExcludeCategories.Contains(c, StringComparer.OrdinalIgnoreCase)));
        if (request.MinDownloads > 0) q = q.Where(m => m.Downloads >= request.MinDownloads);
        if (request.UpdatedWithinDays > 0)
        {
            var since = DateTime.UtcNow.AddDays(-request.UpdatedWithinDays);
            q = q.Where(m => m.Updated >= since);
        }
        var field = (request.Sort ?? "").Trim().ToLowerInvariant();
        Comparison<CatalogMod> cmp = field switch
        {
            "name" => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            "updated" => (a, b) => a.Updated.CompareTo(b.Updated),
            "newest" => (a, b) => a.Created.CompareTo(b.Created),
            "size" => (a, b) => (a.Latest?.FileSize ?? 0).CompareTo(b.Latest?.FileSize ?? 0),
            _ => (a, b) => a.Downloads.CompareTo(b.Downloads)
        };
        var ordered = q.ToList();
        ordered.Sort((a, b) => request.Descending ? cmp(b, a) : cmp(a, b));
        var total = ordered.Count;
        var mods = ordered.Skip((page - 1) * size).Take(size).ToList();
        var cats = all.SelectMany(m => m.Categories).Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .Select(c => new CatalogCategoryOption { Id = c, Name = c }).ToList();
        return new CatalogResult
        {
            Mods = mods,
            TotalHits = total,
            Page = page,
            PageSize = size,
            HasMore = page * size < total,
            CategoryOptions = cats,
            Message = $"{total} mods - Thunderstore ({game.Community})"
        };
    }

    public Task<List<CatalogVersion>> GetVersionsAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default)
        => Task.FromResult(mod.Versions);

    public async Task<CatalogMod?> GetModAsync(GameConfig game, string id, CancellationToken ct = default)
    {
        var result = await GetCatalogAsync(game, false, ct);
        return result.Mods.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    public Task<CatalogVersion?> GetLatestVersionAsync(GameConfig game, CatalogMod mod, CancellationToken ct = default)
        => Task.FromResult(mod.Latest);

    public string? ResolveDependencyId(List<CatalogMod> catalog, string dependency)
    {
        foreach (var p in catalog)
            if (dependency.StartsWith(p.Id + "-", StringComparison.OrdinalIgnoreCase))
                return p.Id;
        return null;
    }

    public async Task<ModDetails> GetDetailsAsync(GameConfig game, CatalogMod mod, CatalogVersion? version, CancellationToken ct = default)
    {
        version ??= mod.Latest;
        var ver = version?.Version ?? "latest";
        if (DetailsCache.TryGet(Id, mod.Id, ver, out var cached)) return cached;

        var details = new ModDetails { ShortDescription = mod.Summary, SourceUrl = mod.PageUrl };
        try
        {
            var parts = mod.Id.Split('-', 2);
            if (parts.Length == 2 && version != null)
            {
                var url = $"https://thunderstore.io/api/experimental/package/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}/{Uri.EscapeDataString(version.Version)}/readme/";
                using var doc = await HttpDownloader.GetJsonAsync(url, ct);
                if (doc.RootElement.TryGetProperty("markdown", out var md) && md.ValueKind == JsonValueKind.String)
                    details.Markdown = md.GetString() ?? "";
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("README Thunderstore indisponible pour " + mod.Id + " : " + ex.Message);
        }

        if (string.IsNullOrWhiteSpace(details.Markdown)) details.Markdown = mod.Summary;
        DetailsCache.Save(Id, mod.Id, ver, details);
        return details;
    }

    public Task<string> DownloadAsync(CatalogVersion version, string fileName, long expectedSize, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        version.Hashes.TryGetValue("md5", out var md5);
        return HttpDownloader.DownloadPublishedWithMd5Async(version.DownloadUrl, fileName, expectedSize, md5, DownloadHosts, progress, ct);
    }

    public string? CompatibilityError(GameConfig game, CatalogMod mod, CatalogVersion? version)
        => Loaders.CompatibilityError(game, mod, version);

    // ---- Communautes (cache 7 jours, pagination par curseur) ----

    public static string CommunitiesCacheFile => Path.Combine(AppPaths.Root, "cache", "communities.json");

    public static async Task<List<CommunityInfo>> GetCommunitiesAsync(bool force = false, CancellationToken ct = default)
    {
        var file = CommunitiesCacheFile;
        if (!force && File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < CommunitiesTtl)
        {
            try
            {
                var cached = JsonSerializer.Deserialize<List<CommunityInfo>>(await File.ReadAllTextAsync(file, ct));
                if (cached is { Count: > 0 }) return cached;
            }
            catch { }
        }

        try
        {
            var all = new List<CommunityInfo>();
            string? next = "https://thunderstore.io/api/experimental/community/";
            int guard = 0;
            while (!string.IsNullOrEmpty(next) && guard++ < 200)
            {
                using var doc = await HttpDownloader.GetJsonAsync(next, ct);
                var root = doc.RootElement;
                if (root.TryGetProperty("results", out var results))
                {
                    foreach (var r in results.EnumerateArray())
                    {
                        var id = r.TryGetProperty("identifier", out var i) ? i.GetString() ?? "" : "";
                        var name = r.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                        if (id.Length > 0) all.Add(new CommunityInfo { Identifier = id, Name = name.Length > 0 ? name : id });
                    }
                }
                next = root.TryGetProperty("pagination", out var pag) && pag.TryGetProperty("next_link", out var nl) && nl.ValueKind == JsonValueKind.String
                    ? nl.GetString()
                    : null;
            }
            if (all.Count == 0) throw new InvalidOperationException("Liste des communautes vide.");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(all), ct);
            return all;
        }
        catch (Exception ex) when (File.Exists(file))
        {
            AppPaths.Log("Communautes hors-ligne, repli cache : " + ex.Message);
            try { return JsonSerializer.Deserialize<List<CommunityInfo>>(await File.ReadAllTextAsync(file, ct)) ?? new(); } catch { throw; }
        }
    }

    public static async Task<(bool Ok, int Count, string Message, string? SuggestedLoader)> ValidateCommunityAsync(string slug, CancellationToken ct = default)
    {
        slug = (slug ?? "").Trim().ToLowerInvariant();
        if (slug.Length == 0) return (false, 0, "Slug vide.", null);
        if (!System.Text.RegularExpressions.Regex.IsMatch(slug, "^[a-z0-9][a-z0-9_-]{1,63}$"))
            return (false, 0, "Slug invalide (lettres minuscules, chiffres, - et _).", null);
        try
        {
            var url = $"https://thunderstore.io/c/{Uri.EscapeDataString(slug)}/api/v1/package/";
            var json = await HttpDownloader.GetStringAsync(url, ct, null, HttpDownloader.MaxThunderstorePackageBytes);
            var list = ParseCatalog(json);
            return (true, list.Count, $"Communaute valide : {list.Count} paquets.", SuggestLoader(list));
        }
        catch (Exception ex)
        {
            return (false, 0, "Communaute introuvable ou erreur reseau : " + ex.Message, null);
        }
    }

    // ---- Verification de communaute (cache disque 7 jours, utilisee par le scan des jeux) ----

    private sealed class CommunityLookupDto
    {
        public int Count { get; set; }
        public int RealMods { get; set; }
        public string? Loader { get; set; }
        public DateTime AtUtc { get; set; }
    }

    private static Dictionary<string, CommunityLookupDto>? _lookup;
    private static readonly object LookupLock = new();
    private static string LookupCacheFile => Path.Combine(AppPaths.Root, "cache", "community_lookup2.json");

    /// <summary>Vrai si le paquet est un outil/loader plutot qu'un vrai mod (packs de loaders, gestionnaires de mods).</summary>
    public static bool IsToolPackage(CatalogMod m)
    {
        if (Loaders.IsLoaderPackage(m)) return true;
        var hay = (m.Id + " " + m.Name).ToLowerInvariant();
        return hay.Contains("r2modman") || hay.Contains("galemodmanager") || hay.Contains("modmanager") || hay.Contains("mod-manager") || hay.Contains("thunderstoremodmanager");
    }

    public static async Task<(bool Ok, int Count, string? Loader, int RealMods)> LookupCommunityAsync(string slug, CancellationToken ct = default)
    {
        slug = (slug ?? "").Trim().ToLowerInvariant();
        if (slug.Length == 0) return (false, 0, null, 0);
        lock (LookupLock)
        {
            if (_lookup == null)
            {
                try
                {
                    _lookup = File.Exists(LookupCacheFile)
                        ? JsonSerializer.Deserialize<Dictionary<string, CommunityLookupDto>>(File.ReadAllText(LookupCacheFile)) ?? new()
                        : new();
                }
                catch { _lookup = new(); }
            }
            if (_lookup.TryGetValue(slug, out var hit) && DateTime.UtcNow - hit.AtUtc < CommunitiesTtl)
                return (hit.Count > 0, hit.Count, hit.Loader, hit.RealMods);
        }

        int realMods = 0;
        var (ok, count, message, loader) = await ValidateCommunityAsync(slug, ct);
        bool notFound = message.Contains("introuvable", StringComparison.OrdinalIgnoreCase);
        if (ok)
        {
            try
            {
                var url = $"https://thunderstore.io/c/{Uri.EscapeDataString(slug)}/api/v1/package/";
                var json = await HttpDownloader.GetStringAsync(url, ct, null, HttpDownloader.MaxThunderstorePackageBytes);
                realMods = ParseCatalog(json).Count(m => !IsToolPackage(m));
            }
            catch { realMods = 0; }
        }
        if (ok || notFound)
        {
            lock (LookupLock)
            {
                _lookup ??= new();
                _lookup[slug] = new CommunityLookupDto { Count = ok ? count : 0, RealMods = ok ? realMods : 0, Loader = ok ? loader : null, AtUtc = DateTime.UtcNow };
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LookupCacheFile)!);
                    File.WriteAllText(LookupCacheFile, JsonSerializer.Serialize(_lookup));
                }
                catch { }
            }
        }
        return (ok, count, loader, realMods);
    }

    /// <summary>Devine le loader utilise par une communaute Thunderstore d'apres les packs de loaders presents.</summary>
    public static string? SuggestLoader(List<CatalogMod> catalog)
    {
        bool hasMelon = catalog.Any(m => m.Id.Equals("LavaGang-MelonLoader", StringComparison.OrdinalIgnoreCase));
        bool hasBepIl2Cpp = catalog.Any(m => m.Id.Equals("BepInEx-BepInExPack_IL2CPP", StringComparison.OrdinalIgnoreCase));
        bool hasBepMono = catalog.Any(m => m.Id.Equals("BepInEx-BepInExPack", StringComparison.OrdinalIgnoreCase));
        if (hasMelon && !hasBepIl2Cpp && !hasBepMono) return Loaders.MelonLoader.Id;
        if (hasBepIl2Cpp) return Loaders.BepInExIL2CPP.Id;
        if (hasBepMono) return Loaders.BepInExMono.Id;
        return null;
    }
}

public sealed class InstalledMod
{
    public string Namespace { get; set; } = "";
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string VersionNumber { get; set; } = "";
    public string Source { get; set; } = "thunderstore";
    public string DownloadUrl { get; set; } = "";
    public string FileId { get; set; } = "";
    public string Author { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public List<string> Dependencies { get; set; } = new();
    public List<string> Files { get; set; } = new();
    public bool Enabled { get; set; } = true;
    public bool Pinned { get; set; }
    public DateTime InstalledAt { get; set; } = DateTime.Now;

    public string EffectiveProjectId => string.IsNullOrWhiteSpace(ProjectId) ? FullName : ProjectId;

    public bool Matches(CatalogMod mod) =>
        Source.Equals(mod.SourceId, StringComparison.OrdinalIgnoreCase) &&
        EffectiveProjectId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase);

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(ProjectId)) ProjectId = FullName;
        if (string.IsNullOrWhiteSpace(Source)) Source = "thunderstore";
    }
}

public static class InstalledStore
{
    public static string FileFor(string profileDir) => Path.Combine(profileDir, "installed.json");

    public static List<InstalledMod> Load(string profileDir)
    {
        var file = FileFor(profileDir);
        if (File.Exists(file))
        {
            try
            {
                var list = JsonSerializer.Deserialize<List<InstalledMod>>(File.ReadAllText(file),
                               new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
                foreach (var m in list) m.Normalize();
                return list;
            }
            catch { return new(); }
        }

        // Premiere ouverture d'un profil Thunderstore Mod Manager / r2modman : importer mods.yml
        try
        {
            var yml = Path.Combine(profileDir, "mods.yml");
            if (File.Exists(yml))
            {
                var mods = ParseModsYml(profileDir, File.ReadAllText(yml));
                if (mods.Count > 0)
                {
                    Save(profileDir, mods);
                    AppPaths.Log($"Import mods.yml : {mods.Count} mod(s) dans {profileDir}");
                }
                return mods;
            }
        }
        catch (Exception ex) { AppPaths.Log("Import mods.yml impossible : " + ex.Message); }
        return new();
    }

    private static List<InstalledMod> ParseModsYml(string profileDir, string text)
    {
        var entries = new List<Dictionary<string, string>>();
        Dictionary<string, string>? cur = null;
        var inVersion = false;

        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            if (raw.Trim().Length == 0) continue;
            var line = raw;
            if (line.StartsWith("- "))
            {
                cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                entries.Add(cur);
                inVersion = false;
                line = "  " + line[2..];
            }
            if (cur == null || !line.StartsWith("  ")) continue;

            var trimmed = line.TrimStart();
            var indent = line.Length - trimmed.Length;
            var idx = trimmed.IndexOf(':');
            if (idx <= 0) continue;
            var key = trimmed[..idx].Trim();
            var val = trimmed[(idx + 1)..].Trim().Trim('\'', '"');

            if (indent <= 2)
            {
                inVersion = key.Equals("versionNumber", StringComparison.OrdinalIgnoreCase);
                if (val.Length > 0) cur[key] = val;
            }
            else if (inVersion && val.Length > 0)
            {
                cur["v." + key] = val;
            }
        }

        var mods = new List<InstalledMod>();
        foreach (var e in entries)
        {
            if (!e.TryGetValue("name", out var full) || string.IsNullOrWhiteSpace(full)) continue;
            var dash = full.IndexOf('-');
            var ns = dash > 0 ? full[..dash] : "tmm";
            var pkgName = dash > 0 ? full[(dash + 1)..] : full;
            var ver = e.TryGetValue("v.major", out var ma) && e.TryGetValue("v.minor", out var mi) && e.TryGetValue("v.patch", out var pa)
                ? $"{ma}.{mi}.{pa}" : "0.0.0";
            var enabled = !e.TryGetValue("enabled", out var en) || !en.Equals("false", StringComparison.OrdinalIgnoreCase);

            mods.Add(new InstalledMod
            {
                Namespace = ns,
                Name = pkgName,
                FullName = full,
                ProjectId = full,
                VersionNumber = ver,
                Source = "thunderstore",
                DownloadUrl = $"https://thunderstore.io/package/download/{ns}/{pkgName}/{ver}/",
                Files = DiscoverTmmFiles(profileDir, full, pkgName),
                Enabled = enabled,
                InstalledAt = DateTime.Now
            });
        }
        return mods;
    }

    private static List<string> DiscoverTmmFiles(string profileDir, string fullName, string pkgName)
    {
        var files = new List<string>();
        void AddDir(string relDir)
        {
            var dir = Path.Combine(profileDir, relDir);
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                files.Add(Path.GetRelativePath(profileDir, f));
        }

        if (pkgName.Contains("BepInEx", StringComparison.OrdinalIgnoreCase))
        {
            AddDir(Path.Combine("BepInEx", "core"));
            AddDir(Path.Combine("BepInEx", "patchers"));
            AddDir(Path.Combine("BepInEx", "cache"));
            AddDir("dotnet");
            foreach (var rel in new[] { Path.Combine("BepInEx", "config", "BepInEx.cfg"), "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "baselib.dll" })
                if (File.Exists(Path.Combine(profileDir, rel))) files.Add(rel);
        }
        else
        {
            foreach (var sub in new[] { fullName, pkgName })
            {
                var dir = Path.Combine(profileDir, "BepInEx", "plugins", sub);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    files.Add(Path.GetRelativePath(profileDir, f));
                break;
            }
        }
        return files;
    }

    public static void Save(string profileDir, List<InstalledMod> mods)
    {
        Directory.CreateDirectory(profileDir);
        foreach (var m in mods) m.Normalize();
        File.WriteAllText(FileFor(profileDir), JsonSerializer.Serialize(mods, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
    }
}
