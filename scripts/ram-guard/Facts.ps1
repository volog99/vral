<#
  RAM Guard - system facts (spec section 2, units Get-MemoryState and Get-ProcessFacts). The only file that talks to the OS:
  CIM (Win32_Process, Win32_Service, Win32_PerfRawData), NetTCPIP, user32 (windows, foreground, last input) and WASAPI
  (audio sessions). It never changes a process. Needs DenyList.ps1 and Protect.ps1 (fact validation helpers and the
  $script:GuardExtraProtectedPids seam). Dot-sourced by scripts/ram-guard.ps1 and the self-test. Windows PowerShell 5.1
  compatible, ASCII-only source.

  Design:
    Get-GuardSnapshot   collects raw data (OS calls, can be slow, never throws: returns $null when the process list is unreadable)
    Build-GuardFacts    pure: snapshot -> fact objects (Protect.ps1 structure). All hostile / unknown cases are tested through it.
    Get-ProcessFacts    snapshot + build + self protection. Returns @() on any failure (no facts = no action).

  Fail closed: a value that cannot be established is reported in the PROTECTING direction. Unknown audio / window /
  foreground / service / listening / input / gate state => $true; unreadable image path => Path $null; unreadable owner =>
  '' (an invalid fact, so protected); unknown CPU history => 100 %. The one deliberate exception is ParentAlive: it unlocks
  the "orphan" levels, so an unknown parent is reported as ALIVE (never as a false orphan).

  Ownership of a process is read with the real CIM method Win32_Process.GetOwner (~120 ms per call), so it is looked up only
  for processes that could ever be a victim (session != 0, readable image, not deny listed) and cached per pid + start time.

  Fact meaning notes:
    PrivateMB   private working set (Win32_PerfRawData_PerfProc_Process.WorkingSetPrivate), 0 when unknown.
    HasAudio    an ACTIVE WASAPI session (render or capture) of the process or of any of its descendants (helper processes).
    InForeground the process of the foreground window and its ancestors.
    RecentInput system-wide last input younger than 5 min AND the process has a visible window (spec section 5).
    Listening   a TCP listening socket of the process or of any of its descendants (ancestors of a listener are protected like
                audio; UDP is ignored on purpose: nearly every desktop app has UDP sockets).
    SharedDeadParent  true unless the process is an orphan (dead parent) AND no other live process names the same parent pid.
                (an orphan conhost can still serve the console of its siblings; fail closed: unknown => true).
    InGateTree  descendant (or holder) of the pid named in ryzhuk-verify-lock.txt, or descendant of a dotnet / MSBuild /
                vstest.console / testhost process.
    TranscriptIdleMin  (claude only) minutes since the NEWEST write among <uuid>.jsonl and every file below the sibling directory
                <uuid>\ (subagent transcripts); $null (unknown) on any doubt.
    SessionBusy (claude only) true when the claude process has a live descendant other than conhost, or is an ancestor of the
                verify-lock holder, or the gate tree is unknown. Liveness is never inferred from a single file mtime.
#>

$script:GuardCpuSamples = @{}
$script:GuardOwnerCache = @{}
$script:GuardNativeReady = $null
# Sources that fell back to the protecting value during the last FULL facts read (names like audio_unavailable). Fail closed
# stays unchanged; this list only makes the degraded mode observable (Invoke-Cycle reports each transition).
$script:GuardDegraded = @()
$script:GuardCpuKeepSec = 660
$script:GuardCpuMaxSamples = 100
$script:GuardRecentInputSec = 300
$script:GuardLockMaxBytes = 4096
$script:GuardLockReuseSlackSec = 2
$script:GuardOwnerCacheMax = 5000
$script:GuardMaxChainDepth = 64
$script:GuardIdleMaxFiles = 5000            # files below <uuid>\ read for the transcript idle time; more = unknown
$script:GuardBuildRootNames = @('dotnet', 'MSBuild', 'vstest.console', 'testhost')

$script:GuardNativeSource = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class RyzhukGuardNative
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("kernel32.dll")] private static extern uint GetTickCount();
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    // {used %, free MB, total MB} or null.
    public static double[] MemoryStatus()
    {
        MEMORYSTATUSEX m = new MEMORYSTATUSEX();
        m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return null;
        double total = (double)m.ullTotalPhys;
        double avail = (double)m.ullAvailPhys;
        return new double[] { (total - avail) * 100.0 / total, avail / 1048576.0, total / 1048576.0 };
    }

    // Pids that own a visible top-level window of the current desktop, or null when the enumeration failed.
    public static int[] VisibleWindowPids()
    {
        List<int> l = new List<int>();
        EnumWindowsProc cb = delegate(IntPtr h, IntPtr p)
        {
            if (IsWindowVisible(h))
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid != 0) l.Add((int)pid);
            }
            return true;
        };
        bool ok = EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        if (!ok) return null;
        return l.ToArray();
    }

    // pid of the foreground window, 0 when there is none, -1 when it cannot be established.
    public static int ForegroundPid()
    {
        IntPtr h = GetForegroundWindow();
        if (h == IntPtr.Zero) return 0;
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        if (pid == 0) return -1;
        return (int)pid;
    }

    // Seconds since the last user input of the session, -1 on failure.
    public static double IdleSeconds()
    {
        LASTINPUTINFO li = new LASTINPUTINFO();
        li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
        if (!GetLastInputInfo(ref li)) return -1.0;
        uint now = GetTickCount();
        uint diff = unchecked(now - li.dwTime);
        return diff / 1000.0;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(uint access, out IntPtr properties);
        [PreserveSig] int GetId(out IntPtr id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr groupId, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr groupId, uint flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        [PreserveSig] int RegisterSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
        [PreserveSig] int RegisterDuckNotification(IntPtr sessionId, IntPtr notification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr notification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr value, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr value, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(int optOut);
    }

    private static void ReleaseAll(List<object> com)
    {
        for (int i = com.Count - 1; i >= 0; i--)
        {
            try { if (com[i] != null && Marshal.IsComObject(com[i])) Marshal.ReleaseComObject(com[i]); } catch (Exception) { }
        }
        com.Clear();
    }

    // Pids with an ACTIVE audio session (render and capture endpoints), or null when anything could not be established.
    // Every COM object acquired is tracked in com and released in the finally block, also on the early-return paths.
    public static int[] AudioActivePids()
    {
        List<int> res = new List<int>();
        List<object> com = new List<object>();
        try
        {
            object enumObj = new MMDeviceEnumeratorComObject();
            com.Add(enumObj);
            IMMDeviceEnumerator en = (IMMDeviceEnumerator)enumObj;
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(2, 1, out col) != 0 || col == null) return null;
            com.Add(col);
            uint n;
            if (col.GetCount(out n) != 0) return null;
            for (uint i = 0; i < n; i++)
            {
                IMMDevice dev;
                if (col.Item(i, out dev) != 0 || dev == null) return null;
                com.Add(dev);
                object mgrObj;
                Guid iid = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null) return null;
                com.Add(mgrObj);
                IAudioSessionManager2 mgr = (IAudioSessionManager2)mgrObj;
                IAudioSessionEnumerator se;
                if (mgr.GetSessionEnumerator(out se) != 0 || se == null) return null;
                com.Add(se);
                int cnt;
                if (se.GetCount(out cnt) != 0) return null;
                for (int j = 0; j < cnt; j++)
                {
                    IAudioSessionControl2 c;
                    if (se.GetSession(j, out c) != 0 || c == null) return null;
                    com.Add(c);
                    int st;
                    if (c.GetState(out st) != 0) return null;
                    if (st == 1)
                    {
                        uint pid;
                        int hr = c.GetProcessId(out pid);
                        if (hr != 0)
                        {
                            // AUDCLNT_S_NO_SINGLE_PROCESS: fine for the system sounds session, otherwise nobody can be named => unknown.
                            if (c.IsSystemSoundsSession() != 0) return null;
                        }
                        else if (pid != 0) res.Add((int)pid);
                    }
                }
            }
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            ReleaseAll(com);
        }
        return res.ToArray();
    }
}
'@

