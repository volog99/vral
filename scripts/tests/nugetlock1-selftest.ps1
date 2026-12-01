<#
.SYNOPSIS
  Self-test of NUGETLOCK1: locked restore (Directory.Build.props) and nuget.org-only source mapping (nuget.config).
  Works on throwaway minimal projects under %TEMP% that reuse the REAL Directory.Build.props and nuget.config of the repo;
  the real lock files are never edited. Needs nuget.org (restore). Prints PASS/FAIL per case, exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$props = Join-Path $repo 'Directory.Build.props'
$realConfig = Join-Path $repo 'nuget.config'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-nugetlock1-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Restore([string]$dir, [string]$unlocked, [string[]]$extra = @()) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $saved = $env:RYZHUK_RESTORE_UNLOCKED
    $savedPk = $env:NUGET_PACKAGES
    try {
        # own package cache per project: a package cached by an earlier case must not hide a source or lock failure
        $env:NUGET_PACKAGES = Join-Path $dir 'pkgs'
        if ($unlocked) { $env:RYZHUK_RESTORE_UNLOCKED = $unlocked } else { Remove-Item Env:RYZHUK_RESTORE_UNLOCKED -ErrorAction SilentlyContinue }
        $o = @(& dotnet restore (Join-Path $dir 'proj.csproj') @extra --verbosity quiet -nologo 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally {
        if ($null -ne $savedPk) { $env:NUGET_PACKAGES = $savedPk } else { Remove-Item Env:NUGET_PACKAGES -ErrorAction SilentlyContinue }
        if ($null -ne $saved) { $env:RYZHUK_RESTORE_UNLOCKED = $saved } else { Remove-Item Env:RYZHUK_RESTORE_UNLOCKED -ErrorAction SilentlyContinue }
        $ErrorActionPreference = $p
    }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
function New-Proj([string]$dir, [string]$id, [string]$version, [string]$config) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $dir 'Directory.Build.props'), [IO.File]::ReadAllText($props, $utf8), $utf8)
    if ($config) { [IO.File]::WriteAllText((Join-Path $dir 'nuget.config'), $config, $utf8) }
    $csproj = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="{0}" Version="{1}" /></ItemGroup></Project>' -f $id, $version
    [IO.File]::WriteAllText((Join-Path $dir 'proj.csproj'), $csproj, $utf8)
}

