using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Commercial;

/// <summary>
/// Commercial cycle register (TASK-047b) in the shared <c>assistant.db</c>: <c>commercial_offers</c>, <c>commercial_prospects</c>, <c>commercial_drafts</c> and the
/// append-only <c>commercial_events</c> (triggers abort UPDATE/DELETE; ids and event names only, never a name or an address). Every write is one
/// <c>BEGIN IMMEDIATE</c> transaction (row + event + the caller's <c>beforeCommit</c>, where the service writes its audit record so a failing audit rolls
/// everything back). Caps and the one-prospect-per-address rule are checked inside the writing transaction. The state machine itself lives in
/// <see cref="CommercialService"/>; a <c>change</c> callback may throw to refuse and then nothing is stored.
/// </summary>
public sealed class CommercialStore
{
    public const int MaxOffersPerExperiment = 20;
    public const int MaxProspectsPerExperiment = 500;
    public const int MaxDraftsPerExperiment = 1000;

    private const string SelectOffers = "SELECT id, experiment_id, title, description, price_eur, demo_url, created_by, created_at, updated_at FROM commercial_offers";
    private const string SelectProspects = "SELECT id, experiment_id, name, channel, address, source, status, budget_entry_id, created_at, updated_at, contacted_at, replied_at, converted_at FROM commercial_prospects";
    private const string SelectDrafts = "SELECT id, experiment_id, prospect_id, offer_id, subject, body, status, action_id, created_by, created_at, updated_at, sent_at FROM commercial_drafts";

    private readonly string _connectionString;

    /// <summary>The draft cap this store enforces (and the drafter pre-checks).</summary>
    public int DraftCap { get; }

    /// <param name="experiments">Not used directly: taking it guarantees the experiments schema exists, because retention joins <c>opportunity_experiments</c>.</param>
    /// <param name="maxDraftsPerExperiment">Production uses <see cref="MaxDraftsPerExperiment"/>; a test injects a small cap instead of writing 1000 drafts.</param>
    public CommercialStore(AssistantDataPaths paths, OpportunityExperimentStore experiments, int maxDraftsPerExperiment = MaxDraftsPerExperiment)
    {
        ArgumentNullException.ThrowIfNull(experiments);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDraftsPerExperiment, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxDraftsPerExperiment, MaxDraftsPerExperiment);
        DraftCap = maxDraftsPerExperiment;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public Offer InsertOffer(Offer offer, DateTimeOffset now, string actor, Action<Offer>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        EnforceCap(connection, transaction, "commercial_offers", offer.ExperimentId, MaxOffersPerExperiment);
        Execute(connection, transaction, "INSERT INTO commercial_offers (id, experiment_id, title, description, price_eur, demo_url, created_by, created_at, updated_at) VALUES ($id, $exp, $title, $desc, $price, $demo, $by, $at, $at)",
            ("$id", offer.Id), ("$exp", offer.ExperimentId), ("$title", offer.Title), ("$desc", offer.Description), ("$price", offer.PriceEur.ToString(CultureInfo.InvariantCulture)),
            ("$demo", offer.DemoUrl), ("$by", offer.CreatedBy), ("$at", Format(offer.CreatedAt)));
        AppendEvent(connection, transaction, offer.ExperimentId, now, "offer_added", offer.Id, actor);
        beforeCommit?.Invoke(offer);
        transaction.Commit();
        return offer;
    }