function Initialize-GuardNative {
    if ($null -ne $script:GuardNativeReady) { return [bool]$script:GuardNativeReady }
    try {
        if (-not ('RyzhukGuardNative' -as [type])) { Add-Type -TypeDefinition $script:GuardNativeSource -Language CSharp -ErrorAction Stop }
        $script:GuardNativeReady = $true
    }
    catch { $script:GuardNativeReady = $false }
    [bool]$script:GuardNativeReady
}

function Clear-GuardFactCaches {
    $script:GuardCpuSamples = @{}
    $script:GuardOwnerCache = @{}
}

# ---- memory ---------------------------------------------------------------------------------------------------------------
# @{UsedPct=[double];FreeMB=[double]}. Throws when the memory cannot be measured (the cycle then does nothing).
function Get-MemoryState {
    if (Initialize-GuardNative) {
        $m = $null
        try { $m = [RyzhukGuardNative]::MemoryStatus() } catch { $m = $null }
        if ($null -ne $m -and $m.Length -ge 2) { return @{ UsedPct = [double]$m[0]; FreeMB = [double]$m[1] } }
    }
    try {
        $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
        $total = [double]$os.TotalVisibleMemorySize
        $free = [double]$os.FreePhysicalMemory
        if ($total -gt 0 -and $free -ge 0 -and $free -le $total) { return @{ UsedPct = [double](($total - $free) * 100.0 / $total); FreeMB = [double]($free / 1024.0) } }
    }
    catch { }
    throw 'Get-MemoryState: memory state unreadable (GlobalMemoryStatusEx and CIM both failed).'
}

# ---- small pure helpers -----------------------------------------------------------------------------------------------------
function Get-GuardRowValue($Obj, [string]$Name) {
    if ($null -eq $Obj) { return $null }
    $p = $Obj.PSObject.Properties[$Name]
    if ($null -eq $p) { return $null }
    return ,$p.Value   # the comma keeps an empty array from being unrolled to $null (callers assign the result)
}

function ConvertTo-GuardFiniteDouble($v) {
    if ($null -eq $v) { return $null }
    if (-not (Test-GuardFactNumber $v)) { return $null }
    [double]$v
}

# $null when $v is not an array (value unknown); otherwise a HashSet[int] with the numeric members (junk is ignored).
function ConvertTo-GuardPidSet($v) {
    if ($v -isnot [array]) { return $null }
    $set = New-Object 'System.Collections.Generic.HashSet[int]'
    foreach ($x in $v) {
        $d = ConvertTo-GuardFiniteDouble $x
        if ($null -ne $d -and $d -ge 1 -and $d -le [int]::MaxValue -and $d -eq [math]::Floor($d)) { [void]$set.Add([int]$d) }
    }
    , $set
}

# $null = all processes; otherwise the set of valid pids asked for (possibly empty: nothing is selected).
function ConvertTo-GuardOnlySet($OnlyPid) {
    if ($null -eq $OnlyPid) { return $null }
    $set = New-Object 'System.Collections.Generic.HashSet[int]'
    foreach ($x in @($OnlyPid)) {
        $d = ConvertTo-GuardFiniteDouble $x
        if ($null -ne $d -and $d -ge 1 -and $d -le [int]::MaxValue -and $d -eq [math]::Floor($d)) { [void]$set.Add([int]$d) }
    }
    , $set
}

