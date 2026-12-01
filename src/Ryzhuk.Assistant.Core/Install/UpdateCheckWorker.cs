using System.Reflection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Install;

public sealed record UpdateCheckResult(bool Applied, string Reason, string? Version = null);

/// <summary>
/// Automatic update (TASK033FIXA): on every tick, and on <c>POST /install/update/check</c>, one round of
/// <see cref="UpdateService.Stage"/> → <see cref="UpdateService.VerifyStaged"/> → <see cref="IUpdateApplier"/>, with the settings read
/// from <c>update.json</c> each time. Fail closed: unreadable or incomplete settings, the emergency stop, locked or safe mode, a paused assistant (re-checked before each step)
/// or any error applies nothing; every outcome is audited as <c>install.update.check</c>. One round at a time: a call while a round
/// runs returns <c>check-in-progress</c>. A round never throws (only cancellation is not caught).
/// </summary>
public sealed class UpdateCheckWorker : BackgroundService
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromHours(6);
    private const string Actor = "assistant:update";

    private readonly UpdateSettingsStore _settings;
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _stop;
    private readonly Func<AssistantStatusDto> _readStatus;
    private readonly AssistantEventBus _events;
    private readonly IUpdateApplier _applier;
    private readonly TimeProvider _time;
    private readonly string _currentVersion;
    private readonly TimeSpan _interval;
    private readonly SemaphoreSlim _round = new(1, 1);

    public UpdateCheckWorker(
        UpdateSettingsStore settings,
        AssistantDataPaths paths,
        AuditLedger audit,
        CapabilityEmergencyStop stop,
        Func<AssistantStatusDto> readStatus,
        AssistantEventBus events,
        IUpdateApplier applier,
        TimeProvider? time = null,
        string? currentVersion = null,
        TimeSpan? interval = null)
    {
        _settings = settings;
        _paths = paths;
        _audit = audit;
        _stop = stop;
        _readStatus = readStatus;
        _events = events;
        _applier = applier;
        _time = time ?? TimeProvider.System;
        _currentVersion = currentVersion ?? RunningVersion();
        _interval = interval ?? DefaultInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_interval, TimeSpan.Zero, nameof(interval));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(_interval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                RunOnce();
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    public UpdateCheckResult RunOnce()
    {
        if (!_round.Wait(0))
        {
            return Record(new UpdateCheckResult(false, "check-in-progress"));
        }

        try
        {
            var result = RunRound();
            return Record(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Record(new UpdateCheckResult(false, "check-error"));
        }
        finally
        {
            _round.Release();
        }
    }

    private UpdateCheckResult RunRound()
    {
        if (HaltReason() is { } halted)
        {
            return new(false, halted);
        }

        var settings = _settings.Load();
        if (_settings.LoadError is { } loadError)
        {
            return new(false, loadError);
        }

        if (!settings.IsConfigured)
        {
            return new(false, "update-not-configured");
        }

        UpdateHashList hashes;
        try
        {
            hashes = UpdateHashList.Load(settings.HashListPath!, settings.FeedFolder!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException or ArgumentException)
        {
            return new(false, "hash-list-invalid");
        }

        var service = new UpdateService(new LocalFolderUpdateSource(settings.FeedFolder!), hashes, _audit, _paths.UpdateStagingDirectory, _paths.RootDirectory, settings.Auto, Actor);
        var staged = service.Stage(_currentVersion);
        if (!staged.Staged)
        {
            return new(false, staged.Reason, staged.Version);
        }

        if (HaltReason() is { } haltedAfterStage)
        {
            return new(false, haltedAfterStage, staged.Version);
        }

        if (!service.VerifyStaged(staged.StagedPath!))
        {
            return new(false, "verify-failed", staged.Version);
        }

        if (HaltReason() is { } haltedBeforeApply)
        {
            return new(false, haltedBeforeApply, staged.Version);
        }

        // Audit BEFORE the irreversible step (a real applier may restart the process): a failed write propagates and nothing is applied.
        _audit.Write(Actor, "install.update.apply", "allowed", "verified", detail: $"version={staged.Version}");
        var applied = _applier.Apply(staged.StagedPath!, staged.Version!);
        return new(applied.Applied, applied.Applied ? "applied" : applied.Reason, staged.Version);
    }

    /// <summary>
    /// Emergency stop, locked or recovery safe mode (<c>autonomy-halted</c>), or a paused assistant (<c>assistant_paused</c>, TASK033FIXC):
    /// an update is an action, so the round does nothing (re-checked before each step). <c>sandbox</c> does not block. An unreadable
    /// status is never "running": it halts the round (fail closed).
    /// </summary>
    private string? HaltReason()
    {
        if (_stop.IsActive)
        {
            return "autonomy-halted";
        }

        AssistantStatusDto status;
        try
        {
            status = _readStatus();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "autonomy-halted";
        }

        if (status.AutonomyMode is AutonomyMode.EmergencyStop or AutonomyMode.Locked or AutonomyMode.SafeMode)
        {
            return "autonomy-halted";
        }

        return status.State == AssistantState.Paused ? CodingTaskErrors.AssistantPaused : null;
    }

    private UpdateCheckResult Record(UpdateCheckResult result)
    {
        try
        {
            _audit.Write(Actor, "install.update.check", result.Applied ? "allowed" : "denied", result.Reason, detail: result.Version is null ? "" : $"version={result.Version}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never thrown out of the round: the outcome is still returned and the ledger gap is explicit in the reason.
            result = result with { Reason = result.Reason + ";audit-error" };
        }

        if (!result.Applied)
        {
            return result;
        }

        try
        {
            _events.Publish(_events.BuildEnvelope(
                type: "rz.assistant.update_applied",
                subject: $"install/update/{result.Version}",
                data: new { version = result.Version },
                actorType: ActorType.System,
                actorId: Actor,
                visibility: EventVisibility.Owner,
                risk: EventRisk.Medium,
                correlationId: Guid.NewGuid().ToString("N")));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The update is applied (and audited); only the notification is lost.
            result = result with { Reason = result.Reason + ";event-error" };
        }

        return result;
    }

    private static string RunningVersion()
    {
        var version = typeof(UpdateCheckWorker).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? version[..plus] : version;
    }
}
