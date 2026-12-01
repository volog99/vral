using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

public static class EscrowCodes
{
    public const string Allowed = "allowed";
    public const string LimitReached = "limit_reached";

    /// <summary>Open reservations alone hold the headroom: nothing is spent, so the caller waits (no pause, no card).</summary>
    public const string Waiting = "waiting";
    public const string SettingsUnreadable = "settings_unreadable";
}

/// <summary>Limit: run, node or day when a limit was reached; null otherwise.</summary>
public sealed record EscrowDecision(string Code, long ReservedCents, string? Limit);

/// <summary>
/// COORD11 (spec 4.7): optional coordinator limits enforced with escrow. A reservation is the node's slot cents plus the run's <c>reserved_cents</c>, written
/// in one <c>BEGIN IMMEDIATE</c> transaction together with the check that admits it, so concurrent assignments (any number of instances over the one database)
/// cannot overshoot. The slot keeps its state in <c>reserved_cents</c>: zero or more = an open reservation of that many cents; below zero = settled, and
/// <c>-(booked + 1)</c> says how much was booked, so a repeated settle (recovery after a crash) books nothing twice and answers the same cents.
/// Unreadable settings reserve nothing; every limit null reserves <c>estimate ?? 0</c> and never refuses (measure only).
/// </summary>
public sealed class CoordinatorEscrow
{
    public const string RunLimit = "run";
    public const string NodeLimit = "node";
    public const string DayLimit = "day";

    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(30);

    private readonly string _connectionString;
    private readonly UsageGuard _usage;
    private readonly TimeProvider _time;