# One validated, normalised row. $null when the row cannot be used at all.
function ConvertTo-GuardRow($Raw) {
    if ($null -eq $Raw) { return $null }
    if ($Raw -is [string] -or $Raw -is [ValueType]) { return $null }
    if ($null -eq $Raw.PSObject.Properties['Pid']) { return $null }
    $pidD = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Raw 'Pid')
    if ($null -eq $pidD -or $pidD -lt 0 -or $pidD -gt [int]::MaxValue -or $pidD -ne [math]::Floor($pidD)) { return $null }
    $parent = $null
    $pd = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Raw 'ParentPid')
    if ($null -ne $pd -and $pd -eq [math]::Floor($pd)) { $parent = $pd }
    $created = Get-GuardRowValue $Raw 'Created'
    if ($created -isnot [datetime]) { $created = $null }
    $sess = 0
    $sd = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Raw 'SessionId')
    if ($null -ne $sd -and $sd -ge 0 -and $sd -le [int]::MaxValue -and $sd -eq [math]::Floor($sd)) { $sess = [int]$sd }
    $name = Get-GuardRowValue $Raw 'Name'
    if ($name -isnot [string]) { $name = '' }
    $path = Get-GuardRowValue $Raw 'Path'
    if ($path -isnot [string] -or $path.Length -eq 0) { $path = $null }
    $owner = Get-GuardRowValue $Raw 'Owner'
    if ($owner -isnot [string]) { $owner = '' }
    $mb = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Raw 'PrivateMB')
    if ($null -eq $mb -or $mb -lt 0) { $mb = 0.0 }
    $cpu = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Raw 'CpuSec')
    if ($null -ne $cpu -and $cpu -lt 0) { $cpu = $null }
    # Command line: only a non-empty string up to the CreateProcess limit; anything else is "unknown" ($null = never matches).
    $cmd = Get-GuardRowValue $Raw 'CmdLine'
    if ($cmd -isnot [string] -or $cmd.Length -eq 0 -or $cmd.Length -gt $script:FactMaxCmdLine) { $cmd = $null }
    [pscustomobject]@{
        Pid = [int]$pidD; ParentPid = $parent; Name = $name; Path = $path; Created = $created
        SessionId = $sess; Owner = $owner; PrivateMB = [double]$mb; CpuSec = $cpu; CmdLine = $cmd
    }
}

# Root that holds .claude\projects. Test seam $script:GuardProfileRootOverride (never set by the product); else USERPROFILE.
$script:GuardProfileRootOverride = $null
function Get-GuardProfileRoot {
    $o = $script:GuardProfileRootOverride
    if ($o -is [string] -and $o.Length -gt 0) { return $o }
    $u = $env:USERPROFILE
    if ([string]::IsNullOrWhiteSpace($u)) { return $null }
    $u
}

# The one session uuid named by "--session-id <uuid>" in a command line, or $null. Strict: exactly one occurrence of the flag,
# started at a token boundary, followed by a canonical 36-char uuid that ends at a token boundary (no '=' form, no suffix).
function Get-GuardSessionIdFromCmdLine($CmdLine) {
    if ($CmdLine -isnot [string] -or $CmdLine.Length -eq 0) { return $null }
    if ([regex]::Matches($CmdLine, '--session-id').Count -ne 1) { return $null }
    $m = [regex]::Match($CmdLine, '(?<![^\s"])--session-id[ \t]+"?([0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})"?(?=\z|[\s"])')
    if (-not $m.Success) { return $null }
    $m.Groups[1].Value
}

# Newest LastWriteTimeUtc of any file below $Dir (recursive, directories are not counted), or $null when it cannot be trusted:
# a reparse point anywhere (never followed), more than $script:GuardIdleMaxFiles files, or any enumeration error. An empty
# tree returns [datetime]::MinValue.
function Get-GuardNewestWriteBelow([string]$Dir) {
    try {
        $top = New-Object IO.DirectoryInfo($Dir)
        if ($top.Attributes -band [IO.FileAttributes]::ReparsePoint) { return $null }
        $stack = New-Object 'System.Collections.Generic.Stack[IO.DirectoryInfo]'
        $stack.Push($top)
        $count = 0
        $newest = [datetime]::MinValue   # an empty tree is fine: the caller then keeps the parent transcript time
        while ($stack.Count -gt 0) {
            $d = $stack.Pop()
            foreach ($e in $d.GetFileSystemInfos()) {
                if ($e.Attributes -band [IO.FileAttributes]::ReparsePoint) { return $null }
                if ($e.Attributes -band [IO.FileAttributes]::Directory) { $stack.Push([IO.DirectoryInfo]$e); continue }
                $count++
                if ($count -gt $script:GuardIdleMaxFiles) { return $null }
                $t = $e.LastWriteTimeUtc
                if ($t -gt $newest) { $newest = $t }
            }
        }
        $newest
    }
    catch { $null }
}

