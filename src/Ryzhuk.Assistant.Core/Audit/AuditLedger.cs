using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Audit;

public sealed record AuditVerifyResult(bool Ok, long Lines, long? BrokenAtLine, string Why);

/// <summary>Outcome of the public-key-only receipt check; <paramref name="UnsignedLegacy"/> counts the leading records written before the receipt key existed.</summary>
public sealed record AuditReceiptResult(bool Ok, long Lines, long? BrokenAtLine, long UnsignedLegacy, string Why);

/// <summary>
/// Audit append-only a catena hash propria dell'Assistant Service (contratto T-013,
/// stessa logica di ryzhuk_os/ledger.py: prev/mac per riga, HMAC-SHA256, un solo
/// scrittore, mai riaperto se non in append). Non scrive nel registro di Ryzhuk OS:
/// la replica e' riservata ad AS-5 (T-017).
/// </summary>
public class AuditLedger
{
    private static readonly string GenesisMac = new('0', 64);

    /// <summary>RECEIPT2: the verifiers refuse a repeated key, since last-one-wins would let a reader and the verifier see two values.</summary>
    private static readonly JsonSerializerOptions VerifierJson = new() { AllowDuplicateProperties = false };

    /// <summary>RECEIPT4: chained record written when the pins are created; with it in the log, missing pins and checkpoint are tampering.</summary>
    public const string PinsCreatedAction = "audit.pins_created";
    public const string AnchorLaggingAction = "audit.anchor.lagging";

    /// <summary>Block size of the backwards tail read of <see cref="ReadRecent"/>.</summary>
    internal const int TailBlockSize = 4096;

    private readonly string _path;
    private readonly byte[] _key;
    private readonly Key _receiptKey;
    private readonly long _signedFrom;
    private readonly Lock _lock = new();
    private AuditRecord? _last;
    private long _size;
    private readonly StoredSecretRedaction _redaction;
    private readonly string _checkpointPath;
    private readonly string _startPath;
    private readonly string _publicKeyPath;
    private readonly string _pinnedStartPath;
    private readonly string _pinnedPublicKeyPath;
    private bool _pinsDeletedAfterMarker;
    private bool _pinsMarkerPending;
    private readonly IAuditAnchorStore? _anchors;
    private volatile bool _anchorLagging;
    private readonly TimeProvider _time;
    private bool _anchorLaggingLinePending; // guarded by _lock: set on the false-to-true transition, consumed by Append

    /// <summary>
    /// AUDITANCHOR1: true from the moment an anchor update failed until the next one succeeds. Audit writes are never blocked by it, so this
    /// (and the reason <see cref="Verify"/> gives) is how the weakened protection stays visible: while it is true the anchor is behind the log
    /// and a cut back to the anchored line is not seen. In memory only, so it is false again after a restart until the next failure.
    /// </summary>
    public bool AnchorLagging => _anchorLagging;

    /// <param name="redaction">SECFIX1 F7: redaction of <c>reason</c>/<c>detail</c> before they are signed and written; null = the published secret patterns (production default). Incomplete redaction stores a placeholder.</param>
    /// <param name="anchors">AUDITANCHOR1: where the highest checkpointed seq and mac are also recorded, outside the audit folder; null (tests, legacy composition) keeps the checks that need only the audit files. LIMIT: the production store lives in trust.db under the same data root and user as the log, so it detects a wipe or cut confined to the audit folder but NOT an attacker with same-user write access who also deletes or lowers the trust.db row or replays an older checkpoint; a stronger anchor (privileged broker or remote replica) is follow-up AUDITANCHOR2.</param>
    /// <param name="time">STAB4: the clock that stamps <c>At</c>; null = <see cref="TimeProvider.System"/> (production default). Only the stamp comes from it: chain, MAC, checkpoint and anchor are unchanged.</param>
    public AuditLedger(AssistantDataPaths paths, StoredSecretRedaction? redaction = null, IAuditAnchorStore? anchors = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _anchors = anchors;
        _redaction = redaction ?? StoredSecretRedaction.Default;
        _path = paths.AuditLogPath;
        _key = LoadOrCreateKey(paths.AuditKeyPath);
        _receiptKey = LoadOrCreateReceiptKey(paths.AuditReceiptKeyPath, paths.AuditReceiptPublicKeyPath, paths.AuditReceiptStartPath, _path);
        _signedFrom = File.Exists(paths.AuditReceiptStartPath) ? ReadReceiptStart(paths.AuditReceiptStartPath) : long.MaxValue;
        _last = ReadLast();
        _size = File.Exists(_path) ? new FileInfo(_path).Length : 0;
        _checkpointPath = paths.AuditTailCheckpointPath;
        _startPath = paths.AuditReceiptStartPath;
        _publicKeyPath = paths.AuditReceiptPublicKeyPath;
        _pinnedStartPath = Path.Combine(paths.AuditPinsDirectory, "audit-receipt.start");
        _pinnedPublicKeyPath = Path.Combine(paths.AuditPinsDirectory, "audit-receipt.pub");
        EnsurePins();
        if (PinProblem() is { } problem)
        {
            Append("assistant", "audit.pin_mismatch", "deny", problem, "", "", "", "", "");
        }
    }

