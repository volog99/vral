# Pannello «Strumento» — P1 Ossatura · Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking. In this repo the whole plan is ONE `ryzhuk-task` (PANEL-P1): see «How to run this plan».

**Goal:** Replace the single long `/assistant` page with the new shell (Battito, rail of Lenti, Filo in the centre, lens sheets) in the «Strumento» visual system, without changing what any existing section does.

**Architecture:** The page stays one static HTML document built in `DashboardEndpoints` from panel constants. A new `ShellPanel` adds design tokens, embedded fonts, the rail, the layer manager (inert, focus, Esc) and hash routing. A new `BattitoPanel` adds the top strip, the module registry and the emergency stop. The 21 existing sections move unchanged into 7 lens sheets; the chat stays in the centre. The legacy `:root` is replaced by the new tokens plus aliases, so section styles keep working.

**Tech Stack:** .NET 10 minimal API (raw string constants), vanilla JS in the page's single nonce'd `<script>`, xUnit (fast tests on the constants, Slow tests on the served page), Playwright .NET 1.63 browser tests (`[Trait("Category","Slow")]`, `page.Clock`), `scripts/smoke-panel.mjs` (CDP).

**Spec:** `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` (§3, §4.1, §6, §7 with the 29/10 notes, §8, §10, §11, §12 row P1). Visual reference: `docs/design/pannello-strumento/anteprima.html` (`src/tokens.css`, `src/layout.css`, `src/core.js`, `src/shell.js`); it is a reference, not code to copy (it has no CSP and uses some `innerHTML`).

Revised 29/10 after an independent review (3 blockers, 11 major findings, all verified against the code and fixed below).

## How to run this plan

- **One task, one branch:** PANEL-P1 on `task/PANEL-P1`, worktree `.claude/worktrees/PANEL-P1`. Tasks 1–6 below are steps of it: each ends with a local WIP commit, never a push. `scripts/close-task.ps1 -Push` runs once, at the end of Task 6, after the owner's approval (R6).
- **Green at the end of each task:** each task lists the checks that must pass when it ends. Tasks 3 and 4 are one unit: after Task 3 the sections sit in closed sheets and nothing opens them until Task 4's router, so `PanelBrowserTests` and the smoke are red in between. Run Task 4 right after Task 3. The reviewer reviews them together.
- **Briefs:** template `docs/process/briefs/panel-ui.md` (caps: 30 reads, 80 turns, 400 diff lines with tests). Its «Stop: smoke PASS» applies from Task 4 on. If a task would exceed 400 lines, split it by acceptance criterion (Task 4 → 4a layers and routing, 4b smoke and `PanelBrowserTests`; Task 5 → 5a state and polling, 5b stop and banner).
- **Test edits need the owner's mark:** Task 3 rewrites nav and order assertions in 12 existing test files. The guard-tests hook blocks that unless the brief carries `[modifica-test]`, which the owner adds. Each assertion is replaced one for one, so the `Assert.` count never drops.
- **Reviewer:** `DashboardEndpoints.cs` is in `docs/process/SECURITY-PATHS.txt`, so `scripts/pick-reviewer.ps1` routes every task that touches it to `revisore-sicurezza`. Task 5 adds `BattitoPanel.cs` to the list.
- **Cloud (Linux):** gate `~/.dotnet/tools/pwsh -NoProfile -File scripts/verify.ps1 …`. Browser tests need `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium` in the same command (shell env does not persist). A browser test reported as Skipped counts as not run.

## Global Constraints

- CSP after P1, exactly: `default-src 'none'; script-src 'nonce-{n}'; style-src 'nonce-{n}'; connect-src 'self'; img-src 'self' data:; font-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'`.
- **Fonts are inlined as `data:font/woff2;base64`** in the page's `<style>` (Inter 400/500/600, JetBrains Mono 400/500, latin subset, SIL OFL), per the 29/10 note in spec §7.2: no new route, the owner-bearer middleware is unchanged and only `GET /assistant` stays unauthenticated.
- `<title>Pannello Ryzhuk Assistant</title>` stays the first element of `<head>`, before any `<style>`: `HealthProbes.PanelMarker` looks for it and reads only the first 64 KiB, and the fonts add about 150 KB.
- No `style="…"` attributes and no inline event handlers (test `Panel_html_has_no_inline_event_handlers_or_style_attributes`, regex `\son[a-z]+\s*=` over the whole page, scripts included): JS sets styles only through `element.style.setProperty`, and no script property or option name starts with `on` after whitespace (use `afterClose`, not `onClose`).
- Server data is rendered with `textContent` only (`.claude/rules/panel-js.md`). The new code has no `innerHTML`, `outerHTML`, `insertAdjacentHTML` or `document.write`.
- Every element id used by legacy scripts keeps its id and stays in the DOM: `token`, `connect`, `panelLogout`, `connection`, `message`, every section id and every id inside sections. Section content (markup, CSS, script) is not edited in P1. The page base CSS block in `DashboardEndpoints.cs` (lines 93–103 today) is not section CSS: Tasks 2 and 3 edit it.
- **Script placement:** `/*SHELL_SCRIPT*/` and then `/*BATTITO_SCRIPT*/` go at the very end of the page script, after the last legacy listener (`refreshObservations`). They use `$`, `hasAuth()`, `authHeaders()`, `serverMessage()` and `panelSession`, which are declared with `const`/`let` earlier. Placed before them they hit the temporal dead zone, and one `ReferenceError` kills every handler, because the page has a single `<script>`.
- Tokens (spec §7.1), exact: `--bg:#08090b; --s1:#0e1013; --s2:#14171c; --s3:#1c2027; --line:#1f232a; --line2:#2c313a; --ctl:#575d68; --text:#ededef; --muted:#a3a8b3; --dim:#7b818d; --faint:#5f6570; --accent:#4f8cff; --calm:#2fd08a; --warn:#f5a524; --danger:#ff4d5e`. Legacy aliases: `--panel:var(--s1); --ok:var(--calm); --bad:var(--danger)` (`--line`, `--text`, `--muted`, `--accent` and `--warn` already share the name).
- Banned in the whole page (spec §7): `box-shadow`, `blur(`, `radial-gradient`, `text-shadow`, `backdrop-filter`, `shadowBlur`, `createRadialGradient`. Text in the new shell is never smaller than 11px.
- The token is never written to storage, the URL or the hash. The hash only ever holds a lens id or a section id.
- Visible text in Italian; identifiers and comments in English.