# Minutes since the transcript <root>\.claude\projects\<one dir>\<uuid>.jsonl (or any file below the sibling <uuid>\ directory,
# the subagent transcripts) was last written, or $null. Fail closed: no flag,
# malformed uuid, no root, no projects dir, zero or MORE THAN ONE transcript, a link (reparse point), a file that cannot be
# opened for reading, any error => $null (the entry then never matches). A timestamp in the future counts as 0 minutes.
function Get-GuardTranscriptIdleMin($CmdLine, [datetime]$Now) {
    try {
        $uuid = Get-GuardSessionIdFromCmdLine $CmdLine
        if ($null -eq $uuid) { return $null }
        $root = Get-GuardProfileRoot
        if ($null -eq $root) { return $null }
        $projects = [IO.Path]::Combine($root, '.claude', 'projects')
        if (-not [IO.Directory]::Exists($projects)) { return $null }
        if (([IO.DirectoryInfo]$projects).Attributes -band [IO.FileAttributes]::ReparsePoint) { return $null }
        $found = New-Object System.Collections.Generic.List[string]
        foreach ($sub in [IO.Directory]::GetDirectories($projects)) {
            if (([IO.DirectoryInfo]$sub).Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
            $cand = [IO.Path]::Combine($sub, $uuid + '.jsonl')
            if ([IO.File]::Exists($cand) -or [IO.Directory]::Exists($cand)) { $found.Add($cand) }
        }
        if ($found.Count -ne 1) { return $null }
        $fi = New-Object IO.FileInfo($found[0])
        if (-not $fi.Exists -or ($fi.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return $null }
        $fs = [IO.File]::Open($fi.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
        $fs.Dispose()
        $fi.Refresh()
        $newest = $fi.LastWriteTimeUtc
        # Subagent work writes <uuid>\subagents\*.jsonl (and other files below <uuid>\) while the parent transcript stays stale:
        # the newest write of any of them counts. A link, a file where the directory should be, more than the cap of files or any
        # enumeration error => unknown.
        $sibling = $found[0].Substring(0, $found[0].Length - '.jsonl'.Length)
        if ([IO.File]::Exists($sibling)) { return $null }
        if ([IO.Directory]::Exists($sibling)) {
            $sub = Get-GuardNewestWriteBelow $sibling
            if ($null -eq $sub) { return $null }
            if ($sub -gt $newest) { $newest = $sub }
        }
        $idle = ($Now.ToUniversalTime() - $newest).TotalMinutes
        if ([double]::IsNaN($idle) -or [double]::IsInfinity($idle)) { return $null }
        [math]::Max(0.0, [double]$idle)
    }
    catch { $null }
}

# 'alive' | 'dead' | 'unknown' for the link child -> parent. PID-reuse safe: a "parent" that started AFTER its child cannot
# be the real parent (the pid was recycled), so it is dead. Unknown is never reported as dead.
function Get-GuardParentState($Row, $ByPid) {
    if ($null -eq $Row.ParentPid) { return 'unknown' }
    $pp = [double]$Row.ParentPid
    if ($pp -le 0 -or $pp -eq [double]$Row.Pid -or $pp -gt [int]::MaxValue) { return 'unknown' }
    if ($null -eq $Row.Created) { return 'unknown' }
    $parent = $ByPid[[int]$pp]
    if ($null -eq $parent) { return 'dead' }
    if ($null -eq $parent.Created) { return 'unknown' }
    if ($parent.Created -gt $Row.Created) { return 'dead' }
    'alive'
}

# The parent row when the link is not provably dead, else $null.
function Get-GuardParentRow($Row, $ByPid) {
    if ((Get-GuardParentState $Row $ByPid) -eq 'dead') { return $null }
    if ($null -eq $Row.ParentPid) { return $null }
    $pp = [double]$Row.ParentPid
    if ($pp -le 0 -or $pp -eq [double]$Row.Pid -or $pp -gt [int]::MaxValue) { return $null }
    $ByPid[[int]$pp]
}

# The pid itself plus its ancestors (stops at a dead link, a missing row, a cycle or the depth cap).
function Get-GuardChainUp([int]$StartPid, $ByPid) {
    $out = New-Object 'System.Collections.Generic.List[int]'
    $seen = New-Object 'System.Collections.Generic.HashSet[int]'
    $out.Add($StartPid); [void]$seen.Add($StartPid)
    $cur = $ByPid[$StartPid]
    $depth = 0
    while ($null -ne $cur -and $depth -lt $script:GuardMaxChainDepth) {
        $par = Get-GuardParentRow $cur $ByPid
        if ($null -eq $par -or -not $seen.Add($par.Pid)) { break }
        $out.Add($par.Pid)
        $cur = $par
        $depth++
    }
    , $out
}

# Roots plus every descendant (links that are not provably dead).
function Get-GuardDescendants($Roots, $Children) {
    $set = New-Object 'System.Collections.Generic.HashSet[int]'
    $queue = New-Object 'System.Collections.Generic.Queue[int]'
    foreach ($r in $Roots) { if ($set.Add([int]$r)) { $queue.Enqueue([int]$r) } }
    while ($queue.Count -gt 0) {
        $c = $queue.Dequeue()
        $kids = $Children[$c]
        if ($null -eq $kids) { continue }
        foreach ($k in $kids) { if ($set.Add($k)) { $queue.Enqueue($k) } }
    }
    , $set
}

# (b) The bot never touches itself, its parent or anything above it: GuardExtraProtectedPids gets the whole chain.
function Update-GuardSelfProtection($ByPid) {
    $chain = Get-GuardChainUp ([int]$PID) $ByPid
    $all = New-Object 'System.Collections.Generic.HashSet[int]'
    foreach ($e in @($script:GuardExtraProtectedPids)) {
        $d = ConvertTo-GuardFiniteDouble $e
        if ($null -ne $d -and $d -ge 0 -and $d -le [int]::MaxValue) { [void]$all.Add([int]$d) }
    }
    foreach ($c in $chain) { [void]$all.Add($c) }
    $script:GuardExtraProtectedPids = @($all | Sort-Object)
}

# CPU % of one process over a window. History based (a single reading has no rate): the newest sample at least one window
# old is the baseline. A process younger than the window uses its lifetime average. No usable baseline => 100 (unknown =
# busy = fail closed). Samples: List of double[]{seconds, cpuSeconds}.
function Get-GuardCpuPct($Samples, [double]$NowSec, [double]$CpuNow, [double]$AgeSec, [double]$WindowSec, [int]$Cores) {
    if ($Cores -lt 1) { $Cores = 1 }
    $base = $null
    if ($null -ne $Samples) {
        foreach ($s in $Samples) {
            if ($s[0] -le ($NowSec - $WindowSec)) { if ($null -eq $base -or $s[0] -gt $base[0]) { $base = $s } }
        }
    }
    if ($null -ne $base) {
        $dt = $NowSec - $base[0]
        $dc = $CpuNow - $base[1]
        if ($dt -gt (2 * $WindowSec)) { return [double]100 }
    }
    elseif ($AgeSec -ge 1 -and $AgeSec -le $WindowSec) {
        $dt = $AgeSec
        $dc = $CpuNow
    }
    else { return [double]100 }
    if ($dt -le 0 -or $dc -lt 0) { return [double]100 }
    $pct = $dc / ($dt * $Cores) * 100.0
    if ([double]::IsNaN($pct)) { return [double]100 }
    [double][math]::Min(100.0, [math]::Max(0.0, $pct))
}

# ---- gate lock file ---------------------------------------------------------------------------------------------------------
function New-GuardLockState([string]$Status, [long]$HolderPid = 0, $TimeUtc = $null) {
    [pscustomobject]@{ Status = $Status; HolderPid = $HolderPid; HolderTimeUtc = $TimeUtc }
}

# Reads scripts/verify.ps1's lock file ("pid|ISO time|root"). none = no file; held = a holder pid was read; unknown = the
# file exists but cannot be understood (empty, oversize, binary, bad pid, unreadable...) and is treated as "a gate may be running".
function Get-GuardLockState([string]$Path = '') {
    try {
        if ([string]::IsNullOrWhiteSpace($Path)) { $Path = Join-Path ([IO.Path]::GetTempPath()) 'ryzhuk-verify-lock.txt' }
        if ($Path -match '[\x00-\x1f*?<>|"]') { return (New-GuardLockState 'unknown') }
        if ($Path -notmatch '^([A-Za-z]:[\\/]|\\\\[^\\/])') { return (New-GuardLockState 'unknown') }
        if ([IO.Directory]::Exists($Path)) { return (New-GuardLockState 'unknown') }
        if (-not [IO.File]::Exists($Path)) { return (New-GuardLockState 'none') }
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try {
            if ($fs.Length -gt $script:GuardLockMaxBytes -or $fs.Length -eq 0) { return (New-GuardLockState 'unknown') }
            $bytes = New-Object byte[] ([int]$fs.Length)
            $got = 0
            while ($got -lt $bytes.Length) {
                $n = $fs.Read($bytes, $got, $bytes.Length - $got)
                if ($n -le 0) { break }
                $got += $n
            }
            if ($got -ne $bytes.Length) { return (New-GuardLockState 'unknown') }
        }
        finally { $fs.Dispose() }
        $start = 0
        if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $start = 3 }
        $text = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($bytes, $start, $bytes.Length - $start)
        if ($text -match '[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]') { return (New-GuardLockState 'unknown') }
        $first = ($text -split "`n")[0].TrimEnd("`r")
        $parts = $first.Split('|')
        $ps = $parts[0].Trim()
        if ($ps -notmatch '^\d{1,10}$') { return (New-GuardLockState 'unknown') }
        $holder = [long]$ps
        if ($holder -lt 5 -or $holder -gt 4294967295) { return (New-GuardLockState 'unknown') }
        $when = $null
        if ($parts.Length -ge 2) {
            $dto = [datetimeoffset]::MinValue
            if ([datetimeoffset]::TryParse($parts[1].Trim(), [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$dto)) { $when = $dto.UtcDateTime }
        }
        New-GuardLockState 'held' $holder $when
    }
    catch { New-GuardLockState 'unknown' }
}

# $null = the gate tree is unknown (everything counts as in the gate tree); otherwise the set of pids in it.
function Get-GuardGateSet($Snap, $ByPid, $Children) {
    $roots = New-Object 'System.Collections.Generic.List[int]'
    $ls = Get-GuardRowValue $Snap 'LockState'
    if ($null -eq $ls) { return $null }
    $status = Get-GuardRowValue $ls 'Status'
    if ($status -isnot [string]) { return $null }
    if ($status -ceq 'held') {
        $hd = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $ls 'HolderPid')
        if ($null -eq $hd -or $hd -lt 1 -or $hd -ne [math]::Floor($hd)) { return $null }
        if ($hd -le [int]::MaxValue) {
            $hrow = $ByPid[[int]$hd]
            if ($null -ne $hrow) {
                $when = Get-GuardRowValue $ls 'HolderTimeUtc'
                $reused = $false
                if ($when -is [datetime] -and $null -ne $hrow.Created) {
                    # The lock is written after the holder started; a holder that started later is a recycled pid.
                    if ($hrow.Created.ToUniversalTime() -gt $when.ToUniversalTime().AddSeconds($script:GuardLockReuseSlackSec)) { $reused = $true }
                }
                if (-not $reused) { $roots.Add([int]$hd) }
            }
        }
    }
    elseif ($status -cne 'none') { return $null }
    $set = Get-GuardDescendants $roots $Children
    # Descendants of build / test processes in progress (the processes themselves are not protected by this rule).
    foreach ($row in $ByPid.Values) {
        $nm = ConvertTo-GuardProcessName $row.Name
        foreach ($b in $script:GuardBuildRootNames) {
            if ([string]::Equals($nm, $b, [StringComparison]::OrdinalIgnoreCase)) {
                $kids = $Children[$row.Pid]
                if ($null -ne $kids) { foreach ($k in (Get-GuardDescendants $kids $Children)) { [void]$set.Add($k) } }
                break
            }
        }
    }
    , $set
}

# $null = unknown; otherwise the set of pids that are the verify-lock holder or one of its ancestors (the claude that started
# the gate is one of them). A held lock whose holder row is missing contributes nothing (nothing runs below it either).
function Get-GuardGateAncestorSet($Snap, $ByPid, $Gate) {
    if ($null -eq $Gate) { return $null }
    $set = New-Object 'System.Collections.Generic.HashSet[int]'
    $ls = Get-GuardRowValue $Snap 'LockState'
    if ($null -eq $ls) { return $null }
    $status = Get-GuardRowValue $ls 'Status'
    if ($status -isnot [string]) { return $null }
    if ($status -ceq 'held') {
        $hd = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $ls 'HolderPid')
        if ($null -eq $hd -or $hd -lt 1 -or $hd -ne [math]::Floor($hd)) { return $null }
        # No pid-reuse test here on purpose: a recycled holder pid only makes MORE processes busy (fail closed).
        if ($hd -le [int]::MaxValue -and $null -ne $ByPid[[int]$hd]) {
            foreach ($c in (Get-GuardChainUp ([int]$hd) $ByPid)) { [void]$set.Add($c) }
        }
    }
    elseif ($status -cne 'none') { return $null }
    # The claude that runs a dotnet / MSBuild / test process owns that build: its chain up is busy as well.
    foreach ($row in $ByPid.Values) {
        $nm = ConvertTo-GuardProcessName $row.Name
        foreach ($b in $script:GuardBuildRootNames) {
            if ([string]::Equals($nm, $b, [StringComparison]::OrdinalIgnoreCase)) {
                foreach ($c in (Get-GuardChainUp ([int]$row.Pid) $ByPid)) { [void]$set.Add($c) }
                break
            }
        }
    }
    , $set
}

# True (busy) unless the claude process provably has no live descendant other than conhost and is not an ancestor of the gate.
# Fail closed: unknown gate tree, an unreadable descendant row or any error => busy.
function Get-GuardSessionBusy($Row, $ByPid, $Children, $GateAnc) {
    try {
        if ($null -eq $GateAnc) { return $true }
        if ($GateAnc.Contains([int]$Row.Pid)) { return $true }
        $desc = Get-GuardDescendants @([int]$Row.Pid) $Children
        foreach ($d in $desc) {
            if ($d -eq [int]$Row.Pid) { continue }
            $kid = $ByPid[[int]$d]
            if ($null -eq $kid) { return $true }
            $nm = ConvertTo-GuardProcessName $kid.Name
            if (-not [string]::Equals($nm, 'conhost', [StringComparison]::OrdinalIgnoreCase)) { return $true }
        }
        $false
    }
    catch { $true }
}

# ---- pure builder -----------------------------------------------------------------------------------------------------------
# Snapshot -> facts. Never throws; a row that cannot be converted produces no fact (no fact = never a victim).
function Build-GuardFacts($Snap, $OnlyPid, [datetime]$Now) {
    if (-not (Test-GuardPlainObject $Snap)) { return @() }
    $rawRows = Get-GuardRowValue $Snap 'Rows'
    if ($rawRows -isnot [array]) { return @() }

    $ordered = New-Object System.Collections.Generic.List[object]
    $byPid = @{}
    foreach ($raw in $rawRows) {
        $row = ConvertTo-GuardRow $raw
        if ($null -eq $row) { continue }
        if ($byPid.ContainsKey($row.Pid)) { continue }   # duplicate pid: the first row wins
        $byPid[$row.Pid] = $row
        $ordered.Add($row)
    }

    # (b) own ancestors and itself
    Update-GuardSelfProtection $byPid

    # children map (links that are not provably dead)
    $children = @{}
    foreach ($row in $ordered) {
        $par = Get-GuardParentRow $row $byPid
        if ($null -eq $par) { continue }
        if (-not $children.ContainsKey($par.Pid)) { $children[$par.Pid] = New-Object 'System.Collections.Generic.List[int]' }
        $children[$par.Pid].Add($row.Pid)
    }

    $services = ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'ServicePids')
    $listening = ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'ListeningPids')
    $windows = ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'WindowPids')
    $audioRaw = ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'AudioPids')
    $fgVal = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Snap 'ForegroundPid')
    $idle = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Snap 'InputIdleSec')
    $curSession = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Snap 'CurrentSession')
    $gate = Get-GuardGateSet $Snap $byPid $children
    $gateAnc = Get-GuardGateAncestorSet $Snap $byPid $gate

    # foreground / audio protect the process, its ancestors; audio is also reported for the parents of helper processes
    $fgSet = $null
    if ($null -ne $fgVal -and $fgVal -ge 0 -and $fgVal -le [int]::MaxValue) {
        $fgSet = New-Object 'System.Collections.Generic.HashSet[int]'
        if ($fgVal -gt 0) { foreach ($c in (Get-GuardChainUp ([int]$fgVal) $byPid)) { [void]$fgSet.Add($c) } }
    }
    $audioSet = $null
    if ($null -ne $audioRaw) {
        $audioSet = New-Object 'System.Collections.Generic.HashSet[int]'
        foreach ($a in $audioRaw) { foreach ($c in (Get-GuardChainUp $a $byPid)) { [void]$audioSet.Add($c) } }
    }

    # listening protects the listener AND its ancestors exactly like audio (a helper that listens keeps its launcher alive)
    $listenSet = $null
    if ($null -ne $listening) {
        $listenSet = New-Object 'System.Collections.Generic.HashSet[int]'
        foreach ($l in $listening) { foreach ($c in (Get-GuardChainUp ([int]$l) $byPid)) { [void]$listenSet.Add($c) } }
    }
    # how many rows name each parent pid: an orphan whose dead parent pid is shared with another live process is not alone
    $parentUse = @{}
    foreach ($r in $ordered) {
        if ($null -eq $r.ParentPid) { continue }
        $k = [double]$r.ParentPid
        if ($parentUse.ContainsKey($k)) { $parentUse[$k] = [int]$parentUse[$k] + 1 } else { $parentUse[$k] = 1 }
    }

    $only = ConvertTo-GuardOnlySet $OnlyPid
    $nowSec = $Now.ToUniversalTime().Ticks / 1e7
    $cores = [Environment]::ProcessorCount
    $facts = New-Object System.Collections.Generic.List[object]
    $keysSeen = New-Object 'System.Collections.Generic.HashSet[string]'

    foreach ($row in $ordered) {
        if ($null -ne $only -and -not $only.Contains($row.Pid)) {
            if ($null -ne $row.Created) { [void]$keysSeen.Add(("{0}|{1}" -f $row.Pid, $row.Created.Ticks)) }
            continue
        }
        try {
            $key = $null
            if ($null -ne $row.Created) { $key = ("{0}|{1}" -f $row.Pid, $row.Created.Ticks); [void]$keysSeen.Add($key) }
            $age = 0.0
            if ($null -ne $row.Created) { $age = [math]::Max(0.0, ($Now - $row.Created).TotalMinutes) }
            $pct5 = [double]100; $pct60 = [double]100
            if ($null -ne $key -and $null -ne $row.CpuSec) {
                $samples = $script:GuardCpuSamples[$key]
                if ($null -eq $samples) { $samples = New-Object 'System.Collections.Generic.List[double[]]'; $script:GuardCpuSamples[$key] = $samples }
                $ageSec = $age * 60.0
                $pct5 = Get-GuardCpuPct $samples $nowSec $row.CpuSec $ageSec 300 $cores
                $pct60 = Get-GuardCpuPct $samples $nowSec $row.CpuSec $ageSec 60 $cores
                $lastT = $null
                if ($samples.Count -gt 0) { $lastT = $samples[$samples.Count - 1][0] }
                if ($null -eq $lastT -or ($nowSec - $lastT) -ge 1) { $samples.Add([double[]]@($nowSec, [double]$row.CpuSec)) }
                while ($samples.Count -gt $script:GuardCpuMaxSamples) { $samples.RemoveAt(0) }
            }

            $otherSession = ($null -eq $curSession) -or ([double]$row.SessionId -ne $curSession)
            $hasWindow = $true
            if ($null -ne $windows -and -not $otherSession) { $hasWindow = $windows.Contains($row.Pid) }
            $recentInput = $true
            if ($null -ne $idle -and $idle -ge 0 -and -not $otherSession) { $recentInput = ($hasWindow -and ($idle -lt $script:GuardRecentInputSec)) }
            elseif ($null -ne $idle -and $idle -ge 0 -and $otherSession) { $recentInput = $true }
            $inFg = $true
            if ($null -ne $fgSet) { $inFg = $fgSet.Contains($row.Pid) }
            $hasAudio = $true
            if ($null -ne $audioSet) { $hasAudio = $audioSet.Contains($row.Pid) }
            $isSvc = $true
            if ($null -ne $services) { $isSvc = $services.Contains($row.Pid) }
            $isListen = $true
            if ($null -ne $listenSet) { $isListen = $listenSet.Contains($row.Pid) }
            $inGate = $true
            if ($null -ne $gate) { $inGate = $gate.Contains($row.Pid) }
            $parentAlive = ((Get-GuardParentState $row $byPid) -ne 'dead')
            $sharedDead = $true
            if (-not $parentAlive) { $sharedDead = ($null -eq $row.ParentPid) -or ([int]$parentUse[[double]$row.ParentPid] -gt 1) }
            else { $sharedDead = $false }

            $start = [datetime]::MinValue
            if ($null -ne $row.Created) { $start = $row.Created }
            $procName = ConvertTo-GuardProcessName $row.Name
            # Only a process named claude gets a transcript age (one small directory scan); everything else stays $null.
            $transcriptIdle = $null
            $sessionBusy = $true
            if ([string]::Equals($procName, 'claude', [StringComparison]::OrdinalIgnoreCase)) {
                $transcriptIdle = Get-GuardTranscriptIdleMin $row.CmdLine $Now
                $sessionBusy = Get-GuardSessionBusy $row $byPid $children $gateAnc
            }
            $facts.Add([pscustomobject][ordered]@{
                    Name = $procName
                    Pid = [int]$row.Pid
                    Path = $row.Path
                    StartTime = [datetime]$start
                    SessionId = [int]$row.SessionId
                    Owner = [string]$row.Owner
                    AgeMin = [double]$age
                    PrivateMB = [double]$row.PrivateMB
                    CpuPct5m = [double]$pct5
                    CpuPct60s = [double]$pct60
                    HasVisibleWindow = [bool]$hasWindow
                    InForeground = [bool]$inFg
                    RecentInput = [bool]$recentInput
                    HasAudio = [bool]$hasAudio
                    IsService = [bool]$isSvc
                    Listening = [bool]$isListen
                    ParentAlive = [bool]$parentAlive
                    SharedDeadParent = [bool]$sharedDead
                    InGateTree = [bool]$inGate
                    CmdLine = $row.CmdLine
                    TranscriptIdleMin = $transcriptIdle
                    SessionBusy = [bool]$sessionBusy
                })
        }
        catch { continue }
    }

    # forget history of processes that are gone (full snapshots only) and old samples
    if ($null -eq $only) {
        foreach ($k in @($script:GuardCpuSamples.Keys)) {
            if (-not $keysSeen.Contains([string]$k)) { $script:GuardCpuSamples.Remove($k); continue }
            $l = $script:GuardCpuSamples[$k]
            $cut = $nowSec - $script:GuardCpuKeepSec
            while ($l.Count -gt 0 -and $l[0][0] -lt $cut) { $l.RemoveAt(0) }
        }
    }
    , $facts.ToArray()
}

