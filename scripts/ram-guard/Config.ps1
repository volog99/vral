<#
  RAM Guard - data dir and owner configuration (spec sections 2, 3, 5, 6). Dot-sourced by scripts/ram-guard.ps1 and the
  self-test. Fails closed: any problem in ram-guard.json throws RamGuardConfigError (Italian message) and the bot must not
  act. Needs DenyList.ps1, Events.ps1 and Protect.ps1 (Test-GuardCmdFragment). Windows PowerShell 5.1 compatible, ASCII-only source.
#>

if (-not ('RamGuardConfigError' -as [type])) {
    Add-Type -TypeDefinition 'public class RamGuardConfigError : System.Exception { public RamGuardConfigError(string message) : base(message) {} public string Kind { get { return "RamGuardConfigError"; } } }'
}

$script:ConfigMaxBytes = 1MB
$script:ConfigMaxEntries = 500
$script:ConfigMaxNameLength = 255
$script:ConfigMaxPathLength = 520
$script:ConfigTopKeys = @('mode', 'thresholds', 'kill_list', 'protect', 'heuristic_enabled', 'heuristic_min_mb')
$script:ConfigModes = @('observe', 'dryrun', 'active')
$script:ConfigConditions = @('orphan', 'no_window', 'session_idle')
# name = @(min, max, integer-only)
$script:ConfigThresholdSpec = [ordered]@{
    high                 = @(1, 100, $false)
    low                  = @(1, 100, $false)
    consecutive_readings = @(1, 20, $true)
    cycle_seconds        = @(1, 3600, $true)
    kill_wait_seconds    = @(0, 60, $true)
    max_kills_per_hour   = @(0, 60, $true)
    cooldown_minutes     = @(0, 1440, $true)
}
$script:ConfigThresholdDefaults = [ordered]@{
    high = 85; low = 75; consecutive_readings = 3; cycle_seconds = 10; kill_wait_seconds = 3; max_kills_per_hour = 6; cooldown_minutes = 10
}

function Stop-RamGuardConfig([string]$Message) { throw (New-Object RamGuardConfigError($Message)) }

