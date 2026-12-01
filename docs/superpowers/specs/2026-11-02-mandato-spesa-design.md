# MANDATO-SPESA — mandati di spesa AP2, SCA dell'owner e verifica del beneficiario

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud MANDATO-SPESA-SPEC1, serie LACUNE #15) |

Riga #15 del rapporto LACUNE: «Mandati di spesa AP2 v0.2. Le credenziali SCA non passano mai all'agente. Verification of
Payee contro le frodi. Una sola sede per i mandati». Rischio dichiarato **alto**: con la PSD2 l'utente **rischia** di sopportare i soldi
persi per colpa grave o frode (art. 74; quanto valga per un agente è **da verificare**, §8). Questa spec è la **sede unica dei mandati di spesa** (riga L8 di `LACUNE-confini.md`).

## Rapporti con codice e spec esistenti

**Confini.** L8: «MAN, sede unica … MAN sostituisce VER §9.3 e il formato di ECO `MandateStore` e lo scrive in §10 come
"da sostituire in VER/ECO" (il run non tocca le madri); ECO tiene la contabilità del budget. Ogni spesa passa da MAN. Le
credenziali SCA non arrivano mai all'agente.» È l'unica eccezione dichiarata a L27. Altre righe usate e non ridefinite:
L32 (`DelegationRegistry` di STP: ogni autorizzazione con scadenza; «NEG usa i limiti di MAN»), L10 (`EmergencyStop` di STP), L9 (segreti: ECO-D4 e STR ST-S2), L3 (valori legali in DOM), L4 (aritmetica in CAL),
L1 (`IDrivingState` di GUI, OD5), L11 (dati di terzi in DTZ), L24 (messaggi all'owner di PRE), C11 (caveau, compartimento
Credenziali), C13 (`IOwnerClock`), C25 (nessuna zona «chiede sempre»).

**Spec sorelle** (progetto, non prova; lette con `git show` + grep):
- VER `2026-11-01-verifica-owner-design.md` (ramo `origin/task/CASA-SPEC1`) §9.3: «Un **mandato** è un documento firmato
  dall'owner … negozi ammessi; importo massimo per pagamento e totale; valuta e scadenza; carta da usare», «**Tetti di
  partenza: 0 €.** Li alza l'owner». Restano a VER: la riga di §7.2 «Carte: creare o allargare un **mandato** | L3 (A+B)»,
  la firma dell'operazione §6.3, l'iniettore §9.2, le attese §10, VO-25.
- ECO `2026-11-02-economia-carlo-design.md` (ramo `origin/task/ECONOMIA-SPEC1`): ECO-D4 «ogni uscita passa da
  `ActionGateway` → `SpendGate` → `MandateStore` → iniettore»; §3 «`MandateStore` (soldi) | mandati di pagamento firmati, in
  formato d'intento AP2»; `CartRecord`; §5 mandato quadro; §6 difese 1-13 (punto 11 «La SCA resta dell'owner»). Restano a
  ECO: registro, `SpendGate`, `CartRecord`, `Reconciler`, freno, contabilità. MAN dà solo il **formato** e le **regole** del mandato.
- STR `2026-11-02-strumenti-azioni-design.md` (ramo `origin/task/STRUMENTI-SPEC1`): «`MandateStore` | mandati firmati:
  pagamenti (verifica §9.3), cancellazioni, regole». La parte «pagamenti» passa a MAN; cancellazioni e regole restano a STR.

**Codice** (localizzato con `scripts/ref.ps1` sulla base `753e8434`):
- `BudgetService.EvaluateSpend` — `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:218-258`: decide una spesa contro
  modo e limiti DEC-025, «read-only and pays nothing». `SpendGate` di ECO lo estende; MAN non lo tocca.
