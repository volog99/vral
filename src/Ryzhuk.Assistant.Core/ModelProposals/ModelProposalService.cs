using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.ModelProposals;

/// <summary>The profile values as they are now; <see cref="HardwareProfile.Unknown"/> where the profile cannot be read or carries no such field.</summary>
public sealed record ModelProposalCurrent(string NumCtx, string NumThread, string Quantization);

/// <summary>One role of <c>GET /model-proposals</c>.</summary>
/// <param name="Stale">True when the current values come from the read-only local copy because Ryzhuk OS did not answer.</param>
/// <param name="Applicable">True only when the role maps to a live profile and a value the profile can carry (<c>num_ctx</c>) would change.</param>
public sealed record ModelProposalEntry(
    string Role,
    string? ProfileId,
    ModelProposalCurrent Current,
    ModelParameterProposal Proposed,
    bool Stale,
    bool Applicable,
    string? NotApplicableReason);

public sealed record ModelProposalReport(string HardwareFingerprint, string GeneratedAt, IReadOnlyList<ModelProposalEntry> Proposals);

/// <summary>An apply request: the approval now awaiting the owner, or a fixed error code.</summary>
public sealed record ModelProposalApplyResult(string? ApprovalId, string? ErrorCode);

public static class ModelProposalErrors
{
    public const string RoleUnknown = "model_proposal_role_unknown";
    public const string NotApplicable = "model_proposal_not_applicable";
    public const string Stale = "model_proposal_stale";
    public const string ProfileUnavailable = "model_proposal_profile_unavailable";
    public const string PreImageFailed = "model_proposal_preimage_failed";
    public const string AuditUnavailable = "model_proposal_audit_unavailable";
    public const string WriteFailed = "model_proposal_write_failed";
    public const string Failed = "model_proposal_failed";
}

/// <summary>
/// TASK-021 (RFC-020 §5 AutoSet, T-063): proposes local model parameters per role from the hardware profile
/// (<see cref="ModelParameterProposer"/>) and applies a proposal ONLY behind the owner's approval, with a pre-image.
/// <para>
/// Nothing is applied automatically: the service does nothing at host start, a proposal is a pure read and is never stored as an
/// applied state. Only <c>num_ctx</c> can be carried by a local model profile; <c>quantization</c> and <c>num_thread</c> are advisory
/// (choosing or downloading another quantization is out of scope, and the profile contract has no thread field).
/// </para>
/// <para>
/// <c>RequestApplyAsync</c> recomputes the proposal and enqueues a strict <c>model_proposal.apply</c> approval whose hash binds the role,
/// the profile id, the hardware fingerprint, the proposed values and the SHA-256 of the RAW profile body as read now; nothing is written
/// before the approval. The bound values live in <c>&lt;data&gt;/model_proposals/pending/&lt;request&gt;.json</c> (the approval hash
/// provider recomputes the hash from them). When the owner approves, everything is re-read and recomputed: any difference (or an
/// emergency stop / closed gate) writes nothing. Otherwise the raw current profile (every member Ryzhuk OS sent, modelled by the typed
/// record or not) is saved atomically to <c>&lt;data&gt;/model_proposals/applied/&lt;approval_id&gt;.json</c> BEFORE the one write, and the
/// write is that same raw body with only <c>generation.num_ctx</c> changed (plus <c>expectedRevision</c>): Ryzhuk OS replaces the whole
/// profile, so anything dropped on the way (for example <c>limits.allowed_hours</c>) would be silently reset. A rollback endpoint is
/// deliberately out of scope; the pre-image (the whole raw profile body and its revision) is what a later task needs to restore it.
/// </para>
/// </summary>
public sealed class ModelProposalService : IHostedService
{
    public const string ApplyActionKind = "model_proposal.apply";

    internal const string ApplyResourceType = "model_proposal";

    /// <summary>Fixed state words of a pre-image record.</summary>
    internal const string StatePreImageSaved = "pre_image_saved";
    internal const string StateApplied = "applied";
    internal const string StateFailed = "failed";