# %LOCALAPPDATA%\RyzhukRamGuard, or the absolute path in RYZHUK_RAMGUARD_DATA (tests). Resolving never creates anything.
function Get-RamGuardDataDir {
    $o = $env:RYZHUK_RAMGUARD_DATA
    if (-not [string]::IsNullOrWhiteSpace($o)) {
        if ($o -match '[\x00-\x1f]') { throw 'RYZHUK_RAMGUARD_DATA contiene caratteri di controllo.' }
        if ($o -notmatch '^([A-Za-z]:[\\/]|\\\\[^\\/])') { throw 'RYZHUK_RAMGUARD_DATA deve essere un percorso assoluto (X:\... oppure \\server\...).' }
        return [IO.Path]::GetFullPath($o)
    }
    if ([string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { throw 'LOCALAPPDATA non disponibile: cartella dati non determinabile.' }
    Join-Path $env:LOCALAPPDATA 'RyzhukRamGuard'
}

function Test-GuardJsonNumber($v) { ($v -is [int]) -or ($v -is [long]) -or ($v -is [double]) -or ($v -is [decimal]) }
function Test-GuardJsonInteger($v) { (Test-GuardJsonNumber $v) -and ([double]$v -eq [math]::Floor([double]$v)) }

# NOTE: '-is [pscustomobject]' is true for every object (it is the PSObject accelerator); test the real type name.
function Test-GuardJsonObject($v) { ($null -ne $v) -and ($v.GetType().FullName -eq 'System.Management.Automation.PSCustomObject') }
function Get-GuardKeys($obj) { @($obj.PSObject.Properties | ForEach-Object { $_.Name }) }

# Process name used in kill_list/protect: canonical, exact, no wildcards, no path characters.
function Assert-GuardProcessName($raw, [string]$where) {
    if ($raw -isnot [string]) { Stop-RamGuardConfig "$where : il nome del processo deve essere una stringa." }
    $n = ConvertTo-GuardProcessName $raw
    if ($n.Length -eq 0) { Stop-RamGuardConfig "$where : nome del processo vuoto." }
    if ($n.Length -gt $script:ConfigMaxNameLength) { Stop-RamGuardConfig "$where : nome del processo troppo lungo (max $($script:ConfigMaxNameLength))." }
    if ($n -match '[\x00-\x1f\x7f*?\[\]\\/:<>|"]') { Stop-RamGuardConfig "$where : il nome contiene caratteri non ammessi (jolly, percorso o controllo): '$n'." }
    $n
}

function Assert-GuardEntryPath($raw, [string]$where) {
    if ($raw -isnot [string]) { Stop-RamGuardConfig "$where : path deve essere una stringa." }
    if ($raw.Length -eq 0 -or $raw.Length -gt $script:ConfigMaxPathLength) { Stop-RamGuardConfig "$where : lunghezza del path non valida." }
    if ($raw -match '[\x00-\x1f\x7f*?<>|"]') { Stop-RamGuardConfig "$where : il path contiene caratteri non ammessi (jolly o controllo)." }
    if ($raw -notmatch '^[A-Za-z]:[\\/]') { Stop-RamGuardConfig "$where : il path deve essere assoluto (X:\...)." }
    foreach ($seg in ($raw -split '[\\/]')) { if ($seg -eq '..') { Stop-RamGuardConfig "$where : il path non puo contenere '..'." } }
    try { [IO.Path]::GetFullPath($raw) } catch { Stop-RamGuardConfig "$where : path non valido." }
}

function Resolve-GuardConfigPath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return (Join-Path (Get-RamGuardDataDir) 'ram-guard.json') }
    if ($Path -match '[\x00-\x1f*?<>|"]') { Stop-RamGuardConfig 'Percorso della configurazione non valido (jolly o caratteri di controllo).' }
    try { [IO.Path]::GetFullPath($Path) } catch { Stop-RamGuardConfig 'Percorso della configurazione non valido.' }
}

function Read-GuardConfigJson([string]$Full) {
    $len = ([IO.FileInfo]$Full).Length
    if ($len -gt $script:ConfigMaxBytes) { Stop-RamGuardConfig "ram-guard.json troppo grande ($len byte, massimo $($script:ConfigMaxBytes))." }
    try { $bytes = [IO.File]::ReadAllBytes($Full) } catch { Stop-RamGuardConfig "ram-guard.json non leggibile: $($_.Exception.Message)" }
    if ($bytes.Length -gt $script:ConfigMaxBytes) { Stop-RamGuardConfig 'ram-guard.json troppo grande.' }
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Stop-RamGuardConfig 'ram-guard.json contiene byte NUL (file non UTF-8 valido).' }
    $start = 0
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $start = 3 }
    try { $text = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($bytes, $start, $bytes.Length - $start) }
    catch { Stop-RamGuardConfig 'ram-guard.json non e UTF-8 valido.' }
    if ([string]::IsNullOrWhiteSpace($text)) { Stop-RamGuardConfig 'ram-guard.json e vuoto.' }
    try { $obj = $text | ConvertFrom-Json } catch { Stop-RamGuardConfig "ram-guard.json non e JSON valido: $($_.Exception.Message)" }
    if (-not (Test-GuardJsonObject $obj)) { Stop-RamGuardConfig 'ram-guard.json deve contenere un oggetto JSON.' }
    # Windows PowerShell 5.1 ConvertFrom-Json silently keeps the LAST of two equal keys: refuse such a file instead.
    $dup = Find-GuardDuplicateJsonKey $text
    if ($null -ne $dup) {
        if ($dup.Length -gt 60) { $dup = $dup.Substring(0, 60) }
        Stop-RamGuardConfig "ram-guard.json contiene una chiave duplicata ('$dup'): correggere il file."
    }
    $obj
}

