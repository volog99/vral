using System.Globalization;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>Stable names of the six evaluations of a <see cref="CandidateCard"/> (the panel maps them to Italian labels).</summary>
public static class CardDimensions
{
    public const string Value = "value";
    public const string Reliability = "reliability";
    public const string DataRisk = "data_risk";
    public const string OpsRisk = "ops_risk";
    public const string Cost = "cost";
    public const string OwnerEffort = "owner_effort";

    public static readonly IReadOnlyList<string> All = [Value, Reliability, DataRisk, OpsRisk, Cost, OwnerEffort];
}

/// <summary>A 0..100 estimate and where it comes from; an empty <see cref="Source"/> means it cannot be computed.</summary>
public sealed record CardEstimate(int Score, string? Source);

/// <summary>Past outcomes of the same capability type (audit); no outcomes at all gives the 'initial estimate' of 50.</summary>
public sealed record OutcomeHistory(int Successes, int Failures)
{
    public int Total => Successes + Failures;
}

/// <summary>
/// What is known about how a candidate would run. Unknown or unrecognised values make the dependent evaluation not computable (maximum risk).
/// Taint: none|owner|secret. Class: read|write|exec. Destination: local|external. Scope: none|worktree|data_dir|system.
/// </summary>
public sealed record CandidateRiskProfile(string Taint, string CapabilityClass, string Destination, bool Reversible, string Scope, int ApprovalSteps);

/// <summary>One evaluation of the card: <see cref="Score"/> 0..100 with its <see cref="Source"/> ("none" when not computable).</summary>
public sealed record CandidateEvaluation(string Name, int Score, string Source, bool Computable, bool InitialEstimate);

/// <summary>
/// The six evaluations, the deterministic final score and the filter verdict. The card proposes; the policy engine and the owner decide
/// (<see cref="Ready"/> false means: explicit approval or discarded, never promoted by a high value).
/// </summary>
public sealed record CandidateCard(IReadOnlyList<CandidateEvaluation> Evaluations, double FinalScore, bool Ready, IReadOnlyList<string> Reasons, string? ConfigError)
{
    public CandidateEvaluation Get(string name) => Evaluations.First(e => e.Name == name);

    /// <summary>Compact, text-only form for the audit (numbers and fixed names only, never free text).</summary>
    public string ToAuditText() =>
        $"ready={(Ready ? "yes" : "no")} final={FinalScore.ToString("0.##", CultureInfo.InvariantCulture)} "
        + string.Join(' ', Evaluations.Select(e => $"{e.Name}={e.Score}{(e.Computable ? string.Empty : "!")}{(e.InitialEstimate ? "~" : string.Empty)}"))
        + (ConfigError is null ? string.Empty : " config_error=1");
}

/// <summary>Risk threshold and final-score weights; the defaults are the production values.</summary>
public sealed record CandidateCardConfig(double RiskThreshold, double ValueWeight, double ReliabilityWeight, double CostWeight, double OwnerEffortWeight, int ReliabilityWindow = CandidateCardConfig.DefaultReliabilityWindow)
{
    public static readonly CandidateCardConfig Default = new(70, 0.6, 0.4, -0.2, -0.1);

    /// <summary>Shipped default: reliability looks at the most recent N outcomes of a category (older ones age out). The owner sets it with <c>reliability_window</c>.</summary>
    public const int DefaultReliabilityWindow = 100;

    public const int MaxReliabilityWindow = 100_000;

    /// <summary>Largest accepted weight magnitude: beyond it the final score could overflow to a non-finite number.</summary>
    public const double MaxWeight = 10;

    public bool IsValid =>
        double.IsFinite(RiskThreshold) && RiskThreshold is >= 0 and <= 100
        && double.IsFinite(ValueWeight) && ValueWeight is > 0 and <= MaxWeight && double.IsFinite(ReliabilityWeight) && ReliabilityWeight is > 0 and <= MaxWeight
        && double.IsFinite(CostWeight) && CostWeight is <= 0 and >= -MaxWeight && double.IsFinite(OwnerEffortWeight) && OwnerEffortWeight is <= 0 and >= -MaxWeight
        && ReliabilityWindow is >= 1 and <= MaxReliabilityWindow;
}

