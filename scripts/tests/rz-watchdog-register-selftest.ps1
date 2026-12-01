#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Self-test of scripts/rz/register-watchdog.ps1. Works ONLY under a throwaway %TEMP% dir; the real Task Scheduler is
  never touched: -Register always goes to a fake schtasks (.cmd that logs its arguments) with RYZHUK_SELFTEST=1.
  Prints PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$script = Join-Path (Split-Path $PSScriptRoot -Parent) 'rz\register-watchdog.ps1'
$ps = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('rz-wd-st-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$uni = [string][char]0x00FC + [char]0x043F

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    $mark = 'FAIL'
    if ($ok) { $mark = 'PASS' }
    $tail = ''
    if (-not $ok -and $detail) { $tail = " -- $detail" }
    Write-Output "$mark $name$tail"
}
function Run([string[]]$a, [string]$selftest = '') {
    $old = $env:RYZHUK_SELFTEST
    $env:RYZHUK_SELFTEST = $selftest
    $ErrorActionPreference = 'Continue'
    try { $out = & $ps -NoProfile -File $script @a 2>&1 | ForEach-Object { [string]$_ } }
    finally { $ErrorActionPreference = 'Stop'; $env:RYZHUK_SELFTEST = $old }
    return [pscustomobject]@{ Rc = $LASTEXITCODE; Out = ($out -join "`n") }
}

