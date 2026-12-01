<#
.SYNOPSIS
  Owner tour of the assistant on FAKE data (COLLAUDO1): starts its own isolated host, calls every parameterless read route
  of the trust route table with the owner token, classifies each answer and writes giro-lettura.json and giro-lettura.md.

.DESCRIPTION
  Isolation (same recipe as scripts/smoke-panel.ps1): throwaway temp dir with data, missions, source and claude-projects, a
  new token created in that temp data dir and held in memory only (never printed, never on disk), `serve` started with Start-Process -PassThru on
  -Port, and in `finally` ONLY that PID is stopped and the temp dir is deleted. If the resolved data dir is the real one
  (the host default under the user profile) the script exits 2 before creating anything.
  Exit code: 0 the tour ran to the end (NON VA routes are findings in the report, not a script failure), 1 the tour could not
  run (build, host start), 2 refused or bad input.

.EXAMPLE
  powershell -NoProfile -File scripts/collaudo/tour-proprietario.ps1 -Uscita C:\temp\collaudo
#>
param(
    [string]$Uscita,
    [int]$Port = 8831,
    # Scenario 12 (chat) talks to a local model: it runs only with this switch, otherwise it is SALTATA. No other scenario calls a model.
    [switch]$ModelloLocale,
    [switch]$NoBuild,
    # Test seam: data dir to use instead of the throwaway one. A path equal to or inside the real data dir is refused (exit 2).
    [string]$DatiProva,
    [int]$TimeoutRichiestaSec = 15,
    # The tour stops itself (and cleans up) after this many seconds; the orchestrator timeout is longer, so its kill never skips the clean-up.
    [int]$DurataMassimaSec = 1500,
    # Test seam: check the arguments (real data dir, port) and exit before anything is created or started.
    [switch]$SoloVerifica,
    # Test seam: run only these scenario ids (e.g. 2,3) and skip the read sweep.
    [string]$Scenari
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'collaudo-lib.ps1')
Clear-CollaudoEnv
Set-CollaudoRyzhukOsIsolato
$inizio = [datetime]::UtcNow
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not $Uscita) { $Uscita = Join-Path $root ("docs/collaudo/{0}-pc" -f (Get-Date -Format 'yyyy-MM-dd')) }
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-collaudo-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$data = if ($DatiProva) { $DatiProva } else { Join-Path $tmp 'data' }

# Refuse before anything is created: the real data dir must never be the target.
if (Test-CollaudoRealDataDir $data) { Write-Host "FAIL tour: the data dir is the real one or unreadable, refusing to start: nothing was created"; exit 2 }
if ($Port -lt 1024 -or $Port -gt 65535) { Write-Host "FAIL tour: -Port must be 1024..65535"; exit 2 }

if ($SoloVerifica) { Write-Host 'TOUR arguments checked: nothing was created'; exit 0 }

$missions = Join-Path $tmp 'missions'
$projects = Join-Path $tmp 'claude-projects'
$source = Join-Path $tmp 'source'
New-Item -ItemType Directory -Force $data, $missions, $projects, (Join-Path $source 'docs') | Out-Null
New-Item -ItemType Directory -Force $Uscita | Out-Null
$hostProc = $null
$exit = 1
$token = ''
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

