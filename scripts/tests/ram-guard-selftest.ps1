<#
.SYNOPSIS
  Self-test of RAM Guard (scripts/ram-guard.ps1 and scripts/ram-guard/*.ps1).
  Works only on throwaway directories under %TEMP% (RYZHUK_RAMGUARD_DATA always points there); it never touches the
  real data dir and never touches real user processes. Prints PASS/FAIL per case, "SELFTEST PASS" / "SELFTEST FAIL",
  exit 1 on any FAIL.

  HOW TO ADD A SECTION (later tasks append here, nothing else changes):
    1. Write `function Invoke-SectionNN-Name { ... }` using Check / New-CaseDir / Use-DataDir below.
    2. Add its name to the $Sections list at the bottom.
  Each section runs inside its own try/catch: an exception counts as one FAIL and the run goes on.

  Sections: 01 config, 02 deny list vs kill_list, 03 protections, 04 cycle (hysteresis, modes, remeasure),
            05 classification + selection + catalog, 07 Stop-Victim (identity, real kill of a fake child),
            08 limits (cooldown, hourly cap, state.json, hostile deps), 09 system facts (a real fake child + synthetic
            snapshots), 10 events (no cmdline/env/title), 11 degraded signal (fail closed but observable),
            13 CLI (scripts/ram-guard.ps1: arm marker, off/emergency flags, status, install, hostile inputs),
            16 shipped template ram-guard.recommended.json (valid input, reaches level A, window/age guard, protect wins,
               hostile variants, default dryrun run),
            17 kill_list cmdline_contains + session_idle (idle Claude transcript in an injected temp profile, command lines
               never logged, config hostile pass, duplicate JSON keys),
            18 PROCGUARD1-fix1: idle = newest write of the session + subagent files, live children / gate ancestry, narrow entries vs
               Listening (allow_listening), fragment sanity (short fragment, fragment in the image path), no fact in events.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$moduleDir = Join-Path $scripts 'ram-guard'
$script:Root = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-ramguard-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:Fails = 0
$script:Passes = 0
$script:CaseNo = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$savedDataEnv = $env:RYZHUK_RAMGUARD_DATA

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { $script:Passes++ } else { $script:Fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function New-CaseDir([string]$suffix = '') {
    $script:CaseNo++
    $d = Join-Path $script:Root ("c{0}{1}" -f $script:CaseNo, $suffix)
    New-Item -ItemType Directory -Force -Path $d | Out-Null
    $d
}
# Point the module at a throwaway data dir (the only way the module learns where to write).
function Use-DataDir([string]$dir) { $env:RYZHUK_RAMGUARD_DATA = $dir }
function Write-Text([string]$path, [string]$text) { [IO.File]::WriteAllBytes($path, $utf8.GetBytes($text)) }
function Write-Config([string]$dir, [string]$json) {
    $p = Join-Path $dir 'ram-guard.json'
    Write-Text $p $json
    $p
}
# Returns @{ Ok; Config; Type; Message } without ever throwing.
function Try-ReadConfig([string]$path) {
    try { [pscustomobject]@{ Ok = $true; Config = (Read-RamGuardConfig $path); Type = ''; Message = '' } }
    catch { [pscustomobject]@{ Ok = $false; Config = $null; Type = $_.Exception.GetType().Name; Message = $_.Exception.Message } }
}
function Read-Events([string]$dir) {
    $f = Join-Path $dir 'events.jsonl'
    if (-not (Test-Path -LiteralPath $f)) { return @() }
    @([IO.File]::ReadAllLines($f, $utf8) | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}

# ---- load the modules (a missing file is a FAIL line, not a crash: red-first) --------------------------------------------
foreach ($m in 'DenyList.ps1', 'Events.ps1', 'Config.ps1', 'Protect.ps1', 'Classify.ps1', 'Facts.ps1', 'Cycle.ps1', 'Cli.ps1') {
    $mp = Join-Path $moduleDir $m
    $loaded = $false
    try { . $mp; $loaded = $true } catch { $loaded = $false }
    Check ("module loads: $m") $loaded
}

# ---- Section 01: config ------------------------------------------------------------------------------------------
function Invoke-Section01-Config {
    $d = New-CaseDir; Use-DataDir $d

    # Production default: no env override resolves under LOCALAPPDATA (path only, nothing is created or read).
    $keep = $env:RYZHUK_RAMGUARD_DATA
    $env:RYZHUK_RAMGUARD_DATA = $null
    $def = Get-RamGuardDataDir
    $env:RYZHUK_RAMGUARD_DATA = $keep
    Check '01 default data dir is %LOCALAPPDATA%\RyzhukRamGuard' ($def -eq (Join-Path $env:LOCALAPPDATA 'RyzhukRamGuard'))
    Check '01 env override wins' ((Get-RamGuardDataDir) -eq $d)
    Use-DataDir 'relative\dir'
    $rel = $false; try { Get-RamGuardDataDir | Out-Null } catch { $rel = $true }
    Check '01 relative env override rejected' $rel
    foreach ($bad in '\tmpx', '/tmpx', 'C:tmpx', 'C:', 'tmpx\C:\y') {
        Use-DataDir $bad
        $rej = $false; try { Get-RamGuardDataDir | Out-Null } catch { $rej = $true }
        Check ("01 non drive-letter/UNC env override rejected: [{0}]" -f $bad) $rej
    }
    Use-DataDir '\\server\share\rg'
    $unc = $false; try { $unc = ((Get-RamGuardDataDir) -like '\\server\share*') } catch { $unc = $false }
    Check '01 UNC env override accepted (path only, nothing touched)' $unc
    Use-DataDir $d

    # Missing file = defaults (dryrun, nothing configured, nothing to act on).
    $r = Try-ReadConfig (Join-Path $d 'absent.json')
    Check '01 missing file gives defaults' ($r.Ok -and $r.Config.mode -eq 'dryrun')
    if ($r.Ok) {
        $c = $r.Config
        Check '01 default mode is dryrun' ($c.mode -eq 'dryrun')
        Check '01 default thresholds 85/75/3/10/3/6/10' ($c.thresholds.high -eq 85 -and $c.thresholds.low -eq 75 -and $c.thresholds.consecutive_readings -eq 3 -and $c.thresholds.cycle_seconds -eq 10 -and $c.thresholds.kill_wait_seconds -eq 3 -and $c.thresholds.max_kills_per_hour -eq 6 -and $c.thresholds.cooldown_minutes -eq 10)
        Check '01 default heuristic off, min 300 MB' ($c.heuristic_enabled -eq $false -and $c.heuristic_min_mb -eq 300)
        Check '01 default lists empty' (@($c.kill_list).Count -eq 0 -and @($c.protect).Count -eq 0)
    }
    # Empty path argument resolves to <data dir>\ram-guard.json (here: absent, so defaults).
    $r = Try-ReadConfig ''
    Check '01 empty path uses data dir default' ($r.Ok -and $r.Config.mode -eq 'dryrun')

    # Full valid config.
    $json = '{"mode":"observe","thresholds":{"high":90,"low":70,"consecutive_readings":5,"cycle_seconds":20,"kill_wait_seconds":4,"max_kills_per_hour":2,"cooldown_minutes":30},"kill_list":[{"name":"testhost","min_age_min":5,"condition":"orphan"},{"name":"MSBuild.exe","condition":"no_window"}],"protect":["Code","  Chrome.exe "],"heuristic_enabled":true,"heuristic_min_mb":500}'
    $r = Try-ReadConfig (Write-Config (New-CaseDir) $json)
    Check '01 full valid config accepted' $r.Ok $r.Message
    if ($r.Ok) {
        $c = $r.Config
        Check '01 full config values' ($c.mode -eq 'observe' -and $c.thresholds.high -eq 90 -and $c.thresholds.low -eq 70 -and $c.heuristic_enabled -eq $true -and $c.heuristic_min_mb -eq 500)
        Check '01 kill_list normalised (.exe stripped, defaults filled)' (@($c.kill_list).Count -eq 2 -and $c.kill_list[0].name -eq 'testhost' -and $c.kill_list[0].min_age_min -eq 5 -and $c.kill_list[1].name -eq 'MSBuild' -and $c.kill_list[1].min_age_min -eq 0)
        Check '01 protect normalised' (@($c.protect).Count -eq 2 -and $c.protect[1] -eq 'Chrome')
    }
    # Partial config merges per key.
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"high":80}}')
    Check '01 partial thresholds merge with defaults' ($r.Ok -and $r.Config.thresholds.high -eq 80 -and $r.Config.thresholds.low -eq 75 -and $r.Config.mode -eq 'dryrun') $r.Message

    # Incoherent thresholds.
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"high":80,"low":80}}')
    Check '01 low == high rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"high":70,"low":90}}')
    Check '01 low > high rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError' -and $r.Message -match 'soglia')
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"low":90}}')
    Check '01 low above default high rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"high":101}}')
    Check '01 high > 100 rejected' (-not $r.Ok)
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"low":0,"high":50}}')
    Check '01 low = 0 rejected' (-not $r.Ok)
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"cycle_seconds":0}}')
    Check '01 cycle_seconds = 0 rejected' (-not $r.Ok)
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"thresholds":{"max_kills_per_hour":-1}}')
    Check '01 negative max_kills_per_hour rejected' (-not $r.Ok)

    # Malformed / wrong-shape input (hostile pass 1).
    foreach ($bad in @('{"mode":', '{', 'not json', '', '   ', '[]', '"dryrun"', 'null', '123', '{"mode":"dryrun",}', '[{"mode":"dryrun"}]')) {
        $r = Try-ReadConfig (Write-Config (New-CaseDir) $bad)
        Check ("01 malformed rejected: [{0}]" -f $bad) (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError') ("type=" + $r.Type + " " + $r.Message)
    }
    # Wrong types and unknown keys fail closed.
    foreach ($bad in @(
            '{"mode":"turbo"}', '{"mode":1}', '{"mode":"ACTIVE "}',
            '{"thresholds":{"high":"85"}}', '{"thresholds":{"high":true}}', '{"thresholds":[85,75]}', '{"thresholds":{"hgh":85}}',
            '{"heuristic_enabled":"yes"}', '{"heuristic_enabled":1}', '{"heuristic_min_mb":"300"}', '{"heuristic_min_mb":0}',
            '{"Mode":"observe"}', '{"extra":1}',
            '{"kill_list":{"name":"x"}}', '{"kill_list":null}', '{"kill_list":["x"]}', '{"kill_list":[{"nme":"x"}]}', '{"kill_list":[{"name":""}]}',
            '{"kill_list":[{"name":5}]}', '{"kill_list":[{"name":"x","condition":"always"}]}', '{"kill_list":[{"name":"x","min_age_min":-1}]}',
            '{"kill_list":[{"name":"x","min_age_min":"5"}]}',
            '{"protect":"Code"}', '{"protect":[1]}', '{"protect":[""]}')) {
        $r = Try-ReadConfig (Write-Config (New-CaseDir) $bad)
        Check ("01 wrong shape rejected: {0}" -f $bad) (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError') ("type=" + $r.Type + " " + $r.Message)
    }
    # Wildcards and path abuse in entries.
    foreach ($bad in @(
            '{"kill_list":[{"name":"node*"}]}', '{"kill_list":[{"name":"no?e"}]}', '{"kill_list":[{"name":"[a-z]ode"}]}', '{"kill_list":[{"name":"a\\b"}]}', '{"kill_list":[{"name":"a/b"}]}',
            '{"kill_list":[{"name":"x","path":"relative\\x.exe"}]}', '{"kill_list":[{"name":"x","path":"C:\\a\\..\\b\\x.exe"}]}', '{"kill_list":[{"name":"x","path":"C:\\a\\*.exe"}]}',
            '{"kill_list":[{"name":"x","path":"C:\\a\\x\u0000.exe"}]}', '{"kill_list":[{"name":"a\u0000b"}]}', '{"protect":["no*"]}')) {
        $r = Try-ReadConfig (Write-Config (New-CaseDir) $bad)
        Check ("01 wildcard/path abuse rejected: {0}" -f $bad) (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError') ("type=" + $r.Type + " " + $r.Message)
    }
    # Duplicate entries.
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"kill_list":[{"name":"testhost"},{"name":"TESTHOST.exe"}]}')
    Check '01 duplicate kill_list entry rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $r = Try-ReadConfig (Write-Config (New-CaseDir) '{"kill_list":[{"name":"testhost","path":"C:\\a\\testhost.exe"},{"name":"testhost","path":"C:\\b\\testhost.exe"}]}')
    Check '01 same name with different paths accepted' ($r.Ok) $r.Message

    # Encoding abuse: NUL, invalid UTF-8, UTF-16, BOM, CRLF.
    $nd = New-CaseDir
    $p = Join-Path $nd 'ram-guard.json'; [IO.File]::WriteAllBytes($p, [byte[]](123, 0, 125))
    $r = Try-ReadConfig $p; Check '01 NUL byte rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $nd = New-CaseDir; $p = Join-Path $nd 'ram-guard.json'; [IO.File]::WriteAllBytes($p, [byte[]](123, 34, 109, 111, 100, 101, 34, 58, 34, 0xC3, 0x28, 34, 125))
    $r = Try-ReadConfig $p; Check '01 invalid UTF-8 rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $nd = New-CaseDir; $p = Join-Path $nd 'ram-guard.json'; [IO.File]::WriteAllBytes($p, ([Text.Encoding]::Unicode.GetPreamble() + [Text.Encoding]::Unicode.GetBytes('{"mode":"observe"}')))
    $r = Try-ReadConfig $p; Check '01 UTF-16 file rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $nd = New-CaseDir; $p = Join-Path $nd 'ram-guard.json'
    [IO.File]::WriteAllBytes($p, ([byte[]](0xEF, 0xBB, 0xBF) + $utf8.GetBytes("{`r`n  `"mode`": `"observe`",`r`n  `"protect`": [`"Code`"]`r`n}`r`n")))
    $r = Try-ReadConfig $p; Check '01 UTF-8 BOM + CRLF accepted' ($r.Ok -and $r.Config.mode -eq 'observe' -and $r.Config.protect[0] -eq 'Code') $r.Message

    # Non-ASCII data dir and non-ASCII process name.
    $uni = ('ram-{0}-{1}{2}' -f [char]0x00E8, [char]0x65E5, [char]0x672C)
    $ud = New-CaseDir ('-' + $uni)
    $name = ('M{0}ller' -f [char]0x00FC)
    $r = Try-ReadConfig (Write-Config $ud ('{"kill_list":[{"name":"' + $name + '"}],"protect":["' + $name + '2"]}'))
    Check '01 non-ASCII dir and name accepted' ($r.Ok -and $r.Config.kill_list[0].name -eq $name -and $r.Config.protect[0] -eq ($name + '2')) $r.Message

    # Oversize / very long input.
    $od = New-CaseDir; $op = Join-Path $od 'ram-guard.json'
    $fs = [IO.File]::Create($op); $fs.SetLength(2MB); $fs.Dispose()
    $r = Try-ReadConfig $op; Check '01 oversize file (2 MB) rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError' -and $r.Message -match 'grande|dimension')
    $long = 'a' * 300
    $r = Try-ReadConfig (Write-Config (New-CaseDir) ('{"kill_list":[{"name":"' + $long + '"}]}'))
    Check '01 very long name (300) rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $many = (1..501 | ForEach-Object { '{"name":"p' + $_ + '"}' }) -join ','
    $r = Try-ReadConfig (Write-Config (New-CaseDir) ('{"kill_list":[' + $many + ']}'))
    Check '01 kill_list with 501 entries rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $many = (1..500 | ForEach-Object { '{"name":"p' + $_ + '"}' }) -join ','
    $r = Try-ReadConfig (Write-Config (New-CaseDir) ('{"kill_list":[' + $many + ']}'))
    Check '01 kill_list with 500 entries accepted' ($r.Ok -and @($r.Config.kill_list).Count -eq 500) $r.Message
    $deep = ('[' * 2000) + (']' * 2000)
    $r = Try-ReadConfig (Write-Config (New-CaseDir) ('{"protect":' + $deep + '}'))
    Check '01 deeply nested JSON rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')

    # Path argument abuse.
    $r = Try-ReadConfig $d
    Check '01 directory as config path rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $r = Try-ReadConfig ("$d\a`0b.json")
    Check '01 NUL in config path rejected' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
    $r = Try-ReadConfig ((Join-Path $d 'x*.json'))
    Check '01 wildcard in config path rejected (never globbed)' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError')
}

# ---- Section 02: deny list wins over kill_list --------------------------------------------------------------------
function Invoke-Section02-DenyList {
    $required = 'System', 'smss', 'csrss', 'wininit', 'winlogon', 'services', 'lsass', 'svchost', 'dwm', 'fontdrvhost', 'explorer', 'sihost', 'ctfmon', 'taskhostw', 'MsMpEng', 'NisSrv', 'WindowsTerminal', 'OpenConsole', 'audiodg', 'nvcontainer'
    Check '02 DenyNames is a fixed non-empty array' (($script:DenyNames -is [array]) -and $script:DenyNames.Count -ge $required.Count)
    foreach ($n in $required) { Check "02 denied: $n" (Test-DenyListed $n) }
    foreach ($n in 'EXPLORER', 'Explorer.exe', '  explorer  ', 'msmpeng.EXE', 'windowsterminal', 'SecurityHealthSystray', 'securityhealthservice', 'SecurityHealth') {
        Check ("02 denied variant: [{0}]" -f $n) (Test-DenyListed $n)
    }
    foreach ($n in 'notepad', 'testhost', 'vstest.console', 'MSBuild', 'node', 'explorer2', 'myexplorer', 'Security', ('expl{0}rer' -f [char]0x043E)) {
        Check ("02 not denied: [{0}]" -f $n) (-not (Test-DenyListed $n))
    }
    Check '02 empty/blank name fails closed (denied)' ((Test-DenyListed '') -and (Test-DenyListed '   ') -and (Test-DenyListed $null))

    foreach ($case in @(
            @{ Label = 'explorer'; Json = '{"kill_list":[{"name":"explorer"}]}'; Names = @('explorer') },
            @{ Label = 'WindowsTerminal'; Json = '{"kill_list":[{"name":"WindowsTerminal"}]}'; Names = @('WindowsTerminal') },
            @{ Label = 'MsMpEng'; Json = '{"kill_list":[{"name":"MsMpEng"}]}'; Names = @('MsMpEng') },
            @{ Label = 'variants'; Json = '{"kill_list":[{"name":"EXPLORER.EXE"},{"name":" msmpeng "}]}'; Names = @('explorer', 'msmpeng') },
            @{ Label = 'mixed with valid entry'; Json = '{"kill_list":[{"name":"testhost"},{"name":"explorer"},{"name":"MSBuild"}]}'; Names = @('explorer') },
            @{ Label = 'all three'; Json = '{"kill_list":[{"name":"explorer"},{"name":"WindowsTerminal"},{"name":"MsMpEng"}]}'; Names = @('explorer', 'WindowsTerminal', 'MsMpEng') })) {
        $d = New-CaseDir; Use-DataDir $d
        $r = Try-ReadConfig (Write-Config $d $case.Json)
        Check ("02 kill_list [{0}] refused at startup" -f $case.Label) (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError') ("type=" + $r.Type)
        $ev = @(Read-Events $d | Where-Object { $_.type -eq 'refused_entry' })
        $got = @($ev | ForEach-Object { "$($_.name)".ToLowerInvariant() } | Sort-Object)
        $want = @($case.Names | ForEach-Object { $_.ToLowerInvariant() } | Sort-Object)
        Check ("02 [{0}] logs refused_entry per refused entry" -f $case.Label) (($got -join ',') -eq ($want -join ',')) ("got=" + ($got -join ',') + " want=" + ($want -join ','))
        if ($r.Message) { Check ("02 [{0}] message names the entry" -f $case.Label) ($r.Message.ToLowerInvariant().Contains($want[0])) $r.Message }
    }
    # Deny list is not applied to protect (protecting a system process is harmless and allowed).
    $d = New-CaseDir; Use-DataDir $d
    $r = Try-ReadConfig (Write-Config $d '{"protect":["explorer"]}')
    Check '02 protect may list a denied name' ($r.Ok) $r.Message
    # A clean config logs no refused_entry.
    $r = Try-ReadConfig (Write-Config $d '{"kill_list":[{"name":"testhost"}]}')
    Check '02 clean config accepted, no refused_entry' ($r.Ok -and @(Read-Events $d | Where-Object { $_.type -eq 'refused_entry' }).Count -eq 0) $r.Message
    # Refusal still happens when the event log cannot be written.
    $d = New-CaseDir; $blocker = Join-Path $d 'file-not-dir'; Write-Text $blocker 'x'
    $cfgDir = New-CaseDir; $cfg = Write-Config $cfgDir '{"kill_list":[{"name":"explorer"}]}'
    Use-DataDir $blocker
    $r = Try-ReadConfig $cfg
    Check '02 refusal holds even if events cannot be written' (-not $r.Ok -and $r.Type -eq 'RamGuardConfigError') ("type=" + $r.Type)
}

# ---- Section 10: events never carry cmdline / env / title ---------------------------------------------------------
function Invoke-Section10-Events {
    $d = New-CaseDir; Use-DataDir $d
    Write-GuardEvent 'would_kill' @{ name = 'testhost'; pid = 4242; path = 'C:\x\testhost.exe'; level = 'B'; reason = 'orphan'; mb = 120; outcome = 'dryrun'; cmdline = 'testhost.exe --token SECRET'; env = 'PATH=C:\'; title = 'My secret doc' }
    $ev = @(Read-Events $d)
    Check '10 one event written' ($ev.Count -eq 1)
    if ($ev.Count -eq 1) {
        $e = $ev[0]
        $names = @($e.PSObject.Properties.Name)
        Check '10 forbidden keys dropped' (-not ($names -contains 'cmdline' -or $names -contains 'env' -or $names -contains 'title'))
        Check '10 allowed fields kept' ($e.type -eq 'would_kill' -and $e.name -eq 'testhost' -and $e.pid -eq 4242 -and $e.mb -eq 120 -and $e.level -eq 'B')
        Check '10 ts is ISO 8601 UTC' ("$($e.ts)" -match '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}')
    }
    $raw = [IO.File]::ReadAllText((Join-Path $d 'events.jsonl'), $utf8)
    Check '10 secrets absent from the file' (-not ($raw -match 'SECRET' -or $raw -match 'My secret doc' -or $raw -match 'PATH=C'))

    # Key variants.
    $d = New-CaseDir; Use-DataDir $d
    Write-GuardEvent 'skipped' @{ name = 'a'; CmdLine = 'x'; COMMAND_LINE = 'x'; 'command-line' = 'x'; CommandLine = 'x'; Env = 'x'; Environment = 'x'; 'window_title' = 'x'; WindowTitle = 'x'; Title = 'x'; args = 'x'; Arguments = 'x' }
    $e = @(Read-Events $d)[0]
    $names = @($e.PSObject.Properties.Name | Sort-Object)
    Check '10 all forbidden key variants dropped' (($names -join ',') -eq 'name,ts,type') ($names -join ',')

    # Allow list: look-alike names for cmdline/env/title must not reach the file; spec fields still do.
    $d = New-CaseDir; Use-DataDir $d
    Write-GuardEvent 'skipped' @{ MainWindowTitle = 'S1'; cmd = 'S2'; command = 'S3'; EnvironmentVariables = 'S4'; ProcessArgs = 'S5'; extra = 'S6'; ts = 'forged'; Type = 'forged'
        ram_before = 91; ram_after = 78; name = 'n'; pid = 7; path = 'C:\p.exe'; level = 'A'; reason = 'r'; mb = 12; outcome = 'ok' }
    $raw = [IO.File]::ReadAllText((Join-Path $d 'events.jsonl'), $utf8)
    Check '10 allow list: unlisted key names never reach the file' (-not ($raw -match 'S[1-6]' -or $raw -match 'forged'))
    $e = @(Read-Events $d)[0]
    $names = @($e.PSObject.Properties.Name | Sort-Object)
    Check '10 allow list: only spec section 7 fields remain' (($names -join ',') -eq 'level,mb,name,outcome,path,pid,ram_after,ram_before,reason,ts,type') ($names -join ',')
    Check '10 allow list: allowed values kept, type not forgeable' ($e.ram_before -eq 91 -and $e.ram_after -eq 78 -and $e.pid -eq 7 -and $e.type -eq 'skipped')

    # Single line, UTF-8 without BOM, LF, control characters and non-ASCII values.
    $d = New-CaseDir ('-' + ('ev{0}' -f [char]0x00E8)); Use-DataDir $d
    $odd = ("line1`r`nline2`0end " + [char]0x00E8 + [char]0x65E5)
    Write-GuardEvent 'killed' @{ name = 'n'; reason = $odd }
    $bytes = [IO.File]::ReadAllBytes((Join-Path $d 'events.jsonl'))
    Check '10 no BOM' (-not ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB))
    Check '10 ends with LF, single line' ($bytes[$bytes.Length - 1] -eq 10 -and (@($bytes | Where-Object { $_ -eq 10 }).Count -eq 1) -and (@($bytes | Where-Object { $_ -eq 0 }).Count -eq 0))
    $e = @(Read-Events $d)[0]
    Check '10 control chars and non-ASCII round-trip' ($e.reason -eq $odd) ("got=" + $e.reason)

    # Oversize value is truncated, file stays sane.
    $d = New-CaseDir; Use-DataDir $d
    Write-GuardEvent 'skipped' @{ name = 'n'; reason = ('z' * 1000000) }
    $len = (Get-Item -LiteralPath (Join-Path $d 'events.jsonl')).Length
    Check '10 oversize value truncated (line < 8 KB)' ($len -lt 8192) "len=$len"

    # Hostile arguments.
    $d = New-CaseDir; Use-DataDir $d
    $threw = $false; try { Write-GuardEvent 'not_a_type' @{ name = 'a' } } catch { $threw = $true }
    Check '10 unknown type rejected' $threw
    $threw = $false; try { Write-GuardEvent '' @{ name = 'a' } } catch { $threw = $true }
    Check '10 empty type rejected' $threw
    $threw = $false; try { Write-GuardEvent 'skipped' 'not-a-hashtable' } catch { $threw = $true }
    Check '10 non-hashtable fields rejected' $threw
    Check '10 nothing written by rejected calls' (@(Read-Events $d).Count -eq 0)
    Write-GuardEvent 'pressure_on' @{}
    Write-GuardEvent 'pressure_on' @{}
    Check '10 replay appends (no silent dedupe)' (@(Read-Events $d).Count -eq 2)
    foreach ($t in 'pressure_on', 'pressure_off', 'would_kill', 'killed', 'kill_failed', 'skipped', 'armed', 'refused_entry') {
        $dd = New-CaseDir; Use-DataDir $dd
        $ok = $true; try { Write-GuardEvent $t @{ name = 'a' } } catch { $ok = $false }
        Check "10 type accepted: $t" ($ok -and @(Read-Events $dd)[0].type -eq $t)
    }

    # Fail closed when the data dir is unusable.
    $d = New-CaseDir; $blocker = Join-Path $d 'f'; Write-Text $blocker 'x'
    Use-DataDir $blocker
    $threw = $false; try { Write-GuardEvent 'skipped' @{ name = 'a' } } catch { $threw = $true }
    Check '10 unwritable data dir throws (no action without audit)' $threw
    Use-DataDir ("$d\a`tb")   # an environment variable cannot carry NUL, so a control character stands in
    $threw = $false; try { Write-GuardEvent 'skipped' @{ name = 'a' } } catch { $threw = $true }
    Check '10 control character in data dir throws' $threw

    # Rotation: current + 4 archives, newest in the current file.
    $d = New-CaseDir; Use-DataDir $d
    $oldMax = $script:EventMaxBytes
    $script:EventMaxBytes = 2000
    try {
        1..120 | ForEach-Object { Write-GuardEvent 'skipped' @{ name = 'rot'; pid = $_; reason = ('r' * 60) } }
    } finally { $script:EventMaxBytes = $oldMax }
    $files = @(Get-ChildItem -LiteralPath $d -Filter 'events.jsonl*' | Sort-Object Name | ForEach-Object { $_.Name })
    Check '10 rotation keeps events.jsonl + 4 archives' (($files -join ',') -eq 'events.jsonl,events.jsonl.1,events.jsonl.2,events.jsonl.3,events.jsonl.4') ($files -join ',')
    $maxLen = (Get-ChildItem -LiteralPath $d -Filter 'events.jsonl*' | Measure-Object -Property Length -Maximum).Maximum
    Check '10 rotated files stay near the limit' ($maxLen -lt 2000 + 400) "max=$maxLen"
    $last = @(Read-Events $d | Select-Object -Last 1)[0]
    Check '10 newest event is in the current file' ($last.pid -eq 120)
    Check '10 default rotation limit is 5 MB x 5 files' ($script:EventMaxBytes -eq 5MB -and $script:EventMaxFiles -eq 5)
}

# ---- shared fixtures for sections 03 and 05 ---------------------------------------------------------------------------
$script:TestUser = 'TESTPC\tester'
$script:TestPid = $(if ($PID -eq 5000) { 5001 } else { 5000 })
$script:AllFactFields = @('Name', 'Pid', 'Path', 'StartTime', 'SessionId', 'Owner', 'AgeMin', 'PrivateMB', 'CpuPct5m', 'CpuPct60s',
    'HasVisibleWindow', 'InForeground', 'RecentInput', 'HasAudio', 'IsService', 'Listening', 'ParentAlive', 'InGateTree')
# A benign, unprotected, unknown-process fact; every field can be overridden or removed.
function New-Fact([hashtable]$o = @{}, [string[]]$Without = @()) {
    $h = [ordered]@{
        Name = 'foo'; Pid = $script:TestPid; Path = 'C:\Temp\foo.exe'; StartTime = (Get-Date).AddHours(-2); SessionId = 1
        Owner = $script:TestUser; AgeMin = 120; PrivateMB = 500; CpuPct5m = 0.1; CpuPct60s = 0.1
        HasVisibleWindow = $false; InForeground = $false; RecentInput = $false; HasAudio = $false; IsService = $false
        Listening = $false; ParentAlive = $true; SharedDeadParent = $false; InGateTree = $false
    }
    foreach ($k in $o.Keys) { $h[$k] = $o[$k] }
    foreach ($w in $Without) { $h.Remove($w) }
    [pscustomobject]$h
}
# Merge two hashtables (right side wins).
function Mx([hashtable]$a, [hashtable]$b) {
    $h = @{}
    foreach ($k in $a.Keys) { $h[$k] = $a[$k] }
    foreach ($k in $b.Keys) { $h[$k] = $b[$k] }
    $h
}
function New-Cfg([hashtable]$o = @{}) {
    $c = New-GuardDefaultConfig
    foreach ($k in $o.Keys) { $c.$k = $o[$k] }
    $c
}
function New-KillEntry($name, $path = $null, $minAge = 0, $cond = $null) {
    [pscustomobject][ordered]@{ name = $name; path = $path; min_age_min = $minAge; condition = $cond }
}
function New-CatEntry([string]$name, [string]$category = 'updater', [string]$reason = 'test') {
    [pscustomobject][ordered]@{ name = $name; reason = $reason; category = $category }
}
# Never throws: an exception shows up as Protected=$false with a THREW reason so the Check fails visibly.
function Get-Prot($fact, $cfg) {
    try { Test-Protected $fact $cfg } catch { @{ Protected = $false; Reason = 'THREW: ' + $_.Exception.Message } }
}
function Get-Lvl($fact, $cfg, $cat) {
    try { Get-UselessLevel $fact $cfg $cat } catch { 'THREW: ' + $_.Exception.Message }
}
function Get-Names($victims) { (@($victims) | ForEach-Object { '{0}:{1}' -f $_.Name, $_.PrivateMB }) -join ',' }

# ---- Section 03: protections --------------------------------------------------------------------------------------
function Invoke-Section03-Protect {
    $script:GuardCurrentUserOverride = $script:TestUser
    try {
        $cfg = New-Cfg
        $base = Get-Prot (New-Fact) $cfg
        Check '03 benign unknown process is not protected (baseline)' (($base.Protected -eq $false) -and ($base.Reason -eq '')) ($base.Reason)
        Check '03 result has Protected and Reason keys' (($base -is [hashtable]) -and $base.ContainsKey('Protected') -and $base.ContainsKey('Reason'))

        # every protection of spec section 5
        $cases = @(
            @{ n = 'foreground window'; o = @{ InForeground = $true } },
            @{ n = 'audio session'; o = @{ HasAudio = $true } },
            @{ n = 'windows service'; o = @{ IsService = $true } },
            @{ n = 'session 0'; o = @{ SessionId = 0 } },
            @{ n = 'other user'; o = @{ Owner = 'TESTPC\someone' } },
            @{ n = 'other domain same user name'; o = @{ Owner = 'OTHERPC\tester' } },
            @{ n = 'gate tree / verify lock'; o = @{ InGateTree = $true } },
            @{ n = 'listening port'; o = @{ Listening = $true } },
            @{ n = 'recent input'; o = @{ RecentInput = $true } },
            @{ n = 'recent input with window'; o = @{ RecentInput = $true; HasVisibleWindow = $true } },
            @{ n = 'null Path (access denied)'; o = @{ Path = $null } },
            @{ n = 'empty Path'; o = @{ Path = '' } },
            @{ n = 'blank Path'; o = @{ Path = '   ' } },
            @{ n = 'relative Path'; o = @{ Path = 'foo.exe' } },
            @{ n = 'Path with NUL'; o = @{ Path = ("C:\Temp\foo" + [char]0 + ".exe") } },
            @{ n = 'Path with dotdot'; o = @{ Path = 'C:\Temp\..\Temp\foo.exe' } },
            @{ n = 'Path with wildcard'; o = @{ Path = 'C:\Temp\fo*.exe' } },
            @{ n = 'Path alternate data stream'; o = @{ Path = 'C:\Temp\foo.exe:evil' } },
            @{ n = 'Path leaf differs from Name'; o = @{ Path = 'C:\Temp\bar.exe' } },
            @{ n = 'Path leaf is deny listed'; o = @{ Path = 'C:\Windows\explorer.exe' } },
            @{ n = 'null StartTime'; o = @{ StartTime = $null } },
            @{ n = 'string StartTime'; o = @{ StartTime = '2026-01-01' } },
            @{ n = 'default StartTime'; o = @{ StartTime = [datetime]::MinValue } },
            @{ n = 'bot own pid'; o = @{ Pid = $PID } },
            @{ n = 'pid 4'; o = @{ Pid = 4 } },
            @{ n = 'pid 0'; o = @{ Pid = 0 } },
            @{ n = 'pid not a number'; o = @{ Pid = 'abc' } },
            @{ n = 'empty Name'; o = @{ Name = '' } },
            @{ n = 'Name with wildcard'; o = @{ Name = 'fo*'; Path = 'C:\Temp\fo*.exe' } },
            @{ n = 'Name with CRLF'; o = @{ Name = "foo`r`n" } },
            @{ n = 'Name with NUL'; o = @{ Name = ("fo" + [char]0 + "o") } },
            @{ n = 'Name with BOM prefix'; o = @{ Name = ([string][char]0xFEFF + 'foo') } },
            @{ n = 'Name 100000 chars (oversize)'; o = @{ Name = ('a' * 100000) } },
            @{ n = 'Path 100000 chars (oversize)'; o = @{ Path = ('C:\' + ('a' * 100000) + '.exe') } },
            @{ n = 'Owner empty'; o = @{ Owner = '' } },
            @{ n = 'Owner null'; o = @{ Owner = $null } },
            @{ n = 'HasAudio as string false'; o = @{ HasAudio = 'false' } },
            @{ n = 'IsService as int 0'; o = @{ IsService = 0 } },
            @{ n = 'PrivateMB text'; o = @{ PrivateMB = 'lots' } },
            @{ n = 'PrivateMB NaN'; o = @{ PrivateMB = [double]::NaN } },
            @{ n = 'PrivateMB negative'; o = @{ PrivateMB = -5 } },
            @{ n = 'CpuPct60s null'; o = @{ CpuPct60s = $null } },
            @{ n = 'AgeMin infinity'; o = @{ AgeMin = [double]::PositiveInfinity } },
            @{ n = 'SessionId fractional'; o = @{ SessionId = 1.5 } }
        )
        foreach ($c in $cases) {
            $r = Get-Prot (New-Fact $c.o) $cfg
            Check ("03 protected: " + $c.n) ($r.Protected -eq $true -and $r.Reason.Length -gt 0) ($r.Reason)
        }
        # a missing field (any of the 18) is protected: allow-list, not deny-list
        foreach ($f in $script:AllFactFields) {
            $r = Get-Prot (New-Fact @{} -Without @($f)) $cfg
            Check ("03 protected: field absent $f") ($r.Protected -eq $true) ($r.Reason)
            $r = Get-Prot (New-Fact @{ $f = $null }) $cfg
            Check ("03 protected: field null $f") ($r.Protected -eq $true) ($r.Reason)
        }

        # deny list (fixed in code) and owner protect list
        foreach ($n in 'explorer', 'EXPLORER', 'WindowsTerminal', 'MsMpEng.exe', 'SecurityHealthSystray', 'svchost', 'audiodg') {
            $r = Get-Prot (New-Fact @{ Name = $n; Path = ('C:\Windows\' + ($n -replace '\.exe$', '') + '.exe') }) $cfg
            Check ("03 protected: deny list $n") ($r.Protected -eq $true) ($r.Reason)
        }
        $r = Get-Prot (New-Fact @{ Name = 'fakename'; Path = 'C:\Temp\fakename.exe' }) (New-Cfg @{ protect = @('FakeName.exe') })
        Check '03 protected: owner protect list, case-insensitive, .exe stripped' ($r.Protected -eq $true -and $r.Reason -eq 'owner_protect_list') ($r.Reason)
        $r = Get-Prot (New-Fact) (New-Cfg @{ protect = @('fo*') })
        Check '03 protect entry with wildcard is invalid: everything protected, never a pattern match' ($r.Protected -eq $true -and $r.Reason -eq 'config_invalid') ($r.Reason)
        $r = Get-Prot (New-Fact) (New-Cfg @{ protect = @('fo') })
        Check '03 protect entry is not a prefix match' ($r.Protected -eq $false) ($r.Reason)
        $r = Get-Prot (New-Fact) (New-Cfg @{ protect = @('bar', 42) })
        Check '03 protect list with a non-string entry: everything protected (fail closed)' ($r.Protected -eq $true) ($r.Reason)
        $r = Get-Prot (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'foo'); protect = @('foo') })
        Check '03 protect list wins over kill_list' ($r.Protected -eq $true) ($r.Reason)
        $r = Get-Prot (New-Fact @{ Name = 'explorer'; Path = 'C:\Windows\explorer.exe' }) (New-Cfg @{ kill_list = @(New-KillEntry 'explorer') })
        Check '03 deny list wins over kill_list (even if config validation was bypassed)' ($r.Protected -eq $true -and $r.Reason -eq 'deny_list') ($r.Reason)

        # extra pids (parent of the bot) are protected through the seam
        $script:GuardExtraProtectedPids = @(7777)
        $r = Get-Prot (New-Fact @{ Pid = 7777 }) $cfg
        Check '03 extra protected pid (parent of the bot)' ($r.Protected -eq $true -and $r.Reason -eq 'self') ($r.Reason)
        $script:GuardExtraProtectedPids = @()

        # Listening: protected, except by an explicit and COMPLETE kill_list entry
        $lis = New-Fact @{ Listening = $true; Name = 'node'; Path = 'C:\Tools\node.exe' }
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @(New-KillEntry 'node') })
        Check '03 listening + explicit kill_list entry: not protected' ($r.Protected -eq $false) ($r.Reason)
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @(New-KillEntry 'nodex') })
        Check '03 listening + kill_list entry for another name: protected' ($r.Protected -eq $true -and $r.Reason -eq 'listening') ($r.Reason)
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @(New-KillEntry 'node' $null 0 'orphan') })
        Check '03 listening + entry whose condition (orphan) is not met: protected' ($r.Protected -eq $true) ($r.Reason)
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @(New-KillEntry 'node' 'D:\other\node.exe') })
        Check '03 listening + entry with another path: protected' ($r.Protected -eq $true) ($r.Reason)
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @(New-KillEntry 'node' 'c:\tools\NODE.exe') })
        Check '03 listening + entry with same path (case-insensitive): not protected' ($r.Protected -eq $false) ($r.Reason)
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @(New-KillEntry 'node' $null 9999) })
        Check '03 listening + entry with min_age_min not reached: protected' ($r.Protected -eq $true) ($r.Reason)
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @('node') })
        Check '03 listening + malformed kill_list entry (string): protected' ($r.Protected -eq $true) ($r.Reason)
        $r = Get-Prot $lis (New-Cfg @{ kill_list = @((New-KillEntry 'node' $null 0 'whatever')) })
        Check '03 listening + entry with unknown condition: protected' ($r.Protected -eq $true) ($r.Reason)

        # shells with a window (fixed set): win over kill_list and catalog; without a window they are ordinary candidates
        $shellCat = @((New-CatEntry 'conhost' 'orphan_only'), (New-CatEntry 'pwsh' 'updater'))
        foreach ($sh in 'cmd', 'powershell', 'pwsh', 'bash', 'wsl', 'wslhost', 'conhost', 'sh', 'zsh', 'mintty', 'ssh', 'wt', 'powershell_ise', 'nu', 'fish', 'PWSH', 'Cmd.exe') {
            $base = ($sh -replace '\.exe$', '')
            # The raw name (with ".exe") goes into the fact as is: Get-GuardFactProblem accepts it and the shell rule normalises it.
            $sf = New-Fact @{ Name = $sh; Path = "C:\Windows\System32\$base.exe"; HasVisibleWindow = $true; ParentAlive = $false }
            $kc = New-Cfg @{ kill_list = @(New-KillEntry $base) }
            $r = Get-Prot $sf $kc
            Check "03 shell with window is protected even with a kill_list entry: $sh" ($r.Protected -eq $true -and $r.Reason -eq 'shell_with_window') ($r.Reason)
            Check "03 shell with window gets no level (kill_list + catalog): $sh" ($null -eq (Get-Lvl $sf $kc $shellCat))
            $nw = New-Fact @{ Name = $sh; Path = "C:\Windows\System32\$base.exe"; HasVisibleWindow = $false }
            Check "03 shell WITHOUT a window is not protected by the shell rule: $sh" ((Get-Prot $nw $kc).Protected -eq $false)
        }
        # A non-boolean window flag never reaches the shell rule: the fact itself is invalid, and that is the (fail closed) reason.
        $r = Get-Prot (New-Fact @{ Name = 'pwsh'; Path = 'C:\Tools\pwsh.exe'; HasVisibleWindow = 'yes' }) (New-Cfg @{ kill_list = @(New-KillEntry 'pwsh') })
        Check '03 shell with a non-boolean window flag is protected: fact_invalid:HasVisibleWindow' ($r.Protected -eq $true -and $r.Reason -eq 'fact_invalid:HasVisibleWindow') ($r.Reason)
        $r = Get-Prot (New-Fact @{ Name = 'pwsh'; Path = 'C:\Tools\pwsh.exe'; HasVisibleWindow = $true }) (New-Cfg @{ kill_list = @(New-KillEntry 'pwsh') })
        Check '03 same shell with a valid window flag reaches the shell rule: shell_with_window' ($r.Protected -eq $true -and $r.Reason -eq 'shell_with_window') ($r.Reason)
        $conF = New-Fact @{ Name = 'conhost'; Path = 'C:\Windows\System32\conhost.exe'; ParentAlive = $false }
        Check '03 conhost without a window and orphan is NOT a level B candidate even if a catalog names it (round 1 ruling)' ($null -eq (Get-Lvl $conF (New-Cfg) $shellCat))
        Check '03 conhost is never level C either (heuristic on, big idle orphan)' ($null -eq (Get-Lvl (Copy-Fact $conF @{ PrivateMB = 900 }) (New-Cfg @{ heuristic_enabled = $true; heuristic_min_mb = 100 }) $none))
        Check '03 conhost still gets level A from an explicit owner kill_list entry' ((Get-Lvl $conF (New-Cfg @{ kill_list = @(New-KillEntry 'conhost') }) $shellCat) -ceq 'A')
        # 8.3 short names are never trusted
        $r = Get-Prot (New-Fact @{ Name = 'EXPLOR~1'; Path = 'C:\Windows\EXPLOR~1.EXE' }) (New-Cfg @{ kill_list = @(New-KillEntry 'EXPLOR~1') })
        Check '03 8.3 short name (EXPLOR~1) is protected' ($r.Protected -eq $true -and $r.Reason -eq 'short_name') ($r.Reason)
        Check '03 8.3 short name never gets a level' ($null -eq (Get-Lvl (New-Fact @{ Name = 'EXPLOR~1'; Path = 'C:\Windows\EXPLOR~1.EXE' }) (New-Cfg @{ kill_list = @(New-KillEntry 'EXPLOR~1') }) @()))
        $r = Get-Prot (New-Fact @{ Name = 'PROGRA~1'; Path = 'C:\Temp\PROGRA~2.exe' }) (New-Cfg)
        Check '03 short name in Path leaf only is protected' ($r.Protected -eq $true)

        # hostile pass: malformed fact / wrong argument / malformed config
        foreach ($bad in @($null, 'text', 42, @(1, 2), @{ Name = 'foo' }, (New-Object System.Object))) {
            $r = Get-Prot $bad $cfg
            Check ("03 hostile fact [{0}] is protected" -f $(if ($null -eq $bad) { 'null' } else { $bad.GetType().Name })) ($r.Protected -eq $true) ($r.Reason)
        }
        foreach ($badCfg in @($null, 'text', 42, @{ protect = @(); kill_list = @() }, ([pscustomobject]@{ protect = @() }), ([pscustomobject]@{ kill_list = @() }), ([pscustomobject]@{ protect = $null; kill_list = @() }), ([pscustomobject]@{ protect = 'foo'; kill_list = @() }))) {
            $r = Get-Prot (New-Fact) $badCfg
            Check ("03 hostile config [{0}] protects everything" -f $(if ($null -eq $badCfg) { 'null' } else { $badCfg.GetType().Name })) ($r.Protected -eq $true -and $r.Reason -eq 'config_invalid') ($r.Reason)
        }
        $extra = New-Fact; $extra | Add-Member -NotePropertyName Surprise -NotePropertyValue 1
        Check '03 fact with an extra field is judged on the known fields only' ((Get-Prot $extra $cfg).Protected -eq $false)
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $r = Get-Prot (New-Fact @{ Name = ('a' * 2000000); Path = ('C:\' + ('b' * 2000000)) }) $cfg
        Check '03 2 MB name and path: protected, fast, no exception' ($r.Protected -eq $true -and $sw.ElapsedMilliseconds -lt 2000) ("$($sw.ElapsedMilliseconds) ms")

        # non-ASCII path and name (Cyrillic program under a user with a diaeresis)
        $prog = [regex]::Unescape('\u043f\u0440\u043e\u0433')
        $zoe = [regex]::Unescape('Zo\u00eb')
        $r = Get-Prot (New-Fact @{ Name = $prog; Path = "C:\Users\$zoe\$prog.exe" }) $cfg
        Check '03 non-ASCII name and path: judged normally (not protected)' ($r.Protected -eq $false) ($r.Reason)
        $r = Get-Prot (New-Fact @{ Name = $prog; Path = "C:\Users\$zoe\$prog.exe"; InForeground = $true }) $cfg
        Check '03 non-ASCII name and path: protections still apply' ($r.Protected -eq $true)
        $r = Get-Prot (New-Fact @{ Name = 'FOO.EXE' }) $cfg
        Check '03 Name FOO.EXE vs Path foo.exe: same program' ($r.Protected -eq $false) ($r.Reason)
        $r = Get-Prot (New-Fact @{ Path = '\\server\share\foo.exe' }) $cfg
        Check '03 clean UNC path is accepted' ($r.Protected -eq $false) ($r.Reason)
        $r = Get-Prot (New-Fact @{ Owner = "TESTPC\tester`r`n" }) $cfg
        Check '03 Owner with CRLF is protected' ($r.Protected -eq $true)

        # production path: the current user comes from the environment when no override is set
        $script:GuardCurrentUserOverride = $null
        $envU = $env:USERNAME; $envD = $env:USERDOMAIN
        try {
            $env:USERNAME = ''
            $r = Get-Prot (New-Fact) $cfg
            Check '03 current user unknown: protected (fail closed)' ($r.Protected -eq $true -and $r.Reason -eq 'user_unknown') ($r.Reason)
            $env:USERNAME = 'envuser'; $env:USERDOMAIN = 'ENVPC'
            $r = Get-Prot (New-Fact @{ Owner = 'envpc\ENVUSER' }) $cfg
            Check '03 production path: current user from USERDOMAIN\USERNAME, case-insensitive' ($r.Protected -eq $false) ($r.Reason)
        }
        finally { $env:USERNAME = $envU; $env:USERDOMAIN = $envD }
    }
    finally { $script:GuardCurrentUserOverride = $null; $script:GuardExtraProtectedPids = @() }
}

# ---- Section 05: classification and selection ---------------------------------------------------------------------
function Try-ReadCatalog([string]$path) {
    try { [pscustomobject]@{ Ok = $true; Entries = @(Read-GuardCatalog $path); Type = ''; Message = '' } }
    catch { [pscustomobject]@{ Ok = $false; Entries = @(); Type = $_.Exception.GetType().Name; Message = $_.Exception.Message } }
}
function Write-CatalogFile([string]$json) {
    $d = New-CaseDir
    $p = Join-Path $d 'catalog.json'
    Write-Text $p $json
    $p
}

function Invoke-Section05-Classify {
    $script:GuardCurrentUserOverride = $script:TestUser
    try {
        $none = @()
        $cat = @((New-CatEntry 'testhost' 'orphan_only'), (New-CatEntry 'conhost' 'orphan_only'), (New-CatEntry 'GoogleUpdate' 'updater'))

        # ---- level A (owner kill_list): always admitted when not protected
        $cfgA = New-Cfg @{ kill_list = @(New-KillEntry 'foo') }
        Check '05 A: kill_list name match' ((Get-Lvl (New-Fact) $cfgA $none) -ceq 'A')
        Check '05 A: name match is case-insensitive and ignores .exe in the entry' ((Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'FOO.exe') }) $none) -ceq 'A')
        Check '05 A: no wildcard (entry fo*)' ($null -eq (Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'fo*') }) $none))
        Check '05 A: no prefix match (entry fo)' ($null -eq (Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'fo') }) $none))
        Check '05 A: no suffix/containing match (entries oo, foo2)' ($null -eq (Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @((New-KillEntry 'oo'), (New-KillEntry 'foo2')) }) $none))
        Check '05 A: path match required when given (match, case-insensitive)' ((Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' 'c:\TEMP\foo.exe') }) $none) -ceq 'A')
        Check '05 A: path mismatch is not A' ($null -eq (Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' 'D:\x\foo.exe') }) $none))
        Check '05 A: min_age_min reached' ((Get-Lvl (New-Fact @{ AgeMin = 120 }) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' $null 120) }) $none) -ceq 'A')
        Check '05 A: min_age_min not reached' ($null -eq (Get-Lvl (New-Fact @{ AgeMin = 119 }) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' $null 120) }) $none))
        Check '05 A: condition orphan met' ((Get-Lvl (New-Fact @{ ParentAlive = $false }) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' $null 0 'orphan') }) $none) -ceq 'A')
        Check '05 A: condition orphan not met' ($null -eq (Get-Lvl (New-Fact @{ ParentAlive = $true }) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' $null 0 'orphan') }) $none))
        Check '05 A: condition no_window met' ((Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' $null 0 'no_window') }) $none) -ceq 'A')
        Check '05 A: condition no_window not met (window visible)' ($null -eq (Get-Lvl (New-Fact @{ HasVisibleWindow = $true }) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' $null 0 'no_window') }) $none))
        Check '05 A: unknown condition never matches' ($null -eq (Get-Lvl (New-Fact) (New-Cfg @{ kill_list = @(New-KillEntry 'foo' $null 0 'always') }) $none))
        $junk = @('foo', $null, 7, @('foo'), ([pscustomobject]@{ name = @('foo') }), ([pscustomobject]@{ nom = 'foo' }))
        Check '05 A: malformed entries are ignored without exception' ($null -eq (Get-Lvl (New-Fact) (New-Cfg @{ kill_list = $junk }) $none))
        Check '05 A: window visible but not foreground/audio/input is still admitted' ((Get-Lvl (New-Fact @{ HasVisibleWindow = $true }) $cfgA $none) -ceq 'A')
        Check '05 A: protected process is never classified (foreground in kill_list)' ($null -eq (Get-Lvl (New-Fact @{ InForeground = $true }) $cfgA $none))
        Check '05 A: deny listed process is never classified' ($null -eq (Get-Lvl (New-Fact @{ Name = 'explorer'; Path = 'C:\Windows\explorer.exe' }) (New-Cfg @{ kill_list = @(New-KillEntry 'explorer') }) $none))
        Check '05 A: incomplete fact (no Path) is never classified' ($null -eq (Get-Lvl (New-Fact @{ Path = $null }) $cfgA $none))
        Check '05 A: null config yields no level' ($null -eq (Get-Lvl (New-Fact) $null $none))
        Check '05 A: A wins over B and C' ((Get-Lvl (New-Fact @{ Name = 'testhost'; Path = 'C:\Temp\testhost.exe'; ParentAlive = $false }) (New-Cfg @{ kill_list = @(New-KillEntry 'testhost'); heuristic_enabled = $true }) $cat) -ceq 'A')

        # ---- level B (catalog): no window AND (CPU60s<1 OR orphan); orphan_only categories need an orphan
        $upd = @{ Name = 'GoogleUpdate'; Path = 'C:\Temp\GoogleUpdate.exe' }
        Check '05 B: updater, no window, idle' ((Get-Lvl (New-Fact $upd) (New-Cfg) $cat) -ceq 'B')
        Check '05 B: name match is case-insensitive' ((Get-Lvl (New-Fact @{ Name = 'googleupdate'; Path = 'C:\Temp\GOOGLEUPDATE.EXE' }) (New-Cfg) $cat) -ceq 'B')
        Check '05 B: needs no visible window' ($null -eq (Get-Lvl (New-Fact (Mx $upd @{ HasVisibleWindow = $true })) (New-Cfg) $cat))
        Check '05 B: busy (CPU60s 5) and parent alive is not B' ($null -eq (Get-Lvl (New-Fact (Mx $upd @{ CpuPct60s = 5 })) (New-Cfg) $cat))
        Check '05 B: CPU60s exactly 1 is not idle' ($null -eq (Get-Lvl (New-Fact (Mx $upd @{ CpuPct60s = 1 })) (New-Cfg) $cat))
        Check '05 B: CPU60s 0.99 is idle' ((Get-Lvl (New-Fact (Mx $upd @{ CpuPct60s = 0.99 })) (New-Cfg) $cat) -ceq 'B')
        Check '05 B: busy but orphan is B' ((Get-Lvl (New-Fact (Mx $upd @{ CpuPct60s = 50; ParentAlive = $false })) (New-Cfg) $cat) -ceq 'B')
        $th = @{ Name = 'testhost'; Path = 'C:\Temp\testhost.exe' }
        Check '05 B: orphan_only category, idle but parent alive is NOT B' ($null -eq (Get-Lvl (New-Fact $th) (New-Cfg) $cat))
        Check '05 B: orphan_only category, orphan is B' ((Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false })) (New-Cfg) $cat) -ceq 'B')
        $ch = @{ Name = 'conhost'; Path = 'C:\Temp\conhost.exe' }
        Check '05 B: conhost is never B (orphan or not), a catalog entry cannot change that' (($null -eq (Get-Lvl (New-Fact (Mx $ch @{ ParentAlive = $false })) (New-Cfg) $cat)) -and ($null -eq (Get-Lvl (New-Fact $ch) (New-Cfg) $cat)))
        # shared dead parent: an orphan whose dead parent pid is also the parent of another live process is not alone
        Check '05 B: orphan testhost sharing its dead parent with a live process is NOT B' ($null -eq (Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false; SharedDeadParent = $true })) (New-Cfg) $cat))
        Check '05 B: orphan testhost with SharedDeadParent missing is NOT B (fail closed)' ($null -eq (Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false }) @('SharedDeadParent')) (New-Cfg) $cat))
        Check '05 B: orphan testhost with SharedDeadParent not a bool is NOT B' ($null -eq (Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false; SharedDeadParent = 'false' })) (New-Cfg) $cat))
        Check '05 B: a lone orphan (SharedDeadParent false) is still B' ((Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false; SharedDeadParent = $false })) (New-Cfg) $cat) -ceq 'B')
        Check '05 B: orphan_only needs idle CPU too (CpuPct60s 50 => no B)' ($null -eq (Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false; CpuPct60s = 50 })) (New-Cfg) $cat))
        $msb = @((New-CatEntry 'MSBuild' 'orphan_only'))
        Check '05 B: MSBuild orphan_only busy orphan => no B, idle orphan => B' (($null -eq (Get-Lvl (New-Fact @{ Name = 'MSBuild'; Path = 'C:\Temp\MSBuild.exe'; ParentAlive = $false; CpuPct60s = 30 }) (New-Cfg) $msb)) -and ((Get-Lvl (New-Fact @{ Name = 'MSBuild'; Path = 'C:\Temp\MSBuild.exe'; ParentAlive = $false; CpuPct60s = 0.2 }) (New-Cfg) $msb) -ceq 'B'))
        $hc = New-Cfg @{ heuristic_enabled = $true; heuristic_min_mb = 100 }
        Check '05 C: baseline big idle unknown process is C' ((Get-Lvl (New-Fact @{ Name = 'bighog2'; Path = 'C:\Temp\bighog2.exe'; PrivateMB = 500 }) $hc $none) -ceq 'C')
        Check '05 C: an orphan with a shared dead parent is NOT C' ($null -eq (Get-Lvl (New-Fact @{ Name = 'bighog2'; Path = 'C:\Temp\bighog2.exe'; PrivateMB = 500; ParentAlive = $false; SharedDeadParent = $true }) $hc $none))
        Check '05 C: a lone orphan big idle process is C' ((Get-Lvl (New-Fact @{ Name = 'bighog2'; Path = 'C:\Temp\bighog2.exe'; PrivateMB = 500; ParentAlive = $false; SharedDeadParent = $false }) $hc $none) -ceq 'C')
        Check '05 A: an owner kill_list entry is not blocked by a shared dead parent (explicit decision)' ((Get-Lvl (New-Fact @{ Name = 'klx'; Path = 'C:\Temp\klx.exe'; ParentAlive = $false; SharedDeadParent = $true }) (New-Cfg @{ kill_list = @(New-KillEntry 'klx') }) $none) -ceq 'A')
        Check '05 B: orphan with a visible window is not B' ($null -eq (Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false; HasVisibleWindow = $true })) (New-Cfg) $cat))
        Check '05 B: catalog entry is exact (fact testhost2)' ($null -eq (Get-Lvl (New-Fact @{ Name = 'testhost2'; Path = 'C:\Temp\testhost2.exe'; ParentAlive = $false }) (New-Cfg) $cat))
        Check '05 B: catalog entry with wildcard (test*) matches nothing' ($null -eq (Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false })) (New-Cfg) @((New-CatEntry 'test*' 'orphan_only'))))
        Check '05 B: null catalog gives no B' ($null -eq (Get-Lvl (New-Fact $upd) (New-Cfg) $null))
        Check '05 B: empty catalog gives no B' ($null -eq (Get-Lvl (New-Fact $upd) (New-Cfg) @()))
        Check '05 B: catalog of junk gives no B, no exception' ($null -eq (Get-Lvl (New-Fact $upd) (New-Cfg) @('GoogleUpdate', 5, $null, @('x'))))
        Check '05 B: catalog entry with unknown category is ignored' ($null -eq (Get-Lvl (New-Fact $upd) (New-Cfg) @((New-CatEntry 'GoogleUpdate' 'anything'))))
        Check '05 B: catalog entry without reason is ignored' ($null -eq (Get-Lvl (New-Fact $upd) (New-Cfg) @((New-CatEntry 'GoogleUpdate' 'updater' ''))))
        Check '05 B: catalog entry that is deny listed never makes a victim' ($null -eq (Get-Lvl (New-Fact @{ Name = 'explorer'; Path = 'C:\Windows\explorer.exe' }) (New-Cfg) @((New-CatEntry 'explorer' 'updater'))))
        Check '05 B: foreground catalog process is protected, not B' ($null -eq (Get-Lvl (New-Fact (Mx $upd @{ InForeground = $true })) (New-Cfg) $cat))
        Check '05 B: listening catalog process is protected, not B' ($null -eq (Get-Lvl (New-Fact (Mx $upd @{ Listening = $true })) (New-Cfg) $cat))
        Check '05 B: gate tree catalog process is not B' ($null -eq (Get-Lvl (New-Fact (Mx $th @{ ParentAlive = $false; InGateTree = $true })) (New-Cfg) $cat))

        # ---- level C (generic heuristic): off by default, then ALL conditions
        $cfgC = New-Cfg @{ heuristic_enabled = $true }
        $unk = @{ Name = 'hogger'; Path = 'C:\Temp\hogger.exe'; PrivateMB = 800; CpuPct5m = 0.1; AgeMin = 60 }
        Check '05 C: default config (heuristic_enabled false) never yields C' ($null -eq (Get-Lvl (New-Fact $unk) (New-Cfg) $cat))
        Check '05 C: heuristic_enabled false explicit' ($null -eq (Get-Lvl (New-Fact $unk) (New-Cfg @{ heuristic_enabled = $false }) $cat))
        Check '05 C: heuristic_enabled true and all conditions' ((Get-Lvl (New-Fact $unk) $cfgC $cat) -ceq 'C')
        Check '05 C: heuristic_enabled as string true is not enabled' ($null -eq (Get-Lvl (New-Fact $unk) (New-Cfg @{ heuristic_enabled = 'true' }) $cat))
        Check '05 C: heuristic_enabled as 1 is not enabled' ($null -eq (Get-Lvl (New-Fact $unk) (New-Cfg @{ heuristic_enabled = 1 }) $cat))
        Check '05 C: heuristic_enabled missing from config object is not enabled' ($null -eq (Get-Lvl (New-Fact $unk) ([pscustomobject]@{ protect = @(); kill_list = @() }) $cat))
        Check '05 C: visible window blocks' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ HasVisibleWindow = $true })) $cfgC $cat))
        Check '05 C: service blocks' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ IsService = $true })) $cfgC $cat))
        Check '05 C: foreground blocks' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ InForeground = $true })) $cfgC $cat))
        Check '05 C: audio blocks' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ HasAudio = $true })) $cfgC $cat))
        Check '05 C: listening blocks' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ Listening = $true })) $cfgC $cat))
        Check '05 C: CPU5m 0.5 blocks (must be < 0.5)' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ CpuPct5m = 0.5 })) $cfgC $cat))
        Check '05 C: CPU5m 0.49 passes' ((Get-Lvl (New-Fact (Mx $unk @{ CpuPct5m = 0.49 })) $cfgC $cat) -ceq 'C')
        Check '05 C: age 30 blocks (must be > 30)' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ AgeMin = 30 })) $cfgC $cat))
        Check '05 C: age 30.5 passes' ((Get-Lvl (New-Fact (Mx $unk @{ AgeMin = 30.5 })) $cfgC $cat) -ceq 'C')
        Check '05 C: PrivateMB equal to heuristic_min_mb (300) blocks (must be >)' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ PrivateMB = 300 })) $cfgC $cat))
        Check '05 C: PrivateMB 301 passes' ((Get-Lvl (New-Fact (Mx $unk @{ PrivateMB = 301 })) $cfgC $cat) -ceq 'C')
        Check '05 C: heuristic_min_mb from config is used (1000: 800 MB blocked)' ($null -eq (Get-Lvl (New-Fact $unk) (New-Cfg @{ heuristic_enabled = $true; heuristic_min_mb = 1000 }) $cat))
        foreach ($badMb in @('x', $null, 0, -1)) {
            Check ("05 C: heuristic_min_mb invalid ({0}) disables C" -f $(if ($null -eq $badMb) { 'null' } else { $badMb })) ($null -eq (Get-Lvl (New-Fact $unk) (New-Cfg @{ heuristic_enabled = $true; heuristic_min_mb = $badMb }) $cat))
        }
        Check '05 C: other user blocks' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ Owner = 'TESTPC\someone' })) $cfgC $cat))
        Check '05 C: recent input blocks' ($null -eq (Get-Lvl (New-Fact (Mx $unk @{ RecentInput = $true })) $cfgC $cat))
        Check '05 C: deny listed process never C, even at 9 GB' ($null -eq (Get-Lvl (New-Fact @{ Name = 'dwm'; Path = 'C:\Windows\dwm.exe'; PrivateMB = 9000; AgeMin = 999 }) $cfgC $cat))
        Check '05 C: owner protect list wins' ($null -eq (Get-Lvl (New-Fact $unk) (New-Cfg @{ heuristic_enabled = $true; protect = @('hogger') }) $cat))
        Check '05 C: B wins over C (fact in the catalog)' ((Get-Lvl (New-Fact @{ Name = 'GoogleUpdate'; Path = 'C:\Temp\GoogleUpdate.exe'; PrivateMB = 900; AgeMin = 90 }) $cfgC $cat) -ceq 'B')

        # ---- Select-Victims: order A, B, C then PrivateMB desc; protected never returned
        $cfgAll = New-Cfg @{ heuristic_enabled = $true; kill_list = @((New-KillEntry 'kla'), (New-KillEntry 'klb'), (New-KillEntry 'klb2')) }
        $mix = @(
            (New-Fact @{ Name = 'cc1'; Path = 'C:\Temp\cc1.exe'; PrivateMB = 2000; Pid = 6001 }),
            (New-Fact @{ Name = 'GoogleUpdate'; Path = 'C:\Temp\GoogleUpdate.exe'; PrivateMB = 900; Pid = 6002 }),
            (New-Fact @{ Name = 'kla'; Path = 'C:\Temp\kla.exe'; PrivateMB = 100; Pid = 6003 }),
            (New-Fact @{ Name = 'cc2'; Path = 'C:\Temp\cc2.exe'; PrivateMB = 500; Pid = 6004 }),
            (New-Fact @{ Name = 'klb'; Path = 'C:\Temp\klb.exe'; PrivateMB = 300; Pid = 6005 }),
            (New-Fact @{ Name = 'conhost'; Path = 'C:\Temp\conhost.exe'; PrivateMB = 200; ParentAlive = $false; Pid = 6006 }),
            (New-Fact @{ Name = 'small'; Path = 'C:\Temp\small.exe'; PrivateMB = 50; Pid = 6007 }),
            (New-Fact @{ Name = 'busy'; Path = 'C:\Temp\busy.exe'; PrivateMB = 5000; CpuPct5m = 40; Pid = 6008 }),
            (New-Fact @{ Name = 'explorer'; Path = 'C:\Windows\explorer.exe'; PrivateMB = 9000; Pid = 6009 }),
            (New-Fact @{ Name = 'klb2'; Path = 'C:\Temp\klb2.exe'; PrivateMB = 7000; InForeground = $true; Pid = 6010 })
        )
        $v = @(Select-Victims $mix $cfgAll $cat)
        Check '05 Select: order A, B, C then MB desc; protected, conhost and non-matching excluded' ((Get-Names $v) -eq 'klb:300,kla:100,GoogleUpdate:900,cc1:2000,cc2:500') (Get-Names $v)
        $v = @(Select-Victims $mix (New-Cfg @{ kill_list = $cfgAll.kill_list }) $cat)
        Check '05 Select: default heuristic (off) returns no C' ((Get-Names $v) -eq 'klb:300,kla:100,GoogleUpdate:900') (Get-Names $v)
        Check '05 Select: returns the original fact objects' (@($v | Where-Object { $_.Name -eq 'kla' })[0] -eq $mix[2])
        $big = @(1..40 | ForEach-Object { New-Fact @{ Name = "u$_"; Path = "C:\Temp\u$_.exe"; PrivateMB = (400 + $_); Pid = (7000 + $_) } })
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $v = @(Select-Victims $big $cfgC $none)
        Check '05 Select: 40 level-C candidates sorted by MB descending' (($v.Count -eq 40) -and ($v[0].PrivateMB -eq 440) -and ($v[39].PrivateMB -eq 401))
        Check '05 Select: 40 facts classified in under 5 s' ($sw.ElapsedMilliseconds -lt 5000) "$($sw.ElapsedMilliseconds) ms"
        # hostile / replay
        Check '05 Select: null and empty facts give an empty result' ((@(Select-Victims $null $cfgAll $cat).Count -eq 0) -and (@(Select-Victims @() $cfgAll $cat).Count -eq 0))
        Check '05 Select: junk facts (null, string, number, hashtable) are skipped' (@(Select-Victims @($null, 'x', 5, @{ Name = 'kla' }) $cfgAll $cat).Count -eq 0)
        Check '05 Select: null config returns nothing' (@(Select-Victims $mix $null $cat).Count -eq 0)
        $f1 = New-Fact @{ Name = 'kla'; Path = 'C:\Temp\kla.exe'; Pid = 6003 }
        Check '05 Select: same process three times (replay) is returned once' (@(Select-Victims @($f1, $f1, $f1) $cfgAll $none).Count -eq 1)
        Check '05 Select: a single fact (not an array) works' (@(Select-Victims $f1 $cfgAll $none).Count -eq 1)
        $f2 = New-Fact @{ Name = 'kla'; Path = 'C:\Temp\kla.exe'; Pid = 6003; StartTime = (Get-Date).AddHours(-1) }
        Check '05 Select: same pid with another start time is a different process' (@(Select-Victims @($f1, $f2) $cfgAll $none).Count -eq 2)
        $v = @(Select-Victims $mix (New-Cfg @{ kill_list = @(New-KillEntry 'kla'); protect = @('kla') }) $cat)
        Check '05 Select: protect list removes an A candidate' (@($v | Where-Object { $_.Name -eq 'kla' }).Count -eq 0)
        $vv = @(Select-Victims $mix $cfgAll $cat)
        Check '05 Select: no returned fact is protected (invariant)' (@($vv | Where-Object { (Test-Protected $_ $cfgAll).Protected }).Count -eq 0)
        $prog = [regex]::Unescape('\u043f\u0440\u043e\u0433')
        $zoe = [regex]::Unescape('Zo\u00eb')
        $v = @(Select-Victims @((New-Fact @{ Name = $prog; Path = "C:\Users\$zoe\$prog.exe" }), (New-Fact @{ Name = "kla`r`n"; Path = 'C:\Temp\kla.exe' })) (New-Cfg @{ kill_list = @((New-KillEntry $prog), (New-KillEntry 'kla')) }) $none)
        Check '05 Select: non-ASCII name selected, name with CRLF is not' ($v.Count -eq 1 -and $v[0].Name -eq $prog)

        # ---- catalog loader (fail closed) and the shipped catalog.json
        $good = '{"version":1,"entries":[{"name":"foo","reason":"r","category":"updater"},{"name":"bar","reason":"r","category":"orphan_only"}]}'
        $r = Try-ReadCatalog (Write-CatalogFile $good)
        Check '05 catalog: valid file loads' ($r.Ok -and $r.Entries.Count -eq 2 -and $r.Entries[0].name -eq 'foo') ($r.Message)
        $p = Write-CatalogFile 'x'; [IO.File]::WriteAllBytes($p, [byte[]]([Text.Encoding]::UTF8.GetPreamble() + $utf8.GetBytes($good)))
        Check '05 catalog: UTF-8 BOM accepted' ((Try-ReadCatalog $p).Ok)
        Check '05 catalog: CRLF accepted' ((Try-ReadCatalog (Write-CatalogFile ($good -replace ',', ",`r`n"))).Ok)
        $d = New-CaseDir ([regex]::Unescape('-Zo\u00eb')); $p = Join-Path $d 'catalog.json'; Write-Text $p $good
        Check '05 catalog: non-ASCII directory name' ((Try-ReadCatalog $p).Ok)
        $p = Write-CatalogFile 'x'; [IO.File]::WriteAllBytes($p, [byte[]](123, 0, 125))
        $r = Try-ReadCatalog $p
        Check '05 catalog: NUL byte rejected' ((-not $r.Ok) -and $r.Type -eq 'RamGuardConfigError') ($r.Message)
        $p = Write-CatalogFile 'x'; [IO.File]::WriteAllBytes($p, [byte[]](123, 34, 0xC3, 0x28, 34, 125))
        Check '05 catalog: invalid UTF-8 rejected' (-not (Try-ReadCatalog $p).Ok)
        $r = Try-ReadCatalog (Write-CatalogFile ('{"version":1,"entries":[],"pad":"' + ('a' * 300000) + '"}'))
        Check '05 catalog: oversize file (300 KB) rejected' ((-not $r.Ok) -and $r.Type -eq 'RamGuardConfigError') ($r.Message)
        Check '05 catalog: malformed JSON rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,')).Ok)
        Check '05 catalog: blank file rejected' (-not (Try-ReadCatalog (Write-CatalogFile '  ')).Ok)
        Check '05 catalog: top-level array rejected' (-not (Try-ReadCatalog (Write-CatalogFile '[{"name":"foo","reason":"r","category":"updater"}]')).Ok)
        Check '05 catalog: missing file rejected (fail closed)' (-not (Try-ReadCatalog (Join-Path (New-CaseDir) 'nope.json')).Ok)
        Check '05 catalog: directory instead of file rejected' (-not (Try-ReadCatalog (New-CaseDir)).Ok)
        Check '05 catalog: wildcard name rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,"entries":[{"name":"node*","reason":"r","category":"updater"}]}')).Ok)
        Check '05 catalog: deny listed name rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,"entries":[{"name":"Explorer.exe","reason":"r","category":"updater"}]}')).Ok)
        Check '05 catalog: duplicate name rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,"entries":[{"name":"foo","reason":"r","category":"updater"},{"name":"FOO","reason":"r","category":"updater"}]}')).Ok)
        Check '05 catalog: unknown category rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,"entries":[{"name":"foo","reason":"r","category":"x"}]}')).Ok)
        Check '05 catalog: missing reason rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,"entries":[{"name":"foo","category":"updater"}]}')).Ok)
        Check '05 catalog: unknown entry key rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,"entries":[{"name":"foo","reason":"r","category":"updater","path":"C:\\x"}]}')).Ok)
        Check '05 catalog: unknown top-level key rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":1,"entries":[],"extra":1}')).Ok)
        Check '05 catalog: wrong version rejected' (-not (Try-ReadCatalog (Write-CatalogFile '{"version":2,"entries":[]}')).Ok)

        # production default invocation: the catalog shipped in the repo and the default config
        $prod = Try-ReadCatalog ''
        Check '05 shipped catalog.json loads with the default path' ($prod.Ok -and $prod.Entries.Count -ge 5) ($prod.Message)
        $names = @($prod.Entries | ForEach-Object { $_.name })
        Check '05 shipped catalog does NOT name conhost (round 1 ruling: only an owner kill_list entry may)' (@($names | Where-Object { [string]::Equals($_, 'conhost', [StringComparison]::OrdinalIgnoreCase) }).Count -eq 0)
        foreach ($n in 'testhost', 'vstest.console', 'MSBuild', 'node') {
            Check ("05 shipped catalog has $n") (@($names | Where-Object { [string]::Equals($_, $n, [StringComparison]::OrdinalIgnoreCase) }).Count -eq 1)
        }
        $orph = @($prod.Entries | Where-Object { $_.category -eq 'orphan_only' } | ForEach-Object { $_.name })
        Check '05 shipped catalog: dev hosts are orphan_only' (@('testhost', 'vstest.console', 'MSBuild', 'node' | Where-Object { $orph -notcontains $_ }).Count -eq 0)
        Check '05 shipped catalog: at least 3 common updaters' (@($prod.Entries | Where-Object { $_.category -eq 'updater' }).Count -ge 3)
        Check '05 shipped catalog: no deny listed name, every reason non-empty' (@($prod.Entries | Where-Object { (Test-DenyListed $_.name) -or ([string]$_.reason).Trim().Length -eq 0 }).Count -eq 0)
        Use-DataDir (New-CaseDir)
        $defCfg = Read-RamGuardConfig ''
        $prodFacts = @(
            (New-Fact @{ Name = 'testhost'; Path = 'C:\Temp\testhost.exe'; ParentAlive = $false; PrivateMB = 600; Pid = 8001 }),
            (New-Fact @{ Name = 'testhost'; Path = 'C:\Temp\testhost.exe'; ParentAlive = $true; PrivateMB = 700; Pid = 8002 }),
            (New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; ParentAlive = $false; Listening = $true; PrivateMB = 300; Pid = 8003 }),
            (New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; ParentAlive = $false; PrivateMB = 200; Pid = 8004 }),
            (New-Fact @{ Name = 'bighog'; Path = 'C:\Temp\bighog.exe'; PrivateMB = 9000; Pid = 8005 }),
            (New-Fact @{ Name = 'explorer'; Path = 'C:\Windows\explorer.exe'; ParentAlive = $false; PrivateMB = 900; Pid = 8006 })
        )
        $v = @(Select-Victims $prodFacts $defCfg @($prod.Entries))
        Check '05 production defaults: only orphan dev hosts without a port; no unknown hog, no explorer' ((Get-Names $v) -eq 'testhost:600,node:200') (Get-Names $v)
    }
    finally { $script:GuardCurrentUserOverride = $null }
}

# ---- Section 09: system facts (Facts.ps1) ------------------------------------------------------------------------------
# Synthetic snapshot helpers: Build-GuardFacts is pure, so every hostile or unknown-value case is tested without the OS.
function New-SynRow($ProcId, $ParentId, [string]$Name = 'foo', $Created = $null, $Session = 1) {
    [pscustomobject][ordered]@{
        Pid = [int]$ProcId; ParentPid = $ParentId; Name = "$Name.exe"; Path = "C:\Tools\$Name.exe"; Created = $Created
        SessionId = $Session; Owner = $script:TestUser; PrivateMB = 100.0; CpuSec = 1.0
    }
}
function New-SynSnap($Rows, [hashtable]$Over = @{}) {
    $h = [ordered]@{
        Rows = @($Rows); ServicePids = @(); ListeningPids = @(); WindowPids = @(); ForegroundPid = 0; AudioPids = @()
        InputIdleSec = 9999.0; CurrentSession = 1
        LockState = [pscustomobject]@{ Status = 'none'; HolderPid = 0; HolderTimeUtc = $null }
    }
    foreach ($k in $Over.Keys) { $h[$k] = $Over[$k] }
    [pscustomobject]$h
}
function New-SynLock([string]$Status, $HolderPid = 0, $Time = $null) { [pscustomobject]@{ Status = $Status; HolderPid = $HolderPid; HolderTimeUtc = $Time } }
# Never throws: an exception shows up as an empty list plus the message in $script:LastFactsError.
function Get-SynFacts($Snap, $OnlyPid = $null) {
    # The comma keeps a one-element result an array (a lone object has no .Count under strict mode).
    try { , @(Get-ProcessFacts -Snapshot $Snap -OnlyPid $OnlyPid) } catch { $script:LastFactsError = $_.Exception.Message; , @() }
}
function Get-FactFor($Facts, $ProcId) { @($Facts | Where-Object { $_.Pid -eq $ProcId })[0] }
function Write-LockFile([string]$dir, [byte[]]$bytes) { $p = Join-Path $dir 'ryzhuk-verify-lock.txt'; [IO.File]::WriteAllBytes($p, $bytes); $p }
function New-Samples($pairs) { $l = New-Object 'System.Collections.Generic.List[double[]]'; foreach ($p in $pairs) { $l.Add([double[]]@($p[0], $p[1])) }; , $l }

function Invoke-Section09-Facts {
    $script:GuardExtraProtectedPids = @()
    $script:GuardCurrentUserOverride = $script:TestUser
    $child = $null
    try {
        Clear-GuardFactCaches
        $t0 = (Get-Date).AddHours(-3)

        # --- memory ---------------------------------------------------------------------------------------------------
        $m = Get-MemoryState
        Check '09 Get-MemoryState: 0 < UsedPct < 100, FreeMB > 0, [double]' (($m.UsedPct -is [double]) -and ($m.FreeMB -is [double]) -and $m.UsedPct -gt 0 -and $m.UsedPct -lt 100 -and $m.FreeMB -gt 0) ("{0} {1}" -f $m.UsedPct, $m.FreeMB)

        # --- the fake child started by the test (always killed in the finally block, and only this one) ---------------------
        $childExe = Join-Path $PSHOME 'powershell.exe'
        $child = Start-Process -FilePath $childExe -ArgumentList @('-NoProfile', '-c', 'Start-Sleep 60') -WindowStyle Hidden -PassThru
        $childPid = $child.Id
        Start-Sleep -Milliseconds 1500

        # production default invocation: no arguments (real temp lock path read-only, full process list, owner lookups cached)
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $all = @(Get-ProcessFacts)
        $ms = $sw.ElapsedMilliseconds
        Check '09 production default Get-ProcessFacts returns facts (cold run < 120 s)' ($all.Count -gt 20 -and $ms -lt 120000) ("count=$($all.Count) ms=$ms")
        $cf = Get-FactFor $all $childPid
        Check '09 the test child appears in the facts' ($null -ne $cf)
        if ($null -ne $cf) {
            Check '09 child: Path is the real image path' ($cf.Path -is [string] -and [string]::Equals($cf.Path, $childExe, [StringComparison]::OrdinalIgnoreCase)) ("$($cf.Path)")
            Check '09 child: StartTime is a [datetime] close to the real start' (($cf.StartTime -is [datetime]) -and ([math]::Abs(($cf.StartTime - $child.StartTime).TotalSeconds) -lt 5)) ("$($cf.StartTime) vs $($child.StartTime)")
            Check '09 child: PrivateMB > 0 and a number' (($cf.PrivateMB -is [double]) -and $cf.PrivateMB -gt 0) ("$($cf.PrivateMB)")
            Check '09 child: Name equals the Path leaf without .exe' ($cf.Name -ceq 'powershell')
            Check '09 child: the fact passes the full validation (no fact_* problem)' ((Get-GuardFactProblem $cf) -eq '') (Get-GuardFactProblem $cf)
            Check '09 child: CPU percentages are numbers in 0..100' (($cf.CpuPct60s -is [double]) -and ($cf.CpuPct5m -is [double]) -and $cf.CpuPct60s -ge 0 -and $cf.CpuPct60s -le 100 -and $cf.CpuPct5m -ge 0 -and $cf.CpuPct5m -le 100)
            Check '09 child: AgeMin small and non-negative' (($cf.AgeMin -is [double]) -and $cf.AgeMin -ge 0 -and $cf.AgeMin -lt 10)
            Check '09 child: SessionId is the session of the test' ($cf.SessionId -eq (Get-Process -Id $PID).SessionId)
            Check '09 (a) child: parent (the test) is alive => ParentAlive = $true' ($cf.ParentAlive -eq $true)
        }

        # --- (d) real types for every fact; access failures are fail-closed values, never exceptions --------------------------
        $names = $script:AllFactFields
        $shapeBad = @($all | Where-Object {
                $f = $_
                $bad = $false
                foreach ($n in $names) { if (-not ($f.PSObject.Properties.Name -contains $n)) { $bad = $true } }
                foreach ($n in 'HasVisibleWindow', 'InForeground', 'RecentInput', 'HasAudio', 'IsService', 'Listening', 'ParentAlive', 'InGateTree') { if ($f.$n -isnot [bool]) { $bad = $true } }
                if ($f.StartTime -isnot [datetime]) { $bad = $true }
                if ($f.Pid -isnot [int] -or $f.SessionId -isnot [int]) { $bad = $true }
                foreach ($n in 'AgeMin', 'PrivateMB', 'CpuPct5m', 'CpuPct60s') { if ($f.$n -isnot [double]) { $bad = $true } }
                if ($f.Name -isnot [string] -or $f.Owner -isnot [string]) { $bad = $true }
                $bad
            })
        Check '09 (d) every fact has the 18 fields with real types ([bool] flags, [datetime] StartTime)' ($shapeBad.Count -eq 0) ("bad=$($shapeBad.Count)")
        $sys = Get-FactFor $all 4
        Check '09 (d) System (pid 4, inaccessible image): Path = $null' ($null -ne $sys -and $null -eq $sys.Path)
        if ($null -ne $sys) {
            $r = Get-Prot $sys (New-Cfg)
            Check '09 (d) System (pid 4) is protected by Test-Protected' ($r.Protected -eq $true) ($r.Reason)
        }
        $noPath = @($all | Where-Object { $null -eq $_.Path })
        Check '09 (d) there are processes with Path = $null and every one of them is protected' ($noPath.Count -gt 0 -and @($noPath | Where-Object { -not (Get-Prot $_ (New-Cfg)).Protected }).Count -eq 0) ("n=$($noPath.Count)")
        $withPath = @($all | Where-Object { $null -ne $_.Path })
        Check '09 (d) a non-null Path is always a non-empty string' (@($withPath | Where-Object { $_.Path -isnot [string] -or $_.Path.Length -eq 0 }).Count -eq 0)
        $gone = @(Get-ProcessFacts -OnlyPid 2147483000)
        Check '09 (d) -OnlyPid of a pid that does not exist: empty, no exception' ($gone.Count -eq 0)

        # --- (c) Owner is DOMAIN\user from the real CIM GetOwner ----------------------------------------------------------
        $me = Get-FactFor $all $PID
        $want = "$($env:USERDOMAIN)\$($env:USERNAME)"
        Check '09 (c) the test''s own process: Owner = DOMAIN\user from CIM GetOwner' ($null -ne $me -and [string]::Equals($me.Owner, $want, [StringComparison]::OrdinalIgnoreCase)) ("got=$($me.Owner) want=$want")
        if ($null -ne $cf) { Check '09 (c) the child has the same owner' ([string]::Equals($cf.Owner, $want, [StringComparison]::OrdinalIgnoreCase)) ($cf.Owner) }
        Check '09 (c) Owner has the DOMAIN\user shape for every non-empty owner' (@($all | Where-Object { $_.Owner.Length -gt 0 -and $_.Owner -notmatch '^[^\\]+\\[^\\]+$' }).Count -eq 0)
        Check '09 (c) an unknown owner is an empty string (invalid fact, protected), never a guess' (@($noPath | Where-Object { $_.Owner -ne '' }).Count -eq 0)

        # --- (b) the bot protects its own ancestors and itself --------------------------------------------------------------
        Check '09 (b) after Get-ProcessFacts GuardExtraProtectedPids contains the bot itself' (@($script:GuardExtraProtectedPids) -contains $PID)
        $ppid = (Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId
        if ($ppid -and (Get-Process -Id $ppid -ErrorAction SilentlyContinue)) {
            Check '09 (b) ... and its real parent' (@($script:GuardExtraProtectedPids) -contains [int]$ppid) ("ppid=$ppid")
        }
        else { Check '09 (b) ... and its real parent (parent already gone: nothing to check)' $true }
        Check '09 (b) the child of the test is NOT in the protected pids' (-not (@($script:GuardExtraProtectedPids) -contains $childPid))

        $script:GuardExtraProtectedPids = @()
        $rows = @((New-SynRow 6001 0 'root' $t0), (New-SynRow 6002 6001 'mid' $t0.AddMinutes(1)), (New-SynRow $PID 6002 'bot' $t0.AddMinutes(2)), (New-SynRow 6003 6001 'sibling' $t0.AddMinutes(1)), (New-SynRow 6004 $PID 'kid' $t0.AddMinutes(3)))
        $f = Get-SynFacts (New-SynSnap $rows)
        $ex = @($script:GuardExtraProtectedPids)
        Check '09 (b) synthetic chain: root, mid and the bot are protected' (($ex -contains 6001) -and ($ex -contains 6002) -and ($ex -contains $PID)) ($ex -join ',')
        Check '09 (b) synthetic chain: sibling and own child are not' (-not ($ex -contains 6003) -and -not ($ex -contains 6004)) ($ex -join ',')
        $r = Get-Prot (Get-FactFor $f 6002) (New-Cfg)
        Check '09 (b) a fact of an ancestor is protected with reason self' ($r.Protected -eq $true -and $r.Reason -eq 'self') ($r.Reason)
        $r = Get-Prot (Get-FactFor $f 6003) (New-Cfg)
        Check '09 (b) the sibling fact is an ordinary unprotected candidate' ($r.Protected -eq $false) ($r.Reason)

        $script:GuardExtraProtectedPids = @()
        $rows = @((New-SynRow 6020 0 'reused' $t0.AddHours(2)), (New-SynRow 6021 6020 'mid' $t0.AddHours(1)), (New-SynRow $PID 6021 'bot' $t0.AddHours(1.5)))
        $null = Get-SynFacts (New-SynSnap $rows)
        $ex = @($script:GuardExtraProtectedPids)
        Check '09 (b) PID reuse: an "ancestor" that started after its child is not followed' (($ex -contains 6021) -and ($ex -contains $PID) -and -not ($ex -contains 6020)) ($ex -join ',')
        $script:GuardExtraProtectedPids = @()
        $rows = @((New-SynRow 6030 6031 'loopa' $t0), (New-SynRow 6031 6030 'loopb' $t0), (New-SynRow $PID 6030 'bot' $t0))
        $null = Get-SynFacts (New-SynSnap $rows)
        Check '09 (b) a parent cycle terminates' (@($script:GuardExtraProtectedPids) -contains 6030)
        $script:GuardExtraProtectedPids = @()
        $null = Get-SynFacts (New-SynSnap @((New-SynRow 6040 0 'x' $t0)))
        Check '09 (b) snapshot without a row for the bot: the bot itself is still listed' (@($script:GuardExtraProtectedPids) -contains $PID)
        $script:GuardExtraProtectedPids = @()

        # --- (a) ParentAlive is PID-reuse safe ------------------------------------------------------------------------------
        $rows = @(
            (New-SynRow 5101 0 'p1' $t0), (New-SynRow 5102 5101 'alive' $t0.AddHours(1)),
            (New-SynRow 5103 0 'p2' $t0.AddHours(2)), (New-SynRow 5104 5103 'reused' $t0.AddHours(1)),
            (New-SynRow 5105 0 'p3' $t0), (New-SynRow 5106 5105 'sametime' $t0),
            (New-SynRow 5107 5199 'orphan' $t0.AddHours(1)),
            (New-SynRow 5108 5101 'childnostart' $null),
            (New-SynRow 5110 0 'p4' $null), (New-SynRow 5111 5110 'parentnostart' $t0.AddHours(1)),
            (New-SynRow 5112 0 'noparent' $t0.AddHours(1)),
            (New-SynRow 5113 $null 'nullparent' $t0.AddHours(1)),
            (New-SynRow 5114 5114 'selfparent' $t0.AddHours(1))
        )
        $f = Get-SynFacts (New-SynSnap $rows)
        Check '09 (a) parent exists and started first => ParentAlive' ((Get-FactFor $f 5102).ParentAlive -eq $true)
        Check '09 (a) parent started AFTER the child (pid reused) => ParentAlive = $false' ((Get-FactFor $f 5104).ParentAlive -eq $false)
        Check '09 (a) parent and child with the same start time => ParentAlive' ((Get-FactFor $f 5106).ParentAlive -eq $true)
        Check '09 (a) parent pid absent => orphan, ParentAlive = $false' ((Get-FactFor $f 5107).ParentAlive -eq $false)
        Check '09 (a) unknown child start => ParentAlive = $true (never a false orphan)' ((Get-FactFor $f 5108).ParentAlive -eq $true)
        Check '09 (a) unknown parent start => ParentAlive = $true' ((Get-FactFor $f 5111).ParentAlive -eq $true)
        Check '09 (a) parent pid 0 => ParentAlive = $true (unknown, not an orphan)' ((Get-FactFor $f 5112).ParentAlive -eq $true)
        Check '09 (a) null parent pid => ParentAlive = $true' ((Get-FactFor $f 5113).ParentAlive -eq $true)
        Check '09 (a) a process that is its own parent => ParentAlive = $true (nonsense is not an orphan)' ((Get-FactFor $f 5114).ParentAlive -eq $true)
        # real parent (the test) with the child artificially made older than it: the pid looks reused
        $snap = Get-GuardSnapshot -OnlyPid @($childPid)
        $crow = @($snap.Rows | Where-Object { $_.Pid -eq $childPid })[0]
        $prow = @($snap.Rows | Where-Object { $_.Pid -eq $PID })[0]
        Check '09 (a) real snapshot has the child and the test with their creation times' ($null -ne $crow -and $null -ne $prow -and $crow.Created -is [datetime] -and $prow.Created -is [datetime])
        if ($null -ne $crow -and $null -ne $prow) {
            $ff = Get-FactFor (Get-SynFacts $snap @($childPid)) $childPid
            Check '09 (a) real child, real parent => ParentAlive' ($null -ne $ff -and $ff.ParentAlive -eq $true)
            $crow.Created = $prow.Created.AddHours(-1)
            $ff = Get-FactFor (Get-SynFacts $snap @($childPid)) $childPid
            Check '09 (a) real parent pid but older child => the pid was reused => ParentAlive = $false' ($null -ne $ff -and $ff.ParentAlive -eq $false)
        }

        # --- (e) unknown values fail closed ---------------------------------------------------------------------------------
        $one = @((New-SynRow 5201 0 'p' $t0), (New-SynRow 5202 5201 'kid' $t0.AddMinutes(5)))
        $f = Get-FactFor (Get-SynFacts (New-SynSnap $one)) 5202
        Check '09 (e) baseline with everything known and benign: all flags false, ParentAlive true' ($null -ne $f -and ($f.HasVisibleWindow -eq $false) -and ($f.InForeground -eq $false) -and ($f.RecentInput -eq $false) -and ($f.HasAudio -eq $false) -and ($f.IsService -eq $false) -and ($f.Listening -eq $false) -and ($f.InGateTree -eq $false) -and ($f.ParentAlive -eq $true))
        Check '09 (e) baseline fact is an unprotected candidate' ((Get-Prot $f (New-Cfg)).Protected -eq $false) ((Get-Prot $f (New-Cfg)).Reason)
        $unk = @(
            @{ n = 'audio sessions unknown'; o = @{ AudioPids = $null }; f = 'HasAudio' },
            @{ n = 'window list unknown'; o = @{ WindowPids = $null }; f = 'HasVisibleWindow' },
            @{ n = 'foreground unknown'; o = @{ ForegroundPid = $null }; f = 'InForeground' },
            @{ n = 'foreground failure code -1'; o = @{ ForegroundPid = -1 }; f = 'InForeground' },
            @{ n = 'idle time unknown'; o = @{ InputIdleSec = $null }; f = 'RecentInput' },
            @{ n = 'idle time negative (API failure)'; o = @{ InputIdleSec = -1.0 }; f = 'RecentInput' },
            @{ n = 'service list unknown'; o = @{ ServicePids = $null }; f = 'IsService' },
            @{ n = 'listening ports unknown'; o = @{ ListeningPids = $null }; f = 'Listening' },
            @{ n = 'lock file state unknown'; o = @{ LockState = (New-SynLock 'unknown') }; f = 'InGateTree' },
            @{ n = 'lock state object missing'; o = @{ LockState = $null }; f = 'InGateTree' },
            @{ n = 'lock state with a made-up status'; o = @{ LockState = (New-SynLock 'maybe') }; f = 'InGateTree' }
        )
        foreach ($u in $unk) {
            $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one $u.o)) 5202
            # A window flag alone protects only shells (Protect.ps1); every other unknown flag protects any process.
            $needProt = ($u.f -ne 'HasVisibleWindow')
            Check ("09 (e) {0} => {1} = `$true{2}" -f $u.n, $u.f, $(if ($needProt) { ' and protected' } else { '' })) ($null -ne $ff -and $ff.($u.f) -eq $true -and ((-not $needProt) -or (Get-Prot $ff (New-Cfg)).Protected -eq $true))
        }
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ WindowPids = $null; InputIdleSec = 9999.0 })) 5202
        Check '09 (e) window list unknown and long idle: window = $true but RecentInput = $false' ($ff.HasVisibleWindow -eq $true -and $ff.RecentInput -eq $false)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ WindowPids = @(5202); InputIdleSec = 10.0 })) 5202
        Check '09 visible window + input 10 s ago => HasVisibleWindow and RecentInput' ($ff.HasVisibleWindow -eq $true -and $ff.RecentInput -eq $true)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ WindowPids = @(5202); InputIdleSec = 4000.0 })) 5202
        Check '09 visible window + idle 4000 s => window, no RecentInput' ($ff.HasVisibleWindow -eq $true -and $ff.RecentInput -eq $false)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ WindowPids = @(); InputIdleSec = 10.0 })) 5202
        Check '09 no window + recent input elsewhere => RecentInput = $false (input only protects windowed processes)' ($ff.HasVisibleWindow -eq $false -and $ff.RecentInput -eq $false)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ CurrentSession = 3 })) 5202
        Check '09 (e) process in another session than the bot: window and input unknown => $true' ($ff.HasVisibleWindow -eq $true -and $ff.RecentInput -eq $true)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ ForegroundPid = 5202 })) 5202
        Check '09 foreground pid => InForeground' ($ff.InForeground -eq $true)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ ForegroundPid = 5202 })) 5201
        Check '09 the parent of the foreground process is protected too (InForeground)' ($ff.InForeground -eq $true)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ AudioPids = @(5202) })) 5201
        Check '09 the parent of an audio-playing process has HasAudio (helper processes play for their parent)' ($ff.HasAudio -eq $true)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ AudioPids = @(5201) })) 5202
        Check '09 an audio-playing parent does not mark its child' ($ff.HasAudio -eq $false)
        $ff = Get-FactFor (Get-SynFacts (New-SynSnap $one @{ ServicePids = @(5202); ListeningPids = @(5202) })) 5202
        Check '09 service and listening pids are reflected' ($ff.IsService -eq $true -and $ff.Listening -eq $true)
        # listening propagates to ANCESTORS like audio: an orphan launcher whose child listens must be protected
        $lo = @((New-SynRow 5311 424242 'launcher' $t0), (New-SynRow 5312 5311 'server' $t0), (New-SynRow 5313 5312 'leaf' $t0))
        $lf = Get-SynFacts (New-SynSnap $lo @{ ListeningPids = @(5312) })
        Check '09 listening child: the orphan launcher (dead parent) is Listening = $true and protected' ((Get-FactFor $lf 5311).ParentAlive -eq $false -and (Get-FactFor $lf 5311).Listening -eq $true -and (Get-Prot (Get-FactFor $lf 5311) (New-Cfg)).Protected -eq $true)
        Check '09 listening child: the listener itself is Listening, its own child is not' ((Get-FactFor $lf 5312).Listening -eq $true -and (Get-FactFor $lf 5313).Listening -eq $false)
        $lf = Get-SynFacts (New-SynSnap $lo @{ ListeningPids = @(5313) })
        Check '09 listening grandchild: both ancestors are Listening' ((Get-FactFor $lf 5312).Listening -eq $true -and (Get-FactFor $lf 5311).Listening -eq $true)
        $lf = Get-SynFacts (New-SynSnap $lo @{ ListeningPids = @() })
        Check '09 no listener anywhere: nobody is Listening' (@($lf | Where-Object { $_.Listening }).Count -eq 0)
        $lf = Get-SynFacts (New-SynSnap $lo @{ ListeningPids = $null })
        Check '09 listening list unknown: everybody Listening (fail closed, unchanged)' (@($lf | Where-Object { -not $_.Listening }).Count -eq 0)
        $lf = Get-SynFacts (New-SynSnap $lo @{ ListeningPids = @(5312) }) @(5311)
        Check '09 listening propagation also holds for a partial (-OnlyPid) read' ($lf.Count -eq 1 -and $lf[0].Listening -eq $true)
        # shared dead parent
        $sd = @((New-SynRow 5401 777001 'a' $t0), (New-SynRow 5402 777001 'b' $t0), (New-SynRow 5403 777002 'c' $t0), (New-SynRow 5404 5403 'd' $t0))
        $sf = Get-SynFacts (New-SynSnap $sd)
        Check '09 two orphans naming the same dead parent: both SharedDeadParent' ((Get-FactFor $sf 5401).ParentAlive -eq $false -and (Get-FactFor $sf 5401).SharedDeadParent -eq $true -and (Get-FactFor $sf 5402).SharedDeadParent -eq $true)
        Check '09 a lone orphan (its dead parent pid is used by nobody else): SharedDeadParent = $false' ((Get-FactFor $sf 5403).ParentAlive -eq $false -and (Get-FactFor $sf 5403).SharedDeadParent -eq $false)
        Check '09 a process with a live parent: SharedDeadParent = $false' ((Get-FactFor $sf 5404).ParentAlive -eq $true -and (Get-FactFor $sf 5404).SharedDeadParent -eq $false)
        $sf = Get-SynFacts (New-SynSnap $sd) @(5401)
        Check '09 SharedDeadParent is also right in a partial (-OnlyPid) read' ($sf.Count -eq 1 -and $sf[0].SharedDeadParent -eq $true)
        $rw = @((New-SynRow 5301 0 'sysproc' $t0 0), (New-SynRow 5302 0 'noowner' $t0))
        $rw[1].Owner = $null; $rw[1].Path = $null; $rw[1].PrivateMB = $null; $rw[1].CpuSec = $null
        $f = Get-SynFacts (New-SynSnap $rw)
        $nf = Get-FactFor $f 5302
        Check '09 (d) row with null Path/Owner/PrivateMB/CpuSec: fail-closed values, protected' ($null -ne $nf -and $null -eq $nf.Path -and $nf.Owner -ceq '' -and $nf.CpuPct60s -eq 100 -and (Get-Prot $nf (New-Cfg)).Protected -eq $true)
        Check '09 session 0 row => SessionId 0 and protected' ((Get-FactFor $f 5301).SessionId -eq 0 -and (Get-Prot (Get-FactFor $f 5301) (New-Cfg)).Reason -eq 'session_0')

        # --- gate lock (InGateTree) -----------------------------------------------------------------------------------------
        $g = @((New-SynRow 7001 0 'holder' $t0), (New-SynRow 7002 7001 'c' $t0.AddMinutes(1)), (New-SynRow 7003 7002 'gc' $t0.AddMinutes(2)), (New-SynRow 7004 7999 'other' $t0.AddMinutes(1)),
            (New-SynRow 7010 0 'dotnet' $t0), (New-SynRow 7011 7010 'testhostchild' $t0.AddMinutes(1)), (New-SynRow 7012 7011 'deep' $t0.AddMinutes(2)))
        $f = Get-SynFacts (New-SynSnap $g @{ LockState = (New-SynLock 'held' 7001 ([datetime]::UtcNow)) })
        Check '09 lock held: holder and its descendants are in the gate tree' ((Get-FactFor $f 7001).InGateTree -and (Get-FactFor $f 7002).InGateTree -and (Get-FactFor $f 7003).InGateTree)
        Check '09 lock held: unrelated process is not' (-not (Get-FactFor $f 7004).InGateTree)
        Check '09 descendants of a build/test process (dotnet) are in the gate tree, dotnet itself is not' ((Get-FactFor $f 7011).InGateTree -and (Get-FactFor $f 7012).InGateTree -and -not (Get-FactFor $f 7010).InGateTree)
        $f = Get-SynFacts (New-SynSnap $g @{ LockState = (New-SynLock 'held' 7001 ($t0.AddDays(-10).ToUniversalTime())) })
        Check '09 lock held by a pid that started AFTER the lock was written (pid reuse): ignored' (-not (Get-FactFor $f 7001).InGateTree -and -not (Get-FactFor $f 7002).InGateTree)
        $f = Get-SynFacts (New-SynSnap $g @{ LockState = (New-SynLock 'held' 7777 ([datetime]::UtcNow)) })
        Check '09 lock held by a dead pid (stale file): ignored' (-not (Get-FactFor $f 7001).InGateTree -and -not (Get-FactFor $f 7004).InGateTree)
        $f = Get-SynFacts (New-SynSnap $g @{ LockState = (New-SynLock 'held' 7001 $null) })
        Check '09 lock held, timestamp unreadable: holder tree stays protected (fail closed)' ((Get-FactFor $f 7002).InGateTree -eq $true)
        $f = Get-SynFacts (New-SynSnap $g @{ LockState = (New-SynLock 'unknown') })
        Check '09 lock unreadable: everything is in the gate tree' (@($f | Where-Object { -not $_.InGateTree }).Count -eq 0)

        # lock file parsing (throwaway dir, including non-ASCII path, BOM, CRLF, NUL, oversize)
        $ld = New-CaseDir ('-lock' + [char]0x00E8)
        $enc = New-Object System.Text.UTF8Encoding($false)
        $now = [datetime]::UtcNow.ToString('o')
        $lp = Join-Path $ld 'absent.txt'
        Check '09 lock file absent => none' ((Get-GuardLockState $lp).Status -eq 'none')
        $lp = Write-LockFile $ld $enc.GetBytes("1234|$now|C:\work\repo")
        $s = Get-GuardLockState $lp
        Check '09 lock file "pid|time|root" => held, pid and time parsed' ($s.Status -eq 'held' -and $s.HolderPid -eq 1234 -and ($s.HolderTimeUtc -is [datetime]) -and ([math]::Abs(([datetime]::UtcNow - $s.HolderTimeUtc).TotalMinutes) -lt 5)) ("$($s.Status) $($s.HolderPid) $($s.HolderTimeUtc)")
        $lp = Write-LockFile $ld ([byte[]](@(0xEF, 0xBB, 0xBF) + $enc.GetBytes("1234|$now|C:\work\repo`r`nsecond line`r`n")))
        $s = Get-GuardLockState $lp
        Check '09 lock file with BOM and CRLF => held' ($s.Status -eq 'held' -and $s.HolderPid -eq 1234)
        $lp = Write-LockFile $ld $enc.GetBytes("1234|not-a-time|root")
        $s = Get-GuardLockState $lp
        Check '09 lock file with an unreadable time => held, time $null' ($s.Status -eq 'held' -and $null -eq $s.HolderTimeUtc)
        $lp = Write-LockFile $ld $enc.GetBytes("1234|$now|C:\work\$([regex]::Unescape('\u043f'))\repo")
        Check '09 lock file with a non-ASCII root => held' ((Get-GuardLockState $lp).Status -eq 'held')
        foreach ($bad in @(
                @{ n = 'empty file'; b = [byte[]]@() },
                @{ n = 'garbage text'; b = $enc.GetBytes('abc') },
                @{ n = 'not a number'; b = $enc.GetBytes("abc|$now|root") },
                @{ n = 'pid 0'; b = $enc.GetBytes("0|$now|root") },
                @{ n = 'negative pid'; b = $enc.GetBytes("-5|$now|root") },
                @{ n = 'huge pid'; b = $enc.GetBytes("99999999999999999999|$now|root") },
                @{ n = 'NUL byte inside'; b = $enc.GetBytes("12`0" + "34|$now|root") },
                @{ n = 'pid with wildcard'; b = $enc.GetBytes("12*|$now|root") },
                @{ n = 'invalid UTF-8'; b = [byte[]]@(0xFF, 0xFE, 0x31, 0x32, 0x7C) },
                @{ n = 'oversize (1 MB)'; b = $enc.GetBytes('1234|' + ('x' * 1000000)) }
            )) {
            $lp = Write-LockFile $ld $bad.b
            $st = (Get-GuardLockState $lp).Status
            Check ("09 lock file {0} => unknown (fail closed)" -f $bad.n) ($st -eq 'unknown') $st
        }
        $dirAsFile = Join-Path $ld 'adir'; New-Item -ItemType Directory -Force -Path $dirAsFile | Out-Null
        Check '09 lock path is a directory => unknown' ((Get-GuardLockState $dirAsFile).Status -eq 'unknown')
        Check '09 relative lock path => unknown' ((Get-GuardLockState 'lock.txt').Status -eq 'unknown')
        Check '09 lock path with NUL / wildcard => unknown, no exception' (((Get-GuardLockState ("C:\x" + [char]0 + "y")).Status -eq 'unknown') -and ((Get-GuardLockState 'C:\*\lock.txt').Status -eq 'unknown'))

        # real end-to-end with the real child: holder = the test process, so the child is a descendant
        if ($null -ne $cf) {
            $lp = Write-LockFile $ld $enc.GetBytes("$PID|$([datetime]::UtcNow.ToString('o'))|root")
            $ff = Get-FactFor @(Get-ProcessFacts -OnlyPid @($childPid) -LockPath $lp) $childPid
            Check '09 real: the test holds the lock => its child is InGateTree' ($null -ne $ff -and $ff.InGateTree -eq $true)
            $lp = Write-LockFile $ld $enc.GetBytes("$PID|2001-01-01T00:00:00.0000000Z|root")
            $ff = Get-FactFor @(Get-ProcessFacts -OnlyPid @($childPid) -LockPath $lp) $childPid
            Check '09 real: lock written before the holder pid existed (pid reuse) => child is not InGateTree' ($null -ne $ff -and $ff.InGateTree -eq $false)
            $ff = Get-FactFor @(Get-ProcessFacts -OnlyPid @($childPid) -LockPath (Join-Path $ld 'nolock.txt')) $childPid
            Check '09 real: no lock file => child is not InGateTree' ($null -ne $ff -and $ff.InGateTree -eq $false)
            $ff = Get-FactFor @(Get-ProcessFacts -OnlyPid @($childPid) -LockPath 'relative.txt') $childPid
            Check '09 real: unusable lock path => child is InGateTree (fail closed)' ($null -ne $ff -and $ff.InGateTree -eq $true)
        }

        # --- CPU percentage (history based) --------------------------------------------------------------------------------
        $s = New-Samples @()
        Check '09 CPU: old process without history => 100 (unknown, fail closed)' ((Get-GuardCpuPct $s 1000 50 5000 60 4) -eq 100)
        Check '09 CPU: process younger than the window => lifetime average' ([math]::Abs((Get-GuardCpuPct $s 1000 2 40 60 4) - 1.25) -lt 0.001)
        $s = New-Samples @(, @(930, 10))
        Check '09 CPU: busy 60 s window (24 cpu-s on 4 cores in 70 s)' ([math]::Abs((Get-GuardCpuPct $s 1000 34 5000 60 4) - (24 / (70 * 4) * 100)) -lt 0.001)
        Check '09 CPU: idle process => 0' ((Get-GuardCpuPct $s 1000 10 5000 60 4) -eq 0)
        $s = New-Samples @(, @(10, 10))
        Check '09 CPU: only a very old sample (more than twice the window) => 100' ((Get-GuardCpuPct $s 1000 10 5000 60 4) -eq 100)
        $s = New-Samples @(, @(930, 50))
        Check '09 CPU: counter went backwards => 100' ((Get-GuardCpuPct $s 1000 10 5000 60 4) -eq 100)
        $s = New-Samples @(, @(930, 0))
        Check '09 CPU: clamped to 100' ((Get-GuardCpuPct $s 1000 100000 5000 60 4) -eq 100)
        $s = New-Samples @(@(600, 0), @(930, 10), @(990, 10))
        Check '09 CPU: uses the newest sample at least one window old' ((Get-GuardCpuPct $s 1000 10 5000 60 4) -eq 0)
        Clear-GuardFactCaches
        $null = Get-ProcessFacts -OnlyPid @($PID) -LockPath (Join-Path $ld 'nolock.txt')
        Check '09 CPU history is recorded per process between calls' ($script:GuardCpuSamples.Count -ge 1)

        # --- hostile pass ---------------------------------------------------------------------------------------------------
        # 1 malformed
        foreach ($bad in @('text', 42, @{ Rows = @() }, [pscustomobject]@{ Rows = 'x' }, [pscustomobject]@{ Nothing = 1 })) {
            $x = Get-SynFacts $bad
            Check ("09 hostile snapshot [{0}] => no facts, no exception" -f $bad.GetType().Name) ($x.Count -eq 0)
        }
        $junk = New-SynSnap @($null, 'text', 42, @{ Pid = 5 }, [pscustomobject]@{ Pid = 'abc' }, [pscustomobject]@{ Pid = -3 }, (New-SynRow 5401 0 'okrow' $t0))
        $x = Get-SynFacts $junk
        Check '09 junk rows are skipped, the good row survives' ($x.Count -eq 1 -and $x[0].Pid -eq 5401) ("n=$($x.Count) err=$script:LastFactsError")
        # 2 oversize
        $big = New-SynRow 5410 0 'x' $t0
        $big.Name = ('a' * 100000) + '.exe'; $big.Path = 'C:\' + ('b' * 100000) + '.exe'; $big.Owner = ('o' * 100000)
        $x = Get-SynFacts (New-SynSnap @($big))
        Check '09 oversize name/path/owner: fact exists and is protected (invalid)' ($x.Count -eq 1 -and (Get-Prot $x[0] (New-Cfg)).Protected -eq $true)
        $many = @(1..3000 | ForEach-Object { New-SynRow (20000 + $_) 20000 "p$_" $t0.AddMinutes($_ % 100) })
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $x = Get-SynFacts (New-SynSnap $many)
        Check '09 3000 synthetic rows: all converted in under 20 s' ($x.Count -eq 3000 -and $sw.ElapsedMilliseconds -lt 20000) ("n=$($x.Count) ms=$($sw.ElapsedMilliseconds)")
        # 3 wrong arguments
        foreach ($badPid in @('abc', -1, 0, 1.5, @($null), @('x', 'y'))) {
            $x = Get-SynFacts (New-SynSnap $one) $badPid
            Check ("09 -OnlyPid [{0}] => nothing selected, no exception" -f ($badPid -join ',')) ($x.Count -eq 0)
        }
        $x = Get-SynFacts (New-SynSnap $one) @(5202, 'junk')
        Check '09 -OnlyPid mixing a valid and a junk value => only the valid one' ($x.Count -eq 1 -and $x[0].Pid -eq 5202)
        $x = Get-SynFacts (New-SynSnap $one) $null
        Check '09 -OnlyPid $null => all rows' ($x.Count -eq 2)
        # 4 duplicates
        $dup = @((New-SynRow 5501 0 'a' $t0), (New-SynRow 5501 0 'b' $t0), (New-SynRow 5502 5501 'c' $t0.AddMinutes(1)))
        $x = Get-SynFacts (New-SynSnap $dup)
        Check '09 duplicate pid rows => one fact per pid' (@($x | Where-Object { $_.Pid -eq 5501 }).Count -eq 1 -and $x.Count -eq 2)
        # 5 path / encoding abuse in names
        $odd = New-SynRow 5510 0 'x' $t0
        $odd.Name = "evil`0name.exe"; $odd.Path = "C:\Tools\evil`0name.exe"
        $odd2 = New-SynRow 5511 0 'x' $t0
        $odd2.Name = [string][char]0xFEFF + 'bom.exe'; $odd2.Path = 'C:\Tools\..\bom.exe'
        $prog = [regex]::Unescape('\u043f\u0440\u043e\u0433')
        $cyr = New-SynRow 5512 0 $prog $t0
        $cyr.Path = "C:\Users\$([regex]::Unescape('Zo\u00eb'))\$prog.exe"
        $x = Get-SynFacts (New-SynSnap @($odd, $odd2, $cyr))
        Check '09 NUL / BOM / dotdot in name or path => protected' ((Get-Prot (Get-FactFor $x 5510) (New-Cfg)).Protected -eq $true -and (Get-Prot (Get-FactFor $x 5511) (New-Cfg)).Protected -eq $true)
        Check '09 non-ASCII program under a non-ASCII user dir => normal, unprotected candidate' ((Get-Prot (Get-FactFor $x 5512) (New-Cfg)).Protected -eq $false) ((Get-Prot (Get-FactFor $x 5512) (New-Cfg)).Reason)
        Check '09 Name is the image name without .exe' ((Get-FactFor $x 5512).Name -ceq $prog)
    }
    finally {
        if ($null -ne $child) {
            try { if (-not $child.HasExited) { $child.Kill() } } catch { }
            try { $child.WaitForExit(5000) | Out-Null } catch { }
            $child.Dispose()
        }
        $script:GuardExtraProtectedPids = @()
        $script:GuardCurrentUserOverride = $null
    }
}

# ---- Sections 04, 07, 08, 11: cycle, stop, limits, degraded signal (Cycle.ps1) -------------------------------------------
# Everything is driven through injected deps (GetMemory, GetFacts, Stop, Sleep, Now); the only real kills are of fake
# children that the test itself starts (powershell -c Start-Sleep 60) and kills in a finally block.
$script:CycleT0 = [datetime]::new(2026, 10, 17, 12, 0, 0, [DateTimeKind]::Utc)
function New-V([string]$name, [double]$mb, [int]$ProcId) {
    New-Fact @{ Name = $name; Path = "C:\Temp\$name.exe"; Pid = $ProcId; PrivateMB = $mb }
}
function Copy-Fact($f, [hashtable]$o = @{}) {
    $h = [ordered]@{}
    foreach ($p in $f.PSObject.Properties) { $h[$p.Name] = $p.Value }
    foreach ($k in $o.Keys) { $h[$k] = $o[$k] }
    [pscustomobject]$h
}
function Set-Mem($rig, [object[]]$mem) { $rig.Mem = $mem; $rig.MemIdx = 0 }
# A rig = fake clock + scripted memory readings + recorders. Mem items: a number, 'throw', 'null' or a hashtable (returned as is).
# The closures only touch $rig and .NET types (a closure cannot see the script functions of this file).
function New-Rig {
    param([object[]]$Mem, $Facts = @(), [hashtable]$StopMap = @{}, [string]$DefaultStop = 'killed', $Armed = $true, $Catalog = @())
    $rig = @{ T = $script:CycleT0; Mem = $Mem; MemIdx = 0; Facts = @($Facts); FactCalls = 0; Stops = @(); Sleeps = @()
        StopMap = $StopMap; DefaultStop = $DefaultStop; Degraded = @() }
    if ($Facts -is [string]) { $rig.Facts = $Facts }
    $rig.Deps = @{
        GetMemory = {
            $i = [math]::Min($rig.MemIdx, $rig.Mem.Count - 1); $rig.MemIdx = $rig.MemIdx + 1
            $v = $rig.Mem[$i]
            if ($v -is [string] -and $v -ceq 'throw') { throw 'memory boom' }
            if ($v -is [string] -and $v -ceq 'null') { return $null }
            if ($v -is [hashtable]) { return $v }
            @{ UsedPct = $v; FreeMB = 1000.0 }
        }.GetNewClosure()
        GetFacts = {
            $rig.FactCalls = $rig.FactCalls + 1
            if ($rig.Facts -is [string]) { throw 'facts boom' }
            , @($rig.Facts)
        }.GetNewClosure()
        Stop = {
            param($f)
            $rig.Stops = @($rig.Stops) + ('{0}:{1}' -f $f.Name, $f.Pid)
            $r = $rig.StopMap[[string]$f.Name]
            if ($null -eq $r) { $r = $rig.DefaultStop }
            if ($r -ceq 'throw') { throw 'stop boom' }
            $r
        }.GetNewClosure()
        Sleep = { param($ms) $rig.Sleeps = @($rig.Sleeps) + $ms; $rig.T = $rig.T.AddMilliseconds($ms) }.GetNewClosure()
        Now = { $rig.T }.GetNewClosure()
        GetDegraded = { @($rig.Degraded) }.GetNewClosure()
        Catalog = $Catalog
        Armed = $Armed
    }
    $rig
}
function Invoke-Cycles($rig, $cfg, [int]$n, $state = $null) {
    $s = $state
    for ($i = 0; $i -lt $n; $i++) { $s = Invoke-Cycle $s $cfg $rig.Deps; $rig.T = $rig.T.AddSeconds(10) }
    $s
}
function Get-Ev([string]$dir, [string]$type) { @(Read-Events $dir | Where-Object { $_.type -eq $type }) }
function Get-EvTypes([string]$dir) { (@(Read-Events $dir) | ForEach-Object { $_.type }) -join ',' }
function Start-FakeChild {
    $p = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList @('-NoProfile', '-c', 'Start-Sleep 60') -WindowStyle Hidden -PassThru
    Start-Sleep -Milliseconds 1500
    $p
}
function Stop-FakeChild($p) {
    if ($null -eq $p) { return }
    try { if (-not $p.HasExited) { $p.Kill() } } catch { }
    try { $p.WaitForExit(5000) | Out-Null } catch { }
    $p.Dispose()
}
function Start-FakeChildNoWindow {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = (Join-Path $PSHOME 'powershell.exe')
    $psi.Arguments = '-NoProfile -c Start-Sleep 60'
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($psi)
    Start-Sleep -Milliseconds 1500
    $p
}
function Get-RealFact($ProcId, [string]$dir) {
    @(Get-ProcessFacts -OnlyPid @($ProcId) -LockPath (Join-Path $dir 'nolock.txt'))[0]
}

# ---- Section 04: hysteresis, modes, remeasure ----------------------------------------------------------------------
function Invoke-Section04-Cycle {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    try {
        $v1 = New-V 'v1' 900 101; $v2 = New-V 'v2' 700 102; $v3 = New-V 'v3' 500 103
        $kl = @((New-KillEntry 'v1'), (New-KillEntry 'v2'), (New-KillEntry 'v3'))
        $cfg = New-Cfg @{ mode = 'active'; kill_list = $kl }

        # --- hysteresis: 3 consecutive readings ---
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 80, 90, 90) -Facts @($v1, $v2, $v3)
        $s = Invoke-Cycles $rig $cfg 5
        Check '04 hysteresis: 2 high, 1 between thresholds, 2 high => no pressure, no Stop, no facts read, no event' ($rig.Stops.Count -eq 0 -and $rig.FactCalls -eq 0 -and @(Read-Events $d).Count -eq 0) ("stops=$($rig.Stops.Count) facts=$($rig.FactCalls) ev=$(Get-EvTypes $d)")
        Check '04 hysteresis: the counter restarted after the reading between the thresholds (2, not 4)' ($null -ne $s -and $s.HighCount -eq 2) ("count=$($s.HighCount)")
        Set-Mem $rig @(90, 70)
        $s = Invoke-Cycles $rig $cfg 1 $s
        Check '04 hysteresis: the third consecutive high reading starts pressure and closes ONE process' ($rig.Stops.Count -eq 1 -and $rig.Stops[0] -eq 'v1:101') ("stops=$($rig.Stops -join ';')")

        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(80, 80, 80, 80, 80, 80) -Facts @($v1)
        $null = Invoke-Cycles $rig $cfg 6
        Check '04 no action between the thresholds (6 cycles at 80%)' ($rig.Stops.Count -eq 0 -and $rig.FactCalls -eq 0 -and @(Read-Events $d).Count -eq 0)

        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(84.9, 84.9, 84.9, 84.9) -Facts @($v1)
        $null = Invoke-Cycles $rig $cfg 4
        Check '04 84.9% is below the high threshold (never counts)' ($rig.Stops.Count -eq 0 -and @(Read-Events $d).Count -eq 0)

        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(85, 85, 85, 70) -Facts @($v1)
        $null = Invoke-Cycles $rig $cfg 3
        Check '04 exactly the high threshold (85%) counts as high' ($rig.Stops.Count -eq 1)

        # --- event sequence and ram_before / ram_after ---
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 82, 74) -Facts @($v1, $v2, $v3)
        $s = Invoke-Cycles $rig $cfg 3
        Check '04 remeasure after each kill, stop below the low threshold: v1 (900) then v2 (700), v3 untouched' (($rig.Stops -join ';') -eq 'v1:101;v2:102') ("stops=$($rig.Stops -join ';')")
        Check '04 the 3 s wait before every remeasure (kill_wait_seconds)' (($rig.Sleeps -join ',') -eq '3000,3000') ("sleeps=$($rig.Sleeps -join ',')")
        Check '04 event order: pressure_on, killed, killed, pressure_off' ((Get-EvTypes $d) -eq 'pressure_on,killed,killed,pressure_off') (Get-EvTypes $d)
        $k = @(Get-Ev $d 'killed')
        Check '04 killed event: name/pid/path/level/mb/ram_before/ram_after of the first kill' ($k.Count -eq 2 -and $k[0].name -eq 'v1' -and $k[0].pid -eq 101 -and $k[0].path -eq 'C:\Temp\v1.exe' -and $k[0].level -eq 'A' -and $k[0].mb -eq 900 -and $k[0].ram_before -eq 90 -and $k[0].ram_after -eq 82) ($k | ConvertTo-Json -Compress)
        Check '04 second kill: ram 82 -> 74' ($k.Count -eq 2 -and $k[1].ram_before -eq 82 -and $k[1].ram_after -eq 74)
        Check '04 pressure ended (state)' ($s.Pressure -eq $false)

        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 75) -Facts @($v1, $v2, $v3)
        $s = Invoke-Cycles $rig $cfg 3
        Check '04 stop exactly at the low threshold (75% <= low)' ($rig.Stops.Count -eq 1 -and $s.Pressure -eq $false)
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 75.1, 75) -Facts @($v1, $v2, $v3)
        $null = Invoke-Cycles $rig $cfg 3
        Check '04 75.1% is still above the low threshold: one more kill' ($rig.Stops.Count -eq 2)

        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 88, 87, 86) -Facts @($v1, $v2, $v3)
        $s = Invoke-Cycles $rig $cfg 3
        Check '04 remeasure never skipped: memory stays high => all 3 victims closed, then it stops (no loop)' ($rig.Stops.Count -eq 3 -and $s.Pressure -eq $true) ("stops=$($rig.Stops.Count)")
        $n = $rig.Stops.Count
        Set-Mem $rig @(86)
        $s = Invoke-Cycles $rig $cfg 1 $s
        Check '04 still in pressure next cycle between the thresholds: no process is hit twice (cooldown)' ($rig.Stops.Count -eq $n)
        Set-Mem $rig @(70)
        $s = Invoke-Cycles $rig $cfg 1 $s
        Check '04 pressure_off when the reading falls to the low threshold' ($s.Pressure -eq $false -and @(Get-Ev $d 'pressure_off').Count -eq 1)

        # --- modes ---
        foreach ($mode in 'dryrun', 'observe') {
            $d = New-CaseDir; Use-DataDir $d
            $c2 = New-Cfg @{ mode = $mode; kill_list = $kl }
            $rig = New-Rig -Mem @(90, 90, 90, 90) -Facts @($v1, $v2, $v3)
            $s = Invoke-Cycles $rig $c2 3
            $w = @(Get-Ev $d 'would_kill')
            Check "04 $mode : Stop is never called" ($rig.Stops.Count -eq 0 -and @(Get-Ev $d 'killed').Count -eq 0)
            Check "04 $mode : exactly one would_kill for the first victim, reason = $mode" ($w.Count -eq 1 -and $w[0].name -eq 'v1' -and $w[0].reason -eq $mode -and $w[0].pid -eq 101) ($w | ConvertTo-Json -Compress)
            $s = Invoke-Cycles $rig $c2 1 $s
            $w = @(Get-Ev $d 'would_kill')
            Check "04 $mode : the next cycle lists the next victim once (no flood on the same one)" ($w.Count -eq 2 -and $w[1].name -eq 'v2') ("n=$($w.Count)")
            Check "04 $mode : no sleep, no remeasure loop" ($rig.Sleeps.Count -eq 0)
        }

        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90) -Facts @($v1) -Armed $false
        $null = Invoke-Cycles $rig $cfg 3
        $w = @(Get-Ev $d 'would_kill')
        Check '04 active WITHOUT -Arm: nothing closed, would_kill(not_armed)' ($rig.Stops.Count -eq 0 -and $w.Count -eq 1 -and $w[0].reason -eq 'not_armed') ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90) -Facts @($v1)
        $rig.Deps.Remove('Armed')
        $null = Invoke-Cycles $rig $cfg 3
        Check '04 active with no Armed dep at all: nothing closed (default is not armed)' ($rig.Stops.Count -eq 0)
        $bi = 0
        foreach ($bad in @('true', 1, 'yes', @($true), $null, 0)) {
            $bi++
            $d = New-CaseDir; Use-DataDir $d
            $rig = New-Rig -Mem @(90, 90, 90) -Facts @($v1) -Armed $bad
            $null = Invoke-Cycles $rig $cfg 3
            Check ("04 Armed variant #{0} is not the boolean true => nothing closed" -f $bi) ($rig.Stops.Count -eq 0)
        }
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
        $null = Invoke-Cycles $rig $cfg 3
        Check '04 active + Armed: closes' ($rig.Stops.Count -eq 1)

        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllText((Join-Path $d 'ram-guard.off'), '')
        $rig = New-Rig -Mem @(90, 90, 90) -Facts @($v1)
        $null = Invoke-Cycles $rig $cfg 3
        $w = @(Get-Ev $d 'would_kill')
        Check '04 ram-guard.off present: observation only (would_kill off_file), nothing closed' ($rig.Stops.Count -eq 0 -and $w.Count -eq 1 -and $w[0].reason -eq 'off_file') ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
        $d = New-CaseDir; Use-DataDir $d
        New-Item -ItemType Directory -Force -Path (Join-Path $d 'ram-guard.off') | Out-Null
        $rig = New-Rig -Mem @(90, 90, 90) -Facts @($v1)
        $null = Invoke-Cycles $rig $cfg 3
        Check '04 ram-guard.off as a directory still counts as off (fail closed)' ($rig.Stops.Count -eq 0)
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90) -Facts @($v1)
        $rig.Deps['IsOff'] = { throw 'off check boom' }
        $null = Invoke-Cycles $rig $cfg 3
        Check '04 the off check itself failing counts as off (fail closed)' ($rig.Stops.Count -eq 0)

        $bi = 0
        foreach ($badMode in @('ACTIVE', 'Active ', 'kill', '', $null)) {
            $bi++
            $d = New-CaseDir; Use-DataDir $d
            $c3 = New-Cfg @{ kill_list = $kl }
            $c3.mode = $badMode
            $rig = New-Rig -Mem @(90, 90, 90) -Facts @($v1)
            $null = Invoke-Cycles $rig $c3 3
            Check ("04 invalid mode variant #{0} => never closes" -f $bi) ($rig.Stops.Count -eq 0)
        }

        # --- a protected / unlisted process is never offered to Stop ---
        $d = New-CaseDir; Use-DataDir $d
        $fg = New-V 'v1' 900 101; $fg.InForeground = $true
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($fg, (New-V 'unknown' 800 110))
        $null = Invoke-Cycles $rig $cfg 3
        Check '04 foreground process and a process not in kill_list/catalog are not victims' ($rig.Stops.Count -eq 0)
    }
    finally {
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 07: Stop-Victim identity and real kill of a fake child ------------------------------------------------
function Invoke-Section07-Stop {
    $script:GuardCurrentUserOverride = $null
    $script:GuardExtraProtectedPids = @()
    $c1 = $null; $c2 = $null; $c3 = $null; $c4 = $null
    $oldWait = $script:GuardStopWaitMs
    try {
        $d = New-CaseDir; Use-DataDir $d
        $lock = Join-Path $d 'nolock.txt'
        $cfg = New-GuardDefaultConfig
        $c1 = Start-FakeChild
        $f = Get-RealFact $c1.Id $d
        Check '07 setup: the fake child has a valid, unprotected fact' ($null -ne $f -and (Get-GuardFactProblem $f) -eq '' -and -not (Test-Protected $f $cfg).Protected) ("reason=$((Test-Protected $f $cfg).Reason)")

        # identity: StartTime differs (recycled pid)
        $r = Stop-Victim (Copy-Fact $f @{ StartTime = $f.StartTime.AddHours(1) }) -Config $cfg -LockPath $lock
        Check '07 pid with another StartTime (+1 h) => identity_changed, NOT killed' ($r -eq 'identity_changed' -and -not $c1.HasExited) ("r=$r")
        $r = Stop-Victim (Copy-Fact $f @{ StartTime = $f.StartTime.AddSeconds(1) }) -Config $cfg -LockPath $lock
        Check '07 StartTime differing by only 1 s => identity_changed, NOT killed' ($r -eq 'identity_changed' -and -not $c1.HasExited) ("r=$r")
        $r = Stop-Victim (Copy-Fact $f @{ StartTime = $f.StartTime.AddMinutes(-5) }) -Config $cfg -LockPath $lock
        Check '07 StartTime earlier => identity_changed' ($r -eq 'identity_changed' -and -not $c1.HasExited)
        $r = Stop-Victim (Copy-Fact $f @{ Name = 'othername' }) -Config $cfg -LockPath $lock
        Check '07 another name on the same pid => identity_changed, NOT killed' ($r -eq 'identity_changed' -and -not $c1.HasExited) ("r=$r")
        $r = Stop-Victim (Copy-Fact $f @{ Path = 'C:\Temp\other.exe' }) -Config $cfg -LockPath $lock
        Check '07 another path on the same pid => identity_changed, NOT killed' ($r -eq 'identity_changed' -and -not $c1.HasExited) ("r=$r")

        # second layer: the process handle's own start time (both facts agree on a wrong StartTime)
        $shiftFact = Copy-Fact $f @{ StartTime = $f.StartTime.AddSeconds(3) }
        $rd = { param($x) , @($shiftFact) }.GetNewClosure()
        $r = Stop-Victim $shiftFact -Config $cfg -ReadFacts $rd
        Check '07 handle start time checked independently of the facts => identity_changed, NOT killed' ($r -eq 'identity_changed' -and -not $c1.HasExited) ("r=$r")

        # re-run of Test-Protected on the FRESH fact (injected reader, real child, nothing may be killed)
        foreach ($case in @(
                @{ n = 'foreground'; o = @{ InForeground = $true } }, @{ n = 'audio'; o = @{ HasAudio = $true } },
                @{ n = 'service'; o = @{ IsService = $true } }, @{ n = 'listening'; o = @{ Listening = $true } },
                @{ n = 'recent input'; o = @{ RecentInput = $true } }, @{ n = 'gate tree'; o = @{ InGateTree = $true } },
                @{ n = 'session 0'; o = @{ SessionId = 0 } }, @{ n = 'other user'; o = @{ Owner = 'OTHERPC\someone' } }
            )) {
            $freshFact = Copy-Fact $f $case.o
            $rd = { param($x) , @($freshFact) }.GetNewClosure()
            $r = Stop-Victim $f -Config $cfg -ReadFacts $rd
            Check ("07 fresh fact became protected ({0}) => protected, NOT killed" -f $case.n) ($r -eq 'protected' -and -not $c1.HasExited) ("r=$r")
        }
        $freshFact = Copy-Fact $f @{ Path = $null }
        $rd = { param($x) , @($freshFact) }.GetNewClosure()
        $r = Stop-Victim $f -Config $cfg -ReadFacts $rd
        Check '07 fresh path unreadable => not killed' ($r -ne 'killed' -and -not $c1.HasExited) ("r=$r")
        $rd = { param($x) , @() }
        $r = Stop-Victim $f -Config $cfg -ReadFacts $rd
        Check '07 no fresh fact but the process is alive => failed, NOT killed' ($r -eq 'failed' -and -not $c1.HasExited) ("r=$r")
        $rd = { param($x) throw 'reader boom' }
        $r = Stop-Victim $f -Config $cfg -ReadFacts $rd
        Check '07 fresh read throws => failed, NOT killed, no exception' ($r -eq 'failed' -and -not $c1.HasExited) ("r=$r")
        $rd = { param($x) , @($x, $x) }
        $r = Stop-Victim $f -Config $cfg -ReadFacts $rd
        Check '07 ambiguous fresh read (two facts for one pid) => failed, NOT killed' ($r -eq 'failed' -and -not $c1.HasExited) ("r=$r")

        # never: deny list, the bot itself, extra protected pids, missing config
        $r = Stop-Victim (Copy-Fact $f @{ Name = 'explorer' }) -Config $cfg
        Check '07 deny-listed name => protected before anything else' ($r -eq 'protected' -and -not $c1.HasExited)
        $r = Stop-Victim (Copy-Fact $f @{ Pid = $PID }) -Config $cfg
        Check '07 the bot own pid => protected' ($r -eq 'protected')
        $script:GuardExtraProtectedPids = @($c1.Id)
        $r = Stop-Victim $f -Config $cfg -LockPath $lock
        Check '07 pid in GuardExtraProtectedPids => protected, NOT killed' ($r -eq 'protected' -and -not $c1.HasExited) ("r=$r")
        $script:GuardExtraProtectedPids = @()
        $r = Stop-Victim $f -LockPath $lock
        Check '07 no config => not killed (fail closed)' ($r -ne 'killed' -and -not $c1.HasExited) ("r=$r")
        $r = Stop-Victim $f -Config 'garbage' -LockPath $lock
        Check '07 garbage config => not killed' ($r -ne 'killed' -and -not $c1.HasExited)

        # hostile facts
        $bi = 0
        foreach ($bad in @($null, 'text', 42, @{ Pid = 5 }, (Copy-Fact $f @{ Pid = 'abc' }), (Copy-Fact $f @{ Pid = -1 }), (Copy-Fact $f @{ Pid = 0 }), (Copy-Fact $f @{ Name = "ev`0il" }),
                (Copy-Fact $f @{ Path = "C:\x`0.exe" }), (Copy-Fact $f @{ StartTime = 'yesterday' }))) {
            $bi++
            $r = 'THREW'
            try { $r = Stop-Victim $bad -Config $cfg } catch { $r = 'THREW' }
            Check ("07 hostile fact variant #{0} => no kill, no exception" -f $bi) ($r -ne 'killed' -and $r -ne 'THREW' -and -not $c1.HasExited) ("r=$r")
        }

        # gone: a pid that does not exist, and a process that exited after the fact was read
        $r = Stop-Victim (Copy-Fact $f @{ Pid = 2100000001 }) -Config $cfg
        Check '07 non-existent pid => gone' ($r -eq 'gone') ("r=$r")
        $c2 = Start-FakeChild
        $f2 = Get-RealFact $c2.Id $d
        Stop-FakeChild $c2; $c2 = $null
        $r = Stop-Victim $f2 -Config $cfg -LockPath $lock
        Check '07 process exited between selection and stop => gone' ($r -eq 'gone') ("r=$r")

        Check '07 the first fake child survived every refusal above' (-not $c1.HasExited)

        # real kill of a fake child: gentle close first, forced only after the wait
        $c3 = Start-FakeChild
        $f3 = Get-RealFact $c3.Id $d
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $r = Stop-Victim $f3 -Config $cfg -LockPath $lock
        $ms = $sw.ElapsedMilliseconds
        Check '07 real kill of the fake child => killed, process gone' ($r -eq 'killed' -and $c3.WaitForExit(3000)) ("r=$r exited=$($c3.HasExited)")
        Check '07 gentle close was tried first; a forced kill only after the 5 s wait' (($script:GuardLastStopPath -ceq 'gentle') -or (($script:GuardLastStopPath -ceq 'forced') -and $ms -ge 4500)) ("path=$($script:GuardLastStopPath) ms=$ms")
        $r = Stop-Victim $f3 -Config $cfg -LockPath $lock
        Check '07 stopping it again => gone' ($r -eq 'gone') ("r=$r")

        # --- round 1: MayAct gate (item 3), fresh level (item 6), one handle (item 5) ---
        $none = @()
        foreach ($case in @(@{ n = 'false'; b = { $false } }, @{ n = 'integer 1'; b = { 1 } }, @{ n = 'string True'; b = { 'True' } }, @{ n = 'null'; b = { $null } },
                @{ n = 'throws'; b = { throw 'gate boom' } }, @{ n = 'not a script block'; b = 'yes' })) {
            $r = Stop-Victim $f -Config $cfg -LockPath $lock -MayAct $case.b
            Check ("07 MayAct {0} => not_allowed, NOT killed" -f $case.n) ($r -eq 'not_allowed' -and -not $c1.HasExited) ("r=$r")
        }
        $r = Stop-Victim $f -Config $cfg -LockPath $lock -Catalog $none -Level 'A'
        Check '07 level A requested but the fresh fact has no level (not in kill_list) => protected, NOT killed' ($r -eq 'protected' -and -not $c1.HasExited) ("r=$r")
        $cfgKl = New-Cfg @{ kill_list = @(New-KillEntry $f.Name) }
        $r = Stop-Victim $f -Config $cfgKl -LockPath $lock -Catalog $none -Level 'B'
        Check '07 level B requested but the fresh level is A => protected, NOT killed' ($r -eq 'protected' -and -not $c1.HasExited) ("r=$r")
        $r = Stop-Victim $f -Config $cfgKl -LockPath $lock -Catalog $none -Level 'C'
        Check '07 level C requested but the fresh level is A => protected, NOT killed' ($r -eq 'protected' -and -not $c1.HasExited) ("r=$r")

        # one process handle for the whole Stop-Victim (structural: the source reads $proc.Handle once and kills through $proc)
        $cySrc = [IO.File]::ReadAllText((Join-Path $scripts 'ram-guard\Cycle.ps1'))
        $svm = [regex]::Match($cySrc, '(?s)function Stop-Victim \{.*?\r?\n\}\r?\n')
        Check '07 Stop-Victim reads $proc.Handle exactly once and kills through the same $proc' ($svm.Success -and [regex]::Matches($svm.Value, '\$proc\.Handle\b').Count -eq 1 -and $svm.Value.Contains('$proc.Kill()') -and $svm.Value.Contains('GetProcessById')) ("matched=$($svm.Success)")

        # the gate is asked again right before the forced kill (a child WITHOUT a console window, so the gentle close cannot work)
        $c4 = Start-FakeChildNoWindow
        $f4 = Get-RealFact $c4.Id $d
        Check '07 setup: the windowless fake child has a valid, unprotected fact' ($null -ne $f4 -and (Get-GuardFactProblem $f4) -eq '' -and -not (Test-Protected $f4 $cfg).Protected) ("reason=$((Test-Protected $f4 $cfg).Reason)")
        $script:GuardStopWaitMs = 300
        $script:MaN = 0
        $late = { $script:MaN = $script:MaN + 1; ($script:MaN -lt 2) }
        $r = Stop-Victim $f4 -Config $cfg -LockPath $lock -MayAct $late
        Check '07 gate open at the start but closed during the gentle wait => not_allowed, the forced kill is NOT done' ($r -eq 'not_allowed' -and $script:MaN -eq 2 -and -not $c4.HasExited) ("r=$r asked=$($script:MaN) exited=$($c4.HasExited)")
        $script:MaN = 0
        $always = { $script:MaN = $script:MaN + 1; $true }
        $cfgKl4 = New-Cfg @{ kill_list = @(New-KillEntry $f4.Name) }
        $r = Stop-Victim $f4 -Config $cfgKl4 -LockPath $lock -Catalog $none -Level 'A' -MayAct $always
        Check '07 positive control: level A still A, gate open twice => killed by the forced path, gate asked twice' ($r -eq 'killed' -and $script:MaN -eq 2 -and $script:GuardLastStopPath -ceq 'forced' -and $c4.WaitForExit(3000)) ("r=$r asked=$($script:MaN) path=$($script:GuardLastStopPath)")
        $script:GuardStopWaitMs = $oldWait
    }
    finally {
        Stop-FakeChild $c1; Stop-FakeChild $c2; Stop-FakeChild $c3; Stop-FakeChild $c4
        $script:GuardStopWaitMs = $oldWait
        $script:GuardExtraProtectedPids = @()
        $script:GuardCurrentUserOverride = $null
    }
}

# ---- Section 08: cooldown, hourly limit, errors, state.json, hostile deps ---------------------------------------------
function Invoke-Section08-Limits {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    try {
        $v1 = New-V 'v1' 900 101; $v2 = New-V 'v2' 700 102; $v3 = New-V 'v3' 500 103
        $kl = @((New-KillEntry 'v1'), (New-KillEntry 'v2'), (New-KillEntry 'v3'))
        $cfg = New-Cfg @{ mode = 'active'; kill_list = $kl }

        # --- cooldown 10 min per name ---
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 88, 70) -Facts @($v1, $v2)
        $s = Invoke-Cycles $rig $cfg 3
        Check '08 cooldown setup: v1 and v2 closed' (($rig.Stops -join ';') -eq 'v1:101;v2:102')
        Check '08 cooldown recorded per name (state)' ($s.Cooldown.ContainsKey('v1') -and $s.Cooldown.ContainsKey('v2'))
        $relaunched = New-V 'v1' 950 201
        $rig.Facts = @($relaunched, $v3)
        $rig.T = $rig.T.AddMinutes(5)
        Set-Mem $rig @(90, 90, 90, 70)
        $s = Invoke-Cycles $rig $cfg 3 $s
        Check '08 a relaunched process of the same name 5 min later is left alone, the next victim is closed' (($rig.Stops -join ';') -eq 'v1:101;v2:102;v3:103') ("stops=$($rig.Stops -join ';')")
        $sk = @(Get-Ev $d 'skipped' | Where-Object { $_.name -eq 'v1' -and $_.reason -eq 'cooldown' })
        Check '08 the cooldown skip is reported (once)' ($sk.Count -eq 1) ("n=$($sk.Count)")
        $rig.T = $rig.T.AddMinutes(11)
        $rig.Facts = @($relaunched)
        Set-Mem $rig @(90, 90, 90, 70)
        $s = Invoke-Cycles $rig $cfg 3 $s
        Check '08 after the 10 min cooldown the name can be closed again' ($rig.Stops.Count -eq 4 -and $rig.Stops[3] -eq 'v1:201') ("stops=$($rig.Stops -join ';')")

        # same name twice in one cycle: only the first is closed
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 88, 88) -Facts @((New-V 'v1' 900 101), (New-V 'v1' 800 105))
        $null = Invoke-Cycles $rig $cfg 3
        Check '08 two processes with the same name in one cycle: only one is closed' ($rig.Stops.Count -eq 1)

        # --- max 6 kills / hour ---
        $d = New-CaseDir; Use-DataDir $d
        $many = @(1..9 | ForEach-Object { New-V "n$_" (1000 - $_) (300 + $_) })
        $klMany = @(1..9 | ForEach-Object { New-KillEntry "n$_" })
        $cfgMany = New-Cfg @{ mode = 'active'; kill_list = $klMany }
        $rig = New-Rig -Mem @(95) -Facts $many
        $s = Invoke-Cycles $rig $cfgMany 3
        Check '08 at most 6 kills per hour even when memory stays high' ($rig.Stops.Count -eq 6 -and $s.Kills.Count -eq 6) ("stops=$($rig.Stops.Count) kills=$($s.Kills.Count)")
        $lim = @(Get-Ev $d 'skipped' | Where-Object { $_.reason -eq 'hourly_limit' })
        Check '08 the hourly limit is reported once' ($lim.Count -eq 1) ("n=$($lim.Count)")
        $s = Invoke-Cycles $rig $cfgMany 5 $s
        Check '08 further cycles within the hour: still 6, still one report' ($rig.Stops.Count -eq 6 -and @(Get-Ev $d 'skipped' | Where-Object { $_.reason -eq 'hourly_limit' }).Count -eq 1) ("stops=$($rig.Stops.Count)")
        $rig.T = $rig.T.AddMinutes(61)
        $s = Invoke-Cycles $rig $cfgMany 1 $s
        Check '08 61 min later the window slid: kills allowed again' ($rig.Stops.Count -gt 6) ("stops=$($rig.Stops.Count)")

        $d = New-CaseDir; Use-DataDir $d
        $c0 = New-Cfg @{ mode = 'active'; kill_list = $klMany }
        $c0.thresholds.max_kills_per_hour = 2
        $rig = New-Rig -Mem @(95) -Facts $many
        $null = Invoke-Cycles $rig $c0 3
        Check '08 max_kills_per_hour comes from the config (2)' ($rig.Stops.Count -eq 2)
        $d = New-CaseDir; Use-DataDir $d
        $c0.thresholds.max_kills_per_hour = 0
        $rig = New-Rig -Mem @(95) -Facts $many
        $null = Invoke-Cycles $rig $c0 3
        Check '08 max_kills_per_hour = 0 => never closes' ($rig.Stops.Count -eq 0)
        $d = New-CaseDir; Use-DataDir $d
        $c0.thresholds.max_kills_per_hour = 6; $c0.thresholds.cooldown_minutes = 30; $c0.kill_list = $kl
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
        $s = Invoke-Cycles $rig $c0 3
        $expect = $script:CycleT0.AddSeconds(20).AddMinutes(30).Ticks
        Check '08 cooldown_minutes comes from the config (30)' ($s.Cooldown.ContainsKey('v1') -and [math]::Abs([double]$s.Cooldown['v1'] - [double]$expect) -lt 100000000) ("until=$($s.Cooldown['v1']) expect=$expect")

        # --- errors on one process: cooldown, the cycle continues ---
        foreach ($res in 'failed', 'throw', 'weird') {
            $d = New-CaseDir; Use-DataDir $d
            $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1, $v2) -StopMap @{ v1 = $res }
            $s = Invoke-Cycles $rig $cfg 3
            Check "08 Stop result '$res' on v1: kill_failed event, v1 in cooldown, v2 still closed" (($rig.Stops -join ';') -eq 'v1:101;v2:102' -and @(Get-Ev $d 'kill_failed' | Where-Object { $_.name -eq 'v1' }).Count -eq 1 -and $s.Cooldown.ContainsKey('v1')) ("stops=$($rig.Stops -join ';') ev=$(Get-EvTypes $d)")
            Check "08 Stop result '$res': a failed attempt does not use the hourly budget" ($s.Kills.Count -eq 1) ("kills=$($s.Kills.Count)")
        }
        foreach ($res in 'identity_changed', 'gone', 'protected') {
            $d = New-CaseDir; Use-DataDir $d
            $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1, $v2) -StopMap @{ v1 = $res }
            $s = Invoke-Cycles $rig $cfg 3
            $sk = @(Get-Ev $d 'skipped' | Where-Object { $_.name -eq 'v1' -and $_.reason -eq $res })
            Check "08 Stop result '$res': skipped event, no kill_failed, next victim closed" (($rig.Stops -join ';') -eq 'v1:101;v2:102' -and $sk.Count -eq 1 -and @(Get-Ev $d 'kill_failed').Count -eq 0) ("ev=$(Get-EvTypes $d)")
        }
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1, $v1)
        $null = Invoke-Cycles $rig $cfg 3
        Check '08 duplicate fact (same pid and start) is closed once' ($rig.Stops.Count -eq 1)

        # --- state.json ---
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
        $s = Invoke-Cycles $rig $cfg 3
        $sp = Join-Path $d 'state.json'
        Check '08 state.json written' ([IO.File]::Exists($sp))
        $tmp = @(Get-ChildItem -LiteralPath $d -Force | Where-Object { $_.Name -like '*.tmp' })
        Check '08 state.json written atomically (no temp file left behind)' ($tmp.Count -eq 0) (($tmp | ForEach-Object { $_.Name }) -join ',')
        $raw = [IO.File]::ReadAllBytes($sp)
        Check '08 state.json is UTF-8 without BOM and valid JSON' (-not ($raw.Length -ge 3 -and $raw[0] -eq 0xEF) -and $null -ne ($utf8.GetString($raw) | ConvertFrom-Json))
        $now = $rig.T
        $s2 = Read-GuardState $sp $now
        Check '08 state round trip: kills and cooldown survive a restart' ($s2.Kills.Count -eq 1 -and $s2.Cooldown.ContainsKey('v1') -and [string]$s2.ReadProblem -eq '') ("kills=$($s2.Kills.Count) problem=$($s2.ReadProblem)")
        $rig.Facts = @((New-V 'v1' 900 150), $v2)
        Set-Mem $rig @(90, 90, 90, 70)
        $n0 = $rig.Stops.Count
        $null = Invoke-Cycles $rig $cfg 3 $s2
        Check '08 cooldown is honoured after a restart (state from disk): v1 skipped, v2 closed' ((@($rig.Stops)[-1]) -eq 'v2:102' -and $rig.Stops.Count -eq $n0 + 1) ("stops=$($rig.Stops -join ';')")

        $fresh = Read-GuardState (Join-Path $d 'nope.json') $now
        Check '08 missing state.json => fresh state, no problem' ($fresh.Kills.Count -eq 0 -and [string]$fresh.ReadProblem -eq '')
        $uni = [regex]::Unescape('\u043f\u0440\u043e\u0433')
        $st = New-GuardState
        $st.Cooldown[$uni] = $now.AddMinutes(5).Ticks
        $ok = Write-GuardState $st (Join-Path $d 'uni-state.json')
        $back = Read-GuardState (Join-Path $d 'uni-state.json') $now
        Check '08 non-ASCII name in the cooldown map round-trips' ($ok -eq $true -and $back.Cooldown.ContainsKey($uni.ToLowerInvariant()) -and [string]$back.ReadProblem -eq '') ("problem=$($back.ReadProblem)")
        $bomPath = Join-Path $d 'bom-state.json'
        $crlf = [IO.File]::ReadAllText($sp, $utf8) -replace "`n", "`r`n"
        [IO.File]::WriteAllBytes($bomPath, ([byte[]]@(0xEF, 0xBB, 0xBF) + [byte[]]$utf8.GetBytes($crlf)))
        $bom = Read-GuardState $bomPath $now
        Check '08 BOM + CRLF state.json parses' ([string]$bom.ReadProblem -eq '' -and $bom.Kills.Count -ge 1 -and $bom.Cooldown.ContainsKey('v1')) ("problem=$($bom.ReadProblem)")

        # corrupt / hostile state files: blocked for an hour, never "allow"
        $nowIso = $now.ToString('o')
        $badStates = @(
            @{ n = 'garbage'; b = $utf8.GetBytes('this is not json') },
            @{ n = 'empty file'; b = [byte[]]@() },
            @{ n = 'NUL byte'; b = $utf8.GetBytes("{`"version`":1}`0") },
            @{ n = 'invalid UTF-8'; b = [byte[]]@(0xFF, 0xFE, 0x7B, 0x7D) },
            @{ n = 'JSON array'; b = $utf8.GetBytes('[1,2,3]') },
            @{ n = 'oversize (2 MB)'; b = $utf8.GetBytes('{"version":1,"x":"' + ('a' * 2097152) + '"}') },
            @{ n = 'unknown key'; b = $utf8.GetBytes('{"version":1,"evil":1}') },
            @{ n = 'kills as a string'; b = $utf8.GetBytes('{"version":1,"kills":"now"}') },
            @{ n = 'bad kill date'; b = $utf8.GetBytes('{"version":1,"kills":["yesterday"]}') },
            @{ n = 'cooldown date in 2099'; b = $utf8.GetBytes('{"version":1,"cooldown":{"v1":"2099-01-01T00:00:00.0000000Z"}}') },
            @{ n = 'cooldown name with wildcard'; b = $utf8.GetBytes("{`"version`":1,`"cooldown`":{`"v*`":`"$nowIso`"}}") },
            @{ n = 'wrong version'; b = $utf8.GetBytes('{"version":99}') },
            @{ n = 'high_count negative'; b = $utf8.GetBytes('{"version":1,"high_count":-4}') }
        )
        foreach ($b in $badStates) {
            $p = Join-Path $d 'bad-state.json'
            [IO.File]::WriteAllBytes($p, [byte[]]$b.b)
            $bs = Read-GuardState $p $now
            Check ("08 hostile state.json [{0}] => problem set, kills blocked for the hour" -f $b.n) ([string]$bs.ReadProblem -ne '' -and $bs.Kills.Count -ge 60) ("problem=[$($bs.ReadProblem)] kills=$($bs.Kills.Count)")
        }
        $dirState = Join-Path $d 'dir-state'; New-Item -ItemType Directory -Force -Path $dirState | Out-Null
        $bs = Read-GuardState $dirState $now
        Check '08 state.json path is a directory => problem, blocked' ([string]$bs.ReadProblem -ne '' -and $bs.Kills.Count -ge 60)
        $bs = Read-GuardState ("C:\x" + [char]0 + "y") $now
        Check '08 state path with NUL => problem, blocked, no exception' ([string]$bs.ReadProblem -ne '')

        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllText((Join-Path $d 'state.json'), 'garbage')
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
        $s = Invoke-Cycles $rig $cfg 3
        Check '08 corrupt state.json on disk (first call reads it) => the cycle does not close anything' ($rig.Stops.Count -eq 0)
        Check '08 corrupt state => degraded(state_unreadable) reported once' (@(Get-Ev $d 'degraded' | Where-Object { $_.reason -eq 'state_unreadable' -and $_.outcome -eq 'appeared' }).Count -eq 1) (Get-EvTypes $d)
        $rig.T = $rig.T.AddMinutes(62)
        Set-Mem $rig @(90, 90, 90, 70)
        $s = Invoke-Cycles $rig $cfg 3 $s
        Check '08 after the blocked hour the bot works again and the degraded state clears' ($rig.Stops.Count -eq 1 -and @(Get-Ev $d 'degraded' | Where-Object { $_.reason -eq 'state_unreadable' -and $_.outcome -eq 'cleared' }).Count -eq 1) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")

        # unwritable state: reported, the cycle still works
        $d = New-CaseDir; Use-DataDir $d
        New-Item -ItemType Directory -Force -Path (Join-Path $d 'state.json') | Out-Null
        $rig = New-Rig -Mem @(80, 80, 80) -Facts @($v1)
        $s = Invoke-Cycles $rig $cfg 3 (New-GuardState)
        Check '08 state.json unwritable (a directory is in the way) => no exception, state still returned' ($null -ne $s)
        Check '08 state.json unwritable => degraded(state_unwritable) reported once' (@(Get-Ev $d 'degraded' | Where-Object { $_.reason -eq 'state_unwritable' -and $_.outcome -eq 'appeared' }).Count -eq 1) (Get-EvTypes $d)

        # --- hostile pass (by test name): malformed, oversize, wrong argument, duplicate, path/encoding abuse ---
        $bi = 0
        foreach ($bad in @('null', 'throw', @{ UsedPct = [double]::NaN }, @{ UsedPct = 'abc' }, @{ UsedPct = 150 }, @{ UsedPct = -5 }, @{ UsedPct = [double]::PositiveInfinity }, @{ Nothing = 1 }, @{ UsedPct = $null }, @{ UsedPct = 0 })) {
            $bi++
            $d = New-CaseDir; Use-DataDir $d
            $rig = New-Rig -Mem @($bad, $bad, $bad, $bad) -Facts @($v1)
            $r = 'THREW'
            try { $null = Invoke-Cycles $rig $cfg 4; $r = 'ok' } catch { $r = 'THREW' }
            Check ("08 malformed memory reading variant #{0} => no action, no exception, degraded memory_unreadable" -f $bi) ($r -eq 'ok' -and $rig.Stops.Count -eq 0 -and $rig.FactCalls -eq 0 -and @(Get-Ev $d 'degraded' | Where-Object { $_.reason -eq 'memory_unreadable' }).Count -eq 1) ("r=$r ev=$(Get-EvTypes $d)")
        }
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @('throw', 'throw', 'throw', 60) -Facts @($v1)
        $null = Invoke-Cycles $rig $cfg 4
        $dg = @(Get-Ev $d 'degraded' | Where-Object { $_.reason -eq 'memory_unreadable' })
        Check '08 memory failing 3 times then recovering: degraded appears once and clears once' ($dg.Count -eq 2 -and $dg[0].outcome -eq 'appeared' -and $dg[1].outcome -eq 'cleared') (($dg | ConvertTo-Json -Compress))
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts 'x'
        $r = 'THREW'; try { $null = Invoke-Cycles $rig $cfg 3; $r = 'ok' } catch { $r = 'THREW' }
        Check '08 GetFacts throwing => no action, no exception, degraded(facts_unavailable)' ($r -eq 'ok' -and $rig.Stops.Count -eq 0 -and @(Get-Ev $d 'degraded' | Where-Object { $_.reason -eq 'facts_unavailable' }).Count -eq 1) ("r=$r ev=$(Get-EvTypes $d)")

        # wrong arguments
        $d = New-CaseDir; Use-DataDir $d
        $lowHigh = New-Cfg @{ mode = 'active'; kill_list = $kl }
        $lowHigh.thresholds.low = 90; $lowHigh.thresholds.high = 80
        $wrongCfg = @(
            @{ n = 'null config'; c = $null }, @{ n = 'string config'; c = 'x' }, @{ n = 'empty-object config'; c = [pscustomobject]@{} },
            @{ n = 'thresholds as string'; c = [pscustomobject]@{ mode = 'active'; thresholds = 'x'; kill_list = @(); protect = @() } },
            @{ n = 'low >= high'; c = $lowHigh }
        )
        foreach ($case in $wrongCfg) {
            $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
            $r = 'THREW'; $out = $null
            try { $out = Invoke-Cycle $null $case.c $rig.Deps; $r = 'ok' } catch { $r = 'THREW' }
            Check ("08 wrong argument [{0}] => no exception, state object returned" -f $case.n) ($r -eq 'ok' -and $null -ne $out) ("r=$r")
            $out = $null; try { $out = Invoke-Cycles $rig $case.c 3 } catch { }
            Check ("08 wrong argument [{0}] => nothing closed" -f $case.n) ($rig.Stops.Count -eq 0)
        }
        $dry = New-Cfg @{ mode = 'dryrun' }
        foreach ($case in @(@{ n = 'null deps'; dp = $null }, @{ n = 'string deps'; dp = 'x' }, @{ n = 'empty deps (all defaults)'; dp = @{} })) {
            $r = 'THREW'; $out = $null
            try { $out = Invoke-Cycle $null $dry $case.dp; $r = 'ok' } catch { $r = 'THREW' }
            Check ("08 wrong argument [{0}] (dryrun, real defaults) => no exception, state object returned" -f $case.n) ($r -eq 'ok' -and $null -ne $out) ("r=$r")
        }
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
        $rig.Deps['Now'] = { throw 'now boom' }
        $r = 'THREW'; $out = $null
        try { $out = Invoke-Cycles $rig $cfg 3; $r = 'ok' } catch { $r = 'THREW' }
        Check '08 a throwing Now dep => no exception, nothing closed' ($r -eq 'ok' -and $rig.Stops.Count -eq 0) ("r=$r")
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1, $v2)
        $rig.Deps['Sleep'] = { throw 'sleep boom' }
        $r = 'THREW'; $out = $null
        try { $out = Invoke-Cycles $rig $cfg 3; $r = 'ok' } catch { $r = 'THREW' }
        Check '08 a throwing Sleep dep after a kill => no exception, the kill is still reported, the loop stops' ($r -eq 'ok' -and $rig.Stops.Count -eq 1 -and @(Get-Ev $d 'killed').Count -eq 1) ("r=$r stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
        $bi = 0
        foreach ($badState in @('text', 42, @{}, [pscustomobject]@{ Kills = 'x' }, [pscustomobject]@{ HighCount = 'many'; Pressure = 'yes' })) {
            $bi++
            $d = New-CaseDir; Use-DataDir $d
            $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
            $r = 'THREW'; $out = $null
            try { $out = Invoke-Cycle $badState $cfg $rig.Deps; $r = 'ok' } catch { $r = 'THREW' }
            Check ("08 malformed state variant #{0} => no exception, state object returned" -f $bi) ($r -eq 'ok' -and $null -ne $out) ("r=$r")
            $r = 'THREW'; try { $null = Invoke-Cycles $rig $cfg 3 $badState; $r = 'ok' } catch { $r = 'THREW' }
            Check ("08 malformed state variant #{0} => nothing closed (fail closed)" -f $bi) ($r -eq 'ok' -and $rig.Stops.Count -eq 0) ("r=$r stops=$($rig.Stops.Count)")
        }

        # oversize
        $d = New-CaseDir; Use-DataDir $d
        $big = @(1..2000 | ForEach-Object { New-V "big$_" 400 (5000 + $_) })
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts $big
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $r = 'THREW'; try { $null = Invoke-Cycles $rig $cfg 3; $r = 'ok' } catch { $r = 'THREW' }
        Check '08 2000 facts, none in kill_list: no kill, finishes in under 120 s' ($r -eq 'ok' -and $rig.Stops.Count -eq 0 -and $sw.ElapsedMilliseconds -lt 120000) ("r=$r ms=$($sw.ElapsedMilliseconds)")

        # path / encoding abuse
        $d = New-CaseDir; Use-DataDir $d
        $nul = New-V 'v1' 900 101; $nul.Path = "C:\Temp\v1`0.exe"
        $dots = New-V 'v2' 700 102; $dots.Path = 'C:\Temp\..\v2.exe'
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($nul, $dots)
        $null = Invoke-Cycles $rig $cfg 3
        Check '08 path with NUL or ".." => protected, never offered to Stop' ($rig.Stops.Count -eq 0)
        $d = New-CaseDir; Use-DataDir $d
        $prog = [regex]::Unescape('\u043f\u0440\u043e\u0433')
        $cyr = New-Fact @{ Name = $prog; Path = "C:\Temp\$prog.exe"; Pid = 120; PrivateMB = 300 }
        $cfgCyr = New-Cfg @{ mode = 'active'; kill_list = @((New-KillEntry $prog)) }
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($cyr)
        $s = Invoke-Cycles $rig $cfgCyr 3
        $k = @(Get-Ev $d 'killed')
        Check '08 non-ASCII process name: closed, event keeps the name, cooldown key lowercased' ($rig.Stops.Count -eq 1 -and $k.Count -eq 1 -and $k[0].name -eq $prog -and $s.Cooldown.ContainsKey($prog.ToLowerInvariant())) ("ev=$(Get-EvTypes $d)")

        # events never carry cmdline / env / title (section 7 of the spec)
        $raw = [IO.File]::ReadAllText((Join-Path $d 'events.jsonl'), $utf8)
        Check '08 cycle events carry no cmdline/env/title keys' (-not ($raw -match '"(cmdline|env|title|commandline)"'))

        # production default invocation: default config (dryrun), real memory, real facts, real catalog; Stop must never run
        $d = New-CaseDir; Use-DataDir $d
        $sentinel = @{ Stop = { param($f) throw 'Stop must not be called in dryrun' } }
        $r = 'THREW'; $out = $null
        try { $out = Invoke-Cycle $null (New-GuardDefaultConfig) $sentinel; $r = 'ok' } catch { $r = 'THREW' }
        Check '08 production default Invoke-Cycle (real memory, dryrun): returns a state, no exception' ($r -eq 'ok' -and $null -ne $out -and $out.HighCount -le 1) ("r=$r")
        Check '08 production default: no kill events' (@(Get-Ev $d 'killed').Count -eq 0 -and @(Get-Ev $d 'kill_failed').Count -eq 0)
        Check '08 production default: state.json written under the throwaway data dir' ([IO.File]::Exists((Join-Path $d 'state.json')))
        $rig = New-Rig -Mem @(90, 90, 90) -Facts @()
        $dd = @{ GetMemory = $rig.Deps.GetMemory; Stop = $sentinel.Stop; Armed = $true }
        $dryc = New-Cfg @{ mode = 'dryrun' }
        $r = 'THREW'
        try { $q = Invoke-Cycle $null $dryc $dd; $q = Invoke-Cycle $q $dryc $dd; $q = Invoke-Cycle $q $dryc $dd; $r = 'ok' } catch { $r = "THREW $($_.Exception.Message)" }
        Check '08 production default facts + catalog under pressure in dryrun: no exception, Stop never called' ($r -eq 'ok' -and @(Get-Ev $d 'kill_failed').Count -eq 0 -and @(Get-Ev $d 'killed').Count -eq 0) "$r ev=$(Get-EvTypes $d)"
    }
    finally {
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 11: degraded signal (fail closed but observable) ---------------------------------------------------------
function Invoke-Section11-Degraded {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    $savedDeg = $script:GuardDegraded
    try {
        # --- Facts.ps1: which sources fell back to the protecting value ---
        $t0 = (Get-Date).AddHours(-3)
        $one = New-SynRow 5101 0 'a' $t0
        $clean = New-SynSnap @($one)
        Check '11 healthy snapshot => no degraded source' (@(Get-GuardDegradedSources $clean $true).Count -eq 0) ((Get-GuardDegradedSources $clean $true) -join ',')
        $cases = @(
            @{ k = 'AudioPids'; v = $null; want = 'audio_unavailable' }, @{ k = 'WindowPids'; v = $null; want = 'windows_unavailable' },
            @{ k = 'ForegroundPid'; v = $null; want = 'foreground_unavailable' }, @{ k = 'InputIdleSec'; v = $null; want = 'input_unavailable' },
            @{ k = 'ServicePids'; v = $null; want = 'services_unavailable' }, @{ k = 'ListeningPids'; v = $null; want = 'listening_unavailable' },
            @{ k = 'LockState'; v = (New-SynLock 'unknown'); want = 'gate_unavailable' }, @{ k = 'AudioPids'; v = 'junk'; want = 'audio_unavailable' }
        )
        foreach ($c in $cases) {
            $src = @(Get-GuardDegradedSources (New-SynSnap @($one) @{ $c.k = $c.v }) $true)
            Check ("11 snapshot with {0} unknown => {1}" -f $c.k, $c.want) (($src -contains $c.want) -and $src.Count -eq 1) ($src -join ',')
        }
        $src = @(Get-GuardDegradedSources (New-SynSnap @($one) @{ AudioPids = $null; WindowPids = $null; ForegroundPid = $null; InputIdleSec = $null }) $false)
        Check '11 native layer not usable => native_unavailable (the native-fed sources are subsumed)' (($src -contains 'native_unavailable') -and -not ($src -contains 'audio_unavailable')) ($src -join ',')
        Check '11 hostile snapshot => facts_unavailable, no exception' (@(Get-GuardDegradedSources 'text' $true) -contains 'facts_unavailable')

        $null = Get-SynFacts (New-SynSnap @($one) @{ AudioPids = $null })
        Check '11 Get-ProcessFacts records the degraded sources of a full read in $script:GuardDegraded' (@($script:GuardDegraded) -contains 'audio_unavailable') (@($script:GuardDegraded) -join ',')
        $x = Get-SynFacts (New-SynSnap @($one) @{ AudioPids = $null })
        Check '11 ... and the facts are still fail-closed (HasAudio = $true), unchanged behaviour' ($x.Count -eq 1 -and $x[0].HasAudio -eq $true)
        $null = Get-SynFacts (New-SynSnap @($one))
        Check '11 a later healthy full read clears the list' (@($script:GuardDegraded).Count -eq 0) (@($script:GuardDegraded) -join ',')
        $null = Get-SynFacts (New-SynSnap @($one) @{ AudioPids = $null })
        $null = Get-SynFacts (New-SynSnap @($one)) 5101
        Check '11 a partial read (-OnlyPid, e.g. inside Stop-Victim) does not touch the list' (@($script:GuardDegraded) -contains 'audio_unavailable')
        $null = Get-SynFacts 'text'
        Check '11 unusable snapshot => facts_unavailable recorded' (@($script:GuardDegraded) -contains 'facts_unavailable') (@($script:GuardDegraded) -join ',')
        $null = Get-SynFacts (New-SynSnap @())
        Check '11 zero facts from a full read => facts_unavailable recorded' (@($script:GuardDegraded) -contains 'facts_unavailable')

        # --- Cycle: one event per transition, not one per cycle ---
        $v1 = New-V 'v1' 900 101
        $cfg = New-Cfg @{ mode = 'active'; kill_list = @((New-KillEntry 'v1')) }
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 88) -Facts @($v1)
        $rig.Degraded = @('audio_unavailable')
        $s = Invoke-Cycles $rig $cfg 3
        $dg = @(Get-Ev $d 'degraded')
        Check '11 pressure cycle with audio_unavailable => one degraded(appeared) event' ($dg.Count -eq 1 -and $dg[0].reason -eq 'audio_unavailable' -and $dg[0].outcome -eq 'appeared') (($dg | ConvertTo-Json -Compress))
        Set-Mem $rig @(92, 92, 92, 92)
        $rig.Facts = @((New-V 'v1' 900 160))
        $s = Invoke-Cycles $rig $cfg 3 $s
        Check '11 same degraded source on later cycles => no further event' (@(Get-Ev $d 'degraded').Count -eq 1) ("n=$(@(Get-Ev $d 'degraded').Count)")
        $rig.Degraded = @('audio_unavailable', 'native_unavailable')
        Set-Mem $rig @(92, 92, 92, 92)
        $rig.Facts = @((New-V 'v1' 900 161))
        $rig.T = $rig.T.AddMinutes(15)
        $s = Invoke-Cycles $rig $cfg 3 $s
        $dg = @(Get-Ev $d 'degraded')
        Check '11 a second source appearing => exactly one more event, for the new source' ($dg.Count -eq 2 -and $dg[1].reason -eq 'native_unavailable' -and $dg[1].outcome -eq 'appeared') (($dg | ConvertTo-Json -Compress))
        $rig.Degraded = @()
        Set-Mem $rig @(92, 92, 92, 92)
        $rig.Facts = @((New-V 'v1' 900 162))
        $rig.T = $rig.T.AddMinutes(15)
        $s = Invoke-Cycles $rig $cfg 3 $s
        $dg = @(Get-Ev $d 'degraded')
        $cleared = @($dg | Where-Object { $_.outcome -eq 'cleared' } | ForEach-Object { $_.reason } | Sort-Object)
        Check '11 when the facts read healthy again => one cleared event per source' ($dg.Count -eq 4 -and ($cleared -join ',') -eq 'audio_unavailable,native_unavailable') (($dg | ConvertTo-Json -Compress))
        Check '11 the state file holds the current list (empty again)' ((([IO.File]::ReadAllText((Join-Path $d 'state.json'), $utf8)) | ConvertFrom-Json).degraded.Count -eq 0)

        # no pressure => facts not read => the fact-level list is carried, not cleared
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70, 60, 60, 60) -Facts @($v1)
        $rig.Degraded = @('audio_unavailable')
        $s = Invoke-Cycles $rig $cfg 3
        $rig.Degraded = @()
        $s = Invoke-Cycles $rig $cfg 3 $s
        Check '11 calm cycles (facts not read) neither clear nor re-emit a facts-level degraded source' (@(Get-Ev $d 'degraded').Count -eq 1) ("n=$(@(Get-Ev $d 'degraded').Count)")

        # the degraded signal persists across a restart
        $s2 = Read-GuardState (Join-Path $d 'state.json') $rig.T
        Check '11 degraded list survives a restart (read from state.json)' (@($s2.Degraded) -contains 'audio_unavailable') (@($s2.Degraded) -join ',')

        # the event type is in the allow list and the fields stay allow-listed
        Check '11 degraded is an allowed event type' ($script:EventTypes -ccontains 'degraded')
        $d = New-CaseDir; Use-DataDir $d
        Write-GuardEvent 'degraded' @{ reason = 'audio_unavailable'; outcome = 'appeared'; cmdline = 'x'; title = 'y' }
        $e = @(Read-Events $d)[0]
        Check '11 degraded event keeps reason/outcome and drops forbidden keys' ($e.reason -eq 'audio_unavailable' -and $e.outcome -eq 'appeared' -and -not (@($e.PSObject.Properties.Name) -contains 'cmdline'))

        # Facts.ps1 resources: the current process object is disposed and COM objects are released on every path
        $src = [IO.File]::ReadAllText((Join-Path $moduleDir 'Facts.ps1'))
        Check '11 Get-GuardSnapshot disposes the current Process object' ($src -match '\$cp\.Dispose\(\)')
        Check '11 AudioActivePids releases every COM object in the finally block (also on the early returns)' ($src -match 'finally\s*\{[^}]*ReleaseAll\(com\)')
    }
    finally {
        $script:GuardDegraded = $savedDeg
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 12: review round 1 fixes (pressure age, per-kill persistence, injected clock) ---------------------------------
function Invoke-Section12-Fix1 {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    try {
        $v1 = New-V 'v1' 900 101; $v2 = New-V 'v2' 700 102; $v3 = New-V 'v3' 500 103
        $kl = @((New-KillEntry 'v1'), (New-KillEntry 'v2'), (New-KillEntry 'v3'))
        $cfg = New-Cfg @{ mode = 'active'; kill_list = $kl }

        # --- 1: pressure from state.json is never trusted after a restart ---
        $d = New-CaseDir; Use-DataDir $d
        $st = New-GuardState; $st.Pressure = $true; $st.HighCount = 2
        [void](Write-GuardState $st (Join-Path $d 'state.json'))
        $rig = New-Rig -Mem @(80) -Facts @($v1, $v2)
        $s = Invoke-Cycles $rig $cfg 1
        Check '12 restart with pressure=true on disk at 80%: Stop NOT called on the first cycle' ($rig.Stops.Count -eq 0) ("stops=$($rig.Stops -join ';')")
        Check '12 restart with pressure=true on disk: the loaded state starts without pressure' ($s.Pressure -eq $false -and $s.HighCount -eq 0) ("p=$($s.Pressure) hc=$($s.HighCount)")
        Check '12 restart with pressure=true on disk: no pressure_on / would_kill / killed event' ((Get-EvTypes $d) -eq '') (Get-EvTypes $d)
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90)  -Facts @($v1, $v2)
        $s = Invoke-Cycles $rig $cfg 2
        Check '12 after the reset the 3-reading hysteresis applies again (2 readings: still nothing)' ($rig.Stops.Count -eq 0)
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1, $v2)
        $s = Invoke-Cycles $rig $cfg 3
        Check '12 ... and the third reading acts' ($rig.Stops.Count -eq 1)
        # an in-memory state (same process) keeps its pressure
        $d = New-CaseDir; Use-DataDir $d
        $st = New-GuardState; $st.Pressure = $true
        $rig = New-Rig -Mem @(80, 70) -Facts @($v1, $v2)
        $s = Invoke-Cycles $rig $cfg 1 $st
        Check '12 an in-memory state keeps its pressure (no restart): the process is closed' ($rig.Stops.Count -eq 1)

        # --- 2: every kill / failure is persisted right away ---
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 88, 88) -Facts @($v1, $v2, $v3)
        $rig.StatePath = Join-Path $d 'state.json'
        $rig.Snap = @()
        $rig.Deps.Sleep = {
            param($ms)
            $rig.Snap = @($rig.Snap) + [IO.File]::ReadAllText($rig.StatePath)
            $rig.T = $rig.T.AddMilliseconds($ms)
        }.GetNewClosure()
        $s = Invoke-Cycles $rig $cfg 3
        Check '12 setup: three kills happened' ($rig.Stops.Count -eq 3 -and @($rig.Snap).Count -eq 3) ("stops=$($rig.Stops.Count) snaps=$(@($rig.Snap).Count)")
        $j1 = $null; try { $j1 = @($rig.Snap)[0] | ConvertFrom-Json } catch { }
        Check '12 right after the FIRST kill (before the cycle ends) state.json already holds that kill and its cooldown' ($null -ne $j1 -and @($j1.kills).Count -eq 1 -and $null -ne $j1.cooldown.v1 -and $null -eq $j1.cooldown.v2) (@($rig.Snap)[0])
        $j3 = $null; try { $j3 = @($rig.Snap)[2] | ConvertFrom-Json } catch { }
        Check '12 right after the THIRD kill state.json holds 3 kills' ($null -ne $j3 -and @($j3.kills).Count -eq 3)

        # a failure puts the name in cooldown on disk before the next victim is touched
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1, $v2) -StopMap @{ v1 = 'failed' }
        $rig.StatePath = Join-Path $d 'state.json'
        $rig.Snap = @()
        $rig.Deps.Stop = {
            param($f)
            $rig.Stops = @($rig.Stops) + ('{0}:{1}' -f $f.Name, $f.Pid)
            $rig.Snap = @($rig.Snap) + $(if ([IO.File]::Exists($rig.StatePath)) { [IO.File]::ReadAllText($rig.StatePath) } else { '' })
            $r = $rig.StopMap[[string]$f.Name]
            if ($null -eq $r) { $r = 'killed' }
            $r
        }.GetNewClosure()
        $s = Invoke-Cycles $rig $cfg 3
        $jf = $null; try { $jf = @($rig.Snap)[1] | ConvertFrom-Json } catch { }
        Check '12 after a failed stop the cooldown of that name is on disk before the next victim is closed' ($rig.Stops.Count -eq 2 -and $null -ne $jf -and $null -ne $jf.cooldown.v1 -and @($jf.kills).Count -eq 0) ("snap=" + @($rig.Snap)[1])

        # unwritable state: no more kills in that cycle (cannot count them)
        $d = New-CaseDir; Use-DataDir $d
        New-Item -ItemType Directory -Force -Path (Join-Path $d 'state.json') | Out-Null
        $rig = New-Rig -Mem @(90, 90, 90, 88, 88) -Facts @($v1, $v2, $v3)
        $st = New-GuardState; $st.HighCount = 2
        $s = Invoke-Cycles $rig $cfg 1 $st
        Check '12 state.json unwritable: at most ONE kill (the first one that cannot be recorded stops the cycle)' ($rig.Stops.Count -le 1) ("stops=$($rig.Stops.Count)")
        Check '12 state.json unwritable: reported as degraded state_unwritable' (@($s.Degraded) -ccontains 'state_unwritable') (@($s.Degraded) -join ',')

        # --- 3: the event ts comes from the injected clock ---
        $d = New-CaseDir; Use-DataDir $d
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
        $s = Invoke-Cycles $rig $cfg 3
        $raw = @([IO.File]::ReadAllLines((Join-Path $d 'events.jsonl'), $utf8) | Where-Object { $_ })
        $on = @($raw | Where-Object { $_ -match '"type":"pressure_on"' })
        Check '12 pressure_on ts is exactly the injected Now (fixed clock 2026-10-17T12:00:20Z)' ($on.Count -eq 1 -and $on[0] -match '"ts":"2026-10-17T12:00:20\.000Z"') ($on -join '|')
        $allIn = $true
        foreach ($l in $raw) { if ($l -notmatch '"ts":"2026-10-17T12:0[0-1]:') { $allIn = $false } }
        Check '12 every event of the cycle carries a ts from the injected clock (not the wall clock)' ($allIn -and $raw.Count -ge 3) ($raw -join '|')
        $dg = New-CaseDir; Use-DataDir $dg
        $rig = New-Rig -Mem @(90, 90, 90, 70) -Facts @($v1)
        $rig.Degraded = @('audio_unavailable')
        $s = Invoke-Cycles $rig $cfg 3
        $rawD = @([IO.File]::ReadAllLines((Join-Path $dg 'events.jsonl'), $utf8) | Where-Object { $_ -match '"type":"degraded"' })
        Check '12 the degraded event also uses the injected clock' ($rawD.Count -eq 1 -and $rawD[0] -match '"ts":"2026-10-17T12:0') ($rawD -join '|')
        # a direct Write-GuardEvent (no cycle) keeps the wall clock, and a stale cycle clock never leaks
        $d = New-CaseDir; Use-DataDir $d
        Write-GuardEvent 'pressure_on' @{}
        $rawW = @([IO.File]::ReadAllLines((Join-Path $d 'events.jsonl'), $utf8) | Where-Object { $_ })
        Check '12 outside a cycle Write-GuardEvent uses the wall clock (no leaked fake clock)' ($rawW.Count -eq 1 -and $rawW[0] -notmatch '"ts":"2026-10-17T12:0')
    }
    finally {
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 13: CLI (scripts/ram-guard.ps1 + Cli.ps1) -------------------------------------------------------------------
# Subprocess cases run the real script against a throwaway data dir (RYZHUK_RAMGUARD_DATA, or LOCALAPPDATA for the
# production-default case). In-process cases drive Invoke-RamGuardRun with the fake-deps rig of Sections 04-12, so no real
# process is ever closed. Scheduled task cases use a throwaway task name and always unregister it in a finally block.
$script:CliPath = Join-Path $scripts 'ram-guard.ps1'
function Invoke-Cli([string[]]$CliArgs = @(), $Data = $null, [hashtable]$ExtraEnv = @{}) {
    $saveData = $env:RYZHUK_RAMGUARD_DATA
    $saveLocal = $env:LOCALAPPDATA
    $old = $ErrorActionPreference
    $code = -1
    $o = @()
    try {
        $env:RYZHUK_RAMGUARD_DATA = $Data
        foreach ($k in $ExtraEnv.Keys) { Set-Item -LiteralPath ("Env:" + $k) -Value $ExtraEnv[$k] }
        $ErrorActionPreference = 'Continue'
        $o = & (Join-Path $PSHOME 'powershell.exe') -NoProfile -File $script:CliPath @CliArgs 2>&1
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $old
        $env:RYZHUK_RAMGUARD_DATA = $saveData
        $env:LOCALAPPDATA = $saveLocal
    }
    [pscustomobject]@{ Code = $code; Text = (@($o | ForEach-Object { "$_" }) -join "`n") }
}
function Invoke-RunUnit([int]$Cycles, $rig) {
    $sink = New-Object 'System.Collections.Generic.List[string]'
    $script:GuardCliSink = $sink
    $code = -99
    try { $code = Invoke-RamGuardRun -MaxCycles $Cycles -IntervalSeconds 10 -DepsOverride $rig.Deps } finally { $script:GuardCliSink = $null }
    [pscustomobject]@{ Code = $code; Lines = @($sink) }
}
$script:CliCfgFull = '{"mode":"dryrun","thresholds":{"high":88,"low":70},"kill_list":[{"name":"v1","min_age_min":3}],"protect":["foo"],"heuristic_enabled":false,"heuristic_min_mb":400}'

function Invoke-Section13-Cli {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    try {
        $markerName = 'armed.marker'

        # --- usage / wrong argument ---
        $d = New-CaseDir
        $r = Invoke-Cli @() $d
        Check '13 no action => usage, exit 2' ($r.Code -eq 2 -and $r.Text -match 'Uso') $r.Text
        $r = Invoke-Cli @('-Arm', '-Disarm') $d
        Check '13 two actions => usage, exit 2, nothing armed' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath (Join-Path $d $markerName))) $r.Text
        $r = Invoke-Cli @('-Bogus') $d
        Check '13 unknown argument => exit 2' ($r.Code -eq 2) $r.Text
        $r = Invoke-Cli @('-Status', 'extra') $d
        Check '13 stray positional argument => exit 2' ($r.Code -eq 2) $r.Text
        foreach ($bad in 'a\b', '..\x', 'x y', 'a/b', ('t' * 65)) {
            $r = Invoke-Cli @('-Uninstall', '-TaskName', $bad) $d
            Check ("13 hostile task name '{0}' => exit 2, nothing touched" -f $(if ($bad.Length -gt 10) { 'long' } else { $bad })) ($r.Code -eq 2) $r.Text
        }
        $r = Invoke-Cli @('-Run', '-MaxCycles', 'abc') $d
        Check '13 non-numeric -MaxCycles => exit 2' ($r.Code -eq 2) $r.Text
        $r = Invoke-Cli @('-Run', '-MaxCycles', '1', '-IntervalSeconds', '99999') $d
        Check '13 interval out of range => exit 2' ($r.Code -eq 2) $r.Text

        # --- status: default, events, degraded, flags ---
        $d = New-CaseDir
        $r = Invoke-Cli @('-Status') $d
        Check '13 -Status on an empty dir: exit 0, mode dryrun, not armed, nothing degraded' ($r.Code -eq 0 -and $r.Text -match 'Modalita \(config\): dryrun' -and $r.Text -match 'Armato: no' -and $r.Text -match 'Fonti degradate: nessuna') $r.Text
        Check '13 -Status creates no file in the data dir' (@(Get-ChildItem -LiteralPath $d -Force).Count -eq 0)
        Use-DataDir $d
        for ($i = 1; $i -le 12; $i++) { Write-GuardEvent 'skipped' @{ name = ('ev{0:00}' -f $i); reason = 'test' } }
        $st = New-GuardState; $st.Degraded = [string[]]@('audio_unavailable')
        [void](Write-GuardState $st (Join-Path $d 'state.json'))
        $r = Invoke-Cli @('-Status') $d
        Check '13 -Status prints the last events (ev12 yes, ev02 no) and the degraded sources' ($r.Code -eq 0 -and $r.Text -match 'ev12' -and $r.Text -match 'ev03' -and $r.Text -notmatch 'ev02' -and $r.Text -match 'audio_unavailable') $r.Text

        # --- config with a forbidden entry ---
        $d = New-CaseDir; Use-DataDir $d
        $bad = Write-Config $d '{"mode":"dryrun","kill_list":[{"name":"explorer"}]}'
        foreach ($act in '-Run', '-Arm', '-Status') {
            if ($act -eq '-Run') { $r = Invoke-Cli @($act, '-MaxCycles', '1', '-IntervalSeconds', '0') $d } else { $r = Invoke-Cli @($act) $d }
            Check ("13 forbidden kill_list entry: $act => non-zero exit and a clear message") ($r.Code -ne 0 -and $r.Text -match 'rifiutata') ("code=$($r.Code) $($r.Text)")
        }
        Check '13 forbidden entry: never armed (no marker), config untouched' (-not (Test-Path -LiteralPath (Join-Path $d $markerName)) -and ([IO.File]::ReadAllText($bad) -match '"mode":"dryrun"'))
        Check '13 forbidden entry: refused_entry event written' (@(Get-Ev $d 'refused_entry').Count -ge 1)

        # --- malformed / oversize / NUL / BOM / CRLF config ---
        foreach ($case in @(@('garbage', '{not json'), @('array', '[1,2]'), @('empty', ''), @('unknown key', '{"mode":"dryrun","evil":1}'), @('bad mode', '{"mode":"ACTIVE"}'))) {
            $d = New-CaseDir; Use-DataDir $d
            [void](Write-Config $d $case[1])
            $r = Invoke-Cli @('-Arm') $d
            Check ("13 malformed config ({0}): -Arm exit 2, no marker" -f $case[0]) ($r.Code -eq 2 -and -not (Test-Path -LiteralPath (Join-Path $d $markerName))) $r.Text
        }
        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllBytes((Join-Path $d 'ram-guard.json'), [byte[]](@(0x7B, 0x22, 0x6D, 0x22, 0x3A, 0x00, 0x7D)))
        $r = Invoke-Cli @('-Run', '-MaxCycles', '1', '-IntervalSeconds', '0') $d
        Check '13 NUL byte in config: -Run refuses (exit 2)' ($r.Code -eq 2) $r.Text
        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllText((Join-Path $d 'ram-guard.json'), ('{"mode":"observe"}' + (' ' * 2MB)), $utf8)
        $r = Invoke-Cli @('-Status') $d
        Check '13 oversize config (2 MB): -Status exit 2' ($r.Code -eq 2) $r.Text
        $d = New-CaseDir; Use-DataDir $d
        $bom = [byte[]](0xEF, 0xBB, 0xBF)
        [IO.File]::WriteAllBytes((Join-Path $d 'ram-guard.json'), [byte[]]($bom + $utf8.GetBytes("{`r`n  `"mode`": `"observe`",`r`n  `"protect`": [`"foo`"]`r`n}`r`n")))
        $r = Invoke-Cli @('-Status') $d
        Check '13 BOM + CRLF config is accepted' ($r.Code -eq 0 -and $r.Text -match 'Modalita \(config\): observe') $r.Text

        # --- -Arm / marker / -Disarm ---
        $d = New-CaseDir; Use-DataDir $d
        $cfgPath = Write-Config $d $script:CliCfgFull
        $r = Invoke-Cli @('-Arm', '-WhatIf') $d
        Check '13 -Arm -WhatIf changes nothing' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $d $markerName)) -and ([IO.File]::ReadAllText($cfgPath) -ceq $script:CliCfgFull) -and @(Read-Events $d).Count -eq 0) $r.Text
        $r = Invoke-Cli @('-Arm') $d
        $c = Try-ReadConfig $cfgPath
        Check '13 -Arm: exit 0, marker written, config mode=active' ($r.Code -eq 0 -and (Test-Path -LiteralPath (Join-Path $d $markerName) -PathType Leaf) -and $c.Ok -and $c.Config.mode -ceq 'active') ("$($r.Text) / $($c.Message)")
        Check '13 -Arm keeps the owner config (thresholds, kill_list, protect, heuristic)' ($c.Ok -and $c.Config.thresholds.high -eq 88 -and $c.Config.thresholds.low -eq 70 -and @($c.Config.kill_list).Count -eq 1 -and $c.Config.kill_list[0].name -ceq 'v1' -and $c.Config.kill_list[0].min_age_min -eq 3 -and @($c.Config.protect) -ccontains 'foo' -and $c.Config.heuristic_min_mb -eq 400)
        Check '13 -Arm writes the armed event' (@(Get-Ev $d 'armed').Count -eq 1) (Get-EvTypes $d)
        $r = Invoke-Cli @('-Arm') $d
        Check '13 -Arm twice (replay) is idempotent: one marker, still active' ($r.Code -eq 0 -and @(Get-ChildItem -LiteralPath $d -Filter $markerName).Count -eq 1 -and (Try-ReadConfig $cfgPath).Config.mode -ceq 'active')
        $r = Invoke-Cli @('-Status') $d
        Check '13 -Status shows armed + active' ($r.Code -eq 0 -and $r.Text -match 'Armato: si' -and $r.Text -match 'Modalita \(config\): active' -and $r.Text -match 'armed') $r.Text
        $r = Invoke-Cli @('-Disarm') $d
        $c = Try-ReadConfig $cfgPath
        Check '13 -Disarm: marker removed, mode observe' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $d $markerName)) -and $c.Ok -and $c.Config.mode -ceq 'observe') ("$($r.Text) / $($c.Message)")
        $r = Invoke-Cli @('-Disarm') $d
        Check '13 -Disarm twice is harmless' ($r.Code -eq 0)
        # Arm with no config file at all
        $d = New-CaseDir; Use-DataDir $d
        $r = Invoke-Cli @('-Arm') $d
        $c = Try-ReadConfig (Join-Path $d 'ram-guard.json')
        Check '13 -Arm with no config file creates a valid active config and the marker' ($r.Code -eq 0 -and $c.Ok -and $c.Config.mode -ceq 'active' -and (Test-Path -LiteralPath (Join-Path $d $markerName))) ("$($r.Text) / $($c.Message)")
        # Arm refuses when the audit trail cannot be written (events.jsonl is a directory)
        $d = New-CaseDir; Use-DataDir $d
        New-Item -ItemType Directory -Path (Join-Path $d 'events.jsonl') | Out-Null
        $r = Invoke-Cli @('-Arm') $d
        Check '13 -Arm fails closed when the event log is unwritable (exit 1, no marker, no active config)' ($r.Code -eq 1 -and -not (Test-Path -LiteralPath (Join-Path $d $markerName)) -and -not (Test-Path -LiteralPath (Join-Path $d 'ram-guard.json'))) $r.Text

        # --- hand-edited active config without marker: the real script must not be able to kill ---
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d '{"mode":"active","kill_list":[{"name":"v1"}]}')
        $r = Invoke-Cli @('-Run', '-MaxCycles', '1', '-IntervalSeconds', '0') $d
        $sk = @(Get-Ev $d 'skipped' | Where-Object { $_.reason -ceq 'not_armed' })
        Check '13 hand-edited active config without marker: -Run exit 0, skipped/not_armed reported, nothing killed' ($r.Code -eq 0 -and $sk.Count -eq 1 -and @(Get-Ev $d 'killed').Count -eq 0) ("$($r.Text) / $(Get-EvTypes $d)")

        # --- production default: no RYZHUK_RAMGUARD_DATA => %LOCALAPPDATA%\RyzhukRamGuard (LOCALAPPDATA pointed at a throwaway dir) ---
        $fakeLocal = New-CaseDir 'local'
        $r = Invoke-Cli @('-Status') $null @{ LOCALAPPDATA = $fakeLocal }
        Check '13 production default invocation: -Status exit 0, data dir = <LOCALAPPDATA>\RyzhukRamGuard, nothing created' ($r.Code -eq 0 -and $r.Text.Contains((Join-Path $fakeLocal 'RyzhukRamGuard')) -and $r.Text -match 'Modalita \(config\): dryrun' -and @(Get-ChildItem -LiteralPath $fakeLocal -Force).Count -eq 0) $r.Text
        $r = Invoke-Cli @('-Install', '-WhatIf', '-AllowWorktree') $null @{ LOCALAPPDATA = $fakeLocal }
        Check '13 production default: -Install -WhatIf names the task RyzhukRamGuard, creates nothing' ($r.Code -eq 0 -and $r.Text -match 'RyzhukRamGuard' -and @(Get-ChildItem -LiteralPath $fakeLocal -Force).Count -eq 0) $r.Text

        # --- -Stop / ram-guard.off ---
        $d = New-CaseDir; Use-DataDir $d
        $r = Invoke-Cli @('-Stop', '-WhatIf') $d
        Check '13 -Stop -WhatIf creates nothing' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $d 'ram-guard.off')))
        $r = Invoke-Cli @('-Stop') $d
        Check '13 -Stop creates ram-guard.off' ($r.Code -eq 0 -and (Test-Path -LiteralPath (Join-Path $d 'ram-guard.off') -PathType Leaf)) $r.Text
        $r = Invoke-Cli @('-Stop') $d
        Check '13 -Stop twice is harmless' ($r.Code -eq 0)
        $r = Invoke-Cli @('-Status') $d
        Check '13 -Status shows the stop file' ($r.Code -eq 0 -and $r.Text -match 'ram-guard.off\): attivo') $r.Text

        # --- non-ASCII data dir ---
        $nd = Join-Path $script:Root ("dati-" + [char]0x00E8 + [char]0x00DF + [char]0x65E5 + [char]0x672C)
        New-Item -ItemType Directory -Force -Path $nd | Out-Null
        $r1 = Invoke-Cli @('-Arm') $nd
        $r2 = Invoke-Cli @('-Stop') $nd
        $r3 = Invoke-Cli @('-Status') $nd
        Check '13 non-ASCII data dir: -Arm, -Stop, -Status work and files land there' ($r1.Code -eq 0 -and $r2.Code -eq 0 -and $r3.Code -eq 0 -and (Test-Path -LiteralPath (Join-Path $nd $markerName)) -and (Test-Path -LiteralPath (Join-Path $nd 'ram-guard.off'))) ("$($r1.Text) $($r2.Text) $($r3.Text)")

        # --- the run loop with the fake rig: marker required for Armed ---
        $v1 = New-V 'v1' 900 101
        $runCfg = '{"mode":"active","kill_list":[{"name":"v1"}]}'
        $mem = @(90, 90, 90, 70, 70, 70)

        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $runCfg)
        Write-GuardMarkerFile
        $rig = New-Rig -Mem $mem -Facts @($v1) -Armed $false
        $u = Invoke-RunUnit 3 $rig
        Check '13 run loop: mode active + marker => the victim is closed (Armed reached the cycle)' ($u.Code -eq 0 -and $rig.Stops.Count -eq 1 -and $rig.Stops[0] -eq 'v1:101' -and @(Get-Ev $d 'killed').Count -eq 1) ("code=$($u.Code) stops=$($rig.Stops -join ';') ev=$(Get-EvTypes $d)")

        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $runCfg)
        $rig = New-Rig -Mem $mem -Facts @($v1) -Armed $true
        $u = Invoke-RunUnit 3 $rig
        $sk = @(Get-Ev $d 'skipped' | Where-Object { $_.reason -ceq 'not_armed' })
        Check '13 run loop: mode active WITHOUT marker (even if a caller says Armed=true) => nothing closed, skipped/not_armed' ($u.Code -eq 0 -and $rig.Stops.Count -eq 0 -and $sk.Count -eq 1 -and @(Get-Ev $d 'killed').Count -eq 0) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
        Check '13 run loop without marker still observes (would_kill event, as dryrun)' (@(Get-Ev $d 'would_kill').Count -ge 1) (Get-EvTypes $d)

        $rc = Read-RamGuardConfig (Join-Path $d 'ram-guard.json')
        Check '13 config: a kill_list entry without path keeps path $null (not an empty string that never matches)' ($null -eq $rc.kill_list[0].path)
        $plan = Get-GuardRunPlan (Read-RamGuardConfig (Join-Path $d 'ram-guard.json'))
        Check '13 plan without marker: Armed is exactly $false (bool) and mode is dryrun' ($plan.Armed -is [bool] -and $plan.Armed -eq $false -and $plan.Config.mode -ceq 'dryrun')
        Write-GuardMarkerFile
        $plan = Get-GuardRunPlan (Read-RamGuardConfig (Join-Path $d 'ram-guard.json'))
        Check '13 plan with marker: Armed is exactly $true (bool), mode active' ($plan.Armed -is [bool] -and $plan.Armed -eq $true -and $plan.Config.mode -ceq 'active')
        Remove-Item -LiteralPath (Join-Path $d $markerName)
        New-Item -ItemType Directory -Path (Join-Path $d $markerName) | Out-Null
        $plan = Get-GuardRunPlan (Read-RamGuardConfig (Join-Path $d 'ram-guard.json'))
        Check '13 a DIRECTORY named like the marker does not arm' ($plan.Armed -eq $false)
        Remove-Item -LiteralPath (Join-Path $d $markerName) -Recurse
        [IO.File]::WriteAllBytes((Join-Path $d $markerName), [byte[]]@())
        $plan = Get-GuardRunPlan (Read-RamGuardConfig (Join-Path $d 'ram-guard.json'))
        Check '13 an EMPTY marker file does not arm' ($plan.Armed -eq $false)
        foreach ($m in 'dryrun', 'observe') {
            Write-GuardMarkerFile
            $plan = Get-GuardRunPlan (New-Cfg @{ mode = $m })
            Check "13 plan: marker + mode $m => Armed false, mode unchanged" ($plan.Armed -eq $false -and $plan.Config.mode -ceq $m)
        }
        $plan = Get-GuardRunPlan $null
        Check '13 plan with no config: Armed false' ($plan.Armed -eq $false)

        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $runCfg)
        Write-GuardMarkerFile
        [IO.File]::WriteAllText((Join-Path $d 'ram-guard.off'), 'off', $utf8)
        $rig = New-Rig -Mem $mem -Facts @($v1) -Armed $true
        $u = Invoke-RunUnit 3 $rig
        Check '13 run loop: ram-guard.off + armed active => observes only, process stays up (exit 0), nothing closed' ($u.Code -eq 0 -and $rig.Stops.Count -eq 0 -and @(Get-Ev $d 'killed').Count -eq 0 -and @(Get-Ev $d 'would_kill').Count -ge 1) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")

        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $runCfg)
        Write-GuardMarkerFile
        [IO.File]::WriteAllText((Join-Path $d 'emergency-stop.flag'), 'x', $utf8)
        $rig = New-Rig -Mem $mem -Facts @($v1) -Armed $true
        $u = Invoke-RunUnit 3 $rig
        $sk = @(Get-Ev $d 'skipped' | Where-Object { $_.reason -ceq 'emergency_stop' })
        Check '13 emergency stop flag + armed active => drops to observe: nothing closed, skipped/emergency_stop reported once' ($u.Code -eq 0 -and $rig.Stops.Count -eq 0 -and $sk.Count -eq 1 -and @(Get-Ev $d 'killed').Count -eq 0) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
        Remove-Item -LiteralPath (Join-Path $d 'emergency-stop.flag')
        New-Item -ItemType Directory -Path (Join-Path $d 'emergency-stop.flag') | Out-Null
        $plan = Get-GuardRunPlan (Read-RamGuardConfig (Join-Path $d 'ram-guard.json'))
        Check '13 emergency flag as a directory also counts (fail closed)' ($plan.Armed -eq $false -and $plan.Config.mode -ceq 'observe')
        Remove-Item -LiteralPath (Join-Path $d 'emergency-stop.flag') -Recurse
        $plan = Get-GuardRunPlan (Read-RamGuardConfig (Join-Path $d 'ram-guard.json'))
        Check '13 flag removed => armed again (the stop is not sticky inside the guard)' ($plan.Armed -eq $true)

        # CLI -Arm then the loop; then -Disarm then the loop
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d '{"mode":"dryrun","kill_list":[{"name":"v1"}]}')
        $r = Invoke-Cli @('-Arm') $d
        $rig = New-Rig -Mem $mem -Facts @($v1) -Armed $false
        $u = Invoke-RunUnit 3 $rig
        Check '13 after the real -Arm the loop closes the victim' ($r.Code -eq 0 -and $rig.Stops.Count -eq 1) ("arm=$($r.Code) stops=$($rig.Stops.Count)")
        $r = Invoke-Cli @('-Disarm') $d
        Remove-Item -LiteralPath (Join-Path $d 'state.json') -ErrorAction SilentlyContinue
        $rig = New-Rig -Mem $mem -Facts @($v1) -Armed $true
        $u = Invoke-RunUnit 3 $rig
        Check '13 after -Disarm the loop closes nothing' ($r.Code -eq 0 -and $rig.Stops.Count -eq 0) ("stops=$($rig.Stops.Count)")

        # second instance
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $runCfg)
        $hold = [IO.File]::Open((Join-Path $d 'run.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        try {
            $rig = New-Rig -Mem $mem -Facts @($v1) -Armed $true
            $u = Invoke-RunUnit 3 $rig
            Check '13 second -Run instance on the same data dir exits 0 without cycling' ($u.Code -eq 0 -and $rig.MemIdx -eq 0 -and ($u.Lines -join "`n") -match 'gia in esecuzione') ("code=$($u.Code) idx=$($rig.MemIdx)")
        }
        finally { $hold.Dispose() }

        # the real script with default deps, observe, 2 cycles
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d '{"mode":"observe"}')
        $r = Invoke-Cli @('-Run', '-MaxCycles', '2', '-IntervalSeconds', '0') $d
        Check '13 real -Run with default deps, 2 cycles, observe: exit 0 and a start line' ($r.Code -eq 0 -and $r.Text -match 'avviato') $r.Text

        # --- install / uninstall (throwaway task name) ---
        $tn = 'RyzhukRamGuardSelftest-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
        $d = New-CaseDir; Use-DataDir $d
        try {
            $r = Invoke-Cli @('-Install', '-WhatIf', '-AllowWorktree', '-TaskName', $tn) $d
            Check '13 -Install -WhatIf creates no task and no config' ($r.Code -eq 0 -and $null -eq (Get-ScheduledTask -TaskName $tn -ErrorAction SilentlyContinue) -and @(Get-ChildItem -LiteralPath $d -Force).Count -eq 0) $r.Text
            $r = Invoke-Cli @('-Install', '-AllowWorktree', '-TaskName', $tn) $d
            $t = Get-ScheduledTask -TaskName $tn -ErrorAction SilentlyContinue
            Check '13 -Install registers the task' ($r.Code -eq 0 -and $null -ne $t) $r.Text
            if ($null -ne $t) {
                $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
                $trg = @($t.Triggers)
                Check '13 task: one at-logon trigger for the current user' ($trg.Count -eq 1 -and $trg[0].CimClass.CimClassName -eq 'MSFT_TaskLogonTrigger' -and $trg[0].UserId -eq $me) ("$($trg.Count) $($trg[0].UserId) vs $me")
                Check '13 task: runs as the current user, limited run level (no elevation), interactive logon' ($t.Principal.RunLevel -eq 'Limited' -and ($t.Principal.UserId -eq $me -or $me.EndsWith('' + $t.Principal.UserId)) -and $t.Principal.LogonType -eq 'Interactive') ("$($t.Principal.RunLevel) $($t.Principal.UserId) $($t.Principal.LogonType)")
                $act = @($t.Actions)
                Check '13 task action: powershell -NoProfile -File <ram-guard.ps1> -Run' ($act.Count -eq 1 -and $act[0].Execute -match 'powershell\.exe$' -and $act[0].Arguments -match '-NoProfile' -and $act[0].Arguments.Contains($script:CliPath) -and $act[0].Arguments -match '-Run\s*$' -and $act[0].Arguments -notmatch 'Bypass') ($act[0].Arguments)
                Check '13 task settings: no time limit, ignore a second instance' ($t.Settings.ExecutionTimeLimit -eq 'PT0S' -and $t.Settings.MultipleInstances -eq 'IgnoreNew') ("$($t.Settings.ExecutionTimeLimit) $($t.Settings.MultipleInstances)")
            }
            Check '13 -Install created the default config (mode dryrun)' ((Try-ReadConfig (Join-Path $d 'ram-guard.json')).Config.mode -ceq 'dryrun')
            $r = Invoke-Cli @('-Install', '-AllowWorktree', '-TaskName', $tn) $d
            Check '13 -Install twice (replay) is idempotent: still exactly one task' ($r.Code -eq 0 -and @(Get-ScheduledTask -TaskName $tn -ErrorAction SilentlyContinue).Count -eq 1) $r.Text
            $r = Invoke-Cli @('-Uninstall', '-WhatIf', '-TaskName', $tn) $d
            Check '13 -Uninstall -WhatIf leaves the task' ($r.Code -eq 0 -and $null -ne (Get-ScheduledTask -TaskName $tn -ErrorAction SilentlyContinue))
            $r = Invoke-Cli @('-Uninstall', '-TaskName', $tn) $d
            Check '13 -Uninstall removes the task' ($r.Code -eq 0 -and $null -eq (Get-ScheduledTask -TaskName $tn -ErrorAction SilentlyContinue)) $r.Text
            $r = Invoke-Cli @('-Uninstall', '-TaskName', $tn) $d
            Check '13 -Uninstall when not installed: exit 0' ($r.Code -eq 0)
        }
        finally { try { Unregister-ScheduledTask -TaskName $tn -Confirm:$false -ErrorAction SilentlyContinue } catch { } }
    }
    finally {
        $script:GuardCliSink = $null
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 14: security review round 1 (gate before every victim and kill, events_unwritable, marker hashes, install, -NoAudit) ----
function Invoke-Section14-Round1 {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    $savedCliPath = $script:CliPath
    $savedClassifyDir = $script:GuardClassifyDir
    try {
        $markerName = 'armed.marker'
        $v1 = New-V 'v1' 900 101; $v2 = New-V 'v2' 700 102; $v3 = New-V 'v3' 500 103
        $kl3 = '{"mode":"active","kill_list":[{"name":"v1"},{"name":"v2"},{"name":"v3"}]}'
        $mem = @(90, 90, 90, 90, 90, 90, 90, 90)

        # --- item 3: Test-GuardMayAct is one gate (unit) ---
        $dd = @{ Armed = $true; IsOff = { $false }; MayAct = { $true } }
        Check '14 Test-GuardMayAct: armed, not off, MayAct exactly $true => allowed' ((Test-GuardMayAct $dd) -eq $true)
        $mi = 0
        foreach ($mv in @({ $false }, { 1 }, { 'True' }, { $null }, { throw 'gate boom' }, 'text', $null)) {
            $mi++
            $dd2 = @{ Armed = $true; IsOff = { $false }; MayAct = $mv }
            Check ("14 Test-GuardMayAct: broken MayAct variant #{0} => not allowed" -f $mi) ((Test-GuardMayAct $dd2) -eq $false)
        }
        Check '14 Test-GuardMayAct: not armed => not allowed' ((Test-GuardMayAct @{ Armed = 'yes'; IsOff = { $false }; MayAct = { $true } }) -eq $false)
        Check '14 Test-GuardMayAct: ram-guard.off check says off => not allowed' ((Test-GuardMayAct @{ Armed = $true; IsOff = { $true }; MayAct = { $true } }) -eq $false)

        # --- item 3: the CLI gate (flags + marker validity), re-read on every call ---
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        Check '14 CLI gate: valid marker, no flags => allowed' ((Test-GuardCliMayAct) -eq $true)
        [IO.File]::WriteAllText((Join-Path $d 'ram-guard.off'), 'off', $utf8)
        Check '14 CLI gate: ram-guard.off appears => not allowed' ((Test-GuardCliMayAct) -eq $false)
        Remove-Item -LiteralPath (Join-Path $d 'ram-guard.off')
        Check '14 CLI gate: off file removed => allowed again' ((Test-GuardCliMayAct) -eq $true)
        [IO.File]::WriteAllText((Join-Path $d 'emergency-stop.flag'), 'x', $utf8)
        Check '14 CLI gate: emergency-stop.flag (file) => not allowed' ((Test-GuardCliMayAct) -eq $false)
        Remove-Item -LiteralPath (Join-Path $d 'emergency-stop.flag')
        New-Item -ItemType Directory -Path (Join-Path $d 'emergency-stop.flag') | Out-Null
        Check '14 CLI gate: emergency-stop.flag as a directory => not allowed (fail closed)' ((Test-GuardCliMayAct) -eq $false)
        Remove-Item -LiteralPath (Join-Path $d 'emergency-stop.flag') -Recurse
        Remove-Item -LiteralPath (Join-Path $d $markerName)
        Check '14 CLI gate: marker removed => not allowed' ((Test-GuardCliMayAct) -eq $false)

        # --- item 3: a flag appearing mid-cycle stops further kills (in-process run loop, fake rig, real CLI gate) ---
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        $flag = Join-Path $d 'emergency-stop.flag'
        $rig = New-Rig -Mem $mem -Facts @($v1, $v2, $v3)
        $rig.Deps['Stop'] = { param($f) $rig.Stops = @($rig.Stops) + ('{0}:{1}' -f $f.Name, $f.Pid); [IO.File]::WriteAllText($flag, 'x'); 'killed' }.GetNewClosure()
        $u = Invoke-RunUnit 3 $rig
        $sk = @(Get-Ev $d 'skipped' | Where-Object { $_.reason -ceq 'not_allowed' })
        Check '14 emergency-stop.flag appears after the first kill => the second and third victims are NOT stopped, skipped/not_allowed reported' ($u.Code -eq 0 -and $rig.Stops.Count -eq 1 -and $rig.Stops[0] -eq 'v1:101' -and @(Get-Ev $d 'killed').Count -eq 1 -and $sk.Count -ge 1) ("code=$($u.Code) stops=$($rig.Stops -join ';') ev=$(Get-EvTypes $d)")

        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        $offp = Join-Path $d 'ram-guard.off'
        $rig = New-Rig -Mem $mem -Facts @($v1, $v2, $v3)
        $rig.Deps['Stop'] = { param($f) $rig.Stops = @($rig.Stops) + ('{0}:{1}' -f $f.Name, $f.Pid); [IO.File]::WriteAllText($offp, 'x'); 'killed' }.GetNewClosure()
        $u = Invoke-RunUnit 3 $rig
        Check '14 ram-guard.off appears after the first kill => no further victim is stopped' ($u.Code -eq 0 -and $rig.Stops.Count -eq 1) ("stops=$($rig.Stops -join ';')")

        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        $cfgp = Join-Path $d 'ram-guard.json'
        $rig = New-Rig -Mem $mem -Facts @($v1, $v2, $v3)
        $rig.Deps['Stop'] = { param($f) $rig.Stops = @($rig.Stops) + ('{0}:{1}' -f $f.Name, $f.Pid); [IO.File]::WriteAllText($cfgp, '{"mode":"active","kill_list":[{"name":"v9"}]}'); 'killed' }.GetNewClosure()
        $u = Invoke-RunUnit 3 $rig
        Check '14 config edited after the first kill (marker no longer valid) => no further victim is stopped' ($u.Code -eq 0 -and $rig.Stops.Count -eq 1) ("stops=$($rig.Stops -join ';')")

        # --- item 4: events_unwritable ---
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        $evp = Join-Path $d 'events.jsonl'
        $rig = New-Rig -Mem $mem -Facts @($v1, $v2, $v3)
        $rig.T = [DateTime]::UtcNow   # state.json kill stamps are validated against the real clock by -Status
        $rig.Deps['Stop'] = { param($f) $rig.Stops = @($rig.Stops) + ('{0}:{1}' -f $f.Name, $f.Pid); [IO.File]::Delete($evp); [void][IO.Directory]::CreateDirectory($evp); 'killed' }.GetNewClosure()
        $u = Invoke-RunUnit 3 $rig
        $r = Invoke-Cli @('-Status') $d
        Check '14 events file becomes unwritable after a real kill => the cycle stops (one stop only) and -Status shows events_unwritable' ($u.Code -eq 0 -and $rig.Stops.Count -eq 1 -and $r.Text -match 'events_unwritable') ("stops=$($rig.Stops -join ';') status=$($r.Text)")

        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        New-Item -ItemType Directory -Path (Join-Path $d 'events.jsonl') | Out-Null
        $rig = New-Rig -Mem $mem -Facts @($v1, $v2, $v3)
        $u = Invoke-RunUnit 3 $rig
        $r = Invoke-Cli @('-Status') $d
        Check '14 events file unwritable BEFORE any kill => nothing is stopped, events_unwritable reported' ($u.Code -eq 0 -and $rig.Stops.Count -eq 0 -and $r.Text -match 'events_unwritable') ("stops=$($rig.Stops.Count) status=$($r.Text)")

        # --- item 7: the marker is bound to the config and catalog it armed ---
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        $cfgPath = Join-Path $d 'ram-guard.json'
        $r = Invoke-Cli @('-Arm') $d
        $plan = Get-GuardRunPlan (Read-RamGuardConfig $cfgPath -NoAudit)
        Check '14 marker: unchanged after the real -Arm => armed, mode active' ($r.Code -eq 0 -and $plan.Armed -eq $true -and $plan.Config.mode -ceq 'active') $r.Text
        $mk = [IO.File]::ReadAllText((Join-Path $d $markerName))
        Check '14 marker stores the SHA-256 of ram-guard.json and catalog.json' ($mk.Contains('config_sha256 ' + (Get-GuardFileSha256 $cfgPath)) -and $mk.Contains('catalog_sha256 ' + (Get-GuardFileSha256 (Get-GuardCatalogFile))) -and (Get-GuardFileSha256 $cfgPath).Length -eq 64) $mk
        $origText = [IO.File]::ReadAllText($cfgPath)
        # (a) kill_list edited after -Arm, mode left active
        [void](Write-Config $d '{"mode":"active","kill_list":[{"name":"v1"},{"name":"v2"}]}')
        $plan = Get-GuardRunPlan (Read-RamGuardConfig $cfgPath -NoAudit)
        Check '14 marker: kill_list edited after -Arm => NOT armed, mode downgraded to dryrun, not_armed note' ($plan.Armed -eq $false -and $plan.Config.mode -ceq 'dryrun' -and @($plan.Notes) -ccontains 'not_armed')
        $rig = New-Rig -Mem $mem -Facts @($v1, $v2, $v3)
        $u = Invoke-RunUnit 3 $rig
        $sk = @(Get-Ev $d 'skipped' | Where-Object { $_.reason -ceq 'not_armed' })
        Check '14 marker: kill_list edited after -Arm => -Run kills nothing and reports skipped/not_armed' ($u.Code -eq 0 -and $rig.Stops.Count -eq 0 -and $sk.Count -ge 1 -and @(Get-Ev $d 'killed').Count -eq 0) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
        # re-arming restores it
        $r = Invoke-Cli @('-Arm') $d
        $plan = Get-GuardRunPlan (Read-RamGuardConfig $cfgPath -NoAudit)
        Check '14 marker: re-running -Arm after the edit arms again' ($r.Code -eq 0 -and $plan.Armed -eq $true)
        # (b) mode active -> dryrun -> active by hand: byte-identical text but another mtime
        $origText = [IO.File]::ReadAllText($cfgPath)
        [IO.File]::WriteAllText($cfgPath, $origText.Replace('active', 'dryrun'), $utf8)
        $plan = Get-GuardRunPlan (Read-RamGuardConfig $cfgPath -NoAudit)
        Check '14 marker: mode edited to dryrun => not armed' ($plan.Armed -eq $false -and $plan.Config.mode -ceq 'dryrun')
        [IO.File]::WriteAllText($cfgPath, $origText, $utf8)
        [IO.File]::SetLastWriteTimeUtc($cfgPath, [DateTime]::UtcNow.AddSeconds(7))
        $plan = Get-GuardRunPlan (Read-RamGuardConfig $cfgPath -NoAudit)
        Check '14 marker: mode put back to active by hand => config mtime differs => NOT armed' ($plan.Armed -eq $false -and $plan.Config.mode -ceq 'dryrun' -and (Test-GuardMarker) -eq $false)
        $rig = New-Rig -Mem $mem -Facts @($v1, $v2, $v3)
        $u = Invoke-RunUnit 3 $rig
        Check '14 marker: mode active->dryrun->active by hand => -Run kills nothing' ($u.Code -eq 0 -and $rig.Stops.Count -eq 0) ("stops=$($rig.Stops.Count)")
        # (c) the catalog is hashed too (a throwaway copy of the catalog)
        $cdir = New-CaseDir 'cat'
        Copy-Item -LiteralPath (Join-Path $savedClassifyDir 'catalog.json') -Destination (Join-Path $cdir 'catalog.json')
        $script:GuardClassifyDir = $cdir
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        Check '14 marker: catalog unchanged => valid' ((Test-GuardMarker) -eq $true)
        [IO.File]::AppendAllText((Join-Path $cdir 'catalog.json'), ' ', $utf8)
        Check '14 marker: catalog edited after -Arm => not valid' ((Test-GuardMarker) -eq $false)
        Copy-Item -LiteralPath (Join-Path $savedClassifyDir 'catalog.json') -Destination (Join-Path $cdir 'catalog.json') -Force
        Check '14 marker: catalog restored byte for byte => valid again' ((Test-GuardMarker) -eq $true)
        Remove-Item -LiteralPath (Join-Path $cdir 'catalog.json')
        Check '14 marker: catalog missing => not valid (fail closed)' ((Test-GuardMarker) -eq $false)
        $script:GuardClassifyDir = $savedClassifyDir
        # (d) hostile marker contents
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl3)
        Write-GuardMarkerFile
        $good = [IO.File]::ReadAllText((Join-Path $d $markerName))
        $mp = Join-Path $d $markerName
        Check '14 marker: the written marker is valid (baseline for the hostile variants)' ((Test-GuardMarker) -eq $true)
        [IO.File]::WriteAllText($mp, 'armed', $utf8)
        Check '14 marker: old format (just "armed") => not valid' ((Test-GuardMarker) -eq $false)
        [IO.File]::WriteAllText($mp, $good.Replace("`n", "`r`n"), $utf8)
        Check '14 marker: CRLF line endings are accepted' ((Test-GuardMarker) -eq $true)
        [IO.File]::WriteAllBytes($mp, [byte[]](@(0xEF, 0xBB, 0xBF) + $utf8.GetBytes($good)))
        Check '14 marker: a UTF-8 BOM in front is accepted' ((Test-GuardMarker) -eq $true)
        [IO.File]::WriteAllBytes($mp, [byte[]]($utf8.GetBytes($good) + [byte[]]@(0)))
        Check '14 marker: a NUL byte => not valid' ((Test-GuardMarker) -eq $false)
        [IO.File]::WriteAllText($mp, ($good + ('x' * 8000)), $utf8)
        Check '14 marker: oversize (8 KB) => not valid' ((Test-GuardMarker) -eq $false)
        [IO.File]::WriteAllText($mp, $good.ToUpperInvariant(), $utf8)
        Check '14 marker: upper-case hashes / keys => not valid' ((Test-GuardMarker) -eq $false)
        $short = [regex]::Replace($good, '(config_sha256 [0-9a-f]{63})[0-9a-f]', '$1')
        [IO.File]::WriteAllText($mp, $short, $utf8)
        Check '14 marker: truncated config hash (63 hex) => not valid' ((Test-GuardMarker) -eq $false)
        [IO.File]::WriteAllBytes($mp, [byte[]](0xFF, 0xFE, 0x00, 0x80))
        Check '14 marker: invalid UTF-8 => not valid' ((Test-GuardMarker) -eq $false)
        [IO.File]::WriteAllText($mp, $good, $utf8)
        Check '14 marker: restored => valid' ((Test-GuardMarker) -eq $true)

        # --- item 9: -Status / -Arm validation never append refused_entry ---
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d '{"mode":"dryrun","kill_list":[{"name":"explorer"}]}')
        $r = Invoke-Cli @('-Status') $d
        Check '14 -Status with a forbidden kill_list entry: non-zero, message, and NO events.jsonl created' ($r.Code -ne 0 -and $r.Text -match 'rifiutata' -and -not (Test-Path -LiteralPath (Join-Path $d 'events.jsonl'))) ("code=$($r.Code) $($r.Text)")
        Use-DataDir $d
        Write-GuardEvent 'skipped' @{ reason = 'seed'; outcome = 'x' }
        $before = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $d 'events.jsonl')))
        foreach ($act in '-Status', '-Arm', '-Status') {
            $r = Invoke-Cli @($act) $d
            $after = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $d 'events.jsonl')))
            Check ("14 $act with a forbidden entry leaves events.jsonl byte for byte unchanged") ($r.Code -ne 0 -and $before -ceq $after) ("code=$($r.Code)")
        }
        $r = Invoke-Cli @('-Run', '-MaxCycles', '1', '-IntervalSeconds', '0') $d
        Check '14 -Run with a forbidden entry still records refused_entry (the audit stays on the path that acts)' ($r.Code -ne 0 -and @(Get-Ev $d 'refused_entry').Count -ge 1) ("code=$($r.Code) $($r.Text)")
        $threw = $false
        try { [void](Read-RamGuardConfig (Join-Path $d 'ram-guard.json') -NoAudit) } catch { $threw = $true }
        Check '14 Read-RamGuardConfig -NoAudit still throws on a forbidden entry (fail closed)' $threw

        # --- item 8: -Install refuses a script under .claude\worktrees (copies of the script in throwaway dirs) ---
        $tn = 'RyzhukRamGuardSelftest-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
        $d = New-CaseDir; Use-DataDir $d
        $wtNames = @(
            @{ n = 'plain'; sub = 'plain\scripts'; refuse = $false },
            @{ n = 'worktree'; sub = '.claude\worktrees\wt1\scripts'; refuse = $true },
            @{ n = 'worktree upper case'; sub = '.CLAUDE\WORKTREES\wt1\scripts'; refuse = $true },
            @{ n = 'worktree non-ASCII name'; sub = ('.claude\worktrees\wt-' + [char]0x00E8 + [char]0x00DF + '\scripts'); refuse = $true },
            @{ n = 'similar name worktreesX'; sub = '.claude\worktreesX\scripts'; refuse = $false }
        )
        try {
            foreach ($w in $wtNames) {
                $dest = Join-Path (New-CaseDir 'wt') $w.sub
                New-Item -ItemType Directory -Force -Path $dest | Out-Null
                Copy-Item -LiteralPath (Join-Path $scripts 'ram-guard.ps1') -Destination $dest
                Copy-Item -LiteralPath (Join-Path $scripts 'ram-guard') -Destination $dest -Recurse
                $script:CliPath = Join-Path $dest 'ram-guard.ps1'
                $r = Invoke-Cli @('-Install', '-WhatIf', '-TaskName', $tn) $d
                if ($w.refuse) {
                    Check ("14 -Install -WhatIf from a script in a {0} path => exit 2 and a clear message" -f $w.n) ($r.Code -eq 2 -and $r.Text -match 'worktrees' -and $r.Text -match 'AllowWorktree') ("code=$($r.Code) $($r.Text)")
                    $r = Invoke-Cli @('-Install', '-WhatIf', '-AllowWorktree', '-TaskName', $tn) $d
                    Check ("14 -Install -WhatIf -AllowWorktree from a {0} path => allowed (exit 0)" -f $w.n) ($r.Code -eq 0) ("code=$($r.Code) $($r.Text)")
                }
                else {
                    Check ("14 -Install -WhatIf from a {0} path => allowed (exit 0)" -f $w.n) ($r.Code -eq 0) ("code=$($r.Code) $($r.Text)")
                }
            }
            Check '14 the refused installs created no task and nothing in the data dir' ($null -eq (Get-ScheduledTask -TaskName $tn -ErrorAction SilentlyContinue) -and @(Get-ChildItem -LiteralPath $d -Force).Count -eq 0)
        }
        finally { $script:CliPath = $savedCliPath }
        Check '14 Test-GuardWorktreePath: forward slashes and a trailing worktrees dir are recognised' ((Test-GuardWorktreePath 'C:/x/.claude/worktrees/a/b.ps1') -and (Test-GuardWorktreePath 'C:\x\.claude\worktrees') -and -not (Test-GuardWorktreePath 'C:\x\claude\worktrees\a.ps1'))
    }
    finally {
        $script:CliPath = $savedCliPath
        $script:GuardClassifyDir = $savedClassifyDir
        $script:GuardCliSink = $null
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 15: security review round 2 (catalog hash of the parsed bytes, empty level never kills) ----------------------
function Get-TestSha256([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { (($sha.ComputeHash([IO.File]::ReadAllBytes($Path)) | ForEach-Object { $_.ToString('x2') }) -join '') } finally { $sha.Dispose() }
}
function Invoke-Section15-Round2 {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    $savedClassifyDir = $script:GuardClassifyDir
    $script:GulOrig = (Get-Command Get-UselessLevel -CommandType Function).ScriptBlock
    $script:GulPhase = 'fresh'
    $script:GulMode = 'null'
    # Shadow of Get-UselessLevel visible to everything called from this function (dynamic scope): after the IsOff dep flipped the
    # phase to 'stale' it returns $null or throws, which is exactly the "stale pass" of the cycle loop.
    function Get-UselessLevel {
        if ($script:GulPhase -ceq 'stale') { if ($script:GulMode -ceq 'throw') { throw 'level boom' }; return $null }
        & $script:GulOrig @args
    }
    $c1 = $null
    try {
        $v1 = New-V 'v1' 900 101
        $kl = '{"mode":"active","kill_list":[{"name":"v1"}]}'
        $mem = @(90, 90, 90, 90, 90, 90)
        $srcCat = Join-Path $savedClassifyDir 'catalog.json'

        # --- item 1: Read-GuardCatalogChecked hashes the exact bytes it parsed ---
        $cdir = New-CaseDir 'cat'
        $cp = Join-Path $cdir 'catalog.json'
        Copy-Item -LiteralPath $srcCat -Destination $cp
        $rc = Read-GuardCatalogChecked $cp
        Check '15 Read-GuardCatalogChecked: Sha256 is the SHA-256 of the file bytes (independent computation) and entries are returned' ($rc.Sha256 -ceq (Get-TestSha256 $cp) -and @($rc.Entries).Count -gt 0) ("sha=$($rc.Sha256)")
        Check '15 Read-GuardCatalog still returns the plain entries array' (@(Read-GuardCatalog $cp).Count -eq @($rc.Entries).Count)
        $xb = [IO.File]::ReadAllBytes($cp)
        [IO.File]::WriteAllBytes($cp, [byte[]](@(0xEF, 0xBB, 0xBF) + $xb))
        $rb = Read-GuardCatalogChecked $cp
        Check '15 Read-GuardCatalogChecked: a BOM is part of the hashed bytes (hash differs, still parses)' ($rb.Sha256 -ceq (Get-TestSha256 $cp) -and $rb.Sha256 -cne $rc.Sha256 -and @($rb.Entries).Count -eq @($rc.Entries).Count)
        [IO.File]::WriteAllBytes($cp, [byte[]]($xb + [byte[]]@(0)))
        $threw = $false
        try { [void](Read-GuardCatalogChecked $cp) } catch { $threw = $true }
        Check '15 Read-GuardCatalogChecked: NUL byte still throws (fail closed)' $threw

        # --- item 1: swapped then restored between the read and the kill => no kill ---
        foreach ($swap in @($true, $false)) {
            $cdir = New-CaseDir 'cat'
            $cp = Join-Path $cdir 'catalog.json'
            Copy-Item -LiteralPath $srcCat -Destination $cp
            $script:GuardClassifyDir = $cdir
            $d = New-CaseDir; Use-DataDir $d
            [void](Write-Config $d $kl)
            Write-GuardMarkerFile
            $xb = [IO.File]::ReadAllBytes($cp)
            $rig = New-Rig -Mem $mem -Facts @($v1)
            [void]$rig.Deps.Remove('Catalog')   # the cycle must read the real (throwaway) catalog file
            $rig.CatPath = $cp; $rig.X = $xb; $rig.Y = [byte[]]($xb + [byte[]]@(0x0A, 0x20)); $rig.Swap = $swap
            $rig.Deps['GetFacts'] = { if ($rig.Swap) { [IO.File]::WriteAllBytes($rig.CatPath, $rig.Y) }; , @($rig.Facts) }.GetNewClosure()
            $rig.Deps['IsOff'] = { [IO.File]::WriteAllBytes($rig.CatPath, $rig.X); $false }.GetNewClosure()
            $u = Invoke-RunUnit 3 $rig
            $same = ((Get-TestSha256 $cp) -ceq (Get-GuardFileSha256 $cp))
            if ($swap) {
                Check '15 catalog swapped before the read and restored before the kill (file hash equals the marker again) => NO kill' ($u.Code -eq 0 -and $rig.Stops.Count -eq 0 -and @(Get-Ev $d 'killed').Count -eq 0 -and (Test-GuardMarker) -eq $true) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
            }
            else {
                Check '15 positive control: catalog never swapped => the victim is closed' ($u.Code -eq 0 -and $rig.Stops.Count -eq 1 -and @(Get-Ev $d 'killed').Count -eq 1) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
            }
        }
        $script:GuardClassifyDir = $savedClassifyDir

        # --- item 2: a null / throwing level in the stale pass of the cycle never reaches the stop ---
        foreach ($m in 'null', 'throw') {
            $d = New-CaseDir; Use-DataDir $d
            [void](Write-Config $d $kl)
            Write-GuardMarkerFile
            $script:GulMode = $m
            $script:GulPhase = 'fresh'
            $rig = New-Rig -Mem $mem -Facts @($v1)
            $rig.Deps['IsOff'] = { $script:GulPhase = 'stale'; $false }
            $u = Invoke-RunUnit 3 $rig
            $script:GulPhase = 'fresh'
            Check ("15 Get-UselessLevel returns/throws ($m) in the stale pass => victim NOT stopped, nothing killed") ($u.Code -eq 0 -and $rig.Stops.Count -eq 0 -and @(Get-Ev $d 'killed').Count -eq 0) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")
        }
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d $kl)
        Write-GuardMarkerFile
        $rig = New-Rig -Mem $mem -Facts @($v1)
        $u = Invoke-RunUnit 3 $rig
        Check '15 positive control: level A in the stale pass => the victim is closed' ($u.Code -eq 0 -and $rig.Stops.Count -eq 1) ("stops=$($rig.Stops.Count) ev=$(Get-EvTypes $d)")

        # Stop-Victim itself: called from the cycle (-RequireLevel) an empty level is 'protected' without touching the process
        $d = New-CaseDir; Use-DataDir $d
        $lock = Join-Path $d 'nolock.txt'
        $cfg = New-GuardDefaultConfig
        $c1 = Start-FakeChild
        $f = Get-RealFact $c1.Id $d
        $r = Stop-Victim $f -Config $cfg -LockPath $lock -RequireLevel $true
        Check '15 Stop-Victim -RequireLevel with no level => protected, NOT killed' ($r -eq 'protected' -and -not $c1.HasExited) ("r=$r")
        $r = Stop-Victim $f -Config $cfg -LockPath $lock -RequireLevel $true -Level ''
        Check '15 Stop-Victim -RequireLevel with an empty level => protected, NOT killed' ($r -eq 'protected' -and -not $c1.HasExited) ("r=$r")
    }
    finally {
        Stop-FakeChild $c1
        $script:GuardClassifyDir = $savedClassifyDir
        $script:GulPhase = 'fresh'
        $script:GuardCliSink = $null
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 16: shipped template scripts/ram-guard/ram-guard.recommended.json (PROCGUARD1-s1) ------------------------------
# Data only: the template must be valid, unchanged input of Read-RamGuardConfig (copy to <data dir>\ram-guard.json).
$script:TplPath = Join-Path $moduleDir 'ram-guard.recommended.json'
$script:TplKill = @('NitroSense', 'NVIDIA Overlay', 'CrossDeviceService', 'CrossDeviceResume', 'WhatsApp.Root', 'PhoneExperienceHost',
    'AMDRSSrcExt', 'RadeonSoftware', 'GooglePlayGamesServices', 'WidgetBoard', 'AcerService', 'AcerQAAgent')
$script:TplProtect = @('claude', 'ollama', 'python', 'dotnet', 'git', 'Ryzhuk.Assistant.Host', 'chrome', 'msedgewebview2', 'node')

function Get-TplText { if (Test-Path -LiteralPath $script:TplPath) { [IO.File]::ReadAllText($script:TplPath, $utf8) } else { '' } }
# Copy the shipped template to <dir>\ram-guard.json byte for byte (a missing template leaves nothing: defaults, so the checks go red).
function Copy-Template([string]$dir) {
    $p = Join-Path $dir 'ram-guard.json'
    if (Test-Path -LiteralPath $script:TplPath) { Copy-Item -LiteralPath $script:TplPath -Destination $p -Force }
    $p
}
# Insert one raw JSON kill_list entry first in the template text; $null when the template has no kill_list array to patch.
function Add-TplKillEntry([string]$text, [string]$entryJson) {
    $m = [regex]::Match($text, '"kill_list"\s*:\s*\[')
    if (-not $m.Success) { return $null }
    $text.Insert($m.Index + $m.Length, $entryJson + ',')
}
function Get-TplFact([string]$name, [hashtable]$o = @{}) {
    New-Fact (Mx @{ Name = $name; Path = ('C:\Temp\{0}.exe' -f $name); AgeMin = 60 } $o)
}

# The shipped template PLUS the claude session_idle entry that PROCGUARD1-fix2 removed from it. The engine capability stays
# (and stays tested through this config); the product never ships or arms it. Read through the real reader, not hand-built.
function Read-IdleCapabilityConfig {
    $prev = $env:RYZHUK_RAMGUARD_DATA
    $d = New-CaseDir; Use-DataDir $d
    $txt = Add-TplKillEntry (Get-TplText) '{ "name": "claude", "min_age_min": 10, "condition": "session_idle" }'
    if ($null -eq $txt) { $env:RYZHUK_RAMGUARD_DATA = $prev; return (New-Cfg) }
    $r = Try-ReadConfig (Write-Config $d $txt)
    $env:RYZHUK_RAMGUARD_DATA = $prev
    $(if ($r.Ok) { $r.Config } else { New-Cfg })
}

function Invoke-Section16-Template {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    try {
        $none = @()
        $base = Get-TplText

        # --- template-valid ---
        Check '16 template-valid: file ships in scripts/ram-guard' (Test-Path -LiteralPath $script:TplPath)
        $bytes = $(if (Test-Path -LiteralPath $script:TplPath) { [IO.File]::ReadAllBytes($script:TplPath) } else { [byte[]]@() })
        Check '16 template-valid: ASCII only, no BOM, no NUL, small' ($bytes.Length -gt 0 -and $bytes.Length -lt 8192 -and @($bytes | Where-Object { $_ -ge 128 -or $_ -eq 0 }).Count -eq 0)
        $dupKeys = @()
        foreach ($k in 'mode', 'thresholds', 'kill_list', 'protect', 'heuristic_enabled', 'high', 'low') {
            if ([regex]::Matches($base, ('"{0}"\s*:' -f $k)).Count -ne 1) { $dupKeys += $k }
        }
        Check '16 template-valid: every top-level/threshold key appears exactly once (the 5.1 JSON parser keeps the last duplicate silently)' ($dupKeys.Count -eq 0) ($dupKeys -join ',')
        $d = New-CaseDir; Use-DataDir $d
        $r = Try-ReadConfig (Copy-Template $d)
        Check '16 template-valid: Read-RamGuardConfig accepts the template unchanged' $r.Ok $r.Message
        if ($r.Ok) {
            $c = $r.Config
            Check '16 template-valid: mode stays dryrun (arming is a separate step)' ($c.mode -ceq 'dryrun')
            Check '16 template-valid: thresholds high 86 / low 76, the rest default' ($c.thresholds.high -eq 86 -and $c.thresholds.low -eq 76 -and $c.thresholds.consecutive_readings -eq 3 -and $c.thresholds.cycle_seconds -eq 10 -and $c.thresholds.kill_wait_seconds -eq 3 -and $c.thresholds.max_kills_per_hour -eq 6 -and $c.thresholds.cooldown_minutes -eq 10)
            Check '16 template-valid: 13 kill_list entries (the 12 names in order, then the one narrow s2 entry node; no claude entry)' ((@($c.kill_list).Count -eq 13) -and ((@($c.kill_list | ForEach-Object { $_.name }) -join '|') -ceq (($script:TplKill + @('node')) -join '|')))
            Check '16 template-valid: the 12 plain entries are min_age_min 10 + no_window, no path, no fragment' (@($c.kill_list | Select-Object -First 12 | Where-Object { $_.min_age_min -eq 10 -and $_.condition -ceq 'no_window' -and $null -eq $_.path -and $null -eq $_.cmdline_contains }).Count -eq 12)
            Check '16 template-valid: protect list is exactly the 9 owner names' ((@($c.protect) -join '|') -ceq ($script:TplProtect -join '|'))
            Check '16 template-valid: heuristic stays off' ($c.heuristic_enabled -eq $false)
            Check '16 template-valid: no kill_list name is also in protect, except the narrow s2 entry node' ((@($c.kill_list | Where-Object { $n = $_.name; @($c.protect | Where-Object { $_ -ieq $n }).Count -gt 0 } | ForEach-Object { $_.name }) -join '|') -ceq 'node')
        }
        $cfg = $(if ($r.Ok) { $r.Config } else { New-Cfg })

        # --- template-entries-reach-A ---
        foreach ($n in $script:TplKill) {
            $f = Get-TplFact $n
            $entry = @($cfg.kill_list | Where-Object { $_.name -ceq $n })[0]
            Check ("16 template-entries-reach-A: [{0}] not deny-listed, not protected, entry matches, level A" -f $n) ((-not (Test-DenyListed $n)) -and ((Get-Prot $f $cfg).Protected -eq $false) -and ($null -ne $entry) -and (Test-GuardKillEntryMatch $entry $f) -and ((Get-Lvl $f $cfg $none) -ceq 'A')) ("prot=" + (Get-Prot $f $cfg).Reason)
        }
        Check '16 template-entries-reach-A: a name outside the template stays unclassified (the checks above can fail)' ($null -eq (Get-Lvl (Get-TplFact 'SomethingElse') $cfg $none))

        # --- template-window-age-guard ---
        foreach ($n in $script:TplKill) {
            $okWin = ($null -eq (Get-Lvl (Get-TplFact $n @{ HasVisibleWindow = $true }) $cfg $none))
            $okAge5 = ($null -eq (Get-Lvl (Get-TplFact $n @{ AgeMin = 5 }) $cfg $none))
            $okAge9 = ($null -eq (Get-Lvl (Get-TplFact $n @{ AgeMin = 9 }) $cfg $none))
            $okAge10 = ((Get-Lvl (Get-TplFact $n @{ AgeMin = 10 }) $cfg $none) -ceq 'A')
            Check ("16 template-window-age-guard: [{0}] visible window / age 5 / age 9 give no level, age 10 gives A" -f $n) ($okWin -and $okAge5 -and $okAge9 -and $okAge10) "win=$okWin a5=$okAge5 a9=$okAge9 a10=$okAge10"
        }

        # --- template-protect-wins ---
        $mixed = New-Object System.Collections.Generic.List[object]
        $extra = New-Object System.Collections.Generic.List[object]
        $pid0 = 7000
        foreach ($n in $script:TplProtect) {
            $pid0++
            $mixed.Add((Get-TplFact $n @{ Pid = $pid0 }))
            $extra.Add((New-KillEntry $n $null 0 'no_window'))
        }
        $cfgPlus = New-Cfg @{ protect = $cfg.protect; kill_list = (@($cfg.kill_list) + @($extra.ToArray())) }
        Check '16 template-protect-wins: no protected name is selected even with a same-name kill_list entry added' (@(Select-Victims $mixed.ToArray() $cfgPlus $none).Count -eq 0) (Get-Names (Select-Victims $mixed.ToArray() $cfgPlus $none))
        $cfgNoProt = New-Cfg @{ protect = @(); kill_list = $cfgPlus.kill_list }
        Check '16 template-protect-wins: control, without the protect list the same facts ARE selected (9)' (@(Select-Victims $mixed.ToArray() $cfgNoProt $none).Count -eq 9)
        foreach ($n in $script:TplProtect) {
            $r1 = Get-Prot (Get-TplFact $n) $cfgPlus
            Check ("16 template-protect-wins: [{0}] protected as owner_protect_list" -f $n) ($r1.Protected -eq $true -and $r1.Reason -ceq 'owner_protect_list') $r1.Reason
        }
        $killFacts = @()
        for ($i = 0; $i -lt $script:TplKill.Count; $i++) { $killFacts += (Get-TplFact $script:TplKill[$i] @{ Pid = (7100 + $i) }) }
        Check '16 template-protect-wins: with the real template the 12 kill_list names are selected and the 9 protected ones are not' (@(Select-Victims ($killFacts + $mixed.ToArray()) $cfg $none).Count -eq 12)

        # --- template-hostile-* (hostile pass: malformed, oversize, wrong argument, duplicate, path/encoding abuse) ---
        Check '16 template-hostile: base template text is available for the variants' ($base.Length -gt 100)
        $hostile = [ordered]@{}
        $hostile['duplicate-entry'] = Add-TplKillEntry $base '{"name":"nitrosense","min_age_min":10,"condition":"no_window"}'
        $hostile['deny-listed-MsMpEng'] = Add-TplKillEntry $base '{"name":"MsMpEng","min_age_min":10,"condition":"no_window"}'
        $hostile['deny-listed-explorer.exe'] = Add-TplKillEntry $base '{"name":"explorer.exe"}'
        $hostile['wildcard-star'] = Add-TplKillEntry $base '{"name":"Nitro*"}'
        $hostile['wildcard-question'] = Add-TplKillEntry $base '{"name":"Nitro?ense"}'
        $hostile['path-separator-backslash'] = Add-TplKillEntry $base '{"name":"a\\b"}'
        $hostile['path-separator-slash'] = Add-TplKillEntry $base '{"name":"../evil"}'
        $hostile['drive-colon'] = Add-TplKillEntry $base '{"name":"C:evil"}'
        $hostile['escaped-NUL-in-name'] = Add-TplKillEntry $base '{"name":"evil\u0000x"}'
        $hostile['escaped-CRLF-in-name'] = Add-TplKillEntry $base '{"name":"evil\r\nx"}'
        $hostile['name-300-chars'] = Add-TplKillEntry $base ('{"name":"' + ('a' * 300) + '"}')
        $hostile['unknown-entry-key'] = Add-TplKillEntry $base '{"name":"zzz","cmdline":"x"}'
        $hostile['relative-path-entry'] = Add-TplKillEntry $base '{"name":"zzz","path":"..\\x.exe"}'
        $hostile['mode-wrong-case'] = $(if ($base) { $base -creplace '"dryrun"', '"DRYRUN"' } else { $null })
        $hostile['truncated'] = $(if ($base.Length -gt 100) { $base.Substring(0, [int]($base.Length / 2)) } else { $null })
        $hostile['trailing-comma'] = $(if ($base) { [regex]::Replace($base, '\}\s*$', ',}') } else { $null })
        $many = New-Object System.Collections.Generic.List[string]
        for ($i = 0; $i -lt 600; $i++) { $many.Add(('{{"name":"proc{0}"}}' -f $i)) }
        $hostile['600-entry-list'] = '{"mode":"dryrun","kill_list":[' + ($many -join ',') + ']}'
        $hostile['oversize-2MB'] = $(if ($base) { $base + (' ' * 2MB) } else { $null })
        foreach ($k in $hostile.Keys) {
            $txt = $hostile[$k]
            $d = New-CaseDir; Use-DataDir $d
            if ($null -eq $txt -or $txt -ceq $base) { Check "16 template-hostile-$k : variant could be built (patch point found)" $false; continue }
            $rr = Try-ReadConfig (Write-Config $d $txt)
            Check "16 template-hostile-$k : fails closed with RamGuardConfigError" (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError') ("ok=$($rr.Ok) type=$($rr.Type) $($rr.Message)")
        }
        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllBytes((Join-Path $d 'ram-guard.json'), [byte[]]($utf8.GetBytes($base) + [byte[]]@(0)))
        $rr = Try-ReadConfig (Join-Path $d 'ram-guard.json')
        Check '16 template-hostile-NUL-byte : template plus a raw NUL byte fails closed' ($base.Length -gt 100 -and -not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError') $rr.Message
        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllBytes((Join-Path $d 'ram-guard.json'), [byte[]]($utf8.GetBytes($base) + [byte[]](0xC3, 0x28)))
        $rr = Try-ReadConfig (Join-Path $d 'ram-guard.json')
        Check '16 template-hostile-invalid-utf8 : invalid UTF-8 tail fails closed' ($base.Length -gt 100 -and -not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError') $rr.Message
        $rr = Try-ReadConfig ((Join-Path $d 'ram-guard.json') + "`0x")
        Check '16 template-hostile-path-NUL : NUL in the config path fails closed' (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError') $rr.Message

        # BOM and CRLF are tolerated by the reader (same as Section 13): the parsed result must be identical, never different.
        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllBytes((Join-Path $d 'ram-guard.json'), [byte[]]([byte[]](0xEF, 0xBB, 0xBF) + $utf8.GetBytes($base)))
        $rb = Try-ReadConfig (Join-Path $d 'ram-guard.json')
        Check '16 template-hostile-BOM : BOM-prefixed template gives the same config' ($rb.Ok -and $rb.Config.kill_list.Count -eq 13 -and $rb.Config.thresholds.high -eq 86 -and $rb.Config.mode -ceq 'dryrun') $rb.Message
        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllBytes((Join-Path $d 'ram-guard.json'), $utf8.GetBytes((($base -replace "`r`n", "`n") -replace "`n", "`r`n")))
        $rc = Try-ReadConfig (Join-Path $d 'ram-guard.json')
        Check '16 template-hostile-CRLF : CRLF template gives the same config' ($rc.Ok -and $rc.Config.kill_list.Count -eq 13 -and $rc.Config.protect.Count -eq 9) $rc.Message
        Check '16 template-hostile-shipped : shipped file has no BOM and no NUL' ($bytes.Length -gt 3 -and -not ($bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB) -and @($bytes | Where-Object { $_ -eq 0 }).Count -eq 0)

        # --- non-ASCII data dir + template-default-run (production default invocation, mode dryrun, nothing closed) ---
        $uni = ('rg-{0}-{1}' -f [char]0x00E8, [char]0x65E5)
        $d = New-CaseDir ('-' + $uni); Use-DataDir $d
        $cfgPath = Copy-Template $d
        $r = Try-ReadConfig ''
        Check '16 template-valid: non-ASCII data dir resolves ram-guard.json by default and reads it' ($r.Ok -and $r.Config.kill_list.Count -eq 13) $r.Message
        $hashBefore = Get-TestSha256 $cfgPath
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $r1 = Invoke-Cli @('-Status') $d
        Check '16 template-default-run: -Status exit 0, mode dryrun, not armed' ($r1.Code -eq 0 -and $r1.Text -match 'Modalita \(config\): dryrun' -and $r1.Text -match 'Armato: no') $r1.Text
        Check '16 template-default-run: -Status writes no events file' (-not (Test-Path -LiteralPath (Join-Path $d 'events.jsonl')))
        $r2 = Invoke-Cli @('-Run', '-MaxCycles', '1') $d
        $sw.Stop()
        Check '16 template-default-run: -Run -MaxCycles 1 exits 0' ($r2.Code -eq 0) ("code=$($r2.Code) $($r2.Text)")
        $types = @(Read-Events $d | ForEach-Object { $_.type })
        Check '16 template-default-run: no killed / kill_failed / armed event (dryrun closes nothing)' (@($types | Where-Object { $_ -in @('killed', 'kill_failed', 'armed') }).Count -eq 0) ($types -join ',')
        Check '16 template-default-run: never armed (no marker), config bytes unchanged' ((-not (Test-Path -LiteralPath (Join-Path $d 'armed.marker'))) -and ((Get-TestSha256 $cfgPath) -ceq $hashBefore))
        Check '16 template-default-run: one cycle at the default interval finishes quickly (< 120 s)' ($sw.Elapsed.TotalSeconds -lt 120) ("{0:N1}s" -f $sw.Elapsed.TotalSeconds)
    }
    finally {
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}

# ---- Section 17: kill_list cmdline_contains + session_idle (PROCGUARD1-s2) ------------------------------------------------
# Command lines are matched but never logged. Transcripts live under an injected temp "profile" ($script:GuardProfileRootOverride),
# never under the real %USERPROFILE%. Facts are built from synthetic snapshots through the real Build-GuardFacts.
$script:S17Uuid = '0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d'
$script:S17Pid = 8801
function New-S17Root { $d = New-CaseDir ('-pr' + [char]0x00E8 + [char]0x65E5); [void][IO.Directory]::CreateDirectory((Join-Path $d '.claude\projects')); $d }
# One transcript <root>\.claude\projects\<proj>\<uuid>.jsonl whose last write is $AgeMin minutes before $Now.
function Set-S17Transcript([string]$Root, [string]$Proj, [string]$Uuid, [double]$AgeMin, [datetime]$Now) {
    $dir = Join-Path $Root ('.claude\projects\' + $Proj)
    [void][IO.Directory]::CreateDirectory($dir)
    $p = Join-Path $dir ($Uuid + '.jsonl')
    Write-Text $p '{"type":"user"}'
    [IO.File]::SetLastWriteTimeUtc($p, $Now.ToUniversalTime().AddMinutes(-$AgeMin))
    $p
}
function New-S17Row([int]$ProcId, $ParentId, [string]$Name, [datetime]$Created, $CmdLine) {
    $row = New-SynRow $ProcId $ParentId $Name $Created
    Add-Member -InputObject $row -NotePropertyName CmdLine -NotePropertyValue $CmdLine
    $row
}
# One fact through Build-GuardFacts. $Over overrides snapshot fields; $ExtraRows are added to the snapshot.
function Get-S17Fact([string]$Name, $CmdLine, $Root, [datetime]$Now, [hashtable]$Over = @{}, $ExtraRows = @(), [int]$ProcId = 0, [switch]$NoCmdLineMember) {
    if ($ProcId -eq 0) { $ProcId = $script:S17Pid }
    if ($NoCmdLineMember) { $row = New-SynRow $ProcId 1 $Name ($Now.AddHours(-3)) } else { $row = New-S17Row $ProcId 1 $Name ($Now.AddHours(-3)) $CmdLine }
    $script:GuardExtraProtectedPids = @()
    $script:GuardProfileRootOverride = $Root
    try { $f = Build-GuardFacts (New-SynSnap (@($row) + @($ExtraRows)) $Over) $null $Now; @($f | Where-Object { $_.Pid -eq $ProcId })[0] }
    finally { $script:GuardProfileRootOverride = $null }
}
# All facts of a synthetic snapshot as a flat array (Build-GuardFacts returns one wrapped array).
function Get-S17All($Snap, [datetime]$Now) { $f = Build-GuardFacts $Snap $null $Now; @($f) }
function Get-S17Reasons($fact, $cfg) { "$((Get-Prot $fact $cfg).Reason)|$(Get-Lvl $fact $cfg @())" }
function Get-S17ConfigVerdict([string]$Entries) {
    $d = New-CaseDir; Use-DataDir $d
    Try-ReadConfig (Write-Config $d ('{"mode":"dryrun","kill_list":[' + $Entries + ']}'))
}
function New-S17NarrowEntry($Name, $Frag, $MinAge = 0, $Cond = $null) {
    [pscustomobject][ordered]@{ name = $Name; path = $null; min_age_min = $MinAge; condition = $Cond; cmdline_contains = $Frag }
}

function Invoke-Section17-CmdlineIdle {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    $script:GuardProfileRootOverride = $null
    $child = $null
    try {
        $now = Get-Date
        $u = $script:S17Uuid
        $d = New-CaseDir; Use-DataDir $d
        $tr = Try-ReadConfig (Copy-Template $d)
        Check '17 template-s2: the shipped template still reads cleanly' $tr.Ok $tr.Message
        $shipped = $(if ($tr.Ok) { $tr.Config } else { New-Cfg })
        # $tcfg = shipped template + the claude session_idle entry (engine capability, NOT in the product template): every
        # claude/session_idle case below runs against it; the node cases are unaffected by the extra entry.
        $tcfg = Read-IdleCapabilityConfig
        $easy = 'C:\Program Files\nodejs\node.exe C:\Users\x\Desktop\EasyBook\node_modules\next\dist\bin\next dev -p 3000'

        # --- template-s2: the narrow node entry; claude has NO session_idle entry (fix2) ---
        $ne = @($shipped.kill_list | Where-Object { $_.name -ceq 'node' })
        $ce = @($shipped.kill_list | Where-Object { $_.name -ceq 'claude' })
        Check '17 template-s2: node entry = cmdline_contains easybook\node_modules\next, no_window, min_age 10, allow_listening' ($ne.Count -eq 1 -and $ne[0].cmdline_contains -ceq 'easybook\node_modules\next' -and $ne[0].condition -ceq 'no_window' -and $ne[0].min_age_min -eq 10 -and $ne[0].allow_listening -eq $true)
        Check '17 template-no-session-idle: 13 entries, no claude entry, no entry has condition session_idle, claude stays in protect' (@($shipped.kill_list).Count -eq 13 -and $ce.Count -eq 0 -and @($shipped.kill_list | Where-Object { $_.condition -ceq 'session_idle' }).Count -eq 0 -and (@($shipped.protect) -contains 'claude'))
        Check '17 template-no-session-idle: the raw template text has no session_idle at all' ((Get-TplText) -notmatch 'session_idle')
        Check '17 template-s2: node and claude stay in protect (the narrow node entry overrides node, nothing else does)' ((@($shipped.protect) -contains 'node') -and (@($shipped.protect) -contains 'claude'))
        Check '17 template-s2: control, the capability config (template + claude session_idle) has the entry: session_idle, min_age 10, no fragment, no allow_listening' (@($tcfg.kill_list).Count -eq 14 -and @($tcfg.kill_list | Where-Object { $_.name -ceq 'claude' -and $_.condition -ceq 'session_idle' -and $_.min_age_min -eq 10 -and $null -eq $_.cmdline_contains -and $_.allow_listening -eq $false }).Count -eq 1)

        # --- template-claude-never-victim (fix2): an idle claude is never selected with the SHIPPED template ---
        $rIdle = New-S17Root; [void](Set-S17Transcript $rIdle 'p' $u 120 $now)
        $fIdle = Get-S17Fact 'claude' ('"C:\Users\x\AppData\Local\Programs\claude\claude.exe" --session-id {0}' -f $u) $rIdle $now
        Check '17 template-claude-never-victim: control, the synthetic claude is idle (old transcript, no child, SessionBusy false)' ($null -ne $fIdle -and $fIdle.TranscriptIdleMin -gt 100 -and $fIdle.SessionBusy -eq $false)
        Check '17 template-claude-never-victim: Select-Victims with the shipped template does NOT return it, it stays owner_protect_list' (@(Select-Victims @($fIdle) $shipped @()).Count -eq 0 -and (Get-S17Reasons $fIdle $shipped) -ceq 'owner_protect_list|')
        Check '17 template-claude-never-victim: control, the same fact IS selected once a session_idle entry exists (the guard is the template, not a broken test)' (@(Select-Victims @($fIdle) $tcfg @()).Count -eq 1)

        # --- cmdline-easybook-vs-other-node (acceptance 1) ---
        $fN = Get-S17Fact 'node' $easy $null $now
        Check '17 cmdline-easybook-vs-other-node: the fact carries CmdLine, TranscriptIdleMin is $null, the fact validates' ($fN.CmdLine -ceq $easy -and $null -eq $fN.TranscriptIdleMin -and (Get-GuardFactProblem $fN) -eq '')
        Check '17 cmdline-easybook-vs-other-node: EasyBook dev server -> unprotected, level A' ((Get-S17Reasons $fN $tcfg) -ceq '|A') (Get-S17Reasons $fN $tcfg)
        $fO = Get-S17Fact 'node' 'C:\Program Files\nodejs\node.exe C:\proj\other\server.js' $null $now
        Check '17 cmdline-easybook-vs-other-node: another node stays protected (owner_protect_list), no level' ((Get-S17Reasons $fO $tcfg) -ceq 'owner_protect_list|') (Get-S17Reasons $fO $tcfg)
        $fNone = Get-S17Fact 'node' $null $null $now
        Check '17 cmdline-easybook-vs-other-node: node with an unreadable command line (CmdLine $null) stays protected' ($null -eq $fNone.CmdLine -and (Get-S17Reasons $fNone $tcfg) -ceq 'owner_protect_list|')
        $fNoMember = Get-S17Fact 'node' $null $null $now -NoCmdLineMember
        Check '17 cmdline-easybook-vs-other-node: snapshot row without any CmdLine member -> CmdLine $null, protected' ($null -ne $fNoMember -and $null -eq $fNoMember.CmdLine -and (Get-S17Reasons $fNoMember $tcfg) -ceq 'owner_protect_list|')
        Check '17 cmdline-easybook-vs-other-node: an upper-case command line matches (case-insensitive)' ((Get-S17Reasons (Get-S17Fact 'node' 'NODE.EXE C:\EASYBOOK\NODE_MODULES\NEXT\DIST\BIN\NEXT DEV' $null $now) $tcfg) -ceq '|A')
        Check '17 cmdline-easybook-vs-other-node: the no_window condition of the entry holds (visible window -> protected)' ((Get-S17Reasons (Get-S17Fact 'node' $easy $null $now @{ WindowPids = @($script:S17Pid) }) $tcfg) -ceq 'owner_protect_list|')
        $fYoung = Get-S17Fact 'node' $easy $null $now
        Check '17 cmdline-easybook-vs-other-node: process age 9 min -> protected, age 10 -> A' (((Get-S17Reasons (Copy-Fact $fYoung @{ AgeMin = 9 }) $tcfg) -ceq 'owner_protect_list|') -and ((Get-S17Reasons (Copy-Fact $fYoung @{ AgeMin = 10 }) $tcfg) -ceq '|A'))
        Check '17 cmdline-easybook-vs-other-node: a dev server that LISTENS is closable (explicit kill_list exception kept)' ((Get-S17Reasons (Get-S17Fact 'node' $easy $null $now @{ ListeningPids = @($script:S17Pid) }) $tcfg) -ceq '|A')
        Check '17 cmdline-easybook-vs-other-node: the same command line on another name matches nothing (python stays protected)' ((Get-S17Reasons (Get-S17Fact 'python' $easy $null $now) $tcfg) -ceq 'owner_protect_list|')
        Check '17 cmdline-easybook-vs-other-node: an unprotected unknown name carrying the fragment gets no level' ((Get-S17Reasons (Get-S17Fact 'foo' $easy $null $now) $tcfg) -ceq '|')
        Check '17 cmdline-easybook-vs-other-node: foreground / audio / gate tree still protect an EasyBook node' (
            ((Get-S17Reasons (Get-S17Fact 'node' $easy $null $now @{ ForegroundPid = $script:S17Pid }) $tcfg) -ceq 'foreground|') -and
            ((Get-S17Reasons (Get-S17Fact 'node' $easy $null $now @{ AudioPids = @($script:S17Pid) }) $tcfg) -ceq 'audio|') -and
            ((Get-S17Reasons (Get-S17Fact 'node' $easy $null $now @{ LockState = (New-SynLock 'held' $script:S17Pid) }) $tcfg) -ceq 'gate_tree|'))
        $cfgN = New-Cfg @{ protect = @('node', 'python'); kill_list = @((New-S17NarrowEntry 'python' 'easybook' 0)) }
        Check '17 cmdline-easybook-vs-other-node: a narrow entry for python does not unprotect node' ((Get-S17Reasons (Get-S17Fact 'node' $easy $null $now) $cfgN) -ceq 'owner_protect_list|')
        $cfgP = New-Cfg @{ protect = @('node'); kill_list = @((New-KillEntry 'node' $null 0 'no_window')) }
        Check '17 cmdline-easybook-vs-other-node: a plain same-name entry still loses against protect (slice-1 behaviour)' ((Get-S17Reasons (Get-S17Fact 'node' $easy $null $now) $cfgP) -ceq 'owner_protect_list|')

        # --- non-ASCII / CRLF / NUL / very long command line ---
        $uni = 'caff' + [char]0x00E8 + '-' + [char]0x65E5 + 'xyz'
        $cfgU = New-Cfg @{ protect = @('node'); kill_list = @((New-S17NarrowEntry 'node' $uni 0 'no_window')) }
        Check '17 cmdline-nonascii: a non-ASCII fragment matches a non-ASCII command line with CRLF/TAB around it' ((Get-S17Reasons (Get-S17Fact 'node' ("node.exe `r`n`t " + $uni.ToUpperInvariant() + ' --x') $null $now) $cfgU) -ceq '|A')
        $fNul = Get-S17Fact 'node' ("node.exe `0 C:\x\easybook\node_modules\next") $null $now
        Check '17 cmdline-nonascii: a NUL inside the command line does not break the fact (matching stays literal)' ($null -ne $fNul -and (Get-GuardFactProblem $fNul) -eq '' -and (Get-S17Reasons $fNul $tcfg) -ceq '|A')
        $fLong = Get-S17Fact 'node' (('a' * 40000) + ' easybook') $null $now
        Check '17 cmdline-oversize: a command line over 32767 chars is dropped (CmdLine $null, protected)' ($null -ne $fLong -and $null -eq $fLong.CmdLine -and (Get-S17Reasons $fLong $tcfg) -ceq 'owner_protect_list|')
        $fInt = Get-S17Fact 'node' 12345 $null $now
        Check '17 cmdline-wrong-type: a non-string CmdLine in the row becomes $null' ($null -ne $fInt -and $null -eq $fInt.CmdLine)
        Check '17 cmdline-wrong-type: CmdLine of a wrong type in a fact -> fact_invalid:CmdLine' ((Get-Prot (New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; CmdLine = 42 }) $tcfg).Reason -ceq 'fact_invalid:CmdLine')
        Check '17 cmdline-oversize: CmdLine of 40000 chars in a fact -> fact_invalid:CmdLine' ((Get-Prot (New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; CmdLine = ('x' * 40000) }) $tcfg).Reason -ceq 'fact_invalid:CmdLine')
        foreach ($bad in @(-1, 'abc', [double]::NaN, [double]::PositiveInfinity)) {
            Check ("17 session-idle-failclosed-badfield: TranscriptIdleMin = [{0}] in a fact -> fact_invalid:TranscriptIdleMin" -f $bad) ((Get-Prot (New-Fact @{ Name = 'claude'; Path = 'C:\Temp\claude.exe'; TranscriptIdleMin = $bad }) $tcfg).Reason -ceq 'fact_invalid:TranscriptIdleMin')
        }
        # in-memory entries that bypass the config reader are still judged strictly
        $fA = New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; CmdLine = 'node next dev easybook' }
        $fi = 0
        foreach ($frag in @('eas', 'easyb', ('x' * 201), "easy`nbook", "easy`0book", 7, @('easybook'), '       ')) {
            $fi++
            $cfgX = New-Cfg @{ protect = @('node'); kill_list = @((New-S17NarrowEntry 'node' $frag 0)) }
            Check ("17 cmdline-memory-entry: invalid fragment #{0} never matches" -f $fi) ((Get-S17Reasons $fA $cfgX) -ceq 'owner_protect_list|')
        }
        Check '17 cmdline-memory-entry: control, a valid 17-char fragment without condition matches' ((Get-S17Reasons $fA (New-Cfg @{ protect = @('node'); kill_list = @((New-S17NarrowEntry 'node' 'next dev easybook' 0)) })) -ceq '|A')
        Check '17 cmdline-memory-entry: control, a 6-char fragment WITH a condition matches' ((Get-S17Reasons $fA (New-Cfg @{ protect = @('node'); kill_list = @((New-S17NarrowEntry 'node' 'easybo' 0 'no_window')) })) -ceq '|A')

        # --- session-idle-boundary (acceptance 2) ---
        $cl = ('"C:\Users\x\AppData\Local\Programs\claude\claude.exe" --model opus --session-id {0} --verbose' -f $u)
        $res = @{}
        foreach ($min in 5, 9, 10, 11, 30) {
            $r2 = New-S17Root
            [void](Set-S17Transcript $r2 'C--proj-a' $u $min $now)
            $fc = Get-S17Fact 'claude' $cl $r2 $now
            $res[$min] = (Get-S17Reasons $fc $tcfg)
            Check ("17 session-idle-boundary: transcript {0} min old -> TranscriptIdleMin = {0}" -f $min) ($null -ne $fc -and $fc.TranscriptIdleMin -is [double] -and [math]::Abs($fc.TranscriptIdleMin - $min) -lt 0.01) ("got " + $fc.TranscriptIdleMin)
        }
        Check '17 session-idle-boundary: 5 min and 9 min -> no match (claude stays protected)' ($res[5] -ceq 'owner_protect_list|' -and $res[9] -ceq 'owner_protect_list|') ("5=$($res[5]) 9=$($res[9])")
        Check '17 session-idle-boundary: exactly 10 min -> match, level A (idle >= min_age_min, same rule as the process age)' ($res[10] -ceq '|A') $res[10]
        Check '17 session-idle-boundary: 11 min and 30 min -> match, level A' ($res[11] -ceq '|A' -and $res[30] -ceq '|A') ("11=$($res[11]) 30=$($res[30])")
        $r3 = New-S17Root; [void](Set-S17Transcript $r3 'p' $u 30 $now)
        Check '17 session-idle-boundary: only a process named claude gets TranscriptIdleMin (node with the same command line: $null)' ($null -eq (Get-S17Fact 'node' $cl $r3 $now).TranscriptIdleMin)
        Check '17 session-idle-boundary: a double-quoted uuid after --session-id is accepted' ((Get-S17Fact 'claude' ('claude.exe --session-id "{0}"' -f $u) $r3 $now).TranscriptIdleMin -gt 29)
        $rF = New-S17Root; [void](Set-S17Transcript $rF 'p' $u (-5) $now)
        $fFut = Get-S17Fact 'claude' $cl $rF $now
        Check '17 session-idle-boundary: a transcript dated in the future counts as 0 min idle -> no match' ($fFut.TranscriptIdleMin -eq 0 -and (Get-S17Reasons $fFut $tcfg) -ceq 'owner_protect_list|')
        $fOld = Get-S17Fact 'claude' $cl $r3 $now
        Check '17 session-idle-boundary: the process age rule still applies (process 5 min old -> no match)' ((Get-S17Reasons (Copy-Fact $fOld @{ AgeMin = 5 }) $tcfg) -ceq 'owner_protect_list|' -and (Get-S17Reasons $fOld $tcfg) -ceq '|A')
        $cfgPlainClaude = New-Cfg @{ protect = @('claude'); kill_list = @((New-KillEntry 'claude' $null 0 'no_window')) }
        Check '17 session-idle-boundary: an idle transcript does not unprotect claude without a session_idle entry' ((Get-S17Reasons $fOld $cfgPlainClaude) -ceq 'owner_protect_list|')

        # --- session-idle-failclosed-* (acceptance 3) ---
        $cases = [ordered]@{}
        $rNo = New-S17Root; [void](Set-S17Transcript $rNo 'p' $u 30 $now)
        $cases['no-session-id'] = @('claude.exe --model opus', $rNo)
        $cases['malformed-uuid-short'] = @('claude.exe --session-id 1234', $rNo)
        $cases['malformed-uuid-37-chars'] = @(('claude.exe --session-id {0}f' -f $u), $rNo)
        $cases['malformed-uuid-nonhex'] = @(('claude.exe --session-id {0}' -f ($u -replace '^0a1b', 'zzzz')), $rNo)
        $cases['uuid-with-suffix-path'] = @(('claude.exe --session-id {0}\..\x' -f $u), $rNo)
        $rTrav = New-S17Root
        Write-Text (Join-Path $rTrav '.claude\x.jsonl') '{}'
        [IO.File]::SetLastWriteTimeUtc((Join-Path $rTrav '.claude\x.jsonl'), $now.ToUniversalTime().AddMinutes(-60))
        [void][IO.Directory]::CreateDirectory((Join-Path $rTrav '.claude\projects\p'))
        $cases['path-traversal-uuid'] = @('claude.exe --session-id ..\..\x', $rTrav)
        $cases['wildcard-uuid'] = @('claude.exe --session-id *', $rNo)
        $cases['glob-in-uuid'] = @(('claude.exe --session-id {0}' -f ($u.Substring(0, 34) + '??')), $rNo)
        $cases['two-different-session-ids'] = @(('claude.exe --session-id {0} --session-id {1}' -f $u, ($u -replace '^0a1b', 'ffff')), $rNo)
        $cases['one-valid-one-broken-session-id'] = @(('claude.exe --session-id {0} --session-id bogus' -f $u), $rNo)
        $cases['empty-command-line'] = @('', $rNo)
        $cases['null-command-line'] = @($null, $rNo)
        $cases['session-id-glued-to-other-arg'] = @(('claude.exe x--session-id {0}' -f $u), $rNo)
        $cases['session-id-equals-form'] = @(('claude.exe --session-id={0}' -f $u), $rNo)
        $rZero = New-S17Root; [void](Set-S17Transcript $rZero 'p' ($u -replace '^0a1b', 'ffff') 30 $now)
        $cases['zero-transcripts'] = @($cl, $rZero)
        $cases['profile-root-missing'] = @($cl, (Join-Path (New-CaseDir) 'no-such-profile'))
        $rTwo = New-S17Root
        [void](Set-S17Transcript $rTwo 'proj-a' $u 30 $now); [void](Set-S17Transcript $rTwo 'proj-b' $u 40 $now)
        $cases['two-transcripts'] = @($cl, $rTwo)
        $rDir = New-S17Root
        [void][IO.Directory]::CreateDirectory((Join-Path $rDir ('.claude\projects\p\' + $u + '.jsonl')))
        $cases['transcript-is-a-directory'] = @($cl, $rDir)
        foreach ($k in $cases.Keys) {
            $fc = Get-S17Fact 'claude' $cases[$k][0] $cases[$k][1] $now
            Check ("17 session-idle-failclosed-{0}: TranscriptIdleMin `$null, claude stays protected, no level" -f $k) ($null -ne $fc -and $null -eq $fc.TranscriptIdleMin -and (Get-S17Reasons $fc $tcfg) -ceq 'owner_protect_list|') ("idle=$($fc.TranscriptIdleMin) " + (Get-S17Reasons $fc $tcfg))
        }
        $rLink = New-S17Root
        $linkTarget = Join-Path (New-CaseDir) 'real.jsonl'; Write-Text $linkTarget '{}'
        [IO.File]::SetLastWriteTimeUtc($linkTarget, $now.ToUniversalTime().AddMinutes(-60))
        [void][IO.Directory]::CreateDirectory((Join-Path $rLink '.claude\projects\p'))
        $linkMade = $false
        try { [void](New-Item -ItemType SymbolicLink -Path (Join-Path $rLink ('.claude\projects\p\' + $u + '.jsonl')) -Target $linkTarget -ErrorAction Stop); $linkMade = $true } catch { $linkMade = $false }
        if ($linkMade) {
            $fc = Get-S17Fact 'claude' $cl $rLink $now
            Check '17 session-idle-failclosed-symlink-transcript: a transcript that is a symbolic link is never trusted' ($null -ne $fc -and $null -eq $fc.TranscriptIdleMin)
        }
        # a project directory that is a junction (no privilege needed) is never followed
        $rJun = New-S17Root
        $realProj = New-S17Root; [void](Set-S17Transcript $realProj 'realp' $u 30 $now)
        $ctl = Get-S17Fact 'claude' $cl $realProj $now
        Check '17 session-idle-failclosed-junction-project-dir: control, the same transcript in a real project dir matches' ($ctl.TranscriptIdleMin -gt 29)
        $junMade = $false
        try { [void](New-Item -ItemType Junction -Path (Join-Path $rJun '.claude\projects\p') -Target (Join-Path $realProj '.claude\projects\realp') -ErrorAction Stop); $junMade = $true } catch { $junMade = $false }
        Check '17 session-idle-failclosed-junction-project-dir: a project directory that is a junction is skipped (fixture built)' $junMade
        if ($junMade) {
            $fc = Get-S17Fact 'claude' $cl $rJun $now
            Check '17 session-idle-failclosed-junction-project-dir: the transcript behind a junction is never trusted' ($null -ne $fc -and $null -eq $fc.TranscriptIdleMin)
        }
        $rLock = New-S17Root
        $lp = Set-S17Transcript $rLock 'p' $u 30 $now
        $fs = [IO.File]::Open($lp, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        try { $fc = Get-S17Fact 'claude' $cl $rLock $now } finally { $fs.Dispose() }
        Check '17 session-idle-failclosed-unreadable-transcript: a transcript that cannot be opened for reading -> no match' ($null -ne $fc -and $null -eq $fc.TranscriptIdleMin -and (Get-S17Reasons $fc $tcfg) -ceq 'owner_protect_list|')
        $fc = Get-S17Fact 'claude' $cl $rLock $now
        Check '17 session-idle-failclosed-unreadable-transcript: control, the same transcript after the lock is released matches' ($fc.TranscriptIdleMin -gt 29 -and (Get-S17Reasons $fc $tcfg) -ceq '|A')
        $savedUp = $env:USERPROFILE
        $env:USERPROFILE = ''
        try { $script:GuardProfileRootOverride = $null; $f0 = @(Get-S17All (New-SynSnap @((New-S17Row $script:S17Pid 1 'claude' $now.AddHours(-3) $cl))) $now)[0] } finally { $env:USERPROFILE = $savedUp }
        Check '17 session-idle-failclosed-no-profile: without an injected root and an empty USERPROFILE -> TranscriptIdleMin $null, no throw' ($null -ne $f0 -and $null -eq $f0.TranscriptIdleMin)

        # --- session-idle-protections-hold (acceptance 4) ---
        $rP = New-S17Root; [void](Set-S17Transcript $rP 'p' $u 30 $now)
        Check '17 session-idle-protections-hold: control, the idle claude alone is level A' ((Get-S17Reasons (Get-S17Fact 'claude' $cl $rP $now) $tcfg) -ceq '|A')
        $fSelf = Get-S17Fact 'claude' $cl $rP $now -ProcId $PID
        Check '17 session-idle-protections-hold: the running guard process itself (Pid = $PID) -> self' ((Get-S17Reasons $fSelf $tcfg) -ceq 'self|') (Get-S17Reasons $fSelf $tcfg)
        $parentRow = New-S17Row $script:S17Pid 1 'claude' $now.AddHours(-3) $cl
        $guardRow = New-SynRow $PID $script:S17Pid 'powershell' $now.AddHours(-2)
        $script:GuardExtraProtectedPids = @(); $script:GuardProfileRootOverride = $rP
        try { $fa = @(Get-S17All (New-SynSnap @($parentRow, $guardRow)) $now | Where-Object { $_.Pid -eq $script:S17Pid })[0] } finally { $script:GuardProfileRootOverride = $null }
        Check '17 session-idle-protections-hold: a claude that is an ANCESTOR of the running guard stays protected (idle transcript read: yes; it has a live child, so SessionBusy)' ($fa.TranscriptIdleMin -gt 29 -and $fa.SessionBusy -eq $true -and (Get-S17Reasons $fa $tcfg) -ceq 'owner_protect_list|') (Get-S17Reasons $fa $tcfg)
        Check '17 session-idle-protections-hold: the same ancestor with SessionBusy forced false is still stopped by self (defence in depth)' ((Get-S17Reasons (Copy-Fact $fa @{ SessionBusy = $false }) $tcfg) -ceq 'self|')
        $script:GuardExtraProtectedPids = @()
        $fGate = Get-S17Fact 'claude' $cl $rP $now @{ LockState = (New-SynLock 'held' $script:S17Pid) }
        Check '17 session-idle-protections-hold: the gate tree (verify lock held by this claude) -> stays protected (owner_protect_list: SessionBusy)' ($fGate.SessionBusy -eq $true -and (Get-S17Reasons $fGate $tcfg) -ceq 'owner_protect_list|') (Get-S17Reasons $fGate $tcfg)
        Check '17 session-idle-protections-hold: the same fact with SessionBusy forced false is still stopped by gate_tree (defence in depth)' ((Get-S17Reasons (Copy-Fact $fGate @{ SessionBusy = $false }) $tcfg) -ceq 'gate_tree|')
        $dotnetRow = New-SynRow 8802 1 'dotnet' ($now.AddHours(-4))
        $kidRow = New-S17Row 8803 8802 'claude' ($now.AddHours(-3)) $cl
        $script:GuardExtraProtectedPids = @(); $script:GuardProfileRootOverride = $rP
        try { $fk = @(Get-S17All (New-SynSnap @($dotnetRow, $kidRow)) $now | Where-Object { $_.Pid -eq 8803 })[0] } finally { $script:GuardProfileRootOverride = $null }
        Check '17 session-idle-protections-hold: a claude below a dotnet/MSBuild process (gate tree) -> gate_tree' ((Get-S17Reasons $fk $tcfg) -ceq 'gate_tree|') (Get-S17Reasons $fk $tcfg)
        Check '17 session-idle-protections-hold: foreground window owner -> foreground' ((Get-S17Reasons (Get-S17Fact 'claude' $cl $rP $now @{ ForegroundPid = $script:S17Pid }) $tcfg) -ceq 'foreground|')
        $fFg = Get-S17Fact 'claude' $cl $rP $now @{ ForegroundPid = 8804 } @((New-SynRow 8804 $script:S17Pid 'foo' $now.AddHours(-1)))
        Check '17 session-idle-protections-hold: ancestor of the foreground window -> stays protected (it has a live child: SessionBusy)' ($fFg.SessionBusy -eq $true -and (Get-S17Reasons $fFg $tcfg) -ceq 'owner_protect_list|') (Get-S17Reasons $fFg $tcfg)
        Check '17 session-idle-protections-hold: the same fact with SessionBusy forced false is still stopped by foreground (defence in depth)' ((Get-S17Reasons (Copy-Fact $fFg @{ SessionBusy = $false }) $tcfg) -ceq 'foreground|')
        Check '17 session-idle-protections-hold: audio -> audio' ((Get-S17Reasons (Get-S17Fact 'claude' $cl $rP $now @{ AudioPids = @($script:S17Pid) }) $tcfg) -ceq 'audio|')
        Check '17 session-idle-protections-hold: service -> service' ((Get-S17Reasons (Get-S17Fact 'claude' $cl $rP $now @{ ServicePids = @($script:S17Pid) }) $tcfg) -ceq 'service|')
        Check '17 session-idle-protections-hold: another user -> other_user' ((Get-S17Reasons (Copy-Fact (Get-S17Fact 'claude' $cl $rP $now) @{ Owner = 'OTHERPC\someone' }) $tcfg) -ceq 'other_user|')
        Check '17 session-idle-protections-hold: a deny-listed image path under the name claude is refused' ((Get-S17Reasons (Copy-Fact (Get-S17Fact 'claude' $cl $rP $now) @{ Path = 'C:\Windows\explorer.exe' }) $tcfg) -ceq 'deny_list_path|')
        Check '17 session-idle-protections-hold: a claude that listens is NOT closable through the session_idle entry (Listening protection kept without allow_listening)' ((Get-S17Reasons (Get-S17Fact 'claude' $cl $rP $now @{ ListeningPids = @($script:S17Pid) }) $tcfg) -ceq 'listening|')

        # --- denylist-wins-cmdline (acceptance 7) ---
        foreach ($dn in 'MsMpEng', 'explorer', 'svchost') {
            $d = New-CaseDir; Use-DataDir $d
            $rr = Try-ReadConfig (Write-Config $d ('{"mode":"dryrun","kill_list":[{"name":"' + $dn + '","cmdline_contains":"easybook","min_age_min":10,"condition":"no_window"}]}'))
            $refused = @(Read-Events $d | Where-Object { $_.type -eq 'refused_entry' })
            Check "17 denylist-wins-cmdline: [$dn] with cmdline_contains is refused at startup (RamGuardConfigError + refused_entry event)" (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError' -and $refused.Count -eq 1 -and $refused[0].name -eq $dn) ("ok=$($rr.Ok) type=$($rr.Type) ev=$($refused.Count)")
            $d = New-CaseDir; Use-DataDir $d
            $rr = Try-ReadConfig (Write-Config $d ('{"mode":"dryrun","kill_list":[{"name":"' + $dn + '","condition":"session_idle","min_age_min":10}]}'))
            Check "17 denylist-wins-cmdline: [$dn] with session_idle is refused at startup" (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError')
            $cfgD = New-Cfg @{ protect = @($dn); kill_list = @((New-S17NarrowEntry $dn 'easybook' 0)) }
            $fD = New-Fact @{ Name = $dn; Path = ('C:\Windows\System32\{0}.exe' -f $dn); CmdLine = 'x easybook' }
            Check "17 denylist-wins-cmdline: [$dn] fact with a matching narrow entry in memory is still deny_list, no level" ((Get-S17Reasons $fD $cfgD) -ceq 'deny_list|')
        }

        # --- config-cmdline-* and config-session-idle-* (acceptance 5) ---
        $okc = [ordered]@{}
        $okc['cmdline-6-chars-with-condition'] = '{"name":"node","cmdline_contains":"abcdef","condition":"no_window"}'
        $okc['cmdline-12-chars-no-condition'] = '{"name":"node","cmdline_contains":"abcdefghijkl"}'
        $okc['cmdline-200-chars'] = '{"name":"node","cmdline_contains":"' + ('a' * 200) + '"}'
        $okc['cmdline-space-and-nonascii'] = '{"name":"node","cmdline_contains":"next dev \u00e8\u65e5","condition":"no_window"}'
        $okc['cmdline-two-nodes-different-fragments'] = '{"name":"node","cmdline_contains":"easybook","condition":"no_window"},{"name":"node","cmdline_contains":"another-project"}'
        $okc['cmdline-with-no_window-and-age'] = '{"name":"node","cmdline_contains":"easybook","min_age_min":10,"condition":"no_window"}'
        $okc['session-idle-10'] = '{"name":"claude","condition":"session_idle","min_age_min":10}'
        $okc['session-idle-525600'] = '{"name":"claude","condition":"session_idle","min_age_min":525600}'
        foreach ($k in $okc.Keys) {
            $rr = Get-S17ConfigVerdict $okc[$k]
            Check "17 config-${k}: a valid entry reads" $rr.Ok $rr.Message
        }
        $rr = Get-S17ConfigVerdict $okc['cmdline-space-and-nonascii']
        Check '17 config-cmdline-nonascii: the parsed entry keeps cmdline_contains verbatim' ($rr.Ok -and $rr.Config.kill_list[0].cmdline_contains -ceq ('next dev ' + [char]0x00E8 + [char]0x65E5))
        $rr = Get-S17ConfigVerdict $okc['session-idle-10']
        Check '17 config-session-idle-parsed: condition session_idle, min_age_min 10, cmdline_contains $null' ($rr.Ok -and $rr.Config.kill_list[0].condition -ceq 'session_idle' -and $rr.Config.kill_list[0].min_age_min -eq 10 -and $null -eq $rr.Config.kill_list[0].cmdline_contains)
        $rr = Get-S17ConfigVerdict '{"name":"node","path":"C:\\x\\node.exe"}'
        Check '17 config-cmdline-backcompat: an entry without cmdline_contains has it $null' ($rr.Ok -and $null -eq $rr.Config.kill_list[0].cmdline_contains)
        $bad = [ordered]@{}
        $bad['cmdline-5-chars'] = '{"name":"node","cmdline_contains":"abcde"}'
        $bad['cmdline-201-chars'] = '{"name":"node","cmdline_contains":"' + ('a' * 201) + '"}'
        $bad['cmdline-empty'] = '{"name":"node","cmdline_contains":""}'
        $bad['cmdline-5-spaces'] = '{"name":"node","cmdline_contains":"     "}'
        $bad['cmdline-only-whitespace'] = '{"name":"node","cmdline_contains":"        "}'
        $bad['cmdline-NUL'] = '{"name":"node","cmdline_contains":"abcdef\u0000x"}'
        $bad['cmdline-newline'] = '{"name":"node","cmdline_contains":"abc\ndef"}'
        $bad['cmdline-CR'] = '{"name":"node","cmdline_contains":"abc\rdef"}'
        $bad['cmdline-tab'] = '{"name":"node","cmdline_contains":"abc\tdef"}'
        $bad['cmdline-DEL'] = '{"name":"node","cmdline_contains":"abcdef\u007f"}'
        $bad['cmdline-number'] = '{"name":"node","cmdline_contains":123456}'
        $bad['cmdline-bool'] = '{"name":"node","cmdline_contains":true}'
        $bad['cmdline-null'] = '{"name":"node","cmdline_contains":null}'
        $bad['cmdline-array'] = '{"name":"node","cmdline_contains":["easybook"]}'
        $bad['cmdline-object'] = '{"name":"node","cmdline_contains":{"a":"easybook"}}'
        $bad['cmdline-unknown-sibling-key'] = '{"name":"node","cmdline_contains":"easybook-project","cmdline_regex":"x.*"}'
        $bad['cmdline-wrong-case-key'] = '{"name":"node","Cmdline_Contains":"easybook-project"}'
        $bad['cmdline-duplicate-entry'] = '{"name":"node","cmdline_contains":"easybook-project"},{"name":"NODE.exe","cmdline_contains":"EASYBOOK-PROJECT"}'
        $bad['session-idle-without-min-age'] = '{"name":"claude","condition":"session_idle"}'
        $bad['session-idle-min-age-5'] = '{"name":"claude","condition":"session_idle","min_age_min":5}'
        $bad['session-idle-min-age-9'] = '{"name":"claude","condition":"session_idle","min_age_min":9}'
        $bad['session-idle-min-age-0'] = '{"name":"claude","condition":"session_idle","min_age_min":0}'
        $bad['session-idle-min-age-string'] = '{"name":"claude","condition":"session_idle","min_age_min":"10"}'
        $bad['session-idle-min-age-fraction'] = '{"name":"claude","condition":"session_idle","min_age_min":10.5}'
        $bad['session-idle-wrong-case'] = '{"name":"claude","condition":"Session_Idle","min_age_min":10}'
        $bad['session-idle-not-a-string'] = '{"name":"claude","condition":["session_idle"],"min_age_min":10}'
        $bad['session-idle-duplicate-entry'] = '{"name":"claude","condition":"session_idle","min_age_min":10},{"name":"Claude","condition":"session_idle","min_age_min":20}'
        foreach ($k in $bad.Keys) {
            $rr = Get-S17ConfigVerdict $bad[$k]
            Check "17 config-${k}: rejected with RamGuardConfigError" (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError') ("ok=$($rr.Ok) type=$($rr.Type) $($rr.Message)")
        }
        $rr = Get-S17ConfigVerdict '{"name":"node","cmdline_contains":"SECRETFRAGMENT-aaaa\u0000"}'
        Check '17 cmdline-never-logged: a rejected fragment is not echoed in the error message' (-not $rr.Ok -and $rr.Message -notmatch 'SECRETFRAGMENT')
        $rr = Get-S17ConfigVerdict ('{"name":"node","cmdline_contains":"SECRETFRAGMENT-' + ('b' * 300) + '"}')
        Check '17 cmdline-never-logged: an oversize fragment is not echoed in the error message' (-not $rr.Ok -and $rr.Message -notmatch 'SECRETFRAGMENT')

        # --- config-duplicate-key-* (the 5.1 ConvertFrom-Json silently keeps the last duplicate) ---
        $dups = [ordered]@{}
        $dups['top-level-mode'] = '{"mode":"active","mode":"dryrun","kill_list":[]}'
        $dups['entry-name'] = '{"mode":"dryrun","kill_list":[{"name":"nitro","name":"other"}]}'
        $dups['entry-min-age'] = '{"mode":"dryrun","kill_list":[{"name":"nitro","min_age_min":10,"min_age_min":0}]}'
        $dups['entry-cmdline'] = '{"mode":"dryrun","kill_list":[{"name":"node","cmdline_contains":"easybook-project","cmdline_contains":"x-other-project"}]}'
        $dups['thresholds-high'] = '{"mode":"dryrun","thresholds":{"high":86,"high":99}}'
        $dups['escaped-key-variant'] = '{"mod\u0065":"dryrun","mode":"active"}'
        $dups['protect-twice'] = '{"mode":"dryrun","protect":["a"],"protect":["b"]}'
        foreach ($k in $dups.Keys) {
            $d = New-CaseDir; Use-DataDir $d
            $rr = Try-ReadConfig (Write-Config $d $dups[$k])
            Check "17 config-duplicate-key-${k}: rejected with RamGuardConfigError" (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError' -and $rr.Message -match 'duplicat') ("ok=$($rr.Ok) type=$($rr.Type) $($rr.Message)")
        }
        $okJson = [ordered]@{}
        $okJson['same-key-in-different-objects'] = '{"mode":"dryrun","kill_list":[{"name":"a1","min_age_min":3},{"name":"b2","min_age_min":4}],"thresholds":{"high":90}}'
        $okJson['braces-and-commas-inside-string-values'] = '{"mode":"dryrun","protect":["a,{b},c","e"]}'
        foreach ($k in $okJson.Keys) {
            $d = New-CaseDir; Use-DataDir $d
            $rr = Try-ReadConfig (Write-Config $d $okJson[$k])
            Check "17 config-duplicate-key-control-${k}: not mistaken for a duplicate" $rr.Ok $rr.Message
        }
        Check '17 config-duplicate-key-scanner: escaped quotes and a repeated key text INSIDE a string value are not keys' ($null -eq (Find-GuardDuplicateJsonKey '{"a":"x\"y\":1,\"a\":2","b":[{"a":1},{"a":2}],"c":{"a":{"a":1}}}'))
        Check '17 config-duplicate-key-scanner: a duplicate in a nested object is found' ((Find-GuardDuplicateJsonKey '{"a":{"b":1,"B":2}}') -ceq 'b')
        $d = New-CaseDir; Use-DataDir $d
        [IO.File]::WriteAllBytes((Join-Path $d 'ram-guard.json'), [byte[]]([byte[]](0xEF, 0xBB, 0xBF) + $utf8.GetBytes("{`r`n  `"mode`": `"dryrun`",`r`n  `"mode`": `"observe`"`r`n}")))
        $rr = Try-ReadConfig (Join-Path $d 'ram-guard.json')
        Check '17 config-duplicate-key-bom-crlf: a duplicate in a BOM + CRLF file is rejected too' (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError') $rr.Message
        $d = New-CaseDir; Use-DataDir $d
        $manyEntries = New-Object System.Collections.Generic.List[string]
        for ($i = 0; $i -lt 450; $i++) { $manyEntries.Add(('{{"name":"proc{0}","min_age_min":10,"condition":"no_window","cmdline_contains":"fragment{0}"}}' -f $i)) }
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $rr = Try-ReadConfig (Write-Config $d ('{"mode":"dryrun","kill_list":[' + ($manyEntries -join ',') + ']}'))
        $sw.Stop()
        Check '17 config-duplicate-key-control-large: 450 entries without duplicates read in < 20 s' ($rr.Ok -and $sw.Elapsed.TotalSeconds -lt 20) ("ok=$($rr.Ok) $($rr.Message) {0:N1}s" -f $sw.Elapsed.TotalSeconds)

        # --- cmdline-never-logged (acceptance 6) ---
        $secretCl = 'node.exe C:\x\EasyBook\next dev --token=SECRETTOKEN123 SECRETCMD'
        $entryJson = '{"name":"node","cmdline_contains":"SECRETCMD","min_age_min":0,"condition":"no_window"}'
        $vf = New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; Pid = 101; PrivateMB = 900; CmdLine = $secretCl }
        foreach ($mode in 'dryrun', 'active') {
            $d = New-CaseDir; Use-DataDir $d
            [void](Write-Config $d ('{{"mode":"{0}","protect":["node"],"kill_list":[{1}]}}' -f $mode, $entryJson))
            if ($mode -eq 'active') { Write-GuardMarkerFile }   # marker inside the throwaway data dir only
            $rig = New-Rig -Mem @(90, 90, 90, 70, 70, 70) -Facts @($vf) -Armed ($mode -eq 'active')
            $ru = Invoke-RunUnit 3 $rig
            $raw = $(if (Test-Path -LiteralPath (Join-Path $d 'events.jsonl')) { [IO.File]::ReadAllText((Join-Path $d 'events.jsonl'), $utf8) } else { '' })
            $evType = $(if ($mode -eq 'active') { 'killed' } else { 'would_kill' })
            Check "17 cmdline-never-logged: [$mode] the victim is selected through the cmdline entry (one $evType event)" (@(Get-Ev $d $evType).Count -eq 1 -and $ru.Code -eq 0) ("code=$($ru.Code) ev=$(Get-EvTypes $d)")
            Check "17 cmdline-never-logged: [$mode] events.jsonl never contains the command line, the token or the path inside it" ($raw.Length -gt 0 -and $raw -notmatch 'SECRET' -and $raw -notmatch 'next dev' -and $raw -notmatch 'EasyBook')
            Check "17 cmdline-never-logged: [$mode] -Run output never contains the command line or the token" (-not (($ru.Lines -join "`n") -match 'SECRET|next dev|EasyBook'))
        }
        $d = New-CaseDir; Use-DataDir $d
        [void](Write-Config $d ('{{"mode":"dryrun","protect":["node"],"kill_list":[{0}]}}' -f $entryJson))
        $r1 = Invoke-Cli @('-Status') $d
        Check '17 cmdline-never-logged: -Status output never contains the fragment' ($r1.Code -eq 0 -and $r1.Text -notmatch 'SECRETCMD')
        $allReasons = New-Object System.Collections.Generic.List[string]
        foreach ($cmd in @($secretCl, $null, 42, ('SECRETTOKEN' * 4000))) {
            $fx = New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; CmdLine = $cmd }
            $allReasons.Add((Get-S17Reasons $fx (New-Cfg @{ protect = @('node'); kill_list = @() })))
            $allReasons.Add((Get-S17Reasons $fx (New-Cfg @{ protect = @('node'); kill_list = @((New-S17NarrowEntry 'node' 'SECRETCMD' 0)) })))
        }
        Check '17 cmdline-never-logged: protection reasons and levels never carry the command line' (-not (($allReasons -join "`n") -match 'SECRET')) ($allReasons -join '; ')

        # --- real facts on this machine (production data path) ---
        $child = Start-FakeChild
        $rf = Get-RealFact $child.Id $d
        Check '17 cmdline-real-fact: the real fact of a fake child carries its command line and validates' ($null -ne $rf -and $rf.CmdLine -is [string] -and $rf.CmdLine -match 'Start-Sleep 60' -and (Get-GuardFactProblem $rf) -eq '') ("cmd=" + $rf.CmdLine)
        Check '17 cmdline-real-fact: a non-claude process has TranscriptIdleMin $null' ($null -ne $rf -and $null -eq $rf.TranscriptIdleMin)
        $all = @(Get-ProcessFacts)
        Check '17 cmdline-real-fact: no real fact is rejected for its CmdLine or TranscriptIdleMin' (@($all | Where-Object { (Get-GuardFactProblem $_) -match 'CmdLine|TranscriptIdleMin' }).Count -eq 0)
        Check '17 cmdline-real-fact: at least one real process exposes a command line' (@($all | Where-Object { $_.CmdLine -is [string] }).Count -gt 0)

        # --- template-default-run-s2 (acceptance 8): the shipped template, production defaults, real facts, dryrun ---
        $d = New-CaseDir ('-' + $uni); Use-DataDir $d
        $cfgPath = Copy-Template $d
        $hashBefore = Get-TestSha256 $cfgPath
        $r2 = Invoke-Cli @('-Run', '-MaxCycles', '1') $d
        Check '17 template-default-run-s2: -Run -MaxCycles 1 with the shipped template exits 0' ($r2.Code -eq 0) ("code=$($r2.Code) $($r2.Text)")
        $types = @(Read-Events $d | ForEach-Object { $_.type })
        Check '17 template-default-run-s2: dryrun closes nothing (no killed / kill_failed / armed), config unchanged, never armed' (@($types | Where-Object { $_ -in @('killed', 'kill_failed', 'armed') }).Count -eq 0 -and (Get-TestSha256 $cfgPath) -ceq $hashBefore -and -not (Test-Path -LiteralPath (Join-Path $d 'armed.marker'))) ($types -join ',')
        $rawEv = $(if (Test-Path -LiteralPath (Join-Path $d 'events.jsonl')) { [IO.File]::ReadAllText((Join-Path $d 'events.jsonl'), $utf8) } else { '' })
        Check '17 template-default-run-s2: neither output nor events mention the fragment or a command line' ($r2.Text -notmatch 'easybook|--session-id' -and $rawEv -notmatch 'easybook|--session-id|cmdline')
    }
    finally {
        $script:GuardProfileRootOverride = $null
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
        Stop-FakeChild $child
    }
}

# ---- Section 18: PROCGUARD1-fix1 (liveness of a Claude session, narrow entries vs Listening, fragment sanity) --------------
# Temp dirs and synthetic facts only; %USERPROFILE% and real processes are never read (the profile root is injected).
function Set-S18Sub([string]$Root, [string]$Proj, [string]$Uuid, [string]$Rel, [double]$AgeMin, [datetime]$Now) {
    $p = Join-Path $Root ('.claude\projects\' + $Proj + '\' + $Uuid + '\' + $Rel)
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p))
    Write-Text $p '{"type":"assistant"}'
    [IO.File]::SetLastWriteTimeUtc($p, $Now.ToUniversalTime().AddMinutes(-$AgeMin))
    $p
}
function New-S18Entry($Name, $Frag, $MinAge = 0, $Cond = $null, $Allow = $null) {
    $e = [pscustomobject][ordered]@{ name = $Name; path = $null; min_age_min = $MinAge; condition = $Cond; cmdline_contains = $Frag }
    if ($null -ne $Allow) { Add-Member -InputObject $e -NotePropertyName allow_listening -NotePropertyValue $Allow }
    $e
}
function Test-S18Idle($Fact, [double]$Expect) { ($null -ne $Fact) -and ($null -ne $Fact.TranscriptIdleMin) -and ([math]::Abs([double]$Fact.TranscriptIdleMin - $Expect) -lt 0.05) }

function Invoke-Section18-LivenessNarrow {
    $script:GuardCurrentUserOverride = $script:TestUser
    $script:GuardExtraProtectedPids = @()
    $script:GuardProfileRootOverride = $null
    $savedMax = $script:GuardIdleMaxFiles
    $aclDir = $null; $aclRule = $null
    try {
        $now = Get-Date
        $u = $script:S17Uuid
        $sp = $script:S17Pid
        $d = New-CaseDir; Use-DataDir $d
        $tr = Try-ReadConfig (Copy-Template $d)
        $shipped = $(if ($tr.Ok) { $tr.Config } else { New-Cfg })
        $tcfg = Read-IdleCapabilityConfig   # template + claude session_idle (engine capability; the shipped template has no such entry)
        $cl = ('"C:\Users\x\AppData\Local\Programs\claude\claude.exe" --model opus --session-id {0} --verbose' -f $u)
        $easy = 'C:\Program Files\nodejs\node.exe C:\Users\x\Desktop\EasyBook\node_modules\next\dist\bin\next dev -p 3000'
        $PROT = 'owner_protect_list|'

        # --- idle-newest-wins (acceptance 1) ---
        $rA = New-S17Root; [void](Set-S17Transcript $rA 'p' $u 30 $now); [void](Set-S18Sub $rA 'p' $u 'subagents\x.jsonl' 1 $now)
        $fA = Get-S17Fact 'claude' $cl $rA $now
        Check '18 idle-newest-wins: parent jsonl 30 min old, subagent file 1 min old -> idle = 1, no match (protected)' ((Test-S18Idle $fA 1) -and (Get-S17Reasons $fA $tcfg) -ceq $PROT) ("idle=$($fA.TranscriptIdleMin) " + (Get-S17Reasons $fA $tcfg))
        $rB = New-S17Root; [void](Set-S17Transcript $rB 'p' $u 30 $now); [void](Set-S18Sub $rB 'p' $u 'subagents\x.jsonl' 30 $now)
        $fB = Get-S17Fact 'claude' $cl $rB $now
        Check '18 idle-newest-wins: both 30 min old -> idle = 30, match level A' ((Test-S18Idle $fB 30) -and (Get-S17Reasons $fB $tcfg) -ceq '|A') ("idle=$($fB.TranscriptIdleMin) " + (Get-S17Reasons $fB $tcfg))
        $rC = New-S17Root; [void](Set-S17Transcript $rC 'p' $u 1 $now); [void](Set-S18Sub $rC 'p' $u 'subagents\x.jsonl' 30 $now)
        $fC = Get-S17Fact 'claude' $cl $rC $now
        Check '18 idle-newest-wins: parent jsonl 1 min old, subagent file 30 min old -> idle = 1, no match' ((Test-S18Idle $fC 1) -and (Get-S17Reasons $fC $tcfg) -ceq $PROT) ("idle=$($fC.TranscriptIdleMin)")
        $rD = New-S17Root; [void](Set-S17Transcript $rD 'p' $u 30 $now); [void](Set-S18Sub $rD 'p' $u 'subagents\deep\er\y.jsonl' 2 $now); [void](Set-S18Sub $rD 'p' $u 'tool-results\z.txt' 40 $now)
        $fD = Get-S17Fact 'claude' $cl $rD $now
        Check '18 idle-newest-wins: a file in a nested directory counts (newest of all files below <uuid>\)' ((Test-S18Idle $fD 2) -and (Get-S17Reasons $fD $tcfg) -ceq $PROT) ("idle=$($fD.TranscriptIdleMin)")
        $rE = New-S17Root; [void](Set-S17Transcript $rE 'p' $u 30 $now); [void][IO.Directory]::CreateDirectory((Join-Path $rE ('.claude\projects\p\' + $u)))
        $fE = Get-S17Fact 'claude' $cl $rE $now
        Check '18 idle-newest-wins: an empty <uuid>\ directory keeps the parent jsonl time (match)' ((Test-S18Idle $fE 30) -and (Get-S17Reasons $fE $tcfg) -ceq '|A')

        # --- idle-live-child / idle-gate-ancestor / idle-unknown-failclosed (acceptance 2) ---
        $age = $now.AddHours(-1)
        $fK = Get-S17Fact 'claude' $cl $rB $now @{} @((New-SynRow 8811 $sp 'node' $age))
        Check '18 idle-live-child: control, old transcript and no child -> SessionBusy false, level A' ((Get-S17Fact 'claude' $cl $rB $now).SessionBusy -eq $false -and (Get-S17Reasons (Get-S17Fact 'claude' $cl $rB $now) $tcfg) -ceq '|A')
        Check '18 idle-live-child: an old transcript but a live node child -> SessionBusy, protected' ($fK.SessionBusy -eq $true -and (Test-S18Idle $fK 30) -and (Get-S17Reasons $fK $tcfg) -ceq $PROT) (Get-S17Reasons $fK $tcfg)
        $fH = Get-S17Fact 'claude' $cl $rB $now @{} @((New-SynRow 8811 $sp 'conhost' $age))
        Check '18 idle-live-child: a child that is only conhost does not protect' ($fH.SessionBusy -eq $false -and (Get-S17Reasons $fH $tcfg) -ceq '|A') (Get-S17Reasons $fH $tcfg)
        $fG = Get-S17Fact 'claude' $cl $rB $now @{} @((New-SynRow 8811 $sp 'conhost' $age), (New-SynRow 8812 8811 'python' $age.AddMinutes(1)))
        Check '18 idle-live-child: a grandchild below a conhost child protects too' ($fG.SessionBusy -eq $true -and (Get-S17Reasons $fG $tcfg) -ceq $PROT)
        $fGa = Get-S17Fact 'claude' $cl $rB $now @{ LockState = (New-SynLock 'held' 8813) } @((New-SynRow 8813 $sp 'conhost' $age))
        Check '18 idle-gate-ancestor: claude is the ancestor of the verify-lock holder (holder is only conhost) -> SessionBusy, protected' ($fGa.SessionBusy -eq $true -and (Get-S17Reasons $fGa $tcfg) -ceq $PROT) (Get-S17Reasons $fGa $tcfg)
        $fGc = Get-S17Fact 'claude' $cl $rB $now @{ LockState = (New-SynLock 'held' 8814) } @((New-SynRow 8814 1 'powershell' $age))
        Check '18 idle-gate-ancestor: control, the lock is held by an unrelated process -> level A' ($fGc.SessionBusy -eq $false -and (Get-S17Reasons $fGc $tcfg) -ceq '|A') (Get-S17Reasons $fGc $tcfg)
        $fBr = Get-S17Fact 'claude' $cl $rB $now @{} @((New-SynRow 8815 $sp 'MSBuild' $age))
        Check '18 idle-gate-ancestor: claude that runs a build process (descendant) -> SessionBusy, protected' ($fBr.SessionBusy -eq $true -and (Get-S17Reasons $fBr $tcfg) -ceq $PROT)
        foreach ($st in 'unknown', 'garbage') {
            $fU = Get-S17Fact 'claude' $cl $rB $now @{ LockState = (New-SynLock $st) }
            Check "18 idle-unknown-failclosed: gate state '$st' -> SessionBusy true, protected" ($fU.SessionBusy -eq $true -and (Get-S17Reasons $fU $tcfg) -ceq $PROT) (Get-S17Reasons $fU $tcfg)
        }
        $fNoLock = Get-S17Fact 'claude' $cl $rB $now @{ LockState = $null }
        Check '18 idle-unknown-failclosed: snapshot without a lock state -> SessionBusy true, protected' ($fNoLock.SessionBusy -eq $true -and (Get-S17Reasons $fNoLock $tcfg) -ceq $PROT)
        $mk = @{ Name = 'claude'; Path = 'C:\Temp\claude.exe'; TranscriptIdleMin = 30 }
        Check '18 idle-unknown-failclosed: control, a synthetic claude fact with SessionBusy = $false matches' ((Get-S17Reasons (New-Fact (Mx $mk @{ SessionBusy = $false })) $tcfg) -ceq '|A')
        Check '18 idle-unknown-failclosed: a fact WITHOUT the SessionBusy member does not match' ((Get-S17Reasons (New-Fact $mk) $tcfg) -ceq $PROT)
        Check '18 idle-unknown-failclosed: SessionBusy = $null does not match' ((Get-S17Reasons (New-Fact (Mx $mk @{ SessionBusy = $null })) $tcfg) -ceq $PROT)
        Check '18 idle-unknown-failclosed: SessionBusy = $true does not match' ((Get-S17Reasons (New-Fact (Mx $mk @{ SessionBusy = $true })) $tcfg) -ceq $PROT)
        foreach ($bad in @('false', 0, @($false))) {
            Check ("18 idle-unknown-failclosed: SessionBusy of the wrong type [{0}] -> fact_invalid:SessionBusy" -f $bad) ((Get-Prot (New-Fact (Mx $mk @{ SessionBusy = $bad })) $tcfg).Reason -ceq 'fact_invalid:SessionBusy')
        }
        Check '18 idle-unknown-failclosed: a process that is not claude keeps SessionBusy = true (unknown), never false by accident' ((Get-S17Fact 'node' $easy $null $now).SessionBusy -eq $true)

        # --- idle-enum-failclosed (acceptance 3) ---
        $rJ = New-S17Root; [void](Set-S17Transcript $rJ 'p' $u 30 $now); [void](Set-S18Sub $rJ 'p' $u 'subagents\x.jsonl' 30 $now)
        $other = New-CaseDir; Write-Text (Join-Path $other 'o.jsonl') '{}'
        $junMade = $false
        try { [void](New-Item -ItemType Junction -Path (Join-Path $rJ ('.claude\projects\p\' + $u + '\linked')) -Target $other -ErrorAction Stop); $junMade = $true } catch { $junMade = $false }
        Check '18 idle-enum-failclosed: fixture built (junction inside <uuid>\)' $junMade
        if ($junMade) {
            $fJ = Get-S17Fact 'claude' $cl $rJ $now
            Check '18 idle-enum-failclosed: a reparse point inside <uuid>\ -> unknown, protected' ($null -ne $fJ -and $null -eq $fJ.TranscriptIdleMin -and (Get-S17Reasons $fJ $tcfg) -ceq $PROT)
        }
        $rJ2 = New-S17Root; [void](Set-S17Transcript $rJ2 'p' $u 30 $now)
        $junMade2 = $false
        try { [void](New-Item -ItemType Junction -Path (Join-Path $rJ2 ('.claude\projects\p\' + $u)) -Target $other -ErrorAction Stop); $junMade2 = $true } catch { $junMade2 = $false }
        Check '18 idle-enum-failclosed: fixture built (<uuid> itself a junction)' $junMade2
        if ($junMade2) {
            $fJ2 = Get-S17Fact 'claude' $cl $rJ2 $now
            Check '18 idle-enum-failclosed: <uuid> itself a junction -> unknown, protected' ($null -ne $fJ2 -and $null -eq $fJ2.TranscriptIdleMin -and (Get-S17Reasons $fJ2 $tcfg) -ceq $PROT)
        }
        $rF = New-S17Root; [void](Set-S17Transcript $rF 'p' $u 30 $now); Write-Text (Join-Path $rF ('.claude\projects\p\' + $u)) 'not a directory'
        $fF = Get-S17Fact 'claude' $cl $rF $now
        Check '18 idle-enum-failclosed: a FILE named <uuid> next to the jsonl -> unknown, protected' ($null -ne $fF -and $null -eq $fF.TranscriptIdleMin -and (Get-S17Reasons $fF $tcfg) -ceq $PROT)
        # file cap, on a small cap and on the real one
        $rN = New-S17Root; [void](Set-S17Transcript $rN 'p' $u 30 $now)
        for ($i = 1; $i -le 21; $i++) { [void](Set-S18Sub $rN 'p' $u ("f{0}.jsonl" -f $i) 30 $now) }
        $script:GuardIdleMaxFiles = 21
        $fN21 = Get-S17Fact 'claude' $cl $rN $now
        $script:GuardIdleMaxFiles = 20
        $fN20 = Get-S17Fact 'claude' $cl $rN $now
        $script:GuardIdleMaxFiles = $savedMax
        Check '18 idle-enum-failclosed: exactly at the cap (21 files, cap 21) -> idle known' (Test-S18Idle $fN21 30)
        Check '18 idle-enum-failclosed: one file over the cap (21 files, cap 20) -> unknown, protected' ($null -ne $fN20 -and $null -eq $fN20.TranscriptIdleMin -and (Get-S17Reasons $fN20 $tcfg) -ceq $PROT)
        Check '18 idle-enum-failclosed: the shipped cap is 5000' ($script:GuardIdleMaxFiles -eq 5000)
        $rBig = New-S17Root; [void](Set-S17Transcript $rBig 'p' $u 30 $now)
        $bigDir = Join-Path $rBig ('.claude\projects\p\' + $u + '\many'); [void][IO.Directory]::CreateDirectory($bigDir)
        $oldT = $now.ToUniversalTime().AddMinutes(-30)
        for ($i = 0; $i -lt 5001; $i++) { $bp = Join-Path $bigDir ("{0}.jsonl" -f $i); [IO.File]::WriteAllBytes($bp, [byte[]]@(123, 125)); [IO.File]::SetLastWriteTimeUtc($bp, $oldT) }
        $fBig = Get-S17Fact 'claude' $cl $rBig $now
        Check '18 idle-enum-failclosed: 5001 files below <uuid>\ -> unknown, protected' ($null -ne $fBig -and $null -eq $fBig.TranscriptIdleMin -and (Get-S17Reasons $fBig $tcfg) -ceq $PROT)
        Remove-Item -LiteralPath (Join-Path $bigDir '0.jsonl') -Force
        $fBig2 = Get-S17Fact 'claude' $cl $rBig $now
        Check '18 idle-enum-failclosed: control, exactly 5000 files -> idle known' (Test-S18Idle $fBig2 30)
        # an enumeration that throws: an ACL that denies listing the subagent directory for the current user
        $rT = New-S17Root; [void](Set-S17Transcript $rT 'p' $u 30 $now)
        [void](Set-S18Sub $rT 'p' $u 'subagents\x.jsonl' 30 $now)
        $aclDir = Join-Path $rT ('.claude\projects\p\' + $u + '\subagents')
        $aclMade = $false
        try {
            $me = [Security.Principal.WindowsIdentity]::GetCurrent().User
            $aclRule = New-Object Security.AccessControl.FileSystemAccessRule($me, [Security.AccessControl.FileSystemRights]::ListDirectory, [Security.AccessControl.AccessControlType]::Deny)
            $acl = Get-Acl -LiteralPath $aclDir
            $acl.AddAccessRule($aclRule)
            Set-Acl -LiteralPath $aclDir -AclObject $acl
            $aclMade = $true
        } catch { $aclMade = $false }
        Check '18 idle-enum-failclosed: fixture built (deny-list ACL on a subdirectory)' $aclMade
        if ($aclMade) {
            $fT = Get-S17Fact 'claude' $cl $rT $now
            Check '18 idle-enum-failclosed: enumeration of <uuid>\ throws (access denied) -> unknown, protected' ($null -ne $fT -and $null -eq $fT.TranscriptIdleMin -and (Get-S17Reasons $fT $tcfg) -ceq $PROT) ("idle=$($fT.TranscriptIdleMin)")
            $acl = Get-Acl -LiteralPath $aclDir; [void]$acl.RemoveAccessRule($aclRule); Set-Acl -LiteralPath $aclDir -AclObject $acl; $aclDir = $null
            Check '18 idle-enum-failclosed: control, the same tree after the ACL is removed -> idle known' (Test-S18Idle (Get-S17Fact 'claude' $cl $rT $now) 30)
        }

        # --- easybook-listening-* (acceptance 4) ---
        $lp = @{ ListeningPids = @($sp) }
        $fL = Get-S17Fact 'node' $easy $null $now $lp
        Check '18 easybook-listening-allowed: template entry (allow_listening true), listening EasyBook node -> unprotected, level A' ($fL.Listening -eq $true -and (Get-S17Reasons $fL $tcfg) -ceq '|A') (Get-S17Reasons $fL $tcfg)
        $frag = 'easybook\node_modules\next'
        foreach ($variant in @(@('absent', $null), @('false', $false), @('string-true', 'true'), @('one', 1))) {
            $cfgV = New-Cfg @{ protect = @('node'); kill_list = @((New-S18Entry 'node' $frag 10 'no_window' $variant[1])) }
            Check ("18 easybook-listening-protected: narrow entry with allow_listening {0} -> still protected (listening)" -f $variant[0]) ((Get-S17Reasons $fL $cfgV) -ceq 'listening|') (Get-S17Reasons $fL $cfgV)
        }
        $cfgOk = New-Cfg @{ protect = @('node'); kill_list = @((New-S18Entry 'node' $frag 10 'no_window' $true)) }
        Check '18 easybook-listening-allowed: in-memory entry with allow_listening = $true -> level A' ((Get-S17Reasons $fL $cfgOk) -ceq '|A')
        $fLo = Get-S17Fact 'node' 'C:\Program Files\nodejs\node.exe C:\proj\other\server.js' $null $now $lp
        Check '18 easybook-listening-other-node: a listening node with another command line stays protected (owner_protect_list)' ((Get-S17Reasons $fLo $tcfg) -ceq $PROT) (Get-S17Reasons $fLo $tcfg)
        $fLo2 = Get-S17Fact 'node' 'node.exe C:\x\easybook\server.js' $null $now $lp
        Check '18 easybook-listening-other-node: a node that only mentions easybook (not the next package) stays protected' ((Get-S17Reasons $fLo2 $tcfg) -ceq $PROT) (Get-S17Reasons $fLo2 $tcfg)
        Check '18 easybook-listening-claude: the claude session_idle entry never lifts Listening (no allow_listening)' ((Get-S17Reasons (Get-S17Fact 'claude' $cl $rB $now $lp) $tcfg) -ceq 'listening|')
        $cfgPlain = New-Cfg @{ kill_list = @((New-KillEntry 'foo' $null 0 'no_window')) }
        Check '18 easybook-listening-plain-entry: control, a plain (non-narrow) complete entry keeps the slice-1 exception for Listening' ((Get-S17Reasons (Get-S17Fact 'foo' 'foo.exe' $null $now $lp) $cfgPlain) -ceq '|A')

        # --- config-allow-listening (acceptance 4) ---
        $okA = [ordered]@{}
        $okA['true-on-cmdline'] = '{"name":"node","cmdline_contains":"easybook\\node_modules\\next","condition":"no_window","allow_listening":true}'
        $okA['false-on-cmdline'] = '{"name":"node","cmdline_contains":"easybook\\node_modules\\next","allow_listening":false}'
        $okA['true-on-session-idle'] = '{"name":"claude","condition":"session_idle","min_age_min":10,"allow_listening":true}'
        foreach ($k in $okA.Keys) { $rr = Get-S17ConfigVerdict $okA[$k]; Check "18 config-allow-listening-ok-${k}: reads" $rr.Ok $rr.Message }
        $rr = Get-S17ConfigVerdict $okA['true-on-cmdline']
        $rrDef = Get-S17ConfigVerdict '{"name":"node","cmdline_contains":"abcdefghijkl"}'
        Check '18 config-allow-listening-parsed: true is kept as the exact bool; the default is $false' ($rr.Ok -and $rr.Config.kill_list[0].allow_listening -is [bool] -and $rr.Config.kill_list[0].allow_listening -eq $true -and $rrDef.Ok -and $rrDef.Config.kill_list[0].allow_listening -eq $false)
        $badA = [ordered]@{}
        $badA['string-true'] = '{"name":"node","cmdline_contains":"easybook-project","allow_listening":"true"}'
        $badA['number-1'] = '{"name":"node","cmdline_contains":"easybook-project","allow_listening":1}'
        $badA['null'] = '{"name":"node","cmdline_contains":"easybook-project","allow_listening":null}'
        $badA['array'] = '{"name":"node","cmdline_contains":"easybook-project","allow_listening":[true]}'
        $badA['object'] = '{"name":"node","cmdline_contains":"easybook-project","allow_listening":{"v":true}}'
        $badA['wrong-case-key'] = '{"name":"node","cmdline_contains":"easybook-project","Allow_Listening":true}'
        $badA['non-narrow-plain-name'] = '{"name":"NitroSense","allow_listening":true}'
        $badA['non-narrow-no-window'] = '{"name":"NitroSense","min_age_min":10,"condition":"no_window","allow_listening":true}'
        $badA['non-narrow-orphan'] = '{"name":"NitroSense","condition":"orphan","allow_listening":false}'
        $badA['non-narrow-path'] = '{"name":"NitroSense","path":"C:\\x\\n.exe","allow_listening":true}'
        $badA['duplicate-key'] = '{"name":"node","cmdline_contains":"easybook-project","allow_listening":true,"allow_listening":false}'
        foreach ($k in $badA.Keys) {
            $rr = Get-S17ConfigVerdict $badA[$k]
            Check "18 config-allow-listening-${k}: rejected with RamGuardConfigError" (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError') ("ok=$($rr.Ok) type=$($rr.Type) $($rr.Message)")
        }

        # --- narrow-short-fragment / narrow-fragment-in-path (acceptance 5) ---
        $shortBad = [ordered]@{}
        $shortBad['claude-6-chars-no-condition'] = '{"name":"claude","cmdline_contains":"claude"}'
        $shortBad['claude-6-chars-with-age-only'] = '{"name":"claude","cmdline_contains":"claude","min_age_min":10}'
        $shortBad['exe-4-chars'] = '{"name":"node","cmdline_contains":".exe"}'
        $shortBad['11-chars-no-condition'] = '{"name":"node","cmdline_contains":"abcdefghijk"}'
        foreach ($k in $shortBad.Keys) {
            $rr = Get-S17ConfigVerdict $shortBad[$k]
            Check "18 narrow-short-fragment-${k}: rejected with RamGuardConfigError, fragment not echoed" (-not $rr.Ok -and $rr.Type -eq 'RamGuardConfigError' -and $rr.Message -notmatch 'abcdefghijk') ("ok=$($rr.Ok) type=$($rr.Type) $($rr.Message)")
        }
        $rr = Get-S17ConfigVerdict '{"name":"claude","cmdline_contains":"claude","condition":"no_window"}'
        Check '18 narrow-short-fragment-with-condition: the same 6-char fragment next to a condition reads' $rr.Ok $rr.Message
        $fSh = New-Fact @{ Name = 'claude'; Path = 'C:\Temp\claude.exe'; CmdLine = 'claude --x'; TranscriptIdleMin = 30; SessionBusy = $false }
        $cfgSh = New-Cfg @{ protect = @('claude'); kill_list = @((New-S18Entry 'claude' 'claude' 0 $null)) }
        Check '18 narrow-short-fragment: an in-memory short fragment without condition never lifts protect' ((Get-S17Reasons $fSh $cfgSh) -ceq $PROT)
        $fPa = New-Fact @{ Name = 'node'; Path = 'C:\Program Files\nodejs\node.exe'; CmdLine = '"C:\Program Files\nodejs\node.exe" C:\proj\server.js' }
        foreach ($pf in @('program files\nodejs', 'PROGRAM FILES\NODEJS\NODE.EXE', 'C:\Program Files\nodejs\node.exe')) {
            $cfgPa = New-Cfg @{ protect = @('node'); kill_list = @((New-S18Entry 'node' $pf 0 'no_window')) }
            Check ("18 narrow-fragment-in-path: fragment [{0}] is part of the process's own path -> no lift" -f $pf) ((Get-S17Reasons $fPa $cfgPa) -ceq $PROT) (Get-S17Reasons $fPa $cfgPa)
        }
        $cfgPb = New-Cfg @{ protect = @('node'); kill_list = @((New-S18Entry 'node' 'proj\server.js' 0 'no_window')) }
        Check '18 narrow-fragment-in-path: control, a fragment that is NOT in the path lifts protect (level A)' ((Get-S17Reasons $fPa $cfgPb) -ceq '|A')
        $fReal = Get-S17Fact 'node' '"C:\Tools\node.exe" --inspect' $null $now
        $cfgPc = New-Cfg @{ protect = @('node'); kill_list = @((New-S18Entry 'node' 'c:\tools\node.exe' 0 'no_window')) }
        Check '18 narrow-fragment-in-path: through Build-GuardFacts too (path from the snapshot row)' ((Get-S17Reasons $fReal $cfgPc) -ceq $PROT)

        # --- template (acceptance 6) ---
        Check '18 template-reads: the shipped template reads cleanly and keeps its 13 kill_list entries' ($tr.Ok -and @($shipped.kill_list).Count -eq 13) $tr.Message

        # --- no whole fact object in events (acceptance 6) ---
        $evDir = New-CaseDir; Use-DataDir $evDir
        $secretFact = New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; CmdLine = 'node.exe --token=SECRETTOKEN18 x'; TranscriptIdleMin = 31.5; SessionBusy = $false }
        foreach ($t in 'would_kill', 'killed', 'skipped', 'degraded') {
            Write-GuardEvent $t @{ name = 'node'; pid = 4321; fact = $secretFact; victim = $secretFact; CmdLine = $secretFact.CmdLine; TranscriptIdleMin = 31.5; SessionBusy = $false; input = $secretFact }
        }
        $rawEv = [IO.File]::ReadAllText((Join-Path $evDir 'events.jsonl'), $utf8)
        Check '18 events-no-fact-object: Write-GuardEvent drops a whole fact (and its CmdLine / TranscriptIdleMin / SessionBusy) passed under any key' ($rawEv.Length -gt 0 -and $rawEv -notmatch 'SECRET|CmdLine|cmdline|TranscriptIdleMin|SessionBusy|fact|victim|input|31\.5' -and @(Read-Events $evDir).Count -eq 4)
        $cycleText = [IO.File]::ReadAllText((Join-Path $moduleDir 'Cycle.ps1'), $utf8)
        $evText = [IO.File]::ReadAllText((Join-Path $moduleDir 'Events.ps1'), $utf8)
        Check '18 events-no-fact-object: Cycle.ps1 serialises only its state document and Events.ps1 only the allow-listed line (one ConvertTo-Json each, none on a fact)' (([regex]::Matches($cycleText, 'ConvertTo-Json')).Count -eq 1 -and ([regex]::Matches($evText, 'ConvertTo-Json')).Count -eq 1 -and $cycleText -notmatch '(?i)\$(fact|victim|v)\s*\|\s*ConvertTo-Json|ConvertTo-Json\s+-InputObject\s+\$(fact|victim|v)\b')
        $vf2 = New-Fact @{ Name = 'node'; Path = 'C:\Temp\node.exe'; Pid = 101; PrivateMB = 900; CmdLine = 'node.exe C:\x\EasyBook\node_modules\next --token=SECRETTOKEN18'; SessionBusy = $false }
        $evDir2 = New-CaseDir; Use-DataDir $evDir2
        [void](Write-Config $evDir2 '{"mode":"dryrun","protect":["node"],"kill_list":[{"name":"node","cmdline_contains":"easybook\\node_modules\\next","min_age_min":0,"condition":"no_window","allow_listening":true}]}')
        $rig2 = New-Rig -Mem @(90, 90, 90, 70, 70, 70) -Facts @($vf2) -Armed $false
        $ru2 = Invoke-RunUnit 3 $rig2
        $raw2 = $(if (Test-Path -LiteralPath (Join-Path $evDir2 'events.jsonl')) { [IO.File]::ReadAllText((Join-Path $evDir2 'events.jsonl'), $utf8) } else { '' })
        Check '18 events-no-fact-object: a real cycle selects the victim, and neither events nor output carry the fact, its command line or its new members' (@(Get-Ev $evDir2 'would_kill').Count -eq 1 -and $raw2 -notmatch 'SECRET|CmdLine|cmdline|SessionBusy|TranscriptIdleMin|EasyBook' -and -not (($ru2.Lines -join "`n") -match 'SECRET|SessionBusy|EasyBook')) ("ev=$(Get-EvTypes $evDir2)")
    }
    finally {
        $script:GuardIdleMaxFiles = $savedMax
        if ($null -ne $aclDir -and $null -ne $aclRule) { try { $acl = Get-Acl -LiteralPath $aclDir; [void]$acl.RemoveAccessRule($aclRule); Set-Acl -LiteralPath $aclDir -AclObject $acl } catch { } }
        $script:GuardProfileRootOverride = $null
        $script:GuardCurrentUserOverride = $null
        $script:GuardExtraProtectedPids = @()
    }
}


# ---- registry of sections (append new ones here) ------------------------------------------------------------------
$Sections = @(
    'Invoke-Section01-Config',
    'Invoke-Section02-DenyList',
    'Invoke-Section03-Protect',
    'Invoke-Section04-Cycle',
    'Invoke-Section05-Classify',
    'Invoke-Section07-Stop',
    'Invoke-Section08-Limits',
    'Invoke-Section09-Facts',
    'Invoke-Section10-Events',
    'Invoke-Section11-Degraded',
    'Invoke-Section12-Fix1',
    'Invoke-Section13-Cli',
    'Invoke-Section14-Round1',
    'Invoke-Section15-Round2',
    'Invoke-Section16-Template',
    'Invoke-Section17-CmdlineIdle',
    'Invoke-Section18-LivenessNarrow'
)

try {
    New-Item -ItemType Directory -Force -Path $script:Root | Out-Null
    foreach ($s in $Sections) {
        try { & $s } catch { Check "$s ran without exception" $false $_.Exception.Message }
    }
}
finally {
    $env:RYZHUK_RAMGUARD_DATA = $savedDataEnv
    if (Test-Path -LiteralPath $script:Root) { Remove-Item -LiteralPath $script:Root -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Output ("{0} passed, {1} failed" -f $script:Passes, $script:Fails)
if ($script:Fails -eq 0) { Write-Output 'SELFTEST PASS'; exit 0 }
Write-Output 'SELFTEST FAIL'
exit 1
