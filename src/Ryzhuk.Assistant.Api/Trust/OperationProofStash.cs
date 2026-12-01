using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>
/// The proven operation of a challenge, kept between the proof route and the route that runs the operation (TRUST10B1). The client sends only
/// a <c>challenge_id</c>; the engine's <see cref="OperationProof"/> never leaves the server. One use: a successful take removes it. It is handed out
/// only to the session that proved it and only for the operation text it was proven for (a refused take burns nothing), and it expires with the
/// challenge. The engine checks every one of these again when the proof is consumed; this is the lookup in front of it.
/// </summary>
public sealed class OperationProofStash(TimeProvider time)
{
    public const int MaxEntries = 256;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (OperationProof Proof, DateTimeOffset Expires)> _items = new(StringComparer.Ordinal);

    /// <summary>The same string the engine binds a proof to: one shared level for every bearer client, the session key for a panel session.</summary>
    public static string BindingOf(ITrustRequestContext request) => request.IsEphemeral ? "ephemeral:bearer" : "session:" + request.SessionKey;

    /// <summary>The latest proof of a challenge replaces the earlier ones (each factor proven adds to the same challenge).</summary>
    public void Put(OperationProof proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        var now = time.GetUtcNow();
        lock (_gate)
        {
            foreach (var expired in _items.Where(e => e.Value.Expires <= now).Select(e => e.Key).ToArray())
            {
                _items.Remove(expired);
            }

            while (_items.Count >= MaxEntries && !_items.ContainsKey(proof.ChallengeId))
            {
                _items.Remove(_items.MinBy(e => e.Value.Expires).Key);
            }

            _items[proof.ChallengeId] = (proof, proof.VerifiedAt + TrustDefaults.ChallengeLifetime);
        }
    }

    public OperationProof? TryTake(string? challengeId, string expectedTextSha256, string sessionBinding)
    {
        if (string.IsNullOrEmpty(challengeId))
        {
            return null;
        }

        lock (_gate)
        {
            if (!_items.TryGetValue(challengeId, out var item) || item.Expires <= time.GetUtcNow())
            {
                return null;
            }

            if (!string.Equals(item.Proof.SessionKey, sessionBinding, StringComparison.Ordinal) || !string.Equals(item.Proof.TransactionTextSha256, expectedTextSha256, StringComparison.Ordinal))
            {
                return null;
            }

            _items.Remove(challengeId);
            return item.Proof;
        }
    }
}