# ---- OS collection ----------------------------------------------------------------------------------------------------------
function Get-GuardOwner($CimProc, [string]$Key) {
    if ($script:GuardOwnerCache.ContainsKey($Key)) { return [string]$script:GuardOwnerCache[$Key] }
    $owner = ''
    try {
        $r = Invoke-CimMethod -InputObject $CimProc -MethodName GetOwner -ErrorAction Stop
        if ($r.ReturnValue -eq 0 -and -not [string]::IsNullOrEmpty([string]$r.User) -and -not [string]::IsNullOrEmpty([string]$r.Domain)) { $owner = ('{0}\{1}' -f $r.Domain, $r.User) }
    }
    catch { $owner = '' }
    if ($script:GuardOwnerCache.Count -ge $script:GuardOwnerCacheMax) { $script:GuardOwnerCache = @{} }
    $script:GuardOwnerCache[$Key] = $owner
    $owner
}

# Could this process ever be a victim? (false => its owner is not worth a 120 ms CIM call; Owner stays '' = protected)
function Test-GuardOwnerWorthLooking($Cim) {
    try {
        if ([int]$Cim.SessionId -eq 0) { return $false }
        $p = [string]$Cim.ExecutablePath
        if ([string]::IsNullOrEmpty($p)) { return $false }
        if (Test-DenyListed ([string]$Cim.Name)) { return $false }
        if (Test-DenyListed ([IO.Path]::GetFileName($p))) { return $false }
        $true
    }
    catch { $true }
}