/// <summary>The outcome of reading the config: either a valid config or a fail-closed error (the card then is never ready).</summary>
public sealed record CandidateCardConfigResult(CandidateCardConfig Config, string? Error);

/// <summary>
/// Reads <c>candidate-card.json</c> from the data directory (<c>risk_threshold</c>, <c>weights.value|reliability|cost|owner_effort</c>; any missing key
/// keeps its default). No file = production defaults; a file that is unreadable, not JSON, oversized or out of range = fail closed.
/// </summary>
public class CandidateCardConfigSource(AssistantDataPaths? paths = null)
{
    public const string FileName = "candidate-card.json";
    private const int MaxBytes = 4096;

    public virtual CandidateCardConfigResult Resolve()
    {
        if (paths is null)
        {
            return new(CandidateCardConfig.Default, null);
        }

        var path = Path.Combine(paths.RootDirectory, FileName);
        try
        {
            if (!File.Exists(path))
            {
                return new(CandidateCardConfig.Default, null);
            }

            if (new FileInfo(path).Length > MaxBytes)
            {
                return Closed();
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var d = CandidateCardConfig.Default;
            var root = doc.RootElement;
            var weights = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("weights", out var w) ? w : default;
            if (root.ValueKind != JsonValueKind.Object || (weights.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined)))
            {
                return Closed();
            }

            var config = new CandidateCardConfig(
                Number(root, "risk_threshold", d.RiskThreshold),
                Number(weights, "value", d.ValueWeight),
                Number(weights, "reliability", d.ReliabilityWeight),
                Number(weights, "cost", d.CostWeight),
                Number(weights, "owner_effort", d.OwnerEffortWeight),
                WindowOf(Number(root, "reliability_window", d.ReliabilityWindow)));
            return config.IsValid ? new(config, null) : Closed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return Closed();
        }

        static CandidateCardConfigResult Closed() => new(CandidateCardConfig.Default, "config_unreadable");
    }

    // A whole number in range; anything else becomes 0, which the config rejects (fail closed) instead of an unchecked cast.
    private static int WindowOf(double value) =>
        value == Math.Floor(value) && value is >= 1 and <= CandidateCardConfig.MaxReliabilityWindow ? (int)value : 0;

    // A missing key keeps the default; a present key of the wrong type throws InvalidOperationException (fail closed).
    private static double Number(JsonElement parent, string name, double fallback) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var v) ? v.GetDouble() : fallback;
}

/// <summary>Pure, deterministic card evaluation (no clock, no model): extends the 0..100 opportunity score, does not replace it.</summary>
public static class CandidateCardEvaluator
{
    public const int MaxRisk = 100;

    public static CandidateCard Evaluate(
        CardEstimate? value, OutcomeHistory? history, string capabilityType, CardEstimate? dataRisk, CardEstimate? opsRisk, CardEstimate? cost, CardEstimate? ownerEffort,
        CandidateCardConfigResult config)
    {
        var failed = config.Error is not null;
        var evaluations = new List<CandidateEvaluation>
        {
            Of(CardDimensions.Value, value, worst: 0),
            Reliability(history, capabilityType),
            Of(CardDimensions.DataRisk, dataRisk, worst: MaxRisk),
            Of(CardDimensions.OpsRisk, opsRisk, worst: MaxRisk),
            Of(CardDimensions.Cost, cost, worst: 100),
            Of(CardDimensions.OwnerEffort, ownerEffort, worst: 100),
        };
        var c = config.Config;
        var byName = evaluations.ToDictionary(e => e.Name, e => (double)e.Score);
        var raw = c.ValueWeight * byName[CardDimensions.Value] + c.ReliabilityWeight * byName[CardDimensions.Reliability]
            + c.CostWeight * byName[CardDimensions.Cost] + c.OwnerEffortWeight * byName[CardDimensions.OwnerEffort];
        var scaled = raw / (c.ValueWeight + c.ReliabilityWeight);
        var finite = double.IsFinite(scaled);
        var final = finite ? Math.Round(Math.Clamp(scaled, 0, 100), 2, MidpointRounding.AwayFromZero) : 0;

        var reasons = new List<string>();
        if (failed)
        {
            reasons.Add("config_unreadable");
        }

        if (!finite)
        {
            reasons.Add("score_not_finite");
        }

        foreach (var name in new[] { CardDimensions.DataRisk, CardDimensions.OpsRisk })
        {
            var e = evaluations.First(x => x.Name == name);
            if (!e.Computable)
            {
                reasons.Add(name + "_not_computable");
            }
            else if (e.Score >= c.RiskThreshold)
            {
                reasons.Add(name + "_high");
            }
        }

        return new CandidateCard(evaluations, final, reasons.Count == 0, reasons, config.Error);
    }

