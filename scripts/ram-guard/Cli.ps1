<#
  RAM Guard - command line operations (spec sections 5, 6, 7, 11). Dot-sourced by scripts/ram-guard.ps1 and the self-test.
  Needs DenyList.ps1, Events.ps1, Config.ps1, Protect.ps1, Classify.ps1, Facts.ps1, Cycle.ps1.
  Windows PowerShell 5.1 compatible, ASCII-only source.

  Files in the data dir (Get-RamGuardDataDir):
    ram-guard.json        owner configuration (mode observe | dryrun | active)
    armed.marker          written ONLY by -Arm, removed by -Disarm. It stores the SHA-256 of ram-guard.json and catalog.json (and
                          the mtime of ram-guard.json) at -Arm time. -Run passes Armed=$true to Invoke-Cycle only when mode is
                          'active' AND the marker is a small regular file whose hashes still match: a hand-edited "mode": "active"
                          never kills, and ANY later edit of the config or the catalog disarms until -Arm is run again.
    ram-guard.off         written by -Stop. The guard keeps running but only observes (the cycle itself enforces it).
    emergency-stop.flag   emergency stop of the host (spec section 6). The host emergency stop lives in memory and in the host
                          database and is reachable only over the authenticated loopback API; the guard uses no network, so it
                          honours this flag file instead (a file OR a directory with that name; an unreadable check counts as
                          set). While it exists the guard drops to observe. The host-side writer is a later slice (spec 10).
    run.lock              held open by -Run: a second instance on the same data dir exits 0 without cycling.

  Exit codes of every operation: 0 ok, 1 operation failed, 2 usage / unreadable or invalid configuration.
#>

$script:GuardCliSink = $null                      # tests: a List[string] that receives the lines instead of the console
$script:GuardMarkerName = 'armed.marker'
$script:GuardOffName = 'ram-guard.off'
$script:GuardEstopName = 'emergency-stop.flag'
$script:GuardRunLockName = 'run.lock'
$script:GuardTaskNamePattern = '^[A-Za-z0-9_.-]{1,64}$'
$script:GuardDefaultTaskName = 'RyzhukRamGuard'
$script:GuardStatusEvents = 10
$script:GuardStatusTailBytes = 131072
$script:GuardMarkerMaxBytes = 4096

function Write-GuardLine([string]$Text) {
    if ($null -ne $script:GuardCliSink) { $script:GuardCliSink.Add($Text) } else { [Console]::Out.WriteLine($Text) }
}
function Write-GuardErrLine([string]$Text) {
    if ($null -ne $script:GuardCliSink) { $script:GuardCliSink.Add('ERR: ' + $Text) } else { [Console]::Error.WriteLine($Text) }
}
function ConvertTo-GuardSafeText($Value, [int]$Max = 80) {
    $s = [string]$Value
    $s = $s -replace '[\x00-\x1f\x7f]', '?'
    if ($s.Length -gt $Max) { $s = $s.Substring(0, $Max) }
    $s
}

# ---- flags ------------------------------------------------------------------------------------------------------------------
function Get-GuardDataFile([string]$Name) { Join-Path (Get-RamGuardDataDir) $Name }

# SHA-256 (lowercase hex) of a small file, '' when it is missing, too big or unreadable.
function Get-GuardFileSha256([string]$Path) {
    try {
        if (-not [IO.File]::Exists($Path)) { return '' }
        if (([IO.FileInfo]$Path).Length -gt 1048576) { return '' }
        Get-GuardBytesSha256 ([IO.File]::ReadAllBytes($Path))
    }
    catch { '' }
}
function Get-GuardCatalogFile { Join-Path $script:GuardClassifyDir 'catalog.json' }
function Get-GuardFileMtimeTicks([string]$Path) {
    try { ([IO.FileInfo]$Path).LastWriteTimeUtc.Ticks } catch { -1 }
}

# The text -Arm stores in the marker: what was armed.
function Get-GuardMarkerText {
    $stamp = [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture)
    $cfg = Get-GuardDataFile 'ram-guard.json'
    $cat = Get-GuardCatalogFile
    'armed {0}{4}config_sha256 {1}{4}config_mtime {2}{4}catalog_sha256 {3}{4}' -f $stamp, (Get-GuardFileSha256 $cfg), (Get-GuardFileMtimeTicks $cfg), (Get-GuardFileSha256 $cat), "`n"
}

