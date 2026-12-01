using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>OLLAMALOCAL1: the assistant talks to Ollama on the loopback interface only. Pure unit tests, no host, no network.</summary>
public sealed class OllamaLoopbackTests
{
    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("http://127.0.0.1:11434")]
    [InlineData("http://127.9.9.9:1")]
    [InlineData("http://[::1]:11434")]
    [InlineData("https://LOCALHOST:11434")]
    public void Validate_AcceptsLoopbackHosts(string url)
    {
        var settings = new ChatSettings { OllamaBaseUrl = url };

        settings.Validate();
    }

    [Fact]
    public void Validate_AcceptsProductionDefaultOptions()
    {
        new ChatSettings().Validate();
    }

    [Theory]
    [InlineData("http://0.0.0.0:11434")]
    [InlineData("http://192.168.1.10:11434")]
    [InlineData("http://ollama.internal.test:11434")]
    [InlineData("http://localhost.evil.test:11434")]
    [InlineData("http://127.0.0.1.nip.io:11434")]
    [InlineData("http://[::ffff:8.8.8.8]:11434")]
    [InlineData("http://user@10.0.0.1:11434")]
    public void Validate_RejectsNonLoopbackHosts_WithoutEchoingTheValue(string url)
    {
        var settings = new ChatSettings { OllamaBaseUrl = url };

        var error = Assert.Throws<InvalidOperationException>(settings.Validate);

        Assert.Contains("Chat:OllamaBaseUrl", error.Message, StringComparison.Ordinal);
        var uri = new Uri(url);
        foreach (var part in new[] { url, uri.Host, uri.UserInfo }.Where(p => p.Length > 0))
        {
            Assert.DoesNotContain(part, error.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