try {
    # throwaway layout: fake python, fake rz dir (non-ASCII, & and ' in the name), fake schtasks
    $rz = Join-Path $tmp ("rz a&b'" + $uni)
    New-Item -ItemType Directory -Force -Path $rz | Out-Null
    [IO.File]::WriteAllText((Join-Path $rz '__main__.py'), "# fake`r`n", (New-Object Text.UTF8Encoding($true)))
    $py = Join-Path $tmp 'python.exe'
    [IO.File]::WriteAllBytes($py, [byte[]](0x4D, 0x5A))
    $log = Join-Path $tmp 'schtasks.log'
    $fake = Join-Path $tmp 'schtasks-ok.cmd'
    [IO.File]::WriteAllText($fake, "@echo %* > `"$log`"`r`n@exit /b 0`r`n", (New-Object Text.ASCIIEncoding))
    $bad = Join-Path $tmp 'schtasks-bad.cmd'
    [IO.File]::WriteAllText($bad, "@echo ERROR: access denied`r`n@exit /b 1`r`n", (New-Object Text.ASCIIEncoding))
    $base = @('-Python', $py, '-RzDir', $rz)

    # W1 production default: prints the definition, registers nothing
    $r = Run ($base + @('-SchtasksExe', $fake)) '1'
    Check 'W1 default prints XML and does not register' ($r.Rc -eq 0 -and $r.Out -match 'NOT registered' -and -not (Test-Path -LiteralPath $log)) $r.Out
    Check 'W1 XML has the required settings' ($r.Out -match '<MultipleInstancesPolicy>IgnoreNew<' -and $r.Out -match '<Interval>PT1M<' -and $r.Out -match '<Interval>PT2M<' -and $r.Out -match '<LogonTrigger>' -and $r.Out -match '<ExecutionTimeLimit>PT0S<' -and $r.Out -match '<RunLevel>LeastPrivilege<')

    # W2 OutFile: UTF-16 LE with BOM, parses, values escaped (non-ASCII, &, ')
    $xmlPath = Join-Path $tmp ('task ' + $uni + '.xml')
    $r = Run ($base + @('-OutFile', $xmlPath, '-IntervalMinutes', '5'))
    if (-not (Test-Path -LiteralPath $xmlPath)) { Check 'W2 OutFile written' $false ("rc=$($r.Rc) " + $r.Out); throw 'W2 aborted' }
    $bytes = [IO.File]::ReadAllBytes($xmlPath)
    Check 'W2 OutFile is UTF-16 LE with BOM' ($r.Rc -eq 0 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE) $r.Out
    $x = New-Object Xml.XmlDocument
    $x.Load($xmlPath)
    $nsm = New-Object Xml.XmlNamespaceManager($x.NameTable)
    $nsm.AddNamespace('t', 'http://schemas.microsoft.com/windows/2004/02/mit/task')
    $args1 = $x.SelectSingleNode('//t:Exec/t:Arguments', $nsm).InnerText
    Check 'W2 Arguments carry the rz dir verbatim' ($args1 -ceq ('-I "' + $rz + '" watchdog')) $args1
    Check 'W2 interval honoured' ($x.SelectSingleNode('//t:Repetition/t:Interval', $nsm).InnerText -eq 'PT5M')

    # W3 hostile arguments: usage exit 2, nothing registered
    $cases = @(
        @('malformed interval', @('-IntervalMinutes', 'abc')),
        @('interval 0', @('-IntervalMinutes', '0')),
        @('interval oversize', @('-IntervalMinutes', '61')),
        @('interval very long', @('-IntervalMinutes', ('9' * 5000))),
        @('extra argument', @('extra')),
        @('relative python', @('-Python', 'python.exe')),
        @('missing python', @('-Python', (Join-Path $tmp 'nope.exe'))),
        @('rz dir is a file', @('-RzDir', $py)),
        @('rz dir without __main__', @('-RzDir', $tmp)),
        @('UNC python', @('-Python', '\\server\share\python.exe')),
        @('OutFile is a directory', @('-OutFile', $tmp)),
        @('OutFile relative', @('-OutFile', 'x.xml')),
        @('SchtasksExe outside selftest', @('-SchtasksExe', $fake, '-Register'))
    )
    foreach ($c in $cases) {
        $a = @('-Python', $py, '-RzDir', $rz) + $c[1]
        if ($c[0] -eq 'relative python' -or $c[0] -eq 'missing python' -or $c[0] -eq 'UNC python') { $a = $c[1] + @('-RzDir', $rz) }
        if ($c[0] -eq 'rz dir is a file' -or $c[0] -eq 'rz dir without __main__') { $a = @('-Python', $py) + $c[1] }
        $r = Run $a
        Check ("W3 usage: " + $c[0]) ($r.Rc -eq 2 -and -not (Test-Path -LiteralPath $log)) ("rc=$($r.Rc) " + $r.Out)
    }
    # W5 RzDir inside a git worktree (.claude\worktrees segment, or a linked worktree marked by a .git FILE): refused
    $wtRz = Join-Path $tmp ('repo\.claude\worktrees\t-' + $uni + '\scripts\rz')
    New-Item -ItemType Directory -Force -Path $wtRz | Out-Null
    [IO.File]::WriteAllText((Join-Path $wtRz '__main__.py'), "# fake`r`n", (New-Object Text.UTF8Encoding($false)))
    $r = Run @('-Python', $py, '-RzDir', $wtRz)
    Check 'W5 RzDir under .claude\worktrees refused' ($r.Rc -eq 2 -and $r.Out -match 'worktree') ("rc=$($r.Rc) " + $r.Out)
    $r = Run @('-Python', $py, '-RzDir', ($wtRz -replace '\\\.claude\\', '\.CLAUDE\'))
    Check 'W5 worktree check is case-insensitive' ($r.Rc -eq 2 -and $r.Out -match 'worktree') ("rc=$($r.Rc) " + $r.Out)
    $linked = Join-Path $tmp ('linked ' + $uni)
    $linkedRz = Join-Path $linked 'scripts\rz'
    New-Item -ItemType Directory -Force -Path $linkedRz | Out-Null
    [IO.File]::WriteAllText((Join-Path $linkedRz '__main__.py'), "# fake`r`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $linked '.git'), "gitdir: C:/x/.git/worktrees/y`n", (New-Object Text.UTF8Encoding($false)))
    $r = Run @('-Python', $py, '-RzDir', $linkedRz)
    Check 'W5 RzDir in a linked worktree (.git file) refused' ($r.Rc -eq 2 -and $r.Out -match 'worktree') ("rc=$($r.Rc) " + $r.Out)
    $mainRz = Join-Path $tmp 'main\scripts\rz'
    New-Item -ItemType Directory -Force -Path (Join-Path $tmp 'main\.git') | Out-Null
    New-Item -ItemType Directory -Force -Path $mainRz | Out-Null
    [IO.File]::WriteAllText((Join-Path $mainRz '__main__.py'), "# fake`r`n", (New-Object Text.UTF8Encoding($false)))
    $r = Run @('-Python', $py, '-RzDir', $mainRz)
    Check 'W5 RzDir in a main checkout (.git dir) accepted' ($r.Rc -eq 0) ("rc=$($r.Rc) " + $r.Out)

    $r = Run @('-Python', $py, '-Python', $py)
    Check 'W3 duplicate parameter refused' ($r.Rc -ne 0 -and -not (Test-Path -LiteralPath $log)) ("rc=$($r.Rc)")

    # W4 -Register through the fake scheduler: argument array, task name, /F
    $r = Run ($base + @('-Register', '-SchtasksExe', $fake, '-OutFile', $xmlPath)) '1'
    $logged = ''
    if (Test-Path -LiteralPath $log) { $logged = [IO.File]::ReadAllText($log) }
    Check 'W4 register calls schtasks /Create /TN RyzhukRzWatchdog /XML /F' ($r.Rc -eq 0 -and $logged -match '/Create /TN RyzhukRzWatchdog /XML' -and $logged -match '/F') ("rc=$($r.Rc) $logged $($r.Out)")
    $r = Run ($base + @('-Register', '-SchtasksExe', $bad)) '1'
    Check 'W4 scheduler failure exits 1' ($r.Rc -eq 1 -and $r.Out -match 'schtasks rc=1') ("rc=$($r.Rc) $($r.Out)")
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
}
if ($script:fails -gt 0) { Write-Output "FAILED: $script:fails"; exit 1 }
Write-Output 'ALL PASS'
exit 0
