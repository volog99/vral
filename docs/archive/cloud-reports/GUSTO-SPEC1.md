# GUSTO-SPEC1 — rapporto cloud
## ESITO: ✅ spec `docs/superpowers/specs/2026-11-02-gusto-estetica-design.md` scritta (bozza) + riga 79 in `docs/DOCUMENTATION_INDEX.md`. Base task/UMANO-BASE c6a1d4a, head spec 2c11bee.
## SERVE DA TE: 🟡 rispondere ai punti aperti GP1 autonomia delle ipotesi, GP2 esplorazione musica/cibo, GP3 criteri estetici di Carlo, GP4 confine con TEORIA-MENTE, GP5 allergie nel caveau.
Criteri: 1 15 sezioni `## `, 22839 byte; 2 simboli via ref.ps1 (`PreferenceClasses` MemoryModels.cs:13-24, `MemoryService.Promote` MemoryService.cs:205-254); 3 cinque fonti esterne legate a G3/G4/G6/G7/G8; 4 sorelle citate con ramo e sezione; 5 §3 `EvidenceIds`+`Why`, §7 `TastePreference_WithoutSource_IsRejected`; 6 §8 confine dell'analogo, §11 A/B e previsione; 7 riga dell'indice trovata.
Comandi: verify.ps1 -Stage build exit 0 «BUILD PASS: 0 errors, 0 warnings»; cloud-gitleaks.sh scan exit 0 «no leaks found». -Stage fast -NoRestore exit 0 «Failed: 0, Passed: 8441, Skipped: 34».
File: DOCUMENTATION_INDEX.md +1; gusto-estetica-design.md +238.
Decisioni: G1 nessun deposito nuovo (preferenze = memorie `preference`, prove in una tabella derivata); G2/G3 ogni preferenza ha una fonte e il «perché» si costruisce dalle prove, con link; G10 Carlo applica da solo un'ipotesi solo con 5 prove fidate, fiducia ≥ 0,7 ed effetto reversibile.
Fonti: PrefEval (2025), PersonalLLM (2024), Wang e altri LLM Interest Exploration (2024), Turpin e altri (2023), Sharma e altri Sycophancy (2023).
Conflitti: la mappa dice che `ProfileStore` tiene le preferenze dell'owner, ma il codice mostra che tiene il profilo di Carlo (correzione per il coordinatore). TEORIA-MENTE non è pubblicata: il confine è «da verificare».
revisore-codice: VERDICT: APPROVE (4 low: 3 corretti, STR §6.6 non aperto).
revisore-sicurezza: VERDICT: APPROVE dopo le correzioni (1 medium sulla fiducia delle prove e 3 low, tutti corretti in 2c11bee).
Aperti: classificatore «salute» e caveau per la salute da definire (CASA); instradamento sicurezza del codice futuro Memory/Taste.
Non verificato: STR §6.6; sezioni di TEORIA-MENTE; classi Slow (nessuna toccata). Perché non nel bot: nessuno script proposto.
