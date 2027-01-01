using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// DTOs : loaders Unity par profil (BepInEx 5 Mono, BepInEx 6 IL2CPP, BepInEx 6 Mono, MelonLoader)
// ---------------------------------------------------------------------------

public sealed class UnityLoaderStatusDto
{
    public bool Applicable { get; set; }
    public string GameKey { get; set; } = "";
    public string Profile { get; set; } = "";
    public string LoaderId { get; set; } = "";
    public string LoaderName { get; set; } = "";
    public string DetectedLoader { get; set; } = "";
    public string Variant { get; set; } = "";
    public string VariantName { get; set; } = "";
    public string ExpectedVariant { get; set; } = "";
    public string ExpectedVariantName { get; set; } = "";
    public string InstalledVersion { get; set; } = "";
    public string Status { get; set; } = "unsupported"; // ok | update | missing | incomplete | mismatch | unsupported
    public string Message { get; set; } = "";
    public string PackageId { get; set; } = "";
    public bool CanRepair { get; set; }
    public List<string> MissingFiles { get; set; } = new();
    public List<string> InvalidFiles { get; set; } = new();
    public List<string> DoorstopMissing { get; set; } = new();
    public string DoorstopTarget { get; set; } = "";
    public string ExpectedTarget { get; set; } = "";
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
    // Variantes reelles verifiees a partir des archives officielles (BepInEx 5.4.x, BepInEx 6 be.x, MelonLoader).
    public const string VariantBepInEx5Mono = "bepinex5-mono";
    public const string VariantBepInEx6Mono = "bepinex6-mono";
    public const string VariantBepInEx6Il2Cpp = "bepinex6-il2cpp";
    public const string VariantBepInEx6Core = "bepinex6-core"; // fichiers communs BepInEx 6 seuls (variante indeterminee)
    public const string VariantMelonLoader = "melonloader";

    private sealed class Requirement
    {
        public string Label { get; init; } = "";
        public string[] AnyOf { get; init; } = Array.Empty<string>();
    }

    public static string LoaderPackageId(string loaderId) => loaderId switch
    {
        "BepInExIL2CPP" => "BepInEx-BepInExPack_IL2CPP",
        "BepInExMono" => "BepInEx-BepInExPack",
        "MelonLoader" => "LavaGang-MelonLoader",
        _ => ""
    };

    public static string PackageIdFor(GameConfig g) => g.IsMinecraft ? "" : LoaderPackageId(Loaders.For(g).Id);

    public static string VariantName(string variant) => variant switch
    {
        VariantBepInEx5Mono => "BepInEx 5 Mono",
        VariantBepInEx6Mono => "BepInEx 6 Mono",
        VariantBepInEx6Il2Cpp => "BepInEx 6 IL2CPP",
        VariantMelonLoader => "MelonLoader",
        VariantBepInEx6Core => "BepInEx 6 (fichiers communs seuls)",
        _ => ""
    };

    public static bool IsLoaderMod(InstalledMod m, string packageId)
    {
        if (!m.Source.Equals("thunderstore", StringComparison.OrdinalIgnoreCase)) return false;
        var id = m.EffectiveProjectId ?? "";
        if (packageId.Length > 0 && id.Length > 0 && !id.Equals(packageId, StringComparison.OrdinalIgnoreCase)
            && (id.Contains("BepInExPack", StringComparison.OrdinalIgnoreCase) || id.StartsWith("LavaGang-MelonLoader", StringComparison.OrdinalIgnoreCase) || id.Equals("MelonLoader", StringComparison.OrdinalIgnoreCase)))
            return false;
        if (packageId.Length > 0 && id.Equals(packageId, StringComparison.OrdinalIgnoreCase)) return true;
        var hay = (m.Name + " " + m.FullName + " " + id).ToLowerInvariant();
        return hay.Contains("bepinexpack") || hay.Contains("melonloader");
    }

