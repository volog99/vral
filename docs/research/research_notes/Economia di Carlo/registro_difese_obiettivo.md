# Ledger, money defences and the Mac Studio target

Date: 2026-11-02 · Status: research notes (design input, not evidence of implementation) · Author: Carlo (worker fork, Opus 5.5)

## 1. Double-entry ledger (TigerBeetle as the reference design)
- A transfer is exactly one debit and one credit; multi-leg movements are linked transfers. Balances are derived from cumulative
  posted and pending debits/credits; the application computes the balance by account type ([TigerBeetle debit-credit](https://docs.tigerbeetle.com/concepts/debit-credit/),
  [data modeling](https://docs.tigerbeetle.com/coding/data-modeling/)).
- Transfers are never modified; accounts change only in derived fields. A correction is a new transfer ([Jepsen 0.16.11](https://jepsen.io/analyses/tigerbeetle-0.16.11)).
- Two-phase transfers: a pending transfer is later posted or voided, at most once. This fits the payment window of the strumenti
  spec (S14): pending while the window is open, posted when it closes.
- Ledgers partition by currency; only same-ledger accounts transact directly; flags such as `debits_must_not_exceed_credits`
  enforce "cannot go below zero".
- Decision for Carlo (R3): copy the model, not the server. At Carlo's scale (thousands of movements a year) SQLite in the host with
  an append-only table, integer cents and a hash chain is enough. TigerBeetle stays an option behind the same interface if volume
  ever needs it.

## 2. Money defences against prompt injection and the agent's own mistakes
- Limits are deterministic and outside the model. The credential stays with the gate, never with the agent, so an injection can
  sway the agent but not the cap (secondary: [agentpedia](https://agentpedia.codes/blog/give-ai-coding-agent-budget),
  [daily.dev on AWS](https://daily.dev/posts/giving-agents-bounded-autonomy-o38hgnnja)).
- Known failure modes: purchase split to stay under a threshold; obeying instructions injected in a product page; unnecessary
  payments ([Manifund benchmark proposal](https://manifund.org/projects/delegated-ai-payment-safety-benchmark)).
- Detection signal: the topic the agent researched does not match the merchant it pays ([RisingWave](https://risingwave.com/blog/prompt-injection-payment-agents-detection)).
- Coding agents ignore their own budgets: a separate failure, solved only by a hard gate ([Ramp Labs](https://labs.ramp.com/research/coding-agents-ignore-spend/)).
- 65% of enterprises running agents had at least one agent incident in 12 months (CSA 2026 survey, via [Ramp](https://ramp.com/blog/ai-agent-spending-controls); secondary).
- Indirect prompt injection from attacker-controlled pages: Greshake et al. 2023 (cited via RisingWave; original not re-read).

## 3. Mac Studio target price (to be re-verified before any purchase)
- Italy, base M5 Ultra: from **6,699 €** ([Smartworld, 2026-09-24](https://smartworld.it/news/mac-mini-m6-mac-studio-m5-ultra-prezzi-specifiche.html)).
- The 512 GB configuration was announced for late October; in the results there is no official Italian price for it. One reader
  comment cites about 27,000 € for 512 GB + 4 TB ([Pillitteri](https://pasqualepillitteri.it/news/27929/mac-studio-m5-ultra-512gb-4tb-consegna-23-novembre),
  unverified). The previous memory note had 25,179 € (2026-10-29, also "to be re-verified").
- US references: fully maxed 29,799 USD ([Digital Trends](https://digitaltrends.com/computing/maxed-out-m5-ultra-mac-studio-costs-29799-with-512gb-ram)).
- Consequence: the target amount comes from the Apple Italy configurator, read by Carlo and recorded with date and source. It is
  never hard-coded and is refreshed every month.
