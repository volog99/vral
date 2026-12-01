using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST10B1: the Api-side stash of a proven operation: single use, bound to the proving session and to the text, expiring with the challenge.</summary>
public sealed class OperationProofStashTests
{
    private const string Session = "session:panel:aaa";
    private const string Text = "abc123";
    private readonly MutableClock _clock = new();

    private OperationProof Proof(string id = "c1", string session = Session, string text = Text) =>
        new(id, session, text, FactorSet.Of(FactorId.A, FactorId.B), Place.Casa, _clock.GetUtcNow());

    [Fact]
    public void Take_IsSingleUse()
    {
        var stash = new OperationProofStash(_clock);
        stash.Put(Proof());

        Assert.NotNull(stash.TryTake("c1", Text, Session));
        Assert.Null(stash.TryTake("c1", Text, Session));
    }

    [Fact]
    public void OtherSession_GetsNothing_AndTheProofIsNotBurned()
    {
        var stash = new OperationProofStash(_clock);
        stash.Put(Proof());

        Assert.Null(stash.TryTake("c1", Text, "session:panel:bbb"));
        Assert.Null(stash.TryTake("c1", Text, "ephemeral:bearer"));
        Assert.NotNull(stash.TryTake("c1", Text, Session));
    }

    [Fact]
    public void OtherPayloadHash_GetsNothing_AndTheProofIsNotBurned()
    {
        var stash = new OperationProofStash(_clock);
        stash.Put(Proof());

        Assert.Null(stash.TryTake("c1", "other-hash", Session));
        Assert.NotNull(stash.TryTake("c1", Text, Session));
    }

    [Fact]
    public void ExpiresWithTheChallenge()
    {
        var stash = new OperationProofStash(_clock);
        stash.Put(Proof());
        _clock.Advance(TrustDefaults.ChallengeLifetime - TimeSpan.FromSeconds(1));
        Assert.NotNull(stash.TryTake("c1", Text, Session));

        stash.Put(Proof());
        _clock.Advance(TrustDefaults.ChallengeLifetime);
        Assert.Null(stash.TryTake("c1", Text, Session));
    }

    [Fact]
    public void Put_ForTheSameChallenge_KeepsTheLatest_AndTheCountIsCapped()
    {
        var stash = new OperationProofStash(_clock);
        stash.Put(Proof(text: "first"));
        stash.Put(Proof(text: Text));
        Assert.Null(stash.TryTake("c1", "first", Session));
        Assert.NotNull(stash.TryTake("c1", Text, Session));

        for (var i = 0; i < OperationProofStash.MaxEntries + 10; i++)
        {
            stash.Put(Proof(id: "n" + i));
        }

        Assert.Null(stash.TryTake("n0", Text, Session));
        Assert.NotNull(stash.TryTake("n" + (OperationProofStash.MaxEntries + 9), Text, Session));
    }

    [Fact]
    public void UnknownOrOversizeChallengeId_GetsNothing()
    {
        var stash = new OperationProofStash(_clock);
        Assert.Null(stash.TryTake(null, Text, Session));
        Assert.Null(stash.TryTake(new string('x', 5000), Text, Session));
    }
}
