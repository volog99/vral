#requires -Version 5.1
<#
Self-test of scripts/osv-scan.ps1 in a throwaway directory (no network, no real osv-scanner).
The scanner binary is a fake that prints an OSV-format JSON fixture, so the report logic is tested offline.
  powershell -NoProfile -File scripts/tests/osv-scan-selftest.ps1
Exit: 0 all cases passed, 1 a case failed.
#>
$ErrorActionPreference = 'Stop'
$isWin = [Environment]::OSVersion.Platform -eq 'Win32NT'
$script = Join-Path (Split-Path -Parent $PSScriptRoot) 'osv-scan.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("osv-selftest-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$failed = 0
$canary = 'CANARY-DETAILS-MUST-NOT-PRINT'

function Check([string]$name, [bool]$ok, [string]$info = '') {
    if ($ok) { Write-Output "ok   $name" } else { Write-Output "FAIL $name $info"; $script:failed++ }
}
function Run([string[]]$extra) { return RunScript $script $extra }
function RunScript([string]$path, [string[]]$extra) {
    $ErrorActionPreference = 'Continue'
    $out = & powershell -NoProfile -File $path @extra
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    return [pscustomobject]@{ Code = $code; Text = (@($out) -join "`n") }
}
function New-Repo([string]$dir, [string[]]$files) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $ErrorActionPreference = 'Continue'
    & git -C $dir init -q
    foreach ($f in $files) {
        $p = Join-Path $dir $f
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $p) | Out-Null
        [IO.File]::WriteAllText($p, '{"version":1,"dependencies":{}}')
        & git -C $dir add -- $f
    }
    $ErrorActionPreference = 'Stop'
}
function New-FakeTool([string]$toolsDir) {
    New-Item -ItemType Directory -Force -Path $toolsDir | Out-Null
    # the fake exits 127 when the --lockfile path (without the "requirements.txt:" prefix) does not exist
    if ($isWin) {
        $cmd = @('@echo off', 'echo %* >> "%OSV_FAKE_ARGS%"', ':loop', 'if "%~1"=="" goto done', 'if "%~1"=="--lockfile" goto check',
            'shift', 'goto loop', ':check', 'set "LF=%~2"', 'set "LF=%LF:requirements.txt:=%"', 'if not exist "%LF%" exit /b 127',
            ':done', 'type "%OSV_FAKE_JSON%"', 'exit /b %OSV_FAKE_EXIT%')
        [IO.File]::WriteAllText((Join-Path $toolsDir 'osv-scanner.cmd'), (($cmd -join "`r`n") + "`r`n"))
    } else {
        $p = Join-Path $toolsDir 'osv-scanner'
        # OSV_FAKE_RM: the fake deletes itself after its first run (scanner vanishes mid-scan)
        $sh = @('#!/bin/sh', 'if [ -n "$OSV_FAKE_RM" ]; then rm -f "$0"; fi', 'echo "$*" >> "$OSV_FAKE_ARGS"', 'prev=', 'for a in "$@"; do',
            '  if [ "$prev" = "--lockfile" ]; then [ -f "${a#requirements.txt:}" ] || exit 127; fi', '  prev="$a"', 'done',
            'cat "$OSV_FAKE_JSON"', 'exit ${OSV_FAKE_EXIT:-0}')
        [IO.File]::WriteAllText($p, (($sh -join "`n") + "`n"))
        & chmod +x $p
    }
}
# lockfile paths the fake received, decoded as the fake wrote them (cmd echo uses the OEM code page)
function Get-LoggedLockfiles([string]$log) {
    if (-not (Test-Path -LiteralPath $log)) { return @() }
    $enc = [Text.Encoding]::UTF8
    if ($isWin) { $enc = [Text.Encoding]::GetEncoding([Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage) }
    $res = @()
    foreach ($l in [IO.File]::ReadAllLines($log, $enc)) {
        if ($l -match '--lockfile (.+?)\s*$') { $res += (($Matches[1] -replace '^"(.*)"$', '$1') -replace '^requirements\.txt:', '') }
    }
    return $res
}

$vulnJson = Join-Path $tmp 'vuln.json'
[IO.File]::WriteAllText($vulnJson, (@{ results = @(@{ source = @{ path = 'x'; type = 'lockfile' }; packages = @(@{
    package = @{ name = 'Fake.Package'; version = '1.0.0'; ecosystem = 'NuGet' }
    vulnerabilities = @(@{ id = 'GHSA-test-0001'; details = $canary; affected = @(@{ ranges = @(@{ type = 'ECOSYSTEM'; events = @(@{ introduced = '0' }, @{ fixed = '1.2.3' }) }) }) })
}) }) } | ConvertTo-Json -Depth 12))
$cleanJson = Join-Path $tmp 'clean.json'
[IO.File]::WriteAllText($cleanJson, '{"results":[]}')

try {
    # --- criterion 1: tampered binary refused and removed (the file is not the pinned release) ---
    $tools1 = Join-Path $tmp 'tools1'
    $bad = Join-Path $tmp 'bad-binary'
    [IO.File]::WriteAllText($bad, 'not the pinned osv-scanner')
    $r = Run @('-Install', '-ToolsDir', $tools1, '-BinaryPath', $bad)
    $installed = @(Get-ChildItem -LiteralPath $tools1 -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'osv-scanner*' })
    Check 'tampered binary: exit != 0' ($r.Code -ne 0) "code=$($r.Code)"
    Check 'tampered binary: CHECKSUM MISMATCH printed' ($r.Text -match 'CHECKSUM MISMATCH osv-scanner') $r.Text
    Check 'tampered binary: no file left' ($installed.Count -eq 0) ($installed.FullName -join ',')

    # --- criterion 3: missing tool fails closed ---
    $repo = Join-Path $tmp 'repo'
    New-Repo $repo @('src/A/packages.lock.json', 'tests/B/packages.lock.json', 'scripts/lint-security.requirements.txt')
    $r = Run @('-Root', $repo, '-ToolsDir', (Join-Path $tmp 'empty-tools'))
    Check 'missing tool: exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    Check 'missing tool: message' ($r.Text -match 'osv-scanner not installed: run -Install') $r.Text

    # --- criterion 2/3: findings, clean, tool error ---
    $tools = Join-Path $tmp 'tools'
    New-FakeTool $tools
    $env:OSV_FAKE_JSON = $vulnJson; $env:OSV_FAKE_EXIT = '1'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'findings: exit 1' ($r.Code -eq 1) "code=$($r.Code)"
    Check 'findings: package version id fixed' ($r.Text -match 'Fake\.Package 1\.0\.0 GHSA-test-0001 fixed:1\.2\.3') $r.Text
    Check 'findings: no details printed' ($r.Text -notmatch $canary) $r.Text
    Check 'findings: every lockfile named with count' (($r.Text -match 'src/A/packages\.lock\.json: 1 finding') -and ($r.Text -match 'tests/B/packages\.lock\.json: 1 finding') -and ($r.Text -match 'lint-security\.requirements\.txt: 1 finding')) $r.Text
    Check 'rz stdlib note' ($r.Text -match 'scripts/rz: stdlib only') $r.Text
    Check 'android note' ($r.Text -match 'ANDROID: no lockfile \(skipped\)') $r.Text

    $env:OSV_FAKE_JSON = $cleanJson; $env:OSV_FAKE_EXIT = '0'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'clean: exit 0' ($r.Code -eq 0) "code=$($r.Code)"
    Check 'clean: counts 0' ($r.Text -match 'src/A/packages\.lock\.json: 0 finding') $r.Text

    $env:OSV_FAKE_JSON = $cleanJson; $env:OSV_FAKE_EXIT = '127'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'tool error (exit 127): exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    $junk = Join-Path $tmp 'junk.json'
    [IO.File]::WriteAllText($junk, 'not json at all')
    $env:OSV_FAKE_JSON = $junk; $env:OSV_FAKE_EXIT = '0'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'unparseable output: exit 2' ($r.Code -eq 2) "code=$($r.Code)"

    # --- review fixes: empty output fails closed; non-ASCII tracked path is scanned ---
    $empty = Join-Path $tmp 'empty.json'
    [IO.File]::WriteAllText($empty, '')
    $env:OSV_FAKE_JSON = $empty; $env:OSV_FAKE_EXIT = '0'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'empty output with exit 0: exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    $env:OSV_FAKE_JSON = $cleanJson
    $repoU = Join-Path $tmp 'repo-u'
    New-Repo $repoU @("src/caf$([char]0xE9)/packages.lock.json")
    $r = Run @('-Root', $repoU, '-ToolsDir', $tools)
    Check 'non-ASCII lockfile path scanned' (($r.Code -eq 0) -and ($r.Text -match 'packages\.lock\.json: 0 finding')) $r.Text

    # --- review fixes 2: exit 1 without parsed findings, JSON without results, config pinned ---
    $env:OSV_FAKE_JSON = $cleanJson; $env:OSV_FAKE_EXIT = '1'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'exit 1 but no findings parsed: exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    $noRes = Join-Path $tmp 'nores.json'
    [IO.File]::WriteAllText($noRes, '{}')
    $env:OSV_FAKE_JSON = $noRes; $env:OSV_FAKE_EXIT = '0'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'JSON without results: exit 2' ($r.Code -eq 2) "code=$($r.Code)"
    $argsLog = Join-Path $tmp 'args.log'
    $env:OSV_FAKE_JSON = $cleanJson; $env:OSV_FAKE_EXIT = '0'; $env:OSV_FAKE_ARGS = $argsLog
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    $logged = @(Get-Content -LiteralPath $argsLog)
    $cfgRx = '--config "?[^"]*osv-scanner-empty\.toml"? '
    Check 'every scan passes --config osv-scanner-empty.toml' (($logged.Count -ge 3) -and (@($logged | Where-Object { $_ -notmatch $cfgRx }).Count -eq 0)) ($logged -join ';')

    # --- review fixes 3 (OSVSCAN1FIX1) ---
    # non-ASCII path reaches the scanner intact: the logged --lockfile path exists on disk
    $argsU = Join-Path $tmp 'args-u.log'
    $env:OSV_FAKE_JSON = $cleanJson; $env:OSV_FAKE_EXIT = '0'; $env:OSV_FAKE_ARGS = $argsU
    $r = Run @('-Root', $repoU, '-ToolsDir', $tools)
    $seen = @(Get-LoggedLockfiles $argsU)
    Check 'non-ASCII lockfile: scanner got an existing path' (($r.Code -eq 0) -and ($seen.Count -eq 1) -and (Test-Path -LiteralPath $seen[0] -PathType Leaf)) ("code=$($r.Code) seen=" + ($seen -join ';') + ' ' + $r.Text)
    # tracked lockfile missing on disk: exit 2 with a reason, scanner never called
    $repoM = Join-Path $tmp 'repo-m'
    New-Repo $repoM @('src/M/packages.lock.json')
    Remove-Item -LiteralPath (Join-Path $repoM 'src/M/packages.lock.json') -Force
    $argsM = Join-Path $tmp 'args-m.log'
    $env:OSV_FAKE_ARGS = $argsM
    $r = Run @('-Root', $repoM, '-ToolsDir', $tools)
    Check 'missing lockfile on disk: exit 2, reason, no scan' (($r.Code -eq 2) -and ($r.Text -match 'lockfile not found on disk: src/M/packages\.lock\.json') -and -not (Test-Path -LiteralPath $argsM)) "code=$($r.Code) $($r.Text)"
    # osv-scanner exit 128 (no packages read) is not a clean result
    $env:OSV_FAKE_ARGS = $argsLog; $env:OSV_FAKE_EXIT = '128'
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'osv-scanner exit 128: exit 2' (($r.Code -eq 2) -and ($r.Text -notmatch '0 finding')) "code=$($r.Code) $($r.Text)"
    # script copy in a folder with a space: --config path with spaces still matches
    $copyDir = Join-Path $tmp 'dir with space'
    New-Item -ItemType Directory -Force -Path $copyDir | Out-Null
    Copy-Item -LiteralPath $script -Destination $copyDir
    Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $script) 'osv-scanner-empty.toml') -Destination $copyDir
    $copyScript = Join-Path $copyDir 'osv-scan.ps1'
    $argsS = Join-Path $tmp 'args-s.log'
    $env:OSV_FAKE_EXIT = '0'; $env:OSV_FAKE_ARGS = $argsS
    $r = RunScript $copyScript @('-Root', $repo, '-ToolsDir', $tools)
    $loggedS = @(Get-Content -LiteralPath $argsS -ErrorAction SilentlyContinue)
    Check 'config path with space matches' (($r.Code -eq 0) -and ($loggedS.Count -ge 3) -and (@($loggedS | Where-Object { ($_ -notmatch $cfgRx) -or ($_ -notmatch 'dir with space') }).Count -eq 0)) ($loggedS -join ';')
    # a non-comment line in osv-scanner-empty.toml: exit 2 before scanning
    $argsT = Join-Path $tmp 'args-t.log'
    $env:OSV_FAKE_ARGS = $argsT
    [IO.File]::AppendAllText((Join-Path $copyDir 'osv-scanner-empty.toml'), "[[IgnoredVulns]]`nid = `"GHSA-test-0001`"`n")
    $r = RunScript $copyScript @('-Root', $repo, '-ToolsDir', $tools)
    Check 'non-empty config: exit 2, no scan' (($r.Code -eq 2) -and ($r.Text -match 'osv-scanner-empty\.toml') -and -not (Test-Path -LiteralPath $argsT)) "code=$($r.Code) $($r.Text)"
    if (-not $isWin) {
        # git quotes paths with '"', '\' or control chars even with quotepath=false: -z keeps them scanned
        $repoQ = Join-Path $tmp 'repo-q'
        New-Repo $repoQ @("src/q`"x/packages.lock.json", "src/t`tb/packages.lock.json")
        $argsQ = Join-Path $tmp 'args-q.log'
        $env:OSV_FAKE_ARGS = $argsQ
        $r = Run @('-Root', $repoQ, '-ToolsDir', $tools)
        $seenQ = @(Get-LoggedLockfiles $argsQ | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
        Check 'quoted git paths (", tab) scanned' (($r.Code -eq 0) -and ($r.Text -match 'lockfiles=2') -and ($seenQ.Count -eq 2)) "code=$($r.Code) $($r.Text)"
        # scanner removed after the first lockfile: no stale exit code or output reused as "0 finding(s)"
        $toolsRm = Join-Path $tmp 'tools-rm'
        New-FakeTool $toolsRm
        $env:OSV_FAKE_ARGS = $argsLog; $env:OSV_FAKE_RM = '1'
        $r = Run @('-Root', $repo, '-ToolsDir', $toolsRm)
        $env:OSV_FAKE_RM = ''
        Check 'scanner vanished mid-scan: exit 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    } else { Write-Output 'skip quoted-path and vanished-scanner cases (Linux only)' }

    # --- hostile: only tracked lockfiles are scanned (untracked and bin/obj ignored) ---
    $env:OSV_FAKE_JSON = $cleanJson; $env:OSV_FAKE_EXIT = '0'
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'src/A/obj') | Out-Null
    [IO.File]::WriteAllText((Join-Path $repo 'src/A/obj/packages.lock.json'), '{}')
    $r = Run @('-Root', $repo, '-ToolsDir', $tools)
    Check 'untracked lockfile ignored' ($r.Text -notmatch 'obj/packages\.lock\.json') $r.Text
} finally {
    Remove-Item Env:OSV_FAKE_JSON, Env:OSV_FAKE_EXIT, Env:OSV_FAKE_ARGS, Env:OSV_FAKE_RM -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failed -gt 0) { Write-Output "osv-scan selftest: $failed FAILED"; exit 1 }
Write-Output 'osv-scan selftest: all passed'
exit 0
