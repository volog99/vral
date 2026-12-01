using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>Price of one model in USD per million tokens. Numerically equal to micro-USD per token.</summary>
public sealed record ModelPrice(decimal Input, decimal Output, decimal CacheWrite5m, decimal CacheWrite1h, decimal CacheRead);

/// <summary>
/// Versioned, owner-overridable price list used to estimate agent cost from token counts.
/// An unknown model or unknown usage yields <c>null</c> ("sconosciuto"), never zero.
/// </summary>
public sealed partial class AgentPriceList
{
    /// <summary>Largest price-list file accepted; anything bigger is rejected and the default is used.</summary>
    public const int MaxFileBytes = 64 * 1024;

    private const int MaxTextChars = 200;

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    private const decimal MaxPlausiblePrice = 1_000_000m;

    public required string Version { get; init; }

    public required DateOnly ValidFrom { get; init; }

    public string? Source { get; init; }

    public required IReadOnlyDictionary<string, ModelPrice> Models { get; init; }

    /// <summary>Official Anthropic API prices read from the pricing page on 2026-10-13.</summary>
    public static AgentPriceList Default { get; } = new()
    {
        Version = "2026-10-13",
        ValidFrom = new DateOnly(2026, 10, 13),
        Source = "https://platform.claude.com/docs/en/about-claude/pricing",
        Models = new ReadOnlyDictionary<string, ModelPrice>(new Dictionary<string, ModelPrice>(StringComparer.Ordinal)
        {
            ["claude-fable-5-1"] = new(Input: 10m, Output: 50m, CacheWrite5m: 12.50m, CacheWrite1h: 20m, CacheRead: 0.25m),
            ["claude-opus-5-5"] = new(Input: 4m, Output: 20m, CacheWrite5m: 5m, CacheWrite1h: 8m, CacheRead: 0.20m),
            ["claude-sonnet-5-5"] = new(Input: 2m, Output: 10m, CacheWrite5m: 2.50m, CacheWrite1h: 4m, CacheRead: 0.10m),
            ["claude-haiku-4-5"] = new(Input: 1m, Output: 5m, CacheWrite5m: 1.25m, CacheWrite1h: 2m, CacheRead: 0.10m),
        }),
    };

    /// <summary>
    /// Loads a price list from <paramref name="path"/>. A missing file yields <see cref="Default"/> with no error;
    /// an unreadable, oversized or invalid file yields <see cref="Default"/> with a generic error (no path or content echoed).
    /// </summary>
    public static AgentPriceList Load(string path, out string? error)
    {
        error = null;
        byte[] bytes;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
            if (stream.Length > MaxFileBytes)
            {
                error = "price list file is larger than the 64 KiB limit";
                return Default;
            }

            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                // The file may grow after the length check: enforce the cap on what is actually read.
                if (buffer.Length + read > MaxFileBytes)
                {
                    error = "price list file is larger than the 64 KiB limit";
                    return Default;
                }

                buffer.Write(chunk, 0, read);
            }

