using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Identity.Import;

public sealed record BundleFile(string RelativePath, string QuarantinePath, string Sha256, long Length);

public sealed record VerifiedBundle(string BundleHash, string InboxDir, IReadOnlyList<BundleFile> Files, IReadOnlyList<string> Skipped);

/// <summary>A total refusal of a bundle. The message carries the code and at most a printable-ASCII relative path (or an index), never file content.</summary>
public sealed class IdentityBundleException(string code, string? relativePath) : Exception(relativePath is null ? code : code + ": " + relativePath)
{
    public string Code { get; } = code;

    public string? RelativePath { get; } = relativePath;
}

/// <summary>
/// Verifies a bundle written by the migration tool and copies it into quarantine, before anything is parsed (spec: bundle intake). Every check is a total
/// refusal: one bad key, hash, link, denied name or secret refuses the whole bundle and nothing is copied. Nothing in a bundle is executed.
/// The bytes that were hashed and scanned are the bytes that are written; the copies are hashed again.
/// </summary>
public sealed class IdentityBundleIntake
{
    public const long MaxFileBytes = 1 * 1024 * 1024, MaxBundleBytes = 16 * 1024 * 1024;
    public const int MaxFiles = 500, MaxKeyLength = 240;
    public const string CoreFileName = "CARLO-CORE.md";

    /// <summary>The importer's own candidates file name: reserved at the bundle root (any case) so a bundle can never carry a file the importer writes elsewhere.</summary>
    public const string MemoryCandidatesFileName = "memory-candidates.json";
    private const string ManifestName = "MANIFEST.json";
    private const string FilesDirName = "files";

    /// <summary>Mirror of the <c>deny:</c> lines of the migration manifest. A glob without '/' is matched against every path segment (case-insensitive, '*' only).</summary>
    public static readonly IReadOnlyList<string> DenyGlobs =
        ["telegram.json", "token", "*.credentials*", ".credentials*", ".env", "*.log", "*.lock", "*.pid", "*.heartbeat", "STATO.json*", "__pycache__/**"];

    private static readonly char[] WindowsInvalid = ['<', '>', '"', '|', '?', '*'];
    private static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly AssistantDataPaths _paths;
    private readonly SecretRedactor _redactor;
    private readonly AuditLedger _audit;
    private readonly object _gate = new();

    /// <summary>Test seam: runs after the directory walk and before any read, so a test can model a drop folder that changes during intake.</summary>
    internal Action<string>? AfterWalk { get; set; }

