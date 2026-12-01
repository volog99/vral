AUDITVIEW1 — rapporto (registro di audit consultabile, lato servizio; AUDIT2-G4)
C'è una nuova lettura, solo per te: le voci del registro di audit, le più recenti prima, a pagine, filtrabili per periodo e azione.
Dice anche se la catena del registro è integra; i segreti nei testi sono oscurati e i testi lunghi tagliati.
Le voci di sicurezza (`trust.*`: frase di emergenza, allarmi, blocchi) non compaiono mai, così nessuno può dedurre se hai usato la frase di emergenza (DEC-047).
La schermata nel pannello arriva dopo, in una sessione pannello; mostrare alcune voci `trust.*` innocue richiede una tua decisione (AUDITVIEW2).

Spec: `docs/superpowers/specs/2026-11-28-registro-audit-lettura-design.md` (regole 1-7, «Percorsi e consumatori», SPEC OK).
- `GET /v1/assistant/audit?from&to&action_prefix&before_n&limit` — solo titolare (403 registrato `audit_view.denied`, 401 senza token),
  limit 1..200 (predefinito 50), 400 `invalid_query` col nome del campo, lettura verificata (`ReadVerified`): catena spezzata =
  nessuna voce + `ledger_verified=false` + `audit_view.unavailable`; errore di lettura = 503; una verifica alla volta (429 `busy`).
- Voci: `n` (numero proprio della vista, contiguo, contato sulle voci visibili dall'inizio del registro), `at`, `actor`, `action`,
  `outcome`, `reason`, `detail`; tutti i testi oscurati con `SecretRedactor` e tagliati a 500 caratteri; nessun campo di catena.
- Riga TrustRouteTable `GET /audit` in `JobsRead`, nello stesso commit della rotta.

File: nuovo `src/Ryzhuk.Assistant.Api/Endpoints/AuditViewEndpoints.cs`, `AssistantApiHost.cs` (mappa), `Trust/TrustRouteTable.cs`,
test nuovo `tests/Ryzhuk.Assistant.Tests/Audit/AuditViewEndpointsTests.cs` (Slow).
Commit: 9ac813a spec/riuso, b5708df test rossi, 0e7304d feat, a97425f refactor, 829e74b fix 1, f0c6eff fix 2.
Diff: 708/400 con `Deroga:` — 229 src, 439 test di sicurezza, 53 doc; accettata dal revisore (l'elenco di eccezioni è separato in AUDITVIEW2).

Gate (Linux, 2026-11-28)
- `-Stage build`: BUILD PASS, 0 errors, 0 warnings (f0c6eff, implementatore).
- `-Filter "AuditView|TrustRoute"` (include la classe Slow): TEST PASS, Passed 72, Failed 0 (f0c6eff).
- `-Stage fast -NoRestore` (f0c6eff, coordinatore): TEST PASS fast (159s), Passed 11295, Failed 0, Skipped 34.

Revisione (revisore-sicurezza, 3 giri)
- Verdict: APPROVE (Head f0c6eff543f4f0f9473e3a1357821d90e277c3b2).
- Giro 1: la vista mostrava le voci della frase di emergenza; `actor`/`action` (testo del modello) non oscurati; costo senza limite.
- Giro 2: l'elenco di esclusioni lasciava dedurre lo stato di emergenza (hash fissi nelle voci `trust.pending.*`, buchi in `seq`).
- Corretto in f0c6eff: tutte le `trust.*` nascoste, numerazione propria senza buchi.

Rilievi aperti / seguiti
- AUDITVIEW2 (serve una decisione del titolare): elenco di azioni `trust.*` innocue da mostrare, con dettagli puliti; il test deve
  usare la vera `POST /trust/duress-phrase`.
- Scheda «Audit» del pannello (sessione pannello).

ERRORE: elenco di esclusioni in una vista aggregata -> il fatto nascosto resta deducibile (hash fissi, voce di successo mancante, buchi nella numerazione): nascondere l'intera famiglia e rinumerare.
ERRORE: testo del modello concatenato in `action` (MissionRunner, CommandBroker) -> oscurare e tagliare ogni campo in uscita.
ERRORE: `sleep` in primo piano bloccato dall'harness -> attesa con comando in sottofondo.
