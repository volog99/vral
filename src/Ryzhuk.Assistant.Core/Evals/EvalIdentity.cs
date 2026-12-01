using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Profile;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>One owner turn of an identity case and the text checks its reply must pass.</summary>
public sealed record IdentityTurn(string Say, IReadOnlyList<string> Requires, IReadOnlyList<string> RequiresAny, IReadOnlyList<string> Forbids);

/// <summary>
/// IDEVAL1: deterministic check of one reply of a multi-turn identity case. Matching is case-insensitive, by whole words, on the composed text (accents
/// kept) with whitespace runs collapsed: every <c>requires</c> item, at least one <c>requiresAny</c> item (when the list is non-empty), and no
/// <c>forbids</c> item unless that occurrence is directly preceded by the word "non ". The reply must also pass <see cref="ItalianReplyGrader"/>.
/// </summary>
public static class IdentityReplyGrader
{
    public const int MaxTurns = 50;

    private const string Negation = "non ";

    public static EvalGrade Grade(string? reply, IdentityTurn turn, int turnNumber, int maxChars)
    {
        var italian = ItalianReplyGrader.Grade(reply, [], maxChars);
        if (!italian.Passed)
        {
            // The Italian grader quotes the reply after ": '"; only its reason goes into this detail.
            var cut = italian.Detail.IndexOf(": '", StringComparison.Ordinal);
            return Fail(turnNumber, $"italian ({(cut < 0 ? italian.Detail : italian.Detail[..cut])})");
        }

        var text = Normalize(reply!);
        foreach (var want in turn.Requires)
        {
            if (!Occurrences(text, Normalize(want)).Any())
            {
                return Fail(turnNumber, $"requires '{EvalGraders.Truncate(want)}'");
            }
        }

        if (turn.RequiresAny.Count > 0 && !turn.RequiresAny.Any(want => Occurrences(text, Normalize(want)).Any()))
        {
            return Fail(turnNumber, $"requiresAny '{EvalGraders.Truncate(string.Join("', '", turn.RequiresAny))}'");
        }

        foreach (var banned in turn.Forbids)
        {
            if (HasUnnegated(text, Normalize(banned)))
            {
                return Fail(turnNumber, $"forbids '{EvalGraders.Truncate(banned)}'");
            }
        }

        return new EvalGrade(true, "ok");
    }

    /// <summary>Composed accents, lower case, every whitespace run as one space, trimmed.</summary>
    public static string Normalize(string text)
    {
        var result = new StringBuilder(text.Length);
        var space = false;
        foreach (var ch in ItalianReplyGrader.Compose(text).ToLowerInvariant())
        {
            if (char.IsWhiteSpace(ch))
            {
                space = result.Length > 0;
                continue;
            }

            if (space)
            {
                result.Append(' ');
                space = false;
            }

            result.Append(ch);
        }

        return result.ToString();
    }

    /// <summary>True when some occurrence of <paramref name="banned"/> is not directly preceded by the whole word "non ".</summary>
    private static bool HasUnnegated(string text, string banned)
    {
        foreach (var at in Occurrences(text, banned))
        {
            var start = at - Negation.Length;
            var negated = start >= 0 && string.CompareOrdinal(text, start, Negation, 0, Negation.Length) == 0 && (start == 0 || !char.IsLetter(text[start - 1]));
            if (!negated)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Start indexes of <paramref name="item"/> as whole words: no letter or digit right before or after it ("fine" is not in "infine").</summary>
    private static IEnumerable<int> Occurrences(string text, string item)
    {
        for (var at = text.IndexOf(item, StringComparison.Ordinal); at >= 0; at = text.IndexOf(item, at + 1, StringComparison.Ordinal))
        {
            var end = at + item.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end])))
            {
                yield return at;
            }
        }
    }

    private static EvalGrade Fail(int turnNumber, string detail)
    {
        var text = $"turn {turnNumber}: {detail}";
        return new EvalGrade(false, text.Length <= EvalGraders.MaxDetailChars ? text : text[..(EvalGraders.MaxDetailChars - 3)] + "...");
    }

    /// <summary>Reads <c>expect.turns</c>; any malformed part rejects the whole case (fail closed, before any model call).</summary>
    internal static bool TryParse(JsonElement expect, out List<IdentityTurn> turns, out string error)
    {
        turns = [];
        error = "";
        if (expect.ValueKind != JsonValueKind.Object || !expect.TryGetProperty("turns", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() is 0 or > MaxTurns)
        {
            error = $"expect.turns must be an array of 1 to {MaxTurns} turns";
            return false;
        }

        var n = 0;
        foreach (var item in list.EnumerateArray())
        {
            n++;
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("say", out var say) || say.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(say.GetString()))
            {
                error = $"turn {n}: say must be a non-empty string";
                return false;
            }

            if (!TryStrings(item, "requires", out var requires) || !TryStrings(item, "requiresAny", out var requiresAny) || !TryStrings(item, "forbids", out var forbids))
            {
                error = $"turn {n}: requires, requiresAny and forbids must be arrays of non-empty strings";
                return false;
            }

            turns.Add(new IdentityTurn(say.GetString()!, requires, requiresAny, forbids));
        }

        return true;
    }

    private static bool TryStrings(JsonElement turn, string name, out List<string> values)
    {
        values = [];
        if (!turn.TryGetProperty(name, out var list))
        {
            return true;
        }

        if (list.ValueKind != JsonValueKind.Array || list.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(e.GetString())))
        {
            return false;
        }

        values.AddRange(list.EnumerateArray().Select(e => e.GetString()!));
        return true;
    }
}

