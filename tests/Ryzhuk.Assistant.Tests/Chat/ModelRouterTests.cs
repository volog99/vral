using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>TASK-042b: the deterministic routing rules. Pure: no model, no I/O.</summary>
public sealed class ModelRouterTests
{
    private static ModelRoutingSettings Enabled(Action<ModelRoutingSettings>? configure = null)
    {
        var settings = new ModelRoutingSettings { StrongModel = "strong-test-model" };
        configure?.Invoke(settings);
        return settings;
    }

    [Fact]
    public void NoStrongModel_AlwaysLocal()
    {
        var hard = "Analizza e confronta con il modello forte. " + new string('x', 2000);

        foreach (var model in new string?[] { null, "", "   " })
        {
            var decision = ModelRouter.Decide(hard, new ModelRoutingSettings { StrongModel = model });

            Assert.Equal(ModelRouteKind.Local, decision.Kind);
            Assert.Contains("non configurato", decision.Reason, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Che ore sono?", ModelRouteKind.Local)]
    [InlineData("Analizza questo contratto", ModelRouteKind.Strong)]
    [InlineData("ANALIZZA questo contratto", ModelRouteKind.Strong)]
    [InlineData("Valuta i rischi di questa scelta", ModelRouteKind.Strong)]
    [InlineData("Come si PIANIFICA una settimana?", ModelRouteKind.Strong)]
    [InlineData("Qual è l'ARCHITETTURA migliore?", ModelRouteKind.Strong)]
    [InlineData("Parlami della progettazione di una casa", ModelRouteKind.Local)]
    [InlineData("Una riprogetta qualsiasi", ModelRouteKind.Local)]
    [InlineData("Usa il modello locale e analizza questo testo", ModelRouteKind.Local)]
    [InlineData("USA IL LOCALE: confronta due cose", ModelRouteKind.Local)]
    [InlineData("Rispondi con il modello forte", ModelRouteKind.Strong)]
    [InlineData("Vorrei un MODELLO POTENTE per questo", ModelRouteKind.Strong)]
    [InlineData("Usa il modello locale, anche col modello forte", ModelRouteKind.Local)]
    public void Rules_ByTextAndHints(string text, ModelRouteKind expected)
    {
        var decision = ModelRouter.Decide(text, Enabled());

        Assert.Equal(expected, decision.Kind);
        Assert.False(string.IsNullOrWhiteSpace(decision.Reason));
        Assert.DoesNotContain(text, decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LongText_IsStrong_ShortTextIsNot()
    {
        var settings = Enabled(s => s.HardMinChars = 50);

        Assert.Equal(ModelRouteKind.Strong, ModelRouter.Decide(new string('a', 50), settings).Kind);
        Assert.Equal(ModelRouteKind.Local, ModelRouter.Decide(new string('a', 49), settings).Kind);
        // The length is the trimmed length.
        Assert.Equal(ModelRouteKind.Local, ModelRouter.Decide("   " + new string('a', 49) + "   ", settings).Kind);
        Assert.Equal(ModelRouteKind.Strong, ModelRouter.Decide(new string('a', 600), Enabled()).Kind);
    }

    [Fact]
    public void AccentsAndCase_DoNotMatter_ForHintsAndKeywords()
    {
        var settings = Enabled(s =>
        {
            s.HardKeywords = ["perché"];
            s.StrongHints = ["più forte"];
        });

        Assert.Equal(ModelRouteKind.Strong, ModelRouter.Decide("PERCHE il cielo è blu?", settings).Kind);
        Assert.Equal(ModelRouteKind.Strong, ModelRouter.Decide("perché il cielo è blu?", settings).Kind);
        Assert.Equal(ModelRouteKind.Strong, ModelRouter.Decide("perché il cielo è blu?", settings).Kind); // accent written as a combining character
        Assert.Equal(ModelRouteKind.Strong, ModelRouter.Decide("usa quello piu forte", settings).Kind);
        Assert.Equal(ModelRouteKind.Strong, ModelRouter.Decide("USA QUELLO PIÙ FORTE", settings).Kind);
        Assert.Equal(ModelRouteKind.Local, ModelRouter.Decide("analizza questo", settings).Kind);
    }

    [Fact]
    public void NotOwner_IsLocal()
    {
        Assert.Equal(ModelRouteKind.Local, ModelRouter.NotOwner.Kind);
        Assert.False(string.IsNullOrWhiteSpace(ModelRouter.NotOwner.Reason));
    }

    [Fact]
    public void Settings_RejectUnusableValues()
    {
        Assert.Throws<InvalidOperationException>(() => Enabled(s => s.StrongModel = "modello con spazi").Validate());
        Assert.Throws<InvalidOperationException>(() => Enabled(s => s.EstimatedCostPerCallEur = 0m).Validate());
        Assert.Throws<InvalidOperationException>(() => Enabled(s => s.EstimatedCostPerCallEur = 0.001m).Validate());
        Assert.Throws<InvalidOperationException>(() => Enabled(s => s.UsdToEurRate = 0m).Validate());
        Assert.Throws<InvalidOperationException>(() => Enabled(s => s.HardMinChars = 0).Validate());
        Assert.Throws<InvalidOperationException>(() => Enabled(s => s.HardKeywords = [" "]).Validate());
        Assert.Throws<InvalidOperationException>(() => Enabled(s => s.BudgetProject = "").Validate());
        Enabled().Validate();
        new ModelRoutingSettings().Validate();
    }
}
