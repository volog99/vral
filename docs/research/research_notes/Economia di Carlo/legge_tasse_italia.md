# Law and taxes around an assistant that earns money for an Italian private owner

Date: 2026-11-02 · Status: research notes (design input, not legal or tax advice, not evidence of implementation) · Author: Carlo (worker fork, Opus 5.5)
Scope: what the product must track or disclose so the owner can meet obligations that remain theirs (directive 2026-11-02).
Sources are mostly practitioner guides and law-firm briefings; figures for 2026 must be confirmed on official pages.

## 1. Who earns: legally always the owner
An AI system is not a legal person. Contracts, accounts, income and taxes therefore belong to the owner (inference; it matches the
owner's 2026-10-31 rule "il capitale passa sempre da conti e decisioni del capo"). Carlo's "own capital" is a partition of the
ledger, not a separate legal estate.

## 2. Italian income categories Carlo must be able to tag
- **Prestazione occasionale** (art. 67 c.1 lett. l TUIR, *redditi diversi*): no law-defined cap on the yearly amount. 5,000 € is
  the INPS Gestione Separata threshold, not a ceiling. A business client acting as *sostituto d'imposta* withholds 20%; a private,
  foreign or forfettario client does not (secondary: [Fiscozen](https://www.fiscozen.it/guide/ritenuta-dacconto-prestazione-occasionale/),
  [Fiscozen >5000](https://www.fiscozen.it/guide/superamento-5000-euro/)).
- Risk: splitting a stable activity into many occasional receipts can be requalified as habitual activity (secondary:
  [trend-online](https://www.trend-online.com/pensioni-lavoro/prestazione-occasionale-o-partita-iva-quale-conviene/)).
  A habitual activity means a VAT number (e.g. regime forfettario). That choice belongs to the owner and their accountant.
- Exact 2026 INPS rates and filing thresholds: sources disagree; confirm on Agenzia delle Entrate and INPS circulars.

## 3. Platforms report sales (DAC7)
Platforms report sellers above **30 transactions and 2,000 €** a year to the tax authority. This is a reporting duty, not a tax.
Sources disagree on whether both conditions must be met or just one. Penalties fall on the platform (secondary:
[ilcommercialistaonline](https://www.ilcommercialistaonline.it/dac7-vendite-online/), [Stripe DAC7 Italy](https://stripe.com/ie/resources/more/dac7-ruling-italy),
[vivid](https://vivid.money/en-de/blog/dac7/)). Consequence for the product: per-platform counters of transactions and gross revenue.

## 4. EU AI Act, Article 50 (in force 2026-08-02)
Article 50 makes people aware that they are talking to an AI unless it is obvious, and makes AI-generated content marked. Fines go
up to 15 M€ or 3% of turnover. Commission guidelines from 2026-07-20 are non-binding. Systems already on the market have until
2026-12-02 for the machine-readable marking (secondary: [Cooley](https://www.cooley.com/news/insight/2026/2026-08-03-eu-ai-act-transparency-obligations-take-effect-2-august-2026),
[Sidley](https://datamatters.sidley.com/2026/06/24/eu-ai-act-transparency-obligations-preparing-for-compliance-by-2-august-2026/),
[Stibbe](https://stibbe.com/publications-and-insights/the-ai-acts-transparency-obligations-rules-scope-and-timeline)).
Whether the owner counts as a deployer in a personal, non-professional use is not settled here. As soon as Carlo sells to third
parties the activity is professional, so the product discloses by default.

## 5. PSD3 / PSR (provisional agreement 2025-11-27)
- SCA keeps two factors with stricter requirements; biometrics are explicitly allowed. A PSP may delegate SCA to a technical
  provider under an outsourcing agreement. Completing SCA does not by itself prove the payment was authorised; the burden of proof
  stays with the PSP (secondary: [William Fry](https://www.williamfry.com/knowledge/psr-psd3-eu-payment-services-legislation-is-agreed/),
  [Corbado](https://www.corbado.com/blog/delegated-sca-psd3-passkeys), [Taylor Wessing](https://www.taylorwessing.com/fr/insights-and-events/insights/2025/09/eu-institutions-negotiate-revised-payments-legislation)).
- Consequence: Carlo never performs SCA for the owner by imitation. Bank SCA challenges reach the owner's phone. Inside the
  product, the owner's signed mandate is the authorisation record.
- Final text and publication date: sources disagree (April vs mid-2026); verify before citing articles.

## 6. Other floors
- GDPR and ePrivacy for marketing contacts: consent or soft opt-in; no unsolicited bulk messages (DEC-028 "no spam").
- Gambling in Italy is legal only with ADM-licensed operators; trading and crypto through regulated EU intermediaries (MiCA for
  crypto). Noted for open point FP4, not researched in depth.

## Gaps
- Official 2026 figures for INPS and filing thresholds; the final PSR text; the AI Act deployer status for personal use.
