namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// Verifica di scope su PERCORSO REALE (T-061; stesso principio della revisione
/// del Direttore su T-016 per <see cref="Runtime.LocalTools"/>, duplicato qui
/// deliberatamente per tenere il Broker/Worktree Manager indipendenti dal modulo
/// Missions esistente — nessuna dipendenza incrociata, nessun rischio di conflitto
/// con chi tocca <c>LocalTools</c> in parallelo su T-019b3): un link simbolico, una
/// junction NTFS o un mount point dentro una radice consentita puo' puntare fuori;
/// la verifica cammina componente per componente e risolve ogni link con
/// <see cref="FileSystemInfo.ResolveLinkTarget"/> (segue l'intera catena in una
/// chiamata) prima di confrontare col percorso reale della radice (anch'essa risolta).
/// </summary>
internal static class PathScope
{
    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>True se <paramref name="path"/> (assoluto o relativo a <paramref name="baseDir"/>) risolve, sul percorso REALE, dentro <paramref name="root"/> (anch'essa risolta). <paramref name="resolvedPath"/> e' il percorso reale risultante, da usare per l'I/O successivo (mai il percorso testuale originale).</summary>
    public static bool IsWithin(string root, string baseDir, string path, out string resolvedPath)
    {
        resolvedPath = "";
        if (string.IsNullOrWhiteSpace(path) || IsDangerousRawPath(path))
        {
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(baseDir, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (!TryResolveRealPath(fullPath, out var realPath) || !TryResolveRealPath(Path.GetFullPath(root), out var realRoot))
        {
            return false;
        }

        if (!realPath.Equals(realRoot, StringComparison.Ordinal) && !realPath.StartsWith(realRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return false;
        }

        resolvedPath = realPath;
        return true;
    }

    /// <summary>Rifiuta a priori: percorsi UNC/device path (comprese le varianti con '/' al posto di '\', es. <c>//host/share</c> o <c>/??/</c>: senza normalizzare prima del confronto, quelle varianti superavano il controllo su <c>StartsWith(@"\\")</c> ed erano poi risolte da .NET/dal SO come UNC/NT device path — T-061 IMPORTANTE I4), flussi dati alternativi (ADS), nomi riservati di Windows e qualunque componente di percorso che sia <c>.git</c> (revisione T-061 B1: i tool fs.* di una missione non toccano MAI il repository git del worktree — solo il Broker, con <c>git</c> esplicito, ci lavora), qualunque sia il SO ospite.</summary>
    public static bool IsDangerousRawPath(string path)
    {
        var normalized = path.Replace('/', '\\');
        if (normalized.StartsWith(@"\\", StringComparison.Ordinal) || normalized.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return true;
        }

        if (HasAlternateDataStreamMarker(path))
        {
            return true;
        }

        foreach (var segment in path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            var dot = segment.IndexOf('.');
            var name = dot >= 0 ? segment[..dot] : segment;
            if (ReservedWindowsNames.Contains(name))
            {
                return true;
            }

            if (IsGitPathSegment(segment))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True se il componente di percorso e' <c>.git</c> — case-insensitive, e comprensivo delle varianti Windows usate per aggirare un confronto letterale: punto/spazio finale (NTFS/Win32 li ignora silenziosamente nella risoluzione del percorso, es. <c>.git.</c> o <c>.git </c>) e il nome breve 8.3 <c>GIT~1</c> che il filesystem puo' generare per <c>.git</c>.</summary>
    private static bool IsGitPathSegment(string segment)
    {
        var trimmed = segment.TrimEnd('.', ' ');
        return string.Equals(trimmed, ".git", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "GIT~1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasAlternateDataStreamMarker(string path)
    {
        var isDriveLetter = path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';
        var searchStart = isDriveLetter ? 2 : 0;
        return path.IndexOf(':', searchStart) >= 0;
    }

    /// <summary>Risolve un percorso assoluto al suo percorso reale, componente per componente, seguendo ogni link (vedi commento di classe).</summary>
    public static bool TryResolveRealPath(string fullyQualifiedPath, out string realPath)
    {
        var remainingLinks = MaxLinkResolutions;
        return TryResolveRealPath(fullyQualifiedPath, 0, ref remainingLinks, out realPath);
    }

    private const int MaxLinkDepth = 16;

    /// <summary>Per-call budget of resolved links: the depth cap bounds nesting only, not the total work of a fan-out of links (k^depth).</summary>
    private const int MaxLinkResolutions = 256;

    private static bool TryResolveRealPath(string fullyQualifiedPath, int depth, ref int remainingLinks, out string realPath)
    {
        realPath = fullyQualifiedPath;
        if (depth > MaxLinkDepth)
        {
            return false;
        }

        try
        {
            var root = Path.GetPathRoot(fullyQualifiedPath) ?? "";
            var relative = fullyQualifiedPath[root.Length..];
            var segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

            var current = string.IsNullOrEmpty(root) ? Path.DirectorySeparatorChar.ToString() : root;
            var stillExists = true;

            foreach (var segment in segments)
            {
                var candidate = Path.Combine(current, segment);
                if (stillExists && (Directory.Exists(candidate) || File.Exists(candidate)))
                {
                    FileSystemInfo info = Directory.Exists(candidate) ? new DirectoryInfo(candidate) : new FileInfo(candidate);
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null)
                    {
                        current = candidate;
                    }
                    else if (--remainingLinks < 0)
                    {
                        // Global step budget spent: fail closed instead of walking an attacker-shaped link maze.
                        return false;
                    }
                    else if (TryResolveRealPath(target.FullName, depth + 1, ref remainingLinks, out var resolvedTarget))
                    {
                        // The link target may itself cross directory links: resolve it component by component too.
                        current = resolvedTarget;
                    }
                    else
                    {
                        return false;
                    }
                }
                else
                {
                    stillExists = false;
                    current = Path.Combine(current, segment);
                }
            }

            realPath = current;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
