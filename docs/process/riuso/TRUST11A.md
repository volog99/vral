# Riuso — TRUST11A (mappa route → zona e testo canonico della richiesta)

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** task TRUST11A, piano `docs/superpowers/plans/2026-11-01-verifica-owner-p1-motore.md` Task 11 (fetta A)
- **Cosa la task costruisce:** una tabella esplicita delle route del gruppo `/v1/assistant` con la loro regola di fiducia e un costruttore del testo canonico (metodo, schema della route, valori, query, corpo) da cui si calcola l'impronta legata alla prova.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `TrustTransactionText.Build`, `GateZoneMap`, `ControlPlaneGate` (testo e hash già usati dal gate), `TrustEndpoints` (prove legate al testo) | trovato: il testo nuovo si costruisce sopra `TrustTransactionText`, non accanto |
| Librerie già nel progetto | `Microsoft.AspNetCore.Routing` (`EndpointDataSource`, `RouteEndpoint.RoutePattern`) | basta per elencare le route nei test |
| Online (ricerca 2026-11-27) | canonical query string signing, URL normalization for request signing, percent-encoding pitfalls | trovato (sotto) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Stringa di query canonica per firmare le richieste (chiavi ordinate, codifica percentuale uniforme, chiavi ripetute in ordine) | https://docs.aws.amazon.com/IAM/latest/UserGuide/create-signed-request.html | solo idea | conferma le regole del piano (ordine, `+` e `%20`, doppie chiavi) | casi limite già noti | differenze tra decodifica di ASP.NET e la regola: i test del piano le fissano |
| R2 | Normalizzazione degli URI (maiuscole nella codifica, segmenti vuoti) | https://www.rfc-editor.org/rfc/rfc3986#section-6 | testo, solo idea | lo schema della route viene dall'endpoint, mai dall'URL grezzo | evita confusioni con `//` e `%2F` | — |
| R3 | Caratteri Unicode che diventano ASCII con la piega delle maiuscole (U+212A, U+017F) | https://www.unicode.org/Public/UCD/latest/ucd/CaseFolding.txt | dati Unicode, solo idea | chiavi di query solo ASCII, come dice il piano | — | — |

## Decisione
- **Si riusa:** `TrustTransactionText` e lo schema di prova di `TrustEndpointsTests`; R1-R3 solo come idee che confermano le regole del piano.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `TrustTransactionText.cs`, `GateZoneMap.cs`, `AssistantApiHost.cs:300-330`, le route trovate con grep in `Endpoints/`.
