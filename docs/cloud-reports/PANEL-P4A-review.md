# PANEL-P4A review (revisore-sicurezza, independent, read-only)

Verdict: APPROVE
Head: 3e185d03e7f0a2539d270222b1fade4247f0b3d8

## Scope
- Round 1: task/PANEL-P2C...3ff358e4.
- Fix round 1: 3360c07f..HEAD. Commits: 8be65636 (red tests) and 3e185d03 (fix).
- The branch was rebased onto task/BATCH1128E. The task's src/tests patch is identical before and after the rebase: comparing task/PANEL-P2C...3ff358e4 with task/BATCH1128E...761da470 shows only index lines changed.

Evidence: scripts in /tmp/claude-0/-home-user-RyzhukAssistant/356ad492-0028-5101-898a-ee77f7d5e06e/scratchpad/p4a/ (repro.js, repro2.js, real.js).
- real.js runs the page from a temp host (throwaway RYZHUK_ASSISTANT_DATA and port 18947, stopped afterwards).
- Chromium at 390x844 with HasTouch, the same context as the new test.
- Variant «served»: the page exactly as built at HEAD.
- Variant «mutant»: the old behaviour injected at runtime (a pointerdown close on #pal, and a repeat Enter that sends).

## Round-1 findings and resolution

### F1. MEDIUM: a touch tap on the backdrop pressed the control underneath. RESOLVED.
- Was: PalettePanel.cs:107 closed the palette on pointerdown, then the tap's click went to the control under the finger. A waiting proposal's Conferma sent POST /chat/proposals/{id}/confirm.
- Fix: PalettePanel.cs:107 now closes on a click whose target is #pal. There is no other press-to-close path: the only mousedown left is the preventDefault on options, which keeps focus. Esc and Ctrl K are keyboard-only.
- Real page, served: the touch tap closes the palette and makes 0 /confirm requests. Mouse click on the backdrop closes it, and Esc closes it with focus back on #chInput.
- Real page, mutant: the same steps make 1 /confirm request, so the new test is red on the old behaviour.
- New test: Touch_tap_on_the_backdrop_closes_without_pressing_what_is_underneath. It is real:
  - HasTouch context;
  - a waiting proposal card from a routed GET /chat;
  - it asserts the tap point is outside the dialog box;
  - Touchscreen.TapAsync, then it asserts the palette is closed and no /confirm request was made.

### F2. LOW: a held Enter on «Chiedi» sent the message. RESOLVED.
- Fix: ChatPanel.cs:168 still prevents the default on Enter but calls chSend() only when the keydown is not a repeat. A first Enter still sends, as before.
- Real page: served makes 0 POST /chat and #chInput keeps «quanto ho speso». Mutant makes 1 POST.
- New test: Held_Enter_on_Ask_does_not_send. It presses Enter down twice on the Ask entry (the second is a repeat), then asserts the value is kept and no POST /v1/assistant/chat was made.

## Gate
- verify.ps1 -Stage test -NoRestore -Filter PaletteBrowserTests with RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium: TEST PASS.
- Summary line: Failed: 0, Passed: 12, Skipped: 0, Total: 12. The run includes both new tests.

## Deroga in 3e185d03 (diff over the 400-line cap): accepted
- Measured on task/BATCH1128E...HEAD:
  - 511 lines in total;
  - 453 lines without the review file;
  - 435 lines without the review file and docs/process/riuso/PANEL-P4A.md. That matches the 435 the message states for the slice's code and tests.
- Without the 42 test lines this review required, the slice is 393 lines, under the 400 cap. The excess comes only from mandated regression tests, so the deroga is justified.

## Checked and sound (unchanged since round 1)
- textContent only, and no network calls.
- CSP nonce and the single script intact.
- Ctrl/Cmd K and slash behave as the spec asks.
- Esc closes only the top layer; inert and focus return are correct.
- The emergency-stop hold is unaffected.
- C1 cannot hide a waiting proposal's Conferma.
- The C1 and C2 tests are real.
