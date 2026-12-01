SENSORI-CABINA-SPEC1: FATTO (solo documenti). Base 5a8712f8, ramo task/SENSORI-CABINA-SPEC1 (head: vedi git log).
File: docs/superpowers/specs/2026-11-02-sensori-cabina-design.md, 16838 byte, 14 intestazioni `## ` (crit. 1).
Verifica: `verify.ps1 -Stage build` exit 0, «BUILD PASS: 0 errors, 0 warnings»; fast e Slow non eseguiti (nessun src/tests toccato).
Codice (crit. 2): VoiceMicrophoneSwitch.cs:24-129, PerceptionSwitch.cs:22-92, VoiceState.cs:3-10, CapabilityCatalog.cs:18; ISensorGate/IDrivingState/IOwnerClock non esistono (ref.ps1).
Fonti (crit. 3): AI Act Reg. 2024/1689 (2024); Linee guida Commissione sulle pratiche vietate (2025); EDPB Opinion 28/2024 (2024); L. 132/2025 (2025). Numeri esatti da verificare (§10).
Confini (crit. 4): L14 firma non ridefinita; L1, L10, L11, L12, L23, L28; VOC FR-3/4/8/11, D5, D6, VP-09; CUR D1/D5.
OD13 (crit. 5): SEN-D1, §8 rischio GDPR, §7 test PreWakeAudio_NeverReachesDiskOrNetwork. §11: SEN-Q1..Q5 con A/B/p, nessuna OD riaperta (crit. 6).
Indice (crit. 7, non toccato): `| docs/superpowers/specs/2026-11-02-sensori-cabina-design.md | SEN: microfono e camera in cabina, ISensorGate, parola d'attivazione locale (OD13) | bozza |`
Revisione: revisore-codice VERDETTO: ok. revisore-sicurezza VERDETTO: findings (alta: anello pre-parola verso VOC; media: replay voce e voci sovrapposte) tutte corrette in spec; basse (buffer, art. 9 terzi, audit) corrette; EDPB 02/2021 in §10.
Conflitti/aperti: VOC D6 (audio turno in archivio) da allineare in VOC, §10.7; riga #24 del rapporto superata da OD13 (L14).
Perché non nel bot: nessuno script nuovo.