    /// <exception cref="CommercialException"><see cref="CommercialCodes.Duplicate"/>: the experiment already has a prospect with this address.</exception>
    public Prospect InsertProspect(Prospect prospect, DateTimeOffset now, string actor, Action<Prospect>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        EnforceCap(connection, transaction, "commercial_prospects", prospect.ExperimentId, MaxProspectsPerExperiment);
        using (var duplicate = connection.CreateCommand())
        {
            duplicate.Transaction = transaction;
            duplicate.CommandText = "SELECT COUNT(*) FROM commercial_prospects WHERE experiment_id = $exp AND address_key = $key";
            duplicate.Parameters.AddWithValue("$exp", prospect.ExperimentId);
            duplicate.Parameters.AddWithValue("$key", AddressKey(prospect.Address));
            if (Convert.ToInt32(duplicate.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                throw new CommercialException(CommercialCodes.Duplicate, "This contact is already a prospect of the experiment.");
            }
        }

        Execute(connection, transaction, "INSERT INTO commercial_prospects (id, experiment_id, name, channel, address, address_key, source, status, budget_entry_id, created_at, updated_at, contacted_at, replied_at, converted_at) VALUES ($id, $exp, $name, $channel, $address, $key, $source, $status, NULL, $at, $at, NULL, NULL, NULL)",
            ("$id", prospect.Id), ("$exp", prospect.ExperimentId), ("$name", prospect.Name), ("$channel", prospect.Channel), ("$address", prospect.Address), ("$key", AddressKey(prospect.Address)),
            ("$source", prospect.Source), ("$status", prospect.Status), ("$at", Format(prospect.CreatedAt)));
        AppendEvent(connection, transaction, prospect.ExperimentId, now, "prospect_added", prospect.Id, actor);
        beforeCommit?.Invoke(prospect);
        transaction.Commit();
        return prospect;
    }

    /// <summary>Stores a draft after checking, in the same transaction, that the prospect (still open) and the offer belong to the same experiment.</summary>
    /// <param name="maxAssistantDraftsPerProspect">TASK-047b2: when set, the insert is refused (<see cref="CommercialCodes.TooMany"/>) once the prospect already has this many assistant drafts.</param>
    /// <param name="consumeProposal">TASK-047b2: the pending proposal this draft comes from; it is marked collected in the same transaction, so a second collect stores nothing (<see cref="CommercialCodes.AlreadyCollected"/>).</param>
    public OutreachDraft InsertDraft(OutreachDraft draft, DateTimeOffset now, string actor, Action<OutreachDraft>? beforeCommit = null, int? maxAssistantDraftsPerProspect = null, string? consumeProposal = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var prospect = ReadProspect(connection, transaction, draft.ProspectId);
        if (prospect is null || prospect.ExperimentId != draft.ExperimentId || ReadOffer(connection, transaction, draft.OfferId) is not { } offer || offer.ExperimentId != draft.ExperimentId)
        {
            throw new CommercialException(CommercialCodes.NotFound, "Unknown prospect or offer for this experiment.");
        }

        if (ProspectStatuses.IsTerminal(prospect.Status))
        {
            throw new CommercialException(CommercialCodes.InvalidState, "The prospect is closed.");
        }

        EnforceCap(connection, transaction, "commercial_drafts", draft.ExperimentId, DraftCap);
        if (maxAssistantDraftsPerProspect is { } maxAssistant && CountAssistantDrafts(connection, transaction, draft.ProspectId) >= maxAssistant)
        {
            throw new CommercialException(CommercialCodes.TooMany, "Too many assistant drafts for this prospect.");
        }

        if (consumeProposal is not null)
        {
            using var consume = connection.CreateCommand();
            consume.Transaction = transaction;
            consume.CommandText = "UPDATE commercial_draft_proposals SET state = 'collected', closed_at = $at WHERE approval_id = $id AND prospect_id = $pro AND state = 'pending'";
            consume.Parameters.AddWithValue("$at", Format(now));
            consume.Parameters.AddWithValue("$id", consumeProposal);
            consume.Parameters.AddWithValue("$pro", draft.ProspectId);
            if (consume.ExecuteNonQuery() != 1)
            {
                throw new CommercialException(CommercialCodes.AlreadyCollected, "The proposal was already collected or closed.");
            }
        }

        Execute(connection, transaction, "INSERT INTO commercial_drafts (id, experiment_id, prospect_id, offer_id, subject, body, status, action_id, created_by, created_at, updated_at, sent_at) VALUES ($id, $exp, $pro, $off, $subject, $body, $status, NULL, $by, $at, $at, NULL)",
            ("$id", draft.Id), ("$exp", draft.ExperimentId), ("$pro", draft.ProspectId), ("$off", draft.OfferId), ("$subject", draft.Subject), ("$body", draft.Body), ("$status", draft.Status),
            ("$by", draft.CreatedBy), ("$at", Format(draft.CreatedAt)));
        AppendEvent(connection, transaction, draft.ExperimentId, now, "draft_added", $"{draft.Id} prospect={draft.ProspectId} offer={draft.OfferId}", actor);
        beforeCommit?.Invoke(draft);
        transaction.Commit();
        return draft;
    }

    /// <summary>Reads the draft in a write transaction, lets <paramref name="change"/> produce the next state (it may throw to refuse; returning the same instance means "no change" and writes nothing), stores it and appends one event. Null when unknown.</summary>
    public OutreachDraft? MutateDraft(string id, string eventName, string actor, DateTimeOffset now, Func<OutreachDraft, OutreachDraft> change, Action<OutreachDraft>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = ReadDraft(connection, transaction, id);
        if (current is null)
        {
            return null;
        }

        var changed = change(current);
        if (ReferenceEquals(changed, current))
        {
            return current; // nothing to change: no write, no event, no audit (a repeated or concurrent caller)
        }

        var next = changed with { Id = current.Id, UpdatedAt = now };
        WriteDraft(connection, transaction, next);
        AppendEvent(connection, transaction, next.ExperimentId, now, eventName, next.Id, actor);
        beforeCommit?.Invoke(next);
        transaction.Commit();
        return next;
    }

    /// <summary>Same for a prospect.</summary>
    public Prospect? MutateProspect(string id, string eventName, string actor, DateTimeOffset now, Func<Prospect, Prospect> change, Action<Prospect>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = ReadProspect(connection, transaction, id);
        if (current is null)
        {
            return null;
        }

        var changed = change(current);
        if (ReferenceEquals(changed, current))
        {
            return current;
        }

        var next = changed with { Id = current.Id, UpdatedAt = now };
        WriteProspect(connection, transaction, next);
        AppendEvent(connection, transaction, next.ExperimentId, now, eventName, next.Id, actor);
        beforeCommit?.Invoke(next);
        transaction.Commit();
        return next;
    }

    /// <summary>
    /// The owner marks a draft as sent: the draft and its prospect move in ONE transaction (draft sent; prospect new -> contacted). <paramref name="check"/> gets the
    /// draft and the prospect and throws to refuse. Null when the draft is unknown.
    /// </summary>
    public (OutreachDraft Draft, Prospect Prospect)? Send(string draftId, string actor, DateTimeOffset now, Action<OutreachDraft, Prospect> check, Action<OutreachDraft>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var draft = ReadDraft(connection, transaction, draftId);
        if (draft is null)
        {
            return null;
        }

        var prospect = ReadProspect(connection, transaction, draft.ProspectId) ?? throw new CommercialException(CommercialCodes.NotFound, "Unknown prospect.");
        check(draft, prospect);
        var sent = draft with { Status = DraftStatuses.Sent, SentAt = now, UpdatedAt = now };
        WriteDraft(connection, transaction, sent);
        if (prospect.Status == ProspectStatuses.New)
        {
            prospect = prospect with { Status = ProspectStatuses.Contacted, ContactedAt = now, UpdatedAt = now };
            WriteProspect(connection, transaction, prospect);
        }

        AppendEvent(connection, transaction, draft.ExperimentId, now, "draft_sent", draft.Id, actor);
        beforeCommit?.Invoke(sent);
        transaction.Commit();
        return (sent, prospect);
    }

    /// <summary>TASK-047b2: stores a proposal that waits for the owner's executor approval (ids only) and appends one event.</summary>
    public DraftProposalRow InsertProposal(DraftProposalRow row, string actor, Action<DraftProposalRow>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        Execute(connection, transaction, "INSERT INTO commercial_draft_proposals (approval_id, experiment_id, prospect_id, offer_id, created_at, state, closed_at) VALUES ($id, $exp, $pro, $off, $at, 'pending', NULL)",
            ("$id", row.ApprovalId), ("$exp", row.ExperimentId), ("$pro", row.ProspectId), ("$off", row.OfferId), ("$at", Format(row.CreatedAt)));
        AppendEvent(connection, transaction, row.ExperimentId, row.CreatedAt, "draft_proposal_pending", $"prospect={row.ProspectId} offer={row.OfferId}", actor);
        beforeCommit?.Invoke(row);
        transaction.Commit();
        return row with { State = DraftProposalStates.Pending };
    }

    public DraftProposalRow? GetProposal(string approvalId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT approval_id, experiment_id, prospect_id, offer_id, created_at, state FROM commercial_draft_proposals WHERE approval_id = $id";
        command.Parameters.AddWithValue("$id", approvalId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new DraftProposalRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), Parse(reader.GetString(4)), reader.GetString(5)) : null;
    }

