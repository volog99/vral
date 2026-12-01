# Brief comune — spec delle capacità umane di Carlo (UMANO)

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | attivo (input per 10 run cloud) | Carlo (coordinatore) |

Richiesta dell'owner, 2026-11-02: «Quali capacità mancano a Carlo per essere il più umano possibile?», poi
«Scrivi le spec per ogniuna di queste» e «Voglio che Carlo abbia ogni caratteristica e capacità cerebrale umana».
Ogni run scrive **una** spec. Questo file vale per tutte. Le regole proprie di ogni run sono nel suo brief.

## Le 10 spec

| ID task | Argomento | File da creare (`docs/superpowers/specs/`) |
|---|---|---|
| EPISODI-SPEC1 | memoria episodica: Carlo ricorda episodi (chi, cosa, quando, com'è finita), non solo fatti | `2026-11-02-episodi-design.md` |
| STATI-SPEC1 | stati interni funzionali di Carlo (carico, incertezza, soddisfazione, frustrazione da blocco) che cambiano il comportamento, dichiarati come analoghi funzionali | `2026-11-02-stati-interni-design.md` |
| UMORISMO-SPEC1 | umorismo e gioco: battute sul contesto condiviso, ironia dosata, quando tacere | `2026-11-02-umorismo-design.md` |
| CURA-SPEC1 | cura del benessere dell'owner (fatica, sonno, guida, pause) da segnali dichiarati, mai riconoscimento delle emozioni | `2026-11-02-cura-benessere-design.md` |
| SPECCHIO-SPEC1 | metacognizione nel prodotto: autosservazione, autocritica, calibrazione, critico fresco (porta nel prodotto `soddisfazione.py` e `autocritica.py` della skill carlo) | `2026-11-02-specchio-metacognizione-design.md` |
| RICORRENZE-SPEC1 | ricorrenze e tempo vissuto: anniversari, scadenze personali, "un anno fa", ritmi della settimana | `2026-11-02-ricorrenze-design.md` |
| PRESENZA-SPEC1 | presenza spontanea: check-in non richiesti, con budget di interruzioni e momento giusto | `2026-11-02-presenza-design.md` |
| OBLIO-SPEC1 | oblio come salienza: decadimento, consolidamento, cosa resta in primo piano; mai cancellare l'archivio integrale | `2026-11-02-oblio-salienza-design.md` |
| EQUILIBRIO-SPEC1 | equilibrio del rapporto: anti-piaggeria, anti-dipendenza emotiva, disaccordo onesto, trasparenza AI | `2026-11-02-equilibrio-rapporto-design.md` |
| UMANO-MAPPA-SPEC1 | mappa completa delle capacità cerebrali umane → spec che le copre → stato | `2026-11-02-mappa-capacita-umane-design.md` |

## Fonti da leggere (strette: grep e intervalli, mai file interi sopra 30 KB)

- Ricerca: `docs/research/research_notes/Assistenti migliori e lacune di Carlo/` (10 note). Le più utili:
  `consumer_assistants.md`, `autonomy_mechanisms.md`, `safety_governance.md`, `life_domains_general.md`.
- Spec sorelle, sui rami remoti, da leggere con `git show origin/task/<RAMO>:<file>` più grep:
  - MENTE-SPEC1 `2026-11-01-mente-carlo-design.md`
  - CERVELLO-SPEC1 `2026-11-01-porta-cervello-design.md`
  - CONTINUITA-SPEC1 `2026-11-01-continuita-corpo-design.md`
  - FIDUCIA-SPEC1 `2026-11-02-fiducia-rispetto-design.md` (§7 Riparazione)
  - OBIETTIVI-SPEC1 `2026-11-02-obiettivi-autonomia-design.md` (D8 NeedsModel e CuriosityTracker; è anche il **modello di struttura**)
  - VOCE-SPEC1 `2026-11-02-voce-percezione-design.md` (FR-11: niente riconoscimento delle emozioni)
  - STRUMENTI-SPEC1 `2026-11-02-strumenti-azioni-design.md`
  - CANALI-SPEC1 `2026-11-02-canali-design.md`
  - ECONOMIA-SPEC1 `2026-11-02-economia-carlo-design.md`
  - TRASLOCO-SPEC1 `2026-11-02-trasloco-carlo-design.md`
  - RETE-SPEC1 `2026-11-01-rete-casa-design.md`
  - CASA-SPEC1: `2026-10-31-memoria-design.md`, `2026-10-31-archivio-memoria-design.md`, `2026-10-31-identita-design.md`, `2026-11-01-verifica-owner-design.md`
- Codice esistente: localizzare con `powershell -NoProfile -File scripts/ref.ps1 <Simbolo>` prima di affermare
  che qualcosa esiste o manca. Le spec, gli RFC e i vecchi piani sono input di progetto, non prova di implementazione.

## Struttura obbligatoria (come OBIETTIVI-SPEC1)

Titolo; tabella Data/Stato/Autore (Stato: «bozza, da approvare dall'owner»); «Rapporti con codice e spec esistenti»
(cosa riusa e cosa non duplica, con `file:riga` o sezione della spec sorella); 1 Decisioni; 2 Requisiti (numerati);
3 Pezzi (tipi e interfacce C#, nomi in inglese); 4 Flusso; 5 Difese; 6 Errori; 7 Test (nomi dei test); 8 Rischi noti;
9 Fasi (la fase 1 semplice va dichiarata come fase 1, non come il meglio); 10 Cose da verificare prima del piano;
11 Punti aperti per l'owner, con la risposta che prevedi e le opzioni A/B; 12 Approvazione (vuota); Storico datato,
voce più vecchia per prima. Testo in italiano, identificatori in inglese. Massimo 30 KB.

## Vincoli per tutte

1. **Avanguardia** (owner, fascicolo R13): proponi lo stato dell'arte 2025-2026 con fonti, non la soluzione da manuale.
2. **Onestà sugli analoghi**: coscienza, qualia ed emozioni provate non vanno mai dichiarati. Gli stati interni
   sono analoghi funzionali con un effetto misurabile sul comportamento, e la spec lo dice.
3. **Legge**: AI Act art. 50 (l'owner sa sempre che parla con un'AI); art. 5 (vietato il riconoscimento delle
   emozioni sul lavoro); L. 132/2025. Il benessere si legge da segnali dichiarati o dati oggettivi (ore di guida,
   orari), mai da inferenze emotive su voce o volto.
4. **Indipendenza dal modello**: identità, memoria, regole e stati vivono nel prodotto, dietro un'interfaccia
   indipendente dal provider; il modello è sostituibile.
5. **Niente duplicati**: se una sorella copre già un pezzo, riusalo e citalo; la nuova spec aggiunge solo ciò che manca.
6. **Autonomia** (owner 2026-11-02): nessuna zona «chiede sempre»; l'autonomia cresce con la fiducia (FIDUCIA-SPEC1).
7. **Dati sensibili** (salute, famiglia, documenti) solo nel caveau, mai in chiaro nella memoria.
8. **Solo documenti**: non toccare `src/`, `tests/`, `docs/process/`, `CHANGELOG-DECISIONS.md`, ROADMAP.
   Aggiungi una riga in `docs/DOCUMENTATION_INDEX.md`.

## Rapporto finale (massimo 15 righe)

FATTO / RESTA; percorso della spec e SHA del commit; le 3 decisioni principali; i punti aperti per l'owner;
le fonti esterne citate (titolo + anno); eventuali conflitti con le spec sorelle.

## Storico

- 2026-11-02 — creato dal coordinatore per i 9 run delle capacità umane; aggiunto UMANO-MAPPA-SPEC1 su richiesta dell'owner.
