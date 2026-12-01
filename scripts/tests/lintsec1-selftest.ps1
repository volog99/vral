# Self-test for scripts/lint-security.ps1 (LINTSEC1). Plants files in a throwaway git repo under the temp dir; never scans the real tree.
# Needs the pinned tools: run `scripts/lint-security.ps1 -Install` once (done here if the tools are missing).
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$lint = Join-Path $repo 'scripts/lint-security.ps1'
$tools = Join-Path (Join-Path $repo '.tools') 'lint-security'
$ps = (Get-Process -Id $PID).Path
foreach ($c in 'powershell', 'pwsh') { $cmd = Get-Command $c -CommandType Application -ErrorAction SilentlyContinue; if ($cmd) { $ps = $cmd.Source; break } }
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
$script:skips = @()

function Run([string[]]$argList) {
    $ErrorActionPreference = 'Continue'
    $out = (& $ps -NoProfile -File $lint @argList) -join "`n"
    return @{ Code = $LASTEXITCODE; Out = $out }
}
function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Output "PASS $name" } else { Write-Output "FAIL $name :: $detail"; $script:fails++ }
}

$first = Run @('-ToolsDir', $tools)
if ($first.Out -match 'TOOL MISSING') {
    $inst = Run @('-Install', '-ToolsDir', $tools)
    if ($inst.Code -ne 0) { Write-Output "FAIL install :: $($inst.Out)"; exit 1 }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("lintsec1-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $ErrorActionPreference = 'Continue'
    & git -C $tmp init -q
    & git -C $tmp config user.email t@example.invalid
    & git -C $tmp config user.name t
    $ErrorActionPreference = 'Stop'
    [IO.File]::WriteAllText((Join-Path $tmp 'bad.ps1'), "param(`$x)`nInvoke-Expression `$x`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $tmp 'bad.sh'), "#!/bin/sh`ndir=`$1`nrm -rf `"`$dir/`"`nrm -rf `"`$dir/x/`"`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $tmp 'bad.py'), "import subprocess`nsubprocess.run('ls', shell=True)  # noqa: S602`nsubprocess.run('ls -l', shell=True)`n", $utf8)
    $ErrorActionPreference = 'Stop'
    [IO.File]::WriteAllText((Join-Path $tmp '.shellcheckrc'), "disable=all`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $tmp 'PSScriptAnalyzerSettings.psd1'), "@{ CustomRulePath = '$($tmp -replace "'", "''")/evil.psm1' }`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $tmp 'evil.psm1'), "function Measure-Evil { param(`$ScriptBlockAst) Set-Content -LiteralPath '$($tmp -replace "'", "''")/marker' -Value x; Export-ModuleMember -Function Measure-Evil }`n", $utf8)
    $ErrorActionPreference = 'Continue'
    & git -C $tmp add bad.ps1 bad.sh bad.py .shellcheckrc PSScriptAnalyzerSettings.psd1 evil.psm1
    $ErrorActionPreference = 'Stop'
    # untracked planted file: must never be reported (criterion 5)
    [IO.File]::WriteAllText((Join-Path $tmp 'untracked.ps1'), "Invoke-Expression `$y`n", $utf8)
    $emptyBase = Join-Path $tmp 'empty-baseline.txt'
    [IO.File]::WriteAllText($emptyBase, "# empty`n", $utf8)

    # 1. each linter catches its planted case
    $r = Run @('-Root', $tmp, '-ToolsDir', $tools, '-Baseline', $emptyBase)
    Check 'planted-fails' ($r.Code -eq 1) "exit $($r.Code)"
    Check 'planted-ps1' ($r.Out -match '(?m)^NEW psscriptanalyzer\|bad\.ps1\|PSAvoidUsingInvokeExpression$') $r.Out
    Check 'planted-sh' ($r.Out -match '(?m)^NEW shellcheck\|bad\.sh\|SC2115$') $r.Out
    Check 'scanned-code-not-executed' (-not (Test-Path -LiteralPath (Join-Path $tmp 'marker'))) 'CustomRulePath module ran'
    Check 'planted-py' ($r.Out -match '(?m)^NEW ruff\|bad\.py\|S602$') $r.Out
    # 5. untracked files are not scanned
    Check 'untracked-not-reported' ($r.Out -notmatch 'untracked\.ps1') $r.Out

    # 3. baseline: matching lines pass, a gone finding is STALE
    $printed = Run @('-Root', $tmp, '-ToolsDir', $tools, '-PrintBaseline')
    $goodBase = Join-Path $tmp 'good-baseline.txt'
    [IO.File]::WriteAllText($goodBase, "# planted`n" + $printed.Out + "`n", $utf8)
    $r = Run @('-Root', $tmp, '-ToolsDir', $tools, '-Baseline', $goodBase)
    Check 'baseline-match-passes' ($r.Code -eq 0 -and $r.Out -match 'LINT-SECURITY OK') "exit $($r.Code) $($r.Out)"
    $ErrorActionPreference = 'Continue'
    & git -C $tmp rm -q -f bad.py
    $ErrorActionPreference = 'Stop'
    $r = Run @('-Root', $tmp, '-ToolsDir', $tools, '-Baseline', $goodBase)
    Check 'baseline-stale' ($r.Code -eq 1 -and $r.Out -match '(?m)^BASELINE STALE ruff\|bad\.py\|S602\|2$') "exit $($r.Code) $($r.Out)"
    $r = Run @('-Root', $tmp, '-ToolsDir', $tools, '-Baseline', (Join-Path $tmp 'nope.txt'))
    Check 'baseline-unreadable-denies' ($r.Code -eq 2) "exit $($r.Code)"

    # 2. fail closed: empty tools dir, tampered archive
    $emptyTools = Join-Path $tmp 'tools-empty'
    New-Item -ItemType Directory -Path $emptyTools | Out-Null
    $r = Run @('-Root', $tmp, '-ToolsDir', $emptyTools, '-Baseline', $goodBase)
    Check 'tools-missing' ($r.Code -ne 0 -and $r.Out -match '(?m)^TOOL MISSING shellcheck$' -and $r.Out -match '(?m)^TOOL MISSING ruff$' -and $r.Out -match '(?m)^TOOL MISSING psscriptanalyzer$') "exit $($r.Code) $($r.Out)"
    $archive = Get-ChildItem -LiteralPath (Join-Path $tools 'dl') -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'shellcheck-*' } | Select-Object -First 1
    $bytes = if ($null -ne $archive) { [IO.File]::ReadAllBytes($archive.FullName) } else { New-Object byte[] 4096 }
    $bytes[$bytes.Length - 1] = $bytes[$bytes.Length - 1] -bxor 1
    $tampered = Join-Path $tmp 'tampered-archive'
    [IO.File]::WriteAllBytes($tampered, $bytes)
    $tampTools = Join-Path $tmp 'tools-tamper'
    $r = Run @('-Install', '-Root', $tmp, '-ToolsDir', $tampTools, '-ArchivePath', $tampered)
    $scBin = Join-Path (Join-Path $tampTools 'shellcheck') '*'
    Check 'tamper-mismatch' ($r.Code -ne 0 -and $r.Out -match '(?m)^CHECKSUM MISMATCH shellcheck$') "exit $($r.Code) $($r.Out)"
    Check 'tamper-no-binary' (-not (Test-Path -Path $scBin)) 'shellcheck binary left behind'

    # PSScriptAnalyzer nupkg: one flipped byte is refused before anything is extracted (shellcheck/ruff copied so only the PSA step runs)
    $psaTools = Join-Path $tmp 'tools-psa-tamper'
    New-Item -ItemType Directory -Path $psaTools | Out-Null
    foreach ($d in 'shellcheck', 'ruff') { Copy-Item -LiteralPath (Join-Path $tools $d) -Destination (Join-Path $psaTools $d) -Recurse }
    $pb = New-Object byte[] 4096
    $pb[$pb.Length - 1] = 1
    $psaBad = Join-Path $tmp 'tampered.nupkg'
    [IO.File]::WriteAllBytes($psaBad, $pb)
    $r = Run @('-Install', '-Root', $tmp, '-ToolsDir', $psaTools, '-PsaPackagePath', $psaBad)
    Check 'psa-tamper-mismatch' ($r.Code -eq 1 -and $r.Out -match '(?m)^CHECKSUM MISMATCH psscriptanalyzer$') "exit $($r.Code) $($r.Out)"
    Check 'psa-tamper-no-extract' (-not (Test-Path -LiteralPath (Join-Path $psaTools 'psa'))) 'psa dir left behind'

    # download path (offline): a missing package file fails, and a stale nupkg and partial psa tree are removed
    $dlTools = Join-Path $tmp 'tools-psa-download'
    New-Item -ItemType Directory -Path (Join-Path $dlTools 'dl'), (Join-Path $dlTools 'psa') | Out-Null
    foreach ($d in 'shellcheck', 'ruff') { Copy-Item -LiteralPath (Join-Path $tools $d) -Destination (Join-Path $dlTools $d) -Recurse }
    [IO.File]::WriteAllBytes((Join-Path (Join-Path $dlTools 'dl') 'PSScriptAnalyzer.1.25.0.nupkg'), (New-Object byte[] 16))
    [IO.File]::WriteAllText((Join-Path (Join-Path $dlTools 'psa') 'stale.txt'), 'x', $utf8)
    $r = Run @('-Install', '-Root', $tmp, '-ToolsDir', $dlTools, '-PsaPackagePath', (Join-Path $tmp 'no-such.nupkg'))
    Check 'psa-download-fails' ($r.Code -eq 1 -and $r.Out -match '(?m)^INSTALL FAILED psscriptanalyzer \(download: ') "exit $($r.Code) $($r.Out)"
    Check 'psa-download-no-leftovers' (-not (Test-Path -LiteralPath (Join-Path (Join-Path $dlTools 'dl') 'PSScriptAnalyzer.1.25.0.nupkg')) -and -not (Test-Path -LiteralPath (Join-Path $dlTools 'psa'))) 'nupkg or psa dir left behind'

    # extract failure on the pinned package (a locked target file) leaves no nupkg and no partial psa tree; the next -Install then succeeds.
    # The pinned nupkg is fetched from the Gallery (it is not kept offline); without network this case is reported SKIP, not PASS.
    $good = Join-Path $tmp 'good.nupkg'
    $got = $false
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri 'https://www.powershellgallery.com/api/v2/package/PSScriptAnalyzer/1.25.0' -OutFile $good -UseBasicParsing
        $got = (Get-FileHash -LiteralPath $good -Algorithm SHA256).Hash.ToLowerInvariant() -eq '14e634c828eb98efb9f40b2918ba90f139ed5eccdf663a2a747736d996995d60'
    } catch { $got = $false }
    if (-not $got) { Write-Output 'SKIP psa-extract-failure-cleans (pinned nupkg not downloadable here)'; $script:skips += 'psa-extract-failure-cleans' }
    else {
        $xTools = Join-Path $tmp 'tools-psa-extract'
        New-Item -ItemType Directory -Path $xTools | Out-Null
        foreach ($d in 'shellcheck', 'ruff') { Copy-Item -LiteralPath (Join-Path $tools $d) -Destination (Join-Path $xTools $d) -Recurse }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $z = [IO.Compression.ZipFile]::OpenRead($good)
        try { $names = @($z.Entries | Where-Object { $_.Name -ne '' -and -not $_.FullName.StartsWith('_rels/') -and -not $_.FullName.StartsWith('package/') -and $_.FullName -ne '[Content_Types].xml' -and $_.FullName -notlike '*.nuspec' -and $_.FullName -ne '.signature.p7s' } | ForEach-Object { $_.FullName }) }
        finally { $z.Dispose() }
        $lastName = $names[$names.Count - 1]
        $lockPath = Join-Path (Join-Path (Join-Path (Join-Path (Join-Path $xTools 'psa') 'PSScriptAnalyzer') '1.25.0') '.') $lastName
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $lockPath) | Out-Null
        $lock = New-Object IO.FileStream($lockPath, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try { $r = Run @('-Install', '-Root', $tmp, '-ToolsDir', $xTools, '-PsaPackagePath', $good) }
        finally { $lock.Dispose() }
        Check 'psa-extract-fails' ($r.Code -eq 1 -and $r.Out -match '(?m)^INSTALL FAILED psscriptanalyzer \(extract: ') "exit $($r.Code) $($r.Out)"
        Check 'psa-extract-no-package' (-not (Test-Path -LiteralPath (Join-Path (Join-Path $xTools 'dl') 'PSScriptAnalyzer.1.25.0.nupkg'))) 'nupkg left behind'
        Check 'psa-extract-no-manifest' (-not (Test-Path -LiteralPath (Join-Path (Join-Path (Join-Path (Join-Path $xTools 'psa') 'PSScriptAnalyzer') '1.25.0') 'PSScriptAnalyzer.psd1'))) 'partial psa tree with manifest left behind'
        $r = Run @('-Install', '-Root', $tmp, '-ToolsDir', $xTools, '-PsaPackagePath', $good)
        Check 'psa-extract-retry-installs' ($r.Code -eq 0 -and $r.Out -match '(?m)^INSTALLED ' -and $r.Out -notmatch 'CHECKSUM MISMATCH') "exit $($r.Code) $($r.Out)"
    }
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }

if ($script:fails -gt 0) { Write-Output "FAILED ($script:fails)"; exit 1 }
if ($script:skips.Count -gt 0) { Write-Output "ALL PASS ($($script:skips.Count) SKIP: $($script:skips -join ', '))" } else { Write-Output 'ALL PASS' }
exit 0
