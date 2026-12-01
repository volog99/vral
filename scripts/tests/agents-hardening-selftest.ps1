<#
.SYNOPSIS
  Self-test of the AGENTS1 hardening of .claude/agents/*.md (BESTPRACT1 rows 18, 23, 31; rows 19 and 20 are not applied
  because scripts/lint-agents.ps1 forbids the permissionMode and hooks keys, see docs/process/AGENT-CONFIG.md).
  The real agents dir is only read; the hostile cases of the frontmatter reader run on throwaway files under %TEMP%.
  Prints PASS/FAIL per case, "ALL PASS" / exit 0, or "FAILED n" / exit 1.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$agents = Join-Path $repo '.claude/agents'
$lint = Join-Path $repo 'scripts/lint-agents.ps1'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

# Returns an ordinal hashtable of the frontmatter keys, or $null when the file is not a well-formed frontmatter
# (missing/unclosed ---, NUL byte, duplicate key, malformed line, over 256 KB): every assert on $null fails (fail closed).
function Front([string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
    $fi = Get-Item -LiteralPath $path
    if ($fi.Length -eq 0 -or $fi.Length -gt 256KB) { return $null }
    $bytes = [IO.File]::ReadAllBytes($fi.FullName)
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { return $null }
    $text = $utf8.GetString($bytes)
    if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF) { $text = $text.Substring(1) }
    $lines = $text -split "`r?`n"
    if ($lines[0].TrimEnd() -ne '---') { return $null }
    $end = -1
    for ($i = 1; $i -lt $lines.Count; $i++) { if ($lines[$i].TrimEnd() -eq '---') { $end = $i; break } }
    if ($end -lt 0) { return $null }
    $kv = New-Object System.Collections.Hashtable ([StringComparer]::Ordinal)
    for ($i = 1; $i -lt $end; $i++) {
        $l = $lines[$i]
        if ($l.Trim() -eq '' -or $l.StartsWith('#')) { continue }
        $m = [regex]::Match($l, '^(?<k>[A-Za-z][A-Za-z0-9_-]*):(?:[ ]+(?<v>.*))?$')
        if (-not $m.Success) { return $null }
        $k = $m.Groups['k'].Value
        if ($kv.ContainsKey($k)) { return $null }
        $kv[$k] = $m.Groups['v'].Value.Trim()
    }
    return $kv
}
function ListOf([string]$v) { @($v -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }) }
function Agent([string]$stem) { return (Front (Join-Path $agents ($stem + '.md'))) }

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-agents1-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    # ---- row 18: revisore-codice has no memory scope (read-only agent, no planted-memory channel)
    $rc = Agent 'revisore-codice'
    Check 'row18: revisore-codice frontmatter parses' ($null -ne $rc)
    Check 'row18: revisore-codice has no memory key' ($null -ne $rc -and -not $rc.ContainsKey('memory')) $(if ($rc) { "memory=$($rc['memory'])" })

    # ---- row 23: implementers preload the gate-rosso skill, and the skill exists under that name
    foreach ($stem in @('implementatore-dotnet', 'implementatore-pannello-script')) {
        $a = Agent $stem
        $sk = @(); if ($null -ne $a -and $a.ContainsKey('skills')) { $sk = ListOf $a['skills'] }
        Check "row23: $stem preloads skills: gate-rosso" ($sk -ccontains 'gate-rosso') "skills=$($sk -join ',')"
    }
    $skill = Front (Join-Path $repo '.claude/skills/gate-rosso/SKILL.md')
    Check 'row23: .claude/skills/gate-rosso/SKILL.md declares name gate-rosso' ($null -ne $skill -and $skill['name'] -ceq 'gate-rosso')

    # ---- row 31: esploratore is delegated to proactively
    $ex = Agent 'esploratore'
    Check 'row31: esploratore description says use proactively' ($null -ne $ex -and $ex['description'] -match '(?i)\buse proactively\b') $(if ($ex) { $ex['description'] })

    # ---- no loosening: read-only agents keep exactly their tools and deny the write tools
    foreach ($stem in @('revisore-codice', 'revisore-sicurezza', 'esploratore')) {
        $a = Agent $stem
        $tools = @(); $dis = @()
        if ($null -ne $a) { $tools = ListOf $a['tools']; $dis = ListOf $a['disallowedTools'] }
        Check "readonly: $stem tools are exactly Read, Grep, Glob, Bash" (($tools -join ',') -ceq 'Read,Grep,Glob,Bash') ($tools -join ',')
        Check "readonly: $stem denies Edit, Write, NotebookEdit" (($dis -ccontains 'Edit') -and ($dis -ccontains 'Write') -and ($dis -ccontains 'NotebookEdit')) ($dis -join ',')
    }

    # ---- rows 19/20 not applied: the lint policy forbids permissionMode/hooks, and the whole roster still passes it
    foreach ($f in @(Get-ChildItem -LiteralPath $agents -Filter '*.md' -File)) {
        $a = Front $f.FullName
        Check "policy: $($f.Name) sets neither permissionMode nor hooks" ($null -ne $a -and -not $a.ContainsKey('permissionMode') -and -not $a.ContainsKey('hooks'))
    }
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File $lint -Dir $agents 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE; $ErrorActionPreference = $p
    Check 'lint: scripts/lint-agents.ps1 prints AGENTS OK on the real agents dir' ($code -eq 0 -and ($o -join "`n") -ceq 'AGENTS OK') ($o -join ' | ')

    # ---- hostile pass of the frontmatter reader (throwaway files): malformed input never satisfies an assert
    function Put([string]$name, [byte[]]$bytes) { $pth = Join-Path $tmp $name; [IO.File]::WriteAllBytes($pth, $bytes); return $pth }
    $good = "---`nname: x`ndescription: Use proactively.`nskills: gate-rosso`n---`nbody`n"
    Check 'hostile: well-formed control file parses' ($null -ne (Front (Put 'ok.md' $utf8.GetBytes($good))))
    $crlf = $good -replace "`n", "`r`n"
    $bomBytes = [byte[]](0xEF, 0xBB, 0xBF) + $utf8.GetBytes($crlf)
    Check 'hostile: BOM + CRLF still parse' ($null -ne (Front (Put 'bom.md' $bomBytes)))
    Check 'hostile: malformed (no closing ---) is rejected' ($null -eq (Front (Put 'open.md' $utf8.GetBytes("---`nname: x`nskills: gate-rosso`n"))))
    Check 'hostile: malformed (indented hooks block) is rejected' ($null -eq (Front (Put 'ind.md' $utf8.GetBytes("---`nname: x`nhooks:`n  PreToolUse: []`n---`n"))))
    Check 'hostile: duplicate key (memory twice) is rejected' ($null -eq (Front (Put 'dup.md' $utf8.GetBytes("---`nname: x`nmemory: local`nmemory: local`n---`n"))))
    Check 'hostile: NUL byte is rejected' ($null -eq (Front (Put 'nul.md' ($utf8.GetBytes("---`nname: x") + [byte[]](0) + $utf8.GetBytes("`n---`n")))))
    $big = "---`nname: x`ndescription: " + ('a' * (300KB)) + "`n---`n"
    Check 'hostile: oversize file is rejected' ($null -eq (Front (Put 'big.md' $utf8.GetBytes($big))))
    Check 'hostile: missing file is rejected' ($null -eq (Front (Join-Path $tmp 'missing.md')))
    Check 'hostile: non-ASCII path parses' ($null -ne (Front (Put ([string][char]0x00E8 + 'gent.md') $utf8.GetBytes($good))))
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "FAILED $script:fails"
exit 1
