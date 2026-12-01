using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Registries;

/// <summary>
/// Client HTTP verso i provider di modelli (T-016, requisito 3): Ollama nativo
/// (/api/tags, /api/chat) e i quattro OpenAI-compatibili (/v1/models,
/// /v1/chat/completions). Un solo HttpClient per processo, timeout breve: la scoperta e
/// il test non devono bloccare l'endpoint a lungo (RFC-008, nessuna azione bloccante di
/// rete verso un provider locale che non risponde).
/// </summary>
public sealed class ModelProviderClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static string DefaultBaseUrl(ModelProvider provider) => provider switch
    {
        ModelProvider.Ollama => "http://127.0.0.1:11434",
        ModelProvider.OpenRouter => "https://openrouter.ai/api",
        ModelProvider.DeepSeekApi => "https://api.deepseek.com",
        _ => "",
    };

    public async Task<(bool Success, IReadOnlyList<DiscoveredModel> Models, string? Error)> DiscoverAsync(
        ModelProvider provider, string baseUrl, string? apiKey, CancellationToken ct)
    {
        try
        {
            if (provider == ModelProvider.Ollama)
            {
                using var response = await Http.GetAsync(Combine(baseUrl, "/api/tags"), ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return (false, [], $"Ollama /api/tags -> {(int)response.StatusCode}");
                }

                var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct).ConfigureAwait(false);
                var models = new List<DiscoveredModel>();
                if (body.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                        if (!string.IsNullOrEmpty(name))
                        {
                            models.Add(new DiscoveredModel { Id = name });
                        }
                    }
                }

                return (true, models, null);
            }

            // OpenAI-compatibile: llama_cpp, lm_studio, vllm, openrouter, deepseek_api.
            using var request = new HttpRequestMessage(HttpMethod.Get, Combine(baseUrl, "/v1/models"));
            if (!string.IsNullOrEmpty(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }

            using var openAiResponse = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!openAiResponse.IsSuccessStatusCode)
            {
                return (false, [], $"{baseUrl}/v1/models -> {(int)openAiResponse.StatusCode}");
            }

            var openAiBody = await openAiResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct).ConfigureAwait(false);
            var discovered = new List<DiscoveredModel>();
            if (openAiBody.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                    if (!string.IsNullOrEmpty(id))
                    {
                        discovered.Add(new DiscoveredModel { Id = id });
                    }
                }
            }

            return (true, discovered, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (false, [], ex.Message);
        }
    }

    public async Task<ModelTestResult> TestAsync(ModelProvider provider, string baseUrl, string? apiKey, string modelId, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            string? excerpt;
            if (provider == ModelProvider.Ollama)
            {
                var payload = new
                {
                    model = modelId,
                    messages = new[] { new { role = "user", content = "ping" } },
                    stream = false,
                };
                using var response = await Http.PostAsJsonAsync(Combine(baseUrl, "/api/chat"), payload, ct).ConfigureAwait(false);
                stopwatch.Stop();
                if (!response.IsSuccessStatusCode)
                {
                    return Failure(stopwatch, $"Ollama /api/chat -> {(int)response.StatusCode}");
                }

                var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct).ConfigureAwait(false);
                excerpt = body.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)
                    ? content.GetString()
                    : null;
            }
            else
            {
                var payload = new
                {
                    model = modelId,
                    messages = new[] { new { role = "user", content = "ping" } },
                };
                using var request = new HttpRequestMessage(HttpMethod.Post, Combine(baseUrl, "/v1/chat/completions"))
                {
                    Content = JsonContent.Create(payload),
                };
                if (!string.IsNullOrEmpty(apiKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                }

                using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                stopwatch.Stop();
                if (!response.IsSuccessStatusCode)
                {
                    return Failure(stopwatch, $"{baseUrl}/v1/chat/completions -> {(int)response.StatusCode}");
                }

                var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct).ConfigureAwait(false);
                excerpt = body.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0
                    && choices[0].TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)
                    ? content.GetString()
                    : null;
            }

            return new ModelTestResult
            {
                Success = true,
                LatencyMs = stopwatch.ElapsedMilliseconds,
                ResponseExcerpt = Truncate(excerpt),
                TestedAt = DateTimeOffset.UtcNow.ToString("O"),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            stopwatch.Stop();
            return Failure(stopwatch, ex.Message);
        }
    }

    private static ModelTestResult Failure(Stopwatch stopwatch, string error) => new()
    {
        Success = false,
        LatencyMs = stopwatch.ElapsedMilliseconds,
        Error = error,
        TestedAt = DateTimeOffset.UtcNow.ToString("O"),
    };

    private static string? Truncate(string? value) => value is { Length: > 200 } ? value[..200] : value;

    private static string Combine(string baseUrl, string path) => baseUrl.TrimEnd('/') + path;
}
