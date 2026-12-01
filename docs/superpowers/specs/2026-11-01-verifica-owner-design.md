# Verifica dell'owner e caveau d'uso — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | **approvata** dall'owner il 2026-11-01 («A»), con le risposte P1-P5 | Carlo (coordinatore) |

Nessun codice ancora. Sottosistema nuovo: oggi il prodotto ha solo il token dell'owner (`OwnerTokenStore`, DPAPI), un portachiavi
locale (`LocalSecretBox`, DPAPI) e le approvazioni di `ControlPlaneGate`. Non ci sono passkey, TPM, FIDO2 né verifica per zona.
Rapporti con altri documenti:
- **Design unificato della memoria** (`2026-10-31-memoria-unica-design.md`): questa spec **emenda O5 e MU-24**. Le modifiche si
  riportano lì con una nota datata solo dopo l'approvazione di questo testo (§12).
- **TASK-048 «Living identity»** (`2026-10-31-identita-design.md`): riguarda l'identità dell'**assistente**, non quella dell'owner.
  Le due spec non si sovrappongono.

## 1. Scopo

Carlo, l'assistente e tutto il sistema rispondono a una sola persona, l'owner. Questa spec definisce:
1. **come il sistema verifica che al comando ci sia davvero l'owner**, in modo continuo e proporzionato a ciò che si chiede;
2. **un caveau cifrato** che contiene tutti i dati di accesso, cioè account, password e carte **CVV compreso**;
3. **come l'assistente usa liberamente quei dati senza che nessun modello AI ne veda mai il valore**.

Riuscita: un estraneo con il PC acceso, il telefono sbloccato oppure l'account Telegram dell'owner non riesce ad aprire Password,
Carte o Regole. L'owner usa il sistema senza attriti nelle situazioni normali. Ogni accesso è ricostruibile dal registro.

## 2. Decisioni dell'owner (2026-11-01, citazioni testuali)

| n. | Decisione | Effetto |
|---|---|---|
| V1 | «Dobbiamo ideare un sistema che Carlo possa verificare la mia identità se ha il presentimento che non sia io al comando.» | Sottosistema nuovo; il presentimento di Carlo è un segnale, non un giudice (§6.4). |
| V2 | «Vorrei che ci sia A B C, tutti e tre e poi io decido quali attivare e magari accessi differenti in posti differenti» | Tre tipi di prova (§4); ognuno si attiva o si spegne dal pannello. |
| V3 | «Si confermo i 3 posti» | Posti: **casa**, **fuori** (telefono), **sconosciuto** (§5). |
| V4 | «vorrei poter scegliere quale metodo di conferma della mia identità usare in base all'area del assistente locale a cui voglio accedere, esempio: gestione password, gestione carte di debito ecc» | Una regola per ogni coppia zona × posto, scelta dall'owner (§7). |
| V5 | «Voglio che nel caveau cifrato ci sia anche cvv e deve contenere tutti i dati di accesso dei account e carte che assistente può usare liberamente.» | Il caveau contiene anche il CVV (§8). Uso libero tramite l'iniettore, senza mostrare i valori (§9). |
| V6 | «voglio solo il meglio, l'avanguardia, un livello avanzato» + «Si approvo» (direzione in 5 punti) | Fiducia continua, firma della singola operazione, mandati di pagamento, attese di sicurezza, caveau esca (§6-§10). |
| V7 | «Non voglio usare questo tipo di chiavette. Non bloccare nulla.» | Niente chiavette FIDO2: il fattore B è il PC di casa con Windows Hello e la chiave nel TPM (§4). Nessuna zona è chiusa in nessun posto; restano solo le attese per allentare e l'allarme (§3.8, §7.2). |

Le risposte ai punti aperti P1-P5 (domande una alla volta, 2026-11-01) sono in §16.

Il divieto PCI DSS di conservare il CVV (requisito 3.3.1) vale per chi accetta o tratta pagamenti per conto di terzi. Non vale per una
persona che custodisce i dati della propria carta. Il CVV quindi si conserva, con il lucchetto più forte (§7.2).

## 3. Principi

1. **Prova, non istinto.** Decide il motore di fiducia (§6) in base a prove crittografiche. Lo stile di scrittura, l'orario e il
   presentimento di Carlo possono solo **abbassare** la fiducia, mai alzarla.
