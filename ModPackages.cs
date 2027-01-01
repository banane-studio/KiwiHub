using System.Security.Cryptography;

namespace KiwiHub;

public enum ModPackageKind
{
    Unknown,
    Empty,
    Zip,
    SevenZip,
    Rar,
    Installer,
    Html
}

public sealed class ModPackageFormatException : InvalidOperationException
{
    public string ErrorKind { get; }
    public string DetectedType { get; }

    public ModPackageFormatException(string detectedType, string message, string errorKind = "format") : base(message)
    {
        DetectedType = detectedType;
        ErrorKind = errorKind;
    }
}

/// <summary>Telechargement incomplet ou invalide (fichier tronque, taille incoherente).</summary>
public sealed class InvalidDownloadException : InvalidOperationException
{
    public InvalidDownloadException(string message) : base(message) { }
}

public sealed class InstallerArtifact
{
    public string Path { get; set; } = "";
    public string FileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
}

public sealed class InstallerDetectedException : InvalidOperationException
{
    public InstallerArtifact Installer { get; }

    public InstallerDetectedException(InstallerArtifact installer)
        : base("Installeur détecté : aucun lancement automatique. Vérifie l'éditeur avant de l'ouvrir.")
    {
        Installer = installer;
    }
}

/// <summary>Detection du type reel d'un fichier telecharge par ses premiers octets et stockage des installeurs.</summary>
public static class ModPackages
{
    public const string TypeZip = "ZIP";
    public const string TypeSevenZip = "7Z";
    public const string TypeRar = "RAR";
    public const string TypeExe = "EXE";
    public const string TypeHtml = "HTML";
    public const string TypeEmpty = "VIDE";
    public const string TypeUnknown = "INCONNU";

    public static string DownloadsFolder => System.IO.Path.Combine(AppPaths.Root, "downloads");

    public static string TypeLabel(ModPackageKind kind) => kind switch
    {
        ModPackageKind.Zip => TypeZip,
        ModPackageKind.SevenZip => TypeSevenZip,
        ModPackageKind.Rar => TypeRar,
        ModPackageKind.Installer => TypeExe,
        ModPackageKind.Html => TypeHtml,
        ModPackageKind.Empty => TypeEmpty,
        _ => TypeUnknown
    };

    public static ModPackageKind Detect(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0) return ModPackageKind.Empty;
        var head = new byte[512];
        int read;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            read = fs.Read(head, 0, head.Length);
        if (read >= 4 && head[0] == 0x50 && head[1] == 0x4B &&
            ((head[2] == 0x03 && head[3] == 0x04) || (head[2] == 0x05 && head[3] == 0x06) || (head[2] == 0x07 && head[3] == 0x08)))
            return ModPackageKind.Zip;
        if (read >= 6 && head[0] == 0x37 && head[1] == 0x7A && head[2] == 0xBC && head[3] == 0xAF && head[4] == 0x27 && head[5] == 0x1C)
            return ModPackageKind.SevenZip;
        if (read >= 4 && head[0] == 0x52 && head[1] == 0x61 && head[2] == 0x72 && head[3] == 0x21)
            return ModPackageKind.Rar;
        if (read >= 2 && head[0] == 0x4D && head[1] == 0x5A)
            return ModPackageKind.Installer;
        var text = System.Text.Encoding.UTF8.GetString(head, 0, read).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        var lower = text.ToLowerInvariant();
        if (lower.StartsWith("<!doctype html", StringComparison.Ordinal) || lower.StartsWith("<html", StringComparison.Ordinal)
            || lower.StartsWith("<head", StringComparison.Ordinal) || lower.StartsWith("<body", StringComparison.Ordinal))
            return ModPackageKind.Html;
        return ModPackageKind.Unknown;
    }

    public static void DeleteQuietly(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    /// <summary>Conserve un installeur detecte dans le dossier de telechargements KiwiHub (jamais execute ici).</summary>
    public static InstallerArtifact StoreInstaller(string sourcePath, string originalFileName)
    {
        var dir = DownloadsFolder;
        Directory.CreateDirectory(dir);
        var name = HttpDownloader.SafeFileName(string.IsNullOrWhiteSpace(originalFileName) ? "installeur.exe" : originalFileName);
        var stem = Path.GetFileNameWithoutExtension(name);
        if (string.IsNullOrWhiteSpace(stem)) stem = "installeur";
        // Un binaire MZ est un executable Windows : on force l'extension .exe meme si le nom annonce autre chose.
        name = stem + ".exe";
        var dest = Path.Combine(dir, name);
        var sourceFull = Path.GetFullPath(sourcePath);
        if (!string.Equals(sourceFull, Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
        {
            int n = 2;
            while (File.Exists(dest))
                dest = Path.Combine(dir, $"{stem} ({n++}).exe");
            File.Move(sourcePath, dest, false);
        }
        var size = new FileInfo(dest).Length;
        string sha;
        using (var fs = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.Read))
            sha = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        return new InstallerArtifact { Path = dest, FileName = Path.GetFileName(dest), SizeBytes = size, Sha256 = sha };
    }
}
