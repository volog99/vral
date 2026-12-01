#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Builds (and only with -Register registers) the single external scheduled task "RyzhukRzWatchdog" that runs
  `python -I <scripts/rz> watchdog` at logon and then every -IntervalMinutes: rz answers -> nothing; else restart rz,
  at most 3 times per hour (liveness.watchdog_once). Registration needs the owner's consent: the default only prints.
.USAGE
  powershell -NoProfile -File scripts/rz/register-watchdog.ps1 -Python <abs python.exe> [-RzDir <abs scripts/rz>]
      [-IntervalMinutes 2] [-OutFile <xml path>] [-Register]
  Default (no -Register): prints the task XML, changes nothing. -OutFile also writes it (UTF-16 with BOM, as schtasks
  /XML expects). -Register: schtasks /Create /TN RyzhukRzWatchdog /XML <file> /F (per-user, interactive, least
  privilege; MultipleInstancesPolicy IgnoreNew, RestartOnFailure PT1M x3, ExecutionTimeLimit PT0S).
  Exit: 0 ok, 1 the scheduler refused or failed, 2 usage (bad path, interval 1..60, extra argument, not Windows).
  Tests only: -SchtasksExe <fake> is honoured only with RYZHUK_SELFTEST=1 (scripts/tests/rz-watchdog-register-selftest.ps1).
#>
param(
    [string]$Python = '',
    [string]$RzDir = '',
    [string]$IntervalMinutes = '2',
    [string]$OutFile = '',
    [switch]$Register,
    [string]$SchtasksExe = ''
)

$ErrorActionPreference = 'Stop'
$TaskName = 'RyzhukRzWatchdog'
$Ns = 'http://schemas.microsoft.com/windows/2004/02/mit/task'

function Usage([string]$why) { Write-Output "USO: $why"; exit 2 }
function Fail([string]$why) { Write-Output "FAIL: $why"; exit 1 }

function Test-SafeText([string]$s) {
    foreach ($c in $s.ToCharArray()) {
        if ([char]::IsControl($c) -or $c -eq [char]34) { return $false }
    }
    return $true
}

