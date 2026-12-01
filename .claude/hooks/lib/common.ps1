# Shared helpers for the Claude Code hooks (process v2 stage 7b). Dot-source it: . (Join-Path $PSScriptRoot 'lib/common.ps1')
# Read-HookPayload  stdin as UTF-8 bytes (no OEM decoding, BOM stripped) -> object, or $null when empty/unreadable/over the cap.
#                   The raw text stays in $script:HookRaw so a security hook can still inspect input it could not parse.
# Write-HookLog     one TSV line (control characters flattened), file capped at 256 KB (rotated to .1); never throws.
# Test-LoopGuard    true when the payload says stop_hook_active (an agent already continuing because of a stop hook).
# Get-ReadCap       the one size constant for "read it by range" (24 KB), shared by guard-read and guard-dotnet.
$script:HookRaw = ''

function Get-ReadCap { return 24KB }

function Read-HookPayload {
    param([int]$MaxBytes = 8MB)
    $script:HookRaw = ''
    try {
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        $stdin = [Console]::OpenStandardInput()
        $ms = New-Object System.IO.MemoryStream
        $buf = New-Object byte[] 65536
        $over = $false
        while (($n = $stdin.Read($buf, 0, $buf.Length)) -gt 0) {
            $ms.Write($buf, 0, $n)
            if ($ms.Length -gt $MaxBytes) { $over = $true; break }
        }
        $script:HookRaw = $utf8.GetString($ms.ToArray()).TrimStart([char]0xFEFF)
        if ($over -or -not $script:HookRaw.Trim()) { return $null }
        return ($script:HookRaw | ConvertFrom-Json -ErrorAction Stop)
    }
    catch { return $null }
}

function Write-HookLog {
    param([string]$File, [object[]]$Fields)
    # Logging must never change a verdict.
    try {
        if (-not $File) { return }
        $cells = foreach ($f in $Fields) { [regex]::Replace([string]$f, '[\x00-\x1F\x7F]', ' ') }
        $dir = Split-Path -Parent $File
        if ($dir -and -not (Test-Path -LiteralPath $dir)) { $null = New-Item -ItemType Directory -Force -Path $dir }
        $fi = New-Object System.IO.FileInfo($File)
        if ($fi.Exists -and $fi.Length -gt 256KB) { Move-Item -LiteralPath $File -Destination ($File + '.1') -Force }
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::AppendAllText($File, ((@(Get-Date -Format 'yyyy-MM-ddTHH:mm:ss') + @($cells)) -join "`t") + "`r`n", $utf8)
    }
    catch { }
}

function Test-LoopGuard {
    param($Payload)
    if ($null -eq $Payload) { return $false }
    $a = $Payload.stop_hook_active
    return (($a -is [bool] -and $a) -or ($a -is [string] -and $a -ieq 'true'))
}
