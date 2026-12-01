using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-006 Phase 1: agent-activity domain enums and the versioned price list. Pure, no network, temp files only.</summary>
public sealed class AgentPriceListTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-pricelist-" + Guid.NewGuid().ToString("n"));

    public AgentPriceListTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static TokenUsage Usage(long? input = null, long? output = null, long? cw5m = null, long? cw1h = null, long? cr = null, long? thinking = null) =>
        new(input, output, cw5m, cw1h, cr, thinking);

    private string WriteFile(string content)
    {
        var path = Path.Combine(_base, Guid.NewGuid().ToString("n") + ".json");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Default_CarriesOfficialVersionSourceAndModels()
    {
        var list = AgentPriceList.Default;

        Assert.Equal("2026-10-13", list.Version);
        Assert.Equal(new DateOnly(2026, 10, 13), list.ValidFrom);
        Assert.Equal("https://platform.claude.com/docs/en/about-claude/pricing", list.Source);
        Assert.Equal(new ModelPrice(10m, 50m, 12.50m, 20m, 0.25m), list.Models["claude-fable-5-1"]);
        Assert.Equal(new ModelPrice(4m, 20m, 5m, 8m, 0.20m), list.Models["claude-opus-5-5"]);
        Assert.Equal(new ModelPrice(2m, 10m, 2.50m, 4m, 0.10m), list.Models["claude-sonnet-5-5"]);
        Assert.Equal(new ModelPrice(1m, 5m, 1.25m, 2m, 0.10m), list.Models["claude-haiku-4-5"]);
    }

    [Fact]
    public void Estimate_KnownModel()
    {
        var cost = AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5", Usage(input: 1_000_000, output: 0));

        // USD per MTok x tokens = micro-USD: 1M input tokens at 4 USD/MTok = 4,000,000 micro-USD.
        Assert.Equal(AgentPriceList.Default.Models["claude-opus-5-5"].Input * 1_000_000m, (decimal?)cost);
        Assert.Equal(4_000_000L, cost);
    }

    [Fact]
    public void Estimate_SumsEveryComponent_NullFieldsCountAsZero()
    {
        // sonnet: 1000 in (2) + 2000 out (10) + 400 cw5m (2.5) + 300 cw1h (4) + 5000 cr (0.1); thinking is part of output.
        var cost = AgentPriceList.Default.EstimateCostMicroUsd(
            "claude-sonnet-5-5", Usage(input: 1000, output: 2000, cw5m: 400, cw1h: 300, cr: 5000, thinking: 1500));

        Assert.Equal(2000L + 20000L + 1000L + 1200L + 500L, cost);

        Assert.Equal(20_000L, AgentPriceList.Default.EstimateCostMicroUsd("claude-sonnet-5-5", Usage(output: 2000)));
    }

    [Fact]
    public void Estimate_RoundsFractionalMicroUsdAwayFromZero()
    {
        // 1 cache-read token of opus = 0.20 micro-USD -> 0; 3 tokens = 0.60 -> 1.
        Assert.Equal(0L, AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5", Usage(cr: 1)));
        Assert.Equal(1L, AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5", Usage(cr: 3)));
    }

    [Fact]
    public void Estimate_UnknownModel_ReturnsNull()
    {
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-mystery-9", Usage(input: 10)));
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd(null, Usage(input: 10)));
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("", Usage(input: 10)));
    }

    [Fact]
    public void Estimate_AllNullUsage_ReturnsNull()
    {
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5", Usage()));
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5", Usage(thinking: 50)));
    }

    [Fact]
    public void Estimate_DateSuffixedId_MatchesBase()
    {
        var usage = Usage(input: 1234, output: 567);

        Assert.Equal(
            AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5", usage),
            AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5-20261001", usage));
        Assert.NotNull(AgentPriceList.Default.EstimateCostMicroUsd("claude-haiku-4-5-20251001", usage));
    }

    [Fact]
    public void Estimate_ExactIdWinsOverDateStrippedBase()
    {
        var list = new AgentPriceList
        {
            Version = "t",
            ValidFrom = new DateOnly(2026, 1, 1),
            Models = new Dictionary<string, ModelPrice>
            {
                ["claude-x-1"] = new(1m, 1m, 1m, 1m, 1m),
                ["claude-x-1-20260101"] = new(7m, 7m, 7m, 7m, 7m),
            },
        };

        Assert.Equal(7_000L, list.EstimateCostMicroUsd("claude-x-1-20260101", Usage(input: 1000)));
        Assert.Equal(1_000L, list.EstimateCostMicroUsd("claude-x-1-20260202", Usage(input: 1000)));
    }

    [Fact]
    public void Estimate_OnlyAnEightDigitTrailingSuffixIsStripped()
    {
        var usage = Usage(input: 10);

        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5-2026", usage));
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5-202610011", usage));
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5-latest", usage));
    }

    [Theory]
    [InlineData("claude-opus-5-5-20261001\n")]
    [InlineData("claude-opus-5-5-٢٠٢٦١٠٠١")] // Arabic-Indic digits
    public void Estimate_NonAsciiOrNewlineSuffix_ReturnsNull(string model)
    {
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd(model, Usage(input: 10)));
    }

    [Fact]
    public void Estimate_NegativeTokenCounts_ReturnNull()
    {
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-opus-5-5", Usage(input: -1)));
    }

    [Fact]
    public void Estimate_HugeTokenCounts_DoNotThrow()
    {
        Assert.Null(AgentPriceList.Default.EstimateCostMicroUsd("claude-fable-5-1", Usage(output: long.MaxValue, input: long.MaxValue)));
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaultNoError()
    {
        var list = AgentPriceList.Load(Path.Combine(_base, "absent.json"), out var error);

        Assert.Null(error);
        Assert.Same(AgentPriceList.Default, list);
    }

    [Fact]
    public void Load_InvalidJson_ReturnsDefaultWithError()
    {
        var list = AgentPriceList.Load(WriteFile("{ not json"), out var error);

        Assert.NotNull(error);
        Assert.Same(AgentPriceList.Default, list);
    }

    [Fact]
    public void Load_Oversized_ReturnsDefaultWithError()
    {
        var path = WriteFile(new string(' ', 64 * 1024 + 1));

        var list = AgentPriceList.Load(path, out var error);

        Assert.NotNull(error);
        Assert.Same(AgentPriceList.Default, list);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"version":"v","valid_from":"2026-01-01","models":{}}""")]
    [InlineData("""{"version":"","valid_from":"2026-01-01","models":{"m":{"input":1,"output":1,"cache_write_5m":1,"cache_write_1h":1,"cache_read":1}}}""")]
    [InlineData("""{"version":"v","valid_from":"not-a-date","models":{"m":{"input":1,"output":1,"cache_write_5m":1,"cache_write_1h":1,"cache_read":1}}}""")]
    [InlineData("""{"version":"v","valid_from":"2026-01-01","models":{"m":{"input":-1,"output":1,"cache_write_5m":1,"cache_write_1h":1,"cache_read":1}}}""")]
    [InlineData("""{"version":"v","valid_from":"2026-01-01","models":{"m":{"input":1,"output":1}}}""")]
    [InlineData("[]")]
    public void Load_StructurallyInvalid_ReturnsDefaultWithError(string json)
    {
        var list = AgentPriceList.Load(WriteFile(json), out var error);

        Assert.NotNull(error);
        Assert.Same(AgentPriceList.Default, list);
    }

    [Theory]
    [InlineData("""{"version":"​","valid_from":"2026-01-01","models":{"m":{"input":1,"output":1,"cache_write_5m":1,"cache_write_1h":1,"cache_read":1}}}""")]
    [InlineData("""{"version":"‮⁣","valid_from":"2026-01-01","models":{"m":{"input":1,"output":1,"cache_write_5m":1,"cache_write_1h":1,"cache_read":1}}}""")]
    [InlineData("""{"version":"v","valid_from":"2026-01-01","models":{"m":{"input":1000001,"output":1,"cache_write_5m":1,"cache_write_1h":1,"cache_read":1}}}""")]
    public void Load_InvisibleOnlyVersionOrExcessivePrice_ReturnsDefaultWithError(string json)
    {
        var list = AgentPriceList.Load(WriteFile(json), out var error);

        Assert.NotNull(error);
        Assert.Same(AgentPriceList.Default, list);
    }

    [Fact]
    public void Load_EmptyPath_ReturnsDefaultWithErrorWithoutThrowing()
    {
        var list = AgentPriceList.Load("", out var error);

        Assert.NotNull(error);
        Assert.Same(AgentPriceList.Default, list);
    }

    [Fact]
    public void Load_DirectoryPath_ReturnsDefaultWithErrorWithoutThrowing()
    {
        var list = AgentPriceList.Load(_base, out var error);

        Assert.NotNull(error);
        Assert.Same(AgentPriceList.Default, list);
    }

    [Fact]
    public void Load_Utf8BomFile_LoadsSuccessfully()
    {
        var path = Path.Combine(_base, "bom.json");
        File.WriteAllText(path,
            """{"version":"v-bom","valid_from":"2026-02-03","models":{"m":{"input":1,"output":2,"cache_write_5m":3,"cache_write_1h":4,"cache_read":5}}}""",
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var list = AgentPriceList.Load(path, out var error);

        Assert.Null(error);
        Assert.Equal("v-bom", list.Version);
        Assert.Equal(new ModelPrice(1m, 2m, 3m, 4m, 5m), list.Models["m"]);
    }

    [Fact]
    public void TokenUsage_SerializesCacheWriteNamesLikeTheFileFormat()
    {
        var json = JsonSerializer.Serialize(Usage(input: 1, output: 2, cw5m: 3, cw1h: 4, cr: 5, thinking: 6), RyzhukJson.Options);

        Assert.Equal("""{"input":1,"output":2,"cache_write_5m":3,"cache_write_1h":4,"cache_read":5,"thinking":6}""", json);
        Assert.Equal(Usage(input: 1, output: 2, cw5m: 3, cw1h: 4, cr: 5, thinking: 6), JsonSerializer.Deserialize<TokenUsage>(json, RyzhukJson.Options));
    }

    [Fact]
    public void Load_ValidFile_ReturnsParsedList()
    {
        var path = WriteFile("""
            {
              "version": "2027-01-01",
              "valid_from": "2027-01-01",
              "source": "https://example.invalid/pricing",
              "models": {
                "claude-test-1": { "input": 3, "output": 15, "cache_write_5m": 3.75, "cache_write_1h": 6, "cache_read": 0.3 }
              }
            }
            """);

        var list = AgentPriceList.Load(path, out var error);

        Assert.Null(error);
        Assert.Equal("2027-01-01", list.Version);
        Assert.Equal(new DateOnly(2027, 1, 1), list.ValidFrom);
        Assert.Equal("https://example.invalid/pricing", list.Source);
        Assert.Equal(new ModelPrice(3m, 15m, 3.75m, 6m, 0.3m), Assert.Single(list.Models).Value);
        Assert.Equal(3_000L, list.EstimateCostMicroUsd("claude-test-1", Usage(input: 1000)));
    }

    [Fact]
    public void Enums_SerializeSnakeCase()
    {
        Assert.Equal("\"file_edit\"", JsonSerializer.Serialize(ActionKind.FileEdit, RyzhukJson.Options));
        Assert.Equal("\"agent_spawn\"", JsonSerializer.Serialize(ActionKind.AgentSpawn, RyzhukJson.Options));
        Assert.Equal("\"other_tool\"", JsonSerializer.Serialize(ActionKind.OtherTool, RyzhukJson.Options));
        Assert.Equal("\"stopped_by_user\"", JsonSerializer.Serialize(RunOutcome.StoppedByUser, RyzhukJson.Options));
        Assert.Equal("\"line_too_long\"", JsonSerializer.Serialize(IngestIssueKind.LineTooLong, RyzhukJson.Options));
        Assert.Equal("\"skipped_file\"", JsonSerializer.Serialize(IngestIssueKind.SkippedFile, RyzhukJson.Options));
        Assert.Equal("\"rejected_payload\"", JsonSerializer.Serialize(IngestIssueKind.RejectedPayload, RyzhukJson.Options));
        Assert.Equal("\"partial\"", JsonSerializer.Serialize(ScanState.Partial, RyzhukJson.Options));
    }

    [Fact]
    public void CostSource_SerializesWithHyphens()
    {
        Assert.Equal("\"estimated-price-list\"", JsonSerializer.Serialize(CostSource.EstimatedPriceList, RyzhukJson.Options));
        Assert.Equal("\"otel-official\"", JsonSerializer.Serialize(CostSource.OtelOfficial, RyzhukJson.Options));
        Assert.Equal("\"unknown\"", JsonSerializer.Serialize(CostSource.Unknown, RyzhukJson.Options));
    }

    [Fact]
    public void Enums_RoundTripEveryMember()
    {
        AssertRoundTrips<ActionKind>();
        AssertRoundTrips<RunOutcome>();
        AssertRoundTrips<CostSource>();
        AssertRoundTrips<IngestIssueKind>();
        AssertRoundTrips<ScanState>();
    }

    private static void AssertRoundTrips<T>() where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
        {
            var json = JsonSerializer.Serialize(value, RyzhukJson.Options);
            Assert.Equal(value, JsonSerializer.Deserialize<T>(json, RyzhukJson.Options));
        }
    }
}
