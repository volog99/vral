using System.Text.Json;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed record CapabilityApproval(
    string ApprovalId,
    string CapabilityId,
    string RequestedBy,
    string Reason,
    IReadOnlyDictionary<string, string>? Parameters,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    bool Approved,
    string? DecidedBy);

public interface ICapabilityApprovalStore
{
    CapabilityApproval Create(CapabilityRequest request, TimeSpan? lifetime = null);
    bool Approve(string approvalId, string decidedBy);
    bool Revoke(string approvalId, string decidedBy);
    bool IsApproved(CapabilityRequest request);

    /// <summary>The active (approved, unexpired) approval that <see cref="IsApproved"/> matches for <paramref name="request"/>: the newest one, or null.</summary>
    CapabilityApproval? FindApproved(CapabilityRequest request);

    /// <summary>
    /// Revokes every active (approved, unexpired) approval of <paramref name="capabilityId"/>, whatever its actor, reason or parameters,
    /// in one atomic step. Returns how many were revoked; the store is not written when there are none.
    /// </summary>
    int RevokeAll(string capabilityId, string decidedBy);

    IReadOnlyList<CapabilityApproval> ListPending();
}

public sealed class FileCapabilityApprovalStore(AssistantDataPaths paths, TimeProvider? time = null) : ICapabilityApprovalStore
{
    private readonly string _path = Path.Combine(paths.RootDirectory, "capability-approvals.json");
    private readonly Lock _gate = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public CapabilityApproval Create(CapabilityRequest request, TimeSpan? lifetime = null)
    {
        lock (_gate)
        {
            var all = Load();
            var now = _time.GetUtcNow();
            var item = new CapabilityApproval(
                Guid.NewGuid().ToString("N"), request.CapabilityId, request.RequestedBy, request.Reason,
                request.Parameters, now, lifetime is null ? null : now.Add(lifetime.Value), false, null);
            all.Add(item);
            Save(all);
            return item;
        }
    }

    public bool Approve(string approvalId, string decidedBy) => Decide(approvalId, decidedBy, true);
    public bool Revoke(string approvalId, string decidedBy) => Decide(approvalId, decidedBy, false);

    public bool IsApproved(CapabilityRequest request) => FindApproved(request) is not null;

    public CapabilityApproval? FindApproved(CapabilityRequest request)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return Load()
                .Where(x => x.Approved &&
                    x.CapabilityId.Equals(request.CapabilityId, StringComparison.OrdinalIgnoreCase) &&
                    x.RequestedBy.Equals(request.RequestedBy, StringComparison.OrdinalIgnoreCase) &&
                    x.Reason == request.Reason &&
                    (x.ExpiresAt is null || x.ExpiresAt > now) &&
                    ParametersEqual(x.Parameters, request.Parameters))
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault();
        }
    }

    public int RevokeAll(string capabilityId, string decidedBy)
    {
        lock (_gate)
        {
            var all = Load();
            var now = _time.GetUtcNow();
            var revoked = 0;
            for (var i = 0; i < all.Count; i++)
            {
                var item = all[i];
                if (!item.Approved ||
                    !item.CapabilityId.Equals(capabilityId, StringComparison.OrdinalIgnoreCase) ||
                    (item.ExpiresAt is not null && item.ExpiresAt <= now))
                {
                    continue;
                }

                all[i] = item with { Approved = false, DecidedBy = decidedBy };
                revoked++;
            }

            if (revoked > 0)
                Save(all);
            return revoked;
        }
    }

    public IReadOnlyList<CapabilityApproval> ListPending()
    {
        lock (_gate) return Load().Where(x => !x.Approved).ToArray();
    }

    private bool Decide(string id, string actor, bool approved)
    {
        lock (_gate)
        {
            var all = Load();
            var index = all.FindIndex(x => x.ApprovalId.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            all[index] = all[index] with { Approved = approved, DecidedBy = actor };
            Save(all);
            return true;
        }
    }

    private List<CapabilityApproval> Load()
    {
        if (!File.Exists(_path)) return [];
        return JsonSerializer.Deserialize<List<CapabilityApproval>>(File.ReadAllText(_path)) ?? [];
    }

    private void Save(List<CapabilityApproval> items)
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(items));
        File.Move(temp, _path, true);
    }

    private static bool ParametersEqual(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b)
    {
        if (a is null || a.Count == 0) return b is null || b.Count == 0;
        if (b is null || a.Count != b.Count) return false;
        return a.All(x => b.TryGetValue(x.Key, out var value) && value == x.Value);
    }
}

public sealed class PersistentCapabilityPolicy(ICapabilityApprovalStore approvals) : ICapabilityPolicy
{
    public CapabilityDecision Evaluate(CapabilityRequest request, CapabilityDescriptor descriptor)
    {
        if (descriptor.Risk is CapabilityRisk.Critical || descriptor.RequiresExplicitApproval)
            return approvals.IsApproved(request)
                ? new(CapabilityDecisionKind.Allowed, descriptor.Id, "Matching owner approval is active.")
                : new(CapabilityDecisionKind.RequiresApproval, descriptor.Id, "A matching owner approval is required.");

        return new(CapabilityDecisionKind.Allowed, descriptor.Id, "Capability allowed by the current policy.");
    }
}
