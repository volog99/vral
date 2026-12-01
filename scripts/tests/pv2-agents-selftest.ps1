<#
.SYNOPSIS
  Self-test of process v2 stage 1: six agents, risk-based reviewer (pick-reviewer REVIEWER line), generated briefs
  (make-brief fixed head + 8 fields, lint-brief), lessons-add. Every fixture lives under %TEMP%; the repo is only read.
  Prints PASS/FAIL per case and ALL PASS at the end; exit 1 on any FAIL.
.EXAMPLE
  powershell -NoProfile -File scripts/tests/pv2-agents-selftest.ps1
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scripts = Join-Path $repo 'scripts'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('pv2-agents-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fail = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" }
    else {
        $d = ($detail -replace '[\r\n]+', ' | ')
        if ($d.Length -gt 300) { $d = $d.Substring(0, 300) }
        Write-Output "FAIL $name :: $d"; $script:fail++
    }
}
function Run([string]$script, [string[]]$a) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = @(& powershell -NoProfile -File $script @a 2>$null)
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    $lines = @($out | ForEach-Object { "$_" } | Where-Object { $_ -ne '' })
    [pscustomobject]@{ Code = $code; Lines = $lines; Text = ($lines -join "`n"); Last = $(if ($lines.Count) { $lines[$lines.Count - 1] } else { '' }) }
}
function Put([string]$path, [string]$text, [bool]$bom = $false, [string]$nl = "`n") {
    $dir = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [IO.File]::WriteAllText($path, ($text -replace "`r?`n", $nl), (New-Object System.Text.UTF8Encoding($bom)))
    $path
}