try {
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    $config = $null
    if (Test-Path -LiteralPath $realConfig) { $config = [IO.File]::ReadAllText($realConfig, $utf8) }
    Check 'nuget.config exists at the repo root' ($null -ne $config)
    if ($null -eq $config) { $config = '<configuration />' }

    # ---- criterion 1: locked restore ----
    $a = Join-Path $tmp 'lock'
    New-Proj $a 'System.Security.Cryptography.ProtectedData' '10.0.12' $config
    $r = Restore $a '1'
    Check 'unlocked restore generates packages.lock.json' (($r.Code -eq 0) -and (Test-Path -LiteralPath (Join-Path $a 'packages.lock.json'))) $r.Text
    $lockPath = Join-Path $a 'packages.lock.json'
    $r = Restore $a ''
    Check 'locked restore passes with the untouched lock file' ($r.Code -eq 0) $r.Text
    $good = [IO.File]::ReadAllText($lockPath, $utf8)
    # release publish (scripts/package-velopack.ps1) restores with -r win-x64: the lock file must already record that runtime
    Remove-Item -LiteralPath (Join-Path $a 'obj') -Recurse -Force
    $r = Restore $a '' @('-r', 'win-x64')
    Check 'locked restore for -r win-x64 passes (runtime recorded in the lock file)' ($r.Code -eq 0) $r.Text
    # every project has a committed lock file: locked mode silently writes a missing one
    $missing = @(Get-ChildItem -LiteralPath (Join-Path $repo 'src'), (Join-Path $repo 'tests') -Recurse -Filter '*.csproj' -File |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        Where-Object { -not (Test-Path -LiteralPath (Join-Path $_.DirectoryName 'packages.lock.json')) } | ForEach-Object { $_.Name })
    Check 'every csproj under src/ and tests/ has a packages.lock.json' ($missing.Count -eq 0) ($missing -join ', ')
    $objDir = Join-Path $a 'obj'
    # (a) the lock file no longer matches the project (package reference bumped without regenerating the lock): NU1004
    $stale = [regex]::Replace($good, '("requested":\s*)"\[10\.0\.12, \)"', '${1}"[10.0.9, )"', 1)
    Check 'tampering the requested range produced a different lock file' ($stale -ne $good)
    [IO.File]::WriteAllText($lockPath, $stale, $utf8)
    # a fresh checkout has no obj/: an existing project.assets.json would make restore a no-op that never reads the lock file
    Remove-Item -LiteralPath $objDir -Recurse -Force
    $r = Restore $a ''
    Check 'locked restore fails with NU1004 when the lock file is out of date' (($r.Code -ne 0) -and ($r.Text -match 'NU1004')) $r.Text
    Write-Output ('INFO locked restore line: ' + (($r.Text -split "`n" | Where-Object { $_ -match 'NU1004' } | Select-Object -First 1)))
    # (b) a different resolved version than the committed one: content hash validation / dependency mismatch
    $bad = [regex]::Replace($good, '("resolved":\s*)"10\.0\.12"', '${1}"10.0.13"', 1)
    Check 'tampering the resolved version produced a different lock file' ($bad -ne $good)
    [IO.File]::WriteAllText($lockPath, $bad, $utf8)
    Remove-Item -LiteralPath $objDir -Recurse -Force
    $r = Restore $a ''
    Check 'locked restore fails (NU1403/NU1601) on a changed resolved version' (($r.Code -ne 0) -and ($r.Text -match 'NU1403|NU1601')) $r.Text
    # update flow: a lock file that no longer matches the project is rewritten by the unlocked restore
    [IO.File]::WriteAllText($lockPath, $stale, $utf8)
    Remove-Item -LiteralPath $objDir -Recurse -Force
    $r = Restore $a '1'
    Check 'RYZHUK_RESTORE_UNLOCKED=1 regenerates the lock file' ($r.Code -eq 0) $r.Text
    Check 'regenerated lock file equals the original' (([IO.File]::ReadAllText($lockPath, $utf8)) -eq $good)

    # ---- criterion 2: source mapping ----
    $feed = Join-Path $tmp 'localfeed'
    New-Item -ItemType Directory -Path $feed -Force | Out-Null
    $nuspec = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Newtonsoft.Json</id><version>99.0.0</version><authors>t</authors><description>fake</description></metadata></package>'
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $nupkg = Join-Path $feed 'Newtonsoft.Json.99.0.0.nupkg'
    $zip = [IO.Compression.ZipFile]::Open($nupkg, 'Create')
    try {
        foreach ($e in @(@('Newtonsoft.Json.nuspec', $nuspec), @('lib/net10.0/_._', ''))) {
            $entry = $zip.CreateEntry($e[0])
            $w = New-Object IO.StreamWriter($entry.Open(), $utf8)
            $w.Write($e[1]); $w.Dispose()
        }
    }
    finally { $zip.Dispose() }
    $localKey = '<add key="local" value="' + $feed + '" />'
    # control: the same local feed WITHOUT source mapping restores the fake package (proves the fake feed works)
    $open = '<configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" />' + $localKey + '</packageSources></configuration>'
    $c = Join-Path $tmp 'control'
    New-Proj $c 'Newtonsoft.Json' '99.0.0' $open
    $r = Restore $c '1'
    Check 'control: unmapped extra local feed serves the fake package' ($r.Code -eq 0) $r.Text
    # real config + extra local feed: the mapping '*' -> nuget.org must keep the local feed out
    $withLocal = $config -replace '(</packageSources>)', ($localKey + '$1')
    Check 'test config really contains the local feed' ($withLocal -ne $config)
    $m = Join-Path $tmp 'mapped'
    New-Proj $m 'Newtonsoft.Json' '99.0.0' $withLocal
    $r = Restore $m '1'
    Check 'mapped restore does not take the nuget.org name from the local feed (NU1100/NU1101)' (($r.Code -ne 0) -and ($r.Text -match 'NU110[01]|NU1102')) $r.Text
    Write-Output ('INFO mapped restore line: ' + (($r.Text -split "`n" | Where-Object { $_ -match 'NU11' } | Select-Object -First 1)))
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails -gt 0) { Write-Output "FAILED $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
