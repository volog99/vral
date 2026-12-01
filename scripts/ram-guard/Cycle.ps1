<#
  RAM Guard - cycle, closing of one process, modes (spec sections 3, 5, 6, 7, 8, 9). Dot-sourced by scripts/ram-guard.ps1
  and the self-test. Needs DenyList.ps1, Events.ps1, Config.ps1, Protect.ps1, Classify.ps1, Facts.ps1.
  Windows PowerShell 5.1 compatible, ASCII-only source.

  Design rule: FAIL CLOSED everywhere. Anything unreadable, unexpected or inconsistent means "do not close anything":
  memory, config, state.json, catalog, facts, the event log, the clock. Every such degraded mode is also REPORTED
  (event type 'degraded', once per transition: appeared / cleared), so a silent "never acts" cannot go unnoticed.

  Invoke-Cycle($State, $Config, $Deps) -> state. Never throws. $Deps is an optional hashtable of test seams:
    GetMemory {} -> @{UsedPct;FreeMB}      GetFacts {} -> facts           GetDegraded {} -> names of degraded fact sources
    Stop {param($fact)} -> result string   Sleep {param($ms)}             Now {} -> [datetime]
    IsOff {} -> [bool]                     Catalog = entries array        Armed = [bool] ($true only with -Arm)
  Without a dep the real implementation is used (Get-MemoryState, Get-ProcessFacts, Stop-Victim, Start-Sleep, ...).
  Active mode closes a process ONLY when Armed is exactly $true AND the file ram-guard.off does not exist; otherwise it
  behaves like observe (would_kill events only).

  Stop-Victim($Fact) -> 'killed' | 'gone' | 'failed' | 'identity_changed' | 'protected'
  (protected is added to the brief's four values: the fresh fact is protected, or the pid is on a never-kill list.)
#>

$script:GuardStopWaitMs = 5000                 # CloseMainWindow, then this long, then the forced kill
$script:GuardStartSlackSec = 0.5               # start time tolerance between the fact, the fresh fact and the process handle
$script:GuardStateMaxBytes = 256KB
$script:GuardCycleDeps = $null                 # deps of the cycle in progress (event timestamps use its injected clock)
$script:GuardStateMaxKills = 200
$script:GuardStateMaxCooldown = 500
$script:GuardBlockedKills = 60                 # a corrupt state.json counts as this many kills in the last hour (>= any allowed cap)
$script:GuardHourTicks = [TimeSpan]::FromHours(1).Ticks
$script:GuardMinStateTicks = (New-Object DateTime(2000, 1, 1, 0, 0, 0, [DateTimeKind]::Utc)).Ticks
$script:GuardFlaggedMax = 500
$script:GuardCycleCatalogSha = ''               # SHA-256 of the catalog bytes the running cycle parsed ('' = injected catalog / none read)
$script:GuardLastStopPath = ''                 # 'gentle' | 'forced' (test visibility only)
# Degraded sources decided by the cycle itself; every other name comes from Facts.ps1 and is carried over cycles that
# do not read the facts.
$script:GuardCycleLevelDegraded = @('memory_unreadable', 'state_unreadable', 'state_unwritable', 'config_invalid', 'catalog_unavailable', 'events_unwritable', 'cycle_error')
$script:GuardDegradedNamePattern = '^[a-z][a-z_]{0,39}$'

# ---- state.json ---------------------------------------------------------------------------------------------------------------
function New-GuardState {
    [pscustomobject][ordered]@{
        HighCount = 0; Pressure = $false; Kills = [long[]]@(); Cooldown = @{}; Degraded = [string[]]@()
        ReadProblem = ''; Flagged = @{}
    }
}

# A corrupt / unreadable / hostile state must never mean "no limits": it counts as a full hour of kills.
function Get-GuardBlockedState([datetime]$Now, [string]$Problem) {
    $s = New-GuardState
    $stamps = New-Object 'System.Collections.Generic.List[long]'
    for ($i = 0; $i -lt $script:GuardBlockedKills; $i++) { $stamps.Add([long]$Now.Ticks) }
    $s.Kills = $stamps.ToArray()
    $s.ReadProblem = $Problem
    $s
}

function Test-GuardStateObject($S) {
    try {
        if (-not (Test-GuardPlainObject $S)) { return $false }
        foreach ($k in 'HighCount', 'Pressure', 'Kills', 'Cooldown', 'Degraded', 'ReadProblem', 'Flagged') { if (-not (Test-GuardHasProp $S $k)) { return $false } }
        if (-not (Test-GuardFactInteger $S.HighCount) -or [double]$S.HighCount -lt 0 -or [double]$S.HighCount -gt 1000000) { return $false }
        if ($S.Pressure -isnot [bool]) { return $false }
        if ($S.Kills -isnot [array]) { return $false }
        foreach ($k in $S.Kills) { if (-not (Test-GuardFactInteger $k)) { return $false } }
        if ($S.Cooldown -isnot [hashtable]) { return $false }
        foreach ($k in @($S.Cooldown.Keys)) { if (-not (Test-GuardFactInteger $S.Cooldown[$k])) { return $false } }
        if ($S.Degraded -isnot [array]) { return $false }
        if ($S.ReadProblem -isnot [string]) { return $false }
        if ($S.Flagged -isnot [hashtable]) { return $false }
        $true
    }
    catch { $false }
}

# Reads state.json. Missing file = fresh state. Any other problem = blocked state (see Get-GuardBlockedState). Never throws.
function Read-GuardState([string]$Path, [datetime]$Now) {
    try {
        if ([string]::IsNullOrWhiteSpace($Path) -or $Path -match '[\x00-\x1f]') { return (Get-GuardBlockedState $Now 'state_path_invalid') }
        $full = [IO.Path]::GetFullPath($Path)
        if ([IO.Directory]::Exists($full)) { return (Get-GuardBlockedState $Now 'state_is_directory') }
        if (-not [IO.File]::Exists($full)) { return (New-GuardState) }
        if (([IO.FileInfo]$full).Length -gt $script:GuardStateMaxBytes) { return (Get-GuardBlockedState $Now 'state_too_large') }
        $bytes = [IO.File]::ReadAllBytes($full)
        if ($bytes.Length -gt $script:GuardStateMaxBytes) { return (Get-GuardBlockedState $Now 'state_too_large') }
        if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { return (Get-GuardBlockedState $Now 'state_nul') }
        $start = 0
        if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $start = 3 }
        try { $text = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($bytes, $start, $bytes.Length - $start) }
        catch { return (Get-GuardBlockedState $Now 'state_not_utf8') }
        if ([string]::IsNullOrWhiteSpace($text)) { return (Get-GuardBlockedState $Now 'state_empty') }
        try { $obj = $text | ConvertFrom-Json } catch { return (Get-GuardBlockedState $Now 'state_not_json') }
        if (-not (Test-GuardPlainObject $obj)) { return (Get-GuardBlockedState $Now 'state_not_object') }
        $keys = @($obj.PSObject.Properties | ForEach-Object { $_.Name })
        foreach ($k in $keys) { if (@('version', 'high_count', 'pressure', 'kills', 'cooldown', 'degraded') -cnotcontains $k) { return (Get-GuardBlockedState $Now 'state_unknown_key') } }
        $ver = Get-GuardProp $obj 'version'
        if (-not (Test-GuardFactNumber $ver) -or [double]$ver -ne 1) { return (Get-GuardBlockedState $Now 'state_version') }

        $s = New-GuardState
        if ($keys -ccontains 'high_count') {
            $hc = Get-GuardProp $obj 'high_count'
            if (-not (Test-GuardFactInteger $hc) -or [double]$hc -lt 0 -or [double]$hc -gt 1000000) { return (Get-GuardBlockedState $Now 'state_high_count') }
            $s.HighCount = 0   # validated, then dropped: readings taken before a restart are not consecutive with the next ones
        }
        if ($keys -ccontains 'pressure') {
            $pr = Get-GuardProp $obj 'pressure'
            if ($pr -isnot [bool]) { return (Get-GuardBlockedState $Now 'state_pressure') }
            $s.Pressure = $false   # validated, then dropped: a restart must re-earn pressure with the full hysteresis
        }
        $maxKill = $Now.Ticks + [TimeSpan]::FromMinutes(5).Ticks
        if ($keys -ccontains 'kills') {
            $ks = Get-GuardProp $obj 'kills'
            if ($ks -isnot [array] -or $ks.Count -gt $script:GuardStateMaxKills) { return (Get-GuardBlockedState $Now 'state_kills') }
            $l = New-Object 'System.Collections.Generic.List[long]'
            foreach ($k in $ks) {
                if (-not (Test-GuardFactInteger $k) -or [double]$k -lt $script:GuardMinStateTicks -or [double]$k -gt $maxKill) { return (Get-GuardBlockedState $Now 'state_kills') }
                $l.Add([long]$k)
            }
            $s.Kills = $l.ToArray()
        }
        $maxCool = $Now.Ticks + [TimeSpan]::FromMinutes(1441).Ticks
        if ($keys -ccontains 'cooldown') {
            $cd = Get-GuardProp $obj 'cooldown'
            if (-not (Test-GuardPlainObject $cd)) { return (Get-GuardBlockedState $Now 'state_cooldown') }
            $n = 0
            foreach ($p in $cd.PSObject.Properties) {
                $n++
                if ($n -gt $script:GuardStateMaxCooldown -or -not (Test-GuardValidProcessName $p.Name)) { return (Get-GuardBlockedState $Now 'state_cooldown') }
                $v = $p.Value
                if (-not (Test-GuardFactInteger $v) -or [double]$v -lt $script:GuardMinStateTicks -or [double]$v -gt $maxCool) { return (Get-GuardBlockedState $Now 'state_cooldown') }
                $s.Cooldown[([string]$p.Name).ToLowerInvariant()] = [long]$v
            }
        }
        if ($keys -ccontains 'degraded') {
            $dg = Get-GuardProp $obj 'degraded'
            if ($dg -isnot [array] -or $dg.Count -gt 20) { return (Get-GuardBlockedState $Now 'state_degraded') }
            $l = New-Object 'System.Collections.Generic.List[string]'
            foreach ($d in $dg) {
                if ($d -isnot [string] -or $d -cnotmatch $script:GuardDegradedNamePattern) { return (Get-GuardBlockedState $Now 'state_degraded') }
                $l.Add($d)
            }
            $s.Degraded = $l.ToArray()
        }
        # The blocked hour of an earlier corrupt read survives a restart (its stamps are still in the file).
        if (($s.Degraded -ccontains 'state_unreadable') -and $s.Kills.Count -ge $script:GuardBlockedKills) { $s.ReadProblem = 'state_unreadable_persisted' }
        $s
    }
    catch { Get-GuardBlockedState $Now 'state_unreadable' }
}

