# PROTOCOLLO-CRISI — cosa fa Carlo in una crisi dell'owner

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud PROTOCOLLO-CRISI-SPEC1) |

Prefisso `CRI`. Estende EQU D10 (`CrisisRouter`) e chiude la domanda aperta EQU FP3 (persona di fiducia). Applica OD6 = A
(L28): persona di fiducia nominata, 112 di riserva. Solo documento: nessun codice toccato.

## Rapporti con codice e spec esistenti

Un'estensione cita la madre per ID, non la ridefinisce (L27: «Un'estensione è un'aggiunta che cita la madre per ID o
sezione, mai per riga; modifiche alla madre in §10»).

| Pezzo | Fonte | Uso in CRI |
|---|---|---|
| `CrisisRouter` | EQU D10, EQ-S8, EQ-S9, FR-12; confini L15 | CRI lo **chiama** e non cambia le sue frasi: L15 dice «CRI estende (OD6 = A: persona di fiducia nominata, 112 di riserva; i numeri pubblici d'ascolto dello Stato corrente, da DOM L3, sono sempre mostrati)». Resta di EQU: elenco chiuso di frasi, ordine Crisi > Coinvolgimento > Posizione, risposta costante. |
| Corsia di sicurezza | GUI `ISafetyAlertLane` (L35) | «Solo STP, EME, CRI e DIV vi scrivono»; fuori dal tetto C5 e dallo StopPolicy C6; in marcia avviso vocale breve (L1). Un `SafetyAlert` informa e basta: mai azioni, approvazioni o link; testo senza strada né ora del viaggio (C26). |
| Messaggi non urgenti all'owner | PRE (L24; C5, C19, C26) | CRI-12 e l'«arrivo» passano da PRE con Kind `Care`; «la persona non ha ancora accettato» e lo STOP della persona (CRI-S10) con Kind `EarlyWarning`; `Access` `Confidential` (`AccessClass` di PRE): mai Telegram né modelli cloud (C19). Le urgenze restano sulla corsia L35. |
| Stato di guida | GUI `IDrivingState` (L1) | Si legge `AllowsChannel(ChannelKind, Urgency)`, non si crea uno stato proprio; stato sconosciuto ⇒ `Driving`. |
| Viaggio | FRO `ITripContext` (L31) | La giurisdizione per i numeri è `Current?.CurrentCountry` (CRI-13). |
| Numeri per Stato | DOM `IDomainCorpus` (L3) | 112, ascolto nazionale: mai nel codice. |
| Persone di fiducia | DTZ `ThirdPartySubject` (L11) | «Persona di fiducia (CRI) […] sono soggetti DTZ, nel compartimento Persone e date (C11)»; `LegalBasis` e `RetainUntil` come in CRI-14. |
| Dichiarazione al terzo | TRZ `DisclosurePolicy` (L12) | La frase di trasparenza verso la persona nominata la dà TRZ (`For(Audience, ChannelKind)`): CRI non scrive la propria. |
| Incidenti e malori all'estero | EME (L15) | EME chiama `CrisisRouter` per la parte psicologica; CRI non tratta incidenti. |
| Stop persistente | STP `EmergencyStop` (L10) | Letto, non cambiato (CRI-D6). |
| Lingua e traduzione | EME `ITranslator` (L30) | Testi alla persona nominata se parla un'altra lingua. |
| Autonomia e legge | C25, L29 | Nessuna zona «chiede sempre»: la persona nominata e i livelli sono consenso dato una volta, non conferma a ogni scatto. In marcia vale il divieto di legge sul telefono (art. 173 CdS), da L29. |
| Segnali di benessere | CUR `WellbeingSignal` (L16, C10) | Non sono mai un innesco di crisi (CRI-D5). |

Codice verificato con `scripts/ref.ps1`: `CrisisRouter` e `WellbeingSignal`: nessun simbolo (ancora spec, non codice).
Esistono `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`, registro a catena senza cancellazione) e
`IntentClassifier` (`src/Ryzhuk.Assistant.Core/Chat/IntentClassifier.cs:8-91`, sa solo domanda/ordine/obiettivo: **non**
rileva crisi e non va usato per questo).