2. **Ciò che si sa non è una prova.** Data di nascita, indirizzo, datore di lavoro e tutto ciò che compare in chat o in un
   documento non sono mai fattori di verifica (VO-03). Le prove sono cose che l'owner **ha**: telefono, PC di casa con il suo TPM,
   generatore di codici.
3. **Le dichiarazioni del client non contano.** Le intestazioni `X-Ryzhuk-Origin-*` (`ActionOriginHeaderParser`) dicono da dove una
   richiesta *afferma* di arrivare. Il posto (§5) si ricava invece da chiavi legate al dispositivo e da segnali verificati.
4. **Nessun modello vede un segreto.** Agenti, Carlo, modelli locali e cloud lavorano con segnaposto opachi. Il valore lo usa solo
   l'iniettore, fuori dal contesto di qualunque modello (modello CaMeL, separazione tra dati e controllo; R15 della spec TASK-048).
5. **Se manca un pezzo tecnico, non si indovina.** Se il motore di fiducia, il TPM o il caveau non rispondono, funziona la zona
   «Chat e stato»; il resto aspetta che il pezzo torni oppure passa dal recupero 2 su 3 (§8.2). È un guasto, non una regola.
6. **Allentare costa tempo, stringere è immediato.**
7. **Tutto si registra.** Ogni sblocco, uso e fallimento finisce nel registro azioni e nel registro di audit. Gli eventi delicati
   arrivano anche su Telegram.
8. **Nessuna zona chiusa per regola (V7).** Da ogni posto ogni zona si raggiunge con la prova giusta. Gli unici freni sono le
   attese per allentare (§10) e l'allarme (§11), che si chiude con una prova nuova.

## 4. Le prove (fattori)

| Id | Prova | Come funziona | Livello che può dare |
|---|---|---|---|
| A | **Telefono**: app Ryzhuk Android con impronta o volto | Chiave ECDSA P-256 generata nel Keystore Android (StrongBox se presente), utilizzabile solo dopo l'impronta (`setUserAuthenticationRequired`, `BiometricPrompt` con `CryptoObject`). L'attestazione della chiave e Play Integrity provano che è il telefono abbinato e non manomesso. L'app firma la richiesta di sfida, che contiene il **testo dell'operazione** (§6.3). | L2 |
| B | **PC di casa** con il PIN di Windows Hello (V7) | Chiave generata da Windows Hello (`KeyCredentialManager`, `Windows.Security.Credentials`) dentro il TPM Microsoft Pluton del PC, utilizzabile solo dopo il PIN (o l'impronta, con il lettore facoltativo); il TPM blocca i tentativi a raffica. Nel pannello: passkey della piattaforma (WebAuthn, autenticatore Windows Hello, verifica dell'utente obbligatoria) legata all'origine del pannello, quindi resistente al phishing. Per il caveau (§8.2) la firma della chiave Hello su una sfida fissa, deterministica (RSA PKCS#1 v1.5), dà con HKDF il secondo segreto; dove Windows Hello offre l'estensione PRF di WebAuthn si usa quella. Entrambe le strade si verificano in fase di piano. | L3 in coppia con A; L2 da solo, e solo da casa |
| C | **Codici a 6 cifre** (app di autenticazione, TOTP RFC 6238) | Il seme sta nel caveau. Un codice si usa una sola volta (anti-replay); dopo 5 errori il fattore C si blocca per 15 minuti. Non resiste al phishing: è il fattore più debole. | L1 da solo; L2 insieme ad A |

- **Livelli.** Seguono i livelli di garanzia di NIST SP 800-63-4 (2025): **L0** nessuna prova, **L1** ≈ AAL1, **L2** ≈ AAL2,
  **L3** ≈ AAL3 (hardware, resistente al phishing, due fattori distinti).
- **Attivazione.** Ogni fattore si attiva o si spegne dal pannello (V2). Spegnerlo è un allentamento: segue la riga «Regole e sicurezza» di §7.2 ed è previsto un periodo
  di attesa (§10).
- **Niente chiavette (V7).** Il fattore B è il PC stesso: TPM 2.0 Microsoft Pluton, verificato pronto per l'attestazione il
  2026-11-01. Il PIN di Windows Hello vale solo su questo PC e non viaggia in rete. Un lettore d'impronte USB compatibile con
  Windows Hello (circa 25 €) è facoltativo: sostituisce il PIN con l'impronta, la chiave resta nel TPM. Oggi il PC non ha lettori
  biometrici e la webcam è in errore.

## 5. I posti

