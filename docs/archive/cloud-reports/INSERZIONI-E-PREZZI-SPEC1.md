INSERZIONI-E-PREZZI-SPEC1 — FATTO (RESTA: nulla; approvazione owner e riga d'indice al coordinatore)
Base 30400024 (task/LACUNE-BASE); ramo task/INSERZIONI-E-PREZZI-SPEC1; file `docs/superpowers/specs/2026-11-03-inserzioni-prezzi-design.md`, 23487 byte, solo documenti (git diff --stat: 1 file).
Comandi: lint-spec.py (--uses L3,L4,L12,L20,L23) exit 0 `SPEC OK` senza WARN; verify.ps1 -Stage build exit 0 `BUILD PASS: 0 errors, 0 warnings`; gitleaks scan exit 0 `no leaks found`. Stage fast e Slow non eseguiti (nessun codice toccato).
Revisori: `REVIEW revisore-codice: FINDINGS` (3 high, 5 medium) tutti corretti; `REVIEW revisore-sicurezza: APPROVE WITH FIXES` (H1-H3, M4, M5, low) tutti corretti nel commit finale. Nessuna ri-revisione dopo le correzioni.
Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-inserzioni-prezzi-design.md | INSERZIONI-E-PREZZI (VND): inserzioni oneste, prezzo da >=3 venduti simili, vendita legata all'incasso; bozza | 2026-11-03 |`
3 decisioni: VND-D1 prezzo solo da >=3 venduti con fonte/data, conti via CAL; VND-D3 pubblicazione mista (RPT Allowed + ETC GateToken, solo via ActionGateway); VND-D5 vendita Paid/Closed solo con ReceiptRef di RevenueDesk.
§11: 6 punti (VND-Q1..Q6) con A/B e p; OD1-OD13 e decisioni del capo non riaperte; la perdita 300 € resta nel mandato MAN (MAN-D7), mai nel codice.
Fonti: Reg. (UE) 2024/1689 (AI Act) art. 50, 2024; Reg. (UE) 2023/988 (GPSR) applicabile dal 13/12/2024; Etsy Creativity Standards 2024 (aggiornamento 2026 solo da fonte secondaria, da verificare); guida Fastweb eBay venduti (secondaria).
Codice: BudgetService.EvaluateSpend `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:218-258`; RevenueDesk, SpendGate, MandateStore, ActionGateway, DisclosurePolicy, IDrivingState non trovati da ref.ps1 (progetto).
Proposte ai confini (§10): CAL `Median` e moltiplicazione; metodi `RevenueDesk` per `ReceiptRef`; azioni `vendite.leggi_venduti`/`pubblica_inserzione`/`ribassa_inserzione` in RPT; `ChannelKind.Listing` in TRZ.
Conflitti con confini/sorelle: nessuno. Perché non nel bot: nessuno script nuovo.
