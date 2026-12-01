# PANEL-P2C review (revisore-codice, read-only)

Verdict: APPROVE
Head: c0a82584b2402d28fba658a6eaedc84a1eab615b

Checked: ChatPanel.cs diff, FiloPanelBrowserTests diff, ChatService.ConfirmProposalAsync. FiloPanelBrowserTests run: Passed 31, Failed 0.

## Blocking
None.

## Minor (optional)
1. minor, ChatPanel.cs chRender (line ~143) + ChatService.cs:299. The confirm reply turn is stored with proposal_id AND mission_id. After a reload (always done after confirm) that turn also renders a second «Piano da confermare» card (state confermato, same steps/repository) under the "Missione creata" text, so the confirmed plan shows twice. Not a safety problem (mission_id forces confirmed, no button); the old code also repeated steps there. Fix if wanted: in chRender skip the card when t.mission_id is set and the proposal has another earlier turn, or render the card only for turns without mission_id.
2. minor, test quality. Morning_time_is_a_dash_when_generated_at_is_not_a_date, the chip-click theory and the generated_at path exercise code that already existed (moTime), so they pass on the old code. The brief asks for a mutation proof for those; I did not see one in the diff (the report should carry it).

## Declared deviations
- Reloaded proposal turn missing from proposals[] gives «stato sconosciuto», no button: fail-closed, accepted.
- Reload before the system message in the confirm catch: correct (chRender does replaceChildren, so the message pushed afterwards survives); card.isConnected guard avoids touching a detached card; if the reload fails the card is unlocked and can retry.
- Reply bubble no longer has Repository/steps/Missione pills for proposals: card covers them; intent pill and job pill still present for all replies, mission pill kept when no proposalId.

## Checks that held
- One POST per click: chConfirm guards on d.busy, and chPropFill replaces the button with a disabled one before a second click lands. Button exists only when state is awaiting_owner_confirmation (missionId forces confirmed; unknown, null, non-string and prototype keys such as "toString" are fail-closed via Object.hasOwn).
- chPost still adds the owner origin headers. All server text via textContent / createElement; hostile test proves no img and 12-step cap.
- B3: moGood true only after a "ready" render; a failed refresh keeps the card and shows chMoErr; a later success hides it (moShow); first-load failure unchanged.
