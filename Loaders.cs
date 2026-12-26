namespace KiwiHub;

/// <summary>Description d'un layout de mods (BepInEx IL2CPP / Mono, MelonLoader, Minecraft, aucun).</summary>
public sealed class LoaderLayout
{
    public string Id { get; init; } = "None";
    public string DisplayName { get; init; } = "Aucun";
    public bool IsBepInEx { get; init; }
    public bool IsMinecraft { get; init; }
    public bool SupportsInterop { get; init; }
    public string PluginDir { get; init; } = "plugins";
    public string ConfigDir { get; init; } = "config";
    public string CoreDir { get; init; } = "";
    public string InteropDir { get; init; } = "";
    public string[] AllowedTopLevel { get; init; } = Array.Empty<string>();
    public string[] DoorstopFiles { get; init; } = Array.Empty<string>();
    public string DefaultModdedArgs { get; init; } = "";
    public string DefaultVanillaArgs { get; init; } = "";
    public string TargetAssemblyRel { get; init; } = "";

    /// <summary>Vrai si le loader doit etre injecte dans le dossier du jeu (copie de fichiers depuis le profil).</summary>
    public bool InjectsGameDir => IsBepInEx || Id == "MelonLoader";

    public bool IsAllowed(string rel)
    {
        var first = rel.Replace('/', '\\').Split('\\')[0];
        return AllowedTopLevel.Any(a => a.Equals(first, StringComparison.OrdinalIgnoreCase));
    }

    public string FlatDir(string name) => Path.Combine(PluginDir, name);

    public string ResolveModdedArgs(string profileDir) => DefaultModdedArgs.Replace("{profile}", profileDir);

    public override string ToString() => DisplayName;
}

public static class Loaders
{
    public static readonly LoaderLayout BepInExIL2CPP = new()
    {
        Id = "BepInExIL2CPP",
        DisplayName = "BepInEx 6 IL2CPP",
        IsBepInEx = true,
        SupportsInterop = true,
        PluginDir = Path.Combine("BepInEx", "plugins"),
        ConfigDir = Path.Combine("BepInEx", "config"),
        CoreDir = Path.Combine("BepInEx", "core"),
        InteropDir = Path.Combine("BepInEx", "interop"),
        AllowedTopLevel = new[] { "BepInEx", "dotnet", "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "baselib.dll" },
        DoorstopFiles = new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "baselib.dll", "dotnet" },
        DefaultModdedArgs = "--doorstop-enabled true --doorstop-target-assembly \"{profile}\\BepInEx\\core\\BepInEx.Unity.IL2CPP.dll\"",
        DefaultVanillaArgs = "--doorstop-enabled false",
        TargetAssemblyRel = Path.Combine("BepInEx", "core", "BepInEx.Unity.IL2CPP.dll")
    };

    public static readonly LoaderLayout BepInExMono = new()
    {
        Id = "BepInExMono",
        DisplayName = "BepInEx 5 Mono",
        IsBepInEx = true,
        SupportsInterop = false,
        PluginDir = Path.Combine("BepInEx", "plugins"),
        ConfigDir = Path.Combine("BepInEx", "config"),
        CoreDir = Path.Combine("BepInEx", "core"),
        InteropDir = "",
        AllowedTopLevel = new[] { "BepInEx", "winhttp.dll", "doorstop_config.ini", ".doorstop_version" },
        DoorstopFiles = new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", Path.Combine("BepInEx", "core") },
        DefaultModdedArgs = "",
        DefaultVanillaArgs = "--doorstop-enabled false",
        TargetAssemblyRel = Path.Combine("BepInEx", "core", "BepInEx.Preloader.dll")
    };

    public static readonly LoaderLayout MelonLoader = new()
    {
        Id = "MelonLoader",
        DisplayName = "MelonLoader",
        IsBepInEx = false,
        SupportsInterop = false,
        PluginDir = "Mods",
        ConfigDir = "UserData",
        CoreDir = "MelonLoader",
        InteropDir = "",
        // Le pack MelonLoader contient winhttp.dll (proxy) + MelonLoader\ ; les mods vont dans Mods\.
        AllowedTopLevel = new[] { "MelonLoader", "Mods", "Plugins", "UserLibs", "UserData", "winhttp.dll", "version.dll", "dobby.dll" },
        // Seul le proxy est copie dans le dossier du jeu ; le reste vit dans le profil (--melonloader.basedir).
        DoorstopFiles = new[] { "winhttp.dll" },
        DefaultModdedArgs = "--melonloader.basedir \"{profile}\" --melonloader.nosfmanifest",
        DefaultVanillaArgs = "--no-mods",
        TargetAssemblyRel = ""
    };