## Review Focus

1. **Old deep links** (`/assistant#budget`, `#health`, `#roadmap`) open the lens that holds the section and show it, not an empty Filo. Pinned by `Deep_link_to_an_old_section_opens_its_lens` (Task 4).
2. **Not logged in yet:** the Battito says «Accesso richiesto», never «Tutto tranquillo», and nothing polls protected routes. Pinned by `Battito_asks_for_access_before_login_and_makes_no_api_calls` (Task 5).
3. **A short or accidental click on «Ferma tutto»** sends nothing; only a 1-second hold stops. Pinned by `Quick_click_on_stop_sends_nothing` (Task 5).
4. **Background work in closed lenses:** the event stream, the graph live stream and the chat keep running while their section sits in a closed, inert sheet. Pinned by the smoke checks `sse-in-ascolto` and `graph-live-stream-open`, read with the lens still closed (Task 4).
5. **`/health` failing or answering 401 mid-session:** «Non collegato» with growing waits, or «Accesso richiesto» with polling stopped; the rest of the page keeps working. Pinned by `Battito_backs_off_and_shows_unreachable_when_health_fails` (Task 5).
6. **Cascade and script order:** the new tokens and fonts really render (no legacy rule wins later in the cascade), and no script throws. Pinned by `Page_renders_strumento_tokens_and_fonts` (Task 2) and `Page_has_no_script_errors` (Task 4).

---

## File Structure

| File | Responsibility |
|---|---|
| `src/Ryzhuk.Assistant.Api/Panels/Fonts/*.woff2`, `LICENSE-*.txt`, `PROVENIENZA.md` | the five font files, copied from `docs/design/pannello-strumento/fonts/` |
| `src/Ryzhuk.Assistant.Api/Panels/PanelFonts.cs` (new) | builds the `@font-face` CSS from the embedded `.woff2` resources, once |
| `src/Ryzhuk.Assistant.Api/Panels/ShellPanel.cs` (new) | tokens, aliases and base CSS; shell layout CSS; rail markup; layer manager, router and lens script |
| `src/Ryzhuk.Assistant.Api/Panels/BattitoPanel.cs` (new) | Battito markup and CSS, module registry, core module (health and emergency stop), «Ferma tutto» |
| `src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs` | template rearranged into shell and sheets; base CSS edits; CSP gains `font-src data:`; one `panel:connected` dispatch |
| `src/Ryzhuk.Assistant.Api/Ryzhuk.Assistant.Api.csproj` | `EmbeddedResource` for `Panels/Fonts/*.woff2` |
| `tests/Ryzhuk.Assistant.Tests/Panel/PanelBrowser.cs` (new) | shared browser lookup (`RYZHUK_TEST_BROWSER` first) and token login for both browser classes |
| `tests/Ryzhuk.Assistant.Tests/Panel/PanelHtml.cs` (new) | test helper: `LensOf(html, sectionId)` |
| `tests/Ryzhuk.Assistant.Tests/Panel/ShellPanelTests.cs` (new, fast) | tests on the constants: fonts, tokens, banned effects, no markup sinks |
| `tests/Ryzhuk.Assistant.Tests/Panel/ShellPageTests.cs` (new, Slow) | tests on the served page through the in-process host, like `DashboardEndpointsTests`: CSP, title position, mapping, legacy ids |
| `tests/Ryzhuk.Assistant.Tests/Panel/PanelShellBrowserTests.cs` (new, Slow) | browser tests: rendering, layers, routing, Battito, stop |
| existing tests listed in Task 3 | nav and order assertions rewritten to lens containment |
| `scripts/smoke-panel.ps1`, `scripts/smoke-panel.mjs` | browser passthrough; checks open the right lens first; nav checks become rail checks |
| `docs/process/SECURITY-PATHS.txt`, `docs/process/reviewer-routing.json` | `BattitoPanel.cs` added (Task 5) |

### Lens mapping (provisional for P1, spec §3.1; P12 reworks the lenses)

| Lens id | Rail label | Sections, in this order |
|---|---|---|
| `nucleo` | Nucleo | `graph`, `traces`, `perception` |
| `adesso` | Adesso | `overview` |
| `lavori` | Lavori | `roadmap`, `goals`, `opportunities`, `research`, `commercial`, `codingtasks` |
| `soldi` | Soldi | `budget` |
| `sicurezza` | Sicurezza | `permessi` |
| `sistema` | Sistema | `health`, `environment`, `agents`, `executors`, `quality`, `benchmarks`, `availability` |
| `memoria` | Memoria | `memory` |
| (centre, Filo) | — | `chat` |

