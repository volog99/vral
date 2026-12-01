# Riuso — CMDRISKLOAD1 (classificatore comandi: timeout regex in chiusura sicura)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** subagente di ricerca · **Ambito:** task CMDRISKLOAD1
- **Cosa la task costruisce:** `CommandRiskClassifier` usa regex con timeout di 250 ms; sotto carico CPU una `RegexMatchTimeoutException` può cambiare la classificazione. Su timeout si restituiscono i flag più restrittivi (chiusura sicura), con un test a timeout forzato.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `CommandRiskClassifier.Classify` (:60-90), `RegexTimeout`, grep `RegexMatchTimeoutException` | trovato: `Classify` cattura già e restituisce solo `ReducesSecurity`; `ClassifyTyped` e altri punti pubblici fuori dal `try` vanno verificati uno a uno |
| Codice del progetto | `CommandRiskFlags` (`ActionPlans.cs:8`): None, ReducesSecurity=1, DeletesPersonalData=2 | «più restrittivo» = `ReducesSecurity \| DeletesPersonalData` |
| Codice del progetto | catch simili: `SecretRedactor.cs:99,151`, `IdentityRules.cs:293`, `ExecutionService.cs:892` | trovati: stesso catch, esito per contesto |
| Test | `tests/Ryzhuk.Assistant.Tests/Autonomy/CommandRiskClassifierTests.cs` | nessun test di timeout (grep «Timeout» vuoto) |
| Online | .NET regex timeout best practice; NonBacktracking limiti; fail closed ReDoS | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Catch esistente in `Classify` | repo: `src/Ryzhuk.Assistant.Core/Autonomy/CommandRiskClassifier.cs:78-87` | progetto | modificare: restituire l'unione di tutti i flag | ~10 righe | non cambiare i casi None/vuoto |
| R2 | Timeout deterministico nei test: il percorso `MaxPathPasses` lancia `RegexMatchTimeoutException` (:283) senza dormire; in alternativa timeout iniettabile `internal` | repo: `CommandRiskClassifier.cs:270-285` | progetto | riuso per il test | ~1 ora | il test non deve dipendere dal tempo reale |
| R3 | Buone pratiche .NET: timeout sempre impostato; `NonBacktracking` (.NET 7+) tempo lineare | https://learn.microsoft.com/dotnet/standard/base-types/best-practices ; https://learn.microsoft.com/en-us/dotnet/standard/base-types/regular-expression-options | doc Microsoft | solo idea | motivazione | vedi R4 |
| R4 | Limiti di NonBacktracking: non supporta costrutti come backreference, lookaround, gruppi atomici, condizionali (elenco da confermare sulla pagina «Details of regular expression behavior»); lancia a runtime | https://rules.sonarsource.com/vbnet/RSPEC-5856 | doc | solo idea: `SplatUse` usa un lookbehind, i pattern da lista sono liberi: non migrabili in blocco | evita refactor rischioso | cambio di motore può cambiare la semantica |
| R5 | Il timeout è una rete di sicurezza, non una difesa; un timeout è un errore di validazione, mai un successo; attenzione alla polarità del ritorno | https://codeql.github.com/codeql-query-help/csharp/cs-redos/ ; https://arxiv.org/html/2406.11618v4 | doc/paper | solo idea | test di polarità | nessuno |

## Decisione
- **Si riusa:** R1 (il catch restituisce `ReducesSecurity | DeletesPersonalData`) e R2 (test deterministico); R3-R5 come motivazione. NonBacktracking non adottato in questa task (lookbehind, pattern utente da lista); eventuale prova solo sulle regex fisse senza lookaround, in una task a parte. Verificare `ClassifyTyped` e ogni altro punto pubblico che esegue regex fuori dal `try`; un test deve mostrare che un timeout non produce mai `None`.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Autonomy/CommandRiskClassifier.cs` (:11-100, :140-160, :270-290, :345-410), `src/Ryzhuk.Assistant.Core/Autonomy/ActionPlans.cs` (:8-17), `src/Ryzhuk.Assistant.Core/Broker/SecretRedactor.cs` (:95-105, esempio di catch); test: `tests/Ryzhuk.Assistant.Tests/Autonomy/CommandRiskClassifierTests.cs`.
