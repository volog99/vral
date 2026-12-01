<#
.SYNOPSIS
  Runs the golden-case eval suite (Category=Eval) and prints a compact summary.
.DESCRIPTION
  Builds (unless -NoBuild), runs scripts/verify.ps1 -Stage test -NoRestore -Filter "Category=Eval" with RYZHUK_EVAL_K and
  RYZHUK_EVAL_REPORT set, then prints one line per category (total, passRate) and the overall line
  `EVAL PASS|FAIL <passed>/<total> k=<k>`. Exit 0 pass, 1 failed or no report, 2 usage (bad -K, -Live with -Record, or a non-local Ollama URL).
  Cases come from evals/cases, or from the RYZHUK_EVAL_CASES directory when that variable is set (throwaway copies for self-tests).
  The report goes to evals/reports/last.json (git-ignored). The default run is Replay: no model, no network, no data dir is touched.
  -Live   runs the whole suite with the model-backed domains (intent, italian) calling a LOCAL Ollama and re-recording their cassettes.
  -Record only the model-backed categories (intent, italian) run; their cassettes are regenerated from the hand-authored cases.
  Either way the cassettes in evals/cassettes are replaced only when every case of the run passed (the run records into temp files first).
  After every run that produced a readable report (pass or fail) one compact line {started_at,k,passed,total} is appended to
  evals/reports/history.jsonl (git-ignored). Without -Publish nothing is written outside the repository.
  -Publish   (off by default) also copies last.json, history.jsonl and, if present, evals/baseline.json into <data dir>\evals, the folder the
             panel "Qualita" reads (data dir = RYZHUK_ASSISTANT_DATA if set, else %LOCALAPPDATA%\RyzhukAssistant). Each file is replaced atomically.
  -Proposed  (off by default; implied by -Publish) also runs the proposed group: the case files the owner accepted in the panel, kept in
             <data dir>\evals\proposed (data dir resolved exactly like -Publish; with neither RYZHUK_ASSISTANT_DATA nor LOCALAPPDATA set the group
             is skipped with one note). The group runs in the same suite run with RYZHUK_EVAL_PROPOSED, RYZHUK_EVAL_PROPOSED_REPORT
             (evals/reports/proposed.json, removed first) and RYZHUK_EVAL_PROPOSED_STATUS (evals/reports/proposed-status.json, kept: it holds the streaks).
             It prints `EVAL PROPOSED <passed>/<total> stabili=<n> saltati=<n>` from the status file, or `EVAL PROPOSED none` when the folder is
             missing or holds no *.json. The exit code is decided ONLY by the baseline: a red proposed case never fails the run. -Publish also copies
             proposed-status.json into <data dir>\evals. Without -Proposed and -Publish the data dir is not read at all.
  -SetBaseline  explicit switch only: writes the committed evals/baseline.json {passed,total,k,recorded} from this run.
  Environment (read by the script and the suite; both optional):
    RYZHUK_EVAL_OLLAMA_URL  Ollama base URL for -Live/-Record, default http://localhost:11434. Only localhost, 127.0.0.1 or [::1]
                            over http(s) without credentials is accepted; anything else is refused with exit 2 BEFORE the build
                            and before any client exists.
    RYZHUK_EVAL_MODE        replay (default) | live | record. Set by this script from -Live/-Record; never set it by hand for a normal run.
    RYZHUK_EVAL_CASES, RYZHUK_EVAL_CASSETTE, RYZHUK_EVAL_CASSETTE_ITALIAN, RYZHUK_EVAL_K, RYZHUK_EVAL_REPORT  case/cassette/report overrides.
.EXAMPLE
  powershell -NoProfile -File scripts/eval.ps1 -NoBuild
#>
[CmdletBinding()]
param(
    [int]$K = 3,
    [switch]$Live,
    [switch]$Record,
    [switch]$NoBuild,
    [switch]$Publish,
    [switch]$Proposed,
    [switch]$SetBaseline
)

