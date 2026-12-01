# Registro di audit consultabile — lato servizio (AUDITVIEW1)

Stato: proposta (coordinatore BATCH1128C, delega DEC-050). Fonte: `docs/audits/2026-11-28-rfc008-vs-codice.md` (ramo AUDIT2),
lacuna AUDIT2-G4. Questa fetta è solo la rotta; la scheda del pannello viene dopo, in una sessione pannello.

## Cosa cambia per il titolare
- Una nuova lettura `GET /v1/assistant/audit` mostra le voci del registro di audit (la prova di cosa ha fatto l'assistente):
  le più recenti prima, a pagine, filtrabili per periodo e per inizio dell'azione (per esempio `memory.`).
- Dice se la catena di hash del registro è integra (`ledger_verified`) e, se no, a quale riga si spezza.
- Solo il titolare può leggerla; non cambia nulla; i segreti nei dettagli sono oscurati.

## Regole
1. Solo il titolare: `OwnerRouteKit.Authorize(..., "audit_view.denied", "GET /audit", false, ...)` come `ExplainEndpoints`;
   origine non titolare 403 (rifiuto registrato), senza token 401 dal middleware esistente.
2. Parametri (tutti facoltativi): `from`, `to` (data-ora ISO 8601 con fuso; `from` <= `to`), `action_prefix`
   (`^[a-z0-9_.]{1,64}$`), `before_n` (intero > 0, cursore), `limit` (1..200, predefinito 50). Valore non valido = 400
   `invalid_query` con il nome del campo; nessun parametro = la pagina più recente.
3. Lettura: una sola lettura verificata (`AuditLedger.ReadVerified`). Catena integra: le voci verificate. Catena spezzata:
   200 con `ledger_verified=false`, `broken_at_line`, nessuna voce (fail closed) e audit best effort
   `audit_view.unavailable` con solo il codice motivo. Errore di lettura (IO, JSON) = 503 `unavailable`.
4. Pagina: voci filtrate in ordine di `n` decrescente, al massimo `limit`; `next_before_n` = `n` dell'ultima voce se ce ne
   sono altre, altrimenti null. Tetto rigido 200 anche se il registro è grande.
5. Ogni voce: `n` (numero proprio della vista: posizione 1-based tra le voci visibili dall'inizio del registro, calcolata prima dei filtri, stabile perché il registro cresce solo in coda; mai il `seq` del registro), `at`, `actor`, `action`, `outcome`, `reason`, `detail`. `reason` e `detail` passano da `SecretRedactor`
   (quello già registrato nell'host) e sono tagliati a 500 caratteri; nessun altro campo del record (hash, firme) esce.
6. Mai mostrate (DEC-047, la vista non riapre ciò che le rotte trust nascondono): TUTTE le voci con azione `trust.*` (chiusura
   a fallimento sicuro: una lista di esclusioni lascia dedurre il fatto da voci gemelle, da voci di successo assenti e dai buchi
   nella numerazione); un `action_prefix` che inizia con `trust` dà lista vuota. Il filtro sta dentro `Page`, prima della
   paginazione (cursore coerente). Anche `actor` e `action` passano da `SecretRedactor` e sono tagliati a 500 caratteri.
   Un elenco consentito di azioni `trust.*` neutre sarà una fetta a parte (AUDITVIEW2) con una decisione del titolare.
7. Una sola verifica alla volta: se un'altra è in corso, 429 `busy` («Registro occupato: riprova tra un momento.»), nulla viene registrato.
8. La lettura in sé non scrive voci di audit (niente amplificazione); scrivono solo il rifiuto e l'indisponibilità.

## Percorsi e consumatori
- `GET /audit` (nuova, gruppo `/v1/assistant`): riga TrustRouteTable nella lista `JobsRead` (lettura del titolare, come la rotta «Perché?»), nello stesso commit della rotta; consumatore: la futura scheda «Audit» del pannello (AUDIT2-G4) e i test dell'endpoint.
- Azioni di audit nuove `audit_view.denied` e `audit_view.unavailable`: lette dal registro stesso (quindi da questa rotta) e
  dalla vista eventi esistente; nessun contatore o flag nuovo.
- Nessuna tabella nuova: legge il file del registro esistente tramite `AuditLedger`.

## Fuori fetta
- Scheda del pannello, esportazione, ricerca nel testo dei dettagli, verifica delle ricevute firmate.
