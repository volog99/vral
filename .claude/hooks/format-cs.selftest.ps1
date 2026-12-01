# Self-test for format-cs.ps1 (AUTO1): feeds PostToolUse Edit|Write payloads for throwaway files under %TEMP%.
# Uses the real `dotnet format` (folder mode) on a throwaway repo, and a fake dotnet.cmd for timeout/oversize/argument cases.
# Hook parameters -RepoRoot/-DotnetPath/-TimeoutSec exist for this test. Prints PASS/FAIL, exit 1 on any FAIL.
$hook = Join-Path $PSScriptRoot 'format-cs.ps1'
$prodRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-format-cs-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $tmp 'my repo'
$script:bad = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string]$raw, [string[]]$extra = @(), [bool]$noRoot = $false, [string]$path = '') {
    $argText = "-NoProfile -File `"$hook`""
    if (-not $noRoot) { $argText += " -RepoRoot `"$repo`"" }
    foreach ($e in $extra) { $argText += " $e" }
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', $argText
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardOutput = $true
    $psi.StandardErrorEncoding = $utf8
    $psi.StandardOutputEncoding = $utf8
    if ($path) { $psi.EnvironmentVariables['PATH'] = $path }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    $bytes = $utf8.GetBytes($raw)
    $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
    $proc.StandardInput.Close()
    $err = $proc.StandardError.ReadToEnd()
    $out = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()
    # PostToolUse feedback is stdout JSON {hookSpecificOutput:{hookEventName,additionalContext}} with exit 0 (exit 2 cannot block after the edit).
    $ctx = ''
    $shapeOk = $false
    try {
        $j = $out | ConvertFrom-Json
        $ctx = [string]$j.hookSpecificOutput.additionalContext
        $shapeOk = ($j.hookSpecificOutput.hookEventName -eq 'PostToolUse') -and $ctx.Length -gt 0
    } catch { }
    [pscustomobject]@{ Code = $proc.ExitCode; Text = ($err + $out).Trim(); Err = $err.Trim(); Out = $out.Trim(); Ctx = $ctx; Viol = ($proc.ExitCode -eq 0 -and $shapeOk -and -not $err.Trim()); Secs = $sw.Elapsed.TotalSeconds }
}
function Payload([string]$file) { @{ tool_name = 'Edit'; tool_input = @{ file_path = $file } } | ConvertTo-Json -Compress }
function WriteCs([string]$rel, [string]$text) {
    $f = Join-Path $repo $rel
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $f) | Out-Null
    [IO.File]::WriteAllText($f, $text, $utf8)
    $f
}
function Fake([string]$body) {
    $f = Join-Path $tmp ('fake-dotnet-{0}.cmd' -f [Guid]::NewGuid().ToString('N').Substring(0, 6))
    [IO.File]::WriteAllText($f, "@echo off`r`n$body`r`n", [Text.Encoding]::ASCII)
    $f
}

