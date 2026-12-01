## ESITO: ✅ spec MAN scritta, 7 criteri verdi, entrambi i revisori APPROVATO.
## SERVE DA TE: 🟡 rispondere a MAN-Q1..Q3; il coordinatore sceglie sulla riga d'indice (conflitto sotto).
MANDATO-SPESA-SPEC1 — FATTO: spec docs/superpowers/specs/2026-11-02-mandato-spesa-design.md (28532 byte, 15 sezioni "## ") + 1 riga in docs/DOCUMENTATION_INDEX.md. RESTA: niente (solo documenti).
Base origin/task/LACUNE-BASE 753e8434 (contiene 2bb8cf5a del brief); head: commit di questo rapporto su task/MANDATO-SPESA-SPEC1.
Comandi: verify.ps1 -Stage build exit 0 "BUILD PASS: 0 errors, 0 warnings"; -Stage fast -NoRestore "Passed! Failed 0, Passed 8441, Skipped 34"; cloud-gitleaks scan "no leaks found". Classi Slow non eseguite (nessun codice toccato).
Diff --stat: DOCUMENTATION_INDEX.md +1; 2026-11-02-mandato-spesa-design.md +~290 (nuovo).
Decisioni: MAN-D1 sede unica (L8) con §10 «da sostituire in VER §9.3/ECO MandateStore/STR»; MAN-D3 SCA mai all'agente (solo approvazione nell'app della banca); MAN-D4 beneficiario verificato (VoP «Match» o origine TLS) o niente pagamento; MAN-D9 firma ricontrollata all'uso, prova monouso.
Codice (ref.ps1): BudgetService.EvaluateSpend BudgetService.cs:218-258; SpendEvaluation BudgetModels.cs:111; ActionOrigin ActionOrigin.cs:3-34; MandateStore/ActionGateway/SpendGate assenti.
Fonti: Google «Donating AP2 to the FIDO Alliance» (AP2 v0.2, 2026); Reg. (UE) 2024/886 VoP (2024); EPC VoP Scheme Rulebook (2024-2025); accordo provvisorio PSR/PSD3 (2025, testo da verificare).
§11: MAN-Q1 durata default (A 30 gg, p 0,6); MAN-Q2 quasi corrispondenza VoP (A niente pagamento, p 0,65); MAN-Q3 Human Not Present (A per categorie a basso rischio con fiducia, p 0,55). Nessuna OD riaperta.
VERDETTO revisore-codice: APPROVATO (solo low, corretti: tabella, PaymentMandate, Q1/Q3).
VERDETTO revisore-sicurezza: DA CORREGGERE (2 high) → corretti → APPROVATO al ricontrollo; medium «ricevuta monouso all'iniettore» e i low corretti dopo il ricontrollo (non ri-rivisti).
Conflitto: LACUNE-comune vincolo 10 vieta di toccare DOCUMENTATION_INDEX, il brief (criterio 7) la chiede: riga aggiunta, il coordinatore decide.
Riga d'indice: `docs/superpowers/specs/2026-11-02-mandato-spesa-design.md` | Spending mandates (MANDATO-SPESA-SPEC1, LACUNE #15) ... | proposed.
Nuove classi per RECURRING-FINDINGS (proposte del revisore): «concesso all'attivazione, fidato all'uso»; «controllo non legato all'effetto»; «token d'effetto non monouso al sink».
Perché non nel bot: nessuno script nuovo proposto.
