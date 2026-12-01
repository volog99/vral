using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Identity;

namespace Ryzhuk.Assistant.Tests.Identity;

internal static class IdentityTestSupport
{
    public static readonly DateTimeOffset At = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    public static SecretRedactor Redactor() =>
        SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));

    public static Provenance Owner() => new(ProvenanceKind.Owner, null, null, false);

    public static IdentityEntry Entry(string text = "Risponde in modo calmo", string why = "Il titolare lo preferisce", IdentityLayer layer = IdentityLayer.Character,
        EpistemicLevel level = EpistemicLevel.Observed, string[]? scope = null, Provenance? provenance = null, EvidenceRef[]? evidence = null, string id = "e1") =>
        new(id, layer, text, why, level, scope ?? ["chat"], provenance ?? Owner(), evidence ?? [], At, null, string.Empty);

    public static IdentityEntry Hashed(IdentityEntry e) => e with { ContentHash = IdentityHashing.ContentHash(e) };

    public static ProposalOp AddOp(int n) => new(ProposalOpKind.Add, null, Entry(id: "e" + n), "motivo");
}
