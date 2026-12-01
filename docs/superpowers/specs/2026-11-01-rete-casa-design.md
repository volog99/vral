# Sorveglianza della rete di casa e memoria di rete: design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | **proposed**: le sezioni 1-4 sono state approvate in chat dall'owner il 2026-11-01; testo rivisto dopo la ricerca lo stesso giorno; D7 e D8 decise dall'owner il 2026-11-02 (§1.1); il testo attende approvazione | Carlo (coordinatore) |

Non c'è ancora codice. È un sottosistema nuovo: oggi il prodotto non osserva la rete locale.

Rapporti con altri documenti:
- **Ricerca:** solo materiale di progetto, non prova un'implementazione.
  - `docs/research/reports/Rete di casa allarmi e memoria.md`: il rapporto, con le 25 modifiche da cui viene la revisione del 2026-11-01;
  - `docs/research/research_notes/Rete di casa allarmi e memoria/`: le note (`allarmi_sicurezza.md`, `metadati_traffico_propri.md`, `memoria_rete.md`);
  - `docs/research/research_notes/Monitoraggio rete di casa e memoria/inventario_dispositivi.md`.
- **Memoria unica** (`2026-10-31-memoria-unica-design.md`): questa spec aggiunge la sezione «Rete». La nota datata si riporta lì solo dopo l'approvazione di questo testo (§10).
- **Verifica dell'owner** (`2026-11-01-verifica-owner-design.md`, piano P1): per leggere la memoria di rete servono la zona `memory` e la stessa tabella dei livelli.
- **TASK-049b** (riepilogo su Telegram): gli allarmi usano lo stesso canale. Finché 049b non è implementato, passano dal tray e dal pannello.

## 1. Scopo e decisioni dell'owner

Carlo è collegato alla rete di casa, in wifi o via cavo al modem. Tiene l'inventario di ogni dispositivo collegato, custodisce le impostazioni da cui dipende la fiducia di tutta la casa (gateway, DHCP, DNS, IPv6, sicurezza del Wi-Fi), avvisa l'owner quando c'è un rischio e ricorda tutto, giorno per giorno, con prove che la memoria non è stata ritoccata.

| ID | Domanda | Risposta dell'owner (2026-11-01) |
|---|---|---|
| D1 | Perimetro | **A, sicurezza della casa.** Inventario, allarmi e memoria per giorno. Traffico solo dei dispositivi dell'owner o di chi ha dato il consenso. |
| D2 | Davanti a un dispositivo sconosciuto | **A: osserva e avvisa**, non blocca. Nessun hardware nuovo. |
| D3 | Lettura dal modem | **A, sì, ma configurata più avanti.** In R1 il collettore del modem è scritto e spento. |
| D4 | Avvisi | **A: subito solo i 3 allarmi** (§4, RC-09). Il resto va nel riepilogo serale. |
| D5 | Traffico dei dispositivi dell'owner | **A: metadati** (dominio, IP, porta, byte, durata, programma). I pacchetti completi non si registrano. |
| D6 | Architettura | **1 e 2:** modulo dentro Carlo, con NetAlertX come fonte in più in sola lettura. La memoria resta una sola, quella di Carlo. |

**Fuori perimetro, sempre:** contenuto e metadati del traffico dei dispositivi che non sono dell'owner e senza consenso registrato, comprese le loro query DNS. Fuori perimetro anche: blocco o quarantena, scansione delle porte dei dispositivi altrui, cattura in modalità monitor 802.11, intercettazione in mezzo al traffico (ARP spoofing attivo).

### 1.1 Decisioni aperte

Le decide l'owner; questa spec non le anticipa.

| ID | Domanda | Opzioni | Serve entro |
|---|---|---|---|
| D7 | `dns.resolver_changed` (RC-08) diventa un **quarto allarme immediato** (revisione di D4)? È lo schema dell'avviso FBI/IC3 del 2026-04-07: router di casa a cui erano state cambiate le impostazioni DHCP/DNS. | **Decisa 2026-11-02: A.** L'owner: «Carlo deve notarlo». Allarme immediato dopo la conferma via DoH (RC-09). | R1 |
| D8 | Un terzo revoca il consenso e chiede di cancellare i flussi già scritti (RC-23), contro la regola «mai cancellato». | **Decisa 2026-11-02: C, cancellazione vera.** L'owner: «su richiesta esplicita li cancello». Né crypto-shred (A) né «si tiene tutto» (B): su richiesta esplicita del terzo, confermata dall'owner, i flussi di quel dispositivo si cancellano davvero, copie e backup compresi (RC-23). È l'unica eccezione dichiarata alla regola «mai cancellato» e vale solo per i dati di terzi. | R3; R9 con eccezione dell'owner |

