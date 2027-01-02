using System.Text.Json.Serialization;

namespace KiwiHub;

public enum SteamMode
{
    Auto = 0,
    Always = 1,
    Never = 2
}

public sealed class AppSettings
{
    public int Version { get; set; } = 3;
    public List<GameConfig> Games { get; set; } = new();
    public string? LastGameKey { get; set; }
    public string? CurseForgeApiKey { get; set; }
    public Dictionary<string, string> Links { get; set; } = new();

    // v0.6+ : detection automatique des jeux
    public bool AutoScan { get; set; } = true;
    public List<string> ScanIgnored { get; set; } = new();
    public List<DetectedGame> ScanCache { get; set; } = new();
    public DateTime? LastDeepScanUtc { get; set; }
    public List<string> Favorites { get; set; } = new();
    public List<ModCollection> Collections { get; set; } = new();

    // v0.13+ : sauvegardes de mondes Minecraft
    public bool WorldBackups { get; set; } = true;
    public int WorldBackupKeep { get; set; } = 5;
    public int WorldBackupMaxMb { get; set; } = 500;

    // v0.15+ : verification silencieuse des mises a jour au demarrage (desactivee par defaut)
    public bool AutoCheckUpdates { get; set; } = false;

    // v0.20+ : mise a jour de KiwiHub via GitHub Releases (activee par defaut, au plus une fois par 24 h)
    public bool AutoCheckAppUpdates { get; set; } = true;
    public DateTime? LastAppUpdateCheckUtc { get; set; }
    public string? LastSeenAppNotesVersion { get; set; }

    // v0.18+ : modules internes actifs/desactives (absent = valeur par defaut du module livre)
    public Dictionary<string, bool>? Modules { get; set; } = new();

    // v0.19+ : confidentialite du module Web et favoris de jeux (epingles dans l'onglet Web)
    public string WebTrackingLevel { get; set; } = "balanced";
    public bool WebAdBlockEnabled { get; set; } = true;
    public bool KeepWebPageInBackground { get; set; } = true;
    public List<string> WebFavoriteGames { get; set; } = new();

    // v0.22+ : prix et promotions (desactives par defaut ; la cle ITAD reste uniquement en DPAPI)
    public bool PriceEnabled { get; set; } = false;
    public string PriceCountry { get; set; } = "FR";
    public List<string> PriceProviderOrder { get; set; } = new() { "cheapshark", "steam", "itad" };
    public bool PriceSteamEnabled { get; set; } = true;
}

