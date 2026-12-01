<#
  RAM Guard - protections (spec section 5). Pure: it only looks at the fact object and the config it is given, it never
  calls the OS and never touches a process. Needs DenyList.ps1 (Test-DenyListed, ConvertTo-GuardProcessName).
  Dot-sourced by scripts/ram-guard.ps1 and the self-test. Windows PowerShell 5.1 compatible, ASCII-only source.

  Design rule: ALLOW-LIST. A fact is only judged "not protected" after EVERY field was checked to be present and of the
  expected type and range, and every protection was evaluated. Anything missing, null, unparsable or unexpected means
  Protected (fail closed). No protection depends on a default that the data could override.

  Fact = [pscustomobject]@{Name;Pid;Path;StartTime;SessionId;Owner;AgeMin;PrivateMB;CpuPct5m;CpuPct60s;
                           HasVisibleWindow;InForeground;RecentInput;HasAudio;IsService;Listening;ParentAlive;InGateTree}
  Optional facts (absent or $null = unknown): CmdLine (string, used ONLY to match kill_list cmdline_contains, never logged or
  printed), TranscriptIdleMin (minutes since the newest write of the Claude session transcript or of its subagent files;
  processes named claude only) and SessionBusy (bool, claude only: live non-conhost descendant, ancestor of the gate, or unknown;
  a session_idle entry matches only while SessionBusy is exactly $false, absent = busy).
  Test seams (never set by the product): $script:GuardCurrentUserOverride, $script:GuardExtraProtectedPids.
#>

$script:FactBoolFields = @('HasVisibleWindow', 'InForeground', 'RecentInput', 'HasAudio', 'IsService', 'Listening', 'ParentAlive', 'InGateTree')
$script:FactNumFields = @('AgeMin', 'PrivateMB', 'CpuPct5m', 'CpuPct60s')
$script:FactFieldNames = @('Name', 'Pid', 'Path', 'StartTime', 'SessionId', 'Owner') + $script:FactNumFields + $script:FactBoolFields
$script:FactMaxName = 255
$script:FactMaxPath = 32767
$script:FactMaxOwner = 512
$script:FactMaxCmdLine = 32767            # CreateProcess limit; a longer command line is dropped to $null by the row converter
$script:GuardCmdFragMin = 6               # kill_list cmdline_contains: literal, case-insensitive, 6..200 chars, no control chars
$script:GuardCmdFragMax = 200
$script:GuardCmdFragMinNoCond = 12        # a fragment shorter than this is only accepted together with a condition
$script:GuardSessionIdleMinAge = 10       # session_idle needs min_age_min >= 10
$script:GuardCurrentUserOverride = $null
$script:GuardExtraProtectedPids = @()
# Shells and console hosts of the user: protected whenever they have (or may have) a window.
$script:GuardShellNames = @('cmd', 'powershell', 'pwsh', 'bash', 'wsl', 'wslhost', 'conhost', 'sh', 'zsh', 'mintty', 'ssh', 'wt', 'powershell_ise', 'nu', 'fish')

# Letters, digits, marks and a few harmless punctuation characters. Wildcards, path separators and control/format
# characters (NUL, CR/LF, BOM, zero-width) are NOT in the list, so such a name is protected.
$script:GuardNamePattern = '^[\p{L}\p{N}\p{M} ._\-+()#@&''~!$%^=,{}]+$'

function Get-GuardProp($Obj, [string]$Name) {
    if ($null -eq $Obj) { return $null }
    $p = $Obj.PSObject.Properties[$Name]
    if ($null -eq $p) { return $null }
    return ,$p.Value   # the comma keeps an empty array from being unrolled to $null
}

function Test-GuardHasProp($Obj, [string]$Name) {
    ($null -ne $Obj) -and ($null -ne $Obj.PSObject.Properties[$Name])
}

function Test-GuardPlainObject($v) { ($null -ne $v) -and ($v.GetType().FullName -eq 'System.Management.Automation.PSCustomObject') }