D7 e D8 sono decise: `dns.resolver_changed` è il quarto allarme immediato (RC-09) e la cancellazione dei flussi di un terzo segue RC-23.

## 2. Criteri di riuscita

- RC-S1: un dispositivo mai visto genera un allarme entro **60 s** dalla sua prima risposta ARP.
- RC-S2: il replay di un riavvio del modem dà **zero** allarmi.
- RC-S3: un telefono con MAC casuale fisso per rete resta **lo stesso** dispositivo.
- RC-S4: l'indice ricostruito dal grezzo è **identico** all'originale (confronto riga per riga delle tabelle), anche se la ricostruzione avviene in un altro giorno o dopo un cambio d'ora.
- RC-S5: su una rete diversa da quella di casa (stato «fuori casa», RC-07), Carlo manda **zero** pacchetti di sonda.
- RC-S6: una riga alterata o tolta da un giorno chiuso viene **rilevata** dalla verifica (RC-24), con file e posizione.
- RC-S7: in una risposta in linguaggio naturale (RC-15), **ogni** numero e ogni orario compare in una riga citata; una domanda sul traffico di un dispositivo senza consenso viene rifiutata dal codice, non dal modello.

## 3. Componenti

```
collettori ──osservazioni──▶ risolutore d'identità ──▶ registro dispositivi ──▶ rilevatore eventi ──▶ uscita allarmi
     │                                                                      │
     └──────────────▶ strato grezzo per giorno ◀──────────────────────────────┘──▶ indice SQLite
                         (Merkle + manifesto firmato)                                 (funzione pura del grezzo)
```

- RC-01 `INetworkCollector`. Ogni fonte implementa `IAsyncEnumerable<NetworkObservation> Observe(CancellationToken)` e dichiara `CollectorId` e `Requires` (nessun privilegio, elevazione, consenso alla posizione, Npcap, credenziale).
- RC-02 Collettori di R1, nessuno dei quali richiede driver:
  - **trigger a eventi:** `NotifyRouteChange2`, `NotifyIpInterfaceChange` e `NotifyUnicastIpAddressChange`, poi una nuova lettura di `GetAdaptersAddresses` (gateway, server DHCP, server DNS, prefissi IPv6). La callback non chiama mai `CancelMibChangeNotify2`;
  - `NeighborTable`: `GetIpNetTable2`, ogni 30 s, come rete di sicurezza se una notifica si perde;
  - `ArpSweep`: `ResolveIpNetEntry2` sulla /24 di casa, ogni 5 min, al massimo 50 richieste al secondo;
  - `Names`: mDNS/DNS-SD (`DnsServiceBrowse`), SSDP M-SEARCH con lettura della descrizione annunciata, NetBIOS node status, ogni 15 min e quando compare un dispositivo nuovo;
  - `WlanProfile`: sicurezza del profilo Wi-Fi connesso (WPA3/WPA2/aperta), **senza** il consenso alla posizione. Da Windows 11 24H2 le chiamate WLAN che restituiscono MAC di access point falliscono con `ERROR_ACCESS_DENIED` senza quel consenso, e il consenso si chiede solo a un processo per utente: le parti WLAN girano quindi in un processo per utente, mai in un servizio LocalSystem.
  - **Spike di R1 sui privilegi**, prima del piano: `ResolveIpNetEntry2`, `GetAdaptersAddresses`, socket UDP 5353/1900/137 senza elevazione; regola del firewall solo sul profilo Privato; controllo che la rete di casa sia classificata Privata.
- RC-03 Collettori scritti e **spenti** finché l'owner non li configura (D3, D6):
  - `ModemLeases`: lettura dei lease DHCP dal modem con un utente di sola lettura, credenziale nel caveau. Il modello di modem si decide alla configurazione;
  - `NetAlertX`: lettura in sola lettura della sua API o del suo database su `localhost`, con versione fissata.
