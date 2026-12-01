# CONSOLIDA-VERSIONI-SPEC1: FATTO
Base: 22d8052c (origin/task/LACUNE-BASE; il brief citava 5a8712f8, non verificato). Head: e0389cc1 (commit del lavoro, prima del rapporto).
Comandi: verify.ps1 -Stage build exit 0; gitleaks scan origin/task/LACUNE-BASE: no leaks. Fast tests non eseguiti (solo documenti).
File: docs/research/briefs/CER-consolidamento.md (nuovo), docs/superpowers/specs/2026-11-01-porta-cervello-design.md (nuovo su questa base, 203 righe in totale con la tabella).
Fatto osservato: C = 2c3a61c8 è un BLOB, non un commit; stesso hash su tutti e 7 i rami. A=24faa624, B=518bf162.
1 Differenze: solo 3 blocchi di aggiunte (nota DM8, nota C2, voci Storico); C = A + B + C2. Tabella: 5 righe.
2 D1-D6 identiche nelle tre versioni (diff: nessuna riga modificata o tolta).
3 ID PC-xx: stesso insieme in A, B, C e nel testo unico (md5 uguale); nessuno tolto o rinumerato.
4 «Per l'owner»: nessuna differenza cambia il comportamento approvato; sezione presente e vuota.
5 wc -c spec 22052 <= 21648+2048 = 23696.
6 DOCUMENTATION_INDEX non toccato. Riga proposta: `docs/research/briefs/CER-consolidamento.md` | tabella di consolidamento delle 3 versioni della spec porta-cervello (2026-11-02).
Revisori: revisore-codice e revisore-sicurezza NON eseguiti (solo documenti, nessun src né percorso di sicurezza); nessun verdetto.
Perché non nel bot: lavoro una tantum, nessuno script nuovo.
