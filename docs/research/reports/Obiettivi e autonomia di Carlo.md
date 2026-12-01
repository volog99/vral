# Carlo tiene gli obiettivi fuori dal modello e si misura l'autonomia

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (rapporto di ricerca, input per OBIETTIVI-SPEC1; non è prova di implementazione) | Carlo (coordinatore, Claude Opus 5.5), da due note in `docs/research/research_notes/Obiettivi e autonomia di Carlo/` |

Lo stato dell'arte 2025-2026 dà quattro risposte nette.
- **Piani.** Gli agenti che reggono compiti lunghi hanno un piano globale di traguardi, aggiornato di continuo, sopra un
  esecutore reattivo (GoalAct, HiPlan, ReAcTree).
- **Stato fuori dal modello.** Lo stato vive in un registro durevole: lista strutturata dei traguardi, registro dei
  progressi, checkpoint, controllo di salute a ogni ripresa (Anthropic, novembre 2025; LangGraph, Temporal).
- **Bisogni e piaceri misurabili.** I bisogni sono variabili interne con un punto di equilibrio (apprendimento per
  rinforzo omeostatico). I piaceri sono la curiosità misurata come progresso d'apprendimento (MAGELLAN, ICML 2025).
- **Autonomia misurata.** L'autonomia si misura registrando ogni intervento dell'utente per tipo («assisted evaluation»,
  Feng e altri, 2025). Non si dichiara.

Legenda: **[verificato]** letto o cercato in questa sessione; **[dalla memoria]** fonte primaria nominata ma non riletta.

## Il perimetro sono le decisioni dell'owner

- Obiettivo, missioni, opportunità provate da sole (DEC-028).
- Bisogni e piaceri di Carlo: 2026-10-31 «voglio che ti crei delle necessità e piaceri».
- Autonomia completa conquistata con la fiducia, senza zone chiuse: 2026-11-02 «Carlo deve arrivare all'autonomia
  completa conquistando la mia fiducia».
- Prima persona solo con una misura (MENTE DM1).
- Script prima dell'AI (R7) e mai cancellare (R9).
- Il meglio e l'avanguardia (R13).

## 1. Obiettivi e piani

- **Piano di traguardi.** GoalAct (arXiv 2504.16563) accoppia un piano globale aggiornabile all'esecuzione. HiPlan (arXiv
  2508.19076) separa le guide per traguardi dai suggerimenti passo per passo. **[verificato, abstract]**
- **BDI con LLM.** Il BDI genera i piani con un LLM da obiettivi e credenze (IJPEDS 2025, DOI
  10.1080/17445760.2025.2541956). **[verificato, solo scheda bibliografica]**
- **Classici.** BDI (Rao e Georgeff 1995) dà la distinzione desiderio → intenzione, con una regola di riconsiderazione.
  HTN (SHOP2) dà la scomposizione con precondizioni controllabili prima di eseguire. **[dalla memoria]**
- **Per Carlo.** Il `GoalService` esistente (TASK-041) resta il deposito degli obiettivi. Si aggiunge lo stato
  «intenzione» (impegno preso, con una condizione di riconsiderazione). Un modello propone i traguardi; un validatore
  deterministico controlla dipendenze, precondizioni e budget prima di eseguire.

## 2. Piani lunghi

- **Orizzonte.** Secondo METR, l'orizzonte al 50% degli agenti raddoppia circa ogni 7 mesi (Kwa e altri, 2025).
  **[verificato]**
- **Rischio per passo.** Ogni passo è un'occasione di fallire: modello a rischio costante, Ord (arXiv 2505.05115).
  **[verificato, abstract]**
- **Ricetta Anthropic per agenti lunghi** (novembre 2025):
  - lista in JSON in cui l'agente cambia solo lo stato;
  - registro dei progressi;
  - commit come checkpoint;
  - un'unità di lavoro alla volta;
  - test completo all'inizio di ogni sessione.

  Errori tipici: dichiarare finito troppo presto, lasciare stato non documentato, segnare «passato» senza prova completa.
  **[verificato, letto]**
- **Esecuzione durevole.** I checkpoint di LangGraph non bastano se il processo muore. Temporal dà effetti esattamente
  una volta e attese lunghe gratuite. **[verificato, fonti di fornitori]**
- **Saghe.** Compensazione scritta prima (Garcia-Molina e Salem 1987). **[dalla memoria]**
- **Per Carlo.** Un piano è un flusso durevole a eventi:
  - passi idempotenti con chiave;
  - stato cambiato solo su prova;
  - revisione a ogni traguardo;
  - ripresa dopo il riavvio manuale del PC (2026-10-18).

## 3. Bisogni e piaceri