- RC-04 Collettori del traffico dei dispositivi dell'owner:
  - **PC** (R2): ETW `Microsoft-Windows-Kernel-Network` (connessione, accettazione, invio e ricezione TCP/UDP con PID e dimensione) e `Microsoft-Windows-DNS-Client` (evento 3008: nome e risultato, con PID), letti dal vivo con TraceEvent. Un record per flusso alla chiusura o dopo l'inattività; il dominio si associa per (PID, IP, finestra di tempo). Gira nel componente separato di RC-27. `GetExtendedTcpTable`/`GetExtendedUdpTable` ed ESTATS solo come arricchimento o ripiego, perché il polling perde le connessioni brevi. Niente JA4 sul PC: ETW non vede i pacchetti;
  - **telefono** (R3), su due livelli (RC-31). Il telefono non manda mai i pacchetti.
- RC-05 **Risolutore d'identità.** Ogni indizio ha un peso: MAC, prefisso OUI (ignorato se il bit "localmente amministrato" vale 1), impronta DHCP (opzioni 55/60/12, quando una fonte la fornisce), nome mDNS/SSDP/NetBIOS, seriale UPnP, orari abituali. Un MAC nuovo si associa a un dispositivo noto solo con fiducia **≥ 0,9**; altrimenti diventa un dispositivo nuovo. Se la somiglianza con un dispositivo sparito è alta ma sotto 0,9, `device.new` porta una **proposta di fusione**. Ogni associazione registra gli indizi usati.
- RC-06 **Registro dei dispositivi:** nome, proprietario (`owner`, una persona con nome, `ospite`, `sconosciuto`), tipo, flag di consenso con data e testo del consenso, primo e ultimo avvistamento. L'owner etichetta il dispositivo rispondendo all'allarme o dal pannello, con azioni a un tocco: «è mio», «unisci a…», «ignora».
- RC-07 **Riconoscimento della casa**, tre stati:
  - **«casa»:** interfaccia di casa (SSID fissato, oppure Ethernet sulla /24 di casa) **e** MAC del gateway uguale a quello fissato alla prima configurazione. Tutti i collettori attivi;
  - **«casa, gateway diverso»:** interfaccia di casa ma MAC del gateway diverso. È il caso in cui `gateway.mac_changed` deve suonare, quindi i collettori **non** si spengono: restano attivi solo quelli passivi (notifiche, `NeighborTable`, lease del PC, `WlanProfile`) e le sonde di conferma di RC-09 verso il solo IP del gateway. `ArpSweep` e `Names` restano sospesi finché l'owner non conferma dall'allarme («router sostituito: fissa il nuovo MAC») o il MAC fissato torna;
  - **«fuori casa»:** interfaccia diversa da quella di casa. Tutti i collettori fermi, zero sonde (RC-S5).

## 4. Rilevatore di eventi e avvisi

- RC-08 Vocabolario degli eventi, sul modello di arpwatch:
  - **R1:** `device.new`, `device.online`, `device.offline` (con isteresi: offline dopo 10 min senza risposta), `device.ip_changed`, `device.mac_flipflop`, `gateway.mac_changed`, `dhcp.server_changed` (server DHCP del lease del PC, `Dhcpv4Server`, opzione 54, diverso da quello fissato), `dns.resolver_changed` (server DNS diverso da quelli fissati, con ASN e paese da una base offline), `ipv6.new_router`, `ipv6.new_prefix`, `wifi.security_downgrade`, `monitor.gap`, `memory.verified`, `memory.verify_failed`;
  - **R2:** `traffic.feed_hit`, `traffic.first_contact` (primo dominio per programma), `traffic.beaconing`, `wifi.unknown_bssid`, `dns.answer_mismatch`;
  - **R4:** `dhcp.rogue_server` (server estraneo che risponde ad altri client, visto da `ModemLeases` o NetAlertX), `router.upnp_mapping_new`, `router.eol_or_kev`, `router.public_exposure`.
  Gli extender MAC-NAT non producono `device.mac_flipflop`, tranne sull'IP del gateway.
- RC-09 **Allarmi immediati (D4 e D7), solo questi quattro:**
  - `device.new`;
  - `gateway.mac_changed`, confermato da **almeno 3 sonde** `ResolveIpNetEntry2` in circa 30 s. Un riavvio del modem che ripresenta lo stesso MAC non suona. Un flip-flop tra due MAC è grave; stesso OUI o seriale UPnP cambiato diventa «router sostituito?»;
  - server DHCP diverso da quello fissato: in R1 `dhcp.server_changed` dal lease del PC, da R4 anche `dhcp.rogue_server`. Non è mai «non disponibile» in R1.
  - `dns.resolver_changed` (D7), confermato confrontando la risposta del resolver nuovo con un resolver DoH (`DnsQueryEx` con `DNS_CUSTOM_SERVER`).
  Gli altri eventi finiscono nel riepilogo serale.
