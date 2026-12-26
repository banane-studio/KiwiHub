using System.Text;
using System.Text.Json;

namespace KiwiHub;

/// <summary>Metadonnees d'un profil (instance) : version Minecraft a lancer, loader, pack d'origine.
/// Stockees dans &lt;profil&gt;\kiwihub-profile.json. Si LaunchVersion est renseigne, il est prioritaire sur le reglage du jeu.</summary>
public sealed class ProfileMeta
{
    public string LaunchVersion { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string PackName { get; set; } = "";
    public string PackVersion { get; set; } = "";
    public string Source { get; set; } = ""; // mrpack | prism | curseforge | manuel
    public DateTime? ImportedAtUtc { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public bool IsEmpty => LaunchVersion.Length == 0 && PackName.Length == 0 && Loader.Length == 0;

    public static string FileFor(string profileDir) => Path.Combine(profileDir, "kiwihub-profile.json");

    public static ProfileMeta? Load(string profileDir)
    {
        try
        {
            if (!Directory.Exists(profileDir)) return null;
            var f = FileFor(profileDir);
            if (!File.Exists(f)) return null;
            return JsonSerializer.Deserialize<ProfileMeta>(File.ReadAllText(f), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch { return null; }
    }

    public static void Save(string profileDir, ProfileMeta meta)
    {
        Directory.CreateDirectory(profileDir);
        File.WriteAllText(FileFor(profileDir), JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
    }
}
