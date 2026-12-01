# BRIEF-MARCA-SPEC1 — FATTO (RESTA: nulla di bloccante)
Base 30400024 (task/LACUNE-BASE); head: vedi `git log` del ramo task/BRIEF-MARCA-SPEC1. Solo documenti.
- File: docs/superpowers/specs/2026-11-03-brief-marca-design.md (circa 23 KB, tetto 30 KB). `git diff --stat 30400024`: 1 file, DOCUMENTATION_INDEX non toccato.
- Verifica: `lint-spec.py ... --owns "" --uses "L12,L13,L23,L27"` → SPEC OK (exit 0); `verify.ps1 -Stage build` → BUILD PASS 0 errori 0 avvisi. Fast e Slow non eseguiti (nessun codice toccato).
- Codice citato (ref.ps1): MemoryModels.cs:3-11 e :66-80, MemoryService.cs:205-254, ProfileService.cs:6-260; non trovati: BrandBrief, OwnerProof, DisclosurePolicy, ChannelKind, SpendGate.
- Fonti (titolo, anno; da verificare, nessun accesso web): Dir. (UE) 2024/825; Reg. (UE) 2024/1689 art. 50; FTC 16 CFR 465 (2024); AGCOM Delibera 7/24/CONS (2024).
- Criteri: 5 in MRC-D1..D10, MRC-05/06/09, test `BrandGate_ForbiddenPromise_ContentBlocked` e `BrandRecheck_BriefChanged_QueuedDraftsAreRechecked`; 6 in §11 (MRC-Q1..Q5 con A/B e p).
- Revisori: revisore-codice VERDICT OK. revisore-sicurezza VERDICT FINDINGS (3 alti, 4 medi): corretti nella spec (verifica del testo finale dopo la traduzione con TextHash, lessico di classe MRC-15, solo-aggiunta per le restrizioni, approvazione legata all'hash, normalizzazione, scadenze con tetto); nuovo controllo non rieseguito.
- Pezzi mancanti in §10: RPT #119, #144, LineRef, coda #124, kind P11 `brand_brief`, rilettura AMA dopo traduzione (L30).
- Da confermare dal coordinatore: le decisioni del capo (300 €, pubblicazione mista, MAN-D7) non sono in nessun file del repo.
- Perché non nel bot: nessuno script proposto.
- Riga d'indice proposta: `| docs/superpowers/specs/2026-11-03-brief-marca-design.md | BRIEF-MARCA: una pagina di marca approvata per linea d'affari (bozza) |`
