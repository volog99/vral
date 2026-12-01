# REGISTRO-PROVENIENZA-SPEC1 — FATTO (RESTA: niente)
Base 30400024 (task/LACUNE-BASE); head: vedi il commit di task/REGISTRO-PROVENIENZA-SPEC1. Solo documenti.
- lint-spec (--owns "" --uses L3,L12,L23): exit 0, `SPEC OK`, nessun WARN. Spec 17121 byte (tetto 30720).
- verify.ps1 -Stage build: exit 0, `BUILD PASS (152.8s): 0 errors, 0 warnings`. Fast e Slow non eseguiti (nessun file src/tests).
- File: docs/superpowers/specs/2026-11-03-registro-provenienza-design.md (nuovo); `git diff --stat 30400024`: 1 file, solo spec e questo rapporto.
- Codice localizzato con ref.ps1: RyzhukOsMemoryCandidate RyzhukOsAdapterModels.cs:218-248; ActionOrigin ActionOrigin.cs:3-34; EgressSanitizer EgressSanitizer.cs:11-559; nessun Provenance* esistente.
- Fonti: AI Act Reg. UE 2024/1689 art. 50 (2024); L. 132/2025 art. 25 (2025); USCO Copyright and AI Part 2 (2025); C2PA spec 2.x (2024-2025); bozza Code of Practice UE sulla trasparenza (2025-2026, da verificare).
- Decisioni: registro = kind `provenance` di P11 (L23), sidecar JSON derivato; cancelli fail-closed (numero senza fonte, asset senza licenza); campi di licenza e sblocco solo da OwnerCommand (PRV-11).
- §11: PRV-Q1..Q3 con A/B per esteso e p; nessuna OD riaperta.
- Revisione: REVISORE-CODICE: OK (3 minori applicati). REVISORE-SICUREZZA: 2 high (sidecar che ignora Access; licenza da contenuto non fidato) corretti in PRV-10/11/12 e nei test; non rivisti una seconda volta.
- Perché non nel bot: nessuno script proposto fuori da rz.
- Riga d'indice proposta: `docs/superpowers/specs/2026-11-03-registro-provenienza-design.md` — REGISTRO-PROVENIENZA (PRV, #144): registro unico di provenienza sopra P11; bozza.
- Riga per la tabella delle 64 spec: `| ? | 144 | REGISTRO-PROVENIENZA | PRV | registro-provenienza | nuova; legge L3, L12, L23; serve #121, #123, #135, #140, ECO-D10 |` (la serie degli affari, non delle 64: conferma del coordinatore).
- Aperti: proposta in §10 punto 5 (riga nel catalogo dei kind P11); classi per RECURRING-FINDINGS suggerite dal revisore: sidecar che aggira la classe d'accesso; campo di autorizzazione impostabile da origine non owner.