$good = "namespace X;`n`npublic class B`n{`n}`n"
$badIndent = "namespace X;`n`npublic class A`n{`n        public int B() {return 1;}`n}`n"
try {
    New-Item -ItemType Directory -Force -Path $repo | Out-Null
    Copy-Item -LiteralPath (Join-Path $prodRoot '.editorconfig') -Destination (Join-Path $repo '.editorconfig')
    $accent = 'caff' + [char]0xE8 + [char]0x2615

    # --- real dotnet format
    $fGood = WriteCs 'src\Good.cs' $good
    $fBad = WriteCs 'src\Bad.cs' $badIndent
    $fTest = WriteCs 'tests\Bad.cs' $badIndent
    $hashBefore = (Get-FileHash -LiteralPath $fBad -Algorithm SHA256).Hash
    $r = Run (Payload $fGood)
    Check 'formatted file under src/ is silent exit 0' ($r.Code -eq 0 -and -not $r.Text -and -not $r.Out) "exit=$($r.Code) $($r.Text)"
    $r = Run (Payload $fBad)
    Check 'violation under src/ is reported (exit 0 + additionalContext)' ($r.Viol) "exit=$($r.Code) $($r.Text)"
    Check 'violation is exit 0 with hookEventName PostToolUse JSON on stdout and nothing on stderr' ($r.Code -eq 0 -and $r.Viol -and -not $r.Err) "exit=$($r.Code) err=$($r.Err) out=$($r.Out)"
    Check 'violation message names the file and the fix command' ($r.Text -match 'Bad\.cs' -and $r.Text -match 'dotnet format whitespace' -and $r.Text -match '--include') $r.Text
    Check 'violation message is at most 5 lines' (@($r.Ctx -split "`n").Count -le 5) $r.Ctx
    Check 'hook never modifies the file' ((Get-FileHash -LiteralPath $fBad -Algorithm SHA256).Hash -eq $hashBefore)
    $r = Run (@{ tool_name = 'MultiEdit'; tool_input = @{ file_path = $fBad; edits = @(@{ old_string = 'a'; new_string = 'b' }) } } | ConvertTo-Json -Compress -Depth 5)
    Check 'MultiEdit payload with a violation is reported like Edit' ($r.Viol) "exit=$($r.Code) $($r.Text)"
    $r = Run (@{ tool_name = 'MultiEdit'; tool_input = @{ file_path = $fGood; edits = @(@{ old_string = 'a'; new_string = 'b' }) } } | ConvertTo-Json -Compress -Depth 5)
    Check 'MultiEdit payload on a formatted file is silent exit 0 like Edit' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"
    $r = Run (Payload $fTest)
    Check 'violation under tests/ is reported' ($r.Viol) "exit=$($r.Code) $($r.Text)"
    $r = Run (Payload (Join-Path $repo 'src\Bad.cs').Replace('\', '/'))
    Check 'forward-slash path is handled' ($r.Viol) "exit=$($r.Code) $($r.Text)"
    $r = Run (@{ cwd = $repo; tool_input = @{ file_path = 'src/Bad.cs' } } | ConvertTo-Json -Compress)
    Check 'relative path resolves against the repo root' ($r.Viol) "exit=$($r.Code) $($r.Text)"
    $fCrlf = WriteCs 'src\Crlf.cs' ($good -replace "`n", "`r`n")
    $r = Run (Payload $fCrlf)
    Check 'CRLF .cs (editorconfig wants LF) is a violation' ($r.Viol) "exit=$($r.Code) $($r.Text)"
    $bomFile = Join-Path $repo 'src\Bom.cs'
    [IO.File]::WriteAllText($bomFile, $good, (New-Object System.Text.UTF8Encoding($true)))
    $r = Run (Payload $bomFile)
    Check 'BOM file does not crash the hook (exit 0)' ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    $fAcc = WriteCs "src\$accent\$accent.cs" $badIndent
    $r = Run (Payload $fAcc)
    Check 'non-ASCII path with violation reports a violation and names the file' ($r.Viol -and $r.Ctx.Contains($accent)) "exit=$($r.Code) $($r.Text)"

    # --- skips (fake dotnet records any call)
    $log = Join-Path $tmp 'calls.log'
    $fakeLog = Fake "echo %* >> `"$log`"`r`nexit /b 0"
    function Skip([string]$name, [string]$file) {
        $r = Run (Payload $file) @("-DotnetPath `"$fakeLog`"")
        Check "skip: $name" ($r.Code -eq 0 -and -not $r.Text -and -not (Test-Path -LiteralPath $log)) "exit=$($r.Code) $($r.Text)"
    }
    WriteCs 'src\readme.md' 'x' | Out-Null
    WriteCs 'scripts\Outside.cs' $badIndent | Out-Null
    WriteCs 'Root.cs' $badIndent | Out-Null
    WriteCs 'src2\Near.cs' $badIndent | Out-Null
    $outside = Join-Path $tmp 'other\src\Out.cs'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outside) | Out-Null
    [IO.File]::WriteAllText($outside, $badIndent, $utf8)
    Skip 'non-.cs file under src/' (Join-Path $repo 'src\readme.md')
    Skip '.cs outside src/ and tests/ (scripts/)' (Join-Path $repo 'scripts\Outside.cs')
    Skip '.cs at the repo root' (Join-Path $repo 'Root.cs')
    Skip 'src2/ is not src/' (Join-Path $repo 'src2\Near.cs')
    Skip '.cs outside the repo' $outside
    Skip 'dot-dot escaping the repo' (Join-Path $repo 'src\..\..\other\src\Out.cs')
    Skip 'deleted file' (Join-Path $repo 'src\Gone.cs')
    Skip 'directory named .cs' ((New-Item -ItemType Directory -Force -Path (Join-Path $repo 'src\dir.cs')).FullName)
    Skip 'NUL in path' ((Join-Path $repo 'src\a') + [char]0 + '.cs')
    Skip 'very long path (5000 chars)' ((Join-Path $repo 'src\') + ('d' * 5000) + '.cs')
    Skip 'alternate data stream colon' ((Join-Path $repo 'src\Bad.cs') + ':s')
    foreach ($badPayload in @('', 'not json {', '{"tool_input":{}}', '{"tool_input":{"file_path":42}}', '{"tool_input":{"file_path":""}}')) {
        $r = Run $badPayload @("-DotnetPath `"$fakeLog`"")
        Check "skip: unusable payload [$badPayload]" ($r.Code -eq 0 -and -not $r.Text -and -not (Test-Path -LiteralPath $log)) "exit=$($r.Code) $($r.Text)"
    }
    $r = Run (Payload $fBad) @("-DotnetPath `"$tmp\no-such-dotnet.exe`"")
    Check 'skip: dotnet path missing' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"
    $emptyDir = Join-Path $tmp 'emptypath'; New-Item -ItemType Directory -Force -Path $emptyDir | Out-Null
    $r = Run (Payload $fBad) @() $false $emptyDir
    Check 'skip: dotnet not on PATH' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"

    # --- invocation shape (fake dotnet logs its arguments)
    $r = Run (Payload $fBad) @("-DotnetPath `"$fakeLog`"")
    $called = if (Test-Path -LiteralPath $log) { [IO.File]::ReadAllText($log) } else { '' }
    Check 'dotnet gets: format whitespace, one --include, --verify-no-changes, quiet, folder mode' ($called -match 'format whitespace' -and $called -match '--verify-no-changes' -and ([regex]::Matches($called, '--include')).Count -eq 1 -and $called -match '-v q' -and $called -match '--folder' -and $called -match 'src/Bad\.cs') $called
    Check 'fake dotnet exit 0 means silent exit 0' ($r.Code -eq 0 -and -not $r.Text)

    # --- tool errors are not violations
    $fakeErr = Fake "echo Unhandled exception: boom 1>&2`r`nexit /b 1"
    $r = Run (Payload $fBad) @("-DotnetPath `"$fakeErr`"")
    Check 'dotnet tool error (exit 1, no violation lines) is silent exit 0' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"

    # --- oversize violation output is capped to 5 lines
    $lines = (1..300 | ForEach-Object { "echo $repo\src\Bad.cs($_,1): error WHITESPACE: fix 1>&2" }) -join "`r`n"
    $fakeMany = Fake "$lines`r`nexit /b 2"
    $r = Run (Payload $fBad) @("-DotnetPath `"$fakeMany`"")
    Check '300 violation lines print at most 5 lines and are still reported' ($r.Viol -and @($r.Ctx -split "`n").Count -le 5) "exit=$($r.Code) lines=$(@($r.Text -split "`n").Count)"
    Check 'violation count is reported' ($r.Ctx -match '300') $r.Text

    # --- hard timeout kills the process tree
    $marker = Join-Path $tmp 'late.marker'
    $fakeHang = Fake "ping -n 7 127.0.0.1 >nul`r`necho late> `"$marker`"`r`nexit /b 2"
    $r = Run (Payload $fBad) @("-DotnetPath `"$fakeHang`"", '-TimeoutSec 2')
    Check 'hung dotnet is cut at the timeout: silent exit 0 well before the fake ends' ($r.Code -eq 0 -and -not $r.Text -and $r.Secs -lt 8) "exit=$($r.Code) secs=$($r.Secs) $($r.Text)"
    Start-Sleep -Seconds 7
    Check 'timed-out process tree was killed (no late marker)' (-not (Test-Path -LiteralPath $marker))

    # --- production default invocation: real root from the hook location, real dotnet, real file
    $real = Get-ChildItem -LiteralPath (Join-Path $prodRoot 'src') -Recurse -Filter '*.cs' | Select-Object -First 1
    if ($real) {
        $r = Run (Payload $real.FullName) @() $true
        Check 'default invocation: committed .cs file under real src/ is clean (exit 0)' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"
    }
    $r = Run (Payload (Join-Path $prodRoot 'CLAUDE.md')) @() $true
    Check 'default invocation: non-.cs file is skipped' ($r.Code -eq 0 -and -not $r.Text)
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { exit 1 }
