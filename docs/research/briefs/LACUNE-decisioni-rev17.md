# Decisioni del coordinatore sui confini LACUNE (rev 1.7 e 1.7.1)

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | attivo (allegato di `LACUNE-confini.md` rev. 1.8) | Carlo (coordinatore) |

Le spec scrivono «rev 1.7 riga N» o «decisione N»: N è il numero della riga di questa tabella. Il testo di regola sta nelle righe Lnn di `LACUNE-confini.md` e in `LACUNE-comune.md`; questa tabella ne è l'origine e non si modifica: una decisione nuova si aggiunge in fondo.

| # | Riga | Decisione |
|---|---|---|
| 1 | L1 | «Sosta confermata» = GUI-D7 (dopo `StopConfirmMinutes`); regola: `AllowsChannel` vero non prova la sosta (override passeggero GUI-12). Nuovo `ChannelKind.InPerson` per lo schermo mostrato di persona (es. a un soccorritore). Chi legge scrive «finché `AllowsChannel` è falso» per avvisi brevi e «alla sosta confermata (GUI-D7)» per proposte, checklist e dialoghi su più turni; mai «alla sosta», «da fermo» o «a mezzo fermo» senza qualifica; proposte e dialoghi su più turni si rimandano anche con la voce ammessa (OD5): con `AllowsChannel` vero un solo turno breve, senza proposte. |
| 2 | L31 | `Stops` (`PlannedAt`, `DeclaredRoads`) sono `Confidential` per ogni lettore. Lo storico FRO non ha orari: gli orari di lavoro vengono da L2 (CUR/TAC) o dall'owner (`SourceKind.Owner`). |
| 3 | L17 | Un solo record di cittadinanza e residenza dell'owner, letto da SOG, PAT, FRO. Collegamento `VehicleId` → targa dal documento di circolazione L17. |
| 4 | L24 / C19 | Testo fisso unico «hai una cosa nel caveau» su ogni canale, anche locale, quando il contenuto ha `Access` Caveau. «`Report` … `Access` minimo `personal`» (non fisso). `AccessClass` ha `Unknown = 0`, trattato come `Caveau`. |
| 5 | L3 + vincolo 2 | La giurisdizione la sceglie la `CompetenceRule` DOM della voce; `ITripContext` dà solo il territorio del fatto. Ogni stato di `DomainLookup` diverso da `Found` (`LastKnown`, `ToVerify`, `Expired`, `Missing`: la riga L3 ne elenca la lista completa) non calcola mai un anticipo né una scadenza CAL (DOM flusso 5): si dà il default RIC + «da verificare». |
| 6 | L4 | CAL aggiunge `Subtract` e `Divide` (differenze e percentuali); le spec le usano, non le ridefiniscono. |
| 7 | L12 + L20 | Ogni documento di Carlo che arriva a terzi, anche consegnato dall'owner (fascicolo, nota spese, constatazione, lettera), apre con la frase intera di `DisclosurePolicy.For(Audience.…, ChannelKind.Letter)` (TRZ) ed esce da AMA → TRZ `OutboundDisclosureGuard` → USC, poi `PathScope`. Nessuna esenzione. |
| 8 | L11 | DTZ aggiunge i ruoli `AccidentCounterparty`, `Witness`, `Counterparty`, `Lawyer`. |
| 9 | L30 | `ITranslator.TranslateAsync` aggiunge `AccessClass access` alla firma minima (sopra `Personal` solo modello locale); i chiamanti (EME, MUL, LEG, INS) lo passano sempre; candidate del frasario d'emergenza solo con `TranslationUse.EmergencyPhrase`; negli altri usi `Fallback` con lista vuota e `Notice` «traduzione non disponibile». |
| 10 | L36 | Registro delle estensioni di Carlo (AES). Non toccarla. |
| 11 | L37 nuova | Tassi di cambio di riferimento: un solo proprietario, CAL. PED, RIM, PAG li leggono da CAL, non li definiscono. |
| 12 | L38 nuova | Un solo interruttore per i moduli OD4: `IModuleSwitch.IsEnabled(ModuleId)`; SOG e PAT tolgono `ISojournModule`/`PatModuleSwitch` come interruttore proprio e usano L38. L38 espone solo `IsEnabled` e il suo evento d'audit con `ModuleId` (niente callback di spegnimento): il modulo legge `IsEnabled` prima di ogni passo e al primo falso applica il proprio `DisableMode`; i test del modulo provano il modulo spento, non l'interruttore. |
| 13 | L39 nuova | Rimborsi di trasferta e tracciabilità (L. 207/2024 c. 81, da verificare): proprietario PED (`ExpenseClaimLine.Traceable`); PAG legge. Sanzioni di pedaggio a MUL. |
| 14 | spesa | Ogni pagamento passa da ECO `ActionGateway` → `SpendGate` ⇒ MAN `CheckAsync`/`ConsumeAsync` (ECO-D4). |
| 15 | L24 | `Official` ha due produttori: CPA e LEG (LEG per gli atti non arrivati da CPA: caricati nel caveau o detti dall'owner), stessi attributi, fuori dal tetto C5. Per un messaggio CPA un solo candidato, quello di CPA: LEG non produce candidati, CPA legge il `LegalSignal` con `SourceRef` `cpa:<id>`. |
| 16 | L5 | RIC ammette una voce senza data in stato «da verificare» (LEG-05, CPA-D5). |
| 17 | L36 | Proprietario AES (spec NUCLEO `2026-11-03-auto-estensione-design.md` + spec BANCO `2026-11-03-auto-estensione-banco-design.md`; inviluppi, limiti e deriva nella spec banco). |
| 18 | comune | Una spec che non sta nel tetto si divide in due spec complete (§7, §11, Fonti, Storico propri), collegate per ID con «Spec gemella»; gli allegati restano vietati (2026-11-03, AES). |
| 19 | L38 | Proprietario VER (accensione e spegnimento solo con `OwnerProof`; emendamento da portare nel piano VER). L24 `Official` resta «fuori dal tetto C5 se c'è un termine legale». |
| 20 | comune / L26 | Spec gemelle: stesso prefisso e una sola riga nella tabella delle 64 spec; ID unici fra le due gemelle; i rimandi scrivono «AES-nn (spec banco)». |
| 21 | L30 | I tipi del frasario d'emergenza (candidate, `Fallback` con lista vuota, `TranslationUse`) li definisce EME, proprietaria di L30, nella sua §3; la firma minima nomina `TranslationUse use` e rimanda a EME §3. |
| 22 | L1 | `AllowsChannel(ChannelKind.InPerson, …)` segue la riga `Text` di GUI §3.2 (schermo mostrato di persona); nessuna regola propria. |
| 23 | L24 / C19 | Il contenuto `Caveau` l'owner lo apre solo nel caveau, con `OwnerProof` (VER); il testo fisso dice dove. `AccessClass`: nel confronto «il più alto» `Unknown` vale `Caveau`, non 0. |
| 24 | ECO / OPX §10.6 | 2026-11-03: ECO-FP4 chiusa = no; `soldi.investire` da togliere dalla madre ECO al suo prossimo giro (OPX §10.6 punto 6). |
| 25 | comune vincolo 1 / CEX-09 | 2026-11-03: soglia di almeno 3 fonti 2024-2026 legate a un ID, controllata da R07 (CEX-09) come WARN. |

## Storico
- 2026-11-03 — decisioni 1-18 (gruppi 5A, 5B, 6 e AES), scritte nel contratto rev. 1.7.
- 2026-11-03 — decisioni 19-23 (critico fresco del contratto), scritte nel contratto rev. 1.7.1; file portato nel repo per rendere risolvibili i rimandi.
- 2026-11-03 — decisione 24 (ECO-FP4 = no), dall'approvazione «Tutte previste» delle 22 spec.
- 2026-11-03 — decisione 25 (soglia 3 fonti, CEX-09), nel vincolo 1 di `LACUNE-comune.md`.
