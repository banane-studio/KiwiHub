using System.Diagnostics;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// DTOs : loaders Unity par profil (BepInEx 5 Mono, BepInEx 6 IL2CPP, MelonLoader)
// ---------------------------------------------------------------------------

public sealed class UnityLoaderStatusDto
{
    public bool Applicable { get; set; }
    public string GameKey { get; set; } = "";
    public string Profile { get; set; } = "";
    public string LoaderId { get; set; } = "";
    public string LoaderName { get; set; } = "";
    public string DetectedLoader { get; set; } = "";
    public string InstalledVersion { get; set; } = "";
    public string Status { get; set; } = "unsupported"; // ok | update | missing | incomplete | mismatch | unsupported
    public string Message { get; set; } = "";
    public string PackageId { get; set; } = "";
    public bool CanRepair { get; set; }
    public List<string> MissingFiles { get; set; } = new();
    public List<string> DoorstopMissing { get; set; } = new();
}

public sealed class UnityLoaderVersionsDto
{
    public string LoaderId { get; set; } = "";
    public string PackageId { get; set; } = "";
    public string InstalledVersion { get; set; } = "";
    public string LatestVersion { get; set; } = "";
    public bool UpdateAvailable { get; set; }
    public List<string> Versions { get; set; } = new();
    public string Error { get; set; } = "";
}

public sealed class UnityLoaderActionDto
{
    public bool Ok { get; set; }
    public string Action { get; set; } = "";
    public string Version { get; set; } = "";
    public string Message { get; set; } = "";
    public List<string> Errors { get; set; } = new();
    public UnityLoaderStatusDto Status { get; set; } = new();
    public AppStateDto State { get; set; } = new();
    public InstalledPayloadDto InstalledPayload { get; set; } = new();
}

// ---------------------------------------------------------------------------
// Detection / reparation / mise a jour des loaders Unity
// ---------------------------------------------------------------------------

public static class UnityLoaders
{
    public static string LoaderPackageId(string loaderId) => loaderId switch
    {
        "BepInExIL2CPP" => "BepInEx-BepInExPack_IL2CPP",
        "BepInExMono" => "BepInEx-BepInExPack",
        "MelonLoader" => "LavaGang-MelonLoader",
        _ => ""
    };

    public static string PackageIdFor(GameConfig g) => g.IsMinecraft ? "" : LoaderPackageId(Loaders.For(g).Id);

    public static bool IsLoaderMod(InstalledMod m, string packageId)
    {
        if (!m.Source.Equals("thunderstore", StringComparison.OrdinalIgnoreCase)) return false;
        if (packageId.Length > 0 && m.EffectiveProjectId.Equals(packageId, StringComparison.OrdinalIgnoreCase)) return true;
        var hay = (m.Name + " " + m.FullName + " " + m.EffectiveProjectId).ToLowerInvariant();
        return hay.Contains("bepinexpack") || hay.Contains("melonloader");
    }

    public static InstalledMod? FindLoaderEntry(string profileDir, string packageId)
    {
        try { return InstalledStore.Load(profileDir).FirstOrDefault(m => IsLoaderMod(m, packageId)); }
        catch { return null; }
    }

    private static string CleanVersion(string v)
    {
        v = (v ?? "").Trim();
        var parts = v.Split('.').ToList();
        while (parts.Count > 2 && parts[^1] == "0") parts.RemoveAt(parts.Count - 1);
        return string.Join('.', parts);
    }

    private static string FileVersionOf(string path)
    {
        try
        {
            if (!File.Exists(path)) return "";
            return CleanVersion(FileVersionInfo.GetVersionInfo(path).FileVersion ?? "");
        }
        catch { return ""; }
    }