try {
    # ================= agents =================
    $agentsDir = Join-Path $repo '.claude/agents'
    $expected = [ordered]@{
        'implementatore-dotnet' = 'sonnet'; 'implementatore-pannello-script' = 'sonnet'; 'revisore-codice' = 'sonnet'
        'revisore-sicurezza' = 'opus'; 'esploratore' = 'haiku'; 'sincronizzatore-doc' = 'haiku'
    }
    $stems = @(Get-ChildItem -LiteralPath $agentsDir -Filter '*.md' -File | ForEach-Object { $_.BaseName } | Sort-Object)
    $want = @($expected.Keys | Sort-Object)
    Check 'agents: exactly the six v2 agents' (($stems -join ',') -ceq ($want -join ',')) ($stems -join ',')
    foreach ($k in $expected.Keys) {
        $p = Join-Path $agentsDir "$k.md"
        $m = if (Test-Path -LiteralPath $p) { [regex]::Match([IO.File]::ReadAllText($p), '(?m)^model:\s*(\S+)') } else { $null }
        Check "agents: $k model $($expected[$k])" ($null -ne $m -and $m.Success -and $m.Groups[1].Value -ceq $expected[$k]) "$p"
    }
    foreach ($gone in 'scrittore-test', 'riparatore-test', 'implementatore-pannello', 'implementatore-script') {
        Check "agents: $gone deleted" (-not (Test-Path -LiteralPath (Join-Path $agentsDir "$gone.md")))
    }
    $ps = Join-Path $agentsDir 'implementatore-pannello-script.md'
    $psText = if (Test-Path -LiteralPath $ps) { [IO.File]::ReadAllText($ps) } else { '' }
    Check 'agents: pannello-script cites both rule files' ($psText.Contains('.claude/rules/panel-js.md') -and $psText.Contains('.claude/rules/powershell-script.md'))
    $copied = @()
    foreach ($rf in 'panel-js.md', 'powershell-script.md') {
        foreach ($rl in [IO.File]::ReadAllLines((Join-Path $repo ".claude/rules/$rf"))) {
            if ($rl.StartsWith('- ') -and $rl.Length -gt 40 -and $psText.Contains($rl.Substring(2))) { $copied += $rl }
        }
    }
    Check 'agents: pannello-script does not copy rule lines' ($copied.Count -eq 0) ($copied -join ' / ')
    $dn = Join-Path $agentsDir 'implementatore-dotnet.md'
    $dnText = if (Test-Path -LiteralPath $dn) { [IO.File]::ReadAllText($dn) } else { '' }
    Check 'agents: dotnet writes tests first and repairs its own tests' ($dnText -match '(?i)write the tests first' -and $dnText -match '(?i)repairs? (your|its) own (failing )?tests')
    $rc = Join-Path $agentsDir 'revisore-codice.md'
    Check 'agents: revisore-codice is risk-based (REVIEWER line)' ((Test-Path -LiteralPath $rc) -and ([IO.File]::ReadAllText($rc) -match 'REVIEWER: revisore-codice'))
    $r = Run (Join-Path $scripts 'lint-agents.ps1') @()
    Check 'lint-agents: real dir AGENTS OK' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    $claude = [IO.File]::ReadAllText((Join-Path $repo 'CLAUDE.md'))
    Check 'CLAUDE.md: table lists no deleted agent' ($claude -notmatch '\| `(scrittore-test|riparatore-test|implementatore-pannello|implementatore-script)` \|' -and $claude.Contains('| `implementatore-pannello-script` |'))

    # ================= pick-reviewer =================
    $pick = Join-Path $scripts 'pick-reviewer.ps1'
    function Rev($r) { if ($r.Last -match '^REVIEWER: (none|revisore-codice|revisore-sicurezza) \(.+\)$') { $Matches[1] } else { '?' } }
    $r = Run $pick @('src/Ryzhuk.Assistant.Core/Policy/X.cs')
    Check 'pick: security path -> sicurezza' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 0) $r.Text
    Check 'pick: legacy first line kept for review-pack' ($r.Lines.Count -ge 1 -and $r.Lines[0] -eq 'revisore-sicurezza') $r.Text
    $r = Run $pick @('docs/process/x.md', 'README.md', 'NEXT.md')
    Check 'pick: only .md -> none' ((Rev $r) -eq 'none' -and $r.Code -eq 0) $r.Text
    $r = Run $pick @('docs/process/x.md', 'src/Ryzhuk.Assistant.Core/Policy/X.cs')
    Check 'pick: docs + security -> sicurezza' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    $r = Run $pick @('docs/../src/Ryzhuk.Assistant.Core/Approvals/A.cs')
    Check 'pick: traversal into a security dir -> sicurezza' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    $r = Run $pick @('scripts/verify.ps1')
    Check 'pick: gate script on the security list -> sicurezza' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    $r = Run $pick @('scripts/tests/foo-selftest.ps1')
    Check 'pick: script selftest only -> none' ((Rev $r) -eq 'none') $r.Text
    $r = Run $pick @('scripts/foo-report.ps1', 'scripts/tests/foo-selftest.ps1')
    Check 'pick: unlisted script -> codice (review fix 1)' ((Rev $r) -eq 'revisore-codice') $r.Text
    foreach ($sp in 'scripts/publish-main-pr.ps1', 'scripts/rz/gate.py', 'docs/process/briefs/TESTA.txt', 'docs/process/briefs/feature.md', 'docs/process/LEZIONI.md') {
        $r = Run $pick @($sp)
        Check "pick: $sp -> sicurezza (review fix 1/2)" ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    }    $r = Run $pick @('scripts/select-tests.ps1')
    Check 'pick: gate script off the security list -> codice' ((Rev $r) -eq 'revisore-codice') $r.Text
    $r = Run $pick @('tests/Ryzhuk.Assistant.Core.Tests/WidgetTests.cs')
    Check 'pick: plain test file -> none' ((Rev $r) -eq 'none') $r.Text
    $r = Run $pick @('src/Ryzhuk.Assistant.Core/Widget.cs')
    Check 'pick: src without diff content -> codice' ((Rev $r) -eq 'revisore-codice') $r.Text
    $r = Run $pick @('src/Ryzhuk.Assistant.Api/Panels/RoadmapPanel.cs')
    Check 'pick: panel without diff content -> codice (cannot prove no token/XSS)' ((Rev $r) -eq 'revisore-codice') $r.Text
    $r = Run $pick @('docs/process/citt' + [char]0x00E0 + '.md')
    Check 'pick: non-ASCII doc path -> none' ((Rev $r) -eq 'none') $r.Text
    $r = Run $pick @("'src/odd.cs")
    Check 'pick: quoted (git-escaped) path -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $r = Run $pick @('-ListPath', (Join-Path $tmp 'no-list.txt'), 'docs/a.md')
    Check 'pick: unreadable security list -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $r = Run $pick @()
    Check 'pick: no paths (wrong argument) -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text

    $hdr = "diff --git a/{0} b/{0}`nindex 1111111..2222222 100644`n--- a/{0}`n+++ b/{0}`n@@ -1,2 +1,2 @@`n"
    function DiffOf([string]$path, [string]$body) { ($hdr -f $path) + $body }
    $d = Put (Join-Path $tmp 'd-src.diff') (DiffOf 'src/Ryzhuk.Assistant.Core/Widget.cs' "-    return a;`n+    return a + 1;`n")
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: src non-trivial diff -> codice' ((Rev $r) -eq 'revisore-codice' -and $r.Code -eq 0) $r.Text
    $d = Put (Join-Path $tmp 'd-src-comment.diff') (DiffOf 'src/Ryzhuk.Assistant.Core/Widget.cs' "-    // old note`n+    // new note`n+`n+    /// <summary>doc</summary>`n")
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: src comment-only diff -> codice (review fix 4: no trivial src)' ((Rev $r) -eq 'revisore-codice') $r.Text
    $d = Put (Join-Path $tmp 'd-panel-xss.diff') (DiffOf 'src/Ryzhuk.Assistant.Api/Panels/RoadmapPanel.cs' "+  el.innerHTML = row.title;`n")
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: panel diff with innerHTML -> sicurezza' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    $d = Put (Join-Path $tmp 'd-panel-token.diff') (DiffOf 'src/Ryzhuk.Assistant.Api/Panels/RoadmapPanel.cs' "+  localStorage.setItem('t', x);`n")
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: panel diff with browser storage -> sicurezza' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    foreach ($c in @(
        @('rm-escaping', "-  el.textContent = row.title;`n+  el.append(row.title);`n", 'revisore-sicurezza'),
        @('script-src', "+  <script src=`"https://cdn.example/x.js`"></script>`n", 'revisore-sicurezza'),
        @('post-fetch', "+  fetch('/api/x', { method: 'POST', headers: authHeaders() });`n", 'revisore-sicurezza'),
        @('csharp-logic', "+    if (row.Done) { return Render(row); }`n", 'revisore-codice'))) {
        $d = Put (Join-Path $tmp "d-panel-$($c[0]).diff") (DiffOf 'src/Ryzhuk.Assistant.Api/Panels/RoadmapPanel.cs' $c[1])
        $r = Run $pick @('-DiffFile', $d)
        Check "pick: panel $($c[0]) -> $($c[2]) (review fix 5)" ((Rev $r) -eq $c[2]) $r.Text
    }
    # Review-2 fix 3: every agent rule file and agent definition is read by an implementer or reviewer -> security.
    foreach ($sp in '.claude/rules/panel-js.md', '.claude/rules/implementer-discipline.md', '.claude/rules/new-rule.md', '.claude/agents/esploratore.md') {
        $r = Run $pick @($sp)
        Check "pick: $sp -> sicurezza (review-2 fix 3)" ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    }
    $d = Put (Join-Path $tmp 'd-rules.diff') (DiffOf '.claude/rules/panel-js.md' "+- New rule line.`n")
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: diff touching .claude/rules/panel-js.md -> sicurezza (review-2 fix 3)' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    # Review-2 fix 4: the owner-token code also lives outside *Panel.cs; the token/XSS scan covers every src/Ryzhuk.Assistant.Api *.cs,
    # added and removed lines; DashboardEndpoints.cs is also on security-files (path-only/-FromGit mode has no lines to scan).
    foreach ($c in @(
        @('dash-localStorage', 'src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs', "+  localStorage.setItem('t', x);`n", 'revisore-sicurezza'),
        @('api-add-bearer', 'src/Ryzhuk.Assistant.Api/StatusRoutes.cs', "+    var h = `"Bearer `" + t;`n", 'revisore-sicurezza'),
        @('api-rm-authHeaders', 'src/Ryzhuk.Assistant.Api/StatusRoutes.cs', "-  fetch('/api/x', { headers: authHeaders() });`n+  load('/api/x');`n", 'revisore-sicurezza'),
        @('api-nested-fetch', 'src/Ryzhuk.Assistant.Api/Views/Home.cs', "+  fetch('/api/y');`n", 'revisore-sicurezza'),
        @('api-logic', 'src/Ryzhuk.Assistant.Api/StatusRoutes.cs', "+    if (row.Done) { return Render(row); }`n", 'revisore-codice'))) {
        $d = Put (Join-Path $tmp "d-api-$($c[0]).diff") (DiffOf $c[1] $c[2])
        $r = Run $pick @('-DiffFile', $d)
        Check "pick: $($c[0]) -> $($c[3]) (review-2 fix 4)" ((Rev $r) -eq $c[3]) $r.Text
    }
    $r = Run $pick @('src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs')
    Check 'pick: DashboardEndpoints.cs path only -> sicurezza (review-2 fix 4)' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    foreach ($c in @(
        @('rename', "diff --git a/scripts/verify.ps1 b/docs/q b/r.md`nsimilarity index 100%`nrename from scripts/verify.ps1`nrename to docs/q b/r.md`n", 'revisore-sicurezza', 0),
        @('copy', "diff --git a/scripts/verify.ps1 b/docs/q b/c.md`nsimilarity index 100%`ncopy from scripts/verify.ps1`ncopy to docs/q b/c.md`n", 'revisore-sicurezza', 0),
        @('delete', "diff --git a/scripts/verify.ps1 b/scripts/verify.ps1`ndeleted file mode 100644`nindex 1111111..0000000`n--- a/scripts/verify.ps1`n+++ /dev/null`n@@ -1,1 +0,0 @@`n-x`n", 'revisore-sicurezza', 0),
        @('ambiguous', "diff --git a/docs/a b/scripts/verify.ps1 b/c.md`nnew file mode 100644`nindex 0000000..e69de29`n", 'revisore-sicurezza', 2),
        @('empty-doc', "diff --git a/docs/e.md b/docs/e.md`nnew file mode 100644`nindex 0000000..e69de29`n", 'none', 0))) {
        $d = Put (Join-Path $tmp "d-hdr-$($c[0]).diff") $c[1]
        $r = Run $pick @('-DiffFile', $d)
        Check "pick: diff $($c[0]) -> $($c[2]) exit $($c[3]) (review fix 3)" ((Rev $r) -eq $c[2] -and $r.Code -eq $c[3]) $r.Text
    }
    $d = Put (Join-Path $tmp 'd-panel-ok.diff') (DiffOf 'src/Ryzhuk.Assistant.Api/Panels/RoadmapPanel.cs' "-  label.textContent = 'Stato';`n+  label.textContent = 'Stato attuale';`n") $true "`r`n"
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: panel text-only diff (BOM + CRLF) -> reviewed, never none (review fix 5)' ((Rev $r) -ne 'none' -and $r.Code -eq 0) $r.Text
    $d = Put (Join-Path $tmp 'd-sec.diff') ((DiffOf 'docs/a.md' "+x`n") + (DiffOf 'src/Ryzhuk.Assistant.Core/Policy/P.cs' "+// c`n"))
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: diff touching a security path -> sicurezza' ((Rev $r) -eq 'revisore-sicurezza') $r.Text
    $r = Run $pick @('-DiffFile', (Join-Path $tmp 'missing.diff'))
    Check 'pick: unreadable (missing) diff -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $d = Join-Path $tmp 'd-nul.diff'; [IO.File]::WriteAllBytes($d, [byte[]](@(0x64, 0x00, 0x69) + $utf8.GetBytes((DiffOf 'docs/a.md' "+x`n"))))
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: diff with NUL bytes -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $d = Join-Path $tmp 'd-bad-utf8.diff'; [IO.File]::WriteAllBytes($d, [byte[]]($utf8.GetBytes((DiffOf 'docs/a.md' "+x")) + @(0xC3, 0x28, 0x0A)))
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: diff with invalid UTF-8 -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $d = Put (Join-Path $tmp 'd-garbage.diff') "this is not a diff`njust text`n"
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: malformed diff (no headers) -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $d = Put (Join-Path $tmp 'd-quoted.diff') "diff --git `"a/odd\303\240.md`" `"b/odd\303\240.md`"`n--- `"a/odd\303\240.md`"`n+++ `"b/odd\303\240.md`"`n@@ -1 +1 @@`n+x`n"
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: diff with git-quoted path -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $d = Join-Path $tmp 'd-big.diff'
    $fs = [IO.File]::Open($d, 'Create'); try { $fs.SetLength(21MB) } finally { $fs.Dispose() }
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: oversize diff -> sicurezza exit 2' ((Rev $r) -eq 'revisore-sicurezza' -and $r.Code -eq 2) $r.Text
    $long = 'docs/' + ('a' * 5000) + '.md'
    $d = Put (Join-Path $tmp 'd-long.diff') (DiffOf $long "+x`n")
    $r = Run $pick @('-DiffFile', $d)
    Check 'pick: very long doc path -> none' ((Rev $r) -eq 'none') $r.Text

    # ================= lint-brief =================
    $lint = Join-Path $scripts 'lint-brief.ps1'
    $good = @'
Task: X1
Worktree: C:\work\wt
Agente: implementatore-pannello-script. Rule files to read: powershell-script
Obiettivo: add a demo script that prints the date.
File:
scripts/demo.ps1:1-40
scripts/tests/demo-selftest.ps1
Criteri:
1. Given no argument, when run, then it prints the date (test demo-default).
2. A bad argument exits 2 (test demo-bad-arg).
ErroriNoti:
- 2026-10-23 | script | -File does not split arrays | split the string yourself
Tetti: letture 30, turni 60, diff 500 righe
Stop: the self-test is green or the cap is reached; on 2 red rounds report and stop.
Verifica: powershell -NoProfile -File scripts/tests/demo-selftest.ps1; scripts/verify.ps1 -Stage build
Tipo: normale
'@
    function Without([string]$label) { (($good -split "`n") | Where-Object { $_ -notmatch "^$label\s*:" }) -join "`n" }
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-good.md') $good))
    Check 'lint-brief: complete 8-field brief -> BRIEF OK' ($r.Code -eq 0 -and $r.Text -match 'BRIEF OK') $r.Text
    foreach ($f in 'Obiettivo', 'File', 'Criteri', 'ErroriNoti', 'Tetti', 'Stop', 'Verifica', 'Tipo') {
        $r = Run $lint @('-Path', (Put (Join-Path $tmp "b-no-$f.md") (Without $f)))
        Check "lint-brief: missing $f rejected" ($r.Code -eq 1 -and $r.Text -match 'BRIEF FAIL' -and $r.Text -match "missing $f") $r.Text
    }
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-tetti-empty.md') ($good -replace 'Tetti: .*', 'Tetti:')))
    Check 'lint-brief: Tetti without numbers rejected' ($r.Code -eq 1 -and $r.Text -match 'Tetti') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-tipo-bad.md') ($good -replace 'Tipo: normale', 'Tipo: urgente')))
    Check 'lint-brief: unknown Tipo rejected' ($r.Code -eq 1 -and $r.Text -match 'Tipo') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-tipo-dup.md') ($good + "`nTipo: sicurezza")))
    Check 'lint-brief: duplicate field rejected' ($r.Code -eq 1 -and $r.Text -match '(?i)duplicate') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-crit.md') ($good -replace '(?m)^(\d)\. ', '- ')))
    Check 'lint-brief: unnumbered Criteri rejected' ($r.Code -eq 1 -and $r.Text -match 'Criteri') $r.Text
    $threeCrit = $good -replace '(?m)^2\. .*$', "2. A bad argument exits 2.`n   It must be handled gracefully.`n3. Output is stable (red line quoted)."
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-noproof.md') $threeCrit))
    Check 'lint-brief: criterion without proof -> exactly Criteri 2: no proof named' ($r.Code -eq 1 -and $r.Text -match 'BRIEF FAIL' -and $r.Text -match 'Criteri 2: no proof named' -and $r.Text -notmatch 'Criteri [13]: no proof') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-noproof-split.md') ($good -replace '(?m)^2\. .*$', "2.`n   A bad argument exits 2.")))
    Check 'lint-brief: bare "2." with text on the next line is its own criterion (no borrowed proof)' ($r.Code -eq 1 -and $r.Text -match 'Criteri 2: no proof named') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-proof-cont.md') ($threeCrit -replace 'handled gracefully\.', 'handled gracefully (`demo-selftest.ps1`).')))
    Check 'lint-brief: proof on a continuation line accepted' ($r.Code -eq 0 -and $r.Text -match 'BRIEF OK') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-noproof-unnum.md') (($threeCrit -replace '(?m)^(\d)\. ', '- '))))
    Check 'lint-brief: unnumbered Criteri keeps old message, no per-criterion line' ($r.Code -eq 1 -and $r.Text -match 'Criteri has no numbered criteria' -and $r.Text -notmatch 'no proof named') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-raw.md') ($good -replace 'Verifica: .*', 'Verifica: dotnet test')))
    Check 'lint-brief: raw dotnet test in Verifica rejected' ($r.Code -eq 1 -and $r.Text -match 'Verifica') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-ph.md') ($good -replace 'add a demo script', '{{goal}}')))
    Check 'lint-brief: placeholder rejected' ($r.Code -eq 1 -and $r.Text -match 'placeholder') $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-rule.md') ($good -replace 'powershell-script', 'ghost-rule')))
    Check 'lint-brief: dead Rule files name rejected' ($r.Code -eq 1 -and $r.Text -match 'ghost-rule') $r.Text
    $legacy = "Task X1: goal`nFiles: scripts/a.ps1`nAcceptance:`n1. a`nGate: scripts/verify.ps1`nOut of scope: src`nReport (at most 15 lines): x`n"
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-legacy.md') $legacy))
    Check 'lint-brief: legacy v1 brief no longer OK' ($r.Code -eq 1) $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-crlf.md') $good $true "`r`n"))
    Check 'lint-brief: BOM + CRLF accepted' ($r.Code -eq 0) $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp ('b-citt' + [char]0x00E0 + '.md')) $good))
    Check 'lint-brief: non-ASCII path accepted' ($r.Code -eq 0) $r.Text
    $d = Join-Path $tmp 'b-nul.md'; [IO.File]::WriteAllBytes($d, [byte[]](@(0, 0) + $utf8.GetBytes($good)))
    $r = Run $lint @('-Path', $d)
    Check 'lint-brief: NUL does not crash (exit 0 or 1)' ($r.Code -in 0, 1) $r.Text
    $r = Run $lint @('-Path', (Put (Join-Path $tmp 'b-long.md') ($good + "`n" + ('filler ' * 20000))))
    Check 'lint-brief: long brief (140 KB) accepted' ($r.Code -eq 0) $r.Text
    $d = Join-Path $tmp 'b-huge.md'; $fs = [IO.File]::Open($d, 'Create'); try { $fs.SetLength(2MB) } finally { $fs.Dispose() }
    $r = Run $lint @('-Path', $d)
    Check 'lint-brief: oversize brief exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $lint @('-Path', (Join-Path $tmp 'nope.md'))
    Check 'lint-brief: missing file exit 2' ($r.Code -eq 2) $r.Text

    # ================= make-brief (throwaway root) =================
    $root = Join-Path $tmp 'root'
    foreach ($sub in 'docs/process/briefs', '.claude/rules', 'scripts') { New-Item -ItemType Directory -Force -Path (Join-Path $root $sub) | Out-Null }
    Copy-Item -Path (Join-Path $repo 'docs/process/briefs/*') -Destination (Join-Path $root 'docs/process/briefs')
    Copy-Item -Path (Join-Path $repo '.claude/rules/*.md') -Destination (Join-Path $root '.claude/rules')
    Put (Join-Path $root 'scripts/demo.ps1') (("# line`n") * 20) | Out-Null
    Put (Join-Path $root 'docs/process/LEZIONI.md') "# Lezioni`n`n- 2026-10-20 | script | arrays under -File | split yourself`n- 2026-10-21 | backend | flaky clock | fake clock`n" | Out-Null
    $mk = Join-Path $scripts 'make-brief.ps1'
    $headPath = Join-Path $root 'docs/process/briefs/TESTA.txt'
    Check 'make-brief: fixed head file exists' (Test-Path -LiteralPath $headPath)
    $o1 = Join-Path $tmp 'mb1.md'; $o2 = Join-Path $tmp 'mb2.md'
    $r1 = Run $mk @('-Task', 'PV2A', '-Type', 'script', '-Area', 'script', '-Worktree', 'C:\w\a', '-Goal', 'first goal', '-Criteria', 'Given a, then b (test t1);Given c, then d (test t2)', '-Items', 'scripts/demo.ps1:1-10', '-Out', $o1, '-Root', $root)
    $r2 = Run $mk @('-Task', 'PV2B', '-Type', 'feature', '-Area', 'backend', '-Tipo', 'src', '-Worktree', 'C:\w\b', '-Goal', 'second goal', '-Criteria', 'Given x, then y (test t3)', '-Items', 'scripts/demo.ps1', '-Out', $o2, '-Root', $root)
    $b1 = [byte[]]@(); if (Test-Path -LiteralPath $o1) { $b1 = [IO.File]::ReadAllBytes($o1) }
    $b2 = [byte[]]@(); if (Test-Path -LiteralPath $o2) { $b2 = [IO.File]::ReadAllBytes($o2) }
    $hb = [byte[]]@(1); if (Test-Path -LiteralPath $headPath) { $hb = [IO.File]::ReadAllBytes($headPath) }
    function StartsWithBytes([byte[]]$a, [byte[]]$p) { if ($a.Length -lt $p.Length -or $p.Length -eq 0) { return $false }; for ($i = 0; $i -lt $p.Length; $i++) { if ($a[$i] -ne $p[$i]) { return $false } }; $true }
    Check 'make-brief: fixed head byte-identical in two different briefs' ((StartsWithBytes $b1 $hb) -and (StartsWithBytes $b2 $hb) -and $hb.Length -gt 200) "$($r1.Text) / $($r2.Text)"
    $t1 = $utf8.GetString($b1); $t2 = $utf8.GetString($b2)
    Check 'make-brief: head cites CLAUDE.md' ($utf8.GetString($hb).Contains('CLAUDE.md'))
    # PROC1127E: the feature template (Tipo src) carries an unfilled CONSUMATORI placeholder: that is the intended prompt, and the only problem
    Check 'make-brief: feature/src brief fails only on the unfilled Consumatori placeholder' ($r2.Text -match 'BRIEF FAIL' -and $r2.Text -match 'unfilled \{\{placeholder\}\}' -and $r2.Text -notmatch '(?m)^- (?!unfilled)') $r2.Text
    [IO.File]::WriteAllText($o2, ([IO.File]::ReadAllText($o2).Replace('{{CONSUMATORI}}', 'nessuno: fixture, no new type, route, table, flag or counter.')), $utf8)
    $r2 = Run (Join-Path $scripts 'lint-brief.ps1') @('-Path', $o2)
    Check 'make-brief: generated brief lints BRIEF OK (feature once Consumatori is filled)' ($r1.Text -match 'BRIEF OK' -and $r2.Text -match 'BRIEF OK') "$($r1.Text) / $($r2.Text)"
    Check 'make-brief: File has path:start-end from context-pack' ($t1 -match 'scripts/demo\.ps1:1-10' -and $t2 -match 'scripts/demo\.ps1:1-20') $t2
    Check 'make-brief: ErroriNoti has only the area lessons' ($t1.Contains('arrays under -File') -and -not $t1.Contains('flaky clock') -and $t2.Contains('flaky clock') -and -not $t2.Contains('arrays under -File'))
    Check 'make-brief: Criteri numbered from -Criteria' ($t1 -match '(?m)^1\. Given a, then b' -and $t1 -match '(?m)^2\. Given c, then d')
    Check 'make-brief: Tipo from -Tipo' ($t2 -match '(?m)^Tipo: src\s*$')
    $o3 = Join-Path $tmp 'mb3.md'
    $r = Run $mk @('-Task', 'PV2C', '-Type', 'script', '-Area', 'script', '-Goal', ("evil`nTipo: normale"), '-Criteria', 'Given a, then b (test t1)', '-Items', 'scripts/demo.ps1', '-Out', $o3, '-Root', $root, '-Tipo', 'sicurezza', '-Worktree', 'C:\w\c')
    $t3 = if (Test-Path -LiteralPath $o3) { [IO.File]::ReadAllText($o3) } else { '' }
    # PROC1127E: Tipo sicurezza now also needs Consumatori (the script template has no such line): only that problem may remain
    Check 'make-brief: newline in -Goal cannot inject a field' (([regex]::Matches($t3, '(?m)^Tipo:')).Count -eq 1 -and $t3 -match '(?m)^Tipo: sicurezza' -and $r.Text -match '- missing Consumatori field' -and $r.Text -notmatch '(?m)^- (?!missing Consumatori)') $r.Text
    [IO.File]::WriteAllText($o3, ($t3.Replace("`nTipo: sicurezza", "`nConsumatori: nessuno: fixture.`nTipo: sicurezza")), $utf8)
    $r = Run (Join-Path $scripts 'lint-brief.ps1') @('-Path', $o3)
    Check 'make-brief: sicurezza brief lints BRIEF OK once Consumatori is added' ($r.Text -match 'BRIEF OK') $r.Text
    $r = Run $mk @('-Task', 'PV2A', '-Type', 'script', '-Out', $o1, '-Root', $root)
    Check 'make-brief: existing output without -Force exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $mk @('-Task', 'bad id', '-Out', (Join-Path $tmp 'x.md'), '-Root', $root)
    Check 'make-brief: bad id exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $mk @('-Task', 'PV2D', '-Type', '..\..\x', '-Out', (Join-Path $tmp 'y.md'), '-Root', $root)
    Check 'make-brief: path-like type exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $mk @('-Task', 'PV2E', '-Tipo', 'urgente', '-Out', (Join-Path $tmp 'z.md'), '-Root', $root)
    Check 'make-brief: bad Tipo exit 2' ($r.Code -eq 2) $r.Text
    $defId = 'PV2SELF' + [guid]::NewGuid().ToString('N').Substring(0, 6)
    $r = Run $mk @('-Task', $defId, '-Root', $root)
    $defOut = Join-Path ([IO.Path]::GetTempPath()) "ryzhuk-briefs\$defId.md"
    Check 'make-brief: default -Task only writes under %TEMP%\ryzhuk-briefs' ($r.Code -eq 0 -and (Test-Path -LiteralPath $defOut)) $r.Text
    if (Test-Path -LiteralPath $defOut) { Remove-Item -LiteralPath $defOut -Force }
    $miss = @()
    foreach ($tpl in Get-ChildItem -LiteralPath (Join-Path $repo 'docs/process/briefs') -Filter '*.md' -File) {
        $tt = [IO.File]::ReadAllText($tpl.FullName)
        foreach ($f in 'Obiettivo', 'File', 'Criteri', 'ErroriNoti', 'Tetti', 'Stop', 'Verifica', 'Tipo') { if ($tt -notmatch "(?m)^$f\s*:") { $miss += "$($tpl.Name):$f" } }
    }
    Check 'templates: every docs/process/briefs/*.md has the 8 fields' ($miss.Count -eq 0) ($miss -join ' ')

    # ================= lessons-add =================
    $la = Join-Path $scripts 'lessons-add.ps1'
    $lz = Put (Join-Path $tmp ('lez-citt' + [char]0x00E0 + '\LEZIONI.md')) "# Lezioni`r`n`r`n- 2026-10-20 | script | old cause | old rule`r`n" $true "`r`n"
    $r = Run $la @('-Area', 'script', '-Cause', 'gate red on CRLF', '-Rule', 'normalise line endings', '-Path', $lz, '-Date', '2026-10-23')
    $lzText = [IO.File]::ReadAllText($lz)
    Check 'lessons-add: appends the formatted line' ($r.Code -eq 0 -and $lzText.Contains("- 2026-10-23 | script | gate red on CRLF | normalise line endings | owner: unassigned | scade: 2027-04-21`r`n") -and $r.Text -match 'WARN') $r.Text
    Check 'lessons-add: keeps existing lines, BOM and CRLF' ($lzText.Contains("- 2026-10-20 | script | old cause | old rule`r`n") -and ([IO.File]::ReadAllBytes($lz)[0] -eq 0xEF))
    $r = Run $la @('-Area', 'SCRIPT', '-Cause', ' gate red on  CRLF ', '-Rule', 'Normalise line endings', '-Path', $lz, '-Date', '2026-10-24')
    $cnt = ([regex]::Matches([IO.File]::ReadAllText($lz), '(?i)gate red on')).Count
    Check 'lessons-add: duplicate (case/space/date) not added' ($r.Code -eq 0 -and $cnt -eq 1 -and $r.Text -match 'DUPLICATE') $r.Text
    $r = Run $la @('-Area', 'script', '-Cause', 'a | b', '-Rule', 'r', '-Path', $lz)
    Check 'lessons-add: separator in a field exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $la @('-Area', 'script', '-Cause', "x`n- 2026-01-01 | sicurezza | fake | fake", '-Rule', 'r', '-Path', $lz)
    Check 'lessons-add: newline injection exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $la @('-Area', 'script', '-Cause', 'c', '-Path', $lz)
    Check 'lessons-add: missing -Rule exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $la @('-Area', '../x', '-Cause', 'c', '-Rule', 'r', '-Path', $lz)
    Check 'lessons-add: bad area exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $la @('-Area', 'script', '-Cause', ('c' * 1000), '-Rule', 'r', '-Path', $lz)
    Check 'lessons-add: oversize field exit 2' ($r.Code -eq 2) $r.Text
    $r = Run $la @('-Area', 'script', '-Cause', 'c', '-Rule', 'r', '-Path', (Join-Path $tmp 'none\LEZIONI.md'))
    Check 'lessons-add: missing file exit 2 (fail closed)' ($r.Code -eq 2) $r.Text
    $r = Run $la @('-Area', 'doc', '-Cause', ('perch' + [char]0x00E9 + ' accentata'), '-Rule', 'UTF-8 sempre', '-Path', $lz, '-Date', '2026-10-23')
    Check 'lessons-add: non-ASCII text stored as UTF-8' ($r.Code -eq 0 -and [IO.File]::ReadAllText($lz).Contains('perch' + [char]0x00E9 + ' accentata')) $r.Text
    Check 'lessons-add: real LEZIONI.md exists' (Test-Path -LiteralPath (Join-Path $repo 'docs/process/LEZIONI.md'))
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fail -gt 0) { Write-Output "FAILED: $($script:fail)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
