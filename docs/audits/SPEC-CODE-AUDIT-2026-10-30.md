# Spec <-> code audit, 2026-10-30 (AUDIT1)

Sources compared: spec 07, RFC-008, RFC-009, RFC-020 (ryzhukai.net docs) and the panel spec `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md`, against `main` 59cc395. Per-source detail (5 read-only audits, 318 requirements) is kept by the coordinator outside the repo. Status: proposed (gaps queued, nothing launched; development frozen by the owner).
VER = confermato dal Coordinatore con lettura del codice su file:riga (nessun comando eseguito); AUD = riportato dall'audit, non ricontrollato.

## A. Sicurezza (prima)
| ID | Gap | Prova | Stato | Sev |
|---|---|---|---|---|
| GAP-S1 | Il fallback locale del routing modelli ignora DataClassification/Risk/BudgetUsd; i provider API (OpenRouter, DeepSeekApi) possono essere primari del ruolo, quindi con Ryzhuk OS irraggiungibile o bloccato (423, emergenza) la decisione di routing puo' selezionare un modello OpenRouter/DeepSeekApi per un dato privato; l'impatto dipende dal chiamante che applica la decisione (in main oggi nessuno: ModelRoutingEndpoints.cs:118-142 restituisce solo la decisione, IModelProfileGateway.cs:186-193 cerca solo profili Ollama) | ModelRegistry.cs:252-274, ModelRoutingEndpoints.cs:118-120, ModelConfig.cs:21-25, nessuna guardia (grep OpenRouter in Core: solo URL) | VER | MEDIUM |
| GAP-S2 | 8 permessi su 19 sono solo etichette (delete_files, browser_control, repo_read, git_commit, memory_read/write/delete, self_improve_experimental): cambiarli non cambia nulla | occorrenze solo in PermissionCatalog.cs, PermissionSyncService.cs, Capabilities*.cs | VER | MEDIUM |
| GAP-S3 | "Mai piu' permissivo di Ryzhuk OS" non applicato in locale: GetPermissionsAsync senza chiamanti | RyzhukOsAdapterClient.cs:246 | AUD | MEDIUM |
| GAP-S4 | Matcher `<path>` accetta la radice del worktree (`git add .`): resta nel worktree ma stagia tutto; nessun test lo decide | PathScope.cs:47, CommandAllowlistConfig.cs:766 | VER (codice), impatto da decidere | LOW |
| GAP-S5 | Deny/require_approval non replicati nel ledger di Ryzhuk OS (la replica porta solo eventi bus) | rfc008.md gap 2 | AUD | MEDIUM |
| GAP-S6 | Approvazione D6 "anche su ordine owner" dipende da Authority.ConfirmIrreversibleExternal, disattivabile via ConfigPatch | rfc020.md gap 4 | AUD | decisione owner |
| GAP-S7 | Modi presenza private/silent/focus salvati ma non applicati (voce, percezione, cloud) | Enums.cs:67-70 "NOT YET ENFORCED"; NEXT TASK-022a | AUD, gia' noto | MEDIUM |
| GAP-S8 | Emergenza solo locale: nessuna propagazione a Ryzhuk OS, nessun Governor | rfc008.md gap 4 | AUD | MEDIUM |
| GAP-S9 | POST /working-memory senza controllo marcatori segreti | rfc009.md gap 2 | AUD | LOW |
| GAP-S10 | Sink innerHTML legacy nel pannello vecchio (con esc()), spec dice solo textContent | DashboardEndpoints.cs:252-255,283 | VER (esc presente) | LOW |
| GAP-S11 | Lease solo in memoria, senza emissione ne' revoca owner | rfc020.md gap 5 | AUD | LOW |

## B. Correttezza / stato
| ID | Gap | Prova | Stato |
|---|---|---|---|
| GAP-C1 | FailureMemory scrive solo open/recurring e senza root_cause/solution/prevention: i guasti risolti tornano nel contesto | FailureMemoryStore.cs:36-43, CodingTaskService.cs:287 | AUD |
| GAP-C2 | Snapshot solo config/modelli/tool/MCP: write_files e memory_delete non si annullano come dice RFC-008 | rfc008.md gap 3 | AUD |
| GAP-C3 | Roadmap: fase-5 "done" ma Peer 1.2 firmato non e' sul filo | RyzhukOsProtocol.cs:29 | AUD |
| GAP-C4 | Roadmap: PANEL-P1 "todo" ma P1a..g esistono su rami non uniti 228 commit indietro | pannello.md | AUD |
| GAP-C5 | Behavior Profile / owner_criteria_id assente | spec07.md gap 1 | AUD |
| GAP-C6 | Broker: registro operazioni vuoto, nessun punto di ripristino, Host non si collega (B5) | rfc020.md gap 1; gia' in NEXT (BROKERSD1FIX2, B5) | AUD, gia' noto |

## C. Contraddizioni spec <-> codice (decidere quale vince)
- self_improve_stable disattivabile (RFC: no) — rfc008.md.
- PATCH/DELETE /memory/{id} sempre 403 reserved_to_owner (MemoryEndpoints.cs:136-137) vs RFC-008 e spec pannello L297 "Dimentica".
- spec07: net10.0 vs net10.0-windows, modelli API decisori, clone isolato vs worktree, SVG vs Cytoscape, Android "congelato" ma presente.
- spec pannello: "7 lenti" L384 vs 8 a L81; intestazione 507 righe, file 575.

## D. Documenti / processo
- GAP-D1 DEC-036 usato per 3 decisioni diverse: pannello (main, CHANGELOG-DECISIONS.md:306), Broker+integrazione (c2ca6341 solo su ramo locale worktree-nobatchblock, citato in main da PROCESSO.md:46/65, EnvironmentBlock.cs:7, ProcessSpawner.cs:66, CommandRiskClassifier.cs:13, piu' script, test e rapporti cloud; CoreTokenIntegrity.cs:17 e SpawnSecurityDescriptor.cs:9 esistono solo su task/BROKERSD1FIX1), TOOLS3 (3662a74c wip). DEC-037 solo su ramo cloud vecchio. Correzione: AUDIT1 registra il testo di c2ca6341 come DEC-039 con nota di collisione; PROCESSO.md:46/65 -> DEC-039; tutti gli altri riferimenti DEC-036 non-pannello restano come alias dichiarato in DEC-039 (nessuna modifica al codice).
- RFC-008 sorgente tronca a riga 181 (sez. 8, 9, 12 mancanti): 17 tab non verificabili.
  Correzione 2026-10-31 (DEC-040): falso. Il file ha 241 righe e contiene le sez. 8 (riga 183), 9 (189) e 12 (217); il conteggio 181 veniva da `Measure-Object -Line`, che salta le righe vuote. Le 17 schede della sez. 8 si verificano in AUDIT2.

## E. Funzioni mancanti (backlog prodotto, non bug)
eval_type + /eval/* + 8 dataset (RFC-009); osservabilita' span/OTLP/route /observability, /context/preview, /models/compare (RFC-009); grafo: 9 tipi nodo, 7 archi, store persistente (RFC-008); disinstallazione con export (RFC-020 R34); pannello: 66 requisiti MISS, 12 senza voce in roadmap (pannello.md sez. gap).