    public virtual AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
        Append(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);

    private AuditRecord Append(string actor, string action, string outcome, string reason, string capability, string riskClass, string autonomyMode, string nodeId, string detail)
    {
        lock (_lock)
        {
            if (_pinsMarkerPending && (File.Exists(_checkpointPath) || PinsCreatedMarkerMayExist()))
            {
                // Another instance got there first (or the log changed): the flag was decided at construction, so re-check the disk.
                // Never write a marker or checkpoint onto a log that already has one.
                _pinsMarkerPending = false;
            }

            if (_pinsMarkerPending)
            {
                // The marker goes first, through the same chained path; if it fails the caller's record is not written either.
                var marker = AppendCore("assistant", PinsCreatedAction, "allow", "copie fissate di audit-receipt.start/.pub create", "", "", "", "", "");
                // Cleared as soon as the marker line is on disk: a failing checkpoint write must not append a second marker.
                _pinsMarkerPending = false;
                if (!File.Exists(_checkpointPath))
                {
                    WriteCheckpoint(marker);
                }
            }

            var written = AppendCore(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
            RecordAnchorLagging();
            return written;
        }
    }

    /// <summary>
    /// HEALTH2B: one line when the anchor falls behind (false to true), after the caller's record and under the same lock. The flag is cleared
    /// before the write, so this line's own failed anchor advance (signal already true) cannot queue another; a failure here never reaches the caller.
    /// The reason is a fixed code, never the exception text.
    /// </summary>
    private void RecordAnchorLagging()
    {
        if (!_anchorLaggingLinePending)
        {
            return;
        }

        _anchorLaggingLinePending = false;
        try
        {
            AppendCore("assistant", AnchorLaggingAction, "warn", "anchor_store_write_failed", "", "", "", "", "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best effort: the signal itself stays visible through AnchorLagging and the doctor.
        }
    }

    private AuditRecord AppendCore(string actor, string action, string outcome, string reason, string capability, string riskClass, string autonomyMode, string nodeId, string detail)
    {
        lock (_lock)
        {
            // Se il file e' cresciuto senza di noi, riaggancia alla vera ultima riga
            // invece di scrivere da una posizione che non e' piu' l'ultima.
            var actualSize = File.Exists(_path) ? new FileInfo(_path).Length : 0;
            if (actualSize != _size)
            {
                _last = ReadLast();
                _size = actualSize;
            }

            var checkpointMayAdvance = CheckpointMayAdvance(_last);
            var seq = (_last?.Seq ?? 0) + 1;
            var prev = _last?.Mac ?? GenesisMac;
            var record = new AuditRecord
            {
                Seq = seq,
                At = _time.GetUtcNow().ToString("O"),
                Actor = actor,
                Action = action,
                Outcome = outcome,
                Reason = Truncate(_redaction.Text(reason), 500),
                Capability = capability,
                RiskClass = riskClass,
                AutonomyMode = autonomyMode,
                NodeId = nodeId,
                Detail = Truncate(_redaction.Text(detail), 600),
                Prev = prev,
            };
            var mac = Sign(record);
            record = record with { Mac = mac };
            record = record with { Sig = ReceiptV2Marker + Convert.ToBase64String(ReceiptAlgorithm.Sign(_receiptKey, ReceiptMessageV2(record))) };

            var line = JsonSerializer.Serialize(record) + "\n";
            using (var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, Encoding.UTF8))
            {
                writer.Write(line);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            _last = record;
            _size = new FileInfo(_path).Length;
            // The record is already on disk; a failed checkpoint write still throws so the gap is visible, and Verify then
            // sees a checkpoint one record behind, which is accepted (crash between append and checkpoint).
            if (checkpointMayAdvance)
            {
                WriteCheckpoint(record);
            }
            return record;
        }
    }

    public IReadOnlyList<AuditRecord> ReadAll()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        var records = new List<AuditRecord>();
        // Lettura condivisa: su Windows File.ReadLines apre con FileShare.Read e fallisce se
        // lo scrittore dell'audit ha il file aperto in quel momento (CI windows-latest, 29/09).
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var record = JsonSerializer.Deserialize<AuditRecord>(line);
            if (record is not null)
            {
                records.Add(record);
            }
        }

        return records;
    }

