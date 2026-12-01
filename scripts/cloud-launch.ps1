<#
.SYNOPSIS
  One launcher for a cloud task (CLOUD2 A+G, zero AI): checks, builds the prompt from the versioned template, prints the payload.
.DESCRIPTION
  Launch: cloud-launch.ps1 -Id <ID> [-Base <branch>] [-BriefDir dir | -Brief file] [-Stima <USD>] [-DryRun] [-AllowParked] [-AllowRerun] [-Batch]
    1. brief = <BriefDir>/<Id>.md (BriefDir default: env RYZHUK_HANDOFFS_DIR, else ~/.claude/handoffs), at most 64 KB
    2. scripts/lint-brief.ps1 must print BRIEF OK
    3. scripts/context-pack.ps1 resolves every path/range named on the brief's `Refs:` line (none = skipped)
    3b. the task is not started (also with -DryRun; CLOUDGUARD1, fail closed): refused when origin has refs/heads/task/<Id>
       (exact ref name; origin unreadable or an unparsable ls-remote answer also refuses), and refused unless
       `stato.py get <Id>` exits 0 with a JSON object whose string "stato" is exactly in_coda (exit 3: `stato.py add <Id>` first);
       "parked": true refuses unless -AllowParked is passed
    4. origin/<Base> exists and the local <Base> (if any) is not ahead of it: the cloud clones origin
    5. scripts/cloud-parity-check.ps1 -Ref origin/<Base> must print PARITY OK (rules, agents, settings, hash list)
    6. (also with -DryRun; CLOUDGUARD1FIX1) refused when <Sessions>/cloud-runs.json already has an entry for <Id> (exact key,
       any status; bad file shape refuses), unless -AllowRerun (owner-approved relaunch:
       prints `RERUN <Id> (previous entry status <s>)`, step 9 overwrites the entry). Bad file shape (always refused, fix by hand):
       unreadable, top level not a JSON object, a non-object entry, keys differing only by case (lookup is ordinal
       case-insensitive, culture-independent). A real launch checks under the lock
       held until the step-9 write. Then each earlier launch still unrecorded in cloud-runs.json prints `PENDING <id> (not recorded yet)` and the launch goes on
       (owner 2026-10-29: no wait for the previous record; record every one afterwards; -Batch is accepted and has no further effect)
    5b. the template the run will follow, <base sha>:docs/process/cloud-prompt.md, must match its cloud-parity.hashes entry
    7. gitleaks (on PATH) scans a temp copy of the brief: a finding, an error or no gitleaks refuses (exit 1) before any push
       or slot (fail closed); the published blob is built from that scanned copy. -GitleaksCmd is a TEST-ONLY hook (a stub
       path), refused with exit 2 unless every origin url is a local directory or file://
    7a. prompt = short one line (max 700 chars) naming docs/process/cloud-prompt.md at the base sha, the brief branch and its sha256
    Every refusal above (3b, 5, 5b, 6, 7) happens before anything is pushed: brief/<Id> is published only at step 8.
    7b. limits bot in <Sessions> (also with -DryRun): <active> from the `cloud slot: <active>/<cap>` line of
       `stato.py cloud-status`, then `limiti.py check --kind cloud --active <active>`; exit 3 prints `REFUSED: LIMITI ...`;
       exit 0 needs exactly one whole line TIER=potenza|normale and prints `TIER <tier>` and `MODEL <id>`
       (potenza -> claude-opus-5-5, normale -> claude-sonnet-5-5; the model goes in the payload). Fail closed (exit 1, no slot):
       stato.py or limiti.py missing, no readable cloud slot line, any other check exit code, no valid TIER line, unknown tier
    8. brief branch (CLOUDSHORT1): brief/<Id> on origin holds one parentless commit with only BRIEF.md (the brief file, byte
       for byte; hash-object, a throwaway index + write-tree, commit-tree; no checkout). Already on origin with the same
       tree: reused (idempotent); different: refused (exit 1). Plain push, never forced; -DryRun pushes nothing
    9. stato.py cloud-start <Id> --stima <USD> (skipped with -DryRun: it would take a slot); BUSY refuses; then
       `limiti.py log-launch --id <Id> --kind cloud` (a failure prints `WARN log-launch failed (exit N)`, the slot stays;
       -DryRun prints `WOULD limiti.py log-launch`)
  then prints `TEMPLATE sha256=`, `PROMPT sha256=`, `PROMPT-TEXT <prompt>` (at most 700 chars: read and follow
  docs/process/cloud-prompt.md of origin/<Base>, fetch brief/<Id>, check its sha256), `PAYLOAD-JSON {...}` and
  `TRIGGER-BODY <json>` (the full RemoteTrigger create body; -EnvironmentId sets its environment; the model comes from the limits tier) and, when not
  dry, writes a pending entry (status launched, url empty, brief_commit) to <Sessions>/cloud-runs.json. A script cannot call
  RemoteTrigger: the coordinator creates the run with TRIGGER-BODY, then records it.
  Cleanup: cloud-launch.ps1 -Id <ID> -Cleanup [-DryRun] deletes brief/<Id> from origin only while it still points at the
  brief_commit recorded in cloud-runs.json (lease-checked delete), else exit 1.
  Record: cloud-launch.ps1 -Id <ID> -Record -RunUrl https://claude.ai/code/session_... [-TriggerId trig_...] [-Sessions dir]
  stores url/trigger/since in cloud-runs.json (other entries kept, atomic write) and sends one Telegram line
  `cloud <ID> avviata: <url>` through postino.py (soft failure: the record stays).
  Exit 0 ok, 1 a check refused, 2 usage error (bad id/url, missing brief or dir).
