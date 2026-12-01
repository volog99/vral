# TRASPARENZA-TERZI-SPEC1 — rapporto
FATTO: spec scritta, 2 revisioni, fix applicati. RESTA: nulla di bloccante. Base 2e1c14b2, head = ultimo commit di task/TRASPARENZA-TERZI-SPEC1 (git log).
- File: docs/superpowers/specs/2026-11-02-trasparenza-terzi-design.md (18,6 KB, 1 file, solo documenti; DOCUMENTATION_INDEX non toccato).
- `python -I scripts/lint-spec.py … --base 2e1c14b2 --owns L12 --uses L30` → exit 0, `SPEC OK`, nessun WARN.
- `scripts/verify.ps1 -Stage build` → exit 0, `BUILD PASS: 0 errors, 0 warnings`. Test fast/Slow: non eseguiti (nessun codice).
- Codice (ref.ps1): `ChatService.AnswerSystemPrompt` ChatService.cs:34-37; `EgressSanitizer` Egress/EgressSanitizer.cs; `OriginChannel` Enums.cs:19-38.
- Fonti (da verificare, mai prese per fatto): Reg. UE 2024/1689 (AI Act) art. 50, 2(10), 99, 113; L. 132/2025; Code of Practice marcatura contenuti generati (bozza 2025); C2PA; RFC 3834.
- Riga #22: L12 mia (`DisclosurePolicy`), L30 letta (`ITranslator`); EQU C12 non toccata; §10 «rischia» su art. 50 e uso personale; §7 test «primo messaggio a un terzo ⇒ dichiarazione presente».
- Decisioni: TRZ-D1 dichiarare sempre; D2 frase inserita dal codice (guardia, ultimo passo, audience derivata dall'indirizzo); D8 il corpus può solo aggiungere.
- §11: TRZ-Q1..Q5 con A/B e p (0,75/0,70/0,85/0,65/0,60); nessuna OD riaperta.
- Revisori: revisore-codice APPROVE WITH FIXES (incoerenza «sempre» vs corpus: corretta); revisore-sicurezza APPROVE WITH FIXES (H1 corpus, H2 audience falsa: corrette; M1-M3, L1-L3 applicate).
- Proposte per il coordinatore: assegnare `ChannelKind` (usato da L1, nessuna riga); capacità «messaggio a terzi»; classe di ricorrenza «etichetta di sicurezza fornita dal chiamante».
- Riga d'indice proposta: `| docs/superpowers/specs/2026-11-02-trasparenza-terzi-design.md | Carlo dichiara di essere un'AI ai terzi (L12, AI Act art. 50), bozza |`
- Conflitti con confini/sorelle: nessuno.
