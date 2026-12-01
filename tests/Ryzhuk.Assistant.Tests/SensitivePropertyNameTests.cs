using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-013a: property-name rules of the event log redactor, table driven in both directions.</summary>
public sealed class SensitivePropertyNameTests
{
    [Theory]
    [InlineData("max_tokens")]
    [InlineData("tokens_used")]
    [InlineData("token_count")]
    [InlineData("token_size")]
    [InlineData("token_budget")]
    [InlineData("input_tokens")]
    [InlineData("output_tokens")]
    [InlineData("total_tokens")]
    [InlineData("tokenizer")]
    [InlineData("maxTokens")]
    [InlineData("inputTokens")]
    [InlineData("TotalTokens")]
    [InlineData("completion-tokens")]
    [InlineData("prompt.tokens")]
    [InlineData("max_output_tokens")]
    [InlineData("tokenizer_name")]
    [InlineData("token_limit")]
    [InlineData("cached_tokens")]
    [InlineData("reasoning_tokens")]
    [InlineData("name")]
    [InlineData("status")]
    [InlineData("root_path")]
    [InlineData("footprint")]
    [InlineData("tokens_per_second")]
    public void Counters_and_unrelated_names_are_not_sensitive(string name)
    {
        Assert.False(SensitivePropertyName.IsSensitive(name), name);
    }

    [Theory]
    [InlineData("access_token")]
    [InlineData("refresh_token")]
    [InlineData("id_token")]
    [InlineData("token")]
    [InlineData("Token")]
    [InlineData("tokens")]
    [InlineData("auth_token")]
    [InlineData("api_key")]
    [InlineData("apikey")]
    [InlineData("APIKey")]
    [InlineData("X-Api-Key")]
    [InlineData("secret")]
    [InlineData("password")]
    [InlineData("passwd")]
    [InlineData("client_secret")]
    [InlineData("clientSecret")]
    [InlineData("authorization")]
    [InlineData("Authorization")]
    [InlineData("cookie")]
    [InlineData("Set-Cookie")]
    [InlineData("private_key")]
    [InlineData("privateKey")]
    [InlineData("credentials")]
    [InlineData("accessToken")]
    [InlineData("bearertoken")]
    [InlineData("csrf_token")]
    // A credential qualifier vetoes the counter reading: these stay redacted even next to a count-like word.
    [InlineData("access_token_count")]
    [InlineData("max_refresh_token")]
    [InlineData("token_secret")]
    // A singular token is a credential unless a count word FOLLOWS it; a preceding count word only exempts the plural.
    [InlineData("cachedToken")]
    [InlineData("usedToken")]
    [InlineData("lastUsedToken")]
    [InlineData("inputToken")]
    [InlineData("promptToken")]
    [InlineData("outputToken")]
    [InlineData("max_token")]
    [InlineData("token_used")]
    [InlineData("to_ken")]
    [InlineData("TO-KEN")]
    [InlineData("tok.en_value")]
    [InlineData("maxtokens")]
    // Further credential fragments.
    [InlineData("passphrase")]
    [InlineData("pwd")]
    [InlineData("ssh_key")]
    [InlineData("sshKey")]
    [InlineData("signature")]
    [InlineData("session_id")]
    [InlineData("sessionId")]
    [InlineData("bearer")]
    [InlineData("jwt")]
    [InlineData("otp")]
    [InlineData("one-time-otp")]
    public void Credential_names_are_sensitive(string name)
    {
        Assert.True(SensitivePropertyName.IsSensitive(name), name);
    }

    [Theory]
    [InlineData("")]
    public void Empty_name_is_not_sensitive(string name)
    {
        Assert.False(SensitivePropertyName.IsSensitive(name));
    }

    [Theory]
    [InlineData("maxTokens", new[] { "max", "tokens" })]
    [InlineData("APIKey", new[] { "api", "key" })]
    [InlineData("X-Api-Key", new[] { "x", "api", "key" })]
    [InlineData("prompt.tokens_used", new[] { "prompt", "tokens", "used" })]
    [InlineData("oauth2Token", new[] { "oauth", "2", "token" })]
    public void Names_are_split_on_separators_and_case_boundaries(string name, string[] expected)
    {
        Assert.Equal(expected, SensitivePropertyName.Split(name));
    }
}
