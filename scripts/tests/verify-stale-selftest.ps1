<#
.SYNOPSIS
  Self-test of the stale-binaries guard of scripts/verify.ps1 (GATESTALE1). Builds a throwaway source tree under %TEMP% (fake csproj files and fake
  DLLs with explicit timestamps) and drives verify.ps1 through the seam RYZHUK_VERIFY_STALE_ROOT (honoured only with RYZHUK_SELFTEST=1), which makes
  the check run on that tree and exit at once. Never starts dotnet, never touches the real repo binaries. PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$verify = Join-Path (Split-Path $PSScriptRoot -Parent) 'verify.ps1'
$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

# Runs `powershell -NoProfile -File <script> @args` with exactly the given RYZHUK_* seam variables set (all others removed).
function Run([string]$script, [string[]]$a, [hashtable]$envSet = @{}) {
    $names = 'RYZHUK_SELFTEST', 'RYZHUK_VERIFY_STALE_ROOT', 'RYZHUK_VERIFY_LOCK_NAME'
    $saved = @{}
    foreach ($n in $names) { $saved[$n] = [Environment]::GetEnvironmentVariable($n); [Environment]::SetEnvironmentVariable($n, $null) }
    foreach ($k in $envSet.Keys) { if (-not $saved.ContainsKey($k)) { $saved[$k] = [Environment]::GetEnvironmentVariable($k); $names += $k } }
    foreach ($k in $envSet.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$envSet[$k]) }
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $o = @(& powershell -NoProfile -File $script @a 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $p
        foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
    }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}

$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-stale-selftest-{0}" -f [Guid]::NewGuid().ToString('N'))
$fast = @('-Stage', 'fast', '-NoRestore', '-NoLint', '-NoWaitGate')
$old = [DateTime]::UtcNow.AddHours(-3)      # every input
$dllTime = [DateTime]::UtcNow.AddHours(-2)  # every DLL
$newer = [DateTime]::UtcNow.AddHours(-1)    # a touched file

function Put([string]$base, [string]$rel, [string]$text, [DateTime]$when) {
    $path = Join-Path $base $rel
    $dir = Split-Path $path -Parent
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    [IO.File]::WriteAllText($path, $text)
    (Get-Item -LiteralPath $path).LastWriteTimeUtc = $when
}

# A fresh tree: Directory.Build.props, a test project referencing src/Lib (one embedded txt), fake DLLs newer than every input.
function New-Tree([string]$name) {
    $b = Join-Path $tmpRoot $name
    Put $b 'Directory.Build.props' '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>' $old
    Put $b 'tests/Ryzhuk.Assistant.Tests/Ryzhuk.Assistant.Tests.csproj' '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="..\..\src\Lib\Lib.csproj" /><ProjectReference Include="..\..\src\Gone\Gone.csproj" /></ItemGroup></Project>' $old
    Put $b 'tests/Ryzhuk.Assistant.Tests/T1.cs' 'class T1 {}' $old
    Put $b 'tests/Ryzhuk.Assistant.Tests/data.json' '{}' $old
    Put $b 'src/Lib/Lib.csproj' '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><EmbeddedResource Include="Res/*.txt" /></ItemGroup></Project>' $old
    Put $b 'src/Lib/A.cs' 'class A {}' $old
    Put $b 'src/Lib/B.cs' 'class B {}' $old
    Put $b 'src/Lib/Res/r.txt' 'resource' $old
    $out = 'tests/Ryzhuk.Assistant.Tests/bin/Release/net10.0'
    Put $b "$out/Ryzhuk.Assistant.Tests.dll" 'dll' $dllTime
    Put $b "$out/Lib.dll" 'dll' $dllTime
    return $b
}
function Touch([string]$base, [string]$rel, [DateTime]$when) { (Get-Item -LiteralPath (Join-Path $base $rel)).LastWriteTimeUtc = $when }
# Copies verify.ps1 (and gate-ledger.ps1) into <tree>/scripts and returns the copy path (its $root is that tree).
function New-VerifyCopy([string]$base) {
    $src = Split-Path $verify -Parent
    $dst = Join-Path $base 'scripts'
    New-Item -ItemType Directory -Path $dst -Force | Out-Null
    Copy-Item -LiteralPath $verify -Destination (Join-Path $dst 'verify.ps1')
    Copy-Item -LiteralPath (Join-Path $src 'gate-ledger.ps1') -Destination (Join-Path $dst 'gate-ledger.ps1')
    return (Join-Path $dst 'verify.ps1')
}
function Seam([string]$base) { return @{ RYZHUK_SELFTEST = '1'; RYZHUK_VERIFY_STALE_ROOT = $base } }

