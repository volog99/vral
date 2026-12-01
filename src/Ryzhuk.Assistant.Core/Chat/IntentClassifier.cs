using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Ryzhuk.Assistant.Core.Chat;

public sealed record ClassifiedMessage(ChatIntent Intent, string Summary, string Model, bool FellBack);

/// <summary>
/// Decides whether an owner message is a question, an order or a goal. One schema-constrained model call (temperature 0), validated; invalid JSON
/// or an unknown value is retried once and then falls back to <see cref="ChatIntent.Domanda"/> (the harmless reading).
/// A model that cannot be reached is NOT a fallback: <see cref="ChatModelUnavailableException"/> propagates.
/// </summary>
public sealed class IntentClassifier
{
    public const string SystemPrompt = """
Sei il classificatore dei messaggi del titolare di un assistente personale. Leggi il messaggio e scegli UNA sola categoria:
- "domanda": il titolare chiede un'informazione, una spiegazione o un parere e non chiede di fare nulla.
- "ordine": il titolare chiede di eseguire subito un lavoro preciso e circoscritto (per esempio una modifica al codice o un compito).
- "obiettivo": il titolare esprime un traguardo ampio o a lungo termine che richiede un piano in piu' passi.
Rispondi SOLO con un oggetto JSON, senza testo prima o dopo e senza blocchi di codice, in questa forma:
{"intent":"domanda|ordine|obiettivo","summary":"riassunto del messaggio in una frase, in italiano"}
""";

    /// <summary>The shape the model is held to (sent as the request format); <see cref="TryParse"/> still validates the reply.</summary>
    public static readonly StructuredOutputSchema Schema = StructuredOutputSchema.FromJson("intent_classification", """
{"type":"object","properties":{"intent":{"type":"string","enum":["domanda","ordine","obiettivo"]},"summary":{"type":"string"}},"required":["intent","summary"],"additionalProperties":false}
""");

    private const int MaxSummaryChars = 300;

    private readonly ChatModelInvoker _model;

    public IntentClassifier(ChatModelInvoker model)
    {
        _model = model;
    }

    public async Task<ClassifiedMessage> ClassifyAsync(string text, CancellationToken ct)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, text),
        };

        var modelUsed = "";
        ClassifiedMessage? accepted = null;
        var reply = await _model.CompleteStructuredWithModelAsync(messages, Schema, r =>
        {
            modelUsed = r.Model;
            if (!TryParse(r.Text, text, out var classified))
            {
                return false;
            }

            accepted = classified with { Model = r.Model };
            return true;
        }, ct).ConfigureAwait(false);
        if (reply is not null && accepted is not null)
        {
            return accepted;
        }

        return new ClassifiedMessage(ChatIntent.Domanda, Excerpt(text), modelUsed, FellBack: true);
    }

    internal static bool TryParse(string modelText, string ownerText, out ClassifiedMessage classified)
    {
        classified = new ClassifiedMessage(ChatIntent.Domanda, "", "", false);
        using var document = ModelJson.TryParseObject(modelText);
        if (document is null
            || !document.RootElement.TryGetProperty("intent", out var intentElement)
            || intentElement.ValueKind != JsonValueKind.String
            || !ChatIntentNames.TryParse(intentElement.GetString(), out var intent))
        {
            return false;
        }

        var summary = document.RootElement.TryGetProperty("summary", out var summaryElement) && summaryElement.ValueKind == JsonValueKind.String
            ? summaryElement.GetString()
            : null;
        classified = new ClassifiedMessage(intent, string.IsNullOrWhiteSpace(summary) ? Excerpt(ownerText) : Excerpt(summary), "", false);
        return true;
    }

    private static string Excerpt(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= MaxSummaryChars ? trimmed : trimmed[..MaxSummaryChars];
    }
}