function Test-GuardFactNumber($v) {
    if ($null -eq $v) { return $false }
    if (-not (($v -is [int]) -or ($v -is [long]) -or ($v -is [double]) -or ($v -is [decimal]) -or ($v -is [single]) -or ($v -is [int16]) -or ($v -is [uint32]) -or ($v -is [uint64]))) { return $false }
    if (($v -is [double]) -or ($v -is [single])) {
        if ([double]::IsNaN([double]$v) -or [double]::IsInfinity([double]$v)) { return $false }
    }
    $true
}

function Test-GuardFactInteger($v) { (Test-GuardFactNumber $v) -and ([double]$v -eq [math]::Floor([double]$v)) }

# Valid process name: string, 1..255 chars after canonicalization, allow-listed characters only.
function Test-GuardValidProcessName($Raw) {
    if ($Raw -isnot [string]) { return $false }
    if ($Raw.Length -eq 0 -or $Raw.Length -gt $script:FactMaxName) { return $false }
    # The pattern runs on the RAW text: .NET Trim() could strip a BOM or other format character and hide it.
    if ($Raw -notmatch $script:GuardNamePattern) { return $false }
    (ConvertTo-GuardProcessName $Raw).Length -gt 0
}

function Test-GuardNameEqual($A, $B) {
    if (($A -isnot [string]) -or ($B -isnot [string])) { return $false }
    $x = ConvertTo-GuardProcessName $A
    $y = ConvertTo-GuardProcessName $B
    ($x.Length -gt 0) -and [string]::Equals($x, $y, [StringComparison]::OrdinalIgnoreCase)
}

# Returns the normalized full path or $null when the path is not an absolute, clean, readable-looking path.
function Get-GuardCleanPath($Raw) {
    if ($Raw -isnot [string]) { return $null }
    if ($Raw.Length -eq 0 -or $Raw.Length -gt $script:FactMaxPath) { return $null }
    if ($Raw -match '[\x00-\x1f\x7f*?<>|"]') { return $null }
    if ($Raw -notmatch '^([A-Za-z]:[\\/]|\\\\[^\\/])') { return $null }
    foreach ($seg in ($Raw -split '[\\/]')) { if ($seg -eq '..') { return $null } }
    try { [IO.Path]::GetFullPath($Raw) } catch { $null }
}

# Same normalization the process name gets, applied to the file name of the image path.
function Get-GuardPathLeafName([string]$FullPath) {
    $leaf = [IO.Path]::GetFileName($FullPath)
    if ([string]::IsNullOrEmpty($leaf)) { return '' }
    ConvertTo-GuardProcessName $leaf
}