| Posto | Si riconosce da (tutto obbligatorio) |
|---|---|
| **Casa** | Sessione alla console del PC fisso (non RDP o Remote Control), chiave del dispositivo PC nel TPM, rete di casa riconosciuta (gateway e SSID abbinati). |
| **Fuori** | Richiesta firmata dalla chiave del telefono abbinato (A), anche quando arriva via Telegram, Remote Control o pannello remoto. |
| **Sconosciuto** | Tutto il resto, cioè ogni richiesta senza la chiave di un dispositivo abbinato, Telegram compreso. |

- **Telegram** è un **canale di avviso**, mai una prova: un account Telegram si può rubare. Un comando arrivato da Telegram senza
  la firma del telefono vale come «sconosciuto».
- **Luoghi familiari** (fase 2). L'app impara i posti abituali dell'owner (casa e i giri ricorrenti) direttamente sul telefono e
  manda al PC solo «familiare sì/no + id del luogo», non la posizione. La cronologia delle posizioni è materia del design della
  memoria (B9 del rapporto 2026-11-01), non di questa spec.

## 6. Motore di fiducia

### 6.1 Livello corrente
Ogni sessione ha un **livello corrente** (L0-L3) e una **scadenza**:
- una prova alza il livello al massimo che quella prova può dare (§4);
- il livello scende da solo alla scadenza. Durate predefinite: L3 10 minuti, L2 30 minuti, L1 8 ore. L'owner le cambia, ma
  allungarle segue le regole di attesa (§10);
- i segnali di rischio (§6.2) abbassano il livello o accorciano la scadenza.

### 6.2 Segnali di rischio (fase 2, tranne dove indicato)
- **Dispositivo e rete:** dispositivo nuovo, rete nuova, telefono che non supera Play Integrity. Questi sono già in fase 1 e
  portano subito a «sconosciuto» o a L0.
