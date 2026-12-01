using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Budget;

/// <summary>
/// OBS1b: the owner-set usage caps. A null cap is not set, and neither is a cap of 0 (the same in the pre-check, <see cref="UsageGuard.OverCap"/> and the alert). Money is integer cents. The per-day EUR cap is the existing
/// <see cref="BudgetLimits.PerDayCents"/>; these are the per-mission EUR and token caps and the per-day token cap.
/// </summary>
public sealed record UsageCaps(long? MissionCents, long? MissionTokens, long? DayTokens);

/// <summary>
/// COORD10: the owner-set coordinator limits. A null cent limit means no limit (measure only); there is no automatic default cap.
/// <see cref="ExplorePercent"/> is the share of the budget reserved for exploration (0..100); <see cref="MergeRequiresOwner"/> keeps the merge in main behind the owner.
/// </summary>
public sealed record CoordinatorLimits(long? RunCents, long? NodeCents, long? DayCents, int ExplorePercent, bool MergeRequiresOwner)
{
    public static readonly CoordinatorLimits Default = new(null, null, null, 10, false);
}

/// <summary>COORD10: the result of reading the coordinator limits. <c>Readable == false</c> means <c>Limits</c> is null and the coordinator assigns nothing (fail closed).</summary>
public sealed record CoordinatorLimitsRead(CoordinatorLimits? Limits, bool Readable);

/// <summary>One 80% alert, raised once per mission/day and metric: numbers and ids only.</summary>
public sealed record UsageAlert(string Scope, string Subject, string Metric, long Used, long Cap, DateTimeOffset At);

/// <summary>One model's booked use over a date range: ids and numbers only, never prompt or answer text. <see cref="Source"/> is the model id.</summary>
public sealed record ModelUsage(string Source, long Calls, long TokensIn, long TokensOut, long Cents);

/// <summary>The mission or experiment a paid call belongs to, carried across awaits so the budget can account for it without every caller passing it.</summary>
public static class UsageScope
{
    private static readonly AsyncLocal<string?> Slot = new();

    public static string? Current => Slot.Value;

    public static IDisposable Enter(string subjectId)
    {
        var previous = Slot.Value;
        Slot.Value = subjectId;
        return new Restore(previous);
    }

    private sealed class Restore(string? previous) : IDisposable
    {
        public void Dispose() => Slot.Value = previous;
    }
}

/// <summary>
/// OBS1b: enforces owner-set token and EUR caps per mission and per day across model AND executor calls. The pre-check
/// (<see cref="Check"/>) compares what was already used plus the estimate with each cap; the post-record (<see cref="Record"/>) books
/// the actual use and raises ONE alert when a metric first reaches 80% of its cap (deduplicated per mission/day and metric).
/// <see cref="OverCap"/> tells the mission engine that a cap is exceeded mid-step, so the mission is paused and the owner is asked
/// through the existing approvals. There is no built-in cap: with none set, a mission spend asks the owner (<c>usage_unset</c>).
/// Nothing stored or audited carries text, only ids and numbers.
/// </summary>
public sealed class UsageGuard
{
    public const string AlertEventType = "rz.assistant.budget_usage_alert";
    public const int AlertPercent = 80;

    /// <summary>The largest token cap the owner can set (a sanity bound that also keeps every cap arithmetic far from overflow).</summary>
    public const long MaxTokenCap = 1_000_000_000_000L;

    /// <summary>The longest model id a cap can name: <see cref="Record"/> keeps at most this many characters of the source.</summary>
    public const int MaxModelIdLength = 60;

    private const string Actor = "assistant";

    private readonly string _connectionString;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly AssistantEventBus? _bus;
    private readonly Lock _gate = new();

