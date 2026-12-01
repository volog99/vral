## ESITO: COMPLETATO
✅ 7  🟡 0  🔴 0 — spec EQX `docs/superpowers/specs/2026-11-02-equilibrio-esteso-design.md`, 29786 byte. Base f6981e95, head prima del rapporto 56305278.
## SERVE DA TE
Rispondere a EQX-Q1-Q4. Previsioni: Q1 A (3 settimane, p 0,65), Q2 A (solo su tua richiesta, p 0,60), Q3 A (incertezza a parole, p 0,70), Q4 A (riga «Equilibrio», p 0,55).
## VERIFICHE
✅ lint-spec `--owns "" --uses L13,L15,L24,L27`: exit 0, SPEC OK, nessun WARN. ✅ verify build: exit 0, BUILD PASS, 0 avvisi. ✅ verify fast: exit 0. ✅ gitleaks: nessuna fuga prima di ogni push. ℹ️ Nessuna classe Slow: il diff è solo documentazione. `git diff --stat f6981e95`: solo la spec e questo rapporto; DOCUMENTATION_INDEX non toccato.
## CRITERI
✅ Riga d'indice proposta: `| docs/superpowers/specs/2026-11-02-equilibrio-esteso-design.md | EQX: estensione di EQU con limiti misurati, regolazione delle emozioni (Gross), fiducia calibrata (Lee e See); bozza |`
✅ Decisioni: ogni limite ha misura, finestra e soglia, e quando scatta propone una persona, mai più conversazione (EQX-D1, EQX-D2); chiedere conferma non porta all'accordo (EQX-D4); fiducia calibrata dall'incertezza misurata da SPE, contata in due direzioni sugli esiti (EQX-D7, EQX-D8).
✅ Codice localizzato con ref.ps1: ChatService.cs:24-1128 (AnswerSystemPrompt :34-37), ConversationStore.cs:9-298, IntentClassifier.cs:8-91, MorningSummaryService.cs:66-344, AuditLedger.cs:16-894, EvalRunner.cs:19-109, EvalModels.cs:17-23.
✅ Fonti: Garante su Replika 2025, Phang 2025 (non revisionato), De Freitas 2025, Zhan COLM 2024, Kim FAccT 2024, Steyvers NMI 2025, Bo CHI 2025; classici: Gross 2015, Lee e See 2004.
✅ Confini: lette L13, L15, L24, L27, nessuna riga propria. Le modifiche alla madre EQU stanno in §10, punti 1-2. Nessuna decisione OD riaperta.
## REVISIONE
revisore-codice: VERDICT: APPROVE. revisore-sicurezza: VERDICT: APPROVE al terzo giro (corretti l'HIGH sui conteggi della parte B nel registro e i MEDIUM su riepilogo, modello cloud e ReasonCode). Aperto un solo LOW facoltativo: in §3 la regola snake_case non richiama l'eccezione EQX-10. Classe proposta per RECURRING-FINDINGS: «dati solo-caveau copiati in output derivati condivisi».