    private const string AuditActor = "ryzhuk-assistant";
    private const string AuditCapability = "model_manage";
    private static readonly TimeSpan ApprovalTtl = TimeSpan.FromHours(24);
    private static readonly Regex RequestIdPattern = new("^mp-[0-9a-f]{32}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ApprovalIdPattern = new("^appr-[0-9a-f]{32}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly HardwareProfileService _hardware;
    private readonly IModelProfileGateway _gateway;
    private readonly ApprovalsService _approvals;
    private readonly AuditLedger _audit;
    private readonly ICodingTaskGate _gate;
    private readonly TimeProvider _time;
    private readonly string _pendingDirectory;
    private readonly string _appliedDirectory;
    private readonly SemaphoreSlim _applyLock = new(1, 1);

    public ModelProposalService(
        HardwareProfileService hardware,
        IModelProfileGateway gateway,
        ApprovalsService approvals,
        AuditLedger audit,
        ICodingTaskGate gate,
        AssistantDataPaths paths,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(paths);
        _hardware = hardware;
        _gateway = gateway;
        _approvals = approvals;
        _audit = audit;
        _gate = gate;
        _time = timeProvider ?? TimeProvider.System;
        _pendingDirectory = Path.Combine(paths.ModelProposalsDirectory, "pending");
        _appliedDirectory = Path.Combine(paths.ModelProposalsDirectory, "applied");

        // Strict: the approval layer ignores the client's echo, claims the approval before the handler runs and refuses a changed or
        // unavailable hash. The action kind is not a coding_task one, so the resource type is registered strict explicitly.
        _approvals.RegisterHashProvider(ApplyResourceType, HashFor, strict: true);
        _approvals.RegisterIdentifiedHandler(ApplyActionKind, ApplyApprovedAsync);
        _approvals.RegisterDenyHandler(ApplyActionKind, OnDenied);
    }

    // Hosted only so the approval handlers are registered when the host starts. Deliberately nothing else happens here (and no timer
    // exists): a proposal is never applied without an explicit owner request and approval.
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // ------------------------------------------------------------------ read: proposals

    /// <summary>Read-only: the proposal of every role next to what its profile holds now. Nothing is written or stored.</summary>
    public async Task<ModelProposalReport> ListAsync(CancellationToken cancellationToken)
    {
        var hardware = (await _hardware.GetCurrentAsync(cancellationToken).ConfigureAwait(false)).Profile;
        var lookups = await _gateway.LookupRolesAsync(ModelParameterProposer.Roles, cancellationToken).ConfigureAwait(false);
        var entries = new List<ModelProposalEntry>(lookups.Count);
        foreach (var lookup in lookups)
        {
            var proposal = ModelParameterProposer.Propose(hardware, lookup.Role);
            var (applicable, reason) = Evaluate(lookup, proposal);
            entries.Add(new ModelProposalEntry(
                RyzhukJson.EnumLabel(lookup.Role),
                lookup.Profile?.Id,
                CurrentOf(lookup.Profile),
                proposal,
                lookup.Stale && lookup.Profile is not null,
                applicable,
                reason));
        }

        return new ModelProposalReport(hardware.Fingerprint, _time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture), entries);
    }

    private static ModelProposalCurrent CurrentOf(RyzhukOsLocalModelProfile? profile) => new(
        profile?.Generation.NumCtx is { } numCtx ? numCtx.ToString(CultureInfo.InvariantCulture) : HardwareProfile.Unknown,
        HardwareProfile.Unknown,
        HardwareProfile.Unknown);

    /// <summary>
    /// Applicable only when the role maps to a profile read from the live source AND the one carried value (<c>num_ctx</c>) differs.
    /// A profile without a <c>num_ctx</c> counts as different (the explicit value is what the proposal would add).
    /// </summary>
    private static (bool Applicable, string? Reason) Evaluate(ModelProfileLookup lookup, ModelParameterProposal proposal)
    {
        if (lookup.Profile is not { } profile)
        {
            return (false, lookup.NotApplicableReason ?? ModelProfileLookupReasons.ProfileNotFound);
        }

        if (lookup.Stale || lookup.RawProfile is null)
        {
            return (false, ModelProfileLookupReasons.ProfileSourceUnavailable);
        }

        return profile.Generation.NumCtx == proposal.NumCtx.Value ? (false, "no_carried_change") : (true, null);
    }

