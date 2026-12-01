# FEATM3B - independent review (revisore-sicurezza)

Verdict: APPROVE
Head: 15e73e35738e2710445c69eeb3cc5693c9f17d38

Final verdict after round 2. Round 1 (head c001dfa590fe87e127e83186ef5cdb7442812fcc) ended with REQUEST_CHANGES and is kept below as history.
Read-only review; nothing was built or run by the reviewer.

## Round 2 (head 15e73e3, commit 15e73e3 only)

The commit adds only 29 test lines to tests/Ryzhuk.Assistant.Tests/Memory/MemoryUsageRestTests.cs; no production change.
- Finding 1 closed: `RestProposal_SkipsArchivedAndInvalidatedItems` seeds a 200-day-old item archived through `MemoryService.Archive`
  (state "archived") and one invalidated through `MemoryStore.Invalidate`, which sets only `invalidated_at` and leaves state "active".
  Each item checks one predicate of MemoryStore.cs:998, so dropping either predicate breaks the exact-list assertion.
  This matches the mutation report of the implementer.
- Finding 2 closed: `RestProposal_ListsUntrustedRuleAndPlainPreference_NotThePinnedRule` lists an old `regola` with source
  `web+untrusted` (`MemoryTrust.IsUntrusted` = suffix `+untrusted`, MemoryModels.cs:80-85) and an old trusted `preferenza`, and still
  excludes the trusted pinned regola. Widening the pinned filter (MemoryStore.cs:1007) to any regola or any preference breaks it.
  The expected order 200d, 150d, 120d (last use), 100d (never used) matches oldest first.
- Finding 3 (spec-level block shrink) goes to the owner as a decision, per the coordinator; it is not an implementation defect.
- Deroga: the last commit above the base again carries a `Deroga:` line (prepr.ps1:230 reads it); the reason still holds. The figure
  (~540) still understates the prepr count, which is now 613 because docs/cloud-reports (this file included) count; non-blocking.

## Round 1 (history, head c001dfa590fe87e127e83186ef5cdb7442812fcc, outcome REQUEST_CHANGES)

Range: diff task/BATCH1128A...task/FEATM3B over src and tests (base 470aea5). Spec: docs/cloud-reports/FEATM3B.md, "Spec (breve)".

Blocking in round 1:
1. Test gap, rest-proposal state filters (spec: "ricordi attivi, non invalidati"). MemoryStore.cs:998 filters
   state = active AND invalidated_at IS NULL, but no test seeded an archived or invalidated old item; losing a predicate would
   re-list archived items (their DELETE then NotFound) or list invalidated ones, with no test failing. (Closed in round 2.)
2. Test gap, the "pinned" definition (spec: "fissato = preferenza regola di fonte fidata"): only the excluded half (trusted
   regola) was tested; widening to any regola/preference would hide untrusted regole or plain preferenze silently. (Closed in round 2.)

Non-blocking in round 1:
3. Spec-level effect (medium, spec-conformant). Every block item is recorded as used (MemoryService.cs:1091). With the default
   RelevantItems 6 (MemorySettings.cs:15), maxPushed is 4 (MemoryUsageRules.cs:46), and pushed items beyond 4 are skipped
   (MemoryUsageRules.cs:61). The discovery slots stay empty when no unboosted relevant item exists. A topic with exactly 6 relevant
   decisions gets 6 on turn 1 and 4 on every later turn for 30 days. The spec ("se mancano, restano vuoti") mandates it, but it
   contradicts "i ricordi usati salgono un poco". Owner decision: should unfilled discovery slots fall back to the next pushed items?
4. Deroga (c001dfa): reason accepted (production about 191 lines, tests 324, 515 = src+tests); the figure understated the prepr count
   (537, since prepr.ps1 excludes only docs/process/riuso/); any later commit must repeat the Deroga line.

Checked and sound in round 1: these checks still hold at round 2 because there is no production change.
- Auth: owner bearer (401 tested) plus the service-side owner-origin check (403 tested); the deny audit holds ids/origin only.
- TrustRouteTable: the MemoryRead row is present.
- No writes: no audit or write on success.
- SQL: parameterized.
- Pinned filter and cap: there is no SQL LIMIT; the 50 cap is applied in C# after the pinned skip (MemoryStore.cs:1004-1010), so no
  valid candidate is dropped.
- Text: cut to 120 characters, invisible characters stripped.
- archive_route: points at the archiving DELETE facade (D6).
- Boost: capped at MaxBoost; MinRelevance applies to the pure cosine; the 30-day window agrees between SQL and C#.
- Empty usage table: the order is identical to before (tested at unit and service level).
- Usage read failure: gives the plain ranking (tested).
- Search path: untouched.
