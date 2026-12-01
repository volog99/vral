# Self-test for guard-sources.ps1 (AUTO1): feeds PreToolUse Edit|Write payloads against a throwaway repo under %TEMP%
# (hook parameter -RepoRoot) plus one run with the production default root. Prints PASS/FAIL, exit 1 on any FAIL.
$hook = Join-Path $PSScriptRoot 'guard-sources.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-guard-sources-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $tmp 'my repo'
$script:bad = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string]$raw, [string]$root = $repo, [bool]$noRoot = $false) {
    $argText = "-NoProfile -File `"$hook`""
    if (-not $noRoot) { $argText += " -RepoRoot `"$root`"" }
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', $argText
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardOutput = $true
    $psi.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
    $proc = [System.Diagnostics.Process]::Start($psi)
    $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($raw)
    $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
    $proc.StandardInput.Close()
    $err = $proc.StandardError.ReadToEnd()
    $null = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()
    [pscustomobject]@{ Code = $proc.ExitCode; Text = $err.Trim() }
}
function Payload([string]$path, [string]$tool = 'Edit') {
    @{ tool_name = $tool; tool_input = @{ file_path = $path } } | ConvertTo-Json -Compress
}
function Denied([string]$name, [string]$path, [string]$root = $repo) {
    $r = Run (Payload $path) $root
    Check "deny: $name" ($r.Code -eq 2) "exit=$($r.Code) $($r.Text)"
}
function Allowed([string]$name, [string]$path, [string]$root = $repo) {
    $r = Run (Payload $path) $root
    Check "allow: $name" ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"
}

# ORDINE2AT: the PreToolUse matcher of the edit guards must cover every file-editing tool (red if one is dropped from settings.json)
$settingsPath = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) '.claude/settings.json'
$settings = [IO.File]::ReadAllText($settingsPath) | ConvertFrom-Json
foreach ($hookName in @('guard-sources.ps1', 'guard-tests.ps1')) {
    $entry = @($settings.hooks.PreToolUse | Where-Object { @($_.hooks | Where-Object { $_.command -like "*$hookName*" }).Count -gt 0 })
    Check "settings.json: $hookName is registered once under PreToolUse" ($entry.Count -eq 1)
    $tools = if ($entry.Count -eq 1) { @(([string]$entry[0].matcher) -split '\|') } else { @() }
    foreach ($t in @('Edit', 'Write', 'MultiEdit', 'NotebookEdit')) {
        Check "settings.json: $hookName matcher contains $t" ($tools -contains $t) "matcher=$($entry[0].matcher)"
    }
}