    /// <summary>Proposals of an experiment still waiting for the owner's executor approval, oldest first (ids only).</summary>
    public IReadOnlyList<DraftProposalRow> ListPendingProposals(string experimentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT approval_id, experiment_id, prospect_id, offer_id, created_at, state FROM commercial_draft_proposals WHERE experiment_id = $exp AND state = 'pending' ORDER BY created_at, approval_id";
        command.Parameters.AddWithValue("$exp", experimentId);
        using var reader = command.ExecuteReader();
        var rows = new List<DraftProposalRow>();
        while (reader.Read())
        {
            rows.Add(new DraftProposalRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), Parse(reader.GetString(4)), reader.GetString(5)));
        }

        return rows;
    }

    /// <summary>Closes a pending proposal (denied, failed or refused answer); false when it was not pending any more (collected or closed by another caller).</summary>
    public bool CloseProposal(string approvalId, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE commercial_draft_proposals SET state = 'closed', closed_at = $at WHERE approval_id = $id AND state = 'pending'";
        command.Parameters.AddWithValue("$at", Format(now));
        command.Parameters.AddWithValue("$id", approvalId);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>A paid run that left neither a draft nor a pending proposal (closed-set reason code only): it still counts toward the per-prospect cap.</summary>
    public void RecordFailedRun(string prospectId, string reason, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO commercial_failed_runs (prospect_id, reason, at) VALUES ($pro, $reason, $at)";
        command.Parameters.AddWithValue("$pro", prospectId);
        command.Parameters.AddWithValue("$reason", reason);
        command.Parameters.AddWithValue("$at", Format(now));
        command.ExecuteNonQuery();
    }

    /// <summary>Drafts of an experiment (what <see cref="MaxDraftsPerExperiment"/> caps), so a paid run is not started when the insert would be refused.</summary>
    public int CountDrafts(string experimentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM commercial_drafts WHERE experiment_id = $exp";
        command.Parameters.AddWithValue("$exp", experimentId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Assistant drafts of a prospect, its proposals still waiting for an approval and its paid runs that stored nothing: what the per-prospect proposal cap counts.</summary>
    public int CountAssistantWork(string prospectId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM commercial_drafts WHERE prospect_id = $pro AND created_by = 'assistant') + (SELECT COUNT(*) FROM commercial_draft_proposals WHERE prospect_id = $pro AND state = 'pending') + (SELECT COUNT(*) FROM commercial_failed_runs WHERE prospect_id = $pro)";
        command.Parameters.AddWithValue("$pro", prospectId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int CountAssistantDrafts(SqliteConnection connection, SqliteTransaction transaction, string prospectId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM commercial_drafts WHERE prospect_id = $pro AND created_by = 'assistant'";
        command.Parameters.AddWithValue("$pro", prospectId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public Offer? GetOffer(string id) => ReadOne(SelectOffers, id, ReadOfferRow);

    public Prospect? GetProspect(string id) => ReadOne(SelectProspects, id, ReadProspectRow);

    public OutreachDraft? GetDraft(string id) => ReadOne(SelectDrafts, id, ReadDraftRow);

    public IReadOnlyList<Offer> ListOffers(string experimentId) => ReadMany(SelectOffers, experimentId, ReadOfferRow);

    public IReadOnlyList<Prospect> ListProspects(string experimentId) => ReadMany(SelectProspects, experimentId, ReadProspectRow);

    public IReadOnlyList<OutreachDraft> ListDrafts(string experimentId) => ReadMany(SelectDrafts, experimentId, ReadDraftRow);

    public IReadOnlyList<CommercialEvent> History(string experimentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, experiment_id, at, event, detail, actor FROM commercial_events WHERE experiment_id = $exp ORDER BY id";
        command.Parameters.AddWithValue("$exp", experimentId);
        using var reader = command.ExecuteReader();
        var rows = new List<CommercialEvent>();
        while (reader.Read())
        {
            rows.Add(new CommercialEvent(reader.GetInt64(0), reader.GetString(1), Parse(reader.GetString(2)), reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        }

        return rows;
    }

    /// <summary>Prospects and drafts of experiments closed before <paramref name="cutoff"/> (the retention dry run).</summary>
    public int CountClosedBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT (SELECT COUNT(*) FROM commercial_prospects WHERE {ClosedBefore}) + (SELECT COUNT(*) FROM commercial_drafts WHERE {ClosedBefore})";
        command.Parameters.AddWithValue("$cutoff", Format(cutoff));
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Deletes the prospects and drafts of experiments closed before <paramref name="cutoff"/>; the offers (no personal data), the events (ids only) and the budget
    /// entries stay. One transaction. Returns how many rows went.
    /// </summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The statement is built from one of three table literals of this method and the ClosedBefore constant; the cutoff is a bound parameter.")]
    public int DeleteClosedBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var deleted = 0;
        foreach (var table in new[] { "commercial_drafts", "commercial_draft_proposals", "commercial_prospects" })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"DELETE FROM {table} WHERE {ClosedBefore}";
            command.Parameters.AddWithValue("$cutoff", Format(cutoff));
            deleted += command.ExecuteNonQuery();
        }

        transaction.Commit();
        return deleted;
    }

    private const string ClosedBefore = "experiment_id IN (SELECT id FROM opportunity_experiments WHERE status = 'closed' AND closed_at IS NOT NULL AND closed_at < $cutoff)";

    private static string AddressKey(string address) => address.Trim().ToLowerInvariant();

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The table is one of three literals passed by this class; the experiment id is a bound parameter.")]
    private static void EnforceCap(SqliteConnection connection, SqliteTransaction transaction, string table, string experimentId, int max)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // The table name is one of three literals above, never input.
        command.CommandText = $"SELECT COUNT(*) FROM {table} WHERE experiment_id = $exp";
        command.Parameters.AddWithValue("$exp", experimentId);
        if (Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) >= max)
        {
            throw new CommercialException(CommercialCodes.TooMany, "Too many entries for this experiment.");
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers pass literal statements of this class; every value is a bound parameter.")]
    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        command.ExecuteNonQuery();
    }

    private static void AppendEvent(SqliteConnection connection, SqliteTransaction transaction, string experimentId, DateTimeOffset at, string eventName, string detail, string actor) =>
        Execute(connection, transaction, "INSERT INTO commercial_events (experiment_id, at, event, detail, actor) VALUES ($exp, $at, $event, $detail, $actor)",
            ("$exp", experimentId), ("$at", Format(at)), ("$event", eventName), ("$detail", detail), ("$actor", actor));

    private static void WriteDraft(SqliteConnection connection, SqliteTransaction transaction, OutreachDraft d) =>
        Execute(connection, transaction, "UPDATE commercial_drafts SET status = $status, action_id = $action, updated_at = $updated, sent_at = $sent WHERE id = $id",
            ("$status", d.Status), ("$action", d.ActionId), ("$updated", Format(d.UpdatedAt)), ("$sent", d.SentAt is { } s ? Format(s) : null), ("$id", d.Id));

    private static void WriteProspect(SqliteConnection connection, SqliteTransaction transaction, Prospect p) =>
        Execute(connection, transaction, "UPDATE commercial_prospects SET status = $status, budget_entry_id = $budget, updated_at = $updated, contacted_at = $contacted, replied_at = $replied, converted_at = $converted WHERE id = $id",
            ("$status", p.Status), ("$budget", p.BudgetEntryId), ("$updated", Format(p.UpdatedAt)), ("$contacted", Nullable(p.ContactedAt)), ("$replied", Nullable(p.RepliedAt)), ("$converted", Nullable(p.ConvertedAt)), ("$id", p.Id));

    private static string? Nullable(DateTimeOffset? value) => value is { } v ? Format(v) : null;

    private static Offer? ReadOffer(SqliteConnection connection, SqliteTransaction? transaction, string id) => ReadRow(connection, transaction, SelectOffers, id, ReadOfferRow);

    private static Prospect? ReadProspect(SqliteConnection connection, SqliteTransaction? transaction, string id) => ReadRow(connection, transaction, SelectProspects, id, ReadProspectRow);

    private static OutreachDraft? ReadDraft(SqliteConnection connection, SqliteTransaction? transaction, string id) => ReadRow(connection, transaction, SelectDrafts, id, ReadDraftRow);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The SELECT is one of three constants of this class; the id is a bound parameter.")]
    private static T? ReadRow<T>(SqliteConnection connection, SqliteTransaction? transaction, string select, string id, Func<SqliteDataReader, T> map)
        where T : class
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = select + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? map(reader) : null;
    }

    private T? ReadOne<T>(string select, string id, Func<SqliteDataReader, T> map)
        where T : class
    {
        using var connection = Open();
        return ReadRow(connection, null, select, id, map);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The SELECT is one of three constants of this class; the experiment id is a bound parameter.")]
    private List<T> ReadMany<T>(string select, string experimentId, Func<SqliteDataReader, T> map)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = select + " WHERE experiment_id = $exp ORDER BY created_at, id";
        command.Parameters.AddWithValue("$exp", experimentId);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static Offer ReadOfferRow(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), decimal.Parse(r.GetString(4), CultureInfo.InvariantCulture), r.IsDBNull(5) ? null : r.GetString(5),
        r.GetString(6), Parse(r.GetString(7)), Parse(r.GetString(8)));

    private static Prospect ReadProspectRow(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7),
        Parse(r.GetString(8)), Parse(r.GetString(9)), ParseNullable(r, 10), ParseNullable(r, 11), ParseNullable(r, 12));

    private static OutreachDraft ReadDraftRow(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7),
        r.GetString(8), Parse(r.GetString(9)), Parse(r.GetString(10)), ParseNullable(r, 11));

    private static DateTimeOffset? ParseNullable(SqliteDataReader r, int index) => r.IsDBNull(index) ? null : Parse(r.GetString(index));

    private static string Format(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS commercial_offers (
                id TEXT PRIMARY KEY,
                experiment_id TEXT NOT NULL,
                title TEXT NOT NULL,
                description TEXT NOT NULL,
                price_eur TEXT NOT NULL,
                demo_url TEXT,
                created_by TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_commercial_offers_exp ON commercial_offers (experiment_id, created_at);
            CREATE TABLE IF NOT EXISTS commercial_prospects (
                id TEXT PRIMARY KEY,
                experiment_id TEXT NOT NULL,
                name TEXT NOT NULL,
                channel TEXT NOT NULL,
                address TEXT NOT NULL,
                address_key TEXT NOT NULL,
                source TEXT NOT NULL,
                status TEXT NOT NULL,
                budget_entry_id TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                contacted_at TEXT,
                replied_at TEXT,
                converted_at TEXT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_commercial_prospects_address ON commercial_prospects (experiment_id, address_key);
            CREATE TABLE IF NOT EXISTS commercial_drafts (
                id TEXT PRIMARY KEY,
                experiment_id TEXT NOT NULL,
                prospect_id TEXT NOT NULL,
                offer_id TEXT NOT NULL,
                subject TEXT NOT NULL,
                body TEXT NOT NULL,
                status TEXT NOT NULL,
                action_id TEXT,
                created_by TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                sent_at TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_commercial_drafts_exp ON commercial_drafts (experiment_id, created_at);
            CREATE TABLE IF NOT EXISTS commercial_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                experiment_id TEXT NOT NULL,
                at TEXT NOT NULL,
                event TEXT NOT NULL,
                detail TEXT NOT NULL,
                actor TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS commercial_draft_proposals (
                approval_id TEXT PRIMARY KEY,
                experiment_id TEXT NOT NULL,
                prospect_id TEXT NOT NULL,
                offer_id TEXT NOT NULL,
                created_at TEXT NOT NULL,
                state TEXT NOT NULL,
                closed_at TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_commercial_draft_proposals_prospect ON commercial_draft_proposals (prospect_id, state);
            CREATE TABLE IF NOT EXISTS commercial_failed_runs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                prospect_id TEXT NOT NULL,
                reason TEXT NOT NULL,
                at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_commercial_failed_runs_prospect ON commercial_failed_runs (prospect_id);
            CREATE INDEX IF NOT EXISTS ix_commercial_events_exp ON commercial_events (experiment_id, id);
            CREATE TRIGGER IF NOT EXISTS commercial_events_no_update BEFORE UPDATE ON commercial_events
            BEGIN SELECT RAISE(ABORT, 'commercial_events is append-only'); END;
            CREATE TRIGGER IF NOT EXISTS commercial_events_no_delete BEFORE DELETE ON commercial_events
            BEGIN SELECT RAISE(ABORT, 'commercial_events is append-only'); END;
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