# Raw collection. $null when the process list itself is unreadable.
function Get-GuardSnapshot {
    param($OnlyPid = $null, [string]$LockPath = '')
    try { $cim = @(Get-CimInstance -ClassName Win32_Process -ErrorAction Stop) } catch { return $null }
    $only = ConvertTo-GuardOnlySet $OnlyPid

    $wsp = @{}
    try {
        foreach ($p in @(Get-CimInstance -ClassName Win32_PerfRawData_PerfProc_Process -Property IDProcess, WorkingSetPrivate -ErrorAction Stop)) {
            $id = [int]$p.IDProcess
            if ($id -gt 0) { $wsp[$id] = [double]$p.WorkingSetPrivate }
        }
    }
    catch { $wsp = @{} }

    $rows = New-Object System.Collections.Generic.List[object]
    foreach ($c in $cim) {
        try {
            $procId = [int]$c.ProcessId
            $created = $null
            if ($c.CreationDate -is [datetime]) { $created = $c.CreationDate }
            $owner = ''
            if ($null -ne $created -and ($null -eq $only -or $only.Contains($procId)) -and (Test-GuardOwnerWorthLooking $c)) {
                $owner = Get-GuardOwner $c ("{0}|{1}" -f $procId, $created.Ticks)
            }
            $path = [string]$c.ExecutablePath
            if ([string]::IsNullOrEmpty($path)) { $path = $null }
            $mb = 0.0
            if ($wsp.ContainsKey($procId)) { $mb = $wsp[$procId] / 1MB }
            $cpu = $null
            if ($null -ne $c.KernelModeTime -and $null -ne $c.UserModeTime) { $cpu = ([double]$c.KernelModeTime + [double]$c.UserModeTime) / 1e7 }
            $cmdLine = [string]$c.CommandLine
            if ([string]::IsNullOrEmpty($cmdLine)) { $cmdLine = $null }
            $rows.Add([pscustomobject]@{
                    Pid = $procId; ParentPid = $c.ParentProcessId; Name = [string]$c.Name; Path = $path; Created = $created
                    SessionId = $c.SessionId; Owner = $owner; PrivateMB = $mb; CpuSec = $cpu; CmdLine = $cmdLine
                })
        }
        catch { continue }
    }

    $services = $null
    try { $services = @(Get-CimInstance -ClassName Win32_Service -Filter 'ProcessId > 0' -Property ProcessId -ErrorAction Stop | ForEach-Object { [int]$_.ProcessId }) } catch { $services = $null }
    $listening = $null
    try { $listening = @(Get-NetTCPConnection -State Listen -ErrorAction Stop | ForEach-Object { [int]$_.OwningProcess }) } catch { $listening = $null }

    $windows = $null; $audio = $null; $fg = $null; $idle = $null
    if (Initialize-GuardNative) {
        try { $windows = [RyzhukGuardNative]::VisibleWindowPids() } catch { $windows = $null }
        try { $audio = [RyzhukGuardNative]::AudioActivePids() } catch { $audio = $null }
        try { $fg = [RyzhukGuardNative]::ForegroundPid() } catch { $fg = $null }
        try { $idle = [RyzhukGuardNative]::IdleSeconds() } catch { $idle = $null }
    }
    $session = $null
    $cp = $null
    try { $cp = [Diagnostics.Process]::GetCurrentProcess(); $session = $cp.SessionId } catch { $session = $null }
    finally { if ($null -ne $cp) { try { $cp.Dispose() } catch { } } }

    [pscustomobject][ordered]@{
        Rows = $rows.ToArray(); ServicePids = $services; ListeningPids = $listening; WindowPids = $windows; ForegroundPid = $fg
        AudioPids = $audio; InputIdleSec = $idle; CurrentSession = $session; LockState = (Get-GuardLockState $LockPath)
    }
}