    public CoordinatorEscrow(AssistantDataPaths paths, UsageGuard usage, TimeProvider time)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _usage = usage;
        _time = time;
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        CoordinatorCostLedger.EnsureSchema(connection); // the settle writes the cost row in its own transaction
    }

    /// <summary>
    /// Reserves the cents of one assignment. A reservation of the same node is replaced, never stacked. Every set limit is judged first. Spent money decides
    /// <c>limit_reached</c>: a limit whose settled spend leaves nothing (or less than the estimate) is reached. When only other open reservations hold the headroom
    /// (limit minus settled minus reserved is at or below zero, or too small, but the settled spend alone would fit) the answer is <c>waiting</c>: no pause, no card.
    /// Otherwise the reservation is the estimate, or the smallest headroom when none is known (worst case). Nothing is written unless it is allowed.
    /// </summary>
    public EscrowDecision TryReserve(string runId, string nodeId, long? estimateCents)
    {
        Validate(runId, nodeId, estimateCents);
        var read = _usage.GetCoordinatorLimits();
        if (!read.Readable || read.Limits is not { } limits)
        {
            return new EscrowDecision(EscrowCodes.SettingsUnreadable, 0, null);
        }

        return Write(connection =>
        {
            var run = ReadRun(connection, runId) ?? throw new ArgumentException("Unknown run.", nameof(runId));
            var own = Math.Max(0, ReadSlot(connection, nodeId));
            var headrooms = Headrooms(connection, limits, runId, nodeId, run, own);
            if (headrooms.FirstOrDefault(h => h.Settled <= 0 || estimateCents > h.Settled) is { Limit: not null } spent)
            {
                return new EscrowDecision(EscrowCodes.LimitReached, 0, spent.Limit);
            }

            if (headrooms.FirstOrDefault(h => h.Headroom <= 0 || estimateCents > h.Headroom) is { Limit: not null } held)
            {
                return new EscrowDecision(EscrowCodes.Waiting, 0, held.Limit);
            }

            var reservation = estimateCents ?? (headrooms.Count == 0 ? 0 : headrooms.Min(h => h.Headroom));
            Execute(
                connection,
                "UPDATE coord_run SET reserved_cents = reserved_cents - $own + $reservation WHERE id = $run",
                ("$own", own), ("$reservation", reservation), ("$run", runId));
            // The slot is claimed by the reconciler before it reserves; a bare reservation (no claim yet) gets a leased row of its own.
            Execute(
                connection,
                """
                INSERT INTO coord_slot (node_id, executor, ram_mb, reserved_cents, expires_at) VALUES ($node, 'coordinator', 0, $reservation, $expires)
                ON CONFLICT (node_id) DO UPDATE SET reserved_cents = $reservation
                """,
                ("$node", nodeId), ("$reservation", reservation), ("$expires", _time.GetUtcNow().Add(Lease).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
            return new EscrowDecision(EscrowCodes.Allowed, reservation, null);
        });
    }

    /// <summary>
    /// Per set limit: <c>Settled</c> is what the limit leaves after the money already spent, <c>Headroom</c> what it leaves after the other open reservations too.
    /// The node's own reservation is excluded (a reservation of the same node is replaced).
    /// </summary>
    private List<(string Limit, long Settled, long Headroom)> Headrooms(SqliteConnection connection, CoordinatorLimits limits, string runId, string nodeId, (long Spent, long Reserved) run, long own)
    {
        var headrooms = new List<(string Limit, long Settled, long Headroom)>();
        if (limits.RunCents is { } runLimit)
        {
            headrooms.Add((RunLimit, runLimit - run.Spent, runLimit - run.Spent - (run.Reserved - own)));
        }

        if (limits.NodeCents is { } nodeLimit)
        {
            var left = nodeLimit - Scalar(connection, "SELECT COALESCE(SUM(cents), 0) FROM coord_cost WHERE node_id = $node", ("$node", nodeId));
            headrooms.Add((NodeLimit, left, left));
        }

        if (limits.DayCents is { } dayLimit)
        {
            var booked = Scalar(connection, "SELECT COALESCE(SUM(cents), 0) FROM coord_cost WHERE day = $day", ("$day", DayText()));
            var others = Scalar(
                connection,
                """
                SELECT COALESCE(SUM(s.reserved_cents), 0) FROM coord_slot s
                JOIN coord_node n ON n.id = s.node_id JOIN coord_run r ON r.id = n.run_id
                WHERE s.reserved_cents > 0 AND s.node_id <> $node AND r.state NOT IN ($completed, $cancelled, $failed)
                """,
                ("$node", nodeId), ("$completed", RunStates.Completed), ("$cancelled", RunStates.Cancelled), ("$failed", RunStates.Failed));
            headrooms.Add((DayLimit, dayLimit - booked, dayLimit - booked - others));
        }

        return headrooms;
    }

    /// <summary>
    /// Ends the reservation of a step and books its spend: <c>reserved -= reservation; spent += actual</c>. An unknown spend (<paramref name="actualCents"/> null)
    /// books the whole reservation, never zero. A node with no slot row has no known reservation: under any set limit (or unreadable settings, which fail the call)
    /// an unknown spend books the smallest headroom (the worst case a reservation would have been); with every limit null it books <paramref name="measureOnlyEstimateCents"/> or zero.
    /// When <paramref name="cost"/> is given its <c>coord_cost</c> row (cents = the booked cents, day = today) is written in the same transaction (idem key: a repeat is ignored),
    /// so the day and node limits, which read the rows, never miss spend the run counter has. Returns the booked cents; a second call for the same step books nothing and answers the same cents.
    /// </summary>
    public long Settle(string runId, string nodeId, long? actualCents, long? measureOnlyEstimateCents = null, CoordinatorCostRow? cost = null)
    {
        Validate(runId, nodeId, actualCents);
        Validate(runId, nodeId, measureOnlyEstimateCents);
        if (cost is not null)
        {
            CoordinatorCostLedger.Validate(cost);
            if (cost.RunId != runId || cost.NodeId != nodeId)
            {
                throw new ArgumentException("The cost row belongs to another step.", nameof(cost));
            }
        }

        // A missing slot row is read before the transaction only to know whether any limit is set; the headroom itself is read inside it.
        CoordinatorLimits? limits = null;
        if (actualCents is null && !HasSlot(nodeId))
        {
            var read = _usage.GetCoordinatorLimits();
            limits = read.Readable && read.Limits is { } found ? found : throw new InvalidOperationException("Coordinator settings are unreadable.");
        }

        return Write(connection =>
        {
            var slot = ReadSlot(connection, nodeId);
            if (slot < 0)
            {
                return -slot - 1;
            }

            // The marker was deleted after this step was booked (a tick racing a cancel): the cost row of the same idem key says what was booked, and the run counters already hold it.
            if (slot == 0 && cost?.IdemKey is { } idem && !HasSlot(connection, nodeId) && BookedCents(connection, idem) is { } already)
            {
                MarkClosed(connection, nodeId, already);
                return already;
            }

            long booked;
            if (actualCents is { } actual)
            {
                booked = actual;
            }
            else if (slot > 0)
            {
                booked = slot;
            }
            else if (HasSlot(connection, nodeId))
            {
                booked = measureOnlyEstimateCents ?? 0; // a reservation of zero: no limit constrained it
            }
            else
            {
                // The slot row vanished since the pre-check (or settings could not be read then): fail closed, the caller keeps its reservation state.
                var set = limits ?? throw new InvalidOperationException("The slot of the step changed during the settle.");
                var headrooms = set.RunCents is null && set.NodeCents is null && set.DayCents is null
                    ? []
                    : Headrooms(connection, set, runId, nodeId, ReadRun(connection, runId) ?? throw new ArgumentException("Unknown run.", nameof(runId)), 0);
                booked = headrooms.Count == 0 ? measureOnlyEstimateCents ?? 0 : Math.Max(0, headrooms.Min(h => h.Headroom));
            }

            if (cost is not null)
            {
                CoordinatorCostLedger.Insert(connection, cost with { Cents = booked, Day = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime) });
            }

            Execute(
                connection,
                "UPDATE coord_run SET spent_cents = spent_cents + $booked, reserved_cents = MAX(0, reserved_cents - $reserved) WHERE id = $run",
                ("$booked", booked), ("$reserved", Math.Max(0, slot)), ("$run", runId));
            MarkClosed(connection, nodeId, booked);
            return booked;
        });
    }

    /// <summary>
    /// The owner cancelled a node whose step may be in flight. An open reservation (or a missing slot under a set limit) is settled as an unknown spend: the whole
    /// reservation is booked, with its cost row, and the slot stays as the settled marker so the step's late settle books nothing twice. Returns false when
    /// there is nothing to book (a measure-only step with no reservation: its own settle books the actual spend).
    /// </summary>
    public bool CloseForCancel(string runId, string nodeId, CoordinatorCostRow cost)
    {
        Validate(runId, nodeId, null);
        ArgumentNullException.ThrowIfNull(cost);
        long slot;
        bool present;
        using (var connection = SqliteConnectionFactory.Open(_connectionString))
        {
            slot = ReadSlot(connection, nodeId);
            present = HasSlot(connection, nodeId);
        }

        if (slot < 0)
        {
            return true;
        }

        // An open reservation is booked whatever the settings say: the slot row alone knows the cents, so unreadable settings cannot leave it open.
        if (slot > 0)
        {
            Settle(runId, nodeId, null, null, cost);
            return true;
        }

        if (present)
        {
            return false;
        }

        // Only a missing slot needs the settings: they say whether any limit made a reservation necessary.
        var read = _usage.GetCoordinatorLimits();
        if (!read.Readable || read.Limits is not { } limits)
        {
            throw new InvalidOperationException("Coordinator settings are unreadable.");
        }

        if (limits.RunCents is null && limits.NodeCents is null && limits.DayCents is null)
        {
            return false;
        }

        Settle(runId, nodeId, null, null, cost);
        return true;
    }

    /// <summary>
    /// COORD11B: books and gives back, in ONE transaction, the open reservation of a step whose settle failed on a run that is still live. It closes only when the slot row
    /// is exactly the one the sweep read (<paramref name="snapshotCents"/>, <paramref name="snapshotExpiresAt"/>), the node still has <paramref name="snapshotAttempt"/>,
    /// the run has not ended, and the slot was claimed before the <c>escrow_not_settled</c> notice (<paramref name="gapAt"/>): a claim made after the notice belongs to a
    /// later attempt (the node was sent back), whose reservation must stay. The row is deleted in the same transaction so a stale snapshot can never delete a newer row.
    /// Returns true when it booked and released; false (nothing written) otherwise.
    /// </summary>
    public bool CloseStrandedOnLiveRun(string runId, string nodeId, CoordinatorCostRow cost, long snapshotCents, string snapshotExpiresAt, int snapshotAttempt, DateTimeOffset gapAt)
    {
        Validate(runId, nodeId, null);
        ArgumentNullException.ThrowIfNull(cost);
        ArgumentNullException.ThrowIfNull(snapshotExpiresAt);
        CoordinatorCostLedger.Validate(cost);
        if (cost.RunId != runId || cost.NodeId != nodeId)
        {
            throw new ArgumentException("The cost row belongs to another step.", nameof(cost));
        }

        if (snapshotCents <= 0)
        {
            return false;
        }

        return Write(connection =>
        {
            using (var read = connection.CreateCommand())
            {
                read.CommandText = "SELECT reserved_cents, expires_at FROM coord_slot WHERE node_id = $node";
                read.Parameters.AddWithValue("$node", nodeId);
                using var reader = read.ExecuteReader();
                if (!reader.Read() || reader.GetInt64(0) != snapshotCents || reader.GetString(1) != snapshotExpiresAt)
                {
                    return false; // the slot changed since the sweep read it: it is someone else's now
                }
            }

            if (!DateTimeOffset.TryParse(snapshotExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expires) || expires - Lease >= gapAt)
            {
                return false; // claimed at or after the notice (or unreadable lease): a later attempt's reservation, never a stranded one
            }

            var state = Scalar(connection, "SELECT COUNT(*) FROM coord_run WHERE id = $run AND state NOT IN ($completed, $cancelled, $failed)", ("$run", runId), ("$completed", RunStates.Completed), ("$cancelled", RunStates.Cancelled), ("$failed", RunStates.Failed));
            if (state == 0 || Scalar(connection, "SELECT COUNT(*) FROM coord_node WHERE id = $node AND run_id = $run AND attempt = $attempt", ("$node", nodeId), ("$run", runId), ("$attempt", snapshotAttempt)) == 0)
            {
                return false; // a run that ended is booked by the ended-run close; a node on another attempt is not the one that failed
            }

            CoordinatorCostLedger.Insert(connection, cost with { Cents = snapshotCents, Day = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime) });
            Execute(
                connection,
                "UPDATE coord_run SET spent_cents = spent_cents + $booked, reserved_cents = MAX(0, reserved_cents - $booked) WHERE id = $run",
                ("$booked", snapshotCents), ("$run", runId));
            Execute(connection, "DELETE FROM coord_slot WHERE node_id = $node AND reserved_cents = $cents AND expires_at = $expires", ("$node", nodeId), ("$cents", snapshotCents), ("$expires", snapshotExpiresAt));
            return true;
        });
    }

    /// <summary>Gives back an open reservation without booking spend (the call never happened); a settled or missing one changes nothing.</summary>
    public void Release(string runId, string nodeId)
    {
        Validate(runId, nodeId, null);
        Write(connection =>
        {
            var slot = ReadSlot(connection, nodeId);
            if (slot >= 0 && Scalar(connection, "SELECT COUNT(*) FROM coord_slot WHERE node_id = $node", ("$node", nodeId)) > 0)
            {
                Execute(connection, "UPDATE coord_run SET reserved_cents = MAX(0, reserved_cents - $reserved) WHERE id = $run", ("$reserved", slot), ("$run", runId));
                MarkClosed(connection, nodeId, 0);
            }

            return 0;
        });
    }

    private static void Validate(string runId, string nodeId, long? cents)
    {
        if (!CoordinatorIds.IsRunId(runId))
        {
            throw new ArgumentException("Invalid run id.", nameof(runId));
        }

        if (!CoordinatorIds.IsNodeId(nodeId))
        {
            throw new ArgumentException("Invalid node id.", nameof(nodeId));
        }

        if (cents is < 0 or > BudgetMoney.MaxCents)
        {
            throw new ArgumentException("Cents out of range.", nameof(cents));
        }
    }

    private string DayText() => DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static long? BookedCents(SqliteConnection connection, string idemKey)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT cents FROM coord_cost WHERE idem_key = $idem";
        command.Parameters.AddWithValue("$idem", idemKey);
        return command.ExecuteScalar() is { } value and not DBNull ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : null;
    }

    private static long ReadSlot(SqliteConnection connection, string nodeId) =>
        Scalar(connection, "SELECT COALESCE(MAX(reserved_cents), 0) FROM coord_slot WHERE node_id = $node", ("$node", nodeId));

    private static bool HasSlot(SqliteConnection connection, string nodeId) =>
        Scalar(connection, "SELECT COUNT(*) FROM coord_slot WHERE node_id = $node", ("$node", nodeId)) > 0;

    private bool HasSlot(string nodeId)
    {
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        return HasSlot(connection, nodeId);
    }

    /// <summary>Closes the slot with the settled marker; a node with no slot row gets a closed one, so a repeated settle still books nothing twice.</summary>
    private void MarkClosed(SqliteConnection connection, string nodeId, long booked)
    {
        Execute(connection, "UPDATE coord_slot SET reserved_cents = $marker WHERE node_id = $node", ("$marker", -booked - 1), ("$node", nodeId));
        if (!HasSlot(connection, nodeId))
        {
            Execute(
                connection,
                "INSERT INTO coord_slot (node_id, executor, ram_mb, reserved_cents, expires_at) VALUES ($node, 'coordinator', 0, $marker, $expires)",
                ("$node", nodeId), ("$marker", -booked - 1), ("$expires", _time.GetUtcNow().Add(Lease).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
        }
    }

    private static (long Spent, long Reserved)? ReadRun(SqliteConnection connection, string runId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT spent_cents, reserved_cents FROM coord_run WHERE id = $run";
        command.Parameters.AddWithValue("$run", runId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetInt64(0), reader.GetInt64(1)) : null;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every statement is a literal written in this file; values are parameters.")]
    private static long Scalar(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every statement is a literal written in this file; values are parameters.")]
    private static void Execute(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    /// <summary>One <c>BEGIN IMMEDIATE</c> unit: check and write together; any exception rolls everything back.</summary>
    private T Write<T>(Func<SqliteConnection, T> body)
    {
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        Execute(connection, "BEGIN IMMEDIATE");
        try
        {
            var result = body(connection);
            Execute(connection, "COMMIT");
            return result;
        }
        catch
        {
            try
            {
                Execute(connection, "ROLLBACK");
            }
            catch (SqliteException)
            {
                // The original failure is the one to report; closing the connection rolls back anyway.
            }

            throw;
        }
    }
}
