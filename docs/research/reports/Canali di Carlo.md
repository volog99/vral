# Una voce, un filo, molti canali

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (rapporto di ricerca, input per CANALI-SPEC1; non è prova di implementazione; non è parere legale) | Carlo (coordinatore, fork di lavoro, Claude Opus 5.5), da due note in `docs/research/research_notes/Canali di Carlo/` |

Lo stato dell'arte del 2026 conferma la forma voluta dall'owner («io voglio parlare solo con 1 solo», 2026-11-01): **un solo
punto d'ingresso** che collega tutti i canali a una sola conversazione e a una sola memoria. È la forma dei gateway personali
del 2026 (OpenClaw, Hermes Agent). Lo stesso anno mostra anche il prezzo dell'errore. Decine di migliaia di gateway OpenClaw
erano esposti su Internet, molti senza autenticazione. L'iniezione indiretta di istruzioni li ha trasformati in porte di
servizio persistenti, e una CVE sopravviveva tra le sessioni scrivendo nei **file di memoria** dell'agente. Il canale è quindi
la parte più esposta di Carlo: niente porte aperte, solo l'owner nell'elenco, e nessun contenuto in arrivo scrive mai memoria,
regole o abilità.

Legenda: **[verificato]** letto o cercato in questa sessione; **[dalla memoria]** conoscenza di fondo da ricontrollare prima
del piano; «(secondaria)» la fonte primaria non è stata letta.

## Quattro livelli di avviso bastano per ogni piattaforma

