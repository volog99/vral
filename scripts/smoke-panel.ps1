<#
.SYNOPSIS
  Isolated browser smoke test of the /assistant panel (temp data dir, temp token, headless Chrome/Edge).

.DESCRIPTION
  Builds the host once, rotates a token in a throwaway data dir (never the real one), starts `serve`
  with temp env, waits for GET /assistant 200, runs scripts/smoke-panel.mjs, then stops ONLY the host
  it started and deletes the temp dir. Exit code 0 = all checks passed.

.EXAMPLE
  powershell -NoProfile -File scripts/smoke-panel.ps1
  powershell -NoProfile -File scripts/smoke-panel.ps1 -Port 8820 -OutDir C:\temp\shots
#>
param(
    [int]$Port = 8812,
    [int]$CdpPort = 9333,
    [string]$OutDir,
    [switch]$NoBuild,
    # Browser executable passed to smoke-panel.mjs as --browser (e.g. /opt/pw-browsers/chromium in the cloud).
    # This script runs without a permission prompt, so only a known browser path is accepted (never an arbitrary program).
    [string]$Browser
)

$ErrorActionPreference = 'Stop'
if ($Browser) {
    # By OS: on Windows a POSIX path resolves to the current drive root, where any local user can plant a file.
    # $IsLinux is $null on Windows PowerShell 5.1, which falls to the Windows list.
    if ($IsLinux) {
        $allowedBrowsers = @('/opt/pw-browsers/chromium', '/usr/bin/chromium', '/usr/bin/chromium-browser', '/usr/bin/google-chrome', '/usr/bin/google-chrome-stable')
    }
    else {
        $allowedBrowsers = @(
            'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
            'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe')
    }
    if ($allowedBrowsers -notcontains $Browser.Replace('\', '/')) { Write-Host "FAIL smoke-panel: -Browser is not a known browser path: $Browser (allowed: $($allowedBrowsers -join ', '))"; exit 2 }
    if (-not (Test-Path -LiteralPath $Browser -PathType Leaf)) { Write-Host "FAIL smoke-panel: -Browser file not found: $Browser"; exit 2 }
}
$root = Split-Path $PSScriptRoot -Parent
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-smoke-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$data = Join-Path $tmp 'data'
$missions = Join-Path $tmp 'missions'
$projects = Join-Path $tmp 'claude-projects'
$tokenFile = Join-Path $tmp 'token.txt'
if (-not $OutDir) { $OutDir = Join-Path $tmp 'out' }
New-Item -ItemType Directory -Force $data, $missions, $projects | Out-Null
$hostProc = $null
$exit = 1
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

try {
    $node = (Get-Command node -ErrorAction Stop).Source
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
    if (-not $dll) { throw 'Ryzhuk.Assistant.Host.dll not found after build' }

    # Throwaway source root with a roadmap fixture: the host reads docs/ROADMAP.json from here, never from the repository.
    $source = Join-Path $tmp 'source'
    New-Item -ItemType Directory -Force (Join-Path $source 'docs') | Out-Null
    [IO.File]::WriteAllText((Join-Path $source 'AGENTS.md'), "# Agents`n")
    [IO.File]::WriteAllText((Join-Path $source 'Smoke.sln'), "Microsoft Visual Studio Solution File`n")
    $roadmapFixture = @'
{
  "version": 1,
  "updated_at": "2026-10-13T13:40:00+02:00",
  "project": "Smoke Roadmap",
  "phases": [
    {
      "id": "phase-alpha", "title": "Fase Alfa", "status": "done", "completed_on": "2026-10-12",
      "tasks": [
        { "id": "TASK-006", "title": "Compito concluso", "status": "done", "summary": "Tutto fatto.", "result": "Controlli superati." }
      ]
    },
    {
      "id": "phase-beta", "title": "Fase Beta", "status": "in_progress",
      "tasks": [
        {
          "id": "TASK-B1", "title": "Compito in corso", "status": "in_progress",
          "summary": "Stiamo lavorando.", "now": "Stiamo scrivendo la pagina.",
          "steps": [
            { "title": "Primo passo", "status": "done", "note": "Fatto bene." },
            { "title": "Secondo passo", "status": "done" },
            { "title": "Terzo passo", "status": "in_progress" }
          ],
          "work": [ { "role": "Implementatore", "agent_type": "dotnet-implementer", "what": "Ha scritto il codice." } ],
          "issues": [ { "title": "Passo 1", "text": "Un test falliva su Linux; corretto." } ]
        },
        {
          "id": "TASK-B4", "title": "Secondo compito in corso", "status": "in_progress", "now": "Si parte adesso.",
          "steps": [ { "title": "Uno", "status": "done" }, { "title": "Due", "status": "todo" } ]
        },
        { "id": "TASK-B2", "title": "Stato strano", "status": "quasi" },
        { "id": "TASK-B5", "title": "Altro stato strano", "status": "boh" },
        { "id": "TASK-B3", "title": "<img src=x onerror=alert(1)>", "status": "todo", "summary": "<img src=x onerror=alert(1)>" }
      ]
    }
  ]
}
'@
    [IO.File]::WriteAllText((Join-Path $source 'docs/ROADMAP.json'), $roadmapFixture)

    # Synthetic Claude Code transcripts for the agent-activity collector (TASK-006), in the layout the collector reads in production:
    # <projects>/<project>/<session>.jsonl and <session>/subagents/agent-<id>.jsonl + .meta.json. The project folder name must contain
    # the collector's default filter ("Ryzhuk-Assistant"). One linked session (branch task/006-smoke -> TASK-006) whose subagent has a
    # hostile HTML description, and one unlinked session (branch "main"). The real ~/.claude/projects is never read.
    $stamp = { param($minutesAgo) (Get-Date).ToUniversalTime().AddMinutes(-$minutesAgo).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") }
    $line = {
        param($ts, $branch, $msgId, $content)
        '{"type":"assistant","timestamp":"' + $ts + '","version":"2.1.287","cwd":"C:/smoke","gitBranch":"' + $branch + '","message":{"id":"' + $msgId +
        '","model":"claude-opus-5-5","role":"assistant","content":' + $content + ',"usage":{"input_tokens":1000,"output_tokens":500}}}'
    }
    $text = '[{"type":"text","text":"SYNTHETIC_RESPONSE_TEXT"}]'
    $spawn = '[{"type":"tool_use","id":"toolu_smoke_spawn","name":"Agent","input":{"subagent_type":"dotnet-implementer"}}]'
    $projectDir = Join-Path $projects 'C--smoke-Ryzhuk-Assistant'
    $subDir = Join-Path $projectDir 'smokesess/subagents'
    New-Item -ItemType Directory -Force $subDir | Out-Null
    $meta = '{"agentType":"dotnet-implementer","description":"<img src=x onerror=alert(1)>","toolUseId":"toolu_smoke_spawn","stoppedByUser":false}'
    $transcripts = @(
        @{ Path = (Join-Path $projectDir 'smokesess.jsonl'); Text = (& $line (& $stamp 90) 'task/006-smoke' 'msg_smoke_main' $spawn) },
        @{ Path = (Join-Path $subDir 'agent-smoke1.jsonl'); Text = (& $line (& $stamp 80) 'task/006-smoke' 'msg_smoke_sub' $text) },
        @{ Path = (Join-Path $subDir 'agent-smoke1.meta.json'); Text = $meta },
        @{ Path = (Join-Path $projectDir 'smokeother.jsonl'); Text = (& $line (& $stamp 70) 'main' 'msg_smoke_other' $text) }
    )
    foreach ($t in $transcripts) {
        [IO.File]::WriteAllText($t.Path, $t.Text + "`n")
        # Older than the collector's "running" window, so every run is shown as completed.
        (Get-Item $t.Path).LastWriteTimeUtc = (Get-Date).ToUniversalTime().AddMinutes(-60)
    }

    # Temp env for every host invocation below (this process only; the real data dir is never used).
    $env:RYZHUK_ASSISTANT_DATA = $data
    $env:RYZHUK_ASSISTANT_PORT = "$Port"
    $env:RYZHUK_ASSISTANT_MISSIONS_DIR = $missions
    $env:RYZHUK_ASSISTANT_SOURCE_ROOT = $source
    $env:RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR = $projects

    # token rotate: last non-empty stdout line is the token; stored to a file, never echoed.
    $ErrorActionPreference = 'Continue'
    $rot = & dotnet $dll.FullName token rotate 2>$null
    $rotCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($rotCode -ne 0) { throw 'token rotate failed' }
    $tok = ($rot | Where-Object { $_ -and "$_".Trim() } | Select-Object -Last 1)
    if (-not $tok) { throw 'empty token' }
    [IO.File]::WriteAllText($tokenFile, "$tok".Trim())
    $tok = $null; $rot = $null

    # -WindowStyle exists only on Windows PowerShell/pwsh-on-Windows; on Linux it throws (COLLAUDO1: the owner-PC run and the cloud both use this script).
    $startArgs = @{ FilePath = 'dotnet'; ArgumentList = @("`"$($dll.FullName)`"", 'serve'); PassThru = $true
        RedirectStandardOutput = (Join-Path $tmp 'host.out.log'); RedirectStandardError = (Join-Path $tmp 'host.err.log') }
    if (-not $IsLinux -and -not $IsMacOS) { $startArgs.WindowStyle = 'Hidden' }
    $hostProc = Start-Process @startArgs

    $ready = $false
    for ($i = 0; $i -lt 60 -and -not $ready; $i++) {
        if ($hostProc.HasExited) { throw "host exited early (code $($hostProc.ExitCode))" }
        try { $ready = (Invoke-WebRequest "http://127.0.0.1:$Port/assistant" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 }
        catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw "GET /assistant did not return 200 on port $Port" }

    $nodeArgs = @((Join-Path $PSScriptRoot 'smoke-panel.mjs'), '--token-file', $tokenFile, '--out', $OutDir, '--port', "$Port", '--cdp-port', "$CdpPort", '--source-root', $source, '--data-dir', $data)
    if ($Browser) { $nodeArgs += @('--browser', $Browser) }
    & $node @nodeArgs
    $exit = $LASTEXITCODE
}
catch {
    Write-Host "FAIL smoke-panel: $($_.Exception.Message)"
    $exit = 1
}
finally {
    if ($hostProc -and -not $hostProc.HasExited) {
        try { Stop-Process -Id $hostProc.Id -Force } catch {}
    }
    $inTmp = $OutDir.StartsWith($tmp, [StringComparison]::OrdinalIgnoreCase)
    if ($inTmp) { Write-Host "Artifacts were in temp dir and are deleted (pass -OutDir to keep them)." }
    else { Write-Host "Artifacts: $OutDir" }
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
exit $exit