$ErrorActionPreference = 'Stop'

function Test-LocalOllamaUrl([string]$text) {
    # Mirrors EvalLive.RequireLocalUrl: http(s), no credentials, host localhost or a loopback address.
    $url = $null
    if (-not [Uri]::TryCreate($text.Trim(), [UriKind]::Absolute, [ref]$url)) { return $false }
    if ($url.Scheme -ne 'http' -and $url.Scheme -ne 'https') { return $false }
    if ($url.UserInfo.Length -gt 0) { return $false }
    if ($url.HostNameType -eq [UriHostNameType]::Dns) { return $url.IdnHost -ieq 'localhost' }
    $ip = $null
    return [Net.IPAddress]::TryParse($url.IdnHost.Trim('[', ']'), [ref]$ip) -and [Net.IPAddress]::IsLoopback($ip)
}

if ($Live -and $Record) {
    Write-Output 'EVAL USAGE: use either -Live or -Record, not both'
    exit 2
}
if ($Live -or $Record) {
    $ollamaUrl = $env:RYZHUK_EVAL_OLLAMA_URL
    if ([string]::IsNullOrWhiteSpace($ollamaUrl)) { $ollamaUrl = 'http://localhost:11434' }
    if (-not (Test-LocalOllamaUrl $ollamaUrl)) {
        Write-Output 'EVAL REFUSED: -Live/-Record only talk to a local Ollama (localhost, 127.0.0.1 or [::1]); no build, no client'
        exit 2
    }
    $env:RYZHUK_EVAL_OLLAMA_URL = $ollamaUrl
    $env:RYZHUK_EVAL_MODE = if ($Live) { 'live' } else { 'record' }
} else {
    # A stray variable must never turn a default run into a model run.
    $env:RYZHUK_EVAL_MODE = 'replay'
}
if ($K -lt 1 -or $K -gt 20) {
    Write-Output 'EVAL USAGE: -K must be between 1 and 20'
    exit 2
}

$repo = Split-Path -Parent $PSScriptRoot
$verify = Join-Path $PSScriptRoot 'verify.ps1'
$reportDir = Join-Path $repo 'evals\reports'
$report = Join-Path $reportDir 'last.json'
New-Item -ItemType Directory -Force -Path $reportDir | Out-Null
# A stale report must never be mistaken for this run.
if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report -Force }

$env:RYZHUK_EVAL_K = "$K"
$env:RYZHUK_EVAL_REPORT = $report

# Proposed group (FEATE1-c): only with -Proposed or -Publish; otherwise the data dir is never read and a stray variable is cleared.
$proposedReport = Join-Path $reportDir 'proposed.json'
$proposedStatus = Join-Path $reportDir 'proposed-status.json'
$proposedNote = $null
$proposedActive = $false
$env:RYZHUK_EVAL_PROPOSED = ''
$env:RYZHUK_EVAL_PROPOSED_REPORT = ''
$env:RYZHUK_EVAL_PROPOSED_STATUS = ''
if ($Proposed -or $Publish) {
    # Same resolution as the -Publish block below.
    $proposedRoot = $env:RYZHUK_ASSISTANT_DATA
    if ([string]::IsNullOrWhiteSpace($proposedRoot) -and -not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $proposedRoot = Join-Path $env:LOCALAPPDATA 'RyzhukAssistant'
    }
    if ([string]::IsNullOrWhiteSpace($proposedRoot)) {
        $proposedNote = 'EVAL PROPOSED skipped: no data dir (set RYZHUK_ASSISTANT_DATA)'
    } else {
        $proposedFolder = Join-Path (Join-Path ([IO.Path]::GetFullPath($proposedRoot)) 'evals') 'proposed'
        $proposedFiles = @()
        if (Test-Path -LiteralPath $proposedFolder -PathType Container) {
            $proposedFiles = @(Get-ChildItem -LiteralPath $proposedFolder -Filter '*.json' -File)
        }
        if ($proposedFiles.Count -eq 0) {
            $proposedNote = 'EVAL PROPOSED none'
        } else {
            # A stale report must never be mistaken for this run; the status file stays (it carries the green streaks).
            if (Test-Path -LiteralPath $proposedReport) { Remove-Item -LiteralPath $proposedReport -Force }
            $env:RYZHUK_EVAL_PROPOSED = $proposedFolder
            $env:RYZHUK_EVAL_PROPOSED_REPORT = $proposedReport
            $env:RYZHUK_EVAL_PROPOSED_STATUS = $proposedStatus
            $proposedActive = $true
        }
    }
}

