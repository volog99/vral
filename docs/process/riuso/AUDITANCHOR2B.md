# Riuso — AUDITANCHOR2B (W2a: logica del testimone)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** fetta W2a della spec `docs/superpowers/specs/2026-11-27-testimone-registro-design.md` (§5.2); ricerca della spec in `docs/process/riuso/AUDITANCHOR2S.md`
- **Cosa la task costruisce:** `AuditWitnessCore` (add-checkpoint e status con semantica C2SP tlog-witness: solo in avanti, conflitto, prova, fork, salvataggio con confronta-e-sostituisci) su stato per SID dietro un'interfaccia.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditChainHead`, `AuditCheckpointNote` (W1), `CheckpointMayAdvance` (`AuditLedger.cs`) | riusati: testa, nota, modello «avanza solo da stato fidato» |
| Librerie già nel progetto | NSec, `TimeProvider` | bastano |
| Online | ricerca della spec: C2SP tlog-witness (codici 404/403/400/409/422, salvataggio atomico prima della risposta), litewitness | semantica e ordine dei controlli |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Semantica di add-checkpoint | https://c2sp.org/tlog-witness | CC-BY-4.0 (testo) | ordine dei controlli e codici, tradotti nei codici fissi della spec | protocollo già deciso | prova lineare invece di Merkle (D7) |
| R2 | litewitness (confronta-e-sostituisci su SQLite) | https://github.com/FiloSottile/torchwood | BSD-3-Clause | solo idea: aggiornamento condizionato sulla versione | ≈1 h | nessuna copia letterale |
| R3 | W1 del progetto | `src/Ryzhuk.Assistant.Core/Audit/AuditChainHead.cs`, `AuditCheckpointNote.cs` | del progetto | ricalcolo della testa e verifica della nota | evita duplicati | non cambiare i formati |

## Decisione
- **Si riusa:** R3 dal progetto; R1 come specifica; R2 solo idea.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `AuditChainHead.cs:20-66`, `AuditCheckpointNote.cs:24-68`, spec §5.1-§5.2.