# ---- degraded sources -------------------------------------------------------------------------------------------------------
# Which system sources of a snapshot are unknown (so their facts fell back to the protecting value). Pure; never throws.
# $NativeReady = $false means the native layer could not be loaded: it subsumes the sources it feeds.
function Get-GuardDegradedSources($Snap, [bool]$NativeReady = $true) {
    $out = New-Object System.Collections.Generic.List[string]
    try {
        if (-not (Test-GuardPlainObject $Snap) -or (Get-GuardRowValue $Snap 'Rows') -isnot [array]) { return @('facts_unavailable') }
        if (-not $NativeReady) { $out.Add('native_unavailable') }
        else {
            if ($null -eq (ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'AudioPids'))) { $out.Add('audio_unavailable') }
            if ($null -eq (ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'WindowPids'))) { $out.Add('windows_unavailable') }
            $fg = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Snap 'ForegroundPid')
            if ($null -eq $fg -or $fg -lt 0 -or $fg -gt [int]::MaxValue) { $out.Add('foreground_unavailable') }
            $idle = ConvertTo-GuardFiniteDouble (Get-GuardRowValue $Snap 'InputIdleSec')
            if ($null -eq $idle -or $idle -lt 0) { $out.Add('input_unavailable') }
        }
        if ($null -eq (ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'ServicePids'))) { $out.Add('services_unavailable') }
        if ($null -eq (ConvertTo-GuardPidSet (Get-GuardRowValue $Snap 'ListeningPids'))) { $out.Add('listening_unavailable') }
        $ls = Get-GuardRowValue $Snap 'LockState'
        $status = $null
        if ($null -ne $ls) { $status = Get-GuardRowValue $ls 'Status' }
        if ($status -isnot [string] -or ($status -cne 'none' -and $status -cne 'held')) { $out.Add('gate_unavailable') }
    }
    catch { return @('facts_unavailable') }
    $out.ToArray()
}