    /// <summary>
    /// The last <paramref name="maxRecords"/> records in file order, read backwards from the end of the file in
    /// <see cref="TailBlockSize"/> blocks: the cost depends on the window, not on the size of the ledger (QUALFIX1-S7, audit R11).
    /// Same rules as <see cref="ReadAll"/> (blank lines and literal <c>null</c> lines are skipped), but only the lines inside the window are
    /// parsed: an unreadable line inside the window throws <see cref="JsonException"/> exactly as before, one older than the window is not seen.
    /// A result shorter than <paramref name="maxRecords"/> means the whole file was read.
    /// </summary>
    public IReadOnlyList<AuditRecord> ReadRecent(int maxRecords)
    {
        if (maxRecords <= 0 || !File.Exists(_path))
        {
            return [];
        }

        // Shared read, like ReadAll: the writer may have the file open in append mode.
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var position = stream.Length;
        // The tail grows towards the start of the file: bytes live at the END of the buffer, which doubles when full (amortised O(tail)).
        var buffer = new byte[TailBlockSize * 4];
        var filled = 0;
        var newlines = 0;

        while (true)
        {
            var atStart = position == 0;
            // Need maxRecords complete lines plus the line break before the oldest of them (or the start of the file).
            if (atStart || newlines > maxRecords)
            {
                var records = ParseTail(new ArraySegment<byte>(buffer, buffer.Length - filled, filled), atStart, maxRecords);
                if (atStart || records.Count >= maxRecords)
                {
                    return records;
                }
            }

            var take = (int)Math.Min(TailBlockSize, position);
            if (filled + take > buffer.Length)
            {
                var bigger = new byte[Math.Max(buffer.Length * 2, filled + take)];
                Buffer.BlockCopy(buffer, buffer.Length - filled, bigger, bigger.Length - filled, filled);
                buffer = bigger;
            }

            position -= take;
            stream.Seek(position, SeekOrigin.Begin);
            stream.ReadExactly(buffer, buffer.Length - filled - take, take);
            newlines += buffer.AsSpan(buffer.Length - filled - take, take).Count((byte)'\n');
            filled += take;
        }
    }

    /// <summary>Parses the newest <paramref name="max"/> records of a byte tail; unless it starts at the file start, the first (possibly partial) line is dropped.</summary>
    private static List<AuditRecord> ParseTail(ArraySegment<byte> tail, bool fromFileStart, int max)
    {
        var start = 0;
        if (fromFileStart)
        {
            // The real writer puts a UTF-8 BOM on the first line of the file; StreamReader (ReadAll) strips it.
            if (tail.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()))
            {
                start = Encoding.UTF8.GetPreamble().Length;
            }
        }
        else
        {
            var firstBreak = tail.AsSpan().IndexOf((byte)'\n');
            if (firstBreak < 0)
            {
                return [];
            }

            start = firstBreak + 1;
        }

        // StringReader splits lines exactly like the StreamReader of ReadAll (LF, CRLF, lone CR).
        var lines = new List<string>();
        using (var reader = new StringReader(Encoding.UTF8.GetString(tail.AsSpan(start))))
        {
            while (reader.ReadLine() is { } line)
            {
                lines.Add(line);
            }
        }