function Resolve-Abs([string]$p, [string]$what, [bool]$dir) {
    if ($p -eq '' -or -not (Test-SafeText $p)) { Usage "$what vuoto o con caratteri non ammessi" }
    if (-not [IO.Path]::IsPathRooted($p) -or $p.StartsWith('\\')) { Usage "$what deve essere un percorso assoluto locale" }
    try { $full = [IO.Path]::GetFullPath($p) } catch { Usage "$what non valido" }
    $type = 'Leaf'
    if ($dir) { $type = 'Container' }
    if (-not (Test-Path -LiteralPath $full -PathType $type)) { Usage "$what inesistente: $full" }
    $item = Get-Item -LiteralPath $full -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { Usage "$what e un reparse point" }
    return $full.TrimEnd('\')
}

# plain script (no [Parameter()]): no common parameters, and anything unknown lands in $args
if ($args.Count -gt 0) { Usage ('argomento in piu: ' + ($args -join ' ')) }
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { Usage 'serve Windows' }
if ($IntervalMinutes -notmatch '\A[0-9]{1,2}\z') { Usage 'IntervalMinutes deve essere un intero 1..60' }
$minutes = [int]$IntervalMinutes
if ($minutes -lt 1 -or $minutes -gt 60) { Usage 'IntervalMinutes deve essere un intero 1..60' }
$py = Resolve-Abs $Python 'Python' $false
if ($RzDir -eq '') { $RzDir = $PSScriptRoot }
$rz = Resolve-Abs $RzDir 'RzDir' $true
if (-not (Test-Path -LiteralPath (Join-Path $rz '__main__.py') -PathType Leaf)) { Usage "RzDir senza __main__.py: $rz" }
# the watchdog must run the main checkout or a pinned copy, never a task worktree (it changes and is deleted at close):
# refuse a \.claude\worktrees\ segment and any ancestor holding a .git FILE (the marker of a linked git worktree)
if ($rz -match '(?i)\\\.claude\\worktrees(\\|$)') { Usage "RzDir dentro un worktree (.claude\worktrees): usa il checkout main o una copia fissa: $rz" }
$up = $rz
while ($up) {
    if (Test-Path -LiteralPath (Join-Path $up '.git') -PathType Leaf) { Usage "RzDir dentro un worktree git (file .git in $up): usa il checkout main o una copia fissa" }
    $up = [IO.Path]::GetDirectoryName($up)  # null at the drive root
}
$fake = ''
if ($SchtasksExe -ne '') {
    if ($env:RYZHUK_SELFTEST -ne '1') { Usage 'SchtasksExe solo nei test (RYZHUK_SELFTEST=1)' }
    $fake = Resolve-Abs $SchtasksExe 'SchtasksExe' $false
}

# ---- the task definition, built as an XML document (values go through InnerText: escaped, never concatenated)
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$doc = New-Object Xml.XmlDocument
[void]$doc.AppendChild($doc.CreateXmlDeclaration('1.0', 'UTF-16', $null))
$task = $doc.CreateElement('Task', $Ns)
$task.SetAttribute('version', '1.2')
[void]$doc.AppendChild($task)
function Add([Xml.XmlElement]$parent, [string]$name, [string]$text = $null) {
    $e = $doc.CreateElement($name, $Ns)
    if ($null -ne $text -and $text -ne '') { $e.InnerText = $text }
    [void]$parent.AppendChild($e)
    return $e
}
$ri = Add $task 'RegistrationInfo'
[void](Add $ri 'Description' 'rz watchdog (process v2): restarts the rz daemon when it does not answer, max 3 per hour')
$tr = Add $task 'Triggers'
$lt = Add $tr 'LogonTrigger'
[void](Add $lt 'Enabled' 'true')
[void](Add $lt 'UserId' $user)
$rep = Add $lt 'Repetition'
[void](Add $rep 'Interval' ('PT{0}M' -f $minutes))
[void](Add $rep 'StopAtDurationEnd' 'false')
$pr = Add (Add $task 'Principals') 'Principal'
$pr.SetAttribute('id', 'Author')
[void](Add $pr 'UserId' $user)
[void](Add $pr 'LogonType' 'InteractiveToken')
[void](Add $pr 'RunLevel' 'LeastPrivilege')
$st = Add $task 'Settings'
[void](Add $st 'MultipleInstancesPolicy' 'IgnoreNew')
[void](Add $st 'DisallowStartIfOnBatteries' 'false')
[void](Add $st 'StopIfGoingOnBatteries' 'false')
[void](Add $st 'StartWhenAvailable' 'true')
[void](Add $st 'ExecutionTimeLimit' 'PT0S')
$rf = Add $st 'RestartOnFailure'
[void](Add $rf 'Interval' 'PT1M')
[void](Add $rf 'Count' '3')
[void](Add $st 'Enabled' 'true')
$ac = Add $task 'Actions'
$ac.SetAttribute('Context', 'Author')
$ex = Add $ac 'Exec'
[void](Add $ex 'Command' $py)
[void](Add $ex 'Arguments' ('-I "{0}" watchdog' -f $rz))
[void](Add $ex 'WorkingDirectory' $rz)

$sw = New-Object IO.StringWriter
$doc.Save($sw)
$xml = $sw.ToString()

$target = ''
if ($OutFile -ne '') {
    if (-not (Test-SafeText $OutFile) -or -not [IO.Path]::IsPathRooted($OutFile)) { Usage 'OutFile deve essere un percorso assoluto' }
    $target = [IO.Path]::GetFullPath($OutFile)
    if (Test-Path -LiteralPath $target -PathType Container) { Usage "OutFile e una cartella: $target" }
    $parent = [IO.Path]::GetDirectoryName($target)  # Split-Path -LiteralPath -Parent is ambiguous on 5.1
    if (-not (Test-Path -LiteralPath $parent -PathType Container)) { Usage "cartella di OutFile inesistente: $parent" }
    [IO.File]::WriteAllText($target, $xml, (New-Object Text.UnicodeEncoding($false, $true)))
    Write-Output "wrote $target"
}

if (-not $Register) {
    Write-Output $xml
    Write-Output "Dry run: scheduled task $TaskName NOT registered (add -Register with the owner's consent)."
    exit 0
}

if ($target -eq '') {
    $target = Join-Path ([IO.Path]::GetTempPath()) ('rz-watchdog-' + [Guid]::NewGuid().ToString('N') + '.xml')
    [IO.File]::WriteAllText($target, $xml, (New-Object Text.UnicodeEncoding($false, $true)))
}
$exe = $fake
if ($exe -eq '') { $exe = Join-Path ([Environment]::SystemDirectory) 'schtasks.exe' }  # not $env:SystemRoot (spoofable)
$ErrorActionPreference = 'Continue'
$out = & $exe '/Create' '/TN' $TaskName '/XML' $target '/F'
$rc = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
if ($rc -ne 0) { Fail ("schtasks rc=$rc " + (($out | Select-Object -Last 1) -join '')) }
Write-Output "registered $TaskName (every $minutes min after logon)"
exit 0