# A regular, small file written by -Arm whose stored hashes still equal the current ram-guard.json and catalog.json (and the
# config mtime). A directory, an empty / old-format / edited marker, a changed config or catalog, or an unreadable check never arms.
# -CatalogSha: the hash of the catalog bytes the running cycle actually PARSED (Read-GuardCatalogChecked); when given it is used
# instead of re-reading the file, so a catalog swapped and restored around the read cannot pass.
function Test-GuardMarker([string]$CatalogSha = '') {
    try {
        $p = Get-GuardDataFile $script:GuardMarkerName
        if (-not [IO.File]::Exists($p)) { return $false }
        $len = ([IO.FileInfo]$p).Length
        if (($len -le 0) -or ($len -gt $script:GuardMarkerMaxBytes)) { return $false }
        $text = (New-Object System.Text.UTF8Encoding($false, $true)).GetString([IO.File]::ReadAllBytes($p))
        if ($text.IndexOf([char]0) -ge 0) { return $false }
        $m1 = [regex]::Match($text, '(?m)^config_sha256 ([0-9a-f]{64})\r?$')
        $m2 = [regex]::Match($text, '(?m)^config_mtime (-?[0-9]{1,19})\r?$')
        $m3 = [regex]::Match($text, '(?m)^catalog_sha256 ([0-9a-f]{64})\r?$')
        if (-not ($m1.Success -and $m2.Success -and $m3.Success)) { return $false }
        $cfg = Get-GuardDataFile 'ram-guard.json'
        $h1 = Get-GuardFileSha256 $cfg
        $h3 = $CatalogSha
        if ($h3 -eq '') { $h3 = Get-GuardFileSha256 (Get-GuardCatalogFile) }
        if ($h1 -cne $m1.Groups[1].Value -or $h3 -cne $m3.Groups[1].Value) { return $false }
        [string](Get-GuardFileMtimeTicks $cfg) -ceq $m2.Groups[1].Value
    }
    catch { $false }
}

# The Test-GuardMayAct dep of -Run, evaluated before every victim and right before every forced kill: no ram-guard.off, no
# emergency-stop.flag, and a marker that is still valid for the current config and catalog. Anything doubtful is no.
function Test-GuardCliMayAct {
    try {
        if (Test-GuardFlag $script:GuardOffName) { return $false }
        if (Test-GuardEmergencyStop) { return $false }
        # the catalog hash is the one of the bytes this cycle parsed ('' = the cycle used an injected catalog: test seam only)
        [bool](Test-GuardMarker -CatalogSha ([string]$script:GuardCycleCatalogSha))
    }
    catch { $false }
}

# $true when the flag exists (file OR directory) and also when the check itself fails: fail closed.
function Test-GuardFlag([string]$Name) {
    try {
        $p = Get-GuardDataFile $Name
        [IO.File]::Exists($p) -or [IO.Directory]::Exists($p)
    }
    catch { $true }
}
function Test-GuardEmergencyStop { Test-GuardFlag $script:GuardEstopName }

function Copy-GuardConfigWithMode($Config, [string]$Mode) {
    $h = [ordered]@{}
    foreach ($p in $Config.PSObject.Properties) { $h[$p.Name] = $p.Value }
    $h['mode'] = $Mode
    [pscustomobject]$h
}

# What -Run may do this cycle. Armed is an exact [bool]: $true only for mode 'active' + marker + no emergency stop.
# Notes are the reasons the configured mode was downgraded (reported once per change).
function Get-GuardRunPlan($Config) {
    $notes = New-Object 'System.Collections.Generic.List[string]'
    if ($null -eq $Config) { return @{ Config = $null; Armed = $false; Notes = @() } }
    $mode = [string]$Config.mode
    $eff = $Config
    $armed = $false
    if (Test-GuardEmergencyStop) {
        if ($mode -cne 'observe') { $eff = Copy-GuardConfigWithMode $Config 'observe'; $notes.Add('emergency_stop') }
    }
    elseif ($mode -ceq 'active') {
        if (Test-GuardMarker) { $armed = $true }
        else { $eff = Copy-GuardConfigWithMode $Config 'dryrun'; $notes.Add('not_armed') }
    }
    @{ Config = $eff; Armed = [bool]$armed; Notes = $notes.ToArray() }
}