    public IdentityBundleIntake(AssistantDataPaths paths, SecretRedactor redactor, AuditLedger audit)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(audit);
        _paths = paths;
        _redactor = redactor;
        _audit = audit;
    }

    /// <summary><paramref name="bundleName"/> is a single folder name under <see cref="AssistantDataPaths.IdentityImportDropDir"/>.</summary>
    /// <param name="beforeCopy">Runs with the verified bundle hash before ANY write to the inbox (the caller's own preconditions); an exception from it refuses the receive with nothing written and no received-audit.</param>
    public VerifiedBundle Receive(string bundleName, CancellationToken ct, Action<string>? beforeCopy = null)
    {
        VerifiedBundle bundle;
        bool created;
        try
        {
            (bundle, created) = ReceiveCore(bundleName, ct, beforeCopy);
        }
        catch (IdentityBundleException ex)
        {
            AuditRefusal(ex);
            throw;
        }

        try
        {
            _audit.Write(IdentityActors.Import, "identity.import.received", "ok", detail: bundle.BundleHash + " files=" + bundle.Files.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No audit row, no quarantined copy: an unaudited bundle must not wait in the inbox for a later phase. A folder that was already there
            // belongs to an earlier receive (and to the import that may still be open on it): it is never deleted here.
            if (created)
            {
                try
                {
                    Directory.Delete(bundle.InboxDir, recursive: true);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    // Best effort: the audit failure is still reported.
                }
            }

            throw new IdentityBundleException(IdentityCodes.AuditFailed, null);
        }

        return bundle;
    }

    private void AuditRefusal(IdentityBundleException refusal)
    {
        try
        {
            _audit.Write(IdentityActors.Import, "identity.import.refused", "deny", refusal.Code, detail: refusal.RelativePath ?? string.Empty);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The bundle is refused either way; a broken audit cannot turn a refusal into an acceptance.
        }
    }

    private (VerifiedBundle Bundle, bool Created) ReceiveCore(string bundleName, CancellationToken ct, Action<string>? beforeCopy)
    {
        var bundleDir = ResolveBundleDir(bundleName);
        var onDisk = Walk(bundleDir, ct);
        AfterWalk?.Invoke(bundleDir);
        var manifest = ReadManifest(bundleDir);
        long totalRead = 0;
        var keys = ValidateKeys(manifest.Files, bundleDir);
        var filesRoot = Path.Combine(bundleDir, FilesDirName);

        var listed = new HashSet<string>(keys.Select(k => k.Key), StringComparer.Ordinal);
        for (var i = 0; i < onDisk.Count; i++)
        {
            var key = onDisk[i].StartsWith(FilesDirName + "/", StringComparison.Ordinal) ? onDisk[i][(FilesDirName.Length + 1)..] : onDisk[i];
            var underFiles = onDisk[i] != key;
            if (!listed.Contains(key) || (!underFiles && key != CoreFileName) || (underFiles && key == CoreFileName))
            {
                throw new IdentityBundleException(IdentityBundleCodes.UnlistedFile, Shown(onDisk[i], i));
            }
        }

        foreach (var (key, index, _) in keys)
        {
            if (IsDenied(key))
            {
                throw new IdentityBundleException(IdentityBundleCodes.DeniedFile, Shown(key, index));
            }
        }

        var loaded = new List<(string Key, byte[] Bytes, string Sha)>();
        foreach (var (key, index, expected) in keys)
        {
            ct.ThrowIfCancellationRequested();
            var bytes = ReadVerified(key == CoreFileName ? bundleDir : filesRoot, key, Shown(key, index));
            totalRead += bytes.Length;
            if (totalRead > MaxBundleBytes)
            {
                throw new IdentityBundleException(IdentityBundleCodes.TooLarge, null);
            }

            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(sha, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new IdentityBundleException(IdentityBundleCodes.HashMismatch, Shown(key, index));
            }

            if (HasSecret(bytes))
            {
                throw new IdentityBundleException(IdentityBundleCodes.Secret, Shown(key, index));
            }

            loaded.Add((key, bytes, sha));
        }

        beforeCopy?.Invoke(manifest.Hash);
        return Copy(manifest.Hash, loaded, manifest.Skipped, ct);
    }

    private string ResolveBundleDir(string bundleName)
    {
        var drop = _paths.IdentityImportDropDir;
        if (string.IsNullOrEmpty(bundleName) || bundleName.Length > MaxKeyLength || bundleName is "." or ".." || bundleName.Any(c => c is '/' or '\\' or ':' || char.IsControl(c))
            || Path.IsPathRooted(bundleName) || PathScope.IsDangerousRawPath(bundleName) || !PathScope.IsWithin(drop, drop, bundleName, out var dir)
            || string.Equals(dir, Path.GetFullPath(drop), StringComparison.Ordinal))
        {
            throw new IdentityBundleException(IdentityBundleCodes.BadPath, null);
        }

        return Directory.Exists(dir) ? dir : throw new IdentityBundleException(IdentityBundleCodes.NotFound, null);
    }

    /// <summary>Every file under the bundle as a '/' relative path (the manifest excluded). A reparse point anywhere refuses the bundle; the caps are applied while walking.</summary>
    private static List<string> Walk(string bundleDir, CancellationToken ct)
    {
        var found = new List<string>();
        var pending = new Stack<DirectoryInfo>();
        var root = new DirectoryInfo(bundleDir);
        if (IsLink(root))
        {
            throw new IdentityBundleException(IdentityBundleCodes.Symlink, null);
        }

        pending.Push(root);
        long total = 0;
        var dirs = 0;
        while (pending.Count > 0)
        {
            foreach (var info in pending.Pop().EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(bundleDir, info.FullName).Replace('\\', '/');
                if (IsLink(info))
                {
                    throw new IdentityBundleException(IdentityBundleCodes.Symlink, Shown(rel, found.Count));
                }

                if (info is DirectoryInfo dir)
                {
                    pending.Push(dir);
                    dirs++;
                }
                else if (info is FileInfo file)
                {
                    // Before any open: a named pipe, socket or device would block the reader (or leak a device); the real type is asked of the OS, never of the attributes.
                    if (!RegularFileGuard.IsRegularFile(file.FullName))
                    {
                        throw new IdentityBundleException(IdentityBundleCodes.BadPath, Shown(rel, found.Count));
                    }

                    total += file.Length;
                    if (file.Length > MaxFileBytes || total > MaxBundleBytes + MaxFileBytes)
                    {
                        throw new IdentityBundleException(IdentityBundleCodes.TooLarge, Shown(rel, found.Count));
                    }

                    if (rel != ManifestName)
                    {
                        found.Add(rel);
                    }
                }

                if (found.Count > MaxFiles || dirs > MaxFiles)
                {
                    throw new IdentityBundleException(IdentityBundleCodes.TooLarge, null);
                }
            }
        }

        // Cap on the bundle payload (the manifest, already capped by the per-file limit, is not payload).
        return total - (File.Exists(Path.Combine(bundleDir, ManifestName)) ? new FileInfo(Path.Combine(bundleDir, ManifestName)).Length : 0) > MaxBundleBytes
            ? throw new IdentityBundleException(IdentityBundleCodes.TooLarge, null)
            : found;
    }

    private static bool IsLink(FileSystemInfo info) => (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null;

    private sealed record Manifest(string Hash, IReadOnlyList<KeyValuePair<string, string>> Files, IReadOnlyList<string> Skipped);

    private static Manifest ReadManifest(string bundleDir)
    {
        if (!File.Exists(Path.Combine(bundleDir, ManifestName)))
        {
            throw new IdentityBundleException(IdentityBundleCodes.ManifestInvalid, null);
        }

        // Same guard, link re-check and size cap as a payload file: the manifest may change after the walk.
        var manifestBytes = ReadVerified(bundleDir, ManifestName, ManifestName);
        try
        {
            using var doc = JsonDocument.Parse(manifestBytes, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Object)
            {
                throw new IdentityBundleException(IdentityBundleCodes.ManifestInvalid, null);
            }

            var listed = new List<KeyValuePair<string, string>>();
            foreach (var p in files.EnumerateObject())
            {
                var hash = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null;
                if (hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit))
                {
                    throw new IdentityBundleException(IdentityBundleCodes.ManifestInvalid, null);
                }

                listed.Add(new(p.Name, hash));
                if (listed.Count > MaxFiles)
                {
                    throw new IdentityBundleException(IdentityBundleCodes.TooLarge, null);
                }
            }

            var skipped = root.TryGetProperty("skipped", out var s) && s.ValueKind == JsonValueKind.Array
                ? s.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Take(MaxFiles).ToList()
                : [];
            // Hashed as sorted pairs, not as a JSON object: the shared serializer options are case-insensitive and would merge keys such as A.md and a.md.
            var pairs = listed.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new[] { x.Key, x.Value.ToLowerInvariant() }).ToArray();
            return new Manifest(CanonicalJson.Sha256Hex(new { files = pairs, skipped }), listed, skipped);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            throw new IdentityBundleException(IdentityBundleCodes.ManifestInvalid, null);
        }
    }

    private List<(string Key, int Index, string Sha)> ValidateKeys(IReadOnlyList<KeyValuePair<string, string>> files, string bundleDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<(string, int, string)>();
        for (var i = 0; i < files.Count; i++)
        {
            var key = files[i].Key;
            if (!IsValidKey(key) || !seen.Add(TextFolding.Fold(key)))
            {
                throw new IdentityBundleException(IdentityBundleCodes.BadPath, Shown(key, i));
            }

            var inbox = Path.Combine(_paths.IdentityInboxDir, "x");
            var root = key == CoreFileName ? bundleDir : Path.Combine(bundleDir, FilesDirName);
            if (!PathScope.IsWithin(root, root, key, out _) || !PathScope.IsWithin(inbox, inbox, key, out _))
            {
                throw new IdentityBundleException(IdentityBundleCodes.BadPath, Shown(key, i));
            }

            result.Add((key, i, files[i].Value));
        }

        return result;
    }

    /// <summary>Control, format (bidi overrides, zero-width), separator and private-use characters never belong in a file name.</summary>
    private static bool IsUnsafeChar(char c) => char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
        or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.PrivateUse;

    private static bool IsValidKey(string key)
    {
        if (key.Length is 0 or > MaxKeyLength || key[0] == '/' || string.Equals(key, MemoryCandidatesFileName, StringComparison.OrdinalIgnoreCase) || key.Any(c => c is '\\' or ':' || IsUnsafeChar(c) || WindowsInvalid.Contains(c)) || PathScope.IsDangerousRawPath(key))
        {
            return false;
        }

        try
        {
            StrictUtf8.GetByteCount(key);
        }
        catch (EncoderFallbackException)
        {
            return false;
        }

        // Composed and decomposed spellings (or compatibility forms) of one name are not told apart by a case fold, and the host cannot normalize
        // (invariant globalization): a key holding a combining mark or any NFKC compatibility code point is refused instead of normalized.
        foreach (var rune in key.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark
                or System.Globalization.UnicodeCategory.EnclosingMark || NfkcCompatibilityTable.Contains(rune.Value))
            {
                return false;
            }
        }

        foreach (var segment in key.Split('/'))
        {
            var name = segment.Split('.')[0].TrimEnd(' ');
            if (segment.Length == 0 || segment is "." or ".." || segment[^1] is '.' or ' ' || Reserved.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDenied(string key)
    {
        var segments = key.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            foreach (var glob in DenyGlobs)
            {
                var isDir = glob.EndsWith("/**", StringComparison.Ordinal);
                if (isDir ? i < segments.Length - 1 && Wildcard(glob[..^3], segments[i]) : !glob.Contains('/', StringComparison.Ordinal) && Wildcard(glob, segments[i]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Case-insensitive match where '*' stands for any run of characters.</summary>
    private static bool Wildcard(string glob, string text)
    {
        var parts = glob.Split('*');
        if (!text.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var pos = parts[0].Length;
        for (var i = 1; i < parts.Length - 1; i++)
        {
            var at = text.IndexOf(parts[i], pos, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                return false;
            }

            pos = at + parts[i].Length;
        }

        return parts.Length == 1 ? text.Length == parts[0].Length : text.Length - pos >= parts[^1].Length && text.EndsWith(parts[^1], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Re-resolves the real path right before reading (a link swapped in after the walk is caught) and reads the file once.</summary>
    private static byte[] ReadVerified(string root, string key, string shown)
    {
        if (!PathScope.IsWithin(root, root, key, out var real))
        {
            throw new IdentityBundleException(IdentityBundleCodes.BadPath, shown);
        }

        if (!File.Exists(real))
        {
            throw new IdentityBundleException(IdentityBundleCodes.HashMismatch, shown); // listed but absent
        }

        if (!RegularFileGuard.IsRegularFile(real))
        {
            throw new IdentityBundleException(IdentityBundleCodes.BadPath, shown);
        }

        try
        {
            using var stream = new FileStream(real, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxFileBytes)
            {
                throw new IdentityBundleException(IdentityBundleCodes.TooLarge, shown);
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new IdentityBundleException(IdentityBundleCodes.HashMismatch, shown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IdentityBundleException(IdentityBundleCodes.BadPath, shown);
        }
    }

    private bool HasSecret(byte[] bytes)
    {
        // A UTF-16 file would hide a secret from a UTF-8 scan: when a byte order mark says so, scan it as UTF-16 too.
        var views = new List<string> { Encoding.UTF8.GetString(bytes) };
        // UTF-16 or UTF-32 text without a byte order mark puts a NUL between the ASCII characters of a secret: scan a copy with every NUL removed as well.
        if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            views.Add(Encoding.UTF8.GetString(bytes.Where(b => b != 0).ToArray()));
        }

        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
        {
            views.Add(new UnicodeEncoding(bytes[0] == 0xFE, true).GetString(bytes));
        }

        try
        {
            return views.Any(v =>
            {
                var scan = _redactor.RedactChunked(v);
                return !scan.Complete || !string.Equals(scan.Text, v, StringComparison.Ordinal);
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return true; // an unreliable scan counts as a hit: fail closed
        }
    }

    /// <summary>The folder is content-addressed: when it already exists it is verified file by file against the verified bytes and KEPT (never replaced, so extra files an open import wrote there survive).</summary>
    private (VerifiedBundle Bundle, bool Created) Copy(string bundleHash, List<(string Key, byte[] Bytes, string Sha)> loaded, IReadOnlyList<string> skipped, CancellationToken ct)
    {
        var inboxRoot = _paths.IdentityInboxDir;
        Directory.CreateDirectory(inboxRoot);
        var final = Path.Combine(inboxRoot, bundleHash);
        var stage = Path.Combine(inboxRoot, bundleHash + ".part-" + Guid.NewGuid().ToString("N"));
        var files = new List<BundleFile>();
        var created = true;
        try
        {
            Directory.CreateDirectory(stage);
            for (var i = 0; i < loaded.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (key, bytes, sha) = loaded[i];
                var rel = key.Replace('/', Path.DirectorySeparatorChar);
                if (!PathScope.IsWithin(final, final, key, out var target) || !PathScope.IsWithin(stage, stage, key, out var staged))
                {
                    throw new IdentityBundleException(IdentityBundleCodes.BadPath, Shown(key, i));
                }

                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                File.WriteAllBytes(staged, bytes);
                if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(staged))), sha, StringComparison.Ordinal))
                {
                    throw new IdentityBundleException(IdentityBundleCodes.HashMismatch, Shown(key, i));
                }

                files.Add(new BundleFile(key, Path.Combine(final, rel), sha, bytes.Length));
            }

            lock (_gate)
            {
                if (Directory.Exists(final) || File.Exists(final))
                {
                    VerifyExisting(final, loaded);
                    created = false;
                }
                else
                {
                    Directory.Move(stage, final);
                }
            }
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                try
                {
                    Directory.Delete(stage, recursive: true);
                }
                catch (IOException)
                {
                    // Best effort: a leftover staging folder is never read as a bundle.
                }
            }
        }

        return (new VerifiedBundle(bundleHash, final, files, skipped), created);
    }

    private static void VerifyExisting(string final, List<(string Key, byte[] Bytes, string Sha)> loaded)
    {
        if (!Directory.Exists(final) || IsLink(new DirectoryInfo(final)))
        {
            throw new IdentityBundleException(IdentityBundleCodes.Symlink, null);
        }

        for (var i = 0; i < loaded.Count; i++)
        {
            var (key, _, sha) = loaded[i];
            var path = Path.Combine(final, key.Replace('/', Path.DirectorySeparatorChar));
            var info = new FileInfo(path);
            if (!PathScope.IsWithin(final, final, key, out _) || !info.Exists || IsLink(info) || info.Length > MaxFileBytes)
            {
                throw new IdentityBundleException(IdentityBundleCodes.InboxMismatch, Shown(key, i));
            }

            string actual;
            try
            {
                actual = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IdentityBundleException(IdentityBundleCodes.InboxMismatch, Shown(key, i));
            }

            if (!string.Equals(actual, sha, StringComparison.Ordinal))
            {
                throw new IdentityBundleException(IdentityBundleCodes.InboxMismatch, Shown(key, i));
            }
        }
    }

    /// <summary>A key or path shown in a message only when it is printable ASCII; otherwise its index (a hostile name is never echoed).</summary>
    private static string Shown(string? text, int index) =>
        text is { Length: > 0 and <= MaxKeyLength } && text.All(c => c is >= ' ' and <= '~') ? text : "#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
