<#
.SYNOPSIS
  Self-test of the process tooling (OPS2b): .claude/hooks/guard-read.ps1, scripts/lint-brief.ps1,
  scripts/context-pack.ps1, scripts/pick-reviewer.ps1 and the word budgets of the agent/skill core files.
  Works only on throwaway files under %TEMP% (the guard hook gets a fake USERPROFILE so the real savings log is untouched).
  Prints PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$repo = Split-Path $scripts -Parent
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-process-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string]$file, [string[]]$a, [string]$stdin = $null) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = if ($null -ne $stdin) { @($stdin | & powershell -NoProfile -File $file @a 2>&1 | ForEach-Object { "$_" }) }
    else { @(& powershell -NoProfile -File $file @a 2>&1 | ForEach-Object { "$_" }) }
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
function WordCount([string]$path) { @((Get-Content -LiteralPath $path -Raw -Encoding UTF8) -split '\s+' | Where-Object { $_ }).Count }

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null

    # ---- E1: guard-read (its own self-test next to the hook) ---------------------------------------------------------
    $g = & powershell -NoProfile -File (Join-Path $repo '.claude/hooks/guard-read.selftest.ps1') 2>&1 | ForEach-Object { "$_" }
    $g | ForEach-Object { Write-Output "guard-read: $_" }
    Check 'guard-read: self-test passes' (($g | Where-Object { $_ -like 'FAIL*' }).Count -eq 0 -and ($g | Where-Object { $_ -like 'PASS*' }).Count -ge 15)

    # ---- D2: lint-brief -------------------------------------------------------------------------------------------
    $lint = Join-Path $scripts 'lint-brief.ps1'
    $good = @'