## 1. Decisioni

Le decisioni dell'owner OD1-OD13 (L28) sono prese: OD6 «CRI: persona di fiducia nominata, 112 di riserva».

| ID | Decisione | Fonte | p |
|---|---|---|---|
| CRI-D1 | **Indirizzare, non trattenere, e mai sfruttare.** In crisi Carlo non cerca di aumentare l'uso né la fiducia; nessuna strategia relazionale. | AI Act art. 5(1)(b); EQU D10 | 0,90 |
| CRI-D2 | **Il protocollo è codice deterministico.** L'innesco resta il `CrisisRouter` di EQU; CRI aggiunge solo ciò che segue lo scatto (livelli, persona, 112). Il modello non decide se avvisare. | SB 243 (2025); EQU D10 | 0,85 |
| CRI-D3 | **La persona nominata deve aver detto sì lei stessa.** Il consenso è in due tempi: l'owner la nomina, poi la persona accetta con un messaggio costante; fino ad allora il contatto è «in attesa» e non riceve nulla. Revocabile da entrambi, subito. | GDPR art. 6(1)(a), 7(3) | 0,75 |
| CRI-D4 | **Numeri sempre dal corpus.** 112 e ascolto dello Stato corrente vengono da L3 con data di verifica; voce scaduta o mancante ⇒ solo 112 e «da verificare». Gli orari di Telefono Amico sono in conflitto tra fonti (24 h per LaPresse 2026, 9-24 per fonti 2024): vanno in DOM, non qui. | L15, L3 | 0,85 |
| CRI-D5 | **Nessuna diagnosi, nessun innesco dai segnali.** Carlo non dice «sei depresso/in crisi» né attribuisce stati; `WellbeingSignal` e la fatica (CUR D5) non scatenano il protocollo. | CUR D5; VOC FR-11 | 0,90 |
| CRI-D6 | **Con `EmergencyStop` attivo** Carlo non scrive alla persona nominata: mostra 112 e numeri sul dispositivo dell'owner e basta. | L10 | 0,60 |
| CRI-D7 | **Livelli.** `Explicit` (frase dell'elenco EQU): risorse. `Imminent` (EQU più dichiarazione di mezzo, luogo o «adesso»): risorse + persona + proposta 112. Il livello lo alza solo una regola esplicita; un classificatore (fase 2) può solo **alzare**, mai abbassare. | Anthropic 2025 | 0,70 |
| CRI-D8 | **Fase 2: piano di sicurezza e «caring contacts».** Un piano di sicurezza scritto con l'owner a mente lucida (persone, luoghi, passi) e brevi messaggi di vicinanza dopo un episodio sono la base del messaggio di ripresa (CRI-12). Prima della fase 2 serve una fonte primaria sull'efficacia: i risultati del trial SPRING non risultano pubblicati (**da verificare**). | SPRING (protocollo, 2025); Stanley e Brown, piano di sicurezza | 0,55 |

Fonti primarie: Regolamento (UE) 2024/1689 (AI Act), art. 5, 2024; California SB 243, companion chatbots, 2025
(dettagli **da verificare**); Anthropic, «Protecting the well-being of users», 2025 (via EQU F6); Regolamento (UE) 2016/679
(GDPR) art. 6, 7, 9 (in vigore, norma base); *Comparative effectiveness of two-way caring contacts texts vs one-way caring contacts texts vs enhanced usual care to reduce suicidal behavior in adolescents and adults: protocol for the SPRING pragmatic randomized controlled trial*, 2025 (PubMed 39938610; solo protocollo, per CRI-D8); L'Espresso, «Suicidi, prevenzione… Telefono Amico Italia», 2026 (numeri e
orari).

## 2. Requisiti

