# Self-test for scripts/git-harden.ps1 (GITHARD1). Everything runs in a throwaway temp dir;
# git config is isolated through env vars set only inside this process and restored in finally.
$ErrorActionPreference = 'Stop'
$script:fail = 0
$harden = Join-Path (Split-Path -Parent $PSScriptRoot) 'git-harden.ps1'
$psCmd = Get-Command powershell -ErrorAction SilentlyContinue
if (-not $psCmd) { $psCmd = Get-Command pwsh }
$psExe = $psCmd.Source

function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Host "PASS $name" } else { Write-Host "FAIL $name :: $detail"; $script:fail++ }
}

function GitC([string]$dir, [string[]]$gitArgs) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $out = & git -C $dir @gitArgs 2>&1 } finally { $ErrorActionPreference = $prev }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Out = (($out | ForEach-Object { "$_" }) -join "`n") }
}

function RunHarden([string]$repo, [string[]]$extra) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $out = & $psExe -NoProfile -File $harden -RepoPath $repo @extra 2>&1 } finally { $ErrorActionPreference = $prev }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Out = (($out | ForEach-Object { "$_" }) -join "`n") }
}

function FileId([string]$path) {
    return [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('githard1-' + [Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $tmp)
$names = 'GIT_CONFIG_GLOBAL', 'GIT_CONFIG_NOSYSTEM', 'HOME', 'USERPROFILE', 'XDG_CONFIG_HOME',
    'GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE', 'GIT_AUTHOR_NAME', 'GIT_AUTHOR_EMAIL', 'GIT_COMMITTER_NAME', 'GIT_COMMITTER_EMAIL'
$saved = @{}
foreach ($n in $names) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
try {
    $home1 = Join-Path $tmp 'home'
    [void](New-Item -ItemType Directory -Path $home1)
    $glob = Join-Path $tmp 'global.cfg'
    [IO.File]::WriteAllBytes($glob, [byte[]]@())
    $env:GIT_CONFIG_GLOBAL = $glob
    $env:GIT_CONFIG_NOSYSTEM = '1'
    foreach ($n in 'GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE') { Remove-Item -LiteralPath "Env:$n" -ErrorAction SilentlyContinue }
    $env:HOME = $home1
    $env:USERPROFILE = $home1
    $env:XDG_CONFIG_HOME = Join-Path $home1 'xdg'
    $env:GIT_AUTHOR_NAME = 't'; $env:GIT_AUTHOR_EMAIL = 't@example.invalid'
    $env:GIT_COMMITTER_NAME = 't'; $env:GIT_COMMITTER_EMAIL = 't@example.invalid'

    # Criterion 1: missing keys reported and fixed locally only
    $repo = Join-Path $tmp 'repo'
    [void](New-Item -ItemType Directory -Path $repo)
    [void](GitC $repo @('init', '-q'))
    $before = FileId $glob
    $r = RunHarden $repo @('-Check')
    $missing = @($r.Out -split "`n" | Where-Object { $_ -match '^MISSING ' }).Count
    Check 'c1 check exits 1 with three MISSING' (($r.Code -eq 1) -and ($missing -eq 3)) "code=$($r.Code) missing=$missing out=$($r.Out)"
    $r = RunHarden $repo @('-Apply')
    $v = GitC $repo @('config', '--local', '--get', 'transfer.fsckObjects')
    Check 'c1 apply exits 0 and sets transfer.fsckObjects locally' (($r.Code -eq 0) -and ($v.Out.Trim() -eq 'true')) "code=$($r.Code) val=$($v.Out) out=$($r.Out)"
    Check 'c1 global config unchanged' ((FileId $glob) -eq $before) 'global file changed'
    $r = RunHarden $repo @('-Check')
    $okn = @($r.Out -split "`n" | Where-Object { $_ -match '^OK (transfer|fetch|receive)\.fsckObjects' }).Count
    Check 'c1 recheck has three OK keys' ($okn -eq 3) $r.Out

    # Criterion 2: fsck actually rejects a malformed object on fetch
    $src = Join-Path $tmp 'src'
    [void](New-Item -ItemType Directory -Path $src)
    [void](GitC $src @('init', '-q'))
    $blobFile = Join-Path $tmp 'blob.txt'
    [IO.File]::WriteAllBytes($blobFile, [Text.Encoding]::ASCII.GetBytes('x'))
    $blob = (GitC $src @('hash-object', '-w', $blobFile)).Out.Trim()
    $raw = New-Object 'System.Collections.Generic.List[byte]'
    $blobBytes = New-Object byte[] 20
    for ($i = 0; $i -lt 20; $i++) { $blobBytes[$i] = [Convert]::ToByte($blob.Substring(2 * $i, 2), 16) }
    foreach ($i in 1..2) {
        $raw.AddRange([Text.Encoding]::ASCII.GetBytes('100644 dup'))
        $raw.Add(0)
        $raw.AddRange($blobBytes)
    }
    $treeFile = Join-Path $tmp 'tree.bin'
    [IO.File]::WriteAllBytes($treeFile, $raw.ToArray())
    $tree = (GitC $src @('hash-object', '-t', 'tree', '--literally', '-w', $treeFile)).Out.Trim()
    $commit = (GitC $src @('commit-tree', $tree, '-m', 'bad')).Out.Trim()
    [void](GitC $src @('update-ref', 'refs/heads/main', $commit))
    $url = 'file://' + $src.Replace('\', '/')
    $plain = Join-Path $tmp 'plain'
    [void](New-Item -ItemType Directory -Path $plain)
    [void](GitC $plain @('init', '-q'))
    $f0 = GitC $plain @('fetch', $url, 'refs/heads/main:refs/heads/got')
    Check 'c2 fetch without keys succeeds' ($f0.Code -eq 0) $f0.Out
    $f1 = GitC $repo @('fetch', $url, 'refs/heads/main:refs/heads/got')
    Check 'c2 fetch with keys fails' ($f1.Code -ne 0) $f1.Out
    Write-Host ('INFO fetch error: ' + (($f1.Out -split "`n" | Where-Object { $_ -match 'error|fatal' } | Select-Object -First 1)))

    # Criterion 3: credential helper classification
    $repo2 = Join-Path $tmp 'repo2'
    [void](New-Item -ItemType Directory -Path $repo2)
    [void](GitC $repo2 @('init', '-q'))
    $r = RunHarden $repo2 @('-Check')
    Check 'c3 no helper prints WARN NO GCM' ($r.Out -match 'WARN NO GCM') $r.Out
    [void](GitC $repo2 @('config', '--file', $glob, 'credential.helper', 'manager'))
    $r = RunHarden $repo2 @('-Check')
    Check 'c3 manager prints OK GCM' ($r.Out -match '(?m)^OK GCM') $r.Out
    [void](GitC $repo2 @('config', '--file', $glob, '--replace-all', 'credential.helper', 'store'))
    $r = RunHarden $repo2 @('-Check')
    Check 'c3 store prints FAIL PLAINTEXT HELPER and exits 1' (($r.Out -match 'FAIL PLAINTEXT HELPER') -and ($r.Code -eq 1)) "code=$($r.Code) $($r.Out)"
    Check 'c3 helper value not echoed' (($r.Out -notmatch 'credential\.helper') -and ($r.Out -notmatch [regex]::Escape($home1))) $r.Out

    [void](GitC $repo2 @('config', '--file', $glob, '--replace-all', 'credential.helper', '!git credential-store --file x'))
    $r = RunHarden $repo2 @('-Check')
    Check 'c3 credential-store spelling prints FAIL PLAINTEXT HELPER' (($r.Out -match 'FAIL PLAINTEXT HELPER') -and ($r.Code -eq 1)) "code=$($r.Code) $($r.Out)"
    [void](GitC $repo2 @('config', '--file', $glob, '--replace-all', 'credential.helper', 'store'))

    [void](GitC $repo2 @('config', '--file', $glob, '--replace-all', 'credential.helper', 'manager'))
    [void](GitC $repo2 @('config', '--file', $glob, 'credential.https://example.invalid.helper', 'store --file /nowhere'))
    $r = RunHarden $repo2 @('-Check')
    Check 'c3 url-scoped store prints FAIL PLAINTEXT HELPER' (($r.Out -match 'FAIL PLAINTEXT HELPER') -and ($r.Code -eq 1)) "code=$($r.Code) $($r.Out)"
    [void](GitC $repo2 @('config', '--file', $glob, '--unset', 'credential.https://example.invalid.helper'))
    [void](GitC $repo2 @('config', '--file', $glob, '--replace-all', 'credential.helper', 'store'))

    # Criterion 4: -Apply never touches global or credential settings
    $gBefore = FileId $glob
    $r = RunHarden $repo2 @('-Apply')
    Check 'c4 apply with store helper: global byte-identical' ((FileId $glob) -eq $gBefore) 'global changed'
    Check 'c4 apply with store helper still exits 1' ($r.Code -eq 1) "code=$($r.Code) $($r.Out)"
    $lh = GitC $repo2 @('config', '--local', '--get-all', 'credential.helper')
    Check 'c4 no local credential.helper written' ($lh.Out.Trim() -eq '') $lh.Out

    # Plaintext file: existence only, token never printed
    $fake = 'ghp_SELFTESTFAKE000000000000000000000000'
    [IO.File]::WriteAllText((Join-Path $home1 '.git-credentials'), "https://u:$fake@example.invalid`n", (New-Object Text.UTF8Encoding($false)))
    [void](GitC $repo2 @('config', '--file', $glob, '--replace-all', 'credential.helper', 'manager'))
    $r = RunHarden $repo2 @('-Check')
    Check 'c3 plaintext file prints WARN PLAINTEXT FILE' ($r.Out -match 'WARN PLAINTEXT FILE') $r.Out
    Check 'c3 token not in output' ($r.Out -notmatch 'ghp_') $r.Out
    Check 'c3 warn only exits 0 when keys set' ($r.Code -eq 0) "code=$($r.Code)"
}
finally {
    foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fail -eq 0) { Write-Host 'ALL PASS'; exit 0 }
Write-Host "FAILED $($script:fail)"; exit 1