    /// <summary>Vrai si l'entree est un pack loader Thunderstore connu (BepInEx 5, BepInEx 6 IL2CPP, MelonLoader).</summary>
    public static bool IsAnyLoaderPack(InstalledMod m)
    {
        if (!m.Source.Equals("thunderstore", StringComparison.OrdinalIgnoreCase)) return false;
        var id = (m.EffectiveProjectId ?? "").Trim();
        if (id.Equals("BepInEx-BepInExPack", StringComparison.OrdinalIgnoreCase)
            || id.Equals("BepInEx-BepInExPack_IL2CPP", StringComparison.OrdinalIgnoreCase)
            || id.Equals("LavaGang-MelonLoader", StringComparison.OrdinalIgnoreCase))
            return true;
        var name = ((m.Name ?? "") + " " + (m.FullName ?? "")).Trim();
        return name.Contains("BepInExPack", StringComparison.OrdinalIgnoreCase)
               || name.Equals("MelonLoader", StringComparison.OrdinalIgnoreCase);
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

    /// <summary>Version BepInEx 6 : ProductVersion « 6.0.0-be.794+hash » -> « 6.0.794 », sinon FileVersion.</summary>
    private static string Be6VersionOf(string path)
    {
        try
        {
            if (!File.Exists(path)) return "";
            var info = FileVersionInfo.GetVersionInfo(path);
            var m = Regex.Match(info.ProductVersion ?? "", @"-be\.(\d+)", RegexOptions.IgnoreCase);
            if (m.Success) return "6.0." + m.Groups[1].Value;
            var fv = CleanVersion(info.FileVersion ?? "");
            return fv;
        }
        catch { return ""; }
    }

    /// <summary>Lit target_assembly dans un doorstop_config.ini (lecture seule, sans verrou).</summary>
    public static string ReadDoorstopTarget(string iniPath)
    {
        try
        {
            if (!File.Exists(iniPath)) return "";
            using var fs = new FileStream(iniPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8, true);
            for (int i = 0; i < 400; i++)
            {
                var line = sr.ReadLine();
                if (line == null) break;
                var t = line.Trim();
                if (t.Length == 0 || t.StartsWith('#') || t.StartsWith(';')) continue;
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                // Doorstop 4 : target_assembly ; anciens Doorstop 3 (BepInExPack 5.4.21xx) : targetAssembly.
                var key = t[..eq].Trim().Replace("_", "").Replace("-", "");
                if (!key.Equals("targetassembly", StringComparison.OrdinalIgnoreCase)) continue;
                return NormalizeTarget(t[(eq + 1)..]);
            }
        }
        catch { }
        return "";
    }

    private static string NormalizeTarget(string? raw)
    {
        var v = (raw ?? "").Trim().Trim('"').Trim().Replace('/', '\\');
        while (v.StartsWith(".\\", StringComparison.Ordinal)) v = v[2..];
        return v;
    }

    private static bool TargetMatches(string? actual, string expected)
    {
        if (expected.Length == 0) return true;
        var a = NormalizeTarget(actual);
        if (a.Length == 0) return false;
        return a.Equals(expected, StringComparison.OrdinalIgnoreCase)
               || a.EndsWith("\\" + expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string TargetForVariant(string variant) => variant switch
    {
        VariantBepInEx5Mono => @"BepInEx\core\BepInEx.Preloader.dll",
        VariantBepInEx6Mono => @"BepInEx\core\BepInEx.Unity.Mono.Preloader.dll",
        VariantBepInEx6Il2Cpp => @"BepInEx\core\BepInEx.Unity.IL2CPP.dll",
        _ => ""
    };

    private static List<Requirement> RequirementsFor(string variant)
    {
        Requirement R(string label, params string[] anyOf) => new() { Label = label, AnyOf = anyOf };
        var list = new List<Requirement>();
        switch (variant)
        {
            case VariantBepInEx6Il2Cpp:
                // Arborescence officielle BepInEx 6 IL2CPP (be.x) : coeur BepInEx.*.dll + runtime .NET (dotnet\).
                // Les anciens packs be.x sans dotnet\ utilisaient baselib.dll : accepte en solution de repli.
                list.Add(R(@"BepInEx\core\BepInEx.Unity.IL2CPP.dll", @"BepInEx\core\BepInEx.Unity.IL2CPP.dll"));
                list.Add(R(@"BepInEx\core\BepInEx.Preloader.Core.dll", @"BepInEx\core\BepInEx.Preloader.Core.dll"));
                list.Add(R(@"BepInEx\core\BepInEx.Core.dll", @"BepInEx\core\BepInEx.Core.dll"));
                list.Add(R(@"dotnet\coreclr.dll", @"dotnet\coreclr.dll", "baselib.dll"));
                list.Add(R(@"dotnet\hostpolicy.dll", @"dotnet\hostpolicy.dll", "baselib.dll"));
                list.Add(R("winhttp.dll", "winhttp.dll"));
                list.Add(R("doorstop_config.ini", "doorstop_config.ini"));
                break;
            case VariantBepInEx6Mono:
                // Arborescence officielle BepInEx 6 Mono (be.x) : pas de dossier dotnet\.
                list.Add(R(@"BepInEx\core\BepInEx.Unity.Mono.Preloader.dll", @"BepInEx\core\BepInEx.Unity.Mono.Preloader.dll"));
                list.Add(R(@"BepInEx\core\BepInEx.Unity.Mono.dll", @"BepInEx\core\BepInEx.Unity.Mono.dll"));
                list.Add(R(@"BepInEx\core\BepInEx.Preloader.Core.dll", @"BepInEx\core\BepInEx.Preloader.Core.dll"));
                list.Add(R(@"BepInEx\core\BepInEx.Core.dll", @"BepInEx\core\BepInEx.Core.dll"));
                list.Add(R("winhttp.dll", "winhttp.dll"));
                list.Add(R("doorstop_config.ini", "doorstop_config.ini"));
                break;
            case VariantBepInEx5Mono:
                // Arborescence officielle BepInEx 5.4.x (BepInExPack Thunderstore 5.4.2305).
                list.Add(R(@"BepInEx\core\BepInEx.dll", @"BepInEx\core\BepInEx.dll"));
                list.Add(R(@"BepInEx\core\BepInEx.Preloader.dll", @"BepInEx\core\BepInEx.Preloader.dll"));
                list.Add(R("winhttp.dll", "winhttp.dll"));
                list.Add(R("doorstop_config.ini", "doorstop_config.ini"));
                break;
            case VariantMelonLoader:
                list.Add(R(@"MelonLoader\MelonLoader.dll", @"MelonLoader\MelonLoader.dll", @"MelonLoader\net6\MelonLoader.dll", @"MelonLoader\net35\MelonLoader.dll"));
                list.Add(R("winhttp.dll", "winhttp.dll"));
                break;
        }
        return list;
    }

    private static bool IsBepInExVariant(string variant) =>
        variant == VariantBepInEx5Mono || variant == VariantBepInEx6Mono || variant == VariantBepInEx6Il2Cpp;

    private static List<string> MissingRequirements(string profileDir, string variant)
    {
        var missing = new List<string>();
        foreach (var req in RequirementsFor(variant))
        {
            bool ok = req.AnyOf.Any(rel => File.Exists(Path.Combine(profileDir, rel)));
            if (!ok) missing.Add(req.Label);
        }
        return missing;
    }

    private static bool ProfileTargetOk(string profileDir, string variant)
    {
        var expected = TargetForVariant(variant);
        if (expected.Length == 0) return true;
        var ini = Path.Combine(profileDir, "doorstop_config.ini");
        if (!File.Exists(ini)) return false; // deja signale dans les fichiers manquants
        return TargetMatches(ReadDoorstopTarget(ini), expected);
    }

    /// <summary>Detecte la variante reelle presente dans le profil (fichiers + cible doorstop) et sa version.</summary>
    public static (string Variant, string LoaderId, string Version) DetectVariant(string profileDir)
    {
        var core = Path.Combine(profileDir, "BepInEx", "core");
        bool Core(string name) => File.Exists(Path.Combine(core, name));
        var target = ReadDoorstopTarget(Path.Combine(profileDir, "doorstop_config.ini"));
        bool tIl2 = target.EndsWith("BepInEx.Unity.IL2CPP.dll", StringComparison.OrdinalIgnoreCase);
        bool tMono6 = target.EndsWith("BepInEx.Unity.Mono.Preloader.dll", StringComparison.OrdinalIgnoreCase);
        bool tMono5 = target.EndsWith("BepInEx.Preloader.dll", StringComparison.OrdinalIgnoreCase);

        bool il2 = Core("BepInEx.Unity.IL2CPP.dll") || tIl2;
        bool be6Mono = Core("BepInEx.Unity.Mono.Preloader.dll") || Core("BepInEx.Unity.Mono.dll") || tMono6;
        bool be5 = Core("BepInEx.dll") || Core("BepInEx.Preloader.dll") || tMono5;
        bool be6Core = Core("BepInEx.Core.dll") || Core("BepInEx.Preloader.Core.dll");

        string Be6Version(string preferred)
        {
            foreach (var name in new[] { preferred, "BepInEx.Core.dll", "BepInEx.Preloader.Core.dll", "BepInEx.Unity.IL2CPP.dll", "BepInEx.Unity.Mono.dll", "BepInEx.Unity.Mono.Preloader.dll" })
            {
                var v = Be6VersionOf(Path.Combine(core, name));
                if (v.Length > 0) return v;
            }
            return "";
        }

        if (il2) return (VariantBepInEx6Il2Cpp, "BepInExIL2CPP", Be6Version("BepInEx.Unity.IL2CPP.dll"));
        if (be6Mono) return (VariantBepInEx6Mono, "BepInExMono", Be6Version("BepInEx.Unity.Mono.Preloader.dll"));
        if (be5)
        {
            var v = FileVersionOf(Path.Combine(core, "BepInEx.dll"));
            if (v.Length == 0) v = FileVersionOf(Path.Combine(core, "BepInEx.Preloader.dll"));
            return (VariantBepInEx5Mono, "BepInExMono", v);
        }
        if (be6Core)
        {
            bool il2Runtime = Directory.Exists(Path.Combine(profileDir, "dotnet")) || File.Exists(Path.Combine(profileDir, "baselib.dll"));
            return (VariantBepInEx6Core, il2Runtime ? "BepInExIL2CPP" : "BepInExMono", Be6Version("BepInEx.Preloader.Core.dll"));
        }
        foreach (var cand in new[]
                 {
                     Path.Combine(profileDir, "MelonLoader", "MelonLoader.dll"),
                     Path.Combine(profileDir, "MelonLoader", "net6", "MelonLoader.dll"),
                     Path.Combine(profileDir, "MelonLoader", "net35", "MelonLoader.dll")
                 })
        {
            if (File.Exists(cand)) return (VariantMelonLoader, "MelonLoader", FileVersionOf(cand));
        }
        if (Directory.Exists(Path.Combine(profileDir, "MelonLoader")) && Directory.Exists(Path.Combine(profileDir, "MelonLoader", "Dependencies")))
            return (VariantMelonLoader, "MelonLoader", "");
        return ("", "", "");
    }

    /// <summary>Detecte le loader present dans le profil et sa version (compatibilite API).</summary>
    public static (string Id, string Version) Detect(string profileDir)
    {
        var d = DetectVariant(profileDir);
        return (d.LoaderId, d.Version);
    }

    public static string DisplayNameOf(string loaderId) => loaderId.Length == 0 ? "aucun" : Loaders.Get(loaderId).DisplayName;

    /// <summary>Vrai si le profil contient une variante de loader complete pour ce layout (sans verifier l'injection jeu).</summary>
    public static bool IsComplete(string profileDir, LoaderLayout layout)
    {
        try
        {
            var det = DetectVariant(profileDir);
            if (layout.Id == Loaders.MelonLoader.Id)
            {
                if (det.Variant != VariantMelonLoader) return false;
                return MissingRequirements(profileDir, VariantMelonLoader).Count == 0;
            }
            if (!layout.IsBepInEx) return true;
            string variant;
            if (layout.Id == Loaders.BepInExIL2CPP.Id)
            {
                if (det.Variant != VariantBepInEx6Il2Cpp && det.Variant != VariantBepInEx6Core) return false;
                variant = VariantBepInEx6Il2Cpp;
            }
            else
            {
                if (det.Variant == VariantBepInEx5Mono) variant = VariantBepInEx5Mono;
                else if (det.Variant == VariantBepInEx6Mono || det.Variant == VariantBepInEx6Core) variant = VariantBepInEx6Mono;
                else return false;
            }
            return MissingRequirements(profileDir, variant).Count == 0 && ProfileTargetOk(profileDir, variant);
        }
        catch { return false; }
    }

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
        var det = DetectVariant(profileDir);
        dto.Variant = det.Variant;
        dto.VariantName = VariantName(det.Variant);
        dto.DetectedLoader = det.LoaderId;
        var entry = FindLoaderEntry(profileDir, packageId);
        dto.InstalledVersion = !string.IsNullOrWhiteSpace(entry?.VersionNumber) ? entry!.VersionNumber : det.Version;
        dto.CanRepair = packageId.Length > 0;

        // Variante attendue par le layout du jeu.
        string family = layout.Id == Loaders.BepInExIL2CPP.Id ? VariantBepInEx6Il2Cpp
            : layout.Id == Loaders.BepInExMono.Id ? "bepinex-mono"
            : layout.Id == Loaders.MelonLoader.Id ? VariantMelonLoader : "";
        dto.ExpectedVariant = family == "bepinex-mono" ? "" : family;
        dto.ExpectedVariantName = family == VariantBepInEx6Il2Cpp ? "BepInEx 6 IL2CPP"
            : family == "bepinex-mono" ? "BepInEx 5 Mono ou BepInEx 6 Mono"
            : family == VariantMelonLoader ? "MelonLoader" : "";

        // Variante a valider, ou mismatch si un autre loader est clairement present.
        string validate = "";
        string mismatchDetected = "";
        if (family == VariantBepInEx6Il2Cpp)
        {
            if (det.Variant == VariantBepInEx6Il2Cpp || det.Variant == "" || det.Variant == VariantBepInEx6Core)
                validate = VariantBepInEx6Il2Cpp;
            else mismatchDetected = det.Variant;
        }
        else if (family == "bepinex-mono")
        {
            if (det.Variant == VariantBepInEx5Mono || det.Variant == VariantBepInEx6Mono) validate = det.Variant;
            else if (det.Variant == "") validate = VariantBepInEx5Mono;
            else if (det.Variant == VariantBepInEx6Core) validate = VariantBepInEx6Mono;
            else mismatchDetected = det.Variant;
        }
        else if (family == VariantMelonLoader)
        {
            if (det.Variant == VariantMelonLoader || det.Variant == "") validate = VariantMelonLoader;
            else mismatchDetected = det.Variant;
        }

        var expectedDisplay = dto.ExpectedVariantName.Length > 0 ? dto.ExpectedVariantName : layout.DisplayName;
        if (mismatchDetected.Length > 0)
        {
            dto.Status = "mismatch";
            dto.Message = $"Le profil contient {VariantName(mismatchDetected)} alors que le jeu attend {expectedDisplay}. Répare pour installer le bon loader.";
            return dto;
        }

        var checks = RequirementsFor(validate);
        dto.MissingFiles = MissingRequirements(profileDir, validate);

        if (IsBepInExVariant(validate))
        {
            dto.ExpectedTarget = TargetForVariant(validate);
            var ini = Path.Combine(profileDir, "doorstop_config.ini");
            if (File.Exists(ini))
            {
                dto.DoorstopTarget = ReadDoorstopTarget(ini);
                if (!TargetMatches(dto.DoorstopTarget, dto.ExpectedTarget)) dto.InvalidFiles.Add("doorstop_config.ini");
            }
        }

        var gameDir = string.IsNullOrWhiteSpace(g.Exe) ? "" : (Path.GetDirectoryName(g.Exe) ?? "");
        if (gameDir.Length > 0 && Directory.Exists(gameDir))
        {
            foreach (var item in layout.DoorstopFiles)
            {
                var src = Path.Combine(profileDir, item);
                if (Directory.Exists(src))
                {
                    var dst = Path.Combine(gameDir, item);
                    bool ok = Directory.Exists(dst) && Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories)
                        .All(f => File.Exists(Path.Combine(dst, Path.GetRelativePath(src, f))));
                    if (!ok) dto.DoorstopMissing.Add(item + "\\");
                }
                else if (File.Exists(src))
                {
                    if (!File.Exists(Path.Combine(gameDir, item))) dto.DoorstopMissing.Add(item);
                }
            }
            if (IsBepInExVariant(validate) && dto.ExpectedTarget.Length > 0)
            {
                var gameIni = Path.Combine(gameDir, "doorstop_config.ini");
                if (File.Exists(gameIni) && !TargetMatches(ReadDoorstopTarget(gameIni), dto.ExpectedTarget)
                    && !dto.DoorstopMissing.Contains("doorstop_config.ini"))
                    dto.DoorstopMissing.Add("doorstop_config.ini (cible incorrecte)");
            }
        }

        if (det.Variant.Length == 0 && dto.MissingFiles.Count >= checks.Count)
        {
            dto.Status = "missing";
            dto.Message = $"Loader {layout.DisplayName} absent du profil : installe-le pour charger les mods.";
        }
        else if (dto.MissingFiles.Count > 0)
        {
            dto.Status = "incomplete";
            dto.Message = "Fichiers du loader manquants : " + string.Join(", ", dto.MissingFiles.Take(4)) + ".";
        }
        else if (dto.InvalidFiles.Count > 0)
        {
            dto.Status = "incomplete";
            dto.Message = $"Configuration Doorstop incorrecte : doorstop_config.ini cible « {(dto.DoorstopTarget.Length > 0 ? dto.DoorstopTarget : "?")} » au lieu de « {dto.ExpectedTarget} ». Répare le loader.";
        }
        else if (dto.DoorstopMissing.Count > 0)
        {
            dto.Status = "incomplete";
            dto.Message = "Injection absente ou incorrecte dans le dossier du jeu (" + string.Join(", ", dto.DoorstopMissing.Take(4)) + ") : répare le loader.";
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

        // Retire tous les anciens packs loaders Thunderstore du profil (y compris un pack d'une autre variante)
        // pour que la reparation reparte d'une base propre ; les mods et configurations ne sont pas touches.
        List<InstalledMod> stale;
        try { stale = InstalledStore.Load(profileDir).Where(UnityLoaders.IsAnyLoaderPack).ToList(); }
        catch { stale = new List<InstalledMod>(); }
        foreach (var old in stale)
        {
            try { ModManager.Uninstall(profileDir, old); }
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
        var verb = action == "update" ? "mis à jour" : (existing == null && stale.Count == 0 ? "installé" : "réparé");
        var msg = $"{layout.DisplayName} {ver.Version} {verb} dans « {pname} » ({(entry?.Files.Count ?? 0)} fichier(s))" + (status.Status == "ok" ? ", injecté dans le dossier du jeu." : ".");
        AppPaths.Log("Loader Unity : " + msg + (errors.Count > 0 ? " | " + string.Join(" | ", errors.Take(2)) : ""));
        return new UnityLoaderActionDto { Ok = errors.Count == 0, Action = action, Version = ver.Version, Message = msg, Errors = errors, Status = status, State = BuildState(), InstalledPayload = BuildInstalled() };
    }
}