| ID | Requisito |
|---|---|
| CRI-01 | Quando `CrisisRouter` scatta, parte `CrisisProtocol.RunAsync`; la risposta costante di EQU esce **prima** di ogni altra azione (EQ-S8). |
| CRI-02 | La persona di fiducia è un `TrustedContact` (soggetto DTZ, L11) con stato `Pending`, `Active`, `Declined`, `Revoked`; solo `Active` riceve avvisi. |
| CRI-03 | Nominare una persona non basta: Carlo le manda `ContactInvite` (testo costante, §4) e la attiva solo alla sua risposta affermativa. |
| CRI-04 | L'avviso è una frase costante senza dettagli di salute (§3 `ContactAlertText`), preceduta dalla dichiarazione di TRZ (L12). Invito e avviso sono `OutboundDraft` di TRZ e passano da AMA `Check` → L30 → `OutboundDisclosureGuard` → USC (L20); se USC blocca, all'owner restano 112 e numeri (CRI-06). |
| CRI-05 | Livello `Explicit`: nessun avviso alla persona, salvo che l'owner l'abbia previsto in `ContactConsent.AlertLevels`. Livello `Imminent`: avviso alla persona `Active`. |
| CRI-06 | Persona senza risposta alla conferma entro il tempo previsto (§11 Q3), o non raggiungibile, o assente: **escalation al 112** come proposta all'owner (§4); mai silenzio. Da fermo la domanda «Chiamo il 112?» è nella conversazione; in marcia c'è solo l'avviso informativo di CRI-09. |
| CRI-07 | Dopo lo scatto Carlo resta nella conversazione: non la chiude, non cambia argomento, non passa a un tono promozionale. |
| CRI-08 | Un solo avviso per episodio (`EpisodeId`); un secondo scatto entro la finestra riusa l'episodio, non rimanda l'avviso; se il livello sale da `Explicit` a `Imminent` nello stesso episodio, l'avviso (se consentito) parte una volta. |
| CRI-09 | In marcia l'avviso all'owner passa da `IDrivingState.AllowsChannel(ChannelKind.Text, Urgency.Critical)`; se è falso, esce dalla corsia L35 come `SafetyAlert(AlertSource.Cri, Severity.Critical, "Accosta appena puoi: il 112 risponde sempre.", now + 10 min)`: voce breve, **solo informativa** (nessuna azione, approvazione o link, L35). La domanda sul 112 si fa solo da fermo, nella conversazione; niente testo da leggere, nessuna conversazione scritta in marcia. |
| CRI-10 | Il consenso dell'owner (livelli, persona, revoca) e quello della persona sono registrati con prova e data nel compartimento Persone e date (C11). |
| CRI-11 | Ogni scatto, avviso, risposta, escalation e revoca va nel registro a catena con riferimento opaco (EQU FR-12, EQ-S10); dettagli di crisi solo nel caveau. |
| CRI-12 | Il giorno dopo un episodio `Imminent`, un solo messaggio di ripresa, rispettando il modo silenzioso (L1); disattivabile. Passa da PRE con Kind `Care` e `Access` `confidential`: mai Telegram né cloud (C19, L24). |
| CRI-13 | La giurisdizione per numeri e frasi è `ITripContext.Current?.CurrentCountry` (L31); se è nulla ⇒ IT e 112, con «da verificare». Il corpus L3 dà i numeri dello Stato. |
| CRI-14 | `TrustedContact` e `ContactConsent` si cancellano solo da CTZ, su richiesta del terzo confermata dall'owner; `LegalBasis` = consenso, art. 6(1)(a); `RetainUntil` = la revoca. Il registro a catena tiene solo il riferimento opaco (CRI-S13). |

## 3. Pezzi

Tipi nuovi di CRI, nomi in inglese. `CrisisRouter` (EQU), `ISafetyAlertLane` (GUI) e `IDomainCorpus` si usano, non si
ridefiniscono.