# ---- config rewrite (mode only) -----------------------------------------------------------------------------------------
# Keeps everything the owner wrote; writes a temp file, validates it with the real reader, then replaces the config.
function Set-GuardConfigMode([string]$Mode) {
    if ($script:ConfigModes -cnotcontains $Mode) { throw "mode non valido: $Mode" }
    $dir = Get-RamGuardDataDir
    [void][IO.Directory]::CreateDirectory($dir)
    $cfgPath = Join-Path $dir 'ram-guard.json'
    if ([IO.Directory]::Exists($cfgPath)) { throw 'ram-guard.json e una cartella.' }
    if ([IO.File]::Exists($cfgPath)) {
        $obj = Read-GuardConfigJson $cfgPath
        if ($null -ne $obj.PSObject.Properties['mode']) { $obj.mode = $Mode } else { Add-Member -InputObject $obj -NotePropertyName 'mode' -NotePropertyValue $Mode }
    }
    else { $obj = [pscustomobject][ordered]@{ mode = $Mode } }
    $json = ConvertTo-Json -InputObject $obj -Depth 8
    $tmp = $cfgPath + '.' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.tmp'
    try {
        [IO.File]::WriteAllBytes($tmp, (New-Object System.Text.UTF8Encoding($false)).GetBytes($json + "`n"))
        [void](Read-RamGuardConfig $tmp -NoAudit)
        if ([IO.File]::Exists($cfgPath)) { [IO.File]::Replace($tmp, $cfgPath, [NullString]::Value) } else { [IO.File]::Move($tmp, $cfgPath) }
        $tmp = $null
    }
    finally { if ($null -ne $tmp) { try { [IO.File]::Delete($tmp) } catch { } } }
}

function Write-GuardMarkerFile {
    $p = Get-GuardDataFile $script:GuardMarkerName
    if ([IO.Directory]::Exists($p)) { [IO.Directory]::Delete($p, $true) }
    $tmp = $p + '.' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.tmp'
    try {
        [IO.File]::WriteAllBytes($tmp, (New-Object System.Text.UTF8Encoding($false)).GetBytes((Get-GuardMarkerText)))
        if ([IO.File]::Exists($p)) { [IO.File]::Replace($tmp, $p, [NullString]::Value) } else { [IO.File]::Move($tmp, $p) }
        $tmp = $null
    }
    finally { if ($null -ne $tmp) { try { [IO.File]::Delete($tmp) } catch { } } }
}

function Remove-GuardMarkerFile {
    $p = Get-GuardDataFile $script:GuardMarkerName
    if ([IO.Directory]::Exists($p)) { [IO.Directory]::Delete($p, $true) }
    elseif ([IO.File]::Exists($p)) { [IO.File]::Delete($p) }
}

function Send-GuardCliEvent([string]$Type, [hashtable]$Fields) {
    try { Write-GuardEvent $Type $Fields; $true } catch { $false }
}

# ---- -Arm / -Disarm / -Stop -------------------------------------------------------------------------------------------------
function Invoke-RamGuardArm([bool]$Apply = $true) {
    try { [void](Read-RamGuardConfig -NoAudit) }
    catch { Write-GuardErrLine ('RAM Guard: configurazione non valida, non armo: ' + $_.Exception.Message); return 2 }
    if (-not (Test-GuardEventLogWritable)) { Write-GuardErrLine 'RAM Guard: il registro eventi non e scrivibile: non armo (nessuna azione senza traccia).'; return 1 }
    if (-not $Apply) { Write-GuardLine 'RAM Guard: WhatIf, nessuna modifica (-Arm scriverebbe mode=active, il marker e l''evento armed).'; return 0 }
    try {
        Set-GuardConfigMode 'active'
        Write-GuardMarkerFile
        Write-GuardEvent 'armed' @{ reason = 'cli'; outcome = 'armed' }
    }
    catch {
        $msg = $_.Exception.Message
        try { Remove-GuardMarkerFile } catch { }
        try { Set-GuardConfigMode 'observe' } catch { }
        Write-GuardErrLine ('RAM Guard: armo fallito (annullato, modalita observe): ' + $msg)
        return 1
    }
    Write-GuardLine 'RAM Guard: ARMATO. mode=active, marker scritto, evento armed registrato.'
    Write-GuardLine '  Il bot in esecuzione lo applica al ciclo successivo. Per tornare indietro: ram-guard.ps1 -Disarm (o -Stop per fermare le azioni).'
    0
}