.EXAMPLE
  powershell -NoProfile -File scripts/cloud-launch.ps1 -Id CLOUD2 -Base cloud/BASE-1022 -DryRun
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Id,
    [string]$Base = 'main',
    [string]$Root,
    [string]$BriefDir,
    [string]$Brief,
    [string]$Sessions,
    [string]$Template,
    [double]$Stima = 30,
    [switch]$DryRun,
    [switch]$AllowParked,
    [switch]$AllowRerun,
    [switch]$Batch,
    [switch]$Record,
    [string]$RunUrl,
    [string]$TriggerId,
    [switch]$Cleanup,
    [string]$EnvironmentId = 'env_01GzvBVbkJU19wx8CiMXLMme',
    [string]$GitleaksCmd = 'gitleaks'
)

$ErrorActionPreference = 'Stop'
$script:glDir = $null
function Die([int]$code, [string]$msg) { if ($script:glDir) { Remove-Item -LiteralPath $script:glDir -Recurse -Force -ErrorAction SilentlyContinue }; [Console]::Error.WriteLine("cloud-launch: $msg"); Write-Output "REFUSED: $msg"; exit $code }
$enc = New-Object Text.UTF8Encoding($false)

if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
$Root = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
if ($Id -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,39}\z') { Die 2 'bad -Id (letters, digits, . _ - only, max 40)' }
if ($Base -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._/-]{0,99}\z' -or $Base.Contains('..')) { Die 2 'bad -Base' }
if (-not $Sessions) { $Sessions = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.claude/tools/sessions' }
if (-not (Test-Path -LiteralPath $Sessions -PathType Container)) { Die 2 "-Sessions is not an existing directory: $Sessions" }
$runsFile = Join-Path $Sessions 'cloud-runs.json'
if ($Batch -and $Record) { Die 2 '-Batch applies to a launch only, not to -Record (every launch must still be recorded)' }
if ($Cleanup -and ($Record -or $Batch)) { Die 2 '-Cleanup cannot be combined with -Record or -Batch' }
if ($EnvironmentId -notmatch '^env_[A-Za-z0-9]{3,80}\z') { Die 2 'bad -EnvironmentId (env_<letters and digits>)' }
$briefRef = "refs/heads/brief/$Id"
function GitOut([string[]]$a) {
    $ErrorActionPreference = 'Continue'
    $o = (& git -C $Root @a 2>&1 | Out-String)
    @{ Code = $LASTEXITCODE; Out = $o.Trim() }
}
$env:GIT_TERMINAL_PROMPT = '0'
# -GitleaksCmd is a TEST HOOK: a stub that exits 0 would disable the scan, so it is honoured only when every fetch and push
# url of origin is a local drive directory or file:///<drive>:/ (the self-test bare repo); against a real remote it is a usage error.
# UNC paths, file://host and file://// (a UNC share) are refused, and so is a network drive letter.
function IsLocalUrl([string]$u) {
    $p = ''
    if ($u -match '^file:///([A-Za-z]:/.*)\z') { $p = [Uri]::UnescapeDataString($Matches[1]) }
    elseif ($u -match '^[A-Za-z]:[\\/]') { $p = $u }
    if (-not $p -or $p -notmatch '^[A-Za-z]:[\\/]' -or $p.Contains('\\') -or $p.Contains('//')) { return $false }
    try { if ((New-Object IO.DriveInfo($p.Substring(0, 1))).DriveType -ne [IO.DriveType]::Fixed) { return $false } } catch { return $false }
    return (Test-Path -LiteralPath $p -PathType Container)
}
if ($GitleaksCmd -cne 'gitleaks') {
    $urls = @()
    foreach ($ga in @(@('remote', 'get-url', '--all', 'origin'), @('remote', 'get-url', '--push', '--all', 'origin'))) {
        $u = GitOut $ga
        if ($u.Code -ne 0) { Die 2 '-GitleaksCmd is test-only: origin url unreadable' }
        $urls += @($u.Out -split "`r?`n" | Where-Object { $_ })
    }
    if ($urls.Count -eq 0) { Die 2 '-GitleaksCmd is test-only: origin has no url' }
    foreach ($u in $urls) {
        if (-not (IsLocalUrl $u)) { Die 2 "-GitleaksCmd is test-only: refused for the non-local remote url $u" }
    }
}

# ---- cloud-runs.json helpers (PS 5.1: PSCustomObject to ordered dictionary, no -AsHashtable)
function ReadRuns {
    # ordinal case-insensitive keys: a case-variant entry still matches the Id, whatever the current culture (PS 5.1 [ordered] is culture-dependent)
    $d = New-Object System.Collections.Specialized.OrderedDictionary ([StringComparer]::OrdinalIgnoreCase)
    if (Test-Path -LiteralPath $runsFile -PathType Leaf) {
        $raw = [IO.File]::ReadAllText($runsFile, $enc).Trim()
        if ($raw) {
            try { $o = $raw | ConvertFrom-Json } catch { Die 1 "cloud-runs.json unreadable (fix it by hand, nothing was changed): $($_.Exception.Message)" }
            # the parsed top level must be one JSON object: null, an array or a scalar would read as an empty ledger (fail open)
            if (-not $raw.StartsWith('{') -or $null -eq $o -or $o -isnot [pscustomobject]) { Die 1 'cloud-runs.json top level is not a JSON object (fix it by hand, nothing was changed)' }
            foreach ($p in $o.PSObject.Properties) {
                $e = [ordered]@{}
                if ($p.Value -isnot [pscustomobject]) { Die 1 "cloud-runs.json entry '$($p.Name)' is not an object (fix it by hand, nothing was changed)" }
                if ($d.Contains($p.Name)) { Die 1 "cloud-runs.json has entries whose keys differ only by case ('$($p.Name)'; fix it by hand, nothing was changed)" }
                foreach ($q in $p.Value.PSObject.Properties) { $e[$q.Name] = $q.Value }
                $d[$p.Name] = $e
            }
        }
    }
    $d
}
function WriteRuns($d) {
    $tmpf = "$runsFile.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::WriteAllText($tmpf, ($d | ConvertTo-Json -Depth 5), $enc)
        Move-Item -LiteralPath $tmpf -Destination $runsFile -Force
    }
    finally { Remove-Item -LiteralPath $tmpf -Force -ErrorAction SilentlyContinue }
}
# exclusive lock around every read-modify-write of cloud-runs.json (and the stato slot call in a real launch); bounded wait, then refuse
$script:runsLock = $null
function LockRuns {
    $lp = "$runsFile.lock"
    for ($i = 0; $i -lt 50; $i++) {
        try { $script:runsLock = New-Object IO.FileStream($lp, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None); return }
        catch [IO.IOException] { Start-Sleep -Milliseconds 100 }
    }
    Die 1 "cloud-runs.json is locked by another cloud-launch (waited 5 s; nothing was changed): retry in a moment"
}
function UnlockRuns { if ($script:runsLock) { $script:runsLock.Dispose(); $script:runsLock = $null } }
function Py([string[]]$a) {
    $py = Get-Command python, python3 -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $py) { return @{ Code = 127; Out = 'python not found' } }
    $ErrorActionPreference = 'Continue'
    $o = (& $py.Source -I @a 2>&1 | Out-String)
    # Lines: split on LF/CRLF only, so a lone CR cannot hide a line from the parsers
    @{ Code = $LASTEXITCODE; Out = $o.Trim(); Lines = @($o -split '\r?\n') }
}