# First duplicated object key (lower-cased, decoded) of an ALREADY PARSED JSON text, or $null. Tokenises strings and structural
# characters with one regex (a char loop would be slow on a 1 MB file) and keeps one key set per open object. Values are never
# looked at, so nothing but a key name can reach the message.
function Find-GuardDuplicateJsonKey([string]$Text) {
    if ([string]::IsNullOrEmpty($Text)) { return $null }
    $stack = New-Object System.Collections.Generic.List[object]
    $p1 = ''; $p2 = ''
    foreach ($m in [regex]::Matches($Text, '"(?:[^"\\]|\\.)*"|[{}\[\]:,]')) {
        $t = $m.Value
        $c = $t[0]
        if ($c -eq '{') { $stack.Add((New-Object 'System.Collections.Generic.HashSet[string]')) }
        elseif ($c -eq '[') { $stack.Add($null) }
        elseif ($c -eq '}' -or $c -eq ']') { if ($stack.Count -gt 0) { $stack.RemoveAt($stack.Count - 1) } }
        elseif ($c -eq ':') {
            if ($stack.Count -gt 0 -and $null -ne $stack[$stack.Count - 1] -and $p1.Length -ge 2 -and $p1[0] -eq '"' -and ($p2 -ceq '{' -or $p2 -ceq ',')) {
                $k = $p1.Substring(1, $p1.Length - 2)
                try { $k = [regex]::Unescape($k) } catch { }
                $k = $k.ToLowerInvariant()
                if (-not $stack[$stack.Count - 1].Add($k)) { return $k }
            }
        }
        $p2 = $p1; $p1 = $t
    }
    $null
}

function New-GuardDefaultConfig {
    $t = [pscustomobject]([ordered]@{} + $script:ConfigThresholdDefaults)
    [pscustomobject][ordered]@{
        mode              = 'dryrun'
        thresholds        = $t
        kill_list         = @()
        protect           = @()
        heuristic_enabled = $false
        heuristic_min_mb  = 300
    }
}

