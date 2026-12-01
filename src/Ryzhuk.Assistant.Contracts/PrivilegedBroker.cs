using Microsoft.Win32.SafeHandles;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Protocol <c>rz.api.privileged_broker</c> 1.0 (spec 2026-10-27-broker-uia-design §4).</summary>
public static class BrokerProtocol
{
    public const string Version = "rz.api.privileged_broker/1.0";
}

/// <summary>One request to the privileged broker; <see cref="Signature"/> is base64 HMAC-SHA256 over the canonical form of the other fields.</summary>
public sealed record BrokerRequest(
    string Version,
    string Operation,
    IReadOnlyDictionary<string, string> Args,
    string LeaseId,
    string Nonce,
    DateTimeOffset IssuedAt,
    string Signature);

/// <summary>Outcome of validation; <see cref="Reason"/> is one of the fixed reject codes when <see cref="Ok"/> is false.</summary>
public sealed record BrokerValidation(bool Ok, string? Reason);

/// <summary>Who serves the other end of the broker pipe (spec §4, "Autenticazione del server della pipe"); checked before any request is sent.</summary>
public interface IPipePeerIdentity
{
    BrokerPeerCheck CheckServer(SafePipeHandle pipe);
}

/// <summary>Outcome of the pipe server check: <see cref="Ok"/> only for <see cref="Accepted"/>; otherwise <see cref="Reason"/> is a fixed reject code.</summary>
public sealed record BrokerPeerCheck
{
    public const string NotSystem = "server_not_system";
    public const string WrongImage = "server_wrong_image";
    public const string Gone = "server_gone";

    public static readonly BrokerPeerCheck Accepted = new((string?)null);

    private BrokerPeerCheck(string? reason) => Reason = reason;

    public string? Reason { get; }

    public bool Ok => Reason is null;

    public static BrokerPeerCheck Reject(string reason) =>
        new(reason is NotSystem or WrongImage or Gone ? reason : throw new ArgumentOutOfRangeException(nameof(reason)));
}
