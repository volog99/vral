# RyzhukAssistant — handoff di integrazione, senza pubblicazione

**Data:** 25 ottobre 2026 · **Modalità:** analisi documentale di `RyzhukAI/RyzhukAssistant` in sola lettura; nessun commit/PR/file sul repository.

## Come leggere i materiali senza consumare inutilmente token

1. Leggi questo file, poi `RyzhukAssistant_PROGETTAZIONE_UNIFICATA_GITHUB_CHAT.md` sezioni 0–13.
2. Consulta `RyzhukAssistant_TUTTE_DOMANDE_E_RISPOSTE.md` solo per verificare **parole esatte, motivazioni o decisioni**.
3. Nel repository segui **prima** `AGENTS.md`, poi la sola task attiva in `NEXT.md` e l'ultima sezione `docs/AI-HANDOFF.md`.
4. Quando devi agire sul codice, identifica prima i moduli e test coinvolti, non fare una lettura completa di 1363 file.
5. Prima di cambiare requisiti, controlla `CHANGELOG-DECISIONS.md`, `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` e `docs/ROADMAP.json`.

## Cosa è stato effettivamente letto

Il 25 ottobre 2026 il connettore GitHub ha confermato l'accesso al repository privato, al branch `main` e al suo albero con 1363 file blob. Sono stati consultati contenuto o sezioni di file normativi, specifiche, audit, roadmap, stato, visione, handoff e architettura elencati nel documento master. Gli altri file elencati nella mappa delle fonti NON sono stati tutti letti integralmente; i riferimenti servono alla verifica mirata.

## Registro di verifica

- Repository: `RyzhukAI/RyzhukAssistant`.
- Branch consultato: `main`.
- Tree SHA (snapshot): `d0cdd71d76860f90a87dc703eaf2bcc8d9ae5ca6`.
- Stato `docs/PROJECT_STATUS.md`: 48/60 task completate **secondo il file**.
- Documento roadmap: `docs/ROADMAP.json`, `updated_at` 2026-10-22.
- Specifica canonica: `docs/PROGETTAZIONE_RYZHUKASSISTANT.md`, aggiornata 23/10.
- Audit documentale: `docs/AUDIT_TECNICO_2026-10-23.md` (non certifica runtime).
- Issue commercio: `#14`, con obiettivo agente commerciale EasyBook.
- Nessuna prova runtime su Windows, nessun `scripts/verify.ps1` eseguito in questa attività.

## Guardrail del repository

- Branch/worktree `task/<id>`, non modificare direttamente main.
- Gate con `scripts/verify.ps1`, revisione indipendente, isolamento dati reali.
- Nessuna spesa, messaggio commerciale, modifica DNS/produzione o altra azione ad alto impatto senza autorizzazione adeguata.
- Non avviare GitHub Actions automaticamente secondo DEC-033.
- Non attribuire al ramo main modifiche ancora in branch esterni.

## Prossima azione suggerita per un agente quando autorizzato

Confrontare i requisiti unificati e il codice/roadmap **aggiornati in quel momento**. Compilare una matrice `REQUISITO → sorgente → implementazione → test → gap`; proporre solo delta verificabili, senza duplicare componenti della fabbrica di Claude. **Non procedere a modifiche o push a partire da questo handoff senza una nuova richiesta.**
