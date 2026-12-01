#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Publishes an already-scanned local `main` tip through a pull request (SYNC3): origin/main is protected (PR + required checks, no force push).

.DESCRIPTION
  powershell -NoProfile -File scripts/publish-main-pr.ps1 -Repo <main checkout> -Sha <40 hex> [-Title <text>] [-TimeoutSec <s>] [-WhatIf]
  Called by close-task.ps1 -Push and sync-git.ps1 -Push/-Auto AFTER their gitleaks / scan-range-guard / lock / clean-tree checks; it adds none of
  those and never scans. Preconditions, re-checked here: `git rev-parse main` == -Sha, and origin/main (fetched now) is an ancestor of -Sha.
  Then: plain push (never forced) of `<sha>:refs/heads/publish/main-<sha12>`; a branch that already exists at the same sha is reused, at another
  sha it is `STOP 1` and nothing is pushed. Then, when `gh` is on PATH and `gh auth status` succeeds: reuse the open PR for that head or
  `gh pr create --base main --head publish/main-<sha12> --title <Title> --body-file <temp>` (body = fixed text + the commit list
  origin/main..sha, at most 50 lines; a file, not --body, so no newline or special character crosses a command line), then
  `gh pr merge <n> --auto --merge --match-head-commit <sha>`; prints `PR <url> auto-merge on`. When that fails with GitHub's
  `Auto merge is not allowed` (case-insensitive, stderr), it reads `gh pr view <n> --json headRefOid,mergeStateStatus` (the token bypasses
  rulesets, so GitHub would not refuse): head != sha or state not CLEAN/HAS_HOOKS prints `PR <url> merge NOT READY` + `STOP 1 ...` (exit 1,
  nothing merged; rerun after the required checks pass). Otherwise it runs ONCE `gh pr merge <n> --merge --match-head-commit <sha>` (no --auto):
  success prints `PR <url> merged` (exit 0); failure prints `PR <url> merge FAILED` + `STOP 1 gh pr merge failed: ...` (exit 1, branch stays
  pushed). Any other auto-merge error: `PR <url> auto-merge FAILED`, exit 1, no fallback. Without a usable gh it prints
  `PR NEEDED https://github.com/<owner>/<repo>/compare/main...publish/main-<sha12>` and exits 0 (the branch is pushed; a human or a session opens the PR).
  Owner/repo come from the RAW origin URL (`git config remote.origin.url`, https://github.com/o/r[.git], git@github.com:o/r[.git] or
  ssh://git@github.com/o/r[.git]) with a strict pattern; anything else is exit 2.
  Output lines: `BRANCH publish/main-<sha12> pushed|reused`, `NOTE ...`, `PR ...`, `STOP <code> <reason>`.
    exit 0   published (PR opened/reused with auto-merge on, PR merged directly, or PR NEEDED), or nothing to publish (origin/main == sha)
    exit 1   refused or failed (moved main, not a fast-forward, branch at another sha, push/gh failure, auto-merge refused, direct merge refused)
    exit 2   usage (bad -Repo/-Sha/-Title, unknown argument, origin URL not a GitHub URL, no git)
  -WhatIf: checks every precondition (it fetches refs/remotes/origin/main only) and prints `WOULD ...` lines; pushes and opens nothing.
  Safety: git and gh run with argument arrays, a timeout (process tree killed) and an allowlisted environment. GH_TOKEN / GITHUB_TOKEN reach
  gh ONLY (never git) and are scrubbed from every printed line. No Invoke-Expression, no command strings.
#>
param(
    [string]$Repo = '',
    [string]$Sha = '',
    [string]$Title = '',
    [int]$TimeoutSec = 120,
    [switch]$WhatIf,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest = @()
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
$utf8 = New-Object Text.UTF8Encoding($false)
$remote = 'origin'
$mainName = 'main'
$script:gitExe = ''
$script:repoPath = ''
# the only variables a child process gets (no GIT_* overrides, no tokens): same list as sync-git.ps1
$envAllow = @('PATH', 'PATHEXT', 'SystemRoot', 'SystemDrive', 'windir', 'ComSpec', 'USERPROFILE', 'HOMEDRIVE', 'HOMEPATH', 'APPDATA', 'LOCALAPPDATA',
    'ProgramData', 'ProgramFiles', 'ProgramFiles(x86)', 'ProgramW6432', 'CommonProgramFiles', 'TEMP', 'TMP', 'USERNAME', 'USERDOMAIN', 'COMPUTERNAME',
    'NUMBER_OF_PROCESSORS', 'PROCESSOR_ARCHITECTURE', 'OS')
$ghTokenNames = @('GH_TOKEN', 'GITHUB_TOKEN')

# ---------------------------------------------------------------- helpers
function Clean-Text([string]$s, [int]$max) {
    if ($null -eq $s) { return '' }
    $t = [regex]::Replace($s, '[\x00-\x1f\x7f\u0085  ﻿]', ' ')
    foreach ($n in $ghTokenNames) { $v = [Environment]::GetEnvironmentVariable($n); if ($v -and $v.Length -ge 6) { $t = $t.Replace($v, '[REDACTED]') } }
    $t = [regex]::Replace($t, '(?i)\b(token|secret|password|passwd|api[_-]?key)(\s*[=:]\s*)\S+', '$1$2[REDACTED]')
    $t = [regex]::Replace($t, '\b(?:sk|ghp|gho|ghs|ghu|ghr|github_pat|xox[a-z]|AKIA)[-_A-Za-z0-9]{16,}', '[REDACTED]')
    $t = ([regex]::Replace($t, '\s+', ' ')).Trim()
    if ($t.Length -gt $max) { $t = $t.Substring(0, $max).Trim() }
    return $t
}
function Stop-Pub([int]$code, [string]$reason) {
    Write-Output "STOP $code $(Clean-Text $reason 240)"
    exit $code
}
function ConvertTo-ArgQuoted([string]$a) {
    if ($a.Length -gt 0 -and $a -notmatch '[\s"]') { return $a }
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append('"')
    $bs = 0
    foreach ($c in $a.ToCharArray()) {
        if ($c -eq [char]92) { $bs++ }
        elseif ($c -eq [char]34) { [void]$sb.Append('\', $bs * 2 + 1); [void]$sb.Append('"'); $bs = 0 }
        else { if ($bs -gt 0) { [void]$sb.Append('\', $bs); $bs = 0 }; [void]$sb.Append($c) }
    }
    if ($bs -gt 0) { [void]$sb.Append('\', $bs * 2) }
    [void]$sb.Append('"')
    return $sb.ToString()
}
function Stop-ProcessTree([int]$procId) {
    try {
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = (Join-Path $env:SystemRoot 'System32\taskkill.exe')
        $psi.Arguments = "/PID $procId /T /F"
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $k = [Diagnostics.Process]::Start($psi)
        [void]$k.WaitForExit(10000)
    }
    catch { }
}
# One child process: argument array, scrubbed environment (+ the gh tokens only when -PassTokens), no stdin, hard timeout with tree kill.
# Returns Code (-1 on timeout / cannot start), Out and Err (lines, split on LF/CRLF only), TimedOut.
function Invoke-Proc([string]$exe, [string[]]$procArgs, [string]$cwd, [switch]$PassTokens) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = (@($procArgs | ForEach-Object { ConvertTo-ArgQuoted ([string]$_) }) -join ' ')
    $psi.WorkingDirectory = $cwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8
    $psi.StandardErrorEncoding = $utf8
    $psi.EnvironmentVariables.Clear()
    foreach ($n in $envAllow) { $v = [Environment]::GetEnvironmentVariable($n); if ($v) { $psi.EnvironmentVariables[$n] = $v } }
    if ($PassTokens) { foreach ($n in $ghTokenNames) { $v = [Environment]::GetEnvironmentVariable($n); if ($v) { $psi.EnvironmentVariables[$n] = $v } } }
    $psi.EnvironmentVariables['GIT_TERMINAL_PROMPT'] = '0'
    $psi.EnvironmentVariables['GH_PROMPT_DISABLED'] = '1'
    $p = $null
    try { $p = [Diagnostics.Process]::Start($psi) }
    catch { return [pscustomobject]@{ Code = -1; Out = @(); Err = @("cannot start: $($_.Exception.Message)"); TimedOut = $false } }
    try {
        $tOut = $p.StandardOutput.ReadToEndAsync()
        $tErr = $p.StandardError.ReadToEndAsync()
        try { $p.StandardInput.Close() } catch { }
        $timedOut = $false
        if (-not $p.WaitForExit($TimeoutSec * 1000)) {
            $timedOut = $true
            Stop-ProcessTree $p.Id
            try { $p.Kill() } catch { }
            [void]$p.WaitForExit(5000)
        }
        $grace = if ($timedOut) { 2000 } else { [Math]::Min($TimeoutSec, 10) * 1000 }
        $o = ''; $e = ''
        try { if ($tOut.Wait($grace)) { $o = $tOut.Result } } catch { }
        try { if ($tErr.Wait(1000)) { $e = $tErr.Result } } catch { }
        if ($o.Length -gt 4MB) { $o = $o.Substring(0, 4MB) }
        $code = -1
        if (-not $timedOut) { try { $code = $p.ExitCode } catch { $code = -1 } }
        return [pscustomobject]@{
            Code = $code
            Out = @($o -split "`r?`n" | Where-Object { $_ -ne '' })
            Err = @($e -split "`r?`n" | Where-Object { $_ -ne '' })
            TimedOut = $timedOut
        }
    }
    finally { try { $p.Dispose() } catch { } }
}
function Git([string[]]$gitArgs) {
    $base = @('-C', $script:repoPath, '-c', 'core.quotepath=off', '-c', 'protocol.ext.allow=never', '-c', 'protocol.fd.allow=never')
    return (Invoke-Proc $script:gitExe ($base + $gitArgs) $script:repoPath)
}
function First-Line($r) { return ($r.Out | Select-Object -First 1) }
function Err-Tail($r) { if ($r.TimedOut) { return 'timed out' } else { return (Clean-Text ($r.Err | Select-Object -Last 1) 120) } }

# ---------------------------------------------------------------- 1. arguments (exit 2)
if ($Rest.Count -gt 0) { Stop-Pub 2 "usage: unknown or extra argument: $(Clean-Text ($Rest -join ' ') 60)" }
if ($TimeoutSec -lt 1 -or $TimeoutSec -gt 3600) { Stop-Pub 2 'usage: -TimeoutSec must be 1..3600' }
if ($Sha -cnotmatch '\A[0-9a-f]{40}\z') { Stop-Pub 2 'usage: -Sha must be 40 lowercase hex characters' }
if ($Title -and $Title -cnotmatch '\A[\p{L}\p{N} .,_:;/()\[\]#+=-]{1,200}\z') { Stop-Pub 2 'usage: -Title may only hold letters, digits, spaces and . , _ : ; / ( ) [ ] # + = - (max 200)' }
# -Repo: drive-letter absolute (no device prefix, no stream colon), no '..' segment, an existing main checkout (.git is a directory)
if (-not $Repo -or $Repo -cnotmatch '\A[A-Za-z]:[\\/][^:*?"<>|\x00-\x1f]*\z' -or $Repo -match '(\A|[\\/])\.\.([\\/]|\z)') { Stop-Pub 2 'usage: -Repo must be a drive-letter absolute path of the main checkout' }
try { $script:repoPath = [IO.Path]::GetFullPath($Repo) } catch { Stop-Pub 2 'usage: -Repo is not a valid path' }
if ($script:repoPath.Length -gt 3) { $script:repoPath = $script:repoPath.TrimEnd('\', '/') }
if (-not (Test-Path -LiteralPath (Join-Path $script:repoPath '.git') -PathType Container)) { Stop-Pub 2 'usage: -Repo is not a main checkout (no .git directory)' }
$gc = Get-Command git -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $gc) { Stop-Pub 2 'usage: git is not on PATH' }
$script:gitExe = $gc.Source
$sha12 = $Sha.Substring(0, 12)
$branch = "publish/main-$sha12"
if (-not $Title) { $Title = "Publish main $sha12" }

# Never echo a rejected URL: it may carry userinfo (https://user:password@host/...). Print scheme + a plain host name only, else a fixed text.
function Safe-UrlHost([string]$u) {
    $m = [regex]::Match($u, '\A(?<s>[A-Za-z][A-Za-z0-9+.-]{0,15})://(?:[^/]*@)?(?<h>[^/@?#]*)', [Text.RegularExpressions.RegexOptions]::None)
    if ($m.Success -and $m.Groups['h'].Value -cmatch '\A[A-Za-z0-9.-]{1,100}\z') { return ($m.Groups['s'].Value + '://' + $m.Groups['h'].Value + '/...') }
    if ($m.Success) { return ($m.Groups['s'].Value + '://<host withheld>/...') }
    return '<URL withheld>'
}

# raw origin URL (not the insteadOf-expanded one): this is what names the GitHub repository
$ur = Git @('config', '--get-all', "remote.$remote.url")
if ($ur.Code -ne 0 -or $ur.Out.Count -ne 1) { Stop-Pub 2 "usage: the repo needs exactly one $remote URL" }
$url = [string]$ur.Out[0]
$owner = ''; $repoName = ''
$seg = '(?<o>[A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))/(?<r>[A-Za-z0-9._-]{1,100})'
foreach ($pat in @("\Ahttps://github\.com/$seg\z", "\Agit@github\.com:$seg\z", "\Assh://git@github\.com/$seg\z")) {
    $m = [regex]::Match($url, $pat, [Text.RegularExpressions.RegexOptions]::None)
    if ($m.Success) { $owner = $m.Groups['o'].Value; $repoName = $m.Groups['r'].Value; break }
}
if ($repoName.EndsWith('.git', [StringComparison]::Ordinal)) { $repoName = $repoName.Substring(0, $repoName.Length - 4) }
if (-not $owner -or -not $repoName -or $repoName -ceq '.' -or $repoName -ceq '..' -or $repoName.EndsWith('.', [StringComparison]::Ordinal)) {
    Stop-Pub 2 "usage: $remote URL is not a GitHub https/ssh URL of the form owner/repo: $(Safe-UrlHost $url)"
}
$slug = "$owner/$repoName"
$compare = "https://github.com/$slug/compare/main...$branch"

# ---------------------------------------------------------------- 2. preconditions (exit 1)
$mr = Git @('rev-parse', '--verify', '--quiet', "refs/heads/$mainName^{commit}")
$nowMain = First-Line $mr
if ($mr.Code -ne 0 -or $nowMain -cne $Sha) { Stop-Pub 1 "main is not at the scanned sha any more ($(if ($nowMain) { Clean-Text $nowMain 12 } else { 'unknown' }) vs $sha12); nothing pushed" }
$fe = Git @('fetch', '--quiet', '--no-tags', '--no-write-fetch-head', '--', $remote, "+refs/heads/${mainName}:refs/remotes/$remote/$mainName")
if ($fe.Code -ne 0) { Stop-Pub 1 "cannot fetch $remote/${mainName}: $(Err-Tail $fe)" }
$orr = Git @('rev-parse', '--verify', '--quiet', "refs/remotes/$remote/$mainName^{commit}")
$originSha = First-Line $orr
if ($orr.Code -ne 0 -or $originSha -cnotmatch '\A[0-9a-f]{40}\z') { Stop-Pub 1 "cannot resolve $remote/$mainName" }
if ((Git @('merge-base', '--is-ancestor', $originSha, $Sha)).Code -ne 0) { Stop-Pub 1 "$remote/$mainName is not an ancestor of the scanned sha (diverged); nothing pushed" }
if ($originSha -ceq $Sha) { Write-Output "NOTE nothing to publish: $remote/$mainName already equals $sha12"; exit 0 }

# the publish branch on the remote: absent -> push; same sha -> reuse; another sha -> STOP
$ls = Git @('ls-remote', '--heads', '--', $remote, "refs/heads/$branch")
if ($ls.Code -ne 0) { Stop-Pub 1 "cannot list $remote branches: $(Err-Tail $ls)" }
$remoteTip = ''
foreach ($l in $ls.Out) {
    $f = $l -split "`t"
    if ($f.Count -eq 2 -and $f[1] -ceq "refs/heads/$branch") { $remoteTip = $f[0] }
}
if ($remoteTip -and $remoteTip -cne $Sha) { Stop-Pub 1 "$remote/$branch exists at $(Clean-Text $remoteTip 12), not at $sha12; nothing pushed" }

# commit list for the PR body (subjects reduced to a safe character set, max 50 lines)
$lg = Git @('log', '--no-color', '--format=%h %s', '--max-count=51', "$originSha..$Sha")
$bodyLines = @("Publishes the scanned local main tip $Sha (commits $remote/$mainName..$sha12) through a pull request, because $remote/$mainName is protected.", 'Opened by scripts/publish-main-pr.ps1; auto-merge completes it when the required checks pass.', '', 'Commits:')
$shown = 0
foreach ($c in $lg.Out) {
    if ($shown -ge 50) { $bodyLines += '... and more'; break }
    $bodyLines += ('- ' + [regex]::Replace((Clean-Text $c 110), '[^\p{L}\p{N} ._,:;/()\[\]#+=-]', '?'))
    $shown++
}

if ($WhatIf) {
    Write-Output "WOULD push $sha12 to $remote refs/heads/$branch ($(if ($remoteTip) { 'exists at the same sha: reused' } else { 'new' }))"
    Write-Output "WOULD gh pr create --base main --head $branch --title '$Title', then gh pr merge --auto --merge (or print PR NEEDED $compare)"
    exit 0
}

# ---------------------------------------------------------------- 3. push (plain, never forced)
if ($remoteTip) { Write-Output "BRANCH $branch reused" }
else {
    $pu = Git @('push', '--', $remote, "${Sha}:refs/heads/$branch")
    if ($pu.Code -ne 0) { Stop-Pub 1 "git push of $branch failed: $(Err-Tail $pu)" }
    Write-Output "BRANCH $branch pushed"
}

# ---------------------------------------------------------------- 4. PR with auto-merge, or PR NEEDED
$ghc = Get-Command gh -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
$ghOk = $false
if ($ghc) { $au = Invoke-Proc $ghc.Source @('auth', 'status') $script:repoPath -PassTokens; $ghOk = ($au.Code -eq 0) }
if (-not $ghOk) { Write-Output "PR NEEDED $compare"; exit 0 }

function Gh([string[]]$a) { return (Invoke-Proc $ghc.Source $a $script:repoPath -PassTokens) }
function Test-PrUrl([string]$u) {
    return ($u -match ('\Ahttps://github\.com/' + [regex]::Escape($slug) + '/pull/[1-9][0-9]{0,9}\z'))
}
$prUrl = ''
$pl = Gh @('pr', 'list', '--repo', $slug, '--base', $mainName, '--head', $branch, '--state', 'open', '--json', 'number,url,headRefOid,isCrossRepository', '--limit', '5')
if ($pl.Code -ne 0) { Stop-Pub 1 "gh pr list failed: $(Err-Tail $pl)" }
$plText = ($pl.Out -join "`n").Trim()
if ($plText) {
    try { $found = @($plText | ConvertFrom-Json) } catch { Stop-Pub 1 'gh pr list returned unreadable output' }
    # Windows PowerShell 5.1 turns the text "[]" into one empty-array element: flatten and drop it, an empty list means no open PR
    $found = @($found | ForEach-Object { $_ } | Where-Object { $null -ne $_ })
    # reuse a PR only if its head is exactly the scanned sha and it comes from this repository (gh --head matches the branch NAME only,
    # so a fork PR or a branch moved after the scan must never inherit the auto-merge); anything else fails closed
    foreach ($f in $found) {
        $fu = [string]$f.url
        if (-not (Test-PrUrl $fu)) { Stop-Pub 1 'gh pr list returned an unexpected URL' }
        if (-not ($f.isCrossRepository -is [bool]) -or $f.isCrossRepository) { Stop-Pub 1 "open PR $fu comes from another repository or has an unreadable origin; nothing merged" }
        if ([string]$f.headRefOid -cne $Sha) { Stop-Pub 1 "open PR $fu has a head that is not the scanned sha $sha12; nothing merged" }
        if (-not $prUrl) { $prUrl = $fu }
    }
}
if (-not $prUrl) {
    $bodyFile = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-publish-body-' + [Guid]::NewGuid().ToString('N') + '.md')
    try {
        [IO.File]::WriteAllText($bodyFile, (($bodyLines -join "`n") + "`n"), $utf8)
        $pc = Gh @('pr', 'create', '--repo', $slug, '--base', $mainName, '--head', $branch, '--title', $Title, '--body-file', $bodyFile)
    }
    finally { try { Remove-Item -LiteralPath $bodyFile -Force -ErrorAction SilentlyContinue } catch { } }
    if ($pc.Code -ne 0) { Stop-Pub 1 "gh pr create failed (branch $branch is pushed): $(Err-Tail $pc)" }
    $prUrl = [string]($pc.Out | Select-Object -Last 1)
    if (-not (Test-PrUrl $prUrl)) { Stop-Pub 1 "gh pr create printed no PR URL (branch $branch is pushed)" }
}
$prNum = $prUrl.Substring($prUrl.LastIndexOf('/') + 1)
$pm = Gh @('pr', 'merge', $prNum, '--repo', $slug, '--auto', '--merge', '--match-head-commit', $Sha)
# a repository that disallows auto-merge: GitHub's own message -> one direct merge, still pinned to the scanned sha
if ($pm.Code -ne 0 -and -not $pm.TimedOut -and (($pm.Err -join ' ').IndexOf('Auto merge is not allowed', [StringComparison]::OrdinalIgnoreCase) -ge 0)) {
    # the gh token is a ruleset-bypass admin, so GitHub would not stop a direct merge: merge only a PR that GitHub itself reports as ready
    # (head == scanned sha, mergeStateStatus CLEAN/HAS_HOOKS); UNKNOWN, BLOCKED, BEHIND or an unreadable answer stops without merging
    $pv = Gh @('pr', 'view', $prNum, '--repo', $slug, '--json', 'headRefOid,mergeStateStatus')
    $pvState = ''; $pvHead = ''
    if ($pv.Code -eq 0) {
        try { $pvObj = (($pv.Out -join "`n") | ConvertFrom-Json); $pvState = [string]$pvObj.mergeStateStatus; $pvHead = [string]$pvObj.headRefOid } catch { $pvState = '' }
    }
    if ($pvHead -cne $Sha -or @('CLEAN', 'HAS_HOOKS') -cnotcontains $pvState) {
        Write-Output "PR $prUrl merge NOT READY"
        Stop-Pub 1 "auto-merge not allowed and the PR is not ready to merge (state '$(Clean-Text $pvState 20)'); merge it after the required checks pass (branch $branch is pushed)"
    }
    $pd = Gh @('pr', 'merge', $prNum, '--repo', $slug, '--merge', '--match-head-commit', $Sha)
    if ($pd.Code -ne 0) {
        Write-Output "PR $prUrl merge FAILED"
        Stop-Pub 1 "gh pr merge failed: $(Err-Tail $pd) (auto-merge not allowed; branch $branch is pushed)"
    }
    Write-Output "PR $prUrl merged"
    exit 0
}
if ($pm.Code -ne 0) {
    Write-Output "PR $prUrl auto-merge FAILED"
    Stop-Pub 1 "gh pr merge --auto failed: $(Err-Tail $pm)"
}
Write-Output "PR $prUrl auto-merge on"
exit 0