# Reads and validates ram-guard.json. Missing file = defaults (mode dryrun, nothing to kill). Anything else wrong throws
# RamGuardConfigError. A kill_list entry matching the deny list is refused: one refused_entry event per entry, then throw.
function Read-RamGuardConfig([string]$Path = '', [switch]$NoAudit) {
    $full = Resolve-GuardConfigPath $Path
    if ([IO.Directory]::Exists($full)) { Stop-RamGuardConfig 'Il percorso della configurazione e una cartella, non un file.' }
    $cfg = New-GuardDefaultConfig
    if (-not [IO.File]::Exists($full)) { return $cfg }
    $obj = Read-GuardConfigJson $full

    foreach ($k in (Get-GuardKeys $obj)) {
        if ($script:ConfigTopKeys -cnotcontains $k) { Stop-RamGuardConfig "Chiave sconosciuta nella configurazione: '$k'." }
    }
    if ((Get-GuardKeys $obj) -ccontains 'mode') {
        $m = $obj.mode
        if ($m -isnot [string] -or $script:ConfigModes -cnotcontains $m) { Stop-RamGuardConfig "mode deve essere uno tra: $($script:ConfigModes -join ', ')." }
        $cfg.mode = $m
    }
    if ((Get-GuardKeys $obj) -ccontains 'thresholds') {
        $t = $obj.thresholds
        if (-not (Test-GuardJsonObject $t)) { Stop-RamGuardConfig 'thresholds deve essere un oggetto.' }
        foreach ($k in (Get-GuardKeys $t)) {
            if (-not $script:ConfigThresholdSpec.Contains($k) -or $k -cne $k.ToLowerInvariant()) { Stop-RamGuardConfig "Soglia sconosciuta: '$k'." }
            $v = $t.$k
            $spec = $script:ConfigThresholdSpec[$k]
            if (-not (Test-GuardJsonNumber $v)) { Stop-RamGuardConfig "thresholds.$k deve essere un numero." }
            if ($spec[2] -and -not (Test-GuardJsonInteger $v)) { Stop-RamGuardConfig "thresholds.$k deve essere un intero." }
            if ([double]$v -lt $spec[0] -or [double]$v -gt $spec[1]) { Stop-RamGuardConfig "thresholds.$k fuori intervallo ($($spec[0])..$($spec[1]))." }
            $cfg.thresholds.$k = $v
        }
    }
    if ([double]$cfg.thresholds.low -ge [double]$cfg.thresholds.high) {
        Stop-RamGuardConfig "Soglie incoerenti: la soglia bassa ($($cfg.thresholds.low)) deve essere minore della soglia alta ($($cfg.thresholds.high))."
    }
    if ((Get-GuardKeys $obj) -ccontains 'heuristic_enabled') {
        if ($obj.heuristic_enabled -isnot [bool]) { Stop-RamGuardConfig 'heuristic_enabled deve essere true o false.' }
        $cfg.heuristic_enabled = $obj.heuristic_enabled
    }
    if ((Get-GuardKeys $obj) -ccontains 'heuristic_min_mb') {
        $v = $obj.heuristic_min_mb
        if (-not (Test-GuardJsonInteger $v) -or [double]$v -lt 1 -or [double]$v -gt 1048576) { Stop-RamGuardConfig 'heuristic_min_mb deve essere un intero tra 1 e 1048576.' }
        $cfg.heuristic_min_mb = $v
    }
    if ((Get-GuardKeys $obj) -ccontains 'protect') {
        $p = $obj.protect
        if ($p -isnot [array]) { Stop-RamGuardConfig 'protect deve essere un array di nomi di processo.' }
        if ($p.Count -gt $script:ConfigMaxEntries) { Stop-RamGuardConfig "protect ha troppe voci (massimo $($script:ConfigMaxEntries))." }
        $names = New-Object System.Collections.Generic.List[string]
        for ($i = 0; $i -lt $p.Count; $i++) {
            $n = Assert-GuardProcessName $p[$i] "protect[$i]"
            if (-not ($names | Where-Object { [string]::Equals($_, $n, [StringComparison]::OrdinalIgnoreCase) })) { $names.Add($n) }
        }
        $cfg.protect = $names.ToArray()
    }
    $refused = New-Object System.Collections.Generic.List[string]
    if ((Get-GuardKeys $obj) -ccontains 'kill_list') {
        $kl = $obj.kill_list
        if ($kl -isnot [array]) { Stop-RamGuardConfig 'kill_list deve essere un array di voci.' }
        if ($kl.Count -gt $script:ConfigMaxEntries) { Stop-RamGuardConfig "kill_list ha troppe voci (massimo $($script:ConfigMaxEntries))." }
        $entries = New-Object System.Collections.Generic.List[object]
        $seen = @{}
        for ($i = 0; $i -lt $kl.Count; $i++) {
            $e = $kl[$i]; $where = "kill_list[$i]"
            if (-not (Test-GuardJsonObject $e)) { Stop-RamGuardConfig "$where deve essere un oggetto {name, path?, min_age_min?, condition?}." }
            foreach ($k in (Get-GuardKeys $e)) {
                if (@('name', 'path', 'min_age_min', 'condition', 'cmdline_contains', 'allow_listening') -cnotcontains $k) { Stop-RamGuardConfig "$where : chiave sconosciuta '$k'." }
            }
            if ((Get-GuardKeys $e) -cnotcontains 'name') { Stop-RamGuardConfig "$where : manca 'name'." }
            $name = Assert-GuardProcessName $e.name $where
            $entryPath = $null
            if ((Get-GuardKeys $e) -ccontains 'path') { $entryPath = Assert-GuardEntryPath $e.path $where }
            $minAge = 0
            if ((Get-GuardKeys $e) -ccontains 'min_age_min') {
                if (-not (Test-GuardJsonInteger $e.min_age_min) -or [double]$e.min_age_min -lt 0 -or [double]$e.min_age_min -gt 525600) { Stop-RamGuardConfig "$where : min_age_min deve essere un intero tra 0 e 525600." }
                $minAge = $e.min_age_min
            }
            $cond = $null
            if ((Get-GuardKeys $e) -ccontains 'condition') {
                if ($e.condition -isnot [string] -or $script:ConfigConditions -cnotcontains $e.condition) { Stop-RamGuardConfig "$where : condition deve essere uno tra: $($script:ConfigConditions -join ', ')." }
                $cond = $e.condition
            }
            # cmdline_contains: the fragment is never echoed in an error (a command line may hold secrets).
            $frag = $null
            if ((Get-GuardKeys $e) -ccontains 'cmdline_contains') {
                if (-not (Test-GuardCmdFragment $e.cmdline_contains)) { Stop-RamGuardConfig "$where : cmdline_contains deve essere una stringa di $($script:GuardCmdFragMin)..$($script:GuardCmdFragMax) caratteri, senza caratteri di controllo e non solo spazi." }
                $frag = $e.cmdline_contains
            }
            # A short fragment ("claude", ".exe") would name the whole program, not one instance: it needs a condition.
            if ($null -ne $frag -and $frag.Length -lt $script:GuardCmdFragMinNoCond -and $null -eq $cond) {
                Stop-RamGuardConfig "$where : un cmdline_contains di meno di $($script:GuardCmdFragMinNoCond) caratteri richiede anche una 'condition'."
            }
            if ($cond -ceq 'session_idle') {
                if ((Get-GuardKeys $e) -cnotcontains 'min_age_min' -or [double]$minAge -lt $script:GuardSessionIdleMinAge) { Stop-RamGuardConfig "$where : la condizione session_idle richiede min_age_min >= $($script:GuardSessionIdleMinAge)." }
            }
            # allow_listening: exact JSON true or false, and only on a narrow entry (cmdline_contains or session_idle).
            $allowListening = $false
            if ((Get-GuardKeys $e) -ccontains 'allow_listening') {
                if ($e.allow_listening -isnot [bool]) { Stop-RamGuardConfig "$where : allow_listening deve essere true o false." }
                if ($null -eq $frag -and $cond -cne 'session_idle') { Stop-RamGuardConfig "$where : allow_listening e ammesso solo su una voce stretta (cmdline_contains o session_idle)." }
                $allowListening = [bool]$e.allow_listening
            }
            $key = ($name.ToLowerInvariant() + '|' + $(if ($entryPath) { $entryPath.ToLowerInvariant() } else { '' }) + '|' + $(if ($null -ne $frag) { $frag.ToLowerInvariant() } else { '' }) + '|' + $(if ($cond -ceq 'session_idle') { 'si' } else { '' }))
            if ($seen.ContainsKey($key)) { Stop-RamGuardConfig "$where : voce duplicata per '$name'." }
            $seen[$key] = $true
            if (Test-DenyListed $name) { $refused.Add($name) }
            $entries.Add([pscustomobject][ordered]@{ name = $name; path = $entryPath; min_age_min = $minAge; condition = $cond; cmdline_contains = $frag; allow_listening = $allowListening })
        }
        $cfg.kill_list = $entries.ToArray()
    }
    if ($refused.Count -gt 0) {
        $note = ''
        # -NoAudit (-Status, -Arm validation): read only, no refused_entry event is appended to the audit log.
        if (-not $NoAudit) { foreach ($r in $refused) {
            try { Write-GuardEvent 'refused_entry' @{ name = $r; reason = 'deny_list'; outcome = 'refused' } }
            catch { $note = ' (impossibile scrivere l''evento refused_entry)' }
        } }
        Stop-RamGuardConfig ("Voce kill_list rifiutata: il processo e nella lista di protezione fissa ({0}). Il bot non parte.{1}" -f ($refused -join ', '), $note)
    }
    $cfg
}
