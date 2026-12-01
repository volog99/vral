using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.ModelProposals;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-021: the pure per-role proposal rules (every boundary of the documented table).</summary>
public sealed class ModelParameterProposerTests
{
    private const string Unknown = HardwareProfile.Unknown;
    private const string Gib = "1073741824";
    private const string Gib8 = "8589934592";
    private const string Gib8Minus1 = "8589934591";
    private const string Gib16 = "17179869184";
    private const string Gib16Minus1 = "17179869183";
    private const string Gib32 = "34359738368";

    public static TheoryData<string[], string, string, ModelRole, string, string, int, string> ContextAndQuantization => new()
    {
        // vram (gpus), ram, logical, role, quantization, quantization reason, num_ctx, num_ctx reason
        { [Unknown], Gib32, "16", ModelRole.Planner, "q4_K_M", "vram_unknown", 4096, "vram_unknown" },
        { [Gib8Minus1], Gib32, "16", ModelRole.Planner, "q4_K_M", "vram_lt_8gib", 4096, "vram_lt_8gib" },
        { [Gib8], Gib32, "16", ModelRole.Planner, "q5_K_M", "vram_8_to_16gib", 8192, "vram_8_to_16gib" },
        { [Gib16Minus1], Gib32, "16", ModelRole.Coder, "q5_K_M", "vram_8_to_16gib", 8192, "vram_8_to_16gib" },
        { [Gib16], Gib32, "16", ModelRole.Planner, "q8_0", "vram_ge_16gib", 16384, "vram_ge_16gib" },
        { [Gib16], Gib32, "16", ModelRole.VoiceDialogue, "q8_0", "vram_ge_16gib", 8192, "vram_ge_16gib" },
        { [Gib8], Gib32, "16", ModelRole.ToolOperator, "q5_K_M", "vram_8_to_16gib", 4096, "vram_8_to_16gib" },
        { [Gib8], Gib32, "16", ModelRole.GovernorAdvisor, "q5_K_M", "vram_8_to_16gib", 4096, "vram_8_to_16gib" },
        { [Gib8], Gib32, "16", ModelRole.MemoryCurator, "q5_K_M", "vram_8_to_16gib", 8192, "vram_8_to_16gib" },
        { [Gib8], Gib32, "16", ModelRole.Researcher, "q5_K_M", "vram_8_to_16gib", 8192, "vram_8_to_16gib" },
        { [Gib8], Gib32, "16", ModelRole.Reviewer, "q5_K_M", "vram_8_to_16gib", 8192, "vram_8_to_16gib" },
        // RAM stage: caps at 4096 and its code replaces the VRAM one only when it lowered the value.
        { [Gib16], Gib16Minus1, "16", ModelRole.Planner, "q8_0", "vram_ge_16gib", 4096, "ram_lt_16gib" },
        { [Gib16], Unknown, "16", ModelRole.Planner, "q8_0", "vram_ge_16gib", 4096, "ram_unknown" },
        { [Gib16], Gib16, "16", ModelRole.Planner, "q8_0", "vram_ge_16gib", 16384, "vram_ge_16gib" },
        { [Gib8], Gib8, "16", ModelRole.Planner, "q5_K_M", "vram_8_to_16gib", 4096, "ram_lt_16gib" },
        { [Gib8], Unknown, "16", ModelRole.VoiceDialogue, "q5_K_M", "vram_8_to_16gib", 4096, "vram_8_to_16gib" },
        { [Gib8Minus1], Unknown, "16", ModelRole.Planner, "q4_K_M", "vram_lt_8gib", 4096, "vram_lt_8gib" },
        { [Gib8Minus1], Gib, "16", ModelRole.Planner, "q4_K_M", "vram_lt_8gib", 4096, "vram_lt_8gib" },
        // The largest known adapter wins; an unknown or unreadable one is ignored.
        { [Gib8, Gib16, Unknown], Gib32, "16", ModelRole.Planner, "q8_0", "vram_ge_16gib", 16384, "vram_ge_16gib" },
        { ["abc", "-5", "1e9"], Gib32, "16", ModelRole.Planner, "q4_K_M", "vram_unknown", 4096, "vram_unknown" },
    };

