using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class OwnerBearerAuthMiddlewareDashboardTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-dashboard-auth-" + Guid.NewGuid().ToString("n"));

    public OwnerBearerAuthMiddlewareDashboardTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Static_dashboard_can_load_without_token_so_owner_can_enter_it()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/assistant";
        var nextCalled = false;
        var middleware = new OwnerBearerAuthMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, new OwnerTokenStore(new AssistantDataPaths(_dataRoot)), new PanelSessionStore(), new AuditLedger(new AssistantDataPaths(_dataRoot)));

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/v1/assistant/status")]
    [InlineData("POST", "/assistant")]
    [InlineData("GET", "/assistant/other")]
    public async Task All_other_routes_remain_protected_without_a_bearer(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        var nextCalled = false;
        var middleware = new OwnerBearerAuthMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, new OwnerTokenStore(new AssistantDataPaths(_dataRoot)), new PanelSessionStore(), new AuditLedger(new AssistantDataPaths(_dataRoot)));

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
    }
}
