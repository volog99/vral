using Ryzhuk.Assistant.Core.SelfImprovement;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>TASK-018: the promotion bookkeeping of the experiment store and the approval hashes. Both are compare-and-set / bound to every field.</summary>
public sealed class ExperimentPromotionStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 15, 8, 0, 0, TimeSpan.Zero);
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";
    private const string Sha2 = "fedcba9876543210fedcba9876543210fedcba98";
    private const string Tree = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-exp-promo-store-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteExperimentStore _store;

    public ExperimentPromotionStoreTests()
    {
        _store = new SqliteExperimentStore(new AssistantDataPaths(_dataRoot), new FixedTime(T0));
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private static ExperimentVerdict Verdict() => new(true, [ExperimentVerdict.OwnerReviewRequired], [], []);

    private static ExperimentMeasurementPair Pair() =>
        new(new ExperimentMeasurement([], []), new ExperimentMeasurement([], []));

    private ExperimentRecord Measured()
    {
        var record = new ExperimentRecord(ExperimentIds.New(), "ct-" + Guid.NewGuid().ToString("N")[..12], "ryzhuk-assistant", Sha, Sha2, ExperimentStatus.Sandbox, T0);
        Assert.True(_store.TryInsert(record));
        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, Pair(), Verdict()));
        return _store.Get(record.Id)!;
    }

    private static ExperimentPromotion Pending(string approvalId, string state = ExperimentPromotionStates.PendingApproval) =>
        ExperimentPromotion.None with { State = state, ApprovalId = approvalId, Target = "dev", TargetSha = Sha, TreeId = Tree };

    [Fact]
    public void A_new_experiment_has_no_promotion()
    {
        var record = Measured();

        Assert.Equal(ExperimentPromotion.None, record.Promotion);
        Assert.Equal("none", record.Promotion.State);
    }

    [Fact]
    public void The_promotion_is_a_compare_and_set_on_status_state_and_approval()
    {
        var record = Measured();
        var pending = Pending("approval-1");

        Assert.False(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Promoted, ExperimentPromotion.None, pending));
        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, ExperimentPromotion.None, pending));
        Assert.Equal(pending, _store.Get(record.Id)!.Promotion);

        // A second writer that still believes "none" loses; so does one holding another approval id.
        Assert.False(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, ExperimentPromotion.None, Pending("approval-2")));
        Assert.False(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, Pending("approval-other"), Pending("approval-2")));
        Assert.Equal("approval-1", _store.Get(record.Id)!.Promotion.ApprovalId);
        Assert.Single(_store.ListPendingPromotions());

        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, pending, pending with { State = ExperimentPromotionStates.None, ErrorCode = "promote_denied" }));
        Assert.Empty(_store.ListPendingPromotions());
    }

    [Fact]
    public void The_status_move_is_written_only_for_the_pending_approval_and_only_once()
    {
        var record = Measured();
        var pending = Pending("approval-1");
        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, ExperimentPromotion.None, pending));
        var done = pending with { State = ExperimentPromotionStates.None, PromotedCommit = Sha2, ErrorCode = null };

        // Another approval id, or no promotion at all for a move that carries one, never promotes.
        Assert.False(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: done with { ApprovalId = "approval-other" }));
        Assert.Equal(ExperimentStatus.Measured, _store.Get(record.Id)!.Status);
        Assert.Throws<ArgumentException>(() => _store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: done with { ApprovalId = null }));

        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: done));
        var stored = _store.Get(record.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, stored.Status);
        Assert.Equal(Sha2, stored.Promotion.PromotedCommit);
        Assert.Equal("dev", stored.Promotion.Target);
        Assert.False(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: done));
    }

    [Fact]
    public void The_promotion_is_refused_on_moves_that_cannot_carry_it()
    {
        var record = Measured();
        var pending = Pending("approval-1");

        var sandbox = new ExperimentRecord(ExperimentIds.New(), "ct-" + Guid.NewGuid().ToString("N")[..12], "ryzhuk-assistant", Sha, Sha2, ExperimentStatus.Sandbox, T0);
        Assert.True(_store.TryInsert(sandbox));

        Assert.False(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Sandbox, promotion: pending));
        Assert.Throws<ArgumentException>(() => _store.TryTransition(sandbox.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, Pair(), Verdict(), pending));
        Assert.Equal(ExperimentStatus.Measured, _store.Get(record.Id)!.Status);
        Assert.Equal(ExperimentStatus.Sandbox, _store.Get(sandbox.Id)!.Status);
    }

    [Fact]
    public void The_generic_status_update_cannot_promote_or_roll_back_without_the_approval_record()
    {
        var record = Measured();
        var pending = Pending("approval-1");
        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, ExperimentPromotion.None, pending));

        Assert.Throws<ArgumentException>(() => _store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted));
        Assert.Equal(ExperimentStatus.Measured, _store.Get(record.Id)!.Status);

        var done = pending with { State = ExperimentPromotionStates.None, PromotedCommit = Sha2 };
        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: done));
        Assert.Throws<ArgumentException>(() => _store.TryTransition(record.Id, ExperimentStatus.Promoted, ExperimentStatus.RolledBack));
        Assert.Equal(ExperimentStatus.Promoted, _store.Get(record.Id)!.Status);
    }

    [Fact]
    public void Rollback_moves_Promoted_to_RolledBack_once_and_RolledBack_is_final()
    {
        var record = Measured();
        var pending = Pending("approval-1");
        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, ExperimentPromotion.None, pending));
        var promoted = pending with { State = ExperimentPromotionStates.None, PromotedCommit = Sha2 };
        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: promoted));

        var rollbackPending = promoted with { State = ExperimentPromotionStates.RollbackPendingApproval, ApprovalId = "approval-2" };
        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Promoted, promoted, rollbackPending));
        Assert.True(_store.TryTransition(
            record.Id, ExperimentStatus.Promoted, ExperimentStatus.RolledBack, promotion: rollbackPending with { State = ExperimentPromotionStates.None, RollbackCommit = Sha }));

        var stored = _store.Get(record.Id)!;
        Assert.Equal(ExperimentStatus.RolledBack, stored.Status);
        Assert.Equal(Sha, stored.Promotion.RollbackCommit);
        Assert.Equal(Sha2, stored.Promotion.PromotedCommit);
        foreach (var target in Enum.GetValues<ExperimentStatus>())
        {
            Assert.False(_store.TryTransition(record.Id, ExperimentStatus.RolledBack, target));
        }
    }

    [Fact]
    public void Hashes_bind_every_field_and_the_two_actions_never_collide()
    {
        var verdict = ExperimentHashing.VerdictSha256(Verdict());
        var promote = ExperimentHashing.PromoteHash("exp-1", Sha, verdict, "dev", Sha2, Tree);

        Assert.Equal(promote, ExperimentHashing.PromoteHash("exp-1", Sha, verdict, "dev", Sha2, Tree));
        Assert.Matches("^[0-9a-f]{64}$", promote);
        Assert.NotEqual(promote, ExperimentHashing.PromoteHash("exp-2", Sha, verdict, "dev", Sha2, Tree));
        Assert.NotEqual(promote, ExperimentHashing.PromoteHash("exp-1", Sha2, verdict, "dev", Sha2, Tree));
        Assert.NotEqual(promote, ExperimentHashing.PromoteHash("exp-1", Sha, new string('0', 64), "dev", Sha2, Tree));
        Assert.NotEqual(promote, ExperimentHashing.PromoteHash("exp-1", Sha, verdict, "main", Sha2, Tree));
        Assert.NotEqual(promote, ExperimentHashing.PromoteHash("exp-1", Sha, verdict, "dev", Sha, Tree));
        Assert.NotEqual(promote, ExperimentHashing.PromoteHash("exp-1", Sha, verdict, "dev", Sha2, Sha));

        var rollback = ExperimentHashing.RollbackHash("exp-1", Sha, "dev", Sha2, Tree);
        Assert.NotEqual(rollback, ExperimentHashing.RollbackHash("exp-2", Sha, "dev", Sha2, Tree));
        Assert.NotEqual(rollback, ExperimentHashing.RollbackHash("exp-1", Sha2, "dev", Sha2, Tree));
        Assert.NotEqual(rollback, ExperimentHashing.RollbackHash("exp-1", Sha, "main", Sha2, Tree));
        Assert.NotEqual(rollback, ExperimentHashing.RollbackHash("exp-1", Sha, "dev", Sha, Tree));
        Assert.NotEqual(rollback, ExperimentHashing.RollbackHash("exp-1", Sha, "dev", Sha2, Sha));

        // Length framing: moving a character between two neighbouring fields changes the hash.
        Assert.NotEqual(ExperimentHashing.PromoteHash("exp-1", Sha, verdict, "de", "v" + Sha2, Tree), promote);
    }

    [Fact]
    public void The_verdict_hash_changes_with_any_change_of_the_verdict()
    {
        var verdict = Verdict();

        Assert.Equal(ExperimentHashing.VerdictSha256(verdict), ExperimentHashing.VerdictSha256(Verdict()));
        Assert.NotEqual(ExperimentHashing.VerdictSha256(verdict), ExperimentHashing.VerdictSha256(verdict with { PromotionEligible = false }));
        Assert.NotEqual(ExperimentHashing.VerdictSha256(verdict), ExperimentHashing.VerdictSha256(verdict with { BlockedReasons = ["owner_review_required", "x"] }));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
