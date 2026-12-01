using Microsoft.Extensions.Configuration;

namespace Ryzhuk.Assistant.Core;

/// <summary>
/// NAME1: the single point that knows how the owner calls the assistant (the display name). It is data, bound once from
/// <see cref="ConfigKey"/>; no identifier, route, path or marker is derived from it.
/// </summary>
public sealed class ProductInfo
{
    public const string ConfigKey = "Assistant:DisplayName";
    public const string DefaultDisplayName = "Carlo";
    private const int MaxDisplayNameLength = 40;

    /// <summary>Trimmed, 1 to 40 characters, no control characters; anything else (empty, too long, control char) is <see cref="DefaultDisplayName"/>.</summary>
    public string DisplayName { get; }

    public ProductInfo(string? configured)
    {
        var trimmed = configured?.Trim();
        DisplayName = trimmed is { Length: > 0 and <= MaxDisplayNameLength } && !trimmed.Any(char.IsControl) ? trimmed : DefaultDisplayName;
    }

    public static ProductInfo FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new ProductInfo(configuration[ConfigKey]);
    }
}