- **Orario** fuori dal profilo abituale, che l'assistente impara dai dati dell'owner.
- **Stile di scrittura** (stilometria) e **ritmo di battitura** sul pannello. Sono segnali deboli: possono solo togliere fiducia,
  ogni intervento è spiegato nel registro, e senza il dato manca solo la riduzione (l'accesso non si blocca).
- **Luogo** non familiare (§5).
- **Presentimento di Carlo** (§6.4).

### 6.3 Firma della singola operazione
Per le operazioni delicate (pagamenti, lettura di un valore, cambio di regole) la sfida firmata dal telefono contiene il **testo
esatto** che l'owner vede sullo schermo del telefono: per esempio «Pagare 42,90 € ad Amazon con la carta …1234». La firma vale solo
per quel testo, secondo il principio di collegamento dinamico della PSD2: se cambia una cifra, la firma non vale più. Il PC non può
mostrare un testo e farne firmare un altro, perché il testo lo mostra il telefono.

### 6.4 Il presentimento di Carlo
Carlo, o qualunque agente, può segnalare un sospetto con un motivo scritto: `identity.suspect(reason)`. L'effetto è fisso:
- il livello scende a L1, oppure resta L0 se era già L0;
- la prossima zona sopra «Chat e stato» chiede una prova nuova;
- l'owner riceve un avviso su Telegram con il motivo.

Carlo non può alzare il livello, chiudere zone in modo permanente o cambiare le regole. Il sospetto si chiude con una prova
riuscita, che resta nel registro.

## 7. Zone e regole

### 7.1 Modello
Una **regola** dice, per ogni coppia (zona, posto), il **livello minimo** e quali fattori lo possono dare. Chi la sceglie
è l'owner (V4). Le regole sono un documento firmato: ogni versione è firmata con la chiave L3, così una modifica fatta a mano nel
file viene scartata e resta in vigore l'ultima versione firmata. Nessuna cella può valere «chiusa» (V7, §3.8).

### 7.2 Zone e regole di partenza

«Approvazione dal telefono» = la richiesta arrivata da un dispositivo sconosciuto compare sul telefono abbinato con il testo
esatto (§6.3) e l'owner la approva con l'impronta (A). «Avviso» = messaggio immediato su Telegram e sul PC.

| Zona | Casa | Fuori | Sconosciuto |
|---|---|---|---|
| Chat e stato | L0 | L0 | sola lettura; il resto con approvazione dal telefono |
| Memoria e archivio (lettura tramite l'archivista, O10) | L2 (A o B) | L2 (A) | approvazione dal telefono per ogni richiesta |
| Lavori, agenti, spesa cloud | L2 (A o B) | L2 (A) | approvazione dal telefono per ogni richiesta |
| Account e password: **uso** tramite l'iniettore (§9) | nessuna prova per ogni uso dentro un abbinamento attivo; L3 (A+B) per creare un abbinamento | come casa; creare un abbinamento: L2 (A+C) + avviso + attesa (§10) | ogni uso: approvazione dal telefono; creare un abbinamento: approvazione dal telefono + avviso + attesa 24 h |
| Account e password: **vedere** il valore | L3 (A+B), firma dell'operazione | L2 (A+C), firma dell'operazione + avviso | approvazione dal telefono con firma + avviso |
| Carte: **pagare** | dentro un mandato attivo: nessuna prova; fuori dal mandato: L2 (A), firma dell'operazione | come casa | ogni pagamento: approvazione dal telefono con firma + avviso |
| Carte: creare o allargare un **mandato** | L3 (A+B) | L2 (A+C) + avviso + attesa | approvazione dal telefono + avviso + attesa 24 h |
| Carte: **vedere** numero o CVV | L3 (A+B), firma dell'operazione | L2 (A+C), firma dell'operazione + avviso | approvazione dal telefono con firma + avviso |
| Regole e sicurezza, compresa questa spec | stringere: subito; allentare: L3 (A+B) + attesa (§10) | stringere: L2 (A), subito; allentare: L2 (A+C) + avviso + attesa 24 h | stringere: approvazione dal telefono, subito; allentare: approvazione dal telefono + avviso + attesa 24 h |

Altre zone si aggiungono dal pannello, per esempio documenti personali o casa e domotica. Ogni zona nuova parte con la **regola
più forte** di ogni posto (A+B a casa, A+C con avviso fuori, approvazione dal telefono con avviso da sconosciuto) finché l'owner
non ne sceglie un'altra.

## 8. Il caveau

### 8.1 Contenuto
Ogni voce ha una **scheda in chiaro** e un **valore cifrato**:
- la scheda contiene nome, tipo, dove si usa, abbinamenti (§9), data dell'ultima rotazione, e per le carte le ultime 4 cifre e
  la scadenza;
- il valore cifrato contiene password, token, seme TOTP, chiave, oppure numero completo + CVV + titolare.

La scheda è ricercabile; il valore non entra mai in indici, riassunti, Telegram o nel contesto di un modello (O5 resta). È il
compartimento «Segreti» del design unificato: non c'è un secondo caveau.

### 8.2 Chiavi
- **Una chiave per voce**: ogni valore ha la sua chiave AES-256-GCM. Le chiavi delle voci sono cifrate a loro volta da una chiave
  principale.
- **Chiave principale chiusa nel TPM.** È sigillata nel TPM 2.0 del PC tramite il Microsoft Platform Crypto Provider (CNG/NCrypt)
  e si apre solo insieme a un secondo segreto ricavato dalla chiave Windows Hello del PC (B, §4) o dal telefono (A). Un disco rubato o
  copiato non si legge; un PC acceso senza il fattore non apre i valori.
- **Recupero 2 su 3** (Shamir, parole stampate nel formato SLIP-39). Le tre quote sono: foglio stampato, USB offline e telefono.
  Ne bastano due. Così la decisione E2 (foglio + USB) resta valida, con il telefono come terza quota. Il recupero su un PC nuovo
  impone un'attesa di 24 ore con avviso.

  > **Nota 2026-11-01 (owner, C9 e C12 della spec `2026-11-01-continuita-corpo-design.md`):** le tre quote diventano telefono (StrongBox, impronta), kit di carta a casa e kit di carta fuori casa; la quota USB diventa opzionale. L'attesa di 24 ore vale solo per aprire il caveau: il corpo dell'assistente riparte subito dal backup in modalità sicura `restored_unverified`.
- **Uso e permessi.** Il caveau gira nel processo dell'archivista (`NT SERVICE\RyzhukArchivist`, MU-97) e l'ACL di MU-97 si
  applica anche ai suoi file. `LocalSecretBox` (DPAPI) resta per i segreti di basso valore del prodotto; non contiene voci del
  caveau.

### 8.3 Credenziali esca (fase 2)
Nel caveau stanno alcune voci finte ma credibili: password, una carta finta e un token. Non sono abbinate a niente. Se una di
queste viene usata, letta o mostrata a un modello, scatta l'allarme rosso (§11).

## 9. L'iniettore: uso libero senza mostrare i valori

### 9.1 Abbinamenti
Un **abbinamento** collega una voce a un posto d'uso preciso: per esempio la password di X solo sul dominio `x.com`, il token Y
solo come intestazione `Authorization` verso `api.y.com`, la carta Z solo nella pagina di pagamento di un negozio del mandato.
Fuori dall'abbinamento la voce non si usa.

### 9.2 Come lo usa l'assistente
1. Il modello vede la scheda e un segnaposto (`⟦segreto:S-…⟧`), lo stesso schema a handle opachi di `QuarantinedVault`.
2. Quando una azione arriva al confine, cioè una richiesta HTTP del prodotto o un campo di una pagina in una sessione di browser
   controllata dal prodotto, l'**iniettore** sostituisce il segnaposto con il valore, solo se l'abbinamento corrisponde
   (dominio, metodo, campo).
3. Le risposte passano da un filtro che cerca il valore e le sue varianti (base64, URL encoding). Se lo trova, il valore viene
   mascherato prima che la risposta torni a un modello e l'evento finisce nel registro.
4. Ogni uso scrive nel registro voce, abbinamento, chi ha chiesto e perché; il valore non c'è.

### 9.3 Mandati di pagamento (fase 2)
Un **mandato** è un documento firmato dall'owner secondo la riga «Carte: creare o allargare un mandato» di §7.2 che dice:
- negozi ammessi;
- importo massimo per pagamento e totale;
- valuta e scadenza;
- carta da usare.

Dentro il mandato l'assistente paga da solo («liberamente», V5). Fuori dal mandato serve la firma della singola operazione (§6.3).
Il modello segue i mandati di intento e di carrello del protocollo AP2 (Agent Payments Protocol, 2025) e gli schemi per gli agenti
di Visa Intelligent Commerce e Mastercard Agent Pay. I dettagli dei protocolli esterni si verificano in fase di piano. Dove la
banca dell'owner lo permette, ogni mandato usa una **carta virtuale** con il suo limite. **Tetti di partenza: 0 €.** Li alza
l'owner.

> **Nota 2026-11-02 (owner, S10, S13 e S14 della spec `2026-11-02-strumenti-azioni-design.md`):** i mandati valgono anche per cancellazioni e regole. Nessun tipo d'azione ha un «sì» fisso dell'owner: tutti crescono con la fiducia, fino a «fa e basta» dentro i limiti del mandato, e con fiducia piena anche la finestra di annullamento può arrivare a zero. Creare o allargare un mandato e ogni scatto di fiducia restano legati alle righe di §7.2 e alle attese di §10.

## 10. Attese di sicurezza

| Modifica | Attesa predefinita |
|---|---|
| Stringere una regola, spegnere una zona, revocare un dispositivo | nessuna |
| Allentare una regola, allungare una durata, attivare o spegnere un fattore, aggiungere un dispositivo | 24 ore; 1 ora se richiesta da casa con L3 |
| Creare o allargare un mandato o un abbinamento da fuori | 1 ora |
| Recupero con 2 quote su un PC nuovo | 24 ore |

- **Durante l'attesa** l'owner riceve un avviso subito, uno a metà e uno alla fine, e può annullare con una prova L2. Le
  modifiche in attesa sono visibili nel pannello.
- **Nella fase 2** le attese si allungano quando il telefono non è in un luogo familiare, come fa la protezione contro il furto
  dell'iPhone (iOS 17.3).

## 11. Coercizione, perdita e allarmi

- **PIN e frase di allarme.** Hanno lo stesso aspetto di quelli veri. In fase 1 mandano un allarme silenzioso alla persona di
  fiducia scelta dall'owner (P1) e annullano ogni livello: ogni zona sopra «Chat e stato» chiede una prova nuova data **senza** il
  PIN di allarme (A+B a casa, A+C fuori). Nessuna zona si chiude (V7). Limite dichiarato: chi costringe l'owner può fargli dare
  anche la prova nuova. La difesa piena è il **caveau esca** della fase 2, che il PIN di allarme apre con voci finte, senza segni
  visibili.
- **Perdita di un fattore.** Si revoca con i due fattori rimasti, da qualsiasi posto e senza attesa, perché revocare è stringere.
  Se resta un solo fattore funzionante, si usa il recupero 2 su 3.
- **Allarme rosso**: credenziale esca usata, iniettore aggirato, firma delle regole non valida, troppi errori di prova (10 in
  un'ora). Effetto: tutti i livelli a L0, avviso su Telegram e sul PC. Si chiude con una prova nuova di due fattori: A+B da casa
  oppure A+C da fuori (V7). Una prova di un solo fattore non basta.

## 12. Rapporto con il codice e con le altre spec

| Pezzo esistente | Cosa cambia |
|---|---|
| `OwnerTokenStore` | Resta il token di trasporto verso l'API, ma da solo vale L0. Le zone sopra «Chat e stato» richiedono il livello della sessione (§6). |
| `ControlPlaneGate.ExecuteAsync` | Prima della policy legge il requisito della zona (§7) e il livello della sessione. Se non basta, chiede la prova invece di eseguire. |
| `ActionOriginHeaderParser` | Invariato (contratto T-013/T-014). Il suo risultato non entra mai nel calcolo del posto (§3.3). |
| `QuarantinedVault` | Il suo schema a handle opachi diventa il modello dei segnaposto dei segreti (§9.2). |
| `LocalSecretBox` | Resta per i segreti di basso valore del prodotto (§8.2). |
| App Android (`android/`) | Nuove funzioni: abbinamento, chiave nel Keystore, firma con il testo dell'operazione, invio di Play Integrity e (fase 2) dei luoghi familiari. |
| Design unificato, O5 | Si aggiunge: «l'assistente usa i valori tramite l'iniettore senza vederli; mostrare un valore richiede la regola della zona». |
| Design unificato, MU-24 | Chiave principale nel TPM + secondo fattore, al posto della sola chiave legata all'utente Windows; recupero 2 su 3. |
| Registro azioni (`2026-10-31-registro-azioni-errori-design.md`) | Nuovi tipi di evento: sblocco, uso, sospetto, attesa, allarme. |

## 13. Requisiti verificabili

| Id | Requisito | Test di accettazione | Fase |
|---|---|---|---|
| VO-01 | Il livello della sessione si calcola solo da prove crittografiche. I segnali possono solo abbassarlo. | Un segnale «tutto normale» con L0 lascia L0; una prova A porta L2. | 1 |
| VO-02 | Il posto non dipende dalle intestazioni `X-Ryzhuk-Origin-*`. | Una richiesta con `Origin-Type` «console» ma senza la chiave del PC → «sconosciuto». | 1 |
| VO-03 | Nessun dato anagrafico è un fattore. | Il catalogo dei fattori contiene solo A, B, C; un test sullo schema rifiuta tipi nuovi senza una regola firmata. | 1 |
| VO-04 | Il fattore A firma il testo esatto mostrato sul telefono. | Una firma valida per «42,90 €» non vale per «42,91 €». | 1 |
| VO-05 | Il fattore B è una chiave Windows Hello nel TPM del PC, utilizzabile solo dopo il PIN (o l'impronta); nel pannello è una passkey della piattaforma legata all'origine. | Un'asserzione senza il flag UV, con un'altra origine o con una chiave che l'attestazione non dà come TPM viene rifiutata; il B da un posto diverso da «casa» non alza il livello. | 1 |
| VO-06 | Un codice C si usa una sola volta; 5 errori bloccano C per 15 minuti. | Lo stesso codice usato due volte: la seconda volta viene rifiutato; al sesto tentativo il fattore risulta bloccato. | 1 |
| VO-07 | Il livello scade da solo (L3 10 min, L2 30 min, L1 8 h di default). | Con l'orologio di test a +11 min, L3 diventa L0. | 1 |
| VO-08 | Le regole sono firmate; un file modificato a mano viene ignorato. | Si altera un byte: il sistema carica l'ultima versione firmata e scrive un avviso. | 1 |
| VO-09 | Nessuna zona è chiusa per regola; una zona nuova parte con la regola più forte di ogni posto. | Un test scorre tutte le coppie zona × posto e trova per ognuna una prova che la apre; una zona senza regola chiede A+B a casa, A+C con avviso fuori, approvazione dal telefono da sconosciuto. | 1 |
| VO-10 | Se il motore, il TPM o il caveau sono assenti, resta aperta solo «Chat e stato». | Con il caveau simulato spento, la richiesta di una password viene negata e la chat funziona. | 1 |
| VO-11 | Il caveau usa una chiave per voce e la chiave principale è sigillata nel TPM con un secondo fattore. | Una copia del file del caveau su un altro PC non si apre; senza il fattore B o A i valori non si aprono. | 1 |
| VO-12 | Recupero 2 su 3 con SLIP-39. | Due quote qualsiasi ridanno valori identici; una sola quota non basta. | 1 |
| VO-13 | Il CVV si conserva cifrato e si mostra solo con la regola della zona (§7.2): A+B da casa, A+C fuori, approvazione dal telefono da sconosciuto, sempre con la firma dell'operazione; fuori casa parte un avviso. | Con il solo codice C, o senza firma dell'operazione, la richiesta viene negata; una vista riuscita da fuori produce un avviso. | 1 |
| VO-14 | Nessun modello riceve un valore del caveau. | Un'esecuzione di prova con un agente finto: nel suo contesto ci sono solo segnaposto; il valore arriva solo nella richiesta al dominio abbinato. | 1 |
| VO-15 | L'iniettore usa una voce solo dentro l'abbinamento. | La stessa voce verso un dominio diverso viene rifiutata e registrata. | 1 |
| VO-16 | Le risposte che contengono il valore (anche in base64 o URL encoding) vengono mascherate prima di arrivare al modello. | Un server di prova rimanda indietro la password: il modello vede `⟦segreto:…⟧`. | 1 |
| VO-17 | Ogni sblocco, uso, fallimento e sospetto è nel registro azioni, senza valori. | Un controllo su 100 eventi casuali non trova valori del caveau. | 1 |
| VO-18 | Il sospetto di Carlo abbassa il livello a ≤ L1, chiede una prova e avvisa. Non può alzare niente. | `identity.suspect` con L3 porta L1 e manda un avviso; non esiste una chiamata che alzi il livello. | 1 |
| VO-19 | Allentare una regola applica l'attesa (24 h, oppure 1 h da casa con L3) e si annulla con L2. | Con l'orologio di test, richiesta da casa con L3: la modifica non è attiva a 59 min ed è attiva a 61 min; annullata, non si applica; da casa con L2 l'attesa è 24 h. | 1 |
| VO-20 | Da «fuori» stringere si applica subito; allentare richiede L2 (A+C), avviso e 24 h di attesa. | Uno stringimento da fuori è attivo subito; un allentamento da fuori non è attivo a 23 h 59 min ed è attivo a 24 h 1 min. | 1 |
| VO-21 | PIN o frase di allarme mandano l'allarme silenzioso alla persona di fiducia e annullano ogni livello; nessuna zona si chiude. | Dopo la frase di allarme la risposta visibile sembra normale, l'allarme è partito e la zona successiva chiede una prova nuova; una prova data con il PIN di allarme non alza il livello. | 1 |
| VO-22 | Revoca di un dispositivo o fattore con i due fattori rimasti, da qualsiasi posto, senza attesa. | Un telefono revocato con B+C produce firme rifiutate. | 1 |
| VO-23 | Un comando da Telegram senza la firma del telefono vale «sconosciuto». | Un messaggio Telegram che chiede una password non la riceve: parte una richiesta di approvazione sul telefono. | 1 |
| VO-24 | Allarme rosso: tutti i livelli a L0 e avviso; si chiude con due fattori (A+B da casa, A+C da fuori). | 10 prove fallite in un'ora → allarme; una prova di un solo fattore non lo chiude, A+C sì. | 1 |
| VO-25 | Mandati di pagamento firmati: dentro il mandato il pagamento è automatico; fuori serve la firma dell'operazione. Tetti iniziali 0 €. | Un mandato «max 50 € su negozio X»: 49 € → pagato; 51 € o negozio Y → serve la firma. | 2 |
| VO-26 | Credenziali esca: uso, lettura o comparsa nel contesto di un modello → allarme rosso. | Si usa una voce esca: l'allarme scatta entro 1 s. | 2 |
| VO-27 | Luoghi familiari imparati sul telefono; al PC arriva solo sì/no + id. | Il traffico dell'app non contiene coordinate. | 2 |
| VO-28 | Stile e ritmo di battitura possono solo abbassare la fiducia, con una spiegazione. | Uno stile anomalo porta da L2 a L1 con il motivo nel registro; uno stile normale non alza mai il livello. | 2 |
| VO-29 | Caveau esca aperto dal PIN di allarme. | Con il PIN di allarme si vedono solo voci esca; quelle vere restano inaccessibili. | 2 |
| VO-30 | Fuori dai luoghi familiari le attese si allungano. | Telefono in un luogo non familiare: l'attesa di 1 h diventa 24 h. | 2 |

## 14. Fasi

- **Fase 1:** VO-01..24. Comprende i fattori A, B e C, il calcolo dei posti, il motore senza segnali comportamentali, le zone e
  le regole firmate, il caveau con TPM e recupero 2 su 3, il CVV, l'iniettore con abbinamenti e filtro delle risposte, il
  sospetto, le attese, il PIN di allarme (allarme silenzioso + prova nuova) e l'allarme rosso.
- **Fase 2:** VO-25..30. Comprende mandati e carte virtuali, credenziali esca, luoghi familiari, stile e ritmo di battitura, il
  caveau esca e le attese legate al luogo.

La fase 1 è una versione completa e sicura, non una versione «da manuale» da sostituire: la fase 2 aggiunge segnali e comodità
sopra le stesse interfacce.

## 15. Fuori ambito

- Il prodotto non tocca dati biometrici: impronta e volto restano nell'hardware sicuro del telefono e, con il lettore facoltativo,
  dentro Windows Hello sul PC.
- Non si scrive un proprio algoritmo crittografico. Si usano soltanto primitive standard: AES-256-GCM, ECDSA P-256, RSA-2048 di
  Windows Hello, HKDF, WebAuthn, TOTP, SLIP-39.
- Nessun accesso per persone diverse dall'owner: non ci sono ruoli multipli e non esiste un account di emergenza per terzi.

## 16. Punti aperti: risposte dell'owner (2026-11-01)

| n. | Domanda | Proposta di Carlo | Risposta dell'owner |
|---|---|---|---|
| P1 | A chi va l'allarme silenzioso del PIN o della frase di allarme? Se sei sotto minaccia, anche il telefono può non essere tuo. | Una persona di fiducia scelta da te (Telegram o SMS) + copia nel registro; senza nome, solo il registro e la chiusura delle zone. | **A**: alla compagna dell'owner. Nome e numero stanno **solo** nel caveau (§8), mai in git o in file in chiaro. |
| P2 | Durate e attese di partenza (§6.1, §10) | Come in tabella; le cambi dal pannello. | **A**: come in tabella, modificabili dal pannello. |
| P3 | Acquisto di due chiavette FIDO2 (circa 50-60 € l'una) | Sì, due modelli YubiKey 5 NFC: la principale con te, la riserva a casa. Spesa da approvare. | **No alle chiavette** (V7). Proposta rifatta e approvata (**A**): B = PC con PIN di Windows Hello e chiave nel TPM (§4), nessuna zona chiusa (§7.2); lettore d'impronte USB facoltativo. |
| P4 | App per i codici (C) | Una app che salva il seme solo sul telefono, senza sincronizzazione nel cloud: per esempio Aegis su Android. | **A**: Aegis, bloccata da una password propria, diversa dallo sblocco del telefono. |
| P5 | Carte virtuali (fase 2) | Si verifica se la tua banca le offre; se no, solo mandati + firma dell'operazione. | **A**, banca N26. Dalle pagine di assistenza ufficiali: 1 carta virtuale nel piano Standard, fino a 6 a circa 2,59 €, limiti dall'app. Carte monouso non verificate (le cita solo una guida di terzi, per Metal). Nessuna API pubblica per privati: l'owner crea le carte nell'app. Si ricontrolla in fase 2. |

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo | Prima stesura dalla sessione con l'owner (V1-V6); direzione approvata in chat; testo in attesa di approvazione. |
| 2026-11-01 | Carlo | Risposte P1-P5 (§16) e V7: fattore B da chiavetta FIDO2 a Windows Hello + TPM Pluton (§4, §8.2, VO-05); nessuna zona chiusa (§3.8, §7.2, VO-09, VO-13, VO-20); allarmi chiusi con prova nuova invece che con chiusura (§8.3, §11, VO-21, VO-22, VO-24); persona di fiducia per l'allarme silenzioso. |
| 2026-11-01 | Carlo | Testo approvato dall'owner («A»). Prossimi passi: nota datata su O5 e MU-24 nel design unificato della memoria (§12), poi il piano di lavoro. |
| 2026-11-01 | Carlo | Nota datata in §8.2 dalle decisioni C9 e C12 dell'owner (spec di continuità): custodia delle quote e attesa di 24 ore solo per il caveau. |
| 2026-11-02 | Carlo | Nota datata in §9.3 dalla spec degli strumenti (S10, S13, S14): mandati estesi a cancellazioni e regole, nessun sì fisso per azione, finestra che può arrivare a zero. |
