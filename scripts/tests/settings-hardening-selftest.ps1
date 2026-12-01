# Self-test for SETTINGS1 (hardening of .claude/settings.json). Checks the real settings file:
#   at least 5 PreToolUse command hooks exist and NO hook carries onFailure (settings.json is shared with cloud
#   runs, where pwsh may be missing: onFailure=block there would deny every Bash/Read/Edit/Write call; on Windows
#   powershell is always present and the guard scripts themselves exit 2 to block),
#   permissions.disableBypassPermissionsMode = disable, the three unused claude.ai connectors are denied by their
#   real server names (mcp__claude_ai_Miro, mcp__claude_ai_Macaly_Cloud, mcp__claude_ai_Google_Drive) and the
#   dead mcp__Miro__* style names are absent,
#   subagentPromptCacheTtl = 1h, env CLAUDE_CODE_MAX_SUBAGENT_SPAWN_DEPTH = 1, the JSON parses and
#   no allow/ask/deny entry of the base revision (merge-base with -BaseRef) was removed (exceptions: the broad
#   ask "Bash(git push *)", replaced in SETTINGS2 by the narrow allows below, and, per DEC-038, the whole ask list
#   when it is now EMPTY; a non-empty ask list must still keep every base entry).
# SETTINGS2 (BESTPRACT1 rows 3, 10, 26): push vectors are evaluated against the rules with deny > ask > allow and
#   '*' = any text: only "git push [-q|-u] origin task/*" (Bash and PowerShell, DEC-038) is allowed, pushes to main/master,
#   force (+, -f, --force*), --mirror, --all, delete (--delete, -d, ' :ref') and --receive-pack/--exec are denied for Bash
#   and PowerShell; no other push allow exists; guard-git asks or blocks every push that is not a plain task-branch push.
#   PERMASK1FIX3 (DEC-038, review M1b): no wildcard script allow (Bash quote removal turns scripts/.''./x.ps1 into
#   scripts/../x.ps1 past any '..' deny); only the four exact forms of each named cycle script ($script:CycleScripts),
#   checked both ways, and launcher / traversal vectors are never allowed.
#   The SubagentStop report-contract hook matcher is exactly the repo agent list (.claude/agents name:).
#   An InstructionsLoaded hook runs .claude/hooks/instructions-log.ps1 (its own self-test sits next to it).
# Hostile cases run the same checker against mutated copies under the temp dir and must be rejected.
# Prints PASS/FAIL per case and "settings-hardening-selftest: all PASS"; exit 1 on any FAIL, 2 on unreadable input.
param(
    [string]$SettingsPath = '',
    [string]$BaseRef = 'main'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if ($SettingsPath -eq '') { $SettingsPath = Join-Path $root '.claude/settings.json' }
$script:bad = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

function Get-List($cfg, [string]$kind) {
    if ($null -eq $cfg -or $null -eq $cfg.permissions) { return @() }
    $v = $cfg.permissions.$kind
    if ($null -eq $v) { return @() }
    return @($v | ForEach-Object { [string]$_ })
}

# Returns the list of violations for a settings text (empty list = compliant). $baseCfg may be $null (then no
# removal check is possible and that itself is a violation: fail closed).
function Get-Violations([string]$text, $baseCfg) {
    $v = New-Object System.Collections.Generic.List[string]
    $cfg = $null
    try { $cfg = $text | ConvertFrom-Json } catch { $v.Add('json does not parse'); return , $v }
    if ($null -eq $cfg) { $v.Add('json is empty'); return , $v }

    $pre = @()
    if ($null -ne $cfg.hooks -and $null -ne $cfg.hooks.PreToolUse) { $pre = @($cfg.hooks.PreToolUse) }
    $count = 0
    foreach ($g in $pre) {
        foreach ($h in @($g.hooks)) {
            if ($null -eq $h) { continue }
            if ([string]$h.type -ceq 'command') {
                $count++
            }
        }
    }
    if ($count -lt 5) { $v.Add("expected at least 5 PreToolUse command hooks, found $count") }
    if ($null -ne $cfg.hooks) {
        foreach ($p in $cfg.hooks.PSObject.Properties) {
            foreach ($g in @($p.Value)) {
                foreach ($h in @($g.hooks)) {
                    if ($null -ne $h -and $null -ne $h.PSObject.Properties['onFailure']) { $v.Add("hook ($($p.Name)) has onFailure (would brick cloud runs without pwsh): $($h.command)") }
                }
            }
        }
    }

    if ($null -eq $cfg.permissions -or [string]$cfg.permissions.disableBypassPermissionsMode -cne 'disable') { $v.Add('permissions.disableBypassPermissionsMode is not "disable"') }
    $deny = Get-List $cfg 'deny'
    foreach ($name in 'mcp__claude_ai_Miro', 'mcp__claude_ai_Macaly_Cloud', 'mcp__claude_ai_Google_Drive') {
        if (-not ($deny -ccontains $name)) { $v.Add("deny lacks $name") }
    }
    foreach ($e in $deny) {
        if ($e -cmatch '^mcp__(Miro|Macaly_Cloud|Google_Drive)__') { $v.Add("deny has dead connector name $e (real names are mcp__claude_ai_*)") }
    }
    if ([string]$cfg.subagentPromptCacheTtl -cne '1h') { $v.Add('subagentPromptCacheTtl is not "1h"') }
    if ($null -eq $cfg.env -or [string]$cfg.env.CLAUDE_CODE_MAX_SUBAGENT_SPAWN_DEPTH -cne '1') { $v.Add('env CLAUDE_CODE_MAX_SUBAGENT_SPAWN_DEPTH is not "1"') }

    if ($null -eq $baseCfg) { $v.Add('base settings unavailable: cannot prove no permission entry was removed') }
    else {
        foreach ($kind in 'allow', 'ask', 'deny') {
            $now = Get-List $cfg $kind
            $was = Get-List $baseCfg $kind
            # DEC-038 (owner, 2026-10-29): no permission prompt may stop the dev cycle, so an EMPTY ask list is accepted;
            # every deny and every guard-git block stays. A partial removal from a non-empty ask list is still a loss.
            if ($kind -ceq 'ask' -and $now.Count -eq 0) { continue }
            if ($now.Count -lt $was.Count) { $v.Add("permissions.$kind shrank: $($was.Count) -> $($now.Count)") }
            foreach ($e in $was) {
                if ($now -ccontains $e) { continue }
                # SETTINGS2 row 3: the broad push ask is the one entry that may go, and only because the push vectors
                # below (checked on every run) prove main/force/delete pushes are denied and only origin task/* is allowed.
                if ($kind -ceq 'ask' -and $e -ceq $script:BroadPushAsk) { continue }
                $v.Add("permissions.$kind lost entry: $e")
            }
        }
    }

    # SETTINGS2 row 3: push rules evaluated with the permission precedence deny > ask > allow, '*' = any text.
    foreach ($e in (Get-List $cfg 'allow')) {
        if ($e -clike 'Bash(git push*' -or $e -clike 'PowerShell(git push*') {
            if (-not ($script:PushAllows -ccontains $e)) { $v.Add("push allow broader than the task-branch set (git push [-q|-u] origin task/*): $e") }
        }
    }
    foreach ($vec in $script:PushVectors) {
        $got = Get-Decision $cfg $vec.Tool $vec.Cmd
        if ($got -cne $vec.Want) { $v.Add("push decision $($vec.Tool) '$($vec.Cmd)': expected $($vec.Want), got $got") }
    }
    # PERMASK1FIX3 (M1b): any Bash/PowerShell allow that names powershell, pwsh, a .ps1 or scripts/ (any case) must be one of
    # the exact named-script forms; every named form must be present (the cycle stays prompt-free).
    $allowNow = Get-List $cfg 'allow'
    foreach ($e in $allowNow) {
        $mm = [regex]::Match($e, '\A(Bash|PowerShell)\((.*)\z', [Text.RegularExpressions.RegexOptions]::Singleline)
        if ($mm.Success -and $mm.Groups[2].Value -match '(?i)powershell|pwsh|\.ps1|scripts[\\/]') {
            if (-not ($script:ScriptAllows -ccontains $e)) { $v.Add("script allow outside the named cycle-script set: $e") }
        }
    }
    foreach ($e in $script:ScriptAllows) { if (-not ($allowNow -ccontains $e)) { $v.Add("script allow missing: $e") } }
    foreach ($vec in $script:ScriptVectors) {
        $got = Get-Decision $cfg $vec.Tool $vec.Cmd
        $ok = if ($vec.Want -ceq 'allow') { $got -ceq 'allow' } else { $got -cne 'allow' }
        if (-not $ok) { $v.Add("script decision $($vec.Tool) '$($vec.Cmd)': expected $($vec.Want), got $got") }
    }

    # SETTINGS2 row 10: the report-contract SubagentStop hook runs only for the repo agents (each has the 15-line contract).
    $rcGroups = @()
    if ($null -ne $cfg.hooks -and $null -ne $cfg.hooks.SubagentStop) {
        $rcGroups = @(@($cfg.hooks.SubagentStop) | Where-Object { @($_.hooks | Where-Object { [string]$_.command -clike '*report-contract.ps1*' }).Count -gt 0 })
    }
    if ($rcGroups.Count -eq 0) { $v.Add('SubagentStop report-contract hook missing') }
    foreach ($g in $rcGroups) {
        $m = [string]$g.matcher
        $names = @($m -split '\|' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
        if ($m -cnotmatch '^[A-Za-z0-9_|-]+$') { $v.Add("SubagentStop report-contract matcher is not a plain agent list: '$m'") }
        foreach ($n in $names) { if (-not ($script:AgentNames -ccontains $n)) { $v.Add("SubagentStop report-contract matcher names a non-repo agent: $n") } }
        foreach ($n in $script:AgentNames) { if (-not ($names -ccontains $n)) { $v.Add("SubagentStop report-contract matcher lacks repo agent: $n") } }
    }

    # SETTINGS2 row 26: an InstructionsLoaded command hook runs the rules logger.
    $il = @()
    if ($null -ne $cfg.hooks -and $null -ne $cfg.hooks.InstructionsLoaded) {
        foreach ($g in @($cfg.hooks.InstructionsLoaded)) { foreach ($h in @($g.hooks)) { if ($null -ne $h -and [string]$h.type -ceq 'command' -and [string]$h.command -clike '*/.claude/hooks/instructions-log.ps1*') { $il += $h } } }
    }
    if ($il.Count -eq 0) { $v.Add('InstructionsLoaded instructions-log hook missing') }
    return , $v
}

# Glob of a permission rule: '*' = any text (also empty), everything else literal, case-sensitive.
function Test-RuleGlob([string]$glob, [string]$text) {
    $rx = '^' + (($glob -split '\*', -1 | ForEach-Object { [regex]::Escape($_) }) -join '.*') + '$'
    return [regex]::IsMatch($text, $rx, [Text.RegularExpressions.RegexOptions]::Singleline)
}
function Test-Rule([string]$rule, [string]$tool, [string]$cmd) {
    $prefix = $tool + '('
    if (-not $rule.StartsWith($prefix, [StringComparison]::Ordinal) -or -not $rule.EndsWith(')', [StringComparison]::Ordinal)) { return $false }
    return (Test-RuleGlob $rule.Substring($prefix.Length, $rule.Length - $prefix.Length - 1) $cmd)
}
function Get-Decision($cfg, [string]$tool, [string]$cmd) {
    foreach ($kind in 'deny', 'ask', 'allow') {
        foreach ($r in (Get-List $cfg $kind)) { if (Test-Rule $r $tool $cmd) { return $kind } }
    }
    return 'none'
}

$script:BroadPushAsk = 'Bash(git push *)'
# DEC-038: the only push allows, Bash and PowerShell forms of a task-branch push to origin with optional -q / -u.
$script:PushAllows = @()
foreach ($t in 'Bash', 'PowerShell') {
    foreach ($f in 'git push origin task/*', 'git push -q origin task/*', 'git push -u origin task/*') { $script:PushAllows += "$t($f)" }
}
$script:PushVectors = @()
foreach ($row in @(
        @('Bash', 'git push origin task/X-y', 'allow'),
        @('Bash', 'git push origin task/SETTINGS2-settings2', 'allow'),
        @('Bash', 'git push -q origin task/x', 'allow'),
        @('Bash', 'git push -u origin task/x', 'allow'),
        @('PowerShell', 'git push origin task/x', 'allow'),
        @('PowerShell', 'git push -q origin task/x', 'allow'),
        @('PowerShell', 'git push -u origin task/x', 'allow'),
        @('Bash', 'git push -u origin main', 'deny'),
        @('Bash', 'git push -q origin task/x:main', 'deny'),
        @('Bash', 'git push -u origin task/x -f', 'deny'),
        @('Bash', 'git push -u origin +task/x', 'deny'),
        @('Bash', 'git push -u origin task/x --delete', 'deny'),
        @('Bash', 'git push -q origin task/x :task/y', 'deny'),
        @('PowerShell', 'git push -u origin master', 'deny'),
        @('PowerShell', 'git push -q origin task/x --force-with-lease', 'deny'),
        @('Bash', 'git push origin task/x:main', 'deny'),
        @('Bash', 'git push origin HEAD:main', 'deny'),
        @('Bash', 'git push origin task/x:refs/heads/main', 'deny'),
        @('Bash', 'git push -f origin task/x', 'deny'),
        @('Bash', 'git push origin task/x -f', 'deny'),
        @('Bash', 'git push origin +task/x', 'deny'),
        @('Bash', 'git push origin task/x +task/x:main', 'deny'),
        @('Bash', 'git push --force-with-lease origin task/x', 'deny'),
        @('Bash', 'git push origin task/x --force-with-lease', 'deny'),
        @('Bash', 'git push origin main', 'deny'),
        @('Bash', 'git push origin task/x main', 'deny'),
        @('Bash', 'git push origin master', 'deny'),
        @('Bash', 'git push origin task/x:master', 'deny'),
        @('Bash', 'git push origin task/x --mirror', 'deny'),
        @('Bash', 'git push origin task/x --all', 'deny'),
        @('Bash', 'git push origin task/x --delete', 'deny'),
        @('Bash', 'git push origin task/x -d', 'deny'),
        @('Bash', 'git push origin task/x :task/y', 'deny'),
        @('Bash', 'git push origin task/x --receive-pack=evil', 'deny'),
        @('Bash', 'git push origin task/x --exec=evil', 'deny'),
        # DEC-038: no ask rules; these reach guard-git, which asks for every push that is not a plain task-branch push.
        @('Bash', 'git push origin task/x --tags', 'allow'),
        @('Bash', 'git push', 'none'),
        @('PowerShell', 'git push origin task/x:main', 'deny'),
        @('PowerShell', 'git push origin HEAD:main', 'deny'),
        @('PowerShell', 'git push origin main', 'deny'),
        @('PowerShell', 'git push origin +task/x', 'deny'),
        @('PowerShell', 'git push origin task/x -f', 'deny'),
        @('PowerShell', 'git push origin task/x --mirror', 'deny'))) {
    $script:PushVectors += [pscustomobject]@{ Tool = $row[0]; Cmd = $row[1]; Want = $row[2] }
}

# PERMASK1FIX3: cycle scripts with no parameter that names a file, script, exe or directory to execute or a root to run from.
# close-task and integrate-task are kept by the brief's criterion 3 (see the PERMASK1FIX3 report for their -Repo / -GitleaksCmd caveat).
# Out on purpose: close-flow, docs-sync (-Repo runs <Repo>/scripts/*), cloud-merge (-VerifyScript, -GitleaksCmd), lint-security
# (-ToolsDir runs shellcheck), summarize-failure (-AskScript), task-retro (-ReportScript), load-repro (-Runner), mattina (-Root/-File -Run).
# PERMASK1FIX4: ram-guard is out too (-Install registers a scheduled task); close-task now pins -Repo to its own repository and
# integrate-task accepts only -GitleaksCmd gitleaks, which closes the caveat above.
# PERMASK1FIX5 (security re-review round 3, head f0835248): out too, each with a caller-chosen path or repo root:
# mutation-report (-Repo runs that dir's dotnet tools), make-brief (-Out/-Root), lessons-add (-Path), cloud-parity-check
# (-Hashes -UpdateHashes) write any file; publish-main-pr (-Repo pushes/opens a PR in another GitHub repo); prev-check, coverage-gate,
# new-task, integrate-task, review-pack, review-dispatch run git in an unpinned repo. Locally they stay prompt-free through the owner's
# user-level PowerShell allow; this list only governs the Bash tool and cloud sessions.
$script:CycleScripts = @('agent-usage', 'check-docs', 'check-instruction-drift', 'ci-failures', 'close-task', 'cloud-cost-report',
    'context-pack', 'gate-ledger', 'gate-summary', 'lint-agents', 'lint-automazioni', 'lint-brief', 'lint-docs-size', 'lint-rapporto',
    'lint-strumenti', 'lint-tests', 'pick-reviewer', 'ref', 'scan-range-guard', 'select-tests', 'smoke-panel', 'status', 'sync-git', 'verify')
$script:ScriptAllows = @()
foreach ($s in $script:CycleScripts) {
    foreach ($t in 'Bash', 'PowerShell') { $script:ScriptAllows += "$t(powershell -NoProfile -File scripts/$s.ps1)"; $script:ScriptAllows += "$t(powershell -NoProfile -File scripts/$s.ps1 *)" }
}
$script:ScriptVectors = @()
$notAllowed = @("scripts/.''./.''./x.ps1", 'scripts/.\./x.ps1', 'scripts/."."/x.ps1', 'scripts/../x.ps1', 'scripts\..\x.ps1',
    'scripts/./close-task.ps1', 'scripts/close-task.ps1x', 'scripts/close-task.ps1.evil.ps1', 'C:/x/scripts/close-task.ps1',
    'scripts/load-repro.ps1 -Runner C:/t/x.ps1', 'scripts/mattina.ps1 -Root C:/t -File C:/t/a.json -Run',
    'scripts/close-flow.ps1 X -Repo C:/t', 'scripts/docs-sync.ps1 -Repo C:/t', 'scripts/cloud-merge.ps1 -VerifyScript C:/t/x.ps1',
    'scripts/lint-security.ps1 -ToolsDir C:/t', 'scripts/summarize-failure.ps1 -Log l -AskScript C:/t/x.py', 'scripts/task-retro.ps1 -ReportScript C:/t/x.py',
    'scripts/ram-guard.ps1 -Install', 'scripts/ram-guard.ps1',
    'scripts/mutation-report.ps1 -Repo C:/t', 'scripts/mutation-diff.ps1 -Repo C:/t', 'scripts/make-brief.ps1 -Task X -Out C:/t/.bashrc -Force', 'scripts/lessons-add.ps1 -Path C:/t/.bashrc',
    'scripts/cloud-parity-check.ps1 -Hashes C:/t/x -UpdateHashes', 'scripts/publish-main-pr.ps1 -Repo C:/t -Sha abc',
    'scripts/prev-check.ps1 -Repo C:/t', 'scripts/coverage-gate.ps1 -Repo C:/t', 'scripts/new-task.ps1 -Repo C:/t',
    'scripts/integrate-task.ps1 -Worktree x -Into y -Message m', 'scripts/review-pack.ps1 -Repo C:/t', 'scripts/review-dispatch.ps1 -Repo C:/t')
$allowed = @('scripts/close-task.ps1 -Push', 'scripts/verify.ps1 -Stage build', 'scripts/close-task.ps1', 'scripts/lint-tests.ps1')
foreach ($t in 'Bash', 'PowerShell') {
    foreach ($p in $notAllowed) { $script:ScriptVectors += [pscustomobject]@{ Tool = $t; Cmd = "powershell -NoProfile -File $p"; Want = 'notallow' } }
    foreach ($p in $allowed) { $script:ScriptVectors += [pscustomobject]@{ Tool = $t; Cmd = "powershell -NoProfile -File $p"; Want = 'allow' } }
}

# Repo agent types (frontmatter name: of .claude/agents/*.md); an unreadable or empty set fails closed.
$script:AgentNames = @()
$agentDir = Join-Path $root '.claude/agents'
if (Test-Path -LiteralPath $agentDir -PathType Container) {
    foreach ($f in @(Get-ChildItem -LiteralPath $agentDir -Filter '*.md' -File)) {
        $mm = [regex]::Match([IO.File]::ReadAllText($f.FullName, $utf8), '(?m)^name:\s*([A-Za-z0-9_-]+)\s*$')
        if ($mm.Success) { $script:AgentNames += $mm.Groups[1].Value }
    }
}

# --- inputs ---
if (-not (Test-Path -LiteralPath $SettingsPath -PathType Leaf)) { Write-Output "settings-hardening-selftest: unreadable $SettingsPath"; exit 2 }
$text = [IO.File]::ReadAllText($SettingsPath, $utf8)

$baseCfg = $null
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$mb = (& git -C $root merge-base HEAD $BaseRef 2>$null)
$mbExit = $LASTEXITCODE
$baseLines = $null
if ($mbExit -eq 0 -and $mb) {
    $baseLines = (& git -C $root show ("{0}:.claude/settings.json" -f ([string]$mb).Trim()) 2>$null)
    if ($LASTEXITCODE -ne 0) { $baseLines = $null }
}
$ErrorActionPreference = $prevEap
if ($null -ne $baseLines) { try { $baseCfg = ($baseLines -join "`n") | ConvertFrom-Json } catch { $baseCfg = $null } }
Check 'base settings readable from merge-base' ($null -ne $baseCfg) "BaseRef=$BaseRef"

# --- real file ---
$real = Get-Violations $text $baseCfg
Check 'real settings.json compliant' ($real.Count -eq 0) ($real -join '; ')
foreach ($m in $real) { Write-Output "  violation: $m" }

# --- hostile pass on in-memory mutations of the real file (only meaningful when the real file is compliant) ---
function Mutate([scriptblock]$change) {
    $c = $text | ConvertFrom-Json
    & $change $c
    return ($c | ConvertTo-Json -Depth 20)
}
function Expect-Rejected([string]$name, [string]$mutText, [string]$needle) {
    $r = Get-Violations $mutText $baseCfg
    # literal, case-sensitive substring: needles hold '*', '[' and '|' that -like would read as wildcards
    $hit = @($r | Where-Object { ([string]$_).Contains($needle) }).Count -gt 0
    Check $name $hit ("violations: " + ($r -join '; '))
}

Expect-Rejected 'hostile malformed json rejected' ($text.Substring(0, [Math]::Max(1, [int]($text.Length / 2)))) 'json does not parse'
Expect-Rejected 'hostile empty input rejected' '' 'json'
Expect-Rejected 'hostile PreToolUse onFailure=block rejected (cloud brick)' (Mutate { param($c) $h = @($c.hooks.PreToolUse)[0].hooks[0]; $h | Add-Member -NotePropertyName onFailure -NotePropertyValue 'block' -Force }) 'hook (PreToolUse) has onFailure'
Expect-Rejected 'hostile PreToolUse hook removed rejected' (Mutate { param($c) $g = @($c.hooks.PreToolUse)[-1]; $g.hooks = @($g.hooks | Select-Object -Skip 1) }) 'at least 5 PreToolUse'
Expect-Rejected 'hostile onFailure on Stop hook rejected' (Mutate { param($c) $h = @($c.hooks.Stop)[0].hooks[0]; $h | Add-Member -NotePropertyName onFailure -NotePropertyValue 'block' -Force }) 'hook (Stop) has onFailure'
Expect-Rejected 'hostile bypass mode not disabled rejected' (Mutate { param($c) $c.permissions | Add-Member -NotePropertyName disableBypassPermissionsMode -NotePropertyValue 'Disable' -Force }) 'disableBypassPermissionsMode'
Expect-Rejected 'hostile MCP connector deny missing rejected' (Mutate { param($c) $c.permissions.deny = @($c.permissions.deny | Where-Object { $_ -cne 'mcp__claude_ai_Google_Drive' }) }) 'deny lacks mcp__claude_ai_Google_Drive'
Expect-Rejected 'hostile MCP connector wrong case rejected' (Mutate { param($c) $c.permissions.deny = @($c.permissions.deny | ForEach-Object { if ($_ -ceq 'mcp__claude_ai_Miro') { 'mcp__claude_ai_miro' } else { $_ } }) }) 'deny lacks mcp__claude_ai_Miro'
Expect-Rejected 'hostile dead connector name rejected' (Mutate { param($c) $c.permissions.deny = @($c.permissions.deny) + 'mcp__Miro__*' }) 'dead connector name mcp__Miro__*'
Expect-Rejected 'hostile cache ttl wrong rejected' (Mutate { param($c) $c | Add-Member -NotePropertyName subagentPromptCacheTtl -NotePropertyValue '5m' -Force }) 'subagentPromptCacheTtl'
Expect-Rejected 'hostile spawn depth numeric 2 rejected' (Mutate { param($c) $c.env | Add-Member -NotePropertyName CLAUDE_CODE_MAX_SUBAGENT_SPAWN_DEPTH -NotePropertyValue '2' -Force }) 'SPAWN_DEPTH'
Expect-Rejected 'hostile allow entry removed rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow | Select-Object -Skip 1) }) 'permissions.allow'
# DEC-038 empties ask, so the replaced-entry case builds its own non-empty base and mutation: a NON-empty ask list must
# still keep every base entry (the empty-list exception must not hide a swap).
$askBase = $text | ConvertFrom-Json
$askBase.permissions.ask = @('Bash(git reset --hard*)', 'Bash(git clean *)')
$askMut = $text | ConvertFrom-Json
$askMut.permissions.ask = @('Bash(echo *)', 'Bash(git clean *)')
$r = Get-Violations ($askMut | ConvertTo-Json -Depth 20) $askBase
Check 'hostile ask entry replaced (same count) rejected' (@($r | Where-Object { ([string]$_).Contains('permissions.ask lost entry: Bash(git reset --hard*)') }).Count -gt 0) ("violations: " + ($r -join '; '))
$askMut.permissions.ask = @('Bash(git clean *)')
$r = Get-Violations ($askMut | ConvertTo-Json -Depth 20) $askBase
Check 'hostile ask list partly emptied rejected' (@($r | Where-Object { ([string]$_).Contains('permissions.ask shrank: 2 -> 1') }).Count -gt 0) ("violations: " + ($r -join '; '))
$askMut.permissions.ask = @()
$r = Get-Violations ($askMut | ConvertTo-Json -Depth 20) $askBase
Check 'DEC-038 fully emptied ask list accepted' (@($r | Where-Object { $_ -like '*permissions.ask*' }).Count -eq 0) ("violations: " + ($r -join '; '))
# SETTINGS2 review: Claude Code matches rules on the RAW command text, so quoted / TAB-separated delete refspecs and flags
# miss the deny globs and match the allow "git push origin task/*". Each such vector must be denied by the settings OR
# blocked (exit 2) by .claude/hooks/guard-git.ps1, which reads unquoted argv.
$guard = Join-Path $root '.claude/hooks/guard-git.ps1'
function Invoke-GuardGit([string]$cmd) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', ("-NoProfile -File `"$guard`"")
    $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardOutput = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $b = $utf8.GetBytes((@{ tool_name = 'Bash'; tool_input = @{ command = $cmd }; cwd = $root } | ConvertTo-Json -Compress))
    $p.StandardInput.BaseStream.Write($b, 0, $b.Length); $p.StandardInput.Close()
    $e = $p.StandardError.ReadToEndAsync(); $o = $p.StandardOutput.ReadToEndAsync()
    if (-not $p.WaitForExit(30000)) { try { $p.Kill() } catch { }; return -1 }
    $null = $e.Result; $null = $o.Result
    return $p.ExitCode
}
$cfgReal = $text | ConvertFrom-Json
$tab = [string][char]9
foreach ($raw in @(
        "git push origin task/x ':task/y'",
        "git push origin task/x${tab}:task/y",
        "git push origin task/y '-d'",
        "git push origin task/y `"--delete`"",
        "git push origin task/x${tab}-d",
        "git push origin 'task/x:main'",
        "git push origin task/x${tab}main",
        "git push origin '+task/x'",
        "git push origin -4d task/y",
        "git push -4d https://other.example/r.git task/y",
        "git push origin task/y '-4d'",
        "git push origin task/x -4f",
        "git push -4f origin task/x",
        "git push origin task/x '-6f'")) {
    $dec = Get-Decision $cfgReal 'Bash' $raw
    $code = if ($dec -ceq 'deny') { 2 } else { Invoke-GuardGit $raw }
    Check ("raw-text push vector denied by settings or guard-git: {0}" -f ($raw -replace "`t", '<TAB>')) ($dec -ceq 'deny' -or $code -eq 2) "settings=$dec guard exit=$code"
}

# SETTINGS2: rule matcher sanity, then hostile mutations of the push, SubagentStop and InstructionsLoaded entries.
Check 'matcher star matches any text incl. spaces' (Test-Rule 'Bash(git push origin task/*)' 'Bash' 'git push origin task/x:main')
Check 'matcher star matches empty text' (Test-Rule 'Bash(git push *+*)' 'Bash' 'git push +')
Check 'matcher regex chars are literal' (-not (Test-Rule 'Bash(a.b)' 'Bash' 'aXb'))
Check 'matcher is case-sensitive and tool-bound' ((-not (Test-Rule 'Bash(git push * main*)' 'Bash' 'git push origin MAIN')) -and (-not (Test-Rule 'Bash(git push * main*)' 'PowerShell' 'git push origin main')))
Check 'repo agent names read from .claude/agents' ($script:AgentNames.Count -ge 6) ($script:AgentNames -join ',')
Expect-Rejected 'hostile deny *:main* removed rejected' (Mutate { param($c) $c.permissions.deny = @($c.permissions.deny | Where-Object { $_ -cne 'Bash(git push *:main*)' }) }) "'git push origin HEAD:main': expected deny"
Expect-Rejected 'hostile deny * main* removed rejected' (Mutate { param($c) $c.permissions.deny = @($c.permissions.deny | Where-Object { $_ -cne 'Bash(git push * main*)' }) }) "'git push origin main': expected deny"
Expect-Rejected 'hostile deny *+* removed rejected' (Mutate { param($c) $c.permissions.deny = @($c.permissions.deny | Where-Object { $_ -cne 'Bash(git push *+*)' }) }) "'git push origin +task/x': expected deny"
Expect-Rejected 'hostile PowerShell mirror deny removed rejected' (Mutate { param($c) $c.permissions.deny = @($c.permissions.deny | Where-Object { $_ -cne 'PowerShell(git push *:main*)' }) }) "PowerShell 'git push origin task/x:main'"
Expect-Rejected 'hostile broad push allow rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'Bash(git push *)' }) 'push allow broader than the task-branch set (git push [-q|-u] origin task/*): Bash(git push *)'
Expect-Rejected 'hostile push allow with other flag rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'PowerShell(git push -v origin task/*)' }) 'push allow broader than the task-branch set (git push [-q|-u] origin task/*): PowerShell(git push -v origin task/*)'
Expect-Rejected 'hostile push allow to any remote rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'Bash(git push -u * task/*)' }) 'push allow broader than the task-branch set (git push [-q|-u] origin task/*): Bash(git push -u * task/*)'
Expect-Rejected 'hostile -u push allow removed rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow | Where-Object { $_ -cne 'Bash(git push -u origin task/*)' }) }) "'git push -u origin task/x': expected allow"
Expect-Rejected 'hostile Bash scripts/* wildcard allow re-added rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'Bash(powershell -NoProfile -File scripts/*)' }) 'script allow outside the named cycle-script set: Bash(powershell -NoProfile -File scripts/*)'
Expect-Rejected 'hostile PowerShell scripts/* wildcard allow re-added rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'PowerShell(powershell -NoProfile -File scripts/*)' }) 'script allow outside the named cycle-script set: PowerShell(powershell -NoProfile -File scripts/*)'
Expect-Rejected 'hostile wildcard re-added lets quote-removal traversal through' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'Bash(powershell -NoProfile -File scripts/*)' }) "script decision Bash 'powershell -NoProfile -File scripts/.''./.''./x.ps1': expected notallow, got allow"
Expect-Rejected 'hostile pwsh wildcard in other case rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'Bash(PWSH -File Scripts/*)' }) 'script allow outside the named cycle-script set: Bash(PWSH -File Scripts/*)'
Expect-Rejected 'hostile excluded launcher allowed rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'PowerShell(powershell -NoProfile -File scripts/load-repro.ps1 *)' }) "script decision PowerShell 'powershell -NoProfile -File scripts/load-repro.ps1 -Runner C:/t/x.ps1': expected notallow, got allow"
Expect-Rejected 'hostile ram-guard allow re-added rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'PowerShell(powershell -NoProfile -File scripts/ram-guard.ps1 *)' }) "script decision PowerShell 'powershell -NoProfile -File scripts/ram-guard.ps1 -Install': expected notallow, got allow"
Expect-Rejected 'hostile cycle script allow removed rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow | Where-Object { $_ -cne 'Bash(powershell -NoProfile -File scripts/close-task.ps1 *)' }) }) "script decision Bash 'powershell -NoProfile -File scripts/close-task.ps1 -Push': expected allow, got none"
Expect-Rejected 'hostile flagged script allow re-added rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow) + 'Bash(powershell -NoProfile -File scripts/make-brief.ps1 *)' }) "script decision Bash 'powershell -NoProfile -File scripts/make-brief.ps1 -Task X -Out C:/t/.bashrc -Force': expected notallow, got allow"
Expect-Rejected 'hostile narrow push allow removed rejected' (Mutate { param($c) $c.permissions.allow = @($c.permissions.allow | Where-Object { $_ -cne 'Bash(git push origin task/*)' }) }) "'git push origin task/X-y': expected allow"
Expect-Rejected 'hostile SubagentStop matcher removed rejected' (Mutate { param($c) $g = @($c.hooks.SubagentStop)[0]; $g.PSObject.Properties.Remove('matcher') }) 'SubagentStop report-contract matcher'
Expect-Rejected 'hostile SubagentStop matcher with built-in agent rejected' (Mutate { param($c) $g = @($c.hooks.SubagentStop)[0]; $g | Add-Member -NotePropertyName matcher -NotePropertyValue ([string]$g.matcher + '|Explore') -Force }) 'non-repo agent: Explore'
Expect-Rejected 'hostile SubagentStop matcher regex wildcard rejected' (Mutate { param($c) $g = @($c.hooks.SubagentStop)[0]; $g | Add-Member -NotePropertyName matcher -NotePropertyValue '.*' -Force }) 'not a plain agent list'
Expect-Rejected 'hostile SubagentStop matcher missing an agent rejected' (Mutate { param($c) $g = @($c.hooks.SubagentStop)[0]; $g | Add-Member -NotePropertyName matcher -NotePropertyValue 'esploratore' -Force }) 'lacks repo agent'
Expect-Rejected 'hostile InstructionsLoaded hook removed rejected' (Mutate { param($c) $c.hooks.PSObject.Properties.Remove('InstructionsLoaded') }) 'InstructionsLoaded instructions-log hook missing'
Expect-Rejected 'hostile InstructionsLoaded onFailure rejected' (Mutate { param($c) $h = @($c.hooks.InstructionsLoaded)[0].hooks[0]; $h | Add-Member -NotePropertyName onFailure -NotePropertyValue 'block' -Force }) 'hook (InstructionsLoaded) has onFailure'
$r = Get-Violations $text $null
Check 'hostile missing base fails closed' (@($r | Where-Object { $_ -like 'base settings unavailable*' }).Count -gt 0)

if ($script:bad -gt 0) { Write-Output "settings-hardening-selftest: $($script:bad) FAIL"; exit 1 }
Write-Output 'settings-hardening-selftest: all PASS'
exit 0
