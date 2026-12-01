# AUDITANCHOR2S — spec del «testimone» del registro delle azioni

In parole semplici:
1. Oggi, se qualcuno con il tuo stesso utente Windows cancella il registro delle azioni e il suo segnalibro, l'assistente non se ne accorge.
2. Come hai deciso: il «testimone» vive dentro il Broker (il servizio di sistema già previsto), ricorda fin dove è arrivato il registro e il tuo utente non può modificarlo.
3. Se il registro viene accorciato o cancellato, il testimone lo dimostra e scatta l'allarme rosso; se il testimone non risponde, il registro continua a funzionare e la cosa si vede.
4. Senza il telefono (tua decisione) un amministratore del PC resta fuori copertura; lo dice la spec.
5. Spec approvata; resta una domanda nuova per te (D8): quando il Broker potrà fare azioni da «sistema», serve un secondo fattore?

## Cosa è stato fatto
- Spec: `docs/superpowers/specs/2026-11-27-testimone-registro-design.md` (stato «proposta: da approvare dal proprietario»).
- Riuso: `docs/process/riuso/AUDITANCHOR2S.md` (C2SP tlog-witness come specifica; porta adattata da litewitness e sumdb/note, BSD-3; Ed25519 = NSec già presente; nessuna dipendenza nuova).
- Indice: una riga in `docs/DOCUMENTATION_INDEX.md`. Classi nuove in `docs/process/RECURRING-FINDINGS.md`.
- Opzioni valutate: contatore TPM (no ora), servizio testimone con account virtuale (fase 1, raccomandato), telefono (fase 2), rete pubblica di testimoni (scartata), MAC forward-secure e DPAPI (non sono testimoni), replica esistente verso Ryzhuk OS (stessa macchina, eventi non righe: non basta).
- Fette: W1, W2, W3a, W3b, W3c (dopo il merge di AUDITANCHOR1), W4, W5a, W5b, W6; W7 telefono e W8 Linux in fase 2. W5a/W5b/W6 restano non verificate finché non girano su Windows.

## Verifica
- `powershell -NoProfile -File scripts/check-docs.ps1` → `DOCS PASS (598 files)` (2026-11-27, prima dei LOW finali, solo testo).
- Revisione: `docs/cloud-reports/AUDITANCHOR2S-review.md` (APPROVE, giro 6).

## Limiti
- Il commit AUDITANCHOR1 non era ancora nel ramo base: la spec segue il testo della task; lo schema della riga va ricontrollato in W3c.
- Nessun codice cambiato; NEXT.md, ROADMAP.json e CHANGELOG-DECISIONS.md non toccati (la DEC arriva con la prima fetta).

## Aggiornamento 2026-11-27 (ramo task/AUDITANCHOR2S2)
- Decisioni del proprietario applicate: D1 testimone dentro il Broker, D2 niente telefono, D4 e D6 come proposte; D3, D5, D7 del coordinatore (DEC-050). Stato della spec: «approvata dal proprietario il 2026-11-27».
- Nuovo modello di minaccia (§5.6): protegge contro lo stesso utente standard **finché il Broker non ha verbi SYSTEM approvabili con il bearer** (oggi registro vuoto); nuova domanda D8 per il proprietario.
- Prerequisiti del Broker che oggi non esistono, come fette proprie: P1 (B5), P2 (identità reale della pipe), P3 (B7 installazione non ritardata). Percorso dedicato del validatore (W5v), pezzi da 256 righe, W6 diviso in W6a/b/c.
- Revisione: `docs/cloud-reports/AUDITANCHOR2S-review.md` (APPROVE su 2bd7f25).
