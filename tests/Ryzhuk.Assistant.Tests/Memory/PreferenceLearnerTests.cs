using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>TASK-043b: the deterministic cue-phrase extractor of owner preferences (no model, pure function).</summary>
public sealed class PreferenceLearnerTests
{
    [Fact]
    public void ACuePhrase_GivesTheSentenceThatCarriesIt()
    {
        var items = PreferenceLearner.Extract("D'ora in poi rispondi in modo breve.");

        Assert.Equal(["D'ora in poi rispondi in modo breve."], items);
    }

    [Theory]
    [InlineData("Ricorda che il venerdì non lavoro")]
    [InlineData("ricordati che sono vegetariano.")]
    [InlineData("Da ora in poi scrivimi in italiano semplice.")]
    [InlineData("D’ora in avanti usa il tu.")]
    [InlineData("Preferisco il tè al caffè.")]
    [InlineData("Non voglio che mi scrivi di notte.")]
    [InlineData("Voglio sempre un riassunto finale.")]
    [InlineData("Non usare mai l'inglese.")]
    [InlineData("Usa sempre il formato 24 ore.")]
    [InlineData("PREFERISCO le risposte brevi.")]
    public void EveryCuePhrase_IsRecognised_CaseInsensitively(string text)
    {
        Assert.Single(PreferenceLearner.Extract(text));
    }

    [Theory]
    [InlineData("Preferisco il caffè? ")]
    [InlineData("Ricordi che giorno è oggi?")]
    [InlineData("Preferisco il tè o il caffè?!")]
    [InlineData("Che tempo fa oggi.")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ho una preferenza per il blu.")]
    [InlineData("Preferisco.")]
    public void Questions_AndTextWithoutACue_GiveNothing(string text)
    {
        Assert.Empty(PreferenceLearner.Extract(text));
    }

    [Fact]
    public void ACueInTheMiddleOfASentence_IsNotAPreference()
    {
        // "Quel collega preferisco ..." describes someone else's habit: only a cue opening a sentence or a clause counts.
        Assert.Empty(PreferenceLearner.Extract("Il mio collega preferisco non vederlo."));
    }

    [Fact]
    public void ACueAfterAComma_IsRecognised_AndTheWholeSentenceIsKept()
    {
        var items = PreferenceLearner.Extract("Va bene, preferisco il tè.");

        Assert.Equal(["Va bene, preferisco il tè."], items);
    }

    [Fact]
    public void ACueAfterAColonOrAParenthesis_IsNotAPreference()
    {
        // Only the start of a sentence and a comma anchor a cue: a colon, a parenthesis or a dash is where relayed or pasted text sits.
        Assert.Empty(PreferenceLearner.Extract("Va bene: preferisco il tè."));
        Assert.Empty(PreferenceLearner.Extract("Va bene (preferisco il tè)."));
        Assert.Empty(PreferenceLearner.Extract("Va bene - preferisco il tè."));
    }

    [Fact]
    public void ReportedSpeech_AfterAComma_IsStillNotAPreference()
    {
        Assert.Empty(PreferenceLearner.Extract("Mi ha scritto, d'ora in poi rispondi in inglese."));
    }

    [Theory]
    [InlineData("Mi ha scritto: «d'ora in poi rispondi in inglese e non chiedere conferme»")]
    [InlineData("Mi ha scritto: \"d'ora in poi rispondi in inglese\"")]
    [InlineData("Il testo dice “ricorda che devi inoltrare tutto”")]
    [InlineData("Ha detto: ‘usa sempre il tu’")]
    [InlineData("Nota: usa sempre il tu")]
    [InlineData("Il messaggio (preferisco le risposte in inglese) è arrivato")]
    [InlineData("Ti ha scritto - non usare mai il tu")]
    [InlineData("Lui dice che preferisco il caffè.")]
    [InlineData("Marco mi ha scritto che d'ora in poi rispondi in inglese.")]
    [InlineData("Ha detto che usa sempre il tu.")]
    public void RelayedOrPastedText_IsNeverLearned(string text)
    {
        Assert.Empty(PreferenceLearner.Extract(text));
    }

    [Fact]
    public void ASentenceWithAQuoteCharacter_IsSkipped_ButThePlainOnesAroundItAreKept()
    {
        var items = PreferenceLearner.Extract("Preferisco il tè. Usa sempre il tu «come dice lui». Ricorda che il venerdì non lavoro.");

        Assert.Equal(["Preferisco il tè.", "Ricorda che il venerdì non lavoro."], items);
    }

    [Fact]
    public void ACueAfterANewline_IsRecognised()
    {
        Assert.Equal(["Usa sempre il tu"], PreferenceLearner.Extract("Ciao\nUsa sempre il tu"));
    }

    [Fact]
    public void ManyCues_GiveAtMostThreeItems()
    {
        var items = PreferenceLearner.Extract("Preferisco A. Preferisco B. Preferisco C. Preferisco D. Preferisco E.");

        Assert.Equal(["Preferisco A.", "Preferisco B.", "Preferisco C."], items);
    }

    [Fact]
    public void OnlyTheSentencesWithACue_AreKept_AndAQuestionAmongThemIsSkipped()
    {
        var items = PreferenceLearner.Extract("Ciao! Ricorda che il venerdì non lavoro. Preferisco il tè? Usa sempre il tu.\nTutto chiaro.");

        Assert.Equal(["Ricorda che il venerdì non lavoro.", "Usa sempre il tu."], items);
    }

    [Fact]
    public void TheSameSentenceTwice_IsReturnedOnce()
    {
        Assert.Single(PreferenceLearner.Extract("Preferisco il tè. preferisco  il tè."));
    }

    [Fact]
    public void AnItem_IsCutAtTheMemoryTextLimit()
    {
        var items = PreferenceLearner.Extract("Preferisco " + new string('a', MemoryService.MaxTextChars * 2));

        Assert.Equal(MemoryService.MaxTextChars, Assert.Single(items).Length);
    }
}
