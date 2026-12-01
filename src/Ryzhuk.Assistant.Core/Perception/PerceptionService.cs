using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Perception;

/// <summary>
/// Process and window perception (TASK-025). A call is served only while the owner switched the matching capability on
/// (<see cref="PerceptionSwitch"/>, born off) and the emergency stop is not engaged; the check is repeated after the provider
/// returns. What a provider reports is untrusted data: titles and names are stripped of control characters, redacted with the shared
/// secret patterns (a redaction that cannot be completed hides the whole text) and truncated, and the result carries them as data
/// only. Audit rows and <c>perception.*</c> events carry kinds, codes and counts, never a title or a name. Fail closed: a provider
/// failure or timeout, an emergency stop or a failed audit write gives a refusal and no data.
/// </summary>
public sealed class PerceptionService(
    IProcessProvider processes,
    IWindowProvider windows,
    PerceptionSwitch perceptionSwitch,
    CapabilityEmergencyStop emergencyStop,
    AssistantEventBus events,
    AuditLedger audit,
    Func<string, RedactionResult> redact,
    PerceptionOptions options)
{
    public const string Actor = "perception";
    public const string ListedAction = "perception.listed";
    public const string RefusedAction = "perception.refused";

    private readonly TimeSpan _timeout = double.IsFinite(options.ProviderTimeoutSeconds) && options.ProviderTimeoutSeconds > 0
        ? TimeSpan.FromSeconds(options.ProviderTimeoutSeconds)
        : throw new ArgumentOutOfRangeException(nameof(options), "Perception time budgets must be positive.");

    private readonly int _maxItems = options.MaxItems > 0 ? options.MaxItems : throw new ArgumentOutOfRangeException(nameof(options), "Perception:MaxItems must be positive.");
    private readonly int _maxText = options.MaxTextChars > 0 ? options.MaxTextChars : throw new ArgumentOutOfRangeException(nameof(options), "Perception:MaxTextChars must be positive.");

    public async Task<PerceptionResult> ListProcessesAsync(CancellationToken ct = default)
    {
        var (code, raw) = await FetchAsync(PerceptionKind.Processes, token => processes.ListAsync(token), ct).ConfigureAwait(false);
        if (code is not null)
            return PerceptionResult.Refused(code);

        var kept = raw!.Where(p => p is not null && p.Pid >= 0).ToArray();
        var truncated = kept.Length > _maxItems;
        ProcessEntry[] items;
        try
        {
            items = kept.Take(_maxItems).Select(p => new ProcessEntry(p.Pid, Clean(p.Name))).ToArray();
        }
        catch (Exception)
        {
            // A redactor that fails must not leak the raw text or escape as a server fault: nothing is returned.
            return PerceptionResult.Refused(Refuse(PerceptionKind.Processes, PerceptionCodes.ProviderFailed));
        }

        return Complete(PerceptionKind.Processes, new PerceptionResult(true, PerceptionCodes.Ok, items, [], truncated), items.Length);
    }

    public async Task<PerceptionResult> ListWindowsAsync(CancellationToken ct = default)
    {
        var (code, raw) = await FetchAsync(PerceptionKind.Windows, token => windows.ListAsync(token), ct).ConfigureAwait(false);
        if (code is not null)
            return PerceptionResult.Refused(code);

        var kept = raw!.Where(w => w is not null && w.Pid >= 0).ToArray();
        var truncated = kept.Length > _maxItems;
        WindowEntry[] items;
        try
        {
            items = kept.Take(_maxItems).Select(w => new WindowEntry(w.Pid, Clean(w.Title), w.Focused)).ToArray();
        }
        catch (Exception)
        {
            return PerceptionResult.Refused(Refuse(PerceptionKind.Windows, PerceptionCodes.ProviderFailed));
        }

        return Complete(PerceptionKind.Windows, new PerceptionResult(true, PerceptionCodes.Ok, [], items, truncated), items.Length);
    }

    /// <summary>Gate, provider call under a time budget, gate again. A non-null code is the refusal (already audited and published).</summary>
    private async Task<(string? Code, IReadOnlyList<T>? Items)> FetchAsync<T>(PerceptionKind kind, Func<CancellationToken, Task<IReadOnlyList<T>>> call, CancellationToken ct)
    {
        if (Gate(kind) is { } closed)
            return (Refuse(kind, closed), null);

        IReadOnlyList<T> items;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_timeout);
            items = await call(cts.Token).WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return (Refuse(kind, PerceptionCodes.ProviderTimeout), null);
        }
        catch (Exception)
        {
            // The exception text may carry a title or a secret: only the code leaves this method.
            return (Refuse(kind, PerceptionCodes.ProviderFailed), null);
        }

        // The owner may have switched off, or stopped everything, while the provider was working.
        if (Gate(kind) is { } closedLater)
            return (Refuse(kind, closedLater), null);

        return (null, items ?? []);
    }

    private string? Gate(PerceptionKind kind)
    {
        if (emergencyStop.IsActive)
            return PerceptionCodes.EmergencyStop;
        return perceptionSwitch.IsEnabled(kind) ? null : PerceptionCodes.CapabilityOff;
    }

    /// <summary>Audit first (fail closed: no audit row, no data), then the event.</summary>
    private PerceptionResult Complete(PerceptionKind kind, PerceptionResult result, int count)
    {
        try
        {
            audit.Write(Actor, ListedAction, "ok", capability: PerceptionKinds.CapabilityId(kind), detail: $"kind={PerceptionKinds.Slug(kind)};count={count};truncated={result.Truncated.ToString().ToLowerInvariant()}");
        }
        catch (Exception)
        {
            Publish($"perception.refused", new { kind = PerceptionKinds.Slug(kind), code = PerceptionCodes.AuditFailed });
            return PerceptionResult.Refused(PerceptionCodes.AuditFailed);
        }

        Publish($"perception.{PerceptionKinds.Slug(kind)}_observed", new { kind = PerceptionKinds.Slug(kind), count, truncated = result.Truncated });
        return result;
    }

    private string Refuse(PerceptionKind kind, string code)
    {
        try
        {
            audit.Write(Actor, RefusedAction, "denied", reason: code, capability: PerceptionKinds.CapabilityId(kind), detail: $"kind={PerceptionKinds.Slug(kind)}");
        }
        catch (Exception)
        {
            // Already refusing: nothing is returned, so a failed row cannot leak data.
        }

        Publish("perception.refused", new { kind = PerceptionKinds.Slug(kind), code });
        return code;
    }

    /// <summary>Control characters become spaces, the shared secret patterns are applied, and the text is cut to the configured length.</summary>
    private string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
            builder.Append(IsHidden(ch) ? ' ' : ch);

        var redacted = redact(builder.ToString());
        var value = redacted.Complete ? redacted.Text : "[REDACTED]";
        return value.Length <= _maxText ? value : value[.._maxText] + "…";
    }

    /// <summary>Control characters plus Unicode format and line/paragraph separators (bidi overrides, zero-width, U+2028/9).</summary>
    private static bool IsHidden(char ch) =>
        char.IsControl(ch) || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.Format
            or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator;

    private void Publish(string type, object data)
    {
        try
        {
            events.Publish(events.BuildEnvelope(type, "ryzhuk-assistant/perception", data, ActorType.System, "perception", EventVisibility.Owner, EventRisk.Low, correlationId: "perception"));
        }
        catch (Exception)
        {
            // A broken subscriber must never change the outcome of a perception call.
        }
    }
}