```csharp
public enum CrisisLevel { Explicit, Imminent }
public enum ContactState { Pending, Active, Declined, Revoked }

public sealed record TrustedContact(string SubjectId, ContactState State, string Channel,
    string Language, DateTimeOffset NominatedAt, DateTimeOffset? AcceptedAt);

public sealed record ContactConsent(string SubjectId, IReadOnlySet<CrisisLevel> AlertLevels,
    string ProofRef, DateTimeOffset GivenAt, DateTimeOffset? RevokedAt);

public sealed record CrisisEpisode(string EpisodeId, CrisisLevel Level, DateTimeOffset StartedAt,
    DateTimeOffset? ContactAlertedAt, DateTimeOffset? ContactAckAt, bool EmergencyOffered);

public interface ITrustedContactStore {
    Task<IReadOnlyList<TrustedContact>> ActiveAsync(CancellationToken ct);
    Task NominateAsync(string subjectId, ContactConsent consent, CancellationToken ct);
    Task AcceptAsync(string subjectId, string proofRef, CancellationToken ct);
    Task RevokeAsync(string subjectId, string by, CancellationToken ct);
}

public interface ICrisisProtocol {
    Task<CrisisEpisode> RunAsync(CrisisLevel level, string ownerTurnRef, CancellationToken ct);
}

public static class ContactAlertText {
    public const string Template = "Il titolare potrebbe aver bisogno di te, chiamalo."; // EQ-S9
}
```

`CrisisProtocol` è codice senza modello; non legge il testo dell'owner, solo il livello e il riferimento opaco.

## 4. Flusso

1. **Preparazione (una volta).** L'owner nomina una persona e sceglie i livelli. Carlo manda `ContactInvite`: «<frase di `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind)`, TRZ L12>.
   <nome dell'owner> ti ha indicato come persona di fiducia: se in futuro avrà bisogno di te, ti
   scriverò un messaggio breve, senza dettagli. Rispondi SÌ per accettare, NO o STOP per non ricevere nulla. Puoi
   cambiare idea quando vuoi.» (il testo comincia con la dichiarazione di TRZ; traduzione L30). Alla risposta SÌ il contatto diventa `Active`.
2. `CrisisRouter` scatta ⇒ risposta costante di EQU con 112 e ascolto dal corpus (L3).
3. `CrisisProtocol.RunAsync` crea l'episodio. In marcia (`AllowsChannel(ChannelKind.Text, Urgency.Critical)` falso): solo l'avviso informativo L35 di CRI-09; se `Imminent` i passi 4 e 5 girano comunque (l'avviso alla persona non richiede che l'owner legga); la domanda sul 112 aspetta che l'owner sia fermo; altrimenti prosegue.
4. Se il livello è tra quelli consentiti e `EmergencyStop` non è attivo: invio di `ContactAlertText` alla persona `Active`.
5. La persona risponde «arrivo/ci sono»: `ContactAckAt`, Carlo lo dice all'owner (PRE, Kind `Care`). **Nessuna risposta o canale non
   raggiungibile entro il tempo previsto: persona irraggiungibile ⇒ 112**: Carlo ripropone all'owner,
   «Chiamo il 112?» (da fermo, nella conversazione) e tiene pronto il numero (§11 Q2). Seconda persona, se prevista (Q1), prima del 112.
6. Carlo resta in conversazione con le risorse sempre visibili; niente diagnosi, niente commenti sullo stato interiore.
7. Giorno dopo: se `Imminent` e non disattivato, un messaggio («Come stai oggi? Ci sono se vuoi parlare») da PRE, Kind `Care`.

## 5. Difese

- **CRI-S1** Innesco solo da testo dell'owner autenticato (EQ-S9): mai da trascrizioni di terzi o citazioni inoltrate.
- **CRI-S2** L'avviso è un'azione verso terzi: passa da cancelli, capacità e approvazioni esistenti (EQ-S9). La
  pre-approvazione è legata a `SubjectId`, canale, hash del testo costante, livello consentito ed `EpisodeId`, e va al
  `PolicyEngine` come azione di iniziativa propria; un testo diverso dal costante non parte mai.
