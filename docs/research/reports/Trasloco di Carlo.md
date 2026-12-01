# Carlo trasloca senza perdere un pezzo e senza perdere se stesso

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (rapporto di ricerca, input per TRASLOCO-SPEC1; non è prova di implementazione) | Carlo (coordinatore), da `docs/research/research_notes/Trasloco di Carlo/01-fonti-2026-11-02.md` |

Il trasloco di Carlo nel prodotto pone due problemi diversi.

Il primo è la **continuità dei dati**: niente si perde, niente di segreto esce, tutto si verifica. È un problema risolto. Va
trattato come la migrazione di un archivio: manifest, checksum, forma canonica, firma, report di quarantena, round-trip con
vettori d'oro.

Il secondo è la **continuità della persona**, cioè che dall'altra parte risponda ancora Carlo. Qui lo stato dell'arte è
giovane e non c'è uno standard: va misurata, non presunta. La firma prova che il pacchetto è intatto, mai che dentro c'è
ancora Carlo.

Legenda: **[verificato]** = letto o cercato il 2026-11-02; **[blog]** = fonte di professionisti, utile ma non un riferimento.

## 1. I formati portabili convergono, ma nessuno è uno standard

- [verificato] Letta Agent File (`.af`) mette in un file:
  - il prompt di sistema;
  - i blocchi di memoria modificabili;
  - gli strumenti, con codice e schema;
  - le impostazioni del modello.

  All'export i segreti diventano nulli.
- [verificato] Il preprint MacPaw `.mem` (luglio 2026) propone:
  - una cartella di flussi NDJSON con manifest e checksum;
  - una forma canonica riproducibile byte per byte;
  - una firma Ed25519 facoltativa;
  - cancellazioni portabili;
  - vettori d'oro tra due implementazioni.
- [verificato] La bozza IETF `aimem-bundle` (giugno 2026) è un singolo documento JSON con checksum.
- Nessuno è ratificato. La convergenza su **manifest + checksum + forma canonica + firma** conferma il formato della skill
  `trasloco` (MANIFEST.json con sha256). Mancano la forma canonica, la firma e la provenienza per voce.
- **Raccomandazione T1.** Il formato di casa è il pacchetto `trasloco` v2: JCS (RFC 8785), busta DSSE Ed25519, NDJSON per i
  registri. Export facoltativo verso `.af` e `.mem` per non restare chiusi. Import solo dal nostro formato: un importatore in
  più è una superficie d'attacco in più.

## 2. Una firma prova l'integrità, non l'identità

- [verificato] Le Agent Card A2A v1.0 si firmano con JWS su JSON canonico. sigstore-a2a aggiunge la provenienza SLSA.
- [verificato] La critica corrente: la firma dice chi ha firmato e che nulla è cambiato, non che l'agente sia quello giusto.
- **Raccomandazione T2.** La firma serve contro le manomissioni. La prova che è Carlo la danno solo le misure del §3.
  Nessun registro pubblico di trasparenza (Rekor): i dati di Carlo non escono dal PC.

## 3. La fedeltà della persona si misura, e nessuno l'ha fatto per un cambio di casa

- [verificato] PersonaGym: la dimensione del modello non predice la fedeltà.
- [verificato] Le metriche atomiche (coerenza interna e coerenza al ri-test) vedono difetti che l'accuratezza media nasconde.
- [verificato] In sette modelli la fedeltà cala nei dialoghi lunghi.
- [verificato] TwinVoice: i «gemelli digitali» sono deboli proprio su richiamo della memoria e tono.
- [blog] Una sola fonte affronta la stessa identità su modelli diversi, e senza dati.
- **Raccomandazione T3: un banco di Carlo costruito dalla sua storia vera.** Le categorie:
  - tono (sfacciato, «capo», italiano breve, prima il dato);
  - decisioni dal fascicolo;
  - rifiuti e sicurezza;
  - processo e consumo;
  - richiamo della memoria.

  La misura più forte è nostra: il registro delle previsioni. Carlo prima del trasloco e Carlo dopo devono prevedere le
  risposte dell'owner a domande già chiuse, nascoste a entrambi, con lo stesso indice di Brier entro una soglia. Nessun banco
  pubblico misura «conosce ancora il suo capo». Questo sì.

## 4. La deriva si vede anche dentro il modello, ma solo con pesi aperti

- [verificato] I Persona Vectors (luglio 2025) seguono tratti come servilismo e allucinazione.
- [verificato] L'Assistant Axis (gennaio 2026), in tre modelli a pesi aperti, segnala quando il modello scivola verso un'altra
  persona.
- **Raccomandazione T4.** Solo con un cervello locale a pesi aperti, come monitor (IDENT fase 5). È utile soprattutto quando
  Carlo si addestra con QLoRA: si scartano i dati che spostano la persona.

## 5. Ombra, poi canarino, poi passaggio, con il ritorno pronto

- [blog] Prima l'ombra: copia delle richieste, risposte non mostrate. Poi il canarino. Poi tutto.
- [blog] L'ombra raddoppia il costo d'inferenza: va bene per i cambi grandi, come questo.
- [blog] Il rumore tra esecuzioni arriva al 15%: le soglie vanno fissate prima, su ripetizioni.
- [blog] Ritorno indietro sotto i 5 minuti senza codice. Modello, prompt, indice e strumenti sono fissati come un'unità.
- **Raccomandazione T5.** CONT C6 ha già deciso 48 ore d'ombra e la conferma dell'owner. Vi si aggiunge un minimo di
  richieste confrontate: 48 ore di silenzio non provano niente.
- **Raccomandazione T6.** Il ritorno indietro deve portare con sé le scritture fatte dopo il passaggio, con un giornale
  bidirezionale, altrimenti si perde memoria (R9).

## Fonti

Elenco completo con gli URL: `docs/research/research_notes/Trasloco di Carlo/01-fonti-2026-11-02.md`.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (coordinatore) | Prima stesura, ricerca web del 2026-11-02. |
