<#
.SYNOPSIS
  Ferma l'host dell'assistente avviato da start-assistant.ps1 (USE1a).

.DESCRIPTION
  L'host non espone un endpoint di spegnimento del processo (POST /stop e' lo stop di emergenza delle missioni, non
  chiude il servizio), quindi lo script ferma SOLO il pid scritto da start-assistant.ps1 nel pid file, e solo dopo aver
  verificato che quel processo sia davvero il nostro host pubblicato:
    - il percorso dell'eseguibile e' <AppDir>\<commit>\host\Ryzhuk.Assistant.Host.exe;
    - l'ora di avvio coincide con quella registrata (un pid riciclato da un altro programma viene rifiutato).
  Qualunque altro processo non viene mai toccato. Con un pid file mancante o stantio non c'e' nulla da fermare.

.PARAMETER WhatIf
  Prova a vuoto: stampa i passi senza fermare processi ne' cancellare file.

.PARAMETER AppDir
  Cartella delle pubblicazioni (predefinita: %LOCALAPPDATA%\RyzhukAssistantApp). Per i test.
#>
[CmdletBinding()]
param(
    [switch]$WhatIf,
    [string]$AppDir
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'

$TotalSteps = 3
$HostExeName = 'Ryzhuk.Assistant.Host.exe'
$StartTimeToleranceTicks = 2 * [TimeSpan]::TicksPerSecond

function Write-Step([int]$Number, [string]$Text) {
    if ($WhatIf) { Write-Host "[WhatIf] $Number/$TotalSteps $Text" } else { Write-Host "[$Number/$TotalSteps] $Text" }
}

function Write-Detail([string]$Text) { Write-Host "         $Text" }

try {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Questo script funziona solo su Windows.' }
    if (-not $AppDir) { $AppDir = Join-Path $env:LOCALAPPDATA 'RyzhukAssistantApp' }
    $appRoot = [System.IO.Path]::GetFullPath($AppDir).TrimEnd('\') + '\'
    $pidFile = Join-Path $AppDir 'host.pid'

    # ---- 1 Pid file ----
    Write-Step 1 "Leggo il pid file ($pidFile)"
    if (-not (Test-Path -LiteralPath $pidFile -PathType Leaf)) {
        Write-Detail 'nessun pid file: nessun host avviato da questo programma, nulla da fermare.'
        Write-Host $(if ($WhatIf) { 'Prova a vuoto completata.' } else { 'Fatto.' })
        exit 0
    }

    $raw = (Get-Content -LiteralPath $pidFile -Raw -ErrorAction Stop)
    $match = [regex]::Match([string]$raw, '^\s*(\d{1,10});(\d{1,19})\s*$')
    $hostPid = 0
    $recordedTicks = [long]0
    if (-not $match.Success -or -not [int]::TryParse($match.Groups[1].Value, [ref]$hostPid) -or $hostPid -le 4 -or -not [long]::TryParse($match.Groups[2].Value, [ref]$recordedTicks)) {
        throw "Pid file non valido ($pidFile): non fermo nulla. Cancellalo a mano se e' sbagliato."
    }

    # ---- 2 Verify the process is our published host ----
    Write-Step 2 "Verifico che il pid $hostPid sia il nostro host pubblicato"
    $process = Get-Process -Id $hostPid -ErrorAction SilentlyContinue
    if (-not $process) {
        Write-Detail 'il processo non esiste piu'' (pid file stantio).'
        if ($WhatIf) {
            Write-Detail 'cancellerei il pid file.'
        } else {
            Remove-Item -LiteralPath $pidFile -Force
            Write-Detail 'pid file rimosso.'
        }
        Write-Host $(if ($WhatIf) { 'Prova a vuoto completata.' } else { 'Fatto.' })
        exit 0
    }

    $path = $null
    $startTicks = [long]0
    try {
        $path = $process.Path
        $startTicks = $process.StartTime.ToUniversalTime().Ticks
    } catch {
        $path = $null
    }

    $isOurs = $false
    if ($path) {
        $full = [System.IO.Path]::GetFullPath($path)
        $isOurs = $full.StartsWith($appRoot, [System.StringComparison]::OrdinalIgnoreCase) `
            -and ([System.IO.Path]::GetFileName($full) -ieq $HostExeName) `
            -and ([Math]::Abs($startTicks - $recordedTicks) -le $StartTimeToleranceTicks)
    }

    if (-not $isOurs) {
        throw "Il processo con pid $hostPid non e' l'host pubblicato di questo programma: non lo tocco."
    }

    Write-Detail 'verificato: percorso e ora di avvio corrispondono.'

    # ---- 3 Stop ----
    Write-Step 3 "Fermo il pid $hostPid e rimuovo il pid file"
    if ($WhatIf) {
        Write-Detail 'fermerei solo questo processo e cancellerei il pid file.'
        Write-Host 'Prova a vuoto completata: nulla e'' stato fermato.'
        exit 0
    }

    Stop-Process -Id $hostPid
    if (-not $process.WaitForExit(15000)) { throw "L'host (pid $hostPid) non si e' fermato entro 15 s." }
    Remove-Item -LiteralPath $pidFile -Force
    Write-Detail 'host fermato.'
    Write-Host 'Fatto.'
    exit 0
} catch {
    Write-Host "ERRORE: $($_.Exception.Message)"
    exit 1
}
