<#
.SYNOPSIS
  Weekly, REPORT-ONLY mutation testing of the security core (F3): Policy, Approvals, Security (token/session/secret stores), Capabilities.

.DESCRIPTION
  Runs Stryker.NET (pinned in dotnet-tools.json, config in stryker-config.json) and prints a short survivor summary:
  the mutation score per file and the files with the most surviving mutants. It NEVER fails the build and is not part of any
  gate: exit code is 0 unless the tool itself cannot run (exit 1). Survivors are leads for new tests, not verdicts.

  Run it from a scheduled task, not by hand during a task (a run takes tens of minutes and uses CPU):
    schtasks /Create /SC WEEKLY /D SUN /ST 03:00 /TN "RyzhukMutationReport" /TR "powershell -NoProfile -File <repo>\scripts\mutation-report.ps1"
  (registering the task is an owner action; this script does not do it). The output goes to a temp folder, never into the repo.

  -ReportJson summarizes an existing mutation-report.json without running Stryker (also what the self-test uses).
#>
param(
    [string]$ReportJson,
    [string]$Repo = (Split-Path $PSScriptRoot -Parent),
    [int]$Top = 5
)

$ErrorActionPreference = 'Stop'

if (-not $ReportJson) {
    $out = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-stryker-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    Push-Location $Repo
    try {
        & dotnet tool restore 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Output 'MUTATION REPORT unavailable: dotnet tool restore failed'; exit 1 }
        & dotnet tool run dotnet-stryker -- --output $out 2>&1 | Out-Null   # score is read from the JSON report below
    }
    finally { Pop-Location }
    $found = Get-ChildItem -Path $out -Recurse -Filter 'mutation-report.json' -File -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $found) { Write-Output "MUTATION REPORT unavailable: Stryker produced no mutation-report.json under $out"; exit 1 }
    $ReportJson = $found.FullName
}

if (-not (Test-Path -LiteralPath $ReportJson -PathType Leaf)) { Write-Output "MUTATION REPORT unavailable: not found: $ReportJson"; exit 1 }
try { $report = Get-Content -LiteralPath $ReportJson -Raw -Encoding UTF8 | ConvertFrom-Json }
catch { Write-Output "MUTATION REPORT unavailable: not valid JSON ($($_.Exception.Message))"; exit 1 }
if (-not $report.files) { Write-Output 'MUTATION REPORT unavailable: report has no files section'; exit 1 }

$rows = foreach ($prop in $report.files.PSObject.Properties) {
    $mutants = @($prop.Value.mutants)
    # Detected = Killed or Timeout; undetected = Survived or NoCoverage; Ignored/CompileError are out of the score.
    $detected = @($mutants | Where-Object { $_.status -in 'Killed', 'Timeout' }).Count
    $survived = @($mutants | Where-Object { $_.status -in 'Survived', 'NoCoverage' }).Count
    if (($detected + $survived) -gt 0) {
        [pscustomobject]@{ File = (Split-Path $prop.Name -Leaf); Detected = $detected; Survived = $survived; Score = [Math]::Round(100.0 * $detected / ($detected + $survived), 1) }
    }
}
$rows = @($rows)
$d = ($rows | Measure-Object Detected -Sum).Sum
$s = ($rows | Measure-Object Survived -Sum).Sum
if (-not ($d + $s)) { Write-Output 'MUTATION REPORT: no scored mutants (report-only)'; exit 0 }
Write-Output ([string]::Format([Globalization.CultureInfo]::InvariantCulture, 'MUTATION SCORE {0:0.0}% ({1} killed, {2} survived) over {3} files (report-only, not a gate)', 100.0 * $d / ($d + $s), $d, $s, $rows.Count))
foreach ($r in ($rows | Sort-Object Survived -Descending | Select-Object -First $Top | Where-Object { $_.Survived -gt 0 })) {
    Write-Output ([string]::Format([Globalization.CultureInfo]::InvariantCulture, 'survivors: {0} {1} ({2:0.0}%)', $r.File, $r.Survived, $r.Score))
}
exit 0
