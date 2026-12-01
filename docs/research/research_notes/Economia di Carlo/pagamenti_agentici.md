# Agent payments in 2025-2026: mandates, agent tokens, virtual cards and spend sessions

Date: 2026-11-02 · Status: research notes (design input, not evidence of implementation) · Author: Carlo (worker fork, Opus 5.5)
Scope: how an AI agent can pay safely on behalf of a person in the EU. Every claim carries its source; most sources are secondary
(vendor blogs, analyses) and are marked as such. Searches run on 2026-11-02 (WebSearch, standard mode).

## 1. AP2, the Agent Payments Protocol (Google, September 2025)

### Takeaway
AP2 is the mandate envelope the spec needs. It defines three signed mandates. The intent mandate holds the user's limits, the cart
mandate fixes the items and the price, and the payment mandate authorises the payment method and amount. AP2 has two flows. In the
human-present flow the user approves the cart. In the autonomous flow the user signs an intent with limits up front, and the agent
produces the cart when the conditions are met.

### Cited findings
- Each mandate is a W3C Verifiable Credential, encoded as SD-JWT with key binding and signed with ES256; any party can verify the
  chain without contacting the issuer (secondary: [Spark](https://www.spark.money/research/google-ap2-agent-payment-protocol),
  [Dock](https://www.dock.io/post/how-ap2-defines-what-an-ai-agent-can-do), [Affinidi](https://docs.affinidi.com/products/affinidi-trust-fabric/agent-gateway/concepts/protocols/ap2/)).
- Autonomous flow: the intent mandate carries price limits, time windows and product categories (secondary: [Vellum](https://website.vellum.ai/blog/googles-ap2-a-new-protocol-for-ai-agent-payments)).
- Governance: one source reports that AP2 was donated to the FIDO Alliance in April 2026 (secondary, **not confirmed** on a primary
  source: [eco.com](https://eco.com/support/en/articles/15192002-ap2-protocol-explained-google-s-agentic-commerce-standard-2026)).
  An IETF individual draft binds AP2 to a settlement layer ([draft-stone-vcap-ap2-binding](https://datatracker.ietf.org/doc/html/draft-stone-vcap-ap2-binding)).

## 2. Card networks: Mastercard Agent Pay and Visa Intelligent Commerce

### Takeaway
The networks issue *agentic tokens*: card credentials tied to one agent and one scope. Mastercard asks whether the user really meant
this payment. Visa asks whether the agent is legitimate. AP2 does not replace them; it carries the mandate they consume.

### Cited findings
- Mastercard Agent Pay launched in April 2025 with Agentic Tokens; all US cardholders were reportedly enabled by November 2025, and
  the global rollout follows (secondary: [Crossmint](https://crossmint.com/learn/agent-card-payments-compared),
  [Bloomberg Línea](https://www.bloomberglinea.com.br/negocios/pagamento-com-agentes-de-ia-mastercard-tera-servico-no-brasil-no-comeco-de-2026/)).
- Visa Intelligent Commerce (April 2025) and the Trusted Agent Protocol (October 2025); sources disagree on dates (secondary:
  [RisingWave](https://risingwave.com/blog/mastercard-agent-pay-vs-visa-vs-stripe-agentic-commerce/),
  [eco.com](https://eco.com/support/en/articles/15192003-mastercard-agent-pay-vs-visa-trusted-agent-2026-compared)).
- Gap: there is no official status page in the results; availability for European private cardholders is **not verified**.

## 3. Stripe ACP and the Shared Payment Token

### Takeaway
The Shared Payment Token is the agent-side pattern. The agent never sees the card number. It holds a token tied to one merchant and
one total, with an expiry. The idea transfers to Carlo even without Stripe: the caveau injector puts the card only into the payment
page of a mandated merchant.

### Cited findings
- ACP was co-developed with OpenAI and launched with Instant Checkout in ChatGPT (Sept. 2025) ([Stripe newsroom](https://stripe.com/newsroom/news/stripe-openai-instant-checkout)).
- An SPT is a limited reference to a payment method, with usage limits and expiry, scoped to a merchant and a cart total; webhooks
  report use and revocation; the page is labelled "Private preview" ([Stripe docs](https://docs.stripe.com/agentic-commerce/concepts/shared-payment-tokens)).

## 4. x402 and AWS Bedrock AgentCore Payments

### Takeaway
x402 brings back HTTP 402 for machine-to-machine micropayments in stablecoin. AgentCore Payments adds a *payment session*, which has
a maximum amount and an expiry checked outside the model. Neither one checks the payee: the caller has to do that.

### Cited findings
- On a 402 response the client signs a payment and retries with proof in the `X-PAYMENT` header; announced by Coinbase on
  2025-05-06; USDC on Base, Ethereum, Solana and others (secondary: [Sherlock](https://sherlock.xyz/post/x402-explained-the-http-402-payment-protocol),
  [Cointelegraph](https://cointelegraph.com/news/coinbase-x402-payments-protocol-make-ai-agents-more-autonomous)). Governance
  differs between sources (Coinbase+Cloudflare foundation vs Linux Foundation), **not reconciled**.
- AgentCore Payments: preview in 2026 ([AWS What's New](https://aws.amazon.com/about-aws/whats-new/2026/04/amazon-bedrock-agentcore-payments-preview/)).
  Sessions carry a maximum spend and an expiry (15-480 minutes, per one source), evaluated outside the agent before signing. The
  service does not validate the recipient (secondary: [hidekazu-konishi](https://hidekazu-konishi.com/entry/agentic_payments_on_aws.html),
  [AWS Builder](https://builder.aws.com/content/3IUuxZQYy22L9sTIc4sBzeTbBut/an-ai-agent-with-a-wallet-and-a-spending-limit)).

## 5. What this means for Carlo
1. Limits must sit outside the model, in a deterministic gate that holds the credential. The model never holds the card.
2. A mandate must name the payee as well as the amount; amount-only sessions (AgentCore) are a known gap.
3. Use the AP2 mandate format (signed intent + cart) inside the product even before any bank supports agent tokens. The signature
   is the owner's phone key (VERIF §6.3).
4. Phase in what the owner's bank allows: the prepaid card first, then one virtual card per mandate (VERIF P5), then agent tokens
   or SPTs once they reach EU private customers.

## Gaps
- European availability of Agent Pay / VIC for private customers of the owner's bank: not verified.
- AP2 governance after April 2026: secondary only.
