namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>Why a check id does or does not name a usable required check (TASK-009).</summary>
public enum RequiredCheckResolution
{
    /// <summary>The id names a literal, container-sandboxed allowlist entry without network access.</summary>
    Resolved,

    /// <summary>No entry of the repository carries this id.</summary>
    Unknown,

    /// <summary>The entry runs on the host or with <c>network: "install"</c> (or its repository has no container image): never a check.</summary>
    NotSandboxed,

    /// <summary>The entry has a placeholder argument (<c>&lt;value&gt;</c>, <c>&lt;path&gt;</c>, <c>&lt;enum:…&gt;</c>): a check is a fixed command line.</summary>
    NotLiteral,
}

/// <summary>
/// Resolves a required-check id (TASK-009) to an allowlist entry of a repository. A check runs code the agent wrote, so the
/// only entries that qualify run inside the digest-pinned container with no network and take no caller-supplied argument.
/// Used at submit time (to refuse a bad id) and again at run time (the allowlist may have changed since the approval).
/// </summary>
public static class RequiredCheckResolver
{
    public static RequiredCheckResolution Resolve(CommandAllowlistRepository repository, string checkId, out CommandAllowlistEntry? entry)
    {
        ArgumentNullException.ThrowIfNull(repository);
        entry = repository.Commands.FirstOrDefault(c => string.Equals(c.Id, checkId, StringComparison.Ordinal));
        if (entry is null)
        {
            return RequiredCheckResolution.Unknown;
        }

        if (!string.Equals(entry.Sandbox, "container", StringComparison.Ordinal)
            || string.Equals(entry.Network, "install", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(repository.ContainerImage))
        {
            entry = null;
            return RequiredCheckResolution.NotSandboxed;
        }

        if (entry.Args.Any(IsPlaceholder))
        {
            entry = null;
            return RequiredCheckResolution.NotLiteral;
        }

        return RequiredCheckResolution.Resolved;
    }

    /// <summary>Any <c>&lt;…&gt;</c> argument is treated as a placeholder, not only the three the matcher knows (conservative).</summary>
    private static bool IsPlaceholder(string arg) => arg.StartsWith('<') && arg.EndsWith('>');
}
