<#
.SYNOPSIS
  Self-test of the owner-PC acceptance run (COLLAUDO1A): route parser, classifier, real HTTP call (local listener), real-data-dir
  refusal, secret redaction, Italian report text and the orchestrator with -Fase 0. Everything runs on THROWAWAY files under the
  temp dir; no assistant host is started and the real data dir is never created or touched. Prints PASS/FAIL per case,
  "ALL PASS" / exit 0, or "FAILED n" / exit 1.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $repo 'scripts/collaudo/collaudo-lib.ps1')
$psExe = Get-CollaudoPsExe
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
# A process counts as running unless it is gone or a zombie (a killed orphan waits for a reaper that a container may not have).
function Test-CollaudoVivo([int]$ProcessId) {
    if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { return $false }
    $stat = "/proc/$ProcessId/stat"
    if (Test-Path -LiteralPath $stat) { return -not (([IO.File]::ReadAllText($stat) -replace '^.*\) ', '').StartsWith('Z')) }
    return $true
}
function CheckB([string]$name, [scriptblock]$body) {
    try { $r = @(& $body); Check $name ([bool]$r[-1]) "returned $($r -join ',')" } catch { Check $name $false ("threw: " + $_.Exception.Message) }
}
function RunChild([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& $psExe -NoProfile -File @a 2>&1 | ForEach-Object { "$_" }); return @{ Code = $LASTEXITCODE; Text = ($o -join "`n") } }
    finally { $ErrorActionPreference = $p }
}
$utf8Bom = New-Object Text.UTF8Encoding($true)
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-collaudo-st-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$listenerPs = $null
$listenerHandle = $null
$stallPs = $null
try {
    # ---- 1. route parser on a fixture table (BOM + CRLF + non-ASCII + duplicate + a row with a path parameter)
    $fixture = Join-Path $tmp 'table.cs'
    $body = "// perche' e' un test: caffe`r`n(`"GET /health`", `"carries no data`"),`r`n`"GET /alpha`",`r`n`"GET /beta/{id}`",`r`n`"POST /gamma`",`r`n`"DELETE /alpha`",`r`n`"GET /alpha`",`r`n`"GET /zeta/{id:int}/x`",`r`n`"GET /events`",`r`n" +
        "OutsideGroup =`r`n[`r`n    `"GET /assistant`",`r`n    `"POST /v1/assistant/panel/logout`"`r`n];`r`n`"GET /after`",`r`n"
    [IO.File]::WriteAllText($fixture, $body, $utf8Bom)
    $routes = @(Get-CollaudoGetRoutes $fixture)
    Check 'parser-keeps-get-without-parameter' (($routes -join ',') -eq '/health,/alpha,/events,/assistant,/after') ($routes -join ',')
    Check 'parser-skips-parameter-and-non-get-rows' (-not ($routes | Where-Object { $_ -match '[{}]|beta|gamma|zeta' }))
    Check 'parser-no-duplicates' (@($routes | Where-Object { $_ -eq '/alpha' }).Count -eq 1)
    $outside = @(Get-CollaudoOutsideGroupRoutes $fixture)
    Check 'parser-outside-group-only-get-rows-of-the-block' (($outside -join ',') -eq '/assistant') ($outside -join ',')
    $threw = $false
    try { [void](Get-CollaudoGetRoutes (Join-Path $tmp 'missing.cs')) } catch { $threw = $true }
    Check 'parser-missing-table-fails-closed' $threw
    $real = @(Get-CollaudoGetRoutes (Join-Path $repo 'src/Ryzhuk.Assistant.Api/Trust/TrustRouteTable.cs'))
    Check 'parser-real-table-has-the-known-pages' (($real.Count -gt 50) -and ($real -contains '/health') -and ($real -contains '/audit') -and -not ($real | Where-Object { $_.Contains('{') })) "count $($real.Count)"
    Check 'sse-routes-are-detected' ((Test-CollaudoSseRoute '/events') -and (Test-CollaudoSseRoute '/graph/events') -and -not (Test-CollaudoSseRoute '/events/history'))

    # ---- 2. classifier
    Check 'classifier-200-is-VA' ((Get-CollaudoEsito 200) -eq 'VA')
    Check 'classifier-204-is-VA' ((Get-CollaudoEsito 204) -eq 'VA')
    $attesi = @(400, 401, 403, 404, 409, 412, 428 | ForEach-Object { Get-CollaudoEsito $_ })
    Check 'classifier-403-and-the-listed-codes-are-RISPOSTA-ATTESA' (@($attesi | Where-Object { $_ -ne 'RISPOSTA ATTESA' }).Count -eq 0) ($attesi -join ',')
    Check 'classifier-500-is-NON-VA' ((Get-CollaudoEsito 500) -eq 'NON VA' -and (Get-CollaudoEsito 503) -eq 'NON VA')
    Check 'classifier-timeout-is-NON-VA' ((Get-CollaudoEsito 0 $true) -eq 'NON VA' -and (Get-CollaudoEsito 200 $true) -eq 'NON VA')
    Check 'classifier-unlisted-codes-fail-closed' ((Get-CollaudoEsito 302) -eq 'NON VA' -and (Get-CollaudoEsito 405) -eq 'NON VA')

    # ---- 3. one real call against a local listener (200 / 403 / 500 / no answer / stream)
    $tcp = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
    $tcp.Start(); $port = $tcp.LocalEndpoint.Port; $tcp.Stop()
    $listenerPs = [powershell]::Create()
    [void]$listenerPs.AddScript({
        param($port)
        $l = New-Object Net.HttpListener
        $l.Prefixes.Add("http://127.0.0.1:$port/")
        $l.Start()
        for ($i = 0; $i -lt 6; $i++) {
            $c = $l.GetContext()
            $path = $c.Request.Url.AbsolutePath
            $auth = if ($c.Request.Headers['Authorization']) { 'auth' } else { 'noauth' }
            $otype = $c.Request.Headers['X-Ryzhuk-Origin-Type']; $och = $c.Request.Headers['X-Ryzhuk-Origin-Channel']
            if ($path -eq '/hang') { Start-Sleep -Seconds 4 }
            $code = switch ($path) { '/ok' { 200 } '/deny' { 403 } '/boom' { 500 } default { 200 } }
            $text = "$auth;$otype;$och;secret-token-value"
            $bytes = [Text.Encoding]::UTF8.GetBytes($text)
            try { $c.Response.StatusCode = $code; $c.Response.OutputStream.Write($bytes, 0, $bytes.Length); $c.Response.Close() } catch {}
        }
        $l.Stop()
    }).AddArgument($port)
    $listenerHandle = $listenerPs.BeginInvoke()
    Start-Sleep -Milliseconds 700
    $base = "http://127.0.0.1:$port"
    $r200 = Invoke-CollaudoGet "$base/ok" 'secret-token-value' 5
    Check 'http-200-sends-bearer-and-owner-origin-headers' (($r200.Code -eq 200) -and ($r200.Corpo -like 'auth;owner_command;local_cli;*') -and ((Get-CollaudoEsito $r200.Code $r200.Fallita) -eq 'VA')) "$($r200.Code) $($r200.Corpo)"
    $r403 = Invoke-CollaudoGet "$base/deny" 'secret-token-value' 5
    Check 'http-403-is-RISPOSTA-ATTESA' (($r403.Code -eq 403) -and ((Get-CollaudoEsito $r403.Code $r403.Fallita) -eq 'RISPOSTA ATTESA')) "$($r403.Code)"
    $r500 = Invoke-CollaudoGet "$base/boom" 'secret-token-value' 5
    Check 'http-500-is-NON-VA' (($r500.Code -eq 500) -and ((Get-CollaudoEsito $r500.Code $r500.Fallita) -eq 'NON VA')) "$($r500.Code)"
    $rHang = Invoke-CollaudoGet "$base/hang" 'secret-token-value' 1
    Check 'http-timeout-is-NON-VA-with-a-plain-message' ($rHang.Fallita -and ((Get-CollaudoEsito $rHang.Code $rHang.Fallita) -eq 'NON VA') -and ($rHang.Errore -like 'nessuna risposta entro 1 secondi')) "$($rHang.Errore)"
    # Second listener: answers the headers and 5 bytes of a 100-byte body at once, then stays silent.
    $tcp2 = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
    $tcp2.Start(); $port2 = $tcp2.LocalEndpoint.Port; $tcp2.Stop()
    $stallPs = [powershell]::Create()
    [void]$stallPs.AddScript({
        param($port)
        $l = New-Object Net.HttpListener
        $l.Prefixes.Add("http://127.0.0.1:$port/")
        $l.Start()
        $c = $l.GetContext()
        try { $c.Response.StatusCode = 200; $c.Response.ContentLength64 = 100; $c.Response.OutputStream.Write([byte[]](65, 66, 67, 68, 69), 0, 5); $c.Response.OutputStream.Flush() } catch {}
        Start-Sleep -Seconds 5
        try { $c.Response.Abort() } catch {}
        $l.Stop()
    }).AddArgument($port2)
    $stallHandle = $stallPs.BeginInvoke()
    Start-Sleep -Milliseconds 500
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $rStall = Invoke-CollaudoGet "http://127.0.0.1:$port2/stall" 'secret-token-value' 1
    $sw.Stop()
    Check 'http-stalled-body-honours-the-request-timeout' ($rStall.Fallita -and ($sw.ElapsedMilliseconds -lt 3000) -and ($rStall.Errore -like 'nessuna risposta entro 1 secondi')) "$($sw.ElapsedMilliseconds) ms, $($rStall.Errore)"
    $rStream = Invoke-CollaudoGet "$base/events" 'secret-token-value' 5 $true
    Check 'http-stream-reads-only-the-headers' (($rStream.Code -eq 200) -and ($rStream.Corpo -eq '')) "$($rStream.Code) '$($rStream.Corpo)'"
    $rDead = Invoke-CollaudoGet 'http://127.0.0.1:1/x' 'secret-token-value' 2
    Check 'http-connection-error-is-NON-VA' ($rDead.Fallita -and $rDead.Code -eq 0)

    # ---- 4. refusal of the real data dir
    $realDir = Get-CollaudoRealDataDir
    Check 'real-dir-detected-exact-and-inside' ((Test-CollaudoRealDataDir $realDir) -and (Test-CollaudoRealDataDir ($realDir + [IO.Path]::DirectorySeparatorChar)) -and (Test-CollaudoRealDataDir (Join-Path $realDir 'sub')))
    Check 'real-dir-detected-with-dots-in-the-path' (Test-CollaudoRealDataDir (Join-Path (Join-Path $realDir 'x') '..'))
    Check 'temp-dir-and-sibling-are-not-real' (-not (Test-CollaudoRealDataDir (Join-Path $tmp 'data')) -and -not (Test-CollaudoRealDataDir ($realDir + '-copia')))
    Check 'empty-data-dir-fails-closed' (Test-CollaudoRealDataDir '')
    $existedBefore = Test-Path -LiteralPath $realDir
    $tourOut = Join-Path $tmp 'tour-out'
    $c = RunChild @((Join-Path $repo 'scripts/collaudo/tour-proprietario.ps1'), '-SoloVerifica', '-DatiProva', $realDir, '-Uscita', $tourOut)
    Check 'tour-refuses-the-real-data-dir-with-exit-2-and-creates-nothing' (($c.Code -eq 2) -and ($c.Text -match 'refusing to start') -and -not (Test-Path -LiteralPath $tourOut) -and ((Test-Path -LiteralPath $realDir) -eq $existedBefore)) "exit $($c.Code) $($c.Text)"
    $c = RunChild @((Join-Path $repo 'scripts/collaudo/tour-proprietario.ps1'), '-SoloVerifica', '-Port', '80', '-Uscita', $tourOut)
    Check 'tour-rejects-a-privileged-port' ($c.Code -eq 2)
    $fakeData = Join-Path $tmp 'dati-finti'
    $c = RunChild @((Join-Path $repo 'scripts/collaudo/tour-proprietario.ps1'), '-SoloVerifica', '-DatiProva', $fakeData, '-Uscita', $tourOut)
    Check 'tour-solo-verifica-on-a-fake-dir-exits-0-and-creates-nothing' (($c.Code -eq 0) -and -not (Test-Path -LiteralPath $tourOut) -and -not (Test-Path -LiteralPath $fakeData)) "exit $($c.Code) $($c.Text)"
    Check 'selftest-never-starts-the-tour-without-solo-verifica-on-the-real-dir' (-not ([IO.File]::ReadAllText($PSCommandPath, [Text.Encoding]::UTF8) -match "tour-proprietario\.ps1'\), '-NoBuild', '-DatiProva', \$realDir"))

    # ---- 5. redaction
    $token = 'tok-AbC123-secretvalue-XyZ'
    $homeDir = Join-Path $tmp 'utente'
    $red = Protect-CollaudoText "Bearer $token in $homeDir/dati e $($homeDir.Replace('/', '\'))" @($token, $homeDir)
    Check 'redaction-masks-token-and-paths' (($red -notlike "*$token*") -and ($red -notlike "*utente*") -and $red.Contains('[nascosto]')) $red
    $snip = Get-CollaudoSnippet ("`n`n" + ('{"error":"x","token":"' + $token + '"}' + (' z' * 200))) @($token) 120
    Check 'snippet-is-the-first-line-120-chars-without-the-token' (($snip.Length -le 120) -and ($snip -notlike "*$token*") -and ($snip.StartsWith('{"error"'))) $snip
    $risultati = @(
        [pscustomobject]@{ Rotta = 'GET /a'; Esito = 'VA'; Codice = 200; Dettaglio = '' },
        [pscustomobject]@{ Rotta = 'GET /b'; Esito = 'RISPOSTA ATTESA'; Codice = 403; Dettaglio = (Get-CollaudoSnippet "no $token" @($token)) },
        [pscustomobject]@{ Rotta = 'GET /c'; Esito = 'NON VA'; Codice = 500; Dettaglio = (Get-CollaudoSnippet "boom $token | a|b" @($token)) })
    $md = ConvertTo-CollaudoGiroMarkdown $risultati
    Check 'report-section-never-contains-the-token' ($md -notlike "*$token*")

    # ---- 6. Italian text
    Check 'report-section-headings-and-labels-are-italian' (($md -like '*## Giro delle pagine di lettura*') -and ($md -like '*### NON VA*') -and ($md -like '*### RISPOSTA ATTESA*') -and ($md -like '*### VA*') -and ($md -like '*Pagine provate: 3. VA: 1. RISPOSTA ATTESA: 1. NON VA: 1.*'))
    Check 'report-section-has-no-english-labels' (-not ($md -cmatch '\b(PASS|FAIL|Route|Routes|Summary|Report|Failed|Passed|OK)\b'))
    Check 'report-section-table-escapes-pipes' $md.Contains('boom [nascosto] / a/b')

    # ---- 7. orchestrator with -Fase 0 only
    $o0 = Join-Path $tmp 'o0'
    $c = RunChild @((Join-Path $repo 'scripts/collaudo-pc.ps1'), '-Fase', '0', '-Uscita', $o0)
    $rep = Join-Path $o0 'rapporto.md'
    $repText = if (Test-Path -LiteralPath $rep) { [IO.File]::ReadAllText($rep, [Text.Encoding]::UTF8) } else { '' }
    Check 'orchestrator-fase-0-exits-0-and-writes-the-report' (($c.Code -eq 0) -and ($repText.Length -gt 0)) "exit $($c.Code) $($c.Text)"
    $made = @(Get-ChildItem -LiteralPath $o0 -Recurse -File | ForEach-Object { $_.Name })
    Check 'orchestrator-fase-0-runs-nothing-else' (($made -join ',') -eq 'rapporto.md') ($made -join ',')
    Check 'orchestrator-report-is-italian-with-every-phase-listed' (($repText -like '*# Rapporto del collaudo sul PC*') -and ($repText -like '*## Fase 0 - Preparazione: VA*') -and ($repText -like '*| 1 | Tutti i test | SALTATA |*') -and ($repText -like '*| 4 | Giro da proprietario | SALTATA |*') -and ($repText -like '*Spazio libero su disco*')) $repText
    Check 'orchestrator-report-has-no-english-labels-or-home-path' (-not ($repText -cmatch '\b(PASS|FAIL|Summary|Report|Phase)\b') -and ([string]::IsNullOrEmpty($env:HOME) -or $repText -notlike "*$($env:HOME)/*"))
    $c = RunChild @((Join-Path $repo 'scripts/collaudo-pc.ps1'), '-Fase', '0,9', '-Uscita', (Join-Path $tmp 'o9'))
    Check 'orchestrator-rejects-a-phase-out-of-range' (($c.Code -eq 2) -and -not (Test-Path -LiteralPath (Join-Path $tmp 'o9')))
    $c = RunChild @((Join-Path $repo 'scripts/collaudo-pc.ps1'), '-Fase', 'abc', '-Uscita', (Join-Path $tmp 'o9'))
    Check 'orchestrator-rejects-a-non-numeric-phase' ($c.Code -eq 2)
    $c = RunChild @((Join-Path $repo 'scripts/collaudo-pc.ps1'), '-Fase', '0,0', '-Uscita', (Join-Path $tmp 'o00'))
    Check 'orchestrator-repeated-phase-runs-once' (($c.Code -eq 0) -and ((@(([IO.File]::ReadAllText((Join-Path $tmp 'o00/rapporto.md'), [Text.Encoding]::UTF8)) -split '## Fase 0 ').Count) -eq 2))

    # ---- 9. fix round (review COLLAUDO1A)
    CheckB 'env-scrub-removes-every-RYZHUK_ASSISTANT-variable-and-only-those' {
        $env:RYZHUK_ASSISTANT_ALLOWED_ROOTS = 'x'; $env:RYZHUK_ASSISTANT_SAFE_MODE = '1'; $env:COLLAUDO_ALTRA = 'keep'
        Clear-CollaudoEnv
        $r = [string]::IsNullOrEmpty($env:RYZHUK_ASSISTANT_ALLOWED_ROOTS) -and [string]::IsNullOrEmpty($env:RYZHUK_ASSISTANT_SAFE_MODE) -and ($env:COLLAUDO_ALTRA -eq 'keep')
        $env:COLLAUDO_ALTRA = $null
        $r
    }
    CheckB 'env-scrub-also-removes-RYZHUK_OS-and-the-tour-points-Ryzhuk-OS-at-a-dead-port' {
        $env:RYZHUK_OS_ADAPTER_URL = 'http://127.0.0.1:8801/api/assistant-adapter/v1'
        Clear-CollaudoEnv
        $pulito = [string]::IsNullOrEmpty($env:RYZHUK_OS_ADAPTER_URL)
        Set-CollaudoRyzhukOsIsolato
        $morto = ($env:RYZHUK_OS_ADAPTER_URL -like 'http://127.0.0.1:9/*')
        $env:RYZHUK_OS_ADAPTER_URL = $null
        $tsrc = [IO.File]::ReadAllText((Join-Path $repo 'scripts/collaudo/tour-proprietario.ps1'), [Text.Encoding]::UTF8)
        $pulito -and $morto -and ($tsrc.IndexOf('Set-CollaudoRyzhukOsIsolato') -gt $tsrc.IndexOf('Clear-CollaudoEnv')) -and ($tsrc.IndexOf('Set-CollaudoRyzhukOsIsolato') -lt $tsrc.IndexOf('$hostProc = Start-Process'))
    }
    foreach ($nome in @('collaudo-pc.ps1', 'collaudo/tour-proprietario.ps1')) {
        $src = [IO.File]::ReadAllText((Join-Path $repo "scripts/$nome"), [Text.Encoding]::UTF8)
        $iClear = $src.IndexOf('Clear-CollaudoEnv'); $iSet = $src.IndexOf('$env:RYZHUK_ASSISTANT_'); $iRun = $src.IndexOf('Invoke-')
        Check "env-scrub-runs-first-in-$($nome -replace '[/\\]', '-')" (($iClear -ge 0) -and (($iSet -lt 0) -or ($iClear -lt $iSet))) "clear $iClear set $iSet"
    }
    CheckB 'argument-quoting-plain-spaces-quotes-and-trailing-backslash' {
        $bs = [string][char]92
        ((ConvertTo-CollaudoArgomento 'plain') -eq 'plain') -and ((ConvertTo-CollaudoArgomento '') -eq '""') -and
        ((ConvertTo-CollaudoArgomento "a b$bs") -eq ('"a b' + $bs + $bs + '"')) -and ((ConvertTo-CollaudoArgomento 'x"y z') -eq ('"x' + $bs + '"y z"'))
    }
    CheckB 'child-receives-a-path-with-a-space-and-a-trailing-separator-intact' {
        $dirSp = Join-Path $tmp 'cartella con spazio'
        New-Item -ItemType Directory -Path $dirSp | Out-Null
        $probe = Join-Path $tmp 'probe.ps1'
        [IO.File]::WriteAllText($probe, 'param([string]$A,[string]$B); [IO.File]::WriteAllText($args[0], "$A|$B")' + "`n", $utf8Bom)
        $got = Join-Path $tmp 'probe.out'
        $arg = $dirSp + [IO.Path]::DirectorySeparatorChar
        $r = Invoke-CollaudoFiglio $psExe @('-NoProfile', '-File', $probe, '-A', $arg, '-B', 'dopo', $got) 60 (Join-Path $tmp 'probe.log') $tmp
        $txt = if (Test-Path -LiteralPath $got) { [IO.File]::ReadAllText($got) } else { '' }
        ($r.Code -eq 0) -and ($txt -eq "$arg|dopo")
    }
    CheckB 'windowstyle-flag-follows-the-platform-not-just-not-IsLinux' { (Test-CollaudoWindows) -eq ($PSVersionTable.Platform -ne 'Unix') }
    CheckB 'phase-3-green-is-the-only-way-to-skip-the-build-in-phase-4' { (Get-CollaudoCostruito 'VA') -and -not (Get-CollaudoCostruito 'NON VA') -and -not (Get-CollaudoCostruito 'SALTATA') -and -not (Get-CollaudoCostruito '') }
    CheckB 'phase-4-verdict-needs-at-least-one-VA-and-no-NON-VA' { ((Get-CollaudoEsitoGiro 0 0) -eq 'NON VA') -and ((Get-CollaudoEsitoGiro 0 5) -eq 'NON VA') -and ((Get-CollaudoEsitoGiro 3 1) -eq 'NON VA') -and ((Get-CollaudoEsitoGiro 3 0) -eq 'VA') }
    CheckB 'tour-writes-no-token-file-and-checks-the-host-is-alive-and-answers-2xx' {
        $src = [IO.File]::ReadAllText((Join-Path $repo 'scripts/collaudo/tour-proprietario.ps1'), [Text.Encoding]::UTF8)
        (-not $src.Contains('token.txt')) -and (-not $src.Contains('tokenFile')) -and $src.Contains('Get-CollaudoEsitoGiro') -and $src.Contains('Remove-CollaudoDir') -and $src.Contains('Stop-CollaudoAlbero')
    }
    CheckB 'orchestrator-uses-the-phase-4-verdict-and-the-phase-3-flag' {
        $src = [IO.File]::ReadAllText((Join-Path $repo 'scripts/collaudo-pc.ps1'), [Text.Encoding]::UTF8)
        $src.Contains('Get-CollaudoEsitoGiro') -and $src.Contains('Get-CollaudoCostruito')
    }
    CheckB 'remove-dir-retries-until-the-files-are-released' {
        $d = Join-Path $tmp 'da-togliere'; New-Item -ItemType Directory -Path (Join-Path $d 'sub') -Force | Out-Null
        $script:chiamate = 0
        $ok = Remove-CollaudoDir $d 5 { param($p) $script:chiamate++; if ($script:chiamate -lt 3) { throw 'file in uso' }; Remove-Item -LiteralPath $p -Recurse -Force }
        $ok -and ($script:chiamate -eq 3) -and -not (Test-Path -LiteralPath $d)
    }
    CheckB 'remove-dir-reports-false-when-it-cannot-remove' {
        $d = Join-Path $tmp 'resta'; New-Item -ItemType Directory -Path $d | Out-Null
        $ok = Remove-CollaudoDir $d 2 { param($p) throw 'sempre in uso' }
        (-not $ok) -and (Test-Path -LiteralPath $d)
    }
    CheckB 'remove-dir-removes-a-real-tree-with-the-default-remover' {
        $d = Join-Path $tmp 'albero'; New-Item -ItemType Directory -Path (Join-Path $d 'a/b') -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $d 'a/b/f.txt'), 'x')
        (Remove-CollaudoDir $d) -and -not (Test-Path -LiteralPath $d)
    }
    CheckB 'stop-tree-waits-until-the-process-is-really-gone' {
        $p = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-Command', 'Start-Sleep 60') -PassThru
        Start-Sleep -Milliseconds 500
        Stop-CollaudoAlbero $p
        $p.HasExited
    }
    CheckB 'child-timeout-kills-the-child-and-the-grandchild' {
        $kid = Join-Path $tmp 'kid.ps1'
        $pidFile = Join-Path $tmp 'nipote.pid'
        $body = "`$g = Start-Process -FilePath '$psExe' -ArgumentList @('-NoProfile','-Command','Start-Sleep 120') -PassThru; [IO.File]::WriteAllText('$pidFile', [string]`$g.Id); Start-Sleep 120"
        [IO.File]::WriteAllText($kid, $body + "`n", $utf8Bom)
        $sw2 = [Diagnostics.Stopwatch]::StartNew()
        $r = Invoke-CollaudoFiglio $psExe @('-NoProfile', '-File', $kid) 6 (Join-Path $tmp 'kid.log') $tmp
        $sw2.Stop()
        $gid = if (Test-Path -LiteralPath $pidFile) { [int][IO.File]::ReadAllText($pidFile) } else { 0 }
        Start-Sleep -Milliseconds 500
        $vivo = ($gid -gt 0) -and (Test-CollaudoVivo $gid)
        if ($vivo) { Stop-Process -Id $gid -Force -ErrorAction SilentlyContinue }
        $r.TimedOut -and ($r.Code -eq -1) -and ($gid -gt 0) -and -not $vivo -and ($sw2.Elapsed.TotalSeconds -lt 40)
    }
    CheckB 'child-exit-code-and-no-timeout-on-a-normal-run' {
        $r = Invoke-CollaudoFiglio $psExe @('-NoProfile', '-Command', 'exit 3') 60 (Join-Path $tmp 'ex3.log') $tmp
        ($r.Code -eq 3) -and -not $r.TimedOut
    }
    CheckB 'deadline-helper-fires-only-after-the-limit' { (Test-CollaudoScaduto ([datetime]::UtcNow.AddSeconds(-10)) 5) -and -not (Test-CollaudoScaduto ([datetime]::UtcNow) 5) }

    # ---- 10. scenario catalogue and engine (COLLAUDO1B), on a fake sender: no host, no network
    $cat = @(Import-CollaudoScenari (Join-Path $repo 'scripts/collaudo/scenari.psd1'))
    CheckB 'catalogue-loads-with-the-12-scenarios-and-is-valid' { ($cat.Count -eq 12) -and (((1..12) -join ',') -eq (($cat | ForEach-Object { [int]$_.Id }) -join ',')) -and (@(Test-CollaudoScenari $cat).Count -eq 0) }
    CheckB 'every-step-has-Metodo-Percorso-and-Attesi' { @($cat | ForEach-Object { $_.Passi } | Where-Object { -not $_.Metodo -or -not "$($_.Percorso)".StartsWith('/') -or (@($_.Attesi).Count -eq 0 -and -not $_.Salta) }).Count -eq 0 }
    CheckB 'catalogue-validator-rejects-a-missing-method-an-uncaptured-name-and-a-repeated-id' {
        $bad = @(@{ Id = 1; Titolo = 'a'; Passi = @(@{ Percorso = '/x'; Attesi = @(200) }, @{ Metodo = 'GET'; Percorso = '/y/{nome}'; Attesi = @(200) }) }, @{ Id = 1; Titolo = 'b'; Passi = @(@{ Metodo = 'GET'; Percorso = '/z'; Attesi = @(200) }) })
        $pr = @(Test-CollaudoScenari $bad)
        ($pr -match 'Metodo').Count -ge 1 -and ($pr -match 'nome').Count -ge 1 -and ($pr -match 'repeated').Count -ge 1
    }
    CheckB 'catalogue-titles-and-skip-reasons-are-plain-italian' {
        $testi = @($cat | ForEach-Object { $_.Titolo; $_.MotivoSalta; ($_.Passi | ForEach-Object { $_.Salta; $_.MotivoSalta }) } | Where-Object { $_ })
        (@($testi | Where-Object { $_ -cmatch '\b(the|and|with|check|step|summary|failed|passed|route|skipped)\b' }).Count -eq 0) -and (($cat | Where-Object { $_.Id -eq 2 }).Titolo -like '*modalità*')
    }
    $tok = 'tok-ZzY987-secretvalue-Qq'
    $script:visti = New-Object System.Collections.Generic.List[string]
    $script:corpi = New-Object System.Collections.Generic.List[string]
    $falso = { param($m, $u, $c, $h)
        $script:visti.Add("$m $u"); $script:corpi.Add($c)
        if ($u -like '*/crea') { return @{ Code = 201; Fallita = $false; Errore = ''; Corpo = '{"id":"abc1","token":"' + $tok + '"}' } }
        if ($u -like '*/rompi') { return @{ Code = 500; Fallita = $false; Errore = ''; Corpo = "boom $tok" } }
        if ($u -like '*/richiesta') { return @{ Code = 428; Fallita = $false; Errore = ''; Corpo = '{}' } }
        return @{ Code = 200; Fallita = $false; Errore = ''; Corpo = '{"active":false}' } }
    CheckB 'capture-is-substituted-in-the-path-the-body-and-keeps-a-one-element-array' {
        $script:visti.Clear(); $script:corpi.Clear()
        $sc = @{ Id = 1; Titolo = 'x'; Passi = @(@{ Metodo = 'POST'; Percorso = '/crea'; Attesi = @(201); Cattura = @('id') }, @{ Metodo = 'PATCH'; Percorso = '/dopo/{id}'; Attesi = @(200); Corpo = @{ riferimento = '{id}'; scope = @('*') } }) }
        $r = Invoke-CollaudoScenario $sc $falso 'http://h' @($tok) @{}
        ($r.Esito -eq 'VA') -and ($script:visti[1] -eq 'PATCH http://h/dopo/abc1') -and ($script:corpi[1].Contains('"riferimento":"abc1"')) -and ($script:corpi[1].Contains('"scope":["*"]'))
    }
    CheckB 'a-failing-step-stops-the-scenario-but-the-cleanup-steps-still-run' {
        $script:visti.Clear()
        $sc = @{ Id = 2; Titolo = 'x'; Passi = @(@{ Metodo = 'GET'; Percorso = '/rompi'; Attesi = @(200) }, @{ Metodo = 'GET'; Percorso = '/non-deve-girare'; Attesi = @(200) }, @{ Metodo = 'DELETE'; Percorso = '/riprendi'; Attesi = @(200); Pulizia = $true }, @{ Metodo = 'GET'; Percorso = '/leggi-finale'; Attesi = @(200); Pulizia = $true }) }
        $r = Invoke-CollaudoScenario $sc $falso 'http://h' @($tok) @{}
        ($r.Esito -eq 'NON VA') -and (($script:visti -join '|') -eq 'GET http://h/rompi|DELETE http://h/riprendi|GET http://h/leggi-finale') -and ($r.Motivo -like '*codice 500*')
    }
    CheckB 'a-step-that-throws-is-NON-VA-and-the-cleanup-steps-still-run' {
        $lancia = { param($metodo, $url, $corpoJson, $intest) if ($url -like '*/esplode') { throw "boom $tok" }; $script:visti.Add("$metodo $url"); [pscustomobject]@{ Codice = 200; Corpo = '{}'; Fallita = $false; Errore = '' } }
        $script:visti.Clear()
        $sc = @{ Id = 4; Titolo = 'x'; Passi = @(@{ Metodo = 'GET'; Percorso = '/esplode'; Attesi = @(200) }, @{ Metodo = 'GET'; Percorso = '/non-deve-girare'; Attesi = @(200) }, @{ Metodo = 'DELETE'; Percorso = '/riprendi'; Attesi = @(200); Pulizia = $true }) }
        $r = Invoke-CollaudoScenario $sc $lancia 'http://h' @($tok) @{}
        ($r.Esito -eq 'NON VA') -and (($script:visti -join '|') -eq 'DELETE http://h/riprendi') -and ($r.Motivo -like '*errore inatteso*') -and ($r.Motivo -notlike "*$tok*")
    }
    CheckB 'a-failing-cleanup-step-makes-the-scenario-NON-VA' {
        $sc = @{ Id = 3; Titolo = 'x'; Passi = @(@{ Metodo = 'GET'; Percorso = '/ok'; Attesi = @(200) }, @{ Metodo = 'GET'; Percorso = '/rompi'; Attesi = @(200); Pulizia = $true }) }
        (Invoke-CollaudoScenario $sc $falso 'http://h' @($tok) @{}).Esito -eq 'NON VA'
    }
    CheckB 'SALTATA-is-never-counted-as-NON-VA' {
        $chat = $cat | Where-Object { $_.Id -eq 12 }
        $senza = Invoke-CollaudoScenario $chat $falso 'http://h' @($tok) @{}
        $prova = @{ Id = 4; Titolo = 'x'; Passi = @(@{ Metodo = 'GET'; Percorso = '/richiesta'; Attesi = @(200); SaltaSe = @(428); MotivoSalta = 'serve una prova' }, @{ Metodo = 'GET'; Percorso = '/dopo'; Attesi = @(200) }) }
        $r4 = Invoke-CollaudoScenario $prova $falso 'http://h' @($tok) @{}
        $mista = @{ Id = 5; Titolo = 'x'; Passi = @(@{ Metodo = 'GET'; Percorso = '/ok'; Attesi = @(200) }, @{ Metodo = 'GET'; Percorso = '/mai'; Attesi = @(200); Salta = 'non si può' }) }
        $r5 = Invoke-CollaudoScenario $mista $falso 'http://h' @($tok) @{}
        ($senza.Esito -eq 'SALTATA') -and ($senza.Motivo -eq 'nessun modello locale richiesto') -and ($r4.Esito -eq 'SALTATA') -and (@($r4.Passi | Where-Object { $_.Esito -eq 'NON VA' }).Count -eq 0) -and ($r5.Esito -eq 'VA') -and ($r5.Motivo -like 'passi saltati*')
    }
    CheckB 'chat-scenario-runs-only-with-the-local-model-switch' {
        $chat = $cat | Where-Object { $_.Id -eq 12 }
        (Invoke-CollaudoScenario $chat $falso 'http://h' @($tok) @{ ModelloLocale = $true }).Esito -eq 'VA'
    }
    CheckB 'checks-cover-present-equal-contains-not-contains-empty' {
        $j = '{"a":{"b":"x"},"v":[],"n":[1]}' | ConvertFrom-Json
        $corpo = '{"a":{"b":"x"},"v":[],"n":[1]}'
        $ok = @(
            (Test-CollaudoControllo @{ Tipo = 'Presente'; Proprieta = 'a.b' } $corpo $j @{}), (Test-CollaudoControllo @{ Tipo = 'Uguale'; Proprieta = 'a.b'; Valore = 'x' } $corpo $j @{}),
            (Test-CollaudoControllo @{ Tipo = 'Contiene'; Testo = '"b":"x"' } $corpo $j @{}), (Test-CollaudoControllo @{ Tipo = 'NonContiene'; Testo = 'trust.' } $corpo $j @{}),
            (Test-CollaudoControllo @{ Tipo = 'Vuoto'; Proprieta = 'v' } $corpo $j @{}), (Test-CollaudoControllo @{ Tipo = 'NonVuoto'; Proprieta = 'n' } $corpo $j @{}))
        $ko = @(
            (Test-CollaudoControllo @{ Tipo = 'Presente'; Proprieta = 'zz' } $corpo $j @{}), (Test-CollaudoControllo @{ Tipo = 'Uguale'; Proprieta = 'a.b'; Valore = 'y' } $corpo $j @{}),
            (Test-CollaudoControllo @{ Tipo = 'NonContiene'; Testo = 'b' } $corpo $j @{}), (Test-CollaudoControllo @{ Tipo = 'Vuoto'; Proprieta = 'n' } $corpo $j @{}), (Test-CollaudoControllo @{ Tipo = 'NonVuoto'; Proprieta = 'v' } $corpo $j @{}))
        (@($ok | Where-Object { $_ }).Count -eq 0) -and (@($ko | Where-Object { -not $_ }).Count -eq 0)
    }
    CheckB 'scenario-markdown-is-italian-and-never-holds-the-token' {
        $sc = @{ Id = 9; Titolo = 'Prova rotta'; Passi = @(@{ Metodo = 'GET'; Percorso = '/rompi'; Attesi = @(200) }) }
        $r = Invoke-CollaudoScenario $sc $falso 'http://h' @($tok) @{}
        $md = ConvertTo-CollaudoScenariMarkdown @($r, (Invoke-CollaudoScenario ($cat | Where-Object { $_.Id -eq 12 }) $falso 'http://h' @($tok) @{}))
        ($md -notlike "*$tok*") -and ($md -like '*## Scenari del proprietario*') -and ($md -like '*NON VA: scenario 9, Prova rotta*') -and ($md -like '*SALTATA*') -and ($md -like '*codice 500*')
    }
    CheckB 'request-headers-can-be-replaced-and-removed-per-step' {
        $r = Invoke-CollaudoRichiesta -Metodo 'GET' -Url "$base/ok" -Token 'secret-token-value' -TimeoutSec 5 -Intestazioni @{ 'X-Ryzhuk-Origin-Type' = 'self_initiative'; 'X-Ryzhuk-Origin-Channel' = '' }
        $r.Corpo -like 'auth;self_initiative;;*'
    }

    # ---- 8. phase 2 on a fixture folder is not needed here: the filter seam keeps the real self-tests out
    $o2 = Join-Path $tmp 'o2'
    $c = RunChild @((Join-Path $repo 'scripts/collaudo-pc.ps1'), '-Fase', '2', '-FiltroAutoprove', 'nessun-file-*.ps1', '-SenzaPython', '-Uscita', $o2)
    Check 'orchestrator-phase-2-with-no-script-is-NON-VA-not-a-silent-pass' (($c.Code -eq 1) -and ((Get-Content -Raw -LiteralPath (Join-Path $o2 'rapporto.md')) -like '*Fase 2 - Autoprove degli script: NON VA*')) "exit $($c.Code)"
}
finally {
    if ($listenerPs) { try { $listenerPs.Stop() } catch {}; try { $listenerPs.Dispose() } catch {} }
    if ($stallPs) { try { $stallPs.Stop() } catch {}; try { $stallPs.Dispose() } catch {} }
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "FAILED $script:fails"
exit 1
