<#
.SYNOPSIS
  Mechanical check of the subagent definitions in .claude/agents/*.md (AGENTCFG1, no AI).
.DESCRIPTION
  Per file: YAML frontmatter (opening and closing `---`) with name (equal to the file stem), description, model in
  {haiku, sonnet, opus} and an integer maxTurns (>= 1) within the tier cap (DEC-031/032): implementatore-* <= 80,
  revisore-* <= 60, esploratore <= 20, sincronizzatore-doc <= 20. A name outside every tier fails
  (fail closed: add the tier here when adding an agent type). The repo's own .claude/agents (the default -Dir) must hold
  exactly the six process-v2 agents ($Roster; scrittore-test and riparatore-test were merged into implementatore-dotnet);
  a throwaway -Dir is checked per file only. `effort` must be low|medium|high|xhigh for sonnet/opus agents
  and exactly `low` for haiku agents. Keys are compared case-sensitively (like the consumer): `MaxTurns` fails as miscased.
  Strict YAML subset (the consumer ends the frontmatter at the first `---` anywhere and parses with a full YAML parser):
  any `---` inside the frontmatter, indented/continuation lines, control chars, values starting with | > & * ! { } [ ] @ ` % # ,
  or containing ` #`, malformed quoted values and `key:value` without a space fail; `tools`/`disallowedTools` must be
  `A, B, C` (names [A-Za-z][A-Za-z0-9_]*, optional [..]) whose items start with an uppercase letter or `mcp__` and are not
  a YAML null/bool word (null ~ true false yes no on off y n, any case); `maxTurns` must be unquoted digits. No duplicate keys. Keys permissionMode, hooks and mcpServers (any casing) are forbidden. Read-only tiers (revisore-*,
  esploratore; not sincronizzatore-doc) need `disallowedTools` containing Edit, Write and NotebookEdit and an explicit
  `tools` list without Edit/Write/NotebookEdit/PowerShell. The body must state the report cap ("at most 15 lines") under a
  `## Report` heading, on a `Report contract:` line, or (revisore-*) on the ranked-list line; a mention in prose does not
  count. Files over 256 KB or containing a NUL byte fail. Any raw control byte (0x00-0x08, 0x09 TAB, 0x0B, 0x0C, 0x0E-0x1F; CR and LF
  are allowed) anywhere in an agent file fails, and the same byte check runs on every *.md under .claude/rules and
  .claude/skills (-RulesDir, -SkillsDir; default: the repo's own when -Dir is the repo agents dir): a Windows path written
  as `\t`/`\b` in a heredoc or an escape-interpreting tool turns into TAB/BACKSPACE (ORDINE2A review).
  Output: `AGENTS OK`, or `AGENTS FAIL` plus one `<file>: <reason>` line per violation.
  Exit 0 = ok, 1 = violations, 2 = directory missing/unreadable or bad argument.
.EXAMPLE
  powershell -NoProfile -File scripts/lint-agents.ps1 [-Dir <path>]
#>
[CmdletBinding()]
param(
    [string]$Dir = '',
    [string]$RulesDir = '',
    [string]$SkillsDir = '',
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest
)
$ErrorActionPreference = 'Stop'

if ($Rest -and $Rest.Count -gt 0) {
    [Console]::Error.WriteLine("lint-agents: unknown argument: $($Rest[0])")
    exit 2
}
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Dir) { $Dir = Join-Path $repo '.claude/agents' }
try { $Dir = [IO.Path]::GetFullPath($Dir) }
catch {
    [Console]::Error.WriteLine("lint-agents: bad -Dir path")
    exit 2
}
if (-not (Test-Path -LiteralPath $Dir -PathType Container)) {
    [Console]::Error.WriteLine("lint-agents: directory not found: $Dir")
    exit 2
}
try { $files = @(Get-ChildItem -LiteralPath $Dir -Filter '*.md' -File | Sort-Object Name) }
catch {
    [Console]::Error.WriteLine("lint-agents: cannot list $Dir")
    exit 2
}

$MaxBytes = 256KB
# Returns '' or a one-line reason naming the first raw control byte (never echoes it). CR (0x0D) and LF (0x0A) are the only
# allowed bytes below 0x20; TAB is rejected too (no agent/rule/skill file legitimately holds one: a TAB there is almost
# always a `\t` escape that was interpreted).
function ControlByteProblem([byte[]]$bytes) {
    $ln = 1
    foreach ($x in $bytes) {
        if ($x -eq 10) { $ln++ }
        elseif ($x -lt 32 -and $x -ne 13) { return ('control byte 0x{0:X2} at line {1} (a path written with \t or \b?)' -f $x, $ln) }
    }
    return ''
}
$models = @('haiku', 'sonnet', 'opus')
$efforts = @('low', 'medium', 'high', 'xhigh')
$knownKeys = @('name', 'description', 'model', 'effort', 'maxTurns', 'tools', 'disallowedTools', 'memory', 'color', 'omitClaudeMd', 'skills')
$forbiddenKeys = @('permissionmode', 'hooks', 'mcpservers')   # compared lower-cased: any casing is rejected
$problems = New-Object System.Collections.Generic.List[string]
function Problem([string]$file, [string]$why) { $problems.Add(("{0}: {1}" -f ($file -replace '[^ -~]', '?'), $why)) }
function Safe([string]$v) {
    $s = ($v -replace '[^\x20-\x7E]', '?')
    if ($s.Length -gt 40) { $s = $s.Substring(0, 40) + '...' }
    return $s
}
$yamlNullBool = @('null', '~', 'true', 'false', 'yes', 'no', 'on', 'off', 'y', 'n')
$toolItem = '[A-Za-z][A-Za-z0-9_]*'
$listRx = "^(?:$toolItem(?:, $toolItem)*|\[$toolItem(?:, $toolItem)*\])$"
# Returns '' when a (trimmed) value is inside the accepted YAML subset, else the reason. Quoted values must be one simple
# quoted string (no escapes, nothing after the closing quote); plain values must not start with a YAML indicator, hold a
# comment (` #`). A `: ` inside a plain value is NOT rejected: the real sincronizzatore-doc description has one (see report).
function YamlValueProblem([string]$v) {
    if ($v -eq '') { return '' }
    if ($v.StartsWith('"')) { if ($v -cmatch '^"[^"\\]*"$') { return '' } else { return 'quoted value is not a simple "..." string' } }
    if ($v.StartsWith("'")) { if ($v -cmatch "^'[^']*'$") { return '' } else { return "quoted value is not a simple '...' string" } }
    if ('|>&*!{}[]@`%#,'.Contains([string]$v[0])) { return "value starts with '$($v[0])' (YAML indicator, block scalar, anchor, alias, tag, flow collection or comment)" }
    if ($v -match '^-(\s|$)') { return "value starts with '-' (YAML sequence entry)" }
    if ($v -match '\s#') { return 'value contains a YAML comment (" #")' }
    return ''
}
function ToolList([string]$v) {
    $s = $v.Trim().TrimStart('[').TrimEnd(']')
    foreach ($p in ($s -split ',')) { $t = $p.Trim().Trim('"').Trim("'").Trim(); if ($t -ne '') { $t } }
}
function TierCap([string]$name) {
    if ($name -cmatch '^implementatore-[a-z0-9-]+$') { return 80 }
    if ($name -cmatch '^revisore-[a-z0-9-]+$') { return 60 }
    if ($name -ceq 'esploratore' -or $name -ceq 'sincronizzatore-doc') { return 20 }
    return -1
}

# Process v2 (docs/superpowers/specs/2026-10-22-processo-v2-design.md section 3): the repo's agents dir holds exactly these six.
$Roster = @('esploratore', 'implementatore-dotnet', 'implementatore-pannello-script', 'revisore-codice', 'revisore-sicurezza', 'sincronizzatore-doc')
$repoAgents = [IO.Path]::GetFullPath((Join-Path $repo '.claude/agents')).TrimEnd('\', '/')
if ($Dir.TrimEnd('\', '/').Equals($repoAgents, [StringComparison]::OrdinalIgnoreCase)) {
    $present = @($files | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.Name) })
    foreach ($want in $Roster) { if ($present -cnotcontains $want) { Problem '(dir)' "roster: agent $want missing (process v2 has exactly six agents)" } }
    foreach ($have in $present) { if ($Roster -cnotcontains $have) { Problem '(dir)' "roster: $(Safe $have) is not one of the six process-v2 agents" } }
}

if ($files.Count -eq 0) { Problem '(dir)' 'no agent files (*.md) found' }

foreach ($f in $files) {
    $fn = $f.Name
    $stem = [IO.Path]::GetFileNameWithoutExtension($fn)
    if ($f.Length -gt $MaxBytes) { Problem $fn "file larger than $($MaxBytes / 1KB) KB"; continue }
    if ($f.Length -eq 0) { Problem $fn 'file is empty'; continue }
    try { $bytes = [IO.File]::ReadAllBytes($f.FullName) }
    catch { Problem $fn 'cannot be read'; continue }
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Problem $fn 'contains a NUL byte'; continue }
    $cb = ControlByteProblem $bytes
    if ($cb) { Problem $fn $cb }
    $text = (New-Object System.Text.UTF8Encoding($false)).GetString($bytes)
    if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF) { $text = $text.Substring(1) }
    $lines = $text -split "`r?`n"

    if ($lines[0].TrimEnd() -ne '---') { Problem $fn 'frontmatter missing (first line must be ---)'; continue }
    $end = -1
    for ($i = 1; $i -lt $lines.Count; $i++) { if ($lines[$i].TrimEnd() -eq '---') { $end = $i; break } }
    if ($end -lt 0) { Problem $fn 'frontmatter not closed (no closing ---)'; continue }

    # Ordinal comparer: the consumer reads keys case-sensitively, so `MaxTurns` must not satisfy `maxTurns`.
    $kv = New-Object System.Collections.Hashtable ([StringComparer]::Ordinal)
    for ($i = 1; $i -lt $end; $i++) {
        $l = $lines[$i]
        $ln = $i + 1
        # The consumer ends the frontmatter at the first '---' ANYWHERE (not only on its own line) and then parses the block
        # with a full YAML parser; this line-based lint therefore accepts only a strict subset: plain `key: value` lines,
        # whole-line comments and blank lines. Anything else fails closed.
        if ($l.Contains('---')) { Problem $fn "'---' inside the frontmatter at line $ln (the consumer ends the frontmatter at the first '---')"; continue }
        if ($l -match '[\x00-\x08\x0A-\x1F\x7F\u0085\u2028\u2029]') { Problem $fn "control character or line separator in frontmatter line $ln"; continue }
        if ($l.Trim() -eq '') { continue }
        if ($l -match '^[ \t]') { Problem $fn "indented or continuation line $ln (multi-line values are not allowed)"; continue }
        if ($l.StartsWith('#')) { continue }
        $m = [regex]::Match($l, '^(?<k>[A-Za-z][A-Za-z0-9_-]*)[ \t]*:(?:[ \t]+(?<v>.*))?$')
        if (-not $m.Success) { Problem $fn "malformed frontmatter line $ln"; continue }
        $k = $m.Groups['k'].Value
        if ($kv.ContainsKey($k)) { Problem $fn "duplicate key '$(Safe $k)'"; continue }
        $rawV = $m.Groups['v'].Value.Trim(" `t")
        if ($k -ceq 'tools' -or $k -ceq 'disallowedTools') {
            if ($rawV -cnotmatch $listRx) { Problem $fn "'$k' is not a strict list (A-Za-z0-9_ names separated by ', ', optional [..])" }
            else {
                # The list is shaped right; now check the TYPE the consumer resolves: a bare null/bool word is not a tool name
                # (`tools: null` means all tools) and tool names start with an uppercase letter or mcp__.
                foreach ($item in @(ToolList $rawV)) {
                    if ($yamlNullBool -contains $item.ToLowerInvariant()) { Problem $fn "'$k' item '$(Safe $item)' is a YAML null/bool word, not a tool name" }
                    elseif ($item -cnotmatch '^(?:[A-Z]|mcp__)') { Problem $fn "'$k' item '$(Safe $item)' must start with an uppercase letter or mcp__" }
                }
            }
            $kv[$k] = $rawV
        }
        elseif ($k -ceq 'maxTurns') {
            # raw value: unquoted digits only ("40" / '40' may be read as a string by the consumer)
            $why = YamlValueProblem $rawV
            if ($why) { Problem $fn "line ${ln}: $why" }
            $kv[$k] = $rawV
        }
        else {
            $why = YamlValueProblem $rawV
            if ($why) { Problem $fn "line ${ln}: $why" }
            $kv[$k] = $rawV.Trim('"').Trim("'")
        }
        if ($forbiddenKeys -contains $k.ToLowerInvariant()) { Problem $fn "forbidden key '$(Safe $k)' (agents must not set permissionMode, hooks or mcpServers)"; continue }
        foreach ($known in $knownKeys) {
            if ($k -cne $known -and $k -ieq $known) { Problem $fn "miscased key '$(Safe $k)' (expected '$known')" }
        }
    }

    $name = ''
    if (-not $kv.ContainsKey('name') -or $kv['name'] -eq '') { Problem $fn 'name missing' }
    else {
        $name = $kv['name']
        if ($name -cne $stem) { Problem $fn "name '$(Safe $name)' differs from file stem '$(Safe $stem)'" }
    }
    if (-not $kv.ContainsKey('description') -or $kv['description'] -eq '') { Problem $fn 'description missing' }

    $model = ''
    if (-not $kv.ContainsKey('model')) { Problem $fn 'model missing' }
    elseif ($models -cnotcontains $kv['model']) { Problem $fn "unknown model '$(Safe $kv['model'])' (allowed: haiku, sonnet, opus)" }
    else { $model = $kv['model'] }

    # tier cap is keyed on the file stem when name is unusable, so one defect does not hide another
    $tierName = if ($name -ne '') { $name } else { $stem }
    $cap = TierCap $tierName
    if ($cap -lt 0) { Problem $fn "name '$(Safe $tierName)' belongs to no tier (add it to lint-agents.ps1)" }
    if (-not $kv.ContainsKey('maxTurns')) { Problem $fn 'maxTurns missing' }
    elseif ($kv['maxTurns'] -notmatch '^[0-9]{1,6}$') { Problem $fn "maxTurns '$(Safe $kv['maxTurns'])' is not an integer" }
    else {
        $mt = [int]$kv['maxTurns']
        if ($mt -lt 1) { Problem $fn 'maxTurns must be >= 1' }
        elseif ($cap -ge 0 -and $mt -gt $cap) { Problem $fn "maxTurns $mt exceeds the tier cap $cap" }
    }

    if ($model -ceq 'haiku') {
        if (-not $kv.ContainsKey('effort')) { Problem $fn 'effort missing (haiku agents need effort: low)' }
        elseif ($kv['effort'] -cne 'low') { Problem $fn "effort '$(Safe $kv['effort'])' must be low for haiku agents" }
    }
    elseif ($model -ne '') {
        if (-not $kv.ContainsKey('effort')) { Problem $fn 'effort missing' }
        elseif ($efforts -cnotcontains $kv['effort']) { Problem $fn "effort '$(Safe $kv['effort'])' not in low|medium|high|xhigh" }
    }

    # read-only tiers (revisore-*, esploratore; sincronizzatore-doc edits docs and is excluded): the write tools must be
    # denied explicitly and never granted. Names are compared case-sensitively, like the consumer does.
    if ($tierName -cmatch '^revisore-[a-z0-9-]+$' -or $tierName -ceq 'esploratore') {
        $dis = @(); $granted = @()
        if ($kv.ContainsKey('disallowedTools')) { $dis = @(ToolList $kv['disallowedTools']) }
        if ($kv.ContainsKey('tools')) { $granted = @(ToolList $kv['tools']) }
        if ($dis.Count -eq 0) { Problem $fn 'read-only agent needs disallowedTools: Edit, Write, NotebookEdit' }
        else {
            foreach ($t in @('Edit', 'Write', 'NotebookEdit')) {
                if ($dis -cnotcontains $t) { Problem $fn "disallowedTools lacks $t" }
            }
        }
        if ($granted.Count -eq 0) { Problem $fn 'tools missing (a read-only agent must list its tools explicitly)' }
        else {
            foreach ($t in @('Edit', 'Write', 'NotebookEdit', 'PowerShell')) {
                if ($granted -ccontains $t) { Problem $fn "tools must not contain '$t' for a read-only agent" }
            }
        }
    }

    # The report cap must sit where a reader looks for the contract: under a `## Report...` heading (on the heading line or
    # in its section), on an explicit `Report contract:` line, or (revisore-*) on the ranked-list line. A bare mention in prose
    # does not count.
    $capRx = '(?i)at most 15 lines'
    $capOk = $false
    $inReport = $false
    $isReviewer = $tierName -cmatch '^revisore-'
    if ($end + 1 -lt $lines.Count) {
        foreach ($bl in $lines[($end + 1)..($lines.Count - 1)]) {
            if ($bl -cmatch '^## Report') { $inReport = $true; if ($bl -match $capRx) { $capOk = $true }; continue }
            if ($bl -match '^#{1,6}\s') { $inReport = $false; continue }
            if ($bl -notmatch $capRx) { continue }
            if ($inReport -or $bl -match '(?i)report contract:?\s*at most 15 lines' -or ($isReviewer -and $bl -match '(?i)ranked')) { $capOk = $true }
        }
    }
    if (-not $capOk) { Problem $fn 'body lacks the report cap ("at most 15 lines" under ## Report, on a "Report contract:" line, or on the reviewer ranked-list line)' }
}

# Rule and skill Markdown: byte check only (their structure is not an agent frontmatter).
$extraRoots = @()
if (-not $RulesDir -and $Dir.TrimEnd([char]92, '/').Equals($repoAgents, [StringComparison]::OrdinalIgnoreCase)) { $RulesDir = Join-Path $repo '.claude/rules' }
if (-not $SkillsDir -and $Dir.TrimEnd([char]92, '/').Equals($repoAgents, [StringComparison]::OrdinalIgnoreCase)) { $SkillsDir = Join-Path $repo '.claude/skills' }
if ($RulesDir) { $extraRoots += $RulesDir }
if ($SkillsDir) { $extraRoots += $SkillsDir }
foreach ($root in $extraRoots) {
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { Problem '(dir)' 'rules/skills directory not found'; continue }
    try { $mds = @(Get-ChildItem -LiteralPath $root -Filter '*.md' -File -Recurse | Sort-Object FullName) }
    catch { Problem '(dir)' 'cannot list a rules/skills directory'; continue }
    foreach ($m in $mds) {
        $rel = $m.FullName.Substring([IO.Path]::GetFullPath($root).TrimEnd([char]92, '/').Length).TrimStart([char]92, '/')
        $label = (Split-Path -Leaf $root) + '/' + $rel
        if ($m.Length -gt $MaxBytes) { Problem $label "file larger than $($MaxBytes / 1KB) KB"; continue }
        try { $mb = [IO.File]::ReadAllBytes($m.FullName) } catch { Problem $label 'cannot be read'; continue }
        $cb = ControlByteProblem $mb
        if ($cb) { Problem $label $cb }
    }
}

if ($problems.Count -eq 0) { Write-Output 'AGENTS OK'; exit 0 }
Write-Output 'AGENTS FAIL'
foreach ($p in $problems) { Write-Output $p }
exit 1
