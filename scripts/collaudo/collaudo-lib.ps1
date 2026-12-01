<#
.SYNOPSIS
  Shared functions of the owner-PC acceptance run (COLLAUDO1): route parser, response classifier, real-data-dir refusal,
  secret redaction, one HTTP read call and the Italian Markdown of the read sweep. Dot-sourced by tour-proprietario.ps1,
  collaudo-pc.ps1 and scripts/tests/collaudo-selftest.ps1. Defines functions only: running it changes nothing.
  Windows PowerShell 5.1 is the floor.
#>

# Labels of the report, in plain Italian (docs/process/COMUNICAZIONE.md COM9). Never translate them back in code.
$script:EsitoVa = 'VA'
$script:EsitoAttesa = 'RISPOSTA ATTESA'
$script:EsitoNonVa = 'NON VA'
$script:EsitoSaltata = 'SALTATA'

# Status codes that a read page may answer with and still be working (a missing parameter, a missing item, a closed door).
$script:CodiciAttesi = @(400, 401, 403, 404, 409, 412, 422, 428)  # 422: query parameter missing (e.g. GET /memories/search without q)
# Group prefix of every assistant route: TrustRouteTable.Prefix.
$script:PrefissoRotte = '/v1/assistant'
# Owner origin headers, the same ones the tests send (SecretsNeverLeakTests.cs).
$script:IntestazioniProprietario = [ordered]@{ 'X-Ryzhuk-Origin-Type' = 'owner_command'; 'X-Ryzhuk-Origin-Channel' = 'local_cli' }

# Absolute path of the folder the real assistant uses: the same rule as AssistantDataPaths.ResolveRootDirectory (no override).
function Get-CollaudoRealDataDir {
    $base = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    return (Join-Path $base 'RyzhukAssistant')
}

function ConvertTo-CollaudoFullPath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $sep = [IO.Path]::DirectorySeparatorChar
    return $full.TrimEnd($sep, [IO.Path]::AltDirectorySeparatorChar)
}

