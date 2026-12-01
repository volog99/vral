using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tray;

/// <summary>Supplies the owner bearer token. The value must never be logged, displayed, put in a URL or persisted by callers.</summary>
public interface ITrayTokenSource
{
    /// <summary>The current token, or null when it is not available. Never creates or rotates anything.</summary>
    string? TryGetToken();
}

/// <summary>
/// Reads the host's protected <c>owner.token</c> (DPAPI, current user) through <see cref="OwnerTokenStore.TryReadToken"/>:
/// read-only, so the tray can never create a token or rotate it. Read on every call so a rotated token is picked up.
/// </summary>
public sealed class OwnerTokenFileSource : ITrayTokenSource
{
    private readonly string _path;

    public OwnerTokenFileSource(string path)
    {
        _path = path;
    }

    /// <summary>Token file of the data root (honours RYZHUK_ASSISTANT_DATA); creates no folder.</summary>
    public static OwnerTokenFileSource FromEnvironment() =>
        new(Path.Combine(AssistantDataPaths.ResolveRootDirectory(), AssistantDataPaths.OwnerTokenFileName));

    public string? TryGetToken() => OwnerTokenStore.TryReadToken(_path);
}