function Invoke-RamGuardDisarm([bool]$Apply = $true) {
    if (-not $Apply) { Write-GuardLine 'RAM Guard: WhatIf, nessuna modifica (-Disarm toglierebbe il marker e metterebbe mode=observe).'; return 0 }
    try { Remove-GuardMarkerFile }
    catch { Write-GuardErrLine ('RAM Guard: impossibile togliere il marker, il bot potrebbe restare armato: ' + $_.Exception.Message); return 1 }
    $rc = 0
    try { Set-GuardConfigMode 'observe' }
    catch {
        Write-GuardErrLine ('RAM Guard: marker tolto (il bot non puo piu chiudere nulla) ma la configurazione non e stata aggiornata: ' + $_.Exception.Message)
        $rc = 2
    }
    [void](Send-GuardCliEvent 'skipped' @{ reason = 'disarmed'; outcome = 'observe' })
    if ($rc -eq 0) { Write-GuardLine 'RAM Guard: DISARMATO. Marker tolto, mode=observe.' }
    $rc
}

function Invoke-RamGuardStop([bool]$Apply = $true) {
    if (-not $Apply) { Write-GuardLine 'RAM Guard: WhatIf, nessuna modifica (-Stop creerebbe ram-guard.off).'; return 0 }
    try {
        $dir = Get-RamGuardDataDir
        [void][IO.Directory]::CreateDirectory($dir)
        $p = Join-Path $dir $script:GuardOffName
        if ([IO.File]::Exists($p) -or [IO.Directory]::Exists($p)) { Write-GuardLine 'RAM Guard: ram-guard.off gia presente: il bot osserva soltanto.'; return 0 }
        $stamp = [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture)
        [IO.File]::WriteAllBytes($p, (New-Object System.Text.UTF8Encoding($false)).GetBytes('stop ' + $stamp + "`n"))
    }
    catch { Write-GuardErrLine ('RAM Guard: impossibile creare ram-guard.off: ' + $_.Exception.Message); return 1 }
    [void](Send-GuardCliEvent 'skipped' @{ reason = 'stop_requested'; outcome = 'off' })
    Write-GuardLine 'RAM Guard: FERMATO. ram-guard.off creato: il bot continua a osservare ma non chiude nulla. Per riprendere cancella il file.'
    0
}

# ---- -Status ----------------------------------------------------------------------------------------------------------------
function Get-GuardRecentEventLines([int]$Count) {
    $out = New-Object 'System.Collections.Generic.List[string]'
    $f = Get-GuardDataFile 'events.jsonl'
    if (-not [IO.File]::Exists($f)) { return @() }
    $fs = [IO.File]::Open($f, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $len = $fs.Length
        $start = [math]::Max(0, $len - $script:GuardStatusTailBytes)
        [void]$fs.Seek($start, [IO.SeekOrigin]::Begin)
        $buf = New-Object byte[] ([int]($len - $start))
        $n = 0
        while ($n -lt $buf.Length) { $r = $fs.Read($buf, $n, $buf.Length - $n); if ($r -le 0) { break }; $n += $r }
        $text = [Text.Encoding]::UTF8.GetString($buf, 0, $n)
    }
    finally { $fs.Dispose() }
    $lines = @($text -split "`n")
    if ($start -gt 0 -and $lines.Count -gt 0) { $lines = @($lines | Select-Object -Skip 1) }
    $lines = @($lines | Where-Object { $_.Trim().Length -gt 0 })
    foreach ($ln in @($lines | Select-Object -Last $Count)) {
        try { $o = $ln | ConvertFrom-Json } catch { $out.Add('(riga illeggibile)'); continue }
        $parts = New-Object 'System.Collections.Generic.List[string]'
        foreach ($k in 'ts', 'type') { $v = $o.PSObject.Properties[$k]; if ($null -ne $v) { $parts.Add((ConvertTo-GuardSafeText $v.Value 40)) } }
        foreach ($k in 'name', 'pid', 'level', 'mb', 'reason', 'outcome', 'ram_before', 'ram_after') {
            $v = $o.PSObject.Properties[$k]
            if ($null -ne $v -and $null -ne $v.Value) { $parts.Add(('{0}={1}' -f $k, (ConvertTo-GuardSafeText $v.Value 60))) }
        }
        $out.Add($parts -join ' ')
    }
    $out.ToArray()
}