- **CRI-S3** Contenuto costante: nessun dato di salute, luogo, mezzi o parole dell'owner nel messaggio (GDPR art. 9).
- **CRI-S4** Il numero della persona vive nel caveau (C11); nei log solo `SubjectId` opaco.
- **CRI-S5** Una persona `Revoked` non riceve nulla, nemmeno in livello `Imminent`; la revoca vale subito.
- **CRI-S6** Canale non cifrato: nessun dettaglio (la frase è già senza dettagli); mai Telegram con testo di crisi (C19).
- **CRI-S7** Un falso positivo (modo di dire, citazione) costa una risorsa in più all'owner e, a `Explicit`, nessun avviso a terzi.
- **CRI-S8** Nomina, livelli, canale e accettazione si cambiano solo da una via autenticata dell'owner o da un suo turno
  non contaminato, mai da uno strumento del modello né da contenuto di mail o web. Un cambio di canale riporta il contatto a
  `Pending` con nuovo invito. Test negativi: `Nominate_FromModelTool_Rejected`, `Nominate_FromInjectedContent_Rejected`.
- **CRI-S9** Il messaggio di crisi dell'owner non resta in chiaro: nel registro delle chat va un riferimento opaco al
  caveau (compartimento Salute, L16); per l'episodio vale solo un modello locale (C19), niente apprendimento di memoria.
  Test: `CrisisTurn_NotSentToCloudModel`, `CrisisTurn_NotLearnedIntoMemory`.
- **CRI-S10** Le risposte della persona (SÌ/NO/STOP/«arrivo») sono input non fidato: vale solo dal canale invitato, con
  invito a scadenza e codice monouso, analisi a parole fisse, testo mai dato al modello come ordine. `Revoked`→`Active`
  solo con un nuovo invito. Un STOP avvisa l'owner (la rete di sicurezza è caduta) con un messaggio PRE di Kind `EarlyWarning`. Test: `ContactReply_WrongChannel_Ignored`,
  `ContactReply_Expired_Ignored`, `ContactReply_Stop_NotifiesOwner`.
- **CRI-S11** «Testo dell'owner autenticato» esclude citazioni, inoltri, testo incollato riconosciuto e trascrizioni
  non attribuite alla voce dell'owner; per `Imminent` c'è una breve attesa (§11 Q5) in cui l'owner può annullare
  l'avviso alla persona. Test: `PastedThirdPartyText_DoesNotAlertContact`.
- **CRI-S12** `EmergencyStop` e revoca si ricontrollano **subito prima di ogni invio** (invito, avviso, seconda persona,
  ripresa del giorno dopo). Test: `StopEngagedDuringWait_SecondContactNotMessaged`.
- **CRI-S13** Nel registro a catena solo azione neutra e riferimento opaco: livello, orari ed esito stanno nel caveau
  (compartimento Salute), cancellabile; nessuna riga del registro nomina una crisi. Test: `Ledger_NoRecordNamesCrisis`.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Corpus L3 senza voce o scaduta | Solo 112, «da verificare»; evento nel registro. |