try {
    New-Item -ItemType Directory -Path $tmpRoot -Force | Out-Null

    # (a) fresh DLLs: OK
    $b = New-Tree 'a'
    $r = Run $verify $fast (Seam $b)
    Check 'a fresh DLLs: exit 0 and STALE CHECK OK' ($r.Code -eq 0 -and $r.Text -match 'STALE CHECK OK \(2 projects, \d+ files, \d+ ms\)' -and -not $r.Text.Contains('STALE BINARIES')) "code=$($r.Code) $($r.Text)"

    # (b) a src/Lib .cs newer than Lib.dll: exact line, n=1
    $b = New-Tree 'b'
    Touch $b 'src/Lib/A.cs' $newer
    $r = Run $verify $fast (Seam $b)
    $line = 'STALE BINARIES: 1 source file(s) newer than the test assembly (newest: src/Lib/A.cs); run -Stage build first'
    Check 'b stale src .cs: exit 6 and the exact STALE BINARIES line' ($r.Code -eq 6 -and $r.Text.Contains($line) -and -not $r.Text.Contains('STALE CHECK OK')) "code=$($r.Code) $($r.Text)"

    # (c) Lib.dll missing
    $b = New-Tree 'c'
    Remove-Item -LiteralPath (Join-Path $b 'tests/Ryzhuk.Assistant.Tests/bin/Release/net10.0/Lib.dll')
    $r = Run $verify $fast (Seam $b)
    Check 'c missing DLL: exit 6 and STALE BINARIES' ($r.Code -eq 6 -and $r.Text -match 'STALE BINARIES: [1-9]\d* source file\(s\) newer than the test assembly \(newest: src/Lib/') "code=$($r.Code) $($r.Text)"

    # (d) case (b) with -AllowStale
    $b = New-Tree 'd'
    Touch $b 'src/Lib/A.cs' $newer
    $r = Run $verify ($fast + '-AllowStale') (Seam $b)
    Check 'd -AllowStale: exit 0 and the SKIPPED line' ($r.Code -eq 0 -and $r.Text.Contains('STALE CHECK SKIPPED (-AllowStale, diagnosis only)') -and -not $r.Text.Contains('STALE BINARIES')) "code=$($r.Code) $($r.Text)"

    # (e) an embedded resource touched
    $b = New-Tree 'e'
    Touch $b 'src/Lib/Res/r.txt' $newer
    $r = Run $verify $fast (Seam $b)
    Check 'e embedded resource newer: exit 6 (newest src/Lib/Res/r.txt)' ($r.Code -eq 6 -and $r.Text.Contains('(newest: src/Lib/Res/r.txt)')) "code=$($r.Code) $($r.Text)"

    # (f) a plain .json in the test project is not an input
    $b = New-Tree 'f'
    Touch $b 'tests/Ryzhuk.Assistant.Tests/data.json' $newer
    $r = Run $verify $fast (Seam $b)
    Check 'f plain .json newer: exit 0 (not an input)' ($r.Code -eq 0 -and $r.Text.Contains('STALE CHECK OK')) "code=$($r.Code) $($r.Text)"

    # (g) a .cs under bin/obj is not an input
    $b = New-Tree 'g'
    Put $b 'tests/Ryzhuk.Assistant.Tests/obj/Debug/Gen.cs' 'class G {}' $newer
    Put $b 'src/Lib/bin/Release/Gen2.cs' 'class G2 {}' $newer
    $r = Run $verify $fast (Seam $b)
    Check 'g .cs under bin/obj newer: exit 0' ($r.Code -eq 0 -and $r.Text.Contains('STALE CHECK OK')) "code=$($r.Code) $($r.Text)"

    # (h) the seam dir must be under the temp dir: fail closed (also a missing dir)
    $r = Run $verify $fast (Seam $repoRoot)
    Check 'h seam dir outside temp: exit 2, no check ran' ($r.Code -eq 2 -and -not $r.Text.Contains('STALE CHECK OK')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify $fast (Seam (Join-Path $tmpRoot 'missing-dir'))
    Check 'h2 seam dir missing: exit 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"

    # (i) stage test (own lock name): exit 6 before any dotnet test
    $b = New-Tree 'i'
    Touch $b 'src/Lib/B.cs' $newer
    $env2 = Seam $b
    $env2['RYZHUK_VERIFY_LOCK_NAME'] = 'stale' + [Guid]::NewGuid().ToString('N').Substring(0, 12)
    $r = Run $verify @('-Stage', 'test', '-NoRestore', '-NoLint', '-SkipRamCheck') $env2
    Check 'i stage test: exit 6 and STALE BINARIES (newest src/Lib/B.cs)' ($r.Code -eq 6 -and $r.Text.Contains('(newest: src/Lib/B.cs)')) "code=$($r.Code) $($r.Text)"

    # (j) no -NoRestore: the guard still runs for stage fast (it never builds and always passes --no-build). Runs a copy of verify.ps1 inside
    # a throwaway stale tree (no seam), so a missing guard can never start the suite on the real repo.
    $b = New-Tree 'j'
    Touch $b 'src/Lib/A.cs' $newer
    $vj = New-VerifyCopy $b
    $r = Run $vj @('-Stage', 'fast', '-NoLint', '-NoWaitGate') @{ LOCALAPPDATA = (Join-Path $tmpRoot 'lad-j') }
    Check 'j stage fast without -NoRestore: exit 6 and STALE BINARIES' ($r.Code -eq 6 -and $r.Text.Contains('(newest: src/Lib/A.cs)')) "code=$($r.Code) $($r.Text)"

    # (k) the seam is ignored without RYZHUK_SELFTEST=1: a copy of verify.ps1 in a stale tree checks its own tree, not the seam dir
    $b = New-Tree 'k'
    Touch $b 'src/Lib/A.cs' $newer
    $vk = New-VerifyCopy $b
    $other = New-Tree 'k-other'   # fresh tree: if the seam were honoured the run would say STALE CHECK OK and exit 0
    $r = Run $vk $fast @{ RYZHUK_VERIFY_STALE_ROOT = $other; LOCALAPPDATA = (Join-Path $tmpRoot 'lad-k') }
    Check 'k seam ignored without RYZHUK_SELFTEST: exit 6 on the copy own tree' ($r.Code -eq 6 -and $r.Text.Contains('STALE BINARIES: 1 source file(s)') -and $r.Text.Contains('(newest: src/Lib/A.cs)') -and -not $r.Text.Contains('STALE CHECK OK')) "code=$($r.Code) $($r.Text)"
}
finally {
    if (Test-Path -LiteralPath $tmpRoot) { Remove-Item -LiteralPath $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "$script:fails FAIL"
exit 1
