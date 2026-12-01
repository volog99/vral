# SEARX1 report

Finding: the SearxNG provider already existed on main (TASK-045d: loopback-only base URL, no redirects, byte/time/result caps, JSON only, DI default `none`). SEARX1 closes the gaps against the owner decision of 2026-10-24; no parallel system.

Changes (src/Ryzhuk.Assistant.Core/Research):
- `SearchProviderOptions.AllowedHosts` (owner config, default empty): BaseUrl must be loopback or an exact allowlisted host; link-local (169.254/16, fe80::), metadata (`*.internal`, `metadata`), unspecified, multicast, site-local v6 are refused even when listed.
- `SearxNgSearchProvider`: result URLs with any control character are dropped (results stay untrusted data; only URLs are kept).
- `ResearchRunner`: every provider query writes audit `research.search` (provider, queryChars, results count, error code); never the question or URLs.

Tests (fake handler only, no network): options allowlist/refusals (SSRF: 169.254.169.254, link-local, redirect-to-private already covered by `RedirectsAreNeverFollowed`), control-char URLs, audit success+failure. Production defaults: `Default_IsNone`, `DiWithoutConfigurationUsesNoSearchProvider`, capability-off refusal tests unchanged and green.

Red-first: with src reverted to main the test project fails to compile: `SearchProviderOptionsTests.cs(54,78): error CS0117: 'SearchProviderOptions' does not contain a definition for 'AllowedHosts'` (audit and control-char tests are in the same assembly, so they fail with it).

Gate: build PASS 0 warnings; Research tests 419 passed; `-Stage fast` 6242 passed, 0 failed. No Slow class touched.

Owner setup (one paragraph): run SearxNG yourself (e.g. a local container bound to 127.0.0.1:8888), enable the `json` format under `search.formats` in its settings.yml, then set `Research:Search:Provider=searxng` (and `BaseUrl` if not the default; for a LAN host also list it in `Research:Search:AllowedHosts`). The `research.web` capability stays OFF until you switch it on in the panel.

Security review round 1 (revisore-sicurezza, APPROVE WITH FIXES) -> all fixed: (1) ConnectCallback re-checks every resolved address of the base-URL host (DNS to 169.254.169.254/link-local is refused at connect); (2) trailing-dot hosts (`metadata.google.internal.`, `metadata.`) trimmed before checks; (3) fc00::/7 (AWS IPv6 IMDS) and 100.100.100.200 refused; (4) cancelled query is audited (`error=cancelled`). Tests added for 2, 3 and the address predicate. Not covered by a test: the live ConnectCallback path (needs real DNS; no network allowed) and the cancelled audit. Gate after fixes: build PASS 0 warnings, fast 6253 passed 0 failed. Round 2 NOT run (fixes are direct to the findings; the coordinator may re-review). gitleaks is not installed in this container: NOT run.