Task: X1
Worktree: C:\work\wt (first run git rev-parse --show-toplevel)
Obiettivo: demo goal.
File:
src/A/Foo.cs:10-40
tests/B/FooTests.cs
Criteri:
1. Given a, when b, then c (test FooTests.C).
2. Hostile input is rejected (test FooTests.Hostile).
ErroriNoti: nessuna
Tetti: letture 30, turni 60
Stop: criteria green or cap reached.
Verifica: scripts/verify.ps1 -Stage build; -Stage test -NoRestore -Filter "FullyQualifiedName~Foo"
Tipo: src
'@
    function Brief([string]$name, [string]$text, [string]$nl = "`n", [bool]$bom = $false) {
        $path = Join-Path $tmp $name
        [IO.File]::WriteAllText($path, ($text -replace "`r?`n", $nl), (New-Object System.Text.UTF8Encoding($bom)))
        $path
    }
    function WithoutLabel([string]$label) { ($good -split "`n" | Where-Object { $_ -notmatch "^$label\s*:" }) -join "`n" }
    $r = Run $lint @('-Path', (Brief 'good.md' $good))
    Check 'lint-brief: complete brief accepted' ($r.Code -eq 0 -and $r.Text -match 'BRIEF OK') $r.Text
    foreach ($m in @(@('File', 'File'), @('Criteri', 'Criteri'), @('Verifica', 'Verifica'), @('Tetti', 'Tetti'), @('Tipo', 'Tipo'))) {
        $r = Run $lint @('-Path', (Brief "no-$($m[1] -replace ' ','-').md" (WithoutLabel $m[0])))
        Check "lint-brief: missing $($m[1]) rejected" ($r.Code -eq 1 -and $r.Text -match "(?i)missing.*$($m[1])") $r.Text
    }
    $r = Run $lint @('-Path', (Brief 'unnumbered.md' ($good -replace '(?m)^\d\. ', '- ')))
    Check 'lint-brief: unnumbered Criteri rejected' ($r.Code -eq 1 -and $r.Text -match '(?i)numbered') $r.Text
    $r = Run $lint @('-Path', (Brief 'nogate.md' ($good -replace 'scripts/verify\.ps1', 'dotnet test')))
    Check 'lint-brief: Verifica without verify.ps1 rejected' ($r.Code -eq 1 -and $r.Text -match 'Verifica') $r.Text
    $r = Run $lint @('-Path', (Brief 'tetti.md' ($good -replace 'turni 60', 'turni tanti')))
    Check 'lint-brief: Tetti without a numeric turn cap rejected' ($r.Code -eq 1 -and $r.Text -match 'Tetti') $r.Text
    $r = Run $lint @('-Path', (Brief 'emptystop.md' ($good -replace 'Stop: .*', 'Stop:')))
    Check 'lint-brief: empty Stop rejected' ($r.Code -eq 1 -and $r.Text -match 'Stop') $r.Text
    $r = Run $lint @('-Path', (Brief 'nopath.md' (($good -replace 'src/A/Foo.cs:10-40', 'the usual ones') -replace 'tests/B/FooTests.cs', 'and more')))
    Check 'lint-brief: File without any path rejected' ($r.Code -eq 1 -and $r.Text -match 'File lists no path') $r.Text
    $r = Run $lint @('-Path', (Brief 'placeholder.md' ($good -replace 'demo goal', '{{goal}}')))
    Check 'lint-brief: unfilled {{placeholder}} rejected' ($r.Code -eq 1 -and $r.Text -match '(?i)placeholder') $r.Text
    $r = Run $lint @('-Path', (Brief 'crlf-bom.md' $good "`r`n" $true))
    Check 'lint-brief: CRLF + BOM brief accepted' ($r.Code -eq 0) $r.Text
    $r = Run $lint @('-Path', (Brief 'big.md' ($good + "`n" + ('filler line ' * 5000))))
    Check 'lint-brief: very long brief still accepted' ($r.Code -eq 0) $r.Text
    $r = Run $lint @('-Path', (Join-Path $tmp 'does-not-exist.md'))
    Check 'lint-brief: missing file is an error (exit 2)' ($r.Code -eq 2) $r.Text
    $r = Run $lint @('-Path', (Brief 'binary.md' ("`0`0" + $good)))
    Check 'lint-brief: embedded NUL does not crash (exit 0 or 1)' ($r.Code -in 0, 1) $r.Text

    # ---- D3: context-pack -----------------------------------------------------------------------------------------
    # HARDEN1: context-pack.ps1 has no parameter naming the resolver any more; it always runs the ref.ps1 NEXT TO ITSELF. The fake
    # resolver therefore lives in a throwaway layout: a copy of context-pack.ps1 beside a fake ref.ps1.
    $realPack = Join-Path $scripts 'context-pack.ps1'
    $fakeScripts = Join-Path $tmp 'fake-layout/scripts'
    New-Item -ItemType Directory -Force -Path $fakeScripts | Out-Null
    $pack = Join-Path $fakeScripts 'context-pack.ps1'
    Copy-Item -LiteralPath $realPack -Destination $pack
    $root = Join-Path $tmp 'root'
    New-Item -ItemType Directory -Force -Path (Join-Path $root 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $root 'src/five.txt'), "1`n2`n3`n4`n5`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $root 'src/huge.txt'), ((1..350 | ForEach-Object { 'l' }) -join "`n"), $utf8)
    [IO.File]::WriteAllText((Join-Path $tmp 'outside.txt'), "secret`n", $utf8)
    $marker = Join-Path $tmp 'injected.marker'   # a vulnerable script would create this (or injected.marker in the cwd)
    $fakeRef = Join-Path $fakeScripts 'ref.ps1'
    [IO.File]::WriteAllText($fakeRef, @'
param([Parameter(Position = 0)][string]$Name)
if ($Name -eq 'Alpha') { 'src/A/Alpha.cs:10-20  class  Ns.Alpha  public class Alpha'; exit 0 }
if ($Name -eq 'Two.Beta') { 'src/B.cs:5-9  method  Two.Beta  void Beta()'; 'src/C.cs:1-3  method  Two.Beta  void Beta(int x)'; exit 0 }
[Console]::Error.WriteLine("ref: no symbol matches '$Name'"); exit 1
'@, $utf8)
    $r = Run $pack @('-Root', $root, 'Alpha')
    Check 'context-pack: symbol -> file:start-end via ref script' ($r.Code -eq 0 -and $r.Text -match 'src/A/Alpha\.cs:10-20') $r.Text
    $r = Run $pack @('-Root', $root, 'Two.Beta')
    Check 'context-pack: every overload row is listed' ($r.Text -match 'src/B\.cs:5-9' -and $r.Text -match 'src/C\.cs:1-3') $r.Text
    $r = Run $pack @('-Root', $root, 'src/five.txt')
    Check 'context-pack: small file path -> whole range' ($r.Code -eq 0 -and $r.Text -match 'src/five\.txt:1-5') $r.Text
    $r = Run $pack @('-Root', $root, 'src\five.txt')
    Check 'context-pack: backslash path normalized to /' ($r.Text -match 'src/five\.txt:1-5') $r.Text
    $r = Run $pack @('-Root', $root, 'src/huge.txt')
    Check 'context-pack: >300-line path is flagged, not offered whole' ($r.Text -match 'src/huge\.txt' -and $r.Text -match '(?i)350 lines' -and $r.Text -match 'ref\.ps1|Grep') $r.Text
    $r = Run $pack @('-Root', $root, 'src/huge.txt:40-90')
    Check 'context-pack: explicit range on a file is kept' ($r.Code -eq 0 -and $r.Text -match 'src/huge\.txt:40-90') $r.Text
    $r = Run $pack @('-Root', $root, 'src/huge.txt:300-9999')
    Check 'context-pack: range past EOF is clamped' ($r.Text -match 'src/huge\.txt:300-350') $r.Text
    $r = Run $pack @('-Root', $root, 'NoSuchSymbol')
    Check 'context-pack: unresolved symbol listed and exit 1' ($r.Code -eq 1 -and $r.Text -match 'UNRESOLVED.*NoSuchSymbol') $r.Text
    $r = Run $pack @('-Root', $root, '..\outside.txt')
    Check 'context-pack: path traversal rejected' ($r.Code -eq 1 -and $r.Text -notmatch 'secret' -and $r.Text -match '(?i)outside') $r.Text
    $r = Run $pack @('-Root', $root, (Join-Path $tmp 'outside.txt'))
    Check 'context-pack: absolute path outside root rejected' ($r.Code -eq 1 -and $r.Text -match '(?i)outside') $r.Text
    $r = Run $pack @('-Root', $root, 'Alpha & echo pwned > injected.marker')
    Check 'context-pack: shell metacharacters stay data (no marker file, item UNRESOLVED)' ($r.Code -eq 1 -and $r.Text -match 'UNRESOLVED' -and -not (Test-Path -LiteralPath $marker) -and -not (Test-Path -LiteralPath (Join-Path (Get-Location) 'injected.marker'))) $r.Text
    $r = Run $pack @('-Root', $root, 'Alpha', 'Alpha', 'src/five.txt')
    Check 'context-pack: duplicate items listed once' ((@($r.Text -split "`n" | Where-Object { $_ -match 'Alpha\.cs:10-20' })).Count -eq 1) $r.Text
    $r = Run $pack @('-Root', $root)
    Check 'context-pack: no items is a usage error (exit 2)' ($r.Code -eq 2) $r.Text

    # HARDEN1: -RefScript is gone; a script named that way must never run (canary), neither from the fake layout nor from the real one
    $canary = Join-Path $tmp 'refscript-canary.marker'
    $evil = Join-Path $tmp 'evil-ref.ps1'
    [IO.File]::WriteAllText($evil, "[IO.File]::WriteAllText('$($canary.Replace("'", "''"))', 'pwned')`n'src/A/Evil.cs:1-2  class  Ns.Evil  x'", $utf8)
    $r = Run $pack @('-Root', $root, '-RefScript', $evil, 'Alpha')
    Check 'HARDEN1 context-pack: -RefScript <evil> is refused (exit 2) and evil.ps1 never runs' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $canary) -and $r.Text -notmatch 'Evil\.cs') $r.Text
    $r = Run $realPack @('-Root', $root, '-RefScript', $evil, 'Alpha')
    Check 'HARDEN1 context-pack: the real script refuses -RefScript too (canary absent)' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $canary)) $r.Text
    $r = Run $pack @('-RefScript=' + $evil, 'Alpha')
    Check 'HARDEN1 context-pack: -RefScript=<evil> form refused (canary absent)' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $canary)) $r.Text
    $r = Run $pack @('-Root', $root, '/RefScript', $evil, 'Alpha')
    Check 'HARDEN1 context-pack: /RefScript <evil> never runs evil (canary absent)' (-not (Test-Path -LiteralPath $canary)) $r.Text
    $r = Run $pack @('-Root', $root, '-RefScript', (Join-Path $tmp ('r' + [char]0xE9 + 'f-' + [char]0xFC + '.ps1')), 'Alpha')
    Check 'HARDEN1 context-pack: non-ASCII -RefScript refused (exit 2)' ($r.Code -eq 2) $r.Text
    $r = Run $pack @('-Root', $root, ('-' * 5000), 'Alpha')
    Check 'HARDEN1 context-pack: very long option-like item refused (exit 2), message is short' ($r.Code -eq 2 -and $r.Text.Length -lt 400) "len=$($r.Text.Length)"
    # production default: the resolver is the ref.ps1 beside the script (this fake one writes the canary, proving where it ran from)
    $lay = Join-Path $tmp 'fake-layout2/scripts'
    New-Item -ItemType Directory -Force -Path $lay | Out-Null
    Copy-Item -LiteralPath $realPack -Destination (Join-Path $lay 'context-pack.ps1')
    [IO.File]::WriteAllText((Join-Path $lay 'ref.ps1'), "[IO.File]::WriteAllText('$($canary.Replace("'", "''"))', 'layout')`nexit 1", $utf8)
    $r = Run (Join-Path $lay 'context-pack.ps1') @('-Root', $root, 'Alpha')
    Check 'HARDEN1 context-pack: default invocation runs the ref.ps1 beside the script (production default; unresolved fake -> exit 1)' ($r.Code -eq 1 -and (Test-Path -LiteralPath $canary) -and $r.Text -match 'UNRESOLVED') $r.Text
    Remove-Item -LiteralPath $canary -Force -ErrorAction SilentlyContinue
    $r = Run $realPack @('-Root', $root, 'src/five.txt')
    Check 'HARDEN1 context-pack: real script default invocation still resolves a path (exit 0)' ($r.Code -eq 0 -and $r.Text -match 'src/five\.txt:1-5') $r.Text

    # ---- C4: pick-reviewer ----------------------------------------------------------------------------------------
    $pick = Join-Path $scripts 'pick-reviewer.ps1'
    function Pick([string[]]$p) { $x = Run $pick $p; $x.Text = (@($x.Text -split "`n") | Where-Object { $_ -notmatch '^REVIEWER: ' }) -join "`n"; $x }   # v2 REVIEWER line: covered by pv2-agents-selftest
    $r = Pick @('src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs', 'tests/Ryzhuk.Assistant.Tests/MemoryStoreTests.cs')
    Check 'pick-reviewer: ordinary diff -> revisore-codice' ($r.Code -eq 0 -and $r.Text.Trim() -eq 'revisore-codice') $r.Text
    $r = Pick @('src/Ryzhuk.Assistant.Core/Policy/PolicyStore.cs')
    Check 'pick-reviewer: Policy path -> revisore-sicurezza' ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    $r = Pick @('src/Ryzhuk.Assistant.Core/Policy/PolicyStore.cs', 'tests/Ryzhuk.Assistant.Tests/Policy/PolicyStoreTests.cs', 'NEXT.md', 'docs/ROADMAP.json')
    Check 'pick-reviewer: security code + its tests + docs -> revisore-sicurezza' ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    $r = Pick @('src/Ryzhuk.Assistant.Core/Auth/OwnerToken.cs', 'src/Ryzhuk.Assistant.Api/Panels/GoalsPanel.cs')
    Check 'pick-reviewer: mixed security + ordinary -> both' ($r.Text.Trim() -eq 'both') $r.Text
    foreach ($seg in 'Security', 'Approvals', 'Audit', 'Sandbox', 'CommandBroker', 'Fabric', 'RyzhukOs', 'Mcp', 'Backup', 'Credentials') {
        $r = Pick @("src/Ryzhuk.Assistant.Core/$seg/X.cs")
        Check "pick-reviewer: $seg path is security" ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    }
    $r = Pick @('src\Ryzhuk.Assistant.Host\Program.cs')
    Check 'pick-reviewer: Program.cs (CLI verbs) is security, backslash paths ok' ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    $r = Pick @('Program.cs')
    Check 'pick-reviewer: single-segment path Program.cs stays security (array handling)' ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    $r = Pick @('build.ps1')
    Check 'pick-reviewer: single-segment ordinary path -> revisore-codice' ($r.Text.Trim() -eq 'revisore-codice') $r.Text
    $r = Pick @('.claude/hooks/guard-read.ps1')
    Check 'pick-reviewer: .claude/hooks is security' ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    foreach ($sp in '.claude/settings.local.json', '.claude/agents/revisore-codice.md', '.claude/rules/security.md', '.claude/skills/ryzhuk-task/SKILL.md', '.claude/skills/other/SKILL.md', '.claude/commands/x.md', '.mcp.json', 'scripts/verify.ps1', 'scripts/pick-reviewer.ps1', 'scripts/lint-brief.ps1', 'scripts/context-pack.ps1', 'AGENTS.md', 'CLAUDE.md') {
        $r = Pick @($sp)
        Check "pick-reviewer: router/policy file $sp is security (self-protection, before the *.md rule)" ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    }
    $r = Pick @('.claude/rules/csharp.md')
    Check 'pick-reviewer: every rules file is security (implementers read them; review-2 fix 3)' ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    $r = Pick @('\"src/Policy/x.cs\"')
    Check 'pick-reviewer: a quoted (git-escaped) path fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    # union of the two lists: a path only in the TXT, or only in the JSON, is still routed to security
    $ur = Join-Path $tmp 'union'
    New-Item -ItemType Directory -Force -Path (Join-Path $ur 'scripts'), (Join-Path $ur 'docs/process') | Out-Null
    Copy-Item -LiteralPath $pick -Destination (Join-Path $ur 'scripts/pick-reviewer.ps1')
    $upick = Join-Path $ur 'scripts/pick-reviewer.ps1'
    [IO.File]::WriteAllText((Join-Path $ur 'docs/process/SECURITY-PATHS.txt'), "security-dirs: OnlyTxt`nsecurity-files: only-txt.cs`nsecurity-prefixes: txtprefix/`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $ur 'docs/process/reviewer-routing.json'), '{"security-dirs":["OnlyJson"],"security-files":["only-json.cs"],"security-prefixes":["jsonprefix/"]}', $utf8)
    $r = Run $upick @('src/X/OnlyTxt/a.cs')
    Check 'pick-reviewer: union - a path only in SECURITY-PATHS.txt is security' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-sicurezza\s*$') $r.Text
    $r = Run $upick @('src/X/OnlyJson/a.cs')
    Check 'pick-reviewer: union - a path only in reviewer-routing.json is security' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-sicurezza\s*$') $r.Text
    $r = Run $upick @('docs/process/reviewer-routing.json')
    Check 'pick-reviewer: the JSON list file is in the hard-coded floor' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-sicurezza\s*$') $r.Text
    $r = Run $upick @('src/X/Plain/a.cs')
    Check 'pick-reviewer: union - an unlisted path stays ordinary' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-codice\s*$') $r.Text
    [IO.File]::WriteAllText((Join-Path $ur 'docs/process/reviewer-routing.json'), '{ not json', $utf8)
    $r = Run $upick @('src/X/Plain/a.cs')
    Check 'pick-reviewer: union - a present but invalid JSON fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    # -FromGit in a throwaway repo: NUL-split, no quotepath escaping, rename lists old AND new path
    $gr = Join-Path $tmp 'gitrepo'
    New-Item -ItemType Directory -Force -Path (Join-Path $gr 'scripts'), (Join-Path $gr 'docs/process'), (Join-Path $gr 'src/A/Policy') | Out-Null
    Copy-Item -LiteralPath $pick -Destination (Join-Path $gr 'scripts/pick-reviewer.ps1')
    Copy-Item -LiteralPath (Join-Path $repo 'docs/process/SECURITY-PATHS.txt') -Destination (Join-Path $gr 'docs/process/SECURITY-PATHS.txt')
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Policy/Gate.txt'), "gate`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Plain.cs'), "x`n", $utf8)
    $pg = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & git -C $gr init -q -b main 2>&1 | Out-Null
    & git -C $gr -c user.name=t -c user.email=t@t add -A 2>&1 | Out-Null
    & git -C $gr -c user.name=t -c user.email=t@t commit -q -m base 2>&1 | Out-Null
    & git -C $gr checkout -q -b feat 2>&1 | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $gr 'docs') | Out-Null
    & git -C $gr mv src/A/Policy/Gate.txt docs/gate-moved.md 2>&1 | Out-Null
    & git -C $gr -c user.name=t -c user.email=t@t commit -q -am rename 2>&1 | Out-Null
    $ErrorActionPreference = $pg
    $r = Run (Join-Path $gr 'scripts/pick-reviewer.ps1') @('-FromGit')
    Check 'pick-reviewer: -FromGit rename out of a security dir still routes to security (old path listed)' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-sicurezza\s*$') $r.Text
    $ErrorActionPreference = 'Continue'
    [IO.File]::WriteAllText((Join-Path $gr ("src/A/caf" + [char]0xE9 + ".cs")), "x`n", $utf8)
    & git -C $gr add -A 2>&1 | Out-Null
    & git -C $gr -c user.name=t -c user.email=t@t commit -q -m accent 2>&1 | Out-Null
    $ErrorActionPreference = $pg
    $pg = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & git -C $gr branch accent-base HEAD~1 2>&1 | Out-Null
    $ErrorActionPreference = $pg
    $r = Run (Join-Path $gr 'scripts/pick-reviewer.ps1') @('-FromGit', '-Base', 'accent-base')
    Check 'pick-reviewer: -FromGit non-ASCII file name is not quote-escaped (core.quotepath=off)' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-codice\s*$') $r.Text
    # trust root: the lists come from Base (git show), a branch cannot weaken its own router; run from the main checkout with -Repo
    function G { $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'; & git -C $gr -c user.name=t -c user.email=t@t @args 2>&1 | Out-Null; $ErrorActionPreference = $p }
    $sk = Join-Path $gr 'docs/process/SECURITY-PATHS.txt'
    $weakList = { [IO.File]::WriteAllText($sk, ((Get-Content -LiteralPath $sk -Raw -Encoding UTF8) -replace '(?m)^(security-dirs:).*$', '$1 Nothing'), $utf8) }
    G checkout -q main; G checkout -q -b weak-wc
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Policy/Gate.txt'), "only policy`n", $utf8)
    G commit -q -am policy-only
    & $weakList   # uncommitted: the reviewed working copy lists nothing
    $r = Run $pick @('-Repo', $gr, '-FromGit')
    Check 'pick-reviewer: weakened working-copy SECURITY-PATHS.txt is ignored, Base lists route Policy to security' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-sicurezza\s*$') $r.Text
    G checkout -q -- .
    G checkout -q main; G checkout -q -b weak-commit
    & $weakList
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Policy/Gate.txt'), "weakened`n", $utf8)
    G commit -q -am weaken
    $r = Run $pick @('-Repo', $gr, '-FromGit')
    Check 'pick-reviewer: branch that deletes its own security-dirs entry still yields security/both' ($r.Code -eq 0 -and $r.Text -match '(?m)^(revisore-sicurezza|both)\s*$') $r.Text
    G checkout -q main; G checkout -q -b weak-del
    Remove-Item -LiteralPath $sk -Force
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Plain.cs'), "y`n", $utf8)
    G commit -q -am delskill
    $r = Run $pick @('-Repo', $gr, '-FromGit')
    Check 'pick-reviewer: branch that deletes SECURITY-PATHS.txt plus an ordinary file -> both' ($r.Code -eq 0 -and $r.Text -match '(?m)^both\s*$') $r.Text
    G checkout -q main; G checkout -q -b weak-pick
    [IO.File]::AppendAllText((Join-Path $gr 'scripts/pick-reviewer.ps1'), "`n# weaker router`n", $utf8)
    G commit -q -am editpick
    $r = Run $pick @('-Repo', $gr, '-FromGit')
    Check 'pick-reviewer: branch that edits scripts/pick-reviewer.ps1 -> revisore-sicurezza' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-sicurezza\s*$') $r.Text
    $r = Run $pick @('-Repo', $gr, '-FromGit', '-Base', 'no-such-ref')
    Check 'pick-reviewer: unreadable Base skill fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    # Base spoofing: only refs/heads/<Base> counts (resolved once to a SHA); tags, refs/replace and option-like names are inert
    G checkout -q main; G checkout -q -b weak-tag-src
    & $weakList
    G commit -q -am weak-skill-commit
    G tag main        # tag named like the base, pointing at a commit with a weakened SKILL.md
    G checkout -q main; G checkout -q -b spoof-tag
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Policy/Gate.txt'), "spoof`n", $utf8)
    G commit -q -am policy-spoof
    $r = Run $pick @('-Repo', $gr, '-FromGit')
    Check 'pick-reviewer: a tag named like Base cannot replace refs/heads/Base (security/both)' ($r.Code -eq 0 -and $r.Text -match '(?m)^(revisore-sicurezza|both)\s*$') $r.Text
    G tag -d main
    G checkout -q main; G checkout -q -b spoof-replace
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Policy/Gate.txt'), "spoof2`n", $utf8)
    G commit -q -am policy-spoof2
    $pgr = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $strongBlob = ((& git -C $gr rev-parse 'main:docs/process/SECURITY-PATHS.txt') -join '').Trim()
    $weakFile = Join-Path $tmp 'weak-skill.md'
    [IO.File]::WriteAllText($weakFile, "security-dirs: Nothing`nsecurity-files: Nothing.cs`nsecurity-prefixes: nothing/`n", $utf8)
    $weakBlob = ((& git -C $gr hash-object -w $weakFile) -join '').Trim()
    & git -C $gr replace $strongBlob $weakBlob 2>&1 | Out-Null
    $ErrorActionPreference = $pgr
    $r = Run $pick @('-Repo', $gr, '-FromGit')
    Check 'pick-reviewer: git replace of the Base list blob is ignored (security/both)' ($r.Code -eq 0 -and $r.Text -match '(?m)^(revisore-sicurezza|both)\s*$') $r.Text
    G replace -d $strongBlob
    $r = Run $pick @('-Repo', $gr, '-FromGit', '-Base', '--upload-pack=x')
    Check 'pick-reviewer: Base starting with - fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    $r = Run $pick @('-Repo', $gr, '-FromGit', '-Base', 'main^{commit}')
    Check 'pick-reviewer: Base with revision syntax fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    $r = Run $pick @('-Repo', $gr, '-FromGit', '-Base', 'HEAD')
    Check 'pick-reviewer: Base that is not a branch name (HEAD) fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    # migration fallback: a Base that predates SECURITY-PATHS.txt still routes through the three lines of its skill file; a Base with neither fails closed
    G checkout -q main; G checkout -q -b mig-base
    G rm -q docs/process/SECURITY-PATHS.txt
    New-Item -ItemType Directory -Force -Path (Join-Path $gr '.claude/skills/ryzhuk-task') | Out-Null
    [IO.File]::WriteAllText((Join-Path $gr '.claude/skills/ryzhuk-task/SKILL.md'), "- ``security-dirs``: Policy`n- ``security-files``: Program.cs`n- ``security-prefixes``: .claude/hooks`n", $utf8)
    G add -A; G commit -q -am legacy-base; G branch -f legacy-main HEAD
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Policy/Gate.txt'), "mig`n", $utf8)
    G commit -q -am mig-change
    $r = Run $pick @('-Repo', $gr, '-FromGit', '-Base', 'legacy-main')
    Check 'pick-reviewer: Base without SECURITY-PATHS.txt falls back to the skill lists (security)' ($r.Code -eq 0 -and $r.Text -match '(?m)^revisore-sicurezza\s*$') $r.Text
    G rm -q .claude/skills/ryzhuk-task/SKILL.md; G commit -q -am nolists; G branch -f nolist-main HEAD
    [IO.File]::WriteAllText((Join-Path $gr 'src/A/Plain.cs'), "z`n", $utf8)
    G commit -q -am after
    $r = Run $pick @('-Repo', $gr, '-FromGit', '-Base', 'nolist-main')
    Check 'pick-reviewer: Base with neither list file nor skill lists fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    $floorSkill = Brief 'skill-minimal.md' "- security-dirs: Policy`n- security-files: Program.cs`n- security-prefixes: .claude/hooks`n"
    foreach ($fp in 'scripts/pick-reviewer.ps1', '.claude/skills/ryzhuk-task/SKILL.md', 'docs/process/SECURITY-PATHS.txt') {
        $r = Pick @('-SkillPath', $floorSkill, $fp)
        Check "pick-reviewer: hard-coded floor makes $fp security even when the lists omit it" ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    }
    $r = Pick @('-SkillPath', $floorSkill, 'src/A/B.cs', 'scripts/pick-reviewer.ps1')
    Check 'pick-reviewer: floor file + ordinary file -> both' ($r.Text.Trim() -eq 'both') $r.Text
    # PROC-AUDIT-FIX Q1/Q2/X4: the shared list covers workflows, gate/setup scripts, process policy and the gate-high source dirs
    foreach ($sp in '.github/workflows/ci.yml', '.github/rulesets/x.json', 'scripts/close-task.ps1', 'scripts/remote-gate.ps1', 'scripts/gate-tier.ps1', 'scripts/github-setup.ps1', 'scripts/cloud-merge.ps1', 'scripts/sync-git.ps1', 'scripts/scan-range-guard.ps1', 'docs/process/PROCESSO.md', 'docs/process/SECURITY-PATHS.txt', 'docs/process/PERMISSIONS-PROPOSED.md', 'src/Ryzhuk.Assistant.Core/Budget/B.cs', 'src/Ryzhuk.Assistant.Core/Executors/E.cs', 'src/Ryzhuk.Assistant.Core/Missions/M.cs', 'src/Ryzhuk.Assistant.Core/Capabilities/C.cs') {
        $r = Pick @($sp)
        Check "pick-reviewer: shared list covers $sp" ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    }
    # PROC-AUDIT-FIX review round: bot/tool scripts and the remaining security dir tokens are routed to the security reviewer
    foreach ($sp in 'scripts/review-pack.ps1', 'scripts/review-dispatch.ps1', 'scripts/stop-assistant.ps1', 'scripts/ram-guard/Protect.ps1', 'scripts/ram-guard/catalog.json', 'scripts/tools-mirror/pulitore_finestre.py') {
        $r = Pick @($sp)
        Check "pick-reviewer: tool path $sp is security" ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    }
    foreach ($d in 'Egress', 'Grants', 'Quarantine', 'Safety', 'Infrastructure', 'Nodes', 'Endpoints', 'Worktree', 'Broker') {
        $r = Pick @("src/Ryzhuk.Assistant.Core/$d/X.cs")
        Check "pick-reviewer: dir token $d is security" ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    }
    $r = Pick @('scripts/tools-mirror/test_pulitore_finestre.py', 'scripts/review-packx.ps1')
    Check 'pick-reviewer: look-alikes (sibling test file, review-packx.ps1) are not security' ($r.Text.Trim() -eq 'revisore-codice') $r.Text
    $r = Pick @('.github\Workflows\X.YML', 'src/Ryzhuk.Assistant.Core/Memory/M.cs')
    Check 'pick-reviewer: backslash and case variants of .github/ still security (both with ordinary code)' ($r.Text.Trim() -eq 'both') $r.Text
    $r = Pick @('.githubx/ci.yml')
    Check 'pick-reviewer: look-alike prefix .githubx/ is not security' ($r.Text.Trim() -eq 'revisore-codice') $r.Text
    $r = Pick @('src/Ryzhuk.Assistant.Core/Policyx/Y.cs')
    Check 'pick-reviewer: look-alike segment (Policyx) is not security' ($r.Text.Trim() -eq 'revisore-codice') $r.Text
    $r = Pick @('src/Ryzhuk.Assistant.Core/Memory/../Policy/Z.cs')
    Check 'pick-reviewer: ../ segments cannot hide a security path' ($r.Text.Trim() -eq 'revisore-sicurezza') $r.Text
    $r = Pick @('NEXT.md', 'docs/AI-HANDOFF.md')
    Check 'pick-reviewer: docs-only diff -> revisore-codice' ($r.Text.Trim() -eq 'revisore-codice') $r.Text
    $r = Pick @()
    Check 'pick-reviewer: no paths is a usage error (exit 2)' ($r.Code -eq 2) $r.Text
    $r = Run $pick @('-ListPath', (Join-Path $tmp 'missing-skill.md'), 'src/a/b.cs')
    Check 'pick-reviewer: unreadable security list fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    $noList = Brief 'skill-nolist.md' "# skill without a machine-readable list`n"
    $r = Run $pick @('-SkillPath', $noList, 'src/a/b.cs')
    Check 'pick-reviewer: skill without security-paths line fails closed (exit 2)' ($r.Code -eq 2) $r.Text
    $r = Run $pick @('-DiffLines', '2500', 'src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs')
    Check 'pick-reviewer: large diff asks for the final opus review (F5)' ($r.Text -match '(?m)^revisore-codice\s*$' -and $r.Text -match 'final-review: opus') $r.Text
    $r = Run $pick @('-DiffLines', '120', 'src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs')
    Check 'pick-reviewer: small ordinary diff has no final opus review' ($r.Text -match 'final-review: none') $r.Text
    $r = Run $pick @('-DiffLines', '120', 'src/Ryzhuk.Assistant.Core/Policy/PolicyStore.cs')
    Check 'pick-reviewer: security diff always gets the final opus review' ($r.Text -match 'final-review: opus') $r.Text

    # ---- D1/C1/D4: word budgets and structure -----------------------------------------------------------------------
    $impl = Join-Path $repo '.claude/agents/implementatore-dotnet.md'
    $skill = Join-Path $repo '.claude/skills/ryzhuk-task/SKILL.md'
    $n = WordCount $impl;  Check "words: implementatore-dotnet core <= 350 ($n)" ($n -le 350)
    $n = WordCount $skill; Check "words: ryzhuk-task skill core <= 400 ($n)" ($n -le 400)
    $proto = Join-Path $env:USERPROFILE '.claude/tools/sessions/PROTOCOL-v2.md'
    if (Test-Path -LiteralPath $proto) { $n = WordCount $proto; Check "words: PROTOCOL-v2 core <= 300 ($n)" ($n -le 300) }
    foreach ($rule in 'endpoint', 'sqlite-store', 'panel-js', 'powershell-script', 'security') {
        Check "rules: .claude/rules/$rule.md exists" (Test-Path -LiteralPath (Join-Path $repo ".claude/rules/$rule.md"))
    }
    foreach ($agent in 'implementatore-dotnet', 'implementatore-pannello-script') {   # process v2: scrittore-test merged into implementatore-dotnet, panel + script into one
        Check "agents: $agent.md exists" (Test-Path -LiteralPath (Join-Path $repo ".claude/agents/$agent.md"))
    }
    foreach ($a in Get-ChildItem -LiteralPath (Join-Path $repo '.claude/agents') -Filter '*.md') {
        $t = Get-Content -LiteralPath $a.FullName -Raw
        if ($a.Name -in 'sincronizzatore-doc.md', 'esploratore.md') { continue }
        Check "report contract: $($a.Name) caps the report at 15 lines" ($t -match '(?i)15 lines')
    }
    foreach ($tpl in 'feature', 'bugfix', 'script', 'panel-ui', 'red-tests') {
        Check "briefs: docs/process/briefs/$tpl.md exists" (Test-Path -LiteralPath (Join-Path $repo "docs/process/briefs/$tpl.md"))
    }
    Check 'docs: RECURRING-FINDINGS.md exists' (Test-Path -LiteralPath (Join-Path $repo 'docs/process/RECURRING-FINDINGS.md'))
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails) { Write-Output "FAILED: $script:fails"; exit 1 }
Write-Output 'ALL PASS'
