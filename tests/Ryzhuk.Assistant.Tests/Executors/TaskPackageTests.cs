using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Executors;

public sealed class TaskPackageTests
{
    private static TaskPackage Valid() => ExecutorRig.Package();

    [Fact]
    public void Render_prompt_carries_goal_context_criteria_schema_and_the_turn_limit()
    {
        var prompt = Valid().RenderPrompt();

        Assert.Contains("Riassumi le novità del progetto", prompt, StringComparison.Ordinal);
        Assert.Contains("contesto minimo", prompt, StringComparison.Ordinal);
        Assert.Contains("un paragrafo, in italiano", prompt, StringComparison.Ordinal);
        Assert.Contains("testo libero", prompt, StringComparison.Ordinal);
        Assert.Contains("10 passaggi", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_prompt_omits_the_context_section_when_there_is_no_memory()
    {
        var prompt = (Valid() with { MemoryContext = "" }).RenderPrompt();

        Assert.DoesNotContain("Contesto:", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_default_budget_is_valid()
    {
        var package = new TaskPackage(ExecutorCapabilities.Writing, "scrivi", "", "breve", TaskBudget.Default, "testo");

        Assert.True(TaskPackageValidator.TryValidate(package, out var error), error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nul\0byte")]
    [InlineData("bell\a")]
    [InlineData("esc\u001b[31m")]
    public void Goal_with_nothing_blank_or_control_characters_is_rejected(string goal)
    {
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { Goal = goal }, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Lone_surrogates_are_rejected_in_every_text_field()
    {
        // Built at run time: an attribute argument cannot carry a lone surrogate (it is mangled to U+FFFD on the way).
        string[] broken = [new(['l', '\ud800', 'x']), new(['l', '\udc00', 'x']), new(['p', '\ud83d'])];
        foreach (var text in broken)
        {
            Assert.False(TaskPackageValidator.TryValidate(Valid() with { Goal = text }, out _));
            Assert.False(TaskPackageValidator.TryValidate(Valid() with { MemoryContext = text }, out _));
            Assert.False(TaskPackageValidator.TryValidate(Valid() with { SuccessCriteria = text }, out _));
            Assert.False(TaskPackageValidator.TryValidate(Valid() with { ResultSchema = text }, out _));
        }
    }

    [Fact]
    public void Non_ascii_crlf_tabs_bom_and_valid_surrogate_pairs_are_accepted()
    {
        var goal = "﻿È già così — 日本語 😀\r\n\tsecondo rigo";

        Assert.True(TaskPackageValidator.TryValidate(Valid() with { Goal = goal }, out var error), error);
    }

    [Fact]
    public void Every_text_field_is_capped_at_its_own_limit()
    {
        Assert.True(TaskPackageValidator.TryValidate(Valid() with { Goal = new string('g', TaskPackageValidator.MaxGoalChars) }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { Goal = new string('g', TaskPackageValidator.MaxGoalChars + 1) }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { MemoryContext = new string('m', TaskPackageValidator.MaxMemoryChars + 1) }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { SuccessCriteria = new string('c', TaskPackageValidator.MaxCriteriaChars + 1) }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { ResultSchema = new string('s', TaskPackageValidator.MaxSchemaChars + 1) }, out _));
    }

    [Fact]
    public void Null_package_and_null_fields_are_rejected_without_throwing()
    {
        Assert.False(TaskPackageValidator.TryValidate(null, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { Goal = null! }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { MemoryContext = null! }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { SuccessCriteria = null! }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { ResultSchema = null! }, out _));
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { Budget = null! }, out _));
    }

    [Theory]
    [InlineData("0", 10, 5)]
    [InlineData("-1", 10, 5)]
    [InlineData("1000.01", 10, 5)]
    [InlineData("0.5", 0, 5)]
    [InlineData("0.5", 201, 5)]
    [InlineData("0.5", 10, 0)]
    [InlineData("0.5", 10, -1)]
    [InlineData("0.5", 10, 121)]
    public void Budget_outside_its_bounds_is_rejected(string eur, int turns, int minutes)
    {
        var budget = new TaskBudget(decimal.Parse(eur, System.Globalization.CultureInfo.InvariantCulture), turns, TimeSpan.FromMinutes(minutes));

        Assert.False(TaskPackageValidator.TryValidate(Valid() with { Budget = budget }, out _));
    }

    [Theory]
    [InlineData(ExecutorCapabilities.None)]
    [InlineData(ExecutorCapabilities.Code | ExecutorCapabilities.Review)]
    [InlineData((ExecutorCapabilities)64)]
    public void A_package_asks_for_exactly_one_known_capability(ExecutorCapabilities capability)
    {
        Assert.False(TaskPackageValidator.TryValidate(Valid() with { Capability = capability }, out _));
    }

    [Fact]
    public void Invalid_options_throw_at_startup()
    {
        new ExecutorOptions().Validate();

        Assert.Throws<InvalidOperationException>(() => new ExecutorOptions { AnthropicModel = "has space" }.Validate());
        Assert.Throws<InvalidOperationException>(() => new ExecutorOptions { OpenAiModel = "" }.Validate());
        Assert.Throws<InvalidOperationException>(() => new ExecutorOptions { MaxOutputTokens = 0 }.Validate());
        Assert.Throws<InvalidOperationException>(() => new ExecutorOptions { EstimatedApiRunEur = 0m }.Validate());
        Assert.Throws<InvalidOperationException>(() => new ExecutorOptions { UsdToEurRate = -1m }.Validate());
        Assert.Throws<InvalidOperationException>(() => new ExecutorOptions { MaxResponseChars = 0 }.Validate());
        Assert.Throws<InvalidOperationException>(() => new ExecutorOptions { CliStatusCacheDuration = TimeSpan.FromSeconds(-1) }.Validate());
    }
}
