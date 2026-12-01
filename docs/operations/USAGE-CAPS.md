# Usage caps (tokens and EUR): how a cap is set and raised

Owner-facing summary. Source of truth in code: `UsageGuard` (`src/Ryzhuk.Assistant.Core/Budget/UsageGuard.cs`), `MissionLimitEnforcer`, `BudgetEndpoints`.

## What the caps are
- `mission_eur` (EUR per mission), `mission_tokens` (tokens per mission), `day_tokens` (tokens per day, all sources).
- The per-day EUR limit is not here: it is the owner's existing per-day spend limit in the budget settings (`day_eur` alert).
- A cap of 0 or an unset cap means "no cap". There is no built-in default cap: the owner decides.
- Tokens are counted for every call: paid models, subscription executors and the local model. Only paid calls add EUR.
- What is checked BEFORE a run: the mission caps and `day_tokens` are evaluated in the pre-check of a pay-per-use run (strong chat model and pay-per-use executors): over the cap, the run asks for approval. A subscription executor or the local model is NOT stopped before a run by `day_tokens`: its tokens are counted afterwards and can only raise the 80% alert and make the cap show as exceeded for the next pay-per-use pre-check and for a mission's own check.

## The only way to raise (or lower) a cap
`PUT /v1/assistant/budget/usage-caps` (panel "Budget", button "Salva tetti"), owner only, body `{"mission_eur":..,"mission_tokens":..,"day_tokens":..}`.

Nothing else changes a cap:
- Approving the "Limite di missione raggiunto: usage_cap_<metric>" item in the inbox only ACKNOWLEDGES the pause. It raises no limit, so a mission resumed while the cap is still exceeded pauses again at once.
- A mission, an executor, a chat message or the assistant itself cannot set a cap (the route needs the owner origin and is audited as `budget.usage_caps`).
- To continue a paused mission: raise the cap with the PUT above, then resume the mission.

## Alerts
One alert per mission/day and metric when 80% is crossed (audit, bus event `rz.assistant.budget_usage_alert`, panel list `GET /budget/usage`).
