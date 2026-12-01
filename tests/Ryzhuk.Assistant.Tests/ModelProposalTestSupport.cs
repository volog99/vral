using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.ModelProposals;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Fakes shared by the TASK-021 service and endpoint tests: no Ollama, no Ryzhuk OS, no OS probe, no real clock.</summary>
internal static class ModelProposalTestSupport
{
    public const long Gib = 1L << 30;

    /// <summary>A planner profile with enough non-trivial fields to prove that only <c>generation.num_ctx</c> is ever rewritten.</summary>
    public static RyzhukOsLocalModelProfile Profile(string id, int? numCtx, int revision = 3) => new()
    {
        Id = id,
        OllamaTag = id + ":latest",
        Revision = revision,
        SchemaVersion = "1.0",
        Digest = "sha256:" + new string('b', 64),
        Origin = "ollama",
        License = "apache-2.0",
        Enabled = true,
        Roles = new Dictionary<string, object?> { ["planner"] = true, ["coder"] = false },
        Generation = new RyzhukOsLocalModelProfileGeneration
        {
            Temperature = 0.2,
            TopP = 0.9,
            NumCtx = numCtx,
            NumPredict = 1024,
            Seed = 7,
            Stop = ["</end>"],
        },
        Limits = new RyzhukOsLocalModelProfileLimits { MaxInputTokens = 12345 },
        Rules = new Dictionary<string, object?> { ["tone"] = "terse" },
        CreatedAt = "2026-01-01T00:00:00Z",
        UpdatedAt = "2026-02-02T00:00:00Z",
    };

    public sealed record PutCall(string ProfileId, JsonElement Body, string CommandId);

    public sealed class FakeGateway : IModelProfileGateway
    {
        public Dictionary<ModelRole, ModelProfileLookup> Lookups { get; } = [];

        public List<PutCall> Puts { get; } = [];

        public ModelProfilePutResult PutResult { get; set; } = ModelProfilePutResult.Success;

        /// <summary>Runs inside the write, i.e. at the moment Ryzhuk OS would be changed.</summary>
        public Action? OnPut { get; set; }

        /// <summary>Thrown by the write (after it was recorded), to model a gateway that fails unexpectedly.</summary>
        public Exception? PutException { get; set; }

        /// <summary>A live profile (raw body = the typed record serialized) or, with <paramref name="stale"/>, the read-only local copy (no raw body).</summary>
        public void Set(ModelRole role, RyzhukOsLocalModelProfile profile, bool stale = false) =>
            Lookups[role] = new ModelProfileLookup(
                role, profile.OllamaTag, profile, stale, null,
                stale ? null : JsonSerializer.SerializeToNode(profile, RyzhukJson.Options)!.AsObject());

        /// <summary>A live profile exactly as the raw JSON says, including members the typed record does not model.</summary>
        public void SetRaw(ModelRole role, JsonObject raw, bool stale = false)
        {
            var typed = raw.Deserialize<RyzhukOsLocalModelProfile>(RyzhukJson.Options)!;
            Lookups[role] = new ModelProfileLookup(role, typed.OllamaTag, typed, stale, null, stale ? null : raw.DeepClone().AsObject());
        }

        public Task<IReadOnlyList<ModelProfileLookup>> LookupRolesAsync(IReadOnlyList<ModelRole> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ModelProfileLookup>>(
                roles.Select(r => Lookups.TryGetValue(r, out var lookup)
                    ? lookup
                    : new ModelProfileLookup(r, null, null, false, ModelProfileLookupReasons.RoleHasNoModel)).ToList());

        public Task<ModelProfilePutResult> PutAsync(string profileId, JsonElement body, string commandId, CancellationToken cancellationToken)
        {
            Puts.Add(new PutCall(profileId, body.Clone(), commandId));
            OnPut?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (PutException is not null)
            {
                throw PutException;
            }

            if (PutResult.Ok)
            {
                // Like Ryzhuk OS: the written body REPLACES the profile (whole, as sent) with a bumped revision.
                var written = JsonNode.Parse(body.GetRawText())!.AsObject();
                written.Remove("expectedRevision");
                written["revision"] = written["revision"]!.GetValue<int>() + 1;
                foreach (var (role, lookup) in Lookups.ToArray())
                {
                    if (lookup.Profile?.Id == profileId)
                    {
                        SetRaw(role, written);
                    }
                }
            }

            return Task.FromResult(PutResult);
        }
    }

    public sealed class SwitchGate : ICodingTaskGate
    {
        public string? Closed { get; set; }

        public string? ClosedReason() => Closed;
    }

    public sealed class FakeProbe : IHardwareProbe
    {
        public HardwareProbeResult<ulong> Memory { get; set; } = HardwareProbeResult<ulong>.Success(32UL * (ulong)Gib);

        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> Adapters { get; set; } =
            HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Success([new DisplayAdapterInfo("Test GPU", "31.0.1", 12UL * (ulong)Gib)]);

        public HardwareProbeResult<string> Cpu { get; set; } = HardwareProbeResult<string>.Success("Test CPU 9000");

        public HardwareProbeResult<ulong> GetPhysicalMemoryBytes() => Memory;

        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters() => Adapters;

        public HardwareProbeResult<string> GetCpuModel() => Cpu;
    }

    public sealed class FakeHost : IHardwareProfileHost
    {
        public string OsDescription => "Test OS 1.0";

        public string OsArchitecture => "X64";

        public int LogicalProcessors => 16;

        public string DotnetRuntimeVersion => "10.0.1";

        public IReadOnlyList<FixedDiskInfo> GetFixedDisks() => [new FixedDiskInfo("c_", 1_000_000_000_000)];

        public bool IsToolOnPath(string name) => name is "dotnet" or "git";
    }

    public sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