# Atomic write (temp file + replace/move in the same folder), UTF-8 without BOM. $true on success, never throws.
function Write-GuardState($State, [string]$Path) {
    $tmp = $null
    try {
        if (-not (Test-GuardStateObject $State)) { return $false }
        if ([string]::IsNullOrWhiteSpace($Path) -or $Path -match '[\x00-\x1f]') { return $false }
        $full = [IO.Path]::GetFullPath($Path)
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($full))
        $cd = [ordered]@{}
        foreach ($k in @($State.Cooldown.Keys | Sort-Object)) { $cd[[string]$k] = [long]$State.Cooldown[$k] }
        $kills = @($State.Kills | Sort-Object | Select-Object -Last $script:GuardStateMaxKills | ForEach-Object { [long]$_ })
        $doc = [ordered]@{
            version = 1; high_count = [int]$State.HighCount; pressure = [bool]$State.Pressure
            kills = $kills; cooldown = $cd; degraded = @($State.Degraded | ForEach-Object { [string]$_ })
        }
        $json = $doc | ConvertTo-Json -Compress -Depth 4
        $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($json)
        $tmp = $full + '.' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.tmp'
        [IO.File]::WriteAllBytes($tmp, $bytes)
        if ([IO.File]::Exists($full)) { [IO.File]::Replace($tmp, $full, [NullString]::Value) } else { [IO.File]::Move($tmp, $full) }
        $tmp = $null
        $true
    }
    catch { $false }
    finally { if ($null -ne $tmp) { try { [IO.File]::Delete($tmp) } catch { } } }
}