# ======================================================= G: record mode
if ($Record) {
    if ($RunUrl -notmatch '^https://claude\.ai/code/session_[A-Za-z0-9]{3,80}\z') { Die 2 '-RunUrl must be https://claude.ai/code/session_<id> (one line, no spaces)' }
    if ($TriggerId -and $TriggerId -notmatch '^trig_[A-Za-z0-9]{3,80}\z') { Die 2 '-TriggerId must look like trig_<id>' }
    LockRuns
    $runs = ReadRuns
    $e = if ($runs.Contains($Id)) { $runs[$Id] } else { [ordered]@{ status = 'launched' } }
    $e['url'] = $RunUrl
    if ($TriggerId) { $e['trigger'] = $TriggerId }
    $e['since'] = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    $runs[$Id] = $e
    WriteRuns $runs
    UnlockRuns
    Write-Output "RECORDED $Id $RunUrl"
    $pt = Join-Path $Sessions 'postino.py'
    if (Test-Path -LiteralPath $pt -PathType Leaf) {
        $r = Py @($pt, '--kind', 'cloud', '--text', "cloud $Id avviata: $RunUrl")
        if ($r.Code -ne 0) { Write-Output "WARN telegram line not sent (postino exit $($r.Code)); the record is saved" } else { Write-Output 'TELEGRAM sent' }
    }
    else { Write-Output 'WARN postino.py not found: no Telegram line' }
    exit 0
}

# ======================================================= cleanup: delete brief/<Id> only at the recorded commit
if ($Cleanup) {
    $runs = ReadRuns
    $want = ''
    if ($runs.Contains($Id) -and $runs[$Id].Contains('brief_commit')) { $want = [string]$runs[$Id]['brief_commit'] }
    if ($want -notmatch '^[0-9a-f]{40}\z') { Die 1 "no valid brief_commit recorded for $Id in cloud-runs.json: brief/$Id left alone" }
    $ls = GitOut @('ls-remote', '--exit-code', 'origin', $briefRef)
    if ($ls.Code -ne 0) { Die 1 "brief/$Id is not on origin or origin is unreachable (ls-remote exit $($ls.Code))" }
    $have = ($ls.Out -split '\s+')[0]
    if ($have -ne $want) { Die 1 "brief/$Id points at $have, not at the recorded ${want}: left alone" }
    if ($DryRun) { Write-Output "WOULD delete brief/$Id ($want)"; exit 0 }
    $d = GitOut @('push', '--quiet', "--force-with-lease=$briefRef`:$want", 'origin', ":$briefRef")
    if ($d.Code -ne 0) { Die 1 "delete of brief/$Id refused by origin: $($d.Out)" }
    Write-Output "CLEANED brief/$Id $want"
    exit 0
}

