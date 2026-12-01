using System.Net.Http.Headers;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Infrastructure;

public sealed class GitHubAdapter(HttpClient httpClient, InfrastructureCredentialStore credentials) : IInfrastructureProvider
{
    public InfrastructureProvider Provider => InfrastructureProvider.GitHub;

    public async Task<InfrastructureOperationResult> ExecuteAsync(
        InfrastructureOperation operation,
        CancellationToken cancellationToken = default)
    {
        EnsureReadOnly(operation);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
        request.Headers.UserAgent.ParseAdd("RyzhukAssistant/1.0");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        var token = credentials.Get("github.token");
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            return new(operation.TargetId, operation.Operation, false, false,
                $"GitHub preflight failed: HTTP {(int)response.StatusCode}.", Guid.NewGuid().ToString("N"));

        using var json = JsonDocument.Parse(body);
        var login = json.RootElement.TryGetProperty("login", out var value) ? value.GetString() : null;
        return new(operation.TargetId, operation.Operation, true, true,
            string.IsNullOrWhiteSpace(login) ? "GitHub authentication verified." : $"GitHub authentication verified for {login}.",
            Guid.NewGuid().ToString("N"));
    }

    private static void EnsureReadOnly(InfrastructureOperation operation)
    {
        if (operation.Risk != InfrastructureRisk.ReadOnly)
            throw new InvalidOperationException("GitHub adapter currently implements read-only preflight only.");
    }
}
