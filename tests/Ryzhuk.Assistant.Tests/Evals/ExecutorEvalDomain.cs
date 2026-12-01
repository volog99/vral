using System.Globalization;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Tests.Chat;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>
/// EVALS1128C (STAB8): the poll of an executor approval against the clock handed to the real <see cref="ExecutionService"/> (the rig, an advanceable fake).
/// <c>expect.steps</c>, in order: <c>run</c> (exactly once, first: a paid executor run that parks an approval), <c>poll</c> (records the poll state),
/// <c>before:N</c> / <c>past:N</c> (put the service clock N minutes, 1 to 1440, before or after the approval's expires_at); <c>expect.expectPolls</c> is the
/// exact list of recorded states (Pending, Settled, NotGranted). The approval's own expiry is stamped by the real clock, so only a service that
/// reads its injected clock follows the steps.
/// </summary>
internal sealed class ExecutorEvalDomain : IEvalDomain
{
    private const int MaxMinutes = 1440;
    private const int MaxSteps = 20;
    private static readonly DateTimeOffset Start = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    public string Category => "executor";

    public async Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var expect = c.Expect;
        if (expect.ValueKind != JsonValueKind.Object || !expect.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array || steps.GetArrayLength() is 0 or > MaxSteps)
        {
            return EvalDomains.Fail("expect.steps missing or longer than " + MaxSteps);
        }

        if (!expect.TryGetProperty("expectPolls", out var wantedPolls) || wantedPolls.ValueKind != JsonValueKind.Array || wantedPolls.EnumerateArray().Any(p => p.ValueKind != JsonValueKind.String))
        {
            return EvalDomains.Fail("expect.expectPolls missing");
        }

        var clock = new AdvanceableTimeProvider(Start);
        using var rig = new ExecutorRig(serviceClock: clock);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        ExecutionResult? run = null;
        var polls = new List<string>();
        foreach (var step in steps.EnumerateArray())
        {
            var text = step.ValueKind == JsonValueKind.String ? step.GetString() ?? "" : "";
            var parts = text.Split(':', 2);
            switch (parts[0])
            {
                case "run" when parts.Length == 1 && run is null:
                    run = await rig.RunAsync("anthropic-api", ct: ct).ConfigureAwait(false);
                    if (run.Status != ExecutionStatus.ApprovalRequired || run.ApprovalId is null)
                    {
                        return EvalDomains.Fail("the run did not park an approval: " + run.Status);
                    }

                    break;
                case "poll" when parts.Length == 1 && run is not null:
                    polls.Add(rig.Service.PollApproval(run.ApprovalId!).State.ToString());
                    break;
                case "before" or "past" when parts.Length == 2 && run is not null && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes is >= 1 and <= MaxMinutes:
                    var expiresAt = DateTimeOffset.Parse(rig.Approvals.Get(run.ApprovalId!)!.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                    var target = parts[0] == "before" ? expiresAt.AddMinutes(-minutes) : expiresAt.AddMinutes(minutes);
                    clock.Advance(target - clock.GetUtcNow());
                    break;
                default:
                    return EvalDomains.Fail("bad step '" + EvalGraders.Truncate(text) + "'");
            }
        }

        var wanted = wantedPolls.EnumerateArray().Select(p => p.GetString() ?? "").ToList();
        return polls.SequenceEqual(wanted, StringComparer.Ordinal)
            ? new EvalGrade(true, $"{polls.Count} poll(s)")
            : EvalDomains.Fail($"polls [{string.Join(",", polls)}], expected [{string.Join(",", wanted)}]");
    }
}