- RC-10 Lo stesso allarme sullo stesso dispositivo arriva **al massimo una volta all'ora**. Il silenziamento per dispositivo vale solo per gli eventi d'inventario, **mai** per gli allarmi su gateway, DHCP e DNS. Tutti gli altri eventi finiscono nel **riepilogo serale delle 21:00**.
- RC-11 **Uscita degli allarmi:** un solo `IHomeAlertSink`. Prima di TASK-049b usa la notifica del tray e la sezione del pannello; dopo, Telegram. Se il canale non risponde, gli allarmi restano in coda e ripartono. Ogni messaggio è breve (circa 100 parole, 2 passi da fare) e nomina il dispositivo e il tipo di rischio.

## 5. Memoria

- RC-12 **Strato grezzo**, solo in aggiunta e mai cancellato: `rete/AAAA/MM/GG/` nella cartella dati di Carlo, cifrato a riposo come il resto della memoria. Il giorno è il giorno civile Europe/Rome; il manifesto registra `day_start_utc` e `day_end_utc`, quindi i giorni da 23 e 25 ore sono espliciti. Contiene:
  - `osservazioni.jsonl`: collettore, MAC, IP, indizi. Si scrive **solo quando qualcosa cambia**, più un battito ogni 10 min per dispositivo;
  - `eventi.jsonl`: gli eventi di RC-08;
  - `flussi-<id-dispositivo>.jsonl`: **solo i dispositivi dell'owner o con consenso**, con ora, programma, dominio, IP, porta, protocollo, byte in entrata e in uscita, durata;
  - `riepilogo.md`: il riepilogo serale leggibile.
- RC-13 **Chiusura del giorno**, alle 00:05 locali: manifesto firmato (RC-24), poi compressione zstd *seekable* con un frame per ora. Il dizionario zstd ha una versione e non si cancella mai, altrimenti i file vecchi diventano illeggibili. I file di un giorno chiuso non si riscrivono mai: una correzione va nel giorno corrente come evento che rimanda alla riga corretta.
- RC-14 **Indice** `rete.sqlite`, **funzione pura del grezzo** (RC-S4):
  - `devices`, bitemporale: `valid_from`/`valid_to` per quando un fatto era vero, `tx_from`/`tx_to` per quando Carlo l'ha saputo, presi da `rx_ts` della riga, mai dall'ora della ricostruzione;
  - id deterministici, presi dall'`id` della riga o dal suo hash di foglia: niente autoincrementi;
  - intervalli semiaperti, con una data sentinella per «ancora aperto»; trigger che rifiutano UPDATE e DELETE fuori dal replay; controllo delle sovrapposizioni durante il replay;
  - `identity_evidence`, con il punteggio; `presence_sessions`; `flows_hourly`; `events`;
  - FTS5 su nomi, domini ed eventi (tokenizer `unicode61` senza diacritici);
  - la ricostruzione scrive su un file nuovo, ne calcola l'impronta e lo sostituisce in modo atomico. L'indice non fa parte della catena d'integrità.
- RC-15 Ogni risposta («chi c'era ieri alle 23?», «cosa ha contattato il PC stasera?», «da quando c'è questo dispositivo?») **cita** file, `seq` e hash di foglia delle righe grezze da cui viene, ed è ottenuta con gli strumenti di RC-26.
- RC-16 **Dispositivi di terzi:** solo inventario, avvistamenti ed eventi di RC-08. Nessun flusso, nessun dominio, nessuna query DNS.
- RC-24 **Integrità del grezzo:**
  - ogni riga è canonica (UTF-8, chiavi in ordine fisso, nessuno spazio, LF finale) e porta `prev_hash`; l'hash di foglia si calcola sui byte scritti con il prefisso 0x00 di RFC 9162;
  - alla chiusura: radice di Merkle RFC 9162 per ogni file e radice del giorno sulle radici dei file;
  - manifesto con hash dei file, radici, `prev_manifest_hash` e buchi dichiarati (RC-19), firmato Ed25519 con una chiave nel caveau. Le radici dei giorni formano una catena di checkpoint;
  - una verifica settimanale ricalcola tutto e scrive `memory.verified` o `memory.verify_failed` (file e posizione, RC-S6);
  - **R2:** il checkpoint giornaliero si ancora all'esterno con OpenTimestamps. Esce solo l'hash, mai i dati; una TSA RFC 3161 è facoltativa. Si accende con un interruttore dell'owner;
  - **R3:** il telefono fa da testimone e cofirma l'ultimo checkpoint (C2SP tlog-cosignature) sul canale peer firmato, così un rollback del PC si vede.
