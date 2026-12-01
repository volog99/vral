<#
  RAM Guard - fixed deny list (spec section 5). Dot-sourced by scripts/ram-guard.ps1 and the self-test.
  The list lives in code on purpose: configuration can never remove an entry. Windows PowerShell 5.1 compatible,
  ASCII-only source (the file is read as ANSI by 5.1 when it has no BOM).
#>

# Process names (no ".exe", compared case-insensitively, exact match, never wildcards).
$script:DenyNames = @(
    # Windows core
    'System', 'System Idle Process', 'Idle', 'Registry', 'Memory Compression', 'Secure System',
    'smss', 'csrss', 'wininit', 'winlogon', 'services', 'lsass', 'svchost', 'dwm', 'fontdrvhost',
    'explorer', 'sihost', 'ctfmon', 'taskhostw',
    # Defender
    'MsMpEng', 'NisSrv',
    # Terminal hosts
    'WindowsTerminal', 'OpenConsole',
    # Audio and GPU drivers/services
    'audiodg', 'nvcontainer', 'NVDisplay.Container'
)
# Prefix entries: SecurityHealth* (Defender UI/service helpers). Still not user-supplied wildcards.
$script:DenyPrefixes = @('SecurityHealth')

# Canonical form used everywhere a process name from config or from the OS is compared:
# trimmed, one trailing ".exe" removed, original casing kept (compare with OrdinalIgnoreCase).
function ConvertTo-GuardProcessName([string]$Name) {
    if ($null -eq $Name) { return '' }
    $n = $Name.Trim()
    if ($n.Length -gt 4 -and $n.EndsWith('.exe', [StringComparison]::OrdinalIgnoreCase)) { $n = $n.Substring(0, $n.Length - 4).TrimEnd() }
    $n
}

# True when the process must never be touched. An empty or unreadable name is treated as denied (fail closed).
function Test-DenyListed([string]$Name) {
    $n = ConvertTo-GuardProcessName $Name
    if ($n.Length -eq 0) { return $true }
    foreach ($d in $script:DenyNames) {
        if ([string]::Equals($n, $d, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    foreach ($p in $script:DenyPrefixes) {
        if ($n.StartsWith($p, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    $false
}
