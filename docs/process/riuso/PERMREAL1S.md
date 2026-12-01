# Riuso — PERMREAL1S (spec "Permessi applicati davvero")

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`.

- **Data:** 2026-11-27 · **Autore:** coordinatore PERMREAL1S · **Ambito:** spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md`
- **Cosa la task costruisce:** un controllo di permesso nel punto di esecuzione per repo_read, git_commit, memory_read/write/delete, self_improve_experimental; visibilità "non ancora applicato" nel pannello e verso Ryzhuk OS.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | grep `EvaluateForGate`, `IExecutorPolicyGate`, `ICodingTaskGate`, `NotYetEnforced`, `MemoryService.Deny` | trovato: decisione, forma del gate, audit di rifiuto |
| Librerie già nel progetto | `Directory.Packages.props` | nessuna libreria di policy necessaria |
| Online | policy enforcement point fail-closed; LLM excessive agency; agent tool guardrails before execution; audit warn enforce rollout; TOCTOU symlink delete | idee, nessun codice da copiare |
| GitHub / registri | policy engine .NET (Casbin.NET) | scartato: dipendenza non necessaria |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | passi di `PolicyEngine.DecideCore` + config di `EvaluateForGate` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:56-120`, `Runtime/AssistantService.cs:896` | progetto | estrarre la precondizione, nessuna copia | nessun motore nuovo | nessuno |
| R2 | `AssistantExecutorPolicyGate` | `src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs:86` | progetto | forma di `IPermissionCheck` | ~40 righe | nessuno |
| R3 | funzione passata a `CompleteAsync` | `CodingTaskService.Merge.cs:233`, `ExperimentService.Promotion.cs:307` | progetto | punto di ricontrollo per git_commit | evita un nuovo hook | va composto, non sostituito |
| R4 | `MemoryService.Deny` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:1159` | progetto | un solo punto per tutte le letture/scritture | ~20 siti con una modifica | non far perdere il controllo "solo proprietario" |
| R5 | test del marcatore | `tests/Ryzhuk.Assistant.Tests/Policy/NotYetEnforcedPermissionTests.cs`, `Architecture/NotYetEnforcedPermissionSourceRuleTests.cs` | progetto | estendere | test di regola già pronti | scansione = indizio, non prova |
| W1 | OWASP Authorization Cheat Sheet | https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html | CC BY-SA | solo idea | — | — |
| W2 | OWASP LLM06:2025 Excessive Agency | https://genai.owasp.org/llmrisk/llm062025-excessive-agency/ | CC BY-SA | solo idea | — | — |
| W3 | OpenAI Agents SDK guardrails (ricontrollo dopo approvazione) | https://openai.github.io/openai-agents-python/guardrails/ | MIT (non verificato sulla pagina) | solo idea | — | — |
| W4 | Semantic Kernel filters | https://learn.microsoft.com/en-us/semantic-kernel/concepts/enterprise-readiness/filters | MIT (non verificato) | solo idea | — | percorsi che aggirano il filtro |
| W5 | Kubernetes PSA / Gatekeeper modi audit-warn-enforce | https://kubernetes.io/docs/concepts/security/pod-security-admission/ , https://open-policy-agent.github.io/gatekeeper/website/docs/violations | Apache-2.0 / CC BY | solo idea | — | — |
| W6 | Casbin.NET | https://github.com/casbin/Casbin.NET | Apache-2.0 | scartato | — | dipendenza in più per 9 permessi |
| W7 | CWE-367 TOCTOU | https://cwe.mitre.org/data/definitions/367.html | pubblico | lista casi limite | — | — |

## Decisione
- **Si riusa:** R1-R5 (codice del progetto, nessuna copia esterna).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** R1, R2, R4 e R5 per ogni slice; R3 per PERMREAL1F; §4.1-§4.2 della spec.