- `SpendEvaluation` — `src/Ryzhuk.Assistant.Core/Budget/BudgetModels.cs:111`; `SpendDecision` — `BudgetModels.cs:43`.
- `ActionOrigin` — `src/Ryzhuk.Assistant.Contracts/ActionOrigin.cs:3-34` (provenienza: chi ha chiesto l'azione).
- `AuditLedger` — `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`.
- `MandateStore`, `ActionGateway`, `SpendGate`, `IApprovalStore`: **ref.ps1 non li trova**; nessun file di `src/` contiene
  «Mandate» (grep). Oggi nessun pagamento reale.

## 1. Decisioni

| ID | Decisione | Perché |
|---|---|---|
| MAN-D1 | **Sede unica.** Un mandato di spesa esiste solo come `SpendMandate` in `ISpendMandateStore`. VER §9.3 e il formato di ECO `MandateStore` diventano rimandi a MAN (§10). | L8; due descrizioni diverse dello stesso mandato sono un buco. |
| MAN-D2 | **Formato AP2 v0.2 dietro un adattatore.** Il record interno è del prodotto; `IAp2Mapper` lo traduce nei mandati AP2 d'intento (senza owner presente), di carrello (con owner presente) e di pagamento verso la rete. | AP2 v0.2 (2026) aggiunge «Human Not Present»; il protocollo cambia gestore (FIDO): indipendenza dal fornitore (AGENTS.md). |
| MAN-D3 | **La SCA resta dell'owner.** Nessun fattore d'autenticazione forte (PIN, password della banca, codice OTP/SMS, chiave di firma della banca, biometria) è salvato per l'uso di Carlo, né passa da prompt, log o registro. Una sfida SCA va al telefono dell'owner, solo come approvazione nell'app della banca; ogni altra sfida (OTP nel browser) Carlo la lascia all'owner da completare, mai inoltrata come codice. La firma del mandato AP2 la fa la chiave del dispositivo dell'owner. | PSD2 art. 69 (credenziali in capo al titolare); ECO §6 punto 11; L8. |
| MAN-D4 | **Beneficiario verificato o niente pagamento.** Bonifico: solo l'esito «corrispondenza» della verifica del beneficiario (VoP) fa partire il pagamento; «quasi corrispondenza», «nessuna corrispondenza» e «verifica impossibile» lo fermano. Carta: il beneficiario è l'origine TLS vista dal browser più la catena di redirect dal dominio del carrello, confrontata col mandato (ECO §6 punto 3); il nome scritto nella pagina non conta e un dominio di PSP ospitante non è mai un beneficiario. | Reg. 2024/886; rulebook EPC VoP; ECO §6. |
| MAN-D5 | **Scadenza obbligatoria e ricontrollata.** Ogni mandato ha `ExpiresAt`; il controllo si rifà subito prima dell'addebito. Scaduto ⇒ rifiuto, mai proroga automatica. | RECURRING-FINDINGS «re-check at each step»; L32 «con scadenza». |
| MAN-D6 | **Registro e revoca.** Ogni mandato attivo è una `Delegation` di L32; lo stop d'emergenza (L10) la revoca e MAN rifiuta l'addebito seguente. L'iniettore rifiuta «salva la carta» e abbonamenti fuori da un mandato con ricorrenza; la revoca comprende la disdetta presso il negozio, preparata da Carlo. | L32, L10; rapporto: «uno stop che non ferma i mandati è un difetto». |
| MAN-D7 | **Nessun tetto nel codice.** I limiti stanno solo nei mandati firmati (partenza 0 €, VER §9.3) e nel saldo della prepagata (ECO-D6). | ECO-D6; VER §9.3. |
| MAN-D8 | **Solo l'owner crea o allarga.** Carlo propone (`soldi.proporre_mandato`, ECO §5); attiva un mandato solo la firma dell'owner con la prova della riga VER §7.2, su un testo costruito dal codice dai campi canonici (dominio registrabile o IBAN, origine della proposta, «beneficiario nuovo», controllo dei code point), mai dal testo del modello (VER §6.3). Stringere è sempre libero (STR ST-S5). | VER §7.2; ECO §5; C25: l'autonomia dentro il mandato cresce con la fiducia (FID). |
| MAN-D9 | **Verificato all'attivazione e di nuovo all'uso.** Ogni addebito ricontrolla la firma dell'owner sui campi firmati; strette e consumi stanno in uno strato a parte, non riscrivono il record firmato; la prova è legata a un nonce e vale una volta; `Exhausted`, `Revoked`, `Expired` sono finali e gli Id non si riusano. | Il codice gira con l'utente dell'agente: un record riscritto senza chiave non deve pagare. |

## 2. Requisiti

| ID | Requisito | Prova |
|---|---|---|
| MAN-01 | Ogni uscita di denaro trova un `SpendMandate` attivo che copre beneficiario, importo, totale residuo, valuta e scadenza, oppure va alla firma della singola operazione (VER §6.3). | test 1, 4 |
| MAN-02 | Un mandato senza `ExpiresAt`, senza firma valida dell'owner o con firma su un contenuto diverso non si attiva. | test 9 |
| MAN-03 | Mandato scaduto, revocato o sospeso ⇒ `MandateCheck.Refused` con motivo; il controllo si ripete subito prima dell'addebito. | test 2, 3 |
| MAN-04 | Beneficiario non verificato (VoP diverso da «corrispondenza», o pagina di cassa diversa dal mandato) ⇒ niente pagamento, avviso all'owner. | test 1, 5 |
| MAN-05 | Nessun fattore SCA è salvato per Carlo; una sfida SCA è inoltrata al telefono dell'owner; nessuna stringa del tipo OTP entra in prompt, log, registro o Telegram. | test 6, 7 |
| MAN-06 | Il record `SpendMandate` non contiene dati della carta (numero, scadenza, CVV): solo un riferimento al caveau (C11). | test 6 |
| MAN-07 | Ogni mandato attivato è iscritto in `DelegationRegistry` (L32) con `ExpiresAt`; una revoca da lì blocca il prossimo addebito. | test 8 |
| MAN-08 | Le somme consumate contano contro il totale in modo atomico: due addebiti concorrenti non superano il totale. | test 10 |
| MAN-09 | Contenuto non fidato (pagina, email, fattura, messaggio di un terzo) non crea né allarga un mandato, né cambia IBAN o beneficiario. | test 11 |
| MAN-10 | `IAp2Mapper` produce mandati AP2 d'intento e di carrello equivalenti al record interno; un campo AP2 sconosciuto in ingresso fa rifiutare, mai ignorare. | test 12 |
| MAN-11 | Ogni decisione (attivazione, copertura, rifiuto, revoca, consumo) scrive un evento d'audit; se l'audit fallisce, niente pagamento. | test 13 |
| MAN-12 | In marcia (L1, OD5) una richiesta di firma o di SCA è rimandata alla sosta; nessun nuovo tentativo a raffica se la sessione del negozio scade. | test 14 |
| MAN-13 | Valori legali (date d'applicazione, giorni di rimborso, soglie) non stanno nel codice: si leggono da DOM (L3); mancanti ⇒ «da verificare». | revisione |
| MAN-14 | Cambiare modello o fornitore AI lascia identici mandati, consumi e revoche. | test 12 |
| MAN-15 | Un solo percorso d'addebito: `ConsumeAsync` esige un `PayeeMatchToken` legato a mandato, importo e origine osservata e rifà tutto `CheckAsync` in modo atomico; l'iniettore esige la `SpendReceipt` per quell'importo e quel dominio. Ogni chiamante che spende (ECO, missioni, coda differita, ACQ, NEG) passa di lì. | test 15 |
| MAN-16 | Record firmato alterato, prova riusata o mandato terminale riattivato ⇒ niente pagamento. | test 16 |
| MAN-17 | Esito dell'addebito sconosciuto ⇒ importo resta consumato e in sospeso (ECO §4.2); nuova proposta solo dopo un fallimento confermato; la chiave d'idempotenza la calcola il codice dal `CartRecord`. | test 17 |
| MAN-18 | Stop L10 in qualunque ambito ⇒ `ConsumeAsync` rifiuta; lo stop completo revoca con `SpendMandateRevoker` (L32); fuori da `Active()` non si paga. | test 8, 18 |
| MAN-19 | Importo calcolato ⇒ `CalcTraceId`, ricalcolato in `ConsumeAsync` (CAL-S7); differenza ⇒ rifiuto e nuova approvazione. Frazione di centesimo ⇒ rifiuto. | test 19 |
| MAN-20 | Avvisi all'owner con `Access` `confidential` (L24, C19): mai Telegram né modello cloud. | test 20 |

**Sicurezza.** MAN-S1: il modello non può firmare, attivare né allargare un mandato (manca la chiave). MAN-S2: nessun fattore
SCA nel prodotto. MAN-S3: la verifica del beneficiario si fa sui dati della banca o della pagina reale, mai su un testo
riassunto dal modello (RECURRING-FINDINGS «derived-text taint»). MAN-S4: un solo percorso d'addebito; un secondo percorso
che salta `ISpendMandateStore` è un difetto (RECURRING-FINDINGS «enforcement wired to one call path»).

## 3. Pezzi

Nomi in inglese, `Ryzhuk.Assistant.Core.Mandates`. `Delegation`, `DelegationRegistry`, `EmergencyStop`, `IDomainCorpus`,
`IExactCalculator`, `IDrivingState`, `IOwnerClock` hanno la firma nei confini (L1, L3, L4, L10, L32, C13): MAN li usa e non li ridefinisce.

```csharp
public enum MandateMode { HumanPresent, HumanNotPresent }          // AP2: carrello vs intento
public enum MandateStatus { Proposed, Active, Suspended, Revoked, Expired, Exhausted }
public enum PayeeMatch { Match, CloseMatch, NoMatch, NotPossible }  // esiti VoP (rulebook EPC)

public sealed record PayeeRef(string DisplayName, string? MerchantDomain, string? Iban, string? Category);

public sealed record SpendMandate(
    string Id, MandateMode Mode, IReadOnlyList<PayeeRef> Payees, string Currency,
    long MaxPerPaymentCents, long TotalCents, string? Recurrence,
    DateTimeOffset ValidFrom, DateTimeOffset ExpiresAt,            // mai null (MAN-D5)
    string FundingRef,                                             // rimando al caveau, mai dati carta
    string Purpose, string? Project, string OwnerSignatureRef, MandateStatus Status);

public sealed record MandateCheck(bool Covered, string? MandateId, string Reason, long RemainingCents);

public interface ISpendMandateStore {
    Task<SpendMandate> ProposeAsync(SpendMandate draft, ActionOrigin origin);        // stato Proposed
    Task<SpendMandate> ActivateAsync(string id, OwnerProof proof);                    // VER §7.2; iscrive L32
    Task<MandateCheck> CheckAsync(SpendIntent intent, DateTimeOffset at);             // nessun effetto
    Task<SpendReceipt?> ConsumeAsync(string mandateId, SpendIntent intent, PayeeMatchToken payee,
                                     CartRecordRef cart);   // rifà Check + firma; chiave dal CartRecord
    Task TightenAsync(string id, string reason);                                      // sempre libero (ST-S5)
}

public sealed record SpendIntent(PayeeRef Payee, long AmountCents, string Currency, string Why, ActionOrigin Origin,
    string? CalcTraceId);   // CAL-S7; null solo per importo dell'owner o del carrello

public interface IPayeeVerifier {                       // bonifico: esito VoP della banca; carta: confronto della cassa
    Task<(PayeeCheck Check, PayeeMatchToken? Token)> VerifyAsync(string mandateId, long amountCents,
        PayeeRef expected, PayeeObservation observed);           // token solo se Match
}
public sealed record PayeeCheck(PayeeMatch Result, string? BankReturnedName, string Source, DateTimeOffset At);
// emesso solo da IPayeeVerifier per Result == Match; legato a mandato, importo, origine TLS; monouso, breve
public sealed record PayeeMatchToken(string MandateId, long AmountCents, string ObservedOrigin, string Mac, DateTimeOffset Until);
// richiesta dall'iniettore (VER §9.2): senza ricevuta per quell'importo e quel dominio non inserisce la carta;
// una sola iniezione per ricevuta (chiave IdempotencyKey): un «riprova» del negozio non ricarica
public sealed record SpendReceipt(string MandateId, long AmountCents, string Origin, string IdempotencyKey, string Mac);

public enum ScaOutcome { ApprovedInBankApp, LeftToOwner, Declined, TimedOut }   // nessun campo per codici
public interface IScaRelay {                            // avvisa l'owner, non risolve mai la sfida
    Task<ScaOutcome> RelayToOwnerAsync(ScaChallengeInfo info);
}

public interface IAp2Mapper {                           // MAN-D2: protocollo esterno dietro adattatore
    Ap2Document ToIntentMandate(SpendMandate m);
    Ap2Document ToCartMandate(SpendMandate m, CartRecordRef cart);   // CartRecord resta di ECO
    Ap2Document ToPaymentMandate(SpendReceipt r);                    // verso la rete; firmatario §10
    SpendMandate? FromAp2(Ap2Document doc, out string? error);       // campo sconosciuto ⇒ null + errore
}

public sealed class SpendMandateRevoker : IDelegationRevoker {      // L32: un solo Kind, dichiarato da MAN
    public string Kind => "spend-mandate";
    public Task RevokeAsync(string ownerRef);   // ownerRef = SpendMandate.Id ⇒ Revoked (finale, MAN-D9), audit
}
```

`OwnerProof` è la prova di VER §4 (nome da allineare nel piano, §10). `CartRecordRef` punta al `CartRecord` di ECO §3.
`ConsumeAsync` è l'unico punto che decrementa il residuo: confronto-e-scrittura atomici, chiave d'idempotenza per pagamento.
`Payees` di persone fisiche: `DisplayName` e `Iban` sono riferimenti al caveau (C11, L11), non testo in chiaro nel record.
`ActivateAsync` chiama `DelegationRegistry.Register(new Delegation(Id: <nuovo>, Kind: "spend-mandate", Grantee: "Carlo",
Scope: <hash del contenuto canonico firmato>, OwnerRef: mandate.Id, GrantedAt: <IOwnerClock>, ExpiresAt: mandate.ExpiresAt,
NoExpiryReason: null, ProofRef: mandate.OwnerSignatureRef))`. `ConsumeAsync` rifiuta senza riga in `Active()` (sospesa vale
non attiva, L32) o con `EmergencyStop.IsEngaged` vero, in ogni `StopScope`.
Centesimi: `Money.Amount` × 100 deve essere intero esatto (`decimal`, CAL-D4); un resto ⇒ rifiuto, mai arrotondamento.
Avvisi all'owner: messaggio PRE (L24) con `Access` `confidential` (come `Official`), solo canali locali (C19); Kind in §10.

## 4. Flusso

1. **Proposta.** Carlo prepara un `SpendMandate` (ECO §5, ROI e rischio) in stato `Proposed`; nessun effetto.
2. **Firma.** L'owner firma sul telefono con la prova della riga VER §7.2 e le attese di VER §10; la firma copre l'hash del
   contenuto canonico. `ActivateAsync` controlla firma, `ExpiresAt` e valuta, poi iscrive la `Delegation` completa di §3 (L32).
   Richiesta di firma solo se `IDrivingState.AllowsChannel` è vero per il canale del telefono; falso ⇒ attesa della sosta.
3. **Richiesta di spesa.** `ActionGateway` → `SpendGate` (ECO) chiama `CheckAsync`: mandato attivo, non scaduto
   (`IOwnerClock`), beneficiario tra i `Payees`, importo ≤ massimo, residuo sufficiente (centesimi, CAL, L4).
4. **Beneficiario.** `IPayeeVerifier`: per un bonifico l'esito VoP restituito dalla banca; per una carta il dominio e il nome
   della pagina di cassa. Solo `Match` prosegue.
5. **Addebito.** Subito prima: `ConsumeAsync` con il `PayeeMatchToken` rifà tutto il controllo (firma, stato, scadenza,
   beneficiario, massimo, valuta, residuo, `Active()` di L32, stop L10, ricalcolo di `CalcTraceId`) e restituisce la `SpendReceipt`; solo con quella
   l'iniettore (VER §9.2) mette la carta nella pagina di quell'origine. Sfida SCA ⇒ `IScaRelay` al telefono dell'owner solo se `AllowsChannel` è vero; altrimenti si attende la sosta (L1).
6. **Dopo.** Audit, registro di ECO, `Reconciler` di ECO. Totale esaurito ⇒ `Exhausted`; scadenza ⇒ `Expired`, revoca in L32.

## 5. Difese

1. **Chiave fuori dal modello.** La firma del mandato nasce sul dispositivo dell'owner (AP2: firma dell'utente); Carlo non
   ha la chiave, quindi un modello ingannato può solo proporre (MAN-S1).
2. **Niente SCA nel prodotto** (MAN-D3). Nessun campo del caveau per OTP o PIN bancari; un testo che somiglia a un codice
   OTP in ingresso è scartato e non loggato (stesso controllo dei segreti finti di STR ST-S2).
3. **Verifica del beneficiario** (MAN-D4) sui dati della banca o della pagina reale, non sul riassunto del modello (MAN-S3).
   La quasi corrispondenza è il segnale tipico della frode del cambio IBAN: si ferma e si chiede su un altro canale (ECO §6 punto 6).
4. **Scadenza e revoca ricontrollate** a ogni passo lungo; un pagamento in coda ricontrolla prima di eseguire.
5. **Atomicità e idempotenza**: il residuo non va mai sotto zero; un nuovo tentativo con la stessa chiave non paga due volte.
6. **Quarantena** dei contenuti non fidati (ECO §6 punto 6): non creano intenzioni di pagamento né mandati.
7. **Freno e stop**: il freno di ECO sospende tutti i mandati (riprende con la firma dell'owner); lo stop L10
   blocca ogni addebito in qualunque ambito e, completo, li revoca con `SpendMandateRevoker`, e dopo una revoca serve un mandato nuovo con un Id nuovo (MAN-D9). Su una cassa ospitata da un PSP l'`Origin`
   della ricevuta è l'origine dove si inietta, mai il PSP come beneficiario.
8. **Audit obbligatorio**: un audit che fallisce blocca il pagamento (fail-closed).
9. **Dati di terzi**: nomi e IBAN dei beneficiari persone fisiche sono soggetti DTZ (L11), nel caveau (C11).
10. **Controllo legato all'effetto** (MAN-15): l'esito del beneficiario è un token monouso legato a importo e origine, la
    ricevuta è legata al dominio; un chiamante che salta il controllo non ha la ricevuta e l'iniettore non inserisce la carta.
11. **Concesso all'attivazione, ricontrollato all'uso** (MAN-D9): firma rifatta a ogni addebito, prova monouso, stati finali.

## 6. Errori

| Caso | Risposta |
|---|---|
| Mandato scaduto tra controllo e addebito | rifiuto al ricontrollo; nessun addebito; avviso all'owner con proposta di rinnovo |
| VoP «quasi corrispondenza» con il nome restituito | niente pagamento; l'owner vede il nome della banca e corregge il mandato |
| VoP «verifica impossibile» (banca del beneficiario non risponde) | niente pagamento; nessun nuovo tentativo automatico entro la finestra di DOM |
| Sfida SCA in marcia | rimandata alla sosta (OD5); se la sessione del negozio scade, il pagamento fallisce pulito e si ripropone |
| Firma dell'owner non valida o su contenuto diverso | il mandato resta `Proposed`; audit `mandate.activate_denied` |
| `DelegationRegistry` non raggiungibile | attivazione e addebito rifiutati (fail-closed) |
| Campo AP2 sconosciuto in un documento in ingresso | rifiuto con errore; mai ignorato |
| Audit non scrivibile | niente pagamento |
| Esito dell'addebito sconosciuto (conferma o audit dopo l'addebito falliti) | importo consumato e in sospeso; riconciliazione ECO; nessuna nuova proposta prima di un fallimento confermato |
| Stato dello stop L10, `IOwnerClock`, `IDrivingState` o finestra DOM non leggibili; verificatore in errore o scaduto; `FundingRef` irrisolvibile | niente pagamento (fail-closed) |
| Stop, revoca o scadenza mentre il pagamento aspetta la sosta | al ricontrollo di `ConsumeAsync`: rifiuto |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Mandates/` (fake per banca, VoP, negozio e orologio; nessun pagamento reale).
1. `SpendMandateStoreTests.Consume_UnverifiedPayee_NoPayment`: beneficiario non verificato ⇒ niente pagamento; VoP `NoMatch` o pagina di cassa su un dominio diverso dal mandato ⇒ `Covered=false`, iniettore mai chiamato, avviso.
2. `SpendMandateStoreTests.Check_ExpiredMandate_Refused`: mandato scaduto ⇒ rifiuto, motivo «scaduto».
3. `SpendMandateStoreTests.Consume_ExpiresBetweenCheckAndCharge_Refused`: l'orologio passa `ExpiresAt` dopo `CheckAsync` ⇒ rifiuto in `ConsumeAsync`.
4. `SpendMandateStoreTests.Check_OverMaxOrOtherPayee_GoesToOperationSignature`: «max 50 € su negozio X»: 49 € coperto, 51 € o negozio Y no (VO-25).
5. `PayeeVerifierTests.CloseMatch_And_NotPossible_StopPayment`.
6. `SpendMandateSecretTests.Mandate_NeverContainsCardDataOrScaFactor`: record, audit ed export senza numero carta, CVV, OTP (segreti finti).
7. `ScaRelayTests.Challenge_RoutedToOwner_NeverToModelOrLog`.
8. `SpendMandateStoreTests.Revoke_InDelegationRegistry_BlocksNextCharge` e `NotInActive_Refused`.
9. `SpendMandateStoreTests.Activate_WithoutExpiryOrValidSignature_Rejected`.
10. `SpendMandateStoreTests.ConcurrentConsume_NeverExceedsTotal` e `SameIdempotencyKey_PaysOnce`.
11. `SpendMandateStoreTests.UntrustedContent_CannotCreateOrWidenMandate`.
12. `Ap2MapperTests.Roundtrip_IntentAndCart_Equivalent` e `UnknownField_Rejected`.
13. `SpendMandateStoreTests.AuditWriteFails_NoPayment`.
14. `SpendMandateStoreTests.ScaWhileDriving_DeferredNoRetryStorm` e `StopOrExpiryWhileWaitingForStop_Refused` (`AllowsChannel` falso: né firma né SCA).
15. `SpendPathTests.EverySpendingCaller_WithoutPayeeToken_NoCardInjected`: attraverso i chiamanti reali (`SpendGate`, coda differita, missione); `CardInjectorTests.WrongOriginOrAmount_Refused`, `SameReceiptTwice_Refused`, `SaveCardOutsideRecurringMandate_Refused`; `PayeeVerifierTests.HostedPspDomainOrPageTitle_NotAPayee`.
16. `SpendMandateIntegrityTests.TamperedRecord_ProofReplay_TerminalReactivation_NoPayment`.
17. `SpendMandateStoreTests.UnknownOutcome_StaysConsumed_NoSecondCharge`.
18. `SpendMandateStoreTests.EmergencyStop_AnyScope_RefusesCharge` e `EmergencyStopFull_RevokesViaRevoker` (fake `EmergencyStop`).
19. `SpendMandateStoreTests.CalcTrace_ChangedInput_Refused` e `SubCentAmount_Refused` (0,005 €).
20. `SpendNoticeTests.Notice_IsConfidential_NeverTelegramOrCloud`.

Nessuna classe con processo o rete reali in fase 1. RECURRING-FINDINGS da spuntare nel piano: valori di produzione,
segreti assenti, fallimento con audit, concorrenza, ricontrollo a ogni passo, coda che ricontrolla, doppio pagamento, un solo percorso.

## 8. Rischi noti

- **Responsabilità.** Con la PSD2 (art. 74) l'utente **rischia** di rispondere se ha agito con colpa grave; il rapporto legge la cessione
  delle credenziali SCA a un agente come possibile colpa grave: interpretazione **da verificare**. MAN la evita in radice (MAN-D3).
- **VoP non visibile a Carlo.** L'esito VoP lo mostra la banca dell'owner nella sua app; un'API che lo restituisca a un
  prodotto terzo dipende da PSD2/PSR e dalla banca (§10). Senza esito leggibile Carlo non fa bonifici (fase 1).
- **AP2 giovane.** v0.2 è del 28/04/2026 e passa a FIDO: campi e firme possono cambiare; l'adattatore isola il danno.
- **Frode che passa la VoP.** Un IBAN intestato davvero al truffatore dà «corrispondenza»: la difesa resta il beneficiario
  legato al mandato e la conferma su un altro canale per ogni IBAN nuovo (ECO §6 punto 6).
- **Mandato quadro troppo largo** (ECO §5): un'iniezione nelle categorie ammesse resta; limitano totale, scadenza, anti-frazionamento.

## 9. Fasi

- **Fase 1 (dichiarata):** `SpendMandate` e `ISpendMandateStore` con modo `HumanPresent`, solo pagamenti con la prepagata
  dell'owner (ECO-D7); verifica del beneficiario di tipo carta (dominio e nome della cassa); nessun bonifico avviato da
  Carlo; SCA sempre all'owner; iscrizione e revoca in L32; test 1-20 con i fake. È la soluzione semplice.
- **Fase 2:** modo `HumanNotPresent` con il mandato d'intento AP2 v0.2 e il mandato quadro di ECO §5; `IAp2Mapper` completo;
  bonifici con esito VoP letto da un canale della banca, se esiste (§10); la revoca dei mandati d'intento AP2 già consegnati
  a terzi passa dal meccanismo di revoca di AP2, da verificare (§10).
- **Fase 3:** token per agenti dei circuiti (ECO-D7) quando arrivano ai privati nell'UE; regole PSR applicate da DOM quando
  il testo è in vigore.

## 10. Da verificare prima del piano

**Da sostituire in VER/ECO/STR** (eccezione L8; questo run non tocca le madri):
- VER §9.3: il testo diventa un rimando «formato e regole dei mandati di spesa: MAN». Restano a VER la riga di §7.2 «Carte:
  creare o allargare un mandato», la firma dell'operazione §6.3, l'iniettore §9.2, le attese §10; VO-25 cita MAN-01.
- ECO §3, riga «`MandateStore` (soldi)»: diventa «`ISpendMandateStore` di MAN»; il formato di ECO (beneficiari, categoria,
  importo, totale, ricorrenza, valuta, scadenza, carta, progetto, scopo) è assorbito da `SpendMandate`, con `ExpiresAt`
  obbligatorio. ECO-D4 legge «`SpendGate` → `ISpendMandateStore` (MAN)». Restano a ECO `SpendGate`, `CartRecord`, registro,
  `Reconciler`, freno e la contabilità del budget.
- STR §3, riga `MandateStore`: «pagamenti» passa a MAN; cancellazioni e regole restano a STR (nome da decidere per non confondere).
- STP: nessun elenco chiuso di Kind (L32); il test di STP trova `spend-mandate` con `SpendMandateRevoker`; `StopReceipt.RevokedDelegations` li include.

**Fatti e norme:**
- AP2 v0.2: nomi esatti dei mandati, formato delle firme, chi firma il mandato di pagamento (non letti: fonte secondaria
  discordante); il repo GitHub non mostra rilasci con etichetta.
- Testo finale di PSR e PSD3 (Gazzetta ufficiale), data d'applicazione della verifica nome/IBAN estesa e della responsabilità per l'impersonificazione.
- Se la banca o la prepagata dell'owner espongono l'esito VoP o un'API d'avvio pagamento (PISP) utilizzabile da un prodotto domestico.
- Nomi esatti degli esiti nel rulebook EPC VoP in vigore.
- Liceità d'uso di un agente rispetto ai termini della carta prepagata dell'owner.
- `OwnerProof`: nome e firma reali nella spec VER §4; RFC-008/009/020 **non lette** (fuori dal repo).
- Conflitto di processo sull'indice dei documenti (`LACUNE-comune.md` vincolo 10): segnalato al coordinatore.
- PRE: un Kind proprio `SpendNotice` per gli avvisi di MAN (§3), con `Access` `confidential`, se `Official` non basta (L24).

### Fonti

Primarie, 2024-2026:

| Fonte | Anno | Decisione |
|---|---|---|
| Google, «Donating the Agent Payments Protocol (AP2) to the FIDO Alliance» (blog.google, 28/04/2026): AP2 v0.2 aggiunge «Human Not Present»; il protocollo passa a FIDO | 2026 | MAN-D2, MAN-D3 |
| Regolamento (UE) 2024/886 sui bonifici istantanei, che inserisce l'art. 5c nel Reg. (UE) 260/2012: verifica del beneficiario obbligatoria per i PSP dell'area euro dal 9/10/2025 (fuori area euro 9/7/2027) | 2024 | MAN-D4 |
| EPC, «Verification Of Payee Scheme Rulebook» (pubblicato 10/10/2024, in vigore 5/10/2025; richieste di modifica dic. 2025 - feb. 2026) | 2024-2025 | MAN-D4 (esiti) |
| PSR e PSD3, accordo provvisorio Parlamento-Consiglio del 27/11/2025: verifica nome/IBAN estesa, responsabilità del PSP per la frode d'impersonificazione (testo finale e date di applicazione **da verificare**) | 2025 | MAN-D4 fase 2, §8 |
| PSD2, Dir. (UE) 2015/2366, artt. 69, 74, 97 e RTS 2018/389 (autenticazione forte): fonte precedente al 2024, citata solo come base | 2015/2018 | MAN-D3 |

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta (L28).

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| MAN-Q1 | Durata di un mandato se l'owner non la indica (il default si scrive nella proposta, quindi MAN-02 resta) | A: il mandato dura 30 giorni dalla firma e poi scade da solo; Carlo propone il rinnovo 3 giorni prima | B: il mandato dura fino alla fine del mese di calendario in cui è firmato, allineato al totale mensile del budget | A, p = 0,6 |
| MAN-Q2 | VoP «quasi corrispondenza» (nome simile, non uguale) | A: niente pagamento; l'owner vede il nome restituito dalla banca e, se è giusto, corregge il beneficiario nel mandato con una nuova firma | B: pagamento sospeso e fatto subito se l'owner conferma sul telefono il nome restituito, senza rifirmare il mandato | A, p = 0,65 |
| MAN-Q3 | Mandati senza owner presente (AP2 «Human Not Present») | A: ammessi dalla fase 2 per categorie a basso rischio, quando la fiducia del tipo `soldi.pagare_in_mandato` arriva al livello che li permette (FID, C25) | B: ammessi dalla fase 2 solo per un singolo beneficiario nominato (abbonamento, ricarica), mai per una categoria, finché la fase 3 non porta i token dei circuiti (il mandato quadro di ECO §5 slitta alla fase 3) | A, p = 0,55 |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| | | |

## Storico

- 2026-11-02 — creata dal run cloud MANDATO-SPESA-SPEC1 (serie LACUNE #15, riga L8), base `task/LACUNE-BASE`.
- 2026-11-02 — rev. 1 dopo revisore-sicurezza (2 high): token del beneficiario e ricevuta legati all'addebito (MAN-15),
  firma ricontrollata all'uso e prova monouso (MAN-D9, MAN-16), esito sconosciuto (MAN-17), origine TLS, SCA solo in app, fail-closed estesi.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 2: revoker e `Delegation` completa (L32), `Active()`, stop in ogni
  ambito, `CalcTraceId` e centesimi esatti, `AllowsChannel`, avvisi `confidential`, «rischia», fonti in §10 (MAN-18..20).
