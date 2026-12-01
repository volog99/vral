using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Core.Voice;

/// <summary>
/// Hands a voice turn to the owner chat (TASK-024): the same <see cref="ChatService"/> path as typed text, with the origin the session
/// built (channel <c>voice</c>, ASR confidence, below-threshold flag) passed on UNCHANGED, so a doubtful transcript is never promoted to
/// the owner. All voice turns share one conversation: the id the chat returned for the first reply is reused afterwards. The text and
/// the reply are never logged here.
/// </summary>
public sealed class ChatVoiceBridge(ChatService chat, DuressPhraseMatcher duressPhrase, IDuressSignal duress, AuditLedger audit) : IVoiceChatBridge
{
    private readonly Lock _gate = new();
    private string? _conversationId;

    public async Task<string?> AskAsync(string text, ActionOrigin origin, string correlationId, CancellationToken ct)
    {
        string? conversationId;
        lock (_gate)
        {
            conversationId = _conversationId;
        }

        // VO-21: a spoken phrase is reported before the chat handles it, like a typed one.
        DuressChatHook.Check(duressPhrase, duress, audit, text);
        var result = await chat.HandleMessageAsync(conversationId, text, origin, correlationId, ct).ConfigureAwait(false);
        if (result.Outcome != ChatOutcome.Ok || result.Response is not { } reply)
        {
            return null;
        }

        lock (_gate)
        {
            _conversationId ??= reply.ConversationId;
        }

        return reply.Reply;
    }
}
