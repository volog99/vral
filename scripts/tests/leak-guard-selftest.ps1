<#
.SYNOPSIS
  Self-test of scripts/leak-guard/leak-guard.ps1 and install-leak-guard.ps1 (LEAKGUARD1). Works ONLY on throwaway directories under %TEMP%:
  the guard is dot-sourced (functions only, no service is touched) and the installer runs with RYZHUK_SELFTEST=1 + RYZHUK_SCHEDULER_FAKE_DIR,
  so the real Task Scheduler, ProgramData and services are never read or changed. Prints PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$dir = Join-Path (Split-Path $PSScriptRoot -Parent) 'leak-guard'
$guard = Join-Path $dir 'leak-guard.ps1'
$installer = Join-Path $dir 'install-leak-guard.ps1'
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) ('leak-guard-st-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object Text.UTF8Encoding($false)
$psExe = Join-Path $PSHOME 'powershell.exe'
if ($PSVersionTable.PSEdition -ne 'Desktop') { $psExe = @(Get-Command pwsh, powershell -CommandType Application -ErrorAction SilentlyContinue)[0].Source }
$isWin = ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Inst {
    # Continue around the native call: under Stop a stderr line would raise NativeCommandError on Windows PowerShell 5.1
    $ErrorActionPreference = 'Continue'
    $script:o = & $psExe -NoProfile -File $installer @args 2>&1 | Out-String
    $script:c = $LASTEXITCODE
}
# Access section only (no owner/SACL write, so no PrivilegeNotHeldException on Windows PowerShell 5.1); PowerShell 7 has the extension methods
function Get-DirAccess([string]$p) {
    $di = New-Object IO.DirectoryInfo($p)
    if ($PSVersionTable.PSEdition -ceq 'Desktop') { return $di.GetAccessControl([Security.AccessControl.AccessControlSections]::Access) }
    return [IO.FileSystemAclExtensions]::GetAccessControl($di, [Security.AccessControl.AccessControlSections]::Access)
}
function Set-DirAccess([string]$p, $a) {
    $di = New-Object IO.DirectoryInfo($p)
    if ($PSVersionTable.PSEdition -ceq 'Desktop') { $di.SetAccessControl($a) } else { [IO.FileSystemAclExtensions]::SetAccessControl($di, $a) }
}
function S([string]$svc, [long]$handles) { return [pscustomobject]@{ Service = $svc; Pid = 4242; Handles = $handles } }
function Dec($samples, [string[]]$log = @()) {
    return @(Get-LeakDecision -Samples @($samples) -LogLines $log -Now $now)
}
function Names($d) { return ((@($d) | Where-Object { $null -ne $_ } | ForEach-Object { "$($_.Service):$($_.Action)" }) -join ',') }

$now = [DateTimeOffset]::new(2026, 10, 28, 12, 0, 0, [TimeSpan]::Zero)
function Ago([int]$min) { return $now.AddMinutes(-$min).ToString('o') }

try {
    # ---- criterion 3: env vars and stray arguments must not change whitelist or threshold
    $env:LEAKGUARD_THRESHOLD = '1'; $env:RYZHUK_LEAKGUARD_THRESHOLD = '1'; $env:LEAKGUARD_WHITELIST = 'Foo'; $env:RYZHUK_LEAKGUARD_WHITELIST = 'Foo'
    . $guard -Threshold 1 -Whitelist Foo -Services Foo extra
    $ast = [Management.Automation.Language.Parser]::ParseFile($guard, [ref]$null, [ref]$null)
    Check 'C3 guard has no script param() block' ($null -eq $ast.ParamBlock)
    Check 'C3 guard reads no environment variable and no config file' (([IO.File]::ReadAllText($guard, $utf8)) -notmatch '(?i)\$env:|Get-Content|Import-|ConvertFrom-Json')
    Check 'C3 env+args: Foo with 5000 handles is not restarted' ((Names (Dec (S 'Foo' 5000))) -ceq '')
    Check 'C3 env+args: AASSvc 50000 still below threshold' ((Names (Dec (S 'AASSvc' 50000))) -ceq '')
    Remove-Item Env:\LEAKGUARD_THRESHOLD, Env:\RYZHUK_LEAKGUARD_THRESHOLD, Env:\LEAKGUARD_WHITELIST, Env:\RYZHUK_LEAKGUARD_WHITELIST

    # ---- criterion 1: threshold
    Check 'C1 AASSvc 100001 -> restart' ((Names (Dec (S 'AASSvc' 100001))) -ceq 'AASSvc:restart')
    Check 'C1 ASMSvc 750000 -> restart' ((Names (Dec (S 'ASMSvc' 750000))) -ceq 'ASMSvc:restart')
    Check 'C1 AASSvc exactly 100000 -> nothing' ((Names (Dec (S 'AASSvc' 100000))) -ceq '')
    Check 'C1 AASSvc 99999 -> nothing' ((Names (Dec (S 'AASSvc' 99999))) -ceq '')
    Check 'C1 both above -> both' ((Names (Dec @((S 'AASSvc' 200000), (S 'ASMSvc' 300000)))) -ceq 'AASSvc:restart,ASMSvc:restart')
    Check 'C1 duplicate sample -> one restart' ((Names (Dec @((S 'AASSvc' 200000), (S 'AASSvc' 200000)))) -ceq 'AASSvc:restart')

    # ---- criterion 2: exact, case-insensitive whitelist
    Check 'C2 Foo 1000000 -> nothing' ((Names (Dec (S 'Foo' 1000000))) -ceq '')
    Check 'C2 AASSvcX -> nothing' ((Names (Dec (S 'AASSvcX' 1000000))) -ceq '')
    Check 'C2 XAASSvc -> nothing' ((Names (Dec (S 'XAASSvc' 1000000))) -ceq '')
    Check 'C2 AASSv (prefix) -> nothing' ((Names (Dec (S 'AASSv' 1000000))) -ceq '')
    Check 'C2 AASSv* (wildcard) -> nothing' ((Names (Dec (S 'AASSv*' 1000000))) -ceq '')
    Check 'C2 "AASSvc " (trailing space) -> nothing' ((Names (Dec (S 'AASSvc ' 1000000))) -ceq '')
    Check 'C2 aassvc (case) -> restart' ((Names (Dec (S 'aassvc' 1000000))) -ceq 'AASSvc:restart')
    Check 'C2 empty name -> nothing' ((Names (Dec (S '' 1000000))) -ceq '')

    # ---- criterion 4: rate limit from log lines
    Check 'C4 restarted 30 min ago -> skipped-ratelimit' ((Names (Dec (S 'AASSvc' 200000) @("$(Ago 30)|AASSvc|1|200000|restarted|900"))) -ceq 'AASSvc:skipped-ratelimit')
    Check 'C4 restarted 59 min ago, other case -> skipped-ratelimit' ((Names (Dec (S 'AASSvc' 200000) @("$(Ago 59)|aassvc|1|200000|restarted|900"))) -ceq 'AASSvc:skipped-ratelimit')
    Check 'C4 restarted 61 min ago -> restart' ((Names (Dec (S 'AASSvc' 200000) @("$(Ago 61)|AASSvc|1|200000|restarted|900"))) -ceq 'AASSvc:restart')
    Check 'C4 other service restarted -> restart' ((Names (Dec (S 'AASSvc' 200000) @("$(Ago 5)|ASMSvc|1|200000|restarted|900"))) -ceq 'AASSvc:restart')
    Check 'C4 failed / skipped lines do not count' ((Names (Dec (S 'AASSvc' 200000) @("$(Ago 5)|AASSvc|1|200000|failed|-", "$(Ago 5)|AASSvc|1|200000|skipped-ratelimit|-"))) -ceq 'AASSvc:restart')
    Check 'C4 malformed lines ignored' ((Names (Dec (S 'AASSvc' 200000) @('garbage', '', "x|AASSvc|1|2|restarted|3", "$(Ago 5)|AASSvc|restarted", ("$(Ago 5)|AASSvc|1|2|restarted|3|extra"), ([string][char]0)))) -ceq 'AASSvc:restart')

    # ---- log line format and rotation
    $line = Format-GuardLogLine -Time $now -Service 'AASSvc' -ProcessId 12 -Before 200000 -Action 'restarted' -After '900'
    Check 'L1 log line format ISO8601|service|pid|before|action|after' ($line -cmatch '\A2026-10-28T12:00:00(\.0+)?(Z|\+00:00)\|AASSvc\|12\|200000\|restarted\|900\z') $line
    New-Item -ItemType Directory -Path $tmpRoot -Force | Out-Null
    $log = Join-Path $tmpRoot 'guard.log'
    [IO.File]::WriteAllText($log, ('x' * 1100000) + "`n", $utf8)
    Write-GuardLog -Path $log -Line $line
    Check 'L2 log over 1 MB rotated to guard.log.1' ((Test-Path -LiteralPath ($log + '.1')) -and ((New-Object IO.FileInfo $log).Length -lt 200))
    Write-GuardLog -Path $log -Line $line
    Check 'L3 small log appended, not rotated' (@([IO.File]::ReadAllLines($log, $utf8)).Count -eq 2)

    # ---- installer (fake scheduler, fake ProgramData)
    $sched = Join-Path $tmpRoot 'sched'
    New-Item -ItemType Directory -Path $sched -Force | Out-Null
    $env:RYZHUK_SELFTEST = '1'; $env:RYZHUK_SCHEDULER_FAKE_DIR = $sched
    Remove-Item Env:\RYZHUK_SELFTEST_ELEVATED -ErrorAction SilentlyContinue
    Inst ; $out = $script:o; $code = $script:c
    Check 'C5 not elevated -> exit 2' ($code -eq 2) "exit $code $out"
    Check 'C5 not elevated -> clear message' ($out -match 'administrator') $out
    Check 'S1 installer trusts the current user only in fake mode' ([IO.File]::ReadAllText($installer, $utf8) -cmatch '(?m)^if \(\$fake -and \$isWin\) \{ \$trustedOwners \+= ' -and ([regex]::Matches([IO.File]::ReadAllText($installer, $utf8), '\$trustedOwners \+=')).Count -eq 1)
    Check 'C5 not elevated -> nothing changed' (@(Get-ChildItem -LiteralPath $sched -Force).Count -eq 0)

    $env:RYZHUK_SELFTEST_ELEVATED = '1'
    Inst extra; $out = $script:o; $code = $script:c
    Check 'I1 extra argument -> exit 2, nothing changed' ($code -eq 2 -and @(Get-ChildItem -LiteralPath $sched -Force).Count -eq 0) "exit $code $out"

    Inst ; $out = $script:o; $code = $script:c
    Check 'C6 install -> exit 0' ($code -eq 0) "exit $code $out"
    $copy = Join-Path (Join-Path (Join-Path $sched 'ProgramData') 'RyzhukLeakGuard') 'leak-guard.ps1'
    $t = $null
    if (Test-Path -LiteralPath (Join-Path $sched 'task.json')) { $t = [IO.File]::ReadAllText((Join-Path $sched 'task.json'), $utf8) | ConvertFrom-Json }
    Check 'C6 task name RyzhukLeakGuard' ($null -ne $t -and [string]$t.Name -ceq 'RyzhukLeakGuard')
    Check 'C6 principal SYSTEM' ($null -ne $t -and [string]$t.UserId -ceq 'SYSTEM')
    Check 'C6 interval 30 minutes' ($null -ne $t -and [int]$t.IntervalMinutes -eq 30)
    Check 'C6 action runs the ProgramData copy, not the repo' ($null -ne $t -and [string]$t.Execute -match '(?i)powershell\.exe\z' -and [string]$t.Arguments -ceq ('-NoProfile -File "' + $copy + '"') -and [string]$t.Arguments -notmatch [regex]::Escape($dir)) "$($t.Arguments)"
    Check 'C6 no -ExecutionPolicy in the action' ($null -ne $t -and [string]$t.Arguments -notmatch '(?i)ExecutionPolicy')
    Check 'C6 copy equals the repo script' ((Test-Path -LiteralPath $copy) -and ([Convert]::ToBase64String([IO.File]::ReadAllBytes($copy)) -ceq [Convert]::ToBase64String([IO.File]::ReadAllBytes($guard))))

    # the installer's own write bits: Modify/FullControl also hold ReadAndExecute bits, so a correct Users RX rule would match them
    $bad = [Security.AccessControl.FileSystemRights]'Write, Delete, DeleteSubdirectoriesAndFiles, ChangePermissions, TakeOwnership'
    $rights = { param([string]$r) return ([long]([Security.AccessControl.FileSystemRights]$r) -band [long]$bad) }
    Check 'C7 mask: ReadAndExecute passes, Write/AppendData/Modify/FullControl/WriteDAC fail' ((& $rights 'ReadAndExecute') -eq 0 -and (& $rights 'Write') -ne 0 -and (& $rights 'AppendData') -ne 0 -and (& $rights 'Modify') -ne 0 -and (& $rights 'FullControl') -ne 0 -and (& $rights 'ChangePermissions') -ne 0)
    Check 'C7 mask equals the installer write mask' ([IO.File]::ReadAllText($installer, $utf8).Contains("[Security.AccessControl.FileSystemRights]'Write, Delete, DeleteSubdirectoriesAndFiles, ChangePermissions, TakeOwnership'"))
    if ($isWin) {
        $acl = Get-Acl -LiteralPath (Split-Path $copy -Parent)
        $usersSid = New-Object Security.Principal.SecurityIdentifier('S-1-5-32-545')
        $usersRules = @($acl.Access | Where-Object { $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]) -eq $usersSid -and $_.AccessControlType -eq 'Allow' })
        Check 'C7 ACL: inheritance disabled' ($acl.AreAccessRulesProtected)
        Check 'C7 ACL: Users have no Write/Modify/FullControl' ($usersRules.Count -ge 1 -and @($usersRules | Where-Object { ($_.FileSystemRights -band $bad) -ne 0 }).Count -eq 0)
    }
    else { Write-Output 'SKIP acl (non-Windows)' }

    # ---- takeover of a folder that already exists (ProgramData lets any user create one)
    $gdir = Split-Path $copy -Parent
    [IO.File]::WriteAllText((Join-Path $gdir 'guard.log'), "x`n", $utf8)
    Inst; $out = $script:o; $code = $script:c
    Check 'T1 re-install over its own folder (with guard.log) -> exit 0' ($code -eq 0) "exit $code $out"
    # the earlier SYSTEM task stays registered here: a refused re-install must remove it (it would otherwise run whatever lands in the folder)
    $hadTask = Test-Path -LiteralPath (Join-Path $sched 'task.json')
    [IO.File]::WriteAllText((Join-Path $gdir 'planted.ps1'), 'x', $utf8)
    Inst; $out = $script:o; $code = $script:c
    Check 'T2 folder with a planted file -> exit 1, earlier task unregistered' ($hadTask -and $code -eq 1 -and $out -match 'unexpected entry' -and $out -match 'unregistered' -and $out -match 'delete' -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
    Remove-Item -LiteralPath $gdir -Recurse -Force
    $target = Join-Path $tmpRoot 'elsewhere'
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    New-Item -ItemType $(if ($isWin) { 'Junction' } else { 'SymbolicLink' }) -Path $gdir -Value $target | Out-Null
    Inst; $out = $script:o; $code = $script:c
    Check 'T3 folder is a junction/symlink -> exit 1, task not registered, target untouched' ($code -eq 1 -and $out -match 'junction or symlink' -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json')) -and @(Get-ChildItem -LiteralPath $target -Force).Count -eq 0) "exit $code $out"
    [IO.Directory]::Delete($gdir)
    Inst; $out = $script:o; $code = $script:c
    Check 'T4 fresh install after cleanup -> exit 0' ($code -eq 0 -and (Test-Path -LiteralPath $copy)) "exit $code $out"
    if ($isWin) {
        # owner/ACL branches: a pre-existing folder with only leak-guard.ps1 that inherits its ACL, then one that grants Users Write
        $a = Get-DirAccess $gdir; $a.SetAccessRuleProtection($false, $true); Set-DirAccess $gdir $a
        [IO.File]::Delete((Join-Path $sched 'task.json'))
        Inst; $out = $script:o; $code = $script:c
        Check 'T5 existing folder inheriting its ACL -> exit 1, task not registered' ($code -eq 1 -and $out -match 'inherits permissions' -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
        $a = Get-DirAccess $gdir; $a.SetAccessRuleProtection($true, $true)
        $a.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((New-Object Security.Principal.SecurityIdentifier('S-1-5-32-545')), 'Write', 'ContainerInherit,ObjectInherit', 'None', 'Allow')))
        Set-DirAccess $gdir $a
        Inst; $out = $script:o; $code = $script:c
        Check 'T6 existing folder granting Users Write -> exit 1, task not registered' ($code -eq 1 -and $out -match 'grants write access' -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
    }
    else { Write-Output 'SKIP T5-T6 owner/ACL checks (non-Windows)' }
    Remove-Item -LiteralPath $gdir -Recurse -Force
    # re-install whose owner check after the copy fails (seam): the earlier task is removed, the copy and its folder are deleted before the exit
    Inst
    $hadTask = Test-Path -LiteralPath (Join-Path $sched 'task.json')
    [IO.File]::WriteAllText((Join-Path $gdir 'guard.log'), "x`n", $utf8)
    $env:RYZHUK_SELFTEST_UNTRUSTED_COPY = '1'
    Inst; $out = $script:o; $code = $script:c
    Remove-Item Env:\RYZHUK_SELFTEST_UNTRUSTED_COPY
    Check 'R1 re-install, owner check after the copy fails -> exit 1, folder deleted, earlier task removed' ($hadTask -and $code -eq 1 -and $out -match 'after the copy' -and -not (Test-Path -LiteralPath $gdir) -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
    Inst; $out = $script:o; $code = $script:c
    Check 'T7 install again before uninstall -> exit 0, task present' ($code -eq 0 -and (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
    # second refusal path (re-check after the folder is created, seam): the owner deleted the folder, the earlier task is still registered
    Remove-Item -LiteralPath $gdir -Recurse -Force
    $hadTask = Test-Path -LiteralPath (Join-Path $sched 'task.json')
    $env:RYZHUK_SELFTEST_UNTRUSTED_FOLDER = '1'
    Inst; $out = $script:o; $code = $script:c
    Remove-Item Env:\RYZHUK_SELFTEST_UNTRUSTED_FOLDER
    Check 'T8 re-install, re-check after the folder is created fails -> exit 1, earlier task unregistered' ($hadTask -and $code -eq 1 -and $out -match 'self-test folder' -and $out -match 'unregistered' -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
    Inst; $out = $script:o; $code = $script:c
    Check 'T8 install after the refusal -> exit 0, task present' ($code -eq 0 -and (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"

    # ---- the earlier SYSTEM task cannot be removed (seam: the fake Unregister does nothing, like a non-terminating scheduler error)
    $instText = [IO.File]::ReadAllText($installer, $utf8)
    Check 'S2 real Unregister-/Register-ScheduledTask pass -ErrorAction Stop' ($instText -cmatch '(?m)\{ param\(\[string\]\$name\) Unregister-ScheduledTask [^\r\n]*-ErrorAction Stop' -and $instText -cmatch '(?m)\[void\]\(Register-ScheduledTask [^\r\n]*-ErrorAction Stop')
    $env:RYZHUK_SELFTEST_UNREGISTER_FAILS = '1'
    Inst; $out = $script:o; $code = $script:c
    Check 'U1 re-install, earlier task cannot be removed -> exit 1, task kept, no unregistered claim' ($code -eq 1 -and (Test-Path -LiteralPath (Join-Path $sched 'task.json')) -and $out -match 'could NOT be removed' -and $out -notmatch 'unregistered' -and $out -notmatch 'registered: SYSTEM') "exit $code $out"
    $env:RYZHUK_SELFTEST_UNTRUSTED_COPY = '1'
    Inst; $out = $script:o; $code = $script:c
    Remove-Item Env:\RYZHUK_SELFTEST_UNTRUSTED_COPY
    Check 'U2 cannot remove + failing post-copy check -> exit 1, task kept, folder and copy NOT deleted' ($code -eq 1 -and (Test-Path -LiteralPath (Join-Path $sched 'task.json')) -and (Test-Path -LiteralPath $copy) -and $out -notmatch 'after the copy' -and $out -notmatch 'unregistered' -and $out -notmatch 'removed\)') "exit $code $out"
    Inst -Uninstall; $out = $script:o; $code = $script:c
    Remove-Item Env:\RYZHUK_SELFTEST_UNREGISTER_FAILS
    Check 'U3 -Uninstall, task cannot be removed -> exit 1, task kept, no Removed' ($code -eq 1 -and (Test-Path -LiteralPath (Join-Path $sched 'task.json')) -and $out -match 'could NOT be removed' -and $out -cnotmatch 'Removed') "exit $code $out"

    Inst -Uninstall; $out = $script:o; $code = $script:c
    Check 'C6 -Uninstall removes the task' ($code -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
    # an installer copy without leak-guard.ps1 next to it still removes the earlier task first (and says so)
    Inst; $code = $script:c
    $hadTask = ($code -eq 0 -and (Test-Path -LiteralPath (Join-Path $sched 'task.json')))
    $lonely = Join-Path $tmpRoot 'lonely'
    New-Item -ItemType Directory -Path $lonely -Force | Out-Null
    Copy-Item -LiteralPath $installer -Destination $lonely
    $savedInstaller = $installer; $installer = Join-Path $lonely 'install-leak-guard.ps1'
    Inst; $out = $script:o; $code = $script:c
    $installer = $savedInstaller
    Check 'L1 installer without leak-guard.ps1 -> exit 2, earlier task unregistered' ($hadTask -and $code -eq 2 -and $out -match 'not found' -and $out -match 'unregistered' -and -not (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
    $env:RYZHUK_SELFTEST_ELEVATED = '0'
    [IO.File]::WriteAllText((Join-Path $sched 'task.json'), '{"Name":"RyzhukLeakGuard"}', $utf8)
    Inst -Uninstall; $out = $script:o; $code = $script:c
    Check 'C5 -Uninstall not elevated -> exit 2, task kept' ($code -eq 2 -and (Test-Path -LiteralPath (Join-Path $sched 'task.json'))) "exit $code $out"
}
finally {
    Remove-Item Env:\RYZHUK_SELFTEST, Env:\RYZHUK_SCHEDULER_FAKE_DIR, Env:\RYZHUK_SELFTEST_ELEVATED, Env:\RYZHUK_SELFTEST_UNTRUSTED_FOLDER, Env:\RYZHUK_SELFTEST_UNTRUSTED_COPY, Env:\RYZHUK_SELFTEST_UNREGISTER_FAILS -ErrorAction SilentlyContinue
    if ($isWin -and (Test-Path -LiteralPath $tmpRoot)) {
        # the installer protected the fake folder: the owner (this user) re-grants itself before cleanup
        foreach ($p in @(Get-ChildItem -LiteralPath $tmpRoot -Recurse -Force -Directory | Select-Object -ExpandProperty FullName)) {
            try { $a = Get-DirAccess $p; $a.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule([Security.Principal.WindowsIdentity]::GetCurrent().User, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))); Set-DirAccess $p $a } catch { }
        }
    }
    if (Test-Path -LiteralPath $tmpRoot) { Remove-Item -LiteralPath $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "leak-guard-selftest: $($script:fails) FAIL"; exit 1 }
Write-Output 'leak-guard-selftest: all PASS'
exit 0
