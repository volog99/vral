using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>MEMHYGIENE1: <c>GET /v1/assistant/memory/hygiene</c> on an in-process Kestrel host built like production (temp data dir).</summary>
[Trait("Category", "Slow")]
public sealed class MemoryHygieneEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/memory/hygiene";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-memhyg-api-" + Guid.NewGuid().ToString("n"));

    public MemoryHygieneEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static void SeedHypothesis(OwnerApiHost host, string id, int ageDays)
    {
        var at = DateTimeOffset.UtcNow.AddDays(-ageDays).ToString("O");
        host.Services.GetRequiredService<MemoryStore>().Insert(new MemoryItem(id, MemoryKinds.Preference, "Forse preferisce il tè", null, null, PreferenceClasses.Ipotesi, "owner", at, at));
    }

    [Fact]
    public async Task Unauthorized_Returns403()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        SeedHypothesis(host, "h1", 30);

        foreach (var origin in new[] { "self_initiative", "untrusted_content" })
        {
            using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: origin));
            var raw = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.DoesNotContain("stale_hypotheses", raw, StringComparison.Ordinal);
        }

        Assert.Equal(2, host.Audit("memory_hygiene.denied").Count);
    }

    [Fact]
    public async Task HostileQuery_Ignored_200()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        SeedHypothesis(host, "h1", 30);

        var plain = await host.CallAsync(HttpMethod.Get, Route);
        var hostile = await host.CallAsync(HttpMethod.Get, Route + "?limit=-1&x=%00");

        Assert.Equal(200, hostile.Status);
        Assert.Equal(plain.Body.ToString(), hostile.Body.ToString());
        Assert.Equal("h1", hostile.Body.GetProperty("stale_hypotheses").GetProperty("items")[0].GetProperty("id").GetString());
        foreach (var section in new[] { "stale_hypotheses", "contradictions", "retention_due" })
        {
            Assert.True(hostile.Body.GetProperty(section).GetProperty("available").GetBoolean());
        }

        Assert.False(string.IsNullOrWhiteSpace(hostile.Body.GetProperty("text_it").GetString()));
    }

    [Fact]
    public async Task Success_WritesNoAudit()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        SeedHypothesis(host, "h1", 30);

        var (status, _) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.Empty(host.Audit("memory_hygiene"));
    }

    [Fact]
    public async Task StoreError_Returns503_AuditUnavailable()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var rename = connection.CreateCommand();
            rename.CommandText = "ALTER TABLE memory_items RENAME TO memory_items_gone";
            rename.ExecuteNonQuery();
        }

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("memory_items", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(raw);
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("message").GetString()));
        var record = Assert.Single(host.Audit("memory_hygiene.unavailable"));
        Assert.Contains("error=", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("memory_items", record.Detail ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task MemoryHygiene_requires_bearer()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        SeedHypothesis(host, "h1", 30);

        using var none = await host.SendAsync(host.Request(HttpMethod.Get, Route, bearer: false));
        var noneBody = await none.Content.ReadAsStringAsync();
        var wrongRequest = host.Request(HttpMethod.Get, Route, bearer: false);
        wrongRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-" + Guid.NewGuid().ToString("n"));
        using var wrong = await host.SendAsync(wrongRequest);
        var wrongBody = await wrong.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        foreach (var raw in new[] { noneBody, wrongBody })
        {
            Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
            Assert.DoesNotContain("stale_hypotheses", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Forse preferisce", raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task StoreError_WithBrokenAudit_Still503()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var rename = connection.CreateCommand();
            rename.CommandText = "ALTER TABLE memory_items RENAME TO memory_items_gone";
            rename.ExecuteNonQuery();
        }

        host.BreakAuditLedger();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("memory_items", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
    }
}