try {
    $src = Join-Path $repo 'docs\sources'
    New-Item -ItemType Directory -Force -Path $src, (Join-Path $repo 'docs\sourcesX'), (Join-Path $src 'deep\er'), (Join-Path $repo 'src'), (Join-Path $repo '.claude\worktrees\w1\docs\sources') | Out-Null
    [IO.File]::WriteAllText((Join-Path $src 'a.md'), 'orig')
    $accent = 'fonte ' + [char]0xE8 + [char]0x2615 + '.md'

    # --- deny: every spelling of a path under docs/sources
    Denied 'absolute backslash' "$repo\docs\sources\a.md"
    Denied 'absolute forward slash' (("$repo\docs\sources\a.md") -replace '\\', '/')
    Denied 'mixed case' "$repo\DOCS\Sources\a.md"
    Denied 'relative path' 'docs/sources/a.md'
    Denied 'dot-relative path' './docs/sources/a.md'
    Denied 'dot-dot traversal' "$repo\src\..\docs\sources\a.md"
    Denied 'new file (Write)' "$repo\docs\sources\brand-new.md"
    Denied 'the directory itself' "$repo\docs\sources"
    Denied 'deep subdirectory' "$repo\docs\sources\deep\er\x.txt"
    Denied 'non-ASCII file name' "$repo\docs\sources\$accent"
    Denied 'trailing dot segment' "$repo\docs\sources.\a.md"
    Denied 'double separators' "$repo\docs\\sources\\a.md"
    Denied 'extended-length prefix' "\\?\$repo\docs\sources\a.md"
    Denied 'git-bash drive style' ('/' + $repo.Substring(0, 1).ToLower() + '/' + ($repo.Substring(3) -replace '\\', '/') + '/docs/sources/a.md')
    Denied 'alternate data stream colon' "$repo\docs\sources\a.md:stream"
    Denied 'NUL in path' ("$repo\docs\sources\a" + [char]0 + '.md')
    Denied 'very long path (5000 chars)' ("$repo\docs\sources\" + ('d' * 5000) + '.md')
    Denied 'worktree copy of docs/sources' "$repo\.claude\worktrees\w1\docs\sources\a.md"
    Denied 'main checkout seen from a worktree root' "$repo\docs\sources\a.md" "$repo\.claude\worktrees\w1"
    $short = (New-Object -ComObject Scripting.FileSystemObject).GetFolder($repo).ShortPath
    Denied '8.3 short name of the repo dir' "$short\docs\sources\a.md"

    # --- allow: everything else
    Allowed 'docs file' "$repo\docs\other.md"
    Allowed 'sibling dir with the same prefix (sourcesX)' "$repo\docs\sourcesX\a.md"
    Allowed 'file named sources-notes.md' "$repo\docs\sources-notes.md"
    Allowed 'nested src/docs/sources' "$repo\src\docs\sources\a.cs"
    Allowed 'C# file' "$repo\src\a.cs"
    Allowed 'path outside the repo' "$tmp\elsewhere\docs\sources\a.md"
    Allowed 'non-ASCII path elsewhere' "$repo\docs\$accent"
    Allowed 'Write tool name' "$repo\docs\other.md"
    $w = Run (Payload "$repo\docs\other.md" 'Write')
    Check 'allow: Write payload' ($w.Code -eq 0)

    # ORDINE2A: the matcher now includes MultiEdit; same decision as the equivalent Edit payload
    Check 'MultiEdit payload on docs/sources: denied like Edit' ((Run (Payload "$repo\docs\sources\a.md" 'MultiEdit')).Code -eq 2)
    Check 'MultiEdit payload elsewhere: allowed like Edit' ((Run (Payload "$repo\docs\other.md" 'MultiEdit')).Code -eq 0)

    # ORDINE2AT: NotebookEdit carries notebook_path (not file_path); the guard must resolve it, not just fail closed on a missing file_path
    function NbPayload([string]$path) { @{ tool_name = 'NotebookEdit'; tool_input = @{ notebook_path = $path; new_source = 'x' } } | ConvertTo-Json -Compress }
    Check 'NotebookEdit payload on docs/sources: denied' ((Run (NbPayload "$repo\docs\sources\n.ipynb")).Code -eq 2)
    $nbOk = Run (NbPayload "$repo\docs\other.ipynb")
    Check 'NotebookEdit payload elsewhere: allowed (path resolved, not a blanket deny)' ($nbOk.Code -eq 0) "exit=$($nbOk.Code) $($nbOk.Text)"

    # --- message
    $m = Run (Payload "$repo\docs\sources\a.md")
    Check 'message names docs/sources, the supersede note and a new file' ($m.Text -match 'docs/sources' -and $m.Text -match '(?i)supersede' -and $m.Text -match '(?i)new file') $m.Text
    Check 'message is at most 3 lines' (@($m.Text -split "`n").Count -le 3) $m.Text

    # --- fail closed on unreadable input (the hook gates, so unknown state denies)
    Check 'deny: empty stdin' ((Run '').Code -eq 2)
    Check 'deny: garbage stdin' ((Run 'not json {').Code -eq 2)
    Check 'deny: JSON without tool_input' ((Run '{"tool_name":"Edit"}').Code -eq 2)
    Check 'deny: missing file_path' ((Run '{"tool_input":{"old_string":"x"}}').Code -eq 2)
    Check 'deny: empty file_path' ((Run (Payload '')).Code -eq 2)
    Check 'deny: file_path is a number' ((Run '{"tool_input":{"file_path":42}}').Code -eq 2)
    Check 'deny: file_path is an object' ((Run '{"tool_input":{"file_path":{"a":1}}}').Code -eq 2)
    Check 'deny: unreadable repo root parameter' ((Run (Payload "$repo\docs\other.md") "$tmp\no-such-root").Code -eq 2)
    $dupFirst = '{"tool_input":{"file_path":"docs/sources/a.md","file_path":"docs/other.md"}}'
    $dupLast = '{"tool_input":{"file_path":"docs/other.md","file_path":"docs/sources/a.md"}}'
    Check 'deny: duplicate file_path key (sources first)' ((Run $dupFirst).Code -eq 2)
    Check 'deny: duplicate file_path key (sources last)' ((Run $dupLast).Code -eq 2)
    Check 'allow: file_path text inside edited content is not a duplicate key' ((Run '{"tool_input":{"file_path":"docs/other.md","new_string":"{\"file_path\":1}"}}').Code -eq 0)
    $okJson = Payload "$repo\docs\sources\a.md"
    Check 'deny: BOM + CRLF-wrapped JSON still parsed' ((Run ([string][char]0xFEFF + "`r`n" + $okJson + "`r`n")).Code -eq 2)
    Check 'deny: oversize payload (1 MB new_string) targeting sources' ((Run (@{ tool_input = @{ file_path = 'docs/sources/a.md'; new_string = ('x' * 1MB) } } | ConvertTo-Json -Compress)).Code -eq 2)
    Check 'allow: oversize payload (1 MB new_string) elsewhere' ((Run (@{ tool_input = @{ file_path = 'docs/other.md'; new_string = ('x' * 1MB) } } | ConvertTo-Json -Compress)).Code -eq 0)

    # --- the hook must never touch the file
    Check 'source file untouched' ([IO.File]::ReadAllText((Join-Path $src 'a.md')) -eq 'orig')

    # --- production default invocation (no -RepoRoot): root is derived from the hook location
    $prodRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $pd = Run (Payload (Join-Path $prodRoot 'docs\sources\x.md')) '' $true
    Check 'default root: docs/sources denied' ($pd.Code -eq 2) "exit=$($pd.Code) $($pd.Text)"
    $pa = Run (Payload (Join-Path $prodRoot 'docs\DOCUMENTATION_INDEX.md')) '' $true
    Check 'default root: other docs allowed' ($pa.Code -eq 0) "exit=$($pa.Code) $($pa.Text)"
    $pr = Run (Payload 'docs/sources/x.md') '' $true
    Check 'default root: relative docs/sources denied' ($pr.Code -eq 2)
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { exit 1 }
