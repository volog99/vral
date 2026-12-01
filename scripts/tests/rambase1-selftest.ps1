# RAMBASE1 self-test (throwaway dirs under %TEMP% only): the "RAM baseline" step of close-flow.ps1.
# Fake tool scripts live in a fake -Sessions dir; a fake dotnet.cmd on PATH logs its arguments; the free-RAM value is
# injected through the test-only seam RYZHUK_RAMBASE_FREE_MB. The real ram_trim.py and the real dotnet are never run.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("rambase1-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$fail = 0
function Check([string]$n, [bool]$ok) { if ($ok) { Write-Output "PASS $n" } else { Write-Output "FAIL $n"; $script:fail++ } }
$origPath = $env:PATH
try {
    $ErrorActionPreference = 'Continue'
    $ps = (Get-Command powershell -CommandType Application | Select-Object -First 1).Source
    $pyDir = Split-Path -Parent ((Get-Command python -CommandType Application | Select-Object -First 1).Source)
    $gitDir = Split-Path -Parent ((Get-Command git -CommandType Application | Select-Object -First 1).Source)
    $sess = Join-Path $tmp 'sess'; New-Item -ItemType Directory -Path $sess | Out-Null
    $realSess = Join-Path $env:USERPROFILE '.claude\tools\sessions'
    Copy-Item (Join-Path $realSess 'stato.py') $sess
    foreach ($n in 'pulitore', 'ram_extra', 'ram_trim', 'postino') {
        Set-Content -LiteralPath (Join-Path $sess "$n.py") -Value "import sys,os`nopen(os.path.join(os.path.dirname(os.path.abspath(__file__)),'calls.log'),'a').write('$n '+' '.join(sys.argv[1:])+'\n')"
    }
    $env:RYZHUK_STATO_DIR = $sess
    $rp = Join-Path $tmp 'repo'; New-Item -ItemType Directory -Path "$rp\scripts" | Out-Null
    Set-Content -LiteralPath "$rp\scripts\verify.ps1" -Value "param([switch]`$SkipIfGated); exit 0"
    Set-Content -LiteralPath "$rp\scripts\cloud-merge.ps1" -Value "param([switch]`$SyncOnly); exit 0"
    git -C $rp init -q -b main 2>$null; git -C $rp config user.email t@t; git -C $rp config user.name t
    git -C $rp add -A; git -C $rp commit -qm base
    & python -I (Join-Path $sess 'stato.py') init | Out-Null
    & python -I (Join-Path $sess 'stato.py') add ZZ1 | Out-Null
    & python -I (Join-Path $sess 'stato.py') advance ZZ1 --to unita | Out-Null
    # fake dotnet on PATH (logs its arguments)
    $fakeBin = Join-Path $tmp 'fakebin'; New-Item -ItemType Directory -Path $fakeBin | Out-Null
    Set-Content -LiteralPath (Join-Path $fakeBin 'dotnet.cmd') -Value "@echo dotnet %*>>`"%~dp0dotnet.log`"" -Encoding ASCII
    $cf = Join-Path $repo 'scripts/close-flow.ps1'
    $callsLog = Join-Path $sess 'calls.log'; $dotnetLog = Join-Path $fakeBin 'dotnet.log'
    function Reset { Remove-Item -LiteralPath $callsLog, $dotnetLog -ErrorAction SilentlyContinue }
    function Run([string[]]$extra) {
        Reset
        $o = & $ps -NoProfile -File $cf ZZ1 -Repo $rp -Sessions $sess @extra 2>&1 | ForEach-Object { "$_" }
        [pscustomobject]@{ Out = ($o -join "`n"); Rc = $LASTEXITCODE }
    }
    $env:PATH = "$fakeBin;$origPath"
    Remove-Item Env:RYZHUK_RAMBASE_FREE_MB -ErrorAction SilentlyContinue

    # criterion 4: dry-run
    $r = Run @('-DryRun', '-RamTargetMB', '4200')
    Check 'c4 dry-run prints WOULD ram baseline (target 4200 MB)' ($r.Out -match '(?m)^WOULD ram baseline \(target 4200 MB\)$')
    Check 'c4 dry-run runs nothing (no ram_trim, no dotnet)' ($r.Rc -eq 0 -and -not (Test-Path $dotnetLog) -and -not (Test-Path $callsLog))
    $r = Run @('-DryRun')
    Check 'c2 default target is 3900' ($r.Out -match '(?m)^WOULD ram baseline \(target 3900 MB\)$')
    $r = Run @('-DryRun', '-RamTargetMB', '65536')
    Check 'c2 upper bound 65536 accepted' ($r.Rc -eq 0)

    # criterion 1a/1b/1d + 3: OK
    $env:RYZHUK_RAMBASE_FREE_MB = '5000'
    $r = Run @()
    $lines = @($r.Out -split "`n" | Where-Object { $_ -match '^RAM BASELINE ' })
    Check 'c1d OK line exact' ($lines.Count -eq 1 -and $lines[0] -eq 'RAM BASELINE OK 5000 MB >= 3900 MB')
    Check 'c3 OK exit 0 and close completes' ($r.Rc -eq 0 -and $r.Out -match 'CLOSE-FLOW OK ZZ1')
    Check 'c1a dotnet build-server shutdown called' ((Test-Path $dotnetLog) -and ((Get-Content $dotnetLog -Raw) -match 'dotnet build-server shutdown'))
    $calls = @(Get-Content $callsLog)
    $ie = [array]::FindIndex($calls, [Predicate[string]] { param($s) $s -like 'ram_extra*' })
    $it = [array]::FindIndex($calls, [Predicate[string]] { param($s) $s -eq 'ram_trim --apply' })
    $ip = [array]::FindIndex($calls, [Predicate[string]] { param($s) $s -like 'postino*' })
    Check 'c1b ram_trim --apply runs between ram_extra and postino' ($ie -ge 0 -and $it -gt $ie -and $ip -gt $it)
    Check 'c1d OK prints no process list' (@($r.Out -split "`n" | Where-Object { $_ -match '^  \S+ \d+ \d+\s*$' }).Count -eq 0)

    # criterion 1d + 3: LOW, custom target
    $env:RYZHUK_RAMBASE_FREE_MB = '1234'
    $r = Run @('-RamTargetMB', '3900')
    $lines = @($r.Out -split "`n" | Where-Object { $_ -match '^RAM BASELINE ' })
    Check 'c1d LOW line exact' ($lines.Count -eq 1 -and $lines[0] -eq 'RAM BASELINE LOW 1234 MB < 3900 MB')
    $procLines = @($r.Out -split "`n" | Where-Object { $_ -match '^  \S+ \d+ \d+\s*$' })
    Check 'c1d LOW lists top 5 processes as "  name pid MB"' ($procLines.Count -eq 5)
    Check 'c3 LOW exit stays 0 and close completes' ($r.Rc -eq 0 -and $r.Out -match 'CLOSE-FLOW OK ZZ1')
    $env:RYZHUK_RAMBASE_FREE_MB = '4000'
    $r = Run @('-RamTargetMB', '4000')
    Check 'c1d equal to target is OK' ($r.Out -match '(?m)^RAM BASELINE OK 4000 MB >= 4000 MB$')

    # fix round 1 (1): unreadable free RAM is a NOTE, never a false "LOW 0 MB"
    $env:RYZHUK_RAMBASE_FREE_MB = 'unreadable'
    $r = Run @()
    Check 'fr1 unreadable free RAM: NOTE, no OK/LOW line, exit 0, close completes' ($r.Rc -eq 0 -and $r.Out -match 'NOTE free RAM unreadable' -and $r.Out -notmatch '(?m)^RAM BASELINE ' -and $r.Out -match 'CLOSE-FLOW OK ZZ1')

    # fix round 1 (2): failing ram_trim and failing dotnet are ignored with a NOTE
    $env:RYZHUK_RAMBASE_FREE_MB = '5000'
    $trimPath = Join-Path $sess 'ram_trim.py'; $dnPath = Join-Path $fakeBin 'dotnet.cmd'
    $okTrim = Get-Content -LiteralPath $trimPath -Raw; $okDn = Get-Content -LiteralPath $dnPath -Raw
    Set-Content -LiteralPath $trimPath -Value ($okTrim + "`nsys.exit(3)`n")
    Set-Content -LiteralPath $dnPath -Value ($okDn + "`r`n@exit /b 7") -Encoding ASCII
    $r = Run @()
    Set-Content -LiteralPath $trimPath -Value $okTrim
    Set-Content -LiteralPath $dnPath -Value $okDn -Encoding ASCII
    Check 'fr2 failing dotnet and ram_trim: NOTE lines, exit 0, CLOSE-FLOW OK, OK line still printed' ($r.Rc -eq 0 -and $r.Out -match 'NOTE dotnet build-server shutdown exit 7' -and $r.Out -match 'NOTE ram_trim\.py --apply exit non-zero' -and $r.Out -match 'CLOSE-FLOW OK ZZ1' -and $r.Out -match '(?m)^RAM BASELINE OK 5000 MB')

    # fix round 1 (3): real measurement (seam unset), shutdown/trim still stubbed
    Remove-Item Env:RYZHUK_RAMBASE_FREE_MB -ErrorAction SilentlyContinue
    $r = Run @()
    $m = [regex]::Match($r.Out, '(?m)^RAM BASELINE (OK|LOW) (\d+) MB (>=|<) 3900 MB\s*$')
    $ownKb = $null
    try { $ownKb = (Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop).FreePhysicalMemory } catch { $ownKb = $null }
    $ownOk = ($null -ne $ownKb -and [long]$ownKb -gt 0)
    $lineOk = ($m.Success -and [long]$m.Groups[2].Value -gt 0)
    $noteOnly = ($r.Out -match 'NOTE free RAM unreadable')
    # when the test's own read succeeds the product must measure too: the NOTE is accepted only if the test's read also fails
    Check 'fr3 real measurement: own read ok -> OK/LOW line > 0 and no NOTE; own read failed -> NOTE accepted; exit 0' ($r.Rc -eq 0 -and $(if ($ownOk) { $lineOk -and -not $noteOnly } else { $lineOk -or $noteOnly }))
    Check 'fr3 real measurement never prints LOW 0 MB' ($r.Out -notmatch 'LOW 0 MB')

    $env:RYZHUK_RAMBASE_FREE_MB = '4000'

    # criterion 2: bad -RamTargetMB values
    foreach ($bad in '0', '-5', '65537', 'abc', '1.5', '99999999999', '1e3', ' ') {
        $r = Run @('-RamTargetMB', $bad)
        Check "c2 bad -RamTargetMB '$bad' exits 2 before running anything" ($r.Rc -eq 2 -and -not (Test-Path $callsLog) -and -not (Test-Path $dotnetLog))
    }

    # criterion 1a: missing dotnet prints NOTE and continues
    $env:PATH = "$pyDir;$gitDir;$env:SystemRoot\System32"
    $haveDotnet = [bool](Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue)
    Check 'precondition: dotnet absent from restricted PATH' (-not $haveDotnet)
    $r = Run @()
    $env:PATH = "$fakeBin;$origPath"
    Check 'c1a missing dotnet: NOTE, ram_trim still runs, exit 0' ($r.Rc -eq 0 -and $r.Out -match 'NOTE.*dotnet' -and (Test-Path $callsLog) -and ((Get-Content $callsLog -Raw) -match 'ram_trim --apply') -and $r.Out -match 'RAM BASELINE LOW 4000 MB < 3900 MB|RAM BASELINE OK 4000 MB >= 3900 MB')

    # criterion 5: missing ram_trim.py detected by the tools check
    Rename-Item -LiteralPath (Join-Path $sess 'ram_trim.py') 'ram_trim.py.off'
    $r = Run @()
    Rename-Item -LiteralPath (Join-Path $sess 'ram_trim.py.off') 'ram_trim.py'
    Check 'c5 missing ram_trim.py exits 2' ($r.Rc -eq 2 -and $r.Out -match 'missing ram_trim\.py')

    # criterion 6: header documents the step and parameter
    $head = (Get-Content -LiteralPath $cf -TotalCount 30) -join "`n"
    Check 'c6 header documents ram_trim and -RamTargetMB' ($head -match 'ram_trim\.py' -and $head -match '-RamTargetMB')
}
finally {
    $env:PATH = $origPath
    Remove-Item Env:RYZHUK_RAMBASE_FREE_MB -ErrorAction SilentlyContinue
    Remove-Item Env:RYZHUK_STATO_DIR -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
if ($fail) { Write-Output "RAMBASE1 SELFTEST FAIL ($fail)"; exit 1 }
Write-Output 'RAMBASE1 SELFTEST OK'