# ---- Stop-Victim ----------------------------------------------------------------------------------------------------------
function Test-GuardStartMatch([datetime]$A, [datetime]$B) {
    [math]::Abs(($A.ToUniversalTime() - $B.ToUniversalTime()).TotalSeconds) -le $script:GuardStartSlackSec
}

# Closes ONE process. The fact was read earlier (selection); before anything is closed the process is looked at again:
# name, path AND start time must still be the same (a recycled pid is another program), and the FRESH fact must still pass
# every protection AND still be the same level of useless (-Level/-Catalog: a B/C victim that opened a window after the
# selection is not closed). Gentle close first (CloseMainWindow), forced kill only after the wait.
# -MayAct {} -> [bool] is asked before the gentle close and again right before the forced kill (after the wait): anything but
# exactly $true (flag appeared, marker gone, exception) returns 'not_allowed' and nothing is killed.
# -ReadFacts {param($pid)} and -LockPath are test seams of the fresh read.
# $true only when the check block says exactly [bool]$true. No block (callers that do not pass one) = allowed: the cycle
# always passes one.
function Test-GuardStopAllowed($MayAct) {
    if ($null -eq $MayAct) { return $true }
    if ($MayAct -isnot [scriptblock]) { return $false }
    try { $r = & $MayAct; return (($r -is [bool]) -and $r) } catch { return $false }
}