Android dà l'importanza per **canale di notifica**. Il livello «urgente» suona e mostra il riquadro in alto, e il permesso di
passare il «Non disturbare» è per canale e lo decide l'utente
([Android](https://developer.android.com/training/notify-user/channels.html)) [verificato]. Apple ha quattro livelli:
`passive`, `active`, `timeSensitive` e `critical`. Il livello `critical` ignora il silenzioso e richiede un permesso speciale
di Apple ([Apple](https://developer.apple.com/tutorials/data/documentation/usernotifications/unnotificationinterruptionlevel.md))
[verificato]. ntfy ha cinque priorità; la massima vibra a lungo e può continuare finché non si conferma
([ntfy, secondaria](https://simplemonitor.readthedocs.io/en/latest/alerters/ntfy.html)) [verificato].

Per Carlo bastano quattro livelli, e si mappano su tutte le piattaforme:

| Livello | Uso | Equivalente |
|---|---|---|
| **P0 allarme** | il pericolo è adesso | critical / urgent |
| **P1 subito** | serve l'owner ora | time-sensitive |
| **P2 riepilogo** | va nel riepilogo | passive |
| **P3 silenzioso** | resta nel filo e nel registro | nessuna notifica |

La regola RETE D4, «subito solo i 3 allarmi», è già un P0 con una lista chiusa.

## Tre riepiloghi al giorno, mai zero

Nello studio randomizzato di Fitz e colleghi (2019, n = 237) chi riceveva le notifiche **tre volte al giorno** (9, 15, 21) si
sentiva più attento, di umore migliore, più padrone del telefono e meno stressato. Il raggruppamento ogni ora dava pochi
vantaggi. **Nessuna notifica aumentava ansia e paura di perdersi qualcosa**
([Duke](https://scholars.duke.edu/publication/1402953)) [verificato]. L'abstract si contraddice sulla produttività. Il
campione è indiano, lo studio dura due settimane e si basa su quello che i partecipanti dichiarano. Il prodotto ha già due
appuntamenti: il riepilogo del mattino alle 08:00 (TASK-049) e quello della sera alle 21:00 (RETE RC-10). Ne serve uno a metà
giornata, e il filo deve restare sempre consultabile.

## Quando interrompere si misura

ProAgentBench (2026) valuta il «quando intervenire» con un F1 che pesa insieme le interruzioni inutili e le occasioni perse
([arXiv 2602.04482](https://arxiv.org/pdf/2602.04482)) [verificato]. Un agente proattivo di programmazione del 2025 **riduce
da solo** la frequenza degli interventi e annulla quello che ha in sospeso quando l'utente comincia a parlare
([arXiv 2502.18658](https://arxiv.org/pdf/2502.18658)) [verificato]. Per Carlo il livello di un evento lo decide una tabella
in codice, perché l'urgenza è una proprietà dell'evento. I modelli non decidono mai un P0. Le correzioni dell'owner servono
invece a tarare il **momento** e la **forma** dell'avviso.

## Telegram avvisa, ma non protegge i segreti

I bot di Telegram parlano con i server di Telegram. Solo le chat segrete sono cifrate da un capo all'altro e i bot non ci
entrano: il bot legge tutto e il server conserva tutto ([Telegram](https://core.telegram.org/api)) [verificato]. Telegram
resta quindi un ottimo canale per dire «è successo X, apri l'app». Non è adatto a contenuti privati né a fare da prova
d'identità, e questo coincide con la spec VERIF §5. Dalla versione 9.3 (2025-12-31) la Bot API ha `sendMessageDraft`, che
mostra la risposta mentre viene generata ([changelog](https://core.telegram.org/bots/api-changelog)) [verificato]. È la
«risposta in due tempi» della Mente (MC-07).

Lo stato dell'arte della cifratura da un capo all'altro è Signal con SPQR, il «triple ratchet» post-quantistico rilasciato il
2025-10-02 e analizzato formalmente ([Signal](https://signal.org/blog/spqr/)) [verificato]. Per i gruppi lo standard IETF è
MLS (RFC 9420) [dalla memoria]. Carlo non ha bisogno di un'app di terzi. I contenuti privati viaggiano solo nella **sua** app,
con chiavi generate nel Keystore dei telefoni e nel TPM del PC.

## Il telefono si sveglia con una spinta vuota e parla su una rete propria

Google raccomanda FCM al posto di una connessione permanente fatta in casa. La priorità alta va usata solo per messaggi che
finiscono in una notifica ([Doze](https://developer.android.com/training/monitoring-device-state/doze-standby)) [verificato].
UnifiedPush con ntfy è la strada senza Google ([Nextcloud](https://nextcloud.com/?p=430119)) [verificato]. La scelta
migliore è una **spinta FCM senza contenuto**, che porta solo un identificativo casuale. Il contenuto si scarica poi sul
canale cifrato di Carlo, e UnifiedPush resta come alternativa.

Per raggiungere il PC di casa senza aprire porte, la soluzione comune è una rete mesh WireGuard (Tailscale, oppure Headscale
in proprio). Su Android l'opzione «VPN sempre attiva» a volte si stacca dopo un periodo di inattività, quindi va misurata
([forum Tailscale](https://forum.tailscale.com/t/android-alwayson-waning-sentiments-re-tailscale/3984)) [verificato, secondaria].
Tailnet Lock impedisce al server di coordinamento di aggiungere dispositivi da solo [dalla memoria]. Sopra la rete ogni
richiesta resta firmata dalla chiave del dispositivo: la mesh non è mai l'unico lucchetto.

## Il telefono di Carlo è un canale vero, ma non una prova

Il ruolo Android `ROLE_SMS` dà all'app predefinita gli SMS in arrivo (`SMS_DELIVER`). `ROLE_CALL_SCREENING` serve a filtrare
le chiamate ([RoleManager](https://developer.android.com/reference/android/app/role/RoleManager)) [verificato]. Da Android 15
i codici monouso sono nascosti alle app che leggono le notifiche. L'app SMS predefinita riceve invece il messaggio
direttamente, quindi il telefono di Carlo deve tenere `ROLE_SMS`
([Android Authority](https://androidauthority.com/android-15-two-factor-authentication-codes-3492585)) [verificato].

In Italia solo l'intestatario chiede la sostituzione della SIM o la portabilità (AGCOM 86/21/CIR), e la SIM è intestata a
una persona identificata ([smartworld](https://www.smartworld.it/news/attivazione-sim-semplificata-spid-cie.html))
[verificato, secondaria]. Un SMS o una chiamata «dal numero dell'owner» non prova niente, perché il numero del chiamante si
falsifica. Un comando via SMS vale come «sconosciuto», a meno che non contenga un codice del fattore C.

## Con il PC spento, Carlo resta raggiungibile

LiteRT-LM fa girare Gemma su Android: Gemma 4 E2B produce circa 50 token al secondo, con circa 0,3 s per il primo token, su
un telefono di fascia alta. Sono numeri di Google ([LiteRT-LM](https://ai.google.dev/edge/litert-lm/overview)) [verificato].
In fase 2 il telefono di Carlo può quindi rispondere in «modalità ridotta» (PORTA PC-19 T1) quando il PC è spento. In fase 1
basta il livello T0, solo codice: il telefono avvisa, accoda, prova a riaccendere il PC e riversa tutto nel filo quando il PC
torna. Per non avere due risposte allo stesso messaggio, un solo dispositivo alla volta tiene il canale, con un **lease**. È
la stessa lezione dei gateway Signal: due ascoltatori sullo stesso numero rispondono due volte
([Hermes](https://hermes-agent.nousresearch.com/docs/user-guide/messaging/signal)) [verificato, secondaria].

## Raccomandazioni per la spec

1. Un solo filo e una sola memoria. Ogni turno registra il canale (`origin_channel`, già presente). La risposta va sul canale
   da cui è arrivata la domanda e le copie sugli altri canali sono silenziose.
2. Quattro livelli P0-P3 decisi da una tabella in codice. Il P0 ha una lista chiusa e passa le ore di silenzio.
3. Tre riepiloghi al giorno: 08:00, 14:00 e 21:00.
4. Le ore di silenzio partono da un valore iniziale e poi vengono proposte dalle misure.
5. Telegram porta solo avvisi e chat non private. I contenuti privati passano dall'app di Carlo, cifrati da un capo all'altro.
6. Una sola app companion con due profili: quello dell'owner (fattore A, freno, «PC perso») e quello di Carlo (SIM, SMS,
   chiamate, sentinella).
7. Una spinta FCM vuota sveglia il telefono, il contenuto passa su una mesh WireGuard con Tailnet Lock e ogni richiesta è
   firmata dalla chiave del dispositivo. UnifiedPush resta come alternativa.
8. Il P0 non confermato sale per gradi: app e Telegram, poi SMS dalla SIM di Carlo, poi una chiamata.
9. Con il PC spento, il telefono di Carlo fa da sentinella: prende il lease del canale, risponde in T0, accoda e riversa.
10. In modalità guida passa solo il P0, letto ad alta voce in vivavoce.
11. Il contenuto in arrivo da altri non è fidato e non scrive mai memoria, regole o abilità. Nessuna porta resta aperta.
12. Si misurano latenze, conferme, notifiche per livello e correzioni dell'owner.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (fork di lavoro) | Prima stesura da due note di ricerca, per la spec dei canali (CANALI-SPEC1). Stato: proposed. |
