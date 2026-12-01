using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Regression tests of the code audit 1017 API findings A-009 and A-016: malformed request bodies are client errors, never a 500.</summary>
public sealed class ApiAuditRegressionTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-apiaudit-" + Guid.NewGuid().ToString("n"));

    public ApiAuditRegressionTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    [Theory]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task A009_patch_config_with_a_non_json_content_type_is_415(string? contentType)
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);

        var status = await InvokeAsync(app, "PATCH", "/v1/assistant/config", [], "{}", contentType);

        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, status);
    }

    [Fact]
    public async Task A009_a_json_content_type_with_a_charset_still_reaches_the_endpoint()
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        // The host is not started here: load the zone rules as the startup service does (before they load the zone check fails closed, 503).
        app.Services.GetRequiredService<ZoneRuleSetProvider>().Reload();

        var status = await InvokeAsync(app, "PATCH", "/v1/assistant/config", [], "{}", "application/json; charset=utf-8");

        Assert.NotEqual(StatusCodes.Status415UnsupportedMediaType, status);
        Assert.True(status < 500, $"status {status}");
    }

    [Fact]
    public async Task A016_approve_with_a_non_object_json_body_is_a_client_error()
    {
        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);

        var status = await InvokeAsync(app, "POST", "/v1/assistant/approvals/{id}/approve", new() { ["id"] = "x" }, "[]", "application/json");

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
    }

    private static async Task<int> InvokeAsync(WebApplication app, string method, string pattern, Dictionary<string, string> routeValues, string body, string? contentType)
    {
        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == pattern
                && e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));

        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = method;
        context.SetEndpoint(endpoint);
        foreach (var (key, value) in routeValues)
        {
            context.Request.RouteValues[key] = value;
        }

        context.Request.Headers["X-Ryzhuk-Origin-Type"] = "owner_command";
        context.Request.Headers["X-Ryzhuk-Origin-Channel"] = "local_cli";
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = bytes.Length;
        context.Request.ContentType = contentType;
        context.Response.Body = new MemoryStream();
        await endpoint.RequestDelegate!(context);
        return context.Response.StatusCode;
    }
}
