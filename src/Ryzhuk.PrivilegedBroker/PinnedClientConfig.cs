using System.Text.Json;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>Source of the administrator-pinned client config; null means "no handover" (missing, unreadable, or a folder ACL wider than Administrators + SYSTEM).</summary>
public interface IPinnedConfigStore
{
    PinnedClientConfig? Read();
}

/// <summary>
/// Data root, port, install folder and expected signer of the one Core instance that may receive the HMAC key, written by
/// the installer in a folder writable only by Administrators and SYSTEM (spec 2026-10-27 §4, "Vincolo all'istanza" point 3).
/// </summary>
public sealed record PinnedClientConfig(string DataRoot, int Port, string InstallDir, string SignerThumbprint)
{
    /// <summary>Upper bound of the config text; anything longer is not a config this installer writes.</summary>
    public const int MaxLength = 16 * 1024;

    /// <summary>Strict parse: every field required with its JSON type, absolute paths, port 1-65535, hex thumbprint, no duplicate keys; anything else, and any exception while parsing, is null (never throws).</summary>
    public static PinnedClientConfig? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxLength)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetString(root, "dataRoot", out var dataRoot) || !IsAbsolutePath(dataRoot)
                || !TryGetString(root, "installDir", out var installDir) || !IsAbsolutePath(installDir)
                || !TryGetString(root, "signerThumbprint", out var signer) || !IsThumbprint(signer)
                || !root.TryGetProperty("port", out var portElement) || portElement.ValueKind != JsonValueKind.Number
                || !portElement.TryGetInt32(out var port) || port is < 1 or > 65535)
            {
                return null;
            }

            return new PinnedClientConfig(dataRoot, port, installDir, signer);
        }
#pragma warning disable CA1031 // fail closed: any parse failure (JsonException, and the ArgumentException/InvalidOperationException of a lone surrogate) is an invalid config.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        value = "";
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString() ?? "";
        return value.Length > 0;
    }

    private static bool IsAbsolutePath(string path) =>
        !path.Any(char.IsControl) && Path.IsPathFullyQualified(path);

    private static bool IsThumbprint(string value) =>
        value.Length is 40 or 64 && value.All(char.IsAsciiHexDigit);
}

/// <summary>
/// Reads the pinned config from a file. The folder ACL check is injected (Windows implementation in B2b); a missing or
/// unreadable file, a failing or negative ACL check and an invalid content all read as null (fail closed).
/// </summary>
public sealed class PinnedConfigFileStore(string path, Func<string, bool> isFolderAdminOnly) : IPinnedConfigStore
{
    public PinnedClientConfig? Read()
    {
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (folder is null || !isFolderAdminOnly(folder))
            {
                return null;
            }

            var info = new FileInfo(path);
            if (!info.Exists || info.Length > PinnedClientConfig.MaxLength * 4L)
            {
                return null;
            }

            return PinnedClientConfig.Parse(File.ReadAllText(path));
        }
#pragma warning disable CA1031 // fail closed: any failure to read or check the pinned config means no handover.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}
