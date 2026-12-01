# Riuso — AUDITANCHOR2A (W1: testa a catena e nota checkpoint)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** fetta W1 della spec `docs/superpowers/specs/2026-11-27-testimone-registro-design.md` (§5.1, §7); ricerca della spec in `docs/process/riuso/AUDITANCHOR2S.md`
- **Cosa la task costruisce:** `AuditChainHead` (SHA-256 a catena su seq e mac del registro) e `AuditCheckpointNote` (nota C2SP `signed-note` / `tlog-checkpoint` firmata Ed25519), tipi puri in Core con test.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditLedger.cs:539` (NSec Ed25519), `:573-577` (mac hex), `:853-882` (checkpoint attuale `seq mac sig`) | Ed25519 e formato del mac riusati; il checkpoint attuale non segue `signed-note`, resta com'è |
| Librerie già nel progetto | `Directory.Packages.props` | NSec.Cryptography 26.4.0 (Ed25519), `System.Security.Cryptography.SHA256`: bastano |
| Online | ricerca della spec (C2SP signed-note, tlog-checkpoint; Go `sumdb/note`) | formato e keyID verificati nella ricerca della spec |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Specifica signed-note e tlog-checkpoint | https://c2sp.org/signed-note, https://c2sp.org/tlog-checkpoint | CC-BY-4.0 (testo) | seguire il formato (righe, `— nome base64(keyid‖sig)`, keyID) | formato già deciso | editor's copy: i vettori del brief fissano la versione |
| R2 | `sumdb/note` (firma e verifica delle note) | https://github.com/golang/mod | BSD-3-Clause | solo idea per l'ordine dei controlli di verifica; il codice C# è breve e si scrive da zero | ≈1 h | nessuna copia letterale, quindi nessun avviso di licenza |
| R3 | Vettori noti calcolati dal coordinatore (Python, SHA-256) | brief della fetta | — | test a risposta nota indipendenti dall'implementazione | evita test tautologici | — |

## Decisione
- **Si riusa:** R1 come formato, R3 come vettori; R2 solo idea.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `AuditRecord.cs:9,45`, `AuditLedger.cs:539,573-577`, i vettori R3 e il formato R1.