    // ------------------------------------------------------------------ request: enqueue the approval

    /// <summary>
    /// Recomputes the proposal of <paramref name="role"/> and puts it up for the owner's <c>model_proposal.apply</c> approval. Refused
    /// with a fixed code and nothing enqueued or written: the gate is closed (emergency stop, pause), <c>model_proposal_not_applicable</c>.
    /// </summary>
    public async Task<ModelProposalApplyResult> RequestApplyAsync(ModelRole role, CancellationToken cancellationToken)
    {
        if (_gate.ClosedReason() is { } closed)
        {
            return new ModelProposalApplyResult(null, GateCode(closed));
        }

        var hardware = (await _hardware.GetCurrentAsync(cancellationToken).ConfigureAwait(false)).Profile;
        var lookup = (await _gateway.LookupRolesAsync([role], cancellationToken).ConfigureAwait(false))[0];
        var proposal = ModelParameterProposer.Propose(hardware, role);
        if (!Evaluate(lookup, proposal).Applicable || lookup.Profile is not { } profile || lookup.RawProfile is not { } raw)
        {
            return new ModelProposalApplyResult(null, ModelProposalErrors.NotApplicable);
        }

        var binding = new Binding
        {
            RequestId = "mp-" + Guid.NewGuid().ToString("n"),
            Role = RyzhukJson.EnumLabel(role),
            ProfileId = profile.Id,
            HardwareFingerprint = hardware.Fingerprint,
            Quantization = proposal.Quantization.Value,
            NumCtx = proposal.NumCtx.Value,
            NumThread = proposal.NumThread.Value,
            ProfileSha256 = CanonicalJson.Sha256Hex(raw),
        };
        var hash = HashOf(binding);
        SweepExpiredPending();
        WriteAtomically(PendingPath(binding.RequestId), JsonSerializer.Serialize(binding, RyzhukJson.Options));
        try
        {
            var current = profile.Generation.NumCtx is { } numCtx ? numCtx.ToString(CultureInfo.InvariantCulture) : HardwareProfile.Unknown;
            var reason = $"Set generation.num_ctx of the local model profile '{binding.ProfileId}' (role {binding.Role}) from {current} to {binding.NumCtx} "
                + $"({proposal.NumCtx.ReasonCode}) for the hardware profile {binding.HardwareFingerprint[..Math.Min(19, binding.HardwareFingerprint.Length)]}. "
                + "Quantization and threads are advisory and are not applied. The full previous profile is saved before the change.";
            var approval = _approvals.Enqueue(
                ApprovalKind.Approval,
                ApplyResourceType + ":" + binding.RequestId,
                hash,
                AuditActor,
                reason,
                ApplyActionKind,
                JsonSerializer.Serialize(new ApprovalPayload { RequestId = binding.RequestId, Hash = hash }, RyzhukJson.Options),
                snapshotRequired: false,
                ApprovalTtl);
            return new ModelProposalApplyResult(approval.Id, null);
        }
        catch (Exception)
        {
            TryDelete(PendingPath(binding.RequestId));
            throw;
        }
    }

    // ------------------------------------------------------------------ approval

