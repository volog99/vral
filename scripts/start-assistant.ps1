<#
.SYNOPSIS
  Accende l'assistente Ryzhuk e apre il pannello in un clic (USE1a).

.DESCRIPTION
  Sei passi, ognuno ripetibile (non rifa' cio' che e' gia' fatto):
    1 Ollama in ascolto su 11434 (altrimenti `ollama serve` nascosto).
    2 Il modello Chat:Model e' in `ollama list`? Se manca stampa la riga `ollama pull <modello>`: NON scarica mai nulla.
    3 Pubblicazione Release dell'host e della tray in %LOCALAPPDATA%\RyzhukAssistantApp\<commit-di-main>,
      solo se main e' cambiato, sempre da un export pulito di main (git archive in una cartella temporanea,
      poi rimossa): modifiche non committate o file non tracciati non entrano mai nella pubblicazione.
      Copia anche start/stop-assistant.ps1 (versione committata) in <commit>\scripts per il collegamento.
    4 Host: se la porta risponde a GET /v1/assistant/status (anche 401 = vivo) non fa nulla, altrimenti lo avvia
      nascosto con pid file e log nella cartella dell'app e aspetta che risponda.
    5 Tray: avviata se non e' gia' in esecuzione.
    6 Pannello: solo se la porta e' in mano al nostro host pubblicato, legge il token del proprietario dallo store protetto (DPAPI, mai stampato), chiede un codice
      monouso a POST /v1/assistant/panel/login-code e apre il collegamento nel browser predefinito.
  Il token e il codice non vengono mai scritti su schermo, su file o nei log.

.PARAMETER WhatIf
  Prova a vuoto: stampa ogni passo senza avviare, pubblicare o creare nulla (solo controlli in sola lettura).

.PARAMETER Port
  Porta dell'host (predefinita: RYZHUK_ASSISTANT_PORT oppure 8802).

.PARAMETER DataDir
  Cartella dati (predefinita: RYZHUK_ASSISTANT_DATA oppure %LOCALAPPDATA%\RyzhukAssistant). Per i test.

.PARAMETER AppDir
  Cartella delle pubblicazioni (predefinita: %LOCALAPPDATA%\RyzhukAssistantApp). Per i test.
#>
[CmdletBinding()]
param(
    [switch]$WhatIf,
    [ValidateRange(1, 65535)][int]$Port = 0,
    [string]$DataDir,
    [string]$AppDir
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'

$TotalSteps = 6
$OllamaPort = 11434
$HostExeName = 'Ryzhuk.Assistant.Host.exe'
$TrayExeName = 'Ryzhuk.Assistant.Tray.exe'

function Write-Step([int]$Number, [string]$Text) {
    if ($WhatIf) { Write-Host "[WhatIf] $Number/$TotalSteps $Text" } else { Write-Host "[$Number/$TotalSteps] $Text" }
}

function Write-Detail([string]$Text) { Write-Host "         $Text" }

function Test-TcpListening([int]$TargetPort) {
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $attempt = $client.ConnectAsync('127.0.0.1', $TargetPort)
        return ($attempt.Wait(750) -and $client.Connected)
    } catch {
        return $false
    } finally {
        $client.Dispose()
    }
}

