# BLOCCO 4 — Permission & Audit Runtime

Il control plane ora persiste le autorizzazioni delle capability e registra nel ledger audit ogni decisione del gateway.

## Flusso

richiesta → CapabilityGateway → CapabilityRegistry → CapabilityPolicy → autorizzazione persistente → esecuzione → AuditLedger

## Persistenza

Le autorizzazioni vengono salvate in <RYZHUK_ASSISTANT_DATA>/capability-approvals.json.

Un'autorizzazione è specifica per capability, richiedente, motivazione, parametri ed eventuale scadenza. Quindi un'autorizzazione per una richiesta non diventa automaticamente un'autorizzazione generale.

## Audit

Il CapabilityGateway registra capability sconosciuta, richiesta non autorizzata, successo, cancellazione ed errore. L'AuditLedger esistente mantiene la catena HMAC/hash-chain.

## Perimetro

L'assistente non può aumentare autonomamente i propri privilegi. Le capability critiche o marcate per autorizzazione rimangono bloccate finché non esiste una corrispondenza persistente.

## Prossimo blocco

Blocco 5 — Windows Safe Scope: allowlist directory, applicazioni/processi e workspace Git, protezione traversal, screen capture, browser adapter, mouse/keyboard adapter ed emergency stop centralizzato.