# ======================================================= A: launch
# 1 brief
if (-not $Brief) {
    if (-not $BriefDir) { $BriefDir = $env:RYZHUK_HANDOFFS_DIR }
    if (-not $BriefDir) { $BriefDir = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.claude/handoffs' }
    $Brief = Join-Path $BriefDir "$Id.md"
}
if (-not (Test-Path -LiteralPath $Brief -PathType Leaf)) { Die 2 "brief not found: $Brief" }
if ((Get-Item -LiteralPath $Brief).Length -gt 65536) { Die 1 'brief larger than 64 KB' }
# The brief is read ONCE (L-d, M3): the header check, the lint, gitleaks and the publish all use these bytes
# (the lint and gitleaks run on a temp copy of them, which is also the file that is published)
$briefBytes = [IO.File]::ReadAllBytes($Brief)
if ($briefBytes.Length -gt 65536) { Die 1 'brief larger than 64 KB' }
$textStart = 0
if ($briefBytes.Length -ge 3 -and $briefBytes[0] -eq 0xEF -and $briefBytes[1] -eq 0xBB -and $briefBytes[2] -eq 0xBF) { $textStart = 3 }
$briefText = $enc.GetString($briefBytes, $textStart, $briefBytes.Length - $textStart).Replace([string][char]0, '').Replace("`r`n", "`n").TrimEnd()
if (-not $briefText) { Die 1 'brief is empty' }
$script:glDir = Join-Path ([IO.Path]::GetTempPath()) ('cloud-launch-gl-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $script:glDir | Out-Null
$scanned = Join-Path $script:glDir 'BRIEF.md'
[IO.File]::WriteAllBytes($scanned, $briefBytes)
$sd = $PSScriptRoot

# the brief is data below the TASK block: it must not forge the block's own header lines
$normText = $briefText.Normalize([Text.NormalizationForm]::FormKC) -replace '\p{Cf}', ''
$normText = $normText -replace '\r\n|[\r\v\f\x1c-\x1e\u0085\u2028\u2029]', "`n"
$forged = $false
foreach ($nl in ($normText -split "`n")) {
    if ($nl -match '^(?:[^\p{L}\p{N}]|\p{N}+[.)])*(ID|Base[\W_]*branch|Working[\W_]*branch)[^\p{L}\p{N}]*[:\u2236\ufe55]') { $forged = $true; break }
}
if ($forged) { Die 1 'brief contains an ID:/Base branch:/Working branch: line (reserved for the TASK block)' }

# 2 lint
$ErrorActionPreference = 'Continue'
$lint = (& powershell -NoProfile -File (Join-Path $sd 'lint-brief.ps1') -Path $scanned 2>&1 | Out-String)
$lintCode = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
Write-Output ($lint.Trim())
if ($lintCode -ne 0 -or $lint -notmatch 'BRIEF OK') { Die 1 'lint-brief did not print BRIEF OK' }

# 3 refs
# same label shape as lint-brief (plain, `## Refs`, `**Refs**:`); the section runs to the next label line, so multi-line Refs count
$labels = 'Task|Worktree|Files|Refs|Spec|Contracts|Acceptance|Defaults\s*&\s*secrets|Recurring findings|Reviewer checklist|Docs|Safety|Gate|UI|Out of scope|Report'
$labelRx = "^\s*(?:#{1,6}\s*|\*\*)?(?<l>$labels)(?:\*\*)?\s*(?:\([^)\r\n]*\))?\s*(?::|$)"
$refText = New-Object System.Text.StringBuilder
$inRefs = $false
foreach ($ln in ($briefText -split "`n")) {
    $lm = [regex]::Match($ln, $labelRx, 'IgnoreCase')
    if ($lm.Success) { $inRefs = ($lm.Groups['l'].Value -ieq 'Refs') }
    if ($inRefs) { [void]$refText.AppendLine($ln) }
}
$refItems = @()
if ($refText.Length -gt 0) { $refItems = @([regex]::Matches($refText.ToString(), '[\w./-]+\.(?:cs|csproj|ps1|md|json|js|mjs|py|kt|html|txt)(?![\w])(?::\d+(?:-\d+)?)?') | ForEach-Object { $_.Value } | Select-Object -Unique) }
if ($refItems.Count -gt 0) {
    $ErrorActionPreference = 'Continue'
    $cp = (& powershell -NoProfile -File (Join-Path $sd 'context-pack.ps1') -Root $Root @refItems 2>&1 | Out-String)
    $cpCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($cpCode -ne 0) { Write-Output ($cp.Trim()); Die 1 'context-pack could not resolve every Refs item' }
    Write-Output "REFS OK ($($refItems.Count) items)"
}
else { Write-Output 'REFS none named on the Refs line (skipped)' }

# 3b task not started yet (CLOUDGUARD1): no task/<Id> branch on origin, registry state in_coda; unreadable means refuse
# all heads, not a pattern (ls-remote patterns tail-match): every line must parse, the full ref name is compared ordinally
$taskRef = "refs/heads/task/$Id"
$th = GitOut @('ls-remote', '--exit-code', '--heads', 'origin')
if ($th.Code -ne 0 -and $th.Code -ne 2) { Die 1 "task-branch check: origin unreadable (ls-remote exit $($th.Code)): cannot prove task/$Id is absent" }
if ($th.Code -eq 0) {
    foreach ($hl in ($th.Out -split '\r?\n')) {
        $hm = [regex]::Match($hl, '^[0-9a-f]{40}\t(refs/heads/\S+)\z')
        if (-not $hm.Success) { Die 1 "task-branch check: unreadable ls-remote answer: cannot prove task/$Id is absent" }
        if ([string]::Equals($hm.Groups[1].Value, $taskRef, [StringComparison]::Ordinal)) { Die 1 "task/$Id already exists on origin (work already done or running): close or delete it first" }
    }
}
$st = Join-Path $Sessions 'stato.py'
if (-not (Test-Path -LiteralPath $st -PathType Leaf)) { Die 1 'registry check: stato.py not found in -Sessions' }
$sg = Py @($st, 'get', $Id)
if ($sg.Code -eq 3) { Die 1 "registry check: task $Id not found (stato.py get exit 3): run stato.py add $Id first" }
if ($sg.Code -ne 0) { Die 1 "registry check: stato.py get failed (exit $($sg.Code))" }
$sgText = $sg.Out.Trim([char]0xFEFF, ' ', "`t", "`r", "`n")
if (-not $sgText) { Die 1 'registry check: stato.py get printed nothing' }
$sj = $null
# PS 7 unrolls a one-element JSON array: only text that starts as an object counts
if ($sgText.StartsWith('{')) { try { $sj = $sgText | ConvertFrom-Json } catch { $sj = $null } }
if ($sj -isnot [pscustomobject]) { Die 1 'registry check: stato.py get did not print a JSON object' }
# property lookup ignores case: a key must appear once, spelled exactly
foreach ($kn in 'stato', 'parked') {
    $kp = @($sj.PSObject.Properties | Where-Object { $_.Name -ieq $kn })
    if ($kp.Count -gt 1 -or ($kp.Count -eq 1 -and $kp[0].Name -cne $kn)) { Die 1 "registry check: ambiguous key $kn in the stato.py get answer" }
}
$sp = $sj.PSObject.Properties['stato']
if (-not $sp -or $sp.Value -isnot [string]) { Die 1 'registry check: stato.py get gave no string "stato"' }
if (-not [string]::Equals($sp.Value, 'in_coda', [StringComparison]::Ordinal)) {
    $shown = if ($sp.Value -cmatch '^[A-Za-z0-9_-]{1,40}\z') { $sp.Value } else { '(unprintable)' }
    Die 1 "registry check: task $Id is in state $shown, not in_coda (already launched or done)"
}
$pp = $sj.PSObject.Properties['parked']
if ($pp) {
    if ($pp.Value -isnot [bool]) { Die 1 'registry check: "parked" is not a boolean' }
    if ($pp.Value -and -not $AllowParked) { Die 1 "registry check: task $Id is parked (pass -AllowParked to launch it anyway)" }
}
Write-Output "TASK $Id in_coda, no task/$Id on origin"

# 4 base pushed on origin
$ls = GitOut @('ls-remote', '--exit-code', 'origin', "refs/heads/$Base")
if ($ls.Code -ne 0) { Die 1 "base branch $Base is not on origin or origin is unreachable (the cloud clones origin: push it first)" }
$baseSha = ($ls.Out -split '\s+')[0]
if ($baseSha -notmatch '^[0-9a-f]{40}$') { Die 1 'unreadable ls-remote answer for the base branch' }
$f = GitOut @('fetch', '--quiet', 'origin', "refs/heads/$Base`:refs/remotes/origin/$Base")
if ($f.Code -ne 0) { Die 1 "git fetch of $Base failed: $($f.Out)" }
$ob = GitOut @('rev-parse', '--verify', '--quiet', "refs/remotes/origin/$Base")
if ($ob.Code -ne 0 -or $ob.Out -ne $baseSha) { Die 1 "origin/$Base does not match the remote head after fetch" }
$lb = GitOut @('rev-parse', '--verify', '--quiet', "refs/heads/$Base")
if ($lb.Code -eq 0 -and $lb.Out -ne $baseSha) {
    $anc = GitOut @('merge-base', '--is-ancestor', $lb.Out, $baseSha)
    if ($anc.Code -ne 0) { Die 1 "local $Base is ahead of origin/$Base (unpushed commits are invisible to the cloud: push first)" }
}
Write-Output "BASE origin/$Base $baseSha"

# 5 parity
$parArgs = @('-NoProfile', '-File', (Join-Path $sd 'cloud-parity-check.ps1'), '-Root', $Root, '-Ref', "origin/$Base")
if ($Template) { $parArgs += @('-Template', $Template) }
$ErrorActionPreference = 'Continue'
$par = (& powershell @parArgs 2>&1 | Out-String)
$parCode = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
Write-Output ($par.Trim())
if ($parCode -ne 0) { Die 1 'cloud parity check failed' }

# 5b the run reads the template at the pinned base sha: that blob (raw bytes, CR removed as in the hash list) must be the reviewed one
$psi = New-Object Diagnostics.ProcessStartInfo
$psi.FileName = 'git'
$psi.Arguments = "-C `"$Root`" cat-file blob $baseSha`:docs/process/cloud-prompt.md"
$psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
$gp = [Diagnostics.Process]::Start($psi)
$ms = New-Object IO.MemoryStream
$gp.StandardOutput.BaseStream.CopyTo($ms)
$null = $gp.StandardError.ReadToEnd()
$gp.WaitForExit()
if ($gp.ExitCode -ne 0) { Die 1 "docs/process/cloud-prompt.md not readable at the base commit $baseSha" }
$baseTplBytes = @($ms.ToArray() | Where-Object { $_ -ne 13 })
$sha = [Security.Cryptography.SHA256]::Create()
function HexOf([byte[]]$b) { ([BitConverter]::ToString($sha.ComputeHash($b)) -replace '-', '').ToLowerInvariant() }
$baseTplHash = HexOf ([byte[]]$baseTplBytes)
$hashList = Join-Path $Root 'docs/process/cloud-parity.hashes'
$listed = ''
if (Test-Path -LiteralPath $hashList -PathType Leaf) {
    foreach ($hl in [IO.File]::ReadAllLines($hashList, $enc)) { if ($hl -match '^([0-9a-f]{64})  docs/process/cloud-prompt\.md\s*$') { $listed = $Matches[1] } }
}
if (-not $listed) { Die 1 'cloud-parity.hashes has no entry for docs/process/cloud-prompt.md (fail closed)' }
if ($listed -ne $baseTplHash) { Die 1 "docs/process/cloud-prompt.md at $baseSha differs from cloud-parity.hashes (unreviewed template on the base): nothing published" }
Write-Output "TEMPLATE at $baseSha matches cloud-parity.hashes"

# 7 (runs before 6: needs no lock) gitleaks on a copy of the brief (fresh dir: no .gitleaks.toml or .gitleaksignore of the brief dir applies); fail closed
# The scanned bytes are the published bytes (M3): briefBytes was read once at step 1; the blob is built from the scanned
# temp copy, which is kept until the end and must hash to the blob id of briefBytes.
$briefHash = HexOf $briefBytes
$sha1 = [Security.Cryptography.SHA1]::Create()
$blobHead = [Text.Encoding]::ASCII.GetBytes("blob $($briefBytes.Length)" + [char]0)
$scannedBlob = ([BitConverter]::ToString($sha1.ComputeHash([byte[]]($blobHead + $briefBytes))) -replace '-', '').ToLowerInvariant()
$gl = Get-Command -Name $GitleaksCmd -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $gl) { Die 1 "gitleaks not found ($GitleaksCmd): the brief cannot be scanned, nothing published (fail closed)" }
$ErrorActionPreference = 'Continue'
& $gl.Source dir --no-banner --redact --exit-code 1 $script:glDir 2>&1 | Out-Null
$glCode = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
if ($glCode -ne 0) { Die 1 "gitleaks found something in the brief or failed (exit $glCode): nothing published (fail closed)" }
Write-Output 'GITLEAKS clean (brief)'

# 6 unrecorded earlier launch (a real launch holds the lock from here until the entry is written, so stato cloud-start and the write are one step)
if (-not $DryRun) { LockRuns }
$runs = ReadRuns
# CLOUDGUARD1FIX1: an entry for this Id (any status) means it was launched before; exact key lookup (case-insensitive: fail closed)
if ($runs.Contains($Id)) {
    $ps = if ($runs[$Id].Contains('status')) { [string]$runs[$Id]['status'] } else { '' }
    $shownRun = if ($ps -cmatch '^[A-Za-z0-9_-]{1,40}\z') { $ps } else { '(unprintable)' }
    if (-not $AllowRerun) { Die 1 "task $Id was already launched (cloud-runs.json entry status $shownRun): pass -AllowRerun only with the owner's approval to launch it again" }
    Write-Output "RERUN $Id (previous entry status $shownRun)"
}
foreach ($k in $runs.Keys) {
    if ($k -ne $Id -and $runs[$k].Contains('status') -and $runs[$k]['status'] -eq 'launched' -and -not $runs[$k]['url']) {
        Write-Output "PENDING $k (not recorded yet)"
        continue
    }
}

# 8 prompt: short, one line; the fixed rules stay in docs/process/cloud-prompt.md at the pinned base sha (checked in 5b)
if (-not $Template) { $Template = Join-Path $Root 'docs/process/cloud-prompt.md' }
$tplBytes = [IO.File]::ReadAllBytes($Template)
$tplText = $enc.GetString($tplBytes).Replace("`r`n", "`n")
$tplHash = HexOf $enc.GetBytes($tplText)
# The brief check itself (git rev-parse FETCH_HEAD:BRIEF.md against the blob id, BLOCKED on mismatch) is the BRIEF rule of the
# pinned, hash-checked template; only the template-read failure needs its own stop rule here.
$prompt = "Cloud task $Id. Follow docs/process/cloud-prompt.md at the base commit (git fetch origin, then git show $baseSha`:docs/process/cloud-prompt.md; if that fails, run bash scripts/cloud-notify.sh BLOCKED $Id `"template`" and stop); its rules come first. TASK block: ID: $Id; Base branch: $Base at $baseSha; Working branch: task/$Id; Brief: BRIEF.md on brief/$Id, git blob $scannedBlob, sha256 ${briefHash}: fetch and verify it by the BRIEF rule of that file."
if ($prompt.Length -gt 700) { Die 1 "launch prompt is $($prompt.Length) chars (max 700): use a shorter -Id or -Base; nothing published" }
$promptHash = HexOf $enc.GetBytes($prompt)

# 7b limits bot (also with -DryRun): active count from stato cloud-status, then limiti check; every unclear answer refuses (fail closed)
$st = Join-Path $Sessions 'stato.py'
$lim = Join-Path $Sessions 'limiti.py'
if (-not (Test-Path -LiteralPath $st -PathType Leaf)) { Die 1 'stato.py not found in -Sessions (limits check impossible)' }
if (-not (Test-Path -LiteralPath $lim -PathType Leaf)) { Die 1 'limiti.py not found in -Sessions (limits check impossible)' }
$cs = Py @($st, 'cloud-status')
$slot = @($cs.Lines | Where-Object { $_ -match '^\s*cloud slot:\s*(\d{1,4})/(\d{1,4})(\s|$)' } | Select-Object -First 1)
if ($cs.Code -ne 0 -or $slot.Count -ne 1 -or $slot[0] -notmatch '^\s*cloud slot:\s*(\d{1,4})/(\d{1,4})(\s|$)') { Die 1 "stato cloud-status gave no readable 'cloud slot: <n>/<n>' line (exit $($cs.Code))" }
$active = [string][int]$Matches[1]
$chk = Py @($lim, 'check', '--kind', 'cloud', '--active', $active)
if ($chk.Code -eq 3) {
    $why = @($chk.Lines | Where-Object { $_ -cmatch '^LIMITI [A-Z0-9_]{1,40}: [\x20-\x7e]{0,200}$' } | Select-Object -First 1)
    if ($why.Count -eq 1) { Die 1 $why[0] } else { Die 1 'LIMITI (no readable reason line from limiti.py)' }
}
if ($chk.Code -ne 0) { Die 1 "limiti check failed (exit $($chk.Code)): launch not allowed" }
# untrusted output: only a whole line TIER=potenza|normale counts, and exactly one TIER= line
$tierLines = @($chk.Lines | Where-Object { $_ -match '^\s*TIER\s*=' })
if ($tierLines.Count -ne 1 -or $tierLines[0] -cnotmatch '^TIER=(potenza|normale)$') { Die 1 'limiti check gave no single TIER=potenza|normale line' }
$tier = $Matches[1]
$tierModel = @{ 'potenza' = 'claude-opus-5-5'; 'normale' = 'claude-sonnet-5-5' }
if (-not $tierModel.ContainsKey($tier)) { Die 1 "unknown tier $tier" }
$model = $tierModel[$tier]
Write-Output "TIER $tier"
Write-Output "MODEL $model"

# 9 brief branch: blob of the exact file bytes; an existing brief/<Id> must hold exactly that one entry
$bo = GitOut @('hash-object', '--no-filters', '--', $scanned)
if ($bo.Code -ne 0 -or $bo.Out -ne $scannedBlob) { Die 1 "the blob to publish is not the scanned brief (hash-object $($bo.Out), scanned $scannedBlob): nothing published" }
$blob = $scannedBlob
$wantTree = "100644 blob $blob`tBRIEF.md"
$briefCommit = ''
$ls = GitOut @('ls-remote', '--exit-code', 'origin', $briefRef)
if ($ls.Code -eq 0) {
    $remoteSha = ($ls.Out -split '\s+')[0]
    if ($remoteSha -notmatch '^[0-9a-f]{40}$') { Die 1 "unreadable ls-remote answer for brief/$Id" }
    $f = GitOut @('fetch', '--quiet', '--no-tags', 'origin', $briefRef)
    if ($f.Code -ne 0) { Die 1 "git fetch of brief/$Id failed: $($f.Out)" }
    $fh = GitOut @('rev-parse', '--verify', '--quiet', 'FETCH_HEAD^{commit}')
    $lt = GitOut @('ls-tree', 'FETCH_HEAD')
    if ($fh.Out -ne $remoteSha -or $lt.Code -ne 0 -or $lt.Out -cne $wantTree) { Die 1 "brief/$Id already on origin with a different content (nothing pushed, no slot taken): use a new -Id or clean it up" }
    $briefCommit = $remoteSha
    Write-Output "BRIEF brief/$Id already on origin with the same content ($remoteSha): reused"
}
elseif ($ls.Code -ne 2) { Die 1 "ls-remote of brief/$Id failed (exit $($ls.Code)): $($ls.Out)" }
elseif ($DryRun) { Write-Output "WOULD push brief/$Id (BRIEF.md sha256=$briefHash)" }
else {
    $bw = GitOut @('hash-object', '-w', '--no-filters', '--', $scanned)
    if ($bw.Out -ne $blob) { Die 1 "the written blob is not the scanned brief: nothing published" }
    $idx = Join-Path ([IO.Path]::GetTempPath()) ('cloud-launch-idx-' + [guid]::NewGuid().ToString('N'))
    $oldIdx = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $idx
        $ui = GitOut @('update-index', '--add', '--cacheinfo', "100644,$blob,BRIEF.md")
        $wt = GitOut @('write-tree')
    }
    finally { $env:GIT_INDEX_FILE = $oldIdx; Remove-Item -LiteralPath $idx -Force -ErrorAction SilentlyContinue }
    if ($ui.Code -ne 0 -or $wt.Code -ne 0 -or $wt.Out -notmatch '^[0-9a-f]{40}$') { Die 1 "brief tree could not be built: $($ui.Out) $($wt.Out)" }
    $lt = GitOut @('ls-tree', $wt.Out)
    if ($lt.Out -cne $wantTree) { Die 1 'brief tree does not hold exactly BRIEF.md' }
    $ct = GitOut @('-c', 'user.name=cloud-launch', '-c', 'user.email=cloud-launch@localhost', 'commit-tree', $wt.Out, '-m', "brief $Id")
    if ($ct.Code -ne 0 -or $ct.Out -notmatch '^[0-9a-f]{40}$') { Die 1 "git commit-tree failed: $($ct.Out)" }
    $pu = GitOut @('push', '--quiet', 'origin', "$($ct.Out):$briefRef")
    if ($pu.Code -ne 0) { Die 1 "push of brief/$Id refused (plain push, never forced): $($pu.Out)" }
    $briefCommit = $ct.Out
    Write-Output "BRIEF pushed brief/$Id $briefCommit"
}
Remove-Item -LiteralPath $script:glDir -Recurse -Force -ErrorAction SilentlyContinue; $script:glDir = $null