    /// <summary>The hash the approval layer compares with the one stored at enqueue: recomputed from the bound values on disk, so a missing or altered record is a mismatch.</summary>
    private string? HashFor(string requestId)
    {
        try
        {
            return LoadBinding(requestId) is { } binding ? HashOf(binding) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void OnDenied(string approvalId, string payloadJson)
    {
        if (TryParsePayload(payloadJson, out var requestId, out _) && RequestIdPattern.IsMatch(requestId))
        {
            TryDelete(PendingPath(requestId));
        }
    }

    /// <summary>
    /// The <c>model_proposal.apply</c> handler. The approval layer verified the hash and claimed the approval (at most once); here every
    /// bound value is verified AGAIN as it is now. A refused or failed application is NOT thrown: it is audited and reported as
    /// <c>applied = false</c> with a fixed code, and the approval stays claimed (no second attempt).
    /// </summary>
    private async Task<object?> ApplyApprovedAsync(string approvalId, string payloadJson, CancellationToken requestCancellation)
    {
        // The approval is already claimed (final): the request's cancellation must not abandon the application half way, leaving a
        // pre-image saved with no settled record and no audit. From here on the whole sequence runs to completion.
        _ = requestCancellation;
        var cancellationToken = CancellationToken.None;

        if (!TryParsePayload(payloadJson, out var requestId, out var payloadHash)
            || !RequestIdPattern.IsMatch(requestId)
            || !ApprovalIdPattern.IsMatch(approvalId))
        {
            throw new InvalidOperationException("The model_proposal.apply payload is invalid.");
        }

        await _applyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Binding? binding = null;
            var attempt = new Attempt();
            try
            {
                binding = LoadBinding(requestId);
                return await ApplyBoundAsync(approvalId, binding, payloadHash, attempt, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The claim is final: settle instead of leaving the caller with an exception. Only the fixed code is kept; a
                // pre-image saved before the failure is marked failed (it is never lost or left looking like a pending write).
                return Failed(approvalId, binding, ModelProposalErrors.Failed, attempt.Saved);
            }
            finally
            {
                TryDelete(PendingPath(requestId));
            }
        }
        finally
        {
            _applyLock.Release();
        }
    }

    private async Task<object?> ApplyBoundAsync(string approvalId, Binding? binding, string payloadHash, Attempt attempt, CancellationToken cancellationToken)
    {
        if (binding is null || !string.Equals(HashOf(binding), payloadHash, StringComparison.Ordinal))
        {
            return Failed(approvalId, binding, ModelProposalErrors.Stale, null);
        }

        if (_gate.ClosedReason() is { } closed)
        {
            return Failed(approvalId, binding, GateCode(closed), null);
        }

        var hardware = (await _hardware.GetCurrentAsync(cancellationToken).ConfigureAwait(false)).Profile;
        if (!string.Equals(hardware.Fingerprint, binding.HardwareFingerprint, StringComparison.Ordinal))
        {
            return Failed(approvalId, binding, ModelProposalErrors.Stale, null);
        }

        if (!ModelParameterProposer.TryParseRole(binding.Role, out var role))
        {
            return Failed(approvalId, binding, ModelProposalErrors.Stale, null);
        }

        var lookup = (await _gateway.LookupRolesAsync([role], cancellationToken).ConfigureAwait(false))[0];
        if (lookup.Profile is not { } profile || lookup.RawProfile is not { } raw || lookup.Stale)
        {
            return Failed(approvalId, binding, ModelProposalErrors.ProfileUnavailable, null);
        }

        var proposal = ModelParameterProposer.Propose(hardware, role);
        if (!string.Equals(profile.Id, binding.ProfileId, StringComparison.Ordinal)
            || !string.Equals(CanonicalJson.Sha256Hex(raw), binding.ProfileSha256, StringComparison.Ordinal)
            || proposal.NumCtx.Value != binding.NumCtx
            || proposal.NumThread.Value != binding.NumThread
            || !string.Equals(proposal.Quantization.Value, binding.Quantization, StringComparison.Ordinal))
        {
            return Failed(approvalId, binding, ModelProposalErrors.Stale, null);
        }

        // The pre-image is on disk before the write: without it nothing is changed (fail closed).
        var preImagePath = AppliedPath(approvalId);
        var record = new PreImageRecord
        {
            ApprovalId = approvalId,
            Role = binding.Role,
            ProfileId = profile.Id,
            HardwareFingerprint = binding.HardwareFingerprint,
            SavedAt = _time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            State = StatePreImageSaved,
            ProposedNumCtx = binding.NumCtx,
            PreImage = raw.DeepClone().AsObject(),
        };
        try
        {
            WriteAtomically(preImagePath, JsonSerializer.Serialize(record, RyzhukJson.Options));
            attempt.Saved = record;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed(approvalId, binding, ModelProposalErrors.PreImageFailed, null);
        }

        // The decision is on record before anything changes; without an audit trail nothing is written (fail closed).
        var change = $"num_ctx {profile.Generation.NumCtx?.ToString(CultureInfo.InvariantCulture) ?? HardwareProfile.Unknown}->{binding.NumCtx.ToString(CultureInfo.InvariantCulture)}";
        if (!TryAudit("model_proposal.applying", "approved", binding, approvalId, change))
        {
            return Failed(approvalId, binding, ModelProposalErrors.AuditUnavailable, record);
        }

        // The body is the raw profile as read: only generation.num_ctx changes, so no member (modelled or not) is dropped.
        var node = raw.DeepClone().AsObject();
        if (node["generation"] is not JsonObject generation)
        {
            generation = new JsonObject();
            node["generation"] = generation;
        }

        generation["num_ctx"] = binding.NumCtx;
        node["expectedRevision"] = profile.Revision;
        var put = await _gateway.PutAsync(profile.Id, JsonSerializer.SerializeToElement(node), approvalId, cancellationToken).ConfigureAwait(false);
        if (!put.Ok)
        {
            var code = put.ErrorCode == ModelProfilePutErrors.RevisionConflict ? ModelProposalErrors.Stale : ModelProposalErrors.WriteFailed;
            return Failed(approvalId, binding, code, record);
        }

        TryWriteState(preImagePath, record, StateApplied);
        TryAudit("model_proposal.applied", "approved", binding, approvalId, change);
        return new
        {
            applied = true,
            state = StateApplied,
            role = binding.Role,
            profile_id = binding.ProfileId,
            changed = new[] { new { field = "num_ctx", old_value = profile.Generation.NumCtx, new_value = binding.NumCtx } },
        };
    }

    /// <summary>A refused or failed application: audited, nothing (more) written, the pre-image (when it was saved) kept.</summary>
    private object Failed(string approvalId, Binding? binding, string code, PreImageRecord? saved)
    {
        if (saved is not null)
        {
            TryWriteState(AppliedPath(approvalId), saved, StateFailed);
        }

        TryAudit("model_proposal.failed", "error", binding, approvalId, code);
        return new
        {
            applied = false,
            state = StateFailed,
            error_code = code,
            role = binding?.Role,
            profile_id = binding?.ProfileId,
            pre_image_kept = File.Exists(AppliedPath(approvalId)),
        };
    }

    /// <summary>One audit line: ids, role and numbers only. False when the ledger could not be written.</summary>
    private bool TryAudit(string action, string outcome, Binding? binding, string approvalId, string detail)
    {
        try
        {
            _audit.Write(
                AuditActor,
                action,
                outcome,
                reason: detail,
                capability: AuditCapability,
                detail: $"role={binding?.Role ?? "unknown"} profile={binding?.ProfileId ?? "unknown"} approval={approvalId}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ files and hashing

    private static string HashOf(Binding binding) => CanonicalJson.Sha256Hex(new
    {
        kind = ApplyActionKind,
        role = binding.Role,
        profile_id = binding.ProfileId,
        hardware_fingerprint = binding.HardwareFingerprint,
        quantization = binding.Quantization,
        num_ctx = binding.NumCtx,
        num_thread = binding.NumThread,
        profile_sha256 = binding.ProfileSha256,
    });

    private string PendingPath(string requestId) =>
        RequestIdPattern.IsMatch(requestId)
            ? Path.Combine(_pendingDirectory, requestId + ".json")
            : throw new InvalidOperationException("Invalid model proposal request id.");

    private string AppliedPath(string approvalId) =>
        ApprovalIdPattern.IsMatch(approvalId)
            ? Path.Combine(_appliedDirectory, approvalId + ".json")
            : throw new InvalidOperationException("Invalid approval id.");

    private Binding? LoadBinding(string requestId)
    {
        if (!RequestIdPattern.IsMatch(requestId))
        {
            return null;
        }

        var path = PendingPath(requestId);
        if (!File.Exists(path))
        {
            return null;
        }

        var binding = JsonSerializer.Deserialize<Binding>(File.ReadAllText(path), RyzhukJson.Options);
        return binding is not null && string.Equals(binding.RequestId, requestId, StringComparison.Ordinal) ? binding : null;
    }

    /// <summary>Atomic: a temporary file in the same folder, then a move over the target, so nobody ever reads a half-written file.</summary>
    private static void WriteAtomically(string path, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("n");
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    /// <summary>Best effort: records how the application ended next to the pre-image, which is kept as it was.</summary>
    private static void TryWriteState(string path, PreImageRecord record, string state)
    {
        try
        {
            WriteAtomically(path, JsonSerializer.Serialize(record with { State = state }, RyzhukJson.Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The pre-image itself is already safe on disk; only the state word could not be updated.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover files are swept on the next request.
        }
    }

    /// <summary>Pending records whose approval can no longer be approved (older than twice its lifetime) are removed.</summary>
    private void SweepExpiredPending()
    {
        try
        {
            if (!Directory.Exists(_pendingDirectory))
            {
                return;
            }

            var limit = _time.GetUtcNow().UtcDateTime - (ApprovalTtl * 2);
            foreach (var file in Directory.EnumerateFiles(_pendingDirectory))
            {
                if (File.GetLastWriteTimeUtc(file) < limit)
                {
                    TryDelete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Housekeeping only.
        }
    }

    private static bool TryParsePayload(string payloadJson, out string requestId, out string hash)
    {
        requestId = string.Empty;
        hash = string.Empty;
        try
        {
            var payload = JsonSerializer.Deserialize<ApprovalPayload>(payloadJson, RyzhukJson.Options);
            if (payload is null || string.IsNullOrEmpty(payload.RequestId) || string.IsNullOrEmpty(payload.Hash))
            {
                return false;
            }

            requestId = payload.RequestId;
            hash = payload.Hash;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string GateCode(string reason) => reason is CodingTaskErrors.EmergencyStopActive or CodingTaskErrors.AssistantPaused or CodingTaskErrors.SafeModeActive
        ? reason
        : CodingTaskErrors.AssistantNotRunning;

    /// <summary>The values an open approval is bound to (<c>pending/&lt;request&gt;.json</c>).</summary>
    private sealed record Binding
    {
        public required string RequestId { get; init; }

        public required string Role { get; init; }

        public required string ProfileId { get; init; }

        public required string HardwareFingerprint { get; init; }

        public required string Quantization { get; init; }

        public required int NumCtx { get; init; }

        public required int NumThread { get; init; }

        public required string ProfileSha256 { get; init; }
    }

    /// <summary>What an application attempt got as far as, so a failure after the pre-image was saved can still mark it.</summary>
    private sealed class Attempt
    {
        public PreImageRecord? Saved { get; set; }
    }

    private sealed record ApprovalPayload
    {
        public string RequestId { get; init; } = string.Empty;

        public string Hash { get; init; } = string.Empty;
    }

    /// <summary>
    /// <c>applied/&lt;approval_id&gt;.json</c>: the whole raw profile as it was read (<see cref="PreImage"/>, with its revision) before the
    /// write, plus how the application ended. Kept whatever the outcome.
    /// </summary>
    private sealed record PreImageRecord
    {
        public required string ApprovalId { get; init; }

        public required string Role { get; init; }

        public required string ProfileId { get; init; }

        public required string HardwareFingerprint { get; init; }

        public required string SavedAt { get; init; }

        public required string State { get; init; }

        public required int ProposedNumCtx { get; init; }

        public required JsonObject PreImage { get; init; }
    }
}