    /// <summary>Detecte le loader present dans le profil (d'apres ses fichiers) et sa version (info fichier).</summary>
    public static (string Id, string Version) Detect(string profileDir)
    {
        var bep = Path.Combine(profileDir, "BepInEx", "core");
        var il2 = Path.Combine(bep, "BepInEx.Unity.IL2CPP.dll");
        if (File.Exists(il2))
        {
            var v = FileVersionOf(Path.Combine(bep, "BepInEx.dll"));
            if (v.Length == 0) v = FileVersionOf(il2);
            return ("BepInExIL2CPP", v);
        }
        var pre = Path.Combine(bep, "BepInEx.Preloader.dll");
        var core = Path.Combine(bep, "BepInEx.dll");
        if (File.Exists(core) && File.Exists(pre))
        {
            var v = FileVersionOf(core);
            if (v.Length == 0) v = FileVersionOf(pre);
            return ("BepInExMono", v);
        }
        foreach (var cand in new[]
                 {
                     Path.Combine(profileDir, "MelonLoader", "MelonLoader.dll"),
                     Path.Combine(profileDir, "MelonLoader", "net6", "MelonLoader.dll"),
                     Path.Combine(profileDir, "MelonLoader", "net35", "MelonLoader.dll")
                 })
        {
            if (File.Exists(cand)) return ("MelonLoader", FileVersionOf(cand));
        }
        if (Directory.Exists(Path.Combine(profileDir, "MelonLoader")) && Directory.Exists(Path.Combine(profileDir, "MelonLoader", "Dependencies")))
            return ("MelonLoader", "");
        return ("", "");
    }

    public static string DisplayNameOf(string loaderId) => loaderId.Length == 0 ? "aucun" : Loaders.Get(loaderId).DisplayName;

