---
paths:
  - "src/Ryzhuk.Assistant.Api/Panels/*Panel.cs"
  - "scripts/smoke-panel.*"
  - "src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs"
  - "tests/Ryzhuk.Assistant.Tests/Panel/*"
---

# Panel (HTML/JS in `*Panel.cs`) rules
- The panel is a static page served at `GET /assistant`; all data comes from API calls with the owner session. Never persist a token in localStorage/sessionStorage or the URL.
- Render server data with `textContent` or an escaping helper, never `innerHTML` with data; test with a payload containing `<script>`, quotes and `</`.
- Polling/SSE: back off on error, stop on 401, no unbounded timers or listeners; handle an empty and a failing endpoint without blanking the page.
- Owner language is Italian in visible text; identifiers and comments are English. Keep tables readable on a phone width.
- C# string escaping: raw string literals; check `{`/`}` and quotes survive. After the change run `powershell -NoProfile -File scripts/smoke-panel.ps1` (isolated temp data and port) and quote its `PASS` line.
- Panel pieces are covered by `*PanelTests` (content assertions) plus the smoke script; add the assertion for each new element or route used.
- Panel redesign (2026-10-29): layout, module contract and visual system (no blur/shadow/glow, 1px lines, mono labels) are in `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` §6-§7 and §10 (accessibility: inert layers, focus return, Esc closes only the top layer); follow them for any new or reworked panel piece. Reference rendering: skill `prototipo-pannello`.
- Page mechanics (P1 plan review, 2026-10-29):
  - The page has ONE `<script>`. New code that uses `$`, `hasAuth()`, `authHeaders()` or `panelSession` goes after the legacy core (TDZ: one `ReferenceError` kills every handler). Prove it with a browser assert of no `pageerror`.
  - A later rule wins the cascade. Check new CSS through computed styles in a browser, not through substrings of the HTML.
  - `api()` hides the status code. Code that must tell 401 from 5xx from unreachable uses its own `fetch(..., {headers: authHeaders(), credentials: "same-origin"})`.
  - The inline-handler test scans scripts too (`\son[a-z]+\s*=`): never name a property or option `onX` after whitespace.
  - Browser tests: use `page.Clock` instead of fixed waits. In the cloud, set `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium` in the same command (read by the shared lookup that PANEL-P1 Task 1 adds); a Skipped browser test counts as not run.
