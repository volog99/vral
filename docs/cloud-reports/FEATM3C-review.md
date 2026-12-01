# FEATM3C - independent review (revisore-sicurezza)

Verdict: APPROVE
Head: 6da15865d8573fc27e5ef3416f5e34e068208498

Range: diff task/FEATM3B...task/FEATM3C over src and tests (commits 0fe925f, 6da1586). Spec: docs/cloud-reports/FEATM3C.md, "Spec (breve)"
(coordinator decision DEC-050 on FEATM3B finding 3). Read-only review: I traced the code by reading it and did not build or run anything.
Diff size for the cap: 134 lines (riuso excluded), under 400, so no Deroga is needed.

## Findings
None blocking, none optional.

## Criteria checked against code and tests
- Main slots capped at N-D boosted items. The main loop stops at `mainSlots` = N - D (MemoryUsageRules.cs:53, :63), so it can never
  hold more than N-D boosted items. Tested by `DiscoverySlots_FilledOnlyByNeverUsedItems`: 10 boosted items give 4 main entries.
  Note: because of that break, the `pushed++ >= mainSlots` check (:68) can no longer fire. It is redundant, not wrong.
- Discovery slots. They take only never-used items (no row, or uses <= 0, :40) that are relevant and not yet chosen, ranked by cosine
  (:77). For these items Boost = 0 (`Boost` returns 0 when uses <= 0 or there is no row), so cosine equals the final score. They stay
  empty, with no padding (`DiscoverySlots_NoNeverUsed_StayEmpty`), and uses = 0 counts as never used (`DiscoverySlots_ZeroUsesCountsAsNeverUsed`).
- An item used more than 30 days ago can still win a main slot: `Boost_UseOlderThanWindow_NoBoost` (b used 31 days ago, kept in main) would fail otherwise.
- Output ordered by final score (:82). Main takes a prefix of the (final desc, index) order with no skips, so every discovery item ranks
  after every main item. The sort is consistent and keeps main items first.
- Empty usage map gives the plain ranking. With no usage, main is the top N-D and discovery the next D, both in ranking order, which
  equals Take(N). Tested at unit level (`EmptyUsage_SameOrderAsPlainRanking`) and at service level (`EmptyUsage_SameOrderAsPlainRanking_ViaService`).
- No item counted twice. The `taken` set (:77) excludes main items from discovery. Dropping it would duplicate the top item in the
  empty-usage test, so that test catches the regression.
- Whole usage table read. MemoryService.cs:458 calls UsageSince(DateTimeOffset.MinValue), which formats as
  "0001-01-01T00:00:00.0000000+00:00" (no throw; the query stays parameterized). `Service_DiscoveryUsesFullUsageTable` tells the
  full-table read apart from a windowed read: with only the 30-day window, the item used 60 days ago (cosine 1.0) would look never
  used and take a discovery slot.
- Failed usage read. The catch returns an empty map, so every item counts as never used, nothing is boosted, and the block is the
  plain ranking (spec; `UsageReadFails_NoBoostBlockStillBuilt`).
- FEATM3B tests under the new rule. I traced Boost_RecentUseRaisesItem, Boost_UseOlderThanWindow_NoBoost and both DiscoveryShare_*
  tests: each gives the same expected lists.

## Sound
No change to auth, routes, the audit, writes or the rest proposal. Untrusted items are still shown only under the unverified header;
discovery gives them no added trust.
