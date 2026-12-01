<#
  RAM Guard - classification and victim selection (spec section 4). Pure: no OS calls, no processes. The only file access
  is Read-GuardCatalog, which reads catalog.json and fails closed. Needs DenyList.ps1, Config.ps1 (RamGuardConfigError,
  Stop-RamGuardConfig, New-GuardDefaultConfig) and Protect.ps1. Windows PowerShell 5.1 compatible, ASCII-only source.

  Levels, in order of trust (the first that matches wins):
    A  owner kill_list entry (name exact, optional path / min_age_min / condition), always for an unprotected process.
    B  known catalog entry. No visible window AND (CpuPct60s < 1 OR orphan). Category orphan_only needs an orphan AND
       CpuPct60s < 1. Never conhost, never an orphan whose dead parent pid is shared with another live process.
    C  generic heuristic, only when config.heuristic_enabled is exactly $true and ALL of: no visible window, not a service,
       not foreground, no audio, not listening, CpuPct5m < 0.5, AgeMin > 30, PrivateMB > heuristic_min_mb.
  A protected process (Test-Protected) never gets a level and is never returned by Select-Victims. Allow-list logic: every
  condition must be positively true; a value that is missing, of the wrong type or out of range means "no level".
#>

$script:GuardClassifyDir = $PSScriptRoot
$script:CatalogMaxBytes = 256KB
$script:CatalogMaxEntries = 500
$script:CatalogMaxReason = 500
$script:CatalogCategories = @('orphan_only', 'updater')
$script:LevelRank = @{ A = 0; B = 1; C = 2 }
$script:CpuIdleBelow60s = 1
$script:CpuIdleBelow5m = 0.5
$script:HeuristicMinAgeMin = 30

# One valid catalog entry: {name, reason, category}. Anything else is ignored by Get-UselessLevel.
function Test-GuardCatalogEntry($Entry) {
    if (-not (Test-GuardPlainObject $Entry)) { return $false }
    $name = Get-GuardProp $Entry 'name'
    if (-not (Test-GuardValidProcessName $name)) { return $false }
    if (Test-DenyListed $name) { return $false }
    $reason = Get-GuardProp $Entry 'reason'
    if (($reason -isnot [string]) -or $reason.Trim().Length -eq 0 -or $reason.Length -gt $script:CatalogMaxReason) { return $false }
    $cat = Get-GuardProp $Entry 'category'
    ($cat -is [string]) -and ($script:CatalogCategories -ccontains $cat)
}

# Lower-case hex SHA-256 of a byte array ('' when it cannot be computed).
function Get-GuardBytesSha256([byte[]]$Bytes) {
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $h = $sha.ComputeHash($Bytes) } finally { $sha.Dispose() }
        (($h | ForEach-Object { $_.ToString('x2') }) -join '')
    }
    catch { '' }
}