        var found = new List<AuditRecord>();
        for (var i = lines.Count - 1; i >= 0 && found.Count < max; i--)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var record = JsonSerializer.Deserialize<AuditRecord>(lines[i]);
            if (record is not null)
            {
                found.Add(record);
            }
        }

        found.Reverse();
        return found;
    }

    /// <summary>Ricalcola tutta la catena; dice a quale riga si e' spezzata, se si e' spezzata.</summary>
    public AuditVerifyResult Verify() => VerifyCore(() => EnumerateSharedLines(_path), null);

    /// <summary>
    /// Lazily reads the log with a shared handle: on Windows <c>File.ReadLines</c> opens with FileShare.Read and fails with a sharing violation
    /// while an append (FileAccess.Write) is in flight (CI windows-latest, 2026-12-01). A missing file still throws, as before.
    /// </summary>
    private static IEnumerable<string> EnumerateSharedLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    /// <summary>
    /// Verifies the chain and returns the very records it checked, from one read of the file: a line appended after that read is neither
    /// verified nor returned, so the caller never acts on a record the verification did not see. The list is empty when the chain does not verify.
    /// </summary>
    public (AuditVerifyResult Result, IReadOnlyList<AuditRecord> Records) ReadVerified()
    {
        var records = new List<AuditRecord>();
        var result = VerifyCore(ReadLogLines, records);
        return (result, result.Ok ? records : []);
    }

    /// <summary>One shared read of every line of the log (the writer may hold it open); the seam of <see cref="ReadVerified"/>.</summary>
    protected virtual IReadOnlyList<string> ReadLogLines()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        var lines = new List<string>();
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private AuditVerifyResult VerifyCore(Func<IEnumerable<string>> readLines, List<AuditRecord>? collect)
    {
        if (PinProblem() is { } pinProblem)
        {
            return new AuditVerifyResult(false, 0, null, pinProblem);
        }

        var checkpointExists = File.Exists(_checkpointPath);
        (long Seq, string Mac)? checkpoint = checkpointExists ? ReadCheckpoint() : null;
        if (checkpointExists && checkpoint is null)
        {
            return new AuditVerifyResult(false, 0, null, "checkpoint della coda non valido: la firma non torna");
        }

        if (!TryReadAnchor(out var anchor, out var anchorProblem))
        {
            return new AuditVerifyResult(false, 0, null, anchorProblem);
        }

        if (!File.Exists(_path))
        {
            if (anchor is { } gone)
            {
                return new AuditVerifyResult(false, 0, null, $"registro tagliato: manca la parte gia' ancorata (riga {gone.Seq})");
            }

            return checkpoint is null
                ? new AuditVerifyResult(true, 0, null, "registro ancora vuoto")
                : new AuditVerifyResult(false, 0, null, "coda tagliata: il registro manca ma il checkpoint no");
        }

        var previous = GenesisMac;
        long expected = 1;
        long lineNumber = 0;
        long count = 0;
        var signedSeen = false;
        var markerSeen = false;
        var checkpointFound = false;
        var anchorFound = false;

        foreach (var line in readLines())
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            count++;
            AuditRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<AuditRecord>(line, VerifierJson);
            }
            catch (JsonException)
            {
                return new AuditVerifyResult(false, count, lineNumber, "riga illeggibile: qualcuno ha scritto qui");
            }

            if (record is null)
            {
                return new AuditVerifyResult(false, count, lineNumber, "riga illeggibile: qualcuno ha scritto qui");
            }

            if (record.Prev != previous)
            {
                return new AuditVerifyResult(false, count, lineNumber, "la riga non si aggancia alla precedente: qualcosa e' stato tolto o cambiato");
            }

            if (record.Seq != expected)
            {
                return new AuditVerifyResult(false, count, lineNumber, $"numero di riga fuori posto: atteso {expected}");
            }

            var expectedMac = Sign(record with { Mac = "" });
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(record.Mac), Encoding.UTF8.GetBytes(expectedMac)))
            {
                return new AuditVerifyResult(false, count, lineNumber, "la firma non torna: la riga e' stata modificata");
            }

            // The HMAC-chained marker is the in-chain anchor: .start and its pin sit next to the log and can be raised together, so from
            // the marker on every record needs a receipt whatever .start says (stripped sigs never pass as legacy).
            markerSeen |= record.Action == PinsCreatedAction;
            if (string.IsNullOrEmpty(record.Sig))
            {
                if (signedSeen || markerSeen || record.Seq >= _signedFrom)
                {
                    return new AuditVerifyResult(false, count, lineNumber, "manca la ricevuta dopo righe firmate: la firma e' stata tolta");
                }
            }
            else
            {
                signedSeen = true;
                if (!ReceiptValid(record, _receiptKey.PublicKey))
                {
                    return new AuditVerifyResult(false, count, lineNumber, "la ricevuta non torna: la riga e' stata modificata");
                }
            }

            if (record.Seq == checkpoint?.Seq)
            {
                if (record.Mac != checkpoint.Value.Mac)
                {
                    return new AuditVerifyResult(false, count, lineNumber, "coda tagliata: la riga del checkpoint e' diversa");
                }

                checkpointFound = true;
            }

            if (record.Seq == anchor?.Seq)
            {
                if (record.Mac != anchor.Value.Mac)
                {
                    return new AuditVerifyResult(false, count, lineNumber, "registro tagliato: la riga ancorata e' diversa");
                }

                anchorFound = true;
            }

            collect?.Add(record);
            previous = record.Mac;
            expected++;
        }

        if (anchor is { } ap && !anchorFound)
        {
            return new AuditVerifyResult(false, count, null, $"registro tagliato: manca la parte gia' ancorata (riga {ap.Seq})");
        }

        if (checkpoint is { } cp && !checkpointFound)
        {
            return new AuditVerifyResult(false, count, null, $"coda tagliata: manca la riga {cp.Seq} del checkpoint");
        }

        if (checkpoint is null && (signedSeen || markerSeen))
        {
            return new AuditVerifyResult(false, count, null, "manca il checkpoint della coda dopo righe firmate");
        }

        // Ok stays true while the anchor lags: a failed update is a store problem, not evidence of a cut, and Ok=false would turn a transient
        // trust.db lock into a red-alarm lockdown (audit_unverified). The weakened state is stated in the reason and in AnchorLagging instead.
        return _anchorLagging
            ? new AuditVerifyResult(true, count, null, "catena integra dalla prima riga all'ultima; ATTENZIONE: ancora non aggiornata, un taglio fino all'ultima riga ancorata non verrebbe visto")
            : new AuditVerifyResult(true, count, null, "catena integra dalla prima riga all'ultima");
    }

    /// <summary>
    /// Checks the Ed25519 receipts of a log with the public key alone (no HMAC key, no secret box): chain links, sequence and one valid
    /// signature per record. Records before the first signed one are legacy and only counted; an unsigned record after a signed one fails.
    /// Without <paramref name="signedFromSeq"/> the legacy boundary is whatever the log says, so an attacker who strips the sig of a leading
    /// run of records makes them pass as legacy: callers that care pass the trusted anchor from <see cref="ReadReceiptStart"/>, and then
    /// every record from that seq on must be signed.
    /// </summary>
    public static AuditReceiptResult VerifyReceipts(string logPath, byte[] publicKey, long signedFromSeq = long.MaxValue)
    {
        PublicKey key;
        try
        {
            key = PublicKey.Import(ReceiptAlgorithm, publicKey, KeyBlobFormat.RawPublicKey);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or CryptographicException)
        {
            return new AuditReceiptResult(false, 0, null, 0, "chiave pubblica non valida");
        }

        if (!File.Exists(logPath))
        {
            return new AuditReceiptResult(true, 0, null, 0, "registro ancora vuoto");
        }

        var previous = GenesisMac;
        long expected = 1, lineNumber = 0, count = 0, legacy = 0;
        var signedSeen = false;
        using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            count++;
            AuditRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<AuditRecord>(line, VerifierJson);
            }
            catch (JsonException)
            {
                record = null;
            }

            if (record is null)
            {
                return new AuditReceiptResult(false, count, lineNumber, legacy, "riga illeggibile: qualcuno ha scritto qui");
            }

            if (record.Prev != previous || record.Seq != expected)
            {
                return new AuditReceiptResult(false, count, lineNumber, legacy, "la riga non si aggancia alla precedente: qualcosa e' stato tolto o cambiato");
            }

            if (string.IsNullOrEmpty(record.Sig))
            {
                if (signedSeen || record.Seq >= signedFromSeq)
                {
                    return new AuditReceiptResult(false, count, lineNumber, legacy, "manca la ricevuta dopo righe firmate: la firma e' stata tolta");
                }

                legacy++;
            }
            else
            {
                signedSeen = true;
                if (!ReceiptValid(record, key))
                {
                    return new AuditReceiptResult(false, count, lineNumber, legacy, "la ricevuta non torna: la riga e' stata modificata");
                }
            }

            previous = record.Mac;
            expected++;
        }

        return new AuditReceiptResult(true, count, null, legacy, legacy > 0 ? $"ricevute valide; {legacy} righe precedenti senza ricevuta (legacy)" : "ricevute valide");
    }

    /// <summary>Reads the <c>audit-receipt.pub</c> file (base64 of the raw 32-byte key).</summary>
    public static byte[] ReadReceiptPublicKey(string path) => Convert.FromBase64String(File.ReadAllText(path).Trim());

    /// <summary>Reads <c>audit-receipt.start</c>: the first seq that must carry a receipt (the anchor for <see cref="VerifyReceipts"/>).</summary>
    public static long ReadReceiptStart(string path) => long.Parse(File.ReadAllText(path).Trim(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The true last record, read from the file tail only (start-up and re-anchor cost no longer grow with the ledger).</summary>
    private AuditRecord? ReadLast() => ReadRecent(1) is [var last] ? last : null;

    private string Sign(AuditRecord record)
    {
        var canonical = Canonical(record);
        var mac = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(mac);
    }

    private static readonly SignatureAlgorithm ReceiptAlgorithm = SignatureAlgorithm.Ed25519;

    /// <summary>
    /// What the receipt covers: the canonical text of every chained field plus the record's <c>Mac</c>. The Mac alone would leave
    /// <c>reason</c>/<c>detail</c> editable by anyone without the HMAC key, since the public-key verifier cannot recompute it.
    /// </summary>
    private static byte[] ReceiptMessageV1(AuditRecord record) =>
        Encoding.UTF8.GetBytes("rz-audit-receipt-v1|" + Canonical(record) + "|" + record.Mac);

    /// <summary>Marker that prefixes a v2 receipt in <c>Sig</c>; a v1 sig is bare base64 (no <c>:</c>), anything else is unknown and invalid.</summary>
    private const string ReceiptV2Marker = "v2:";

    /// <summary>
    /// RECEIPT2: every field as its UTF-8 byte length, <c>:</c> and the raw value, with no character replaced, so two different records
    /// never share a message (v1 joined with <c>|</c> after mapping <c>|</c> to <c>¦</c>, so <c>a|b</c> and <c>a¦b</c> collided).
    /// </summary>
    private static byte[] ReceiptMessageV2(AuditRecord record)
    {
        string[] parts =
        [
            "rz-audit-receipt-v2",
            record.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture),
            record.At,
            record.Actor,
            record.Action,
            record.Outcome,
            record.Reason,
            record.Capability,
            record.RiskClass,
            record.AutonomyMode,
            record.NodeId,
            record.Detail,
            record.Prev,
            record.Mac,
        ];
        using var buffer = new MemoryStream();
        foreach (var part in parts)
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            buffer.Write(Encoding.ASCII.GetBytes(bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"));
            buffer.Write(bytes);
        }

        return buffer.ToArray();
    }

    private static bool ReceiptValid(AuditRecord record, PublicKey key)
    {
        try
        {
            var sig = record.Sig!;
            if (sig.StartsWith(ReceiptV2Marker, StringComparison.Ordinal))
            {
                return ReceiptAlgorithm.Verify(key, ReceiptMessageV2(record), Convert.FromBase64String(sig[ReceiptV2Marker.Length..]));
            }

            // Base64 has no ':', so a sig holding one carries an unknown marker: fail closed, never fall back to v1.
            return !sig.Contains(':', StringComparison.Ordinal)
                && ReceiptAlgorithm.Verify(key, ReceiptMessageV1(record), Convert.FromBase64String(sig));
        }
        catch (Exception ex) when (ex is FormatException or NullReferenceException or ArgumentNullException)
        {
            return false;
        }
    }

    private static Key ImportReceiptKey(string keyPath) =>
        Key.Import(ReceiptAlgorithm, LocalSecretBox.Unprotect(File.ReadAllBytes(keyPath)), KeyBlobFormat.RawPrivateKey);

    /// <summary>The loser of the key-creation race waits (bounded) for the winner to finish writing the seed.</summary>
    private static Key AdoptReceiptKey(string keyPath)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return ImportReceiptKey(keyPath);
            }
            catch (Exception ex) when (attempt < 100 && ex is IOException or CryptographicException or ArgumentException or FormatException)
            {
                Thread.Sleep(20);
            }
        }
    }

    private Key LoadOrCreateReceiptKey(string keyPath, string publicKeyPath, string startPath, string logPath)
    {
        Key key;
        if (File.Exists(keyPath))
        {
            key = ImportReceiptKey(keyPath);
        }
        else
        {
            // Fail closed: a lost seed next to signed records would silently orphan every old receipt.
            if (File.Exists(logPath) && EnumerateSharedLines(logPath).Any(l => l.Contains("\"sig\":", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("audit receipt key is missing but the audit log holds signed records");
            }

            // Trust anchor for the verifier: every record from this seq on must be signed (stripping sigs cannot pass as legacy).
            // Written BEFORE the key, first writer wins, so a key never exists without its anchor.
            Directory.CreateDirectory(Path.GetDirectoryName(startPath)!);
            try
            {
                using var anchor = new FileStream(startPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                anchor.Write(Encoding.ASCII.GetBytes(((ReadLast()?.Seq ?? 0) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            catch (IOException) when (File.Exists(startPath))
            {
                // A concurrent starter (service and tray) or an interrupted earlier start already wrote it.
            }

            var seed = RandomNumberGenerator.GetBytes(32);
            FileStream? stream = null;
            try
            {
                stream = new FileStream(keyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (File.Exists(keyPath))
            {
                // Lost the creation race: adopt the winner's seed once it is fully written.
            }

            if (stream is null)
            {
                CryptographicOperations.ZeroMemory(seed);
                key = AdoptReceiptKey(keyPath);
            }
            else
            {
                try
                {
                    using (stream)
                    {
                        stream.Write(LocalSecretBox.Protect(seed));
                    }

                    LocalSecretBox.RestrictToOwner(keyPath);
                    key = Key.Import(ReceiptAlgorithm, seed, KeyBlobFormat.RawPrivateKey);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(seed);
                }
            }
        }

        // Fail closed: a key without its anchor would let the verifier treat stripped sigs as legacy.
        if (!File.Exists(startPath))
        {
            throw new InvalidOperationException("audit receipt key exists but its start anchor is missing");
        }

        // An existing .pub is never rewritten: one that differs from the key stays visible to the pin check (RECEIPT3).
        Directory.CreateDirectory(Path.GetDirectoryName(publicKeyPath)!);
        if (!File.Exists(publicKeyPath))
        {
            File.WriteAllText(publicKeyPath, PublicText(key));
        }

        return key;
    }

    private static string PublicText(Key key) => Convert.ToBase64String(key.PublicKey.Export(KeyBlobFormat.RawPublicKey));

    private static string? ReadTrimmed(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : null;

    /// <summary>
    /// Write-once copies of .start and .pub in <c>audit/pins</c>, made at first start and once on a log from a version without them;
    /// creating them appends a <see cref="PinsCreatedAction"/> record to the chain, and the checkpoint is written after it.
    /// Missing pins next to a checkpoint, or missing pins and checkpoint in a log holding the marker, are not recreated: that is
    /// tampering and <see cref="PinProblem"/> reports it.
    /// Limits (no copy outside the data folder): a log cut back to before the marker together with checkpoint and pins deleted, a log
    /// cut back to legacy unsigned records with the checkpoint deleted, an older checkpoint replayed with a log cut anywhere at or after its seq (the next write moves it forward), or an
    /// older consistent audit folder, is not caught. Between pin creation and the first write the folder is as unprotected as a
    /// pre-RECEIPT4 one (no marker, no checkpoint yet); with the pins kept, a log cut back to before the marker plus a deleted checkpoint is
    /// re-adopted by the next write.
    /// </summary>
    private void EnsurePins()
    {
        if (File.Exists(_checkpointPath))
        {
            return;
        }

        var pinsExist = File.Exists(_pinnedStartPath) && File.Exists(_pinnedPublicKeyPath);

        // Rare path (first start, one-time upgrade, or tampering): only here is the log scanned for the marker.
        if (PinsCreatedMarkerMayExist())
        {
            _pinsDeletedAfterMarker = !pinsExist;
            return;
        }

        if (!pinsExist)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_pinnedStartPath)!);
            WritePin(_pinnedStartPath, ReadTrimmed(_startPath) ?? "");
            WritePin(_pinnedPublicKeyPath, PublicText(_receiptKey));
        }

        // The constructor writes nothing to the log: the next Append writes the marker first, then the checkpoint covers both.
        _pinsMarkerPending = true;
    }

    /// <summary>True when the log holds the pins-created marker, or cannot be read or parsed (fail closed: pins are never recreated then).</summary>
    private bool PinsCreatedMarkerMayExist()
    {
        if (!File.Exists(_path))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                // A literal null line is skipped like ReadAll does: it cannot be a marker.
                // Strict reader: a repeated key could hide the marker behind a last-one-wins value, so it throws (fail closed).
                if (!string.IsNullOrWhiteSpace(line)
                    && JsonSerializer.Deserialize<AuditRecord>(line, VerifierJson) is { } record
                    && record.Action == PinsCreatedAction)
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return true;
        }
    }

    /// <summary>
    /// The checkpoint moves forward only from a trusted state: it is valid and not ahead of <paramref name="last"/> (equal seq needs the
    /// same Mac), or it is missing and no signed record exists yet. A cut tail or a deleted/forged checkpoint is left for Verify to report.
    /// Behind by more than one is allowed: service and tray each hold their own lock.
    /// </summary>
    private bool CheckpointMayAdvance(AuditRecord? last)
    {
        if (!File.Exists(_checkpointPath))
        {
            return last?.Sig is null;
        }

        if (ReadCheckpoint() is not { } cp || last is null || cp.Seq > last.Seq)
        {
            return false;
        }

        // Behind: the records from the checkpoint to last must form a real HMAC chain starting at the checkpoint Mac, or a cut tail
        // rewritten past it (or an old line replayed in front of the tail) is laundered.
        var window = ReadRecent((int)Math.Min(last.Seq - cp.Seq + 1, int.MaxValue));
        if (window is not [var first, ..] || first.Seq != cp.Seq || first.Mac != cp.Mac || window[^1].Seq != last.Seq || window[^1].Mac != last.Mac)
        {
            return false;
        }

        for (var i = 0; i < window.Count; i++)
        {
            var record = window[i];
            var expectedMac = Sign(record with { Mac = "" });
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(record.Mac), Encoding.UTF8.GetBytes(expectedMac))
                || (i > 0 && (record.Seq != window[i - 1].Seq + 1 || record.Prev != window[i - 1].Mac)))
            {
                return false;
            }
        }

        return true;
    }

    private static void WritePin(string path, string text)
    {
        try
        {
            using var pin = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            pin.Write(Encoding.ASCII.GetBytes(text));
        }
        catch (IOException) when (File.Exists(path))
        {
            // Never overwritten: a concurrent starter already wrote it.
        }

        LocalSecretBox.RestrictToOwner(path);
    }

    private string? PinProblem()
    {
        var pinnedStart = ReadTrimmed(_pinnedStartPath);
        var pinnedPublic = ReadTrimmed(_pinnedPublicKeyPath);
        if (pinnedStart is null || pinnedPublic is null)
        {
            return _pinsDeletedAfterMarker
                ? "mancano il checkpoint della coda e le copie fissate di audit-receipt.start/.pub, ma il registro dice che erano stati creati"
                : "mancano le copie fissate di audit-receipt.start/.pub";
        }

        if (ReadTrimmed(_startPath) != pinnedStart)
        {
            return "audit-receipt.start e' diverso dalla copia fissata";
        }

        return ReadTrimmed(_publicKeyPath) != pinnedPublic || pinnedPublic != PublicText(_receiptKey)
            ? "audit-receipt.pub e' diverso dalla copia fissata"
            : null;
    }

    /// <summary>The signature also covers the receipt start, so rewriting .start together with its pin breaks the checkpoint.</summary>
    private static byte[] CheckpointMessage(string start, long seq, string mac) =>
        Encoding.UTF8.GetBytes("rz-audit-checkpoint-v1|" + start + "|" + seq.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + mac);

    private string TrustedStart => _signedFrom.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Seq + Mac of <paramref name="record"/> signed with the receipt key (never the key itself), temp file + atomic replace.</summary>
    private void WriteCheckpoint(AuditRecord record)
    {
        var sig = Convert.ToBase64String(ReceiptAlgorithm.Sign(_receiptKey, CheckpointMessage(TrustedStart, record.Seq, record.Mac)));
        var temp = _checkpointPath + "." + Guid.NewGuid().ToString("n") + ".tmp";
        try
        {
            File.WriteAllText(temp, record.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + record.Mac + " " + sig);
            File.Move(temp, _checkpointPath, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }

        AdvanceAnchor(record);
    }

    /// <summary>
    /// Best effort and after the checkpoint: a store that cannot be written leaves the anchor behind the log, which Verify accepts (like a
    /// checkpoint one record behind), so an unavailable store never stops the audit; it is the READ side that fails closed.
    /// </summary>
    private void AdvanceAnchor(AuditRecord record)
    {
        try
        {
            if (_anchors is { } anchors)
            {
                anchors.Advance(record.Seq, record.Mac);
                _anchorLagging = false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // See the summary: behind is lawful and never blocks the audit, but it is made visible (AnchorLagging, Verify reason).
            _anchorLaggingLinePending |= !_anchorLagging;
            _anchorLagging = true;
        }
    }

    /// <summary>The anchor, or null when none is registered or recorded; false with the reason when the store cannot be read.</summary>
    private bool TryReadAnchor(out (long Seq, string Mac)? anchor, out string why)
    {
        anchor = null;
        why = "";
        if (_anchors is null)
        {
            return true;
        }

        try
        {
            anchor = _anchors.Read();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            why = "ancora del registro illeggibile: non si puo' verificare che il registro non sia stato tagliato";
            return false;
        }
    }

    /// <summary>The signed checkpoint, or null when it is unreadable or its signature does not verify.</summary>
    private (long Seq, string Mac)? ReadCheckpoint()
    {
        var parts = (ReadTrimmed(_checkpointPath) ?? "").Split(' ');
        try
        {
            return parts.Length == 3
                && long.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seq)
                && ReceiptAlgorithm.Verify(_receiptKey.PublicKey, CheckpointMessage(TrustedStart, seq, parts[1]), Convert.FromBase64String(parts[2]))
                ? (seq, parts[1])
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string Canonical(AuditRecord record)
    {
        string[] parts =
        [
            "v1",
            record.Seq.ToString(),
            record.At,
            record.Actor,
            record.Action,
            record.Outcome,
            record.Reason,
            record.Capability,
            record.RiskClass,
            record.AutonomyMode,
            record.NodeId,
            record.Detail,
            record.Prev,
        ];
        return string.Join('|', parts.Select(p => p.Replace("|", "¦")));
    }

    private static byte[] LoadOrCreateKey(string keyPath)
    {
        if (File.Exists(keyPath))
        {
            return LocalSecretBox.Unprotect(File.ReadAllBytes(keyPath));
        }

        var fresh = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(keyPath, LocalSecretBox.Protect(fresh));
        LocalSecretBox.RestrictToOwner(keyPath);
        return fresh;
    }

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
