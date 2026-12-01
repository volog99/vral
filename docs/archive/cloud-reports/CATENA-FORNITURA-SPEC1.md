# CATENA-FORNITURA-SPEC1 — rapporto
FATTO: spec CFN scritta (solo documenti). RESTA: niente di bloccante; punti per l'owner in §11 (Q1-Q5).
- Base 30400024; head: vedi `git log` del ramo task/CATENA-FORNITURA-SPEC1. Spec: docs/superpowers/specs/2026-11-03-catena-fornitura-design.md, 18864 byte.
- `python -I scripts/lint-spec.py … --base 30400024 --owns "" --uses "L9,L19,L27,L36"` exit 0: SPEC OK (nessun WARN).
- `verify.ps1 -Stage build` exit 0: BUILD PASS 0 errors 0 warnings (nessun codice toccato). Stage fast e Slow non eseguiti: solo documenti.
- `git diff --stat 30400024`: 1 file spec (+ questo rapporto); DOCUMENTATION_INDEX non toccato.
- Riga d'indice proposta: `docs/superpowers/specs/2026-11-03-catena-fornitura-design.md` — CATENA-FORNITURA (CFN, #130): lockfile, script spenti, attesa, SBOM, provenienza.
- Riga per la tabella delle 64 spec: `| 4 | 130 | CATENA-FORNITURA | CFN | catena-fornitura | estende AGG (L19) e SSB (L9); classe ExternalLibrary di AES (L36) |`
- Codice localizzato con ref.ps1: CommandAllowlistConfig .cs:8-22, CommandBroker .cs:8-378, IExecutionSandbox .cs:89-104; Directory.Build.props 22-27, sbom.ps1.
- Fonti: Reg. (UE) 2024/2847 CRA (2024); doc pnpm minimumReleaseAge (2025, via ricerca); campagna Shai-Hulud (2025, fonte secondaria); ENISA SBOM advisory v1.10 (2026, non letto); ECMA-424 CycloneDX (2024, da verificare).
- Revisori: revisore-codice APPROVE (4 minor corretti); revisore-sicurezza APPROVE WITH FIXES: H1-H3 e M1, M3, M4 corretti (CFN-13..18, CFN-S5, 6 test); M2 coperto da CFN-15. Non rilanciato un secondo giro.
- Decisioni: 1) verdetto Admit/Defer/Refuse deterministico, attesa non in codice; 2) provenienza valida non sostituisce l'attesa; 3) aggiornamenti come proposte AES `ExternalLibrary`.
- Conflitti con i confini: nessuno. Da portare: emendamento AES (§10 punto 7), sovrapposizione SMC (§10 punto 8). «Perché non nel bot»: nessuno script nuovo.
