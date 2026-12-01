namespace Ryzhuk.Assistant.Tests;

/// <summary>Pulizia delle cartelle temporanee dei test, anche su Windows.</summary>
internal static class TestDirectories
{
    /// <summary>
    /// Reads a file a running host may still be appending to (the audit log). The ledger writer holds it open for writing, so
    /// <see cref="File.ReadAllText(string)"/> (share mode Read) fails on Windows with "being used by another process".
    /// </summary>
    public static string ReadSharedText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The lines of a file a running host may still be appending to, split like <see cref="File.ReadAllLines(string)"/>.</summary>
    public static string[] ReadSharedLines(string path)
    {
        var lines = new List<string>();
        using var reader = new StringReader(ReadSharedText(path));
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return [.. lines];
    }

    /// <summary>
    /// Cancella una cartella con tutto il contenuto. Su Windows git scrive gli oggetti
    /// di <c>.git/objects</c> in sola lettura e <see cref="Directory.Delete(string, bool)"/>
    /// fallisce con <see cref="UnauthorizedAccessException"/>: si toglie prima l'attributo.
    /// </summary>
    public static void DeleteRecursive(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        // Windows (CI windows-latest, 29/09): il pool di connessioni di Microsoft.Data.Sqlite
        // puo' tenere aperto assistant.db anche dopo lo spegnimento dell'host, e un file
        // appena scritto puo' restare bloccato per qualche millisecondo. Si svuotano i pool e
        // si riprova brevemente, invece di far fallire un test per un blocco transitorio.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Reparse points (symlinks, junctions) are not followed: a link loop made by a test would never end, and the target is not ours to touch.
                var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var file in Directory.EnumerateFiles(path, "*", options))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(path, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 10)
            {
                Thread.Sleep(100 * attempt);
            }
        }
    }

    /// <summary>
    /// Copies a directory tree (a git template repository built once per test class) to a new, not yet existing directory, so
    /// that each test gets its own repository without re-running the git commands that built it. Attributes (the read-only git
    /// objects) are kept; reparse points are refused because a template never contains one.
    /// </summary>
    public static void CopyRecursive(string source, string destination)
    {
        if (Directory.Exists(destination))
        {
            throw new IOException($"The copy destination already exists: {destination}");
        }

        Directory.CreateDirectory(destination);
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"A template must not contain a reparse point: {entry.FullName}");
            }

            var target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo directory)
            {
                CopyRecursive(directory.FullName, target);
            }
            else
            {
                File.Copy(entry.FullName, target);
            }
        }
    }

    /// <summary>
    /// Replaces a file with a directory of the same name, so that every later append to it fails (tests of audit-write failures).
    /// Fixture setup, not an assertion: on Windows a background append of a running host can hold the file for a moment and
    /// <see cref="File.Delete(string)"/> then throws a sharing violation (CI windows-latest 2026-10-22), so the delete is retried briefly.
    /// </summary>
    public static void ReplaceFileWithDirectory(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Delete(path);
                Directory.CreateDirectory(path);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(50);
            }
        }
    }
}
