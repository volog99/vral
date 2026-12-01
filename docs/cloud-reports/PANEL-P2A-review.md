# PANEL-P2A: independent security review (revisore-sicurezza)

Verdict: APPROVE
Head: 4faf8abc1252e056187b4deff53edac529c76b5d

Range: diff task/BATCH1128B...HEAD (845cc7d6, 4faf8abc). Reviewer is not the author.

## Evidence
- Scratch copy of HEAD (archive export, outside the worktrees), scripts/verify.ps1 -Stage build BUILD PASS 0 warnings; -Stage test -Filter FiloPanelBrowserTests|PanelShellBrowserTests|ChatEndpointsTests plus one throwaway review test: Passed 90, Failed 1 (the throwaway test, which fails on purpose with Assert.Fail("REPORT ...") to print what it observed). Log: /tmp/ryzhuk-verify-20261128-025916.log.
- Throwaway browser test (scratch only, not committed) observed: calls=[press,release] hintOff=block hintOn=none filoInertWhileOpen=True focusAfterClose=chInput estopFilo=true | block | Accendi il microfono in Sistema · Voce | "".
  It shows: a synthetic pointerdown/pointerup on #vcTalk while the mic is off sends no /voice/press (guard ChatPanel.cs:145). Turning on #vcMic in the Sistema lens enables #vcTalk. After Esc the sheet is inert again, and Space on #vcTalk in the Filo sends exactly one press and one release. The Filo is inert while the lens is open. Focus goes back to #chInput.

## Checked and sound
- The new text sink #chModel uses textContent only (DashboardEndpoints.cs refreshStatus). The hostile-model browser test is real: an innerHTML regression would fail it on both the text equality and the img count. No innerHTML/markup sink was added. ChatPanel.Script still passes the forbidden-sink scan (ChatEndpointsTests.cs:592).
- Placeholder Replace order (DashboardEndpoints.cs:66-68): every spliced value is a compile-time constant. No Panels/*.cs constant contains any <!--X--> or /*X*/ placeholder (grep: no match). DisplayName is HTML-encoded and replaced later at render time (DashboardEndpoints.cs:31). So the content of one panel cannot be injected into another placeholder.
- CSP and nonce are unchanged (DashboardEndpoints.cs:40-41). No inline style or handler was added. No token reaches storage or the URL. No new route.
- The moved #voce and #profilo sections sit inside #lens-sistema[inert]. The existing PanelShellBrowserTests.Closed_sheet_has_no_tab_stops covers them. Deep links #voce/#profilo open Sistema, and #chat closes it (tested). The new ids do not collide with other ids.
- Push-to-talk while the mic is off: blocked in the client (vcPress checks disabled) and refused by the server (microphone_off). Verified above.

## Findings (all low, non-blocking)
1. LOW, correctness, introduced here: during an emergency stop the composer tells the owner to turn on a mic that is already on.
   - Code: ChatPanel.cs:29 (.vc-talk:not(:disabled)+.ch-hint{display:none}), ChatPanel.cs:50, ChatPanel.cs:140/142.
   - Scenario: GET /capabilities/voice-microphone returns {enabled:true, emergency_stop:true}. vcBlocked disables #vcTalk, so the hint «Accendi il microfono in Sistema · Voce» shows while #vcMic is already checked. #vcStatus is empty (vcLoad clears it), and it sits in the closed lens anyway. The Filo gives the wrong next step and never states the real reason. Observed: estopFilo=true | block | Accendi il microfono ... | "".
   - The server still enforces the stop, so this is not a bypass.
   - Fix: in vcSync, set the hint text from the cause (vcBlocked gives «Arresto di emergenza attivo.»). Show refusals from vcSend/vcOnChunk (they go to #vcStatus, inside the lens) in the composer too.
2. LOW, test gap on a brief checklist item: no committed test covers the path across lenses.
   - Code: FiloPanelBrowserTests.cs:167. Talk_button_is_disabled_until_the_microphone_is_on asserts only the initial disabled state.
   - Scenario: a regression that leaves #vcTalk disabled forever (vcSync not run after the switch moved), or one that drops the disabled guard in vcPress, still passes. The throwaway test above shows the current code is correct.
   - Fix: extend the test. Mic on in #voce, close the lens, #vcTalk enabled and the hint hidden, Space sends /voice/press. Also: pointerdown while off sends no request (use page.RouteAsync to fulfil /capabilities/voice-microphone and /voice/*).
3. LOW, test gap on a spec «Casi limite» item: the phone case has no assertion that the whole page does not scroll.
   - Code: FiloPanelBrowserTests.cs:88-99. Only the desktop test checks scrollHeight <= innerHeight.
   - Fix: add the same assertion to the 390x844 test.

New finding class for RECURRING-FINDINGS: status hint keyed on :disabled when the control has more than one cause for being disabled (the owner gets the wrong reason and the wrong next step).