- **Bisogni omeostatici.** L'agente riduce lo scarto da un punto di equilibrio interno (Keramati e Gutkin 2014;
  arXiv 2109.06580). **[verificato per l'estensione]**
- **Curiosità per progresso.** MAGELLAN: l'agente prevede la propria competenza e il proprio progresso
  d'apprendimento, e sceglie gli obiettivi dove impara di più. **[verificato, abstract]**
- **Desideri intrinseci.** D2A (arXiv 2412.06435): l'agente sceglie i compiti da desideri propri. **[verificato, scheda]**
- **Limite importante.** La scelta degli obiettivi di un LLM non approssima quella umana (arXiv 2603.03295).
  **[verificato, titolo]** Quindi gli obiettivi per l'owner vengono dall'owner. I bisogni di Carlo sono solo suoi e
  dichiarati.

## 4. Routine e momento giusto per parlare

- **Routine.** Lo stato dell'arte robusto resta l'estrazione statistica di schemi periodici dai registri con data e ora
  (COMSATS 2019). ProactiveAgent (ICLR 2025) e ProAgentBench (arXiv 2602.04482) separano il **quando** dal **cosa**.
  **[verificato]**
- **Interruzioni.** Codellaborator (CHI 2025): l'aiuto proattivo aumenta l'efficienza ma interrompe; il momento migliore
  è il carico basso. Una politica pesata sul costo dell'interruzione batte «mostra tutto» e «soglia d'inattività» (arXiv
  2605.06717). **[verificato, abstract]**
- **Classico.** Horvitz 1999: agire, chiedere o rimandare secondo l'utilità attesa. **[dalla memoria]**

## 5. Scale di autonomia

- **Cinque livelli** per ruolo dell'utente: operatore, collaboratore, consulente, approvatore, osservatore (Feng,
  McDonald, Zhang, arXiv 2506.12469). **[verificato, letto]**
  - L'autonomia è una scelta di progetto, separata dalla capacità del modello.
  - Si misura con un utente di riserva: si aggiunge coinvolgimento finché il compito riesce, poi si classifica dai tipi
    d'intervento registrati.
  - I «certificati d'autonomia» vanno rinnovati quando cambiano strumenti o ambiente.
- **Per Carlo.**
  - Esistono già: i livelli per tipo d'azione (strumenti S3) e la fiducia per entità (fiducia §5.4).
  - Manca la misura a livello d'obiettivo: ogni intervento dell'owner registrato per tipo, quota di passi senza
    intervento, ricertificazione quando cambia uno strumento o il modello (PORTA D4).

## Raccomandazioni per la spec (O1-O12)

| Rif. | Raccomandazione |
|---|---|
| O1 | Un solo grafo degli obiettivi sopra `GoalService`, con origine (owner, Carlo, opportunità, routine) e stato BDI (desiderio, intenzione, sospeso, raggiunto, archiviato). |
| O2 | Piano = traguardi con criteri controllabili, proposti dal modello e validati da codice deterministico. |
| O3 | Esecuzione durevole a eventi: passi idempotenti, checkpoint, ripresa, versioni del piano mai cancellate. |
| O4 | Stato di un traguardo cambiato solo su prova (controllo d'accettazione rieseguito). |
| O5 | Livello di ogni passo = minimo tra il modo globale, l'`AutonomyLedger` e la fiducia verso la controparte. |
| O6 | Bisogni = variabili misurate con banda; piaceri = progresso d'apprendimento misurato. |
| O7 | Routine dichiarate e routine scoperte con statistica senza AI; il modello solo nomina e spiega. |
| O8 | Ogni messaggio all'owner ha urgenza e costo d'interruzione; il resto va nel riepilogo. |
| O9 | Indice d'autonomia per obiettivo dagli interventi registrati. |
| O10 | Ricertificazione dei livelli quando cambiano strumenti, ambiente o modello. |
| O11 | Opportunità → esperimento → obiettivo, con budget dell'esperimento. |
| O12 | Prima persona di Carlo solo da modelli di frase legati alla misura (MENTE MC-10). |

## Fonti

- [GoalAct, arXiv 2504.16563](https://arxiv.org/abs/2504.16563)
- [HiPlan, arXiv 2508.19076](https://arxiv.org/abs/2508.19076v1)
- [ReAcTree](https://awesomepapers.io/papers/choi2025reactree)
- [LUMI, CEUR Vol-4165](https://ceur-ws.org/Vol-4165/short12.pdf)
- [Anthropic, Effective harnesses for long-running agents](https://www.anthropic.com/engineering/effective-harnesses-for-long-running-agents)
- [Ord, half-life dei tassi di successo, arXiv 2505.05115](https://arxiv.org/pdf/2505.05115)
- [METR, orizzonti per dominio](https://metr.org/blog/2025-07-14-how-does-time-horizon-vary-across-domains)
- [Temporal, plugin LangGraph](https://temporal.io/blog/temporal-langgraph-plugin-durable-execution)
- [MAGELLAN, arXiv 2502.07709](https://arxiv.org/abs/2502.07709)
- [D2A, arXiv 2412.06435](https://arxiv.org/abs/2412.06435v1)
- [LLM Agents Beyond Utility, arXiv 2510.14548](https://www.arxiv.org/pdf/2510.14548)
- [Language Model Goal Selection Differs from Humans', arXiv 2603.03295](https://www.alphaxiv.org/abs/2603.03295.md)
- [Continuous Homeostatic RL, arXiv 2109.06580](https://arxiv.org/pdf/2109.06580)
- [Cognitive Homeostatic Agents, arXiv 2103.03359](https://arxiv.org/pdf/2103.03359)
- [ProAgentBench, arXiv 2602.04482](https://arxiv.org/pdf/2602.04482)
- [Periodic Mining of Users Routine Desktop Behavior](https://repository.cuilahore.edu.pk/handle/123456789/1445)
- [Codellaborator, arXiv 2502.18658](https://arxiv.org/pdf/2502.18658)
- [Agentic Coding Needs Proactivity, arXiv 2605.06717](https://arxiv.org/pdf/2605.06717)
- [Levels of Autonomy for AI Agents, arXiv 2506.12469](https://arxiv.org/html/2506.12469v1)

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (coordinatore) | Prima stesura da due note di ricerca, per OBIETTIVI-SPEC1. Stato: proposed. |