    public static UnityLoaderStatusDto Check(GameConfig g, string profile, string profileDir)
    {
        var layout = Loaders.For(g);
        var packageId = PackageIdFor(g);
        var dto = new UnityLoaderStatusDto
        {
            GameKey = g.Key,
            Profile = profile,
            LoaderId = layout.Id,
            LoaderName = layout.DisplayName,
            PackageId = packageId
        };
        if (g.IsMinecraft || !layout.InjectsGameDir)
        {
            dto.Applicable = false;
            dto.Status = "unsupported";
            dto.Message = g.IsMinecraft ? "Minecraft n'utilise pas de loader injecté." : "Ce jeu n'utilise pas de loader injecté (BepInEx / MelonLoader).";
            return dto;
        }
        dto.Applicable = true;
        var (detected, dllVersion) = Detect(profileDir);
        dto.DetectedLoader = detected;
        var entry = FindLoaderEntry(profileDir, packageId);
        dto.InstalledVersion = !string.IsNullOrWhiteSpace(entry?.VersionNumber) ? entry!.VersionNumber : dllVersion;
        dto.CanRepair = packageId.Length > 0;

        var checks = new List<(string Label, bool Ok)>();
        if (layout.Id == Loaders.BepInExIL2CPP.Id)
        {
            checks.Add(("BepInEx\\core\\BepInEx.Unity.IL2CPP.dll", File.Exists(Path.Combine(profileDir, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll"))));
            checks.Add(("BepInEx\\core\\BepInEx.Preloader.dll", File.Exists(Path.Combine(profileDir, "BepInEx", "core", "BepInEx.Preloader.dll"))));
            checks.Add(("BepInEx\\core\\BepInEx.dll", File.Exists(Path.Combine(profileDir, "BepInEx", "core", "BepInEx.dll"))));
            checks.Add(("winhttp.dll", File.Exists(Path.Combine(profileDir, "winhttp.dll"))));
            checks.Add(("doorstop_config.ini", File.Exists(Path.Combine(profileDir, "doorstop_config.ini"))));
        }
        else if (layout.Id == Loaders.BepInExMono.Id)
        {
            checks.Add(("BepInEx\\core\\BepInEx.dll", File.Exists(Path.Combine(profileDir, "BepInEx", "core", "BepInEx.dll"))));
            checks.Add(("BepInEx\\core\\BepInEx.Preloader.dll", File.Exists(Path.Combine(profileDir, "BepInEx", "core", "BepInEx.Preloader.dll"))));
            checks.Add(("winhttp.dll", File.Exists(Path.Combine(profileDir, "winhttp.dll"))));
            checks.Add(("doorstop_config.ini", File.Exists(Path.Combine(profileDir, "doorstop_config.ini"))));
        }
        else if (layout.Id == Loaders.MelonLoader.Id)
        {
            var ml = new[] { "MelonLoader.dll", "net6\\MelonLoader.dll", "net35\\MelonLoader.dll" }.Any(rel => File.Exists(Path.Combine(profileDir, "MelonLoader", rel)));
            checks.Add(("MelonLoader\\MelonLoader.dll", ml));
            checks.Add(("winhttp.dll", File.Exists(Path.Combine(profileDir, "winhttp.dll"))));
        }
        dto.MissingFiles = checks.Where(c => !c.Ok).Select(c => c.Label).ToList();

        var gameDir = string.IsNullOrWhiteSpace(g.Exe) ? "" : (Path.GetDirectoryName(g.Exe) ?? "");
        if (gameDir.Length > 0 && Directory.Exists(gameDir))
        {
            foreach (var item in layout.DoorstopFiles)
            {
                var src = Path.Combine(profileDir, item);
                if (Directory.Exists(src))
                {
                    var dst = Path.Combine(gameDir, item);
                    bool ok = Directory.Exists(dst) && Directory.EnumerateFiles(dst, "*", SearchOption.AllDirectories).Any();
                    if (!ok) dto.DoorstopMissing.Add(item + "\\");
                }
                else if (File.Exists(src))
                {
                    if (!File.Exists(Path.Combine(gameDir, item))) dto.DoorstopMissing.Add(item);
                }
            }
        }

        if (detected.Length == 0 && dto.MissingFiles.Count >= checks.Count)
        {
            dto.Status = "missing";
            dto.Message = $"Loader {layout.DisplayName} absent du profil : installe-le pour charger les mods.";
        }
        else if (detected.Length > 0 && !detected.Equals(layout.Id, StringComparison.OrdinalIgnoreCase))
        {
            dto.Status = "mismatch";
            dto.Message = $"Le profil contient {DisplayNameOf(detected)} alors que le jeu attend {layout.DisplayName}. Répare pour installer le bon loader.";
        }
        else if (dto.MissingFiles.Count > 0)
        {
            dto.Status = "incomplete";
            dto.Message = "Fichiers du loader manquants : " + string.Join(", ", dto.MissingFiles.Take(4)) + ".";
        }
        else if (dto.DoorstopMissing.Count > 0)
        {
            dto.Status = "incomplete";
            dto.Message = "Injection absente du dossier du jeu (" + string.Join(", ", dto.DoorstopMissing.Take(4)) + ") : répare le loader.";
        }
        else
        {
            dto.Status = "ok";
            dto.Message = "Loader complet et injecté dans le dossier du jeu.";
        }
        return dto;
    }
}

// ---------------------------------------------------------------------------
// Pont : statut, versions, installation / reparation / mise a jour
// ---------------------------------------------------------------------------

public sealed partial class AppBridge
{
    private UnityLoaderStatusDto UnityLoaderStatusForActive()
    {
        var g = NeedGame();
        var layout = Loaders.For(g);
        var pname = ActiveProfileName(g, true);
        if (pname == null)
        {
            return new UnityLoaderStatusDto { Applicable = !g.IsMinecraft && layout.InjectsGameDir, GameKey = g.Key, LoaderId = layout.Id, LoaderName = layout.DisplayName, PackageId = UnityLoaders.PackageIdFor(g), Status = "missing", Message = "Aucun profil sélectionné.", CanRepair = !g.IsMinecraft && layout.InjectsGameDir };
        }
        return UnityLoaders.Check(g, pname, ProfileManager.Dir(g, pname));
    }

    private async Task<UnityLoaderVersionsDto> UnityLoaderVersionsAsync()
    {
        var g = NeedGame();
        var layout = Loaders.For(g);
        var dto = new UnityLoaderVersionsDto { LoaderId = layout.Id };
        if (g.IsMinecraft || !layout.InjectsGameDir) { dto.Error = "Ce jeu n'utilise pas de loader Unity."; return dto; }
        var packageId = UnityLoaders.LoaderPackageId(layout.Id);
        dto.PackageId = packageId;
        if (packageId.Length == 0) { dto.Error = "Aucun pack loader officiel pour ce chargeur."; return dto; }
        try
        {
            var src = ModSources.Get("thunderstore") as ThunderstoreSource ?? throw new InvalidOperationException("Source Thunderstore indisponible.");
            var mod = await src.GetModAsync(g, packageId);
            if (mod == null) { dto.Error = $"Pack loader « {packageId} » introuvable dans le catalogue Thunderstore de {g.Name}."; return dto; }
            dto.Versions = mod.Versions.Select(v => v.Version).ToList();
            dto.LatestVersion = dto.Versions.FirstOrDefault() ?? "";
            var pname = ActiveProfileName(g, true);
            if (pname != null)
            {
                var st = UnityLoaders.Check(g, pname, ProfileManager.Dir(g, pname));
                dto.InstalledVersion = st.InstalledVersion;
                dto.UpdateAvailable = st.InstalledVersion.Length > 0 && dto.LatestVersion.Length > 0 && SemVer.Compare(dto.LatestVersion, st.InstalledVersion) > 0;
            }
            else dto.UpdateAvailable = dto.LatestVersion.Length > 0;
        }
        catch (Exception ex) { dto.Error = ex.Message; }
        return dto;
    }

    private async Task<UnityLoaderActionDto> UnityLoaderInstallAsync(string actionRaw, string versionRaw)
    {
        var g = NeedGame();
        var layout = Loaders.For(g);
        if (g.IsMinecraft || !layout.InjectsGameDir) throw new InvalidOperationException("Ce jeu n'utilise pas de loader Unity (BepInEx / MelonLoader).");
        var packageId = UnityLoaders.LoaderPackageId(layout.Id);
        if (packageId.Length == 0) throw new InvalidOperationException("Aucun pack loader officiel n'est associé à ce chargeur.");
        var action = (actionRaw ?? "").Trim().ToLowerInvariant();
        if (action != "update" && action != "repair" && action != "install") action = "repair";
        var src = ModSources.Get("thunderstore") as ThunderstoreSource ?? throw new InvalidOperationException("Source Thunderstore indisponible.");
        var mod = await src.GetModAsync(g, packageId) ?? throw new InvalidOperationException($"Pack loader « {packageId} » introuvable dans le catalogue Thunderstore de {g.Name}.");
        var versions = mod.Versions;
        if (versions.Count == 0) throw new InvalidOperationException($"Aucune version disponible pour « {packageId} ».");
        var profileDir = EnsureProfileDir(g);
        var existing = UnityLoaders.FindLoaderEntry(profileDir, packageId);
        var version = (versionRaw ?? "").Trim();
        CatalogVersion? ver;
        if (version.Length > 0)
            ver = versions.FirstOrDefault(v => v.Version.Equals(version, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException($"Version « {version} » introuvable pour {packageId}.");
        else if (action == "update")
            ver = versions[0];
        else
            ver = (existing != null ? versions.FirstOrDefault(v => v.Version.Equals(existing.VersionNumber, StringComparison.OrdinalIgnoreCase)) : null) ?? versions[0];
        if (existing != null)
        {
            try { ModManager.Uninstall(profileDir, existing); }
            catch (Exception ex) { AppPaths.Log("Retrait ancien loader : " + ex.Message); }
        }
        var pname = Path.GetFileName(profileDir);
        bool injected = false;
        var exeDir = string.IsNullOrWhiteSpace(g.Exe) ? "" : (Path.GetDirectoryName(g.Exe) ?? "");
        try
        {
            Event("installProgress", new InstallProgressDto { Active = true, Title = action == "update" ? "Mise à jour du loader" : "Installation du loader", Mod = mod.Name, Step = $"Téléchargement de {mod.Name} {ver.Version}…", Percent = 0 });
            await ModManager.InstallOneAsync(g, profileDir, src, mod, ver, null, default, null, injectGameDir: false);
            Event("installProgress", new InstallProgressDto { Active = true, Title = action == "update" ? "Mise à jour du loader" : "Installation du loader", Mod = mod.Name, Step = "Injection dans le dossier du jeu…", Percent = 80 });
            if (exeDir.Length > 0 && Directory.Exists(exeDir))
            {
                try { injected = InjectionManager.EnsureDoorstop(g, profileDir, layout); }
                catch (Exception ex) { AppPaths.Log("Injection loader : " + ex.Message); }
            }
        }
        finally { Event("installProgress", new InstallProgressDto { Active = false }); }
        var entry = UnityLoaders.FindLoaderEntry(profileDir, packageId);
        var status = UnityLoaders.Check(g, pname, profileDir);
        var errors = new List<string>();
        if (exeDir.Length == 0 || !Directory.Exists(exeDir)) errors.Add("Dossier du jeu introuvable : injection non effectuée.");
        else if (!injected) errors.Add("Injection dans le dossier du jeu incomplète.");
        if (status.Status != "ok") errors.Add(status.Message);
        var verb = action == "update" ? "mis à jour" : (existing == null ? "installé" : "réparé");
        var msg = $"{layout.DisplayName} {ver.Version} {verb} dans « {pname} » ({(entry?.Files.Count ?? 0)} fichier(s))" + (status.Status == "ok" ? ", injecté dans le dossier du jeu." : ".");
        AppPaths.Log("Loader Unity : " + msg + (errors.Count > 0 ? " | " + string.Join(" | ", errors.Take(2)) : ""));
        return new UnityLoaderActionDto { Ok = errors.Count == 0, Action = action, Version = ver.Version, Message = msg, Errors = errors, Status = status, State = BuildState(), InstalledPayload = BuildInstalled() };
    }
}