            bytes = buffer.ToArray();
        }
        catch (FileNotFoundException)
        {
            return Default;
        }
        catch (DirectoryNotFoundException)
        {
            return Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = "price list file could not be read";
            return Default;
        }

        try
        {
            // Windows editors (Notepad) save a UTF-8 BOM, which the span-based deserializer rejects.
            ReadOnlySpan<byte> json = bytes;
            if (json.StartsWith(Utf8Bom))
            {
                json = json[Utf8Bom.Length..];
            }

            var dto = JsonSerializer.Deserialize<PriceListFile>(json, RyzhukJson.Options);
            var parsed = Validate(dto);
            if (parsed is null)
            {
                error = "price list file is invalid";
                return Default;
            }

            return parsed;
        }
        catch (JsonException)
        {
            error = "price list file is not valid JSON";
            return Default;
        }
    }

    /// <summary>
    /// Estimates the cost in micro-USD. Returns null for an unknown model, when no priced token field is known,
    /// or when a count is negative. Null token fields count as zero once at least one priced field is known.
    /// Thinking tokens are part of <see cref="TokenUsage.Output"/> and are not priced twice.
    /// </summary>
    public long? EstimateCostMicroUsd(string? model, TokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        if (string.IsNullOrEmpty(model) || !TryFindPrice(model, out var price))
        {
            return null;
        }

        long?[] counts = [usage.Input, usage.Output, usage.CacheWrite5m, usage.CacheWrite1h, usage.CacheRead];
        if (counts.All(c => c is null) || counts.Any(c => c < 0))
        {
            return null;
        }

        // USD per MTok x tokens = micro-USD. Decimal keeps fractional prices (0.20) exact.
        var total =
            (usage.Input ?? 0) * price.Input
            + (usage.Output ?? 0) * price.Output
            + (usage.CacheWrite5m ?? 0) * price.CacheWrite5m
            + (usage.CacheWrite1h ?? 0) * price.CacheWrite1h
            + (usage.CacheRead ?? 0) * price.CacheRead;

        var rounded = Math.Round(total, 0, MidpointRounding.AwayFromZero);
        return rounded > long.MaxValue ? null : (long)rounded;
    }

    private bool TryFindPrice(string model, out ModelPrice price)
    {
        if (Models.TryGetValue(model, out price!))
        {
            return true;
        }

        var match = DateSuffix().Match(model);
        return match.Success && Models.TryGetValue(model[..match.Index], out price!);
    }

    private static AgentPriceList? Validate(PriceListFile? dto)
    {
        if (dto is null
            || string.IsNullOrWhiteSpace(dto.Version)
            || dto.ValidFrom is not { } validFrom
            || dto.Models is not { Count: > 0 })
        {
            return null;
        }

        var models = new Dictionary<string, ModelPrice>(StringComparer.Ordinal);
        foreach (var (id, entry) in dto.Models)
        {
            if (string.IsNullOrWhiteSpace(id)
                || entry is not { Input: { } input, Output: { } output, CacheWrite5m: { } cw5m, CacheWrite1h: { } cw1h, CacheRead: { } cr }
                || !IsPlausible(input) || !IsPlausible(output) || !IsPlausible(cw5m) || !IsPlausible(cw1h) || !IsPlausible(cr))
            {
                return null;
            }

            models[id] = new ModelPrice(input, output, cw5m, cw1h, cr);
        }

        // Sanitizing can empty a string that looked non-blank (e.g. only zero-width characters).
        var version = Sanitize(dto.Version);
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var source = string.IsNullOrWhiteSpace(dto.Source) ? null : Sanitize(dto.Source);
        return new AgentPriceList
        {
            Version = version,
            ValidFrom = validFrom,
            Source = string.IsNullOrWhiteSpace(source) ? null : source,
            Models = new ReadOnlyDictionary<string, ModelPrice>(models),
        };
    }

    private static bool IsPlausible(decimal price) => price >= 0m && price <= MaxPlausiblePrice;

    private static string Sanitize(string text) => UntrustedText.Bound(UntrustedText.StripInvisible(text), MaxTextChars);

    // ASCII digits only ([0-9], not \d) and \z (not $, which also matches before a trailing newline).
    [GeneratedRegex(@"-[0-9]{8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DateSuffix();

    private sealed record PriceListFile(string? Version, DateOnly? ValidFrom, string? Source, Dictionary<string, PriceEntry?>? Models);

    // SnakeCaseLower does not split before a digit ("cache_write5m"), so the spec's names are pinned explicitly.
    private sealed record PriceEntry(
        decimal? Input,
        decimal? Output,
        [property: JsonPropertyName("cache_write_5m")] decimal? CacheWrite5m,
        [property: JsonPropertyName("cache_write_1h")] decimal? CacheWrite1h,
        decimal? CacheRead);
}
