using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// A-008 (mission owner decisions require owner_command) and A-016 (a chunked approve body still binds current_hash).
/// Endpoints are invoked in process through their routed RequestDelegate (built, never started: no Kestrel).
/// </summary>
public sealed class MissionsOwnerOriginTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-owner-origin-" + Guid.NewGuid().ToString("n"));

    public MissionsOwnerOriginTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("/v1/assistant/missions/{id}/approve", "untrusted_content")]
    [InlineData("/v1/assistant/missions/{id}/cancel", "untrusted_content")]
    [InlineData("/v1/assistant/missions/{id}/reject", "self_initiative")]
    [InlineData("/v1/assistant/missions/{id}/approve", "self_initiative")]
    [InlineData("/v1/assistant/runtime/tasks/{id}/cancel", "untrusted_content")]
    [InlineData("/v1/assistant/runtime/tasks/{id}/cancel", "self_initiative")]
    public async Task Mission_owner_decisions_refuse_a_non_owner_origin(string pattern, string originType)
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        // The host is not started here: load the zone rules as the startup service does (before they load the zone check fails closed, 503).
        app.Services.GetRequiredService<ZoneRuleSetProvider>().Reload();

        var status = await InvokeAsync(app, pattern, new() { ["id"] = "no-such-mission" }, body: null, chunked: false, ("X-Ryzhuk-Origin-Type", originType));

        Assert.Equal(StatusCodes.Status403Forbidden, status);
    }

    [Theory]
    [InlineData("/v1/assistant/missions/{id}/approve")]
    [InlineData("/v1/assistant/missions/{id}/cancel")]
    [InlineData("/v1/assistant/missions/{id}/reject")]
    [InlineData("/v1/assistant/runtime/tasks/{id}/cancel")]
    public async Task Mission_owner_decisions_refuse_a_missing_origin(string pattern)
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        // The host is not started here: load the zone rules as the startup service does (before they load the zone check fails closed, 503).
        app.Services.GetRequiredService<ZoneRuleSetProvider>().Reload();

        var status = await InvokeAsync(app, pattern, new() { ["id"] = "no-such-mission" }, body: null, chunked: false);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
    }

    [Fact]
    public async Task Runtime_task_cancel_with_an_owner_origin_passes_the_guard()
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        // The host is not started here: load the zone rules as the startup service does (before they load the zone check fails closed, 503).
        app.Services.GetRequiredService<ZoneRuleSetProvider>().Reload();
        var owner = new (string, string)[] { ("X-Ryzhuk-Origin-Type", "owner_command"), ("X-Ryzhuk-Origin-Channel", "assistant_owner_session") };

        var status = await InvokeAsync(app, "/v1/assistant/runtime/tasks/{id}/cancel", new() { ["id"] = "no-such-task" }, body: null, chunked: false, owner);

        Assert.Equal(StatusCodes.Status404NotFound, status);
    }

    [Fact]
    public async Task Approve_with_a_chunked_body_binds_the_current_hash()
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        // The host is not started here: load the zone rules as the startup service does (before they load the zone check fails closed, 503).
        app.Services.GetRequiredService<ZoneRuleSetProvider>().Reload();
        var approvals = app.Services.GetRequiredService<ApprovalsService>();
        var item = approvals.Enqueue(ApprovalKind.Approval, "res:1", "hash-shown", "test", "reason", "chunked_none", "{}", false);
        var owner = new (string, string)[] { ("X-Ryzhuk-Origin-Type", "owner_command"), ("X-Ryzhuk-Origin-Channel", "assistant_owner_session") };

        // Without a provider the client hash is the only evidence: a wrong chunked hash must be a mismatch, the right one approves.
        var wrong = await InvokeAsync(app, "/v1/assistant/approvals/{id}/approve", new() { ["id"] = item.Id }, "{\"current_hash\":\"other\"}", chunked: true, owner);
        Assert.Equal(StatusCodes.Status409Conflict, wrong);

        var right = await InvokeAsync(app, "/v1/assistant/approvals/{id}/approve", new() { ["id"] = item.Id }, "{\"current_hash\":\"hash-shown\"}", chunked: true, owner);
        Assert.Equal(StatusCodes.Status200OK, right);
    }

    [Fact]
    public async Task Approve_with_a_malformed_chunked_body_is_refused()
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        // The host is not started here: load the zone rules as the startup service does (before they load the zone check fails closed, 503).
        app.Services.GetRequiredService<ZoneRuleSetProvider>().Reload();
        var approvals = app.Services.GetRequiredService<ApprovalsService>();
        var item = approvals.Enqueue(ApprovalKind.Approval, "res:2", "", "test", "reason", "chunked_none", "{}", false);
        var owner = new (string, string)[] { ("X-Ryzhuk-Origin-Type", "owner_command"), ("X-Ryzhuk-Origin-Channel", "assistant_owner_session") };

        var status = await InvokeAsync(app, "/v1/assistant/approvals/{id}/approve", new() { ["id"] = item.Id }, "{not json", chunked: true, owner);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal(ApprovalState.Pending, approvals.Get(item.Id)!.State);
    }

    private static async Task<int> InvokeAsync(
        WebApplication app, string pattern, Dictionary<string, string> routeValues, string? body, bool chunked,
        params (string Name, string Value)[] headers)
    {
        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == pattern
                && e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("POST"));

        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = "POST";
        context.SetEndpoint(endpoint);
        foreach (var (key, value) in routeValues)
        {
            context.Request.RouteValues[key] = value;
        }

        foreach (var (name, value) in headers)
        {
            context.Request.Headers[name] = value;
        }

        if (body is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            context.Request.Body = new MemoryStream(bytes);
            context.Request.ContentType = "application/json";
            if (chunked)
            {
                context.Request.Headers.TransferEncoding = new StringValues("chunked");
            }
            else
            {
                context.Request.ContentLength = bytes.Length;
            }
        }

        context.Response.Body = new MemoryStream();
        await endpoint.RequestDelegate!(context);
        return context.Response.StatusCode;
    }
}
