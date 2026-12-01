<#
.SYNOPSIS
  Crea sul desktop il collegamento "Ryzhuk Assistant" che accende l'assistente in un clic (USE1a).

.DESCRIPTION
  Il collegamento lancia, senza finestra, `powershell -NoProfile -WindowStyle Hidden -File start-assistant.ps1`
  dalla copia pubblicata (<AppDir>\<commit>\scripts, committata e non modificabile dal lavoro in corso). Se non
  c'e' ancora nessuna pubblicazione usa il checkout, ma solo se gli script non hanno modifiche locali
  (altrimenti rifiuta: lancia prima start-assistant.ps1 dal checkout di main). Idempotente: se il collegamento
  esiste gia' con gli stessi valori non lo riscrive; se e' diverso lo aggiorna. Non modifica nulla di altro.
  `-ExecutionPolicy Bypass` vale solo per quel processo, non cambia la policy del sistema.

.PARAMETER WhatIf
  Prova a vuoto: stampa cosa farebbe senza creare il collegamento.

.PARAMETER Path
  Cartella in cui creare il collegamento (predefinita: il desktop dell'utente). Per i test.

.PARAMETER AppDir
  Cartella delle pubblicazioni (predefinita: %LOCALAPPDATA%\RyzhukAssistantApp). Per i test.
#>
[CmdletBinding()]
param(
    [switch]$WhatIf,
    [string]$Path,
    [string]$AppDir
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'

try {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Questo script funziona solo su Windows.' }
    if (-not $Path) { $Path = [Environment]::GetFolderPath('Desktop') }
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { throw "Cartella non trovata: $Path" }

    if (-not $AppDir) { $AppDir = Join-Path $env:LOCALAPPDATA 'RyzhukAssistantApp' }
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $workDir = $repoRoot
    $startScript = Join-Path $PSScriptRoot 'start-assistant.ps1'

    # Prefer the newest published (committed) copy of the scripts over the editable checkout.
    $publishedDir = $null
    if (Test-Path -LiteralPath $AppDir -PathType Container) {
        $publishedDir = Get-ChildItem -LiteralPath $AppDir -Directory |
            Where-Object { (Test-Path -LiteralPath (Join-Path $_.FullName '.published') -PathType Leaf) -and (Test-Path -LiteralPath (Join-Path $_.FullName 'scripts\start-assistant.ps1') -PathType Leaf) } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
    }
    if ($publishedDir) {
        $workDir = $publishedDir.FullName
        $startScript = Join-Path $workDir 'scripts\start-assistant.ps1'
    } else {
        # No published copy: the shortcut would run the editable checkout, so refuse any local change to the scripts.
        $git = Get-Command git -ErrorAction SilentlyContinue
        if (-not $git) { throw 'Nessuna copia pubblicata e git non disponibile per verificare gli script: lancia prima start-assistant.ps1.' }
        $changes = @(& $git.Source -C $repoRoot status --porcelain -- scripts 2>$null)
        if ($LASTEXITCODE -ne 0) { throw 'Nessuna copia pubblicata e impossibile verificare gli script del checkout: lancia prima start-assistant.ps1.' }
        if ($changes.Count -gt 0) { throw 'Gli script del checkout hanno modifiche locali e non c''e'' una copia pubblicata: lancia prima start-assistant.ps1 dal checkout di main (rifiuto di installare il collegamento).' }
    }
    if (-not (Test-Path -LiteralPath $startScript -PathType Leaf)) { throw "Script non trovato: $startScript" }

    $linkPath = Join-Path $Path 'Ryzhuk Assistant.lnk'
    $target = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $arguments = '-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "' + $startScript + '"'

    $shell = New-Object -ComObject WScript.Shell
    $existing = $null
    if (Test-Path -LiteralPath $linkPath -PathType Leaf) { $existing = $shell.CreateShortcut($linkPath) }
    if ($existing -and $existing.TargetPath -ieq $target -and $existing.Arguments -ceq $arguments -and $existing.WorkingDirectory -ieq $workDir) {
        Write-Host "Collegamento gia' installato: $linkPath"
        exit 0
    }

    $verb = if ($existing) { 'aggiornerei' } else { 'creerei' }
    if ($WhatIf) {
        Write-Host "[WhatIf] $verb il collegamento $linkPath"
        Write-Host "[WhatIf] comando: powershell.exe $arguments"
        Write-Host 'Prova a vuoto completata: nessun collegamento creato.'
        exit 0
    }

    $link = $shell.CreateShortcut($linkPath)
    $link.TargetPath = $target
    $link.Arguments = $arguments
    $link.WorkingDirectory = $workDir
    $link.WindowStyle = 7
    $link.Description = 'Accende l''assistente Ryzhuk e apre il pannello'
    $link.Save()
    Write-Host "Collegamento pronto: $linkPath"
    exit 0
} catch {
    Write-Host "ERRORE: $($_.Exception.Message)"
    exit 1
}
