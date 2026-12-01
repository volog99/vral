# Metodo di lavoro: confronto con le regole del progetto (METODO1, 2026-11-18)

Fonte: `docs/process/METODO-DI-LAVORO.md` (testo del proprietario, non modificato). Regole adottate: `docs/process/PROCESSO.md` §16.
Decisione del proprietario (2026-11-18): dove il metodo è in conflitto con una regola già decisa, **resta la regola attuale**.

Stati: **presente** = già coperto (rimando) · **aggiunto** = nuova regola, dove sta · **conflitto: resta** = regola attuale tenuta · **non applicabile** = motivo.

## §1 Principi
| Punto del metodo | Stato | Dove |
|---|---|---|
| L'utente decide il cosa; ok su idea, spec e piano | conflitto: resta | il proprietario approva idea e spec, non i piani (`PROCESSO.md` §3, owner 2026-10-31) |
| Prove, non memoria | aggiunto | `.claude/rules/implementer-discipline.md` «Evidence, not memory» |
| Piccolo e verificabile | presente | fette entro il tetto di diff di `PROCESSO.md` §3 |
| Ramo principale sempre verde | presente | gate unico (`PROCESSO.md` §5), `main` protetto (§6) |
| Ogni errore diventa una regola | presente | `docs/process/RECURRING-FINDINGS.md`, `LEZIONI.md` |
| Ripetuto = automatizzato (2 volte script, 3 skill) | aggiunto | `PROCESSO.md` §16 punto 7 (§15 «script prima dell'AI» già presente) |
| Riuso prima di scrivere | aggiunto | `PROCESSO.md` §16 punto 2, skill `spec-ricercata` |
| Lingua: commit e PR nella lingua dell'utente | conflitto: resta | commit e PR in inglese (`CLAUDE.md`, sezione Git) |

## §2 Fasi
| Fase | Stato | Dove |
|---|---|---|
| 1 Idea, domande una alla volta con opzione consigliata | aggiunto | `PROCESSO.md` §16 punto 1 |
| 2 Ricerca del riuso, licenze, verifica dal vivo, nessuna dipendenza nuova | aggiunto | §16 punto 2; registro dipendenze `STRUMENTI.md` (presente) |
| 3 Mockup solo se cambia percorso o pagina | aggiunto | §16 punto 3, skill `prototipo-pannello` |
| 4 Spec con casi limite e campo vuoto | aggiunto | §16 punto 4, skill `spec-ricercata` |
| 5 Piano con tappe e tabella Registro | aggiunto (Registro) | §16 punto 5; ok sul piano: conflitto, resta coordinatore + revisore |
| 6 Esecuzione | presente | ciclo `PROCESSO.md` §3, skill `ryzhuk-task` |
| 7 Progetto finito (controllo completo, stato nella spec, retrospettiva) | aggiunto | §16 punto 7; prova reale dell'app: owner-only per l'host vero (`CLAUDE.md`) |

## §3 Ciclo della tappa
| Punto | Stato | Dove |
|---|---|---|
| Briefing a cascata | presente | brief da template + `context-pack.ps1` (`PROCESSO.md` §3) |
| Test rosso → codice → verde | presente | `implementer-discipline.md` «red first» |
| Migrazioni provate su DB vuoto, client API rigenerato | non applicabile | niente ORM/migrazioni generate né client frontend; regole SQLite in `.claude/rules/sqlite-store.md` |
| Controlli rapidi → pre-PR → completi una volta | presente + aggiunto | `verify.ps1 -Stage build/fast`, un gate (§5); pre-PR: `scripts/prepr.ps1` |
| PR breve con i numeri | presente | rapporti di 15 righe, PR con esiti del gate |
| Unione squash, una PR per tappa | conflitto: resta | `merge --no-ff` con `close-task.ps1`, lotti (§3, §6) |

## §4 Stop e tetti
| Punto | Stato | Dove |
|---|---|---|
| 3 tentativi poi debug sistematico | conflitto: resta | 2 correzioni fallite → sessione nuova (§15); skill `gate-rosso` |
| Nessun progresso = stop | presente | tetto di 80 chiamate e rapporto a 65 (`implementer-discipline.md`) |
| Timeout espliciti, mai `sleep` | presente | `tests.md` (gate espliciti al posto degli sleep, timeout da costante nominata), gate con attesa RAM (§5) |
| Rosso in modulo non toccato: una ripetizione | presente | `tests.md` (flaky log, `load-repro.ps1`) |

## §5 Prove, non memoria
Aggiunto in `implementer-discipline.md`: firme di libreria verificate, simboli trovati con `ref.ps1`/Grep, «verde» solo col numero, rapporto confrontato con `git diff --stat`. «Rileggi la richiesta» era già presente (rilettura del diff contro i criteri).

## §6 Risparmio di token
Presente: lettura mirata e hook che blocca file grandi (`CLAUDE.md`, `implementer-discipline.md`), output ridotto del gate, subagenti con brief e rapporti da 15 righe, `PROCESSO.md` §8, `REGOLE-BRIEF.md`, `CONSUMI.md`.

## §7 Test
| Punto | Stato | Dove |
|---|---|---|
| 1 TDD, 2 mai piegare un test | presente | `tests.md`, hook `guard-tests` |
| 3 nessun costo né rete nei test | presente | provider finti, `tests/Ryzhuk.Assistant.FakeMcpServer` |
| 4 solo dati finti | aggiunto | `tests.md` |
| 5 campo vuoto sempre | aggiunto | `tests.md`, `endpoint.md` |
| 6 casualità fissata | aggiunto | `tests.md` |
| 7–8 risorse condivise, isolamento | presente | `tests.md` (stato per test, porte e cartelle uniche) |
| 9 test parlanti | aggiunto | `tests.md` |
| 10–12, 15 E2E Playwright | non applicabile | il pannello ha smoke e test propri (`panel-js.md`) |
| 13 guardia di sicurezza provata con mutazione | presente | `implementer-discipline.md`, `stryker-config.json` |
| 14 ordine dei controlli | presente | `verify.ps1` stage |

## §8 Git e PR
Presente: un branch per task, mai force-push, push con ripetizioni, niente segreti (gitleaks). Aggiunto: residui nel diff (`scripts/prepr.ps1`). Squash e lingua: conflitto, resta la regola attuale.

## §9 Documenti
Mappa: istruzioni = `CLAUDE.md`/`AGENTS.md`; spec = `docs/superpowers/specs/`; piani = `docs/superpowers/plans/`; riuso = sezione «Reuse» della spec e `docs/research/reports/`; registro errori = `RECURRING-FINDINGS.md`; consumi = `CONSUMI.md` e `/resoconto`; guida di stile = `docs/design/pannello-strumento/`.

## §10 Regole di prodotto
| Punto | Stato | Dove |
|---|---|---|
| Privacy: pseudonimizzare prima del cloud | presente, più severo | solo dati `Public` verso provider API (AUDITFIX1A, APIROLE1) |
| Fedeltà, azioni con effetti solo con conferma | presente | approvazioni e livelli di autonomia (TASK-044), audit |
| Nessun campo obbligatorio superfluo, messaggi comprensibili | aggiunto | `endpoint.md` |
| Segreti mai nel codice | presente | `security.md`, credential store |
| Prompt fuori dal codice | non adottato ora | richiede una decisione di progetto: da proporre come spec |
| Moduli con interfacce piccole | aggiunto | `.claude/rules/csharp.md` |
| Interfaccia accessibile, un pulsante primario | presente in parte | spec del pannello «Strumento» (pulsante primario, accessibilità; PANEL-P13 ancora da fare); mancano «un pulsante spento spiega perché» e «funzioni pesanti caricate al primo uso»: da proporre nella spec del pannello |
| Servizi esterni: limiti, timeout, versioni fissate | presente | `security.md`, MCP con versioni bloccate (MCP1) |

## §11–12 Script e adozione
Non applicabili come scritti (pensati per un progetto Python/JS nuovo). Equivalenti: `quick`/`check` = `verify.ps1`; `outline` = `ref.ps1`; `commit` = `close-task.ps1`; `mutate` = Stryker e mutazioni nei rapporti; `token_audit` = `/resoconto`. Nuovo: `prepr` = `scripts/prepr.ps1` (self-test `scripts/tests/prepr-selftest.ps1`).

## §13 Lezioni pratiche
Presente in parte: i codici d'uscita dei comandi nativi sono in `powershell-script.md` e il parsing dell'output di git in `RECURRING-FINDINGS.md`; le altre lezioni (ancora per le sostituzioni, pipe e processi figli, migrazioni, mock E2E) sono legate a Python/JS e non hanno ancora un equivalente scritto qui.

## Rimandi mancanti nel testo del proprietario (verifica 2026-11-27, DOCS1)
`METODO-DI-LAVORO.md` cita tre file che non esistono nel repository: guida-stile.md (sotto docs/design), errori.md e processo-di-lavoro.md (sotto docs/ottimizzazione). Il testo del proprietario non si modifica; gli equivalenti vivi sono `docs/process/LEZIONI.md` (errori) e `docs/process/PROCESSO.md` (processo di lavoro). Per lo stile non c'è un file dedicato.