    private static CandidateEvaluation Of(string name, CardEstimate? estimate, int worst) =>
        estimate is { Source: { } source } && !string.IsNullOrWhiteSpace(source) && estimate.Score is >= 0 and <= 100
            ? new CandidateEvaluation(name, estimate.Score, source, true, false)
            : new CandidateEvaluation(name, worst, "none", false, false);

    private static CandidateEvaluation Reliability(OutcomeHistory? history, string capabilityType)
    {
        if (history is null)
        {
            return new CandidateEvaluation(CardDimensions.Reliability, 0, "none", false, false);
        }

        if (history.Total <= 0)
        {
            return new CandidateEvaluation(CardDimensions.Reliability, 50, $"initial estimate: no outcome history for '{capabilityType}'", true, true);
        }

        var score = (int)Math.Round(100.0 * history.Successes / history.Total, MidpointRounding.AwayFromZero);
        return new CandidateEvaluation(CardDimensions.Reliability, score, $"audit outcomes for '{capabilityType}': {history.Successes}/{history.Total} succeeded", true, false);
    }

    /// <summary>data_risk from taint, capability class and destination; null when the profile is missing or a value is unknown.</summary>
    public static CardEstimate? DataRisk(CandidateRiskProfile? p)
    {
        if (p is null || !Taint.TryGetValue(p.Taint, out var t) || !Class.TryGetValue(p.CapabilityClass, out var c) || !Destination.TryGetValue(p.Destination, out var d))
        {
            return null;
        }

        return new(Math.Min(100, t + c.Data + d), $"profile: taint={p.Taint}, class={p.CapabilityClass}, destination={p.Destination}");
    }

    /// <summary>ops_risk from capability class, reversibility and touched scope; null when the profile is missing or a value is unknown.</summary>
    public static CardEstimate? OpsRisk(CandidateRiskProfile? p)
    {
        if (p is null || !Class.TryGetValue(p.CapabilityClass, out var c) || !Scope.TryGetValue(p.Scope, out var s))
        {
            return null;
        }

        return new(Math.Min(100, c.Ops + (p.Reversible ? 0 : 25) + s), $"profile: class={p.CapabilityClass}, reversible={(p.Reversible ? "yes" : "no")}, scope={p.Scope}");
    }

    /// <summary>owner_effort: 25 points per step that needs an approval, capped at 100; null without a profile or with a negative count.</summary>
    public static CardEstimate? OwnerEffort(CandidateRiskProfile? p) =>
        p is null || p.ApprovalSteps < 0 ? null : new(Math.Min(100, p.ApprovalSteps * 25), $"profile: approval_steps={p.ApprovalSteps}");

    private static readonly Dictionary<string, int> Taint = new(StringComparer.Ordinal) { ["none"] = 0, ["owner"] = 35, ["secret"] = 80 };
    private static readonly Dictionary<string, (int Data, int Ops)> Class = new(StringComparer.Ordinal) { ["read"] = (0, 5), ["write"] = (10, 30), ["exec"] = (20, 50) };
    private static readonly Dictionary<string, int> Destination = new(StringComparer.Ordinal) { ["local"] = 0, ["external"] = 20 };
    private static readonly Dictionary<string, int> Scope = new(StringComparer.Ordinal) { ["none"] = 0, ["worktree"] = 10, ["data_dir"] = 25, ["system"] = 40 };
}
