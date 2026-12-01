# PreToolUse guard for Edit|Write (process v2 stage 7b, spec 5c): an agent must not make a red test green by weakening it.
# For an EXISTING file under tests/ the hook compares what is removed (old_string / current file) with what is added
# (new_string / new content): fewer [Fact]/[Theory] or fewer `Assert.` calls, or an added Skip / `#if false`, blocks (exit 2, reason on stderr).
# A new file passes. RZ_ALLOW_TEST_EDIT=1 (set by the launcher when the brief contains [modifica-test]) lets the edit through.
# Not a security gate for the repo itself: unreadable or ambiguous input allows (exit 0), because blocking what the agent cannot repair would trap it.
# Exit codes: 0 allow, 2 block. Self-test: guard-tests.selftest.ps1.
$ErrorActionPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'lib/common.ps1')
if ($env:RZ_ALLOW_TEST_EDIT -eq '1') { exit 0 }
$payload = Read-HookPayload
if ($null -eq $payload) { exit 0 }
$ti = $payload.tool_input
$path = [string]$ti.file_path
if (-not $path -or $path -notmatch '(?i)[\\/]tests[\\/]' -or $path -notmatch '(?i)\.cs$') { exit 0 }
if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { exit 0 }

function Measure-Tests([string]$text) {
    [pscustomobject]@{
        Tests   = ([regex]::Matches($text, '\[(?:Fact|Theory)\b')).Count
        Asserts = ([regex]::Matches($text, '\bAssert\.')).Count
        Skips   = ([regex]::Matches($text, '\bSkip\s*=|#if\s+false\b')).Count
    }
}
$pairs = @()
if ($ti.edits) {
    foreach ($e in $ti.edits) { $pairs += , @([string]$e.old_string, [string]$e.new_string) }
}
elseif ($null -ne $ti.old_string) {
    $pairs += , @([string]$ti.old_string, [string]$ti.new_string)
}
elseif ($null -ne $ti.content) {
    $cur = [System.IO.File]::ReadAllText($path)
    $pairs += , @($cur, [string]$ti.content)
}
else { exit 0 }

foreach ($p in $pairs) {
    $o = Measure-Tests $p[0]; $n = Measure-Tests $p[1]
    $why = $null
    if ($n.Tests -lt $o.Tests) { $why = "it removes $($o.Tests - $n.Tests) [Fact]/[Theory]" }
    elseif ($n.Asserts -lt $o.Asserts) { $why = "it removes $($o.Asserts - $n.Asserts) Assert. call(s)" }
    elseif ($n.Skips -gt $o.Skips) { $why = 'it adds a Skip or #if false' }
    if ($why) {
        [Console]::Error.WriteLine("Blocked: editing $([IO.Path]::GetFileName($path)) would weaken the tests ($why). Fix the production code instead; never delete, skip or loosen a test to make it pass. If the brief really asks to change this test, the owner marks it [modifica-test].")
        exit 2
    }
}
exit 0
