using System.Runtime.InteropServices;

namespace KiwiHub;

// ---------------------------------------------------------------------------
// Gestionnaire de fichiers du module « Mods locaux ».
// Toutes les operations sont confinees a la racine du dossier des mods du
// profil actif (BepInEx\plugins, Mods\, mods\ ou plugins\).
// ---------------------------------------------------------------------------

public sealed class LocalFileEntryDto
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public string Parent { get; set; } = "";
    public bool IsDir { get; set; }
    public bool IsLink { get; set; }
    public bool Disabled { get; set; }
    public string Kind { get; set; } = "other";
    public long Size { get; set; }
    public string ModifiedUtc { get; set; } = "";
}

public sealed class LocalFilesListDto
{
    public bool Ok { get; set; } = true;
    public string Root { get; set; } = "";
    public string Profile { get; set; } = "";
    public bool Exists { get; set; }
    public bool Truncated { get; set; }
    public int Count { get; set; }
    public int DisabledCount { get; set; }
    public List<LocalFileEntryDto> Entries { get; set; } = new();
    public string Message { get; set; } = "";
}

public sealed class LocalFilesResultDto
{
    public bool Ok { get; set; }
    public bool Conflict { get; set; }
    public bool CanReplace { get; set; }
    public string Message { get; set; } = "";
    public string Path { get; set; } = "";
    public string ConflictPath { get; set; } = "";
    public int Affected { get; set; }
}

public static class LocalFiles
{
    public const int MaxEntries = 4000;
    public const int MaxDepth = 12;
    public const int MaxNameLength = 120;
    public const int MaxBatch = 500;
    private const int MaxRelLength = 380;

    public static string RootFor(string profileDir, LoaderLayout layout) => Path.Combine(profileDir, layout.PluginDir);

    // -----------------------------------------------------------------------
    // Validation / confinement
    // -----------------------------------------------------------------------

