# Riuso — AUDITANCHOR2S (testimone del registro delle azioni)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-27 · **Autore:** coordinatore AUDITANCHOR2S · **Ambito:** spec `docs/superpowers/specs/2026-11-27-testimone-registro-design.md`
- **Cosa la task costruisce:** testa a catena di impronte + checkpoint in nota firmata; logica di testimone con semantica C2SP tlog-witness (solo in avanti, consistenza, cosignature); due verbi del testimone nel Broker esistente (LocalSystem); client nell'assistente.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditLedger.cs` (checkpoint `:853-882`, `CheckpointMayAdvance :782-800`, ricevute Ed25519 `:539`), `src/Ryzhuk.PrivilegedBroker/PipeServer.cs`, `ClientProcess.cs`, `AuditReplicationService.cs` | trovato: Ed25519, checkpoint, ACL della pipe e controllo del client riutilizzabili; la replica non serve da testimone |
| Librerie già nel progetto | `Directory.Packages.props` | NSec.Cryptography 26.4.0 (Ed25519), Microsoft.Extensions.Hosting.WindowsServices, Microsoft.Data.Sqlite: bastano |
| Online (ricerca estesa) | transparency log witness protocol; signed tree head consistency; forward-secure MAC log truncation; TPM2 NV counter non-admin Windows; named pipe DACL service account; SO_PEERCRED systemd DynamicUser | vedi candidati |
| GitHub / registri | tlog witness Go; signed note format; Ed25519 .NET | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Specifiche signed-note, tlog-checkpoint, tlog-cosignature, tlog-witness | https://c2sp.org | CC-BY-4.0 (testo) | seguire come specifica, formato e codici di risposta | progetto del protocollo già fatto (≈1 giorno) | editor's copy che cambia: fissare v1.x nei test |
| R2 | litewitness (logica add-checkpoint su SQLite) | https://github.com/FiloSottile/torchwood | BSD-3-Clause | copia adattata in C# di W2 (con avviso `Adapted from`, SPDX, copyright) | ≈100-150 righe e i casi limite | Go → C#: niente copia letterale degli idiomi; ricontrollare l'atomicità |
| R3 | `sumdb/note` (keyID, firma e verifica delle note) | https://github.com/golang/mod | BSD-3-Clause | copia adattata per W1 | ≈80 righe + vettori | — |
| R4 | `sumdb/tlog` (albero di Merkle, prove) | stesso repo | BSD-3-Clause | solo se D7 sceglie Merkle | — | più codice; per ora non serve |
| R5 | transparency-dev/witness, armored-witness, formats | https://github.com/transparency-dev | Apache-2.0 | solo idea (politiche k-su-n, ruolo del testimone hardware) | — | — |
| R6 | sigsum-witness | https://git.glasklar.is/sigsum/core/sigsum-go | BSD-2-Clause | solo idea | — | protocollo diverso |
| R7 | Microsoft.TSS (TSS.Net) | https://github.com/microsoft/TSS.MSR | MIT | **no** (opzione TPM scartata ora; sarebbe una dipendenza nuova) | — | setup admin, falsi allarmi |
| R8 | Broker: `BrokerOperationRegistry`, `PipeServer`, `BrokerServerPolicy` | `src/Ryzhuk.PrivilegedBroker/BrokerDispatcher.cs:20-33`, `PipeServer.cs:10-33,94`, `src/Ryzhuk.Assistant.Core/PrivilegedBroker/BrokerServerCheck.cs` | del progetto | i verbi del testimone si registrano nel Broker (W5, W5p); il client riusa `BrokerServerPolicy` (W6) | ≈150 righe e i test già fatti | non allargare l'ACL del Broker durante l'estrazione |
| R9 | Modello «avanza solo da stato fidato» | `AuditLedger.cs:782-800` | del progetto | modello per W2/W3 | — | — |

## Decisione
- **Si riusa:** R1 come specifica; R2 e R3 come copia adattata (BSD-3-Clause, con `Adapted from <progetto>/<percorso>`, `SPDX-License-Identifier: BSD-3-Clause` e la riga di copyright originale); R8 e R9 dal progetto.
- **Dipendenze esterne nuove:** nessuna (Ed25519 = NSec, già presente). TSS.Net non si aggiunge.
- **Cosa entra nel brief:** per W1, R1 (signed-note, tlog-checkpoint) e R3; per W2, R1 (tlog-witness, tlog-cosignature) e R2; per W5/W5p, R8; per W3, R9 e `AuditLedger.cs:853-882`.
