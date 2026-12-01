# Audit storage growth - design note (QUALFIX1 S7, audit row R11)

Status: design for the QUALFIX1 S7 slice. Date 2026-10-17.

## Problem
- `audit_replica_queue` (SQLite) keeps every row forever, sent rows included, and has no index for `ListDue` / `CountPending`.
- `AuditLedger` (`audit.jsonl`, HMAC chain, append-only) is read whole by `ReadLast()` at every start, and by `ReadAll()` in `AutonomyHistoryService` and `MorningSummaryService`; the file never rotates.

## Invariants that must not change
- The chain format (`v1` canonical form, `Prev`/`Seq`/`Mac`) and `Verify()` semantics stay as they are. No line of the ledger is deleted, truncated or rewritten (`RetentionCenter` states the audit is never deleted).
- Replica rows that are not yet sent are never purged.

## Decision
1. Replica queue (safe, no chain impact):
   - Index on `(sent, next_attempt_at)` and on `sent_at`.
   - `AuditReplicaStore.PurgeSentBefore(cutoff)` deletes only `sent = 1` rows older than a cutoff (default 30 days, constant, tested at the real value). Called from the existing send loop at most once per day; the purge count is written to the audit ledger (`audit_replication.purge`, outcome allow) - a failure is audited, never fatal.
2. Ledger reads (no format change):
   - `ReadLast()` reads only the file tail (backwards in 4 KiB blocks to the last complete non-empty line), so start-up cost no longer grows with the file. A torn last line keeps today's behaviour (the same exception / re-anchor path), covered by a test.
   - New `ReadRecent(int maxRecords)` returns the last N records via the same backwards read; `AutonomyHistoryService` and `MorningSummaryService` use it where they only need recent records (bounded window, documented). `ReadAll()` stays for full-history callers; `Verify()` stays a streaming full scan (on demand only).
3. Deferred, needs an owner decision: size-based rotation of `audit.jsonl` into sealed segments with a chain anchor. It would not delete data, but it changes the on-disk layout that the "append-only, never shortened" evidence statement describes, and after items 1-2 the remaining cost (a linear on-demand `Verify`) does not justify the risk. Growth estimate to decide later: about 400 bytes per line, 1M lines about 400 MB.

## Tests (red first)
- Purge: sent rows older than cutoff go, newer sent rows and every unsent row stay; ListDue/CountPending results unchanged; the schema has the indexes.
- `ReadLast`/`ReadRecent` on a large generated ledger equal the full-scan results; a torn last line and a file without trailing newline; `Write` after a restart continues the chain and `Verify()` stays ok.
- Consumers return the same answers as before on a small ledger.