# ---- public -----------------------------------------------------------------------------------------------------------------
# Facts of the processes (all, or only the pids in -OnlyPid). Callers wrap the result in @(). Never throws; any failure
# means no facts (and therefore no action). -Snapshot is a test seam (a ready-made snapshot instead of the OS collection).
# A FULL read (no -OnlyPid) refreshes $script:GuardDegraded; a partial read leaves it alone.
function Get-ProcessFacts {
    param($OnlyPid = $null, [string]$LockPath = '', $Snapshot = $null)
    $full = $false
    try {
        $full = ($null -eq (ConvertTo-GuardOnlySet $OnlyPid))
        $own = ($null -eq $Snapshot)
        if ($own) { $Snapshot = Get-GuardSnapshot -OnlyPid $OnlyPid -LockPath $LockPath }
        if ($full) {
            $native = $true
            if ($own) { $native = ($script:GuardNativeReady -eq $true) }
            $script:GuardDegraded = @(Get-GuardDegradedSources $Snapshot $native)
        }
        if ($null -eq $Snapshot) { return @() }
        $f = Build-GuardFacts $Snapshot $OnlyPid (Get-Date)
        if ($null -eq $f) { $f = @() } else { $f = @($f) }   # the assignment drops the comma wrapper of the builder
        if ($full -and $f.Count -eq 0 -and @($script:GuardDegraded) -notcontains 'facts_unavailable') { $script:GuardDegraded = @($script:GuardDegraded) + 'facts_unavailable' }
        return $f
    }
    catch {
        if ($full) { $script:GuardDegraded = @('facts_unavailable') }
        return @()
    }
}
