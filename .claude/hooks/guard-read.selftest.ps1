# Self-test for guard-read.ps1: feeds PreToolUse payloads for throwaway files under %TEMP% and checks the exit code.
# The hook gets a fake USERPROFILE so the real savings log is never touched. Prints PASS/FAIL, exit 1 on any FAIL.
$hook = Join-Path $PSScriptRoot 'guard-read.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-guard-read-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$profileDir = Join-Path $tmp 'profile'
$files = Join-Path $tmp 'files'
$script:bad = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function MakeFile([string]$name, [int]$lines, [string]$text = 'x', [string]$nl = "`n", [bool]$bom = $false) {
    $path = Join-Path $files $name
    [IO.File]::WriteAllText($path, ((1..$lines | ForEach-Object { $text }) -join $nl), (New-Object System.Text.UTF8Encoding($bom)))
    $path
}
function Guard([string]$path, $limit = $null, $offset = $null, $raw = $null) {
    if ($null -eq $raw) {
        $ti = @{ file_path = $path }
        if ($null -ne $limit) { $ti.limit = $limit }
        if ($null -ne $offset) { $ti.offset = $offset }
        $raw = @{ tool_input = $ti } | ConvertTo-Json -Compress
    }
    # Raw UTF-8 bytes on stdin (a PowerShell pipe would re-encode non-ASCII paths), fake USERPROFILE for the child only.
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', "-NoProfile -File `"$hook`""
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardOutput = $true
    $psi.EnvironmentVariables['USERPROFILE'] = $profileDir
    $proc = [System.Diagnostics.Process]::Start($psi)
    $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes([string]$raw)
    $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
    $proc.StandardInput.Close()
    $err = $proc.StandardError.ReadToEnd()
    $null = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()
    [pscustomobject]@{ Code = $proc.ExitCode; Text = $err.Trim() }
}

try {
    New-Item -ItemType Directory -Force -Path (Join-Path $profileDir '.claude/tools/token-report'), $files | Out-Null
    $small = MakeFile 'small.txt' 100
    $edge = MakeFile 'edge300.txt' 300
    $long = MakeFile 'long301.txt' 301
    $crlf = MakeFile 'crlf301.txt' 301 'line' "`r`n"
    $accented = 'riga pi' + [char]0xF9 + ' caff' + [char]0xE8 + ' ' + [char]0x2615
    $uni = MakeFile 'uni301.txt' 301 $accented "`n" $true
    $bigLines = MakeFile 'biglines.txt' 100 ('y' * 300)
    $spaced = MakeFile ('with space ' + [char]0xE8 + '.txt') 301
    $pdf = Join-Path $files 'doc.pdf'; Copy-Item -LiteralPath $bigLines -Destination $pdf

    Check 'small file passes whole' ((Guard $small).Code -eq 0)
    Check 'exactly 300 lines passes whole' ((Guard $edge).Code -eq 0)
    $r = Guard $long
    Check '301-line file blocked when read whole' ($r.Code -eq 2) "exit=$($r.Code)"
    Check 'block message points at ref.ps1 and offset/limit' ($r.Text -match 'ref\.ps1' -and $r.Text -match 'offset' -and $r.Text -match 'limit') $r.Text
    Check '301 lines with limit 150 passes' ((Guard $long 150).Code -eq 0)
    Check '301 lines with limit 400 passes' ((Guard $long 400).Code -eq 0)
    Check '301 lines with limit 401 blocked' ((Guard $long 401).Code -eq 2)
    Check 'offset without limit blocked' ((Guard $long $null 10).Code -eq 2)
    Check 'CRLF 301 lines blocked' ((Guard $crlf).Code -eq 2)
    Check 'BOM + non-ASCII 301 lines blocked' ((Guard $uni).Code -eq 2)
    Check 'path with spaces and accents blocked' ((Guard $spaced).Code -eq 2)
    Check '>24KB few long lines blocked (size rule kept)' ((Guard $bigLines).Code -eq 2)
    Check '>24KB with limit 100 passes' ((Guard $bigLines 100).Code -eq 0)
    Check 'large PDF passes' ((Guard $pdf).Code -eq 0)
    Check 'missing file passes (Read reports it)' ((Guard (Join-Path $files 'nope.txt')).Code -eq 0)
    Check 'garbage stdin passes' ((Guard '' $null $null 'not json {').Code -eq 0)
    Check 'empty stdin passes' ((Guard '' $null $null '').Code -eq 0)

    $savingsLog = Join-Path $profileDir '.claude/tools/token-report/read-blocks.tsv'
    $logLines = if (Test-Path -LiteralPath $savingsLog) { @(Get-Content -LiteralPath $savingsLog) } else { @() }
    Check 'savings log written to the fake profile only' ($logLines.Count -ge 1)
    Check 'savings log holds time and size only (no path)' (@($logLines | Where-Object { $_ -notmatch '^\S+\t\d+$' }).Count -eq 0) ($logLines -join '|')
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { exit 1 }
