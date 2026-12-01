<#
.SYNOPSIS
  Orchestrator of the owner-PC acceptance run (COLLAUDO1): phases 0..5 of docs/superpowers/plans/2026-11-28-collaudo-pc.md.

.DESCRIPTION
  0 preparation (versions, disk, RAM; changes nothing) | 1 full gate scripts/verify.ps1 (output to a file, never to the console)
  2 every scripts/tests/*selftest*.ps1 plus the rz Python tests | 3 browser smoke of the panel | 4 owner tour on a fake-data host
  5 report. The report <Uscita>/rapporto.md is always written at the end, also when only some phases ran (the others show SALTATA).
  Every child runs one at a time with a timeout; only the PID the script started is stopped (with its own children). The real
  data dir is never used: the tour and the smoke start their own host on a throwaway dir.
  Exit code: 0 every phase that ran is VA, 1 at least one phase is NON VA (report written anyway), 2 bad arguments.

.EXAMPLE
  powershell -NoProfile -File scripts/collaudo-pc.ps1 -Fase 0,2,3,4,5 -Uscita C:\temp\collaudo
#>
param(
    # Phases to run, e.g. 0,2,3,4,5 (a single comma separated value under -File is split here). Default: all.
    [string[]]$Fase = @('0', '1', '2', '3', '4', '5'),
    [string]$Uscita,
    [switch]$ModelloLocale,
    [int]$Port = 8830,
    # Wildcard of the self-tests of phase 2 (test seam, default all of them).
    [string]$FiltroAutoprove = '*selftest*.ps1',
    # Test seam: do not run the Python rz tests in phase 2.
    [switch]$SenzaPython
)

$ErrorActionPreference = 'Stop'
# Named limits (seconds).
$TimeoutVerificaSec = 10800
$TimeoutAutoprovaSec = 600
$TimeoutPythonSec = 900
$TimeoutSmokeSec = 900
$TimeoutGiroSec = 1800
$Etichette = @{ Va = 'VA'; NonVa = 'NON VA'; Saltata = 'SALTATA' }

$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'collaudo/collaudo-lib.ps1')
Clear-CollaudoEnv

$fasi = New-Object System.Collections.Generic.List[int]
foreach ($tok in @($Fase | ForEach-Object { "$_" -split '[,\s]+' } | Where-Object { $_ })) {
    $n = 0
    if (-not [int]::TryParse($tok, [ref]$n) -or $n -lt 0 -or $n -gt 5) { Write-Host "FAIL collaudo-pc: -Fase accepts only 0..5 (got '$tok')"; exit 2 }
    if (-not $fasi.Contains($n)) { $fasi.Add($n) }
}
if ($fasi.Count -eq 0) { Write-Host 'FAIL collaudo-pc: -Fase is empty'; exit 2 }
if ($Port -lt 1024 -or $Port -gt 65535) { Write-Host 'FAIL collaudo-pc: -Port must be 1024..65535'; exit 2 }
if (-not $Uscita) { $Uscita = Join-Path $root ("docs/collaudo/{0}-pc" -f (Get-Date -Format 'yyyy-MM-dd')) }
$Uscita = ConvertTo-CollaudoFullPath $Uscita
New-Item -ItemType Directory -Force $Uscita | Out-Null
$logDir = Join-Path $Uscita 'log'
New-Item -ItemType Directory -Force $logDir | Out-Null

$psExe = Get-CollaudoPsExe
$secrets = @($env:HOME, $env:USERPROFILE, $env:LOCALAPPDATA)
$esiti = [ordered]@{}       # phase number -> label
$sezioni = New-Object System.Collections.Generic.List[string]
$nomiFase = @{ 0 = 'Preparazione'; 1 = 'Tutti i test'; 2 = 'Autoprove degli script'; 3 = 'Prova del pannello'; 4 = 'Giro da proprietario'; 5 = 'Rapporto' }

function Write-Passo([string]$Text) { Write-Host (Protect-CollaudoText $Text $secrets) }

# One child process at a time, output to files, timeout (lib: Invoke-CollaudoFiglio kills the whole tree of that process on timeout).
function Invoke-Figlio([string]$File, [string[]]$Argomenti, [int]$TimeoutSec, [string]$Log) { return (Invoke-CollaudoFiglio $File $Argomenti $TimeoutSec $Log $root) }

function Get-UltimeRighe([string]$Log, [int]$N = 3) {
    $lines = @()
    foreach ($f in @($Log, ($Log + '.err'))) {
        if (Test-Path -LiteralPath $f) { $lines += @(Get-Content -LiteralPath $f -Encoding UTF8 | Where-Object { "$_".Trim() }) }
    }
    return @($lines | Select-Object -Last $N | ForEach-Object { Protect-CollaudoText "$_" $secrets })
}

function Get-VersioneComando([string]$Name, [string[]]$VArgs) {
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if (-not $cmd) { return 'non trovato' }
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = & $cmd.Source @VArgs 2>$null | Select-Object -First 1; return "$o".Trim() }
    catch { return 'non leggibile' }
    finally { $ErrorActionPreference = $prev }
}

function Get-BrowserNoto {
    if ($IsLinux) { $known = @('/opt/pw-browsers/chromium', '/usr/bin/chromium', '/usr/bin/chromium-browser', '/usr/bin/google-chrome', '/usr/bin/google-chrome-stable') }
    else { $known = @('C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
            'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe') }
    foreach ($b in $known) { if (Test-Path -LiteralPath $b -PathType Leaf) { return $b } }
    return ''
}

function Get-RamLiberaMb {
    try {
        if ($IsLinux) {
            $l = Get-Content -LiteralPath '/proc/meminfo' | Where-Object { $_ -match '^MemAvailable:\s+(\d+)\s+kB' } | Select-Object -First 1
            if ($l -match '(\d+)') { return [int]([long]$Matches[1] / 1024) }
        }
        elseif (-not $IsMacOS) {
            return [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
        }
    } catch {}
    return -1
}

function Get-DiscoLiberoGb {
    try { return [int]([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).AvailableFreeSpace / 1GB) } catch { return -1 }
}

# ---- Phase 0
function Invoke-Fase0 {
    $b = New-Object System.Text.StringBuilder
    $browser = Get-BrowserNoto
    $disco = Get-DiscoLiberoGb
    $ram = Get-RamLiberaMb
    $ps = "$($PSVersionTable.PSVersion)"
    $righe = [ordered]@{
        '.NET' = (Get-VersioneComando 'dotnet' @('--version')); 'Node' = (Get-VersioneComando 'node' @('--version'))
        'Git' = (Get-VersioneComando 'git' @('--version')); 'PowerShell' = $ps
        'Browser (Chrome o Edge)' = $(if ($browser) { $browser } else { 'non trovato' })
        'Spazio libero su disco' = $(if ($disco -ge 0) { "$disco GB" } else { 'non leggibile' })
        'Memoria libera' = $(if ($ram -ge 0) { "$ram MB" } else { 'non leggibile' })
    }
    [void]$b.AppendLine('| Cosa | Valore |'); [void]$b.AppendLine('|---|---|')
    foreach ($k in $righe.Keys) { [void]$b.AppendLine("| $k | $($righe[$k]) |") }
    $mancano = @($righe.Keys | Where-Object { $righe[$_] -eq 'non trovato' -and $_ -notlike 'Browser*' })
    $b.AppendLine('') | Out-Null
    if ($mancano.Count -gt 0) { [void]$b.AppendLine("Mancano: $($mancano -join ', ').") }
    elseif (-not $browser) { [void]$b.AppendLine('Nessun Chrome o Edge noto: la prova del pannello lascia scegliere il browser alla prova stessa.') }
    $label = if ($mancano.Count -gt 0) { $Etichette.NonVa } else { $Etichette.Va }
    return @{ Esito = $label; Testo = $b.ToString() }
}

# ---- Phase 1
function Invoke-Fase1 {
    $log = Join-Path $logDir 'verify-completo.log'
    $r = Invoke-Figlio $psExe @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'verify.ps1')) $TimeoutVerificaSec $log
    $righe = @()
    foreach ($f in @($log, ($log + '.err'))) {
        if (Test-Path -LiteralPath $f) {
            $righe += @(Get-Content -LiteralPath $f -Encoding UTF8 | Where-Object { $_ -match '^(RESTORE|BUILD|TEST|SBOM|GATE|FULL GATE|COVERAGE)\b|Passed!|Failed!|^\s+Failed\s' })
        }
    }
    $b = New-Object System.Text.StringBuilder
    if ($r.TimedOut) { [void]$b.AppendLine("Il controllo completo non e' finito entro $([int]($TimeoutVerificaSec / 60)) minuti ed e' stato fermato.") }
    if ($righe.Count -eq 0) { [void]$b.AppendLine('Nessuna riga di esito trovata nel registro del controllo (vedi la cartella log).') }
    else { foreach ($l in ($righe | Select-Object -First 60)) { [void]$b.AppendLine('- ' + (Protect-CollaudoText "$l".Trim() $secrets)) } }
    $label = if ($r.Code -eq 0) { $Etichette.Va } else { $Etichette.NonVa }
    return @{ Esito = $label; Testo = $b.ToString() }
}

# ---- Phase 2
function Invoke-Fase2 {
    $b = New-Object System.Text.StringBuilder
    $fail = 0; $tot = 0
    $scripts = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.ps1' | Where-Object { $_.Name -like $FiltroAutoprove } | Sort-Object Name)
    [void]$b.AppendLine('| Autoprova | Esito |'); [void]$b.AppendLine('|---|---|')
    $dettagli = New-Object System.Collections.Generic.List[string]
    foreach ($s in $scripts) {
        $tot++
        $log = Join-Path $logDir ("autoprova-{0}.log" -f $s.BaseName)
        $r = Invoke-Figlio $psExe @('-NoProfile', '-File', $s.FullName) $TimeoutAutoprovaSec $log
        if ($r.Code -eq 0) { [void]$b.AppendLine("| $($s.Name) | $($Etichette.Va) |") }
        else {
            $fail++
            $why = if ($r.TimedOut) { "fermata dopo $TimeoutAutoprovaSec secondi" } else { "uscita $($r.Code)" }
            [void]$b.AppendLine("| $($s.Name) | $($Etichette.NonVa) ($why) |")
            $dettagli.Add("**$($s.Name)**`n" + ((Get-UltimeRighe $log 3 | ForEach-Object { '    ' + $_ }) -join "`n"))
        }
        Write-Passo ("AUTOPROVA {0}: {1}" -f $s.Name, $(if ($r.Code -eq 0) { 'VA' } else { 'NON VA' }))
    }
    if (-not $SenzaPython) {
        $tot++
        $py = if ($IsLinux -or $IsMacOS) { 'python3' } else { 'python' }
        $log = Join-Path $logDir 'autoprova-python-rz.log'
        if (-not (Get-Command $py -ErrorAction SilentlyContinue)) {
            $fail++; [void]$b.AppendLine("| test Python di scripts/rz | $($Etichette.NonVa) ($py non trovato) |")
        }
        else {
            $r = Invoke-Figlio (Get-Command $py).Source @('-I', '-m', 'unittest', 'discover', '-s', 'scripts/rz/tests') $TimeoutPythonSec $log
            $sommario = @(Get-UltimeRighe $log 3) -join ' / '
            if ($r.Code -eq 0) { [void]$b.AppendLine("| test Python di scripts/rz | $($Etichette.Va) |") }
            else {
                $fail++
                [void]$b.AppendLine("| test Python di scripts/rz | $($Etichette.NonVa) |")
                $dettagli.Add("**test Python di scripts/rz**`n" + ((Get-UltimeRighe $log 3 | ForEach-Object { '    ' + $_ }) -join "`n"))
            }
        }
    }
    [void]$b.AppendLine('')
    [void]$b.AppendLine("Provate: $tot. Non vanno: $fail.")
    if ($dettagli.Count -gt 0) { [void]$b.AppendLine(''); [void]$b.AppendLine('Ultime righe di quelle che non vanno:'); [void]$b.AppendLine(''); foreach ($d in $dettagli) { [void]$b.AppendLine($d); [void]$b.AppendLine('') } }
    $label = if ($fail -eq 0 -and $tot -gt 0) { $Etichette.Va } else { $Etichette.NonVa }
    return @{ Esito = $label; Testo = $b.ToString() }
}

# ---- Phase 3
function Invoke-Fase3 {
    $log = Join-Path $logDir 'pannello-smoke.log'
    $foto = Join-Path $Uscita 'foto'
    $a = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'smoke-panel.ps1'), '-Port', "$Port", '-OutDir', $foto)
    $browser = Get-BrowserNoto
    if ($browser) { $a += @('-Browser', $browser) }
    $r = Invoke-Figlio $psExe $a $TimeoutSmokeSec $log
    $b = New-Object System.Text.StringBuilder
    foreach ($l in (Get-UltimeRighe $log 4)) { [void]$b.AppendLine('- ' + $l) }
    if ($r.TimedOut) { [void]$b.AppendLine("La prova e' stata fermata dopo $TimeoutSmokeSec secondi.") }
    [void]$b.AppendLine("Foto del pannello: cartella foto (se prodotte).")
    $label = if ($r.Code -eq 0) { $Etichette.Va } else { $Etichette.NonVa }
    return @{ Esito = $label; Testo = $b.ToString() }
}

# ---- Phase 4
function Invoke-Fase4([bool]$GiaCostruito) {
    $log = Join-Path $logDir 'giro-proprietario.log'
    $a = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'collaudo/tour-proprietario.ps1'), '-Uscita', $Uscita, '-Port', "$Port", '-DurataMassimaSec', "$($TimeoutGiroSec - 120)")
    if ($ModelloLocale) { $a += '-ModelloLocale' }
    if ($GiaCostruito) { $a += '-NoBuild' }
    $jsonPath = Join-Path $Uscita 'giro-lettura.json'
    if (Test-Path -LiteralPath $jsonPath) { Remove-Item -LiteralPath $jsonPath -Force }
    $r = Invoke-Figlio $psExe $a $TimeoutGiroSec $log
    $b = New-Object System.Text.StringBuilder
    if ($r.Code -ne 0 -or -not (Test-Path -LiteralPath $jsonPath)) {
        [void]$b.AppendLine('Il giro non e'' arrivato in fondo.')
        foreach ($l in (Get-UltimeRighe $log 3)) { [void]$b.AppendLine('- ' + $l) }
        return @{ Esito = $Etichette.NonVa; Testo = $b.ToString() }
    }
    $mdPath = Join-Path $Uscita 'giro-lettura.md'
    $md = if (Test-Path -LiteralPath $mdPath) { [IO.File]::ReadAllText($mdPath, [Text.Encoding]::UTF8).TrimStart([char]0xFEFF) } else { '' }
    $j = [IO.File]::ReadAllText($jsonPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    [void]$b.AppendLine($md)
    # The reading pages that do not work are findings of the report, not a failure of the phase itself: the phase ran to the end.
    # A sweep where no page answered 2xx proves nothing: it is NON VA too.
    $label = Get-CollaudoEsitoGiro ([int]$j.va) ([int]$j.nonVa + [int]$j.scenariNonVa)
    return @{ Esito = $label; Testo = $b.ToString() }
}

# ---- Run
Write-Host ("COLLAUDO fasi: {0}" -f ($fasi -join ','))
$smokeFatto = $false
foreach ($f in @(0, 1, 2, 3, 4)) {
    if (-not $fasi.Contains($f)) { $esiti["$f"] = $Etichette.Saltata; continue }
    Write-Host "FASE $f $($nomiFase[$f])"
    try {
        $res = switch ($f) {
            0 { Invoke-Fase0 }
            1 { Invoke-Fase1 }
            2 { Invoke-Fase2 }
            3 { Invoke-Fase3 }
            4 { Invoke-Fase4 $smokeFatto }
        }
        if ($f -eq 3) { $smokeFatto = Get-CollaudoCostruito $res.Esito }
        $esiti["$f"] = $res.Esito
        $sezioni.Add("## Fase $f - $($nomiFase[$f]): $($res.Esito)`n`n$($res.Testo)")
    }
    catch {
        $esiti["$f"] = $Etichette.NonVa
        $sezioni.Add("## Fase $f - $($nomiFase[$f]): $($Etichette.NonVa)`n`nLa fase si e' fermata: $(Protect-CollaudoText $_.Exception.Message $secrets)")
    }
    Write-Host "FASE $f -> $($esiti["$f"])"
}

# ---- Phase 5: the report (always written)
$esiti['5'] = $Etichette.Va
$head = New-Object System.Text.StringBuilder
[void]$head.AppendLine('# Rapporto del collaudo sul PC')
[void]$head.AppendLine('')
[void]$head.AppendLine("Data: $(Get-Date -Format 'yyyy-MM-dd HH:mm'). Ogni fase e' VA, NON VA oppure SALTATA (non eseguita in questa prova). Ogni NON VA diventa un lavoro da fare.")
[void]$head.AppendLine('')
[void]$head.AppendLine('| Fase | Cosa | Esito |'); [void]$head.AppendLine('|---|---|---|')
foreach ($k in $esiti.Keys) { [void]$head.AppendLine("| $k | $($nomiFase[[int]$k]) | $($esiti[$k]) |") }
[void]$head.AppendLine('')
$testo = $head.ToString() + (($sezioni | ForEach-Object { $_ }) -join "`n`n") + "`n"
$testo = Protect-CollaudoText $testo $secrets
$rapporto = Join-Path $Uscita 'rapporto.md'
[IO.File]::WriteAllText($rapporto, $testo, (New-Object Text.UTF8Encoding($true)))
Write-Host "Rapporto: rapporto.md in $Uscita"
$nonVa = @($esiti.Keys | Where-Object { $esiti[$_] -eq $Etichette.NonVa })
if ($nonVa.Count -gt 0) { Write-Host ("COLLAUDO: NON VA nelle fasi {0}" -f ($nonVa -join ',')); exit 1 }
Write-Host 'COLLAUDO: tutte le fasi eseguite sono VA'
exit 0
