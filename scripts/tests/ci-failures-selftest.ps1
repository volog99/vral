<#
.SYNOPSIS
  Self-test of scripts/ci-failures.ps1 (TOOLS1) with a FAKE gh: a gh.ps1 placed first on PATH that answers `gh api <path>`
  from canned files under a throwaway %TEMP% dir and records every call. No network, the real gh is never run.
  Prints PASS/FAIL per case, exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$target = Join-Path $scripts 'ci-failures.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-ci-failures-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$fakeBin = Join-Path $tmp 'bin'
$emptyBin = Join-Path $tmp 'empty'
$fixtures = Join-Path $tmp 'fixtures'
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$hostExe = $null
foreach ($c in @((Join-Path $PSHOME 'powershell.exe'), (Join-Path $PSHOME 'pwsh.exe'), (Join-Path $PSHOME 'pwsh'))) {
    if (-not $hostExe -and (Test-Path -LiteralPath $c)) { $hostExe = $c }
}
if (-not $hostExe) { Write-Output 'FAIL no PowerShell host found'; exit 1 }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a, [string]$pathDir = $fakeBin) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $savedPath = $env:PATH; $savedFix = $env:FAKE_GH_DIR
    try {
        $env:PATH = $pathDir + [IO.Path]::PathSeparator + $savedPath
        if ($pathDir -eq $emptyBin) { $env:PATH = $emptyBin }
        $env:FAKE_GH_DIR = $fixtures
        $o = @(& $hostExe -NoProfile -File $target @a 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally { $env:PATH = $savedPath; $env:FAKE_GH_DIR = $savedFix; $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n"); Lines = $o }
}
# Fixture file name of one `gh api <path>` call: every non [A-Za-z0-9] char becomes '_'.
function Fx([string]$apiPath, [string]$body, [bool]$bom = $false) {
    $name = ($apiPath -replace '[^A-Za-z0-9]', '_') + '.txt'
    [IO.File]::WriteAllText((Join-Path $fixtures $name), $body, (New-Object System.Text.UTF8Encoding($bom)))
}
function ClearCalls { $f = Join-Path $fixtures 'calls.log'; if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
function Calls { $f = Join-Path $fixtures 'calls.log'; if (Test-Path -LiteralPath $f) { return [IO.File]::ReadAllText($f, $utf8) }; return '' }
function CheckRuns([object[]]$runs) { return (@{ total_count = $runs.Count; check_runs = $runs } | ConvertTo-Json -Depth 6) }
function RunObj([long]$id, [string]$name, [string]$status, $conclusion) { return [ordered]@{ id = $id; name = $name; status = $status; conclusion = $conclusion; app = @{ slug = 'github-actions' } } }

try {
    New-Item -ItemType Directory -Force -Path $fakeBin, $emptyBin, $fixtures | Out-Null
    $fake = @'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$dir = $env:FAKE_GH_DIR
[IO.File]::AppendAllText((Join-Path $dir 'calls.log'), (($args | ForEach-Object { "[$_]" }) -join ' ') + "`n", $utf8)
if ($args.Count -lt 2 -or $args[0] -ne 'api') { [Console]::Error.WriteLine('fake gh: unsupported'); exit 4 }
$f = Join-Path $dir ((($args[1]) -replace '[^A-Za-z0-9]', '_') + '.txt')
if (-not (Test-Path -LiteralPath $f)) { [Console]::Error.WriteLine("fake gh: HTTP 404 $($args[1])"); exit 1 }
Write-Output ([IO.File]::ReadAllText($f, $utf8))
exit 0
'@
    [IO.File]::WriteAllText((Join-Path $fakeBin 'gh.ps1'), $fake, $utf8)

    $repo = 'acme/widgets'
    $head = 'a1b2c3d4e5f6a7b8c9d0a1b2c3d4e5f6a7b8c9d0'
    $old = '0123456789abcdef0123456789abcdef01234567'
    $ts = '2026-10-22T10:00:00.1234567Z '
    $esc = [char]27
    Fx "repos/$repo/pulls/7" (@{ number = 7; head = @{ sha = $head } } | ConvertTo-Json)
    Fx "repos/$repo/commits/$head/check-runs?per_page=100" (CheckRuns @(
            (RunObj 101 'build (ubuntu)' 'completed' 'success'),
            (RunObj 102 'test (windows)' 'completed' 'failure'),
            (RunObj 103 'lint' 'in_progress' $null)))
    $log = @(
        "${ts}Starting test execution",
        "${ts}  Failed Ryzhuk.Assistant.Tests.Audit.AuditTests.Writes_once [12 ms]",
        "${ts}  Error Message:",
        "${ts}   Assert.Equal() Failure: Values differ $esc[31mExpected: 1$esc[0m",
        "${ts}  Stack Trace:",
        "${ts}     at X.Y()",
        "${ts}  Failed Ryzhuk.Assistant.Tests.Città.Ünïcode_name(x: 1) [3 ms]",
        "${ts}  Error Message:",
        "${ts}   " + ('L' * 500),
        "${ts}  Failed Ryzhuk.Assistant.Tests.Audit.AuditTests.Writes_once [11 ms]",
        "${ts}  Error Message:",
        "${ts}   second attempt",
        "${ts}Failed!  - Failed:     2, Passed:   100, Skipped:     0, Total:   102, Duration: 9 s")
    Fx "repos/$repo/actions/jobs/102/logs" (($log -join "`r`n") + "`r`n") $true

    # --- happy path by PR ---
    ClearCalls
    $r = Run @('-Pr', '7', '-Repo', $repo)
    Check 'pr_exit_0' ($r.Code -eq 0) "code $($r.Code): $($r.Text)"
    Check 'pr_check_run_lines' (($r.Lines -contains 'build (ubuntu) completed success') -and ($r.Lines -contains 'test (windows) completed failure') -and ($r.Lines -contains 'lint in_progress -')) $r.Text
    Check 'pr_failed_test_names' (($r.Text -match 'FAILED Ryzhuk\.Assistant\.Tests\.Audit\.AuditTests\.Writes_once') -and ($r.Text.Contains('FAILED Ryzhuk.Assistant.Tests.Città.Ünïcode_name(x: 1)'))) $r.Text
    Check 'pr_error_line_ansi_stripped' ($r.Text.Contains('Assert.Equal() Failure: Values differ Expected: 1') -and -not $r.Text.Contains([string]$esc)) $r.Text
    $longLine = @($r.Lines | Where-Object { $_ -match 'LLLL' })
    Check 'pr_error_line_trimmed_200' ($longLine.Count -eq 1 -and $longLine[0].Trim().Length -le 200) "$($longLine | ForEach-Object { $_.Length })"
    Check 'pr_summary_line' ($r.Text -match 'Failed!  - Failed:     2, Passed:   100') $r.Text
    Check 'duplicate_test_name_printed_once' (@($r.Lines | Where-Object { $_ -match 'FAILED Ryzhuk\.Assistant\.Tests\.Audit\.AuditTests\.Writes_once' }).Count -eq 1) $r.Text
    Check 'no_stale_for_head' (-not ($r.Text -match 'STALE')) $r.Text
    $calls = Calls
    Check 'gh_api_only_expected_paths' (($calls -match "\[api\] \[repos/$repo/pulls/7\]") -and ($calls -match "actions/jobs/102/logs") -and -not ($calls -match 'jobs/101') -and -not ($calls -match 'jobs/103')) $calls

    # --- stale sha with -Pr ---
    Fx "repos/$repo/commits/$old/check-runs?per_page=100" (CheckRuns @((RunObj 201 'test (windows)' 'completed' 'success')))
    $r = Run @('-Pr', '7', '-Sha', $old, '-Repo', $repo)
    Check 'stale_first_line' ($r.Code -eq 0 -and $r.Lines.Count -ge 1 -and $r.Lines[0] -eq "STALE: $($old.Substring(0,12)) is not the PR head $($head.Substring(0,12))") $r.Text
    Check 'stale_reports_given_sha' ($r.Lines -contains 'test (windows) completed success') $r.Text
    $r = Run @('-Pr', '7', '-Sha', $head.Substring(0, 12), '-Repo', $repo)
    Check 'short_head_sha_not_stale' (-not ($r.Text -match 'STALE')) $r.Text

    # --- -Sha only ---
    $r = Run @('-Sha', $head, '-Repo', $repo)
    Check 'sha_only_reports' ($r.Code -eq 0 -and ($r.Text -match 'FAILED Ryzhuk\.Assistant\.Tests\.Audit') -and -not ($r.Text -match 'STALE')) $r.Text

    # --- 40-line cap and -All ---
    $many = @(); for ($i = 1; $i -le 60; $i++) { $many += (RunObj (1000 + $i) "job-$i" 'completed' 'success') }
    $capSha = 'cccccccccccccccccccccccccccccccccccccccc'
    Fx "repos/$repo/commits/$capSha/check-runs?per_page=100" (CheckRuns $many)
    $r = Run @('-Sha', $capSha, '-Repo', $repo)
    Check 'cap_40_lines' ($r.Code -eq 0 -and $r.Lines.Count -eq 40) "lines $($r.Lines.Count)"
    Check 'cap_truncation_reported' ($r.Lines.Count -gt 0 -and $r.Lines[-1] -match '^TRUNCATED: 21 more line\(s\)') "$($r.Lines | Select-Object -Last 1)"
    $r = Run @('-Sha', $capSha, '-Repo', $repo, '-All')
    Check 'all_prints_everything' ($r.Code -eq 0 -and $r.Lines.Count -eq 60 -and -not ($r.Text -match 'TRUNCATED')) "lines $($r.Lines.Count)"
    $forty = @(); for ($i = 1; $i -le 40; $i++) { $forty += (RunObj (2000 + $i) "j$i" 'completed' 'success') }
    $fortySha = 'dddddddddddddddddddddddddddddddddddddddd'
    Fx "repos/$repo/commits/$fortySha/check-runs?per_page=100" (CheckRuns $forty)
    $r = Run @('-Sha', $fortySha, '-Repo', $repo)
    Check 'boundary_40_lines_full' ($r.Lines.Count -eq 40 -and -not ($r.Text -match 'TRUNCATED')) "lines $($r.Lines.Count)"

    $pageSha = '2222222222222222222222222222222222222222'
    Fx "repos/$repo/commits/$pageSha/check-runs?per_page=100" (@{ total_count = 150; check_runs = @((RunObj 501 'a' 'completed' 'success')) } | ConvertTo-Json -Depth 6)
    $r = Run @('-Sha', $pageSha, '-Repo', $repo)
    Check 'check_run_page_truncation_reported' ($r.Text -match 'TRUNCATED: 1 of 150 check runs') $r.Text

    # --- hostile: malformed JSON, gh error, oversize log, NUL ---
    $badSha = 'eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee'
    Fx "repos/$repo/commits/$badSha/check-runs?per_page=100" '{ "check_runs": [ {"id": 1, '
    $r = Run @('-Sha', $badSha, '-Repo', $repo)
    Check 'hostile_malformed_json_reported_exit0' ($r.Code -eq 0 -and $r.Text -match 'GH-ERROR') "code $($r.Code): $($r.Text)"
    $r = Run @('-Sha', 'ffffffffffffffffffffffffffffffffffffffff', '-Repo', $repo)
    Check 'gh_api_error_reported_exit0' ($r.Code -eq 0 -and $r.Text -match 'GH-ERROR') "code $($r.Code): $($r.Text)"
    $bigSha = '1111111111111111111111111111111111111111'
    Fx "repos/$repo/commits/$bigSha/check-runs?per_page=100" (CheckRuns @((RunObj 301 ("bad" + [char]0 + "name" + ('N' * 400)) 'completed' 'failure')))
    $sb = New-Object System.Text.StringBuilder
    for ($i = 0; $i -lt 50000; $i++) { [void]$sb.Append("${ts}noise line $i`n") }
    [void]$sb.Append("${ts}  Failed Big.Test.Name [1 ms]`n${ts}  Error Message:`n${ts}   boom" + [char]0 + "nul`n")
    [void]$sb.Append(('X' * 2000000) + "`n")
    [void]$sb.Append("${ts}Failed!  - Failed:     1, Passed:     0`n")
    Fx "repos/$repo/actions/jobs/301/logs" $sb.ToString()
    $r = Run @('-Sha', $bigSha, '-Repo', $repo)
    Check 'hostile_oversize_log_parsed' ($r.Code -eq 0 -and $r.Text.Contains('FAILED Big.Test.Name') -and $r.Text.Contains('Failed!  - Failed:     1')) "code $($r.Code): $($r.Text.Substring(0, [Math]::Min(400, $r.Text.Length)))"
    Check 'hostile_nul_and_long_name_sanitized' (-not $r.Text.Contains([string][char]0) -and @($r.Lines | Where-Object { $_.Length -gt 220 }).Count -eq 0) "max $(($r.Lines | ForEach-Object { $_.Length } | Measure-Object -Maximum).Maximum)"

    # --- usage errors (2) and missing gh (3) ---
    foreach ($case in @(
            @{ n = 'usage_no_sha_no_pr'; a = @('-Repo', $repo) },
            @{ n = 'usage_bad_pr'; a = @('-Pr', '7;rm', '-Repo', $repo) },
            @{ n = 'usage_pr_zero'; a = @('-Pr', '0', '-Repo', $repo) },
            @{ n = 'usage_bad_sha'; a = @('-Sha', 'zz12', '-Repo', $repo) },
            @{ n = 'hostile_repo_path_traversal'; a = @('-Sha', $head, '-Repo', '../../user/x') },
            @{ n = 'hostile_repo_query_injection'; a = @('-Sha', $head, '-Repo', 'acme/widgets?per_page=1') },
            @{ n = 'hostile_repo_three_segments'; a = @('-Sha', $head, '-Repo', 'a/b/c') })) {
        ClearCalls
        $r = Run $case.a
        Check $case.n ($r.Code -eq 2 -and -not (Calls)) "code $($r.Code): $($r.Text)"
    }
    $r = Run @('-Sha', $head, '-Repo', $repo) $emptyBin
    Check 'missing_gh_exit_3' ($r.Code -eq 3) "code $($r.Code): $($r.Text)"

    # --- production default: no -Repo, repo derived from `git remote get-url origin` of this checkout ---
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $origin = "$(& git -C $scripts remote get-url origin 2>$null)"
    $ErrorActionPreference = $prev
    if ($origin -match '([A-Za-z0-9._-]+)/([A-Za-z0-9._-]+?)(\.git)?/?$') {
        $defRepo = "$($Matches[1])/$($Matches[2])"
        Fx "repos/$defRepo/pulls/9" (@{ number = 9; head = @{ sha = $head } } | ConvertTo-Json)
        Fx "repos/$defRepo/commits/$head/check-runs?per_page=100" (CheckRuns @((RunObj 401 'ci' 'completed' 'success')))
        ClearCalls
        $r = Run @('-Pr', '9')
        Check 'default_repo_from_origin' ($r.Code -eq 0 -and ($r.Lines -contains 'ci completed success') -and (Calls).Contains("[repos/$defRepo/pulls/9]")) "code $($r.Code): $($r.Text)"
    }
    else { Check 'default_repo_from_origin' $false "origin url not parseable: $origin" }
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "ci-failures selftest: $($script:fails) FAIL"; exit 1 }
Write-Output 'ci-failures selftest: all PASS'
exit 0
