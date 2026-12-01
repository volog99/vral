using System.Globalization;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-013a: for every pattern in the shipped <c>secret-patterns.json</c> a synthetic sample is redacted by
/// <see cref="SecretRedactor.Redact"/>, by <see cref="SecretRedactor.RedactChunked"/> and by the event log, both as a
/// value and as a property name. A new pattern without a sample fails <see cref="Every_pattern_has_a_sample"/>.
/// </summary>
public sealed class SecretPatternRegressionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-secret-pattern-" + Guid.NewGuid().ToString("n"));
    private readonly SecretRedactor _redactor = SecretRedactor.FromFile(SecretPatternSamples.PatternsPath);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static TheoryData<string> PatternNames()
    {
        var data = new TheoryData<string>();
        foreach (var (name, _) in SecretPatternSamples.LoadPatterns()) data.Add(name);
        return data;
    }

    [Fact]
    public void Every_pattern_has_a_sample()
    {
        var names = SecretPatternSamples.LoadPatterns().Select(static p => p.Name).ToList();

        Assert.All(names, n => Assert.True(SecretPatternSamples.ByName.ContainsKey(n), "no sample for pattern " + n));
        Assert.All(SecretPatternSamples.ByName.Keys, k => Assert.Contains(k, names));
    }

    [Theory]
    [MemberData(nameof(PatternNames))]
    public void Sample_is_exactly_what_the_pattern_matches(string name)
    {
        var regex = SecretPatternSamples.LoadPatterns().Single(p => p.Name == name).Regex;
        var sample = SecretPatternSamples.ByName[name];

        var match = regex.Match(sample);

        Assert.True(match.Success, name);
        Assert.Equal(sample, match.Value);
    }

    [Theory]
    [MemberData(nameof(PatternNames))]
    public void Redact_and_RedactChunked_remove_the_sample(string name)
    {
        var sample = SecretPatternSamples.ByName[name];
        var text = $"before {sample} after";

        var plain = _redactor.Redact(text);
        var chunked = _redactor.RedactChunked(text);

        Assert.DoesNotContain(sample, plain);
        Assert.Contains("[REDACTED:", plain);
        Assert.True(chunked.Complete);
        Assert.DoesNotContain(sample, chunked.Text);
        Assert.Equal(plain, chunked.Text);
    }

    [Theory]
    [MemberData(nameof(PatternNames))]
    public void Event_log_redacts_the_sample_as_a_value_and_as_a_key(string name)
    {
        var sample = SecretPatternSamples.ByName[name];
        var store = new EventLogStore(_dir, _redactor, clock: new FixedClock(Now));

        var data = new Dictionary<string, object?>
        {
            ["note"] = $"before {sample} after",
            [sample] = "keyed-value",
            ["harmless"] = "plain text",
        };
        store.Append(Envelope(name, data));

        var line = Assert.Single(File.ReadAllLines(Directory.GetFiles(_dir).Single()));
        using var doc = JsonDocument.Parse(line);
        var stored = doc.RootElement.GetProperty("data");

        // The sample may be JSON-escaped on disk (newlines, '+'): check the parsed tree as well as the raw line.
        Assert.DoesNotContain(sample, line);
        Assert.DoesNotContain(sample, stored.GetRawText());
        Assert.DoesNotContain(sample, stored.EnumerateObject().Select(static p => p.Name));
        Assert.Contains("[REDACTED:", stored.GetProperty("note").GetString());
        Assert.Equal("plain text", stored.GetProperty("harmless").GetString());
        Assert.Equal("[REDACTED]", stored.GetProperty("[REDACTED_KEY_1]").GetString());
        Assert.Equal(3, stored.EnumerateObject().Count());
    }

    private static EventEnvelope Envelope(string id, object data) => new()
    {
        Id = id,
        Type = "rz.test.one",
        Time = Now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
        Subject = "test",
        DataSchema = "rz.event.test/1.0",
        Data = data,
        CorrelationId = "corr",
        RzActorType = ActorType.System,
        RzActorId = "tester",
        RzVisibility = EventVisibility.Owner,
        RzRisk = EventRisk.Low,
    };

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