function New-LoopbackHttpClient {
    Add-Type -AssemblyName System.Net.Http
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.UseProxy = $false
    $handler.AllowAutoRedirect = $false
    $handler.UseCookies = $false
    $client = New-Object System.Net.Http.HttpClient($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(5)
    return $client
}

# HTTP status of the loopback API, or 0 when nothing answers. 401 means "alive, wants a token".
function Get-AssistantStatusCode([int]$TargetPort) {
    $client = New-LoopbackHttpClient
    try {
        $response = $client.GetAsync("http://127.0.0.1:$TargetPort/v1/assistant/status").GetAwaiter().GetResult()
        try { return [int]$response.StatusCode } finally { $response.Dispose() }
    } catch {
        return 0
    } finally {
        $client.Dispose()
    }
}

function Test-AssistantAlive([int]$TargetPort) {
    $status = Get-AssistantStatusCode $TargetPort
    return ($status -eq 200 -or $status -eq 401)
}

# True only when every listener on the port is a Ryzhuk.Assistant.Host.exe under <AppDir>\<commit>\host (anything else: false).
function Test-ListenerIsOurHost([int]$TargetPort, [string]$AppRoot) {
    try {
        $owners = @(Get-NetTCPConnection -State Listen -LocalPort $TargetPort -ErrorAction Stop | Select-Object -ExpandProperty OwningProcess -Unique)
    } catch {
        return $false
    }
    if ($owners.Count -eq 0) { return $false }
    $root = [System.IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($AppRoot)).TrimEnd('\') + '\'
    foreach ($ownerPid in $owners) {
        $path = $null
        try { $path = (Get-Process -Id $ownerPid -ErrorAction Stop).Path } catch { $path = $null }
        if (-not $path) { return $false }
        $full = [System.IO.Path]::GetFullPath($path)
        if (-not $full.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { return $false }
        $rest = @($full.Substring($root.Length).Split('\'))
        if ($rest.Count -ne 3 -or $rest[1] -ine 'host' -or $rest[2] -ine $HostExeName) { return $false }
    }
    return $true
}

function Wait-Until([scriptblock]$Condition, [int]$TimeoutSeconds) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return [bool](& $Condition)
}

function Get-GitValue([string]$RepoRoot, [string[]]$GitArgs) {
    $git = Get-Command git -ErrorAction SilentlyContinue
    if (-not $git) { return $null }
    try {
        $out = & $git.Source -C $RepoRoot @GitArgs 2>$null
    } catch {
        return $null
    }
    if ($LASTEXITCODE -ne 0 -or -not $out) { return $null }
    return ([string]($out | Select-Object -First 1)).Trim()
}

# Mirrors Ryzhuk.Assistant.Tray.ModelCheck: first column of `ollama list`, a name without tag means :latest.
function Test-ModelInstalled([string]$Model, [string[]]$ListLines) {
    $normalize = { param($n) if ($n.Contains(':')) { $n } else { "${n}:latest" } }
    $wanted = & $normalize $Model
    foreach ($raw in $ListLines) {
        $line = ([string]$raw).Trim([char]0xFEFF, [char]13, [char]32, [char]9)
        if ($line.Length -eq 0) { continue }
        $name = ($line -split '\s+')[0]
        if ($name -ieq 'NAME') { continue }
        if ((& $normalize $name) -ieq $wanted) { return $true }
    }
    return $false
}

function Get-ConfiguredModel([string]$RepoRoot, [string]$PublishedHostDir) {
    if ($env:Chat__Model) { return $env:Chat__Model }
    foreach ($candidate in @((Join-Path $RepoRoot 'src\Ryzhuk.Assistant.Api\appsettings.json'), $(if ($PublishedHostDir) { Join-Path $PublishedHostDir 'appsettings.json' }))) {
        if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            $json = Get-Content -LiteralPath $candidate -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($json.PSObject.Properties['Chat'] -and $json.Chat.PSObject.Properties['Model']) { return [string]$json.Chat.Model }
        }
    }
    return $null
}

# Owner token from the DPAPI-protected store the host writes (same entropy as LocalSecretBox). Never printed, never logged.
function Read-OwnerToken([string]$TokenPath) {
    if (-not (Test-Path -LiteralPath $TokenPath -PathType Leaf)) { return $null }
    try {
        Add-Type -AssemblyName System.Security
        $entropy = [System.Text.Encoding]::UTF8.GetBytes('ryzhuk-assistant/owner-secret/v1')
        $plain = [System.Security.Cryptography.ProtectedData]::Unprotect([System.IO.File]::ReadAllBytes($TokenPath), $entropy, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
        $text = [System.Text.Encoding]::UTF8.GetString($plain).Trim()
        if ($text -match '^[A-Za-z0-9_-]{43}$') { return $text }
        return $null
    } catch {
        return $null
    }
}

# Asks for a one-time login code and returns the loopback login URL, or $null. Failures print a generic message only.
function New-PanelLoginUrl([int]$TargetPort, [string]$Token) {
    $client = New-LoopbackHttpClient
    try {
        $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, "http://127.0.0.1:$TargetPort/v1/assistant/panel/login-code")
        $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $Token)
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            if ([int]$response.StatusCode -eq 401 -or [int]$response.StatusCode -eq 403) { Write-Host 'Token non accettato dall''assistente: il pannello non viene aperto.'; return $null }
            if ([int]$response.StatusCode -ne 200) { Write-Host "Impossibile ottenere il codice di accesso (HTTP $([int]$response.StatusCode))."; return $null }
            $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        } finally { $response.Dispose(); $request.Dispose() }
        if ($body.Length -gt 4096) { Write-Host 'Risposta dell''assistente non valida: pannello non aperto.'; return $null }
        $code = [string]($body | ConvertFrom-Json).code
        if ($code -notmatch '^[\x21-\x7E]{1,1024}$') { Write-Host 'Risposta dell''assistente non valida: pannello non aperto.'; return $null }
        return "http://127.0.0.1:$TargetPort/assistant/login?code=$([Uri]::EscapeDataString($code))"
    } catch {
        Write-Host 'Assistente non raggiungibile o risposta non valida: pannello non aperto.'
        return $null
    } finally {
        $client.Dispose()
    }
}

try {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Questo script funziona solo su Windows.' }

    $repoRoot = Split-Path -Parent $PSScriptRoot
    # Started from a published copy (<AppDir>\<commit>\scripts): git lives in the repository recorded at publish time.
    $runningPublished = Test-Path -LiteralPath (Join-Path $repoRoot '.published') -PathType Leaf
    if (-not $AppDir) { $AppDir = if ($runningPublished) { Split-Path -Parent $repoRoot } else { Join-Path $env:LOCALAPPDATA 'RyzhukAssistantApp' } }
    $gitDir = $null
    if ($runningPublished) {
        $recorded = Join-Path $repoRoot '.repo'
        if (Test-Path -LiteralPath $recorded -PathType Leaf) {
            $gitDir = ([string](Get-Content -LiteralPath $recorded -Encoding UTF8 -TotalCount 1)).Trim()
            if (-not $gitDir -or -not (Test-Path -LiteralPath $gitDir -PathType Container)) { $gitDir = $null }
        }
    } else {
        $gitDir = Get-GitValue $repoRoot @('rev-parse', '--path-format=absolute', '--git-common-dir')
    }
    if (-not $gitDir) { $gitDir = $repoRoot }
    if ($Port -eq 0) {
        $parsed = 0
        $Port = if ([int]::TryParse([string]$env:RYZHUK_ASSISTANT_PORT, [ref]$parsed) -and $parsed -ge 1 -and $parsed -le 65535) { $parsed } else { 8802 }
    }
    # Process-scope only: the host, the tray and the ollama child inherit these.
    if ($DataDir) { $env:RYZHUK_ASSISTANT_DATA = $DataDir }
    $env:RYZHUK_ASSISTANT_PORT = [string]$Port
    $dataRoot = if ($env:RYZHUK_ASSISTANT_DATA) { $env:RYZHUK_ASSISTANT_DATA } else { Join-Path $env:LOCALAPPDATA 'RyzhukAssistant' }

    # ---- 1 Ollama ----
    Write-Step 1 "Servizio ollama (porta $OllamaPort)"
    $ollamaUp = Test-TcpListening $OllamaPort
    $ollama = Get-Command ollama -ErrorAction SilentlyContinue
    if ($ollamaUp) {
        Write-Detail 'gia'' in ascolto: non faccio nulla.'
    } elseif (-not $ollama) {
        Write-Detail 'Ollama non e'' installato (comando `ollama` non trovato): installalo da https://ollama.com e rilancia. Continuo senza.'
    } elseif ($WhatIf) {
        Write-Detail 'non in ascolto: avvierei `ollama serve` nascosto.'
    } else {
        Write-Detail 'non in ascolto: avvio `ollama serve` nascosto.'
        Start-Process -FilePath $ollama.Source -ArgumentList 'serve' -WindowStyle Hidden | Out-Null
        if (Wait-Until { Test-TcpListening $OllamaPort } 20) { $ollamaUp = $true } else { Write-Detail 'Ollama non risponde ancora: continuo, i modelli potrebbero non essere pronti.' }
    }

    # ---- 3 (resolved early: the published folder also holds the appsettings used by step 2) ----
    $mainFull = Get-GitValue $gitDir @('rev-parse', 'main')
    if (-not $mainFull -and $runningPublished) { $mainFull = Split-Path -Leaf $repoRoot }
    $short = if ($mainFull) { $mainFull.Substring(0, [Math]::Min(8, $mainFull.Length)) } else { $null }
    $pubDir = if ($short) { Join-Path $AppDir $short } else { $null }
    $published = ($pubDir -and (Test-Path -LiteralPath (Join-Path $pubDir '.published') -PathType Leaf))

    # ---- 2 Model ----
    Write-Step 2 'Modello di chat'
    $model = Get-ConfiguredModel $repoRoot $(if ($published) { Join-Path $pubDir 'host' } else { $null })
    if (-not $model) {
        Write-Detail 'Chat:Model non trovato nella configurazione: salto il controllo.'
    } elseif ($model.Length -gt 128 -or $model -notmatch '^[A-Za-z0-9][A-Za-z0-9._/:-]*$') {
        Write-Detail 'Chat:Model ha un nome non valido: controlla appsettings.json.'
    } elseif (-not $ollama -or -not $ollamaUp) {
        Write-Detail "modello atteso: $model (Ollama non e' attivo: controllo rimandato)."
    } else {
        $list = @()
        try { $list = @(& $ollama.Source list 2>$null) } catch { $list = @() }
        if (Test-ModelInstalled $model $list) {
            Write-Detail "modello $model presente."
        } else {
            Write-Detail "modello $model NON presente. Per scaricarlo (non lo faccio da solo) esegui:"
            Write-Detail "ollama pull $model"
        }
    }

    # ---- 3 Publish ----
    Write-Step 3 'Pubblicazione Release (dotnet publish da un export pulito di main, solo se main e'' cambiato)'
    if (-not $short) {
        if ($WhatIf) { Write-Detail 'git o il branch main non disponibili: non posso determinare il commit.' } else { throw 'Impossibile leggere HEAD di main (git assente o branch main mancante).' }
    } elseif ($published) {
        Write-Detail "gia' pubblicato: $pubDir"
    } elseif ($WhatIf) {
        Write-Detail "pubblicherei host e tray (dotnet publish -c Release) da un export pulito di main (git archive, mai la cartella di lavoro) in $pubDir"
    } else {
        $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
        if (-not $dotnet) { throw 'dotnet non trovato nel PATH: impossibile pubblicare.' }
        $git = Get-Command git -ErrorAction SilentlyContinue
        if (-not $git) { throw 'git non trovato nel PATH: impossibile esportare main.' }
        $staging = Join-Path $AppDir "$short.tmp"
        $exportDir = Join-Path $AppDir "$short.src"
        $exportZip = Join-Path $AppDir "$short.zip"
        try {
            foreach ($leftover in @($staging, $exportDir, $exportZip)) {
                if (Test-Path -LiteralPath $leftover) { Remove-Item -LiteralPath $leftover -Recurse -Force }
            }
            New-Item -ItemType Directory -Path $staging -Force | Out-Null
            # Only committed content of main: uncommitted or untracked files in any checkout can never reach the published host.
            Write-Detail "esporto main ($short) con git archive"
            & $git.Source -C $gitDir archive --format=zip -o $exportZip $mainFull
            if ($LASTEXITCODE -ne 0) { throw 'git archive di main non riuscito.' }
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [System.IO.Compression.ZipFile]::ExtractToDirectory($exportZip, $exportDir)
            foreach ($project in @(@('Ryzhuk.Assistant.Host', 'host'), @('Ryzhuk.Assistant.Tray', 'tray'))) {
                Write-Detail "dotnet publish $($project[0])"
                & $dotnet.Source publish (Join-Path $exportDir "src\$($project[0])") -c Release -o (Join-Path $staging $project[1]) --nologo -v q | Out-Null
                if ($LASTEXITCODE -ne 0) { throw "dotnet publish $($project[0]) non riuscito." }
            }
            # Committed copies of the start/stop scripts: the desktop shortcut runs these, not the editable checkout.
            New-Item -ItemType Directory -Path (Join-Path $staging 'scripts') -Force | Out-Null
            foreach ($name in @('start-assistant.ps1', 'stop-assistant.ps1')) {
                $source = Join-Path $exportDir "scripts\$name"
                if (Test-Path -LiteralPath $source -PathType Leaf) { Copy-Item -LiteralPath $source -Destination (Join-Path $staging "scripts\$name") }
            }
            Set-Content -LiteralPath (Join-Path $staging '.repo') -Value $gitDir -Encoding UTF8
            Set-Content -LiteralPath (Join-Path $staging '.published') -Value $mainFull -Encoding ASCII
            if (Test-Path -LiteralPath $pubDir) { Remove-Item -LiteralPath $pubDir -Recurse -Force }
            Move-Item -LiteralPath $staging -Destination $pubDir
        } finally {
            foreach ($temporary in @($staging, $exportDir, $exportZip)) {
                if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Recurse -Force -ErrorAction SilentlyContinue }
            }
        }
        $published = $true
        Write-Detail "pubblicato in $pubDir"
    }

    # ---- 4 Host ----
    Write-Step 4 "Host (porta $Port)"
    $hostAlive = Test-AssistantAlive $Port
    if ($hostAlive) {
        Write-Detail 'gia'' in esecuzione: non lo riavvio.'
    } elseif ($WhatIf) {
        Write-Detail "non risponde: avvierei il host nascosto da $pubDir\host con pid file e log in $AppDir e aspetterei fino a 60 s."
    } else {
        $hostExe = Join-Path (Join-Path $pubDir 'host') $HostExeName
        if (-not (Test-Path -LiteralPath $hostExe -PathType Leaf)) { throw "Host non trovato: $hostExe" }
        $logDir = Join-Path $AppDir 'logs'
        New-Item -ItemType Directory -Path $logDir -Force | Out-Null
        $outLog = Join-Path $logDir 'host.out.log'
        $errLog = Join-Path $logDir 'host.err.log'
        $proc = Start-Process -FilePath $hostExe -WorkingDirectory (Join-Path $pubDir 'host') -WindowStyle Hidden -PassThru -RedirectStandardOutput $outLog -RedirectStandardError $errLog
        # pid + start time: stop-assistant.ps1 refuses a recycled pid.
        Set-Content -LiteralPath (Join-Path $AppDir 'host.pid') -Value ('{0};{1}' -f $proc.Id, $proc.StartTime.ToUniversalTime().Ticks) -Encoding ASCII
        Write-Detail "avviato (pid $($proc.Id)), attendo che risponda..."
        $ready = Wait-Until { $proc.Refresh(); $proc.HasExited -or (Test-AssistantAlive $Port) } 60
        if ($proc.HasExited) { throw "L'host si e' fermato subito. Vedi il log: $errLog" }
        if (-not $ready) { throw "L'host non risponde entro 60 s sulla porta $Port. Vedi il log: $errLog" }
        Write-Detail 'pronto.'
    }

    # ---- 5 Tray ----
    Write-Step 5 'Tray'
    if (Get-Process -Name 'Ryzhuk.Assistant.Tray' -ErrorAction SilentlyContinue) {
        Write-Detail 'gia'' in esecuzione.'
    } elseif ($WhatIf) {
        Write-Detail 'non in esecuzione: la avvierei.'
    } else {
        $trayExe = if ($pubDir) { Join-Path (Join-Path $pubDir 'tray') $TrayExeName } else { $null }
        if ($trayExe -and (Test-Path -LiteralPath $trayExe -PathType Leaf)) {
            Start-Process -FilePath $trayExe -WorkingDirectory (Split-Path -Parent $trayExe) | Out-Null
            Write-Detail 'avviata.'
        } else {
            Write-Detail 'tray non pubblicata: la salto.'
        }
    }

    # ---- 6 Panel ----
    Write-Step 6 'Pannello'
    if ($WhatIf) {
        Write-Detail 'leggerei il token dallo store protetto (non lo stampo), chiederei un codice monouso con'
        Write-Detail "POST http://127.0.0.1:$Port/v1/assistant/panel/login-code e aprirei nel browser"
        Write-Detail "http://127.0.0.1:$Port/assistant/login con il codice monouso (mai mostrato)"
    } else {
        # The decrypted token goes only to our own published host, never to whatever else listens on the port.
        $token = $null
        $ownHost = Test-ListenerIsOurHost $Port $AppDir
        if ($ownHost) { $token = Read-OwnerToken (Join-Path $dataRoot 'owner.token') }
        if (-not $ownHost) {
            Write-Detail "Il processo in ascolto sulla porta $Port non e' l'host pubblicato: non invio il token e non apro il pannello."
        } elseif (-not $token) {
            Write-Detail "Token del proprietario non leggibile: il pannello non viene aperto. Apri http://127.0.0.1:$Port/assistant e incolla il token."
        } else {
            $url = New-PanelLoginUrl $Port $token
            $token = $null
            if ($url) {
                Start-Process $url | Out-Null
                $url = $null
                Write-Detail 'pannello aperto nel browser.'
            }
        }
    }

    Write-Host ''
    Write-Host $(if ($WhatIf) { 'Prova a vuoto completata: nulla e'' stato avviato.' } else { 'Fatto.' })
    exit 0
} catch {
    Write-Host "ERRORE: $($_.Exception.Message)"
    exit 1
}