function Invoke-Verify([string[]]$verifyArgs) {
    # verify.ps1 prints its own compact result; keep the output to show only on failure.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $lines = & powershell -NoProfile -File $verify @verifyArgs
    $code = $LASTEXITCODE
    $ErrorActionPreference = $previous
    return @{ Code = $code; Lines = @($lines) }
}

if (-not $NoBuild) {
    $build = Invoke-Verify @('-Stage', 'build')
    if ($build.Code -ne 0) {
        $build.Lines | Select-Object -Last 15 | ForEach-Object { Write-Output $_ }
        Write-Output 'EVAL FAIL build failed'
        exit 1
    }
}

$run = Invoke-Verify @('-Stage', 'test', '-NoRestore', '-Filter', 'Category=Eval')

if (-not (Test-Path -LiteralPath $report)) {
    $run.Lines | Select-Object -Last 15 | ForEach-Object { Write-Output $_ }
    Write-Output 'EVAL FAIL no report written (cases missing or malformed, or the suite did not run)'
    exit 1
}

try {
    $reportText = [IO.File]::ReadAllText($report, [Text.Encoding]::UTF8)
    $data = $reportText | ConvertFrom-Json
} catch {
    Write-Output 'EVAL FAIL report is unreadable'
    exit 1
}

function Copy-Atomic([string]$source, [string]$destination) {
    # Temp file in the destination folder, then a move over the target: a reader (the panel) never sees a half-written file.
    $folder = Split-Path -Parent $destination
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $temp = Join-Path $folder ((Split-Path -Leaf $destination) + '.' + [Guid]::NewGuid().ToString('n') + '.tmp')
    try {
        [IO.File]::Copy($source, $temp, $true)
        # File.Move cannot overwrite on .NET Framework (PowerShell 5.1); Replace swaps the file in one step.
        if (Test-Path -LiteralPath $destination -PathType Leaf) {
            [IO.File]::Replace($temp, $destination, ($temp + '.bak'))
            Remove-Item -LiteralPath ($temp + '.bak') -Force -ErrorAction SilentlyContinue
        }
        else { [IO.File]::Move($temp, $destination) }
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
    }
}

# History line + optional publish/baseline, for a pass AND a fail run. The date is taken from the raw text (ConvertFrom-Json turns it into a local DateTime).
$startedAt = $null
$match = [Regex]::Match($reportText, '"startedAt"\s*:\s*"([^"]+)"')
$parsedDate = [DateTimeOffset]::MinValue
if ($match.Success -and [DateTimeOffset]::TryParse($match.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$parsedDate)) {
    $startedAt = $parsedDate.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
}
$histOverall = $data.overall
if ($startedAt -and $null -ne $histOverall -and $null -ne $histOverall.total -and $null -ne $histOverall.passedK) {
    $historyFile = Join-Path $reportDir 'history.jsonl'
    $entry = '{{"started_at":"{0}","k":{1},"passed":{2},"total":{3}}}' -f $startedAt, [int]$data.k, [int]$histOverall.passedK, [int]$histOverall.total
    $prefix = ''
    if ((Test-Path -LiteralPath $historyFile) -and ((Get-Item -LiteralPath $historyFile).Length -gt 0)) {
        $bytes = [IO.File]::ReadAllBytes($historyFile)
        if ($bytes[$bytes.Length - 1] -ne 10) { $prefix = "`n" }
    }
    [IO.File]::AppendAllText($historyFile, $prefix + $entry + "`n", (New-Object Text.UTF8Encoding($false)))
}