All 21 sections are placed exactly once (note 2026-11-22: the page grew to 23; `orchestrator` sits in `lavori` after `goals`, `mcp` in `sistema` after `executors`; tests and `PanelHtml.LensMap` use 23); `#filo` comes before the sheets in the markup. «Fiducia» arrives with P15 and is not in the rail yet.

---

### Task 1: Browser tests and smoke runnable in the cloud

**Agent:** `implementatore-pannello-script`.

**Files:**
- Create: `tests/Ryzhuk.Assistant.Tests/Panel/PanelBrowser.cs`
- Modify: `tests/Ryzhuk.Assistant.Tests/Panel/PanelBrowserTests.cs` (use the helper; assertions unchanged), `scripts/smoke-panel.ps1`, `scripts/smoke-panel.mjs:51-58`

**Interfaces:**
- Produces: `internal static class PanelBrowser { public static string? FindExecutable(); public static Task LoginWithTokenAsync(IPage page, string token); }`.
  - `FindExecutable` order: `RYZHUK_TEST_BROWSER` when that file exists, then `/opt/pw-browsers/chromium` (a symlink in the cloud image), then today's list from `PanelBrowserTests.cs:36-48`, unchanged. Plain `File.Exists`, no globbing.
  - `LoginWithTokenAsync`: the token-typing steps of `PanelBrowserTests.cs:154-155`, moved as they are.
- Produces: `smoke-panel.ps1 -Browser <path>` passed to the script as `--browser`. The `smoke-panel.mjs` candidates gain `process.env.RYZHUK_TEST_BROWSER`, `/opt/pw-browsers/chromium`, `/usr/bin/chromium` and `/usr/bin/google-chrome` after `opt('browser')`.

- [ ] **Step 1: Evidence first.** `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium ~/.dotnet/tools/pwsh -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~PanelBrowserTests"` → quote the Skipped line.
- [ ] **Step 2: Implement** the helper, the refactor and the smoke passthrough.
- [ ] **Step 3: Run** the same command → Passed, Skipped 0.
- [ ] **Step 4: Smoke baseline** on the unchanged page: `~/.dotnet/tools/pwsh -NoProfile -File scripts/smoke-panel.ps1 -Browser /opt/pw-browsers/chromium` → `PASS`. If it fails on Linux for a reason other than the browser path, quote the first error line in the report as «smoke not run on Linux», do not widen the task, and have the coordinator run the smoke on Windows from then on.
- [ ] **Step 5: Commit (WIP)** `Panel P1: shared browser lookup for panel tests and smoke`.

**Green at the end:** `PanelBrowserTests` Passed (not Skipped); smoke PASS or recorded as not run with the reason.

### Task 2: Tokens, embedded fonts and CSP