# Reads and validates catalog.json (default: next to this script). Throws RamGuardConfigError on ANY problem: a bad
# catalog must never silently become "empty" or "everything". The file is read ONCE into bytes; the SHA-256 returned with the
# entries is the hash of exactly those bytes (what was parsed), never of a later re-read: the armed marker is compared with it.
# Returns [pscustomobject]@{ Entries = <array>; Sha256 = <64 hex> }.
function Read-GuardCatalogChecked([string]$Path = '') {
    if ([string]::IsNullOrWhiteSpace($Path)) { $Path = Join-Path $script:GuardClassifyDir 'catalog.json' }
    if ($Path -match '[\x00-\x1f*?<>|"]') { Stop-RamGuardConfig 'Percorso del catalogo non valido (jolly o caratteri di controllo).' }
    try { $full = [IO.Path]::GetFullPath($Path) } catch { Stop-RamGuardConfig 'Percorso del catalogo non valido.' }
    if ([IO.Directory]::Exists($full)) { Stop-RamGuardConfig 'Il percorso del catalogo e una cartella, non un file.' }
    if (-not [IO.File]::Exists($full)) { Stop-RamGuardConfig 'catalog.json non trovato: il bot non agisce senza catalogo.' }
    $len = ([IO.FileInfo]$full).Length
    if ($len -gt $script:CatalogMaxBytes) { Stop-RamGuardConfig "catalog.json troppo grande ($len byte, massimo $($script:CatalogMaxBytes))." }
    try { $bytes = [IO.File]::ReadAllBytes($full) } catch { Stop-RamGuardConfig "catalog.json non leggibile: $($_.Exception.Message)" }
    if ($bytes.Length -gt $script:CatalogMaxBytes) { Stop-RamGuardConfig 'catalog.json troppo grande.' }
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Stop-RamGuardConfig 'catalog.json contiene byte NUL (file non UTF-8 valido).' }
    $sha = Get-GuardBytesSha256 $bytes
    if ($sha.Length -ne 64) { Stop-RamGuardConfig 'catalog.json: impossibile calcolare l''impronta SHA-256.' }
    $start = 0
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $start = 3 }
    try { $text = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($bytes, $start, $bytes.Length - $start) }
    catch { Stop-RamGuardConfig 'catalog.json non e UTF-8 valido.' }
    if ([string]::IsNullOrWhiteSpace($text)) { Stop-RamGuardConfig 'catalog.json e vuoto.' }
    try { $obj = $text | ConvertFrom-Json } catch { Stop-RamGuardConfig "catalog.json non e JSON valido: $($_.Exception.Message)" }
    if (-not (Test-GuardPlainObject $obj)) { Stop-RamGuardConfig 'catalog.json deve contenere un oggetto JSON {version, entries}.' }
    $keys = @($obj.PSObject.Properties | ForEach-Object { $_.Name })
    foreach ($k in $keys) { if (@('version', 'entries') -cnotcontains $k) { Stop-RamGuardConfig "catalog.json: chiave sconosciuta '$k'." } }
    if ($keys -cnotcontains 'version' -or $keys -cnotcontains 'entries') { Stop-RamGuardConfig 'catalog.json: servono le chiavi version ed entries.' }
    if (-not (Test-GuardFactNumber $obj.version) -or [double]$obj.version -ne 1) { Stop-RamGuardConfig 'catalog.json: version deve essere 1.' }
    $entries = $obj.entries
    if ($entries -isnot [array]) { Stop-RamGuardConfig 'catalog.json: entries deve essere un array.' }
    if ($entries.Count -gt $script:CatalogMaxEntries) { Stop-RamGuardConfig "catalog.json: troppe voci (massimo $($script:CatalogMaxEntries))." }
    $out = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    for ($i = 0; $i -lt $entries.Count; $i++) {
        $e = $entries[$i]; $where = "catalog.json entries[$i]"
        if (-not (Test-GuardPlainObject $e)) { Stop-RamGuardConfig "$where deve essere un oggetto {name, reason, category}." }
        $ek = @($e.PSObject.Properties | ForEach-Object { $_.Name })
        foreach ($k in $ek) { if (@('name', 'reason', 'category') -cnotcontains $k) { Stop-RamGuardConfig "$where : chiave sconosciuta '$k'." } }
        foreach ($k in 'name', 'reason', 'category') { if ($ek -cnotcontains $k) { Stop-RamGuardConfig "$where : manca '$k'." } }
        if (-not (Test-GuardValidProcessName $e.name)) { Stop-RamGuardConfig "$where : nome del processo non valido (jolly, percorso o caratteri non ammessi)." }
        if (Test-DenyListed $e.name) { Stop-RamGuardConfig "$where : '$($e.name)' e nella lista di protezione fissa." }
        if (-not (Test-GuardCatalogEntry $e)) { Stop-RamGuardConfig "$where : reason o category non validi (category: $($script:CatalogCategories -join ', '))." }
        $canon = (ConvertTo-GuardProcessName $e.name).ToLowerInvariant()
        if ($seen.ContainsKey($canon)) { Stop-RamGuardConfig "$where : voce duplicata per '$($e.name)'." }
        $seen[$canon] = $true
        $out.Add([pscustomobject][ordered]@{ name = (ConvertTo-GuardProcessName $e.name); reason = $e.reason; category = $e.category })
    }
    [pscustomobject]@{ Entries = $out.ToArray(); Sha256 = $sha }
}

