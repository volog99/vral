using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Decisions;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Decisions;

/// <summary>PANEL-P3a: the pure normalization of pending approvals and open owner requests (in-memory fakes, production cap).</summary>
public sealed class DecisionQueueTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 30, 8, 0, 0, TimeSpan.Zero);

    private static ApprovalItemDto Approval(string id, ApprovalKind kind, string actionKind = "", DateTimeOffset? expires = null, DateTimeOffset? created = null, string reason = "Motivo") => new()
    {
        Id = id,
        Kind = kind,
        ResourceRef = "res/" + id,
        ResourceHash = "hash-" + id,
        State = ApprovalState.Pending,
        RequestedBy = "assistant",
        Reason = reason,
        CreatedAt = (created ?? T0).ToString("O"),
        ExpiresAt = (expires ?? T0.AddDays(1)).ToString("O"),
        ActionKind = actionKind,
    };

    private static OwnerRequest Request(string id, string kind, DateTimeOffset? deadline = null, DateTimeOffset? created = null, string status = OwnerRequestStatuses.Open) =>
        new(id, kind, "Cosa " + id, "Perche " + id, ["Passo"], 0, "Beneficio", deadline, "Si usa l'alternativa gratuita", null, null, null, null, status, null, false, "assistant", created ?? T0, created ?? T0, null);

    [Fact]
    public void Decisions_merge_pending_approvals_and_open_requests()
    {
        var list = DecisionQueue.Build(
            [Approval("a1", ApprovalKind.Cost, "model.patch"), Approval("a2", ApprovalKind.Review)],
            [Request("r1", OwnerRequestKinds.Access), Request("r2", OwnerRequestKinds.HumanAction)]);

        Assert.False(list.Truncated);
        Assert.Equal(4, list.Items.Count);
        var a1 = Assert.Single(list.Items, i => i.Id == "approval:a1");
        Assert.Equal(("approval", "a1", "model.patch", "cost", "external"), (a1.Source, a1.SourceId, a1.Area, a1.Kind, a1.Risk));
        Assert.Equal(("res/a1", "Motivo", "hash-a1"), (a1.Subject, a1.Why, a1.ResourceHash));
        Assert.Equal("model.patch|cost|external", a1.GroupKey);
        Assert.Equal(T0.AddDays(1), a1.DeadlineAt);
        Assert.Contains("non faccio nulla", a1.DefaultIt, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("review", Assert.Single(list.Items, i => i.Id == "approval:a2").Area);
        Assert.Equal("low", Assert.Single(list.Items, i => i.Id == "approval:a2").Risk);

        var r1 = Assert.Single(list.Items, i => i.Id == "request:r1");
        Assert.Equal(("owner_request", "r1", "access", "access", "high"), (r1.Source, r1.SourceId, r1.Area, r1.Kind, r1.Risk));
        Assert.Equal(("Cosa r1", "Perche r1", "Si usa l'alternativa gratuita"), (r1.Subject, r1.Why, r1.DefaultIt));
        Assert.Null(r1.ResourceHash);
        Assert.Equal("request:r1", r1.GroupKey);
        Assert.Equal("low", Assert.Single(list.Items, i => i.Id == "request:r2").Risk);

        foreach (var item in list.Items)
        {
            Assert.EndsWith("?", item.Title, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(item.Effect));
            Assert.False(string.IsNullOrWhiteSpace(item.DefaultIt));
        }
    }

    [Fact]
    public void Decisions_skip_items_that_are_not_pending_or_open()
    {
        var answered = Request("r9", OwnerRequestKinds.Other, status: OwnerRequestStatuses.Yes);
        var approved = Approval("a9", ApprovalKind.Approval) with { State = ApprovalState.Approved };

        Assert.Empty(DecisionQueue.Build([approved], [answered]).Items);
    }

    [Fact]
    public void Decisions_are_ordered_by_deadline_then_risk()
    {
        var list = DecisionQueue.Build(
            [
                Approval("late", ApprovalKind.Anomaly, expires: T0.AddDays(5)),
                Approval("soon-low", ApprovalKind.Review, expires: T0.AddHours(1)),
                Approval("soon-high", ApprovalKind.Anomaly, expires: T0.AddHours(1)),
            ],
            [
                Request("none-old", OwnerRequestKinds.Other, created: T0.AddMinutes(-10)),
                Request("none-new", OwnerRequestKinds.Other, created: T0),
                Request("none-ext", OwnerRequestKinds.Capital, created: T0.AddMinutes(5)),
                Request("soon-ext", OwnerRequestKinds.Capital, deadline: T0.AddHours(1)),
            ]);

        Assert.Equal(
            ["approval:soon-high", "request:soon-ext", "approval:soon-low", "approval:late", "request:none-ext", "request:none-old", "request:none-new"],
            list.Items.Select(i => i.Id));
    }

    [Fact]
    public void Unknown_kind_is_high_risk_and_never_grouped()
    {
        var list = DecisionQueue.Build(
            [Approval("a1", (ApprovalKind)42, "x.y"), Approval("a2", (ApprovalKind)42, "x.y")],
            [Request("r1", "teleport"), Request("r2", "teleport")]);

        Assert.Equal(4, list.Items.Count);
        Assert.All(list.Items, i => Assert.Equal("high", i.Risk));
        Assert.All(list.Items, i => Assert.Equal(i.Id, i.GroupKey));
        Assert.All(list.Items, i => Assert.EndsWith("?", i.Title, StringComparison.Ordinal));
    }

    [Fact]
    public void Group_key_groups_similar_items_but_never_high_risk()
    {
        var list = DecisionQueue.Build(
            [Approval("m1", ApprovalKind.Promotion, "model.patch"), Approval("m2", ApprovalKind.Promotion, "model.patch"), Approval("h1", ApprovalKind.Anomaly, "x"), Approval("h2", ApprovalKind.Anomaly, "x")],
            [Request("t1", OwnerRequestKinds.ToolOrSoftware), Request("t2", OwnerRequestKinds.ToolOrSoftware)]);

        string Key(string id) => list.Items.Single(i => i.Id == id).GroupKey;
        Assert.Equal(Key("approval:m1"), Key("approval:m2"));
        Assert.Equal("model.patch|promotion|medium", Key("approval:m1"));
        Assert.Equal(Key("request:t1"), Key("request:t2"));
        Assert.NotEqual(Key("approval:h1"), Key("approval:h2"));
    }

    [Fact]
    public void More_than_the_cap_sets_truncated()
    {
        var approvals = Enumerable.Range(0, DecisionQueue.Cap + 1).Select(i => Approval("a" + i, ApprovalKind.Review, created: T0.AddSeconds(i))).ToList();

        var list = DecisionQueue.Build(approvals, []);

        Assert.Equal(200, DecisionQueue.Cap);
        Assert.Equal(DecisionQueue.Cap, list.Items.Count);
        Assert.True(list.Truncated);
        Assert.False(DecisionQueue.Build(approvals.Take(DecisionQueue.Cap).ToList(), []).Truncated);
    }

    [Fact]
    public void Trim_never_splits_a_surrogate_pair()
    {
        var reason = new string('x', DecisionQueue.MaxTextLength - 1) + "\U0001F600" + "tail";
        var item = Assert.Single(DecisionQueue.Build([Approval("a1", ApprovalKind.Review, reason: reason)], []).Items);

        Assert.Equal(DecisionQueue.MaxTextLength - 1, item.Why.Length);
        Assert.False(char.IsHighSurrogate(item.Why[^1]));
    }

    [Fact]
    public void Unparsable_expiry_is_left_out_and_empty_fallback_does_nothing()
    {
        var broken = Approval("broken", ApprovalKind.Review) with { ExpiresAt = "not-a-date" };
        var noFallback = Request("r1", OwnerRequestKinds.Other, deadline: T0) with { Fallback = " " };

        var list = DecisionQueue.Build([Approval("ok", ApprovalKind.Review), broken], [noFallback]);

        Assert.DoesNotContain(list.Items, i => i.Id == "approval:broken");
        Assert.Equal(1, list.UnparsableSkipped);
        Assert.Equal(DecisionQueue.RequestDefault, list.Items.Single(i => i.Id == "request:r1").DefaultIt);
    }

    [Fact]
    public void Corrupt_approvals_are_left_out_and_counted_as_unparsable()
    {
        var corrupt = Approval("corrupt", ApprovalKind.Review) with { ExpiresAt = "not-a-date" };
        var missing = Approval("missing", ApprovalKind.Anomaly) with { ExpiresAt = "" };

        var list = DecisionQueue.Build([corrupt, Approval("ok", ApprovalKind.Review), missing], [], new FixedClock(T0));

        Assert.Equal(["approval:ok"], list.Items.Select(i => i.Id));
        Assert.Equal((2, 0, false), (list.UnparsableSkipped, list.ExpiredSkipped, list.Truncated));
    }

    [Fact]
    public void Expiry_equal_to_now_is_expired()
    {
        var now = T0.AddHours(1);
        var list = DecisionQueue.Build(
            [Approval("at-now", ApprovalKind.Review, expires: now), Approval("after", ApprovalKind.Review, expires: now.AddTicks(1))],
            [],
            new FixedClock(now));

        Assert.Equal(["approval:after"], list.Items.Select(i => i.Id));
        Assert.Equal((1, 0), (list.ExpiredSkipped, list.UnparsableSkipped));
    }

    [Fact]
    public void Expired_approvals_never_count_toward_the_cap()
    {
        var clock = new FixedClock(T0);
        var expired = Enumerable.Range(0, DecisionQueue.Cap + 1).Select(i => Approval("x" + i, ApprovalKind.Anomaly, expires: T0.AddMinutes(-i - 1))).ToList();
        var live = Enumerable.Range(0, DecisionQueue.Cap + 1).Select(i => Approval("a" + i, ApprovalKind.Review, created: T0.AddSeconds(i))).ToList();

        var full = DecisionQueue.Build([.. expired, .. live.Take(DecisionQueue.Cap)], [], clock);
        var over = DecisionQueue.Build([.. expired, .. live], [], clock);

        Assert.Equal((DecisionQueue.Cap, false, DecisionQueue.Cap + 1), (full.Items.Count, full.Truncated, full.ExpiredSkipped));
        Assert.Equal((DecisionQueue.Cap, true), (over.Items.Count, over.Truncated));
        Assert.Equal(live.Take(DecisionQueue.Cap).Select(a => "approval:" + a.Id), over.Items.Select(i => i.Id));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void Hostile_text_is_trimmed_and_stripped_of_control_chars()
    {
        var hostile = "<script>alert(1)</script>\0\u0001\u001b[31m‮gnp.exe​⁦" + new string('x', 10_000);
        var item = Assert.Single(DecisionQueue.Build([Approval("a1", ApprovalKind.Review, reason: hostile)], []).Items);

        Assert.True(item.Why.Length <= DecisionQueue.MaxTextLength);
        Assert.StartsWith("<script>", item.Why, StringComparison.Ordinal);
        Assert.DoesNotContain(item.Why, char.IsControl);
        Assert.DoesNotContain(item.Why, c => c is '‮' or '​' or '⁦');
    }
}
