using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// DTOs : loaders, migration, collections, recherche universelle, profils externes, comparaison, configs, packs
// ---------------------------------------------------------------------------

public sealed class LoaderVersionsDto { public string Loader { get; set; } = ""; public string McVersion { get; set; } = ""; public List<string> Versions { get; set; } = new(); public string Error { get; set; } = ""; }
public sealed class LoaderInstallDto { public bool Ok { get; set; } public string Message { get; set; } = ""; public string VersionId { get; set; } = ""; public List<string> Output { get; set; } = new(); public AppBridge.MinecraftVersionsDto? Mc { get; set; } public AppStateDto State { get; set; } = new(); }

public sealed class MigrationModDto { public string Name { get; set; } = ""; public string Source { get; set; } = ""; public string ProjectId { get; set; } = ""; public string Version { get; set; } = ""; public string Reason { get; set; } = ""; }
public sealed class MigrationPreviewDto { public string SourceProfile { get; set; } = ""; public string TargetLaunchVersion { get; set; } = ""; public string TargetMc { get; set; } = ""; public string TargetLoader { get; set; } = ""; public List<MigrationModDto> Compatible { get; set; } = new(); public List<MigrationModDto> Incompatible { get; set; } = new(); public List<string> Local { get; set; } = new(); public string Error { get; set; } = ""; }
public sealed class MigrationCreateDto { public bool Ok { get; set; } public string Message { get; set; } = ""; public string Profile { get; set; } = ""; public int Installed { get; set; } public List<string> Errors { get; set; } = new(); public AppStateDto State { get; set; } = new(); public InstalledPayloadDto InstalledPayload { get; set; } = new(); }

public sealed class CollectionDto { public string Name { get; set; } = ""; public string GameKey { get; set; } = ""; public string SourceId { get; set; } = ""; public List<CollectionItem> Items { get; set; } = new(); public DateTime CreatedAtUtc { get; set; } }

public sealed class GlobalSearchItemDto { public string Kind { get; set; } = "catalog"; public string SourceId { get; set; } = ""; public string SourceName { get; set; } = ""; public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Author { get; set; } = ""; public string Summary { get; set; } = ""; public string IconUrl { get; set; } = ""; public string? GameKey { get; set; } public string GameName { get; set; } = ""; }
public sealed class GlobalSearchGroupDto { public string Label { get; set; } = ""; public List<GlobalSearchItemDto> Items { get; set; } = new(); }
public sealed class GlobalSearchDto { public string Query { get; set; } = ""; public List<GlobalSearchGroupDto> Groups { get; set; } = new(); public List<string> Errors { get; set; } = new(); }

public sealed class ExternalProfileDto { public string Path { get; set; } = ""; public string Source { get; set; } = ""; public string SourceLabel { get; set; } = ""; public string Name { get; set; } = ""; public string GameGuess { get; set; } = ""; public string? MatchedGameKey { get; set; } public string MatchedGameName { get; set; } = ""; public bool IsMinecraft { get; set; } public int ModCount { get; set; } }

public sealed class ProfileDiffModDto { public string Name { get; set; } = ""; public string Source { get; set; } = ""; public string ProjectId { get; set; } = ""; public string Version { get; set; } = ""; public string OtherVersion { get; set; } = ""; }
public sealed class ProfileCompareDto { public string ProfileA { get; set; } = ""; public string ProfileB { get; set; } = ""; public List<ProfileDiffModDto> OnlyA { get; set; } = new(); public List<ProfileDiffModDto> OnlyB { get; set; } = new(); public List<ProfileDiffModDto> VersionDiff { get; set; } = new(); public int Common { get; set; } }
public sealed class ProfileMergeDto { public List<string> Messages { get; set; } = new(); public List<string> Errors { get; set; } = new(); public ProfileCompareDto Compare { get; set; } = new(); public AppStateDto State { get; set; } = new(); public InstalledPayloadDto Installed { get; set; } = new(); }

public sealed class ConfigFileDto { public string Rel { get; set; } = ""; public long Size { get; set; } public DateTime ModifiedUtc { get; set; } public bool HasBackup { get; set; } }
public sealed class ConfigListDto { public string Root { get; set; } = ""; public string Label { get; set; } = ""; public List<ConfigFileDto> Files { get; set; } = new(); public string Message { get; set; } = ""; }
public sealed class ConfigContentDto { public string Rel { get; set; } = ""; public string Text { get; set; } = ""; public bool HasBackup { get; set; } public string Message { get; set; } = ""; }

public sealed class PackFileDto { public string Name { get; set; } = ""; public long Size { get; set; } public bool IsDir { get; set; } }
public sealed class PacksListDto { public List<PackFileDto> Resourcepacks { get; set; } = new(); public List<PackFileDto> Shaderpacks { get; set; } = new(); public string ResourceDir { get; set; } = ""; public string ShaderDir { get; set; } = ""; }

public sealed class PredownloadResultDto { public int Files { get; set; } public long Bytes { get; set; } public List<string> Errors { get; set; } = new(); public string Message { get; set; } = ""; }
public sealed class McWorldDto { public string Folder { get; set; } = ""; public string Name { get; set; } = ""; public DateTime ModifiedUtc { get; set; } }

// ---------------------------------------------------------------------------

public sealed partial class AppBridge
{
    private static string LoaderNormalize(string loader) => loader.Trim().ToLowerInvariant() switch
    {
        "forge" => "Forge",
        "neoforge" => "NeoForge",
        "fabric" => "Fabric",
        "quilt" => "Quilt",
        _ => loader.Trim()
    };

    // -----------------------------------------------------------------------
    // Installeur de loader (Forge / NeoForge / Fabric / Quilt)
    // -----------------------------------------------------------------------

