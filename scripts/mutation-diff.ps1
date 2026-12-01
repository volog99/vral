<#
.SYNOPSIS
  ADVISORY mutation testing of only the Core source files a task changed (PROC1127F): runs Stryker.NET on the
  src/Ryzhuk.Assistant.Core/**/*.cs files changed in <Base>...HEAD under a time cap and prints the surviving mutants with file:line.

.DESCRIPTION
  Report only, never a gate: exit 0 even with survivors. Stryker.NET is the version pinned in dotnet-tools.json (no new dependency); its
  launch and the mutation-report.json reading (Killed/Timeout detected, Survived/NoCoverage undetected) follow scripts/mutation-report.ps1.
  The Stryker config is a TEMPORARY copy of stryker-config.json written under the temp dir (never in the repo) with `mutate` narrowed to the
  changed files. A survivor on a path that SECURITY-PATHS.txt calls a security path (security-dirs / security-files) is marked [security]:
  a mandatory checklist point for the reviewer (.claude/skills/ciclo-revisione/SKILL.md).
  No parameter names a command or an executable to run.

  Exit codes: 0 report printed (also nothing to mutate, or timeout), 1 Stryker/report unavailable, 2 usage error (bad parameter or base ref).

  -ReportJson summarizes an existing mutation-report.json without running Stryker (filtered to the changed files when -Base is given).
  -DryRun prints the changed Core files and the temp config (path + content) and does not run Stryker.
#>
[CmdletBinding()]
param(
    [string]$Base,
    [string]$Repo = (Split-Path $PSScriptRoot -Parent),
    [string]$TimeoutMinutes = '20',
    [string]$Concurrency = '2',
    [string]$ReportJson,
    [switch]$DryRun,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Unknown   # catches an unknown parameter so it is exit 2, never silently ignored
)

$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture
$coreRoot = 'src/Ryzhuk.Assistant.Core/'

function Fail-Usage([string]$reason) {
    [Console]::Error.WriteLine("usage: mutation-diff.ps1 -Base <ref> [-Repo <dir>] [-TimeoutMinutes 1..120] [-Concurrency 1..4] [-ReportJson <file>] [-DryRun] -- $reason")
    exit 2
}
function Fail-Unavailable([string]$reason) { Write-Output "MUTATION DIFF unavailable: $reason"; exit 1 }

# ---- parameters (validated by hand so every bad value is exit 2, not a binding error)
if ($Unknown) { Fail-Usage "unknown parameter or argument: $($Unknown -join ' ')" }
$timeoutMin = 0
if (-not [int]::TryParse($TimeoutMinutes, [Globalization.NumberStyles]::None, $inv, [ref]$timeoutMin) -or $timeoutMin -lt 1 -or $timeoutMin -gt 120) { Fail-Usage "-TimeoutMinutes must be 1..120 (got '$TimeoutMinutes')" }
$conc = 0
if (-not [int]::TryParse($Concurrency, [Globalization.NumberStyles]::None, $inv, [ref]$conc) -or $conc -lt 1 -or $conc -gt 4) { Fail-Usage "-Concurrency must be 1..4 (got '$Concurrency')" }
if (-not $Base -and -not $ReportJson) { Fail-Usage '-Base is required unless -ReportJson is given' }
if ($Base -and ($Base.StartsWith('-') -or $Base -notmatch '^[A-Za-z0-9_./@~^{}\-]+$')) { Fail-Usage "-Base is not a plain git ref (got '$Base')" }
if (-not (Test-Path -LiteralPath $Repo -PathType Container)) { Fail-Usage "-Repo is not a directory: $Repo" }
$Repo = [IO.Path]::GetFullPath($Repo)

function Invoke-Git([string[]]$gitArgs) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& git -C $Repo -c core.quotepath=off @gitArgs 2>$null); return @{ Code = $LASTEXITCODE; Lines = @($o | ForEach-Object { "$_" }) } }
    finally { $ErrorActionPreference = $prev }
}