    public UsageGuard(AssistantDataPaths paths, AuditLedger audit, TimeProvider time, AssistantEventBus? bus = null)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _audit = audit;
        _time = time;
        _bus = bus;
        EnsureSchema();
    }

    /// <summary>OBS1 review fix: the coarse prompt size every pre-check uses, one token per four characters (never below one).</summary>
    public static long EstimateTokens(long characters) => Math.Max(1, characters / 4);

    public UsageCaps GetCaps()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT mission_cents, mission_tokens, day_tokens FROM budget_usage_caps WHERE id = 1";
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new UsageCaps(reader.IsDBNull(0) ? null : reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2))
            : new UsageCaps(null, null, null);
    }

    /// <summary>Replaces the caps. Owner only (anything else is refused and audited); a negative cap is rejected.</summary>
    public void SetCaps(UsageCaps caps, ActionOrigin origin, string correlationId)
    {
        if (!ChatTurnOrigin.IsOwner(origin))
        {
            _audit.Write(actor: AssistantService.ActorLabelFor(origin), action: "budget.usage_caps", outcome: "deny", reason: "origine non proprietario", detail: $"correlation={correlationId}");
            throw new BudgetForbiddenException("Solo il titolare può impostare i tetti di utilizzo.");
        }

        if (caps.MissionCents is < 0 || caps.MissionTokens is < 0 || caps.DayTokens is < 0)
        {
            throw new BudgetValidationException("I tetti di utilizzo non possono essere negativi.");
        }

        if (caps.MissionTokens > MaxTokenCap || caps.DayTokens > MaxTokenCap || caps.MissionCents > BudgetMoney.MaxCents)
        {
            throw new BudgetValidationException("Un tetto di utilizzo supera il massimo consentito.");
        }

        lock (_gate)
        {
            using var connection = Open();
            // The allow audit sits inside the store transaction: when it fails the transaction is disposed uncommitted and nothing was stored.
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO budget_usage_caps (id, mission_cents, mission_tokens, day_tokens) VALUES (1, $mc, $mt, $dt)
                ON CONFLICT(id) DO UPDATE SET mission_cents = $mc, mission_tokens = $mt, day_tokens = $dt
                """;
            command.Parameters.AddWithValue("$mc", (object?)caps.MissionCents ?? DBNull.Value);
            command.Parameters.AddWithValue("$mt", (object?)caps.MissionTokens ?? DBNull.Value);
            command.Parameters.AddWithValue("$dt", (object?)caps.DayTokens ?? DBNull.Value);
            command.ExecuteNonQuery();
            _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: "budget.usage_caps",
                outcome: "allow",
                detail: $"correlation={correlationId} mission_cents={Show(caps.MissionCents)} mission_tokens={Show(caps.MissionTokens)} day_tokens={Show(caps.DayTokens)}");
            transaction.Commit();
        }
    }

    /// <summary>
    /// COORD10: the owner's coordinator limits. No row is <see cref="CoordinatorLimits.Default"/> (readable). A row with a wrong storage type, a negative or
    /// too large cent value, an explore percent outside 0..100 or a merge flag that is not 0/1, and any read exception, is unreadable (never unlimited): the coordinator then assigns nothing.
    /// </summary>
    public CoordinatorLimitsRead GetCoordinatorLimits()
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT typeof(run_cents), run_cents, typeof(node_cents), node_cents, typeof(day_cents), day_cents,
                       typeof(explore_pct), explore_pct, typeof(merge_requires_owner), merge_requires_owner
                FROM budget_coord_limits WHERE id = 1
                """;
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return new CoordinatorLimitsRead(CoordinatorLimits.Default, true);
            }

            if (!TryReadCents(reader, 0, out var run) || !TryReadCents(reader, 2, out var node) || !TryReadCents(reader, 4, out var day)
                || !TryReadInteger(reader, 6, 0, 100, out var explore) || !TryReadInteger(reader, 8, 0, 1, out var merge))
            {
                return new CoordinatorLimitsRead(null, false);
            }

            return new CoordinatorLimitsRead(new CoordinatorLimits(run, node, day, (int)explore, merge == 1), true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new CoordinatorLimitsRead(null, false);
        }
    }

    /// <summary>COORD10: replaces the coordinator limits. Owner only (anything else is refused and audited); a negative or too large cent value, or an explore percent outside 0..100, is rejected. A null cent limit means no limit.</summary>
    public void SetCoordinatorLimits(CoordinatorLimits limits, ActionOrigin origin, string correlationId)
    {
        if (!ChatTurnOrigin.IsOwner(origin))
        {
            _audit.Write(actor: AssistantService.ActorLabelFor(origin), action: "budget.coordinator_limits", outcome: "deny", reason: "origine non proprietario", detail: $"correlation={correlationId}");
            throw new BudgetForbiddenException("Solo il titolare può impostare i limiti del coordinatore.");
        }

        if (limits.RunCents is < 0 || limits.NodeCents is < 0 || limits.DayCents is < 0 || limits.ExplorePercent is < 0 or > 100)
        {
            throw new BudgetValidationException("I limiti del coordinatore non possono essere negativi e la quota di esplorazione va da 0 a 100.");
        }

        if (limits.RunCents > BudgetMoney.MaxCents || limits.NodeCents > BudgetMoney.MaxCents || limits.DayCents > BudgetMoney.MaxCents)
        {
            throw new BudgetValidationException("Un limite del coordinatore supera il massimo consentito.");
        }

        lock (_gate)
        {
            using var connection = Open();
            // The allow audit sits inside the store transaction: when it fails the transaction is disposed uncommitted and nothing was stored.
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO budget_coord_limits (id, run_cents, node_cents, day_cents, explore_pct, merge_requires_owner) VALUES (1, $run, $node, $day, $explore, $merge)
                ON CONFLICT(id) DO UPDATE SET run_cents = $run, node_cents = $node, day_cents = $day, explore_pct = $explore, merge_requires_owner = $merge
                """;
            command.Parameters.AddWithValue("$run", (object?)limits.RunCents ?? DBNull.Value);
            command.Parameters.AddWithValue("$node", (object?)limits.NodeCents ?? DBNull.Value);
            command.Parameters.AddWithValue("$day", (object?)limits.DayCents ?? DBNull.Value);
            command.Parameters.AddWithValue("$explore", limits.ExplorePercent);
            command.Parameters.AddWithValue("$merge", limits.MergeRequiresOwner ? 1 : 0);
            command.ExecuteNonQuery();
            _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: "budget.coordinator_limits",
                outcome: "allow",
                detail: $"correlation={correlationId} run_cents={Show(limits.RunCents)} node_cents={Show(limits.NodeCents)} day_cents={Show(limits.DayCents)} explore_pct={limits.ExplorePercent.ToString(CultureInfo.InvariantCulture)} merge_requires_owner={(limits.MergeRequiresOwner ? "true" : "false")}");
            transaction.Commit();
        }
    }

    /// <summary>A stored cent limit: SQL NULL (no limit) or an integer in 0..<see cref="BudgetMoney.MaxCents"/>; anything else is corrupt. Columns: typeof() at <paramref name="typeOrdinal"/>, value right after.</summary>
    private static bool TryReadCents(SqliteDataReader reader, int typeOrdinal, out long? cents)
    {
        cents = null;
        var type = reader.GetString(typeOrdinal);
        if (type == "null")
        {
            return true;
        }

        if (type != "integer")
        {
            return false;
        }

        var value = reader.GetInt64(typeOrdinal + 1);
        if (value is < 0 or > BudgetMoney.MaxCents)
        {
            return false;
        }

        cents = value;
        return true;
    }

    /// <summary>A stored NOT NULL integer within <paramref name="min"/>..<paramref name="max"/>; any other storage type or value is corrupt.</summary>
    private static bool TryReadInteger(SqliteDataReader reader, int typeOrdinal, long min, long max, out long value)
    {
        value = 0;
        if (reader.GetString(typeOrdinal) != "integer")
        {
            return false;
        }

        value = reader.GetInt64(typeOrdinal + 1);
        return value >= min && value <= max;
    }

    /// <summary>SERVIZI1B: the owner's daily EUR cap per model id (cents), ordered by model id (ordinal). A removed cap is absent.</summary>
    public IReadOnlyDictionary<string, long> GetModelCaps()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT model_id, day_cents FROM budget_model_caps";
        var caps = new SortedDictionary<string, long>(StringComparer.Ordinal);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            caps[reader.GetString(0)] = reader.GetInt64(1);
        }

        return caps;
    }

    /// <summary>
    /// SERVIZI1B: sets (or, with null or 0, removes) the daily EUR cap of one model. Owner only, refused and audited like
    /// <see cref="SetCaps"/>. The id is at most 60 characters (what <see cref="Record"/> keeps as the source) with no whitespace or control characters.
    /// </summary>
    public void SetModelCap(string modelId, long? dayCents, ActionOrigin origin, string correlationId)
    {
        if (!ChatTurnOrigin.IsOwner(origin))
        {
            _audit.Write(actor: AssistantService.ActorLabelFor(origin), action: "budget.model_cap", outcome: "deny", reason: "origine non proprietario", detail: $"correlation={correlationId}");
            throw new BudgetForbiddenException("Solo il titolare può impostare i tetti per modello.");
        }

        if (string.IsNullOrEmpty(modelId) || modelId.Length > MaxModelIdLength || modelId.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new BudgetValidationException($"Il modello deve avere da 1 a {MaxModelIdLength} caratteri, senza spazi né caratteri di controllo.");
        }

        if (dayCents is < 0 || dayCents > BudgetMoney.MaxCents)
        {
            throw new BudgetValidationException("Il tetto giornaliero del modello non può essere negativo né superare il massimo consentito.");
        }

        lock (_gate)
        {
            using var connection = Open();
            // The allow audit sits inside the store transaction: when it fails the transaction is disposed uncommitted and nothing was stored.
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            if (dayCents is > 0)
            {
                command.CommandText = "INSERT INTO budget_model_caps (model_id, day_cents) VALUES ($id, $cents) ON CONFLICT(model_id) DO UPDATE SET day_cents = $cents";
            }
            else
            {
                command.CommandText = "DELETE FROM budget_model_caps WHERE model_id = $id";
            }

            command.Parameters.AddWithValue("$id", modelId);
            command.Parameters.AddWithValue("$cents", dayCents ?? 0);
            command.ExecuteNonQuery();
            _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: "budget.model_cap",
                outcome: "allow",
                detail: $"correlation={correlationId} model={modelId} day_cents={Show(dayCents is > 0 ? dayCents : null)}");
            transaction.Commit();
        }
    }

    /// <summary>SERVIZI1B: what <see cref="Record"/> booked today for this model (its source).</summary>
    public long ModelDayCents(string modelId, DateOnly day)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(cents), 0) FROM budget_usage WHERE source = $source AND day = $day";
        command.Parameters.AddWithValue("$source", ModelKey(modelId));
        command.Parameters.AddWithValue("$day", Iso(day));
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>
    /// The pre-check of a spend: null when it fits every cap, else an approval request. Inside a mission with no mission cap set at
    /// all, a spend asks (<paramref name="askWhenUnset"/>: the owner's mode is within-limit) because the assistant has no number of its own.
    /// </summary>
    public SpendEvaluation? Check(long cents, long estimateTokens, DateOnly day, string? missionId, bool askWhenUnset, string? modelId = null)
    {
        var stored = GetCaps();
        var caps = new UsageCaps(Positive(stored.MissionCents), Positive(stored.MissionTokens), Positive(stored.DayTokens)); // 0 = not set
        if (missionId is not null)
        {
            if (caps.MissionCents is null && caps.MissionTokens is null)
            {
                if (askWhenUnset)
                {
                    return Ask("Il titolare non ha impostato un tetto di spesa per le missioni.", cents, "usage_unset");
                }
            }
            else
            {
                var (tokens, spent) = MissionUsed(missionId);
                if (caps.MissionCents is { } missionCents && spent + cents > missionCents)
                {
                    return Ask($"Con {BudgetMoney.Format(spent)} già spesi, {BudgetMoney.Format(cents)} superano il tetto della missione di {BudgetMoney.Format(missionCents)}.", cents, "usage_mission_eur");
                }

                if (caps.MissionTokens is { } missionTokens && tokens + estimateTokens > missionTokens)
                {
                    return Ask($"Con {tokens} token già usati, la stima supera il tetto della missione di {missionTokens} token.", cents, "usage_mission_tokens");
                }
            }
        }

        if (caps.DayTokens is { } dayTokens && DayUsed(day).Tokens + estimateTokens > dayTokens)
        {
            return Ask($"Con {DayUsed(day).Tokens} token già usati oggi, la stima supera il tetto giornaliero di {dayTokens} token.", cents, "usage_day_tokens");
        }

        if (modelId is not null && ModelCap(ModelKey(modelId)) is { } modelCap)
        {
            var modelSpent = ModelDayCents(modelId, day);
            if (modelSpent + cents > modelCap)
            {
                return Ask($"Con {BudgetMoney.Format(modelSpent)} già spesi oggi con questo modello, {BudgetMoney.Format(cents)} superano il suo tetto giornaliero di {BudgetMoney.Format(modelCap)}.", cents, "usage_model_day_eur");
            }
        }

        return null;
    }

    /// <summary>
    /// Books the actual use of one paid call (model or executor) and raises the 80% alert for each metric that just crossed it.
    /// <paramref name="dayCents"/>/<paramref name="dayCapCents"/> are the day's EUR spend and the owner's per-day limit (0 or less = no cap).
    /// </summary>
    public void Record(string source, long inputTokens, long outputTokens, long cents, DateOnly day, string? missionId, long dayCents, long dayCapCents)
    {
        var caps = GetCaps();
        lock (_gate)
        {
            using (var connection = Open())
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    INSERT INTO budget_usage (day, mission_id, source, tokens_in, tokens_out, cents, created_at)
                    VALUES ($day, $mission, $source, $in, $out, $cents, $created)
                    """;
                command.Parameters.AddWithValue("$day", Iso(day));
                command.Parameters.AddWithValue("$mission", (object?)missionId ?? DBNull.Value);
                command.Parameters.AddWithValue("$source", source.Length > 60 ? source[..60] : source);
                command.Parameters.AddWithValue("$in", Math.Max(0, inputTokens));
                command.Parameters.AddWithValue("$out", Math.Max(0, outputTokens));
                command.Parameters.AddWithValue("$cents", Math.Max(0, cents));
                command.Parameters.AddWithValue("$created", _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }

            if (missionId is not null)
            {
                var (tokens, spent) = MissionUsed(missionId);
                Alert("mission", missionId, "mission_eur", spent, caps.MissionCents);
                Alert("mission", missionId, "mission_tokens", tokens, caps.MissionTokens);
            }

            Alert("day", Iso(day), "day_tokens", DayUsed(day).Tokens, caps.DayTokens);
            Alert("day", Iso(day), "day_eur", dayCents, dayCapCents > 0 ? dayCapCents : null);
        }
    }

    /// <summary>
    /// OBS1 follow-up: books the tokens of a call that costs nothing per use (a local model, a subscription executor) against the mission in scope and the day, so the
    /// owner's token caps and alerts see all the work, not only the paid calls. No EUR is booked.
    /// </summary>
    public void RecordTokens(string source, long inputTokens, long outputTokens)
    {
        if (inputTokens <= 0 && outputTokens <= 0)
        {
            return;
        }

        Record(source, inputTokens, outputTokens, 0, Today(), UsageScope.Current, 0, 0);
    }

    /// <summary>The metric of the first cap the mission (or today) has EXCEEDED, else null. A cap of 0 is "not set" and never counts.</summary>
    public string? OverCap(string missionId)
    {
        var caps = GetCaps();
        var (tokens, spent) = MissionUsed(missionId);
        if (caps.MissionCents is > 0 and { } missionCents && spent > missionCents)
        {
            return "mission_eur";
        }

        if (caps.MissionTokens is > 0 and { } missionTokens && tokens > missionTokens)
        {
            return "mission_tokens";
        }

        return caps.DayTokens is > 0 and { } dayTokens && DayUsed(Today()).Tokens > dayTokens ? "day_tokens" : null;
    }

    /// <summary>
    /// The booked use per model (<c>source</c>) between <paramref name="from"/> and <paramref name="to"/>, both days inclusive: calls, tokens and cents,
    /// the most expensive first, then by source. Local and subscription calls book 0 cents and still appear. Empty when nothing is booked.
    /// </summary>
    public IReadOnlyList<ModelUsage> ByModel(DateOnly from, DateOnly to)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT source, COUNT(*), COALESCE(SUM(tokens_in), 0), COALESCE(SUM(tokens_out), 0), COALESCE(SUM(cents), 0)
            FROM budget_usage
            WHERE day >= $from AND day <= $to
            GROUP BY source
            ORDER BY SUM(cents) DESC, source ASC
            """;
        command.Parameters.AddWithValue("$from", Iso(from));
        command.Parameters.AddWithValue("$to", Iso(to));
        var rows = new List<ModelUsage>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new ModelUsage(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)));
        }

        return rows;
    }

    /// <summary>The latest alerts, newest first.</summary>
    public IReadOnlyList<UsageAlert> Alerts(int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT scope, subject, metric, used, cap, created_at FROM budget_usage_alerts ORDER BY rowid DESC LIMIT $limit";
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));
        var alerts = new List<UsageAlert>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            alerts.Add(new UsageAlert(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }

        return alerts;
    }

    private void Alert(string scope, string subject, string metric, long used, long? cap)
    {
        if (cap is not > 0 || (decimal)used * 100m < (decimal)cap.Value * AlertPercent)
        {
            return;
        }

        var percent = (int)Math.Min(int.MaxValue, (decimal)used * 100m / cap.Value);
        try
        {
            // The row and its audit are one unit (BUDGETALERT1): the audit is written before the commit, so a failing audit stores no row and
            // the next call retries; the live event is published only after the commit.
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT OR IGNORE INTO budget_usage_alerts (alert_key, scope, subject, metric, used, cap, created_at)
                    VALUES ($key, $scope, $subject, $metric, $used, $cap, $created)
                    """;
                command.Parameters.AddWithValue("$key", $"{scope}|{subject}|{metric}");
                command.Parameters.AddWithValue("$scope", scope);
                command.Parameters.AddWithValue("$subject", subject);
                command.Parameters.AddWithValue("$metric", metric);
                command.Parameters.AddWithValue("$used", used);
                command.Parameters.AddWithValue("$cap", cap.Value);
                command.Parameters.AddWithValue("$created", _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
                if (command.ExecuteNonQuery() == 0)
                {
                    return; // already alerted for this mission/day and metric
                }
            }

            _audit.Write(actor: Actor, action: "budget.usage_alert", outcome: "warn", reason: $"{metric} al {percent}%", detail: $"scope={scope} subject={subject} metric={metric} used={used} cap={cap.Value}");
            transaction.Commit();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The booking already happened: a failing alert (audit, store) must not fail the caller, and the next call retries.
            // Residual (BUDGETALERT1): the audit ledger appends its line BEFORE it writes the tail checkpoint, so a checkpoint failure throws
            // after the line is on disk; the row is then rolled back and the retry writes a second usage_alert line. A duplicate audit line
            // is accepted over a lost alert; the ledger API cannot tell "appended" from "not appended" at this call site.
            AuditAlertFailure($"{scope}|{subject}|{metric}", ex.GetType().Name);
            return;
        }

        try
        {
            _bus?.Publish(_bus.BuildEnvelope(
                AlertEventType,
                $"budget/{scope}/{subject}",
                new { scope, subject, metric, used, cap = cap.Value, percent },
                ActorType.Ai,
                Actor,
                EventVisibility.Owner,
                EventRisk.Medium,
                subject));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The alert is stored and audited; a failing live event is only a missed notification.
        }
    }

    /// <summary>The cause last audited per alert key: a failing alert is retried on every call, so it writes one error record per key and cause, not one per call.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _alertFailures = new(StringComparer.Ordinal);

    private const int MaxTrackedAlertFailures = 1024;

    /// <summary>Best-effort audit of a failed alert (exception type only, never its message); a failing audit write here is swallowed.</summary>
    private void AuditAlertFailure(string key, string cause)
    {
        try
        {
            if (_alertFailures.Count >= MaxTrackedAlertFailures)
            {
                _alertFailures.Clear(); // bounded memory: at worst one repeated record after the reset
            }

            if (_alertFailures.TryGetValue(key, out var previous) && previous == cause)
            {
                return;
            }

            _audit.Write(actor: Actor, action: "budget.usage_alert_error", outcome: "error", reason: "alert_failed", detail: $"key={key} cause={cause}");
            _alertFailures[key] = cause; // only after the write: a failed first write must not silence the next report of the same cause
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nothing left to report to: the booking is safe and the next call retries the alert.
        }
    }

    private (long Tokens, long Cents) MissionUsed(string missionId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(tokens_in + tokens_out), 0), COALESCE(SUM(cents), 0) FROM budget_usage WHERE mission_id = $key";
        return ReadSum(command, missionId);
    }

    private (long Tokens, long Cents) DayUsed(DateOnly day)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(tokens_in + tokens_out), 0), COALESCE(SUM(cents), 0) FROM budget_usage WHERE day = $key";
        return ReadSum(command, Iso(day));
    }

    private static (long Tokens, long Cents) ReadSum(SqliteCommand command, string key)
    {
        command.Parameters.AddWithValue("$key", key);
        using var reader = command.ExecuteReader();
        reader.Read();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>The key a model's spend is booked under (<see cref="Record"/> keeps 60 characters of the source): the cap check uses the same one, so a long id is never silently uncapped.</summary>
    private static string ModelKey(string modelId) => modelId.Length > MaxModelIdLength ? modelId[..MaxModelIdLength] : modelId;

    private long? ModelCap(string modelId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT day_cents FROM budget_model_caps WHERE model_id = $id";
        command.Parameters.AddWithValue("$id", modelId);
        return Positive(command.ExecuteScalar() is long cap ? cap : null); // 0 = not set
    }

    private DateOnly Today() => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    private static long? Positive(long? cap) => cap is > 0 ? cap : null;

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Show(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "unset";

    private static SpendEvaluation Ask(string reason, long cents, string limit) =>
        new(SpendDecision.RequiresApproval, reason + " Serve l'approvazione del titolare.", cents, limit);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS budget_usage_caps (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                mission_cents INTEGER,
                mission_tokens INTEGER,
                day_tokens INTEGER
            );
            CREATE TABLE IF NOT EXISTS budget_usage (
                day TEXT NOT NULL,
                mission_id TEXT,
                source TEXT NOT NULL,
                tokens_in INTEGER NOT NULL,
                tokens_out INTEGER NOT NULL,
                cents INTEGER NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_budget_usage_day ON budget_usage (day);
            CREATE INDEX IF NOT EXISTS ix_budget_usage_mission ON budget_usage (mission_id);
            CREATE TABLE IF NOT EXISTS budget_usage_alerts (
                alert_key TEXT PRIMARY KEY,
                scope TEXT NOT NULL,
                subject TEXT NOT NULL,
                metric TEXT NOT NULL,
                used INTEGER NOT NULL,
                cap INTEGER NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS budget_model_caps (
                model_id TEXT PRIMARY KEY,
                day_cents INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_budget_usage_source_day ON budget_usage (source, day);
            CREATE TABLE IF NOT EXISTS budget_coord_limits (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                run_cents INTEGER,
                node_cents INTEGER,
                day_cents INTEGER,
                explore_pct INTEGER NOT NULL,
                merge_requires_owner INTEGER NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
