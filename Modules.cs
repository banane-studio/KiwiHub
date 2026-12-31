using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KiwiHub;

/// <summary>Point d'entree menu declare par un module.</summary>
public sealed class ModuleMenuDescriptor
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Icon { get; set; } = "globe";
    public int Order { get; set; } = 100;
}

/// <summary>Description d'un module (fichier module.json embarque dans l'executable).</summary>
public sealed class ModuleDescriptor
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Permissions { get; set; } = new();
    public string Entry { get; set; } = "";
    public ModuleMenuDescriptor? Menu { get; set; }
}

public sealed class ModuleMenuDto
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Icon { get; set; } = "globe";
    public int Order { get; set; }
}

public sealed class ModuleInfoDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Permissions { get; set; } = new();
    public string Entry { get; set; } = "";
    public ModuleMenuDto? Menu { get; set; }
    public bool BuiltIn { get; set; } = true;
    public bool Enabled { get; set; }
}

public sealed class ModuleListDto
{
    public List<ModuleInfoDto> Modules { get; set; } = new();
}

/// <summary>
/// Registre des modules internes. Seuls les modules embarques dans l'executable
/// (ressources "modules/&lt;dossier&gt;/module.json") existent : aucun module externe
/// n'est decouvert, telecharge ou charge.
/// </summary>
public static class ModuleRegistry
{
    public const string WebId = "web";
    public const int CurrentSchemaVersion = 1;

    private static readonly Regex IdRegex = new("^[a-z0-9][a-z0-9-]{1,39}$", RegexOptions.Compiled);
    private static readonly Regex EntryRegex = new("^[a-z0-9][a-z0-9-]{1,39}$", RegexOptions.Compiled);
    private static readonly Regex VersionRegex = new(@"^[0-9]+\.[0-9]+\.[0-9]+([.-][0-9A-Za-z]+)*$", RegexOptions.Compiled);

    // Permissions connues du cadre actuel. Toute permission inconnue invalide le module.
    private static readonly HashSet<string> KnownPermissions = new(StringComparer.Ordinal)
    {
        "browser", "external-open", "nxm-handoff"
    };

    private static readonly Lazy<IReadOnlyList<ModuleDescriptor>> Cached = new(LoadEmbedded);

    public static IReadOnlyList<ModuleDescriptor> All => Cached.Value;

    public static ModuleDescriptor? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return All.FirstOrDefault(m => m.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Valeur par defaut sure : un module livre est actif sauf desactivation explicite.</summary>
    public static bool IsEnabled(AppSettings settings, string id)
    {
        var desc = Find(id);
        if (desc == null) return false;
        var map = settings.Modules;
        if (map != null && map.TryGetValue(desc.Id, out var on)) return on;
        return true;
    }

    public static void SetEnabled(AppSettings settings, string id, bool enabled)
    {
        var desc = Find(id) ?? throw new InvalidOperationException("Module inconnu.");
        settings.Modules ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        settings.Modules[desc.Id] = enabled;
    }

    private static List<ModuleDescriptor> LoadEmbedded()
    {
        var asm = typeof(ModuleRegistry).Assembly;
        var list = new List<ModuleDescriptor>();
        foreach (var raw in asm.GetManifestResourceNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var name = raw.Replace('\\', '/');
            if (!name.StartsWith("modules/", StringComparison.OrdinalIgnoreCase)) continue;
            if (!name.EndsWith("/module.json", StringComparison.OrdinalIgnoreCase)) continue;
            using var stream = asm.GetManifestResourceStream(raw);
            if (stream == null) continue;
            ModuleDescriptor? desc;
            try
            {
                desc = JsonSerializer.Deserialize<ModuleDescriptor>(stream, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Module embarque illisible : " + name + " (" + ex.Message + ")");
            }
            Validate(desc, name, list);
            list.Add(desc!);
        }
        return list.OrderBy(m => m.Menu?.Order ?? int.MaxValue).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
    }

    private static void Validate(ModuleDescriptor? desc, string resourceName, List<ModuleDescriptor> existing)
    {
        if (desc == null) throw new InvalidOperationException("Module embarque vide : " + resourceName);
        if (desc.SchemaVersion != CurrentSchemaVersion) throw new InvalidOperationException("Module embarque : schema non supporte (" + resourceName + ")");
        if (!IdRegex.IsMatch(desc.Id ?? "")) throw new InvalidOperationException("Module embarque : identifiant invalide (" + resourceName + ")");
        if (existing.Any(m => m.Id.Equals(desc.Id, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Module embarque : identifiant en double (" + desc.Id + ")");
        // Le dossier doit correspondre a l'identifiant : modules/<id>/module.json.
        var expectedSuffix = "/" + desc.Id + "/module.json";
        if (!resourceName.EndsWith(expectedSuffix, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Module embarque : dossier incoherent avec l'identifiant (" + desc.Id + ")");
        if (string.IsNullOrWhiteSpace(desc.Name)) throw new InvalidOperationException("Module embarque : nom manquant (" + desc.Id + ")");
        if (!VersionRegex.IsMatch(desc.Version ?? "")) throw new InvalidOperationException("Module embarque : version invalide (" + desc.Id + ")");
        if (!EntryRegex.IsMatch(desc.Entry ?? "")) throw new InvalidOperationException("Module embarque : point d'entree invalide (" + desc.Id + ")");
        if (desc.Menu == null || !EntryRegex.IsMatch(desc.Menu.Id ?? "") || string.IsNullOrWhiteSpace(desc.Menu.Label)) throw new InvalidOperationException("Module embarque : entree de menu invalide (" + desc.Id + ")");
        desc.Permissions ??= new();
        if (desc.Permissions.Distinct(StringComparer.Ordinal).Count() != desc.Permissions.Count || desc.Permissions.Any(p => !KnownPermissions.Contains(p)))
            throw new InvalidOperationException("Module embarque : permission inconnue (" + desc.Id + ")");
        desc.Description ??= "";
        desc.Menu.Icon = string.IsNullOrWhiteSpace(desc.Menu.Icon) ? "globe" : desc.Menu.Icon.Trim();
    }
}
