# Riuso — TRUST10B2 (approve con testo di transazione e hash ricontrollato)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** subagente di ricerca · **Ambito:** task TRUST10B2
- **Cosa la task costruisce:** le route approve (`/approvals/{id}/approve`, `/missions/{id}/approve`, `/opportunity-experiments/{id}/approve`, `.../actions/{actionId}/approve`) chiamano l'autorizzatore di zona con un testo di transazione costruito dal JSON esatto del payload (serializzazione canonica, opzioni fisse) e chiedono una prova legata allo SHA-256 di quel testo; l'hash del contenuto è ricontrollato dentro l'approve stesso (TOCTOU).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `TrustTransactionText`, `GateZoneMap.ForActionKind`, `ZoneAuthorizer`, `OperationProofStash`, `ControlPlaneGate.CheckZone` | trovato: testo e prova per hash esistono già (gate e route duress/cancel/revoke) |
| Codice del progetto | `ApprovalsService.ApproveAsync(id, currentHash, ...)`, grep `/approve` in Api | trovato: `/approvals` ha già `current_hash`; missions e opportunity non hanno prova |
| Librerie già nel progetto | `Directory.Packages.props` | solo System.Text.Json (nessuna libreria JCS); nessuna nuova |
| Online | canonical JSON hashing .NET / RFC 8785 pitfalls; approval TOCTOU hash binding agent | vedi candidati |
| GitHub / registri | Jcs.Net, MackySoft.Json.Canonicalization (NuGet) | trovati, licenza non verificata |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `TrustTransactionText.Build(action, resource, payloadJson)` e `Sha256Hex` della route duress | repo: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustTransactionText.cs`, `Api/Endpoints/TrustEndpoints.cs` (duress-phrase, ~:195-250) | progetto | riuso diretto | ~2 giorni | non cambiare il formato del testo |
| R2 | Schema prova per operazione: `stash.TryTake(challengeId, Sha256Hex(text), BindingOf(context))` | repo: `Api/Trust/OperationProofStash.cs`, `TrustEndpoints.cs` (cancel, revoke) | progetto | copia il pattern | ~150 righe | prova consumata una sola volta: tenerlo |
| R3 | Pattern gate: `GateZoneMap.For/ForActionKind` + `ZoneAuthorizer.Authorize(... Proof)` | repo: `GateZoneMap.cs`, `ZoneAuthorizer.cs`, `Runtime/ControlPlaneGate.cs:164-170` | progetto | riuso diretto | ~100 righe | trust non disponibile = `Unavailable` (chiuso) |
| R4 | Loopjacking: approvare A, eseguire B per stato sostituito dopo l'approvazione | https://arxiv.org/pdf/2609.21081 | preprint (non codice) | solo idea: modello di minaccia e casi di test | test | nessuno |
| R5 | AWS agentic lens AGENTSEC04-BP02, OWASP LLM06:2025 | citati dal coordinatore | doc | solo idea | motivazione | nessuno |
| R6 | Approvazione legata all'hash: tag su id chiamata + digest argomenti canonici + principale + scadenza, ricalcolato nel punto più interno prima dell'esecuzione, uso unico | https://dev.to/whatsonyourmind/stop-trusting-the-agent-bind-tool-call-approvals-to-the-exact-call-5080 ; https://forum.langchain.com/t/does-hitl-approval-actually-bind-the-action-that-reaches-the-executor/4517 | articoli (nessun codice da copiare) | solo idea | schema di test (mostrato = approvato = eseguito) | nessuno |
| R7 | Confronto sullo stato letto dopo il claim, tempo costante, rifiuto su digest nullo; recheck, consumo e mutazione in un'unica transazione/lock | https://docs.typo3.org/p/netresearch/nr-llm/0.30/en-us/_sources/Adr/Adr132ApprovalAuditAndTurnBinding.rst.txt | non verificata | solo idea | design del compare-and-swap | nessuno |
| R8 | JSON canonico RFC 8785 in .NET: non fare hash dell'output di `JsonSerializer`; numeri (E+30, -0), lone surrogate sostituiti da U+FFFD, profondità 64, interi oltre 2^53 come stringhe | https://www.rfc-editor.org/rfc/rfc8785 ; https://www.nuget.org/packages/Jcs.Net | RFC; Jcs.Net non verificata | solo idea (niente dipendenza) | evita bug sottili | confermare l'ordine dei nomi (UTF-16) sull'RFC |

## Decisione
- **Si riusa:** R1, R2, R3 (pattern interni, stesso formato di testo); R4-R8 come idee e casi di test. Il testo si costruisce dal payload già salvato nel record (non dal corpo della richiesta), con serializzazione a opzioni fisse (proprietà ordinate ordinal, encoder fisso, niente `WriteIndented`, UTF-8 strict come `TrustCanonical`). L'hash è ricalcolato dentro `ApproveAsync` dopo la lettura del record e prima della transizione di stato (check-and-set: passa a Approved solo se l'hash è quello approvato, altrimenti `409`); prova consumata una volta.
- **Dipendenze esterne nuove:** nessuna (Jcs.Net e MackySoft scartate: licenza non verificata, poco valore su un payload interno).
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Security/Trust/TrustTransactionText.cs`, `GateZoneMap.cs`, `ZoneAuthorizer.cs`, `TrustCanonical.cs`; `src/Ryzhuk.Assistant.Core/Runtime/ControlPlaneGate.cs` (:155-200); `src/Ryzhuk.Assistant.Api/Endpoints/TrustEndpoints.cs` (duress-phrase, cancel, revoke), `src/Ryzhuk.Assistant.Api/Trust/OperationProofStash.cs`, `Api/Endpoints/ApprovalsEndpoints.cs`, `MissionsEndpoints.cs` (:119), `OpportunityExperimentsEndpoints.cs` (:63, :84); `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs` (`ApproveAsync`, :192); test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TrustTransactionTextTests.cs`, `ControlPlaneGateTrustTests.cs`, `TrustEndpointsChangesTests.cs`.
