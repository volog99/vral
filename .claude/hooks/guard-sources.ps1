# PreToolUse guard for Edit|Write (AUTO1): files under docs/sources/ are source documents and are never
# overwritten (CLAUDE.md: supersede them with a note in a new file). Everything else is allowed.
# Fail closed: unreadable payload, a missing/non-string file_path, a duplicate file_path key, an invalid or
# unresolvable path, or an unreadable repo root all DENY (exit 2). Self-test: guard-sources.selftest.ps1.
# -RepoRoot is for the self-test only; production resolves the root from this script's location.
param([string]$RepoRoot = '')
$ErrorActionPreference = 'Stop'

function Deny([string]$why) {
    [Console]::Error.WriteLine("Blocked: $why")
    [Console]::Error.WriteLine('docs/sources/ holds source documents that are never overwritten (CLAUDE.md rule). Add a supersede note in a new file outside docs/sources/ (for example under docs/) that points to the source, and leave the source untouched.')
    exit 2
}

try {
    if (-not $RepoRoot) { $RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
    if (-not (Test-Path -LiteralPath $RepoRoot -PathType Container)) { Deny 'cannot read the repository root, so docs/sources cannot be told apart (fail closed).' }
    $root = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\', '/')

    # Read stdin as UTF-8 bytes ([Console]::In would decode with the OEM code page and garble non-ASCII paths).
    $raw = (New-Object System.IO.StreamReader([Console]::OpenStandardInput(), (New-Object System.Text.UTF8Encoding($false)))).ReadToEnd().TrimStart([char]0xFEFF)
    # A second file_path key is ambiguous (which one wins differs per JSON parser): refuse. An escaped \"file_path\" inside edited text does not count.
    if (([regex]::Matches($raw, '(?<!\\)"file_path"\s*:')).Count -gt 1) { Deny 'the payload has more than one file_path key (fail closed).' }
    $payload = $raw | ConvertFrom-Json
    $path = $payload.tool_input.file_path
    # NotebookEdit names its target notebook_path, not file_path.
    if (-not ($path -is [string]) -and $payload.tool_input.notebook_path -is [string]) { $path = $payload.tool_input.notebook_path }
    if (-not ($path -is [string]) -or -not $path.Trim()) { Deny 'the payload has no usable file_path (fail closed).' }
    foreach ($ch in $path.ToCharArray()) { if ([int]$ch -lt 32) { Deny 'the path holds control characters (fail closed).' } }

    $p = $path -replace '^\\\\[?.]\\(?=[A-Za-z]:)', ''                 # \\?\C:\x -> C:\x
    $p = $p -replace '^/([A-Za-z])/', '$1:/'                           # git-bash /c/x -> c:/x
    if (-not [IO.Path]::IsPathRooted($p)) { $p = Join-Path $root $p }
    $full = [IO.Path]::GetFullPath($p).TrimEnd('\', '/')

    # Roots to protect: this checkout, and the main checkout when this one is a task worktree (.claude/worktrees/<name>).
    $roots = @($root)
    if ($root -match '(?i)^(.+?)\\\.claude\\worktrees\\[^\\]+$') { $roots += $Matches[1] }
    $pattern = '(?i)^(\.claude\\worktrees\\[^\\]+\\)?docs\\sources(\\|$)'
    foreach ($r in $roots) {
        if ($full.Equals($r, [StringComparison]::OrdinalIgnoreCase)) { continue }
        if ($full.StartsWith($r + '\', [StringComparison]::OrdinalIgnoreCase) -and $full.Substring($r.Length + 1) -match $pattern) {
            Deny 'edit/write under docs/sources/.'
        }
    }
    exit 0
}
catch {
    Deny "could not evaluate the path ($($_.Exception.GetType().Name); fail closed)."
}