public sealed class ModCollection
{
    public string Name { get; set; } = "";
    public string GameKey { get; set; } = "";
    public string SourceId { get; set; } = "";
    public List<CollectionItem> Items { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class CollectionItem
{
    public string SourceId { get; set; } = "";
    public string ModId { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class GameConfig
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string Community { get; set; } = "";
    public string Loader { get; set; } = "BepInExIL2CPP";
    public int? SteamAppId { get; set; }
    public string LaunchModdedArgs { get; set; } = "";
    public string LaunchVanillaArgs { get; set; } = "--doorstop-enabled false";
    public List<string> DoorstopFiles { get; set; } = new();
    public string? ProfileRoot { get; set; }
    public string? LastProfile { get; set; }

    // v0.3+
    public string Kind { get; set; } = "thunderstore"; // "thunderstore" | "minecraft"
    public SteamMode SteamMode { get; set; } = SteamMode.Auto;
    public string MinecraftLoader { get; set; } = "Fabric"; // Fabric | Forge | NeoForge | Quilt
    public string MinecraftVersion { get; set; } = "";
    public string MinecraftLaunchVersion { get; set; } = ""; // version .minecraft\versions a lancer (Forge/NeoForge/Fabric/vanilla...)
    public string MinecraftUsername { get; set; } = "";
    public int MinecraftMemoryMb { get; set; }
    public string MinecraftJavaPath { get; set; } = ""; // vide = automatique (selon Java requis par la version)
    public string MinecraftJvmArgs { get; set; } = ""; // arguments JVM supplementaires (presets G1GC / Aikar / ZGC...)
    public int? CurseForgeGameId { get; set; }
    public int? CurseForgeClassId { get; set; }
    public string ModrinthProjectType { get; set; } = "mod";
    public string NexusGameDomain { get; set; } = ""; // ex. skyrimspecialedition, saisie manuelle ou choisie via GraphQL games

    // v0.6+ : origine et moteur (renseignes par la detection, modifiables)
    public string Origin { get; set; } = ""; // steam, epic, ubisoft, rockstar, gog, ea, battlenet, xbox, amazon, itch, registry, disk, "" (manuel)
    public string Engine { get; set; } = ""; // Unity, Unreal, GameMaker, Godot, Minecraft, Inconnu
    public string AntiCheat { get; set; } = "";

    public bool IsMinecraft => string.Equals(Kind, "minecraft", StringComparison.OrdinalIgnoreCase);

    public GameConfig Clone()
    {
        var copy = (GameConfig)MemberwiseClone();
        copy.DoorstopFiles = DoorstopFiles.ToList();
        return copy;
    }

    public override string ToString() => Name;
}

// ---------------------------------------------------------------------------
// Modele generique de catalogue (commun Thunderstore / Modrinth / CurseForge)
// ---------------------------------------------------------------------------

public sealed class CatalogMod
{
    public string SourceId { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Summary { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public DateTime Updated { get; set; }
    public DateTime Created { get; set; }
    public long Downloads { get; set; }
    public List<string> Categories { get; set; } = new();
    public bool Deprecated { get; set; }
    public bool Nsfw { get; set; }
    public bool ServerUnsupported { get; set; } // true si la source indique que le mod ne fonctionne pas cote serveur (Modrinth)
    public List<string> GameVersions { get; set; } = new();
    public List<CatalogVersion> Versions { get; set; } = new();
    public string LatestVersionLabel { get; set; } = "";
    public string? Slug { get; set; }
    public string SourceUid { get; set; } = ""; // identifiant propre a la source (ex. UID composite Nexus)

    [JsonIgnore] public CatalogVersion? Latest => Versions.Count > 0 ? Versions[0] : null;
    [JsonIgnore] public string DisplayVersion => Latest?.Version ?? (LatestVersionLabel.Length > 0 ? LatestVersionLabel : "-");
    [JsonIgnore] public string FullName => Id;
    [JsonIgnore] public string SourceName => ModSources.DisplayName(SourceId);
}

public sealed class CatalogVersion
{
    public string Version { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string FileName { get; set; } = "";
    public long FileSize { get; set; }
    public DateTime DateCreated { get; set; }
    public string Description { get; set; } = "";
    public List<string> Dependencies { get; set; } = new();
    public Dictionary<string, string> Hashes { get; set; } = new();
    public string GameVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string? VersionId { get; set; }
    public string? CurseFileId { get; set; }
    public string? ProjectId { get; set; }
    public string? ManualUrl { get; set; }
    public string FileId { get; set; } = ""; // identifiant fichier/version cote source (Nexus: game_scoped_id)
    public string GameDomain { get; set; } = ""; // domaine de jeu source (Nexus)
    public bool SupportsModManagers { get; set; } = true;
    public string SecurityScanStatus { get; set; } = "cleared";
}

public sealed class CatalogResult
{
    public List<CatalogMod> Mods { get; set; } = new();
    public bool FromCache { get; set; }
    public bool Stale { get; set; }
    public bool Offline { get; set; }
    public string Message { get; set; } = "";
    public int TotalHits { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 24;
    public bool HasMore { get; set; }
    public List<CatalogCategoryOption> CategoryOptions { get; set; } = new();
}

public sealed class CatalogCategoryOption
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Demande de recherche/tri/filtre commune aux sources (filtres serveur ou locaux selon la source).</summary>
public sealed class CatalogSearchRequest
{
    public string Query { get; set; } = "";
    public string Sort { get; set; } = "downloads";
    public bool Descending { get; set; } = true;
    public List<string> Categories { get; set; } = new();
    public List<string> ExcludeCategories { get; set; } = new();
    public List<string> Loaders { get; set; } = new();
    public List<string> ContentTypes { get; set; } = new();
    public long MinDownloads { get; set; }
    public int UpdatedWithinDays { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 24;

    public CatalogSearchRequest Clone() => new()
    {
        Query = Query, Sort = Sort, Descending = Descending,
        Categories = new List<string>(Categories), ExcludeCategories = new List<string>(ExcludeCategories),
        Loaders = new List<string>(Loaders), ContentTypes = new List<string>(ContentTypes),
        MinDownloads = MinDownloads, UpdatedWithinDays = UpdatedWithinDays, Page = Page, PageSize = PageSize
    };
}

/// <summary>Ce que la source sait reellement filtrer/trier cote serveur (ou localement pour Thunderstore).</summary>
public sealed class CatalogSearchCapabilities
{
    public bool ServerSearch { get; set; }
    public List<string> SortFields { get; set; } = new();
    public bool SortDirection { get; set; }
    public bool Categories { get; set; }
    public bool ExcludeCategories { get; set; }
    public bool Loaders { get; set; }
    public bool ContentTypes { get; set; }
    public bool MinDownloads { get; set; }
    public bool Freshness { get; set; }
    public int MaxCategories { get; set; }
}

public sealed class ModDetails
{
    public string Markdown { get; set; } = "";
    public string ShortDescription { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public List<ModImage> Images { get; set; } = new();
}

public sealed class ModImage
{
    public string Url { get; set; } = "";
    public string Caption { get; set; } = "";
}

public sealed class CommunityInfo
{
    public string Identifier { get; set; } = "";
    public string Name { get; set; } = "";
    public override string ToString() => $"{Name} ({Identifier})";
}

public sealed class DetectedUnity
{
    public bool IsUnity { get; set; }
    public string Backend { get; set; } = ""; // Mono | IL2CPP | ""
    public string Version { get; set; } = "";
    public string DataDir { get; set; } = "";
}

public sealed class GameDetection
{
    public string Exe { get; set; } = "";
    public string Name { get; set; } = "";
    public DetectedUnity Unity { get; set; } = new();
    public string Engine { get; set; } = "Inconnu"; // Unity, Unreal, GameMaker, Godot, Inconnu
    public string SuggestedLoader { get; set; } = "BepInExIL2CPP";
    public bool HasSteamApi { get; set; }
    public SteamMode SuggestedSteamMode { get; set; } = SteamMode.Auto;
    public int? SteamAppId { get; set; }
    public string AntiCheat { get; set; } = "";
}

/// <summary>Jeu decouvert par le scan (launcher, registre Windows ou disque).</summary>
public sealed class DetectedGame
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string InstallDir { get; set; } = "";
    public string Source { get; set; } = "disk"; // steam, epic, ubisoft, rockstar, gog, ea, battlenet, xbox, amazon, itch, registry, disk
    public string Kind { get; set; } = "thunderstore"; // thunderstore | minecraft
    public int? SteamAppId { get; set; }
    public string Engine { get; set; } = "Inconnu";
    public string Backend { get; set; } = ""; // Mono | IL2CPP | ""
    public string UnityVersion { get; set; } = "";
    public string MinecraftVersion { get; set; } = "";
    public string SuggestedLoader { get; set; } = "None";
    public string Community { get; set; } = "";
    public int RealMods { get; set; }
    public string AntiCheat { get; set; } = "";
    public bool HasSteamApi { get; set; }
    public bool Analyzed { get; set; }
    public DateTime FoundAtUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public bool IsMinecraft => string.Equals(Kind, "minecraft", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsSteam => string.Equals(Source, "steam", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string OriginLabel => GameSources.OriginLabel(Source);

    [JsonIgnore]
    public string EngineLabel => Engine switch
    {
        "Unity" => ("Unity " + Backend).Trim(),
        "" => "Inconnu",
        _ => Engine
    };

    [JsonIgnore]
    public string LoaderLabel => IsMinecraft ? "Minecraft (mods/)" : Loaders.Get(SuggestedLoader).DisplayName;

    [JsonIgnore]
    public bool IsModdable => IsMinecraft || (Engine == "Unity" && !string.Equals(SuggestedLoader, Loaders.None.Id, StringComparison.OrdinalIgnoreCase));

    [JsonIgnore]
    public string ModdingStatus
    {
        get
        {
            if (AntiCheat.Length > 0) return "Anti-triche : " + AntiCheat;
            if (IsMinecraft) return "Moddable (Minecraft)";
            if (Engine == "Unity") return string.Equals(SuggestedLoader, Loaders.None.Id, StringComparison.OrdinalIgnoreCase) ? "Non pris en charge" : "Moddable";
            if (Engine == "Unreal") return "UE4SS prevu (0.7)";
            return "Non pris en charge";
        }
    }
}

public sealed class ScanProgress
{
    public string CurrentDir { get; set; } = "";
    public int Dirs { get; set; }
    public int Found { get; set; }
}
