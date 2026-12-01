# AUDITMUT1 — test che uccidono i mutanti sopravvissuti nei file di audit (2026-11-28)

In parole semplici: la prova con le mutazioni (PROC1127F) aveva trovato 25 piccoli guasti nei file di audit che nessun test scopriva.
Abbiamo aggiunto 13 casi di test (solo test, nessun cambio al codice dell'assistente): ora i guasti non scoperti sono 16, e per ognuno c'è il motivo per cui non cambia il comportamento.
Uno dei 25 sembrava innocuo ma non lo era: un numero di sequenza seguito da un carattere nullo (`42\0`) sarebbe passato se il controllo "solo cifre" si fosse indebolito; ora un test lo blocca.
Il codice di produzione era già corretto: nessun difetto trovato.
La revisione indipendente ha chiesto un giro di correzione (proprio quel caso), poi ha approvato.

Verdict: APPROVE (revisore-sicurezza, 2 giri; file `docs/cloud-reports/AUDITMUT1-review.md`)

## Numeri (Stryker 4.16, solo `AuditChainHead.cs` e `AuditCheckpointNote.cs`)
| Momento | Uccisi | Sopravvissuti |
|---|---|---|
| Prima (base `78e49ff`, corsa di PROC1127F) | 101 | 25 |
| Dopo `bf7da47` (corsa reale, 29 min) | 109 | 17 |
| Dopo `56e81d9` (+ caso `42\0`, provato a mano: rosso sotto `All()`→`Any()`) | 110 atteso | 16 atteso (non rimisurato con Stryker) |

## Mutanti equivalenti (motivo in una riga)
- ChainHead :29 :56 :71 :78 e Note :47 :52 :58 (String): cambia solo il testo dell'eccezione; nessun chiamante di produzione lo legge.
- Note :75 Logical/Equality, :78 Boolean: il `catch` è irraggiungibile (ogni chiamata nel `try` è già validata) e, se raggiunto, restituisce `false`: non nasconde un errore di verifica.
- Note :86 Equality (`>`→`>=` su MaxNoteLength 2048): la nota valida più lunga è 563 caratteri.
- Note :151 Logical (primo operatore): `long.TryParse` rifiuta già quegli input.
- Note :163 Logical, :165 :171 Boolean: byte vuoti respinti dai controlli di lunghezza dei due chiamanti (32 e 68 byte).
- Note :168 Arithmetic: il buffer diventa solo più grande; `written` lo taglia.

## Verifica
- `verify.ps1 -Stage build`: BUILD PASS, 0 avvisi; `-Stage test -NoRestore -Filter "FullyQualifiedName~Audit.AuditC"`: TEST PASS, 85 passati (implementatore e revisore).
- Ogni test nuovo è stato visto rosso con la mutazione applicata a mano (righe citate nei commit `bf7da47` e `56e81d9`).
- Nuova classe in RECURRING-FINDINGS: equivalenza basata sul parsing dei numeri di .NET.