# The entries only (callers that do not care about the hash).
function Read-GuardCatalog([string]$Path = '') {
    $r = Read-GuardCatalogChecked $Path
    $r.Entries
}

# 'A' | 'B' | 'C' | $null. Never throws; any doubt is $null.
function Get-UselessLevel($Fact, $Config, $Catalog) {
    try {
        if ((Test-Protected $Fact $Config).Protected) { return $null }

        $kl = Get-GuardProp $Config 'kill_list'   # assigned first: wrapping the call in @() would nest the array
        foreach ($e in $kl) {
            if (Test-GuardKillEntryMatch $e $Fact) { return 'A' }
        }

        # B and C never touch a console host (it serves the console of other processes) nor an orphan that shares its dead
        # parent pid with another live process (killing it would cut the console of its siblings). Only an owner kill_list
        # entry (level A) may name conhost. SharedDeadParent missing or not a bool counts as shared (fail closed).
        if (Test-GuardNameEqual 'conhost' $Fact.Name) { return $null }
        if ($Fact.ParentAlive -eq $false) {
            $sdp = Get-GuardProp $Fact 'SharedDeadParent'
            if (($sdp -isnot [bool]) -or $sdp) { return $null }
        }

        if ($Fact.HasVisibleWindow -eq $false) {
            $orphan = ($Fact.ParentAlive -eq $false)
            foreach ($e in @($Catalog)) {
                if (-not (Test-GuardCatalogEntry $e)) { continue }
                if (-not (Test-GuardNameEqual $e.name $Fact.Name)) { continue }
                if ($e.category -ceq 'orphan_only') {
                    if ($orphan -and ([double]$Fact.CpuPct60s -lt $script:CpuIdleBelow60s)) { return 'B' }
                }
                elseif ($e.category -ceq 'updater') {
                    if ($orphan -or ([double]$Fact.CpuPct60s -lt $script:CpuIdleBelow60s)) { return 'B' }
                }
            }
        }

        $he = Get-GuardProp $Config 'heuristic_enabled'
        if (($he -is [bool]) -and ($he -eq $true)) {
            $minMb = Get-GuardProp $Config 'heuristic_min_mb'
            if ((Test-GuardFactNumber $minMb) -and [double]$minMb -gt 0 -and [double]$minMb -le 1048576) {
                if (($Fact.HasVisibleWindow -eq $false) -and ($Fact.IsService -eq $false) -and ($Fact.InForeground -eq $false) -and
                    ($Fact.HasAudio -eq $false) -and ($Fact.Listening -eq $false) -and
                    ([double]$Fact.CpuPct5m -lt $script:CpuIdleBelow5m) -and
                    ([double]$Fact.AgeMin -gt $script:HeuristicMinAgeMin) -and
                    ([double]$Fact.PrivateMB -gt [double]$minMb)) {
                    return 'C'
                }
            }
        }
        $null
    }
    catch { $null }
}

# Facts to close, in order: level A, then B, then C; inside a level PrivateMB descending (ties: name, pid). Protected
# processes and processes without a level are never returned. The same process (pid + start time) is returned once.
# Callers should wrap the result in @() (a single victim is not unrolled into an array by PowerShell).
function Select-Victims($Facts, $Config, $Catalog) {
    $items = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($f in @($Facts)) {
        if ($null -eq $f) { continue }
        try {
            if ((Test-Protected $f $Config).Protected) { continue }
            $lvl = Get-UselessLevel $f $Config $Catalog
            if ($null -eq $lvl) { continue }
            $key = '{0}|{1}' -f [double]$f.Pid, $f.StartTime.Ticks
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            $items.Add([pscustomobject]@{ F = $f; Rank = [int]$script:LevelRank[$lvl]; MB = [double]$f.PrivateMB; Name = [string]$f.Name; Pid = [double]$f.Pid })
        }
        catch { continue }
    }
    @($items | Sort-Object @{ Expression = { $_.Rank }; Ascending = $true }, @{ Expression = { $_.MB }; Descending = $true }, @{ Expression = { $_.Name }; Ascending = $true }, @{ Expression = { $_.Pid }; Ascending = $true } | ForEach-Object { $_.F })
}