    private static int InstallerJavaMajor(string mcVersion)
    {
        var parts = (mcVersion ?? "").Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var a) || a != 1) return 21;
        if (!int.TryParse(parts[1], out var minor)) return 17;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out var p) ? p : 0;
        if (minor < 17) return 8;
        if (minor == 17) return 16;
        if (minor < 20) return 17;
        if (minor == 20 && patch <= 4) return 17;
        return 21;
    }

    private static string NeoForgePrefix(string mcVersion)
    {
        var parts = (mcVersion ?? "").Split('.');
        if (parts.Length < 2 || parts[0] != "1" || !int.TryParse(parts[1], out var minor)) return "";
        int patch = parts.Length > 2 && int.TryParse(parts[2], out var p) ? p : 0;
        if (minor < 20 || (minor == 20 && patch < 2)) return "";
        return $"{minor}.{patch}";
    }

    private static McJavaInfo PickInstallerJava(int requiredMajor)
    {
        var javas = MinecraftLauncher.GetJavas();
        var exact = javas.Where(j => j.Major == requiredMajor).OrderBy(j => j.Managed ? 0 : j.Source == "Minecraft Runtime" ? 1 : 2).FirstOrDefault();
        if (exact != null) return exact;
        var higher = javas.Where(j => j.Major >= requiredMajor && j.Major <= 25).OrderBy(j => j.Major).FirstOrDefault();
        if (higher != null) return higher;
        var avail = javas.Count == 0 ? "aucun" : string.Join(", ", javas.Select(j => "Java " + j.Major).Distinct());
        throw new InvalidOperationException($"Java {requiredMajor} est requis pour installer ce loader (Java détecté : {avail}). Installe-le depuis l'onglet Java.");
    }

    private async Task<LoaderVersionsDto> LoaderVersionsAsync(string loaderRaw, string mcVersion)
    {
        var loader = LoaderNormalize(loaderRaw);
        mcVersion = (mcVersion ?? "").Trim();
        var dto = new LoaderVersionsDto { Loader = loader, McVersion = mcVersion };
        if (mcVersion.Length == 0) { dto.Error = "Version Minecraft manquante."; return dto; }
        try
        {
            if (loader == "Forge")
            {
                var xml = await HttpDownloader.GetStringAsync("https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml");
                var doc = XDocument.Parse(xml);
                dto.Versions = doc.Descendants("version").Select(v => v.Value.Trim())
                    .Where(v => v.StartsWith(mcVersion + "-", StringComparison.OrdinalIgnoreCase))
                    .Select(v => v[(mcVersion.Length + 1)..]).Distinct().Reverse().ToList();
            }
            else if (loader == "NeoForge")
            {
                var prefix = NeoForgePrefix(mcVersion);
                if (prefix.Length == 0) { dto.Error = $"NeoForge n'existe pas pour Minecraft {mcVersion} (versions gérées : 1.20.2 et plus)."; return dto; }
                var xml = await HttpDownloader.GetStringAsync("https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml");
                var doc = XDocument.Parse(xml);
                dto.Versions = doc.Descendants("version").Select(v => v.Value.Trim())
                    .Where(v => v.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)).Distinct().Reverse().ToList();
            }
            else if (loader == "Fabric")
            {
                using var doc = await HttpDownloader.GetJsonAsync("https://meta.fabricmc.net/v2/versions/loader/" + Uri.EscapeDataString(mcVersion));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    foreach (var e in doc.RootElement.EnumerateArray())
                    {
                        if (e.TryGetProperty("loader", out var l) && l.ValueKind == JsonValueKind.Object)
                        {
                            var v = JStr(l, "version");
                            if (v.Length > 0) dto.Versions.Add(v);
                        }
                    }
            }
            else if (loader == "Quilt")
            {
                using var doc = await HttpDownloader.GetJsonAsync("https://meta.quiltmc.org/v3/versions/loader/" + Uri.EscapeDataString(mcVersion));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    foreach (var e in doc.RootElement.EnumerateArray())
                    {
                        if (e.TryGetProperty("loader", out var l) && l.ValueKind == JsonValueKind.Object)
                        {
                            var v = JStr(l, "version");
                            if (v.Length > 0) dto.Versions.Add(v);
                        }
                    }
            }
            else dto.Error = "Loader inconnu (Forge, NeoForge, Fabric ou Quilt).";
        }
        catch (Exception ex) { dto.Error = "Liste des versions indisponible : " + ex.Message; }
        if (dto.Error.Length == 0 && dto.Versions.Count == 0) dto.Error = $"{loader} n'a pas de version publiée pour Minecraft {mcVersion}.";
        return dto;
    }

    private async Task<LoaderInstallDto> LoaderInstallAsync(string loaderRaw, string mcVersion, string loaderVersion, CancellationToken ct)
    {
        var loader = LoaderNormalize(loaderRaw);
        mcVersion = (mcVersion ?? "").Trim();
        var dto = new LoaderInstallDto();
        var mcDir = MinecraftLauncher.MinecraftDir();
        if (loader == "Forge" || loader == "NeoForge")
        {
            if (loaderVersion.Length == 0) throw new InvalidOperationException("Choisis une version du loader.");
            var url = loader == "Forge"
                ? $"https://maven.minecraftforge.net/net/minecraftforge/forge/{Uri.EscapeDataString(mcVersion + "-" + loaderVersion)}/forge-{Uri.EscapeDataString(mcVersion + "-" + loaderVersion)}-installer.jar"
                : $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{Uri.EscapeDataString(loaderVersion)}/neoforge-{Uri.EscapeDataString(loaderVersion)}-installer.jar";
            var fileName = loader == "Forge" ? $"forge-{mcVersion}-{loaderVersion}-installer.jar" : $"neoforge-{loaderVersion}-installer.jar";
            Event("installProgress", new InstallProgressDto { Active = true, Title = "Installation du loader", Mod = loader + " " + loaderVersion, Step = "Téléchargement de l'installeur officiel…", Percent = 0 });
            var pct = new ProgressProxy<double>(p => Event("installProgress", new InstallProgressDto { Active = true, Title = "Installation du loader", Mod = loader + " " + loaderVersion, Step = "Téléchargement de l'installeur officiel…", Percent = p * 100 }));
            string sha1;
            try { sha1 = (await HttpDownloader.GetStringAsync(url + ".sha1", ct)).Trim(); }
            catch (Exception ex) { throw new InvalidOperationException($"Empreinte SHA1 officielle introuvable pour {fileName} ({ex.Message})."); }
            var token = sha1.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (token.Length != 40 || !token.All(Uri.IsHexDigit))
                throw new InvalidOperationException("Empreinte SHA1 officielle invalide pour " + fileName + ".");
            var jar = await HttpDownloader.DownloadAsync(url, fileName, 0, new Dictionary<string, string> { ["sha1"] = token }, pct, ct);
            var java = PickInstallerJava(InstallerJavaMajor(mcVersion));
            var javaExe = Path.Combine(Path.GetDirectoryName(java.Path)!, "java.exe");
            if (!File.Exists(javaExe)) throw new InvalidOperationException("java.exe introuvable à côté de " + java.Path);
            // l'installeur officiel exige launcher_profiles.json dans le dossier cible
            var lp = Path.Combine(mcDir, "launcher_profiles.json");
            if (!File.Exists(lp)) File.WriteAllText(lp, "{\n  \"profiles\": {}\n}\n", new UTF8Encoding(false));
            Directory.CreateDirectory(Path.Combine(mcDir, "versions"));
            Event("installProgress", new InstallProgressDto { Active = true, Title = "Installation du loader", Mod = loader + " " + loaderVersion, Step = "Lancement de l'installeur officiel (Java " + java.Major + ")…", Percent = 0 });
            var psi = new ProcessStartInfo { FileName = javaExe, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = mcDir };
            psi.ArgumentList.Add("-jar"); psi.ArgumentList.Add(jar); psi.ArgumentList.Add("--installClient"); psi.ArgumentList.Add(mcDir);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Impossible de lancer l'installeur.");
            var output = new List<string>();
            void OnLine(string? line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                var l = line.Trim();
                lock (output) { if (output.Count < 400) output.Add(l); }
                Event("installProgress", new InstallProgressDto { Active = true, Title = "Installation du loader", Mod = loader + " " + loaderVersion, Step = l.Length > 110 ? l[..110] + "…" : l, Percent = 0 });
            }
            proc.OutputDataReceived += (_, e) => OnLine(e.Data);
            proc.ErrorDataReceived += (_, e) => OnLine(e.Data);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
            var exited = await Task.Run(() => proc.WaitForExit(300_000), ct);
            if (!exited) { try { proc.Kill(true); } catch { } throw new InvalidOperationException("L'installeur du loader n'a pas terminé dans le délai imparti (5 min)."); }
            await Task.Delay(300);
            ct.ThrowIfCancellationRequested();
            lock (output) dto.Output = output.TakeLast(20).ToList();
            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"L'installeur {loader} a échoué (code {proc.ExitCode})." + (dto.Output.Count > 0 ? " Dernière ligne : " + dto.Output[^1] : ""));
        }
        else if (loader == "Fabric" || loader == "Quilt")
        {
            if (loaderVersion.Length == 0) throw new InvalidOperationException("Choisis une version du loader.");
            Event("installProgress", new InstallProgressDto { Active = true, Title = "Installation du loader", Mod = loader + " " + loaderVersion, Step = "Récupération du profil officiel…", Percent = 0 });
            var baseUrl = loader == "Fabric" ? "https://meta.fabricmc.net/v2/versions/loader/" : "https://meta.quiltmc.org/v3/versions/loader/";
            var json = await HttpDownloader.GetStringAsync(baseUrl + Uri.EscapeDataString(mcVersion) + "/" + Uri.EscapeDataString(loaderVersion) + "/profile/json", ct);
            using var doc = JsonDocument.Parse(json);
            var id = JStr(doc.RootElement, "id");
            if (id.Length == 0) id = (loader == "Fabric" ? "fabric-loader-" : "quilt-loader-") + loaderVersion + "-" + mcVersion;
            id = SanitizeProfileName(id);
            var vdir = Path.Combine(mcDir, "versions", id);
            Directory.CreateDirectory(vdir);
            await File.WriteAllTextAsync(Path.Combine(vdir, id + ".json"), json, new UTF8Encoding(false), ct);
            AppPaths.Log($"Loader {loader} {loaderVersion} installe : versions\\{id}");
        }
        else throw new InvalidOperationException("Loader inconnu.");

        var versions = MinecraftLauncher.GetVersions();
        var loaderName = loader == "Forge" ? "Forge" : loader;
        var found = versions.Where(v => v.McVersion.Equals(mcVersion, StringComparison.OrdinalIgnoreCase) && LoaderMatchesPack(v.Loader, loaderName)).OrderByDescending(v => v.Id.Contains(loaderVersion, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
        dto.Ok = found != null;
        dto.VersionId = found?.Id ?? "";
        dto.Message = found != null
            ? $"{loader} {loaderVersion} installé pour Minecraft {mcVersion} : version « {found.Id} » prête (choisis-la dans Réglages → Minecraft)."
            : $"{loader} {loaderVersion} : installation terminée mais aucune version correspondante n'a été trouvée dans .minecraft\\versions.";
        dto.Mc = MinecraftVersionsInfo();
        dto.State = BuildState();
        AppPaths.Log("Loader : " + dto.Message);
        return dto;
    }

    // -----------------------------------------------------------------------
    // Migration de profil vers une autre version Minecraft / un autre loader
    // -----------------------------------------------------------------------

    private sealed class MigrationPlan
    {
        public GameConfig TempGame = null!;
        public List<(InstalledMod Mod, IModSource Src, CatalogMod CatMod, CatalogVersion Ver)> ToInstall = new();
        public List<MigrationModDto> Incompatible = new();
        public List<string> Local = new();
    }

    private async Task<MigrationPlan> BuildMigrationPlanAsync(GameConfig game, string dir, string targetMc, string targetLoader, string targetLaunchVersion, CancellationToken ct)
    {
        var plan = new MigrationPlan();
        var temp = game.Clone();
        temp.MinecraftVersion = targetMc;
        temp.MinecraftLoader = targetLoader;
        temp.MinecraftLaunchVersion = targetLaunchVersion;
        plan.TempGame = temp;
        var mods = InstalledStore.Load(dir);
        foreach (var m in mods)
        {
            if (m.Source.Equals("local", StringComparison.OrdinalIgnoreCase)) { plan.Local.Add(m.Name); continue; }
            var src = ModSources.Get(m.Source);
            if (src == null) { plan.Incompatible.Add(new MigrationModDto { Name = m.Name, Source = m.Source, ProjectId = m.EffectiveProjectId, Version = m.VersionNumber, Reason = "source inconnue" }); continue; }
            try
            {
                var fresh = new CatalogMod { SourceId = src.Id, Id = m.EffectiveProjectId, Name = m.Name };
                var versions = await src.GetVersionsAsync(temp, fresh, ct);
                var latest = versions.FirstOrDefault();
                if (latest == null)
                {
                    var compat = "aucune version pour Minecraft " + targetMc + " / " + targetLoader;
                    plan.Incompatible.Add(new MigrationModDto { Name = m.Name, Source = m.Source, ProjectId = m.EffectiveProjectId, Version = m.VersionNumber, Reason = compat });
                    continue;
                }
                var err = src.CompatibilityError(temp, fresh, latest);
                if (err != null) { plan.Incompatible.Add(new MigrationModDto { Name = m.Name, Source = m.Source, ProjectId = m.EffectiveProjectId, Version = m.VersionNumber, Reason = err }); continue; }
                plan.ToInstall.Add((m, src, fresh, latest));
            }
            catch (Exception ex)
            {
                plan.Incompatible.Add(new MigrationModDto { Name = m.Name, Source = m.Source, ProjectId = m.EffectiveProjectId, Version = m.VersionNumber, Reason = ex.Message });
            }
        }
        return plan;
    }

    private async Task<MigrationPreviewDto> MigrationPreviewAsync(string targetMc, string targetLoader, string targetLaunchVersion)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("La migration de profil est réservée à Minecraft.");
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil à migrer.");
        var dir = ProfileManager.Dir(g, pname);
        var plan = await BuildMigrationPlanAsync(g, dir, targetMc, LoaderNormalize(targetLoader), targetLaunchVersion, default);
        return new MigrationPreviewDto
        {
            SourceProfile = pname,
            TargetMc = targetMc,
            TargetLoader = LoaderNormalize(targetLoader),
            TargetLaunchVersion = targetLaunchVersion,
            Compatible = plan.ToInstall.Select(t => new MigrationModDto { Name = t.Mod.Name, Source = t.Mod.Source, ProjectId = t.Mod.EffectiveProjectId, Version = t.Ver.Version }).ToList(),
            Incompatible = plan.Incompatible,
            Local = plan.Local
        };
    }

    private async Task<MigrationCreateDto> MigrationCreateAsync(string sourceProfile, string targetMc, string targetLoader, string targetLaunchVersion, string newName)
    {
        var g = NeedGame();
        if (!g.IsMinecraft) throw new InvalidOperationException("La migration de profil est réservée à Minecraft.");
        if (!ProfileManager.List(g).Contains(sourceProfile)) throw new InvalidOperationException("Profil source introuvable.");
        var loader = LoaderNormalize(targetLoader);
        var name = AllocProfileName(g, SanitizeProfileName(newName.Length > 0 ? newName : sourceProfile + " " + targetMc));
        var srcDir = ProfileManager.Dir(g, sourceProfile);
        var dstDir = ProfileManager.Dir(g, name);
        ProfileManager.Duplicate(g, sourceProfile, name);
        // retire les mods du profil migre : ils seront reinstalles dans leur version cible
        var old = InstalledStore.Load(dstDir);
        foreach (var m in old) { try { ModManager.Uninstall(dstDir, m); } catch { } }
        InstalledStore.Save(dstDir, new List<InstalledMod>());
        if (File.Exists(Path.Combine(dstDir, "kiwihub-profile.json"))) File.Delete(Path.Combine(dstDir, "kiwihub-profile.json"));
        var plan = await BuildMigrationPlanAsync(g, srcDir, targetMc, loader, targetLaunchVersion, default);
        var errors = new List<string>();
        int installed = 0;
        foreach (var (mod, src, catMod, ver) in plan.ToInstall)
        {
            try
            {
                await ModManager.InstallAsync(plan.TempGame, dstDir, src, new List<CatalogMod> { catMod }, catMod, null, default, null, injectGameDir: false, knownPackageVersion: ver);
                installed++;
            }
            catch (Exception ex) { errors.Add($"{mod.Name} : {ex.Message}"); }
        }
        var meta = new ProfileMeta { LaunchVersion = targetLaunchVersion, McVersion = targetMc, Loader = loader, PackName = name, Source = "migration", ImportedAtUtc = DateTime.UtcNow };
        ProfileMeta.Save(dstDir, meta);
        g.LastProfile = name;
        SyncGameFromProfileMeta(g, dstDir);
        Save();
        var msg = $"Profil migré « {name} » : {installed} mod(s) installé(s) pour Minecraft {targetMc} ({loader})";
        if (plan.Incompatible.Count > 0) msg += $", {plan.Incompatible.Count} incompatible(s) à remplacer";
        if (plan.Local.Count > 0) msg += $", {plan.Local.Count} mod(s) local(aux) non migré(s)";
        msg += ".";
        AppPaths.Log("Migration : " + msg);
        return new MigrationCreateDto { Ok = errors.Count == 0, Message = msg, Profile = name, Installed = installed, Errors = errors, State = BuildState(), InstalledPayload = BuildInstalled() };
    }

    // -----------------------------------------------------------------------
    // Collections de mods
    // -----------------------------------------------------------------------

    private List<CollectionDto> CollectionsFor(GameConfig? g)
    {
        return _settings.Collections.Where(c => g == null || c.GameKey == g.Key)
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new CollectionDto { Name = c.Name, GameKey = c.GameKey, SourceId = c.SourceId, Items = c.Items, CreatedAtUtc = c.CreatedAtUtc }).ToList();
    }

    private List<CollectionDto> CollectionSave(string name, string sourceId, List<(string SourceId, string ModId, string Name)> items)
    {
        var g = NeedGame();
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new InvalidOperationException("Donne un nom à la collection.");
        if (name.Length > 60) name = name[..60];
        if (items.Count == 0) throw new InvalidOperationException("Aucun mod sélectionné.");
        var existing = _settings.Collections.FirstOrDefault(c => c.GameKey == g.Key && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null) _settings.Collections.Remove(existing);
        _settings.Collections.Add(new ModCollection { Name = name, GameKey = g.Key, SourceId = sourceId, Items = items.Select(i => new CollectionItem { SourceId = i.SourceId, ModId = i.ModId, Name = i.Name }).ToList(), CreatedAtUtc = DateTime.UtcNow });
        Save();
        AppPaths.Log($"Collection « {name} » enregistrée ({items.Count} mod(s)) pour {g.Key}");
        return CollectionsFor(g);
    }

    private async Task<InstallResultDto> CollectionApplyAsync(string name)
    {
        var g = NeedGame();
        var col = _settings.Collections.FirstOrDefault(c => c.GameKey == g.Key && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("Collection introuvable.");
        var installed = new List<string>();
        var errors = new List<string>();
        foreach (var grp in col.Items.GroupBy(i => i.SourceId, StringComparer.OrdinalIgnoreCase))
            foreach (var item in grp)
            {
                try
                {
                    var res = await InstallAsync(g, grp.Key, new List<string> { item.ModId });
                    installed.AddRange(res.Installed);
                    errors.AddRange(res.Errors);
                }
                catch (Exception ex) { errors.Add($"{item.Name} : {ex.Message}"); }
            }
        return new InstallResultDto { Installed = installed, Errors = errors, State = BuildState() };
    }

    private List<CollectionDto> CollectionDelete(string name)
    {
        var g = ActiveGame();
        _settings.Collections.RemoveAll(c => (g == null || c.GameKey == g.Key) && c.Name.Equals((name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        Save();
        return CollectionsFor(g);
    }

    // -----------------------------------------------------------------------
    // Recherche universelle (Modrinth + catalogues Thunderstore des jeux configures + mods installes)
    // -----------------------------------------------------------------------

    private static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var c in norm)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private async Task<GlobalSearchDto> GlobalSearchAsync(string query)
    {
        var q = (query ?? "").Trim();
        var dto = new GlobalSearchDto { Query = q };
        if (q.Length < 2) return dto;
        var active = ActiveGame();
        // Modrinth (recherche globale)
        try
        {
            var mcGame = active != null && active.IsMinecraft ? active : _settings.Games.FirstOrDefault(g => g.IsMinecraft);
            var facets = new List<string[]> { new[] { "project_type:mod" } };
            if (mcGame != null)
            {
                var loader = (mcGame.MinecraftLoader ?? "").ToLowerInvariant();
                if (loader is "forge" or "neoforge" or "fabric" or "quilt") facets.Add(new[] { "categories:" + loader });
                var ver = (mcGame.MinecraftVersion ?? "").Trim();
                if (ver.Length > 0) facets.Add(new[] { "versions:" + ver });
            }
            var url = "https://api.modrinth.com/v2/search?query=" + Uri.EscapeDataString(q) + "&facets=" + Uri.EscapeDataString(JsonSerializer.Serialize(facets)) + "&limit=8&index=downloads";
            using var doc = await HttpDownloader.GetJsonAsync(url);
            var group = new GlobalSearchGroupDto { Label = "Modrinth" + (mcGame != null && mcGame.MinecraftVersion.Length > 0 ? $" ({mcGame.MinecraftLoader} {mcGame.MinecraftVersion})" : "") };
            if (doc.RootElement.TryGetProperty("hits", out var hits) && hits.ValueKind == JsonValueKind.Array)
            {
                foreach (var h in hits.EnumerateArray())
                {
                    var id = JStr(h, "project_id");
                    if (id.Length == 0) continue;
                    group.Items.Add(new GlobalSearchItemDto
                    {
                        Kind = "catalog", SourceId = "modrinth", SourceName = "Modrinth", Id = id, Name = JStr(h, "title"), Author = JStr(h, "author"),
                        Summary = JStr(h, "description"), IconUrl = JStr(h, "icon_url"), GameKey = mcGame?.Key, GameName = mcGame?.Name ?? "Minecraft"
                    });
                }
            }
            if (group.Items.Count > 0) dto.Groups.Add(group);
        }
        catch (Exception ex) { dto.Errors.Add("Modrinth : " + ex.Message); }
        // CurseForge : recherche serveur, sans bloquer les autres sources
        var mcSearchGame = active != null && active.IsMinecraft ? active : _settings.Games.FirstOrDefault(g => g.IsMinecraft);
        if (mcSearchGame != null)
        {
            if (!CurseForgeSource.HasApiKey)
                dto.Errors.Add("CurseForge : cle API absente (Reglages).");
            else
            {
                try
                {
                    var cfReq = new CatalogSearchRequest { Query = q, PageSize = 8, Sort = "downloads" };
                    if (!string.IsNullOrWhiteSpace(mcSearchGame.MinecraftLoader)) cfReq.Loaders.Add(mcSearchGame.MinecraftLoader.Trim().ToLowerInvariant());
                    if (!string.IsNullOrWhiteSpace(mcSearchGame.ModrinthProjectType)) cfReq.ContentTypes.Add(mcSearchGame.ModrinthProjectType.Trim().ToLowerInvariant());
                    var cfRes = await ModSources.CurseForge.SearchAsync(mcSearchGame, cfReq);
                    var group = new GlobalSearchGroupDto { Label = "CurseForge" + (!string.IsNullOrWhiteSpace(mcSearchGame.MinecraftVersion) ? $" ({mcSearchGame.MinecraftLoader} {mcSearchGame.MinecraftVersion})" : "") };
                    foreach (var m in cfRes.Mods.Take(8))
                        group.Items.Add(new GlobalSearchItemDto { Kind = "catalog", SourceId = "curseforge", SourceName = "CurseForge", Id = m.Id, Name = m.Name, Author = m.Author, Summary = m.Summary, IconUrl = m.IconUrl, GameKey = mcSearchGame.Key, GameName = mcSearchGame.Name });
                    if (group.Items.Count > 0) dto.Groups.Add(group);
                }
                catch (Exception ex) { dto.Errors.Add("CurseForge : " + ex.Message); }
            }
        }
        // Nexus Mods : recherche serveur sur le jeu actif (ou premier jeu avec domaine Nexus)
        var nxSearchGame = active != null && !string.IsNullOrWhiteSpace(active.NexusGameDomain) ? active : _settings.Games.FirstOrDefault(g => !string.IsNullOrWhiteSpace(g.NexusGameDomain));
        if (nxSearchGame != null)
        {
            if (!NexusKeyStore.HasKey)
                dto.Errors.Add("Nexus Mods : cle API absente (Reglages).");
            else
            {
                try
                {
                    var nxRes = await ModSources.Nexus.SearchAsync(nxSearchGame, new CatalogSearchRequest { Query = q, PageSize = 8, Sort = "downloads" });
                    var group = new GlobalSearchGroupDto { Label = "Nexus Mods (" + nxSearchGame.Name + ")" };
                    foreach (var m in nxRes.Mods.Take(8))
                        group.Items.Add(new GlobalSearchItemDto { Kind = "catalog", SourceId = "nexus", SourceName = "Nexus Mods", Id = m.Id, Name = m.Name, Author = m.Author, Summary = m.Summary, IconUrl = m.IconUrl, GameKey = nxSearchGame.Key, GameName = nxSearchGame.Name });
                    if (group.Items.Count > 0) dto.Groups.Add(group);
                }
                catch (Exception ex) { dto.Errors.Add("Nexus Mods : " + ex.Message); }
            }
        }
        // Thunderstore : catalogues (cache) des jeux configures
        foreach (var g in _settings.Games.Where(x => !x.IsMinecraft && !string.IsNullOrWhiteSpace(x.Community)))
        {
            try
            {
                var res = await ModSources.Thunderstore.GetCatalogAsync(g, false);
                var group = new GlobalSearchGroupDto { Label = "Thunderstore — " + g.Name };
                var needle = Fold(q);
                foreach (var m in res.Mods)
                {
                    if (!Fold(m.Name + " " + m.Author + " " + m.Summary).Contains(needle)) continue;
                    group.Items.Add(new GlobalSearchItemDto { Kind = "catalog", SourceId = "thunderstore", SourceName = "Thunderstore", Id = m.Id, Name = m.Name, Author = m.Author, Summary = m.Summary, IconUrl = m.IconUrl, GameKey = g.Key, GameName = g.Name });
                    if (group.Items.Count >= 8) break;
                }
                if (group.Items.Count > 0) dto.Groups.Add(group);
            }
            catch (Exception ex) { dto.Errors.Add(g.Name + " : " + ex.Message); }
        }
        // Mods installes du profil actif
        if (active != null)
        {
            var dir = ActiveProfileDir(active);
            if (dir != null && Directory.Exists(dir))
            {
                var group = new GlobalSearchGroupDto { Label = "Mods installés — " + active.Name };
                var needle = Fold(q);
                foreach (var m in InstalledStore.Load(dir))
                {
                    if (!Fold(m.Name + " " + m.EffectiveProjectId + " " + m.VersionNumber).Contains(needle)) continue;
                    group.Items.Add(new GlobalSearchItemDto { Kind = "installed", SourceId = m.Source, SourceName = ModSources.DisplayName(m.Source), Id = m.EffectiveProjectId, Name = m.Name, Author = m.VersionNumber, Summary = "Installé dans le profil actif", GameKey = active.Key, GameName = active.Name });
                    if (group.Items.Count >= 8) break;
                }
                if (group.Items.Count > 0) dto.Groups.Add(group);
            }
        }
        return dto;
    }

    // -----------------------------------------------------------------------
    // Profils externes : TMM, r2modman, Gale, Prism/MultiMC, CurseForge
    // -----------------------------------------------------------------------

    private static string Compact(string s) => new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string? MatchGameForFolder(string folderName, List<GameConfig> games, bool minecraft)
    {
        var c = Compact(folderName);
        if (c.Length < 3) return null;
        foreach (var g in games.Where(x => x.IsMinecraft == minecraft))
        {
            if (Compact(g.Name) == c || (g.Community.Length > 0 && Compact(g.Community) == c)) return g.Key;
            var exe = Path.GetFileNameWithoutExtension(g.Exe ?? "");
            if (exe.Length >= 3 && Compact(exe) == c) return g.Key;
        }
        return null;
    }

    private static int CountModsQuick(string dir, bool minecraft)
    {
        try
        {
            if (minecraft)
            {
                var m = Path.Combine(dir, "mods");
                return Directory.Exists(m) ? Directory.GetFiles(m, "*.jar", SearchOption.TopDirectoryOnly).Length : 0;
            }
            var plugins = Path.Combine(dir, "BepInEx", "plugins");
            var mods = Path.Combine(dir, "Mods");
            int n = 0;
            if (Directory.Exists(plugins)) n += Directory.GetDirectories(plugins).Length + Directory.GetFiles(plugins, "*.dll", SearchOption.TopDirectoryOnly).Length;
            if (Directory.Exists(mods)) n += Directory.GetDirectories(mods).Length + Directory.GetFiles(mods, "*.dll", SearchOption.TopDirectoryOnly).Length;
            return n;
        }
        catch { return 0; }
    }

    private List<ExternalProfileDto> ScanExternalProfiles()
    {
        var result = new List<ExternalProfileDto>();
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var games = _settings.Games.ToList();
        void AddProfile(string source, string label, string profileDir, string name, string gameGuess, bool isMc)
        {
            try
            {
                if (!Directory.Exists(profileDir)) return;
                var key = MatchGameForFolder(gameGuess, games, isMc);
                var g = key == null ? null : games.FirstOrDefault(x => x.Key == key);
                result.Add(new ExternalProfileDto { Path = profileDir, Source = source, SourceLabel = label, Name = name, GameGuess = gameGuess, MatchedGameKey = key, MatchedGameName = g?.Name ?? "", IsMinecraft = isMc, ModCount = CountModsQuick(profileDir, isMc) });
            }
            catch { }
        }
        void ScanThunderstoreTree(string root, string source, string label)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                foreach (var gameDir in Directory.GetDirectories(root))
                {
                    var pRoot = Path.Combine(gameDir, "profiles");
                    if (!Directory.Exists(pRoot)) continue;
                    foreach (var prof in Directory.GetDirectories(pRoot))
                        AddProfile(source, label, prof, Path.GetFileName(prof), Path.GetFileName(gameDir), false);
                }
            }
            catch { }
        }
        ScanThunderstoreTree(Path.Combine(appData, "Thunderstore Mod Manager", "DataFolder"), "tmm", "Thunderstore Mod Manager");
        ScanThunderstoreTree(Path.Combine(appData, "r2modmanPlus-local"), "r2modman", "r2modman");
        // Gale : structure avec mods.yml / installed.json sous %APPDATA%\com.GaleModManager ou GaleModManager
        foreach (var galeRoot in new[] { Path.Combine(appData, "com.GaleModManager"), Path.Combine(appData, "GaleModManager"), Path.Combine(appData, "Gale") })
        {
            try
            {
                if (!Directory.Exists(galeRoot)) continue;
                foreach (var dir in Directory.GetDirectories(galeRoot, "*", SearchOption.AllDirectories).Take(400))
                {
                    if (File.Exists(Path.Combine(dir, "mods.yml")) || (Directory.Exists(Path.Combine(dir, "BepInEx", "plugins")) && !dir.Contains("profiles", StringComparison.OrdinalIgnoreCase) == false))
                        AddProfile("gale", "Gale", dir, Path.GetFileName(dir), Path.GetFileName(Path.GetDirectoryName(dir) ?? "Gale"), false);
                }
            }
            catch { }
        }
        // Prism / MultiMC
        foreach (var (baseDir, src, label) in new[] { (Path.Combine(appData, "PrismLauncher", "instances"), "prism", "Prism Launcher"), (Path.Combine(appData, "MultiMC", "instances"), "prism", "MultiMC") })
        {
            try
            {
                if (!Directory.Exists(baseDir)) continue;
                foreach (var inst in Directory.GetDirectories(baseDir))
                {
                    if (!File.Exists(Path.Combine(inst, "mmc-pack.json"))) continue;
                    var mcSub = Directory.Exists(Path.Combine(inst, "minecraft")) ? "minecraft" : (Directory.Exists(Path.Combine(inst, ".minecraft")) ? ".minecraft" : "");
                    AddProfile(src, label, inst, Path.GetFileName(inst), Path.GetFileName(inst), true);
                }
            }
            catch { }
        }
        // CurseForge
        try
        {
            var cfRoot = Path.Combine(userProfile, "curseforge", "minecraft", "Instances");
            if (Directory.Exists(cfRoot))
                foreach (var inst in Directory.GetDirectories(cfRoot))
                    if (File.Exists(Path.Combine(inst, "minecraftinstance.json"))) AddProfile("curseforge", "CurseForge", inst, Path.GetFileName(inst), Path.GetFileName(inst), true);
        }
        catch { }
        return result.OrderBy(p => p.SourceLabel).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<PackImportResultDto> ImportExternalProfileAsync(string path, string? gameKey)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) throw new InvalidOperationException("Dossier de profil introuvable.");
        var ext = ScanExternalProfiles().FirstOrDefault(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (ext != null && ext.IsMinecraft)
        {
            var target = !string.IsNullOrWhiteSpace(gameKey) ? _settings.Games.FirstOrDefault(g => g.Key == gameKey) : null;
            if (target != null) { _settings.LastGameKey = target.Key; Save(); }
            return await ImportInstanceAsync(path);
        }
        // Thunderstore (TMM / r2modman / Gale) : copie du profil + import mods.yml
        string key = gameKey ?? ext?.MatchedGameKey ?? "";
        var g = _settings.Games.FirstOrDefault(x => x.Key == key);
        if (g == null) throw new InvalidOperationException("Jeu cible introuvable : ajoute d'abord le jeu dans KiwiHub (Catalogue de jeux) puis réessaie.");
        _settings.LastGameKey = g.Key;
        var pname = AllocProfileName(g, SanitizeProfileName(Path.GetFileName(path)));
        var dst = ProfileManager.Dir(g, pname);
        Directory.CreateDirectory(dst);
        int files = 0;
        foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(path, f);
            if (rel.StartsWith("logs", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("crash-reports", StringComparison.OrdinalIgnoreCase)) continue;
            var t = JavaRuntimes.SafeTarget(dst, rel);
            if (t == null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(t)!);
            try { File.Copy(f, t, true); files++; } catch { }
        }
        var mods = InstalledStore.Load(dst);
        g.LastProfile = pname;
        Save();
        var msg = $"Profil « {pname} » importé depuis {ext?.SourceLabel ?? "externe"} pour {g.Name} : {files} fichier(s), {mods.Count} mod(s).";
        AppPaths.Log(msg);
        return new PackImportResultDto { Ok = true, Message = msg, Profile = pname, PackName = pname, Mods = mods.Count, State = BuildState(), Installed = BuildInstalled() };
    }

    // -----------------------------------------------------------------------
    // Comparateur / fusion de profils
    // -----------------------------------------------------------------------

    private ProfileCompareDto ProfileCompare(string a, string b)
    {
        var g = NeedGame();
        var list = ProfileManager.List(g);
        if (!list.Contains(a) || !list.Contains(b)) throw new InvalidOperationException("Profil introuvable.");
        var modsA = InstalledStore.Load(ProfileManager.Dir(g, a));
        var modsB = InstalledStore.Load(ProfileManager.Dir(g, b));
        string K(InstalledMod m) => m.Source.ToLowerInvariant() + "|" + m.EffectiveProjectId.ToLowerInvariant();
        var mapA = modsA.GroupBy(K).ToDictionary(x => x.Key, x => x.First());
        var mapB = modsB.GroupBy(K).ToDictionary(x => x.Key, x => x.First());
        var dto = new ProfileCompareDto { ProfileA = a, ProfileB = b };
        foreach (var (k, ma) in mapA)
        {
            if (!mapB.TryGetValue(k, out var mb)) dto.OnlyA.Add(new ProfileDiffModDto { Name = ma.Name, Source = ma.Source, ProjectId = ma.EffectiveProjectId, Version = ma.VersionNumber });
            else if (!ma.VersionNumber.Equals(mb.VersionNumber, StringComparison.OrdinalIgnoreCase)) { dto.VersionDiff.Add(new ProfileDiffModDto { Name = ma.Name, Source = ma.Source, ProjectId = ma.EffectiveProjectId, Version = ma.VersionNumber, OtherVersion = mb.VersionNumber }); dto.Common++; }
            else dto.Common++;
        }
        foreach (var (k, mb) in mapB) if (!mapA.ContainsKey(k)) dto.OnlyB.Add(new ProfileDiffModDto { Name = mb.Name, Source = mb.Source, ProjectId = mb.EffectiveProjectId, Version = mb.VersionNumber });
        dto.VersionDiff = dto.VersionDiff.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return dto;
    }

    private async Task<ProfileMergeDto> ProfileMergeAsync(string from, string to)
    {
        var g = NeedGame();
        var diff = ProfileCompare(to, from); // A = cible (reference), B = source a aligner
        var dirB = ProfileManager.Dir(g, from);
        var msgs = new List<string>();
        var errs = new List<string>();
        async Task<string?> FindVersionAsync(string sourceId, string projectId, string version)
        {
            var src = ModSources.Get(sourceId);
            if (src == null) return "source inconnue";
            try
            {
                var catMod = CatalogModFor(g, src, projectId) ?? await src.GetModAsync(g, projectId);
                if (catMod == null) return "mod introuvable dans le catalogue";
                if (catMod.Versions.Count == 0) await src.GetVersionsAsync(g, catMod);
                var ver = catMod.Versions.FirstOrDefault(v => v.Version.Equals(version, StringComparison.OrdinalIgnoreCase));
                if (ver == null) return "version " + version + " introuvable";
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
        // 1) mods en trop dans B -> desinstaller (corbeille)
        foreach (var d in diff.OnlyB)
        {
            var mods = InstalledStore.Load(dirB);
            var mod = mods.FirstOrDefault(m => m.Source.Equals(d.Source, StringComparison.OrdinalIgnoreCase) && m.EffectiveProjectId.Equals(d.ProjectId, StringComparison.OrdinalIgnoreCase));
            if (mod == null) continue;
            TrashStore.AddMod(g, from, dirB, mod);
            ModManager.Uninstall(dirB, mod);
            msgs.Add($"Retiré de « {from} » : {d.Name} {d.Version}");
        }
        // 2) mods manquants dans B -> installer, 3) versions differentes -> installer la version de A
        var toInstall = diff.OnlyA.Select(d => (d, d.Version)).Concat(diff.VersionDiff.Select(d => (d, d.Version))).ToList();
        foreach (var (d, version) in toInstall)
        {
            try
            {
                if (d.Source.Equals("local", StringComparison.OrdinalIgnoreCase)) { errs.Add($"{d.Name} : mod local non copié automatiquement"); continue; }
                var err = await FindVersionAsync(d.Source, d.ProjectId, version);
                if (err != null) { errs.Add($"{d.Name} : {err}"); continue; }
                var src = ModSources.Get(d.Source)!;
                var catMod = CatalogModFor(g, src, d.ProjectId) ?? await src.GetModAsync(g, d.ProjectId);
                if (catMod == null) { errs.Add($"{d.Name} : introuvable"); continue; }
                var ver = catMod.Versions.FirstOrDefault(v => v.Version.Equals(version, StringComparison.OrdinalIgnoreCase));
                if (ver == null) { errs.Add($"{d.Name} : version {version} introuvable"); continue; }
                var compat = src.CompatibilityError(g, catMod, ver);
                if (compat != null) { errs.Add($"{d.Name} : {compat}"); continue; }
                var catalog = CatalogFor(g, src);
                if (catalog.Count == 0) catalog = new List<CatalogMod> { catMod };
                await ModManager.InstallAsync(g, dirB, src, catalog, catMod, null, default, null, injectGameDir: false, knownPackageVersion: ver);
                msgs.Add($"{(diff.OnlyA.Contains(d) ? "Ajouté" : "Version alignée")} dans « {from} » : {d.Name} {version}");
            }
            catch (Exception ex) { errs.Add($"{d.Name} : {ex.Message}"); }
        }
        if (msgs.Count == 0 && errs.Count == 0) msgs.Add("Les deux profils sont déjà identiques.");
        var cmp = ProfileCompare(to, from);
        return new ProfileMergeDto { Messages = msgs, Errors = errs, Compare = cmp, State = BuildState(), Installed = BuildInstalled() };
    }

    // -----------------------------------------------------------------------
    // Editeur de configuration (config\ ou BepInEx\config)
    // -----------------------------------------------------------------------

    private static readonly string[] ConfigExts = { ".toml", ".cfg", ".json", ".ini", ".yaml", ".yml", ".properties", ".txt", ".conf", ".txt5", ".json5", ".hocon" };

    private (string Root, string Label) ConfigRoot(GameConfig g, string dir)
    {
        if (g.IsMinecraft) return (Path.Combine(dir, "config"), "config\\ (Minecraft)");
        var bep = Loaders.For(g).CoreDir.Length > 0 || g.Loader.StartsWith("BepInEx", StringComparison.OrdinalIgnoreCase) || g.Loader is "BepInExIL2CPP" or "BepInExMono";
        var label = g.Loader is "MelonLoader" ? "MelonLoader\\UserData" : (g.IsMinecraft ? "config" : "BepInEx\\config");
        var rel = g.Loader is "MelonLoader" ? Path.Combine("MelonLoader", "UserData") : Path.Combine("BepInEx", "config");
        return (Path.Combine(dir, rel), label);
    }

    private ConfigListDto ConfigList()
    {
        var g = NeedGame();
        var pname = ActiveProfileName(g, true);
        var dto = new ConfigListDto();
        if (pname == null) { dto.Message = "Aucun profil sélectionné."; return dto; }
        var dir = ProfileManager.Dir(g, pname);
        var (root, label) = ConfigRoot(g, dir);
        dto.Root = root;
        dto.Label = label;
        if (!Directory.Exists(root)) { dto.Message = "Aucun dossier de configuration dans ce profil (" + label + ")."; return dto; }
        try
        {
            foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (!ConfigExts.Contains(ext)) continue;
                var fi = new FileInfo(f);
                if (fi.Length > 256 * 1024) continue;
                var rel = Path.GetRelativePath(root, f);
                dto.Files.Add(new ConfigFileDto { Rel = rel, Size = fi.Length, ModifiedUtc = fi.LastWriteTimeUtc, HasBackup = File.Exists(f + ".bak") });
            }
            dto.Files = dto.Files.OrderBy(f => f.Rel, StringComparer.OrdinalIgnoreCase).Take(500).ToList();
        }
        catch (Exception ex) { dto.Message = ex.Message; }
        return dto;
    }

    private static string? ConfigPath(ConfigListDto list, string rel)
    {
        if (!ConfigExts.Contains(Path.GetExtension(rel ?? "").ToLowerInvariant())) return null;
        return JavaRuntimes.SafeTarget(list.Root, rel);
    }

    private ConfigContentDto ConfigRead(string rel)
    {
        var g = NeedGame();
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
        var list = ConfigList();
        var path = ConfigPath(list, rel) ?? throw new InvalidOperationException("Fichier de configuration invalide ou non autorisé.");
        if (!File.Exists(path)) throw new InvalidOperationException("Fichier introuvable.");
        return new ConfigContentDto { Rel = rel, Text = File.ReadAllText(path), HasBackup = File.Exists(path + ".bak") };
    }

    private ConfigContentDto ConfigSave(string rel, string text)
    {
        var g = NeedGame();
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
        var list = ConfigList();
        var path = ConfigPath(list, rel) ?? throw new InvalidOperationException("Fichier de configuration invalide ou non autorisé.");
        if (text.Length > 512 * 1024) throw new InvalidOperationException("Configuration trop volumineuse (512 Ko max).");
        if (File.Exists(path)) File.Copy(path, path + ".bak", true);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine), new UTF8Encoding(false));
        AppPaths.Log($"Config modifiée : {rel} ({Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path)))})");
        return new ConfigContentDto { Rel = rel, Text = text, HasBackup = File.Exists(path + ".bak"), Message = "Enregistré (sauvegarde .bak créée)." };
    }

    private ConfigContentDto ConfigRestore(string rel)
    {
        var g = NeedGame();
        var pname = ActiveProfileName(g, true) ?? throw new InvalidOperationException("Aucun profil sélectionné.");
        var list = ConfigList();
        var path = ConfigPath(list, rel) ?? throw new InvalidOperationException("Fichier de configuration invalide ou non autorisé.");
        if (!File.Exists(path + ".bak")) throw new InvalidOperationException("Aucune sauvegarde .bak pour ce fichier.");
        File.Copy(path + ".bak", path, true);
        return new ConfigContentDto { Rel = rel, Text = File.ReadAllText(path), HasBackup = true, Message = "Version précédente (.bak) restaurée." };
    }

    // -----------------------------------------------------------------------
    // Resource packs / shader packs (Minecraft)
    // -----------------------------------------------------------------------

    private PacksListDto PacksList()
    {
        var g = NeedGame();
        var dto = new PacksListDto();
        var dir = ActiveProfileDir(g);
        if (dir == null || !g.IsMinecraft) return dto;
        dto.ResourceDir = Path.Combine(dir, "resourcepacks");
        dto.ShaderDir = Path.Combine(dir, "shaderpacks");
        void Fill(string d, List<PackFileDto> list)
        {
            if (!Directory.Exists(d)) return;
            foreach (var f in Directory.GetFiles(d, "*.zip", SearchOption.TopDirectoryOnly).Select(f => new FileInfo(f)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                list.Add(new PackFileDto { Name = f.Name, Size = f.Length });
            foreach (var sub in Directory.GetDirectories(d).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                list.Add(new PackFileDto { Name = Path.GetFileName(sub), Size = 0, IsDir = true });
        }
        Fill(dto.ResourceDir, dto.Resourcepacks);
        Fill(dto.ShaderDir, dto.Shaderpacks);
        return dto;
    }

    private string PackFolder(string kind)
    {
        var g = NeedGame();
        var dir = EnsureProfileDir(g);
        if (!g.IsMinecraft) throw new InvalidOperationException("Fonction réservée à Minecraft.");
        return Path.Combine(dir, kind == "shader" ? "shaderpacks" : "resourcepacks");
    }

    private PacksListDto PackImport(string kind)
    {
        var picked = _host.PickModFile();
        if (string.IsNullOrWhiteSpace(picked)) return PacksList();
        if (!File.Exists(picked)) throw new InvalidOperationException("Fichier introuvable.");
        var ext = Path.GetExtension(picked).ToLowerInvariant();
        if (ext != ".zip") throw new InvalidOperationException("Format attendu : un fichier .zip (resource pack ou shader pack).");
        var folder = PackFolder(kind);
        Directory.CreateDirectory(folder);
        var dest = JavaRuntimes.SafeTarget(folder, HttpDownloader.SafeFileName(Path.GetFileName(picked))) ?? throw new InvalidOperationException("Nom de fichier invalide.");
        if (new FileInfo(picked).Length > 512L * 1024 * 1024) throw new InvalidOperationException("Fichier trop volumineux (512 Mo max).");
        File.Copy(picked, dest, true);
        AppPaths.Log("Pack importé (" + kind + ") : " + Path.GetFileName(dest));
        return PacksList();
    }

    private PacksListDto PackDelete(string kind, string name)
    {
        var folder = PackFolder(kind);
        var target = JavaRuntimes.SafeTarget(folder, HttpDownloader.SafeFileName(name ?? "")) ?? throw new InvalidOperationException("Nom invalide.");
        if (File.Exists(target)) File.Delete(target);
        else if (Directory.Exists(target)) Directory.Delete(target, true);
        AppPaths.Log("Pack supprimé (" + kind + ") : " + name);
        return PacksList();
    }

    // -----------------------------------------------------------------------
    // Pre-telechargement hors-ligne
    // -----------------------------------------------------------------------

    private async Task<PredownloadResultDto> PredownloadAsync(string sourceId, List<string> modIds)
    {
        var g = NeedGame();
        var source = ModSources.Get(sourceId) ?? throw new InvalidOperationException("Source de mods inconnue.");
        var catalog = CatalogFor(g, source);
        if (catalog.Count == 0 && source.Id == "thunderstore")
        {
            var res = await source.GetCatalogAsync(g, false);
            catalog = res.Mods;
            lock (_sync) { _catalogGameKey = g.Key; _catalogSourceId = source.Id; _catalogResult = res; }
        }
        var dto = new PredownloadResultDto();
        var plan = new List<(CatalogMod Mod, CatalogVersion Ver)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        async Task VisitAsync(CatalogMod mod, CatalogVersion? known)
        {
            if (visited.Contains(mod.Id) || !visiting.Add(mod.Id)) return;
            var ver = known ?? mod.Latest;
            if (ver == null) { var versions = await source.GetVersionsAsync(g, mod); ver = versions.FirstOrDefault(); }
            if (ver != null)
                foreach (var dep in ver.Dependencies)
                {
                    var depId = source.ResolveDependencyId(catalog, dep);
                    if (string.IsNullOrWhiteSpace(depId) || depId.Equals(mod.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    var depMod = catalog.FirstOrDefault(m => m.Id.Equals(depId, StringComparison.OrdinalIgnoreCase)) ?? await source.GetModAsync(g, depId);
                    if (depMod != null) await VisitAsync(depMod, null);
                }
            visiting.Remove(mod.Id);
            if (ver != null && visited.Add(mod.Id)) plan.Add((mod, ver));
        }
        foreach (var id in modIds)
        {
            var m = catalog.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? await source.GetModAsync(g, id);
            if (m == null) { dto.Errors.Add(id + " : introuvable"); continue; }
            await VisitAsync(m, null);
        }
        int idx = 0;
        foreach (var (mod, ver) in plan)
        {
            idx++;
            try
            {
                var compat = source.CompatibilityError(g, mod, ver);
                if (compat != null) { dto.Errors.Add($"{mod.Name} : {compat}"); continue; }
                var fileName = string.IsNullOrWhiteSpace(ver.FileName) ? $"{mod.Id}-{ver.Version}.bin" : ver.FileName;
                if (ver.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || source.Id.Equals("curseforge", StringComparison.OrdinalIgnoreCase))
                {
                    // toutes les sources passent par leur DownloadAsync (allowlists, hash strict, exception Thunderstore)
                    Event("installProgress", new InstallProgressDto { Active = true, Title = "Téléchargement hors-ligne", Mod = mod.Name, Step = $"{idx}/{plan.Count} : {fileName}", Percent = plan.Count > 0 ? idx * 100.0 / plan.Count : 0 });
                    var pth = await source.DownloadAsync(ver, fileName, ver.FileSize);
                    dto.Bytes += new FileInfo(pth).Length;
                    dto.Files++;
                }
                else dto.Errors.Add($"{mod.Name} : pas de téléchargement direct (repli manuel)");
            }
            catch (Exception ex) { dto.Errors.Add($"{mod.Name} : {ex.Message}"); }
        }
        dto.Message = $"{dto.Files} fichier(s) prêt(s) hors-ligne ({dto.Bytes / 1024 / 1024.0:0.0} Mo) dans le cache KiwiHub.";
        Event("installProgress", new InstallProgressDto { Active = false });
        return dto;
    }

    // -----------------------------------------------------------------------
    // Sauvegardes Minecraft (Quick Play) + raccourci Bureau
    // -----------------------------------------------------------------------

    private List<McWorldDto> McWorlds()
    {
        var g = ActiveGame();
        var list = new List<McWorldDto>();
        if (g == null || !g.IsMinecraft) return list;
        var dir = ActiveProfileDir(g);
        if (dir == null) return list;
        try
        {
            var saves = Path.Combine(dir, "saves");
            if (!Directory.Exists(saves)) return list;
            foreach (var d in new DirectoryInfo(saves).GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc).Take(15))
                list.Add(new McWorldDto { Folder = d.Name, Name = d.Name, ModifiedUtc = d.LastWriteTimeUtc });
        }
        catch { }
        return list;
    }

    private static bool SupportsQuickPlay(string mcVersion)
    {
        var parts = (mcVersion ?? "").Split('.');
        if (parts.Length < 2) return false;
        if (parts[0] != "1") return true;
        return int.TryParse(parts[1], out var minor) && minor >= 20;
    }

    private SimpleResultDto CreatePlayShortcut(string profile)
    {
        var g = NeedGame();
        var list = ProfileManager.List(g);
        var p = !string.IsNullOrWhiteSpace(profile) && list.Contains(profile) ? profile : (ActiveProfileName(g, false) ?? "");
        if (p.Length == 0) throw new InvalidOperationException("Crée ou choisis un profil d'abord.");
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de l'exécutable introuvable.");
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (desktop.Length == 0 || !Directory.Exists(desktop)) throw new InvalidOperationException("Dossier Bureau introuvable.");
        var safe = SanitizeProfileName($"{g.Name} - {p}");
        var lnk = Path.Combine(desktop, "KiwiHub - " + safe + ".lnk");
        var args = $"--launch={g.Key}/{p}";
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell indisponible.");
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = exe;
            sc.Arguments = args;
            sc.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
            sc.IconLocation = exe + ",0";
            sc.Description = $"Lancer {g.Name} avec le profil {p} (KiwiHub)";
            sc.Save();
            AppPaths.Log("Raccourci Bureau créé : " + lnk);
            return new SimpleResultDto { Ok = true, Message = lnk };
        }
        catch (Exception ex)
        {
            AppPaths.Log("Raccourci .lnk impossible : " + ex.Message);
            var cmd = Path.Combine(desktop, "KiwiHub - " + safe + ".cmd");
            File.WriteAllText(cmd, $"@echo off\r\nstart \"\" \"{exe}\" \"{args}\"\r\n", new UTF8Encoding(false));
            return new SimpleResultDto { Ok = true, Message = cmd };
        }
    }

    /// <summary>Lancement direct sans interface (--launch=jeu/profil) : selectionne le jeu et le profil, lance, journalise.</summary>
    public static int HeadlessLaunch(AppSettings settings, string spec)
    {
        try
        {
            var parts = (spec ?? "").Split('/', 2);
            var key = parts[0].Trim();
            var g = settings.Games.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                    ?? settings.Games.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Jeu introuvable : " + key);
            var pname = parts.Length > 1 && parts[1].Trim().Length > 0 ? parts[1].Trim() : (g.LastProfile ?? "");
            if (pname.Length == 0 || !ProfileManager.List(g).Contains(pname))
                pname = ProfileManager.List(g).FirstOrDefault() ?? throw new InvalidOperationException("Aucun profil pour « " + g.Name + " ».");
            g.LastProfile = pname;
            var dir = ProfileManager.Dir(g, pname);
            var meta = ProfileMeta.Load(dir);
            if (meta != null && !meta.IsEmpty)
            {
                if (!string.IsNullOrWhiteSpace(meta.LaunchVersion)) g.MinecraftLaunchVersion = meta.LaunchVersion.Trim();
                if (!string.IsNullOrWhiteSpace(meta.McVersion)) g.MinecraftVersion = meta.McVersion.Trim();
                if (!string.IsNullOrWhiteSpace(meta.Loader)) g.MinecraftLoader = meta.Loader.Trim();
            }
            settings.LastGameKey = g.Key;
            try { SettingsStore.Save(settings); } catch { }
            if (g.IsMinecraft)
            {
                if (settings.WorldBackups && Directory.Exists(Path.Combine(dir, "saves")))
                {
                    try
                    {
                        var wb = WorldBackups.BackupWorlds(g.Key, pname, dir, settings.WorldBackupKeep, settings.WorldBackupMaxMb, onlyModified: true);
                        AppPaths.Log($"Sauvegarde mondes (--launch {pname}) : {wb.Created} créée(s), {wb.Skipped} ignorée(s)");
                    }
                    catch (Exception ex) { AppPaths.Log("Sauvegarde mondes (--launch) : " + ex.Message); }
                }
                var plan = MinecraftLauncher.Launch(g, dir, false, out _);
                AppPaths.Log($"Lancement direct --launch {g.Key}/{pname} : {plan.VersionId} (Java {plan.JavaMajor})");
            }
            else
            {
                Launcher.Launch(g, dir, false);
                AppPaths.Log($"Lancement direct --launch {g.Key}/{pname} : {g.Exe}");
            }
            return 0;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lancement direct impossible : " + ex.Message);
            return 1;
        }
    }
}
