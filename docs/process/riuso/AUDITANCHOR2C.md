# Riuso — AUDITANCHOR2C (W2b: cosignature del testimone)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** fetta W2b della spec `docs/superpowers/specs/2026-11-27-testimone-registro-design.md` (§5.2 passo 5); ricerca della spec in `docs/process/riuso/AUDITANCHOR2S.md`
- **Cosa la task costruisce:** `AuditCosignature` (cosignature Ed25519 con marca temporale, formato C2SP tlog-cosignature) e il suo uso in `AuditWitnessCore`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditCheckpointNote` (keyID, regole dei nomi, controllo base64 canonico), `AuditWitnessCore` | riusati |
| Librerie già nel progetto | NSec (Ed25519) | basta |
| Online | C2SP tlog-cosignature (testo letto: messaggio `cosignature/v1` + `time` + corpo del checkpoint; valore = 8 byte di tempo big-endian + firma; tipo di chiave 0x04) | formato confermato |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Specifica tlog-cosignature | https://c2sp.org/tlog-cosignature | CC-BY-4.0 (testo) | formato esatto, senza righe di estensione | formato già deciso | testo in evoluzione: il vettore noto lo fissa |
| R2 | Vettore noto calcolato con Python `cryptography` (implementazione indipendente da NSec) | brief della fetta | — | test a risposta nota | evita test tautologici | — |
| R3 | `AuditCheckpointNote` del progetto | `src/Ryzhuk.Assistant.Core/Audit/AuditCheckpointNote.cs` | del progetto | regole dei nomi e controllo base64 canonico | evita duplicati | non cambiarne il formato |

## Decisione
- **Si riusa:** R3 dal progetto; R1 come specifica; R2 come vettore.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** formato R1, vettore R2, `AuditCheckpointNote.cs`, `AuditWitnessCore.cs`, `AuditWitnessState.cs`.
