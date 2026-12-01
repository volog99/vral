using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.ModelProposals;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using static Ryzhuk.Assistant.Tests.ModelProposalTestSupport;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-021: a proposal is applied only through the owner's strict approval, with the pre-image on disk first, and every bound value
/// is re-verified at approval time. Real approvals, audit ledger and hardware profile service on a temp data directory; the model
/// profiles and Ryzhuk OS are fakes.
/// </summary>
public sealed class ModelProposalServiceTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-model-proposal-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly FakeGateway _gateway = new();
    private readonly SwitchGate _gate = new();
    private readonly FakeProbe _probe = new();
    private readonly ApprovalsService _approvals;
    private readonly AuditLedger _audit;
    private readonly ModelProposalService _service;

    public ModelProposalServiceTests()
    {
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        _audit = new AuditLedger(_paths);
        _approvals = new ApprovalsService(new ApprovalStore(_paths), _audit, new AssistantEventBus());
        var time = new FixedTime(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
        var hardware = new HardwareProfileService(_probe, new FakeHost(), _paths, time);
        _service = new ModelProposalService(hardware, _gateway, _approvals, _audit, _gate, _paths, time);
        // 12 GiB VRAM, 32 GiB RAM: the planner proposal is num_ctx 8192.
        _gateway.Set(ModelRole.Planner, Profile("planner-model", numCtx: 4096));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string PendingDirectory => Path.Combine(_paths.ModelProposalsDirectory, "pending");

    private string AppliedDirectory => Path.Combine(_paths.ModelProposalsDirectory, "applied");

    private async Task<string> RequestAsync(ModelRole role = ModelRole.Planner)
    {
        var result = await _service.RequestApplyAsync(role, CancellationToken.None);
        Assert.Null(result.ErrorCode);
        return Assert.IsType<string>(result.ApprovalId);
    }

    private static JsonElement Executed(ApprovalActionResult result)
    {
        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        return JsonSerializer.SerializeToElement(result.ExecutedResult);
    }

    // ------------------------------------------------------------------ read

    [Fact]
    public async Task Listing_is_a_pure_read_with_a_proposal_per_role_and_stores_nothing()
    {
        _gateway.Set(ModelRole.Coder, Profile("coder-model", numCtx: 8192));
        _gateway.Set(ModelRole.Reviewer, Profile("reviewer-model", numCtx: 8192), stale: true);

        var report = await _service.ListAsync(CancellationToken.None);

        Assert.Equal(8, report.Proposals.Count);
        Assert.StartsWith("sha256:", report.HardwareFingerprint, StringComparison.Ordinal);
        var planner = report.Proposals.Single(p => p.Role == "planner");
        Assert.True(planner.Applicable);
        Assert.Equal("planner-model", planner.ProfileId);
        Assert.Equal("4096", planner.Current.NumCtx);
        Assert.Equal(8192, planner.Proposed.NumCtx.Value);
        Assert.True(planner.Proposed.Quantization.Advisory);
        Assert.True(planner.Proposed.NumThread.Advisory);
        var coder = report.Proposals.Single(p => p.Role == "coder");
        Assert.False(coder.Applicable);
        Assert.Equal("no_carried_change", coder.NotApplicableReason);
        var reviewer = report.Proposals.Single(p => p.Role == "reviewer");
        Assert.True(reviewer.Stale);
        Assert.False(reviewer.Applicable);
        Assert.Equal(ModelProfileLookupReasons.ProfileSourceUnavailable, reviewer.NotApplicableReason);
        var voice = report.Proposals.Single(p => p.Role == "voice_dialogue");
        Assert.False(voice.Applicable);
        Assert.Null(voice.ProfileId);
        Assert.Equal(ModelProfileLookupReasons.RoleHasNoModel, voice.NotApplicableReason);
        Assert.Equal(HardwareProfile.Unknown, voice.Current.NumCtx);
        Assert.Empty(_gateway.Puts);
        Assert.Empty(_approvals.ListAll());
        Assert.False(Directory.Exists(_paths.ModelProposalsDirectory));
    }

    [Fact]
    public async Task A_service_that_is_only_constructed_and_started_never_writes_anything()
    {
        await _service.StartAsync(CancellationToken.None);
        await _service.StopAsync(CancellationToken.None);

        Assert.Empty(_gateway.Puts);
        Assert.Empty(_approvals.ListAll());
        Assert.False(Directory.Exists(_paths.ModelProposalsDirectory));
    }

    // ------------------------------------------------------------------ request

    [Fact]
    public async Task Requesting_enqueues_one_approval_and_writes_nothing_to_the_profile()
    {
        var approvalId = await RequestAsync();

        var item = _approvals.Get(approvalId);
        Assert.NotNull(item);
        Assert.Equal(ApprovalState.Pending, item.State);
        Assert.Equal(ModelProposalService.ApplyActionKind, item.ActionKind);
        Assert.Empty(_gateway.Puts);
        Assert.Single(Directory.GetFiles(PendingDirectory));
        Assert.False(Directory.Exists(AppliedDirectory));
    }

    [Fact]
    public async Task A_role_without_a_profile_is_not_applicable_and_enqueues_nothing()
    {
        var result = await _service.RequestApplyAsync(ModelRole.Coder, CancellationToken.None);

        Assert.Equal(ModelProposalErrors.NotApplicable, result.ErrorCode);
        Assert.Null(result.ApprovalId);
        Assert.Empty(_approvals.ListAll());
        Assert.False(Directory.Exists(PendingDirectory));
    }

    [Fact]
    public async Task A_profile_that_already_holds_the_proposed_context_is_not_applicable()
    {
        _gateway.Set(ModelRole.Planner, Profile("planner-model", numCtx: 8192));

        var result = await _service.RequestApplyAsync(ModelRole.Planner, CancellationToken.None);

        Assert.Equal(ModelProposalErrors.NotApplicable, result.ErrorCode);
        Assert.Empty(_approvals.ListAll());
    }

    [Fact]
    public async Task A_profile_read_from_the_stale_local_copy_is_never_proposed_for_writing()
    {
        _gateway.Set(ModelRole.Planner, Profile("planner-model", numCtx: 4096), stale: true);

        var result = await _service.RequestApplyAsync(ModelRole.Planner, CancellationToken.None);

        Assert.Equal(ModelProposalErrors.NotApplicable, result.ErrorCode);
        Assert.Empty(_approvals.ListAll());
    }

    [Fact]
    public async Task An_engaged_emergency_stop_refuses_the_request_before_anything_is_stored()
    {
        _gate.Closed = "emergency_stop_active";

        var result = await _service.RequestApplyAsync(ModelRole.Planner, CancellationToken.None);

        Assert.Equal("emergency_stop_active", result.ErrorCode);
        Assert.Empty(_approvals.ListAll());
        Assert.False(Directory.Exists(PendingDirectory));
    }

    // ------------------------------------------------------------------ approve

    [Fact]
    public async Task Approving_saves_the_pre_image_first_then_changes_only_num_ctx()
    {
        var original = Profile("planner-model", numCtx: 4096);
        var approvalId = await RequestAsync();
        string? stateAtWrite = null;
        int? preImageCtxAtWrite = null;
        _gateway.OnPut = () =>
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppliedDirectory, approvalId + ".json")));
            stateAtWrite = document.RootElement.GetProperty("state").GetString();
            preImageCtxAtWrite = document.RootElement.GetProperty("pre_image").GetProperty("generation").GetProperty("num_ctx").GetInt32();
        };

        var result = await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        var executed = Executed(result);
        Assert.True(executed.GetProperty("applied").GetBoolean());
        Assert.Equal("applied", executed.GetProperty("state").GetString());
        var change = Assert.Single(executed.GetProperty("changed").EnumerateArray());
        Assert.Equal("num_ctx", change.GetProperty("field").GetString());
        Assert.Equal(4096, change.GetProperty("old_value").GetInt32());
        Assert.Equal(8192, change.GetProperty("new_value").GetInt32());
        Assert.Equal("pre_image_saved", stateAtWrite);
        Assert.Equal(4096, preImageCtxAtWrite);

        var put = Assert.Single(_gateway.Puts);
        Assert.Equal("planner-model", put.ProfileId);
        Assert.Equal(approvalId, put.CommandId);
        var expected = JsonSerializer.SerializeToNode(original, RyzhukJson.Options)!.AsObject();
        expected["generation"]!.AsObject()["num_ctx"] = 8192;
        expected["expectedRevision"] = 3;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(put.Body.GetRawText())), put.Body.GetRawText());

        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppliedDirectory, approvalId + ".json")));
        Assert.Equal("applied", record.RootElement.GetProperty("state").GetString());
        Assert.Equal(3, record.RootElement.GetProperty("pre_image").GetProperty("revision").GetInt32());
        Assert.Equal(8192, record.RootElement.GetProperty("proposed_num_ctx").GetInt32());
        Assert.Empty(Directory.GetFiles(PendingDirectory));

        var applied = Assert.Single(_audit.ReadAll(), r => r.Action == "model_proposal.applied");
        Assert.Equal("ryzhuk-assistant", applied.Actor);
        Assert.Equal("model_manage", applied.Capability);
        Assert.Contains("role=planner", applied.Detail, StringComparison.Ordinal);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "model_proposal.applying");
        Assert.True(_audit.Verify().Ok);
    }

    [Fact]
    public async Task A_second_approval_for_the_same_role_is_stale_once_the_first_was_applied()
    {
        var first = await RequestAsync();
        var second = await RequestAsync();

        Assert.True(Executed(await _approvals.ApproveAsync(first, null, null, CancellationToken.None)).GetProperty("applied").GetBoolean());
        var secondResult = Executed(await _approvals.ApproveAsync(second, null, null, CancellationToken.None));

        Assert.False(secondResult.GetProperty("applied").GetBoolean());
        Assert.Equal(ModelProposalErrors.Stale, secondResult.GetProperty("error_code").GetString());
        Assert.Single(_gateway.Puts);
    }

    [Fact]
    public async Task A_profile_changed_after_the_request_is_stale_and_nothing_is_written()
    {
        var approvalId = await RequestAsync();
        _gateway.Set(ModelRole.Planner, Profile("planner-model", numCtx: 4096, revision: 4));

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        AssertRefused(executed, ModelProposalErrors.Stale, approvalId);
    }

    [Fact]
    public async Task A_profile_whose_context_was_changed_by_hand_after_the_request_is_stale()
    {
        var approvalId = await RequestAsync();
        _gateway.Set(ModelRole.Planner, Profile("planner-model", numCtx: 2048));

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        AssertRefused(executed, ModelProposalErrors.Stale, approvalId);
    }

    [Fact]
    public async Task A_role_that_now_maps_to_another_profile_is_stale()
    {
        var approvalId = await RequestAsync();
        _gateway.Set(ModelRole.Planner, Profile("other-model", numCtx: 4096));

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        AssertRefused(executed, ModelProposalErrors.Stale, approvalId);
    }

    [Fact]
    public async Task A_changed_hardware_fingerprint_is_stale_and_nothing_is_written()
    {
        var approvalId = await RequestAsync();
        _probe.Memory = HardwareProbeResult<ulong>.Success(64UL * (ulong)Gib);

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        AssertRefused(executed, ModelProposalErrors.Stale, approvalId);
    }

    [Fact]
    public async Task A_profile_source_that_stopped_answering_is_reported_unavailable_and_nothing_is_written()
    {
        var approvalId = await RequestAsync();
        _gateway.Set(ModelRole.Planner, Profile("planner-model", numCtx: 4096), stale: true);

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        AssertRefused(executed, ModelProposalErrors.ProfileUnavailable, approvalId);
    }

    [Theory]
    [InlineData("emergency_stop_active", "emergency_stop_active")]
    [InlineData("assistant_paused", "assistant_paused")]
    [InlineData("anything_else", "assistant_not_running")]
    public async Task A_gate_closed_at_approval_time_writes_nothing_but_the_claim_is_final(string closed, string code)
    {
        var approvalId = await RequestAsync();
        _gate.Closed = closed;

        var result = await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        AssertRefused(Executed(result), code, approvalId);
        _gate.Closed = null;
        var again = await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Empty(_gateway.Puts);
    }

    [Fact]
    public async Task Denying_removes_the_binding_and_nothing_is_ever_written()
    {
        var approvalId = await RequestAsync();

        var denied = _approvals.Deny(approvalId);

        Assert.Equal(ApprovalActionOutcome.Denied, denied.Outcome);
        Assert.Empty(Directory.GetFiles(PendingDirectory));
        var later = await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, later.Outcome);
        Assert.Empty(_gateway.Puts);
        Assert.False(Directory.Exists(AppliedDirectory));
    }

    [Fact]
    public async Task A_tampered_binding_file_is_a_hash_mismatch_and_nothing_is_written()
    {
        var approvalId = await RequestAsync();
        var file = Assert.Single(Directory.GetFiles(PendingDirectory));
        var binding = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        Assert.Equal(8192, binding["num_ctx"]!.GetValue<int>());
        binding["num_ctx"] = 32768;
        File.WriteAllText(file, binding.ToJsonString());

        var result = await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Empty(_gateway.Puts);
        Assert.Equal(ApprovalState.Pending, _approvals.Get(approvalId)!.State);
    }

    [Fact]
    public async Task A_missing_binding_file_is_a_hash_mismatch_and_nothing_is_written()
    {
        var approvalId = await RequestAsync();
        File.Delete(Assert.Single(Directory.GetFiles(PendingDirectory)));

        var result = await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Empty(_gateway.Puts);
    }

    [Fact]
    public async Task A_failed_write_keeps_the_pre_image_and_reports_the_fixed_code()
    {
        var approvalId = await RequestAsync();
        _gateway.PutResult = ModelProfilePutResult.Failure(ModelProfilePutErrors.Unavailable);

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        Assert.False(executed.GetProperty("applied").GetBoolean());
        Assert.Equal(ModelProposalErrors.WriteFailed, executed.GetProperty("error_code").GetString());
        Assert.True(executed.GetProperty("pre_image_kept").GetBoolean());
        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppliedDirectory, approvalId + ".json")));
        Assert.Equal("failed", record.RootElement.GetProperty("state").GetString());
        Assert.Equal(4096, record.RootElement.GetProperty("pre_image").GetProperty("generation").GetProperty("num_ctx").GetInt32());
        Assert.Contains(_audit.ReadAll(), r => r.Action == "model_proposal.failed" && r.Outcome == "error");
        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action == "model_proposal.applied");
    }

    [Fact]
    public async Task A_revision_conflict_on_write_is_reported_stale_and_the_pre_image_is_kept()
    {
        var approvalId = await RequestAsync();
        _gateway.PutResult = ModelProfilePutResult.Failure(ModelProfilePutErrors.RevisionConflict);

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        Assert.Equal(ModelProposalErrors.Stale, executed.GetProperty("error_code").GetString());
        Assert.True(executed.GetProperty("pre_image_kept").GetBoolean());
        Assert.True(File.Exists(Path.Combine(AppliedDirectory, approvalId + ".json")));
    }

    [Fact]
    public async Task The_audit_never_carries_the_profile_instructions_or_rules_while_the_pre_image_deliberately_holds_the_full_body()
    {
        var profile = Profile("planner-model", numCtx: 4096) with
        {
            Instructions = new Dictionary<string, object?> { ["system"] = "CANARY-INSTRUCTION-TEXT" },
        };
        _gateway.Set(ModelRole.Planner, profile);
        var approvalId = await RequestAsync();

        await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        var audit = JsonSerializer.Serialize(_audit.ReadAll());
        Assert.DoesNotContain("CANARY-INSTRUCTION-TEXT", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("terse", audit, StringComparison.Ordinal);
        var preImage = File.ReadAllText(Path.Combine(AppliedDirectory, approvalId + ".json"));
        Assert.Contains("CANARY-INSTRUCTION-TEXT", preImage, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ raw profile fidelity

    private const string RawProfileJson = """
        {
          "id": "planner-model", "ollama_tag": "planner-model:latest", "revision": 5, "enabled": true,
          "x_future_member": { "a": [1, 2, { "b": null }], "c": "kept" },
          "roles": { "planner": true },
          "generation": { "temperature": 0.2, "num_ctx": 4096, "mirostat": 2, "stop": ["</end>"] },
          "limits": { "max_input_tokens": 9000, "allowed_hours": ["09:00-17:00", "20:00-22:30"], "burst_cap": 7 }
        }
        """;

    private static JsonObject RawProfile(Action<JsonObject>? mutate = null)
    {
        var raw = JsonNode.Parse(RawProfileJson)!.AsObject();
        mutate?.Invoke(raw);
        return raw;
    }

    [Fact]
    public async Task The_typed_profile_keeps_allowed_hours_and_unknown_members_on_a_round_trip()
    {
        var typed = RawProfile().Deserialize<RyzhukOsLocalModelProfile>(RyzhukJson.Options)!;

        Assert.Equal(["09:00-17:00", "20:00-22:30"], typed.Limits.AllowedHours);
        var again = JsonSerializer.SerializeToNode(typed, RyzhukJson.Options)!.AsObject();
        Assert.Equal(7, again["limits"]!["burst_cap"]!.GetValue<int>());
        Assert.Equal(2, again["generation"]!["mirostat"]!.GetValue<int>());
        Assert.Equal("kept", again["x_future_member"]!["c"]!.GetValue<string>());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_write_is_the_raw_profile_with_only_num_ctx_and_expectedRevision_changed()
    {
        _gateway.SetRaw(ModelRole.Planner, RawProfile());
        var approvalId = await RequestAsync();

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        Assert.True(executed.GetProperty("applied").GetBoolean());
        var put = Assert.Single(_gateway.Puts);
        var expected = RawProfile();
        expected["generation"]!["num_ctx"] = 8192;
        expected["expectedRevision"] = 5;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(put.Body.GetRawText())), put.Body.GetRawText());
        var body = JsonNode.Parse(put.Body.GetRawText())!;
        Assert.Equal("09:00-17:00", body["limits"]!["allowed_hours"]![0]!.GetValue<string>());
        Assert.Equal(7, body["limits"]!["burst_cap"]!.GetValue<int>());
        Assert.Equal(2, body["generation"]!["mirostat"]!.GetValue<int>());
        Assert.Equal("kept", body["x_future_member"]!["c"]!.GetValue<string>());

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(AppliedDirectory, approvalId + ".json")))!;
        Assert.True(JsonNode.DeepEquals(RawProfile(), record["pre_image"]), record["pre_image"]!.ToJsonString());
    }

    [Theory]
    [InlineData("allowed_hours")]
    [InlineData("top_level_unknown")]
    [InlineData("nested_unknown")]
    public async Task A_change_to_any_raw_member_after_the_request_is_stale_and_nothing_is_written(string change)
    {
        _gateway.SetRaw(ModelRole.Planner, RawProfile());
        var approvalId = await RequestAsync();
        _gateway.SetRaw(ModelRole.Planner, RawProfile(raw =>
        {
            switch (change)
            {
                case "allowed_hours": raw["limits"]!["allowed_hours"] = new JsonArray(); break;
                case "top_level_unknown": raw["x_future_member"]!["c"] = "changed"; break;
                default: raw["generation"]!["mirostat"] = 1; break;
            }
        }));

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        AssertRefused(executed, ModelProposalErrors.Stale, approvalId);
    }

    [Fact]
    public async Task A_profile_without_a_raw_body_is_never_proposed_for_writing()
    {
        var typed = Profile("planner-model", numCtx: 4096);
        _gateway.Lookups[ModelRole.Planner] = new ModelProfileLookup(ModelRole.Planner, typed.OllamaTag, typed, Stale: false, NotApplicableReason: null);

        var result = await _service.RequestApplyAsync(ModelRole.Planner, CancellationToken.None);

        Assert.Equal(ModelProposalErrors.NotApplicable, result.ErrorCode);
        Assert.Empty(_approvals.ListAll());
    }

    [Fact]
    public async Task A_gateway_that_throws_after_the_pre_image_was_saved_marks_it_failed_and_reports_the_fixed_code()
    {
        var approvalId = await RequestAsync();
        _gateway.PutException = new InvalidOperationException("boom with secret-looking text");

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        Assert.False(executed.GetProperty("applied").GetBoolean());
        Assert.Equal(ModelProposalErrors.Failed, executed.GetProperty("error_code").GetString());
        Assert.True(executed.GetProperty("pre_image_kept").GetBoolean());
        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppliedDirectory, approvalId + ".json")));
        Assert.Equal("failed", record.RootElement.GetProperty("state").GetString());
        Assert.Equal(4096, record.RootElement.GetProperty("pre_image").GetProperty("generation").GetProperty("num_ctx").GetInt32());
        Assert.DoesNotContain("secret-looking", JsonSerializer.Serialize(_audit.ReadAll()), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(PendingDirectory));
    }

    [Fact]
    public async Task Cancelling_the_request_during_the_write_still_settles_the_record_and_the_audit()
    {
        var approvalId = await RequestAsync();
        using var cancellation = new CancellationTokenSource();
        _gateway.OnPut = cancellation.Cancel;

        var executed = Executed(await _approvals.ApproveAsync(approvalId, null, null, cancellation.Token));

        Assert.True(executed.GetProperty("applied").GetBoolean());
        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppliedDirectory, approvalId + ".json")));
        Assert.Equal("applied", record.RootElement.GetProperty("state").GetString());
        Assert.Contains(_audit.ReadAll(), r => r.Action == "model_proposal.applied");
        Assert.Empty(Directory.GetFiles(PendingDirectory));
    }

    private void AssertRefused(JsonElement executed, string code, string approvalId)
    {
        Assert.False(executed.GetProperty("applied").GetBoolean());
        Assert.Equal(code, executed.GetProperty("error_code").GetString());
        Assert.Empty(_gateway.Puts);
        Assert.False(File.Exists(Path.Combine(AppliedDirectory, approvalId + ".json")));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "model_proposal.failed" && r.Reason == code);
        Assert.Empty(Directory.GetFiles(PendingDirectory));
    }
}
