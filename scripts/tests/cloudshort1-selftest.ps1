# CLOUDSHORT1 self-test (throwaway dirs and a throwaway bare remote only; never origin, never GitHub):
# short launch prompt, brief published on brief/<Id>, TRIGGER-BODY, gitleaks fail-closed, -Cleanup.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("cloudshort1-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$script:fail = 0
$enc = New-Object Text.UTF8Encoding($false)
function Check([string]$n, [bool]$ok) { if ($ok) { Write-Output "PASS $n" } else { Write-Output "FAIL $n"; $script:fail++ } }
function Run([string[]]$a) {
    $ErrorActionPreference = 'Continue'
    $o = (& powershell -NoProfile -File @a 2>&1 | Out-String)
    [pscustomobject]@{ Out = $o; Code = $LASTEXITCODE }
}
function Put([string]$root, [string]$rel, [string]$text) {
    $p = Join-Path $root $rel
    New-Item -ItemType Directory -Path (Split-Path -Parent $p) -Force | Out-Null
    [IO.File]::WriteAllText($p, $text, $enc)
}
function Gt([string]$d, [string[]]$a) { $ErrorActionPreference = 'Continue'; $o = (& git -C $d @a 2>&1 | Out-String); $o.Trim() }
function Sha([byte[]]$b) { $s = [Security.Cryptography.SHA256]::Create(); ([BitConverter]::ToString($s.ComputeHash($b)) -replace '-', '').ToLowerInvariant() }
function Runs { try { Get-Content -LiteralPath (Join-Path $sess 'cloud-runs.json') -Raw -ErrorAction Stop | ConvertFrom-Json } catch { [pscustomobject]@{} } }
function LineOf([string]$out, [string]$prefix) { $out -split "`r?`n" | Where-Object { $_.StartsWith($prefix) } | Select-Object -First 1 }
function Bare([string[]]$a) { $ErrorActionPreference = 'Continue'; $o = (& git --git-dir $origin @a 2>$null | Out-String); $o.Trim() }
function RemoteRef([string]$name) { Bare @('rev-parse', '--verify', '--quiet', "refs/heads/$name") }
function RemoteBlobBytes([string]$spec) {
    $f = Join-Path $tmp ([guid]::NewGuid().ToString('N') + '.bin')
    $p = Start-Process -FilePath 'git' -ArgumentList @('--git-dir', ('"' + $origin + '"'), 'cat-file', 'blob', $spec) -NoNewWindow -Wait -PassThru -RedirectStandardOutput $f
    if ($p.ExitCode -ne 0) { return $null }
    [IO.File]::ReadAllBytes($f)
}

