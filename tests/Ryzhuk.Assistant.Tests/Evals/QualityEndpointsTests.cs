using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>
/// QA1d: <c>GET /v1/assistant/quality</c> and the "Qualità" panel section on an in-process Kestrel host (ephemeral port, temp data root).
/// The eval files are written into the temp data root exactly as <c>eval.ps1 -Publish</c> would; production default caps (20 trend points,
/// 1 MB file) are the ones under test.
/// </summary>
[Trait("Category", "Slow")]
public sealed class QualityEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/quality";
    private const string Secret = "sk-ant-api03-SECRETSECRETSECRETSECRET";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-quality-" + Guid.NewGuid().ToString("n"));

    public QualityEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private string EvalPath(string name)
    {
        var folder = Path.Combine(_dataRoot, "evals");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }

    private static string Report(string startedAt = "2026-10-17T07:05:31+00:00", string cases = "", int version = 1, int passed = 6, int total = 8) =>
        "{\"version\":" + version + ",\"startedAt\":\"" + startedAt + "\",\"k\":3,"
        + "\"categories\":{\"approval\":{\"total\":4,\"passedK\":4,\"passRate\":1},\"router\":{\"total\":4,\"passedK\":" + (passed - 4) + ",\"passRate\":0.5}},"
        + "\"overall\":{\"total\":" + total + ",\"passedK\":" + passed + ",\"passRate\":0.75},"
        + "\"cases\":[" + cases + "]}";

    private static string HistoryLine(string startedAt, int passed, int total) =>
        "{\"started_at\":\"" + startedAt + "\",\"k\":3,\"passed\":" + passed + ",\"total\":" + total + "}";

    private static string Case(string id, string category, bool passed, string detail) =>
        "{\"id\":\"" + id + "\",\"category\":\"" + category + "\",\"passedRuns\":" + (passed ? 3 : 0) + ",\"k\":3,\"passed\":" + (passed ? "true" : "false") + ",\"detail\":\"" + detail + "\"}";

    private async Task<(WebApplication App, Uri Address)> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
    }

    private static HttpClient Client(WebApplication app, Uri address, bool bearer = true, string? origin = "owner_command")
    {
        var client = new HttpClient { BaseAddress = address };
        if (bearer)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        }

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return client;
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(HttpClient client)
    {
        var response = await client.GetAsync(Route);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Returns_last_and_trend()
    {
        File.WriteAllText(EvalPath("last.json"), Report(cases: Case("router-003", "router", false, "x") + "," + Case("approval-001", "approval", true, "ok")));
        File.WriteAllLines(EvalPath("history.jsonl"), [HistoryLine("2026-10-15T07:00:00+00:00", 70, 80), HistoryLine("2026-10-16T07:00:00+00:00", 75, 80), HistoryLine("2026-10-17T07:00:00+00:00", 80, 80)]);
        File.WriteAllText(EvalPath("baseline.json"), "{\"passed\":78,\"total\":80,\"k\":3,\"recorded\":\"2026-10-16\"}");
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var (status, body) = await GetAsync(client);

        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        var last = json.RootElement.GetProperty("last");
        Assert.Equal(3, last.GetProperty("k").GetInt32());
        Assert.Equal(6, last.GetProperty("overall").GetProperty("passed").GetInt32());
        Assert.Equal(8, last.GetProperty("overall").GetProperty("total").GetInt32());
        Assert.Equal(0.75, last.GetProperty("overall").GetProperty("pass_rate").GetDouble());
        var categories = last.GetProperty("categories").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal(1.0, categories["approval"].GetProperty("pass_rate").GetDouble());
        Assert.Equal(0.5, categories["router"].GetProperty("pass_rate").GetDouble());
        var failed = Assert.Single(last.GetProperty("failed_cases").EnumerateArray());
        Assert.Equal("router-003", failed.GetProperty("id").GetString());
        Assert.Equal("router", failed.GetProperty("category").GetString());
        var trend = json.RootElement.GetProperty("trend").EnumerateArray().ToList();
        Assert.Equal([70, 75, 80], trend.Select(t => t.GetProperty("passed").GetInt32()));
        Assert.StartsWith("2026-10-15", trend[0].GetProperty("started_at").GetString(), StringComparison.Ordinal);
        Assert.Equal(78, json.RootElement.GetProperty("baseline").GetProperty("passed").GetInt32());
    }

    [Fact]
    public async Task Empty_state_is_ok()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var (status, body) = await GetAsync(client);

        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("last").ValueKind);
        Assert.Equal(0, json.RootElement.GetProperty("trend").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("baseline").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("proposed").ValueKind);
    }

    [Fact]
    public async Task Returns_the_proposed_group_apart_from_the_baseline()
    {
        File.WriteAllText(EvalPath("baseline.json"), "{\"passed\":78,\"total\":80,\"k\":3}");
        File.WriteAllText(EvalPath("proposed-status.json"), EvalHistoryProposedTests.Status(
            EvalHistoryProposedTests.Entry("p-stable", true, 3, true) + "," + EvalHistoryProposedTests.Entry("p-red", false, 0, false), skipped: 1));
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var (status, body) = await GetAsync(client);

        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(78, json.RootElement.GetProperty("baseline").GetProperty("passed").GetInt32());
        var proposed = json.RootElement.GetProperty("proposed");
        Assert.Equal(2, proposed.GetProperty("total").GetInt32());
        Assert.Equal(1, proposed.GetProperty("passed").GetInt32());
        Assert.Equal(1, proposed.GetProperty("stable").GetInt32());
        Assert.Equal(1, proposed.GetProperty("skipped").GetInt32());
        var cases = proposed.GetProperty("cases").EnumerateArray().ToList();
        Assert.Equal(["p-stable", "p-red"], cases.Select(c => c.GetProperty("id").GetString()));
        Assert.Equal(3, cases[0].GetProperty("consecutive_passes").GetInt32());
        Assert.True(cases[0].GetProperty("stable").GetBoolean());
        Assert.False(cases[1].GetProperty("passed").GetBoolean());
    }

    [Fact]
    public async Task Corrupt_files_never_500()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);
        var big = "{\"version\":1,\"pad\":\"" + new string('a', 2 * 1024 * 1024) + "\"}";
        var cases = new Dictionary<string, string>
        {
            ["malformed"] = "{\"version\":1,\"startedAt\":",
            ["version 2"] = Report(version: 2),
            ["2 MB"] = big,
            ["negative counts"] = Report(passed: -1, total: 8),
            ["passed above total"] = Report(passed: 9, total: 8),
            ["not an object"] = "[1,2,3]",
            ["empty"] = string.Empty,
            ["NUL"] = "\0\0\0\0",
        };

        foreach (var (name, content) in cases)
        {
            File.WriteAllText(EvalPath("last.json"), content);
            File.WriteAllText(EvalPath("history.jsonl"), "not json\n{\"passed\":-1,\"total\":3,\"k\":3,\"started_at\":\"2026-10-17T07:00:00+00:00\"}\n[1]\n" + HistoryLine("2026-10-17T07:00:00+00:00", 9, 8) + "\n");

            var (status, body) = await GetAsync(client);

            Assert.True(status == HttpStatusCode.OK, name + ": " + status);
            using var json = JsonDocument.Parse(body);
            Assert.True(json.RootElement.GetProperty("last").ValueKind == JsonValueKind.Null, name + ": last must be null");
            Assert.Equal(0, json.RootElement.GetProperty("trend").GetArrayLength());
        }

        // The oversize case is rejected by the real 1 MB cap (2 MB > 1 MB above), not read and parsed.
        Assert.Equal(1024 * 1024, EvalHistory.MaxFileBytes);
        // A just-under-the-cap valid report is still read.
        File.WriteAllText(EvalPath("last.json"), Report(cases: Case("pad", "router", true, new string('d', 900 * 1024))));
        using (var ok = JsonDocument.Parse((await GetAsync(client)).Body))
        {
            Assert.Equal(JsonValueKind.Object, ok.RootElement.GetProperty("last").ValueKind);
        }

        // An unreadable file (a directory in its place) is 200 with nulls, not 500.
        TestDirectories.ReplaceFileWithDirectory(EvalPath("last.json"));
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client)).Status);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    [InlineData("")]
    public async Task Non_owner_is_rejected(string origin)
    {
        File.WriteAllText(EvalPath("last.json"), Report());
        File.WriteAllLines(EvalPath("history.jsonl"), [HistoryLine("2026-10-17T07:00:00+00:00", 80, 80)]);
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, origin: origin.Length == 0 ? null : origin);

        var (status, body) = await GetAsync(client);

        Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest, status.ToString());
        Assert.DoesNotContain("pass_rate", body, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-10-17", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_or_wrong_bearer_is_unauthorized_and_the_route_is_read_only()
    {
        File.WriteAllText(EvalPath("last.json"), Report());
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var anonymous = Client(app, address, bearer: false);
        using var wrong = Client(app, address, bearer: false);
        wrong.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-token");
        using var owner = Client(app, address);

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(anonymous)).Status);
        var denied = await GetAsync(wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.Status);
        Assert.DoesNotContain("pass_rate", denied.Body, StringComparison.Ordinal);
        foreach (var method in new[] { "POST", "PUT", "DELETE" })
        {
            var response = await owner.SendAsync(new HttpRequestMessage(new HttpMethod(method), Route) { Content = new StringContent("{}") });
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }
    }

    [Fact]
    public async Task Response_never_carries_free_text_or_secrets()
    {
        var longId = "case-" + new string('x', 200);
        var cases = string.Join(
            ",",
            Case(Secret, "router", false, "DETAIL-TEXT " + Secret + " <script>alert(1)</script>"),
            Case(longId, "ro\\u0007ut\\u001ber", false, "DETAIL-TEXT"),
            Case("città-è-ù-日本", "router", false, "DETAIL-TEXT"));
        File.WriteAllText(EvalPath("last.json"), Report(cases: cases));
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var (status, body) = await GetAsync(client);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("SECRETSECRET", body, StringComparison.Ordinal);
        Assert.DoesNotContain("DETAIL-TEXT", body, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", body, StringComparison.Ordinal);
        Assert.DoesNotContain("detail", body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        var failed = json.RootElement.GetProperty("last").GetProperty("failed_cases").EnumerateArray().ToList();
        Assert.All(failed, f =>
        {
            Assert.True(f.GetProperty("id").GetString()!.Length <= 64);
            Assert.DoesNotContain(f.GetProperty("id").GetString()!, c => char.IsControl(c));
            Assert.DoesNotContain(f.GetProperty("category").GetString()!, c => char.IsControl(c));
        });
        Assert.Contains(failed, f => f.GetProperty("id").GetString() == "città-è-ù-日本");
        Assert.Contains(failed, f => f.GetProperty("category").GetString() == "router" && f.GetProperty("id").GetString()!.StartsWith("case-x", StringComparison.Ordinal));
        Assert.Contains(failed, f => f.GetProperty("id").GetString()!.Length == 64);
    }

    [Fact]
    public async Task Trend_is_bounded()
    {
        var lines = Enumerable.Range(0, 10_000).Select(i => HistoryLine("2026-10-17T07:00:00+00:00", i % 80, 80)).ToArray();
        File.WriteAllLines(EvalPath("history.jsonl"), lines);
        Assert.True(new FileInfo(EvalPath("history.jsonl")).Length > 600_000);
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var (status, body) = await GetAsync(client);

        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        var trend = json.RootElement.GetProperty("trend").EnumerateArray().Select(t => t.GetProperty("passed").GetInt32()).ToList();
        Assert.Equal(20, trend.Count);
        // Oldest first: the last 20 lines of the file, 9980..9999 modulo 80.
        Assert.Equal(Enumerable.Range(9980, 20).Select(i => i % 80), trend);
    }

    [Fact]
    public async Task Partial_write_is_ignored()
    {
        // A history line cut in half by a concurrent eval.ps1 write (no final newline) and a half-written last.json.
        File.WriteAllText(EvalPath("history.jsonl"), HistoryLine("2026-10-16T07:00:00+00:00", 70, 80) + "\n" + HistoryLine("2026-10-17T07:00:00+00:00", 75, 80)[..40]);
        File.WriteAllText(EvalPath("last.json"), Report()[..60]);
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var (status, body) = await GetAsync(client);

        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("last").ValueKind);
        Assert.Equal([70], json.RootElement.GetProperty("trend").EnumerateArray().Select(t => t.GetProperty("passed").GetInt32()));
    }

    [Fact]
    public async Task Odd_encodings_are_read_or_skipped_never_fatal()
    {
        File.WriteAllText(EvalPath("last.json"), Report().Replace(",", ",\r\n", StringComparison.Ordinal), new UTF8Encoding(true));
        File.WriteAllText(EvalPath("history.jsonl"), "﻿" + HistoryLine("2026-10-16T07:00:00+00:00", 70, 80) + "\r\n\0\0\r\n" + HistoryLine("2026-10-17T07:00:00+00:00", 75, 80) + "\r\n", new UTF8Encoding(false));
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var (status, body) = await GetAsync(client);

        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(6, json.RootElement.GetProperty("last").GetProperty("overall").GetProperty("passed").GetInt32());
        Assert.Equal([70, 75], json.RootElement.GetProperty("trend").EnumerateArray().Select(t => t.GetProperty("passed").GetInt32()));
    }

    [Fact]
    public void A_cancelled_read_is_honoured()
    {
        File.WriteAllText(EvalPath("last.json"), Report());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => EvalHistory.Read(_dataRoot, null, cancelled.Token));
    }

    [Fact]
    public async Task Panel_is_served_and_safe()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, bearer: false, origin: null);

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains("id=\"quality\"", html, StringComparison.Ordinal);
        Assert.Equal("sistema", Panel.PanelHtml.LensOf(html, "quality"));
        Assert.Contains("\"/quality\"", html, StringComparison.Ordinal);
        Assert.Contains("Nessuna valutazione ancora: esegui scripts\\\\eval.ps1 -Publish", html, StringComparison.Ordinal);
        Assert.Contains("qaLoad()", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/*QUALITY_", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<!--QUALITY_", html, StringComparison.Ordinal);
        // Data is rendered as text only: the panel's own code never touches innerHTML and friends, and holds no token in browser storage.
        var own = QualityPanel.SectionHtml + QualityPanel.Script;
        foreach (var banned in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "onclick=", "localStorage", "sessionStorage" })
        {
            Assert.DoesNotContain(banned, own, StringComparison.Ordinal);
        }

        Assert.Contains("textContent", QualityPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Quality_panel_shows_expect_before_accept()
    {
        var script = QualityPanel.Script;
        var row = script[script.IndexOf("function qaDraftRow", StringComparison.Ordinal)..script.IndexOf("function qaReviewRender", StringComparison.Ordinal)];

        // The expected result is shown (compact JSON, capped, text only) before the owner can press "Accetta".
        Assert.Contains("Risultato atteso:", row, StringComparison.Ordinal);
        Assert.Contains("JSON.stringify(d.expect)", script, StringComparison.Ordinal);
        Assert.True(row.IndexOf("Risultato atteso:", StringComparison.Ordinal) < row.IndexOf("\"Accetta\"", StringComparison.Ordinal), "the expect label must come before the Accetta button");
        Assert.Contains("slice(0,300)+\"…\"", script, StringComparison.Ordinal);
        Assert.Contains("Bozza accettata: è tra i casi proposti, diventa stabile dopo 3 valutazioni verdi di fila.", script, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", QualityPanel.SectionHtml + script, StringComparison.Ordinal);
    }

    [Fact]
    public void Quality_panel_lists_proposed_cases_apart_from_the_baseline()
    {
        var html = QualityPanel.SectionHtml;
        var script = QualityPanel.Script;

        Assert.Contains("<h3>Casi proposti</h3>", html, StringComparison.Ordinal);
        Assert.Contains("id=\"qaProposed\"", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Casi non superati", StringComparison.Ordinal) < html.IndexOf("Casi proposti", StringComparison.Ordinal), "proposed block sits under the baseline sections");
        Assert.Contains("cartella dei dati", html, StringComparison.Ordinal);
        Assert.Contains("mai copiati nel repository in automatico", html, StringComparison.Ordinal);
        Assert.Contains("Nessun caso proposto.", script, StringComparison.Ordinal);
        Assert.Contains("data.proposed", script, StringComparison.Ordinal);
        Assert.Contains("superati", script, StringComparison.Ordinal);
        Assert.Contains("stabili", script, StringComparison.Ordinal);
        Assert.Contains("saltati", script, StringComparison.Ordinal);
        Assert.Contains("\"stabile\"", script, StringComparison.Ordinal);
        Assert.Contains("in prova (", script, StringComparison.Ordinal);
        Assert.Contains("/3)", script, StringComparison.Ordinal);
        Assert.Contains("non superato", script, StringComparison.Ordinal);
        Assert.Contains("consecutive_passes", script, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", html + script, StringComparison.Ordinal);
    }
}
