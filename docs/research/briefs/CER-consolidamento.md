# Consolidamento delle versioni della spec «porta del cervello»

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | proposed (solo documenti; riga #73 del rapporto «Lacune di Carlo spec mancanti») | Carlo (coordinatore, sessione cloud) |

File: `docs/superpowers/specs/2026-11-01-porta-cervello-design.md`.

## Versioni confrontate
- A = `24faa624`, ref origin/task/CERVELLO-SPEC1 (20649 byte). Base.
- B = `518bf162`, ref origin/task/MENTE-SPEC1 (21163 byte).
- C = oggetto `2c3a61c8`: **è un blob (il file), non un commit.** Il file ha lo stesso hash su tutti e 8 i rami CANALI, TRASLOCO, VOCE, ECONOMIA, CONTINUITA, FIDUCIA, STRUMENTI e OBIETTIVI (`task/OBIETTIVI-SPEC1` compreso; 21648 byte). Controllo del 2026-11-02: `git rev-parse origin/task/<ramo>:docs/superpowers/specs/2026-11-01-porta-cervello-design.md` su ogni ramo `origin/task/*`. Letto con `git cat-file -p 2c3a61c8`.

## Tabella delle differenze
Prova: `git diff` tra le tre = 3 blocchi di aggiunte in totale, nessuna riga modificata o tolta. C = A + nota DM8 + nota C2.

| # | Sezione / ID | A | B | C | Scelta | Perché |
|---|---|---|---|---|---|---|
| 1 | §1, dopo «Fuori perimetro» (L38) | assente | nota DM8: l'addestramento passa alla spec mente-carlo (MC-15…MC-17) | uguale a B | tenuta (B, C) | decisione datata dell'owner; non cambia D1-D6, la spec lo dice («senza cambiarne i requisiti») |
| 2 | §1, dopo la nota DM8 | assente | assente | nota C2: D3 e PC-S2 invariati; backup cifrato non è passaggio di dati del caveau | tenuta (C) | decisione datata dell'owner che conferma D3 e PC-S2, non li cambia |
| 3 | Storico, voce DM8 | assente | presente | presente | tenuta | traccia della riga 1 |
| 4 | Storico, voce C2 | assente | assente | presente | tenuta | traccia della riga 2 |
| 5 | Storico, voce di consolidamento | assente | assente | assente | aggiunta | richiesta dal brief: data e SHA di A, B, C |

Il resto del testo (D1-D6, PC-S1…, PC-xx, sezioni 2-4) è identico byte per byte nelle tre versioni.

## ID PC-xx
Nessun ID tolto o rinumerato (le tre versioni hanno gli stessi ID; vedi grep nel rapporto di consegna).

## Per l'owner
Nessuna. Nessuna differenza cambia un comportamento approvato: le due note sono aggiunte datate delle decisioni DM8 e C2 dell'owner, e D3/PC-S2 restano come approvati. Nota di trasparenza: il brief chiama C «commit»; è un blob.

## Testo di riferimento e ordine di ingresso
- **L34**: il testo CER è `origin/task/CONSOLIDA-VERSIONI-SPEC1` (blob del file `0b6b172b` alla consegna del consolidamento; con la rev. 2 il blob è `5b7efaf9`, fa fede il ramo) fino al merge, poi `main`. Fino ad allora `origin/task/CERVELLO-SPEC1` (A) non è più il riferimento.
- **Ordine**: questo ramo entra per primo. Poi, prima di chiudere ogni altro ramo che ha una copia del file, ogni ramo esegue `git checkout origin/main -- docs/superpowers/specs/2026-11-01-porta-cervello-design.md`, così il testo unico sostituisce le copie A, B e C ed evita conflitti sul file.

## Storico
| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (coordinatore) | Prima stesura della tabella e del testo unico. |
| 2026-11-02 | Carlo (revisore delle spec) | Rev. 2: il blob C sta su 8 rami, non 7 (`task/OBIETTIVI-SPEC1` compreso); aggiunte la regola L34 e l'ordine di ingresso. |
