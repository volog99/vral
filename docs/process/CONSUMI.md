# Protocollo consumi (owner 2026-10-27)

Fonte dati: status line -> `limiti.json` (5h e settimana: % usata, reset). Decide il bot `limiti.py`, non il coordinatore a occhio.
Fonti: support.claude.com/en/articles/11145838; code.claude.com/docs/en/{statusline,sub-agents,model-config,routines,costs}.md.

## 1. Modalità settimanale (residuo R = 100 - % settimanale usata)
| R | Modalità | Cosa cambia |
|---|---|---|
| > 5% | POTENZA | massima qualità e velocità (sotto) |
| 5% .. 0.5% | NORMALE | regime attuale (DEC-031), usa tutto il residuo |
| < 0.5% | FINE | nessun lancio nuovo; le task attive finiscono |

POTENZA, leve (si applicano al lancio, nessun file di agente riscritto):
- Cloud: 6 slot sempre pieni; modello `claude-opus-5-5` per task di sicurezza, src non banale, design; Sonnet solo per doc/meccaniche.
- Locale (max 2, RAM permettendo): implementatori con `model: opus`, effort high.
- Revisione: un solo revisore (regola revisioni snelle) ma su Opus, effort high; `/code-review high` sui diff di sicurezza.
- Fable (limite settimanale separato, oggi inutilizzato): progettazione, revisioni di sicurezza difficili, ricerca. Se Fable risponde "limite", si passa a Opus.
- Più funzionalità: la coda prende anche task "nice to have" e la ricerca (RICERCA1) invece di aspettare.
- Fast mode: mai (consuma crediti extra, non la quota).
NORMALE: modelli DEC-031 (task Sonnet, esploratore Haiku), slot pieni finché R > 0.5%.

## 2. Freno 5 ore (prevale sulla modalità)
| % 5h usata | Regola |
|---|---|
| < 60 | lanci liberi |
| 60 - 80 | solo task NORMALE (Sonnet), niente nuovi Opus/Fable |
| 80 - 90 | nessun lancio nuovo; le attive finiscono la parte in corso |
| >= 90 | stop: le attive chiudono la parte con commit+push (WIP), nessun nuovo turno pesante |
Eccezione: a meno di 30 minuti dal reset delle 5 ore i lanci sono liberi (la task consumerà la finestra nuova).
Ritmo: se la % 5h supera di 15 punti la quota di tempo trascorsa della finestra, scendi di una riga.

## 3. Anti-blocco (niente task a metà)
- Ogni task è divisa in parti <= 45 min con commit+push per parte (già nel prompt cloud): un limite colpisce al massimo una parte.
- Al reset delle 5 ore la Sentinella avvisa; il coordinatore riprende per prime le task ferme (sessione cloud ripresa da claude.ai/code o rilancio sulla stessa branch), poi lancia nuove.
- Un lancio non aspetta la registrazione del precedente (owner 2026-10-29; `-Batch` non cambia piu' nulla). Sopra il 60% 5h lancia comunque uno alla volta per prudenza sul limite, non per il lanciatore.
- Il coordinatore stesso: sopra l'80% 5h solo azioni a script (merge, gate, chiusure), niente ricerca o brief lunghi.

## 4. Misura
`limiti.py` registra per ogni lancio la % 5h e settimana prima/dopo: dopo una settimana si tarano le soglie (costo medio per task Opus vs Sonnet).