**Agent:** `implementatore-pannello-script`.

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Panels/Fonts/` (copy the 5 `.woff2`, both licence files and `PROVENIENZA.md` from `docs/design/pannello-strumento/fonts/`), `src/Ryzhuk.Assistant.Api/Panels/PanelFonts.cs`, `src/Ryzhuk.Assistant.Api/Panels/ShellPanel.cs` (only `Css` in this task)
- Modify: `src/Ryzhuk.Assistant.Api/Ryzhuk.Assistant.Api.csproj`; `src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs` (CSP builder at :34-35, `<style>` head, base CSS block :93-103)
- Test: create `Panel/ShellPanelTests.cs` (fast), `Panel/ShellPageTests.cs` (Slow), `Panel/PanelShellBrowserTests.cs` (Slow); update `DashboardEndpointsTests.cs:288-300` (exact CSP)

**Interfaces:**
- `internal static class PanelFonts { public static string FontFaceCss { get; } }`:
  - five `@font-face` rules: `"Inter"` 400, 500 and 600, `"JetBrains Mono"` 400 and 500;
  - `font-display:swap` and `src:url(data:font/woff2;base64,…)`;
  - resource names `Ryzhuk.Assistant.Api.Panels.Fonts.<file>.woff2`. A missing resource throws at type initialization: the page must not fall back silently.
- `internal static class ShellPanel { public const string Css; }`:
  - `:root` tokens and legacy aliases (Global Constraints);
  - `--sans:"Inter","Segoe UI Variable Text","Segoe UI",system-ui,sans-serif` and `--mono:"JetBrains Mono","Cascadia Mono",Consolas,ui-monospace,monospace`;
  - `body{background-color:var(--bg);background-image:<two linear-gradient lines at rgba(255,255,255,.026)>;background-size:32px 32px;color:var(--text);font:14px/1.5 var(--sans)}` (grid 2.6%, note in spec §7.3);
  - `code,kbd,pre,.mono{font-family:var(--mono);font-variant-ligatures:none}` (ligatures cannot live inside the variable);
  - `:focus-visible{outline:1px solid var(--accent);outline-offset:2px}`;
  - `@media (prefers-reduced-motion:reduce){*,*::before,*::after{animation:none!important;transition:none!important}}`.
- Base CSS block edits (`DashboardEndpoints.cs:93-103`):
  - delete the legacy `:root{…}` line; the aliases live in `ShellPanel.Css`;
  - `body` keeps only `margin:0` (no background, no font);
  - `.card` gets radius 6px, a 1px `var(--line)` border and a `var(--s1)` background;
  - the hard-coded control colours become tokens: `button,input,select` get background `var(--s2)`, border `1px solid var(--line2)` and radius 4px, and `button.primary` uses `var(--accent)`.
  - The `header`, `h1`, `.layout`, `nav` and `nav a` rules stay until Task 3 removes the markup they style.
- `<style>` order: `PanelFonts.FontFaceCss`, `ShellPanel.Css`, base block, section CSS.

- [ ] **Step 1: Write the failing tests.**
  - Fast (`ShellPanelTests`):
    - `Font_faces_are_five_inlined_woff2` on `PanelFonts.FontFaceCss`;
    - `Shell_css_defines_tokens_and_legacy_aliases` (each token verbatim, plus the three aliases);
    - `Shell_css_has_no_banned_effects` (the full banned list).
  - Slow (`ShellPageTests`, `[Trait("Category","Slow")]`):
    - `Page_has_no_banned_visual_effects` (whole served HTML);
    - `Page_has_a_single_root_block_with_the_new_tokens` (exactly one `:root{`, no `--bg:#0b1020`);
    - `Title_comes_first_before_the_inlined_fonts` (index of `<title>Pannello Ryzhuk Assistant</title>` is below 4096 and below the first `<style`);
    - in `DashboardEndpointsTests`, rename `Panel_csp_is_exactly_the_unchanged_policy_after_adding_the_graph_view` to `Panel_csp_is_exactly_the_strumento_policy` and assert the new exact CSP.
  - Browser (`PanelShellBrowserTests`, Slow, `PanelBrowser.FindExecutable`, `SkippableFact`): `Page_renders_strumento_tokens_and_fonts`:
    - computed `--bg` on `:root` is `#08090b`;
    - computed `font-family` of `body` starts with `Inter`;
    - the first `.card` has `border-radius` `6px`;
    - after `document.fonts.ready`, `document.fonts.check('14px Inter')` and `document.fonts.check('12px "JetBrains Mono"')` are true.
- [ ] **Step 2: Run and see them fail** (Linux, in one command): `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium ~/.dotnet/tools/pwsh -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~ShellPanelTests|FullyQualifiedName~ShellPageTests|FullyQualifiedName~PanelShellBrowserTests|FullyQualifiedName~DashboardEndpointsTests"` → FAIL. Quote one red line per test.
- [ ] **Step 3: Implement** the fonts and `EmbeddedResource Include="Panels/Fonts/*.woff2"`, `PanelFonts`, `ShellPanel.Css`, the CSP, the `<style>` order and the base block edits.
- [ ] **Step 4: Run** the same filter → PASS; `-Stage build` → 0 warnings; `-Stage fast -NoRestore` → PASS.
- [ ] **Step 5: Commit (WIP)** `Panel P1: embed Strumento fonts and tokens, allow data: fonts in CSP`.

**Green at the end:** the filter above, the fast tier, `PanelBrowserTests` and the smoke (the page layout has not changed yet).

### Task 3: Shell markup and layout — Battito slot, connection row, rail, Filo, lens sheets

**Agent:** `implementatore-pannello-script`. **Brief needs `[modifica-test]` (owner).**

**Files:**
- Modify: `DashboardEndpoints.cs`:
  - `PageTemplate` from `<body>` to the end of `<main>`;
  - in the base block, delete the `header`, `h1`, `.layout`, `nav`, `nav a` and `nav a:hover` rules, and the same selectors inside `@media(max-width:760px)` (keep its `.card{padding:13px}`).
- Modify: `ShellPanel.cs` (add `RailHtml` and the layout part of `Css`)
- Create: `tests/Ryzhuk.Assistant.Tests/Panel/PanelHtml.cs`
- Modify (each assertion replaced one for one with a containment assertion):
  - `DashboardEndpointsTests.cs:123,147,258`, `HealthEndpointTests.cs:147,156`, `RoadmapEndpointTests.cs:158,161`;
  - `Goals/GoalsEndpointsTests.cs:292`, `Memory/WorkingMemoryEndpointsTests.cs:351`, `Autonomy/AutonomyEndpointsTests.cs:234`;
  - `Chat/ChatEndpointsTests.cs:583`, `Evals/QualityEndpointsTests.cs:324`, `CodingTasksEndpointTests.cs:1098`;
  - `Commercial/CommercialPanelTests.cs:83`, `Opportunities/OpportunitiesPanelTests.cs:48`.
  - Run `grep -rn 'href=\\"#' tests/` and `grep -rn 'IndexOf("id=\\"' tests/` first, and handle every other hit the same way.

**Interfaces (ids are the contract for Tasks 4–6):**
- `<header class="battito" id="battito">` with the slot `<!--BATTITO-->` (filled in Task 5).
- `<div class="conn" id="conn">` holding the existing token label and input, `#connect`, `#panelLogout`, `#connection` and `#message`, unchanged. It has its own grid row, outside `#filo` and outside every sheet, so it is never inert and a deep-linked lens cannot block login.
- `<div class="cols">` with:
  - `<nav class="rail" id="rail" aria-label="Lenti">` (= `ShellPanel.RailHtml`);
  - `<main class="main" id="main">` holding `<section class="filo" id="filo" aria-label="Conversazione con l'assistente">` with the chat section and the old `<footer>` text, then the 7 sheets.
- Each sheet: `<div class="sheet" id="lens-{id}" data-lens="{id}" role="dialog" aria-modal="false" aria-labelledby="lens-{id}-t" inert>`, containing:
  - `<div class="sh-head"><h2 id="lens-{id}-t" tabindex="-1">{Label}</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>`;
  - `<div class="sh-body">`, with the sections in mapping order, closed by `</div></div>`.
- Rail:
  - first `<a class="rail-filo" href="#filo">Filo</a>`, shown only at ≤820px. It is not an `a.lens`, so it does not count as a lens;
  - then 7 × `<a class="lens" href="#{id}" data-lens="{id}" aria-current="false"><svg aria-hidden="true" width="18" height="18">…</svg>{Label}</a>` in mapping order, with `memoria` last after a spacer.
- Layout CSS (spec §3, §8):
  - `body` grid with rows `64px auto minmax(0,1fr)`, height `100dvh`;
  - `.cols` columns `76px minmax(0,1fr)` (no Da decidere column until P3);
  - a sheet is absolute over `#main` and hidden (`opacity:0; pointer-events:none`) unless `.open`; `.sh-body` scrolls (`overflow:auto`), `#main` does not;
  - at ≤820px the rail becomes a bottom bar: height 60px, horizontal scroll, every target ≥ 44px, `.rail-filo` first.
- `internal static class PanelHtml { public static string? LensOf(string html, string sectionId); }` returns:
  - the `data-lens` of the sheet whose open tag comes before `id="{sectionId}"` and whose matching close comes after it;
  - `"filo"` when the section is inside `id="filo"`;
  - `null` otherwise.

- [ ] **Step 1: Write the failing tests** in `ShellPageTests`:
  - `Every_section_is_in_exactly_one_lens_as_mapped`: `PanelHtml.LensOf(html, s)` equals the mapping for all 21 ids, and each `id="{s}"` occurs once.
  - `Rail_lists_the_seven_lenses_in_order`: the `data-lens` values of the `a.lens` anchors only, in order `nucleo, adesso, lavori, soldi, sicurezza, sistema, memoria`, with the mapping's labels.
  - `Closed_sheets_are_inert_in_the_served_html`.
  - `Shell_keeps_title_and_legacy_ids`.
  - `Connection_row_is_outside_filo_and_sheets`: `PanelHtml.LensOf(html, "token")` is `null`.
  - `Legacy_layout_selectors_are_gone`: no `header{`, `nav{`, `nav a{`, `.layout{` or `<nav aria-label="Sezioni`.
  - Rewrite every listed assertion as `Assert.Equal("{lens}", PanelHtml.LensOf(html, "{section}"))`, e.g. `budget → soldi`, `health → sistema`, `chat → filo`. The order checks follow the same rule: `RoadmapEndpointTests.cs:158` (roadmap before overview) becomes `LensOf(roadmap) == "lavori"`, `:161` becomes `LensOf(overview) == "adesso"`, and `HealthEndpointTests.cs:156` becomes `LensOf(health) == "sistema"`.
- [ ] **Step 2: Run and see them fail.** Filter `FullyQualifiedName~ShellPageTests|FullyQualifiedName~PanelTests|FullyQualifiedName~EndpointsTests|FullyQualifiedName~EndpointTests` → FAIL. Quote one red line per new test.
- [ ] **Step 3: Rearrange the template** per the interfaces; delete the old `<header>`, `<nav>` and `.layout` and their CSS.
- [ ] **Step 4: Run** the same filter → PASS; `-Stage build` → 0 warnings; `-Stage fast -NoRestore` → PASS.
- [ ] **Step 5: Commit (WIP)** `Panel P1: shell layout with rail, Filo and lens sheets`.

**Green at the end:** the filter above and the fast tier. **Expected red until Task 4:** `PanelBrowserTests` (it clicks inside a closed sheet at `:112` and `:123`) and the smoke checks that click inside sections or read the old nav (`smoke-panel.mjs:272-302`).

### Task 4: Layer manager, hash routing, connection row; browser tests and smoke green again

**Agent:** `implementatore-pannello-script` (split 4a/4b if over 400 lines).

**Files:**
- Modify: `ShellPanel.cs` (add `Script` and the `.conn.is-connected` CSS)
- Modify: `DashboardEndpoints.cs`:
  - `/*SHELL_SCRIPT*/` at the end of the page script (Global Constraints);
  - one dispatch line in the legacy `#connect` handler (:265), right after `await refreshStatus();`: `document.dispatchEvent(new Event("panel:connected"));`. This is the only change to legacy script lines in P1.
- Modify: `PanelBrowserTests.cs:112,123` (open the Sistema lens through the rail before clicking; assertions unchanged), `scripts/smoke-panel.mjs`
- Test: `PanelShellBrowserTests`, `ShellPanelTests`

**Interfaces (globals of the page script):**
- `Layers.open(id: string, el: HTMLElement, opts?: { under?: HTMLElement[], invoker?: Element|null, afterClose?: () => void }): void`
  - sets `el.inert=false` and `inert` on each `under` element;
  - moves focus to the layer's `h2[tabindex="-1"]`;
  - opening an id that is already open replaces that layer.
- `Layers.close(id: string): void`
  - sets the layer `inert` again;
  - releases each `under` element that no other open layer still covers;
  - calls `afterClose`;
  - returns focus to `invoker` when it is still connected and not inside an inert subtree, otherwise to `#chInput`.
- `Layers.closeTop(): boolean`, `Layers.has(id: string): boolean`, and one `keydown` listener: `Escape` closes only the top layer and does nothing when no layer is open.
- `Lenses.open(lensId: string, sectionId?: string): void`
  - if another lens is open, closes it first without moving focus and keeps the original invoker;
  - adds `.open` and calls `Layers.open('lens', sheet, { under: [#filo], invoker })`;
  - shows `sectionId` by setting the sheet's `.sh-body` `scrollTop` from the two bounding rects. It never calls `scrollIntoView`, which would also scroll `#main`;
  - resets `#main.scrollTop = 0` and sets the rail item to `aria-current="true"`.
- `Lenses.close(): void` and `Lenses.of(sectionId: string): string|null` (via `closest('.sheet')`).
- `route(): void` runs on load and on `hashchange`:
  - the key is the hash up to the first `/` or `?` (spec §3);
  - a lens id opens that lens; a section id opens the lens that holds it and shows the section;
  - `filo` or an unknown key closes any lens; an empty hash on load does nothing;
  - the invoker is `document.activeElement` when it is outside every sheet;
  - «Chiudi» and Esc set `location.hash = '#filo'`, so the browser's Back reopens the previous lens.
- On `panel:connected`, `#conn` gets the class `is-connected`. CSS then hides the token label, `#token` and the help text. `#token` stays in the DOM with its value, so `authHeaders()` keeps working. `#message`, `#connection` and `#panelLogout` stay visible.

- [ ] **Step 1: Write the failing tests.**
  - Content (fast): `Shell_script_uses_no_markup_sinks`.
  - Browser (log in with `PanelBrowser.LoginWithTokenAsync`):
    - `Page_has_no_script_errors`: no `page.PageError` and no console error after load, after login and after opening each of the 7 lenses.
    - `Rail_opens_the_lens_and_moves_focus_to_its_title`: click `#rail [data-lens=soldi]` → `#lens-soldi` has `.open`, `inert` is false, focus is on `#lens-soldi-t`, `location.hash == "#soldi"`.
    - `Escape_closes_only_the_top_layer_and_returns_focus`:
      - open Soldi from the rail;
      - open a probe layer from the test (`Layers.open('probe', div, { under: [sheet] })` through `page.EvaluateAsync`);
      - Esc → the probe closes and Soldi stays open;
      - Esc again → Soldi is closed and inert, focus is back on the rail item, `#filo` is not inert and `#main.scrollTop == 0`.
    - `Switching_lens_leaves_one_open_sheet`: open Lavori, then Soldi → exactly one `.sheet:not([inert])`.
    - `Closed_sheet_has_no_tab_stops`: with no lens open, 40 Tabs from `#rail` never focus an element inside `.sheet`.
    - `Deep_link_to_an_old_section_opens_its_lens`:
      - `/assistant#budget` → `#lens-soldi.open`, the top of `#budget` lies inside the `.sh-body` rect and `#main.scrollTop == 0`;
      - `/assistant#health` → `#lens-sistema.open`;
      - `/assistant#budget/x?y=1` → `#lens-soldi.open`.
    - `Back_button_reopens_the_previous_lens`: open Lavori, then Soldi, `page.GoBackAsync()` → `#lens-lavori.open`.
    - `Connection_row_collapses_after_login_and_keeps_messages`: after login, `#token` is not visible, `#message` is visible and the `#conn` height is ≤ 48px.
- [ ] **Step 2: Run and see them fail** (Linux, one command with `RYZHUK_TEST_BROWSER`): filter `FullyQualifiedName~PanelShellBrowserTests|FullyQualifiedName~ShellPanelTests|FullyQualifiedName~PanelBrowserTests` → FAIL.
- [ ] **Step 3: Implement** `ShellPanel.Script`, the dispatch line and the `PanelBrowserTests` lens opening.
- [ ] **Step 4: Adapt the smoke** (`smoke-panel.mjs`):
  - Add `openLensFor(sectionId)`. It resolves at once when the section has no `.sheet` ancestor (e.g. `chat`); otherwise it sets `location.hash = '#' + sectionId` and polls until that sheet has `.open`. Call it before every block that clicks or measures inside a section.
  - Replace `roadmap-first` and the `*-nav-link` / `*-section-and-nav` nav checks (:272-302) with `rail-has-seven-lenses` and `section-in-lens:<id>` for all 21 ids.
  - Extend `no-horizontal-scroll`: the long row injected at :255 no longer widens the document, so also measure `.sheet.open .sh-body` (`scrollWidth <= clientWidth`).
  - Review Focus 4: read the `sse-in-ascolto` and `graph-live-stream-open` state while their lens is still closed, then open it.
- [ ] **Step 5: Run** the filter above → PASS (Skipped 0); smoke → `PASS`; `-Stage fast -NoRestore` → PASS. Commit (WIP) `Panel P1: layer manager, Esc and hash routing for lenses`.

**Green at the end:** everything from Task 3, plus `PanelShellBrowserTests`, `PanelBrowserTests` (Skipped 0) and the smoke.

### Task 5: Battito, module registry and «Ferma tutto»

**Agent:** `implementatore-pannello-script` (split 5a/5b if over 400 lines). **Reviewer:** `revisore-sicurezza` (emergency stop).

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Panels/BattitoPanel.cs` (`Html`, `Css`, `Script`)
- Modify: `DashboardEndpoints.cs` (fill `<!--BATTITO-->`; `/*BATTITO_CSS*/` after `ShellPanel.Css`; `/*BATTITO_SCRIPT*/` right after `/*SHELL_SCRIPT*/`)
- Modify: `docs/process/SECURITY-PATHS.txt` (add `BattitoPanel.cs` to `security-files:`), then the same entry in `docs/process/reviewer-routing.json` (canonical file first, `.claude/rules/security.md`)
- Test: `ShellPanelTests` (fast), `PanelShellBrowserTests`

**Interfaces:**
- `Panel.register(m)`, the **P1 subset of spec §6**: `{ id: string, state?: () => ({ level, text, reason } | null), vital?: () => ({ label, value, level } | null) }`.
  - `id` is required here; `lens`, `decisions`, `cards` and `commands` arrive with P2–P5.
  - `level` is one of `stopped`, `disconnected`, `offline`, `urgent`, `attention`, `calm` (vitals: `urgent`, `attention`, `calm`, `unknown`).
  - `Panel.render()` picks the highest level, in the order stopped > disconnected > offline > urgent > attention > calm. It shows at most 3 vitals (spec §4.1) and redraws only when the state changes.
- Markup:
  - `.brand` («Ryzhuk»);
  - `<div class="state" id="state" role="status" aria-live="polite"><i class="sq"></i><b id="stateT"></b><span class="why" id="stateW"></span></div>` and `<div class="vitals" id="vitals"></div>`;
  - `<button class="stop" id="stop" aria-describedby="stopHelp">Ferma tutto</button>` with `<span class="vh" id="stopHelp">Tieni premuto per un secondo: ferma subito ogni attività dell'assistente.</span>`;
  - `<div class="banner" id="estopBanner" hidden><span id="estopText"></span><button id="estopResume">Riprendi</button><span id="estopMsg" role="status"></span></div>`. The id matters because `#lifecycleResume` also reads «Riprendi».
- Core module requests: its own `fetch("/v1/assistant/health", { headers: authHeaders(), credentials: "same-origin" })`, and the same for `GET /emergency-stop`. It does not use `api()`, which hides the status code. It branches on `r.status`:
  - 2xx → parse the body;
  - 401 → `disconnected` and polling stops;
  - 429 → keep the last known state and wait `retry_after_seconds`. The Battito never sends `?refresh=1`, which is the rate-limited path (`HealthEndpoints.cs:15-27`); the plain call reads the cached report;
  - any other status, or a network error → `offline` with backoff.
- States (texts in Italian, reason via `textContent`):
  - Before the first `panel:connected`: `disconnected`, «Accesso richiesto» / «inserisci il token o apri il pannello dal programma nella barra».
  - After it, until the first answer: `offline`, «Controllo in corso…», no reason.
  - `active:true` → `stopped`, «Fermato» / «arresto di emergenza attivo».
  - Health failing → `offline`, «Non collegato» / «servizio non raggiungibile, riprovo tra {N} s» (spec §11). N is the next wait, written once per failure: no per-second countdown inside the live region.
  - `overall` maps `ok` → `calm` «Tutto tranquillo» / `{ok}/{total} controlli verdi`, `warn` → `attention` «Serve attenzione», and `fail` → `urgent` «Urgente». For `warn` and `fail` the reason is `{n} controlli da guardare` followed by the first two `title_it` without their bracketed part.
  - `n` counts checks whose status is warn, fail or unknown, minus the informational `backup` and `recovery` when unknown (the rule `overall` uses, `HealthDoctor.cs:24,74-84`).
  - Vital `salute` = `{ok}/{total}` over the same checks. A missing or empty `checks` list shows «—», never `0/0`.
- Polling: `start()` is idempotent. Every `panel:connected` clears any timer and starts again, so there are never two loops. The first refresh is immediate, then every 30 s. Each failure doubles the wait, up to 120 s. A 401 stops polling. No request is made while `!hasAuth()`.
- «Ferma tutto»:
  - The hold timer is a JS `setTimeout(1000)`, not `transitionend`: reduced motion sets `transition:none`, so `transitionend` never fires.
  - The hold starts on primary-button `pointerdown`, or on `keydown` of Space or Enter without `repeat`.
  - `pointerup`, `pointerleave`, `pointercancel`, `keyup` or `blur` before 1000 ms cancel it and send nothing. The fill (`transform:scaleX`) is CSS only.
  - On completion: `POST /emergency-stop` with `X-Ryzhuk-Origin-Type: owner_command` and `X-Ryzhuk-Origin-Channel: assistant_owner_session`, remember the time this page engaged the stop, then refresh.
- Banner:
  - «Arresto di emergenza attivo», plus « dalle hh:mm» only when this page engaged the stop (`GET /emergency-stop` returns only `{active}`).
  - `#estopResume`: the first click arms it («Conferma: riprendi», 4 s); a second click within 4 s sends `DELETE /emergency-stop` with the same headers.
  - Answers: 200 → refresh, and the banner hides when `active` is false. 202 (`approval_id`) → `#estopMsg` «La ripresa aspetta un'approvazione». 403 → «Le regole non permettono di riprendere adesso». 409 → `serverMessage(body)`. Anything else, or a network error → «Ripresa non riuscita: riprova».
  - Never optimistic: the state stays «Fermato» until `GET` says otherwise.
- Phone (≤820px, spec §8): brand, STATO square and text (the reason is hidden), and the stop as ■ with its label visually hidden. Vitals are hidden. No horizontal scroll at 390px.

- [ ] **Step 1: Write the failing tests.**
  - Fast: `Battito_script_uses_no_markup_sinks`; `Stop_button_has_an_accessible_hold_instruction` (`aria-describedby="stopHelp"` and the Italian sentence).
  - Browser: every test calls `await page.Clock.InstallAsync()` before `GotoAsync`, and no test uses a fixed wait.
    - `Battito_asks_for_access_before_login_and_makes_no_api_calls`: no session, record requests, `page.Clock.RunForAsync(120_000)` → 0 requests to `/v1/assistant/health` or `/v1/assistant/emergency-stop`; `#stateT` is «Accesso richiesto».
    - `Battito_reflects_the_real_health_report_after_login`: read `GET /v1/assistant/health` in the test with the token. `#stateT` is the mapped text for `overall`, and `#vitals` shows `{ok}/{total}` computed with the informational rule.
    - `Battito_shows_hostile_titles_as_text_and_unknown_as_dash`:
      - route `/health` to `{"overall":"warn","checks":[{"id":"x","status":"warn","title_it":"<img src=x onerror=alert(1)>\"</script>"}]}` → `#stateW` contains that literal text, `#battito` contains no `img`, and no dialog opens;
      - then route `{"overall":"ok","checks":[]}` → the `salute` vital is «—».
    - `Quick_click_on_stop_sends_nothing`: mouse down, `RunForAsync(200)`, mouse up, `RunForAsync(5000)` → 0 POST; the API still reports `active:false`.
    - `Holding_stop_for_one_second_stops_and_riprendi_needs_two_clicks`:
      - focus `#stop`, Space down, `RunForAsync(1200)`, Space up → exactly one POST, «Fermato», the banner shows «dalle»;
      - one click on `#estopResume` → 0 DELETE; a second click → one DELETE, and the API reports `active:false`.
    - `Riprendi_disarms_after_four_seconds`: click, `RunForAsync(4500)`, click → 0 DELETE.
    - `Battito_backs_off_and_shows_unreachable_when_health_fails`:
      - route the health requests to 500 → «Non collegato»;
      - counting only from the first failure: `RunForAsync(29_000)` → 0 new requests, `RunForAsync(2_000)` → exactly 1; then the same at 60 s and at the 120 s cap;
      - the rail still opens Soldi.
      - The legacy Health section calls `/health` only on connect and on its button (no timer), so these counts are the core module's.
    - `Battito_fits_a_phone`: viewport 390×844, after login `scrollWidth <= 390`, `#stop` visible, `#vitals` hidden.
- [ ] **Step 2: Run and see them fail** (Linux, `RYZHUK_TEST_BROWSER` in the same command): filter `FullyQualifiedName~PanelShellBrowserTests|FullyQualifiedName~ShellPanelTests` → FAIL.
- [ ] **Step 3: Implement `BattitoPanel`** and the security-list entry.
- [ ] **Step 4: Run** the same filter → PASS (Skipped 0); `-Stage build` → 0 warnings; smoke → `PASS`.
- [ ] **Step 5: Commit (WIP)** `Panel P1: Battito with health and emergency stop, module registry`.

**Green at the end:** everything from Task 4 plus the new tests.

### Task 6: Accessibility, effects, full gate and close

**Files:** `scripts/smoke-panel.mjs`, `tests/Ryzhuk.Assistant.Tests/Panel/PanelBrowserTests.cs` (one new test), `docs/ROADMAP.json` (PANEL-P1 evidence, at close).

- [ ] **Step 1: Smoke additions.**
  - `battito-state-present`: `#stateT` is not empty after login.
  - `no-banned-effects`: computed `box-shadow` and `text-shadow` are `none` on every element.
  - `battito-phone`: at 390px there is no horizontal scroll.
- [ ] **Step 2: Accessibility.** Add `PanelHasNoSeriousAccessibilityViolationsWithALensOpen` (Soldi, then Sistema open) next to the existing axe test → no serious or critical violations.
- [ ] **Step 3: Static check.** `grep -nE 'blur\(|box-shadow|backdrop|shadowBlur|createRadialGradient' src/Ryzhuk.Assistant.Api/Panels/*.cs src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs` → no output.
- [ ] **Step 4: Full gate.**
  - `scripts/verify.ps1` → `TEST PASS`.
  - The Slow panel classes with `RYZHUK_TEST_BROWSER` (filter `FullyQualifiedName~PanelBrowserTests|FullyQualifiedName~PanelShellBrowserTests|FullyQualifiedName~ShellPageTests|FullyQualifiedName~DashboardEndpointsTests`) → PASS, Skipped 0.
  - Smoke → `PASS`, or «not run on Linux» with the Task 1 reason and a Windows run by the coordinator.
- [ ] **Step 5: Review and close.**
  - `scripts/pick-reviewer.ps1` → `revisore-sicurezza`, with the Review Focus list in its brief; fix the findings through `ciclo-revisione`.
  - Commit `Panel P1: smoke and accessibility checks for the new shell`.
  - After the owner's approval (R6), close with `scripts/close-task.ps1 -Push`, then set PANEL-P1 to done in `docs/ROADMAP.json` with the gate lines as evidence.

---

## Done when
- The 21 sections (23 at merge time, see the note at the lens mapping) work exactly as before, now reached through 7 lenses. Old links `#section` still land on the right content, and no script throws.
- The Battito shows the real state from `/health` and `/emergency-stop`. It says «Accesso richiesto» before login and «Non collegato» when the service is unreachable, and «Ferma tutto» needs a 1-second hold.
- Fonts and tokens follow spec §7 and really render (computed styles checked in the browser). The page has none of the banned effects.
- The gate, the smoke and the browser tests (Skipped 0) are green.
