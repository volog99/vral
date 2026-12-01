# BLOCCO 3 — Windows Control Adapter

## Obiettivo

Il Local AI Assistant ora dispone di capability concrete per interagire con il PC Windows senza rendere Ryzhuk OS una dipendenza.

Flusso obbligatorio:

```
Assistant / API
    ↓
CapabilityGateway
    ↓
CapabilityPolicy
    ↓
Concrete Windows Capability
    ↓
Windows / process / filesystem / PowerShell / Git
```

Nessuna capability concreta deve essere chiamata direttamente dal motore decisionale dell'assistente.

## Capability implementate

| ID | Funzione | Rischio | Stato |
|---|---|---:|---|
| `system.status.read` | stato runtime locale | Safe | implementata |
| `filesystem.read` | lettura testo | Safe | implementata |
| `filesystem.write` | scrittura testo | Sensitive | implementata, richiede approval |
| `process.start` | avvio processo | Normal | implementata |
| `process.stop` | arresto PID | Sensitive | implementata, richiede approval |
| `terminal.execute` | PowerShell | Critical | implementata, richiede approval |
| `git.operate` | Git inspection | Sensitive | implementata, richiede approval |

### Limiti iniziali

- lettura/scrittura file: massimo 4 MiB per operazione;
- PowerShell: massimo 16 KiB di comando e timeout di 30 secondi;
- l'assistente non può terminare il proprio processo;
- Git, in questo blocco, consente solo `status`, `diff`, `log` e `branch`;
- operazioni Git mutanti verranno abilitate successivamente con policy/worktree dedicati;
- la policy continua a decidere prima dell'esecuzione.

## API locale

Il pannello/API espone:

- `GET /v1/assistant/capabilities` — catalogo delle capability registrate;
- `POST /v1/assistant/capabilities/execute` — richiesta di esecuzione tramite `CapabilityGateway`.

L'autenticazione locale esistente continua a essere applicata dal middleware dell'host.

## Ryzhuk OS

Questo blocco non introduce alcuna dipendenza da Ryzhuk OS.

Ryzhuk OS può successivamente aggiungere capability/adapters propri, ma dovrà entrare nello stesso control plane e non potrà bypassare:

```
CapabilityGateway → Policy → Capability → Audit
```

## Test aggiunti

Sono stati aggiunti test per:

1. presenza delle capability Windows previste;
2. lettura dello stato runtime;
3. round-trip scrittura/lettura file;
4. rifiuto di PowerShell da parte della policy predefinita senza approval.

> I test non sono stati eseguiti in questa sessione: il lavoro è stato scritto sul branch GitHub, ma non è stata eseguita una build/test runner locale.

## Prossimo blocco

**Blocco 4 — Permission & Audit Runtime**

1. collegare l'approvazione persistente alle capability;
2. registrare ogni richiesta/esecuzione/rifiuto nell'Audit Ledger;
3. introdurre allowlist per percorsi, applicazioni e workspace;
4. impedire che una capability autorizzata allarghi autonomamente il proprio perimetro;
5. preparare la base per browser, screen capture e input control.

Questo mantiene l'assistente autonomo, controllabile e funzionante anche senza Ryzhuk OS.
