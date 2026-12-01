# SEC-MODELLI-SPEC1 — rapporto
FATTO: spec scritta e rivista; RESTA: niente (solo documento). Base 2e1c14b2, ramo task/SEC-MODELLI-SPEC1 (head: vedi git log).
- Spec: docs/superpowers/specs/2026-11-02-sec-modelli-design.md, 16845 byte (tetto 30720). Solo questo file in git diff --stat 2e1c14b2 (+ questo rapporto).
- lint-spec (--owns "" --uses L19): SPEC OK (exit 0), WARN «D5» corretto. verify.ps1 -Stage build: BUILD PASS, 0 errori, 0 warning. Slow: nessuna eseguita (nessun codice).
- Criteri: 2 codice via ref.ps1: ChatSettings.cs:13,23; ModelProviderClient.cs:22,28; ModelProviderLocality.cs:7-44; Contracts/ModelConfig.cs:73-111. 3 fonti: Cisco 2025, CVE-2025-63389 2025, Sigstore model-signing v1.0 2025, Google Security 2025, OWASP LLM Top 10 2025 (dettagli «da verificare» in §10). 4-5 L19 usato via ISignatureVerifier, CER PC-10/PC-S5 non ridefiniti; §7 OllamaPortOpenOutsideLocalhost_StartupRefused. 6 §11: SMO-Q1..Q4 con A/B e p, nessuna OD riaperta.
- revisore-codice: changes, 0 high (corretti path ModelConfig, riuso IsLocalService/IsLoopbackHost, citazione L19).
- revisore-sicurezza: changes, H1 (firma non legata al digest) e H2 (digest dal server, processo del listener) corretti in SMO-10/11; M1-M4 in SMO-12/13/14, §8, §9. Non rivisto di nuovo dopo i fix.
- Aperto: TrustPolicy (AGG), CER non su main, dettagli CVE/Cisco da verificare.
- Riga d'indice proposta: | docs/superpowers/specs/2026-11-02-sec-modelli-design.md | SEC-MODELLI: Ollama mai esposto in rete, firma e provenienza dei modelli (estende CER PC-10/PC-S5) | bozza |
- Decisioni: SMO-D1 guardia rete su config+listener; SMO-D2 fail closed sul ruolo locale; SMO-D5 firma legata al digest, unsigned solo con pin. Perché non nel bot: nessuno script nuovo.
