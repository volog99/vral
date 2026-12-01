## ESITO: COMPLETATO
✅ 7  🟡 0  🔴 0 — FATTO: spec PED (29292 byte); RESTA: niente
## SERVE DA TE
Niente da decidere ora; 4 punti PED-Q1..Q4 in §11 (fonte scontrini, finestra abbinamento, chi spedisce il reclamo, formato nota spese)
## COSA È CAMBIATO
base f6981e95 → head 5895a57; +1 file docs/superpowers/specs/2026-11-02-pedaggi-carburante-design.md (src/tests non toccati, DOCUMENTATION_INDEX non toccato)
Riga d'indice proposta: | PED pedaggi EETS, carte carburante, riconciliazione scontrini/note spese | docs/superpowers/specs/2026-11-02-pedaggi-carburante-design.md | bozza |
Decisioni: PED-D1 legge e riconcilia, ogni pagamento via MAN (L8); PED-D2 abbinamento deterministico con IExactCalculator (L4); PED-D10 documento grezzo letto solo da modello locale
## VERIFICHE
lint-spec --uses L4,L8,L31: SPEC OK (0 WARN) · verify -Stage build: exit 0, 0 errors 0 warnings · -Stage fast: exit 0, 8441 passati · gitleaks: no leaks
ℹ️ Classi Slow non eseguite (cloud). ref.ps1: BudgetService.EvaluateSpend :218-258, ActionOrigin :3-34, AuditLedger :16-894; ITripContext/IExactCalculator non esistono (FRO/CAL)
Fonti: L. 207/2024 c.81 (2024); Dir. (UE) 2025/516 ViDA (2025); CE «Road charging» su Dir. 2022/362 CO2 (2024); vejafgifter.dk pedaggio DK (2025); Dir. 2019/520 solo base
## REVISIONE
revisore-codice: APPROVE (4 bassi, 2 corretti, CancellationToken al piano) · revisore-sicurezza: CHANGES REQUESTED → APPROVE dopo correzioni (1 alto, 3 medi, 2 bassi)
Aperto (basso): flag di fiducia di ImportContext impostati dal codice nel piano. Proposte §10: Co2Class in VehicleProfile (FRO, L31), Sum con segno (CAL, L4)
