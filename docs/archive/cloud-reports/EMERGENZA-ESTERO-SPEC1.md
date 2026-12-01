# EMERGENZA-ESTERO-SPEC1 — rapporto
## ESITO: COMPLETATO (spec scritta, lint SPEC OK, due revisori APPROVATO)
## SERVE DA TE: rispondere a EME-Q1..Q3; il coordinatore inserisce la riga d'indice e porta le proposte §10 a EQU, DTZ, GUI, PRE, TRZ.
FATTO: spec `docs/superpowers/specs/2026-11-02-emergenza-estero-design.md` (27192 byte), base task/LACUNE-BASE f6981e95, head = commit di questo rapporto (spec a a385459 + ritocco). RESTA: niente; inserimento indice al coordinatore.
Comandi: `lint-spec.py … --owns L30 --uses L11,L15,L24,L31,L35` exit 0 «SPEC OK» (nessun WARN); `verify.ps1 -Stage build` exit 0 «BUILD PASS 0 errors, 0 warnings»; `-Stage fast -NoRestore` «Passed 8441, Failed 0»; gitleaks scan «no leaks found». Classi Slow non eseguibili qui (nessun codice toccato).
Diff: `git diff --stat f6981e95` = solo la spec (+ questo rapporto); DOCUMENTATION_INDEX non toccato.
Riga d'indice proposta: `| docs/superpowers/specs/2026-11-02-emergenza-estero-design.md | EME — incidente o malore all'estero: numeri da DOM, frasario offline, consolato, assicurazione, constatazione; possiede ITranslator (L30) | bozza |`
Decisioni: EME-D1 frasario offline prima, traduzione libera dopo, mai frasi inventate (candidate scelte dall'owner); EME-D3 Carlo prepara, l'owner chiama/firma/invia in fase 1; EME-D5 owner solo italiano, terzi nella loro lingua con avviso; `ITranslator` con overload `AccessClass` che fallisce chiuso (locale o frasario).
Codice (ref.ps1): CapabilityEmergencyStop.cs:3-63, EgressSanitizer.cs:11-559, StrongModelGateway.cs:15-232; CrisisRouter e ITranslator assenti (spec).
§11: EME-Q1 avviso ai contatti (A p=0,65), EME-Q2 lingue del frasario (A p=0,70), EME-Q3 «Dove siamo nel mondo» (A p=0,75).
Fonti: COM(2024) 575 relazione 112 (2024); Reg. del. (UE) 2025/1871 eCall (2025); Reg. (UE) 2024/1689 AI Act art. 50 (2024); Reg. IVASS 56/2025 CAI digitale (2025); BMJ Qual Saf 35(3) e JMIR Form Res 2026 su traduzione automatica in PS (titoli da verificare).
Conflitti/proposte (§10): EQU senza firma del metodo di CrisisRouter (L15); DTZ senza ruoli AccidentCounterparty/Witness (L11); GUI senza ChannelKind InPerson e senza stato «fermo» confermato dentro un caso (L1, L35); PRE AccessClass senza Unknown=0 (L24); TRZ frase in più lingue (L12).
Revisori: revisore-codice «VERDETTO: APPROVATO» (dopo 1 giro, 0 high); revisore-sicurezza «VERDETTO: APPROVATO» (1 high sul traduttore senza AccessClass, corretto).
Aperti: nessun finding alto; bassi opzionali applicati. Nota processo: una correzione di numerazione fatta con python da stdin (non Write/Edit).
