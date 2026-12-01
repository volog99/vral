<#
  RAM Guard - JSONL event log (spec section 7). Dot-sourced by scripts/ram-guard.ps1 and the self-test.
  One line per event, UTF-8 without BOM, LF. Never records command lines, environment or window titles:
  such keys are dropped whatever the caller passes. Needs Get-RamGuardDataDir (Config.ps1) at call time.
  Windows PowerShell 5.1 compatible, ASCII-only source.
#>

$script:EventMaxBytes = 5MB      # rotate before the current file would grow past this
$script:EventMaxFiles = 5        # events.jsonl + 4 archives (events.jsonl.1 .. .4)
$script:EventMaxValueChars = 2000
$script:EventTypes = @('pressure_on', 'pressure_off', 'would_kill', 'killed', 'kill_failed', 'skipped', 'armed', 'refused_entry', 'degraded')
# ALLOW list (spec section 7): any other key is dropped silently, so command lines, environment and window titles
# can never reach the log whatever name the caller gives them. ts and type are set by Write-GuardEvent itself.
$script:EventAllowedKeys = @('ram_before', 'ram_after', 'name', 'pid', 'path', 'level', 'reason', 'mb', 'outcome')

function ConvertTo-GuardEventValue($Value) {
    if ($null -eq $Value) { return $null }
    if ($Value -is [bool] -or $Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [decimal] -or $Value -is [single]) { return $Value }
    if ($Value -is [datetime]) { return $Value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", [Globalization.CultureInfo]::InvariantCulture) }
    $s = [string]$Value
    if ($s.Length -gt $script:EventMaxValueChars) { $s = $s.Substring(0, $script:EventMaxValueChars) }
    $s
}

# Shift events.jsonl -> .1 -> ... -> .(MaxFiles-1); the oldest archive is deleted.
function Invoke-GuardEventRotation([string]$File, [int]$IncomingBytes) {
    if (-not [IO.File]::Exists($File)) { return }
    $len = ([IO.FileInfo]$File).Length
    if ($len -le 0 -or ($len + $IncomingBytes) -le $script:EventMaxBytes) { return }
    $oldest = "$File.$($script:EventMaxFiles - 1)"
    if ([IO.File]::Exists($oldest)) { [IO.File]::Delete($oldest) }
    for ($i = $script:EventMaxFiles - 1; $i -ge 1; $i--) {
        $src = if ($i -eq 1) { $File } else { "$File.$($i - 1)" }
        if ([IO.File]::Exists($src)) { [IO.File]::Move($src, "$File.$i") }
    }
}

# Append one event. Throws when the type is unknown or the log cannot be written: the caller must not act without audit.
# $At: optional timestamp (the cycle passes its injected clock); anything that is not a datetime means the wall clock.
function Write-GuardEvent([string]$Type, [hashtable]$Fields = @{}, $At = $null) {
    if ([string]::IsNullOrEmpty($Type) -or ($script:EventTypes -cnotcontains $Type)) { throw "Write-GuardEvent: tipo evento non valido: '$Type'" }
    $line = [ordered]@{
        ts   = $(if ($At -is [datetime]) { $At.ToUniversalTime() } else { [DateTime]::UtcNow }).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", [Globalization.CultureInfo]::InvariantCulture)
        type = $Type
    }
    foreach ($k in @($Fields.Keys | ForEach-Object { [string]$_ } | Sort-Object)) {
        $lk = $k.ToLowerInvariant()
        if ($script:EventAllowedKeys -cnotcontains $lk) { continue }
        $line[$lk] = ConvertTo-GuardEventValue $Fields[$k]
    }
    $json = ($line | ConvertTo-Json -Compress -Depth 3)
    $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($json + "`n")

    $dir = Get-RamGuardDataDir
    [void][IO.Directory]::CreateDirectory($dir)
    $file = Join-Path $dir 'events.jsonl'
    Invoke-GuardEventRotation $file $bytes.Length
    $fs = [IO.File]::Open($file, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $fs.Write($bytes, 0, $bytes.Length) } finally { $fs.Dispose() }
}
