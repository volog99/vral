# SQUADRA — guida dell'owner (breve)

Scopo: cosa fa l'owner perché la squadra AI sviluppi Ryzhuk Assistant. Proprietario: owner. Aggiornato: 2026-10-21.
Regole: `PROCESSO.md` §13 (fonte unica). Progetto completo: `PROC-TEAM-PIANO.md`. Decisione: DEC-029.
Le voci marcate **[SETUP-1]** valgono da quando il blocco SETUP-1 è unito a `main`; prima sono obiettivo, non fatto.

## Chi c'è nell'ufficio
| Ruolo | Chi | Account |
|---|---|---|
| Direttore (unico che ti parla) | Orchestratore Claude Opus (Claude Code) | Claude Max |
| Segreteria (zero token) | bot: `rt` [SETUP-1] + script esistenti (`stato.py`, Sentinella, Postino, Cassiere, `make-brief`, `review-dispatch`, `close-flow`) | — |
| Sviluppo, aree sensibili | agenti Sonnet in `.claude/agents/` | Claude Max |
| Sviluppo, resto | DeepSeek V4 Pro dentro Claude Code [SETUP-1] | DeepSeek API prepagata |
| Revisione indipendente | Codex (`codex exec`) [SETUP-1] | ChatGPT Plus |
| Sicurezza | `revisore-sicurezza` (Opus) | Claude Max |

## A. Da fare una volta (solo tu)
1. Sottoscrivi **ChatGPT Plus**. Installa Codex CLI seguendo la guida ufficiale OpenAI e fai il login con l'account ChatGPT. Prova: `codex exec "rispondi ok"` risponde.
2. Su platform.deepseek.com crea una **chiave API** e ricarica **20 $**, ricarica automatica **spenta**.
3. Salva la chiave come variabile utente Windows `DEEPSEEK_API_KEY` (Impostazioni → Variabili d'ambiente) e, per il cloud, come secret dell'ambiente con lo stesso nome. Mai in chat, mai in un file del repo.
4. Controlla che le notifiche Telegram (Postino / `cloud-notify.sh`) arrivino.
5. Scrivi all'orchestratore **"setup fatto"** [SETUP-2]: esegue il controllo dei motori e ti risponde con l'esito di ognuno.

## B. Ogni giorno
| Tu scrivi | Succede |
|---|---|
| `Idea: <cosa e perché>` | l'orchestratore prepara una scheda: obiettivo, criteri osservabili, blocchi, motore, costo stimato |
| `ok` / `modifica: …` / `no` | la scheda parte, si corregge o si scarta |
| (nulla) | la squadra lavora; ti scrive solo per approvazioni o blocchi |
| `merge` / `rifai: …` | sul riepilogo finale (diff, review, gate, costo reale) |
| `stato` | coda, task in corso, spesa del mese per motore, approvazioni in attesa, classifica degli agenti (livello, XP) [SETUP-1] |
| `stop` [SETUP-1] | blocca ogni nuovo lancio subito; `riprendi` lo sblocca |

Ogni 5 task chiusi ricevi la **retrospettiva** [SETUP-1] (PROCESSO §13 R13): al massimo 3 proposte di miglioramento misurabili da approvare o scartare.

## C. Mai
- Dare lavoro direttamente a DeepSeek o Codex: si perdono registro, limiti e controlli.
- Modificare file in un worktree di un task in corso.
- Scrivere chiavi o password in chat.

## Dove guardare se vuoi controllare
| Cosa | Dove |
|---|---|
| Regole | `docs/process/PROCESSO.md` §13 |
| Stato del progetto | `docs/ROADMAP.json` (vista: `NEXT.md`, `docs/PROJECT_STATUS.md`) |
| Stato dei task e spese | `STATO.json` via `stato.py` / `rt status` [SETUP-1] |
| Decisioni | `CHANGELOG-DECISIONS.md` |
| Retrospettive | `/resoconto` e `docs/process/CONSUMI.md` (il file RETRO.md non esiste) |