$baselineFile = Join-Path $repo 'evals\baseline.json'
if ($SetBaseline -and $startedAt -and $null -ne $histOverall -and $null -ne $histOverall.total) {
    $recorded = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $baselineText = '{{"passed":{0},"total":{1},"k":{2},"recorded":"{3}"}}' -f [int]$histOverall.passedK, [int]$histOverall.total, [int]$data.k, $recorded
    [IO.File]::WriteAllText($baselineFile, $baselineText + "`n", (New-Object Text.UTF8Encoding($false)))
    Write-Output "EVAL BASELINE recorded $($histOverall.passedK)/$($histOverall.total) k=$($data.k)"
}

if ($Publish) {
    $dataRoot = $env:RYZHUK_ASSISTANT_DATA
    if ([string]::IsNullOrWhiteSpace($dataRoot)) { $dataRoot = Join-Path $env:LOCALAPPDATA 'RyzhukAssistant' }
    $publishDir = Join-Path ([IO.Path]::GetFullPath($dataRoot)) 'evals'
    $sources = @($report, (Join-Path $reportDir 'history.jsonl'), $baselineFile)
    # Only a status written by THIS run's group: with no proposed folder a leftover file must not reach the panel.
    if ($proposedActive) { $sources += $proposedStatus }
    foreach ($source in $sources) {
        if (Test-Path -LiteralPath $source -PathType Leaf) {
            Copy-Atomic $source (Join-Path $publishDir (Split-Path -Leaf $source))
        }
    }
    Write-Output "EVAL PUBLISHED to $publishDir"
}

foreach ($name in ($data.categories.PSObject.Properties.Name | Sort-Object)) {
    $c = $data.categories.$name
    Write-Output ("{0,-11} total={1} passRate={2}" -f $name, $c.total, $c.passRate.ToString("0.00", [Globalization.CultureInfo]::InvariantCulture))
}
foreach ($case in @($data.cases | Where-Object { -not $_.passed })) {
    Write-Output ("FAILED {0} ({1}/{2}): {3}" -f $case.id, $case.passedRuns, $case.k, $case.detail)
}

if ($proposedActive) {
    $proposedLine = 'EVAL PROPOSED none'
    try {
        if (Test-Path -LiteralPath $proposedStatus -PathType Leaf) {
            $status = [IO.File]::ReadAllText($proposedStatus, [Text.Encoding]::UTF8) | ConvertFrom-Json
            $statusCases = @($status.cases | Where-Object { $null -ne $_ })
            $proposedLine = 'EVAL PROPOSED {0}/{1} stabili={2} saltati={3}' -f @($statusCases | Where-Object { $_.passed -eq $true }).Count, $statusCases.Count, @($statusCases | Where-Object { $_.stable -eq $true }).Count, [int]$status.skipped
        }
    } catch {
        $proposedLine = 'EVAL PROPOSED unreadable status'
    }
    Write-Output $proposedLine
} elseif ($proposedNote) {
    Write-Output $proposedNote
}

$overall = $data.overall
$ok = ($run.Code -eq 0) -and ($overall.total -gt 0) -and ($overall.passedK -eq $overall.total)
if ($ok) {
    Write-Output ("EVAL PASS {0}/{1} k={2}" -f $overall.passedK, $overall.total, $data.k)
    exit 0
}
if ($run.Code -ne 0 -and $overall.passedK -eq $overall.total) {
    # All cases passed but a suite test failed (for example the size or category minimum).
    $run.Lines | Select-Object -Last 10 | ForEach-Object { Write-Output $_ }
}
Write-Output ("EVAL FAIL {0}/{1} k={2}" -f $overall.passedK, $overall.total, $data.k)
exit 1
