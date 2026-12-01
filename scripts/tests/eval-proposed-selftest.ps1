<#
.SYNOPSIS
  Self-test of `scripts/eval.ps1 -Proposed` / `-Publish` (FEATE1-c) against THROWAWAY data dirs and a throwaway copy of evals/cases under %TEMP%.
  Never touches the real data dir. The repo's git-ignored evals/reports files that eval.ps1 writes are saved first and restored at the end.
  Needs a built test assembly (scripts/verify.ps1 -Stage build); each case is one `eval.ps1 -NoBuild` run. Prints PASS/FAIL per case and ALL PASS.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$evalScript = Join-Path (Join-Path $repo 'scripts') 'eval.ps1'
$reportDir = Join-Path (Join-Path $repo 'evals') 'reports'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-evalprop-selftest-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$utf8 = New-Object Text.UTF8Encoding($false)
$script:fails = 0
$touched = @('last.json', 'history.jsonl', 'proposed.json', 'proposed-status.json')
$saved = @{}
$envNames = @('RYZHUK_ASSISTANT_DATA', 'RYZHUK_EVAL_CASES', 'RYZHUK_EVAL_PROPOSED', 'RYZHUK_EVAL_PROPOSED_REPORT', 'RYZHUK_EVAL_PROPOSED_STATUS')
$savedEnv = @{}

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    $suffix = ''
    if (-not $ok -and $detail) { $suffix = " -- $detail" }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $suffix)
}
function Write-Case([string]$folder, [string]$name, [string]$id, [string]$capability) {
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $json = '{"version":1,"cases":[{"id":"' + $id + '","category":"router","input":"Correggi il bug","expect":{"capability":"' + $capability + '"}}]}'
    [IO.File]::WriteAllText((Join-Path $folder $name), $json, $utf8)
}
function Clear-RepoReports {
    foreach ($name in @('proposed.json', 'proposed-status.json')) {
        $p = Join-Path $reportDir $name
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
    }
}
function Invoke-Eval([string]$dataDir, [string[]]$evalArgs) {
    $env:RYZHUK_ASSISTANT_DATA = $dataDir
    $env:RYZHUK_EVAL_CASES = $casesCopy
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $lines = @(& powershell -NoProfile -File $evalScript -NoBuild @evalArgs 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $previous
    return [pscustomobject]@{ Code = $code; Lines = $lines; Text = ($lines -join "`n") }
}
function Proposed-Lines($result) { return @($result.Lines | Where-Object { $_ -like 'EVAL PROPOSED*' }) }

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    foreach ($n in $envNames) { $savedEnv[$n] = [Environment]::GetEnvironmentVariable($n) }
    New-Item -ItemType Directory -Force -Path $reportDir | Out-Null
    foreach ($n in $touched) {
        $p = Join-Path $reportDir $n
        if (Test-Path -LiteralPath $p -PathType Leaf) { $saved[$n] = [IO.File]::ReadAllBytes($p) } else { $saved[$n] = $null }
    }
    $casesCopy = Join-Path $tmp 'cases'
    New-Item -ItemType Directory -Force -Path $casesCopy | Out-Null
    Copy-Item -Path (Join-Path (Join-Path (Join-Path $repo 'evals') 'cases') '*') -Destination $casesCopy -Recurse

    # A. No flag: no EVAL PROPOSED line, the data dir is not read (a missing path is not even created), no proposed files appear.
    Clear-RepoReports
    $neverRead = Join-Path $tmp 'never-read'
    $a = Invoke-Eval $neverRead @()
    Check 'no flag: exit 0 (baseline decides)' ($a.Code -eq 0) ("code=$($a.Code) " + (($a.Lines | Select-Object -Last 3) -join ' / '))
    Check 'no flag: no EVAL PROPOSED line' ((Proposed-Lines $a).Count -eq 0) $a.Text
    Check 'no flag: data dir not read or created, no proposed report' ((-not (Test-Path -LiteralPath $neverRead)) -and (-not (Test-Path -LiteralPath (Join-Path $reportDir 'proposed.json'))) -and (-not (Test-Path -LiteralPath (Join-Path $reportDir 'proposed-status.json'))))

    # B. -Proposed with one passing and one failing proposed case: exit 0 (a red proposed case never fails the run) and the compact line.
    Clear-RepoReports
    $dataB = Join-Path $tmp 'dataB'
    $folderB = Join-Path (Join-Path $dataB 'evals') 'proposed'
    Write-Case $folderB 'p-ok.json' 'p-ok' 'Code'
    Write-Case $folderB 'p-bad.json' 'p-bad' 'Research'
    $b = Invoke-Eval $dataB @('-Proposed')
    Check '-Proposed: exit 0 although a proposed case fails' ($b.Code -eq 0) ("code=$($b.Code) " + (($b.Lines | Select-Object -Last 3) -join ' / '))
    Check '-Proposed: prints EVAL PROPOSED 1/2 stabili=0 saltati=0' ((Proposed-Lines $b) -contains 'EVAL PROPOSED 1/2 stabili=0 saltati=0') $b.Text
    Check '-Proposed: proposed report and status written in the repo reports dir' ((Test-Path -LiteralPath (Join-Path $reportDir 'proposed.json')) -and (Test-Path -LiteralPath (Join-Path $reportDir 'proposed-status.json')))
    Check '-Proposed: nothing published without -Publish' (-not (Test-Path -LiteralPath (Join-Path (Join-Path $dataB 'evals') 'proposed-status.json')))

    # C. Missing proposed folder: EVAL PROPOSED none.
    Clear-RepoReports
    $dataC = Join-Path $tmp 'dataC'
    New-Item -ItemType Directory -Force -Path $dataC | Out-Null
    $c = Invoke-Eval $dataC @('-Proposed')
    Check 'missing folder: exit 0 and EVAL PROPOSED none' (($c.Code -eq 0) -and ((Proposed-Lines $c) -contains 'EVAL PROPOSED none')) $c.Text

    # D. A malformed proposed file is counted as skipped, the good one still runs.
    Clear-RepoReports
    $dataD = Join-Path $tmp 'dataD'
    $folderD = Join-Path (Join-Path $dataD 'evals') 'proposed'
    Write-Case $folderD 'p-ok.json' 'p-ok' 'Code'
    [IO.File]::WriteAllText((Join-Path $folderD 'broken.json'), '{"version":1,"cases":[', $utf8)
    $d = Invoke-Eval $dataD @('-Proposed')
    Check 'malformed file: counted as saltati=1, good case still runs' (($d.Code -eq 0) -and ((Proposed-Lines $d) -contains 'EVAL PROPOSED 1/1 stabili=0 saltati=1')) $d.Text

    # E. -Publish implies the group and copies proposed-status.json (with last.json) into <data>\evals, no temp leftovers.
    Clear-RepoReports
    $dataE = Join-Path $tmp 'dataE'
    Write-Case (Join-Path (Join-Path $dataE 'evals') 'proposed') 'p-ok.json' 'p-ok' 'Code'
    $e = Invoke-Eval $dataE @('-Publish')
    $publishE = Join-Path $dataE 'evals'
    $statusOut = Join-Path $publishE 'proposed-status.json'
    Check '-Publish: copies proposed-status.json and last.json' (($e.Code -eq 0) -and (Test-Path -LiteralPath $statusOut) -and (Test-Path -LiteralPath (Join-Path $publishE 'last.json'))) $e.Text
    Check '-Publish: also prints the EVAL PROPOSED line' ((Proposed-Lines $e) -contains 'EVAL PROPOSED 1/1 stabili=0 saltati=0') $e.Text
    Check '-Publish: no temp leftovers in the data dir' (@(Get-ChildItem -LiteralPath $publishE -Filter '*.tmp*' -File -ErrorAction SilentlyContinue).Count -eq 0)
    $copied = $null
    if (Test-Path -LiteralPath $statusOut) { $copied = [IO.File]::ReadAllText($statusOut, [Text.Encoding]::UTF8) | ConvertFrom-Json }
    Check '-Publish: the copied status holds the case with its streak' (($null -ne $copied) -and (@($copied.cases).Count -eq 1) -and ($copied.cases[0].id -eq 'p-ok') -and ($copied.cases[0].consecutivePasses -eq 1))

    # F. -Publish with no proposed folder must not publish a leftover status from an earlier run (the status is still in the repo reports dir).
    $dataF = Join-Path $tmp 'dataF'
    New-Item -ItemType Directory -Force -Path $dataF | Out-Null
    $f = Invoke-Eval $dataF @('-Publish')
    Check '-Publish without a proposed folder: none, and the leftover status is not published' (($f.Code -eq 0) -and ((Proposed-Lines $f) -contains 'EVAL PROPOSED none') -and (-not (Test-Path -LiteralPath (Join-Path (Join-Path $dataF 'evals') 'proposed-status.json')))) $f.Text
} finally {
    foreach ($n in $envNames) { [Environment]::SetEnvironmentVariable($n, $savedEnv[$n]) }
    foreach ($n in $touched) {
        $p = Join-Path $reportDir $n
        if ($null -ne $saved[$n]) { [IO.File]::WriteAllBytes($p, $saved[$n]) }
        elseif (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
    }
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "$($script:fails) FAILED"
exit 1