function Invoke-RamGuardStatus {
    try { $dir = Get-RamGuardDataDir } catch { Write-GuardErrLine ('RAM Guard: cartella dati non valida: ' + $_.Exception.Message); return 2 }
    $cfg = $null
    $cfgErr = $null
    try { $cfg = Read-RamGuardConfig -NoAudit } catch { $cfgErr = $_.Exception.Message }
    $armed = Test-GuardMarker
    $off = Test-GuardFlag $script:GuardOffName
    $estop = Test-GuardEmergencyStop
    Write-GuardLine 'RAM Guard - stato'
    Write-GuardLine ('Cartella dati: ' + $dir)
    if ($null -ne $cfgErr) {
        Write-GuardLine 'Modalita (config): NON VALIDA'
        Write-GuardErrLine ('RAM Guard: ' + $cfgErr)
    }
    else {
        $plan = Get-GuardRunPlan $cfg
        Write-GuardLine ('Modalita (config): ' + $cfg.mode)
        Write-GuardLine ('Modalita (effettiva): ' + $plan.Config.mode + $(if ($plan.Notes.Count -gt 0) { ' (' + ($plan.Notes -join ', ') + ')' } else { '' }))
    }
    Write-GuardLine ('Armato: ' + $(if ($armed) { 'si' } else { 'no' }))
    Write-GuardLine ('Arresto (ram-guard.off): ' + $(if ($off) { 'attivo' } else { 'no' }))
    Write-GuardLine ('Arresto di emergenza (emergency-stop.flag): ' + $(if ($estop) { 'attivo' } else { 'no' }))
    $deg = New-Object 'System.Collections.Generic.List[string]'
    try {
        $s = Read-GuardState (Join-Path $dir 'state.json') ([DateTime]::UtcNow)
        foreach ($n in @($s.Degraded)) { $deg.Add((ConvertTo-GuardSafeText $n 40)) }
        if ($s.ReadProblem -ne '') { $deg.Add('state.json:' + (ConvertTo-GuardSafeText $s.ReadProblem 40)) }
    }
    catch { $deg.Add('state.json:illeggibile') }
    Write-GuardLine ('Fonti degradate: ' + $(if ($deg.Count -eq 0) { 'nessuna' } else { $deg -join ', ' }))
    $evs = @()
    try { $evs = @(Get-GuardRecentEventLines $script:GuardStatusEvents) } catch { Write-GuardLine ('Ultimi eventi: illeggibili (' + (ConvertTo-GuardSafeText $_.Exception.Message 60) + ')') }
    if ($evs.Count -eq 0) { Write-GuardLine 'Ultimi eventi: nessuno' }
    else {
        Write-GuardLine ('Ultimi eventi (' + $evs.Count + '):')
        foreach ($e in $evs) { Write-GuardLine ('  ' + $e) }
    }
    if ($null -ne $cfgErr) { return 2 }
    0
}

# ---- -Run -------------------------------------------------------------------------------------------------------------------
function Get-GuardConfigSignature {
    try {
        $fi = New-Object IO.FileInfo (Get-GuardDataFile 'ram-guard.json')
        if (-not $fi.Exists) { return 'missing' }
        '{0}|{1}' -f $fi.Length, $fi.LastWriteTimeUtc.Ticks
    }
    catch { 'error' }
}