# ---- changed files
$coreFiles = New-Object System.Collections.Generic.List[string]     # repo-relative, safe for a mutate glob
$outside = New-Object System.Collections.Generic.List[string]
$unsafeNames = New-Object System.Collections.Generic.List[string]
if ($Base) {
    $top = Invoke-Git @('rev-parse', '--show-toplevel')
    if ($top.Code -ne 0) { Fail-Usage "-Repo is not a git repository: $Repo" }
    $res = Invoke-Git @('rev-parse', '--verify', '--quiet', "$Base^{commit}")
    if ($res.Code -ne 0 -or $res.Lines.Count -ne 1 -or $res.Lines[0] -notmatch '^[0-9a-f]{40,64}$') { Fail-Usage "unknown base ref: $Base" }
    $baseSha = $res.Lines[0]
    $diff = Invoke-Git @('diff', '--name-status', '--no-renames', "$baseSha...HEAD")
    if ($diff.Code -ne 0) { Fail-Usage "git diff failed for base $Base" }
    foreach ($line in $diff.Lines) {
        $parts = $line -split "`t", 2
        if ($parts.Count -ne 2 -or $parts[0].StartsWith('D')) { continue }   # a deleted file has nothing to mutate
        $p = $parts[1]
        if ($p.StartsWith($coreRoot, [StringComparison]::Ordinal) -and $p.EndsWith('.cs', [StringComparison]::Ordinal)) {
            if ($p -cmatch '^[A-Za-z0-9_./-]+$') { $coreFiles.Add($p) } else { $unsafeNames.Add($p) }
        }
        elseif ($p.StartsWith('src/', [StringComparison]::Ordinal) -and $p.EndsWith('.cs', [StringComparison]::Ordinal)) { $outside.Add($p) }
    }
}
$coreSorted = @($coreFiles | Sort-Object { $_ } -CaseSensitive)

function Write-Side-Notes {
    foreach ($p in ($outside | Sort-Object { $_ } -CaseSensitive)) { Write-Output "not mutated (outside Core): $p" }
    foreach ($p in ($unsafeNames | Sort-Object { $_ } -CaseSensitive)) { Write-Output "not mutated (unsupported file name): $p" }
}

if ($Base) {
    if ($coreSorted.Count -eq 0) {
        Write-Output "MUTATION DIFF ${Base}: no changed Core src files (nothing to mutate)"
        Write-Side-Notes
        exit 0
    }
    Write-Output "MUTATION DIFF ${Base}: $($coreSorted.Count) changed Core files"
    Write-Side-Notes
}

# ---- shared files: the repo's own copy, else this script's repository
function Find-RepoFile([string]$rel) {
    foreach ($root in @($Repo, (Split-Path $PSScriptRoot -Parent))) {
        $f = Join-Path $root $rel
        if (Test-Path -LiteralPath $f -PathType Leaf) { return $f }
    }
    return $null
}