    public static readonly LoaderLayout MinecraftMods = new()
    {
        Id = "MinecraftMods",
        DisplayName = "Minecraft (mods/ + config/)",
        IsBepInEx = false,
        IsMinecraft = true,
        SupportsInterop = false,
        PluginDir = "mods",
        ConfigDir = "config",
        CoreDir = "",
        InteropDir = "",
        AllowedTopLevel = new[] { "mods", "config", "defaultconfigs", "resourcepacks", "shaderpacks", "kubejs", "scripts", "datapacks" },
        DoorstopFiles = Array.Empty<string>(),
        DefaultModdedArgs = "",
        DefaultVanillaArgs = ""
    };

    public static readonly LoaderLayout None = new()
    {
        Id = "None",
        DisplayName = "Aucun (catalogue / fichiers seulement)",
        IsBepInEx = false,
        SupportsInterop = false,
        PluginDir = "plugins",
        ConfigDir = "config",
        CoreDir = "",
        InteropDir = "",
        AllowedTopLevel = Array.Empty<string>(),
        DoorstopFiles = Array.Empty<string>(),
        DefaultModdedArgs = "",
        DefaultVanillaArgs = ""
    };

    public static readonly LoaderLayout[] All = { BepInExIL2CPP, BepInExMono, MelonLoader, MinecraftMods, None };

    public static LoaderLayout Get(string? id)
    {
        var key = (id ?? "").Trim();
        if (key.Equals("BepInExIL2CPP", StringComparison.OrdinalIgnoreCase) || key.Equals("il2cpp", StringComparison.OrdinalIgnoreCase)) return BepInExIL2CPP;
        if (key.Equals("BepInExMono", StringComparison.OrdinalIgnoreCase) || key.Equals("mono", StringComparison.OrdinalIgnoreCase) || key.Equals("BepInEx5", StringComparison.OrdinalIgnoreCase)) return BepInExMono;
        if (key.Equals("MelonLoader", StringComparison.OrdinalIgnoreCase) || key.Equals("melon", StringComparison.OrdinalIgnoreCase)) return MelonLoader;
        if (key.Equals("MinecraftMods", StringComparison.OrdinalIgnoreCase) || key.Equals("minecraft", StringComparison.OrdinalIgnoreCase)) return MinecraftMods;
        return None;
    }

    public static LoaderLayout For(GameConfig game) => game.IsMinecraft ? MinecraftMods : Get(game.Loader);

    public static string InferFromDoorstop(IEnumerable<string> files)
    {
        var list = files.Select(f => f.Replace('/', '\\').TrimEnd('\\')).ToList();
        if (list.Any(f => f.Equals("dotnet", StringComparison.OrdinalIgnoreCase) || f.Equals("baselib.dll", StringComparison.OrdinalIgnoreCase)))
            return BepInExIL2CPP.Id;
        if (list.Any(f => f.StartsWith("BepInEx", StringComparison.OrdinalIgnoreCase)))
            return BepInExMono.Id;
        return BepInExIL2CPP.Id;
    }

    /// <summary>Vrai si le paquet est un pack de loader (BepInEx, MelonLoader...).</summary>
    public static bool IsLoaderPackage(CatalogMod mod)
    {
        var name = mod.Name + " " + mod.Id;
        return name.Contains("BepInExPack", StringComparison.OrdinalIgnoreCase)
            || name.Contains("MelonLoader", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Retourne null si compatible, sinon un message explicant l'incompatibilite.</summary>
    public static string? CompatibilityError(GameConfig game, CatalogMod mod, CatalogVersion? ver)
    {
        var layout = For(game);
        var haystack = (mod.Name + " " + mod.Id + " " + string.Join(" ", ver?.Dependencies ?? new List<string>())).ToLowerInvariant();

        if (layout.IsMinecraft)
            return null;

        if (layout.Id == BepInExIL2CPP.Id)
        {
            if (haystack.Contains("bepinexpack-5") || haystack.Contains("bepinex-bepinexpack-") && !haystack.Contains("bepinexpack_il2cpp"))
                return $"{mod.Name} est un pack BepInEx 5 Mono, incompatible avec {game.Name} (BepInEx 6 IL2CPP).";
            if (haystack.Contains("melonloader") && !haystack.Contains("bepinex"))
                return $"{mod.Name} cible MelonLoader, incompatible avec le loader BepInEx IL2CPP de {game.Name}.";
        }
        else if (layout.Id == BepInExMono.Id)
        {
            if (haystack.Contains("bepinexpack_il2cpp"))
                return $"{mod.Name} est un pack BepInEx IL2CPP, incompatible avec {game.Name} (BepInEx 5 Mono).";
            if (haystack.Contains("melonloader") && !haystack.Contains("bepinex"))
                return $"{mod.Name} cible MelonLoader, incompatible avec le loader BepInEx 5 Mono de {game.Name}.";
        }
        else if (layout.Id == MelonLoader.Id)
        {
            if (haystack.Contains("bepinexpack"))
                return $"{mod.Name} est un pack BepInEx, incompatible avec le loader MelonLoader de {game.Name}.";
        }
        return null;
    }
}