try {
    # ---- C5: the template keeps today's HARD RULES line byte for byte and stops on a bad brief
    $tplText = [IO.File]::ReadAllText((Join-Path $repo 'docs/process/cloud-prompt.md'), $enc).Replace("`r`n", "`n")
    $hard = @($tplText -split "`n" | Where-Object { $_.StartsWith('HARD RULES') })
    Check 'C5 template HARD RULES line unchanged (sha256 of the pre-CLOUDSHORT1 line)' ($hard.Count -eq 1 -and (Sha $enc.GetBytes($hard[0])) -eq '7e7688f7e5b7681180d667f28d907e74ad3d67b90df821451b41d490b338f469')
    Check 'C5 template fetches the brief from brief/<id> and verifies its blob id' ($tplText.Contains('git fetch origin brief/<id>') -and $tplText.Contains('git rev-parse FETCH_HEAD:BRIEF.md') -and $tplText.Contains('git show FETCH_HEAD:BRIEF.md'))
    # L1: only allow-listed commands (git show, git rev-parse), no file write, no sha256sum
    Check 'L1 template reads the brief with git show, no file write (HARD RULE 1), no sha256sum' (-not $tplText.Contains('/tmp/brief') -and -not $tplText.Contains('sha256sum'))
    # L2 / L-b: each push line must be exactly the expected text (any added flag in any quoting is red)
    $pushLines = @(Get-Content -LiteralPath (Join-Path $repo 'scripts/cloud-launch.ps1') | Where-Object { $_ -match "GitOut @\('push'" })
    $wantPlain = '    $pu = GitOut @(''push'', ''--quiet'', ''origin'', "$($ct.Out):$briefRef")'
    $wantLease = '    $d = GitOut @(''push'', ''--quiet'', "--force-with-lease=$briefRef`:$want", ''origin'', ":$briefRef")'
    Check 'L2 exactly two push lines in cloud-launch.ps1' ($pushLines.Count -eq 2)
    Check 'L2 brief push line is exactly the plain push text' (@($pushLines | Where-Object { $_ -ceq $wantPlain }).Count -eq 1)
    Check 'L2 delete push line is exactly the lease-checked delete text' (@($pushLines | Where-Object { $_ -ceq $wantLease }).Count -eq 1)
    Check 'C5 template stops with BLOCKED on blob id mismatch or missing brief/<id>' ($tplText -match 'brief/<id> is missing or the blob id differs[^\n]*cloud-notify\.sh BLOCKED <id>[^\n]*stop')

    # ---- throwaway repo pushed to a throwaway bare remote
    $origin = Join-Path $tmp 'origin.git'; $rp = Join-Path $tmp 'repo'
    git init -q --bare $origin 2>$null
    git init -q -b main $rp 2>$null
    Gt $rp @('config', 'user.email', 't@t') | Out-Null; Gt $rp @('config', 'user.name', 't') | Out-Null; Gt $rp @('config', 'core.autocrlf', 'true') | Out-Null
    Gt $rp @('remote', 'add', 'origin', $origin) | Out-Null
    foreach ($f in 'CLAUDE.md', 'AGENTS.md', '.claude/settings.json', '.claude/agents/revisore-codice.md', '.claude/agents/revisore-sicurezza.md',
        'docs/process/RECURRING-FINDINGS.md', 'docs/process/SECURITY-PATHS.txt', 'docs/operations/CLOUD-RUNBOOK.md', 'scripts/cloud-notify.sh', 'scripts/cloud-gitleaks.sh', 'scripts/ref.ps1', 'scripts/verify.ps1', 'src/Foo.cs') {
        Put $rp $f "content of $f`n"
    }
    Copy-Item (Join-Path $repo 'docs/operations/CLOUD-RUNBOOK.md') (Join-Path $rp 'docs/operations/CLOUD-RUNBOOK.md') -Force
    foreach ($s in 'lint-brief.ps1', 'context-pack.ps1', 'cloud-launch.ps1', 'cloud-parity-check.ps1') { Copy-Item (Join-Path $repo "scripts/$s") (Join-Path $rp "scripts/$s") -Force }
    Copy-Item (Join-Path $repo 'docs/process/cloud-prompt.md') (Join-Path $rp 'docs/process/cloud-prompt.md') -Force
    Gt $rp @('add', '-A') | Out-Null; Gt $rp @('commit', '-qm', 'base') | Out-Null; Gt $rp @('push', '-q', 'origin', 'main') | Out-Null
    $par = Join-Path $rp 'scripts/cloud-parity-check.ps1'
    Run @($par, '-Root', $rp, '-Ref', 'origin/main', '-UpdateHashes') | Out-Null
    Gt $rp @('add', '-A') | Out-Null; Gt $rp @('commit', '-qm', 'hashes') | Out-Null; Gt $rp @('push', '-q', 'origin', 'main') | Out-Null
    $baseSha = Gt $rp @('rev-parse', 'HEAD')
    $launch = Join-Path $rp 'scripts/cloud-launch.ps1'

    $sess = Join-Path $tmp 'sess'; New-Item -ItemType Directory -Path $sess | Out-Null
    Put $sess 'stato.py' "import sys,os`nd=os.path.dirname(os.path.abspath(__file__))`nif sys.argv[1:2]==['get']:`n    print('{""stato"": ""in_coda""}'); sys.exit(0)`n(sys.argv[1:2]!=['cloud-status']) and open(os.path.join(d,'calls.log'),'a').write('stato '+' '.join(sys.argv[1:])+'\n')`nprint('cloud slot: 0/10' if sys.argv[1:2]==['cloud-status'] else 'OK cloud-start'); sys.exit(0)`n"
    # fake limiti.py: limiti.mode = potenza (default) | normale; the tier picks the model
    Put $sess 'limiti.py' "import sys,os`nd=os.path.dirname(os.path.abspath(__file__))`nf=os.path.join(d,'limiti.mode')`nm=open(f).read().strip() if os.path.exists(f) else 'potenza'`nif sys.argv[1]=='log-launch':`n    sys.exit(0)`nprint('check ok'); print('TIER='+m); sys.exit(0)`n"
    $glOk = Join-Path $tmp 'gl-ok.cmd'; [IO.File]::WriteAllText($glOk, "@exit /b 0`r`n", $enc)
    $glLeak = Join-Path $tmp 'gl-leak.cmd'; [IO.File]::WriteAllText($glLeak, "@echo leaks found: 1`r`n@exit /b 1`r`n", $enc)
    $hd = Join-Path $tmp 'handoffs'
    # CRLF and non-ASCII on purpose: the published BRIEF.md must be byte-identical to the file
    $brief = @(
        'Task T1: demo brief for the short-prompt self-test.',
        'Worktree: C:\w\t1',
        'Gate: see Verifica',
        ('Obiettivo: demo goal, perch' + [char]0xE9 + ' serve al self-test.'),
        'File: scripts/x.ps1 | src/Foo.cs',
        'Criteri:',
        '1. Given input then output, proved by test case a.',
        'ErroriNoti: nessuna',
        'Tetti: letture 5, turni 10',
        'Stop: criteri verdi',
        'Verifica: powershell -NoProfile -File scripts/verify.ps1 -Stage build',
        'Tipo: normale',
        'Report (at most 15 lines): files changed; results.') -join "`r`n"
    Put $hd 'T1.md' ($brief + "`r`n")
    Put $hd 'T2.md' (($brief -replace 'Task T1', 'Task T2') + "`r`n")
    Put $hd 'T3.md' (($brief -replace 'Task T1', 'Task T3') + "`r`n")
    Put $hd 'T4.md' (($brief -replace 'Task T1', 'Task T4') + "`r`n")
    $common = @('-Root', $rp, '-BriefDir', $hd, '-Sessions', $sess, '-Base', 'main')
    $t1Bytes = [IO.File]::ReadAllBytes((Join-Path $hd 'T1.md')); $t1Sha = Sha $t1Bytes

    # ---- C1: dry run publishes nothing, prints a short prompt and a valid TRIGGER-BODY
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk) + $common)
    $prompt = ''; $pl = LineOf $r.Out 'PROMPT-TEXT ';if ($pl) { $prompt = $pl.Substring(12) }
    Check 'C1 dry run exits 0 and prints PROMPT sha256=' ($r.Code -eq 0 -and $r.Out -match 'PROMPT sha256=[0-9a-f]{64}')
    Check 'C1 prompt is at most 700 chars and non-empty' ($prompt.Length -gt 0 -and $prompt.Length -le 700)
    Check 'C1 prompt names Id, Base, base sha, brief/<Id> and the brief sha256' ($prompt.Contains('T1') -and $prompt.Contains('main') -and $prompt.Contains($baseSha) -and $prompt.Contains('brief/T1') -and $prompt.Contains($t1Sha))
    Check 'C1 prompt does not carry the brief text' (-not $prompt.Contains('demo goal'))
    Check 'C1 PROMPT sha256 is the hash of the prompt' ($r.Out.Contains('PROMPT sha256=' + (Sha $enc.GetBytes($prompt))))
    $t1Blob = Gt $rp @('hash-object', '--no-filters', '--', (Join-Path $hd 'T1.md'))
    Check 'L1 prompt names the brief git blob id and defers the check to the template BRIEF rule (git rev-parse), not sha256sum' ($t1Blob -match '^[0-9a-f]{40}$' -and $prompt.Contains("brief/T1, git blob $t1Blob") -and $prompt.Contains('verify it by the BRIEF rule of that file') -and -not $prompt.Contains('sha256sum'))
    Check 'L-c prompt says BLOCKED and stop when the pinned template show fails' ($prompt -match "git show $baseSha`:docs/process/cloud-prompt\.md; if that fails, run bash scripts/cloud-notify\.sh BLOCKED T1 `"template`" and stop")
    $tb = $null; $tl = LineOf $r.Out 'TRIGGER-BODY '; try { $tb = $tl.Substring(13) | ConvertFrom-Json } catch { }
    Check 'C1 TRIGGER-BODY is valid JSON' ($null -ne $tb)
    if ($tb) {
        $ccr = $tb.job_config.ccr
        Check 'C1 trigger body: name, enabled, persist_session' ($tb.name -match 'T1' -and $tb.enabled -eq $true -and $tb.persist_session -eq $false)
        Check 'C1 trigger body: default environment and model' ($ccr.environment_id -ceq 'env_01GzvBVbkJU19wx8CiMXLMme' -and $ccr.session_context.model -ceq 'claude-opus-5-5')
        Check 'C1 trigger body: prompt is the user message' ($ccr.events[0].data.type -eq 'user' -and $ccr.events[0].data.message.role -eq 'user' -and $ccr.events[0].data.message.content -ceq $prompt)
        Check 'C1 trigger body: allowed tools' ((@($ccr.session_context.allowed_tools) -join ',') -ceq 'Bash,Read,Write,Edit,Glob,Grep,Agent')
        Check 'C1 trigger body: git source' ($ccr.session_context.sources[0].git_repository.url -ceq 'https://github.com/RyzhukAI/RyzhukAssistant')
    }
    Check 'C1 dry run pushes no brief branch' (-not (RemoteRef 'brief/T1'))
    Check 'C1 dry run takes no slot' (-not (Test-Path (Join-Path $sess 'calls.log')))
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk, '-EnvironmentId', 'env_01Other') + $common)
    $tb = $null; $tl = LineOf $r.Out 'TRIGGER-BODY '; try { $tb = $tl.Substring(13) | ConvertFrom-Json } catch { }
    Check 'C1 -EnvironmentId overrides the default' ($tb -and $tb.job_config.ccr.environment_id -eq 'env_01Other')
    Put $sess 'limiti.mode' 'normale'
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk) + $common)
    $tb = $null; $tl = LineOf $r.Out 'TRIGGER-BODY '; try { $tb = $tl.Substring(13) | ConvertFrom-Json } catch { }
    Check 'C1 trigger body model follows the limits tier' ($tb -and $tb.job_config.ccr.session_context.model -ceq 'claude-sonnet-5-5')
    Remove-Item -LiteralPath (Join-Path $sess 'limiti.mode') -Force
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk, '-EnvironmentId', 'env_x" ,"a') + $common)
    Check 'hostile malformed -EnvironmentId exits 2' ($r.Code -eq 2 -and $r.Out -notmatch 'TRIGGER-BODY')
    $hdU = Join-Path $tmp ('handoffs-' + [char]0xE8 + [char]0x4E2D); New-Item -ItemType Directory -Path $hdU | Out-Null
    Copy-Item (Join-Path $hd 'T1.md') (Join-Path $hdU 'T1.md')
    $r = Run @($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk, '-Root', $rp, '-BriefDir', $hdU, '-Sessions', $sess, '-Base', 'main')
    Check 'hostile non-ASCII brief path: same brief sha256 in the prompt' ($r.Code -eq 0 -and (LineOf $r.Out 'PROMPT-TEXT ') -match $t1Sha)

    # ---- M2: a non-default -GitleaksCmd is refused unless origin is a local path or file:// (it would disable the scan)
    $rh = Join-Path $tmp 'repo-https'
    git init -q -b main $rh 2>$null
    Gt $rh @('remote', 'add', 'origin', 'https://example.invalid/never/used.git') | Out-Null
    $r = Run @($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk, '-Root', $rh, '-BriefDir', $hd, '-Sessions', $sess, '-Base', 'main')
    Check 'M2 -GitleaksCmd with an https origin exits 2 before any work' ($r.Code -eq 2 -and $r.Out -match 'GitleaksCmd' -and $r.Out -notmatch 'BRIEF OK')
    Gt $rp @('remote', 'set-url', '--push', 'origin', 'https://example.invalid/never/used.git') | Out-Null
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk) + $common)
    Check 'M2 -GitleaksCmd with a local fetch url but an https push url exits 2' ($r.Code -eq 2 -and $r.Out -match 'GitleaksCmd')
    Gt $rp @('config', '--unset', 'remote.origin.pushurl') | Out-Null
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk) + @('-Root', $rp, '-BriefDir', $hd, '-Sessions', $sess, '-Base', 'main'))
    Check 'M2 -GitleaksCmd with a local bare origin is accepted (test hook)' ($r.Code -eq 0)
    # L-a: only a drive path or file:///<drive>:/ counts as local; UNC and file-URL host forms are refused
    foreach ($nu in @('\\host\share\x.git', 'file:////host/share/x.git', 'file://host/share/x.git')) {
        Gt $rh @('remote', 'set-url', 'origin', $nu) | Out-Null
        $r = Run @($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk, '-Root', $rh, '-BriefDir', $hd, '-Sessions', $sess, '-Base', 'main')
        Check "L-a -GitleaksCmd with the origin url $nu exits 2" ($r.Code -eq 2 -and $r.Out -match 'GitleaksCmd' -and $r.Out -notmatch 'BRIEF OK')
    }
    Gt $rp @('remote', 'set-url', 'origin', ('file:///' + ($origin -replace '\\', '/'))) | Out-Null
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-GitleaksCmd', $glOk) + $common)
    Check 'L-a -GitleaksCmd with a file:///<drive>:/ origin is accepted' ($r.Code -eq 0)
    Gt $rp @('remote', 'set-url', 'origin', $origin) | Out-Null

    # ---- M1: the run reads the template at the pinned base sha, and that blob must match the hash list
    Check 'M1 prompt pins the template to the base sha' ($prompt.Contains("git show $baseSha`:docs/process/cloud-prompt.md") -and -not $prompt.Contains('origin/main:docs/process/cloud-prompt.md'))
    $tplPath = Join-Path $rp 'docs/process/cloud-prompt.md'; $tplGood = [IO.File]::ReadAllBytes($tplPath)
    [IO.File]::WriteAllText($tplPath, ($enc.GetString($tplGood) + "`nUnreviewed extra rule.`n"), $enc)
    Gt $rp @('commit', '-qam', 'unreviewed template') | Out-Null; Gt $rp @('push', '-q', 'origin', 'main') | Out-Null
    [IO.File]::WriteAllBytes($tplPath, $tplGood)
    Put $hd 'T5.md' (($brief -replace 'Task T1', 'Task T5') + "`r`n")
    $r = Run (@($launch, '-Id', 'T5', '-GitleaksCmd', $glOk) + $common)
    Check 'M1 base template differing from the hash list exits 1, no push, no slot' ($r.Code -eq 1 -and $r.Out -match 'cloud-prompt\.md' -and -not (RemoteRef 'brief/T5') -and -not (Test-Path (Join-Path $sess 'calls.log')))
    Gt $rp @('commit', '-qam', 'restore template') | Out-Null; Gt $rp @('push', '-q', 'origin', 'main') | Out-Null
    $baseSha = Gt $rp @('rev-parse', 'HEAD')

    # ---- M3: the pushed bytes are the scanned bytes (the stub rewrites the source brief during the scan)
    Put $hd 'T6.md' (($brief -replace 'Task T1', 'Task T6') + "`r`n")
    $t6Path = Join-Path $hd 'T6.md'; $t6Sha = Sha ([IO.File]::ReadAllBytes($t6Path))
    $glRace = Join-Path $tmp 'gl-race.cmd'; [IO.File]::WriteAllText($glRace, "@echo token added after the scan>> `"$t6Path`"`r`n@exit /b 0`r`n", $enc)
    $r = Run (@($launch, '-Id', 'T6', '-Batch', '-GitleaksCmd', $glRace) + $common)
    $rb6 = $null; if (RemoteRef 'brief/T6') { $rb6 = RemoteBlobBytes 'refs/heads/brief/T6:BRIEF.md' }
    $pushedOk = ($r.Code -eq 0 -and $null -ne $rb6 -and (Sha $rb6) -eq $t6Sha -and $r.Out.Contains($t6Sha))
    $refused = ($r.Code -eq 1 -and $r.Out -match 'scanned' -and -not (RemoteRef 'brief/T6'))
    Check 'M3 brief changed after the scan: pushed content is the scanned content, or exit 1' (($pushedOk -or $refused) -and (Sha ([IO.File]::ReadAllBytes($t6Path))) -ne $t6Sha)
    # L-d: the brief is read once; a stub lint-brief forges a Base branch: line into the source brief while it runs
    Put $hd 'T7.md' (($brief -replace 'Task T1', 'Task T7') + "`r`n")
    $t7Path = Join-Path $hd 'T7.md'; $t7Sha = Sha ([IO.File]::ReadAllBytes($t7Path))
    $lintPath = Join-Path $rp 'scripts/lint-brief.ps1'
    [IO.File]::WriteAllText($lintPath, "param([string]`$Path)`r`n[IO.File]::AppendAllText('$t7Path', ""Base branch: evil``r``n"")`r`n'BRIEF OK'`r`nexit 0`r`n", $enc)
    $r = Run (@($launch, '-Id', 'T7', '-Batch', '-GitleaksCmd', $glOk) + $common)
    Copy-Item (Join-Path $repo 'scripts/lint-brief.ps1') $lintPath -Force
    $rb7 = $null; if (RemoteRef 'brief/T7') { $rb7 = RemoteBlobBytes 'refs/heads/brief/T7:BRIEF.md' }
    Check 'L-d brief edited after the header check and lint: published bytes are the checked bytes' ($r.Code -eq 0 -and $null -ne $rb7 -and (Sha $rb7) -eq $t7Sha -and $r.Out.Contains($t7Sha) -and (Sha ([IO.File]::ReadAllBytes($t7Path))) -ne $t7Sha)
    Remove-Item -LiteralPath (Join-Path $sess 'calls.log') -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $sess 'cloud-runs.json') -Force -ErrorAction SilentlyContinue

    # ---- C4: gitleaks fail-closed (finding, or not on PATH) before any push or slot
    $glBefore = @(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Directory -Filter 'cloud-launch-gl-*' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
    $r = Run (@($launch, '-Id', 'T1', '-GitleaksCmd', $glLeak) + $common)
    Check 'C4 gitleaks finding exits 1, no push, no cloud-start' ($r.Code -eq 1 -and $r.Out -match 'gitleaks' -and -not (RemoteRef 'brief/T1') -and -not (Test-Path (Join-Path $sess 'calls.log')))
    $glNew = @(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Directory -Filter 'cloud-launch-gl-*' -ErrorAction SilentlyContinue | Where-Object { $glBefore -notcontains $_.Name })
    Check 'L-e the scanned temp copy (cloud-launch-gl-*) is deleted on the Die path' ($glNew.Count -eq 0)
    $r = Run (@($launch, '-Id', 'T1', '-GitleaksCmd', 'gitleaks-not-installed-cs1') + $common)
    Check 'C4 gitleaks not on PATH exits 1, no push, no cloud-start' ($r.Code -eq 1 -and $r.Out -match 'gitleaks' -and -not (RemoteRef 'brief/T1') -and -not (Test-Path (Join-Path $sess 'calls.log')))
    if (Get-Command gitleaks -ErrorAction SilentlyContinue) {
        $r = Run (@($launch, '-Id', 'T1', '-DryRun') + $common)
        Check 'C4 production default (real gitleaks) passes a clean brief' ($r.Code -eq 0 -and $r.Out -match 'GITLEAKS clean')
        $tok = 'gh' + 'p_' + (-join ((1..36) | ForEach-Object { [char](Get-Random -InputObject ([int[]](48..57 + 65..90 + 97..122))) }))
        Put $hd 'LEAK.md' (($brief -replace 'Task T1', 'Task LEAK') + "`r`nNote: token $tok`r`n")
        $r = Run (@($launch, '-Id', 'LEAK', '-DryRun') + $common)
        Check 'C4 production default (real gitleaks) refuses a brief with a token' ($r.Code -eq 1 -and $r.Out -match 'gitleaks' -and $r.Out -notmatch 'TRIGGER-BODY' -and -not $r.Out.Contains($tok))
    }
    else { Check 'C4 production default needs gitleaks on PATH (fail closed when absent)' ((Run (@($launch, '-Id', 'T1', '-DryRun') + $common)).Code -eq 1) }

    # ---- C2: real launch publishes brief/T1 with only BRIEF.md, byte-identical, parentless
    $r = Run (@($launch, '-Id', 'T1', '-GitleaksCmd', $glOk) + $common)
    $c1 = RemoteRef 'brief/T1'
    Check 'C2 real launch exits 0 and pushes brief/T1' ($r.Code -eq 0 -and $c1 -match '^[0-9a-f]{40}$')
    $names = (Bare @('ls-tree', '--name-only', 'refs/heads/brief/T1'))
    Check 'C2 brief/T1 tree holds only BRIEF.md' ($names -ceq 'BRIEF.md')
    $rb = RemoteBlobBytes 'refs/heads/brief/T1:BRIEF.md'
    Check 'C2 BRIEF.md sha256 equals the brief file sha256 (byte for byte)' ($null -ne $rb -and (Sha $rb) -eq $t1Sha -and $rb.Length -eq $t1Bytes.Length)
    $parents = (Bare @('log', '-1', '--format=%P', 'refs/heads/brief/T1'))
    Check 'C2 brief commit has no parent' ($parents -eq '')
    $runs = Runs
    Check 'C2 cloud-runs.json records the brief commit' ($runs.T1.brief_commit -eq $c1 -and $runs.T1.status -eq 'launched')
    Check 'C2 cloud-start called after the push' ((Get-Content (Join-Path $sess 'calls.log') -Raw) -match 'cloud-start T1')

    # ---- C3: replay with identical content proceeds; different content refuses before push and slot
    $r = Run (@($launch, '-Id', 'T1', '-AllowRerun', '-GitleaksCmd', $glOk) + $common)
    Check 'C3 identical brief/T1 on the remote: proceeds (idempotent), ref unchanged' ($r.Code -eq 0 -and (RemoteRef 'brief/T1') -eq $c1 -and $r.Out -match 'TRIGGER-BODY')
    Put $hd 'T1.md' (($brief -replace 'demo goal', 'changed goal') + "`r`n")
    $callsBefore = Get-Content (Join-Path $sess 'calls.log') -Raw
    $r = Run (@($launch, '-Id', 'T1', '-AllowRerun', '-GitleaksCmd', $glOk) + $common)
    Check 'C3 different brief/T1 on the remote: exit 1, no push, no cloud-start' ($r.Code -eq 1 -and $r.Out -match 'brief/T1' -and (RemoteRef 'brief/T1') -eq $c1 -and (Get-Content (Join-Path $sess 'calls.log') -Raw) -eq $callsBefore -and $r.Out -notmatch 'TRIGGER-BODY')
    $r = Run (@($launch, '-Id', 'T1', '-DryRun', '-AllowRerun', '-GitleaksCmd', $glOk) + $common)
    Check 'C3 different brief/T1 also refuses a dry run' ($r.Code -eq 1)
    Put $hd 'T1.md' ($brief + "`r`n")
    Put $hd 'BIG.md' (($brief -replace 'Task T1', 'Task BIG') + "`r`n" + ('x' * 70000))
    $r = Run (@($launch, '-Id', 'BIG', '-GitleaksCmd', $glOk) + $common)
    Check 'hostile oversize brief exits 1 without push' ($r.Code -eq 1 -and -not (RemoteRef 'brief/BIG'))
    $r = Run (@($launch, '-Id', '..\T1', '-GitleaksCmd', $glOk) + $common)
    Check 'hostile path-like -Id exits 2' ($r.Code -eq 2)

    # ---- C6: -Cleanup deletes brief/<Id> only when it points at the recorded commit
    $r = Run @($launch, '-Id', 'T1', '-Cleanup', '-Root', $rp, '-Sessions', $sess, '-DryRun')
    Check 'C6 cleanup dry run deletes nothing' ($r.Code -eq 0 -and (RemoteRef 'brief/T1') -eq $c1)
    $r = Run @($launch, '-Id', 'T1', '-Cleanup', '-Root', $rp, '-Sessions', $sess)
    Check 'C6 cleanup deletes brief/T1 at the recorded commit' ($r.Code -eq 0 -and -not (RemoteRef 'brief/T1'))
    $r = Run (@($launch, '-Id', 'T1', '-GitleaksCmd', $glOk) + $common)
    Check 'CG ledger refusal (T1 already in cloud-runs.json) happens before any brief push' ($r.Code -eq 1 -and $r.Out -match 'already launched' -and -not (RemoteRef 'brief/T1'))
    $r = Run @($launch, '-Id', 'T1', '-Cleanup', '-Root', $rp, '-Sessions', $sess)
    Check 'C6 cleanup of a missing branch exits 1' ($r.Code -eq 1)
    $r = Run (@($launch, '-Id', 'T2', '-Batch', '-GitleaksCmd', $glOk) + $common)
    $c2 = RemoteRef 'brief/T2'
    $runs = Runs
    $runs.T2.brief_commit = $baseSha
    [IO.File]::WriteAllText((Join-Path $sess 'cloud-runs.json'), ($runs | ConvertTo-Json -Depth 5), $enc)
    $r = Run @($launch, '-Id', 'T2', '-Cleanup', '-Root', $rp, '-Sessions', $sess)
    Check 'C6 cleanup refuses when brief/T2 is not the recorded commit' ($r.Code -eq 1 -and (RemoteRef 'brief/T2') -eq $c2)
    $runs.T2.brief_commit = '--all'
    [IO.File]::WriteAllText((Join-Path $sess 'cloud-runs.json'), ($runs | ConvertTo-Json -Depth 5), $enc)
    $r = Run @($launch, '-Id', 'T2', '-Cleanup', '-Root', $rp, '-Sessions', $sess)
    Check 'hostile recorded commit that is not a sha refuses' ($r.Code -eq 1 -and (RemoteRef 'brief/T2') -eq $c2)
    $r = Run @($launch, '-Id', 'T9', '-Cleanup', '-Root', $rp, '-Sessions', $sess)
    Check 'C6 cleanup without a recorded entry exits 1' ($r.Code -eq 1)
    $r = Run @($launch, '-Id', 'T2', '-Cleanup', '-Record', '-RunUrl', 'https://claude.ai/code/session_01X', '-Root', $rp, '-Sessions', $sess)
    Check 'hostile -Cleanup with -Record is a usage error' ($r.Code -eq 2 -and (RemoteRef 'brief/T2') -eq $c2)
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fail -eq 0) { Write-Output 'ALL PASS'; exit 0 } else { Write-Output "FAILED: $($script:fail)"; exit 1 }