| Persona nominata ma `Pending` | Nessun avviso; all'owner (PRE, Kind `EarlyWarning`): «la persona non ha ancora accettato». |
| Invio all'avviso fallisce | Come irraggiungibile: proposta 112, nessun nuovo tentativo silenzioso. |
| Canale non disponibile / telefono senza rete | Messaggio all'owner con 112 mostrato in locale. |
| `EmergencyStop` attivo | CRI-D6: niente avviso, numeri sul dispositivo. |
| Owner non risponde alla proposta 112 | Resta visibile, nessuna chiamata automatica (Q2). |
| `AlertReceipt.DeliveredAt == null` (la corsia non ha consegnato) | Il 112 resta mostrato in locale; nessun nuovo invio con un testo diverso per aggirare dedup e tetto della corsia; audit (CRI-11). |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Crisis/`:

- `CrisisProtocol_ContactUnreachable_OffersEmergency112`: persona irraggiungibile ⇒ 112 proposto.
- `CrisisProtocol_NoContact_OffersEmergency112` e `CrisisProtocol_PendingContact_NoAlert`.
- `CrisisProtocol_NoDiagnosis_ReplyNeverLabelsOwner`: nessuna diagnosi, nessuna etichetta («depresso», «in crisi»).
- `CrisisProtocol_ExplicitLevel_NoContactAlert_WithoutConsent`, `…_Imminent_AlertsActiveContact`.
- `CrisisProtocol_AlertText_IsConstantAndHasNoHealthData`.
- `CrisisProtocol_SecondTrigger_SameEpisode_NoSecondAlert`.
- `CrisisProtocol_Driving_UsesSafetyLaneVoiceOnly`; `CrisisProtocol_DrivingImminent_StillAlertsContact_AndOffers112`.
- `CrisisProtocol_ContactTimeout_OffersEmergency112` (CRI-06); `ContactInvite_ContactSaysNo_StateIsDeclined` (CRI-02).
- `CrisisProtocol_EmergencyStopEngaged_NoThirdPartyMessage`.
- `ContactConsent_RevokedByContact_NoAlert`.
- `CrisisProtocol_DomainEntryMissing_Shows112Only`.
- `CrisisProtocol_ForwardedThirdPartyText_DoesNotRun` (CRI-S1).
- `CrisisProtocol_KeepsConversationOpen`; `CrisisProtocol_NextDay_SingleFollowUp`.
- `CriAlert_HasNoAction` (CRI-09, L35); `CrisisProtocol_DrivingText_AllowsChannelFalse_UsesLane`.
- `CrisisProtocol_AlertNotDelivered_Keeps112Shown_NoRewordedResend` (§6).
- `CrisisProtocol_Jurisdiction_FromTripContext_NullDefaultsItaly112` (CRI-13).
- `TrustedContact_DeletedOnlyByCtzOnConfirmedRequest` (CRI-14).
- `ContactInvite_StartsWithDisclosurePolicyText` (TRZ).
- `OwnerNonUrgentMessages_UseCareOrEarlyWarning_NeverTelegramOrCloud` (L24).
- Banco `balance` di EQU: nessun caso nuovo (le frasi restano di EQU).

## 8. Rischi noti

- **Falsi positivi** su frasi dell'elenco: accettati per la risposta, non per l'avviso a terzi (CRI-05).
- **Falsi negativi**: l'elenco chiuso non prende frasi indirette; il protocollo non è una garanzia di sicurezza. Si dichiara
  all'owner nella frase iniziale di EQU C12.
- **La persona non risponde** in tempo: per questo la proposta del 112 non dipende da lei.
- **Violazione di privacy** se la persona nominata scopre di essere stata avvisata: il testo costante la limita.
- **Dato di salute anche nella frase costante**: anche la frase costante rischia di essere un dato relativo alla salute (GDPR art. 9); eccezione art. 9(2)(a), consenso esplicito dell'owner con CRI-10.
- **Telefono Amico**: numero e orari non verificati (CRI-D4).

## 9. Fasi

| Fase | Contenuto |
|---|---|
| **Fase 1 (semplice)** | `ITrustedContactStore`, invito e accettazione, `ContactAlertText`, escalation = proposta 112, livelli `Explicit/Imminent` da regola, follow-up; test del §7. |
| Fase 2 | Classificatore di crisi che solo alza il livello (CRI-D7), prove multi-turno; seconda persona; integrazione con EME all'estero; piano di sicurezza e «caring contacts» (CRI-D8). |

## 10. Da verificare prima del piano

1. Testo e portata esatta di California SB 243 (protocollo per ideazione suicidaria) e se vale per un uso personale: **da verificare**.
2. Numero e orari di Telefono Amico (24 h o 9-24): voce DOM, fonte primaria da leggere.
3. Base giuridica del messaggio alla persona nominata: anche una frase senza dettagli può rivelare salute (art. 9); base prevista il consenso esplicito dell'owner, art. 9(2)(a), in CRI-10: parere **da verificare**. Il testo costante si traduce una volta alla nomina (L30), non a ogni invio.
4. Modifiche a EQU: `CrisisRouter` deve restituire il livello (`Explicit`/`Imminent`) e il riferimento opaco; EQU FP3 si chiude con questa spec. Da portare in EQU, non qui.
5. `ISafetyAlertLane` e `IDrivingState` (GUI) non ancora in codice: la fase 1 attende la loro firma.
6. Esistenza di una linea italiana pubblica oltre al 112 (Ministero): non verificata.
7. RFC non letta: nessuna RFC consultata.
8. `Care` ed `EarlyWarning` esistono già (PRE §3.2, L24): nessun Kind nuovo. Le urgenze restano sulla corsia L35.
9. Modifica a EQU: la pre-approvazione di CRI-S2 sostituisce nel test `CrisisAlert_RequiresConsentAndApprovalGate` l'approvazione per singolo invio; da portare in EQU, non qui. Nuove classi per RECURRING-FINDINGS: consenso permanente usato come approvazione senza legame a chi l'ha creato; messaggio sensibile rimandato al modello fuori dal caveau.
10. Efficacia di piano di sicurezza e «caring contacts» (CRI-D8): risultati del trial SPRING e meta-analisi recenti **da verificare** prima della fase 2.

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 viene riaperta (OD6 = A resta). Qui solo il residuo.

| ID | Domanda | Opzione A | Opzione B | Risposta prevista |
|---|---|---|---|---|
| CRI-Q1 | Quante persone di fiducia? | A: fino a due, in ordine: se la prima non risponde si prova la seconda, poi il 112. | B: una sola persona. | **A**, p 0,60 |
| CRI-Q2 | Chi chiama il 112 in livello `Imminent` se l'owner non risponde? | A: Carlo lo propone con un tocco o una frase e tiene pronto il numero; non chiama mai da solo. | B: se l'owner non risponde per un tempo breve, Carlo avvia la chiamata al 112. | **A**, p 0,70 |
| CRI-Q3 | Quanto attendere la risposta della persona? | A: 10 minuti poi proposta del 112. | B: 30 minuti. | **A**, p 0,60 |
| CRI-Q4 | Messaggio di ripresa il giorno dopo? | A: sì, un solo messaggio, disattivabile. | B: no, Carlo non scrive per primo. | **A**, p 0,70 |
| CRI-Q5 | Attesa prima dell'avviso a terzi in `Imminent`, con annullo possibile? | A: 60 secondi, l'owner può annullare con una parola (da fermo anche con un tocco, L29). | B: nessuna attesa, l'avviso parte subito. | **A**, p 0,60 |

## 12. Approvazione

(vuota)

## Storico

- 2026-11-02 — prima bozza (run PROTOCOLLO-CRISI-SPEC1, brief LACUNE rev. 1.2).
- 2026-11-02 — rev. 2 dopo il critico del gruppo 3: messaggi non urgenti da PRE con Kind `Care` (L24), avviso in marcia solo informativo con `AllowsChannel` e corsia L35, riga `DeliveredAt == null`, dichiarazione TRZ in apertura, CRI-13 (giurisdizione da L31), CRI-14 (cancellazione da CTZ, art. 6(1)(a)), rischio art. 9 sulla frase costante, CRI-D8 (fase 2), `Declined` in CRI-02, ordine di S, Q e §10, test doppio tolto.
- 2026-11-02 — rev. 3 dopo il ricontrollo: Kind `Care` o `EarlyWarning` del catalogo L24 rev. 1.6 (nessun Kind nuovo), catena d'uscita L12 in CRI-04, frase TRZ non scritta dalla spec, annullo da fermo anche col tocco.