# ---- security paths (fail closed: an unreadable list makes the report unavailable)
$secDirs = @(); $secFiles = @()
function Read-SecurityKey([string[]]$lines, [string]$key) {
    foreach ($l in $lines) {
        if ($l -match ('^' + [regex]::Escape($key) + ':\s*(.*)$')) {
            return @($Matches[1] -split '[\s,|]+' | Where-Object { $_ -and $_ -match '^[A-Za-z0-9_./-]+$' })
        }
    }
    return @()
}
if ($ReportJson -or -not $DryRun) {
    if ($Base) {
        # like pick-reviewer: the BASE copy, so the reviewed head cannot weaken its own list
        $sg = Invoke-Git @('show', "${baseSha}:docs/process/SECURITY-PATHS.txt")
        if ($sg.Code -ne 0) { Fail-Unavailable "docs/process/SECURITY-PATHS.txt not found in base $Base" }
        $secLines = $sg.Lines
    }
    else {
        $secPath = Find-RepoFile 'docs/process/SECURITY-PATHS.txt'
        if (-not $secPath) { Fail-Unavailable 'docs/process/SECURITY-PATHS.txt not found' }
        try { $secLines = @(Get-Content -LiteralPath $secPath -Encoding UTF8) } catch { Fail-Unavailable "SECURITY-PATHS.txt unreadable: $($_.Exception.Message)" }
    }
    $secDirs = Read-SecurityKey $secLines 'security-dirs'
    $secFiles = Read-SecurityKey $secLines 'security-files'
    if ($secDirs.Count -eq 0 -or $secFiles.Count -eq 0) { Fail-Unavailable 'SECURITY-PATHS.txt has an empty security-dirs or security-files key' }
}
function Test-SecurityPath([string]$repoRel) {
    $segs = $repoRel.Split('/')
    if ($segs.Count -lt 2 -or $segs[0] -ne 'src') { return $false }
    $file = $segs[$segs.Count - 1]
    foreach ($t in $secDirs) {
        for ($i = 1; $i -lt $segs.Count - 1; $i++) { if ($segs[$i].Equals($t, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
        if ($file.StartsWith($t, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    foreach ($t in $secFiles) { if ($file.Equals($t, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
    return $false
}

# ---- temporary Stryker config (never inside the repo)
$work = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-mutdiff-" + [Guid]::NewGuid().ToString('N'))
$cfgPath = Join-Path $work 'stryker-config.json'
$outDir = Join-Path $work 'out'
function New-TempConfig {
    $src = Find-RepoFile 'stryker-config.json'
    if (-not $src) { Fail-Unavailable 'stryker-config.json not found' }
    try { $cfg = Get-Content -LiteralPath $src -Raw -Encoding UTF8 | ConvertFrom-Json } catch { Fail-Unavailable "stryker-config.json is not valid JSON ($($_.Exception.Message))" }
    $sc = $cfg.'stryker-config'
    if (-not $sc) { Fail-Unavailable 'stryker-config.json has no stryker-config section' }
    $globs = @($coreSorted | ForEach-Object { '**/' + $_.Substring($coreRoot.Length) })
    $sc | Add-Member -NotePropertyName 'mutate' -NotePropertyValue $globs -Force
    $sc | Add-Member -NotePropertyName 'reporters' -NotePropertyValue @('json') -Force
    $sc | Add-Member -NotePropertyName 'concurrency' -NotePropertyValue $conc -Force
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $script:cfgJson = $cfg | ConvertTo-Json -Depth 10   # not returned: a Fail-Unavailable line above must reach the console
    [IO.File]::WriteAllText($cfgPath, $script:cfgJson, (New-Object Text.UTF8Encoding($false)))
}

if ($DryRun) {
    if (-not $Base) { Fail-Usage '-DryRun needs -Base' }
    foreach ($p in $coreSorted) { Write-Output "would mutate: $p" }
    New-TempConfig
    Write-Output "temp config: $cfgPath"
    Write-Output $script:cfgJson
    exit 0
}

# ---- run Stryker under the time cap (no -ReportJson)
function Stop-Tree([System.Diagnostics.Process]$proc) {
    try {
        if (Get-Command taskkill -ErrorAction SilentlyContinue) { & taskkill /T /F /PID $proc.Id 2>&1 | Out-Null }
        else { $proc.Kill($true) }
    }
    catch { try { $proc.Kill() } catch { } }
}
function Quote-Arg([string]$a) { if ($a -match '\s') { return '"' + $a + '"' } else { return $a } }
function Invoke-Timed([string]$exe, [string[]]$exeArgs, [datetime]$deadline) {
    $o = Join-Path $work ([Guid]::NewGuid().ToString('N') + '.out'); $e = Join-Path $work ([Guid]::NewGuid().ToString('N') + '.err')
    $proc = Start-Process -FilePath $exe -ArgumentList @($exeArgs | ForEach-Object { Quote-Arg $_ }) -WorkingDirectory $Repo -RedirectStandardOutput $o -RedirectStandardError $e -PassThru -NoNewWindow
    while (-not $proc.HasExited) {
        if ((Get-Date) -gt $deadline) { Stop-Tree $proc; try { $proc.WaitForExit(5000) | Out-Null } catch { }; return 'timeout' }
        Start-Sleep -Milliseconds 500
    }
    $proc.WaitForExit()
    return [int]$proc.ExitCode
}

$mutantRows = $null
try {
    if (-not $ReportJson) {
        $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
        if (-not $dotnet) { Fail-Unavailable 'dotnet not found' }
        New-TempConfig
        $deadline = (Get-Date).AddMinutes($timeoutMin)
        $c = Invoke-Timed $dotnet.Source @('tool', 'restore') $deadline
        if ($c -is [string]) { Write-Output "MUTATION DIFF timeout after $timeoutMin min (partial report ignored)"; exit 0 }
        if ($c -ne 0) { Fail-Unavailable 'dotnet tool restore failed' }
        $c = Invoke-Timed $dotnet.Source @('tool', 'run', 'dotnet-stryker', '--', '--config-file', $cfgPath, '--output', $outDir) $deadline
        if ($c -is [string]) { Write-Output "MUTATION DIFF timeout after $timeoutMin min (partial report ignored)"; exit 0 }
        $found = Get-ChildItem -Path $outDir -Recurse -Filter 'mutation-report.json' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (-not $found) { Fail-Unavailable "Stryker (exit $c) produced no mutation-report.json" }
        $ReportJson = $found.FullName
    }

    if (-not (Test-Path -LiteralPath $ReportJson -PathType Leaf)) { Fail-Unavailable "report not found: $ReportJson" }
    try { $report = Get-Content -LiteralPath $ReportJson -Raw -Encoding UTF8 | ConvertFrom-Json }
    catch { Fail-Unavailable "report is not valid JSON ($($_.Exception.Message))" }
    if (-not $report -or -not $report.files) { Fail-Unavailable 'report has no files section' }

    # map each report file key to a changed repo-relative path (keys may be absolute or project-relative, / or \)
    $repoNorm = ($Repo -replace '\\', '/').TrimEnd('/') + '/'
    $killed = 0; $survived = 0; $surv = New-Object System.Collections.Generic.List[object]
    $reportFiles = 0
    foreach ($prop in $report.files.PSObject.Properties) {
        $key = ($prop.Name -replace '\\', '/')
        $rel = $null
        if ($Base) {
            foreach ($c2 in $coreSorted) {
                $inCore = $c2.Substring($coreRoot.Length)
                if ($key -ceq $c2 -or $key.EndsWith('/' + $c2, [StringComparison]::Ordinal) -or $key -ceq $inCore -or $key.EndsWith('/' + $inCore, [StringComparison]::Ordinal)) { $rel = $c2; break }
            }
            if (-not $rel) { continue }
        }
        else {
            $rel = if ($key.StartsWith($repoNorm, [StringComparison]::OrdinalIgnoreCase)) { $key.Substring($repoNorm.Length) } else { $key }
        }
        $reportFiles++
        foreach ($m in @($prop.Value.mutants)) {
            if ($m.status -in 'Killed', 'Timeout') { $killed++ }
            elseif ($m.status -in 'Survived', 'NoCoverage') {
                $survived++
                $line = 0; if ($m.location -and $m.location.start) { $line = [int]$m.location.start.line }
                $surv.Add([pscustomobject]@{ Path = $rel; Line = $line; Mutator = "$($m.mutatorName)"; Sec = (Test-SecurityPath $rel) })
            }
        }
    }
    if (-not $Base) { Write-Output "MUTATION DIFF (report only): $reportFiles report files" }
    foreach ($s in ($surv | Sort-Object @{ Expression = { $_.Path } }, @{ Expression = { $_.Line } })) {
        Write-Output ("SURVIVED {0}:{1} {2}{3}" -f $s.Path, $s.Line, $s.Mutator, $(if ($s.Sec) { ' [security]' } else { '' }))
    }
    Write-Output "MUTATION DIFF SUMMARY killed $killed survived $survived (report-only, not a gate)"
    exit 0
}
finally {
    if ((Test-Path -LiteralPath $work) -and -not $DryRun) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}