# '' when the fact is complete and well formed, otherwise a short reason code (first problem found).
function Get-GuardFactProblem($Fact) {
    if ($null -eq $Fact) { return 'fact_missing' }
    if (-not (Test-GuardPlainObject $Fact)) { return 'fact_malformed' }
    foreach ($f in $script:FactFieldNames) {
        if (-not (Test-GuardHasProp $Fact $f)) { return "fact_incomplete:$f" }
        if ($null -eq (Get-GuardProp $Fact $f)) { return "fact_incomplete:$f" }
    }
    if (-not (Test-GuardValidProcessName $Fact.Name)) { return 'fact_invalid:Name' }
    if (-not (Test-GuardFactInteger $Fact.Pid) -or [double]$Fact.Pid -lt 5 -or [double]$Fact.Pid -gt 4294967295) { return 'fact_invalid:Pid' }
    if (-not (Test-GuardFactInteger $Fact.SessionId) -or [double]$Fact.SessionId -lt 0) { return 'fact_invalid:SessionId' }
    if ($Fact.StartTime -isnot [datetime] -or $Fact.StartTime.Year -lt 1990) { return 'fact_invalid:StartTime' }
    if ($Fact.Owner -isnot [string] -or $Fact.Owner.Length -eq 0 -or $Fact.Owner.Length -gt $script:FactMaxOwner -or $Fact.Owner -match '[\x00-\x1f\x7f]') { return 'fact_invalid:Owner' }
    foreach ($f in $script:FactNumFields) {
        $v = Get-GuardProp $Fact $f
        if (-not (Test-GuardFactNumber $v) -or [double]$v -lt 0) { return "fact_invalid:$f" }
    }
    foreach ($f in $script:FactBoolFields) {
        if ((Get-GuardProp $Fact $f) -isnot [bool]) { return "fact_invalid:$f" }
    }
    # Optional facts (PROCGUARD1-s2): absent or $null means "unknown" and only ever blocks a narrow kill_list match; a value
    # that is present must still be well formed.
    if (Test-GuardHasProp $Fact 'CmdLine') {
        $cl = Get-GuardProp $Fact 'CmdLine'
        if ($null -ne $cl -and ($cl -isnot [string] -or $cl.Length -gt $script:FactMaxCmdLine)) { return 'fact_invalid:CmdLine' }
    }
    if (Test-GuardHasProp $Fact 'TranscriptIdleMin') {
        $ti = Get-GuardProp $Fact 'TranscriptIdleMin'
        if ($null -ne $ti -and (-not (Test-GuardFactNumber $ti) -or [double]$ti -lt 0)) { return 'fact_invalid:TranscriptIdleMin' }
    }
    if (Test-GuardHasProp $Fact 'SessionBusy') {
        $sb = Get-GuardProp $Fact 'SessionBusy'
        if ($null -ne $sb -and $sb -isnot [bool]) { return 'fact_invalid:SessionBusy' }
    }
    ''
}

function Get-GuardCurrentUser {
    $o = $script:GuardCurrentUserOverride
    if ($o -is [string] -and $o.Length -gt 0) { return $o }
    $d = $env:USERDOMAIN; $u = $env:USERNAME
    if ([string]::IsNullOrWhiteSpace($d) -or [string]::IsNullOrWhiteSpace($u)) { return '' }
    "$d\$u"
}

function Get-GuardSelfPids {
    $l = New-Object System.Collections.Generic.List[double]
    $l.Add([double]$PID)
    foreach ($p in @($script:GuardExtraProtectedPids)) { if (Test-GuardFactNumber $p) { $l.Add([double]$p) } }
    $l.ToArray()
}

