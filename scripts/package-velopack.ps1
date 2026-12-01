<#
.SYNOPSIS
  TASK-033: builds the per-user Velopack package of the tray app from the local tree and records ITS hash in the owner's hash list.
.DESCRIPTION
  Owner tool, run by hand (no CI, no GitHub minutes). Stamps -Version into the publish (assembly/file/product version),
  publishes src/Ryzhuk.Assistant.Tray self-contained for win-x64, then runs `vpk pack` (Velopack CLI, `dotnet tool install -g vpk`)
  into a PRIVATE temp directory. The package is hashed THERE, and only then copied to -FeedDir (the local folder the update source
  reads). The hash is therefore never taken from the feed: the feed is untrusted, a planted package in it can never be blessed.
  No signing (owner decision 15/10): integrity is the hash list.
  The hash list (-HashListPath) is the owner's allow-list and MUST live OUTSIDE -FeedDir. The host must load it with
  UpdateHashList.Load, never from the feed, and refuses on a missing/unreadable/malformed list.
  Only the package for -Version is added; an existing entry for another name is kept; an existing entry whose hash would change,
  a malformed list, a duplicate name or a list over 64 KiB is refused (exit 1). The list is written atomically.
  -PackageDir (replaces the former -HashOnly): skip publish/pack and take RyzhukAssistant-<Version>-full.nupkg from that
  directory (must not be inside -FeedDir, not a link); the file is first copied to a private temp dir and hashed there (tested on Linux).
  UNTESTED on Windows: the publish + vpk pack path has not been run in the cloud session.
  Exit codes: 0 ok, 1 refused, 2 usage.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$FeedDir,
    [Parameter(Mandatory)][string]$HashListPath,
    [string]$PackageDir = ''
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})$') { Write-Output 'Version must be MAJOR.MINOR.PATCH.'; exit 2 }
$repo = Split-Path -Parent $PSScriptRoot
$sep = [IO.Path]::DirectorySeparatorChar
$cmp = [StringComparison]::OrdinalIgnoreCase
$feedFull = [IO.Path]::GetFullPath($FeedDir).TrimEnd($sep) + $sep
$listFull = [IO.Path]::GetFullPath($HashListPath)
if ($listFull.StartsWith($feedFull, $cmp)) { Write-Output 'REFUSED: hash list must be outside the feed folder.'; exit 1 }
if ($PackageDir -ne '') {
    $pkgDirFull = [IO.Path]::GetFullPath($PackageDir).TrimEnd($sep) + $sep
    if ($pkgDirFull.StartsWith($feedFull, $cmp)) { Write-Output 'REFUSED: -PackageDir must be outside the feed folder.'; exit 1 }
}

$name = "RyzhukAssistant-$Version-full.nupkg"
$work = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-pack-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work | Out-Null
try {
    $out = Join-Path $work 'out'
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    if ($PackageDir -eq '') {
        $publish = Join-Path $work 'publish'
        & dotnet publish (Join-Path $repo 'src/Ryzhuk.Assistant.Tray/Ryzhuk.Assistant.Tray.csproj') -c Release -r win-x64 --self-contained -o $publish "-p:Version=$Version" -v q -nologo
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
        & vpk pack --packId RyzhukAssistant --packVersion $Version --packDir $publish --mainExe Ryzhuk.Assistant.Tray.exe --outputDir $out
        if ($LASTEXITCODE -ne 0) { throw 'vpk pack failed.' }
    }
    else {
        $src = Join-Path $PackageDir $name
        $item = Get-Item -LiteralPath $src -Force -ErrorAction SilentlyContinue
        if ($null -eq $item -or $item.PSIsContainer -or $item.LinkType) { Write-Output "REFUSED: $name not found (or a link) in -PackageDir."; exit 1 }
        Copy-Item -LiteralPath $src -Destination (Join-Path $out $name)
    }

    $pkg = Join-Path $out $name
    if (-not (Test-Path -LiteralPath $pkg -PathType Leaf)) { Write-Output "REFUSED: $name was not produced."; exit 1 }
    $hash = (Get-FileHash -LiteralPath $pkg -Algorithm SHA256).Hash.ToLowerInvariant()

    $entries = [ordered]@{}
    if (Test-Path -LiteralPath $listFull) {
        $li = Get-Item -LiteralPath $listFull -Force
        if ($li.PSIsContainer -or $li.LinkType -or $li.Length -gt 65536) { Write-Output 'REFUSED: existing hash list is a link, a folder or too large.'; exit 1 }
        foreach ($line in (Get-Content -LiteralPath $listFull -Encoding UTF8)) {
            if ($line -match '^([0-9a-fA-F]{64})  ([A-Za-z0-9][A-Za-z0-9._-]{0,127})$') {
                if ($entries.Contains($Matches[2])) { Write-Output 'REFUSED: existing hash list has a duplicate name.'; exit 1 }
                $entries[$Matches[2]] = $Matches[1].ToLowerInvariant()
            }
            elseif ($line.Trim() -ne '' -and -not $line.StartsWith('#')) { Write-Output 'REFUSED: existing hash list is malformed.'; exit 1 }
        }
    }
    if ($entries.Contains($name) -and $entries[$name] -ne $hash) { Write-Output "REFUSED: $name already has a different hash in the list."; exit 1 }
    $entries[$name] = $hash

    # The bytes that were hashed (private copy) are the bytes that go to the feed.
    New-Item -ItemType Directory -Force -Path $FeedDir | Out-Null
    # Copy to a temp name, then rename over the target: a link planted at the final name is replaced, never followed.
    $feedTmp = Join-Path $FeedDir ('.' + [guid]::NewGuid().ToString('N') + '.tmp')
    Copy-Item -LiteralPath $pkg -Destination $feedTmp
    Move-Item -LiteralPath $feedTmp -Destination (Join-Path $FeedDir $name) -Force

    $listDir = Split-Path -Parent $listFull
    New-Item -ItemType Directory -Force -Path $listDir | Out-Null
    $lines = $entries.Keys | Sort-Object | ForEach-Object { '{0}  {1}' -f $entries[$_], $_ }
    $tmpList = Join-Path $listDir ('.' + [guid]::NewGuid().ToString('N') + '.tmp')
    [IO.File]::WriteAllText($tmpList, ((@($lines) -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
    Move-Item -LiteralPath $tmpList -Destination $listFull -Force
    Write-Output ("Hash list updated: {0} entr(y/ies)" -f $entries.Count)
}
finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
