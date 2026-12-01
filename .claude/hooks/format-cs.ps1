# PostToolUse hook for Edit|Write (AUTO1): whitespace check of ONE changed C# file under src/ or tests/.
# Runs `dotnet format whitespace . --folder --include <file> --verify-no-changes -v q` from the repo root
# (folder mode = no MSBuild load, no restore, no build: ~1-2 s and low RAM; `--no-restore` is rejected together with `--folder`).
# Advisory and fail-open: anything unusual (dotnet missing, file outside the repo/deleted, tool error, timeout) is a silent exit 0.
# A real violation prints one JSON object on stdout ({"hookSpecificOutput":{"hookEventName":"PostToolUse","additionalContext":"<=5 lines"}}) and exits 0:
# PostToolUse runs after the edit already happened, so exit 2 could not block anything; additionalContext gives the model the same feedback without an error. NEVER modifies files.
# Self-test: format-cs.selftest.ps1. Parameters exist for the self-test; production passes none.
param(
    [string]$RepoRoot = '',
    [string]$DotnetPath = '',
    [int]$TimeoutSec = 20
)
$ErrorActionPreference = 'SilentlyContinue'
$outFile = ''
$errFile = ''
try {
    if (-not $RepoRoot) { $RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
    if (-not (Test-Path -LiteralPath $RepoRoot -PathType Container)) { exit 0 }
    $root = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\', '/')

    # stdin as UTF-8 bytes ([Console]::In would garble non-ASCII paths).
    $raw = (New-Object System.IO.StreamReader([Console]::OpenStandardInput(), (New-Object System.Text.UTF8Encoding($false)))).ReadToEnd().TrimStart([char]0xFEFF)
    $payload = $raw | ConvertFrom-Json
    $path = $payload.tool_input.file_path
    if (-not ($path -is [string]) -or -not $path.Trim()) { exit 0 }
    if ($path.IndexOf([char]0) -ge 0 -or $path -notmatch '(?i)\.cs$') { exit 0 }
    foreach ($ch in $path.ToCharArray()) { if ([int]$ch -lt 32) { exit 0 } }

    $p = $path -replace '^\\\\[?.]\\(?=[A-Za-z]:)', ''
    $p = $p -replace '^/([A-Za-z])/', '$1:/'
    if (-not [IO.Path]::IsPathRooted($p)) {
        $base = $payload.cwd
        if (-not ($base -is [string]) -or -not [IO.Path]::IsPathRooted($base)) { $base = $root }
        $p = Join-Path $base $p
    }
    $full = [IO.Path]::GetFullPath($p)

    # Only src/ and tests/ of this repo; the file must still exist (a deleted file has nothing to check).
    $rootSep = $root + '\'
    if (-not $full.StartsWith($rootSep, [StringComparison]::OrdinalIgnoreCase)) { exit 0 }
    $relWin = $full.Substring($rootSep.Length)
    if ($relWin -notmatch '(?i)^(src|tests)\\') { exit 0 }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { exit 0 }
    if ((Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { exit 0 }
    $rel = $relWin.Replace('\', '/')
    if ($rel.Contains('"')) { exit 0 }

    if ($DotnetPath) {
        if (-not (Test-Path -LiteralPath $DotnetPath -PathType Leaf)) { exit 0 }
        $dotnet = $DotnetPath
    }
    else {
        $cmd = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $cmd) { exit 0 }
        $dotnet = $cmd.Source
    }

    $outFile = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-format-cs-{0}.out' -f [Guid]::NewGuid().ToString('N'))
    $errFile = $outFile -replace '\.out$', '.err'
    # Arguments are separate tokens; only the file token can hold spaces, so only it is quoted. Workspace '.' = working dir = repo root.
    $argList = @('format', 'whitespace', '.', '--folder', '--include', ('"{0}"' -f $rel), '--verify-no-changes', '-v', 'q')
    $proc = Start-Process -FilePath $dotnet -ArgumentList $argList -WorkingDirectory $root -NoNewWindow -PassThru -RedirectStandardOutput $outFile -RedirectStandardError $errFile -ErrorAction Stop
    $null = $proc.Handle
    if (-not $proc.WaitForExit([Math]::Max(1, $TimeoutSec) * 1000)) {
        & taskkill.exe /T /F /PID $proc.Id 2>$null | Out-Null
        exit 0
    }
    $proc.WaitForExit()
    if ($proc.ExitCode -eq 0) { exit 0 }

    $text = ''
    foreach ($f in @($outFile, $errFile)) {
        if (Test-Path -LiteralPath $f) { $text += [IO.File]::ReadAllText($f) + "`n" }
    }
    # Violation lines carry an English rule code even under a localized dotnet: "path(line,col): error WHITESPACE: ...".
    $hits = @([regex]::Matches($text, '\((\d+),(\d+)\): error (WHITESPACE|ENDOFLINE|CHARSET|FINALNEWLINE)\b'))
    if ($hits.Count -eq 0) { exit 0 }

    try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
    $lines = @("format-cs: $($hits.Count) formatting violation(s) in $rel (whitespace/line endings per .editorconfig).")
    foreach ($h in ($hits | Select-Object -First 2)) { $lines += "  line $($h.Groups[1].Value), col $($h.Groups[2].Value): $($h.Groups[3].Value)" }
    $lines += "Fix (this hook never edits files): dotnet format whitespace . --folder --include `"$rel`""
    $result = @{ hookSpecificOutput = @{ hookEventName = 'PostToolUse'; additionalContext = ($lines -join "`n") } }
    [Console]::Out.WriteLine(($result | ConvertTo-Json -Compress -Depth 4))
    exit 0
}
catch {
    exit 0
}
finally {
    foreach ($f in @($outFile, $errFile)) {
        if ($f) { Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue }
    }
}
