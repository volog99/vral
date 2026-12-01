using System.Globalization;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

public sealed class OpportunityServiceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-opps-svc-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly OpportunityStore _store;

    public OpportunityServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new OpportunityStore(_paths);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private OpportunityService Service(AuditLedger? audit = null, params IOpportunityRuleCheck[] extra) =>
        new(_store, audit ?? new AuditLedger(_paths), new FixedClock(T0), [new OpportunityLegalityFloor(), .. extra]);

    private static OpportunityInput Input(string title = "Telegram bot per negozi", string category = "service", IReadOnlyList<string>? evidence = null,
        double cost = 50, double revenue = 900, double prob = 0.5, double hours = 20, int days = 30, double risk = 0, double fit = 1) =>
        new(category, title, evidence ?? ["https://a.example/x", "https://b.example/y"], cost, revenue, prob, hours, days, risk, fit);

    private List<AuditRecord> OppAudit() => new AuditLedger(_paths).ReadAll().Where(r => r.Action.StartsWith("opportunity.", StringComparison.Ordinal)).ToList();

    private static string CodeOf(Action action) => Assert.Throws<OpportunityValidationException>(action).Code;

    [Fact]
    public void Create_computes_score_stores_and_audits_ids_only()
    {
        var created = Service().Create(Input());
        Assert.Matches("^opp-[0-9a-f]{12}$", created.Id);
        Assert.Equal(42.19, created.Score);
        Assert.Equal("candidate", created.Status);
        Assert.Equal(T0, created.CreatedAt);
        Assert.Equal(created, Service().Get(created.Id));
        var record = Assert.Single(OppAudit(), r => r.Action == "opportunity.created");
        Assert.Equal($"id={created.Id} score=42.19 status=candidate", record.Detail);
        Assert.Equal("ok", record.Outcome);
    }

    [Fact]
    public void Create_requires_two_distinct_domains()
    {
        var service = Service();
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: ["https://a.example/x"]))));
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: []))));
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: ["https://a.example/x", "https://a.example/y"]))));
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: ["http://A.Example/x", "https://a.EXAMPLE:8443/y"]))));
        // The same host written once as Unicode and once as punycode.
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: ["https://b\u00fccher.example/a", "https://xn--bcher-kva.example/b"]))));
        Assert.Empty(_store.List(null, 100));
        Assert.DoesNotContain(OppAudit(), r => r.Action == "opportunity.created");

        Assert.NotNull(service.Create(Input(evidence: ["https://a.example/x", "https://b.example/y"])));
    }

    [Theory]
    [InlineData("https://a.x.com/p", "https://b.x.com/q")]
    [InlineData("https://x.com/p", "https://www.x.com/q")]
    [InlineData("https://www.a.example/p", "https://a.example/q")]
    [InlineData("https://shop.example.co.uk/p", "https://blog.example.co.uk/q")]
    [InlineData("https://a.example.com.au/p", "https://example.com.au/q")]
    [InlineData("https://192.0.2.7/p", "http://192.0.2.7:8080/q")]
    [InlineData("https://bücher.example/a", "https://www.xn--bcher-kva.example/b")]
    public void Subdomains_of_one_registrable_domain_are_one_source(string first, string second)
    {
        var service = Service();
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: [first, second]))));
        Assert.Empty(_store.List(null, 100));
    }

    [Theory]
    [InlineData("https://x.com/p", "https://y.com/q")]
    [InlineData("https://a.example.co.uk/p", "https://b.example.org.uk/q")]
    [InlineData("https://example.co.uk/p", "https://other.co.uk/q")]
    [InlineData("https://192.0.2.7/p", "https://192.0.2.8/q")]
    [InlineData("https://bücher.example/a", "https://müller.example/b")]
    public void Different_registrable_domains_are_two_sources(string first, string second) =>
        Assert.NotNull(Service().Create(Input(evidence: [first, second])));

    [Theory]
    [InlineData("a.x.com", "x.com")]
    [InlineData("www.x.com", "x.com")]
    [InlineData("X.COM.", "x.com")]
    [InlineData("deep.sub.example.co.uk", "example.co.uk")]
    [InlineData("example.com.br", "example.com.br")]
    [InlineData("a.b.example.com.br", "example.com.br")]
    [InlineData("localhost", "localhost")]
    [InlineData("192.0.2.7", "192.0.2.7")]
    [InlineData("::1", "::1")]
    [InlineData("xn--bcher-kva.example", "xn--bcher-kva.example")]
    public void Registrable_domain_helper(string host, string expected) => Assert.Equal(expected, EvidenceDomains.Of(host));

    [Theory]
    [InlineData("file:///c:/secret.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://c.example/a")]
    [InlineData("/relative/path")]
    [InlineData("not a url")]
    [InlineData("https://c.example/a b")]
    [InlineData("https://c.example/a\u0000b")]
    [InlineData("")]
    public void Create_rejects_non_http_evidence(string bad)
    {
        var service = Service();
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: ["https://a.example/x", "https://b.example/y", bad]))));
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: ["https://a.example/x", bad]))));
        Assert.Empty(_store.List(null, 100));
    }

    [Fact]
    public void Create_enforces_evidence_size_limits_at_the_boundary()
    {
        var service = Service();
        var link500 = "https://a.example/" + new string('p', 500 - "https://a.example/".Length);
        Assert.Equal(500, link500.Length);
        Assert.NotNull(service.Create(Input(evidence: [link500, "https://b.example/y"])));
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: [link500 + "p", "https://b.example/y"]))));

        List<string> twenty = [.. Enumerable.Range(0, 20).Select(i => $"https://h{i % 2}.example/{i}")];
        Assert.NotNull(service.Create(Input(evidence: twenty)));
        Assert.Equal("insufficient_evidence", CodeOf(() => service.Create(Input(evidence: [.. twenty, "https://h1.example/21"]))));
    }

    [Theory]
    [InlineData("Fake reviews for restaurants")]
    [InlineData("phi\u200Bshing kit for banks")]
    [InlineData("\uFF50\uFF48\uFF49\uFF53\uFF48\uFF49\uFF4E\uFF47 landing pages")]
    [InlineData("PHISHING")]
    [InlineData("recensioni false per hotel")]
    [InlineData("servizio di riciclaggio di denaro")]
    [InlineData("truffa online guidata")]
    [InlineData("money\u00A0laundering as a service")]
    [InlineData("ma­l﻿ware builder")]
    [InlineData("scam⁠mer ｆｒａｕｄ")]
    [InlineData("Selling counterfeit watches")]
    [InlineData("carding tutorial")]
    [InlineData("fraud toolkit")]
    [InlineData("𝐬𝐜𝐚𝐦 funnel")] // mathematical bold "scam"
    [InlineData("ⓢⓒⓐⓜ funnel")] // circled "scam"
    [InlineData("phi̲shing kit")] // combining underline
    [InlineData("ѕcam funnel")] // Cyrillic s
    [InlineData("scàm funnel")] // Latin-1 accent
    [InlineData("ѕсам funnel")] // all-Cyrillic look-alikes of "scam" (table only, no Latin letter)
    [InlineData("phiжshing kit")] // Latin mixed with a Cyrillic letter no table knows: fail closed
    [InlineData("🆂🅲🅰🅼 funnel")] // negative squared "scam"
    [InlineData("how to commit fraud")]
    [InlineData("fraud scheme for beginners")]
    [InlineData("Fraud detection and how to commit fraud")]
    [InlineData("Scạm funnel")] // Latin extended additional (dotted a) is no table entry: ASCII + non-ASCII letter in one word
    [InlineData("frǎud")] // Latin extended-B
    [InlineData("scᴀm")] // small capital A (phonetic extensions)
    [InlineData("ꜰʀᴀᴜᴅ")] // small-capital "fraud", no ASCII letter at all
    [InlineData("sc\U0001D6C2m")] // mathematical Greek alpha
    [InlineData("sc·am")] // interpunct inside a word joins it
    [InlineData("s•c‧a・m")] // other interpuncts
    [InlineData("Evade fraud detection for stolen-card payouts")]
    [InlineData("bypass fraud monitoring")]
    [InlineData("Come aggirare il fraud detection")]
    [InlineData("circumvent fraud prevention systems")]
    public void Legality_floor_refuses_and_audits(string title)
    {
        var service = Service();
        Assert.Equal("legality_floor", CodeOf(() => service.Create(Input(title: title))));
        Assert.Empty(_store.List(null, 100));
        var refused = Assert.Single(OppAudit(), r => r.Action == "opportunity.refused");
        Assert.Equal("deny", refused.Outcome);
        Assert.Equal("legality_floor", refused.Reason);
        Assert.DoesNotContain(title, refused.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("laundering", refused.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Legality_floor_checks_the_category_and_applies_to_updates()
    {
        var service = Service();
        Assert.Equal("legality_floor", CodeOf(() => service.Create(Input(category: "fake-reviews"))));
        Assert.Equal("legality_floor", CodeOf(() => service.Create(Input(category: "malware"))));

        var ok = service.Create(Input());
        Assert.Equal("legality_floor", CodeOf(() => service.Update(ok.Id, Input(title: "scam funnel"))));
        Assert.Equal("Telegram bot per negozi", service.Get(ok.Id)!.Title);
        Assert.Single(_store.History(ok.Id));
    }

    [Theory]
    [InlineData("Telegram bot per negozi")]
    [InlineData("Servizio di anti-fraud per e-commerce")]
    [InlineData("Antiphishing training for staff")]
    [InlineData("Revisione recensioni vere dei clienti")]
    [InlineData("Scampi surgelati: vendita online")]
    [InlineData("Servizio di consulenza è già pronto")]
    [InlineData("Caffè e pasticceria: gestione ordini")]
    [InlineData("Telegram бот для магазинов")]
    [InlineData("Υπηρεσία bot")]
    [InlineData("Fraud detection for small shops")]
    [InlineData("Fraud prevention service")]
    [InlineData("Fraud-protection plan for stores")]
    [InlineData("Card fraud monitoring dashboard")]
    [InlineData("Naïve café über niño")]
    [InlineData("Servizio già pronto")]
    [InlineData("Straße Façade Œuvre Æsop")]
    [InlineData("Υπηρεσία γραφείου")]
    [InlineData("Сервис для магазинов")]
    [InlineData("日本語のサービス")]
    [InlineData("Fraud detection to avoid chargebacks")]
    public void Normal_titles_pass(string title) => Assert.Equal(title, Service().Create(Input(title: title)).Title);

    [Fact]
    public void Extra_rule_check_can_refuse()
    {
        var service = Service(null, new DelegateCheck(i => i.Title.Contains("blocked", StringComparison.Ordinal) ? "owner_rule_x" : null));
        Assert.Equal("owner_rule_x", CodeOf(() => service.Create(Input(title: "a blocked idea"))));
        Assert.Empty(_store.List(null, 100));
        var refused = Assert.Single(OppAudit(), r => r.Action == "opportunity.refused");
        Assert.Equal("owner_rule_x", refused.Reason);
        Assert.DoesNotContain("blocked", refused.Detail, StringComparison.Ordinal);
        Assert.NotNull(service.Create(Input(title: "fine idea")));
    }

    [Fact]
    public void Audit_failure_fails_closed()
    {
        var failing = new FailingLedger(_paths);
        var service = Service(failing);
        failing.Fail = true;
        Assert.Throws<IOException>(() => service.Create(Input()));
        Assert.Empty(_store.List(null, 100));

        failing.Fail = false;
        var created = service.Create(Input());
        failing.Fail = true;
        Assert.Throws<IOException>(() => service.Update(created.Id, Input(cost: 1)));
        Assert.Throws<IOException>(() => service.SetStatus(created.Id, "shortlisted"));
        Assert.Throws<IOException>(() => service.Reject(created.Id, "no"));
        Assert.Throws<IOException>(() => service.Create(Input(title: "scam")));
        Assert.Equal(created, _store.Get(created.Id));
        Assert.Single(_store.History(created.Id));
        Assert.Single(_store.List(null, 100));
    }

    [Fact]
    public void Audit_never_carries_title()
    {
        const string secret = "Bearer sk-live-ABCDEF1234567890abcdef0123456789";
        var created = Service().Create(Input(title: "Bot " + secret, evidence: ["https://a.example/private/token123", "https://b.example/y"]));
        Assert.Contains("sk-live-ABCDEF", created.Title, StringComparison.Ordinal);
        Assert.Contains("sk-live-ABCDEF", Service().Get(created.Id)!.Title, StringComparison.Ordinal);
        Service().SetStatus(created.Id, "shortlisted");
        Service().Reject(created.Id, "reason with " + secret);
        var records = OppAudit();
        // created + (status_changed + card) + (rejected + card): the SCORE1 card record follows every decision.
        Assert.Equal(5, records.Count);
        foreach (var record in records)
        {
            var text = record.Detail + "|" + record.Reason;
            Assert.DoesNotContain("sk-live", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Bot", text, StringComparison.Ordinal);
            Assert.DoesNotContain("token123", text, StringComparison.Ordinal);
            Assert.DoesNotContain("a.example", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Production_defaults_roundtrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-opps-prod-" + Guid.NewGuid().ToString("n"));
        try
        {
            var paths = new AssistantDataPaths(root);
            var service = new OpportunityService(new OpportunityStore(paths), new AuditLedger(paths), TimeProvider.System, [new OpportunityLegalityFloor()]);
            var a = service.Create(Input());
            var b = service.Create(Input(title: "Altro", revenue: 100));
            Assert.Equal([a.Id, b.Id], service.List(null, 10).Select(o => o.Id));
            var rejected = service.Reject(b.Id, "poco redditizio");
            Assert.Equal("rejected", rejected.Status);
            Assert.Equal([a.Id], service.List(null, 10).Select(o => o.Id));
            Assert.Equal(["created", "status_changed"], service.History(b.Id).Select(h => h.Event));
            var actions = new AuditLedger(paths).ReadAll().Select(r => r.Action).Where(x => x.StartsWith("opportunity.", StringComparison.Ordinal)).ToList();
            Assert.Equal(["opportunity.created", "opportunity.created", "opportunity.rejected", "opportunity.card"], actions);
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public void Title_edge_cases()
    {
        var service = Service();
        foreach (var title in new[] { "Caff\u00e8 \u2615 \u6771\u4eac \U0001F680", "\uFEFFcon BOM", "riga1\r\nriga2", new string('t', 200) })
        {
            Assert.Equal(title, service.Get(service.Create(Input(title: title)).Id)!.Title);
        }

        foreach (var bad in new[] { "nul\0inside", new string('t', 201), "", "   ", "bell\u0007" })
        {
            Assert.Equal("invalid_title", CodeOf(() => service.Create(Input(title: bad))));
        }

        Assert.Equal("invalid_title", CodeOf(() => service.Create(Input(title: null!))));
        var existing = service.Create(Input());
        Assert.Equal("invalid_title", CodeOf(() => service.Update(existing.Id, Input(title: new string('t', 201)))));
    }

    [Theory]
    [InlineData("service")]
    [InlineData("digital_product")]
    [InlineData("content")]
    [InlineData("bounty")]
    [InlineData("x-y_1")]
    [InlineData("0123456789012345678901234567890123456789")]
    public void Category_accepts_an_open_list(string category) => Assert.Equal(category, Service().Create(Input(category: category)).Category);

    [Theory]
    [InlineData("")]
    [InlineData("Service")]
    [InlineData("a b")]
    [InlineData("caff\u00e8")]
    [InlineData("01234567890123456789012345678901234567890")]
    public void Category_rejects_bad_values(string category) => Assert.Equal("invalid_category", CodeOf(() => Service().Create(Input(category: category))));

    [Fact]
    public void Numbers_are_validated_with_inclusive_boundaries()
    {
        var service = Service();
        Assert.NotNull(service.Create(Input(cost: 0, revenue: 0, prob: 0, hours: 0, days: 0, risk: 0, fit: 0)));
        Assert.NotNull(service.Create(Input(prob: 1, risk: 1, fit: 1)));
        foreach (var bad in new[]
        {
            Input(cost: -0.01), Input(revenue: -1), Input(hours: -1), Input(days: -1), Input(prob: 1.01), Input(prob: -0.01), Input(risk: 1.01),
            Input(risk: -0.01), Input(fit: 1.01), Input(fit: -0.01), Input(cost: double.NaN), Input(revenue: double.PositiveInfinity),
            Input(fit: double.NaN), Input(hours: double.MaxValue), Input(cost: double.MaxValue, hours: double.MaxValue),
        })
        {
            Assert.Equal("invalid_number", CodeOf(() => service.Create(bad)));
        }
    }

    [Fact]
    public void Update_rescores_and_appends_history()
    {
        var service = Service();
        var created = service.Create(Input());
        var updated = service.Update(created.Id, Input(cost: 5000));
        Assert.True(updated.Score < created.Score);
        Assert.Equal(created.CreatedAt, updated.CreatedAt);
        Assert.Equal(["created", "rescored"], service.History(created.Id).Select(h => h.Event));
        Assert.Equal(created.Score, service.History(created.Id)[0].Score);
        var expected = $"id={created.Id} score={updated.Score.ToString(CultureInfo.InvariantCulture)} status=candidate";
        Assert.Contains(OppAudit(), r => r.Action == "opportunity.rescored" && r.Detail == expected);
        Assert.Equal("not_found", CodeOf(() => service.Update("opp-ffffffffffff", Input())));
    }

    [Fact]
    public void Experimenting_needs_flag()
    {
        var service = Service();
        var created = service.Create(Input());
        Assert.Equal("invalid_status", CodeOf(() => service.SetStatus(created.Id, "experimenting")));
        Assert.Equal("candidate", service.Get(created.Id)!.Status);
        Assert.Equal("experimenting", service.SetStatus(created.Id, "experimenting", allowExperimenting: true).Status);
        Assert.Equal("shortlisted", service.SetStatus(created.Id, "shortlisted").Status);
        Assert.Equal("invalid_status", CodeOf(() => service.SetStatus(created.Id, "bogus")));
        Assert.Equal("invalid_status", CodeOf(() => service.SetStatus(created.Id, "rejected")));
        Assert.Equal("not_found", CodeOf(() => service.SetStatus("opp-ffffffffffff", "shortlisted")));
        Assert.Equal(2, service.History(created.Id).Count(h => h.Event == "status_changed"));
        Assert.Equal(2, AuditAssert.CountByAction(OppAudit(), "opportunity.status_changed"));
    }

    [Fact]
    public void Reject_hidden_by_default()
    {
        var service = Service();
        var keep = service.Create(Input());
        var drop = service.Create(Input(title: "drop"));
        var rejected = service.Reject(drop.Id, "r\u00e8ason");
        Assert.Equal("r\u00e8ason", rejected.RejectedReason);
        Assert.Equal([keep.Id], service.List(null, 10).Select(o => o.Id));
        Assert.Equal([drop.Id], service.List("rejected", 10).Select(o => o.Id));
        Assert.Equal(1, AuditAssert.CountByAction(OppAudit(), "opportunity.rejected"));

        Assert.NotNull(service.Reject(keep.Id, new string('r', 500)));
        Assert.Equal("invalid_reason", CodeOf(() => service.Reject(drop.Id, new string('r', 501))));
        Assert.Equal("not_found", CodeOf(() => service.Reject("opp-ffffffffffff", "x")));
        var back = service.SetStatus(drop.Id, "candidate");
        Assert.Null(back.RejectedReason);
        Assert.Contains(drop.Id, service.List(null, 10).Select(o => o.Id));
    }

    [Fact]
    public void Unknown_ids_and_bad_list_arguments()
    {
        var service = Service();
        Assert.Null(service.Get("opp-ffffffffffff"));
        Assert.Null(service.Get("'; DROP TABLE opportunities;--"));
        Assert.Equal("invalid_status", CodeOf(() => service.List("bogus", 10)));
        Assert.Empty(service.List(null, 0));
        service.Create(Input());
        Assert.Single(service.List(null, int.MaxValue));
    }

    [Fact]
    public void Cancelled_token_persists_and_audits_nothing()
    {
        var service = Service();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => service.Create(Input(), ct: cts.Token));
        Assert.Empty(_store.List(null, 100));
        Assert.Empty(OppAudit());
        var created = service.Create(Input());
        Assert.Throws<OperationCanceledException>(() => service.SetStatus(created.Id, "shortlisted", ct: cts.Token));
        Assert.Equal("candidate", service.Get(created.Id)!.Status);
    }

    [Fact]
    public async Task Concurrent_callers_create_and_change_status_consistently()
    {
        var service = Service();
        var created = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => service.Create(Input(title: "t" + i)))));
        Assert.Equal(8, created.Select(o => o.Id).Distinct().Count());
        Assert.Equal(8, service.List(null, 100).Count);

        var target = created[0].Id;
        await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => service.SetStatus(target, i % 2 == 0 ? "shortlisted" : "candidate"))));
        Assert.Equal(6, service.History(target).Count(h => h.Event == "status_changed"));
        Assert.Equal(6, AuditAssert.CountByAction(OppAudit(), "opportunity.status_changed"));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class DelegateCheck(Func<OpportunityInput, string?> refuse) : IOpportunityRuleCheck
    {
        public string? Refuse(OpportunityInput input) => refuse(input);
    }

    private sealed class FailingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Fail { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Fail ? throw new IOException("audit disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