# True when the owner's kill_list entry matches this fact COMPLETELY (name, path, min age, condition). Anything the entry
# says that cannot be understood means "no match". Used for level A and for the one allowed exception to Listening.
function Test-GuardKillEntryMatch($Entry, $Fact) {
    if (-not (Test-GuardPlainObject $Entry)) { return $false }
    if (-not (Test-GuardNameEqual (Get-GuardProp $Entry 'name') $Fact.Name)) { return $false }
    $p = Get-GuardProp $Entry 'path'
    if ($null -ne $p) {
        $want = Get-GuardCleanPath $p
        $have = Get-GuardCleanPath $Fact.Path
        if ($null -eq $want -or $null -eq $have) { return $false }
        if (-not [string]::Equals($want, $have, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    }
    $age = Get-GuardProp $Entry 'min_age_min'
    if ($null -ne $age) {
        if (-not (Test-GuardFactNumber $age) -or [double]$age -lt 0) { return $false }
        if ([double]$Fact.AgeMin -lt [double]$age) { return $false }
    }
    # cmdline_contains: literal, case-insensitive; an unreadable command line, or a fragment that is not understood, never matches.
    $frag = Get-GuardProp $Entry 'cmdline_contains'
    if ($null -ne $frag) {
        if (-not (Test-GuardCmdFragment $frag)) { return $false }
        $cmdLine = Get-GuardProp $Fact 'CmdLine'
        if ($cmdLine -isnot [string] -or $cmdLine.Length -eq 0) { return $false }
        if ($cmdLine.IndexOf($frag, [StringComparison]::OrdinalIgnoreCase) -lt 0) { return $false }
        # A fragment that is also part of the process's own image path ("claude", ".exe", "node") says nothing about WHICH
        # instance this is: it never matches. A short fragment needs a condition next to it.
        if ($Fact.Path -isnot [string] -or $Fact.Path.IndexOf($frag, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $false }
        if ($frag.Length -lt $script:GuardCmdFragMinNoCond -and $null -eq (Get-GuardProp $Entry 'condition')) { return $false }
    }
    $c = Get-GuardProp $Entry 'condition'
    if ($null -ne $c) {
        if ($c -isnot [string]) { return $false }
        if ($c -ceq 'orphan') { if ($Fact.ParentAlive -ne $false) { return $false } }
        elseif ($c -ceq 'no_window') { if ($Fact.HasVisibleWindow -ne $false) { return $false } }
        elseif ($c -ceq 'session_idle') {
            # The entry must carry its own min_age_min (>= 10): that is the minimum idle time of the transcript. Missing or
            # unreadable transcript (TranscriptIdleMin $null) means no match.
            if (-not (Test-GuardFactNumber $age) -or [double]$age -lt $script:GuardSessionIdleMinAge) { return $false }
            $idle = Get-GuardProp $Fact 'TranscriptIdleMin'
            if (-not (Test-GuardFactNumber $idle) -or [double]$idle -lt 0) { return $false }
            if ([double]$idle -lt [double]$age) { return $false }
            # An old transcript is not proof of an idle session (subagents, long tool calls, approvals): the process must also
            # be provably free of live children and not part of a running gate. Absent / unknown = busy.
            $busy = Get-GuardProp $Fact 'SessionBusy'
            if ($busy -isnot [bool] -or $busy -ne $false) { return $false }
        }
        else { return $false }
    }
    $true
}

# A cmdline_contains fragment: string, 6..200 chars, no control characters, not only whitespace.
function Test-GuardCmdFragment($Frag) {
    if ($Frag -isnot [string]) { return $false }
    if ($Frag.Length -lt $script:GuardCmdFragMin -or $Frag.Length -gt $script:GuardCmdFragMax) { return $false }
    if ($Frag -match '[\x00-\x1f\x7f-\x9f]') { return $false }
    if ($Frag.Trim().Length -eq 0) { return $false }
    $true
}

# True when a kill_list entry that carries cmdline_contains or condition session_idle matches this fact completely. Such a
# narrow entry is allowed to override a same-name protect entry (node, claude): it names WHICH instance may be closed.
function Test-GuardNarrowEntry($Entry) {
    ($null -ne (Get-GuardProp $Entry 'cmdline_contains')) -or ((Get-GuardProp $Entry 'condition') -ceq 'session_idle')
}

# A narrow entry lifts the Listening protection only with an explicit allow_listening = true (exact bool).
function Test-GuardAllowListening($Entry) {
    $v = Get-GuardProp $Entry 'allow_listening'
    ($v -is [bool]) -and ($v -eq $true)
}

function Test-GuardNarrowOverride($Kill, $Fact) {
    foreach ($e in $Kill) {
        if (-not (Test-GuardPlainObject $e)) { continue }
        if (-not (Test-GuardNarrowEntry $e)) { continue }
        if (Test-GuardKillEntryMatch $e $Fact) { return $true }
    }
    $false
}

function New-GuardProtection([bool]$Protected, [string]$Reason) { @{ Protected = $Protected; Reason = $Reason } }

# @{Protected;Reason}. Protected unless every check passes. Never throws.
function Test-Protected($Fact, $Config) {
    try {
        $problem = Get-GuardFactProblem $Fact
        if ($problem) { return (New-GuardProtection $true $problem) }
        if (-not (Test-GuardPlainObject $Config)) { return (New-GuardProtection $true 'config_invalid') }
        if (-not (Test-GuardHasProp $Config 'protect') -or -not (Test-GuardHasProp $Config 'kill_list')) { return (New-GuardProtection $true 'config_invalid') }
        $protect = Get-GuardProp $Config 'protect'
        $kill = Get-GuardProp $Config 'kill_list'
        if (($protect -isnot [array]) -or ($kill -isnot [array])) { return (New-GuardProtection $true 'config_invalid') }

        if (Test-DenyListed $Fact.Name) { return (New-GuardProtection $true 'deny_list') }
        $path = Get-GuardCleanPath $Fact.Path
        if ($null -eq $path) { return (New-GuardProtection $true 'path_unverifiable') }
        $leaf = Get-GuardPathLeafName $path
        if ($leaf.Length -eq 0) { return (New-GuardProtection $true 'path_unverifiable') }
        if (Test-DenyListed $leaf) { return (New-GuardProtection $true 'deny_list_path') }
        if (-not (Test-GuardNameEqual $leaf $Fact.Name)) { return (New-GuardProtection $true 'path_name_mismatch') }
        # 8.3 short names (EXPLOR~1) hide the real program from every name comparison: never trusted.
        if (($Fact.Name -match '~\d') -or ($leaf -match '~\d')) { return (New-GuardProtection $true 'short_name') }
        # The user's shells with an open window (spec section 5). Fixed in code: kill_list and catalog cannot lift it.
        # Anything but a verified "no visible window" counts as a window (fail closed).
        foreach ($sh in $script:GuardShellNames) {
            if ([string]::Equals((ConvertTo-GuardProcessName $Fact.Name), $sh, [StringComparison]::OrdinalIgnoreCase)) {
                if ($Fact.HasVisibleWindow -ne $false) { return (New-GuardProtection $true 'shell_with_window') }
            }
        }

        foreach ($pe in $protect) {
            if (-not (Test-GuardValidProcessName $pe)) { return (New-GuardProtection $true 'config_invalid') }
            if (Test-GuardNameEqual $pe $Fact.Name) {
                # A narrow kill_list entry (cmdline_contains / session_idle) that matches this very process lifts the name
                # protection; every other protection below (and the deny list above) still applies.
                if (Test-GuardNarrowOverride $kill $Fact) { continue }
                return (New-GuardProtection $true 'owner_protect_list')
            }
        }

        $self = Get-GuardSelfPids
        if ($self -contains [double]$Fact.Pid) { return (New-GuardProtection $true 'self') }
        if ([double]$Fact.SessionId -eq 0) { return (New-GuardProtection $true 'session_0') }
        $me = Get-GuardCurrentUser
        if ($me.Length -eq 0) { return (New-GuardProtection $true 'user_unknown') }
        if (-not [string]::Equals($Fact.Owner, $me, [StringComparison]::OrdinalIgnoreCase)) { return (New-GuardProtection $true 'other_user') }
        if ($Fact.IsService -ne $false) { return (New-GuardProtection $true 'service') }
        if ($Fact.InForeground -ne $false) { return (New-GuardProtection $true 'foreground') }
        if ($Fact.HasAudio -ne $false) { return (New-GuardProtection $true 'audio') }
        if ($Fact.RecentInput -ne $false) { return (New-GuardProtection $true 'recent_input') }
        if ($Fact.InGateTree -ne $false) { return (New-GuardProtection $true 'gate_tree') }
        if ($Fact.Listening -ne $false) {
            # The only way past a listening port is an explicit, complete kill_list entry from the owner (spec section 5).
            # A narrow entry (cmdline_contains / session_idle) names an instance, not a listener: it only counts here when it
            # also says allow_listening = true.
            $explicit = $false
            foreach ($e in $kill) {
                if (-not (Test-GuardKillEntryMatch $e $Fact)) { continue }
                if ((Test-GuardPlainObject $e) -and (Test-GuardNarrowEntry $e) -and -not (Test-GuardAllowListening $e)) { continue }
                $explicit = $true; break
            }
            if (-not $explicit) { return (New-GuardProtection $true 'listening') }
        }
        New-GuardProtection $false ''
    }
    catch {
        New-GuardProtection $true 'protection_error'
    }
}