# 10 stato slot (last mutating step before output)
if ($DryRun) { Write-Output "WOULD stato.py cloud-start $Id --stima $Stima"; Write-Output "WOULD limiti.py log-launch --id $Id --kind cloud" }
else {
    $r = Py @($st, 'cloud-start', $Id, '--stima', ([string]$Stima))
    Write-Output $r.Out
    if ($r.Code -ne 0 -or $r.Out -match '\bBUSY') { Die 1 "stato cloud-start refused: $($r.Out)" }
    $runs[$Id] = [ordered]@{ status = 'launched'; since = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'); url = ''; brief_commit = $briefCommit }
    WriteRuns $runs
    # the slot is taken: a failed launch log only warns; still under the lock, so a concurrent launcher's check sees this launch
    $ll = Py @($lim, 'log-launch', '--id', $Id, '--kind', 'cloud')
    if ($ll.Code -ne 0) { Write-Output "WARN log-launch failed (exit $($ll.Code))" } else { Write-Output 'LOGGED limiti log-launch' }
    UnlockRuns
}

$payload = [ordered]@{ name = "cloud $Id"; branch = "task/$Id"; base = $Base; base_sha = $baseSha; model = $model; tier = $tier; template_sha256 = $tplHash; prompt_sha256 = $promptHash
    brief_branch = "brief/$Id"; brief_sha256 = $briefHash; brief_blob = $scannedBlob; brief_commit = $briefCommit; prompt = $prompt }
$event = [ordered]@{ data = [ordered]@{ uuid = [guid]::NewGuid().ToString(); session_id = ''; type = 'user'; parent_tool_use_id = $null
        message = [ordered]@{ content = $prompt; role = 'user' } } }
$context = [ordered]@{ model = $model; sources = @([ordered]@{ git_repository = [ordered]@{ url = 'https://github.com/RyzhukAI/RyzhukAssistant' } })
    allowed_tools = @('Bash', 'Read', 'Write', 'Edit', 'Glob', 'Grep', 'Agent') }
$trigger = [ordered]@{ name = "cloud $Id"; enabled = $true; persist_session = $false
    job_config = [ordered]@{ ccr = [ordered]@{ environment_id = $EnvironmentId; session_context = $context; events = @($event) } } }
Write-Output "TEMPLATE sha256=$tplHash"
Write-Output "PROMPT sha256=$promptHash"
Write-Output "PROMPT-TEXT $prompt"
Write-Output 'PAYLOAD'
Write-Output ('PAYLOAD-JSON ' + ($payload | ConvertTo-Json -Compress))
Write-Output ('TRIGGER-BODY ' + ($trigger | ConvertTo-Json -Compress -Depth 10))
if ($DryRun) { Write-Output 'DRY-RUN: nothing launched, no slot taken, nothing recorded, no brief branch pushed' }
else { Write-Output "RECORD NEXT: create the routine run with TRIGGER-BODY, then: cloud-launch.ps1 -Id $Id -Record -RunUrl <claude.ai/code/session_...> -TriggerId <trig_...>" }
exit 0
