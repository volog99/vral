# Carlo guadagna, spende e risparmia senza che un modello tocchi la carta

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (rapporto di ricerca, input per ECONOMIA-SPEC1; non è prova di implementazione né consulenza fiscale) | Carlo (coordinatore, Claude Opus 5.5), da tre note in `docs/research/research_notes/Economia di Carlo/` |

Lo stato dell'arte dei pagamenti fatti da agenti AI, tra il 2025 e il 2026, converge su tre idee.

1. **Il limite sta fuori dal modello.** Un cancello deterministico tiene la credenziale. Il modello chiede, il cancello decide.
   Così un'iniezione di prompt può convincere l'agente, ma non può superare il tetto.
2. **L'autorizzazione è un mandato firmato.** Il mandato dice negozio, importo, valuta e scadenza. AP2 lo codifica come credenziale
   verificabile: un mandato d'intento firmato prima e il carrello prodotto quando le condizioni si avverano.
3. **La credenziale è stretta.** Una carta virtuale per mandato, un token legato a un solo negozio e a un solo totale (lo Shared
   Payment Token di Stripe, gli Agentic Token di Mastercard). Il numero della carta non arriva mai all'agente.

Per Carlo questo significa una cosa precisa. Il «denaro di Carlo» è un registro a partita doppia mai cancellato, dentro l'host. Ogni
spesa passa da un solo cancello che legge livelli di fiducia e mandati. La carta resta nel caveau e la inserisce l'iniettore, solo
nella pagina di un negozio previsto dal mandato. Il guadagno, legalmente, è sempre dell'owner: Carlo tiene il conto, misura e
prepara le carte per il commercialista.

## Le decisioni dell'owner sono il perimetro
- Capitale proprio per il Mac Studio, con budget e carta prepagata dell'owner (2026-10-31).
- Mandati e carte virtuali in fase 2, tetti di partenza 0 € (VERIF §9.3, P5).
- Autonomia completa conquistata con la fiducia, nessun sì fisso, neppure per i soldi (2026-11-02, STRUMENTI S13 e S14).
- Nessun tetto nel codice (DEC-025, R6); legalità come minimo, niente frodi né spam (DEC-028).
- Tasse e questioni legali sono responsabilità dell'owner (direttiva 2026-11-02).

## Che cosa dice la ricerca
| Tema | Risultato | Fonte (note) |
|---|---|---|
| Mandati | AP2: intento, carrello, pagamento, come VC SD-JWT ES256; flusso autonomo con limiti nell'intento | `pagamenti_agentici.md` §1 |
| Carte per agenti | Agentic Token Mastercard, Visa Intelligent Commerce/TAP; disponibilità UE per privati non verificata | §2 |
| Token di pagamento | SPT Stripe: un negozio, un totale, scadenza, revocabile; anteprima privata | §3 |
| Sessioni di spesa | AgentCore Payments: tetto e scadenza fuori dal modello, **ma non controlla il beneficiario** | §4 |
| Registro | Partita doppia, movimenti immutabili, correzioni con un nuovo movimento, due fasi pending/posted (TigerBeetle) | `registro_difese_obiettivo.md` §1 |
| Attacchi | acquisto frazionato sotto soglia, istruzioni nascoste nella pagina, pagamenti inutili, agenti che ignorano il budget | §2 |
| Fisco IT | prestazione occasionale (redditi diversi, ritenuta 20% solo da sostituto d'imposta, 5.000 € = soglia INPS), rischio di riqualifica come attività abituale | `legge_tasse_italia.md` §2 |
| Piattaforme | DAC7: segnalazione oltre 30 vendite e 2.000 € (e/o: fonti discordi) | §3 |
| AI Act | art. 50 in vigore dal 2026-08-02: dire che è un'AI, marcare i contenuti generati | §4 |
| PSD3/PSR | SCA a due fattori più severa; la SCA resta dell'owner, mai imitata | §5 |
| Mac Studio | M5 Ultra da 6.699 € in Italia; il prezzo della 512 GB non è verificato (circa 27.000 € secondo un commento) | `registro_difese_obiettivo.md` §3 |

## Raccomandazioni per la spec
1. **Registro.** Partita doppia in centesimi interi, append-only, catena di hash, due fasi. Il modello è quello di TigerBeetle,
   in SQLite nell'host. Le correzioni si fanno con storni, mai con modifiche (R9, R14).
2. **Un cancello.** `ActionGateway` → `SpendGate` (estende `BudgetService.EvaluateSpend`) → `MandateStore` → iniettore del
   caveau. Il modello non ha mai la carta.
3. **Il mandato nomina il beneficiario.** Il mandato contiene il beneficiario oltre all'importo: è il buco noto delle sessioni a
   solo importo. Formato AP2 interno, firmato con la chiave del telefono dell'owner.
4. **Fasi delle carte.** Prima la prepagata, poi una carta virtuale per mandato, poi token per agenti quando arrivano ai privati
   nell'UE.
5. **Difese a strati.** Controllo di coerenza tra ricerca e negozio. Somma per beneficiario e finestra contro il frazionamento.
   Lettura in quarantena delle pagine. Carta esca. Avviso per ogni pagamento. Freno immediato.
6. **Fisco come dati, non come decisioni.** Ogni movimento porta la sua categoria fiscale. Contatori DAC7 per piattaforma, soglie
   con avviso prima di superarle, esportazione mensile per il commercialista. L'inquadramento lo sceglie l'owner.
7. **Mac Studio.** Il prezzo obiettivo si legge dal configuratore Apple Italia, con data e fonte, e si aggiorna ogni mese; mai
   scritto nel codice.

## Conclusione
Il meglio di oggi non è un'API bancaria magica: è il cancello. Nessuna banca europea per privati espone ancora API per carte
virtuali (VERIF P5). Quello che si costruisce adesso (registro, mandati AP2 interni, cancello, iniettore, difese) vale con qualsiasi
banca e diventa più forte quando arrivano i token per agenti.

## Fonti
Le fonti puntuali sono nelle tre note. Le principali:
- [AP2 (Spark)](https://www.spark.money/research/google-ap2-agent-payment-protocol)
- [Stripe SPT](https://docs.stripe.com/agentic-commerce/concepts/shared-payment-tokens)
- [Crossmint, carte per agenti](https://crossmint.com/learn/agent-card-payments-compared)
- [AWS AgentCore Payments](https://aws.amazon.com/about-aws/whats-new/2026/04/amazon-bedrock-agentcore-payments-preview/)
- [TigerBeetle](https://docs.tigerbeetle.com/concepts/debit-credit/)
- [Jepsen](https://jepsen.io/analyses/tigerbeetle-0.16.11)
- [Manifund](https://manifund.org/projects/delegated-ai-payment-safety-benchmark)
- [Ramp Labs](https://labs.ramp.com/research/coding-agents-ignore-spend/)
- [Fiscozen](https://www.fiscozen.it/guide/superamento-5000-euro/)
- [DAC7](https://www.ilcommercialistaonline.it/dac7-vendite-online/)
- [AI Act art. 50 (Cooley)](https://www.cooley.com/news/insight/2026/2026-08-03-eu-ai-act-transparency-obligations-take-effect-2-august-2026)
- [PSR (William Fry)](https://www.williamfry.com/knowledge/psr-psd3-eu-payment-services-legislation-is-agreed/)
- [Smartworld, prezzi Mac Studio](https://smartworld.it/news/mac-mini-m6-mac-studio-m5-ultra-prezzi-specifiche.html)

## Storico
- 2026-11-02, Carlo: prima stesura da tre note di ricerca (11 ricerche web).