try {
    $proj = Join-Path $root 'src/Ryzhuk.Assistant.Host/Ryzhuk.Assistant.Host.csproj'
    if (-not $NoBuild) {
        $ErrorActionPreference = 'Continue'
        $out = & dotnet build $proj -c Release -v q --nologo 2>&1 | ForEach-Object { "$_" }
        $buildCode = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($buildCode -ne 0) { $out | Select-Object -Last 20; throw 'host build failed' }
    }
    $dll = Get-ChildItem (Join-Path $root 'src/Ryzhuk.Assistant.Host/bin/Release') -Filter 'Ryzhuk.Assistant.Host.dll' -Recurse |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $dll) { throw 'Ryzhuk.Assistant.Host.dll not found (run without -NoBuild)' }

    # Fake source root: the host reads docs/ROADMAP.json from here, never from the repository.
    [IO.File]::WriteAllText((Join-Path $source 'AGENTS.md'), "# Agents`n")
    [IO.File]::WriteAllText((Join-Path $source 'Collaudo.sln'), "Microsoft Visual Studio Solution File`n")
    [IO.File]::WriteAllText((Join-Path $source 'docs/ROADMAP.json'),
        '{"version":1,"updated_at":"2026-11-28T10:00:00+01:00","project":"Collaudo","phases":[{"id":"fase-prova","title":"Fase di prova","status":"in_progress","tasks":[{"id":"PROVA-1","title":"Compito finto","status":"in_progress","summary":"Dati finti del collaudo."}]}]}' + "`n")

    # Temp env for every host call below (this process only).
    $env:RYZHUK_ASSISTANT_DATA = $data
    $env:RYZHUK_ASSISTANT_PORT = "$Port"
    $env:RYZHUK_ASSISTANT_MISSIONS_DIR = $missions
    $env:RYZHUK_ASSISTANT_SOURCE_ROOT = $source
    $env:RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR = $projects

    # token rotate in the THROWAWAY data dir: last non-empty stdout line is the token, kept in memory, never echoed or written.
    $ErrorActionPreference = 'Continue'
    $rot = & dotnet $dll.FullName token rotate 2>$null
    $rotCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($rotCode -ne 0) { throw 'token rotate failed' }
    $token = ("$($rot | Where-Object { $_ -and "$_".Trim() } | Select-Object -Last 1)").Trim()
    $rot = $null
    if (-not $token) { throw 'empty token' }

    $startArgs = @{
        FilePath = 'dotnet'; ArgumentList = @("`"$($dll.FullName)`"", 'serve'); PassThru = $true
        RedirectStandardOutput = (Join-Path $tmp 'host.out.log'); RedirectStandardError = (Join-Path $tmp 'host.err.log')
    }
    # -WindowStyle exists only on Windows (it throws on pwsh for Linux and macOS).
    if (Test-CollaudoWindows) { $startArgs.WindowStyle = 'Hidden' }
    $hostProc = Start-Process @startArgs

    $ready = $false
    for ($i = 0; $i -lt 60 -and -not $ready; $i++) {
        if ($hostProc.HasExited) { throw "host exited early (code $($hostProc.ExitCode))" }
        try { $ready = (Invoke-WebRequest "http://127.0.0.1:$Port/assistant" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 }
        catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw "GET /assistant did not return 200 on port $Port" }
    # A foreign listener on the port could have answered /assistant: the host we started must still be alive, and it must accept our token.
    if ($hostProc.HasExited) { throw "host exited early (code $($hostProc.ExitCode)): another process may own port $Port" }
    $prova = Invoke-CollaudoGet -Url "http://127.0.0.1:$Port$($script:PrefissoRotte)/status" -Token $token -TimeoutSec $TimeoutRichiestaSec
    if ($prova.Fallita -or $prova.Code -lt 200 -or $prova.Code -gt 299) { throw "GET /status with the owner token answered $($prova.Code): the token is refused or this is not our host" }

    # Read sweep (skipped when -Scenari picks some scenarios: a seam for fast reruns).
    $soloScenari = [bool]$Scenari
    $secrets = @($token, $tmp, $env:HOME, $env:USERPROFILE, $env:LOCALAPPDATA)
    $table = Join-Path $root 'src/Ryzhuk.Assistant.Api/Trust/TrustRouteTable.cs'
    $routes = @(Get-CollaudoGetRoutes $table)
    $fuoriGruppo = @(Get-CollaudoOutsideGroupRoutes $table)
    if ($routes.Count -eq 0) { throw 'no GET route found in the trust route table' }
    if ($soloScenari) { $routes = @() }
    $risultati = New-Object System.Collections.Generic.List[object]
    foreach ($route in $routes) {
        if (Test-CollaudoScaduto $inizio $DurataMassimaSec) { throw "tour stopped after $DurataMassimaSec seconds (own deadline, clean-up follows)" }
        $prefisso = if ($fuoriGruppo -contains $route) { '' } else { $script:PrefissoRotte }
        $url = "http://127.0.0.1:$Port$prefisso$route"
        $r = Invoke-CollaudoGet -Url $url -Token $token -TimeoutSec $TimeoutRichiestaSec -Flusso (Test-CollaudoSseRoute $route)
        $esito = Get-CollaudoEsito -Code $r.Code -Fallita $r.Fallita
        $dett = ''
        if ($esito -ne $script:EsitoVa) {
            $dett = if ($r.Fallita) { Get-CollaudoSnippet $r.Errore $secrets } else { Get-CollaudoSnippet $r.Corpo $secrets }
        }
        $risultati.Add([pscustomobject]@{ Rotta = "GET $route"; Esito = $esito; Codice = $r.Code; Dettaglio = $dett })
    }

    $conta = @{}
    foreach ($label in @($script:EsitoVa, $script:EsitoAttesa, $script:EsitoNonVa)) { $conta[$label] = @($risultati | Where-Object { $_.Esito -eq $label }).Count }
    if (-not $soloScenari -and $conta[$script:EsitoVa] -eq 0) { throw 'no page answered 2xx: the sweep proves nothing' }
    # Scenarios of the owner (scenari.psd1): the same host, one scenario after the other.
    $catalogo = @(Import-CollaudoScenari (Join-Path $PSScriptRoot 'scenari.psd1'))
    $problemi = @(Test-CollaudoScenari $catalogo)
    if ($problemi.Count -gt 0) { throw ('scenario catalogue is not valid: ' + ($problemi -join '; ')) }
    if ($Scenari) { $scelti = @($Scenari -split '[,\s]+' | Where-Object { $_ } | ForEach-Object { [int]$_ }); $catalogo = @($catalogo | Where-Object { $scelti -contains [int]$_.Id }) }
    $baseUrl = "http://127.0.0.1:$Port$($script:PrefissoRotte)"
    $invia = { param($metodo, $url, $corpoJson, $intest) Invoke-CollaudoRichiesta -Metodo $metodo -Url $url -Token $token -CorpoJson $corpoJson -TimeoutSec $TimeoutRichiestaSec -Intestazioni $intest }.GetNewClosure()
    $esiti = New-Object System.Collections.Generic.List[object]
    foreach ($sc in $catalogo) {
        if (Test-CollaudoScaduto $inizio $DurataMassimaSec) { throw "tour stopped after $DurataMassimaSec seconds (own deadline, clean-up follows)" }
        $esiti.Add((Invoke-CollaudoScenario $sc $invia $baseUrl $secrets @{ ModelloLocale = [bool]$ModelloLocale }))
    }
    $scenariNonVa = @($esiti | Where-Object { $_.Esito -eq $script:EsitoNonVa }).Count
    $summary = [ordered]@{
        esito = (Get-CollaudoEsitoGiro $conta[$script:EsitoVa] $conta[$script:EsitoNonVa])
        totale = $risultati.Count; va = $conta[$script:EsitoVa]; rispostaAttesa = $conta[$script:EsitoAttesa]; nonVa = $conta[$script:EsitoNonVa]
        modelloLocale = [bool]$ModelloLocale; scenariNonVa = $scenariNonVa; scenari = $esiti.ToArray(); risultati = $risultati.ToArray()
    }
    [IO.File]::WriteAllText((Join-Path $Uscita 'giro-lettura.json'), (Protect-CollaudoText ($summary | ConvertTo-Json -Depth 5) $secrets), (New-Object Text.UTF8Encoding($false)))
    $md = ConvertTo-CollaudoGiroMarkdown $risultati.ToArray()
    $md += "`n" + (ConvertTo-CollaudoScenariMarkdown $esiti.ToArray())
    [IO.File]::WriteAllText((Join-Path $Uscita 'giro-lettura.md'), (Protect-CollaudoText $md $secrets), (New-Object Text.UTF8Encoding($true)))
    Write-Host ("TOUR pagine {0}: VA {1}, RISPOSTA ATTESA {2}, NON VA {3}" -f $risultati.Count, $conta[$script:EsitoVa], $conta[$script:EsitoAttesa], $conta[$script:EsitoNonVa])
    foreach ($e in $esiti) { Write-Host ("SCENARIO {0} {1}: {2}" -f $e.Id, $e.Titolo, $e.Esito) }
    Write-Host "Report: $Uscita"
    $exit = 0
}
catch {
    Write-Host ("FAIL tour: " + (Protect-CollaudoText $_.Exception.Message @($token, $tmp))); if ($env:COLLAUDO_TRACE) { Write-Host (Protect-CollaudoText $_.ScriptStackTrace @($token, $tmp)) }
    $exit = 1
}
finally {
    # Only the process this script started, and only after it is really gone is the throwaway dir removed (Windows holds the files until then).
    if ($hostProc -and -not $hostProc.HasExited) { Stop-CollaudoAlbero $hostProc }
    # With the test seam the caller owns $DatiProva.
    if (-not (Remove-CollaudoDir $tmp)) { Write-Host 'WARN tour: the temporary folder could not be fully removed' }
}
exit $exit