function Stop-Victim {
    param($Fact, $Config = $null, [string]$LockPath = '', $ReadFacts = $null, $MayAct = $null, $Catalog = $null, [string]$Level = '', [bool]$RequireLevel = $false)
    $script:GuardLastStopPath = ''
    $proc = $null
    try {
        if ((Get-GuardFactProblem $Fact) -ne '') { return 'failed' }
        # Never-kill lists first, before any process is touched: deny list (name and image name), the bot itself and its ancestors.
        if (Test-DenyListed $Fact.Name) { return 'protected' }
        $cleanPath = Get-GuardCleanPath $Fact.Path
        if ($null -ne $cleanPath) {
            $leaf = Get-GuardPathLeafName $cleanPath
            if ($leaf.Length -gt 0 -and (Test-DenyListed $leaf)) { return 'protected' }
        }
        if ((Get-GuardSelfPids) -contains [double]$Fact.Pid) { return 'protected' }
        if ([double]$Fact.Pid -gt [int]::MaxValue) { return 'failed' }
        $procId = [int]$Fact.Pid

        # GetProcessById opens nothing yet: reading .Handle ONCE opens and caches the handle in this Process object. Every later
        # check (HasExited, StartTime, WaitForExit) and the final Kill() go through that same handle, which pins the process
        # (a pid cannot be reused while a handle is open).
        try { $proc = [Diagnostics.Process]::GetProcessById($procId) } catch { return 'gone' }
        try { [void]$proc.Handle } catch { try { if ($proc.HasExited) { return 'gone' } } catch { }; return 'failed' }
        try { if ($proc.HasExited) { return 'gone' } } catch { return 'failed' }
        $started = $null
        try { $started = $proc.StartTime } catch { return 'failed' }
        if (-not (Test-GuardStartMatch $started $Fact.StartTime)) { return 'identity_changed' }

        # Fresh read of the process (exactly one fact for this pid, or nothing is closed).
        $got = $null
        try {
            if ($ReadFacts -is [scriptblock]) { $got = & $ReadFacts $procId }
            else { $got = Get-ProcessFacts -OnlyPid @($procId) -LockPath $LockPath }
        }
        catch { return 'failed' }
        $cands = New-Object System.Collections.Generic.List[object]
        foreach ($c in @($got)) {
            if ($null -eq $c -or -not (Test-GuardPlainObject $c) -or -not (Test-GuardHasProp $c 'Pid')) { continue }
            $cp = Get-GuardProp $c 'Pid'
            if ((Test-GuardFactNumber $cp) -and [double]$cp -eq [double]$procId) { $cands.Add($c) }
        }
        if ($cands.Count -ne 1) {
            try { if ($proc.HasExited) { return 'gone' } } catch { }
            return 'failed'
        }
        $fresh = $cands[0]
        if ((Get-GuardFactProblem $fresh) -ne '') { return 'protected' }
        if (-not (Test-GuardNameEqual $fresh.Name $Fact.Name)) { return 'identity_changed' }
        $p1 = Get-GuardCleanPath $Fact.Path
        $p2 = Get-GuardCleanPath $fresh.Path
        if ($null -eq $p1 -or $null -eq $p2 -or -not [string]::Equals($p1, $p2, [StringComparison]::OrdinalIgnoreCase)) { return 'identity_changed' }
        if (-not (Test-GuardStartMatch $fresh.StartTime $Fact.StartTime)) { return 'identity_changed' }
        if ((Test-Protected $fresh $Config).Protected) { return 'protected' }
        # -RequireLevel (the cycle always sets it): an empty level is not "no check", it is "not sure" => protected
        if ($RequireLevel -and $Level -eq '') { return 'protected' }
        if ($Level -ne '') {
            $fl = Get-UselessLevel $fresh $Config $Catalog
            if ($null -eq $fl -or $fl -cne $Level) { return 'protected' }
        }

        # Gentle close, wait, then (and only then) the forced kill, after the identity was verified once more.
        if (-not (Test-GuardStopAllowed $MayAct)) { return 'not_allowed' }
        try { [void]$proc.CloseMainWindow() } catch { }
        $exited = $false
        try { $exited = $proc.WaitForExit($script:GuardStopWaitMs) } catch { $exited = $false }
        if ($exited) { $script:GuardLastStopPath = 'gentle'; return 'killed' }
        try {
            if ($proc.HasExited) { $script:GuardLastStopPath = 'gentle'; return 'killed' }
            if (-not (Test-GuardStartMatch $proc.StartTime $Fact.StartTime)) { return 'identity_changed' }
        }
        catch { return 'failed' }
        if ((Get-GuardSelfPids) -contains [double]$procId) { return 'protected' }
        if (-not (Test-GuardStopAllowed $MayAct)) { return 'not_allowed' }   # the flag may have appeared during the wait
        try { $proc.Kill() } catch { try { if (-not $proc.HasExited) { return 'failed' } } catch { return 'failed' } }
        $script:GuardLastStopPath = 'forced'
        try { [void]$proc.WaitForExit($script:GuardStopWaitMs) } catch { }
        try { if ($proc.HasExited) { return 'killed' } } catch { }
        'failed'
    }
    catch { 'failed' }
    finally { if ($null -ne $proc) { try { $proc.Dispose() } catch { } } }
}

# ---- cycle helpers --------------------------------------------------------------------------------------------------------
function Get-GuardDepBlock($Deps, [string]$Name) {
    if ($Deps -is [hashtable]) {
        $v = $Deps[$Name]
        if ($v -is [scriptblock]) { return $v }
    }
    $null
}

function Get-GuardNowValue($Deps) {
    $b = Get-GuardDepBlock $Deps 'Now'
    if ($null -ne $b) { $v = & $b } else { $v = [datetime]::UtcNow }
    if ($v -isnot [datetime]) { throw 'Now returned something that is not a datetime.' }
    $v.ToUniversalTime()
}

