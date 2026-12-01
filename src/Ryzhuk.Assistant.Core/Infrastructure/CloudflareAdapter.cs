using System.Net.Http.Headers;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Infrastructure;

public sealed class CloudflareAdapter(HttpClient httpClient, InfrastructureCredentialStore credentials) : IInfrastructureProvider
{
    public InfrastructureProvider Provider => InfrastructureProvider.Cloudflare;

    public async Task<InfrastructureOperationResult> ExecuteAsync(
        InfrastructureOperation operation,
        CancellationToken cancellationToken = default)
    {
        EnsureReadOnly(operation);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.cloudflare.com/client/v4/user/tokens/verify");
        request.Headers.UserAgent.ParseAdd("RyzhukAssistant/1.0");
        var token = credentials.Get("cloudflare.token");
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return new(operation.TargetId, operation.Operation, false, false,
                $"Cloudflare preflight failed: HTTP {(int)response.StatusCode}.", Guid.NewGuid().ToString("N"));

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var success = json.RootElement.TryGetProperty("success", out var value) && value.GetBoolean();
        return new(operation.TargetId, operation.Operation, success, success,
            success ? "Cloudflare API token verified." : "Cloudflare rejected the API token.",
            Guid.NewGuid().ToString("N"));
    }

    private static void EnsureReadOnly(InfrastructureOperation operation)
    {
        if (operation.Risk != InfrastructureRisk.ReadOnly)
            throw new InvalidOperationException("Cloudflare adapter currently implements read-only preflight only.");
    }
}