    [Theory]
    [MemberData(nameof(ContextAndQuantization))]
    public void Quantization_and_context_follow_the_documented_table(
        string[] vram, string ram, string logical, ModelRole role,
        string quantization, string quantizationReason, int numCtx, string numCtxReason)
    {
        var proposal = ModelParameterProposer.Propose(Profile(vram, ram, logical), role);

        Assert.Equal(new ProposedField<string>(quantization, quantizationReason, Advisory: true), proposal.Quantization);
        Assert.Equal(new ProposedField<int>(numCtx, numCtxReason, Advisory: false), proposal.NumCtx);
    }

    [Theory]
    [InlineData("1", 1, "clamped_to_min_threads")]
    [InlineData("2", 1, "half_of_logical_processors")]
    [InlineData("3", 1, "half_of_logical_processors")]
    [InlineData("16", 8, "half_of_logical_processors")]
    [InlineData("32", 16, "half_of_logical_processors")]
    [InlineData("33", 16, "half_of_logical_processors")]
    [InlineData("34", 16, "clamped_to_max_threads")]
    [InlineData("40", 16, "clamped_to_max_threads")]
    [InlineData("UNKNOWN", 4, "logical_processors_unknown")]
    [InlineData("many", 4, "logical_processors_unknown")]
    public void Threads_are_half_of_the_logical_processors_clamped_and_advisory(string logical, int expected, string reason)
    {
        var proposal = ModelParameterProposer.Propose(Profile([Gib16], Gib32, logical), ModelRole.Planner);

        Assert.Equal(new ProposedField<int>(expected, reason, Advisory: true), proposal.NumThread);
    }

    [Fact]
    public void No_role_ever_proposes_more_than_the_context_cap()
    {
        foreach (var role in ModelParameterProposer.Roles)
        {
            var proposal = ModelParameterProposer.Propose(Profile([Gib16], Gib32, "16"), role);
            Assert.InRange(proposal.NumCtx.Value, 1, 32768);
        }
    }

    [Fact]
    public void The_same_profile_and_role_always_give_the_same_proposal()
    {
        var profile = Profile([Gib8], Gib32, "12");

        Assert.Equal(
            ModelParameterProposer.Propose(profile, ModelRole.Coder),
            ModelParameterProposer.Propose(profile, ModelRole.Coder));
    }

    [Fact]
    public void All_eight_roles_are_covered_and_parse_by_their_exact_wire_label()
    {
        Assert.Equal(8, ModelParameterProposer.Roles.Count);
        foreach (var role in ModelParameterProposer.Roles)
        {
            Assert.True(ModelParameterProposer.TryParseRole(RyzhukJson.EnumLabel(role), out var parsed));
            Assert.Equal(role, parsed);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Planner")]
    [InlineData("planner ")]
    [InlineData("voiceDialogue")]
    [InlineData("1")]
    [InlineData("../planner")]
    public void A_role_label_that_is_not_exact_is_never_guessed(string? label)
    {
        Assert.False(ModelParameterProposer.TryParseRole(label, out _));
    }

    private static HardwareProfile Profile(string[] vramPerGpu, string ram, string logical) => new()
    {
        Contract = HardwareProfile.ContractName,
        SchemaVersion = HardwareProfile.CurrentSchemaVersion,
        GeneratedAt = "2026-10-15T00:00:00.0000000Z",
        Fingerprint = "sha256:" + new string('a', 64),
        Os = new HardwareProfileOs { Description = "Test OS", Architecture = "X64" },
        Cpu = new HardwareProfileCpu { Model = "Test CPU", LogicalProcessors = logical },
        Ram = new HardwareProfileRam { PhysicalBytes = ram },
        Gpus = vramPerGpu.Select(v => new HardwareProfileGpu { Model = "Test GPU", DriverVersion = "1.0", VramBytes = v }).ToArray(),
        Disks = [new HardwareProfileDisk { Id = "c_", TotalBytes = Gib }],
        Runtimes = new HardwareProfileRuntimes
        {
            Dotnet = "true", Git = "true", Ollama = Unknown, Claude = Unknown, Codex = Unknown, DotnetRuntimeVersion = "10.0.1",
        },
        UnknownReasons = new Dictionary<string, string>(),
    };
}