- RC-25 **Schema delle righe:** `v`, `seq`, `id` (UUIDv7), `src`, `obs_ts` (ora della fonte), `rx_ts` (ora di ricezione), `kind`, `body`. Orari RFC 3339 UTC a precisione fissa, così lo sfasamento degli orologi resta visibile. Nelle righe di traffico `consent_scope` è obbligatorio e il codice lo controlla in scrittura: una riga di flusso senza consenso valido non si scrive (RC-16, RC-23). I nomi dei campi seguono OCSF (Network Activity 4001, DNS Activity 4003, Device Inventory 5001) dentro il nostro formato versionato; l'esportazione verso OCSF/ECS è una mappatura, non il formato di scrittura.
- RC-26 **Interrogazione in linguaggio naturale:**
  - il modello chiama solo strumenti tipizzati (chi era in casa, sessioni di un dispositivo, traffico dell'owner, stato a una data), che restituiscono righe con i riferimenti di RC-15;
  - le espressioni di tempo in italiano («ieri sera», «stanotte») le traduce in un intervallo un normalizzatore deterministico in codice, in Europe/Rome; la risposta mostra l'interpretazione usata;
  - SQL libero solo come ripiego: connessione in sola lettura, authorizer che ammette solo SELECT, limiti e progress handler secondo la guida di sicurezza di SQLite, timeout, colonne di riferimento obbligatorie nel risultato;
  - un post-verificatore controlla che ogni numero e ogni orario della risposta compaia nelle righe citate (RC-S7); altrimenti la risposta viene marcata come non verificata;
  - la richiesta di traffico di un dispositivo senza consenso viene rifiutata dal codice prima di arrivare al modello (RC-16).

## 6. Guasti e sicurezza

- RC-17 Sonde: solo ARP, mDNS, SSDP (con la lettura della descrizione annunciata) e NetBIOS, con la frequenza di RC-02. Da R4 anche la lettura SOAP di sola lettura dei port mapping UPnP IGD del router (RC-29). Nessuna scansione delle porte, nessun pacchetto creato a mano, nessuna risposta ARP falsa.
- RC-18 **Dati esterni = dati, mai istruzioni.** Nomi mDNS, SSDP e NetBIOS, banner, dati del modem e di NetAlertX, nomi di dominio da ETW e dalla VPN del telefono, voci dei feed, risposte KEV e InternetDB:
  - si tagliano a 64 caratteri (i domini al limite DNS di 253);
  - Cc/Cf diventano `\uXXXX`;
  - ogni volta che entrano in un prompt sono marcati come non fidati;
  - non scelgono mai un'azione.
- RC-19 **Buchi:** PC spento, collettore caduto, «fuori casa» o battito mancante generano `monitor.gap` con inizio e fine. Il riepilogo li dichiara («non sorvegliato dalle 02:10 alle 07:40») e il manifesto li elenca.
- RC-20 **Isolamento:** ogni collettore gira con la sua cancellazione e la sua ripartenza con attesa crescente. Un'eccezione ferma solo lui e produce `monitor.gap` per la sua fonte.
- RC-21 **Credenziali** del modem, di NetAlertX e dei feed (per esempio la chiave di ThreatFox): sola lettura, nel caveau, mai nei log o nel grezzo. Ogni allarme, etichetta, consenso e attivazione di un collettore va in `AuditLedger`.
- RC-22 **Accesso:** leggere la memoria di rete è zona `memory` Read; cambiare etichette, consensi o collettori è zona `memory` Write. Valgono le stesse regole del motore di fiducia (P1). I flussi letti da fuori casa richiedono una prova come ogni lettura della zona.
- RC-23 Il **consenso** di un terzo si registra con data, persona, dispositivo e testo, ed è revocabile. Dopo la revoca, i flussi nuovi di quel dispositivo non si scrivono più; quelli già scritti restano, segnati con il consenso valido al momento in cui sono stati scritti. Una **richiesta esplicita di cancellazione** (D8) del terzo si registra come il consenso; dopo la conferma dell'owner:
  - i giorni chiusi che contengono flussi di quel dispositivo si riscrivono senza quelle righe; le copie, i backup e gli indici derivati si rigenerano o si cancellano;
  - per ogni giorno toccato si firma un nuovo manifesto che punta al vecchio (`prev_manifest_hash`) e porta una **riga di cancellazione**: data, chi l'ha chiesta, chi l'ha confermata, dispositivo, numero di righe tolte, vecchia e nuova radice. Nessun contenuto e nessun hash di foglia delle righe tolte vi resta;
  - la verifica d'integrità (RC-24) accetta il salto di radice solo se c'è la riga di cancellazione firmata; un salto senza riga è manomissione;
  - le risposte e i riassunti già dati che citano quelle righe restano, ma le citazioni puntano alla riga di cancellazione.
- RC-27 **Componente ETW del PC (R2):** processo separato, elevato e ristretto (lettura ETW della sola sessione di rete e DNS, nessun altro privilegio usato). Scrive verso Carlo solo record di flusso già ridotti ai campi di D5, su un canale locale con ACL limitata all'utente di Carlo. Ha una revisione di sicurezza dedicata prima del merge.
- RC-28 **Segnali dal traffico (R2), solo flussi dell'owner o con consenso:** feed ThreatFox, URLhaus e Hagezi TIF aggiornati ogni giorno, con scadenza delle voci a 6 mesi; `traffic.feed_hit`, `traffic.first_contact` e `traffic.beaconing` vanno nel riepilogo; i domini registrati da poco servono solo come arricchimento. `wifi.unknown_bssid` richiede il consenso alla posizione, chiesto una volta all'attivazione della «protezione Wi-Fi», con scansioni rade. `dns.answer_mismatch` confronta la risposta con un resolver DoH per ASN o certificato.
- RC-29 **Router (R4):** elenco dei port mapping UPnP IGD; modello del router confrontato con le liste di fine vita (FBI 2025) e con il catalogo KEV, aggiornato ogni giorno, con il messaggio «il modello corrisponde, firmware ignoto». Shodan InternetDB solo con consenso esplicito dell'owner, perché manda fuori l'IP pubblico; i suoi dati possono essere vecchi di una settimana e con CGNAT non dicono nulla.
- RC-30 **Sensore R5:** non registra query DNS né flussi dei dispositivi senza consenso. Un resolver come Pi-hole registra tutto per impostazione predefinita, quindi la sua registrazione va spenta o filtrata per consenso prima di collegarlo. Npcap, se serve, lo installa l'owner a mano; non è mai incluso nel pacchetto (licenza).
- RC-31 **Telefono (R3), due livelli:**
  - sempre: `NetworkStatsManager` per i byte per app, con il solo permesso Accesso all'utilizzo, senza VPN;
  - su scelta dell'owner: `VpnService` locale di soli metadati (dominio, SNI, IP), concatenata in WireGuard alla VPN reale perché Android ne ammette una sola, Android 12 o più recente, gestione del DNS privato rigido, esclusioni per app. JA4 dal telefono solo se l'owner estende D5.

## 7. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| R1 | Spike sui privilegi (RC-02); RC-01, RC-02, RC-05…RC-26 senza i flussi: tre stati della casa, collettori dal PC e trigger a eventi, registro, i 4 allarmi con `dhcp.server_changed` dal lease del PC e `dns.resolver_changed` immediato (D7), gli altri eventi DNS/IPv6/Wi-Fi nel riepilogo, memoria per giorno con Merkle e manifesto firmato, indice funzione pura, interrogazione della presenza, riepilogo serale | P1 (zone) per RC-22; D7 |
| R2 | Componente ETW del PC (RC-04 PC, RC-27), `flows_hourly`, interrogazione del traffico, segnali RC-28, ancoraggio OpenTimestamps (RC-24) | R1 |
| R3 | Companion Android a due livelli (RC-31) e invio firmato, telefono testimone (RC-24), consenso RC-23 | R2, canale peer |
| R4 | `ModemLeases` e `NetAlertX` (RC-03), accesi quando l'owner li configura; `dhcp.rogue_server` attivo; controlli sul router (RC-29) | R1 |
| R5 | **Dichiarata, non promessa:** sensore dedicato sempre acceso che manda osservazioni a Carlo con lo stesso `INetworkCollector` remoto, con il vincolo di RC-30 | R4 |

Ogni fase ha il suo piano, la sua revisione indipendente (revisore-sicurezza per RC-07, RC-17, RC-18, RC-21…RC-24, RC-26, RC-27, RC-30) e il suo gate.

## 8. Prove

- Collettori finti che riproducono scenari registrati in JSONL: dispositivo nuovo, stesso telefono con MAC casuale fisso, telefono con MAC che ruota, riavvio del modem, gateway falsificato, router sostituito (stesso OUI), failover di una rete mesh, extender MAC-NAT, server DHCP cambiato, resolver DNS cambiato, annuncio di router IPv6 su una rete solo IPv4, Wi-Fi da WPA3 a WPA2, PC che si sospende, cambio di rete.
- Nessun test tocca la rete vera, tranne una classe `[Trait("Category","Slow")]` che legge soltanto la tabella dei vicini.
- Ogni criterio RC-S1…RC-S7 ha un test con nome. Il test di RC-S5 conta zero pacchetti in uscita dal collettore finto quando l'interfaccia non è quella di casa; un test dello stato «casa, gateway diverso» conta solo le sonde di conferma verso l'IP del gateway.
- Test di ricostruzione: cancellare `rete.sqlite`, ricostruire dal grezzo, tabelle identiche; lo stesso dopo aver spostato l'orologio di un giorno e attraversando un cambio d'ora.
- Test d'integrità: una riga alterata e una riga tolta da un giorno chiuso danno `memory.verify_failed` con la posizione giusta.
- Test dell'interrogazione: un numero assente dalle righe citate viene segnalato; «ieri sera» produce l'intervallo atteso e lo mostra; una domanda sul traffico di un dispositivo senza consenso è rifiutata prima del modello.

## 9. Punti aperti (non bloccano R1)

- Marca e modello del modem e utente di sola lettura (D3): alla configurazione di R4.
- Dove gira NetAlertX (Docker su Windows o sensore R5): alla configurazione di R4.
- Elenco iniziale dei dispositivi dell'owner: si etichetta al primo avvio dagli allarmi `device.new`.
- Se `traffic.feed_hit` debba suonare subito: da chiedere all'owner prima di R2 (oggi va nel riepilogo, D4).
- Peso reale di ETW su CPU e numero di eventi al giorno, e volume dei flussi (stima della ricerca: 2-10 MB al giorno sul PC prima della compressione): da misurare in R2.
- Tipo di foreground service della `VpnService` su Android 14-16: da verificare prima di R3.

## 10. Approvazione

Dopo l'approvazione di questo testo:
- la riga di stato diventa «approvata»;
- in `2026-10-31-memoria-unica-design.md` si aggiunge una nota datata con la sezione «Rete» (RC-12…RC-16, RC-24…RC-26);
- in `docs/ROADMAP.json` entrano R1…R4 come proposte.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (coordinatore) | Prima stesura dalla sessione con l'owner: risposte D1-D6 e sezioni 1-4 approvate in chat. Testo in attesa di approvazione. Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Revisione dopo la ricerca (`docs/research/reports/Rete di casa allarmi e memoria.md`): tre stati della casa (RC-07); `dhcp.server_changed` dal lease del PC in R1; nuovi eventi DNS, IPv6 e Wi-Fi; indice funzione pura del grezzo con `tx_from`/`tx_to` e id deterministici; traffico del PC da ETW in un componente separato (RC-27); integrità con Merkle RFC 9162, manifesto Ed25519, OpenTimestamps e telefono testimone (RC-24); schema delle righe (RC-25); interrogazione con strumenti e verifica dei numeri (RC-26); segnali del traffico, router, sensore R5 e telefono a due livelli (RC-28…RC-31); RC-S6 e RC-S7; decisioni aperte D7 e D8. Stato: proposed. |
| 2026-11-02 | Carlo (coordinatore) | Risposte dell'owner: D7 = A («Carlo deve notarlo», quarto allarme immediato); D8 = C («su richiesta esplicita li cancello», cancellazione vera dei flussi di un terzo con riga di cancellazione firmata, RC-23). Testo in attesa di approvazione. Stato: proposed. |
