using System.Text;

namespace KiwiHub;

/// <summary>
/// Validations de securite partagees entre le pont WebView2 (renderer non fiable)
/// et l'hote WinForms : chemins d'export, URL, dossiers, executables, arguments.
/// </summary>
public static class BridgeSecurity
{
    public static bool TryGetSafeHttpUri(string? raw, out Uri? uri, out string reason)
    {
        uri = null;
        reason = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            reason = "URL vide";
            return false;
        }
        var value = raw.Trim();
        if (value.Any(char.IsControl))
        {
            reason = "URL avec caracteres de controle";
            return false;
        }
        if (value.StartsWith(@"\\", StringComparison.Ordinal) || value.StartsWith("//", StringComparison.Ordinal))
        {
            reason = "chemin UNC refuse";
            return false;
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed))
        {
            reason = "URL invalide";
            return false;
        }
        if (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
        {
            reason = "schema non autorise (" + parsed.Scheme + ")";
            return false;
        }
        if (string.IsNullOrWhiteSpace(parsed.Host))
        {
            reason = "hote absent";
            return false;
        }
        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            reason = "URL avec identifiants refusee";
            return false;
        }
        uri = parsed;
        return true;
    }

    public static bool IsSafeFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (path.Any(char.IsControl)) return false;
            var full = Path.GetFullPath(path.Trim().Trim('"'));
            if (File.Exists(full)) return false;
            return Directory.Exists(full);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSafeExecutablePath(string? path, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(path)) return false;
        var raw = path.Trim().Trim('"');
        if (raw.Length == 0 || raw.Any(char.IsControl)) return false;
        try
        {
            if (!Path.IsPathFullyQualified(raw)) return false;
            var full = Path.GetFullPath(raw);
            if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            if (Directory.Exists(full) || !File.Exists(full)) return false;
            fullPath = full;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSafeLaunchArgs(string? args)
    {
        if (string.IsNullOrEmpty(args)) return true;
        if (args.Length > 8192) return false;
        return !args.Any(char.IsControl);
    }

    public static bool TryValidateExportFileName(string? raw, string[] allowedExtensions, out string fileName, out string error)
    {
        fileName = "";
        error = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "nom de fichier vide";
            return false;
        }
        var name = raw.Trim();
        if (name != raw || name.Length > 200)
        {
            error = "nom de fichier invalide";
            return false;
        }
        if (name is "." or ".." || name.StartsWith(".", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal))
        {
            error = "nom de fichier invalide";
            return false;
        }
        if (name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal))
        {
            error = "chemin libre refuse : indique un nom de fichier sans dossier";
            return false;
        }
        var ext = Path.GetExtension(name);
        if (string.IsNullOrEmpty(ext) || !allowedExtensions.Any(a => string.Equals(a, ext, StringComparison.OrdinalIgnoreCase)))
        {
            error = "extension refusee (attendu : " + string.Join(", ", allowedExtensions) + ")";
            return false;
        }
        var stem = name[..^ext.Length];
        if (stem.Length == 0 || IsReservedDeviceName(stem))
        {
            error = "nom de fichier invalide";
            return false;
        }
        fileName = name;
        return true;
    }

    private static bool IsReservedDeviceName(string stem)
    {
        var upper = stem.ToUpperInvariant();
        if (upper is "CON" or "PRN" or "AUX" or "NUL") return true;
        if (upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal))
            && upper[3] >= '1' && upper[3] <= '9') return true;
        return false;
    }

    /// <summary>Ecrit dans un fichier temporaire du meme dossier puis remplace la cible (jamais de suppression prealable).</summary>
    public static void WriteFileReplacing(string targetPath, Action<string> writeTemp)
    {
        var target = Path.GetFullPath(targetPath);
        var dir = Path.GetDirectoryName(target);
        if (string.IsNullOrWhiteSpace(dir)) throw new InvalidOperationException("Dossier d'export introuvable.");
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            writeTemp(tmp);
            File.Move(tmp, target, true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
