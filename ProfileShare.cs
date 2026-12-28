using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// DTOs : partage leger de profil (.kiwiprofile / code KH1:)
// ---------------------------------------------------------------------------

public sealed class ShareModDto
{
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Version { get; set; } = "";
    public string VersionId { get; set; } = "";
    public string FileId { get; set; } = "";
    public bool Pinned { get; set; }
    // champs de resultat (apercu / import)
    public string Status { get; set; } = "";
    public string Reason { get; set; } = "";
}

public sealed class ShareConfigDto
{
    public string Path { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class ProfileSharePayload
{
    public string Format { get; set; } = "kiwihub-profile";
    public int V { get; set; } = 1;
    public string Game { get; set; } = ""; // minecraft | thunderstore
    public string GameKey { get; set; } = "";
    public string GameName { get; set; } = "";
    public string Community { get; set; } = "";
    public string Loader { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string LaunchVersion { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Pack { get; set; } = "";
    public string PackVersion { get; set; } = "";
    public string CreatedUtc { get; set; } = "";
    public List<ShareModDto> Mods { get; set; } = new();
    public List<ShareConfigDto> Configs { get; set; } = new();
}

public sealed class ProfileShareExportDto
{
    public bool Ok { get; set; }
    public string Code { get; set; } = "";
    public int CodeLength { get; set; }
    public bool CodeUsable { get; set; }
    public string Json { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Profile { get; set; } = "";
    public int Mods { get; set; }
    public int Configs { get; set; }
    public int ExcludedLocal { get; set; }
    public string Message { get; set; } = "";
}

public sealed class ProfileSharePreviewDto
{
    public string Game { get; set; } = "";
    public string GameName { get; set; } = "";
    public string Profile { get; set; } = "";
    public string SuggestedName { get; set; } = "";
    public string Loader { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string LaunchVersion { get; set; } = "";
    public bool Compatible { get; set; }
    public string Error { get; set; } = "";
    public int ModCount { get; set; }
    public int Resolvable { get; set; }
    public int Unresolved { get; set; }
    public int Configs { get; set; }
    public List<ShareModDto> Mods { get; set; } = new();
    public List<string> ConfigPaths { get; set; } = new();
}

public sealed class ProfileShareImportDto
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public string Profile { get; set; } = "";
    public int Installed { get; set; }
    public int Configs { get; set; }
    public List<string> Errors { get; set; } = new();
    public AppStateDto State { get; set; } = new();
    public InstalledPayloadDto InstalledPayload { get; set; } = new();
}

// ---------------------------------------------------------------------------
// Codec du partage leger : JSON -> deflate -> base64url (prefixe KH1:)
// ---------------------------------------------------------------------------

public static class ShareCodec
{
    public const string Prefix = "KH1:";
    public const int MaxCodeLength = 2400;
    public const int MaxPayloadBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };
    private static readonly JsonSerializerOptions Pretty = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public static string ToJson(ProfileSharePayload p, bool pretty = false) => JsonSerializer.Serialize(p, pretty ? Pretty : Opts);

    public static ProfileSharePayload ParseJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidOperationException("Profil partagé vide.");
        if (json.Length > MaxPayloadBytes) throw new InvalidOperationException("Profil partagé trop volumineux (2 Mo max).");
        ProfileSharePayload? p;
        try { p = JsonSerializer.Deserialize<ProfileSharePayload>(json, Opts); }
        catch { throw new InvalidOperationException("Profil partagé illisible (JSON invalide)."); }
        if (p == null) throw new InvalidOperationException("Profil partagé illisible.");
        Validate(p);
        return p;
    }

    public static string Encode(ProfileSharePayload p)
    {
        var raw = Encoding.UTF8.GetBytes(ToJson(p));
        using var ms = new MemoryStream();
        using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) ds.Write(raw, 0, raw.Length);
        var b64 = Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Prefix + b64;
    }

    public static ProfileSharePayload Decode(string code)
    {
        var s = (code ?? "").Trim();
        if (s.Length == 0) throw new InvalidOperationException("Code de partage vide.");
        if (s.Length > 64 * 1024) throw new InvalidOperationException("Code de partage trop long.");
        if (!s.StartsWith(Prefix, StringComparison.Ordinal)) throw new InvalidOperationException("Code de partage invalide (il doit commencer par KH1:).");
        var b64 = s[Prefix.Length..].Replace('-', '+').Replace('_', '/');
        switch (b64.Length % 4)
        {
            case 2: b64 += "=="; break;
            case 3: b64 += "="; break;
        }
        byte[] compressed;
        try { compressed = Convert.FromBase64String(b64); }
        catch { throw new InvalidOperationException("Code de partage altéré ou incomplet."); }
        byte[] raw;
        try
        {
            using var input = new MemoryStream(compressed);
            using var ds = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buf = new byte[8192];
            int n;
            while ((n = ds.Read(buf, 0, buf.Length)) > 0)
            {
                if (output.Length + n > MaxPayloadBytes) throw new InvalidOperationException("Profil partagé trop volumineux (2 Mo max).");
                output.Write(buf, 0, n);
            }
            raw = output.ToArray();
        }
        catch (InvalidOperationException) { throw; }
        catch { throw new InvalidOperationException("Code de partage altéré ou incomplet."); }
        var json = Encoding.UTF8.GetString(raw);
        try { return ParseJson(json); }
        catch (InvalidOperationException) { throw new InvalidOperationException("Code de partage altéré ou incomplet."); }
    }

    public static void Validate(ProfileSharePayload p)
    {
        if (!string.Equals(p.Format, "kiwihub-profile", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ce fichier n'est pas un profil KiwiHub (format inconnu).");
        if (p.V != 1) throw new InvalidOperationException("Version de profil partagé non prise en charge : " + p.V + ".");
        p.Game = (p.Game ?? "").Trim().ToLowerInvariant();
        if (p.Game != "minecraft" && p.Game != "thunderstore")
            throw new InvalidOperationException("Type de jeu inconnu dans le profil partagé : " + p.Game + ".");
        p.Mods ??= new List<ShareModDto>();
        p.Configs ??= new List<ShareConfigDto>();
        p.Mods.RemoveAll(m => m == null);
        p.Configs.RemoveAll(c => c == null);
        if (p.Mods.Count > 500) throw new InvalidOperationException("Profil partagé trop grand (500 mods max).");
        if (p.Configs.Count > 100) throw new InvalidOperationException("Trop de configurations dans le profil partagé (100 fichiers max).");
        long total = 0;
        foreach (var m in p.Mods)
        {
            m.Name ??= ""; m.Source ??= ""; m.ProjectId ??= ""; m.Version ??= ""; m.VersionId ??= ""; m.FileId ??= "";
            if (m.Source.Trim().Length == 0 || m.ProjectId.Trim().Length == 0)
                throw new InvalidOperationException("Entrée de mod invalide dans le profil partagé.");
            if (m.Source.Length > 20 || m.ProjectId.Length > 120 || m.Version.Length > 80 || m.VersionId.Length > 80 || m.FileId.Length > 40 || m.Name.Length > 160)
                throw new InvalidOperationException("Entrée de mod invalide dans le profil partagé.");
        }
        foreach (var c in p.Configs)
        {
            if (!ShareRules.IsAllowedConfigPath(c.Path)) throw new InvalidOperationException("Chemin de configuration refusé : " + c.Path);
            if (c.Text == null) c.Text = "";
            if (c.Text.Length > 64 * 1024) throw new InvalidOperationException("Configuration trop volumineuse dans le profil partagé : " + c.Path);
            total += c.Text.Length;
        }
        if (total > 256 * 1024) throw new InvalidOperationException("Configurations trop volumineuses dans le profil partagé (256 Ko max au total).");
        foreach (var m in p.Mods)
        {
            m.Source = m.Source.Trim().ToLowerInvariant();
            m.ProjectId = m.ProjectId.Trim();
        }
    }
}

public static class ShareRules
{
    private static readonly HashSet<string> AllowedExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".toml", ".cfg", ".json", ".ini", ".yaml", ".yml", ".properties", ".txt", ".conf", ".txt5", ".json5", ".hocon"
    };
    private static readonly string[] Prefixes = { "config/", "defaultconfigs/", "bepinex/config/", "melonloader/userdata/" };

    public static bool IsAllowedConfigPath(string? rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) return false;
        var r = rel.Replace('\\', '/').TrimStart('/');
        if (r.Length == 0 || r.Length > 240 || r.Contains(':') || Path.IsPathRooted(r)) return false;
        var segs = r.Split('/');
        if (segs.Any(s => s.Length == 0 || s == "." || s == "..")) return false;
        var lower = r.ToLowerInvariant();
        if (!Prefixes.Any(p => lower.StartsWith(p, StringComparison.Ordinal))) return false;
        return AllowedExts.Contains(Path.GetExtension(r));
    }
}

// ---------------------------------------------------------------------------
// Pont : export / apercu / import
// ---------------------------------------------------------------------------

public sealed partial class AppBridge
{
    private sealed class ResolvedShareMod
    {
        public ShareModDto Dto = null!;
        public IModSource? Source;
        public CatalogMod? Mod;
        public CatalogVersion? Ver;
        public string Status = "error";
        public string Reason = "";
    }

    private ProfileSharePayload BuildSharePayload(GameConfig g, string pname, string dir, bool includeConfigs, out int excludedLocal)
    {
        var meta = g.IsMinecraft ? ProfileMeta.Load(dir) : null;
        var payload = new ProfileSharePayload
        {
            Game = g.IsMinecraft ? "minecraft" : "thunderstore",
            GameKey = g.Key,
            GameName = g.Name,
            Community = g.IsMinecraft ? "" : (g.Community ?? ""),
            Loader = g.IsMinecraft ? (!string.IsNullOrWhiteSpace(meta?.Loader) ? meta!.Loader : g.MinecraftLoader) : Loaders.For(g).Id,
            McVersion = g.IsMinecraft ? (!string.IsNullOrWhiteSpace(meta?.McVersion) ? meta!.McVersion : (g.MinecraftVersion ?? "")) : "",
            LaunchVersion = g.IsMinecraft ? (!string.IsNullOrWhiteSpace(meta?.LaunchVersion) ? meta!.LaunchVersion : (g.MinecraftLaunchVersion ?? "")) : "",
            Profile = pname,
            Pack = meta?.PackName ?? "",
            PackVersion = meta?.PackVersion ?? "",
            CreatedUtc = DateTime.UtcNow.ToString("o")
        };
        excludedLocal = 0;
        foreach (var m in InstalledStore.Load(dir))
        {
            var src = (m.Source ?? "").Trim().ToLowerInvariant();
            if (src == "local" || (src != "modrinth" && src != "thunderstore" && src != "curseforge")) { excludedLocal++; continue; }
            payload.Mods.Add(new ShareModDto
            {
                Name = m.Name,
                Source = src,
                ProjectId = m.EffectiveProjectId,
                Version = m.VersionNumber,
                VersionId = src == "modrinth" ? (m.VersionNumber.Length > 0 && m.DownloadUrl.Contains("/versions/") ? VersionIdFromUrl(m.DownloadUrl) : "") : "",
                FileId = "",
                Pinned = m.Pinned
            });
        }
        if (includeConfigs)
        {
            var roots = new List<string>();
            if (g.IsMinecraft) roots.AddRange(new[] { "config", "defaultconfigs" });
            else if (g.Loader == Loaders.MelonLoader.Id) roots.Add(Path.Combine("MelonLoader", "UserData"));
            else roots.Add(Path.Combine("BepInEx", "config"));
            long total = 0;
            foreach (var sub in roots)
            {
                var root = Path.Combine(dir, sub);
                if (!Directory.Exists(root)) continue;
                foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (payload.Configs.Count >= 100) break;
                    var rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
                    if (!ShareRules.IsAllowedConfigPath(rel)) continue;
                    FileInfo fi;
                    try { fi = new FileInfo(f); } catch { continue; }
                    if (fi.Length > 64 * 1024 || total + fi.Length > 256 * 1024) continue;
                    string text;
                    try { text = File.ReadAllText(f, Encoding.UTF8); } catch { continue; }
                    if (text.Contains('\0')) continue;
                    payload.Configs.Add(new ShareConfigDto { Path = rel, Text = text });
                    total += fi.Length;
                }
            }
        }
        ShareCodec.Validate(payload);
        return payload;
    }

    private static string VersionIdFromUrl(string url)
    {
        try
        {
            var m = System.Text.RegularExpressions.Regex.Match(url, @"/versions/([A-Za-z0-9]+)/");
            return m.Success ? m.Groups[1].Value : "";
        }
        catch { return ""; }
    }

    private ProfileShareExportDto ProfileShareExport(bool includeConfigs, bool saveFile, string? path)
    {
        var g = NeedGame();
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil à partager.");
        var dir = ProfileManager.Dir(g, pname);
        var payload = BuildSharePayload(g, pname, dir, includeConfigs, out var excludedLocal);
        var json = ShareCodec.ToJson(payload, pretty: true);
        var code = ShareCodec.Encode(payload);
        var dto = new ProfileShareExportDto
        {
            Ok = true,
            CodeLength = code.Length,
            CodeUsable = code.Length <= ShareCodec.MaxCodeLength,
            Code = code.Length <= ShareCodec.MaxCodeLength ? code : "",
            Json = json,
            Profile = pname,
            Mods = payload.Mods.Count,
            Configs = payload.Configs.Count,
            ExcludedLocal = excludedLocal
        };
        if (saveFile || !string.IsNullOrWhiteSpace(path))
        {
            string target;
            if (!string.IsNullOrWhiteSpace(path))
            {
                target = ResolveRendererExportPath(path!, ShareExportExtensions, "Partage profil");
            }
            else
            {
                var picked = _host.PickSaveShare($"{g.Key}-{HttpDownloader.SafeFileName(pname)}.kiwiprofile") ?? "";
                if (string.IsNullOrWhiteSpace(picked)) return new ProfileShareExportDto { Ok = false, Message = "" };
                target = NormalizeDialogExportPath(picked, "Partage profil");
            }
            BridgeSecurity.WriteFileReplacing(target, tmp => File.WriteAllText(tmp, json, new UTF8Encoding(false)));
            dto.FilePath = target;
        }
        var msg = $"{dto.Mods} mod(s), {dto.Configs} config(s)";
        if (excludedLocal > 0) msg += $", {excludedLocal} mod(s) local(aux) non partagé(s)";
        if (!dto.CodeUsable) msg += " — liste trop longue pour un code : utilise le fichier .kiwiprofile";
        if (dto.FilePath.Length > 0) msg += " — enregistré : " + dto.FilePath;
        dto.Message = msg;
        AppPaths.Log($"Partage profil « {pname} » : {msg}");
        return dto;
    }

    private static ProfileSharePayload LoadSharePayload(string code, string path)
    {
        if (!string.IsNullOrWhiteSpace(code)) return ShareCodec.Decode(code);
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Colle un code de partage ou choisis un fichier .kiwiprofile.");
        if (!File.Exists(path)) throw new InvalidOperationException("Fichier introuvable : " + path);
        var fi = new FileInfo(path);
        if (fi.Length > ShareCodec.MaxPayloadBytes) throw new InvalidOperationException("Fichier trop volumineux (2 Mo max).");
        var text = File.ReadAllText(path, Encoding.UTF8).Trim().TrimStart('\uFEFF');
        if (text.StartsWith(ShareCodec.Prefix, StringComparison.Ordinal)) return ShareCodec.Decode(text);
        return ShareCodec.ParseJson(text);
    }

    private async Task<(ProfileSharePayload Payload, GameConfig TempGame, bool Compatible, string Error, List<ResolvedShareMod> Mods)> ResolveShareAsync(GameConfig g, ProfileSharePayload payload, CancellationToken ct)
    {
        var temp = g.Clone();
        var compatible = true;
        var error = "";
        if (payload.Game == "minecraft")
        {
            if (!g.IsMinecraft) { compatible = false; error = $"Ce profil partagé est destiné à Minecraft (« {payload.GameName} ») : sélectionne ton jeu Minecraft puis réessaie."; }
            else
            {
                if (!string.IsNullOrWhiteSpace(payload.McVersion)) temp.MinecraftVersion = payload.McVersion.Trim();
                if (!string.IsNullOrWhiteSpace(payload.Loader)) temp.MinecraftLoader = payload.Loader.Trim();
                if (!string.IsNullOrWhiteSpace(payload.LaunchVersion)) temp.MinecraftLaunchVersion = payload.LaunchVersion.Trim();
            }
        }
        else
        {
            if (g.IsMinecraft) { compatible = false; error = $"Ce profil partagé est destiné à « {payload.GameName} » (Thunderstore) : sélectionne ce jeu puis réessaie."; }
            else if (!string.IsNullOrWhiteSpace(payload.Community) && !payload.Community.Equals(g.Community ?? "", StringComparison.OrdinalIgnoreCase))
            {
                compatible = false;
                error = $"Ce profil partagé est destiné à « {payload.GameName} » (communauté {payload.Community}) : sélectionne ce jeu puis réessaie.";
            }
        }
        var list = new List<ResolvedShareMod>();
        foreach (var m in payload.Mods)
        {
            var rm = new ResolvedShareMod { Dto = m };
            list.Add(rm);
            if (!compatible) { rm.Status = "blocked"; rm.Reason = "jeu incompatible"; continue; }
            var src = ModSources.Get(m.Source);
            if (src == null) { rm.Status = "error"; rm.Reason = "source inconnue"; continue; }
            if (!src.Supports(temp)) { rm.Status = "error"; rm.Reason = "source non prise en charge pour ce jeu"; continue; }
            try
            {
                var catMod = await src.GetModAsync(temp, m.ProjectId, ct);
                if (catMod == null) { rm.Status = "missing"; rm.Reason = "mod introuvable sur " + src.DisplayName; continue; }
                var versions = await src.GetVersionsAsync(temp, catMod, ct);
                CatalogVersion? ver = null;
                if (m.VersionId.Length > 0) ver = versions.FirstOrDefault(v => (v.VersionId ?? "").Equals(m.VersionId, StringComparison.OrdinalIgnoreCase));
                if (ver == null && m.FileId.Length > 0) ver = versions.FirstOrDefault(v => (v.CurseFileId ?? "").Equals(m.FileId, StringComparison.OrdinalIgnoreCase));
                if (ver == null && m.Version.Length > 0) ver = versions.FirstOrDefault(v => v.Version.Equals(m.Version, StringComparison.OrdinalIgnoreCase));
                if (ver == null && src is ModrinthSource mr && m.VersionId.Length > 0)
                    ver = await mr.GetVersionByIdAsync(m.VersionId, temp, ct);
                if (ver == null) { rm.Status = "missing"; rm.Reason = "version " + (m.Version.Length > 0 ? m.Version : "?") + " introuvable"; continue; }
                var compat = src.CompatibilityError(temp, catMod, ver);
                if (compat != null) { rm.Status = "incompatible"; rm.Reason = compat; continue; }
                rm.Source = src; rm.Mod = catMod; rm.Ver = ver; rm.Status = "ok"; rm.Reason = "";
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { rm.Status = "error"; rm.Reason = ex.Message; }
        }
        return (payload, temp, compatible, error, list);
    }

    private async Task<ProfileSharePreviewDto> ProfileSharePreviewAsync(string code, string path)
    {
        var g = NeedGame();
        var payload = LoadSharePayload(code, path);
        var (_, _, compatible, error, list) = await ResolveShareAsync(g, payload, default);
        var dto = new ProfileSharePreviewDto
        {
            Game = payload.Game,
            GameName = payload.GameName.Length > 0 ? payload.GameName : g.Name,
            Profile = payload.Profile,
            SuggestedName = SanitizeProfileName(payload.Profile.Length > 0 ? payload.Profile : "Profil partagé"),
            Loader = payload.Loader,
            McVersion = payload.McVersion,
            LaunchVersion = payload.LaunchVersion,
            Compatible = compatible,
            Error = error,
            ModCount = payload.Mods.Count,
            Configs = payload.Configs.Count,
            ConfigPaths = payload.Configs.Select(c => c.Path).ToList()
        };
        foreach (var rm in list)
        {
            dto.Mods.Add(new ShareModDto
            {
                Name = rm.Dto.Name.Length > 0 ? rm.Dto.Name : (rm.Mod?.Name ?? rm.Dto.ProjectId),
                Source = rm.Dto.Source,
                ProjectId = rm.Dto.ProjectId,
                Version = rm.Ver?.Version ?? rm.Dto.Version,
                VersionId = rm.Dto.VersionId,
                FileId = rm.Dto.FileId,
                Pinned = rm.Dto.Pinned,
                Status = rm.Status,
                Reason = rm.Reason
            });
        }
        dto.Resolvable = list.Count(x => x.Status == "ok");
        dto.Unresolved = list.Count - dto.Resolvable;
        return dto;
    }

    private async Task<ProfileShareImportDto> ProfileShareImportAsync(string code, string path, string name, bool includeConfigs)
    {
        var g = NeedGame();
        var payload = LoadSharePayload(code, path);
        var (_, temp, compatible, error, list) = await ResolveShareAsync(g, payload, default);
        if (!compatible) throw new InvalidOperationException(error);
        var pname = string.IsNullOrWhiteSpace(name)
            ? AllocProfileName(g, SanitizeProfileName(payload.Profile.Length > 0 ? payload.Profile : "Profil partagé"))
            : ValidateNewProfile(g, name);
        var dir = ProfileManager.Dir(g, pname);
        ProfileManager.Create(g, pname);
        if (g.IsMinecraft)
        {
            Directory.CreateDirectory(Path.Combine(dir, "mods"));
            Directory.CreateDirectory(Path.Combine(dir, "config"));
        }
        int configs = 0;
        if (includeConfigs)
        {
            foreach (var c in payload.Configs)
            {
                try
                {
                    if (!ShareRules.IsAllowedConfigPath(c.Path)) continue;
                    var target = JavaRuntimes.SafeTarget(dir, c.Path) ?? throw new InvalidOperationException("chemin refusé");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllText(target, (c.Text ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine), new UTF8Encoding(false));
                    configs++;
                }
                catch (Exception ex) { AppPaths.Log("Partage config " + c.Path + " : " + ex.Message); }
            }
        }
        int installed = 0, idx = 0;
        var errors = new List<string>();
        var todo = list.Where(x => x.Status == "ok" && x.Source != null && x.Mod != null && x.Ver != null).ToList();
        foreach (var rm in list.Where(x => x.Status != "ok"))
            errors.Add($"{rm.Dto.Name} : {rm.Reason}");
        foreach (var rm in todo)
        {
            idx++;
            var nameMod = rm.Mod!.Name;
            Event("installProgress", new InstallProgressDto { Active = true, Title = "Import du partage", Mod = nameMod, Step = $"Installation {idx}/{todo.Count} : {nameMod} {rm.Ver!.Version}", Percent = todo.Count > 0 ? (idx - 1) * 100.0 / todo.Count : 0 });
            try
            {
                await ModManager.InstallAsync(temp, dir, rm.Source!, new List<CatalogMod> { rm.Mod }, rm.Mod, null, default, null, injectGameDir: true, knownPackageVersion: rm.Ver);
                installed++;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Add($"{nameMod} : {ex.Message}");
                AppPaths.Log("Import partage " + nameMod + " : " + ex.Message);
            }
        }
        if (todo.Any(x => x.Dto.Pinned))
        {
            try
            {
                var modsNow = InstalledStore.Load(dir);
                foreach (var rm in todo.Where(x => x.Dto.Pinned))
                {
                    var hit = modsNow.FirstOrDefault(x => x.Source.Equals(rm.Source!.Id, StringComparison.OrdinalIgnoreCase) && (x.EffectiveProjectId.Equals(rm.Mod!.Id, StringComparison.OrdinalIgnoreCase) || x.Name.Equals(rm.Mod!.Name, StringComparison.OrdinalIgnoreCase)));
                    if (hit != null) hit.Pinned = true;
                }
                InstalledStore.Save(dir, modsNow);
            }
            catch (Exception ex) { AppPaths.Log("Partage verrouillage : " + ex.Message); }
        }
        if (g.IsMinecraft && (payload.LaunchVersion.Length > 0 || payload.McVersion.Length > 0 || payload.Loader.Length > 0 || payload.Pack.Length > 0))
        {
            var meta = new ProfileMeta
            {
                LaunchVersion = payload.LaunchVersion,
                McVersion = payload.McVersion,
                Loader = payload.Loader,
                PackName = payload.Pack,
                PackVersion = payload.PackVersion,
                Source = "share",
                ImportedAtUtc = DateTime.UtcNow
            };
            if (!meta.IsEmpty || payload.LaunchVersion.Length > 0) ProfileMeta.Save(dir, meta);
        }
        g.LastProfile = pname;
        SyncGameFromProfileMeta(g, dir);
        Save();
        var msg = $"Profil partagé importé dans « {pname} » : {installed} mod(s), {configs} config(s)";
        if (errors.Count > 0) msg += $", {errors.Count} problème(s)";
        msg += ".";
        AppPaths.Log("Partage import : " + msg);
        return new ProfileShareImportDto { Ok = errors.Count == 0, Message = msg, Profile = pname, Installed = installed, Configs = configs, Errors = errors, State = BuildState(), InstalledPayload = BuildInstalled() };
    }
}
