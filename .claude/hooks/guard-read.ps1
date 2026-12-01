# PreToolUse guard for Read: large files must be read by range.
# Measured 2026-10-15 (115 subagents): file reads were 58% of the text filling subagent context, half of it
# whole-file reads; every token read is re-paid on each later turn. Partial reads still allow Edit.
# Rule: a file above 24 KB or above 300 lines needs `limit` <= 400 (locate the lines with ref.ps1 / Grep -n first).
# Images/PDF/notebooks pass. Self-test: guard-read.selftest.ps1 (OPS2b E1; the line rule was added 2026-10-16).
$ErrorActionPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'lib/common.ps1')   # shared stdin reader (UTF-8 bytes, BOM-safe) and the 24 KB cap
$payload = Read-HookPayload
$path = [string]$payload.tool_input.file_path
if (-not $path -or -not (Test-Path -LiteralPath $path -PathType Leaf)) { exit 0 }
if ($path -match '(?i)\.(png|jpe?g|gif|webp|bmp|pdf|ipynb)$') { exit 0 }
$limit = $payload.tool_input.limit
if ($limit -and [int]$limit -le 400) { exit 0 }
$size = (Get-Item -LiteralPath $path).Length
$maxLines = 300
$lines = 0
if ($size -le (Get-ReadCap)) {
    # Small in bytes: count lines, stopping at the first line over the cap (CRLF/LF both end a line at "\n").
    foreach ($row in [System.IO.File]::ReadLines($path)) {
        if (++$lines -gt $maxLines) { break }
    }
    if ($lines -le $maxLines) { exit 0 }
}
$what = if ($size -gt (Get-ReadCap)) { "$([math]::Round($size / 1KB)) KB" } else { "over $maxLines lines" }
# Savings log for the Telegram panel: UTC time, file size in bytes (no paths or content).
try {
    $log = Join-Path $env:USERPROFILE '.claude\tools\token-report\read-blocks.tsv'
    Add-Content -LiteralPath $log -Value ("{0}`t{1}" -f [DateTime]::UtcNow.ToString('o'), $size) -Encoding ascii
} catch { }
[Console]::Error.WriteLine("Blocked: $([IO.Path]::GetFileName($path)) is $what; reading it whole (or with limit > 400) floods the context and is re-paid every turn. Locate the lines first: for a C# symbol run 'powershell -NoProfile -File scripts/ref.ps1 <Symbol>' (prints file:start-end), otherwise Grep -n; then Read with offset and limit <= 400 (80-150 lines is usual). Edit works after a partial Read.")
exit 2