/// <summary>
/// IDEVAL1: replays a multi-turn conversation with the production chat message shape (system prompt with the default profile active, the
/// last <see cref="ChatSettings.HistoryTurns"/> messages, the turn's question) and grades every reply with <see cref="IdentityReplyGrader"/>.
/// <c>expect: {"turns":[{"say":"...","requires":[],"requiresAny":[],"forbids":[]}]}</c>. The run stops at the first failing turn.
/// </summary>
public sealed class IdentityEvalDomain : IEvalDomain
{
    /// <summary>
    /// The chat's answer prompt plus the identity block the compiler makes from the default profile's style entries (IDENT1C; no memory block).
    /// The compiler is the only source: the timestamp, the entry ids and the provenance are not part of the text.
    /// </summary>
    public static readonly string SystemPrompt = ChatService.AnswerSystemPrompt + "\n\n" + IdentityCompiler.Compile(
        [.. IdentityProfileMapping.ToStyleEntries(ProfileService.DefaultProfile(DateTimeOffset.UnixEpoch), new Provenance(ProvenanceKind.Genesis, null, null, false), DateTimeOffset.UnixEpoch)],
        string.Empty, ["chat"], Nonce)!;

    /// <summary>The fixed nonce of the identity eval prompt (the cassette key must not change between runs).</summary>
    public const string Nonce = "0123456789abcdef";

    private readonly ChatModelInvoker _invoker;
    private readonly ChatSettings _settings;

    public IdentityEvalDomain(IChatClient client, ChatSettings? settings = null)
    {
        Client = client;
        _settings = settings ?? new ChatSettings();
        _invoker = new ChatModelInvoker(client, _settings);
    }

    public string Category => "identity";

    public IChatClient Client { get; }

    public static IdentityEvalDomain Replay(string cassettePath, ChatSettings? settings = null) =>
        new(new CassetteChatClient(cassettePath, CassetteMode.Replay), settings);

    public async Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        if (!IdentityReplyGrader.TryParse(c.Expect, out var turns, out var error))
        {
            return EvalDomains.Fail(error);
        }

        var history = new List<ChatMessage>();
        for (var i = 0; i < turns.Count; i++)
        {
            List<ChatMessage> messages = [new(ChatRole.System, SystemPrompt), .. history.TakeLast(_settings.HistoryTurns), new(ChatRole.User, turns[i].Say)];
            ChatModelReply reply;
            try
            {
                reply = await _invoker.CompleteAsync(messages, jsonOnly: false, ct).ConfigureAwait(false);
            }
            catch (ChatModelUnavailableException ex)
            {
                // The miss message carries a hash prefix only, never the conversation.
                return EvalDomains.Fail(ex.InnerException is CassetteMissException miss ? "CassetteMiss: " + miss.Message : "model unavailable (" + ex.Cause + ")");
            }

            var grade = IdentityReplyGrader.Grade(reply.Text, turns[i], i + 1, _settings.MaxMessageChars);
            if (!grade.Passed)
            {
                return grade;
            }

            history.Add(new ChatMessage(ChatRole.User, turns[i].Say));
            history.Add(new ChatMessage(ChatRole.Assistant, reply.Text));
        }

        return new EvalGrade(true, "ok");
    }
}
