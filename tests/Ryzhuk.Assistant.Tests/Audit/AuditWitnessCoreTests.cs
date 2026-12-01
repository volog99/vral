using System.Security.Cryptography;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Audit.Witness;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITANCHOR2B (W2a): add-checkpoint and status over a per-SID state with compare-and-swap; every input is hostile.</summary>
public sealed class AuditWitnessCoreTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";
    private const string KeyName = "ryzhuk-audit/test";
    private const string Origin = "ryzhuk-audit/node-1";
    private const long Now = 1_800_000_000;

    private const string WitnessName = "ryzhuk-witness/test";

    private readonly Key _key = Key.Create(SignatureAlgorithm.Ed25519);
    private readonly Key _witness = Key.Create(SignatureAlgorithm.Ed25519, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });
    private readonly InMemoryAuditWitnessStore _store = new();

    private sealed class FixedClock(long unix) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(unix);
    }

    private sealed class FaultyStore(IAuditWitnessStore inner, bool throwOnRead, bool throwOnReplace, bool loseCas) : IAuditWitnessStore
    {
        public AuditWitnessState? Read(string sid) => throwOnRead ? throw new IOException("read") : inner.Read(sid);

        public bool TryReplace(string sid, long expectedVersion, AuditWitnessState next)
            => throwOnReplace ? throw new IOException("replace") : !loseCas && inner.TryReplace(sid, expectedVersion, next);
    }

    /// <summary>Models a concurrent winner: its write lands in the inner store, then this caller's replace reports a lost swap.</summary>
    private sealed class WinnerStore(InMemoryAuditWitnessStore inner, string sid, Func<AuditWitnessState, AuditWitnessState> winner) : IAuditWitnessStore
    {
        public AuditWitnessState? Read(string s) => inner.Read(s);

        public bool TryReplace(string s, long expectedVersion, AuditWitnessState next)
        {
            var current = inner.Read(sid)!;
            Assert.True(inner.TryReplace(sid, current.Version, winner(current)));
            return false;
        }
    }

    private static string Mac(int i) => Convert.ToHexStringLower(SHA256.HashData([(byte)i]));

    private static (long Seq, string MacHex)[] Rows(long first, int count)
        => Enumerable.Range(0, count).Select(i => (first + i, Mac((int)(first + i)))).ToArray();

    private static byte[] HeadAfter(byte[] head, params (long Seq, string MacHex)[] rows)
    {
        foreach (var r in rows)
        {
            head = AuditChainHead.Next(head, r.Seq, r.MacHex);
        }

        return head;
    }

    private AuditWitnessState Seed(long seq = 0, byte[]? head = null, string origin = Origin, string keyName = KeyName)
    {
        var state = new AuditWitnessState(origin, keyName, _key.PublicKey.Export(KeyBlobFormat.RawPublicKey), seq, head ?? AuditChainHead.Initial,
            Version: 7, LastAcceptedUnixSeconds: null, HasAcceptedUnderOrigin: false, Conflicts: 0, Forks: 0, FirstFork: null);
        Assert.True(_store.TryReplace(Sid, 0, state));
        return state;
    }

    private AuditWitnessCore Core(IAuditWitnessStore? store = null) => new(store ?? _store, new FixedClock(Now), _witness, WitnessName);

    private string Note(long seq, byte[] head, Key? key = null, string keyName = KeyName, string origin = Origin)
        => AuditCheckpointNote.Sign(key ?? _key, keyName, origin, seq, head);

    private AuditWitnessResult Add(long old, long seq, byte[] head, IReadOnlyList<(long Seq, string MacHex)> proof, string sid = Sid)
        => Core().AddCheckpoint(sid, old, Note(seq, head), proof);

    private byte[] WitnessPublic => _witness.PublicKey.Export(KeyBlobFormat.RawPublicKey);

    private bool VerifyCosignature(string? line, long seq, byte[] head, out long time)
        => AuditCosignature.TryVerify(_witness.PublicKey, WitnessName, line!, Origin, seq, head, out time);

    [Fact]
    public void Accepted_checkpoint_returns_a_cosignature_that_is_stored_and_reported_by_status()
    {
        Seed();
        var proof = Rows(1, 2);
        var head = HeadAfter(AuditChainHead.Initial, proof);

        var result = Add(0, 2, head, proof);

        Assert.Equal(AuditWitnessCodes.Ok, result.Code);
        Assert.NotNull(result.Cosignature);
        Assert.True(VerifyCosignature(result.Cosignature, 2, head, out var time), result.Cosignature);
        Assert.Equal(Now, time);
        Assert.Equal(result.Cosignature, _store.Read(Sid)!.LastCosignature);
        var snapshot = Core().Status(Sid).Snapshot!;
        Assert.Equal(result.Cosignature, snapshot.LastCosignature);
        Assert.Equal(WitnessPublic, snapshot.WitnessPublicKey);
    }

    [Fact]
    public void Same_seq_same_head_with_an_empty_proof_is_cosigned_again_with_the_current_time()
    {
        var head = HeadAfter(AuditChainHead.Initial, Rows(1, 1));
        Seed(1, head);

        var result = Add(1, 1, head, []);

        Assert.Equal(AuditWitnessCodes.Ok, result.Code);
        Assert.True(VerifyCosignature(result.Cosignature, 1, head, out var time));
        Assert.Equal(Now, time);
        Assert.Equal(result.Cosignature, _store.Read(Sid)!.LastCosignature);
    }

    [Fact]
    public void Refusals_carry_no_cosignature_and_keep_the_last_one()
    {
        Seed();
        var proof = Rows(1, 1);
        var head = HeadAfter(AuditChainHead.Initial, proof);
        var accepted = Add(0, 1, head, proof).Cosignature;
        Assert.NotNull(accepted);
        var other = Key.Create(SignatureAlgorithm.Ed25519);

        var refusals = new[]
        {
            Add(0, 1, head, proof),
            Add(1, 1, SHA256.HashData("fork"u8), []),
            Add(1, 3, head, Rows(2, 2)),
            Core().AddCheckpoint(Sid, 1, Note(1, head, other), []),
            Core().AddCheckpoint("S-1-5-21-9", 1, Note(1, head), []),
            Core(new FaultyStore(_store, true, false, false)).AddCheckpoint(Sid, 1, Note(1, head), []),
            Core(new FaultyStore(_store, false, true, false)).AddCheckpoint(Sid, 1, Note(1, head), []),
        };

        Assert.Equal(
            [AuditWitnessCodes.Conflict, AuditWitnessCodes.Fork, AuditWitnessCodes.BadProof, AuditWitnessCodes.BadSignature,
                AuditWitnessCodes.NotEnrolled, AuditWitnessCodes.Unavailable, AuditWitnessCodes.Unavailable],
            refusals.Select(r => r.Code));
        Assert.All(refusals, r => Assert.Null(r.Cosignature));
        Assert.Equal(accepted, _store.Read(Sid)!.LastCosignature);
    }

    [Fact]
    public void A_lost_compare_and_swap_never_returns_a_cosignature()
    {
        Seed();
        var proof = Rows(1, 1);
        var head = HeadAfter(AuditChainHead.Initial, proof);

        var lost = Core(new FaultyStore(_store, false, false, true)).AddCheckpoint(Sid, 0, Note(1, head), proof);
        var winner = Core(new WinnerStore(_store, Sid, s => s with { Version = s.Version + 1 })).AddCheckpoint(Sid, 0, Note(1, head), proof);

        Assert.Equal(AuditWitnessCodes.Conflict, lost.Code);
        Assert.Null(lost.Cosignature);
        Assert.Equal(AuditWitnessCodes.Conflict, winner.Code);
        Assert.Null(winner.Cosignature);
        Assert.Null(_store.Read(Sid)!.LastCosignature);
    }

    [Fact]
    public void The_witness_private_key_is_never_part_of_the_state_the_snapshot_or_the_results()
    {
        Seed();
        var proof = Rows(1, 1);
        var head = HeadAfter(AuditChainHead.Initial, proof);
        var result = Add(0, 1, head, proof);
        var privateKey = _witness.Export(KeyBlobFormat.RawPrivateKey);

        foreach (var type in new[] { typeof(AuditWitnessState), typeof(AuditWitnessSnapshot), typeof(AuditWitnessResult), typeof(AuditWitnessStatusResult) })
        {
            Assert.DoesNotContain(type.GetProperties(), p => p.PropertyType == typeof(Key) || p.PropertyType == typeof(PublicKey)
                || p.Name.Contains("Private", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Seed", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic),
                f => f.FieldType == typeof(Key));
        }

        Assert.Equal(32, Core().Status(Sid).Snapshot!.WitnessPublicKey!.Length);
        var text = result.ToString() + _store.Read(Sid)! + Core().Status(Sid).Snapshot;
        Assert.DoesNotContain(Convert.ToBase64String(privateKey), text, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexStringLower(privateKey), text, StringComparison.OrdinalIgnoreCase);
    }

    private void AssertUnchanged(AuditWitnessState before)
    {
        var now = _store.Read(Sid)!;
        Assert.Equal(before.Version, now.Version);
        Assert.Equal(before.Seq, now.Seq);
        Assert.Equal(before.Head, now.Head);
        Assert.Equal(before.Conflicts, now.Conflicts);
        Assert.Equal(before.Forks, now.Forks);
    }

    [Fact]
    public void Accepted_checkpoint_advances_the_state_with_the_recomputed_head()
    {
        Seed();
        var proof = Rows(1, 3);
        var records = proof.Select(r => new AuditRecord { Seq = r.Seq, At = "", Actor = "", Action = "", Outcome = "", Prev = "", Mac = r.MacHex });
        var (seq, head) = AuditChainHead.Compute(records);

        var result = Add(0, seq, head, proof);

        Assert.Equal(AuditWitnessCodes.Ok, result.Code);
        Assert.Equal(3, result.Seq);
        Assert.Equal(head, result.Head);
        var state = _store.Read(Sid)!;
        Assert.Equal(3, state.Seq);
        Assert.Equal(head, state.Head);
        Assert.True(state.HasAcceptedUnderOrigin);
        Assert.Equal(Now, state.LastAcceptedUnixSeconds);
    }

    [Fact]
    public void Old_different_from_stored_is_a_conflict_that_carries_the_stored_state()
    {
        var headTwo = HeadAfter(AuditChainHead.Initial, Rows(1, 2));
        var before = Seed(2, headTwo);

        var result = Add(1, 3, HeadAfter(headTwo, Rows(3, 1)), Rows(2, 2));

        Assert.Equal(AuditWitnessCodes.Conflict, result.Code);
        Assert.Equal(2, result.Seq);
        Assert.Equal(headTwo, result.Head);
        var now = _store.Read(Sid)!;
        Assert.Equal(1, now.Conflicts);
        Assert.Equal(before.Seq, now.Seq);
        Assert.Equal(before.Head, now.Head);
    }

    public static TheoryData<string> Refusals => new() { "lower_seq", "gap", "short", "mac63", "mac_upper", "rows257", "negative_old", "wrong_first" };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Bad_requests_and_proofs_are_refused_and_leave_the_state_unchanged(string kind)
    {
        var headThree = HeadAfter(AuditChainHead.Initial, Rows(1, 3));
        var before = Seed(3, headThree);
        var good = Rows(4, 2);
        var newHead = HeadAfter(headThree, good);

        var (code, result) = kind switch
        {
            "lower_seq" => (AuditWitnessCodes.BadRequest, Add(3, 2, headThree, [])),
            "negative_old" => (AuditWitnessCodes.BadRequest, Add(-1, 2, headThree, Rows(0, 3))),
            "rows257" => (AuditWitnessCodes.BadRequest, Add(3, 260, headThree, Rows(4, 257))),
            "gap" => (AuditWitnessCodes.BadProof, Add(3, 5, newHead, [good[0], (6, Mac(6))])),
            "wrong_first" => (AuditWitnessCodes.BadProof, Add(3, 5, newHead, [(5, Mac(5)), (6, Mac(6))])),
            "short" => (AuditWitnessCodes.BadProof, Add(3, 5, newHead, [good[0]])),
            "mac63" => (AuditWitnessCodes.BadProof, Add(3, 5, newHead, [good[0], (5, Mac(5)[..63])])),
            _ => (AuditWitnessCodes.BadProof, Add(3, 5, newHead, [good[0], (5, Mac(5).ToUpperInvariant())])),
        };

        Assert.Equal(code, result.Code);
        AssertUnchanged(before);
    }

    [Fact]
    public void Right_length_but_foreign_head_is_a_bad_proof()
    {
        var before = Seed();

        var result = Add(0, 2, SHA256.HashData("other"u8), Rows(1, 2));

        Assert.Equal(AuditWitnessCodes.BadProof, result.Code);
        AssertUnchanged(before);
    }

    [Fact]
    public void Same_seq_other_head_is_a_fork_and_only_the_first_fork_is_kept()
    {
        var headTwo = HeadAfter(AuditChainHead.Initial, Rows(1, 2));
        Seed(2, headTwo);
        var forkA = SHA256.HashData("a"u8);
        var forkB = SHA256.HashData("b"u8);

        Assert.Equal(AuditWitnessCodes.Fork, Add(2, 2, forkA, []).Code);
        var second = Add(2, 2, forkB, []);

        Assert.Equal(AuditWitnessCodes.Fork, second.Code);
        Assert.Equal(headTwo, second.Head);
        var state = _store.Read(Sid)!;
        Assert.Equal(2, state.Forks);
        Assert.Equal(2, state.FirstFork!.Seq);
        Assert.Equal(forkA, state.FirstFork.Head);
        Assert.Equal(2, state.Seq);
        Assert.Equal(headTwo, state.Head);
    }

    [Fact]
    public void Same_seq_same_head_with_an_empty_proof_is_accepted_without_moving_seq()
    {
        var headTwo = HeadAfter(AuditChainHead.Initial, Rows(1, 2));
        Seed(2, headTwo);

        var result = Add(2, 2, headTwo, []);

        Assert.Equal(AuditWitnessCodes.Ok, result.Code);
        Assert.Equal(2, _store.Read(Sid)!.Seq);
        Assert.Equal(0, _store.Read(Sid)!.Forks);
    }

    [Fact]
    public void Unknown_sid_is_not_enrolled()
    {
        var result = Add(0, 0, AuditChainHead.Initial, [], sid: "S-1-5-21-9");

        Assert.Equal(AuditWitnessCodes.NotEnrolled, result.Code);
        Assert.Null(_store.Read("S-1-5-21-9"));
    }

    [Theory]
    [InlineData("other_key")]
    [InlineData("other_name")]
    [InlineData("other_origin")]
    public void A_note_not_made_for_the_enrolled_identity_is_a_bad_signature(string kind)
    {
        var before = Seed();
        using var foreign = Key.Create(SignatureAlgorithm.Ed25519);
        var head = AuditChainHead.Initial;
        var note = kind switch
        {
            "other_key" => Note(0, head, foreign),
            "other_name" => Note(0, head, keyName: "ryzhuk-audit/other"),
            _ => Note(0, head, origin: "ryzhuk-audit/node-2"),
        };

        var result = Core().AddCheckpoint(Sid, 0, note, []);

        Assert.Equal(AuditWitnessCodes.BadSignature, result.Code);
        AssertUnchanged(before);
    }

    [Fact]
    public void A_store_that_throws_gives_unavailable_and_never_escapes()
    {
        Seed();
        var note = Note(0, AuditChainHead.Initial);

        Assert.Equal(AuditWitnessCodes.Unavailable, Core(new FaultyStore(_store, true, false, false)).AddCheckpoint(Sid, 0, note, []).Code);
        Assert.Equal(AuditWitnessCodes.Unavailable, Core(new FaultyStore(_store, false, true, false)).AddCheckpoint(Sid, 0, note, []).Code);
        Assert.Equal(AuditWitnessCodes.Unavailable, Core(new FaultyStore(_store, true, false, false)).Status(Sid).Code);
    }

    [Fact]
    public void A_lost_compare_and_swap_is_a_conflict_and_never_ok()
    {
        Seed();
        var proof = Rows(1, 1);

        var result = Core(new FaultyStore(_store, false, false, true)).AddCheckpoint(Sid, 0, Note(1, HeadAfter(AuditChainHead.Initial, proof)), proof);

        Assert.Equal(AuditWitnessCodes.Conflict, result.Code);
        Assert.Equal(0, _store.Read(Sid)!.Seq);
    }

    private void AssertSignFailureIsUnavailableAndStateUnchanged(AuditWitnessCore core)
    {
        var before = Seed();
        var proof = Rows(1, 1);

        var result = core.AddCheckpoint(Sid, 0, Note(1, HeadAfter(AuditChainHead.Initial, proof)), proof);

        Assert.Equal(AuditWitnessCodes.Unavailable, result.Code);
        Assert.Null(result.Cosignature);
        var after = _store.Read(Sid)!;
        Assert.Equal(before.Seq, after.Seq);
        Assert.Equal(before.Head, after.Head);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.LastCosignature, after.LastCosignature);
        Assert.Null(after.LastCosignature);
        Assert.Null(after.LastAcceptedUnixSeconds);
    }

    [Theory]
    [InlineData("bad name", Now)]
    [InlineData("", Now)]
    [InlineData(WitnessName, -1)]
    public void A_witness_name_or_clock_the_format_refuses_is_unavailable_and_changes_nothing(string name, long unix)
        => AssertSignFailureIsUnavailableAndStateUnchanged(new AuditWitnessCore(_store, new FixedClock(unix), _witness, name));

    [Fact]
    public void A_disposed_witness_key_is_unavailable_and_changes_nothing()
    {
        var key = Key.Create(SignatureAlgorithm.Ed25519);
        var core = new AuditWitnessCore(_store, new FixedClock(Now), key, WitnessName);
        key.Dispose();

        AssertSignFailureIsUnavailableAndStateUnchanged(core);
    }

    [Fact]
    public void A_lost_compare_and_swap_reports_the_winners_fresh_state_not_the_stale_one()
    {
        Seed();
        var winnerHead = HeadAfter(AuditChainHead.Initial, Rows(1, 2));
        var store = new WinnerStore(_store, Sid, s => s with { Seq = 2, Head = winnerHead, Version = s.Version + 1 });
        var proof = Rows(1, 1);

        var result = Core(store).AddCheckpoint(Sid, 0, Note(1, HeadAfter(AuditChainHead.Initial, proof)), proof);

        Assert.Equal(AuditWitnessCodes.Conflict, result.Code);
        Assert.Equal(2, result.Seq);
        Assert.Equal(winnerHead, result.Head);
        Assert.Equal(2, _store.Read(Sid)!.Seq);
    }

    [Fact]
    public void A_proof_of_exactly_the_maximum_rows_is_accepted_and_the_next_chunk_continues_from_it()
    {
        Seed();
        var first = Rows(1, AuditWitnessCore.MaxProofRows);
        var second = Rows(AuditWitnessCore.MaxProofRows + 1, 3);
        var all = first.Concat(second).Select(r => new AuditRecord { Seq = r.Seq, At = "", Actor = "", Action = "", Outcome = "", Prev = "", Mac = r.MacHex }).ToList();
        var (_, allHead) = AuditChainHead.Compute(all);

        var one = Add(0, 256, HeadAfter(AuditChainHead.Initial, first), first);
        Assert.Equal(AuditWitnessCodes.Ok, one.Code);
        Assert.Equal(256, one.Seq);

        var two = Add(256, 259, allHead, second);
        Assert.Equal(AuditWitnessCodes.Ok, two.Code);
        Assert.Equal(259, two.Seq);
        var state = _store.Read(Sid)!;
        Assert.Equal(259, state.Seq);
        Assert.Equal(allHead, state.Head);
    }

    [Fact]
    public void Concurrent_callers_with_the_same_old_cannot_both_be_accepted()
    {
        Seed();
        var proof = Rows(1, 1);
        var note = Note(1, HeadAfter(AuditChainHead.Initial, proof));
        var core = Core();

        var codes = Enumerable.Range(0, 16).AsParallel().WithDegreeOfParallelism(8).Select(_ => core.AddCheckpoint(Sid, 0, note, proof).Code).ToList();

        Assert.Equal(1, codes.Count(c => c == AuditWitnessCodes.Ok));
        Assert.All(codes.Where(c => c != AuditWitnessCodes.Ok), c => Assert.Equal(AuditWitnessCodes.Conflict, c));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage\n\u0000\r\n")]
    public void Hostile_notes_are_a_bad_signature_not_an_exception(string? note)
    {
        Seed();

        Assert.Equal(AuditWitnessCodes.BadSignature, Core().AddCheckpoint(Sid, 0, note!, []).Code);
    }

    [Fact]
    public void Hostile_proofs_and_numbers_never_throw()
    {
        Seed();
        var head = AuditChainHead.Initial;

        Assert.Equal(AuditWitnessCodes.BadRequest, Core().AddCheckpoint(Sid, 0, Note(1, head), null!).Code);
        Assert.Equal(AuditWitnessCodes.BadProof, Core().AddCheckpoint(Sid, 0, Note(1, head), [(1, null!)]).Code);
        Assert.Equal(AuditWitnessCodes.BadRequest, Core().AddCheckpoint(Sid, long.MaxValue, Note(5, head), []).Code);
        Assert.Equal(AuditWitnessCodes.BadProof, Core().AddCheckpoint(Sid, 0, Note(long.MaxValue, head), Rows(1, 1)).Code);
        Assert.Equal(AuditWitnessCodes.BadRequest, Core().AddCheckpoint(Sid, 0, Note(long.MaxValue, head), Rows(1, 257)).Code);
        Assert.Equal(AuditWitnessCodes.Conflict, Core().AddCheckpoint(Sid, long.MaxValue, Note(long.MaxValue, head), []).Code);
        Assert.Equal(AuditWitnessCodes.NotEnrolled, Core().AddCheckpoint(null!, 0, Note(0, head), []).Code);
        Assert.Equal(AuditWitnessCodes.NotEnrolled, Core().Status("").Code);
    }

    [Fact]
    public void Status_returns_the_snapshot_and_not_enrolled_for_an_unknown_sid()
    {
        var headTwo = HeadAfter(AuditChainHead.Initial, Rows(1, 2));
        Seed(2, headTwo);
        Add(2, 2, SHA256.HashData("a"u8), []);

        var status = Core().Status(Sid);

        Assert.Equal(AuditWitnessCodes.Ok, status.Code);
        var snapshot = status.Snapshot!;
        Assert.Equal(Origin, snapshot.Origin);
        Assert.Equal(2, snapshot.Seq);
        Assert.Equal(headTwo, snapshot.Head);
        Assert.Equal(1, snapshot.Forks);
        Assert.False(snapshot.HasAcceptedUnderOrigin);
        Assert.Null(snapshot.LastAcceptedUnixSeconds);
        Assert.Equal(AuditWitnessCodes.NotEnrolled, Core().Status("S-1-5-21-9").Code);
        Assert.Null(Core().Status("S-1-5-21-9").Snapshot);
    }

    [Fact]
    public void Status_after_an_accept_a_conflict_and_a_fork_reports_every_counter_and_the_witness_clock()
    {
        Seed();
        var proof = Rows(1, 1);
        var headOne = HeadAfter(AuditChainHead.Initial, proof);
        var forkHead = SHA256.HashData("fork"u8);
        Assert.Equal(AuditWitnessCodes.Ok, Add(0, 1, headOne, proof).Code);
        Assert.Equal(AuditWitnessCodes.Conflict, Add(0, 1, headOne, proof).Code);
        Assert.Equal(AuditWitnessCodes.Fork, Add(1, 1, forkHead, []).Code);
        Assert.Equal(AuditWitnessCodes.Fork, Add(1, 1, SHA256.HashData("fork2"u8), []).Code);

        var snapshot = Core().Status(Sid).Snapshot!;

        Assert.Equal(Now, snapshot.LastAcceptedUnixSeconds);
        Assert.True(snapshot.HasAcceptedUnderOrigin);
        Assert.Equal(1, snapshot.Conflicts);
        Assert.Equal(2, snapshot.Forks);
        Assert.Equal(1, snapshot.Seq);
        Assert.Equal(headOne, snapshot.Head);
        Assert.Equal(1, snapshot.FirstFork!.Seq);
        Assert.Equal(forkHead, snapshot.FirstFork.Head);
    }
}