# One config load attempt: @{ Ok; Config; Error }. Never throws.
function Read-GuardConfigSafe {
    try { @{ Ok = $true; Config = (Read-RamGuardConfig); Error = '' } }
    catch { @{ Ok = $false; Config = $null; Error = $_.Exception.Message } }
}

# The main loop. -MaxCycles 0 = forever. -IntervalSeconds -1 = thresholds.cycle_seconds from the config. DepsOverride: test seams
# for Invoke-Cycle (Armed is always decided here, never taken from the caller). Returns the exit code.
function Invoke-RamGuardRun {
    param([int]$MaxCycles = 0, [int]$IntervalSeconds = -1, $DepsOverride = $null)
    $lock = $null
    try {
        $dir = Get-RamGuardDataDir
        [void][IO.Directory]::CreateDirectory($dir)
        try { $lock = [IO.File]::Open((Join-Path $dir $script:GuardRunLockName), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
        catch [System.UnauthorizedAccessException] { Write-GuardErrLine ('RAM Guard: file di blocco non accessibile: ' + $_.Exception.Message); return 2 }
        catch [System.IO.IOException] { Write-GuardLine 'RAM Guard: gia in esecuzione su questa cartella dati: esco.'; return 0 }
    }
    catch { Write-GuardErrLine ('RAM Guard: cartella dati non utilizzabile: ' + $_.Exception.Message); return 2 }
    try {
        $sig = Get-GuardConfigSignature
        $load = Read-GuardConfigSafe
        if (-not $load.Ok) { Write-GuardErrLine ('RAM Guard: configurazione non valida, il bot non parte: ' + $load.Error); return 2 }
        $plan0 = Get-GuardRunPlan $load.Config
        Write-GuardLine ('RAM Guard avviato (modalita: {0}, armato: {1}, dati: {2})' -f $plan0.Config.mode, $(if ($plan0.Armed) { 'si' } else { 'no' }), $dir)
        $st = $null
        $i = 0
        $lastNotes = ''
        while ($true) {
            $i++
            $nsig = Get-GuardConfigSignature
            if ($nsig -cne $sig) {
                $sig = $nsig
                $load = Read-GuardConfigSafe
                if (-not $load.Ok) { Write-GuardErrLine ('RAM Guard: configurazione non valida, nessuna azione finche non e corretta: ' + $load.Error) }
            }
            $plan = Get-GuardRunPlan $load.Config
            $noteKey = ($plan.Notes -join ',')
            if ($noteKey -cne $lastNotes) {
                foreach ($n in $plan.Notes) { [void](Send-GuardCliEvent 'skipped' @{ reason = $n; outcome = 'downgraded' }) }
                $lastNotes = $noteKey
            }
            $deps = @{}
            if ($DepsOverride -is [hashtable]) { foreach ($k in $DepsOverride.Keys) { $deps[$k] = $DepsOverride[$k] } }
            $deps['Armed'] = [bool]$plan.Armed
            $deps['MayAct'] = { Test-GuardCliMayAct }
            $st = Invoke-Cycle -State $st -Config $plan.Config -Deps $deps
            if ($MaxCycles -gt 0 -and $i -ge $MaxCycles) { break }
            $sec = $IntervalSeconds
            if ($sec -lt 0) {
                $sec = 10
                if ($null -ne $load.Config) { try { $sec = [int][double]$load.Config.thresholds.cycle_seconds } catch { $sec = 10 } }
            }
            if ($sec -gt 0) {
                if ($DepsOverride -is [hashtable] -and $DepsOverride['Sleep'] -is [scriptblock]) { & $DepsOverride['Sleep'] ($sec * 1000) }
                else { Start-Sleep -Milliseconds ($sec * 1000) }
            }
        }
        0
    }
    finally { if ($null -ne $lock) { $lock.Dispose() } }
}

# ---- -Install / -Uninstall --------------------------------------------------------------------------------------------------
function Test-GuardTaskName([string]$Name) { (-not [string]::IsNullOrEmpty($Name)) -and ($Name -cmatch $script:GuardTaskNamePattern) }

function Get-GuardExistingTask([string]$TaskName) {
    try { Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue } catch { $null }
}

# Registers the task for the CURRENT user at logon: interactive logon, limited run level (no elevation, no highest privileges).
# A task must never point into a throwaway git worktree (it disappears when the worktree is removed, and it would run
# unreviewed code at every logon). -AllowWorktree is the explicit owner override (tests).
function Test-GuardWorktreePath([string]$Path) {
    try { $full = [IO.Path]::GetFullPath($Path) } catch { return $true }
    $full -match '(?i)[\\/]\.claude[\\/]worktrees([\\/]|$)'
}

function Invoke-RamGuardInstall([string]$TaskName, [string]$ScriptPath, [bool]$Apply = $true, [bool]$AllowWorktree = $false) {
    if (-not (Test-GuardTaskName $TaskName)) { Write-GuardErrLine 'RAM Guard: nome attivita non valido (solo lettere, cifre, _ . -, massimo 64).'; return 2 }
    if ([string]::IsNullOrWhiteSpace($ScriptPath) -or $ScriptPath -match '[\x00-\x1f"]' -or -not [IO.File]::Exists($ScriptPath)) {
        Write-GuardErrLine 'RAM Guard: percorso dello script non valido.'; return 2
    }
    if ((-not $AllowWorktree) -and (Test-GuardWorktreePath $ScriptPath)) {
        Write-GuardErrLine 'RAM Guard: lo script sta in una cartella .claude\worktrees (copia di lavoro temporanea): non installo. Usa lo script del checkout principale, oppure -AllowWorktree se e davvero voluto.'
        return 2
    }
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if (-not [IO.File]::Exists($psExe)) { $psExe = 'powershell.exe' }
    $argLine = '-NoProfile -WindowStyle Hidden -File "{0}" -Run' -f $ScriptPath
    if (-not $Apply) {
        Write-GuardLine ("RAM Guard: WhatIf, nessuna modifica. Registrerei l'attivita '{0}' all'accesso di {1} (senza privilegi elevati): {2} {3}" -f $TaskName, $user, $psExe, $argLine)
        return 0
    }
    try {
        $cfgPath = Get-GuardDataFile 'ram-guard.json'
        if (-not [IO.File]::Exists($cfgPath) -and -not [IO.Directory]::Exists($cfgPath)) { Set-GuardConfigMode 'dryrun' }
        $existed = $null -ne (Get-GuardExistingTask $TaskName)
        $action = New-ScheduledTaskAction -Execute $psExe -Argument $argLine
        $trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
        $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval ([TimeSpan]::FromMinutes(1))
        [void](Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'RAM Guard (Ryzhuk Assistant): chiude i processi inutili sotto pressione di memoria. Parte all''accesso, modalita iniziale dryrun.' -Force)
    }
    catch { Write-GuardErrLine ("RAM Guard: registrazione dell'attivita fallita: " + $_.Exception.Message); return 1 }
    Write-GuardLine ("RAM Guard: attivita '{0}' {1} (all'accesso di {2}, senza privilegi elevati). Modalita iniziale: dryrun." -f $TaskName, $(if ($existed) { 'aggiornata' } else { 'registrata' }), $user)
    0
}

function Invoke-RamGuardUninstall([string]$TaskName, [bool]$Apply = $true) {
    if (-not (Test-GuardTaskName $TaskName)) { Write-GuardErrLine 'RAM Guard: nome attivita non valido (solo lettere, cifre, _ . -, massimo 64).'; return 2 }
    $t = Get-GuardExistingTask $TaskName
    if ($null -eq $t) { Write-GuardLine ("RAM Guard: l'attivita '{0}' non e installata." -f $TaskName); return 0 }
    if (-not $Apply) { Write-GuardLine ("RAM Guard: WhatIf, nessuna modifica. Rimuoverei l'attivita '{0}'." -f $TaskName); return 0 }
    try { Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false }
    catch { Write-GuardErrLine ("RAM Guard: rimozione dell'attivita fallita: " + $_.Exception.Message); return 1 }
    Write-GuardLine ("RAM Guard: attivita '{0}' rimossa. Un bot gia avviato resta attivo fino alla chiusura (usa -Stop per fermare le azioni)." -f $TaskName)
    0
}
