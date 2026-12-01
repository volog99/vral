# Review FEATO3 (revisore-sicurezza)
Head: c334916ac39bdf6052330f91cba061186cea54d8
Verdict: APPROVE
Range: task/BATCH1128A...task/FEATO3. Round 1 (at 95bae2e) asked for changes; round 2 checks only the fix commit c334916.
Targeted run at c334916: DriftSentinelTests|ActionCardSourceTests -> TEST PASS, Passed 27, Failed 0 (8+19 facts; log /tmp/ryzhuk-verify-20261128-004340.log).

## Round 2
1. FIXED - criterion 5 (answers without tokens left out of the mean). DriftSentinelTests.cs Token_threshold now puts 30 missing + 30 zero-token ok local answers in EVERY base day.
   Traced: drop `.Where(n => n > 0)` (DriftSentinel.cs:130; OutputTokens returns 0 for missing, :139-140) -> base mean 500/65 = 7.7, last 100 >= 2x -> drift:tokens -> Assert.DoesNotContain red.
   If only one of the two (missing or zero) were counted -> base 500/35 = 14.3 -> still a signal -> red. Error rate is unaffected (2/160 base vs 2/100 last).
2. FIXED - criterion 3 (`cancelled` does not count). Last day 7 failed of 100 + 40 cancelled, base 2%; asserts the single signal "dal 2% al 7%".
   Traced against thresholds (RatioThreshold 2.0, ErrorPointsThreshold 5.0, DriftSentinel.cs:53): cancelled counted as a sample -> 7/140 = 5% (+3) -> no signal -> red;
   cancelled counted as an error -> 47/140 -> text "al 34%" -> red. 7.0-2.0 = 5.0 exact in double, so it is deterministic.
3. CORRECT - ActionCardSource.cs:215-233. The local try/catch around Evaluate catches everything except OCE and logs only `ex.GetType().Name` (no exception object, no message).
   The hidden-type skip (`_feedback?.List().Any(Type == Drift && Value == Hide)`) matches ApplyFeedback (:99-106, one value per type, Hide drops), so a card is never hidden that ApplyFeedback would show.
   A failing feedback read stays in the outer try, as it already did in ApplyFeedback (no new path).
   Test Failing_span_store_drops_only_the_drift_cards: DROP TABLE trace_spans (EnsureSchema runs only in the ctor, SpanStore.cs:50) -> SqliteException.
   Mutations traced: no local try -> outer catch -> window null -> Assert.NotNull red; log ex.Message -> contains "trace_spans" -> red; pass ex to the logger -> Assert.Null(entry.Exception) red;
   no hidden skip -> hiddenLogger gets one entry -> Assert.Empty red.
4. CONFIRMED test-only - Scenario.Flush is in tests only; `git diff --stat 95bae2e c334916 -- src` = ActionCardSource.cs only.
   Flush copies SpanStore.Insert (SpanStore.cs:53-69): the same INSERT OR REPLACE, the same "O" UTC timestamp and the same JsonSerializer of the attributes. Parent is always null in the test spans, so it is equivalent.
   Side effect: DriftSentinelTests now run in ~0.1 s each, so round-1 note 5 (70 s fast stage) is resolved.

## Still optional from round 1 (not blocking)
- Note 4 (cost at the 100000-row cap) is partly mitigated: the scan is now skipped when drift is hidden. The full-row materialisation when it is shown is unchanged, bounded and owner-only.

## Checklist
production defaults ok | secrets/text absent ok (type-only log asserted) | failure path ok (ListSince throw now tested) | red-capable: criteria 3, 5 and the local try now each have a failing mutation | test-only helper ok.
New finding class (round 1): "exclusion assertion placed where inclusion would move the metric away from the threshold (vacuous negative test)".