# [double] 0 < UsedPct <= 100, or $null for anything else (unreadable, NaN, out of range, throws).
function Read-GuardMemory($Deps) {
    try {
        $b = Get-GuardDepBlock $Deps 'GetMemory'
        if ($null -ne $b) { $m = & $b } else { $m = Get-MemoryState }
        if ($null -eq $m) { return $null }
        $v = $null
        if ($m -is [hashtable]) { $v = $m['UsedPct'] }
        elseif (Test-GuardPlainObject $m) { $v = Get-GuardProp $m 'UsedPct' }
        if (-not (Test-GuardFactNumber $v)) { return $null }
        $d = [double]$v
        if ($d -le 0 -or $d -gt 100) { return $null }
        $d
    }
    catch { $null }
}

# The event timestamp comes from the injected clock of the running cycle ($script:GuardCycleDeps), wall clock if that fails.
function Send-GuardCycleEvent([string]$Type, [hashtable]$Fields) {
    $at = $null
    try { $at = Get-GuardNowValue $script:GuardCycleDeps } catch { $at = $null }
    try { Write-GuardEvent $Type $Fields $at; $true } catch { $false }
}

# Persist right now (after every kill / failure), not only at the end of the cycle: a crash mid-cycle must not lose the count.
function Save-GuardStateNow($St, $Ctx) {
    if ($Ctx.NoWrite -or $null -eq $Ctx.StatePath) { return $true }
    $ok = Write-GuardState $St $Ctx.StatePath
    if (-not $ok) { if (-not $Ctx.Cycle.Contains('state_unwritable')) { $Ctx.Cycle.Add('state_unwritable') } }
    $ok
}

# One report per key until the flag map is cleared (pressure ends): no event flood while the same condition lasts.
function Send-GuardFlaggedEvent($St, [string]$Key, [string]$Type, [hashtable]$Fields) {
    if ($St.Flagged.ContainsKey($Key)) { return }
    if ($St.Flagged.Count -ge $script:GuardFlaggedMax) { $St.Flagged = @{} }
    $St.Flagged[$Key] = $true
    [void](Send-GuardCycleEvent $Type $Fields)
}

