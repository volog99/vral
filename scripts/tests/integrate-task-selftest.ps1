<#
.SYNOPSIS
  Self-test of scripts/integrate-task.ps1 (TOOLS1) in THROWAWAY git repos under %TEMP% (root checkout + linked worktree
  under a non-ASCII directory + a local bare `origin`). Never touches this repository or a real remote.
  The script under test runs from a temp copy of scripts/ (integrate-task.ps1 + scan-range-guard.ps1, byte-identical except
  that on PowerShell Core the guard's `#Requires -PSEdition Desktop` line is dropped so its logic can run on Linux); the
  real scripts/ copy is run once to prove that an unloadable guard refuses -Push. gitleaks is a stub gitleaks.ps1 put first on
  the child's PATH (-GitleaksCmd accepts only `gitleaks`).
  Prints PASS/FAIL per case, exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-integrate-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$realTarget = Join-Path $scripts 'integrate-task.ps1'
$copyDir = Join-Path $tmp 'scripts'
$target = Join-Path $copyDir 'integrate-task.ps1'
$script:fails = 0
$script:n = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$hostExe = $null
foreach ($c in @((Join-Path $PSHOME 'powershell.exe'), (Join-Path $PSHOME 'pwsh.exe'), (Join-Path $PSHOME 'pwsh'))) {
    if (-not $hostExe -and (Test-Path -LiteralPath $c)) { $hostExe = $c }
}
if (-not $hostExe) { Write-Output 'FAIL no PowerShell host found'; exit 1 }
$env:GIT_TERMINAL_PROMPT = '0'
foreach ($v in 'GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE') { Remove-Item -LiteralPath "Env:\$v" -ErrorAction SilentlyContinue }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& git -C $dir @a 2>&1 | ForEach-Object { "$_" }) } finally { $ErrorActionPreference = $p }
    if ($LASTEXITCODE -ne 0) { throw "git $($a -join ' ') failed in ${dir}: $($o -join ' | ')" }
    return ($o -join "`n")
}
function Gq([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& git -C $dir @a 2>&1 | ForEach-Object { "$_" }) } finally { $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Text = ($o -join "`n") }
}
function Run([string[]]$a, [string]$cwd, [string]$script = $target) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $here = (Get-Location).Path
    try {
        if ($cwd) { Set-Location -LiteralPath $cwd }
        $o = @(& $hostExe -NoProfile -File $script @a 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally { Set-Location -LiteralPath $here; $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n"); Lines = $o }
}
function Put([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text, $utf8) }
function Commit([string]$dir, [string]$file, [string]$text, [string]$msg) {
    Put (Join-Path $dir $file) $text
    G $dir @('add', '--', $file) | Out-Null
    $mf = Join-Path $tmp ("msg-{0}.txt" -f [Guid]::NewGuid().ToString('N'))
    Put $mf $msg
    G $dir @('commit', '-q', '-F', $mf) | Out-Null
}
# A fresh root repo on work (pushed to a bare origin) with a task worktree on task/T<n> holding two commits.
function NewSetup([bool]$secondHasTrailers = $true) {
    $script:n++
    $base = Join-Path $tmp ("case{0}" -f $script:n)
    $root = Join-Path $base 'repo'
    $bare = Join-Path $base 'origin.git'
    $wt = Join-Path $base ('wt-città-ü/T{0}' -f $script:n)
    New-Item -ItemType Directory -Force -Path $root | Out-Null
    G $base @('init', '-q', '--bare', $bare) | Out-Null
    G $root @('init', '-q', '-b', 'work') | Out-Null
    foreach ($kv in @(@('user.name', 'Self Test'), @('user.email', 'self@test.invalid'), @('commit.gpgsign', 'false'), @('core.autocrlf', 'false'))) { G $root @('config', $kv[0], $kv[1]) | Out-Null }
    Commit $root 'base.txt' "base`n" 'initial'
    G $root @('remote', 'add', 'origin', $bare) | Out-Null
    G $root @('push', '-q', 'origin', 'work') | Out-Null
    G $root @('push', '-q', 'origin', 'work:refs/heads/main') | Out-Null
    $branch = "task/T$($script:n)"
    G $root @('worktree', 'add', '-q', '-b', $branch, $wt, 'work') | Out-Null
    Commit $wt 'feature.txt' "one`n" "feat: first task commit`n`nbody line"
    $second = "fix: second`n"
    if ($secondHasTrailers) { $second += "`nCo-Authored-By: Bot One <bot@example.invalid>`nClaude-Session: https://example.invalid/s/1" }
    Commit $wt 'feature2.txt' "two`n" $second
    return [pscustomobject]@{ Root = $root; Bare = $bare; Wt = $wt; Branch = $branch }
}
function Rev([string]$dir, [string]$ref) { return (G $dir @('rev-parse', $ref)).Trim() }
function BranchExists([string]$root, [string]$b) { return ((Gq $root @('rev-parse', '--verify', '--quiet', "refs/heads/$b")).Code -eq 0) }

try {
    New-Item -ItemType Directory -Force -Path $tmp, $copyDir | Out-Null
    Copy-Item -LiteralPath $realTarget -Destination $target
    $guardText = [IO.File]::ReadAllText((Join-Path $scripts 'scan-range-guard.ps1'), $utf8)
    if ($PSVersionTable.PSEdition -ne 'Desktop') { $guardText = $guardText -replace '\A#Requires -PSEdition Desktop\r?\n', '' }
    [IO.File]::WriteAllText((Join-Path $copyDir 'scan-range-guard.ps1'), $guardText, $utf8)

    # --- happy path (production default invocation: -Worktree -Into main) ---
    $s = NewSetup
    Commit $s.Root 'other.txt' "main moved`n" 'main: unrelated change'
    $mainBefore = Rev $s.Root 'work'
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    $head = Rev $s.Root 'work'
    Check 'happy_exit_0' ($r.Code -eq 0) "code $($r.Code): $($r.Text)"
    Check 'happy_integrated_line' ($r.Lines.Count -gt 0 -and $r.Lines[-1] -eq "INTEGRATED $($head.Substring(0,12))") $r.Text
    Check 'happy_one_commit_on_top_of_moved_main' ((Rev $s.Root 'work~1') -eq $mainBefore) $r.Text
    Check 'happy_subject_of_first_task_commit' ((G $s.Root @('log', '-1', '--format=%s', 'work')) -eq 'feat: first task commit') ''
    $body = G $s.Root @('log', '-1', '--format=%B', 'work')
    Check 'happy_trailers_kept_at_end' ($body.TrimEnd() -match "Co-Authored-By: Bot One <bot@example.invalid>\s*\nClaude-Session: https://example.invalid/s/1$") $body
    Check 'happy_tree_has_all_files' ((G $s.Root @('ls-tree', '--name-only', 'work')) -match 'feature2\.txt') ''
    Check 'happy_worktree_removed' (-not (Test-Path -LiteralPath $s.Wt)) $s.Wt
    Check 'happy_branch_deleted' (-not (BranchExists $s.Root $s.Branch)) ''
    Check 'happy_root_clean' (-not (G $s.Root @('status', '--porcelain'))) ''
    Check 'happy_no_push_without_switch' ((G $s.Bare @('rev-parse', 'work')) -ne $head) ''
    $r2 = Run @('-Worktree', $s.Wt, '-Into', 'work')
    Check 'hostile_replay_second_run_refused' ($r2.Code -eq 2 -and (Rev $s.Root 'work') -eq $head) "code $($r2.Code): $($r2.Text)"

    # --- -Message text with trailer already present: not duplicated ---
    $s = NewSetup
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work', '-Message', "feat: custom`n`nCo-Authored-By: Bot One <bot@example.invalid>")
    $body = G $s.Root @('log', '-1', '--format=%B', 'work')
    Check 'message_text_used' ($r.Code -eq 0 -and (G $s.Root @('log', '-1', '--format=%s', 'work')) -eq 'feat: custom') "code $($r.Code): $($r.Text)"
    Check 'duplicate_trailer_not_repeated' (([regex]::Matches($body, 'Co-Authored-By: Bot One')).Count -eq 1 -and $body -match 'Claude-Session:') $body

    # --- -Message file: BOM + CRLF + non-ASCII ---
    $s = NewSetup $false
    $mf = Join-Path $tmp 'msg-ünï.txt'
    [IO.File]::WriteAllText($mf, "feat: messaggio è ü`r`n`r`nriga due`r`n", (New-Object System.Text.UTF8Encoding($true)))
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work', '-Message', $mf)
    $subj = G $s.Root @('log', '-1', '--format=%s', 'work')
    Check 'message_file_bom_crlf_nonascii' ($r.Code -eq 0 -and $subj -eq 'feat: messaggio è ü') "code $($r.Code) subj [$subj]: $($r.Text)"
    $raw = G $s.Root @('cat-file', 'commit', 'work')
    Check 'message_file_no_cr_no_trailer_invented' (-not $raw.Contains("`r") -and -not ($raw -match 'Co-Authored-By')) $raw

    # --- refusals: dirty worktree (tracked and untracked), root not on Into, root dirty, nothing to integrate ---
    $s = NewSetup
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'
    Put (Join-Path $s.Wt 'feature.txt') "dirty`n"
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    Check 'refuse_dirty_worktree' ($r.Code -eq 2 -and (Rev $s.Wt 'HEAD') -eq $tip -and (Rev $s.Root 'work') -eq $mainTip -and (Test-Path -LiteralPath $s.Wt)) "code $($r.Code): $($r.Text)"
    G $s.Wt @('checkout', '-q', '--', 'feature.txt') | Out-Null
    Put (Join-Path $s.Wt 'new-untracked.txt') "x`n"
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    Check 'refuse_untracked_in_worktree' ($r.Code -eq 2 -and (Rev $s.Wt 'HEAD') -eq $tip) "code $($r.Code): $($r.Text)"
    Remove-Item -LiteralPath (Join-Path $s.Wt 'new-untracked.txt') -Force
    G $s.Root @('branch', 'dev', 'work') | Out-Null
    $r = Run @('-Worktree', $s.Wt, '-Into', 'dev')
    Check 'refuse_root_not_on_into' ($r.Code -eq 2 -and (Rev $s.Wt 'HEAD') -eq $tip -and (Rev $s.Root 'dev') -eq $mainTip) "code $($r.Code): $($r.Text)"
    Put (Join-Path $s.Root 'base.txt') "root dirty`n"
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    Check 'refuse_root_dirty' ($r.Code -eq 2 -and (Rev $s.Wt 'HEAD') -eq $tip -and (Rev $s.Root 'work') -eq $mainTip) "code $($r.Code): $($r.Text)"
    G $s.Root @('checkout', '-q', '--', 'base.txt') | Out-Null
    Put (Join-Path $s.Root 'root-untracked.txt') "u`n"
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    Check 'refuse_root_untracked' ($r.Code -eq 2 -and (Rev $s.Wt 'HEAD') -eq $tip -and (Rev $s.Root 'work') -eq $mainTip) "code $($r.Code): $($r.Text)"
    Remove-Item -LiteralPath (Join-Path $s.Root 'root-untracked.txt') -Force
    $wt2 = Join-Path (Split-Path $s.Wt -Parent) 'empty-task'
    G $s.Root @('worktree', 'add', '-q', '-b', 'task/empty', $wt2, 'work') | Out-Null
    $r = Run @('-Worktree', $wt2, '-Into', 'work')
    Check 'refuse_no_commits_beyond_base' ($r.Code -eq 2 -and (Test-Path -LiteralPath $wt2) -and (BranchExists $s.Root 'task/empty')) "code $($r.Code): $($r.Text)"

    # --- hostile arguments ---
    New-Item -ItemType Directory -Force -Path (Join-Path $s.Wt 'emptysub') | Out-Null
    $cases = @(
        @{ n = 'usage_missing_into'; a = @('-Worktree', $s.Wt) },
        @{ n = 'usage_missing_worktree'; a = @('-Into', 'work') },
        @{ n = 'hostile_worktree_not_found'; a = @('-Worktree', (Join-Path $tmp 'nope'), '-Into', 'work') },
        @{ n = 'hostile_worktree_is_main_checkout'; a = @('-Worktree', $s.Root, '-Into', 'work') },
        @{ n = 'hostile_worktree_subdirectory'; a = @('-Worktree', (Join-Path $s.Wt 'emptysub'), '-Into', 'work') },
        @{ n = 'hostile_into_bad_ref'; a = @('-Worktree', $s.Wt, '-Into', 'ma..in') },
        @{ n = 'hostile_into_option_like'; a = @('-Worktree', $s.Wt, '-Into', '--force') },
        @{ n = 'hostile_into_is_task_branch'; a = @('-Worktree', $s.Wt, '-Into', $s.Branch) },
        @{ n = 'hostile_message_file_nul'; a = @('-Worktree', $s.Wt, '-Into', 'work', '-Message', (Join-Path $tmp 'nul-msg.txt')) })
    # argv cannot carry NUL (the OS cuts the string there), so the NUL case goes through a -Message file
    Put (Join-Path $tmp 'nul-msg.txt') ("feat: bad" + [char]0 + "msg`n")
    $big = Join-Path $tmp 'big-msg.txt'
    Put $big ('x' * 8193)
    $cases += @{ n = 'hostile_message_file_over_8k'; a = @('-Worktree', $s.Wt, '-Into', 'work', '-Message', $big) }
    $cases += @{ n = 'hostile_message_text_over_8k'; a = @('-Worktree', $s.Wt, '-Into', 'work', '-Message', ('y' * 8193)) }
    $cases += @{ n = 'refuse_into_main'; a = @('-Worktree', $s.Wt, '-Into', 'main'); t = 'close-task' }
    $cases += @{ n = 'refuse_into_main_any_case'; a = @('-Worktree', $s.Wt, '-Into', 'MAIN'); t = 'close-task' }
    foreach ($case in $cases) {
        $r = Run $case.a
        $textOk = $true
        if ($case.t) { $textOk = $r.Text.Contains($case.t) }
        Check $case.n ($r.Code -eq 2 -and $textOk -and (Rev $s.Wt 'HEAD') -eq $tip -and (Rev $s.Root 'work') -eq $mainTip) "code $($r.Code): $($r.Text)"
    }
    G $s.Wt @('checkout', '-q', '--detach') | Out-Null
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    Check 'refuse_detached_worktree' ($r.Code -eq 2 -and (Rev $s.Root 'work') -eq $mainTip) "code $($r.Code): $($r.Text)"
    G $s.Wt @('checkout', '-q', $s.Branch) | Out-Null

    # --- relative -Worktree resolved from the caller's cwd, -KeepBranch, -Into another branch never touches main ---
    G $s.Root @('checkout', '-q', 'dev') | Out-Null
    $r = Run @('-Worktree', (Split-Path $s.Wt -Leaf), '-Into', 'dev', '-KeepBranch') (Split-Path $s.Wt -Parent)
    Check 'into_dev_ok_relative_path' ($r.Code -eq 0 -and $r.Lines[-1] -eq "INTEGRATED $((Rev $s.Root 'dev').Substring(0,12))") "code $($r.Code): $($r.Text)"
    Check 'into_dev_main_untouched' ((Rev $s.Root 'work') -eq $mainTip) ''
    Check 'keepbranch_branch_kept_worktree_removed' ((BranchExists $s.Root $s.Branch) -and -not (Test-Path -LiteralPath $s.Wt)) $r.Text

    # --- rebase conflict: abort, exit 1, everything unchanged ---
    $s = NewSetup
    Commit $s.Root 'feature.txt' "conflicting main line`n" 'main: conflicting change'
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    $gitDir = (G $s.Wt @('rev-parse', '--git-dir')).Trim()
    if (-not [IO.Path]::IsPathRooted($gitDir)) { $gitDir = Join-Path $s.Wt $gitDir }
    $rebasing = (Test-Path -LiteralPath (Join-Path $gitDir 'rebase-merge')) -or (Test-Path -LiteralPath (Join-Path $gitDir 'rebase-apply'))
    Check 'conflict_exit_1' ($r.Code -eq 1) "code $($r.Code): $($r.Text)"
    Check 'conflict_branch_tip_unchanged' ((Rev $s.Wt 'HEAD') -eq $tip -and (G $s.Wt @('symbolic-ref', '--short', 'HEAD')) -eq $s.Branch) ''
    Check 'conflict_main_and_worktree_unchanged' ((Rev $s.Root 'work') -eq $mainTip -and (Test-Path -LiteralPath $s.Wt) -and -not (G $s.Wt @('status', '--porcelain')) -and -not $rebasing) ''

    # --- -Push: gitleaks stub (exit 1 when the scanned range holds FAKESECRET on a line it does not skip), local bare origin ---
    # The stub, like gitleaks, skips lines with the inline allow marker unless --ignore-gitleaks-allow is passed.
    $marker = 'gitleaks' + ':allow'
    # PERMASK1FIX4: integrate-task accepts only -GitleaksCmd gitleaks (resolved from PATH): the stub is glbin/gitleaks.ps1 and RunGl puts
    # glbin first on the PATH the child inherits (restored afterwards).
    $glBin = Join-Path $tmp 'glbin'
    New-Item -ItemType Directory -Force -Path $glBin | Out-Null
    $stub = Join-Path $glBin 'gitleaks.ps1'
    $glLog = Join-Path $tmp 'gitleaks-calls.log'
    function RunGl([string[]]$a, [string]$cwd = '', [string]$script = $target) {
        $oldPath = $env:PATH
        try { $env:PATH = $glBin + [IO.Path]::PathSeparator + $oldPath; return (Run $a $cwd $script) }
        finally { $env:PATH = $oldPath }
    }
    Put $stub (@'
$src = ''; $opts = @(); $honour = $true; $cfg = ''
for ($i = 0; $i -lt $args.Count; $i++) {
    if ($args[$i] -eq '--source') { $src = $args[$i + 1] }
    if ($args[$i] -eq '--config') { $cfg = $args[$i + 1] }
    if ("$($args[$i])" -like '--log-opts=*') { $opts = @("$($args[$i])".Substring(11).Split(' ')) }
    if ($args[$i] -eq '--ignore-gitleaks-allow') { $honour = $false }
}
$cfgText = ''; if ($cfg -and (Test-Path -LiteralPath $cfg)) { $cfgText = ([IO.File]::ReadAllText($cfg)).Replace("`n", '|') }
[IO.File]::AppendAllText($env:STUB_GL_LOG, (($args | ForEach-Object { "[$_]" }) -join ' ') + " cwd=[$((Get-Location).ProviderPath)] cfg=[$cfgText]`n")
$p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
# like gitleaks 8.30.1: git log -p -U0 <log-opts split on spaces>
$lines = @(& git -C $src log -p -U0 @opts 2>&1 | ForEach-Object { "$_" })
$code = $LASTEXITCODE; $ErrorActionPreference = $p
if ($code -ne 0) { exit 2 }
foreach ($l in $lines) { if ($l.Contains('FAKESECRET') -and -not ($honour -and $l.Contains('MARKER'))) { exit 1 } }
exit 0
'@).Replace('MARKER', $marker)
    $env:STUB_GL_LOG = $glLog
    function GlCalls { if (Test-Path -LiteralPath $glLog) { return [IO.File]::ReadAllText($glLog) }; return '' }
    function Unchanged($st, [string]$tip0, [string]$main0, [string]$remote0) {
        return ((Rev $st.Wt 'HEAD') -eq $tip0 -and (Rev $st.Root 'work') -eq $main0 -and (G $st.Bare @('rev-parse', 'work')) -eq $remote0 -and (Test-Path -LiteralPath $st.Wt) -and -not (G $st.Wt @('status', '--porcelain')))
    }

    $s = NewSetup
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'; $remoteMain = G $s.Bare @('rev-parse', 'work')
    # -GitleaksCmd other than exactly `gitleaks`: refused (exit 2) before any process runs: the PATH stub is never called, nothing changed
    $evilCases = @(
        @{ n = 'gitleakscmd_abs_exe_refused'; a = @('-Push', '-GitleaksCmd', 'C:/t/evil.exe') },
        @{ n = 'gitleakscmd_dot_exe_refused'; a = @('-Push', '-GitleaksCmd', 'gitleaks.exe') },
        @{ n = 'gitleakscmd_relative_refused'; a = @('-Push', '-GitleaksCmd', './gitleaks'); cwd = $glBin },
        @{ n = 'gitleakscmd_existing_stub_path_refused'; a = @('-Push', '-GitleaksCmd', $stub) },
        @{ n = 'gitleakscmd_other_case_refused'; a = @('-Push', '-GitleaksCmd', 'GITLEAKS') },
        @{ n = 'gitleakscmd_trailing_space_refused'; a = @('-Push', '-GitleaksCmd', 'gitleaks ') },
        @{ n = 'gitleakscmd_refused_without_push'; a = @('-GitleaksCmd', 'C:/t/evil.exe') },
        @{ n = 'gitleakscmd_refused_with_nosecretscan'; a = @('-Push', '-NoSecretScan', '-GitleaksCmd', 'C:/t/evil.exe') })
    foreach ($case in $evilCases) {
        $before = GlCalls
        $cwd = ''; if ($case.cwd) { $cwd = $case.cwd }
        $r = RunGl (@('-Worktree', $s.Wt, '-Into', 'work') + $case.a) $cwd
        Check $case.n ($r.Code -eq 2 -and $r.Text -match "-GitleaksCmd must be exactly 'gitleaks'" -and (GlCalls) -eq $before -and (Unchanged $s $tip $mainTip $remoteMain)) "code $($r.Code): $($r.Text)"
    }
    # checked first: an -Into that git check-ref-format would refuse still gets the -GitleaksCmd refusal (no git process ran before it)
    $r = RunGl @('-Worktree', (Join-Path $tmp 'no-such-wt'), '-Into', 'bad..ref', '-Push', '-GitleaksCmd', 'C:/t/evil.exe')
    Check 'gitleakscmd_checked_before_any_process' ($r.Code -eq 2 -and $r.Text -match "-GitleaksCmd must be exactly 'gitleaks'") "code $($r.Code): $($r.Text)"

    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push', '-GitleaksCmd', 'gitleaks')
    $head = Rev $s.Root 'work'
    Check 'push_ok' ($r.Code -eq 0 -and (G $s.Bare @('rev-parse', 'work')) -eq $head -and $r.Text -match 'LEAKS none') "code $($r.Code): $($r.Text)"
    Check 'gitleaks_from_path_no_warn' (@($r.Lines | Where-Object { $_ -like 'WARN:*' }).Count -eq 0) $r.Text
    $calls = GlCalls
    $baseTip = Rev $s.Root 'work~1'
    Check 'push_scans_remote_tip_to_new_tip' ($calls.Contains("[--log-opts=-m $baseTip..$head]") -and $calls.Contains('[--no-banner]') -and $calls.Contains('[--redact]')) $calls
    Check 'push_passes_ignore_gitleaks_allow' ($calls.Contains('[--ignore-gitleaks-allow]')) $calls
    Check 'gitleaks_cwd_is_scan_temp_dir' ($calls -match 'cwd=\[[^\]]*integrate-task-gl-[0-9a-f]{32}\]') $calls

    $s = NewSetup
    Commit $s.Wt 'leak.txt' "token = FAKESECRET`n" 'add config'
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'; $remoteMain = G $s.Bare @('rev-parse', 'work')
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    Check 'leaks_block_push_exit_1' ($r.Code -eq 1 -and $r.Text -match 'LEAKS refused: gitleaks exit 1') "code $($r.Code): $($r.Text)"
    Check 'leaks_nothing_merged_pushed_branch_unchanged' (Unchanged $s $tip $mainTip $remoteMain) $r.Text

    $s = NewSetup
    Commit $s.Wt 'leak2.txt' "token = FAKESECRET # $marker`n" 'add allowed-looking token'
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'; $remoteMain = G $s.Bare @('rev-parse', 'work')
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    Check 'inline_allow_marker_still_refused' ($r.Code -eq 1 -and $r.Text -match 'allow marker is added in leak2\.txt' -and -not $r.Text.Contains('FAKESECRET')) "code $($r.Code): $($r.Text)"
    Check 'inline_allow_marker_nothing_changed' (Unchanged $s $tip $mainTip $remoteMain) $r.Text

    $s = NewSetup
    Commit $s.Wt '.gitleaksignore' "deadbeef:leak.txt:generic-api-key:1`n" 'ignore a finding'
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'; $remoteMain = G $s.Bare @('rev-parse', 'work')
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    Check 'changed_gitleaksignore_refused' ($r.Code -eq 1 -and $r.Text -match 'changes gitleaks config/baseline file\(s\): \.gitleaksignore') "code $($r.Code): $($r.Text)"
    Check 'changed_gitleaksignore_nothing_changed' (Unchanged $s $tip $mainTip $remoteMain) $r.Text

    # guard unavailable: missing next to the script, or (PowerShell Core) the real Desktop-only guard -> refused before any change
    $s = NewSetup
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'; $remoteMain = G $s.Bare @('rev-parse', 'work')
    $noGuardDir = Join-Path $tmp 'scripts-noguard'
    New-Item -ItemType Directory -Force -Path $noGuardDir | Out-Null
    Copy-Item -LiteralPath $realTarget -Destination (Join-Path $noGuardDir 'integrate-task.ps1')
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push') '' (Join-Path $noGuardDir 'integrate-task.ps1')
    Check 'guard_missing_blocks_push' ($r.Code -eq 2 -and $r.Text -match 'scan-range-guard\.ps1 is missing' -and (Unchanged $s $tip $mainTip $remoteMain)) "code $($r.Code): $($r.Text)"
    if ($PSVersionTable.PSEdition -ne 'Desktop') {
        $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push') '' $realTarget
        Check 'guard_not_loadable_blocks_push' ($r.Code -eq 2 -and $r.Text -match 'scan-range guard not loadable' -and (Unchanged $s $tip $mainTip $remoteMain)) "code $($r.Code): $($r.Text)"
    }
    # gitleaks absent from PATH (every PATH dir holding a gitleaks* file dropped for the child): refused, nothing changed
    $oldPath = $env:PATH
    try {
        $env:PATH = (@($oldPath -split [IO.Path]::PathSeparator) | Where-Object { $_ -and -not (Get-ChildItem -LiteralPath $_ -Filter 'gitleaks*' -File -ErrorAction SilentlyContinue | Select-Object -First 1) }) -join [IO.Path]::PathSeparator
        $r = Run @('-Worktree', $s.Wt, '-Into', 'work', '-Push', '-GitleaksCmd', 'gitleaks')
    }
    finally { $env:PATH = $oldPath }
    Check 'missing_gitleaks_push_refused_exit_2'($r.Code -eq 2 -and $r.Text -match 'gitleaks' -and (Unchanged $s $tip $mainTip $remoteMain)) "code $($r.Code): $($r.Text)"
    if (-not (Get-Command gitleaks -ErrorAction SilentlyContinue)) {
        $r = Run @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
        Check 'production_default_gitleaks_absent_refused' ($r.Code -eq 2 -and (Unchanged $s $tip $mainTip $remoteMain)) "code $($r.Code): $($r.Text)"
    }
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work', '-Push', '-NoSecretScan')
    $head = Rev $s.Root 'work'
    Check 'nosecretscan_warns_and_pushes' ($r.Code -eq 0 -and ($r.Lines -contains 'WARN: pushed without gitleaks (-NoSecretScan)') -and (G $s.Bare @('rev-parse', 'work')) -eq $head) "code $($r.Code): $($r.Text)"

    # a local, unpushed merge commit on <Into> whose resolution adds a secret is in the pushed range: -m makes it visible
    $s = NewSetup
    G $s.Root @('checkout', '-q', '-b', 'side') | Out-Null
    Commit $s.Root 'side.txt' "s`n" 'side'
    G $s.Root @('checkout', '-q', 'work') | Out-Null
    Commit $s.Root 'w2.txt' "w`n" 'work2'
    G $s.Root @('merge', '-q', '--no-ff', '--no-commit', 'side') | Out-Null
    Put (Join-Path $s.Root 'evil.txt') "token = FAKESECRET`n"
    G $s.Root @('add', 'evil.txt') | Out-Null
    G $s.Root @('commit', '-q', '-m', 'merge side') | Out-Null
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'; $remoteMain = G $s.Bare @('rev-parse', 'work')
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    Check 'merge_commit_secret_blocks_push' ($r.Code -eq 1 -and $r.Text -match 'LEAKS refused: gitleaks exit 1') "code $($r.Code): $($r.Text)"
    Check 'merge_commit_secret_nothing_changed' (Unchanged $s $tip $mainTip $remoteMain) $r.Text

    # trusted config = origin/main's .gitleaks.toml, never origin/<Into>'s (already published, so outside the guarded range)
    $s = NewSetup
    Commit $s.Root '.gitleaks.toml' "# work-config`n" 'work config'
    G $s.Root @('push', '-q', 'origin', 'work') | Out-Null
    $cfgClone = Join-Path (Split-Path $s.Root -Parent) 'cfg-clone'
    G (Split-Path $s.Root -Parent) @('clone', '-q', '-b', 'main', $s.Bare, $cfgClone) | Out-Null
    foreach ($kv in @(@('user.name', 'Owner'), @('user.email', 'ow@test.invalid'), @('commit.gpgsign', 'false'))) { G $cfgClone @('config', $kv[0], $kv[1]) | Out-Null }
    Commit $cfgClone '.gitleaks.toml' "# trusted-main-config`n" 'main config'
    G $cfgClone @('push', '-q', 'origin', 'main') | Out-Null
    [IO.File]::WriteAllText($glLog, '', $utf8)
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    $calls = GlCalls
    Check 'config_from_origin_main_not_into' ($r.Code -eq 0 -and $calls.Contains('trusted-main-config') -and -not $calls.Contains('work-config')) "code $($r.Code): $calls"

    $s = NewSetup
    G $s.Root @('push', '-q', 'origin', '--delete', 'main') | Out-Null
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'; $remoteMain = G $s.Bare @('rev-parse', 'work')
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    Check 'push_refused_without_origin_main' ($r.Code -eq 2 -and $r.Text -match 'origin/main' -and (Unchanged $s $tip $mainTip $remoteMain)) "code $($r.Code): $($r.Text)"

    # origin without the target branch: no published base to scan from -> refused
    $s = NewSetup
    G $s.Root @('push', '-q', 'origin', '--delete', 'work') | Out-Null
    $tip = Rev $s.Wt 'HEAD'; $mainTip = Rev $s.Root 'work'
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    Check 'push_refused_without_origin_branch' ($r.Code -eq 2 -and $r.Text -match 'origin has no work' -and (Rev $s.Wt 'HEAD') -eq $tip -and (Rev $s.Root 'work') -eq $mainTip) "code $($r.Code): $($r.Text)"

    # diverged origin: refused before any change, never forced
    $s = NewSetup
    $other = Join-Path (Split-Path $s.Root -Parent) 'other-clone'
    G (Split-Path $s.Root -Parent) @('clone', '-q', '-b', 'work', $s.Bare, $other) | Out-Null
    foreach ($kv in @(@('user.name', 'Other'), @('user.email', 'o@test.invalid'), @('commit.gpgsign', 'false'))) { G $other @('config', $kv[0], $kv[1]) | Out-Null }
    Commit $other 'remote-only.txt' "r`n" 'remote: someone else pushed'
    G $other @('push', '-q', 'origin', 'work') | Out-Null
    $remoteTip = G $s.Bare @('rev-parse', 'work')
    $tip = Rev $s.Wt 'HEAD'
    $r = RunGl @('-Worktree', $s.Wt, '-Into', 'work', '-Push')
    Check 'push_never_force_on_diverged_remote' ($r.Code -eq 1 -and (G $s.Bare @('rev-parse', 'work')) -eq $remoteTip) "code $($r.Code): $($r.Text)"
    Check 'push_failure_keeps_worktree_and_branch' ((Test-Path -LiteralPath $s.Wt) -and (BranchExists $s.Root $s.Branch) -and (Rev $s.Wt 'HEAD') -eq $tip) $r.Text

    # message at exactly the 8 KB cap is accepted
    $s = NewSetup
    $msg8k = 'feat: ' + ('z' * 8186)
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work', '-Message', $msg8k)
    Check 'message_exactly_8k_accepted' ($r.Code -eq 0 -and (G $s.Root @('log', '-1', '--format=%s', 'work')) -eq $msg8k) "code $($r.Code): $($r.Lines | Select-Object -Last 1)"

    # task branch moved between the merge and the delete (post-merge hook adds a same-tree commit): kept, exit 1
    $s = NewSetup
    $hook = Join-Path (Join-Path (Join-Path $s.Root '.git') 'hooks') 'post-merge'
    $hookText = "#!/bin/sh`nt=`$(git rev-parse 'refs/heads/$($s.Branch)^{tree}')`nc=`$(git commit-tree `"`$t`" -p 'refs/heads/$($s.Branch)' -m moved)`ngit update-ref 'refs/heads/$($s.Branch)' `"`$c`"`n"
    Put $hook $hookText
    if ($PSVersionTable.PSEdition -ne 'Desktop' -and -not $IsWindows) { & chmod '+x' $hook }
    $r = Run @('-Worktree', $s.Wt, '-Into', 'work')
    $moved = ''
    if (BranchExists $s.Root $s.Branch) { $moved = Rev $s.Root $s.Branch }
    Check 'moved_branch_not_deleted_exit_1' ($r.Code -eq 1 -and $r.Text -match 'moved to .* not deleted' -and $moved -and $moved -ne (Rev $s.Root 'work')) "code $($r.Code): $($r.Text)"
}
finally {
    if (Test-Path -LiteralPath $tmp) {
        Get-ChildItem -LiteralPath $tmp -Recurse -Force -File -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Attributes = 'Normal' } catch { } }
        Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
}
if ($script:fails -gt 0) { Write-Output "integrate-task selftest: $($script:fails) FAIL"; exit 1 }
Write-Output 'integrate-task selftest: all PASS'
exit 0
