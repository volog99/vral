using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// VO-21: if a chat message (typed or spoken) is the duress phrase, report it; the chat then goes on exactly as without it. Called before the message is stored or
/// sent to a model. Any failure is fail-closed (the reply looks normal) and leaves a best-effort audit record with the exception type only.
/// </summary>
public static class DuressChatHook
{
    public static void Check(DuressPhraseMatcher matcher, IDuressSignal duress, AuditLedger audit, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            if (matcher.Matches(text))
            {
                duress.ReportDuress(DuressSource.Phrase);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            try
            {
                audit.Write("trust", "trust.duress.chat_hook_failed", "error", detail: $"error={ex.GetType().Name}");
            }
            catch (Exception)
            {
                // Best effort: the chat must look the same whatever happens here.
            }
        }
    }
}
