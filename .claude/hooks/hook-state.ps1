# Shared helpers for filter-output.ps1 and stop-guard.ps1 (TOKEN1); dot-sourced, prints nothing.
# State dir: env RYZHUK_HOOK_STATE, else ~/.claude/tools/sessions/hooks. It must be a plain directory (no symlink/junction), and on
# Linux/macOS private (mode 0700, set here; if that cannot be achieved the dir is refused). Get-StateDir returns $null when unsafe;
# callers then fail open. Session ids are reduced to [A-Za-z0-9_-], 64 characters.

function Get-StateDir {
    $d = $env:RYZHUK_HOOK_STATE
    if (-not $d) {
        $h = if ($env:HOME) { $env:HOME } elseif ($env:USERPROFILE) { $env:USERPROFILE } else { '' }
        if (-not $h) { return $null }
        $d = Join-Path $h '.claude/tools/sessions/hooks'
    }
    foreach ($sub in @('', 'logs')) {
        $path = if ($sub) { Join-Path $d $sub } else { $d }
        if (Test-Path -LiteralPath $path) {
            $it = Get-Item -LiteralPath $path -Force
            if (-not $it.PSIsContainer -or ($it.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return $null }
        }
        else { $null = New-Item -ItemType Directory -Force -Path $path }
        if ($IsWindows -ne $true -and ('System.IO.UnixFileMode' -as [type])) {   # NTFS has no mode bits: SetUnixFileMode would throw and refuse the dir
            try {
                [IO.File]::SetUnixFileMode($path, [IO.UnixFileMode]448)
                if (([int][IO.File]::GetUnixFileMode($path) -band 63) -ne 0) { return $null }
            }
            catch { return $null }
        }
    }
    return $d
}

function Get-SessionKey($id) {
    $s = [string]$id
    if (-not $s) { return 'nosession' }
    $s = [regex]::Replace($s, '[^A-Za-z0-9_-]', '_')
    if ($s.Length -gt 64) { $s = $s.Substring(0, 64) }
    return $s
}

# A state file that is a symlink/junction is never written through.
function Test-WritableState([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return $true }
    $it = Get-Item -LiteralPath $path -Force
    return (-not $it.PSIsContainer) -and -not ($it.Attributes -band [IO.FileAttributes]::ReparsePoint)
}

# Same single-invocation test as stop-gate.ps1 (HOOK1-fix2): only ONE plain verify.ps1 / close-task.ps1 call records a verdict, so
# `echo TEST PASS # verify.ps1` or `verify.ps1; cat old.log` cannot forge GREEN.
function Test-SingleVerify([string]$cmd) {
    $runner = '(?i)^\s*(?:(?:powershell|pwsh)(?:\.exe)?\s+(?:-\S+\s+)*?-File\s+)?["'']?(?:[^\s"'']*[\\/])?(?:verify|close-task)\.ps1["'']?(?:\s|$)'
    $c = [regex]::Replace($cmd.Trim(), '\s*(?<!\|)\|(?!\|)\s*(?:(?:Select-Object|select)\s+-(?:Last|First)\s+\d+|tail\s+-n\s*\d+|tail\s+-\d+|head\s+-n\s*\d+|head\s+-\d+)\s*$', '', 'IgnoreCase')
    $c = [regex]::Replace($c, '\s2>&1\s*$', '')
    $c = [regex]::Replace($c, '^(?:(?:cd|Set-Location|pushd)\s+(?:"[^"]*"|''[^'']*''|[^\s;&|"''`$()]+)\s*(?:&&|;)\s*)', '', 'IgnoreCase')
    if ($c -match '[;&|\r\n]') { return $false }
    return ($c -match $runner)
}
