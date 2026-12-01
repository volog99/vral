<#
.SYNOPSIS
  Self-test of scripts/check-instruction-drift.ps1 (AUTO2). Works only on throwaway repos under %TEMP%.
  Prints PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'check-instruction-drift.ps1'
$realRepo = Split-Path $PSScriptRoot -Parent
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-drift-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$cyr = -join ([char[]](0x434, 0x43E, 0x43A, 0x443, 0x43C, 0x435, 0x43D, 0x442))   # non-ASCII word, built from code points

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File $script @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
function W([string]$path, [string]$text, [bool]$bom = $false) {
    $d = Split-Path $path -Parent
    if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    $b = $utf8.GetBytes($text)
    if ($bom) { $b = [byte[]]@(0xEF, 0xBB, 0xBF) + $b }
    [IO.File]::WriteAllBytes($path, $b)
}
$table = @'
| Agent | Model | Use for |
|---|---|---|
| `alpha` | sonnet | does a |
| `beta` | haiku | does b |
'@
function NewRepo([string]$name, [string]$claudeExtra = '', [string]$agentsExtra = '', [string]$tbl = $table) {
    $r = Join-Path $tmp $name
    W (Join-Path $r 'CLAUDE.md') ("# C`n`nRules in ``AGENTS.md`` and ``scripts/tool.ps1``; dirs ``src/``.`n$claudeExtra`n$tbl`n")
    W (Join-Path $r 'AGENTS.md') ("# A`n`nSee ``NEXT.md``.`n$agentsExtra`n")
    W (Join-Path $r 'NEXT.md') 'x'
    W (Join-Path $r 'scripts\tool.ps1') '# x'
    W (Join-Path $r 'src\keep.txt') 'x'
    W (Join-Path $r '.claude\agents\alpha.md') 'x'
    W (Join-Path $r '.claude\agents\beta.md') 'x'
    return $r
}

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null

    # ---- clean repo -------------------------------------------------------------------------------------------------
    $clean = NewRepo 'clean'
    $r = Run @('-Root', $clean)
    Check 'clean repo: DRIFT OK, exit 0' ($r.Code -eq 0 -and $r.Text -eq 'DRIFT OK') "$($r.Code) $($r.Text)"

    # ---- seeded drift: every class of problem -----------------------------------------------------------------------
    $seed = NewRepo 'seed' -claudeExtra 'See ``docs/ghost.md`` and prose scripts/nope.ps1 here.' -agentsExtra 'Run ``scripts/gone.ps1`` and ``missing/dir/``.' -tbl ($table + "`n| ``gamma`` | opus | no file |`n")
    W (Join-Path $seed '.claude\agents\delta.md') 'x'
    $r = Run @('-Root', $seed)
    Check 'seeded: exit 1 and DRIFT FAIL 6' ($r.Code -eq 1 -and $r.Text -match 'DRIFT FAIL 6$') "$($r.Code) $($r.Text)"
    Check 'seeded: CLAUDE.md missing path reported' ($r.Text -match "CLAUDE\.md: path 'docs/ghost\.md' missing")
    Check 'seeded: AGENTS.md missing script reported' ($r.Text -match "AGENTS\.md: path 'scripts/gone\.ps1' missing")
    Check 'seeded: AGENTS.md missing dir reported' ($r.Text -match "AGENTS\.md: path 'missing/dir/' missing")
    Check 'seeded: prose script in CLAUDE.md reported (c)' ($r.Text -match "CLAUDE\.md: path 'scripts/nope\.ps1' missing")
    Check 'seeded: table agent without file reported (b)' ($r.Text -match "table agent 'gamma' has no \.claude/agents/gamma\.md")
    Check 'seeded: agent file not in table reported (b)' ($r.Text -match "delta\.md is not in the CLAUDE\.md delegation table")

    # ---- things that must be ignored --------------------------------------------------------------------------------
    $ign = NewRepo 'ignored' -claudeExtra ('Skip ``https://example.com/a/b.md`` ``docs/*.md`` ``<git-common-dir>/x.json`` ``%LOCALAPPDATA%\x\y.json`` ' +
        '``C:\work\none\a.md`` ``/assistant`` ``-Stage build`` ``dotnet build/test`` ``07_SPEC_FILE.md`` ``bin/`` ``rfcs/RFC-008' + [char]0x2026 + '`` ``plain`` ``result``')
    $r = Run @('-Root', $ign)
    Check 'ignored: URLs/globs/placeholders/absolute/flags/words are skipped' ($r.Code -eq 0 -and $r.Text -eq 'DRIFT OK') "$($r.Code) $($r.Text)"

    # ---- hostile 1: malformed (no delegation table) -----------------------------------------------------------------
    $mal = NewRepo 'malformed' -tbl 'no table here'
    $r = Run @('-Root', $mal)
    Check 'hostile malformed: missing table fails closed (exit 1)' ($r.Code -eq 1 -and $r.Text -match 'delegation table .* not found') "$($r.Code) $($r.Text)"

    # ---- hostile 2: oversize ----------------------------------------------------------------------------------------
    $big = NewRepo 'oversize'
    W (Join-Path $big 'AGENTS.md') ('a' * (1MB + 10))
    $r = Run @('-Root', $big)
    Check 'hostile oversize: file over 1 MB -> exit 2' ($r.Code -eq 2 -and $r.Text -match 'larger than') "$($r.Code) $($r.Text)"

    # ---- hostile 3: wrong / missing argument ------------------------------------------------------------------------
    $r = Run @('-Root', (Join-Path $tmp 'does-not-exist'))
    Check 'hostile wrong argument: nonexistent root -> exit 2' ($r.Code -eq 2 -and $r.Text -match 'root not found') "$($r.Code) $($r.Text)"
    $empty = Join-Path $tmp 'empty'; New-Item -ItemType Directory -Force -Path $empty | Out-Null
    $r = Run @('-Root', $empty)
    Check 'hostile missing input: root without CLAUDE.md -> exit 2' ($r.Code -eq 2 -and $r.Text -match 'CLAUDE\.md not found') "$($r.Code) $($r.Text)"

    # ---- hostile 4: duplicate ---------------------------------------------------------------------------------------
    $dupR = NewRepo 'duplicate' -tbl ($table + "`n| ``alpha`` | sonnet | again |`n")
    $r = Run @('-Root', $dupR)
    Check 'hostile duplicate: agent listed twice -> exit 1' ($r.Code -eq 1 -and $r.Text -match "agent 'alpha' listed twice") "$($r.Code) $($r.Text)"

    # ---- hostile 5: path / encoding abuse ---------------------------------------------------------------------------
    $abuse = NewRepo 'abuse' -claudeExtra 'Bad ``..\..\..\windows\win.ini`` and ``../outside.md`` and ``a/b:c?.md``.'
    $r = Run @('-Root', $abuse)
    Check 'hostile path abuse: traversal outside root is reported' ($r.Code -eq 1 -and $r.Text -match "escapes repo root") "$($r.Code) $($r.Text)"
    $nul = NewRepo 'nulbyte'
    [IO.File]::WriteAllBytes((Join-Path $nul 'CLAUDE.md'), [byte[]](0x23, 0x20, 0x00, 0x41))
    $r = Run @('-Root', $nul)
    Check 'hostile encoding: NUL byte -> exit 2' ($r.Code -eq 2 -and $r.Text -match 'NUL') "$($r.Code) $($r.Text)"
    $bad = NewRepo 'badutf8'
    [IO.File]::WriteAllBytes((Join-Path $bad 'AGENTS.md'), [byte[]](0x41, 0xC3, 0x28, 0x42))
    $r = Run @('-Root', $bad)
    Check 'hostile encoding: invalid UTF-8 -> exit 2' ($r.Code -eq 2 -and $r.Text -match 'UTF-8') "$($r.Code) $($r.Text)"

    # ---- BOM + CRLF -------------------------------------------------------------------------------------------------
    $bom = NewRepo 'bomcrlf'
    $c = [IO.File]::ReadAllText((Join-Path $bom 'CLAUDE.md'), $utf8) -replace "`n", "`r`n"
    W (Join-Path $bom 'CLAUDE.md') $c $true
    $a = [IO.File]::ReadAllText((Join-Path $bom 'AGENTS.md'), $utf8) -replace "`n", "`r`n"
    W (Join-Path $bom 'AGENTS.md') $a $true
    $r = Run @('-Root', $bom)
    Check 'BOM + CRLF: parsed like LF (table and paths), DRIFT OK' ($r.Code -eq 0 -and $r.Text -eq 'DRIFT OK') "$($r.Code) $($r.Text)"

    # ---- non-ASCII root and referenced file -------------------------------------------------------------------------
    $uni = NewRepo ("uni-$cyr") -claudeExtra ("Doc ``docs/$cyr.md`` ghost ``docs/$cyr-ghost.md``.")
    W (Join-Path $uni "docs\$cyr.md") 'x'
    $r = Run @('-Root', $uni)
    Check 'non-ASCII root+path: existing file passes, missing one reported' ($r.Code -eq 1 -and $r.Text -match 'ghost' -and $r.Text -notmatch "docs/$cyr\.md'" -and $r.Text -match 'DRIFT FAIL 1$') "$($r.Code) $($r.Text)"

    # ---- very long input --------------------------------------------------------------------------------------------
    $long = NewRepo 'long' -claudeExtra (('word ' * 40000) + ' ``' + ('x/' * 5000) + 'z.md`` end')
    $r = Run @('-Root', $long)
    Check 'very long input: finishes, long missing path reported (exit 1)' ($r.Code -eq 1 -and $r.Text -match 'DRIFT FAIL 1$') "$($r.Code) $($r.Text.Length)"

    # ---- production default invocation (no arguments, real repo, read-only) ----------------------------------------
    $r = Run @()
    $lastLine = ($r.Text -split "`n")[-1]
    Check 'production default: no arguments runs on real repo and ends with DRIFT OK|FAIL n' (($r.Code -eq 0 -and $lastLine -eq 'DRIFT OK') -or ($r.Code -eq 1 -and $lastLine -match '^DRIFT FAIL \d+$')) "$($r.Code) $lastLine"
    Write-Output "info: real repo -> $lastLine ($realRepo)"
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "SELFTEST FAIL $($script:fails)"; exit 1 }
Write-Output 'SELFTEST OK'
exit 0
