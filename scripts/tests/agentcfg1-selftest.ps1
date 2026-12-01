<#
.SYNOPSIS
  Self-test of scripts/lint-agents.ps1 (AGENTCFG1). Every case runs on THROWAWAY agent files under %TEMP%; the real agents dir
  is only read (cases repo-ok, default-args, repo-red copy it first). No real agent is launched, nothing outside %TEMP% is written.
  Prints PASS/FAIL per case, "ALL PASS" / exit 0, or "FAILED n" / exit 1.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$lint = Join-Path $repo 'scripts/lint-agents.ps1'
$realAgents = Join-Path $repo '.claude/agents'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Lint([string[]]$a, [string]$cwd = '') {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    if ($cwd) { Push-Location -LiteralPath $cwd }
    try {
        $o = @(& powershell -NoProfile -File $lint @a 2>&1 | ForEach-Object { "$_" })
        return @{ Code = $LASTEXITCODE; Text = ($o -join "`n") }
    }
    finally { if ($cwd) { Pop-Location }; $ErrorActionPreference = $p }
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-agentcfg1-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$script:n = 0
function NewDir([string]$suffix = '') {
    $script:n++
    $d = Join-Path $tmp ("d{0}{1}" -f $script:n, $suffix)
    New-Item -ItemType Directory -Path $d | Out-Null
    return $d
}
function AgentText([string]$name, [string]$model = 'sonnet', [string]$effort = 'high', [string]$maxTurns = '60', [string]$body = "Do the work.`n`n## Report (at most 15 lines)`nfiles`n", [string]$tools = 'Read, Grep', [string]$dis = 'auto', [string]$extra = '') {
    $h = "---`nname: $name`ndescription: A test agent.`nmodel: $model`n"
    if ($effort -ne '') { $h += "effort: $effort`n" }
    if ($maxTurns -ne '') { $h += "maxTurns: $maxTurns`n" }
    if ($dis -eq 'auto') { $dis = $(if ($name -cmatch '^(revisore-|esploratore$)') { 'Edit, Write, NotebookEdit' } else { '' }) }
    if ($tools -ne '') { $h += "tools: $tools`n" }
    if ($dis -ne '') { $h += "disallowedTools: $dis`n" }
    return $h + $extra + "---`n`n" + $body
}
function PutAgent([string]$dir, [string]$stem, [string]$text, [bool]$bom = $false) {
    $bytes = $utf8.GetBytes($text)
    if ($bom) { $bytes = [byte[]](0xEF, 0xBB, 0xBF) + $bytes }
    [IO.File]::WriteAllBytes((Join-Path $dir ($stem + '.md')), $bytes)
}
function One([string]$stem, [string]$text, [bool]$bom = $false) { $d = NewDir; PutAgent $d $stem $text $bom; return (Lint @('-Dir', $d)) }
function Fails($r, [string]$rx) { return ($r.Code -eq 1 -and $r.Text -match '^AGENTS FAIL' -and $r.Text -match $rx) }

try {
    # ---- production: real repo agents dir
    $r = Lint @('-Dir', $realAgents)
    Check 'repo-ok: real .claude/agents passes' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    $r = Lint @() $repo
    Check 'default-args: no arguments from repo root' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    $other = NewDir
    $r = Lint @() $other
    Check 'default-args: default dir is repo-relative, not cwd-relative' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    # Case-insensitive paths are a Windows file-system property; on Linux/macOS (cloud sessions) the upper-cased path does not exist.
    if ($env:OS -eq 'Windows_NT') {
        $r = Lint @('-Dir', $realAgents.ToUpperInvariant())
        Check 'case-insensitive: upper-cased -Dir path' ($r.Code -eq 0) $r.Text
    }

    # ---- repo-red: the pre-AGENTCFG1 state (copy of the real dir with the old values) must fail naming each agent
    $red = NewDir
    Copy-Item -Path (Join-Path $realAgents '*.md') -Destination $red
    $edit = {
        param([string]$stem, [scriptblock]$fn)
        $p = Join-Path $red ($stem + '.md')
        $t = [IO.File]::ReadAllText($p, $utf8)
        [IO.File]::WriteAllText($p, (& $fn $t), $utf8)
    }
    & $edit 'implementatore-dotnet' { param($t) $t -replace '(?m)^maxTurns: \d+', 'maxTurns: 81' }
    & $edit 'implementatore-pannello-script' { param($t) $t -replace '(?m)^maxTurns: \d+', 'maxTurns: 81' }
    & $edit 'esploratore' { param($t) ($t -replace '(?m)^maxTurns: \d+', 'maxTurns: 25') -replace '(?m)^effort:.*\r?\n', '' }
    & $edit 'sincronizzatore-doc' { param($t) ($t -replace '(?m)^maxTurns:.*\r?\n', '') -replace '(?m)^effort:.*\r?\n', '' }
    $r = Lint @('-Dir', $red)
    Check 'repo-red: old state fails naming dotnet, pannello, esploratore, sincronizzatore-doc' ((Fails $r 'implementatore-dotnet\.md') -and $r.Text -match 'implementatore-pannello-script\.md' -and $r.Text -match 'esploratore\.md' -and $r.Text -match 'sincronizzatore-doc\.md') $r.Text
    Check 'repo-red: untouched agents are not named' ($r.Text -notmatch 'revisore-') $r.Text

    # ---- baseline + low cap
    $r = One 'implementatore-x' (AgentText 'implementatore-x')
    Check 'baseline: valid agent passes' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '1')
    Check 'cap-low: maxTurns 1 passes (a low cap is always allowed)' ($r.Code -eq 0) $r.Text
    $r = One 'esploratore' (AgentText 'esploratore' 'haiku' 'low' '20')
    Check 'cap-edge: exactly the tier cap passes' ($r.Code -eq 0) $r.Text

    # ---- usage / unreadable
    $r = Lint @('-Dir', (Join-Path $tmp 'does-not-exist'))
    Check 'missing-dir: exit 2' ($r.Code -eq 2) $r.Text
    $filePath = Join-Path $tmp 'afile.txt'; [IO.File]::WriteAllText($filePath, 'x', $utf8)
    $r = Lint @('-Dir', $filePath)
    Check 'dir-is-file: exit 2' ($r.Code -eq 2) $r.Text
    $r = Lint @('--bogus')
    Check 'wrong-arg: unknown argument exit 2' ($r.Code -eq 2) $r.Text
    $r = Lint @('-Dir', "bad`0path")
    Check 'bad-path: NUL in -Dir exits 2 without crash' ($r.Code -eq 2) $r.Text
    $d = NewDir
    $r = Lint @('-Dir', $d)
    Check 'empty-dir: no agent files fails closed' (Fails $r 'no agent files') $r.Text
    $d = NewDir; [IO.File]::WriteAllBytes((Join-Path $d 'implementatore-x.md'), [byte[]]@())
    $r = Lint @('-Dir', $d)
    Check 'empty-file: FAIL, no crash' (Fails $r 'implementatore-x\.md: file is empty') $r.Text
    $r = One 'implementatore-x' "   `n`n"
    Check 'blank-file: FAIL, no crash' (Fails $r 'frontmatter missing') $r.Text

    # ---- hostile
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '81')
    Check 'over-cap: implementer 81 > 80' (Fails $r 'maxTurns 81 exceeds the tier cap 80') $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '61')
    Check 'over-cap-reviewer: 61 > 60' (Fails $r 'exceeds the tier cap 60') $r.Text
    $r = One 'scrittore-test' (AgentText 'scrittore-test' 'opus' 'high' '41')
    Check 'retired-tier: scrittore-test (merged into implementatore-dotnet, process v2) belongs to no tier' (Fails $r 'belongs to no tier') $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'opus' 'xhigh' '60' "A ranked list of findings. Report contract: at most 15 lines.`n")
    Check 'effort-xhigh: allowed for opus (DEC-031)' ($r.Code -eq 0) $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'opus' 'max' '60' "A ranked list of findings. Report contract: at most 15 lines.`n")
    Check 'effort-max: refused' (Fails $r "effort 'max' not in") $r.Text
    $r = One 'sincronizzatore-doc' (AgentText 'sincronizzatore-doc' 'haiku' 'low' '21')
    Check 'over-cap-scout: 21 > 20' (Fails $r 'exceeds the tier cap 20') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' 'lots')
    Check 'nan: non-numeric maxTurns' (Fails $r 'is not an integer') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '-5')
    Check 'nan-negative: -5 is not an integer' (Fails $r 'is not an integer') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '99999999999999999999')
    Check 'nan-huge: overflow digits fail, no crash' (Fails $r 'is not an integer') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '0')
    Check 'zero: maxTurns 0 rejected' (Fails $r 'maxTurns must be >= 1') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '')
    Check 'no-cap: missing maxTurns' (Fails $r 'maxTurns missing') $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace "model: sonnet`n", "model: sonnet`nmodel: opus`n")
    Check 'dup-key: duplicate model key' (Fails $r "duplicate key 'model'") $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'gpt5')
    Check 'bad-model: unknown model' (Fails $r "unknown model 'gpt5'") $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'Sonnet')
    Check 'bad-model-case: Sonnet is not sonnet' (Fails $r 'unknown model') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-y')
    Check 'name-mismatch: name differs from file stem' (Fails $r 'differs from file stem') $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace "(?s)---\n\n.*", "`n")
    Check 'unterminated: frontmatter without closing ---' (Fails $r 'not closed') $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace '^---', 'name: x')
    Check 'no-open: body-only file' (Fails $r 'frontmatter missing') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' '')
    Check 'effort-missing: sonnet agent without effort' (Fails $r 'effort missing') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'extreme')
    Check 'effort-bad: unknown effort value' (Fails $r 'not in low\|medium\|high') $r.Text
    $r = One 'esploratore' (AgentText 'esploratore' 'haiku' '' '20')
    Check 'haiku-no-effort: haiku needs effort low' (Fails $r 'effort missing') $r.Text
    $r = One 'esploratore' (AgentText 'esploratore' 'haiku' 'high' '20')
    Check 'haiku-high: haiku with effort high' (Fails $r 'must be low for haiku') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' "No contract here.`n")
    Check 'no-report-cap: body without the 15-line cap' (Fails $r 'report cap') $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' "A ranked list of findings. Report contract: at most 15 lines.`n")
    Check 'reviewer-ranked-list: ranked-list line carrying the cap accepted for revisore-*' ($r.Code -eq 0) $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' "Findings as a ranked list.`n")
    Check 'ranked-without-cap: ranked-list wording alone is not the cap' (Fails $r 'report cap') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' "Findings as a ranked list, at most 15 lines.`n")
    Check 'ranked-list-implementer: the ranked-list line only counts for revisore-*' (Fails $r 'report cap') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' "We keep notes of at most 15 lines in the scratch file when useful.`n")
    Check 'cap-in-prose: the phrase inside ordinary prose is not the report cap' (Fails $r 'report cap') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' "## Report`nSummarise.`n`n## Notes`nat most 15 lines of notes`n")
    Check 'cap-other-section: cap under a different heading is not the report cap' (Fails $r 'report cap') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' "## Report back`nAt most 15 lines.`n")
    Check 'cap-section-line: cap on a line under a ## Report heading passes' ($r.Code -eq 0) $r.Text
    $r = One 'esploratore' (AgentText 'esploratore' 'haiku' 'low' '20' "- Answer format: paths. Report contract: at most 15 lines; longer lists go to a file.`n")
    Check 'scout-contract-line: bullet with the Report contract label passes' ($r.Code -eq 0) $r.Text
    $r = One 'wizard' (AgentText 'wizard')
    Check 'unknown-tier: name outside every tier fails closed' (Fails $r 'belongs to no tier') $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace 'model: sonnet', 'model sonnet')
    Check 'malformed-line: line without colon' (Fails $r 'malformed frontmatter line') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' "sonnet`nmaxTurns: 1" 'high' '60')
    Check 'inject-key: value cannot smuggle a second key' (Fails $r "duplicate key 'maxTurns'|unknown model") $r.Text

    # ---- key strictness (the consumer is case-sensitive), forbidden keys, read-only tiers
    $rep = "Do it.`n`n## Report (at most 15 lines)`n"
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace 'maxTurns: 60', 'MaxTurns: 60')
    Check 'miscased-key: MaxTurns is not maxTurns' (Fails $r "miscased key 'MaxTurns'") $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace 'model: sonnet', 'Model: sonnet')
    Check 'miscased-key: Model is not model' (Fails $r "miscased key 'Model'") $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace 'effort: high', 'Effort: high')
    Check 'miscased-key: Effort is not effort' (Fails $r "miscased key 'Effort'") $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace 'tools: Read', 'Tools: Read')
    Check 'miscased-key: Tools is not tools' (Fails $r "miscased key 'Tools'") $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' $rep 'Read, Grep' '' "permissionMode: bypassPermissions`n")
    Check 'bad-key-permissionMode: forbidden' (Fails $r "forbidden key 'permissionMode'") $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' $rep 'Read, Grep' '' "hooks: x`n")
    Check 'bad-key-hooks: forbidden' (Fails $r "forbidden key 'hooks'") $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' $rep 'Read, Grep' '' "mcpServers: x`n")
    Check 'bad-key-mcpServers: forbidden' (Fails $r "forbidden key 'mcpServers'") $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' $rep 'Read, Grep' '' "PermissionMode: x`n")
    Check 'bad-key-miscased: PermissionMode is forbidden too' (Fails $r "forbidden key 'PermissionMode'") $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' $rep 'Read, Grep' '')
    Check 'ro-missing-disallowed: reviewer without disallowedTools' (Fails $r 'revisore-x\.md: read-only agent needs disallowedTools') $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' $rep 'Read, Grep' 'Edit, Write')
    Check 'ro-missing-disallowed: NotebookEdit missing from disallowedTools' (Fails $r 'disallowedTools lacks NotebookEdit') $r.Text
    $r = One 'esploratore' (AgentText 'esploratore' 'haiku' 'low' '20' $rep 'Read, Grep' '')
    Check 'ro-missing-disallowed: scout without disallowedTools' (Fails $r 'esploratore\.md: read-only agent needs disallowedTools') $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' $rep 'Read, Write, Grep')
    Check 'ro-has-write: reviewer tools list Write' (Fails $r "tools must not contain 'Write'") $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' $rep 'Read, Edit')
    Check 'ro-has-write: reviewer tools list Edit' (Fails $r "tools must not contain 'Edit'") $r.Text
    $r = One 'esploratore' (AgentText 'esploratore' 'haiku' 'low' '20' $rep 'Read, Bash, PowerShell')
    Check 'ro-has-write: scout tools list PowerShell' (Fails $r "tools must not contain 'PowerShell'") $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' $rep '')
    Check 'ro-no-tools: absent tools means every tool, fails closed' (Fails $r 'tools missing') $r.Text
    $r = One 'revisore-x' (AgentText 'revisore-x' 'sonnet' 'high' '40' $rep 'Read, Grep' 'edit, write, notebookedit')
    Check 'ro-case: disallowedTools names are compared case-sensitively' (Fails $r 'disallowedTools lacks') $r.Text
    $r = One 'sincronizzatore-doc' (AgentText 'sincronizzatore-doc' 'haiku' 'low' '20' "## Report back`nAt most 15 lines.`n" 'Read, Edit, Grep, Bash' '')
    Check 'ro-excluded: sincronizzatore-doc may edit (not a read-only tier)' ($r.Code -eq 0) $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' $rep 'Read, Edit, Write, PowerShell' '')
    Check 'ro-excluded: implementers keep write tools' ($r.Code -eq 0) $r.Text

    # ---- strict YAML subset: the consumer ends the frontmatter at the FIRST '---' anywhere and parses the block as full YAML,
    # so the line-based lint accepts only plain `key: value` lines and rejects everything else (fail closed)
    function Mut([string]$stem, [string]$from, [string]$to) {
        $base = $(if ($stem -cmatch '^revisore-') { AgentText $stem 'sonnet' 'high' '40' } else { AgentText $stem })
        $t = $base.Replace($from, $to)
        if ($t -ceq $base) { throw "Mut: pattern not found: $from" }
        return (One $stem $t)
    }
    $dsc = 'description: A test agent.'
    $r = Mut 'implementatore-x' $dsc 'description: Read-only --- strict'
    Check 'dash-in-value: --- inside a value ends the consumer frontmatter early' (Fails $r "'---' inside the frontmatter at line 3") $r.Text
    $r = Mut 'implementatore-x' 'maxTurns: 60' 'maxTurns: 60---'
    Check 'dash-in-value: --- glued to the end of a value' (Fails $r "'---' inside the frontmatter") $r.Text
    $r = Mut 'implementatore-x' $dsc "# note --- x`n$dsc"
    Check 'dash-in-comment: --- inside a comment line still ends the consumer frontmatter' (Fails $r "'---' inside the frontmatter") $r.Text
    $r = Mut 'implementatore-x' $dsc "description: A test`n  agent."
    Check 'indent-continuation: indented line after a value' (Fails $r 'indented or continuation line 4') $r.Text
    $r = Mut 'implementatore-x' $dsc "description: |`n  text"
    Check 'block-scalar: description: | with an indented body' (Fails $r 'indented or continuation line|starts with') $r.Text
    $r = Mut 'implementatore-x' $dsc "description: >`n  text"
    Check 'block-scalar-folded: description: > with an indented body' (Fails $r 'indented or continuation line|starts with') $r.Text
    $r = Mut 'implementatore-x' $dsc "description: A test`n`tagent."
    Check 'tab-indent: tab-indented continuation line' (Fails $r 'indented or continuation line') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: A test #agent'
    Check 'yaml-comment: " #" in a plain value' (Fails $r 'YAML comment') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: #only a comment'
    Check 'yaml-comment-only: value that is only a comment' (Fails $r 'YAML comment|starts with') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: &a A test agent.'
    Check 'anchor: value starting with &' (Fails $r "starts with '&'") $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: *a'
    Check 'alias: value starting with *' (Fails $r "starts with '\*'") $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: {a: b}'
    Check 'flow-map: value starting with {' (Fails $r "starts with '\{'") $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: !!str A test agent.'
    Check 'tag: value starting with !' (Fails $r "starts with '!'") $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: [a, b]'
    Check 'flow-seq: description as a flow sequence' (Fails $r 'starts with') $r.Text
    $r = Mut 'implementatore-x' 'maxTurns: 60' 'maxTurns:60'
    Check 'colon-no-space: key:value without a space is not a mapping entry' (Fails $r 'malformed frontmatter line') $r.Text
    $r = Mut 'implementatore-x' $dsc "description: a`rmaxTurns: 1"
    Check 'lone-cr: a bare CR splits lines for a YAML parser' (Fails $r 'control character') $r.Text
    $r = Mut 'implementatore-x' $dsc ('description: a' + [char]0x2028 + 'maxTurns: 1')
    Check 'unicode-linebreak: U+2028 inside the frontmatter' (Fails $r 'control character') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: "A test agent." tail'
    Check 'quote-trailing: closing quote followed by text' (Fails $r 'quoted value') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: "A test'
    Check 'quote-open: unterminated double quote' (Fails $r 'quoted value') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: "A \"test\" agent."'
    Check 'quote-escape: backslash escapes are outside the subset' (Fails $r 'quoted value') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: "A test agent." # trailing comment'
    Check 'quote-comment: comment after a quoted value' (Fails $r 'quoted value') $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: "A test: agent # fine in quotes."'
    Check 'quote-ok: simple quoted value may hold ": " and "#"' ($r.Code -eq 0) $r.Text
    $r = Mut 'implementatore-x' $dsc "# a note line`n$dsc`n`n"
    Check 'comment-line-ok: whole-line comment and blank line stay accepted' ($r.Code -eq 0) $r.Text
    $r = Mut 'implementatore-x' $dsc 'description: issue#5 and a-b (c), d/e'
    Check 'plain-ok: # without a leading space, dashes, parens, commas accepted' ($r.Code -eq 0) $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, Grep,'
    Check 'tools-trailing-comma: trailing comma' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, Grep # c'
    Check 'tools-comment: YAML comment after the list' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read,Grep'
    Check 'tools-no-space: items must be separated by ", "' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, , Grep'
    Check 'tools-empty-item: empty item' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: [Read, Grep'
    Check 'tools-bracket-open: unbalanced [' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: "Read, Grep"'
    Check 'tools-quoted: quoted list is outside the subset' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Bash(git status)'
    Check 'tools-pattern: parenthesised pattern is outside the subset' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools:'
    Check 'tools-empty: empty tools value (YAML null = all tools)' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: [Read, Grep]'
    Check 'tools-brackets-ok: [A, B] accepted' ($r.Code -eq 0) $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, mcp__srv__tool_1'
    Check 'tools-underscore-ok: MCP-style names accepted' ($r.Code -eq 0) $r.Text
    $r = Mut 'revisore-x' 'disallowedTools: Edit, Write, NotebookEdit' 'disallowedTools: Edit, Write, NotebookEdit,'
    Check 'dis-trailing-comma: disallowedTools trailing comma' (Fails $r "'disallowedTools' is not a strict list") $r.Text
    $r = Mut 'revisore-x' 'disallowedTools: Edit, Write, NotebookEdit' 'disallowedTools: Edit, Write, NotebookEdit # c'
    Check 'dis-comment: disallowedTools with a YAML comment' (Fails $r "'disallowedTools' is not a strict list") $r.Text
    # tools/disallowedTools items: YAML resolves bare null/bool words to non-strings (`tools: null` = all tools), and tool
    # names start with an uppercase letter (or mcp__), so lower-case words are rejected too
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: null'
    Check 'tools-null: tools: null (YAML null = all tools)' (Fails $r "'tools' item 'null' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Null'
    Check 'tools-Null: tools: Null' (Fails $r "'tools' item 'Null' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: NULL'
    Check 'tools-NULL: tools: NULL' (Fails $r "'tools' item 'NULL' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: [null]'
    Check 'tools-bracket-null: tools: [null]' (Fails $r "'tools' item 'null' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: true'
    Check 'tools-true: tools: true' (Fails $r "'tools' item 'true' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, False'
    Check 'tools-False: a bool item after a valid one' (Fails $r "'tools' item 'False' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Yes'
    Check 'tools-Yes: Yes resolves to bool in YAML 1.1' (Fails $r "'tools' item 'Yes' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, ON'
    Check 'tools-ON: ON resolves to bool in YAML 1.1' (Fails $r "'tools' item 'ON' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, N'
    Check 'tools-N: N resolves to bool in YAML 1.1' (Fails $r "'tools' item 'N' is a YAML null/bool") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: ~'
    Check 'tools-tilde: ~ is YAML null' (Fails $r "'tools' is not a strict list") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: read, grep'
    Check 'tools-lowercase: item must start with an uppercase letter or mcp__' (Fails $r "'tools' item 'read' must start with") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, mcp_x'
    Check 'tools-mcp-single-underscore: only mcp__ prefix is exempt' (Fails $r "'tools' item 'mcp_x' must start with") $r.Text
    $r = Mut 'revisore-x' 'disallowedTools: Edit, Write, NotebookEdit' 'disallowedTools: null'
    Check 'dis-null: disallowedTools: null' (Fails $r "'disallowedTools' item 'null' is a YAML null/bool") $r.Text
    $r = Mut 'revisore-x' 'disallowedTools: Edit, Write, NotebookEdit' 'disallowedTools: edit, write, notebookedit'
    Check 'dis-lowercase: lower-case disallowedTools items' (Fails $r "'disallowedTools' item 'edit' must start with") $r.Text
    $r = Mut 'implementatore-x' 'tools: Read, Grep' 'tools: Read, mcp__srv__tool'
    Check 'tools-mcp-ok: mcp__ names still accepted' ($r.Code -eq 0) $r.Text
    # maxTurns must be unquoted digits: the consumer may read "40" as a string, not a number
    $r = Mut 'implementatore-x' 'maxTurns: 60' 'maxTurns: "40"'
    Check 'maxturns-quoted-dq: maxTurns: "40"' (Fails $r 'maxTurns .* is not an integer') $r.Text
    $r = Mut 'implementatore-x' 'maxTurns: 60' "maxTurns: '40'"
    Check 'maxturns-quoted-sq: maxTurns: ''40''' (Fails $r 'maxTurns .* is not an integer') $r.Text
    $r = Mut 'implementatore-x' 'maxTurns: 60' 'maxTurns: 40'
    Check 'maxturns-plain-ok: unquoted 40 accepted' ($r.Code -eq 0) $r.Text
    $r = Mut 'implementatore-x' 'maxTurns: 60' "maxTurns: 6`n  0"
    Check 'maxturns-continuation: maxTurns followed by an indented 0' (Fails $r 'indented or continuation line') $r.Text
    $r = Mut 'implementatore-x' 'maxTurns: 60' "maxTurns: 60`n  0"
    Check 'maxturns-continuation-60: maxTurns 60 followed by indented 0 (consumer reads "60 0")' (Fails $r 'indented or continuation line') $r.Text

    # ---- odd input
    $r = One 'implementatore-x' (AgentText 'implementatore-x') $true
    Check 'bom: UTF-8 BOM before the frontmatter' ($r.Code -eq 0) $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace "`n", "`r`n")
    Check 'crlf: CRLF line endings' ($r.Code -eq 0) $r.Text
    $r = One 'implementatore-x' ((AgentText 'implementatore-x') -replace "`n", "`r`n") $true
    Check 'bom-crlf: both together' ($r.Code -eq 0) $r.Text
    $d = NewDir
    [IO.File]::WriteAllBytes((Join-Path $d 'implementatore-x.md'), [byte[]]((@($utf8.GetBytes((AgentText 'implementatore-x'))) + @([byte]0, [byte]65))))
    $r = Lint @('-Dir', $d)
    Check 'nul: NUL byte in file' (Fails $r 'contains a NUL byte') $r.Text
    $big = AgentText 'implementatore-x' 'sonnet' 'high' '60' ("Do the work. at most 15 lines`n" + ('x' * 1048576))
    $r = One 'implementatore-x' $big
    Check 'big: 1 MB file fails on size, no crash' (Fails $r 'larger than') $r.Text
    $long = AgentText 'implementatore-x' 'sonnet' 'high' '60' ("## Report (at most 15 lines)`n" + ('y' * 100000))
    $r = One 'implementatore-x' $long
    Check 'long-body: 100 KB body within the cap passes' ($r.Code -eq 0) $r.Text
    $uni = NewDir ('-' + [char]0x00FC + 'n' + [char]0x00EF + '-' + [char]0x65E5 + [char]0x672C)
    PutAgent $uni 'implementatore-x' (AgentText 'implementatore-x')
    $r = Lint @('-Dir', $uni)
    Check 'unicode: non-ASCII directory name' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    $d = NewDir
    $uname = 'implementatore-' + [char]0x00FC
    PutAgent $d $uname (AgentText $uname)
    $r = Lint @('-Dir', $d)
    Check 'unicode: non-ASCII file name fails tier, no crash, no raw echo' ((Fails $r 'belongs to no tier') -and $r.Text -notmatch [string][char]0x00FC) $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' ("so" + [string][char]0x00E9 + [string][char]7 + "nnet"))
    Check 'control-chars: control character in a value is rejected, never echoed' ((Fails $r 'control character') -and $r.Text -notmatch '[\x00-\x08\x0B-\x1F]') $r.Text
    # ORDINE2A: a path written as \t / \b in a heredoc became TAB / BACKSPACE in two agent bodies; the lint must reject raw control bytes anywhere.
    $okBody = "Review in %USERPROFILE%" + [char]92 + ".claude" + [char]92 + "tools" + [char]92 + "sessions" + [char]92 + "briefs.`n`n## Report (at most 15 lines)`nfiles`n"
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' $okBody)
    Check 'ctl-bytes green: a literal backslash path in the body passes' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' ("Review in .claude" + [char]8 + "riefs.`n`n## Report (at most 15 lines)`nfiles`n"))
    Check 'ctl-bytes red: BACKSPACE (0x08) in the body fails with line number, byte not echoed' ((Fails $r 'control byte 0x08 at line \d+') -and $r.Text -notmatch '[\x00-\x08\x0B-\x1F]') $r.Text
    $r = One 'implementatore-x' (AgentText 'implementatore-x' 'sonnet' 'high' '60' ("Review in .claude" + [char]9 + "ools.`n`n## Report (at most 15 lines)`nfiles`n"))
    Check 'ctl-bytes red: TAB (0x09) in the body fails' (Fails $r 'control byte 0x09 at line \d+') $r.Text
    $d = NewDir; $rd = NewDir; $sd = NewDir
    PutAgent $d 'implementatore-x' (AgentText 'implementatore-x')
    [IO.File]::WriteAllText((Join-Path $rd 'a.md'), "clean rule`n", $utf8)
    New-Item -ItemType Directory -Path (Join-Path $sd 'sk') | Out-Null
    [IO.File]::WriteAllText((Join-Path $sd 'sk/SKILL.md'), "clean skill`n", $utf8)
    $r = Lint @('-Dir', $d, '-RulesDir', $rd, '-SkillsDir', $sd)
    Check 'ctl-bytes green: clean rules and skills dirs pass' ($r.Code -eq 0 -and $r.Text -eq 'AGENTS OK') $r.Text
    [IO.File]::WriteAllText((Join-Path $rd 'b.md'), ("bad " + [char]8 + " rule`n"), $utf8)
    $r = Lint @('-Dir', $d, '-RulesDir', $rd, '-SkillsDir', $sd)
    Check 'ctl-bytes red: BACKSPACE in a rules file fails and names it' (Fails $r 'b\.md: control byte 0x08') $r.Text
    [IO.File]::WriteAllText((Join-Path $sd 'sk/SKILL.md'), ("bad`t skill`n"), $utf8)
    Remove-Item -LiteralPath (Join-Path $rd 'b.md')
    $r = Lint @('-Dir', $d, '-RulesDir', $rd, '-SkillsDir', $sd)
    Check 'ctl-bytes red: TAB in a nested skills file fails' (Fails $r 'sk[\\/]SKILL\.md: control byte 0x09') $r.Text
    $r = Lint @('-Dir', $d, '-RulesDir', (Join-Path $tmp 'nope'))
    Check 'ctl-bytes: missing rules dir fails closed' (Fails $r 'rules/skills directory not found') $r.Text
    $d = NewDir
    PutAgent $d 'implementatore-x' (AgentText 'implementatore-x')
    [IO.File]::WriteAllText((Join-Path $d 'notes.txt'), 'not an agent', $utf8)
    $r = Lint @('-Dir', $d)
    Check 'non-md ignored: only *.md files are agents' ($r.Code -eq 0) $r.Text
    $d = NewDir
    PutAgent $d 'implementatore-x' (AgentText 'implementatore-x')
    PutAgent $d 'implementatore-y' (AgentText 'implementatore-y' 'sonnet' 'high' '99')
    $r = Lint @('-Dir', $d)
    Check 'multi-file: one bad file among good ones is named, the good one is not' ((Fails $r 'implementatore-y\.md') -and $r.Text -notmatch 'implementatore-x\.md') $r.Text
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails -gt 0) { Write-Output "FAILED $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
