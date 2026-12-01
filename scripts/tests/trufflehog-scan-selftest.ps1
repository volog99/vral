# Self-test for scripts/trufflehog-scan.sh (PowerShell 5.1 and pwsh). Needs bash, git, network only for the first install.
# The fake secret is built at run time by concatenation: no secret-shaped literal exists in the repo.
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script = Join-Path $repoRoot 'scripts/trufflehog-scan.sh'
$work = Join-Path ([IO.Path]::GetTempPath()) ('thsel-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$fails = 0
function Check($name, $ok, $detail) {
  if ($ok) { Write-Host "PASS $name" } else { Write-Host "FAIL $name $detail"; $script:fails++ }
}
function RunSh($cmdline) {
  $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
  $out = & bash -c $cmdline 2>&1 | Out-String
  $code = $LASTEXITCODE
  $ErrorActionPreference = $prev
  return @{ Code = $code; Out = $out }
}
function GitC($dir, $gitArgs) {
  $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
  & git -C $dir @gitArgs 2>&1 | Out-Null
  $code = $LASTEXITCODE
  $ErrorActionPreference = $prev
  if ($code -ne 0) { throw "git $gitArgs failed" }
}
try {
  # 1. wrong sha256: exit 2 and no binary or archive left behind
  $fake = Join-Path $work 'fake.tar.gz'
  [IO.File]::WriteAllText($fake, 'not an archive')
  $inst = Join-Path $work 'inst'
  $badSha = ('0' * 64)
  $r = RunSh "TRUFFLEHOG_ASSET_URL=file://$fake TRUFFLEHOG_TEST_SHA256=$badSha TRUFFLEHOG_INSTALL_DIR=$inst bash $script install"
  $left = @()
  if (Test-Path $inst) { $left = @(Get-ChildItem $inst -Force) }
  Check 'bad-sha exit 2' ($r.Code -eq 2 -and $r.Out -match 'CHECKSUM MISMATCH') "code=$($r.Code) $($r.Out)"
  Check 'bad-sha leaves nothing' ($left.Count -eq 0) "left=$($left.Count)"

  # 2. the command line always carries --no-verification
  $r = RunSh "TRUFFLEHOG_PRINT_CMD=1 bash $script scan HEAD"
  Check 'cmdline has --no-verification' ($r.Code -eq 3 -and $r.Out -match '--no-verification' -and $r.Out -match '--no-ignore-tag' -and $r.Out -match '--since-commit') $r.Out

  # 2b. scan runs only the pinned $TARGET/trufflehog: never another one found in PATH, never a wrong version
  function FakeBin($dir, $name, $body) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $p = Join-Path $dir $name
    [IO.File]::WriteAllText($p, "#!/bin/sh`n$body`n")
    RunSh "chmod +x '$p'" | Out-Null
  }
  $fakeHome = Join-Path $work 'home'
  $marker = Join-Path $work 'path-ran'
  FakeBin (Join-Path $work 'pathbin') 'trufflehog' "echo ran > '$marker'; echo 'trufflehog 3.99.7'"
  $emptyInst = Join-Path $work 'empty-inst'
  New-Item -ItemType Directory -Path $emptyInst | Out-Null
  $r = RunSh "cd '$repoRoot' && HOME='$fakeHome' TRUFFLEHOG_INSTALL_DIR='$emptyInst' PATH='$work/pathbin':`$PATH bash '$script' scan HEAD"
  Check 'PATH trufflehog not used' ($r.Code -eq 2 -and $r.Out -match 'TRUFFLEHOG NOT INSTALLED' -and -not (Test-Path $marker)) "code=$($r.Code) $($r.Out)"
  $verInst = Join-Path $work 'ver-inst'
  $marker2 = Join-Path $work 'ver-ran'
  FakeBin $verInst 'trufflehog' "if [ `"`$1`" = --version ]; then echo 'trufflehog 3.0.0'; exit 0; fi; echo ran > '$marker2'"
  $r = RunSh "cd '$repoRoot' && HOME='$fakeHome' TRUFFLEHOG_INSTALL_DIR='$verInst' bash '$script' scan HEAD"
  Check 'wrong version not scanned' ($r.Code -eq 2 -and $r.Out -match 'VERSION MISMATCH' -and -not (Test-Path $marker2)) "code=$($r.Code) $($r.Out)"

  # 2c. test seams without TRUFFLEHOG_INSTALL_DIR: exit 2 before any download, nothing written in $HOME/.local/bin
  $goodSha = (Get-FileHash -Algorithm SHA256 -LiteralPath $fake).Hash.ToLowerInvariant()
  $r = RunSh "HOME='$fakeHome' TRUFFLEHOG_ASSET_URL=file://$fake TRUFFLEHOG_TEST_SHA256=$goodSha bash '$script' install"
  Check 'asset url seam refused' ($r.Code -eq 2 -and $r.Out -match 'TEST OVERRIDE' -and -not (Test-Path (Join-Path $fakeHome '.local'))) "code=$($r.Code) $($r.Out)"
  $aliasHome = Join-Path $work 'home2'
  $r = RunSh "HOME='$aliasHome' TRUFFLEHOG_INSTALL_DIR='$aliasHome/.local/bin/' TRUFFLEHOG_ASSET_URL=file://$fake TRUFFLEHOG_TEST_SHA256=$goodSha bash '$script' install"
  Check 'seam into real target refused' ($r.Code -eq 2 -and $r.Out -match 'TEST OVERRIDE' -and -not (Test-Path (Join-Path $aliasHome '.local'))) "code=$($r.Code) $($r.Out)"
  $curlMarker = Join-Path $work 'curl-ran'
  FakeBin (Join-Path $work 'curlbin') 'curl' "echo ran > '$curlMarker'; exit 1"
  $r = RunSh "HOME='$fakeHome' TRUFFLEHOG_TEST_SHA256=$goodSha PATH='$work/curlbin':`$PATH bash '$script' install"
  Check 'sha seam refused' ($r.Code -eq 2 -and $r.Out -match 'TEST OVERRIDE' -and -not (Test-Path $curlMarker) -and -not (Test-Path (Join-Path $fakeHome '.local'))) "code=$($r.Code) $($r.Out)"

  # 3. real scans (install the pinned binary first)
  $r = RunSh "bash $script install"
  Check 'install ok' ($r.Code -eq 0) $r.Out
  $repo = Join-Path $work 'repo'
  New-Item -ItemType Directory -Path $repo | Out-Null
  GitC $repo @('init', '-q')
  GitC $repo @('config', 'user.email', 't@example.invalid')
  GitC $repo @('config', 'user.name', 't')
  Set-Content -Path (Join-Path $repo 'a.txt') -Value 'hello'
  GitC $repo @('add', '-A'); GitC $repo @('commit', '-q', '-m', 'base')
  Set-Content -Path (Join-Path $repo 'b.txt') -Value 'clean change'
  GitC $repo @('add', '-A'); GitC $repo @('commit', '-q', '-m', 'clean')
  $r = RunSh "cd '$repo' && bash '$script' scan HEAD~1"
  Check 'clean history exit 0' ($r.Code -eq 0) "code=$($r.Code) $($r.Out)"

  $rnd = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 36 | ForEach-Object { [char]$_ })
  $secret = 'gh' + 'p_' + $rnd
  Set-Content -Path (Join-Path $repo 'c.txt') -Value ('token = ' + $secret)
  GitC $repo @('add', '-A'); GitC $repo @('commit', '-q', '-m', 'leak')
  $r = RunSh "cd '$repo' && bash '$script' scan HEAD~1"
  Check 'fake secret exit 1' ($r.Code -eq 1) "code=$($r.Code) $($r.Out)"
  Check 'secret value not printed' (-not $r.Out.Contains($secret) -and -not $r.Out.Contains($rnd.Substring(0, 12))) 'secret leaked in output'

  Set-Content -Path (Join-Path $repo 'd.txt') -Value ('token = ' + $secret + ' # trufflehog:ignore')
  GitC $repo @('add', '-A'); GitC $repo @('commit', '-q', '-m', 'ignore tag')
  $r = RunSh "cd '$repo' && bash '$script' scan HEAD~1"
  Check 'ignore tag still exit 1' ($r.Code -eq 1) "code=$($r.Code) $($r.Out)"

  GitC $repo @('checkout', '-q', '-b', 'side', 'HEAD~2')
  Set-Content -Path (Join-Path $repo 'e.txt') -Value 'side'
  GitC $repo @('add', '-A'); GitC $repo @('commit', '-q', '-m', 'side')
  GitC $repo @('checkout', '-q', '-')
  GitC $repo @('merge', '-q', '--no-ff', '-m', 'merge', 'side')
  $r = RunSh "cd '$repo' && bash '$script' scan HEAD~3"
  Check 'merge in range exit 2' ($r.Code -eq 2 -and $r.Out -match 'REFUSED') "code=$($r.Code) $($r.Out)"

  $r = RunSh "cd '$repo' && bash '$script' scan no-such-ref"
  Check 'missing base exit 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Out)"
}
finally { Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
if ($fails -gt 0) { Write-Host "TRUFFLEHOG SELFTEST FAIL ($fails)"; exit 1 }
Write-Host 'TRUFFLEHOG SELFTEST OK'
