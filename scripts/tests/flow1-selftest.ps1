# FLOW1 self-test (throwaway dirs only): make-brief fills ID/worktree/refs/findings and lints; a filled brief lints OK.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("flow1-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$fail = 0
function Check([string]$n, [bool]$ok) { if ($ok) { Write-Output "PASS $n" } else { Write-Output "FAIL $n"; $script:fail++ } }
try {
    $out = Join-Path $tmp 'b.md'
    $r = (& powershell -NoProfile -File (Join-Path $repo 'scripts/make-brief.ps1') FLOW1 -Type feature -Worktree 'C:\w\x' -Items 'scripts/lint-brief.ps1:1-10' -Out $out -Root $repo | Out-String)
    $t = Get-Content -LiteralPath $out -Raw -Encoding UTF8
    Check 'id filled' ($t -match 'Task: FLOW1')
    Check 'worktree filled' $t.Contains('Worktree: C:\w\x')
    Check 'refs filled' ($t -match 'scripts/lint-brief\.ps1:1-10')
    Check 'lessons filled (ErroriNoti)' ($t -match '(?m)^ErroriNoti:' -and $t -notmatch '\{\{ERRORI\}\}')
    Check 'fixed head first (process v2)' ($t.StartsWith([IO.File]::ReadAllText((Join-Path $repo 'docs/process/briefs/TESTA.txt'))))
    Check 'lint reported' ($r -match 'BRIEF (OK|FAIL)')
    $ErrorActionPreference = 'Continue'
    & powershell -NoProfile -File (Join-Path $repo 'scripts/make-brief.ps1') FLOW1 -Out $out -Root $repo 2>$null | Out-Null
    Check 'refuses overwrite' ($LASTEXITCODE -eq 2)
    & powershell -NoProfile -File (Join-Path $repo 'scripts/make-brief.ps1') 'bad id' -Out (Join-Path $tmp 'c.md') -Root $repo 2>$null | Out-Null
    Check 'rejects bad id' ($LASTEXITCODE -eq 2)

    # ---- close-flow against a throwaway repo + throwaway sessions dir (never real data)
    $ErrorActionPreference = 'Continue'
    $sess = Join-Path $tmp 'sess'; New-Item -ItemType Directory -Path $sess | Out-Null
    $prof = if ($env:USERPROFILE) { $env:USERPROFILE } else { $HOME }
    $realSess = Join-Path $prof '.claude\tools\sessions'
    $statoSrc = Join-Path $realSess 'stato.py'
    if (-not (Test-Path -LiteralPath $statoSrc)) { $statoSrc = Join-Path $repo 'scripts/rz/stato.py' }
    Copy-Item $statoSrc $sess
    $stateSrc = Join-Path (Split-Path -Parent $statoSrc) 'state.py'
    if (Test-Path -LiteralPath $stateSrc) { Copy-Item $stateSrc $sess }
    foreach ($n in 'pulitore', 'ram_extra', 'ram_trim', 'postino') { Set-Content -LiteralPath (Join-Path $sess "$n.py") -Value "import sys,os`nopen(os.path.join(os.path.dirname(os.path.abspath(__file__)),'calls.log'),'a').write('$n '+' '.join(sys.argv[1:])+'\n')" }
    $env:RYZHUK_STATO_DIR = $sess
    # RAMBASE1: a fake dotnet first on PATH so the close-flow RAM baseline never shuts down real build servers
    $fb = Join-Path $tmp 'fakebin'; New-Item -ItemType Directory -Path $fb | Out-Null
    Set-Content -LiteralPath (Join-Path $fb 'dotnet.cmd') -Value '@exit /b 0' -Encoding ASCII
    if (-not $IsWindows -and $PSVersionTable.PSVersion.Major -ge 6) {
        # forwards everything except `build-server` (the shell host itself may be a dotnet apphost that needs the real dotnet on PATH)
        $realDn = (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1)
        $fwd = if ($realDn) { "exec '$($realDn.Source)' `"`$@`"" } else { 'exit 0' }
        Set-Content -LiteralPath (Join-Path $fb 'dotnet') -Value "#!/bin/sh`n[ `"`$1`" = build-server ] && exit 0`n$fwd" -Encoding ASCII; chmod +x (Join-Path $fb 'dotnet')
    }
    $origPath = $env:PATH; $env:PATH = $fb + [IO.Path]::PathSeparator + $origPath
    $rp = Join-Path $tmp 'repo'; New-Item -ItemType Directory -Path "$rp\scripts" | Out-Null
    Set-Content -LiteralPath "$rp\scripts\verify.ps1" -Value "param([switch]`$SkipIfGated); Write-Output 'GATE SKIP: stub'; exit 0"
    Set-Content -LiteralPath "$rp\scripts\cloud-merge.ps1" -Value "param([switch]`$SyncOnly); Write-Output 'stub sync'; exit 0"
    git -C $rp init -q -b main 2>$null; git -C $rp config user.email t@t; git -C $rp config user.name t
    git -C $rp add -A; git -C $rp commit -qm base
    git -C $rp branch task/ZZ1-x
    git -C $rp branch task/ZZ2-x; git -C $rp checkout -q task/ZZ2-x; Set-Content "$rp\f.txt" 'x'; git -C $rp add -A; git -C $rp commit -qm ahead; git -C $rp checkout -q main
    $cf = Join-Path $repo 'scripts/close-flow.ps1'
    & python -I (Join-Path $sess 'stato.py') init | Out-Null
    & python -I (Join-Path $sess 'stato.py') add ZZ1 | Out-Null
    & python -I (Join-Path $sess 'stato.py') advance ZZ1 --to unita | Out-Null
    $o = (& powershell -NoProfile -File $cf ZZ1 -Merge abc1234 -Repo $rp -Sessions $sess -DryRun | Out-String)
    Check 'dry-run lists steps' ($o -match 'WOULD git branch -d task/ZZ1-x' -and $o -match 'WOULD pulitore')
    Check 'dry-run changes nothing' ((git -C $rp branch --list 'task/ZZ1-x') -and ((& python -I (Join-Path $sess 'stato.py') get ZZ1) -match '"unita"'))
    $o = (& powershell -NoProfile -File $cf ZZ1 -Merge abc1234 -Repo $rp -Sessions $sess | Out-String)
    Check 'close-flow ok' ($o -match 'CLOSE-FLOW OK ZZ1' -and $o -match 'ALREADY MERGED')
    Check 'branch removed' (-not (git -C $rp branch --list 'task/ZZ1-x'))
    Check 'state chiusa' ((& python -I (Join-Path $sess 'stato.py') get ZZ1) -match '"chiusa"')
    $calls = Get-Content (Join-Path $sess 'calls.log') -Raw
    Check 'pulitore+ram+postino called' ($calls -match 'pulitore ZZ1 --apply' -and $calls -match 'ram_extra --apply' -and $calls -match 'postino --kind chiusa')
    & python -I (Join-Path $sess 'stato.py') add ZZ2 | Out-Null
    & powershell -NoProfile -File $cf ZZ2 -Repo $rp -Sessions $sess 2>$null | Out-Null
    Check 'unmerged branch refused' ($LASTEXITCODE -eq 1 -and (git -C $rp branch --list 'task/ZZ2-x'))
    # a task freshly launched (branch at the tip of main, state lanciata) is not a merged task
    & python -I (Join-Path $sess 'stato.py') add ZZ3 | Out-Null
    & python -I (Join-Path $sess 'stato.py') advance ZZ3 --to lanciata | Out-Null
    git -C $rp branch task/ZZ3-x
    & powershell -NoProfile -File $cf ZZ3 -Repo $rp -Sessions $sess 2>$null | Out-Null
    Check 'fresh empty branch refused' ($LASTEXITCODE -eq 1 -and (git -C $rp branch --list 'task/ZZ3-x'))
    # CLOSEFLOW2: a branch named exactly task/<Id> is found (not only task/<Id>-*)
    $st = Join-Path $sess 'stato.py'
    & python -I $st move ZZ3 annullata | Out-Null   # frees the single launch slot held by ZZ3
    foreach ($z in 'ZZ4', 'ZZ6', 'ZZ7', 'ZZ8') { & python -I $st add $z | Out-Null; & python -I $st advance $z --to unita | Out-Null }
    git -C $rp branch task/ZZ4
    $o = (& powershell -NoProfile -File $cf ZZ4 -Merge abc1234 -Repo $rp -Sessions $sess | Out-String)
    Check 'exact branch name found' ($o -match 'ALREADY MERGED: task/ZZ4 ' -and $o -match 'CLOSE-FLOW OK ZZ4' -and -not (git -C $rp branch --list 'task/ZZ4'))
    # prefix safety: task/ZZ6X belongs to another task and is never matched for ZZ6
    git -C $rp branch task/ZZ6X
    $o = (& powershell -NoProfile -File $cf ZZ6 -Merge abc1234 -Repo $rp -Sessions $sess | Out-String)
    Check 'prefix-only branch never matched' ($o -match 'CLOSE-FLOW OK ZZ6' -and $o -notmatch 'ALREADY MERGED' -and (git -C $rp branch --list 'task/ZZ6X'))
    # exact + dashed branch together: ambiguous, resolve by hand
    git -C $rp branch task/ZZ7; git -C $rp branch task/ZZ7-x
    $o = (& powershell -NoProfile -File $cf ZZ7 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'two matches refused' ($LASTEXITCODE -eq 1 -and $o -match 'resolve by hand' -and $o -notmatch 'CLOSE-FLOW OK' -and ((& python -I $st get ZZ7) -match '"unita"'))
    # a tag with the same short name must not hide an unmerged branch (refname:short would print heads/task/ZZ9-x)
    foreach ($z in 'ZZ9') { & python -I $st add $z | Out-Null; & python -I $st advance $z --to unita | Out-Null }
    git -C $rp checkout -q -b task/ZZ9-x; Set-Content "$rp\h.txt" 'z'; git -C $rp add -A; git -C $rp commit -qm unmerged; git -C $rp checkout -q main
    git -C $rp tag task/ZZ9-x main
    $o = (& powershell -NoProfile -File $cf ZZ9 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'tag with branch name does not hide branch' ($LASTEXITCODE -eq 1 -and $o -match 'NOT MERGED' -and $o -notmatch 'CLOSE-FLOW OK' -and ((& python -I $st get ZZ9) -match '"unita"'))
    # origin exists but was never fetched (no origin/main): cannot compare, do not close
    $nf = Join-Path $tmp 'repo-nofetch'; git init -q -b main $nf 2>$null; git -C $nf config user.email t@t; git -C $nf config user.name t
    New-Item -ItemType Directory -Path "$nf\scripts" | Out-Null; Copy-Item "$rp\scripts\*" "$nf\scripts\"; git -C $nf add -A; git -C $nf commit -qm base
    git -C $nf remote add origin (Join-Path $tmp 'never-fetched.git')
    & python -I $st add ZZ10 | Out-Null; & python -I $st advance ZZ10 --to unita | Out-Null
    $o = (& powershell -NoProfile -File $cf ZZ10 -Merge abc1234 -Repo $nf -Sessions $sess 2>&1 | Out-String)
    Check 'unfetched origin refused' ($LASTEXITCODE -eq 1 -and $o -match 'cannot compare main' -and $o -notmatch 'CLOSE-FLOW OK' -and ((& python -I $st get ZZ10) -match '"unita"'))
    # no branch left but local main is ahead of origin/main: do not close
    $ob = Join-Path $tmp 'origin.git'; git init -q --bare -b main $ob 2>$null
    git -C $rp remote add origin $ob; git -C $rp push -q -u origin main 2>$null
    Set-Content "$rp\g.txt" 'y'; git -C $rp add -A; git -C $rp commit -qm unpushed
    $o = (& powershell -NoProfile -File $cf ZZ8 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'main ahead refused' ($LASTEXITCODE -eq 1 -and $o -match 'MAIN AHEAD 1 of origin/main: push it \(scripts/cloud-merge\.ps1 -SyncOnly\) before close-flow' -and $o -notmatch 'CLOSE-FLOW OK' -and ((& python -I $st get ZZ8) -match '"unita"'))
    git -C $rp push -q origin main 2>$null
    $o = (& powershell -NoProfile -File $cf ZZ8 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'main in sync closes' ($o -match 'CLOSE-FLOW OK ZZ8')
    # CLOSEFLOW2FIX2: task/ZZ11-FIX-x belongs to task ZZ11-FIX: closing ZZ11 must never tear it down
    foreach ($z in 'ZZ11') { & python -I $st add $z | Out-Null; & python -I $st advance $z --to unita | Out-Null }
    & python -I $st add 'ZZ11-FIX' | Out-Null
    $wtf = Join-Path $tmp 'wt-zz11fix'
    git -C $rp worktree add -q -b task/ZZ11-FIX-x $wtf main 2>$null
    $o = (& powershell -NoProfile -File $cf ZZ11 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'other task branch refused AMBIGUOUS' ($LASTEXITCODE -eq 1 -and $o -match 'AMBIGUOUS BRANCH task/ZZ11-FIX-x: also matches task ZZ11-FIX' -and $o -notmatch 'CLOSE-FLOW OK')
    Check 'other task worktree and branch kept, state unita' ((Test-Path -LiteralPath $wtf) -and (git -C $rp branch --list 'task/ZZ11-FIX-x') -and ((& python -I $st get ZZ11) -match '"unita"'))
    # unreadable STATO id list fails closed (a stato.py that cannot list)
    $sessBad = Join-Path $tmp 'sess-bad'; New-Item -ItemType Directory -Path $sessBad | Out-Null
    Copy-Item "$sess\*.py" $sessBad
    Set-Content -LiteralPath (Join-Path $sessBad 'stato.py') -Value "import sys`nif sys.argv[1]=='get': print('{`"stato`": `"unita`"}')`nelse: sys.exit(3)"
    $o = (& powershell -NoProfile -File $cf ZZ11 -Merge abc1234 -Repo $rp -Sessions $sessBad 2>&1 | Out-String)
    Check 'unreadable STATO list fails closed' ($LASTEXITCODE -eq 1 -and $o -match 'cannot read task ids' -and $o -notmatch 'CLOSE-FLOW OK' -and (Test-Path -LiteralPath $wtf))
    # CLOSEFLOW2FIX2: a tag named main at the tip of an unmerged branch must not make it look merged
    & python -I $st add ZZ12 | Out-Null; & python -I $st advance ZZ12 --to unita | Out-Null
    git -C $rp checkout -q -b task/ZZ12-x; Set-Content "$rp\i.txt" 'w'; git -C $rp add -A; git -C $rp commit -qm unmerged12; git -C $rp checkout -q main
    git -C $rp tag main task/ZZ12-x
    $o = (& powershell -NoProfile -File $cf ZZ12 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'tag named main does not fake a merge' ($LASTEXITCODE -eq 1 -and $o -match 'NOT MERGED' -and $o -notmatch 'ALREADY MERGED' -and $o -notmatch 'CLOSE-FLOW OK' -and (git -C $rp branch --list 'task/ZZ12-x') -and ((& python -I $st get ZZ12) -match '"unita"'))
    git -C $rp tag -d main | Out-Null
    # a tag named origin/main must not hide an unpushed main (full refs in the main-vs-origin comparison)
    & python -I $st add ZZ13 | Out-Null; & python -I $st advance ZZ13 --to unita | Out-Null
    Set-Content "$rp\j.txt" 'v'; git -C $rp add -A; git -C $rp commit -qm unpushed13
    git -C $rp tag origin/main main
    $o = (& powershell -NoProfile -File $cf ZZ13 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'tag named origin/main does not hide unpushed main' ($LASTEXITCODE -eq 1 -and $o -match 'MAIN AHEAD 1 of origin/main' -and $o -notmatch 'CLOSE-FLOW OK' -and ((& python -I $st get ZZ13) -match '"unita"'))
    git -C $rp tag -d origin/main | Out-Null
    git -C $rp push -q origin main 2>$null
    # CLOSEFLOW2FIX3: branch exactly task/<Id>-FIX (no suffix) of task <Id>-FIX is also another task's branch
    foreach ($z in 'ZZ14') { & python -I $st add $z | Out-Null; & python -I $st advance $z --to unita | Out-Null }
    & python -I $st add 'ZZ14-FIX' | Out-Null
    git -C $rp branch task/ZZ14-FIX
    $o = (& powershell -NoProfile -File $cf ZZ14 -Merge abc1234 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'exact other-task branch refused AMBIGUOUS' ($LASTEXITCODE -eq 1 -and $o -match 'AMBIGUOUS BRANCH task/ZZ14-FIX: also matches task ZZ14-FIX' -and (git -C $rp branch --list 'task/ZZ14-FIX') -and ((& python -I $st get ZZ14) -match '"unita"'))
    # each half of the STATO id guard: (a) list rc 0 without <Id>, (b) list prints <Id> then exits 3
    foreach ($v in @(@('a', 'OTHER unita', 0), @('b', 'ZZ15 unita', 3))) {
        git -C $rp branch -f task/ZZ15-x main
        $sv = Join-Path $tmp ('sess-' + $v[0]); New-Item -ItemType Directory -Path $sv | Out-Null
        Copy-Item "$sess\*.py" $sv
        Set-Content -LiteralPath (Join-Path $sv 'stato.py') -Value "import sys`nif sys.argv[1]=='get': print('{`"stato`": `"unita`"}')`nelif sys.argv[1]=='list':`n    print('$($v[1])')`n    sys.exit($($v[2]))`nelse: sys.exit(3)"
        $o = (& powershell -NoProfile -File $cf ZZ15 -Repo $rp -Sessions $sv 2>&1 | Out-String)
        Check "stato list guard half $($v[0]) fails closed" ($LASTEXITCODE -eq 1 -and $o -match 'cannot read task ids' -and $o -notmatch 'CLOSE-FLOW OK' -and (git -C $rp branch --list 'task/ZZ15-x'))
    }
    # a tag named main at an unmerged commit is no proof of merge for -Merge
    & python -I $st add ZZ16 | Out-Null; & python -I $st advance ZZ16 --to lanciata | Out-Null; & python -I $st advance ZZ16 --to implementata | Out-Null
    git -C $rp checkout -q -b scratch16; Set-Content "$rp\k.txt" 'u'; git -C $rp add -A; git -C $rp commit -qm unmerged16
    $sha16 = (git -C $rp rev-parse HEAD); git -C $rp checkout -q main
    git -C $rp tag main $sha16
    $o = (& powershell -NoProfile -File $cf ZZ16 -Merge $sha16 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'tag named main is no proof of merge' ($LASTEXITCODE -eq 1 -and $o -match 'NO PROOF OF MERGE' -and $o -notmatch 'CLOSE-FLOW OK' -and ((& python -I $st get ZZ16) -match '"implementata"'))
    git -C $rp tag -d main | Out-Null
    # detached HEAD in the main checkout: exit 10
    git -C $rp checkout -q --detach
    $o = (& powershell -NoProfile -File $cf ZZ16 -Merge $sha16 -Repo $rp -Sessions $sess 2>&1 | Out-String)
    Check 'detached HEAD refused (exit 10)' ($LASTEXITCODE -eq 10 -and $o -match 'main checkout is on' -and $o -notmatch 'CLOSE-FLOW OK')
    git -C $rp checkout -q main
    Remove-Item Env:RYZHUK_STATO_DIR -ErrorAction SilentlyContinue
    $env:PATH = $origPath

    # ---- review-dispatch against a throwaway repo (copied router + pack scripts)
    $dr = Join-Path $tmp 'drepo'; New-Item -ItemType Directory -Path "$dr\scripts", "$dr\docs\process", "$dr\src" | Out-Null
    foreach ($f in 'review-pack.ps1', 'pick-reviewer.ps1', 'review-dispatch.ps1') { Copy-Item (Join-Path $repo "scripts\$f") "$dr\scripts\" }
    Copy-Item (Join-Path $repo 'docs\process\SECURITY-PATHS.txt') "$dr\docs\process\"
    Set-Content "$dr\src\a.cs" 'class A {}'
    git -C $dr init -q -b main 2>$null; git -C $dr config user.email t@t; git -C $dr config user.name t
    git -C $dr add -A 2>$null; git -C $dr commit -qm base
    git -C $dr checkout -q -b task/DD1-x 2>$null
    New-Item -ItemType Directory -Path "$dr\src\Security" | Out-Null; Set-Content "$dr\src\Security\p.cs" 'class P {}'; Set-Content "$dr\src\a.cs" 'class A { int x; }'
    git -C $dr add -A 2>$null; git -C $dr commit -qm work
    $dout = Join-Path $tmp 'dout'
    $o = (& powershell -NoProfile -File "$dr\scripts\review-dispatch.ps1" -Id DD1 -Repo $dr -Out $dout | Out-String)
    Check 'dispatch picks both' ($o -match 'REVIEWERS: revisore-codice, revisore-sicurezza' -and $o -match 'ONE message')
    Check 'prompt files written' ((Test-Path "$dout\review-DD1-revisore-codice.prompt.md") -and (Test-Path "$dout\review-DD1-revisore-sicurezza.prompt.md"))
    Check 'prompt forbids exploration' ((Get-Content "$dout\review-DD1-revisore-codice.prompt.md" -Raw) -match 'Do not explore')
}
finally { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue }
if ($fail) { Write-Output "FLOW1 SELFTEST FAIL ($fail)"; exit 1 }
Write-Output 'FLOW1 SELFTEST OK'