# True when $Path is the real data dir or lies inside it. Fail closed: an unreadable path counts as real.
function Test-CollaudoRealDataDir([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return $true }
    try {
        $candidate = ConvertTo-CollaudoFullPath $Path
        $real = ConvertTo-CollaudoFullPath (Get-CollaudoRealDataDir)
    }
    catch { return $true }
    if ($candidate.Equals($real, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    $sep = [string][IO.Path]::DirectorySeparatorChar
    return $candidate.StartsWith($real + $sep, [StringComparison]::OrdinalIgnoreCase)
}

# Every "GET /x" row of the trust route table without a path parameter, in file order, without duplicates.
function Get-CollaudoGetRoutes([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "route table not found: $Path" }
    $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $seen = New-Object 'System.Collections.Generic.HashSet[string]'
    $routes = New-Object 'System.Collections.Generic.List[string]'
    foreach ($m in [regex]::Matches($text, '"GET (/[^"\s]*)"')) {
        $route = $m.Groups[1].Value
        if ($route.Contains('{')) { continue }
        if ($seen.Add($route)) { $routes.Add($route) }
    }
    return $routes.ToArray()
}

# "GET /x" rows of the OutsideGroup array (pages mapped on the app, not under /v1/assistant): they are called without the group prefix.
function Get-CollaudoOutsideGroupRoutes([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "route table not found: $Path" }
    $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $block = [regex]::Match($text, '(?s)OutsideGroup\s*=\s*\[(.*?)\]')
    $found = New-Object 'System.Collections.Generic.List[string]'
    if ($block.Success) {
        foreach ($m in [regex]::Matches($block.Groups[1].Value, '"GET (/[^"\s]*)"')) { $found.Add($m.Groups[1].Value) }
    }
    return $found.ToArray()
}

# Server-sent-event routes: the sweep reads only the response headers and closes.
function Test-CollaudoSseRoute([string]$Route) { return ($Route -match '/events$') }

# 2xx works; the listed 4xx are an answer the page is allowed to give; everything else (5xx, 3xx, other 4xx, timeout, connection error) does not.
function Get-CollaudoEsito([int]$Code, [bool]$Fallita = $false) {
    if ($Fallita) { return $script:EsitoNonVa }
    if ($Code -ge 200 -and $Code -le 299) { return $script:EsitoVa }
    if ($script:CodiciAttesi -contains $Code) { return $script:EsitoAttesa }
    return $script:EsitoNonVa
}

# The PowerShell program that runs this script: the process path, unless the host is wrapped (dotnet pwsh.dll), then pwsh or powershell from PATH.
function Get-CollaudoPsExe {
    $p = (Get-Process -Id $PID).Path
    if ($p -and ([IO.Path]::GetFileNameWithoutExtension($p) -in @('pwsh', 'powershell'))) { return $p }
    foreach ($n in @('pwsh', 'powershell')) {
        $c = Get-Command $n -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($c) { return $c.Source }
    }
    throw 'no pwsh or powershell found on PATH'
}

# Replace every secret (token, temp path, home path) in $Text by a mask. Longest secret first; very short ones are ignored.
function Protect-CollaudoText([string]$Text, [string[]]$Secrets) {
    if ($null -eq $Text) { return '' }
    $out = $Text
    $list = @($Secrets | Where-Object { $_ -and $_.Length -ge 4 } | Sort-Object -Property Length -Descending)
    foreach ($s in $list) {
        $out = $out.Replace($s, '[nascosto]')
        $out = $out.Replace($s.Replace('\', '/'), '[nascosto]')
        $out = $out.Replace($s.Replace('/', '\'), '[nascosto]')
    }
    return $out
}

# First $Max characters of the first non-empty line, secrets masked.
function Get-CollaudoSnippet([string]$Text, [string[]]$Secrets, [int]$Max = 120) {
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $clean = Protect-CollaudoText $Text $Secrets
    $first = ($clean -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1)
    if (-not $first) { return '' }
    $first = $first.Trim()
    if ($first.Length -gt $Max) { $first = $first.Substring(0, $Max) }
    return $first
}

# One request with the owner token. Returns Code (0 when none), Fallita (timeout or connection error), Errore, Corpo (empty for streams).
# $CorpoJson: a JSON text sent as the body (UTF-8). The timeout covers the headers AND the body read: a stalled body counts as no answer.
function Invoke-CollaudoRichiesta([string]$Metodo, [string]$Url, [string]$Token, [string]$CorpoJson = '', [int]$TimeoutSec = 15, [bool]$Flusso = $false, [hashtable]$Intestazioni = @{}) {
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromMilliseconds([int]::MaxValue)
    $cts = New-Object System.Threading.CancellationTokenSource
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $res = [ordered]@{ Code = 0; Fallita = $false; Errore = ''; Corpo = '' }
    try {
        $req = New-Object System.Net.Http.HttpRequestMessage ((New-Object System.Net.Http.HttpMethod $Metodo)), $Url
        [void]$req.Headers.TryAddWithoutValidation('Authorization', "Bearer $Token")
        # Owner origin headers; a step may replace one, and an empty value removes it (e.g. no channel for a self-initiative origin).
        $intest = [ordered]@{}
        foreach ($k in $script:IntestazioniProprietario.Keys) { $intest[$k] = $script:IntestazioniProprietario[$k] }
        foreach ($k in $Intestazioni.Keys) { $intest["$k"] = "$($Intestazioni[$k])" }
        foreach ($k in $intest.Keys) { if ($intest[$k] -ne '') { [void]$req.Headers.TryAddWithoutValidation($k, $intest[$k]) } }
        if ($CorpoJson) { $req.Content = New-Object System.Net.Http.StringContent $CorpoJson, ([Text.Encoding]::UTF8), 'application/json' }
        $cts.CancelAfter($TimeoutSec * 1000)
        $resp = $client.SendAsync($req, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead, $cts.Token).GetAwaiter().GetResult()
        try {
            $res.Code = [int]$resp.StatusCode
            if (-not $Flusso) {
                # ReadAsStringAsync has no cancellation overload on 5.1: wait for it with what is left of the timeout.
                $task = $resp.Content.ReadAsStringAsync()
                $left = [Math]::Max(1, [int]($TimeoutSec * 1000 - $sw.ElapsedMilliseconds))
                if (-not $task.Wait($left)) { $cts.Cancel(); throw 'body read timed out' }
                $res.Corpo = $task.GetAwaiter().GetResult()
            }
        }
        finally { $resp.Dispose() }
    }
    catch {
        $res.Fallita = $true
        $inner = $_.Exception
        while ($inner.InnerException) { $inner = $inner.InnerException }
        $res.Errore = if ($cts.IsCancellationRequested) { "nessuna risposta entro $TimeoutSec secondi" } else { $inner.Message }
    }
    finally { $cts.Dispose(); $client.Dispose() }
    return $res
}

function Invoke-CollaudoGet([string]$Url, [string]$Token, [int]$TimeoutSec = 15, [bool]$Flusso = $false) {
    return (Invoke-CollaudoRichiesta -Metodo 'GET' -Url $Url -Token $Token -TimeoutSec $TimeoutSec -Flusso $Flusso)
}

# ---- Process, environment and clean-up helpers (shared by the orchestrator, the tour and the self-test)

# True on Windows (including Windows PowerShell 5.1, where $IsLinux and $IsMacOS do not exist).
function Test-CollaudoWindows { return (-not $IsLinux -and -not $IsMacOS) }

# Remove every RYZHUK_ASSISTANT_* variable of this process: a host variable inherited from the parent shell must never reach a child.
function Clear-CollaudoEnv {
    # RYZHUK_ASSISTANT_* and RYZHUK_OS_* (e.g. RYZHUK_OS_ADAPTER_URL) inherited from the owner's shell must not steer the throwaway host.
    foreach ($e in @([Environment]::GetEnvironmentVariables().Keys | Where-Object { ("$_" -like 'RYZHUK_ASSISTANT_*') -or ("$_" -like 'RYZHUK_OS_*') })) {
        [Environment]::SetEnvironmentVariable("$e", $null)
    }
}

# Re-review B (COLLAUDO1): the throwaway host must never reach the owner's real Ryzhuk OS (its default adapter URL is loopback 8801).
# Port 9 (discard) on loopback refuses at once, so every Ryzhuk OS read answers "unavailable" instead of real memory.
$script:CollaudoRyzhukOsSpento = 'http://127.0.0.1:9/api/assistant-adapter/v1'
function Set-CollaudoRyzhukOsIsolato { [Environment]::SetEnvironmentVariable('RYZHUK_OS_ADAPTER_URL', $script:CollaudoRyzhukOsSpento) }

# One argument of a child command line, quoted for CreateProcess / .NET parsing: spaces, quotes and a trailing backslash are safe.
function ConvertTo-CollaudoArgomento([string]$Text) {
    if ($Text -eq '') { return '""' }
    if ($Text -notmatch '[\s"]') { return $Text }
    $q = [regex]::Replace($Text, '(\\*)"', '$1$1\"')
    $q = [regex]::Replace($q, '(\\+)$', '$1$1')
    return '"' + $q + '"'
}

# Descendants of a process, deepest first (Linux and macOS: pgrep -P only reports direct children, so it is walked).
function Get-CollaudoFigli([int]$ProcessId) {
    $out = New-Object System.Collections.Generic.List[int]
    foreach ($k in @(& pgrep -P $ProcessId 2>$null | ForEach-Object { [int]$_ })) {
        foreach ($d in @(Get-CollaudoFigli $k)) { $out.Add($d) }
        $out.Add($k)
    }
    return $out.ToArray()
}

# Stops ONE process the script started and everything below it, then waits (up to 5 s) until it is really gone.
function Stop-CollaudoAlbero($Proc) {
    if (-not $Proc) { return }
    try {
        if (Test-CollaudoWindows) { & taskkill /PID $Proc.Id /T /F 2>$null | Out-Null }
        else { foreach ($k in @(Get-CollaudoFigli $Proc.Id)) { Stop-Process -Id $k -Force -ErrorAction SilentlyContinue } }
    } catch {}
    try { Stop-Process -Id $Proc.Id -Force -ErrorAction SilentlyContinue } catch {}
    try { [void]$Proc.WaitForExit(5000) } catch {}
}

# Removes a throwaway folder; retries because on Windows a just-stopped host still holds its files for a moment. True when it is gone.
function Remove-CollaudoDir([string]$Path, [int]$Tentativi = 5, [scriptblock]$Rimuovi = { param($p) Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction Stop }) {
    for ($i = 0; $i -lt $Tentativi; $i++) {
        if (-not (Test-Path -LiteralPath $Path)) { return $true }
        try { & $Rimuovi $Path } catch { Start-Sleep -Milliseconds 400 }
    }
    return (-not (Test-Path -LiteralPath $Path))
}

# One child process at a time, output to files, timeout; on timeout the whole tree of THAT process is stopped.
function Invoke-CollaudoFiglio([string]$File, [string[]]$Argomenti, [int]$TimeoutSec, [string]$Log, [string]$Dir = (Get-Location).Path) {
    $argList = @($Argomenti | ForEach-Object { ConvertTo-CollaudoArgomento "$_" })
    $sp = @{ FilePath = $File; ArgumentList = $argList; PassThru = $true; WorkingDirectory = $Dir
        RedirectStandardOutput = $Log; RedirectStandardError = ($Log + '.err') }
    if (Test-CollaudoWindows) { $sp.WindowStyle = 'Hidden' }
    $p = Start-Process @sp
    $null = $p.Handle
    $timedOut = $false
    if (-not $p.WaitForExit($TimeoutSec * 1000)) { $timedOut = $true; Stop-CollaudoAlbero $p }
    else { $p.WaitForExit() }
    $code = if ($timedOut) { -1 } else { $p.ExitCode }
    return [pscustomobject]@{ Code = $code; TimedOut = $timedOut }
}

# Phase 4 verdict from the read sweep: a sweep where no page answered 2xx proves nothing (token refused, foreign listener).
function Get-CollaudoEsitoGiro([int]$Va, [int]$NonVa) {
    if ($Va -le 0 -or $NonVa -gt 0) { return $script:EsitoNonVa }
    return $script:EsitoVa
}

# Phase 4 may skip the build only when phase 3 really ran green (it builds the host).
function Get-CollaudoCostruito([string]$EsitoFase3) { return ($EsitoFase3 -eq $script:EsitoVa) }

# True when at least $MaxSec seconds passed since $Inizio (UTC): the tour stops itself before the orchestrator would kill it.
function Test-CollaudoScaduto([datetime]$Inizio, [int]$MaxSec) { return (([datetime]::UtcNow - $Inizio).TotalSeconds -ge $MaxSec) }

# Markdown section (Italian) of the read sweep. $Risultati: objects with Rotta, Esito, Codice, Dettaglio.
function ConvertTo-CollaudoGiroMarkdown($Risultati) {
    $all = @($Risultati | ForEach-Object { $_ })
    $va = @($all | Where-Object { $_.Esito -eq $script:EsitoVa })
    $att = @($all | Where-Object { $_.Esito -eq $script:EsitoAttesa })
    $non = @($all | Where-Object { $_.Esito -eq $script:EsitoNonVa })
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('## Giro delle pagine di lettura')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine("Pagine provate: $($all.Count). $($script:EsitoVa): $($va.Count). $($script:EsitoAttesa): $($att.Count). $($script:EsitoNonVa): $($non.Count).")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('- ' + $script:EsitoVa + ': la pagina ha risposto bene.')
    [void]$sb.AppendLine('- ' + $script:EsitoAttesa + ': la pagina ha detto di no in un modo previsto (manca un dato, non esiste, porta chiusa).')
    [void]$sb.AppendLine('- ' + $script:EsitoNonVa + ': la pagina si è rotta o non ha risposto; ognuna diventa un lavoro da fare.')
    [void]$sb.AppendLine('')
    if ($non.Count -gt 0) {
        [void]$sb.AppendLine("### $($script:EsitoNonVa)")
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine('| Pagina | Codice | Prima riga dell''errore |')
        [void]$sb.AppendLine('|---|---|---|')
        foreach ($r in $non) { [void]$sb.AppendLine("| $($r.Rotta) | $($r.Codice) | $(($r.Dettaglio -replace '\|', '/')) |") }
        [void]$sb.AppendLine('')
    }
    else { [void]$sb.AppendLine("Nessuna pagina in $($script:EsitoNonVa)."); [void]$sb.AppendLine('') }
    if ($att.Count -gt 0) {
        [void]$sb.AppendLine("### $($script:EsitoAttesa)")
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine('| Pagina | Codice | Inizio della risposta |')
        [void]$sb.AppendLine('|---|---|---|')
        foreach ($r in $att) { [void]$sb.AppendLine("| $($r.Rotta) | $($r.Codice) | $(($r.Dettaglio -replace '\|', '/')) |") }
        [void]$sb.AppendLine('')
    }
    [void]$sb.AppendLine("### $($script:EsitoVa)")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((($va | ForEach-Object { $_.Rotta }) -join ', '))
    return $sb.ToString()
}

# ---- Scenario catalogue (COLLAUDO1B): data in scenari.psd1, run here. A step: Metodo, Percorso, Attesi (+ Corpo, Intestazioni, Cattura,
# Controlli, Pulizia, Salta, SaltaSe, MotivoSalta). {name} in Percorso/Corpo/Intestazioni/Controlli is a value captured by an earlier step.

$script:MetodiAmmessi = @('GET', 'POST', 'PUT', 'PATCH', 'DELETE')
$script:TipiControllo = @('Presente', 'Uguale', 'Contiene', 'NonContiene', 'Vuoto', 'NonVuoto')
$script:PatternSegnaposto = '\{([A-Za-z0-9_.]+)\}'

function Import-CollaudoScenari([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "scenario catalogue not found: $Path" }
    $d = Import-PowerShellDataFile -LiteralPath $Path
    return @($d.Scenari)
}

function Get-CollaudoSegnaposti($Value) {
    $out = New-Object System.Collections.Generic.List[string]
    if ($Value -is [string]) { foreach ($m in [regex]::Matches($Value, $script:PatternSegnaposto)) { $out.Add($m.Groups[1].Value) } }
    elseif ($Value -is [System.Collections.IDictionary]) { foreach ($k in $Value.Keys) { foreach ($x in @(Get-CollaudoSegnaposti $Value[$k])) { $out.Add($x) } } }
    elseif ($Value -is [System.Collections.IEnumerable]) { foreach ($i in $Value) { foreach ($x in @(Get-CollaudoSegnaposti $i)) { $out.Add($x) } } }
    return $out.ToArray()
}

# Problems of a catalogue (empty = fine): ids, titles, the three mandatory fields of every step, and every {name} captured before use.
function Test-CollaudoScenari($Scenari) {
    $p = New-Object System.Collections.Generic.List[string]
    $ids = @{}
    foreach ($s in @($Scenari)) {
        $id = "$($s.Id)"
        if ($ids.ContainsKey($id)) { $p.Add("scenario ${id}: id repeated") }
        $ids[$id] = $true
        if ([string]::IsNullOrWhiteSpace($s.Titolo)) { $p.Add("scenario ${id}: no title") }
        if (@($s.Passi).Count -eq 0) { $p.Add("scenario ${id}: no steps") }
        $note = @{}
        $n = 0
        foreach ($st in @($s.Passi)) {
            $n++
            $w = "scenario ${id} step ${n}"
            if ($script:MetodiAmmessi -notcontains "$($st.Metodo)") { $p.Add("${w}: Metodo missing or unknown") }
            if (-not ("$($st.Percorso)").StartsWith('/')) { $p.Add("${w}: Percorso must start with /") }
            if (@($st.Attesi).Count -eq 0 -and -not $st.Salta) { $p.Add("${w}: Attesi missing") }
            foreach ($c in @($st.Controlli)) { if ($c -and ($script:TipiControllo -notcontains "$($c.Tipo)")) { $p.Add("${w}: unknown Controllo '$($c.Tipo)'") } }
            if (-not $st.Salta) { foreach ($name in @(@(Get-CollaudoSegnaposti $st.Percorso) + @(Get-CollaudoSegnaposti $st.Corpo) + @(Get-CollaudoSegnaposti $st.Intestazioni) + @(Get-CollaudoSegnaposti $st.Controlli))) {
                if (-not $note.ContainsKey($name)) { $p.Add("${w}: {$name} is not captured before") }
            } }
            foreach ($c in @($st.Cattura)) { if ($c) { $note["$c"] = $true } }
        }
    }
    return $p.ToArray()
}

# Replaces {name} by the captured value in strings, hashtables and arrays; an unknown name stays as it is.
function Expand-CollaudoSegnaposto($Value, [hashtable]$Catture) {
    if ($Value -is [string]) {
        return [regex]::Replace($Value, $script:PatternSegnaposto, { param($m) $k = $m.Groups[1].Value; if ($Catture.ContainsKey($k)) { "$($Catture[$k])" } else { $m.Value } })
    }
    if ($Value -is [System.Collections.IDictionary]) {
        $o = [ordered]@{}
        foreach ($k in $Value.Keys) { $o[$k] = Expand-CollaudoSegnaposto $Value[$k] $Catture }
        return $o
    }
    # The comma keeps a one-element array an array (a function would unwrap it, and "scope": ["*"] would become "scope": "*").
    if ($Value -is [System.Collections.IEnumerable]) { return ,@($Value | ForEach-Object { Expand-CollaudoSegnaposto $_ $Catture }) }
    return $Value
}

function Get-CollaudoValore($Json, [string]$Path) {
    $cur = $Json
    foreach ($seg in $Path.Split('.')) {
        if ($null -eq $cur) { return @{ Trovato = $false; Valore = $null } }
        $prop = $cur.PSObject.Properties[$seg]
        if (-not $prop) { return @{ Trovato = $false; Valore = $null } }
        $cur = $prop.Value
    }
    return @{ Trovato = $true; Valore = $cur }
}

# '' when the check holds, else the reason in plain Italian.
function Test-CollaudoControllo($Controllo, [string]$Corpo, $Json, [hashtable]$Catture) {
    $tipo = "$($Controllo.Tipo)"
    $nome = "$($Controllo.Proprieta)"
    if ($tipo -eq 'Contiene' -or $tipo -eq 'NonContiene') {
        $testo = Expand-CollaudoSegnaposto "$($Controllo.Testo)" $Catture
        $c = $Corpo.IndexOf($testo, [StringComparison]::OrdinalIgnoreCase) -ge 0
        if ($tipo -eq 'Contiene' -and -not $c) { return "la risposta non contiene '$testo'" }
        if ($tipo -eq 'NonContiene' -and $c) { return "la risposta contiene '$testo' e non dovrebbe" }
        return ''
    }
    $v = Get-CollaudoValore $Json $nome
    if (-not $v.Trovato) { return "manca il campo '$nome' nella risposta" }
    switch ($tipo) {
        'Uguale' {
            $atteso = Expand-CollaudoSegnaposto $Controllo.Valore $Catture
            if ("$($v.Valore)" -ne "$atteso") { return "il campo '$nome' vale '$($v.Valore)' invece di '$atteso'" }
        }
        'Vuoto' { if (@($v.Valore).Count -gt 0 -and $null -ne $v.Valore) { return "il campo '$nome' non è vuoto" } }
        'NonVuoto' { if (@($v.Valore).Count -eq 0 -or $null -eq $v.Valore) { return "il campo '$nome' è vuoto" } }
    }
    return ''
}

function New-CollaudoPassoEsito($Passo, [string]$Esito, [int]$Codice, [string]$Dettaglio) {
    return [pscustomobject]@{ Passo = "$($Passo.Metodo) $($Passo.Percorso)"; Esito = $Esito; Codice = $Codice; Dettaglio = $Dettaglio; Pulizia = [bool]$Passo.Pulizia }
}

# One step. $Invia: scriptblock (Metodo, Url, CorpoJson, Intestazioni) -> Code, Fallita, Errore, Corpo. Captures go into $Catture.
function Invoke-CollaudoPasso($Passo, [hashtable]$Catture, [scriptblock]$Invia, [string]$Base, [string[]]$Segreti) {
    if ($Passo.Salta) { return (New-CollaudoPassoEsito $Passo $script:EsitoSaltata 0 "$($Passo.Salta)") }
    $percorso = Expand-CollaudoSegnaposto "$($Passo.Percorso)" $Catture
    if ($percorso -match $script:PatternSegnaposto) { return (New-CollaudoPassoEsito $Passo $script:EsitoNonVa 0 "manca un valore preso da un passo precedente: $($Matches[1])") }
    $corpoJson = ''
    if ($Passo.Corpo) {
        $corpo = Expand-CollaudoSegnaposto $Passo.Corpo $Catture
        $corpoJson = ($corpo | ConvertTo-Json -Depth 8 -Compress)
    }
    $intest = @{}
    if ($Passo.Intestazioni) { $e = Expand-CollaudoSegnaposto $Passo.Intestazioni $Catture; foreach ($k in $e.Keys) { $intest["$k"] = "$($e[$k])" } }
    $r = & $Invia "$($Passo.Metodo)" ($Base + $percorso) $corpoJson $intest
    if ($r.Fallita) { return (New-CollaudoPassoEsito $Passo $script:EsitoNonVa 0 (Get-CollaudoSnippet $r.Errore $Segreti)) }
    $code = [int]$r.Code
    $snip = Get-CollaudoSnippet $r.Corpo $Segreti
    if (@($Passo.SaltaSe) -contains $code) { return (New-CollaudoPassoEsito $Passo $script:EsitoSaltata $code "$($Passo.MotivoSalta)") }
    if (@($Passo.Attesi) -notcontains $code) { return (New-CollaudoPassoEsito $Passo $script:EsitoNonVa $code "codice $code invece di $((@($Passo.Attesi)) -join ' o '): $snip") }
    $json = $null
    $hasChecks = (@($Passo.Controlli | Where-Object { $_ }).Count -gt 0) -or (@($Passo.Cattura | Where-Object { $_ }).Count -gt 0)
    if ($hasChecks -and $r.Corpo) { try { $json = $r.Corpo | ConvertFrom-Json } catch { $json = $null } }
    foreach ($c in @($Passo.Controlli | Where-Object { $_ })) {
        $why = Test-CollaudoControllo $c $r.Corpo $json $Catture
        if ($why) { return (New-CollaudoPassoEsito $Passo $script:EsitoNonVa $code "$why. Risposta: $snip") }
    }
    foreach ($name in @($Passo.Cattura | Where-Object { $_ })) {
        $v = if ($null -ne $json) { Get-CollaudoValore $json "$name" } else { @{ Trovato = $false } }
        if (-not $v.Trovato -or $null -eq $v.Valore -or "$($v.Valore)" -eq '') { return (New-CollaudoPassoEsito $Passo $script:EsitoNonVa $code "manca il campo '$name' da ricordare. Risposta: $snip") }
        $Catture["$name"] = "$($v.Valore)"
    }
    return (New-CollaudoPassoEsito $Passo $script:EsitoVa $code $snip)
}

# One scenario: a failing step stops the rest, but every step marked Pulizia runs anyway. VA = no NON VA and at least one step VA.
function Invoke-CollaudoScenario($Scenario, [scriptblock]$Invia, [string]$Base, [string[]]$Segreti, [hashtable]$Opzioni = @{}) {
    $passi = New-Object System.Collections.Generic.List[object]
    $res = [ordered]@{ Id = [int]$Scenario.Id; Titolo = "$($Scenario.Titolo)"; Esito = $script:EsitoSaltata; Motivo = ''; Passi = @() }
    if ("$($Scenario.Richiede)" -eq 'ModelloLocale' -and -not $Opzioni.ModelloLocale) {
        $res.Motivo = "$($Scenario.MotivoSalta)"
        return [pscustomobject]$res
    }
    $catture = @{}
    $fermo = $false
    foreach ($st in @($Scenario.Passi)) {
        if ($fermo -and -not $st.Pulizia) {
            $passi.Add((New-CollaudoPassoEsito $st $script:EsitoSaltata 0 'non provato perché un passo prima non è andato o è stato saltato'))
            continue
        }
        # Re-review A (COLLAUDO1): an unexpected exception in one step is that step's NON VA, never an abort that skips the cleanup steps.
        try { $r = Invoke-CollaudoPasso $st $catture $Invia $Base $Segreti }
        catch { $r = New-CollaudoPassoEsito $st $script:EsitoNonVa 0 (Get-CollaudoSnippet ("errore inatteso: " + "$($_.Exception.Message)") $Segreti) }
        $passi.Add($r)
        if ($r.Esito -ne $script:EsitoVa -and -not $st.Pulizia) { $fermo = $true }
    }
    $res.Passi = $passi.ToArray()
    $non = @($passi | Where-Object { $_.Esito -eq $script:EsitoNonVa })
    $va = @($passi | Where-Object { $_.Esito -eq $script:EsitoVa })
    $salt = @($passi | Where-Object { $_.Esito -eq $script:EsitoSaltata -and $_.Dettaglio -notlike 'non provato*' })
    if ($non.Count -gt 0) { $res.Esito = $script:EsitoNonVa; $res.Motivo = "$($non[0].Passo): $($non[0].Dettaglio)" }
    elseif ($va.Count -gt 0) {
        $res.Esito = $script:EsitoVa
        if ($salt.Count -gt 0) { $res.Motivo = "passi saltati: " + (($salt | ForEach-Object { "$($_.Passo) ($($_.Dettaglio))" }) -join '; ') }
    }
    else { $res.Motivo = if ($salt.Count -gt 0) { "$($salt[0].Dettaglio)" } else { 'nessun passo eseguito' } }
    return [pscustomobject]$res
}

# Markdown (Italian) of the scenarios section. $Risultati: objects from Invoke-CollaudoScenario.
function ConvertTo-CollaudoScenariMarkdown($Risultati) {
    $all = @($Risultati | ForEach-Object { $_ })
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('## Scenari del proprietario')
    [void]$sb.AppendLine('')
    $conta = @($script:EsitoVa, $script:EsitoNonVa, $script:EsitoSaltata | ForEach-Object { $l = $_; "${l}: $(@($all | Where-Object { $_.Esito -eq $l }).Count)" })
    [void]$sb.AppendLine("Scenari provati: $($all.Count). " + ($conta -join '. ') + '.')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('| N. | Scenario | Esito | Note |')
    [void]$sb.AppendLine('|---|---|---|---|')
    foreach ($r in $all) { [void]$sb.AppendLine("| $($r.Id) | $($r.Titolo) | $($r.Esito) | $((("$($r.Motivo)") -replace '\|', '/')) |") }
    [void]$sb.AppendLine('')
    foreach ($r in @($all | Where-Object { $_.Esito -eq $script:EsitoNonVa })) {
        [void]$sb.AppendLine("### $($script:EsitoNonVa): scenario $($r.Id), $($r.Titolo)")
        [void]$sb.AppendLine('')
        foreach ($p in @($r.Passi | Where-Object { $_.Esito -eq $script:EsitoNonVa })) {
            [void]$sb.AppendLine("- Passo $($p.Passo): codice $($p.Codice). $(($p.Dettaglio -replace '\|', '/'))")
        }
        [void]$sb.AppendLine('')
    }
    return $sb.ToString()
}