# The audit trail must work BEFORE a process is closed (Write-GuardEvent throws on an unwritable log).
function Test-GuardEventLogWritable {
    try {
        $dir = Get-RamGuardDataDir
        [void][IO.Directory]::CreateDirectory($dir)
        $fs = [IO.File]::Open((Join-Path $dir 'events.jsonl'), [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        $fs.Dispose()
        $true
    }
    catch { $false }
}

# $true unless the check ran and positively said "not off" (exactly [bool]$false). A directory named ram-guard.off counts.
function Test-GuardOffFile($Deps) {
    try {
        $b = Get-GuardDepBlock $Deps 'IsOff'
        if ($null -ne $b) { $r = & $b; return (($r -isnot [bool]) -or $r) }
        $p = Join-Path (Get-RamGuardDataDir) 'ram-guard.off'
        [IO.File]::Exists($p) -or [IO.Directory]::Exists($p)
    }
    catch { $true }
}

function Test-GuardArmed($Deps) {
    if ($Deps -isnot [hashtable]) { return $false }
    $a = $Deps['Armed']
    ($a -is [bool]) -and $a
}

# The ONE gate for every action: '' when the guard may close something right now, else the reason. Order: armed (exact bool),
# ram-guard.off, then the optional MayAct dep (the CLI re-reads emergency-stop.flag and the armed marker there). Anything but
# an exact $true from MayAct, or an exception, means no.
function Get-GuardActBlock($Deps) {
    if (-not (Test-GuardArmed $Deps)) { return 'not_armed' }
    if (Test-GuardOffFile $Deps) { return 'off_file' }
    # a MayAct entry that is present but not a script block is a broken gate: no
    if ($Deps -is [hashtable] -and $Deps.ContainsKey('MayAct') -and $Deps['MayAct'] -isnot [scriptblock]) { return 'not_allowed' }
    $b = Get-GuardDepBlock $Deps 'MayAct'
    if ($null -ne $b) {
        $ok = $false
        try { $r = & $b; $ok = (($r -is [bool]) -and $r) } catch { $ok = $false }
        if (-not $ok) { return 'not_allowed' }
    }
    ''
}
function Test-GuardMayAct($Deps) { (Get-GuardActBlock $Deps) -ceq '' }

function Test-GuardCycleConfig($Config) {
    try {
        if (-not (Test-GuardPlainObject $Config)) { return $false }
        $mode = Get-GuardProp $Config 'mode'
        if ($mode -isnot [string] -or $script:ConfigModes -cnotcontains $mode) { return $false }
        $th = Get-GuardProp $Config 'thresholds'
        if (-not (Test-GuardPlainObject $th)) { return $false }
        $v = @{}
        foreach ($k in 'high', 'low', 'consecutive_readings', 'kill_wait_seconds', 'max_kills_per_hour', 'cooldown_minutes') {
            $x = Get-GuardProp $th $k
            if (-not (Test-GuardFactNumber $x)) { return $false }
            $v[$k] = [double]$x
        }
        if ($v.high -lt 1 -or $v.high -gt 100 -or $v.low -lt 1 -or $v.low -gt 100 -or $v.low -ge $v.high) { return $false }
        if ($v.consecutive_readings -lt 1 -or $v.consecutive_readings -gt 100 -or $v.consecutive_readings -ne [math]::Floor($v.consecutive_readings)) { return $false }
        if ($v.kill_wait_seconds -lt 0 -or $v.kill_wait_seconds -gt 60) { return $false }
        if ($v.max_kills_per_hour -lt 0 -or $v.max_kills_per_hour -gt 60 -or $v.max_kills_per_hour -ne [math]::Floor($v.max_kills_per_hour)) { return $false }
        if ($v.cooldown_minutes -lt 0 -or $v.cooldown_minutes -gt 1440) { return $false }
        if ((Get-GuardProp $Config 'kill_list') -isnot [array] -or (Get-GuardProp $Config 'protect') -isnot [array]) { return $false }
        $true
    }
    catch { $false }
}

# Drops what has expired: kills older than an hour, finished cooldowns. A blocked state frees itself when its stamps expire.
function Initialize-GuardCycleState($St, [datetime]$Now) {
    $cut = $Now.Ticks - $script:GuardHourTicks
    $St.Kills = [long[]]@(@($St.Kills) | Where-Object { [long]$_ -gt $cut } | ForEach-Object { [long]$_ })
    foreach ($k in @($St.Cooldown.Keys)) { if ([long]$St.Cooldown[$k] -le $Now.Ticks) { $St.Cooldown.Remove($k) } }
    if ($St.ReadProblem -ne '' -and $St.Kills.Count -lt $script:GuardBlockedKills) { $St.ReadProblem = '' }
}

function Stop-GuardPressure($St, $After) {
    $St.Pressure = $false
    $St.HighCount = 0
    $St.Flagged = @{}
    $f = @{}
    if ($null -ne $After) { $f['ram_after'] = $After }
    [void](Send-GuardCycleEvent 'pressure_off' $f)
}

function Invoke-GuardStopDep($Deps, $Fact, $Config, $Catalog = $null, [string]$Level = '') {
    # no level at the moment of the stop => not sure => not stopped (the caller already skips; this is the second line)
    if ($Level -eq '') { return 'protected' }
    try {
        $b = Get-GuardDepBlock $Deps 'Stop'
        $may = { Test-GuardMayAct $script:GuardCycleDeps }
        if ($null -ne $b) { $r = & $b $Fact } else { $r = Stop-Victim $Fact -Config $Config -MayAct $may -Catalog $Catalog -Level $Level -RequireLevel $true }
        if ($r -is [string]) { return $r }
        'unexpected_result'
    }
    catch { 'exception' }
}

function Invoke-GuardSleepDep($Deps, [int]$Ms) {
    $b = Get-GuardDepBlock $Deps 'Sleep'
    if ($null -ne $b) { & $b $Ms } else { Start-Sleep -Milliseconds $Ms }
}

# ---- the pressure part of a cycle ------------------------------------------------------------------------------------------
function Invoke-GuardPressure($St, $Config, $Deps, [datetime]$Now, $Ctx, [double]$Used) {
    $th = $Config.thresholds
    $low = [double]$th.low
    $waitMs = [int]([double]$th.kill_wait_seconds * 1000)
    $maxKills = [int][double]$th.max_kills_per_hour
    $coolMin = [double]$th.cooldown_minutes
    if ($St.Kills.Count -lt $maxKills) { $St.Flagged.Remove('hl') }   # the budget is back: a new limit hit is worth a new report

    # facts: a failure means no victims (and a degraded report)
    $facts = @()
    try {
        $b = Get-GuardDepBlock $Deps 'GetFacts'
        if ($null -ne $b) { $r = & $b } else { $r = Get-ProcessFacts }
        $facts = @($r | Where-Object { $null -ne $_ })
        $db = Get-GuardDepBlock $Deps 'GetDegraded'
        if ($null -ne $db) { $dr = & $db } else { $dr = $script:GuardDegraded }
        $Ctx.Facts = @(@($dr) | Where-Object { $_ -is [string] -and $_ -cmatch $script:GuardDegradedNamePattern })
    }
    catch { $Ctx.Facts = @('facts_unavailable'); return }

    $catalog = $null
    try {
        $script:GuardCycleCatalogSha = ''
        if ($Deps -is [hashtable] -and $Deps['Catalog'] -is [array]) { $catalog = $Deps['Catalog'] }
        else {
            $rc = Read-GuardCatalogChecked
            $catalog = @($rc.Entries)
            $script:GuardCycleCatalogSha = [string]$rc.Sha256   # what the marker is compared with before every kill
        }
    }
    catch { $Ctx.Cycle.Add('catalog_unavailable'); return }
    $victims = @()
    try { $victims = @(Select-Victims $facts $Config $catalog) } catch { $Ctx.Cycle.Add('cycle_error'); return }
    if ($victims.Count -eq 0) { return }

    # what may we do with them?
    $mode = [string]$Config.mode
    $canKill = $false
    $why = $mode
    if ($mode -ceq 'active') {
        $block = Get-GuardActBlock $Deps
        if ($block -ceq '') { $canKill = $true } else { $why = $block }
    }

    if (-not $canKill) {
        # observation only: report the first victim not reported yet (one per cycle), close nothing
        foreach ($v in $victims) {
            $key = 'wk|{0}|{1}' -f $v.Name, $v.Pid
            if ($St.Flagged.ContainsKey($key)) { continue }
            $lvl = Get-UselessLevel $v $Config $catalog
            Send-GuardFlaggedEvent $St $key 'would_kill' @{ name = $v.Name; pid = $v.Pid; path = $v.Path; level = $lvl; mb = $v.PrivateMB; reason = $why; ram_before = $Used }
            break
        }
        return
    }

    if (-not (Test-GuardEventLogWritable)) { $Ctx.Cycle.Add('events_unwritable'); return }

    $ramBefore = $Used
    foreach ($v in $victims) {
        $nameKey = ([string]$v.Name).ToLowerInvariant()
        if ($St.Cooldown.ContainsKey($nameKey) -and [long]$St.Cooldown[$nameKey] -gt $Now.Ticks) {
            Send-GuardFlaggedEvent $St ('cd|{0}|{1}' -f $nameKey, $v.Pid) 'skipped' @{ name = $v.Name; pid = $v.Pid; reason = 'cooldown' }
            continue
        }
        if ($St.Kills.Count -ge $maxKills) {
            Send-GuardFlaggedEvent $St 'hl' 'skipped' @{ name = $v.Name; pid = $v.Pid; reason = 'hourly_limit' }
            break
        }
        # re-evaluated before EVERY victim: a flag that appeared mid-cycle stops the cycle here
        $block = Get-GuardActBlock $Deps
        if ($block -cne '') {
            Send-GuardFlaggedEvent $St ('ma|' + $block) 'skipped' @{ reason = $block; outcome = 'stopped' }
            return
        }
        $lvl = $null
        try { $lvl = Get-UselessLevel $v $Config $catalog } catch { $lvl = $null }
        if ($null -eq $lvl -or [string]$lvl -eq '') {
            # the stale pass can no longer say why this process is useless: leave it alone
            Send-GuardFlaggedEvent $St ('sk|protected|{0}|{1}' -f $nameKey, $v.Pid) 'skipped' @{ name = $v.Name; pid = $v.Pid; reason = 'protected' }
            continue
        }
        $res = Invoke-GuardStopDep $Deps $v $Config $catalog ([string]$lvl)
        $t = $Now
        try { $t = Get-GuardNowValue $Deps } catch { $t = $Now }

        if ($res -ceq 'killed') {
            $St.Kills = [long[]](@($St.Kills) + [long]$t.Ticks)
            $St.Cooldown[$nameKey] = [long]$t.AddMinutes($coolMin).Ticks
            $after = $null
            $stop = -not (Save-GuardStateNow $St $Ctx)   # cannot record the kill => no further kill in this cycle
            try {
                if ($stop) { throw 'state not persisted' }
                Invoke-GuardSleepDep $Deps $waitMs
                $after = Read-GuardMemory $Deps
                if ($null -eq $after) { $Ctx.Cycle.Add('memory_unreadable'); $stop = $true }
            }
            catch { $after = $null; $stop = $true }
            $f = @{ name = $v.Name; pid = $v.Pid; path = $v.Path; level = $lvl; mb = $v.PrivateMB; ram_before = $ramBefore }
            if ($null -ne $after) { $f['ram_after'] = $after }
            if (-not (Send-GuardCycleEvent 'killed' $f)) {
                # a real kill without its audit line: say so (-Status) and kill nothing more
                if (-not $Ctx.Cycle.Contains('events_unwritable')) { $Ctx.Cycle.Add('events_unwritable') }
                return
            }
            if ($null -ne $after) {
                $ramBefore = $after
                if ($after -le $low) { Stop-GuardPressure $St $after; return }
            }
            if ($stop) { return }
        }
        elseif ($res -ceq 'not_allowed') {
            # the gate closed during the stop (flag, marker): nothing was killed, nothing more is tried this cycle
            Send-GuardFlaggedEvent $St 'ma|stop' 'skipped' @{ name = $v.Name; pid = $v.Pid; reason = 'not_allowed'; outcome = 'stopped' }
            return
        }
        elseif (@('identity_changed', 'gone', 'protected') -ccontains $res) {
            Send-GuardFlaggedEvent $St ('sk|{0}|{1}|{2}' -f $res, $nameKey, $v.Pid) 'skipped' @{ name = $v.Name; pid = $v.Pid; reason = $res }
        }
        else {
            # failed / exception / anything unexpected: the name rests for the cooldown, the cycle goes on
            $St.Cooldown[$nameKey] = [long]$t.AddMinutes($coolMin).Ticks
            $saved = Save-GuardStateNow $St $Ctx
            $wrote = Send-GuardCycleEvent 'kill_failed' @{ name = $v.Name; pid = $v.Pid; path = $v.Path; level = $lvl; mb = $v.PrivateMB; reason = $res; outcome = 'failed' }
            if (-not $wrote) { if (-not $Ctx.Cycle.Contains('events_unwritable')) { $Ctx.Cycle.Add('events_unwritable') }; return }
            if (-not $saved) { return }
        }
    }
}

function Invoke-GuardCycleCore($St, $Config, $Deps, [datetime]$Now, $Ctx) {
    if ($St.ReadProblem -ne '') { $Ctx.Cycle.Add('state_unreadable') }
    if (-not (Test-GuardCycleConfig $Config)) { $Ctx.Cycle.Add('config_invalid'); $St.HighCount = 0; return }
    $th = $Config.thresholds
    $high = [double]$th.high
    $low = [double]$th.low
    $consec = [int][double]$th.consecutive_readings

    $used = Read-GuardMemory $Deps
    if ($null -eq $used) { $Ctx.Cycle.Add('memory_unreadable'); $St.HighCount = 0; return }

    if ($St.Pressure) {
        if ($used -le $low) { Stop-GuardPressure $St $used; return }
    }
    else {
        if ($used -ge $high) { $St.HighCount = [int]$St.HighCount + 1 } else { $St.HighCount = 0 }
        if ($St.HighCount -lt $consec) { return }
        $St.Pressure = $true
        $St.HighCount = 0
        [void](Send-GuardCycleEvent 'pressure_on' @{ ram_before = $used })
    }
    Invoke-GuardPressure $St $Config $Deps $Now $Ctx $used
}

# Final list of degraded sources (cycle level + fact level), written to state.json, one event per transition.
function Complete-GuardCycle($St, [string]$StatePath, $Ctx, [datetime]$Now) {
    $old = @($St.Degraded)
    $names = New-Object 'System.Collections.Generic.List[string]'
    foreach ($n in $Ctx.Cycle) { if (-not $names.Contains($n)) { $names.Add($n) } }
    if ($null -ne $Ctx.Facts) { foreach ($n in $Ctx.Facts) { if (-not $names.Contains([string]$n)) { $names.Add([string]$n) } } }
    else { foreach ($n in $old) { if (($script:GuardCycleLevelDegraded -cnotcontains $n) -and -not $names.Contains($n)) { $names.Add($n) } } }
    $St.Degraded = [string[]]@($names.ToArray() | Sort-Object -CaseSensitive)
    $written = $false
    if (-not $Ctx.NoWrite -and $null -ne $StatePath) { $written = Write-GuardState $St $StatePath }
    if (-not $written -and -not $Ctx.NoWrite) {
        if (-not $names.Contains('state_unwritable')) { $names.Add('state_unwritable') }
        $St.Degraded = [string[]]@($names.ToArray() | Sort-Object -CaseSensitive)
    }
    foreach ($n in $St.Degraded) { if ($old -cnotcontains $n) { [void](Send-GuardCycleEvent 'degraded' @{ reason = $n; outcome = 'appeared' }) } }
    foreach ($n in $old) { if ($St.Degraded -cnotcontains $n) { [void](Send-GuardCycleEvent 'degraded' @{ reason = $n; outcome = 'cleared' }) } }
}

# One cycle. Returns the new state; NEVER throws and never closes anything it was not sure about.
function Invoke-Cycle {
    param($State = $null, $Config = $null, $Deps = $null)
    $ctx = @{ Cycle = (New-Object 'System.Collections.Generic.List[string]'); Facts = $null; NoWrite = $false; StatePath = $null }
    $script:GuardCycleDeps = $Deps
    $script:GuardCycleCatalogSha = ''
    $st = $null
    $now = $null
    $statePath = $null
    try {
        $now = Get-GuardNowValue $Deps
        try { $statePath = Join-Path (Get-RamGuardDataDir) 'state.json' } catch { $statePath = $null }
        $ctx.StatePath = $statePath
        if ($null -eq $State) {
            if ($null -eq $statePath) { $st = Get-GuardBlockedState $now 'data_dir_invalid'; $ctx.NoWrite = $true }
            else { $st = Read-GuardState $statePath $now }
        }
        elseif (Test-GuardStateObject $State) { $st = $State }
        else { $st = Get-GuardBlockedState $now 'state_invalid' }
        Initialize-GuardCycleState $st $now
        Invoke-GuardCycleCore $st $Config $Deps $now $ctx
    }
    catch {
        try {
            $ctx.Cycle.Add('cycle_error')
            if ($null -eq $st) {
                $fb = [datetime]::UtcNow
                if (Test-GuardStateObject $State) { $st = $State } else { $st = Get-GuardBlockedState $fb 'cycle_error'; $ctx.NoWrite = ($null -eq $now) }
            }
        }
        catch { }
    }
    try {
        if ($null -eq $now) { $now = [datetime]::UtcNow }
        if ($null -eq $st) { $st = Get-GuardBlockedState $now 'cycle_error'; $ctx.NoWrite = $true }
        Complete-GuardCycle $st $statePath $ctx $now
    }
    catch { }
    $script:GuardCycleDeps = $null
    $script:GuardCycleCatalogSha = ''
    $st
}
