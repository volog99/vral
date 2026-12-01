namespace Ryzhuk.Assistant.Core.Security.Egress;

/// <summary>
/// SEC1-S4 (E4): configuration of the output egress filter, section <c>Security:Egress</c>. The default is EMPTY: every external host is
/// neutralised until the owner lists one. An entry allows that host and its subdomains (never a host that merely ends with the same letters).
/// </summary>
public sealed class EgressOptions
{
    public const string Section = "Security:Egress";

    public IReadOnlyList<string> AllowedHosts { get; init; } = [];
}