    public static bool IsSafeName(string? raw, out string name, out string error)
    {
        name = "";
        error = "";
        if (string.IsNullOrEmpty(raw)) { error = "Nom vide."; return false; }
        if (raw.Length > MaxNameLength) { error = $"Nom trop long ({MaxNameLength} caractères max)."; return false; }
        if (raw != raw.Trim() || raw.EndsWith(".", StringComparison.Ordinal) || raw.EndsWith(" ", StringComparison.Ordinal))
        {
            error = "Nom invalide : ni espace ni point au début ou à la fin.";
            return false;
        }
        if (raw is "." or "..") { error = "Nom invalide."; return false; }
        if (raw.Any(char.IsControl) || raw.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || raw.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
        {
            error = "Nom invalide : caractères interdits (\\ / : * ? \" < > |).";
            return false;
        }
        var upper = raw.ToUpperInvariant();
        var stem = upper.Split('.')[0];
        if (stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] >= '1' && stem[3] <= '9'))
        {
            error = "Nom réservé par Windows : refuse.";
            return false;
        }
        name = raw;
        return true;
    }

    /// <summary>Valide un chemin relatif a la racine (jamais absolu, jamais de .., segments valides).</summary>
    public static bool TryRelative(string? raw, bool allowEmpty, out string rel, out string error)
    {
        rel = "";
        error = "";
        if (raw == null) { error = allowEmpty ? "" : "Chemin vide."; return allowEmpty; }
        var value = raw.Replace('/', '\\');
        if (value.Length > MaxRelLength) { error = "Chemin trop long."; return false; }
        if (value.Any(char.IsControl)) { error = "Chemin invalide."; return false; }
        if (value.Contains(':')) { error = "Chemin absolu ou lecteur refusé."; return false; }
        if (value.StartsWith("\\", StringComparison.Ordinal)) { error = "Chemin absolu ou UNC refusé."; return false; }
        value = value.TrimEnd('\\');
        if (value.Length == 0)
        {
            if (allowEmpty) return true;
            error = "Chemin vide.";
            return false;
        }
        if (Path.IsPathRooted(value)) { error = "Chemin absolu refusé."; return false; }
        var parts = value.Split('\\');
        foreach (var part in parts)
        {
            if (part.Length == 0) { error = "Chemin invalide (segment vide)."; return false; }
            if (part is "." or "..") { error = "Chemin relatif interdit (.. ou .)."; return false; }
            if (!IsSafeName(part, out _, out var nameError)) { error = nameError; return false; }
        }
        rel = string.Join("\\", parts);
        return true;
    }

    /// <summary>Chemin relatif d'un fichier depose (glisser-deposer dossier) : segments valides uniquement, jamais .. ni absolu.</summary>
    public static bool TryDropRelative(string? raw, out string rel)
    {
        rel = "";
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 300 || raw.Any(char.IsControl)) return false;
        var value = raw.Replace('/', '\\');
        if (value.StartsWith("\\", StringComparison.Ordinal) || value.Contains(':')) return false;
        var parts = value.Split('\\');
        if (parts.Length == 0) return false;
        foreach (var part in parts)
        {
            if (!IsSafeName(part, out _, out _)) return false;
        }
        rel = string.Join("\\", parts);
        return true;
    }

    private static bool IsReparse(string full)
    {
        try
        {
            if (!File.Exists(full) && !Directory.Exists(full)) return false;
            return (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0;
        }
        catch { return false; }
    }

    /// <summary>Resout un chemin relatif sous la racine et refuse tout chemin hors racine ou passant par un lien.</summary>
    public static bool TryResolve(string root, string? rawRel, bool allowEmpty, out string full, out string rel, out string error)
    {
        full = "";
        if (!TryRelative(rawRel, allowEmpty, out rel, out error)) return false;
        try
        {
            var rootFull = Path.GetFullPath(root);
            if (Directory.Exists(rootFull) && IsReparse(rootFull))
            {
                error = "Le dossier des mods est un lien (jonction ou symbole) : opération refusée.";
                return false;
            }
            full = rel.Length == 0 ? rootFull : Path.GetFullPath(Path.Combine(rootFull, rel));
            var prefix = rootFull.TrimEnd('\\') + "\\";
            if (rel.Length > 0 && !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "Chemin hors du dossier des mods refusé.";
                return false;
            }
            if (rel.Length > 0)
            {
                var cur = rootFull;
                foreach (var part in rel.Split('\\'))
                {
                    cur = Path.Combine(cur, part);
                    if ((Directory.Exists(cur) || File.Exists(cur)) && IsReparse(cur))
                    {
                        error = "Lien (jonction ou symbole) refusé dans le chemin.";
                        return false;
                    }
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Chemin invalide.";
            return false;
        }
    }

    private static bool ContainsReparse(string dirFull)
    {
        var stack = new Stack<string>();
        stack.Push(dirFull);
        int seen = 0;
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(dir); }
            catch { return true; }
            foreach (var entry in entries)
            {
                if (++seen > 50000) return true;
                if (IsReparse(entry)) return true;
                if (Directory.Exists(entry)) stack.Push(entry);
            }
        }
        return false;
    }

    // -----------------------------------------------------------------------
    // Liste
    // -----------------------------------------------------------------------

    public static LocalFilesListDto List(string profileDir, LoaderLayout layout, string profileName)
    {
        var root = RootFor(profileDir, layout);
        var dto = new LocalFilesListDto { Root = layout.PluginDir, Profile = profileName };
        if (!Directory.Exists(root))
        {
            dto.Exists = false;
            dto.Message = "Le dossier des mods n'existe pas encore.";
            return dto;
        }
        if (IsReparse(root))
        {
            dto.Ok = false;
            dto.Exists = false;
            dto.Message = "Le dossier des mods est un lien (jonction ou symbole) : liste refusée.";
            return dto;
        }
        dto.Exists = true;
        var entries = new List<LocalFileEntryDto>();
        var stack = new Stack<(string Full, string Rel, int Depth)>();
        stack.Push((root, "", 0));
        while (stack.Count > 0 && !dto.Truncated)
        {
            var (dirFull, dirRel, depth) = stack.Pop();
            List<string> children;
            try { children = Directory.EnumerateFileSystemEntries(dirFull).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(); }
            catch { continue; }
            var subdirs = new List<(string, string, int)>();
            foreach (var child in children)
            {
                if (entries.Count >= MaxEntries) { dto.Truncated = true; break; }
                var name = Path.GetFileName(child);
                var rel = dirRel.Length == 0 ? name : dirRel + "\\" + name;
                bool isDir = Directory.Exists(child);
                bool link = IsReparse(child);
                LocalFileEntryDto e;
                try
                {
                    var info = isDir ? (FileSystemInfo)new DirectoryInfo(child) : new FileInfo(child);
                    e = new LocalFileEntryDto
                    {
                        Path = rel,
                        Name = name,
                        Parent = dirRel,
                        IsDir = isDir,
                        IsLink = link,
                        Kind = Classify(name, isDir, link),
                        Disabled = !isDir && name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase),
                        Size = isDir ? 0 : info is FileInfo fi && fi.Exists ? fi.Length : 0,
                        ModifiedUtc = info.Exists ? info.LastWriteTimeUtc.ToString("o") : ""
                    };
                }
                catch { continue; }
                entries.Add(e);
                if (isDir && !link)
                {
                    if (depth + 1 <= MaxDepth) subdirs.Add((child, rel, depth + 1));
                    else dto.Truncated = true;
                }
            }
            for (int i = subdirs.Count - 1; i >= 0; i--) stack.Push(subdirs[i]);
        }

        // Etat actif/desactive des dossiers : tous les .dll/.jar qu'ils contiennent sont-ils desactives ?
        var stats = new Dictionary<string, (int Total, int Disabled)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in entries)
        {
            if (f.IsDir || f.IsLink) continue;
            bool isLoadable = IsLoadableName(f.Name);
            if (!isLoadable) continue;
            var parent = f.Parent;
            while (true)
            {
                stats.TryGetValue(parent, out var st);
                st.Total++;
                if (f.Disabled) st.Disabled++;
                stats[parent] = st;
                if (parent.Length == 0) break;
                var idx = parent.LastIndexOf('\\');
                parent = idx < 0 ? "" : parent[..idx];
            }
        }
        foreach (var d in entries)
        {
            if (!d.IsDir || d.IsLink) continue;
            if (stats.TryGetValue(d.Path, out var st) && st.Total > 0 && st.Disabled == st.Total) d.Disabled = true;
        }

        dto.Entries = entries;
        dto.Count = entries.Count;
        dto.DisabledCount = entries.Count(e => e.Disabled && !e.IsDir);
        return dto;
    }

    private static bool IsLoadableName(string name)
    {
        var n = name;
        if (n.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)) n = n[..^".disabled".Length];
        return n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
    }

    private static string Classify(string name, bool isDir, bool isLink)
    {
        if (isLink) return "link";
        if (isDir) return "folder";
        var n = name;
        if (n.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)) n = n[..^".disabled".Length];
        var ext = Path.GetExtension(n).ToLowerInvariant();
        return ext switch
        {
            ".dll" => "dll",
            ".jar" => "jar",
            ".zip" or ".7z" or ".rar" => "archive",
            ".exe" => "exe",
            _ => "other"
        };
    }

    // -----------------------------------------------------------------------
    // Conflits
    // -----------------------------------------------------------------------

    private enum ConflictMode { Cancel, Replace, KeepBoth }

    private static bool TryParseConflict(string? raw, out ConflictMode mode)
    {
        mode = ConflictMode.Cancel;
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "":
            case "cancel":
                mode = ConflictMode.Cancel;
                return true;
            case "replace":
                mode = ConflictMode.Replace;
                return true;
            case "keepboth":
            case "keep_both":
            case "keep-both":
                mode = ConflictMode.KeepBoth;
                return true;
            default:
                return false;
        }
    }

    private static LocalFilesResultDto Fail(string message) => new() { Ok = false, Message = message };
    private static LocalFilesResultDto Ok(string message, string path = "", int affected = 0) =>
        new() { Ok = true, Message = message, Path = path, Affected = affected };
    private static LocalFilesResultDto Conflict(string conflictPath, string message, bool canReplace = true) =>
        new() { Ok = false, Conflict = true, CanReplace = canReplace, ConflictPath = conflictPath, Message = message };

    private static string UniqueName(string name, int n, bool isDir)
    {
        if (isDir) return $"{name} ({n})";
        var ext = Path.GetExtension(name);
        var stem = ext.Length > 0 ? name[..^ext.Length] : name;
        return stem.Length > 0 ? $"{stem} ({n}){ext}" : $"{name} ({n})";
    }

    /// <summary>Choisit le chemin cible dans destDirFull selon le mode de conflit (sans rien modifier).</summary>
    private static bool PlanTarget(string destDirFull, string destDirRel, string name, bool isDir, bool isSourceItself,
        ConflictMode mode, bool allowReplace, out string targetFull, out string targetRel, out bool replaced, out LocalFilesResultDto? failure)
    {
        targetFull = Path.Combine(destDirFull, name);
        targetRel = destDirRel.Length == 0 ? name : destDirRel + "\\" + name;
        replaced = false;
        failure = null;
        if (!File.Exists(targetFull) && !Directory.Exists(targetFull)) return true;
        if (IsReparse(targetFull))
        {
            failure = Fail("La cible est un lien (jonction ou symbole) : opération refusée.");
            return false;
        }
        if (mode == ConflictMode.Replace && (!allowReplace || isSourceItself))
        {
            failure = Conflict(targetRel, "Impossible de remplacer cet élément par lui-même.", false);
            return false;
        }
        switch (mode)
        {
            case ConflictMode.Cancel:
                failure = Conflict(targetRel, $"« {name} » existe déjà dans ce dossier.", allowReplace && !isSourceItself);
                return false;
            case ConflictMode.Replace:
                replaced = true;
                return true;
            default:
                for (int n = 2; n < 10000; n++)
                {
                    var candidate = Path.Combine(destDirFull, UniqueName(name, n, isDir));
                    if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    {
                        targetFull = candidate;
                        targetRel = destDirRel.Length == 0 ? Path.GetFileName(candidate) : destDirRel + "\\" + Path.GetFileName(candidate);
                        return true;
                    }
                }
                failure = Fail("Impossible de trouver un nom libre pour conserver les deux éléments.");
                return false;
        }
    }

    private static void DeleteExisting(string full)
    {
        if (Directory.Exists(full))
        {
            if (IsReparse(full)) throw new IOException("Lien refuse.");
            foreach (var f in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
            }
            Directory.Delete(full, true);
            return;
        }
        var attr = File.GetAttributes(full);
        if ((attr & FileAttributes.ReadOnly) != 0) File.SetAttributes(full, attr & ~FileAttributes.ReadOnly);
        File.Delete(full);
    }

    private static string FriendlyIo(Exception ex)
    {
        if (ex is UnauthorizedAccessException)
            return "Accès refusé : fichier protégé ou ouvert par le jeu. Ferme le jeu puis réessaie.";
        if (ex is IOException)
            return "Fichier verrouillé ou jeu en cours d'exécution : ferme le jeu puis réessaie.";
        if (ex is DirectoryNotFoundException or FileNotFoundException)
            return "Élément introuvable : le dossier a peut-être été modifié ailleurs.";
        return "Opération impossible : " + ex.Message;
    }

    private static LocalFilesResultDto Guard(Func<LocalFilesResultDto> action)
    {
        try { return action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Fail(FriendlyIo(ex));
        }
    }

    // -----------------------------------------------------------------------
    // Operations
    // -----------------------------------------------------------------------

    public static LocalFilesResultDto Mkdir(string root, string? parentRel, string? rawName, string? conflictRaw)
    {
        return Guard(() =>
        {
            if (!TryParseConflict(conflictRaw, out var mode)) return Fail("Mode de conflit invalide.");
            if (!IsSafeName(rawName, out var name, out var nameError)) return Fail(nameError);
            if (!TryResolve(root, parentRel ?? "", true, out var parentFull, out var parent, out var err)) return Fail(err);
            if (!Directory.Exists(parentFull) || File.Exists(parentFull)) return Fail("Dossier parent introuvable.");
            bool existingIsDir = Directory.Exists(Path.Combine(parentFull, name));
            if (!PlanTarget(parentFull, parent, name, isDir: true, isSourceItself: false, mode, allowReplace: !existingIsDir,
                    out var targetFull, out var targetRel, out var replaced, out var failure))
            {
                if (failure != null) return failure;
            }
            if (replaced) DeleteExisting(targetFull);
            Directory.CreateDirectory(targetFull);
            return Ok($"Dossier « {name} » créé.", targetRel, 1);
        });
    }

    public static LocalFilesResultDto Rename(string root, string? pathRel, string? rawNewName, string? conflictRaw)
    {
        return Guard(() =>
        {
            if (!TryParseConflict(conflictRaw, out var mode)) return Fail("Mode de conflit invalide.");
            if (!IsSafeName(rawNewName, out var newName, out var nameError)) return Fail(nameError);
            if (!TryResolve(root, pathRel, false, out var srcFull, out var srcRel, out var err)) return Fail(err);
            bool isDir = Directory.Exists(srcFull);
            if (!isDir && !File.Exists(srcFull)) return Fail("Élément introuvable.");
            var oldName = Path.GetFileName(srcFull);
            if (string.Equals(oldName, newName, StringComparison.Ordinal)) return Ok("Nom inchangé.", srcRel, 0);
            var parentFull = Path.GetDirectoryName(srcFull)!;
            var rootFull = Path.GetFullPath(root);
            var parentRel = Path.GetRelativePath(rootFull, parentFull);
            if (parentRel == ".") parentRel = "";
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
            {
                // Changement de casse uniquement (foo.dll -> Foo.dll).
                var caseTarget = Path.Combine(parentFull, newName);
                if (isDir) Directory.Move(srcFull, caseTarget);
                else File.Move(srcFull, caseTarget);
                var caseRel = parentRel.Length == 0 ? newName : parentRel + "\\" + newName;
                return Ok($"« {oldName} » renommé en « {newName} ».", caseRel, 1);
            }
            if (!PlanTarget(parentFull, parentRel, newName, isDir, isSourceItself: false, mode, allowReplace: true,
                    out var targetFull, out var targetRel, out var replaced, out var failure))
            {
                if (failure != null) return failure;
            }
            if (replaced) DeleteExisting(targetFull);
            if (isDir) Directory.Move(srcFull, targetFull);
            else File.Move(srcFull, targetFull);
            return Ok($"« {oldName} » renommé en « {Path.GetFileName(targetFull)} ».", targetRel, 1);
        });
    }

    private static List<string> NormalizePaths(string root, IEnumerable<string>? rawPaths, List<string> pathsFull, List<string> pathsRel, out LocalFilesResultDto? failure)
    {
        failure = null;
        if (rawPaths == null) { failure = Fail("Aucune sélection."); return new List<string>(); }
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawPaths)
        {
            if (!TryResolve(root, raw, false, out var full, out var rel, out var err)) { failure = Fail(err); return new List<string>(); }
            if (!unique.Add(rel)) continue;
            if (!File.Exists(full) && !Directory.Exists(full)) { failure = Fail("Élément introuvable : " + rel); return new List<string>(); }
            if (IsReparse(full)) { failure = Fail("Lien (jonction ou symbole) refusé : " + rel); return new List<string>(); }
            pathsFull.Add(full);
            pathsRel.Add(rel);
            if (pathsFull.Count > MaxBatch) { failure = Fail($"Trop d'éléments sélectionnés ({MaxBatch} max)."); return new List<string>(); }
        }
        if (pathsFull.Count == 0) { failure = Fail("Aucune sélection."); return new List<string>(); }
        return pathsRel;
    }

    public static LocalFilesResultDto Move(string root, IEnumerable<string>? rawPaths, string? destRelRaw, string? conflictRaw)
    {
        return Guard(() =>
        {
            if (!TryParseConflict(conflictRaw, out var mode)) return Fail("Mode de conflit invalide.");
            if (!TryResolve(root, destRelRaw ?? "", true, out var destFull, out var destRel, out var err)) return Fail(err);
            if (!Directory.Exists(destFull) || File.Exists(destFull)) return Fail("Dossier de destination introuvable.");
            var fulls = new List<string>();
            var rels = new List<string>();
            NormalizePaths(root, rawPaths, fulls, rels, out var failure);
            if (failure != null) return failure;
            foreach (var srcFull in fulls)
            {
                bool isDir = Directory.Exists(srcFull);
                if (!isDir) continue;
                if (destFull.Equals(srcFull, StringComparison.OrdinalIgnoreCase) || destFull.StartsWith(srcFull.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    return Fail("Impossible de déplacer un dossier dans lui-même.");
                if (ContainsReparse(srcFull)) return Fail("Le dossier contient un lien (jonction ou symbole) : déplacement refusé.");
            }
            var ops = new List<(string SrcFull, string TargetFull, string TargetRel, bool IsDir, bool Replaced)>();
            if (mode == ConflictMode.Cancel)
            {
                // Tout est verifie avant d'executer quoi que ce soit.
                foreach (var srcFull in fulls)
                {
                    bool isDir = Directory.Exists(srcFull);
                    var name = Path.GetFileName(srcFull);
                    var srcParent = Path.GetDirectoryName(srcFull)!;
                    if (srcParent.Equals(destFull, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!PlanTarget(destFull, destRel, name, isDir, isSourceItself: false, mode, allowReplace: true,
                            out var targetFull, out var targetRel, out var replaced, out var planFailure))
                    {
                        if (planFailure != null) return planFailure;
                    }
                    ops.Add((srcFull, targetFull, targetRel, isDir, replaced));
                }
                foreach (var op in ops)
                {
                    if (op.IsDir) Directory.Move(op.SrcFull, op.TargetFull);
                    else File.Move(op.SrcFull, op.TargetFull);
                }
            }
            else
            {
                // Replace / KeepBoth : element par element pour que les noms " (2)" soient recalcules.
                foreach (var srcFull in fulls)
                {
                    bool isDir = Directory.Exists(srcFull);
                    var name = Path.GetFileName(srcFull);
                    var srcParent = Path.GetDirectoryName(srcFull)!;
                    if (srcParent.Equals(destFull, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!PlanTarget(destFull, destRel, name, isDir, isSourceItself: false, mode, allowReplace: true,
                            out var targetFull, out var targetRel, out var replaced, out var planFailure))
                    {
                        if (planFailure != null) return planFailure;
                    }
                    if (replaced) DeleteExisting(targetFull);
                    if (isDir) Directory.Move(srcFull, targetFull);
                    else File.Move(srcFull, targetFull);
                    ops.Add((srcFull, targetFull, targetRel, isDir, replaced));
                }
            }
            if (ops.Count == 0) return Ok("Élément(s) déjà dans ce dossier.", rels.Count > 0 ? rels[0] : "", 0);
            return Ok(ops.Count > 1 ? $"{ops.Count} éléments déplacés." : "Élément déplacé.", ops[^1].TargetRel, ops.Count);
        });
    }

    public static LocalFilesResultDto Copy(string root, IEnumerable<string>? rawPaths, string? destRelRaw, string? conflictRaw)
    {
        return Guard(() =>
        {
            if (!TryParseConflict(conflictRaw, out var mode)) return Fail("Mode de conflit invalide.");
            if (!TryResolve(root, destRelRaw ?? "", true, out var destFull, out var destRel, out var err)) return Fail(err);
            if (!Directory.Exists(destFull) || File.Exists(destFull)) return Fail("Dossier de destination introuvable.");
            var fulls = new List<string>();
            var rels = new List<string>();
            NormalizePaths(root, rawPaths, fulls, rels, out var failure);
            if (failure != null) return failure;
            foreach (var srcFull in fulls)
            {
                bool isDir = Directory.Exists(srcFull);
                if (isDir && ContainsReparse(srcFull)) return Fail("Le dossier contient un lien (jonction ou symbole) : copie refusée.");
                if (isDir && (destFull.Equals(srcFull, StringComparison.OrdinalIgnoreCase) || destFull.StartsWith(srcFull.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                    return Fail("Impossible de copier un dossier dans lui-même.");
            }
            var ops = new List<(string SrcFull, string TargetFull, string TargetRel, bool IsDir, bool Replaced)>();
            if (mode == ConflictMode.Cancel)
            {
                // Tous les conflits sont verifies avant de copier quoi que ce soit.
                foreach (var srcFull in fulls)
                {
                    bool isDir = Directory.Exists(srcFull);
                    var name = Path.GetFileName(srcFull);
                    bool selfPath = Path.Combine(destFull, name).Equals(srcFull, StringComparison.OrdinalIgnoreCase);
                    if (!PlanTarget(destFull, destRel, name, isDir, isSourceItself: selfPath, mode, allowReplace: true,
                            out var targetFull, out var targetRel, out var replaced, out var planFailure))
                    {
                        if (planFailure != null) return planFailure;
                    }
                    ops.Add((srcFull, targetFull, targetRel, isDir, replaced));
                }
                foreach (var op in ops)
                {
                    if (op.Replaced) DeleteExisting(op.TargetFull);
                    if (op.IsDir) CopyDirectory(op.SrcFull, op.TargetFull);
                    else File.Copy(op.SrcFull, op.TargetFull, false);
                }
            }
            else
            {
                // Replace / KeepBoth : element par element pour que les noms " (2)" soient recalcules.
                foreach (var srcFull in fulls)
                {
                    bool isDir = Directory.Exists(srcFull);
                    var name = Path.GetFileName(srcFull);
                    bool selfPath = Path.Combine(destFull, name).Equals(srcFull, StringComparison.OrdinalIgnoreCase);
                    if (!PlanTarget(destFull, destRel, name, isDir, isSourceItself: selfPath, mode, allowReplace: true,
                            out var targetFull, out var targetRel, out var replaced, out var planFailure))
                    {
                        if (planFailure != null) return planFailure;
                    }
                    if (replaced) DeleteExisting(targetFull);
                    if (isDir) CopyDirectory(srcFull, targetFull);
                    else File.Copy(srcFull, targetFull, false);
                    ops.Add((srcFull, targetFull, targetRel, isDir, replaced));
                }
            }
            return Ok(ops.Count > 0 ? $"{ops.Count} élément(s) copié(s)." : "Rien à copier.", ops.Count > 0 ? ops[^1].TargetRel : "", ops.Count);
        });
    }

    private static void CopyDirectory(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories))
        {
            if (IsReparse(dir)) throw new IOException("Lien refuse.");
            var rel = Path.GetRelativePath(src, dir);
            Directory.CreateDirectory(Path.Combine(dest, rel));
        }
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            if (IsReparse(file)) throw new IOException("Lien refuse.");
            var rel = Path.GetRelativePath(src, file);
            var target = Path.Combine(dest, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, false);
        }
    }

    // -----------------------------------------------------------------------
    // Activer / desactiver (suffixe .disabled sur les .dll / .jar)
    // -----------------------------------------------------------------------

    public static LocalFilesResultDto SetEnabled(string root, IEnumerable<string>? rawPaths, bool enabled, string? conflictRaw)
    {
        return Guard(() =>
        {
            if (!TryParseConflict(conflictRaw, out var mode)) return Fail("Mode de conflit invalide.");
            var fulls = new List<string>();
            var rels = new List<string>();
            NormalizePaths(root, rawPaths, fulls, rels, out var failure);
            if (failure != null) return failure;
            var renames = new List<(string OldFull, string OldRel, string NewName, bool IsDir)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const string suffix = ".disabled";
            foreach (var srcFull in fulls)
            {
                if (Directory.Exists(srcFull))
                {
                    if (ContainsReparse(srcFull)) return Fail("Le dossier contient un lien (jonction ou symbole) : opération refusée.");
                    foreach (var file in EnumerateFilesNoLinks(srcFull))
                    {
                        var fname = Path.GetFileName(file);
                        bool isDisabled = fname.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
                        var baseName = isDisabled ? fname[..^suffix.Length] : fname;
                        bool dll = baseName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                        bool jar = baseName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
                        if (!dll && !jar) continue;
                        if (enabled && !isDisabled) continue;
                        if (!enabled && isDisabled) continue;
                        var newName = enabled ? baseName : fname + suffix;
                        if (!IsSafeName(newName, out _, out var nErr)) return Fail(nErr);
                        if (!seen.Add(file)) continue;
                        renames.Add((file, Path.GetRelativePath(Path.GetFullPath(root), file), newName, false));
                    }
                }
                else
                {
                    var fname = Path.GetFileName(srcFull);
                    bool isDisabled = fname.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
                    if (enabled && !isDisabled) continue;
                    if (!enabled && isDisabled) continue;
                    var newName = enabled ? fname[..^suffix.Length] : fname + suffix;
                    if (!IsSafeName(newName, out _, out var nErr)) return Fail(nErr);
                    if (!seen.Add(srcFull)) continue;
                    renames.Add((srcFull, Path.GetRelativePath(Path.GetFullPath(root), srcFull), newName, false));
                }
            }
            if (renames.Count == 0)
                return Ok(enabled ? "Aucun fichier .dll ou .jar désactivé à activer." : "Aucun fichier .dll ou .jar actif à désactiver.", "", 0);
            var plans = new List<(string OldFull, string OldRel, string TargetFull, string TargetRel, bool Replaced)>();
            foreach (var r in renames)
            {
                var parentFull = Path.GetDirectoryName(r.OldFull)!;
                var rootFull = Path.GetFullPath(root);
                var parentRel = Path.GetRelativePath(rootFull, parentFull);
                if (parentRel == ".") parentRel = "";
                if (!PlanTarget(parentFull, parentRel, r.NewName, false, isSourceItself: string.Equals(r.OldFull, Path.Combine(parentFull, r.NewName), StringComparison.OrdinalIgnoreCase),
                        mode, allowReplace: true, out var targetFull, out var targetRel, out var replaced, out var planFailure))
                {
                    if (planFailure != null) return planFailure;
                }
                plans.Add((r.OldFull, r.OldRel, targetFull, targetRel, replaced));
            }
            int done = 0;
            foreach (var p in plans)
            {
                if (p.Replaced) DeleteExisting(p.TargetFull);
                File.Move(p.OldFull, p.TargetFull);
                done++;
            }
            return Ok(enabled ? $"{done} fichier(s) activé(s)." : $"{done} fichier(s) désactivé(s).", plans.Count > 0 ? plans[0].TargetRel : "", done);
        });
    }

    private static IEnumerable<string> EnumerateFilesNoLinks(string dirFull)
    {
        var stack = new Stack<string>();
        stack.Push(dirFull);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(dir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase); }
            catch { continue; }
            foreach (var entry in entries)
            {
                if (IsReparse(entry)) continue;
                if (Directory.Exists(entry)) stack.Push(entry);
                else yield return entry;
            }
        }
    }

    // -----------------------------------------------------------------------
    // Suppression vers la corbeille Windows (SHFileOperation, sans dialogue)
    // -----------------------------------------------------------------------

    public const uint FO_DELETE = 3;
    public const ushort FOF_SILENT = 0x0004;
    public const ushort FOF_NOCONFIRMATION = 0x0010;
    public const ushort FOF_ALLOWUNDO = 0x0040;
    public const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public IntPtr lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

    public static int SendToRecycleBin(string fullPath)
    {
        var buffer = Marshal.StringToHGlobalUni(Path.GetFullPath(fullPath) + "\0");
        try
        {
            var op = new SHFILEOPSTRUCT
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                pFrom = buffer,
                pTo = IntPtr.Zero,
                fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI),
                fAnyOperationsAborted = false,
                hNameMappings = IntPtr.Zero,
                lpszProgressTitle = IntPtr.Zero
            };
            return SHFileOperation(ref op);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static LocalFilesResultDto Delete(string root, IEnumerable<string>? rawPaths)
    {
        var fulls = new List<string>();
        var rels = new List<string>();
        var ignored = NormalizePaths(root, rawPaths, fulls, rels, out var failure);
        if (failure != null) return failure;
        // Retirer les doublons parents/enfants.
        var keep = new List<(string Full, string Rel)>();
        for (int i = 0; i < fulls.Count; i++)
        {
            bool covered = false;
            for (int j = 0; j < fulls.Count; j++)
            {
                if (i == j) continue;
                var parentPrefix = fulls[j].TrimEnd('\\') + "\\";
                if (fulls[i].StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase)) { covered = true; break; }
            }
            if (!covered) keep.Add((fulls[i], rels[i]));
        }
        int done = 0;
        var errors = new List<string>();
        foreach (var (full, rel) in keep)
        {
            if (Directory.Exists(full) && ContainsReparse(full)) { errors.Add(rel + " : lien refusé"); continue; }
            int code;
            try { code = SendToRecycleBin(full); }
            catch { code = -1; }
            if (code == 0) done++;
            else errors.Add(rel + " (0x" + code.ToString("X") + ")");
        }
        if (errors.Count == 0)
            return Ok(done > 1 ? $"{done} éléments envoyés dans la corbeille Windows." : "Élément envoyé dans la corbeille Windows.", keep.Count > 0 ? keep[0].Rel : "", done);
        var msg = "Suppression impossible : fichier verrouillé ou jeu en cours d'exécution. Ferme le jeu puis réessaie.";
        if (done > 0) msg = $"{done} élément(s) supprimé(s), {errors.Count} échec(s) : fichier verrouillé ou jeu en cours.";
        return new LocalFilesResultDto { Ok = false, Message = msg, Affected = done };
    }
}
