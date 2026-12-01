# UMANO-MAPPA-SPEC1 — rapporto
ESITO ✅ FATTO: spec `docs/superpowers/specs/2026-11-02-mappa-capacita-umane-design.md` (26 KB, 14 sezioni «## ») + riga in `docs/DOCUMENTATION_INDEX.md`. Base e06cd1eb, head: commit di questo rapporto (spec in 647d986e).
SERVE DA TE: 4 punti aperti §11. MP1 limiti umani (A: si adottano solo quelli utili; B: anche i limiti umani). MP2 quali spec nuove aprire per prime. MP3 GPS per SPAZIO. MP4 parole emotive.
Matrice: 40 capacità. 21 coperte, 6 coperte da verificare (si appoggiano a sorelle non pubblicate: SPE, RIC, PRE, OBL, EQU), 10 parziali, 3 mancanti, più 1 non dichiarabile (coscienza, qualia).
Spec nuove proposte: ATTENZIONE, ABITUDINI, PROSPEZIONE, CREATIVITA, MORALE, TEORIA-MENTE, SPAZIO, GUSTO (-SPEC1).
Decisioni principali: MD1/MD2 tassonomia DSM-5+CHC+CoALA; MD6 spazio globale solo come analogo funzionale; MD9 limiti umani modellati, adottati solo se utili.
Fonti: CoALA (2023), Butlin e altri «Consciousness in AI» (2023), SimpleToM (ICLR 2026), Sleep-time compute (2025), Generative Agents (2023).
Comandi: verify -Stage build exit 0 «BUILD PASS 0 errors, 0 warnings»; verify -Stage fast -NoRestore exit 0; gitleaks scan exit 0 «no leaks found».
Codice localizzato con ref.ps1: GoalService, MissionRunner, AutonomyLevels, PolicyEngine, MemoryStore, ConversationStore, AuditLedger, ProfileStore, MorningSummaryService.
Diff: 2 file. La spec è nuova; l'indice ha 1 riga in più.
revisore-codice: DA CORREGGERE (2 medium: definizione di «coperta», righe su sorelle non pubblicate). Corretti in 1ce743c4.
revisore-sicurezza: DA CORREGGERE (2 medium: caveau sbagliato per GPS e previsioni, ora TLP MU-38; previsione ≠ approvazione; 3 low). Corretti in 647d986e. Nessun nuovo giro di revisione.
Aperti: sezioni delle 5 sorelle non pubblicate; conteggio «21 spec» da confermare; anni ACT-R, Soar e LIDA da verificare.
Proposta del revisore per RECURRING-FINDINGS (non applicata, docs/process vietato): dati sensibili mandati al caveau delle credenziali.
Slow non eseguite: nessun codice toccato. Conflitti con le sorelle: nessuno trovato.
