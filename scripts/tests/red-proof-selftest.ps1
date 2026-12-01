<#
.SYNOPSIS
  Self-test of scripts/red-proof.ps1 and of review-pack.ps1 -RedProof on throwaway git repos under %TEMP%
  (never the real repo, never the real build: every repo carries a stub scripts/verify.ps1).
  Cases: assert, compile-only, green, guard, no-test-commit, usage, foreign-trx, ambiguous, skipped-class, no-results-class, old-tests, guard-case, no-diff-attr, nested-helper, lone-cr, p5-repeat, p6-interp-hole, p7-interp-helper, p8-diff-cr, p9-raw-hole, unparsed-all-results, verbatim-braces, verbatim-json, modified-attr, collection-line, stage-flag, undeclared-trx, review-pack; after each case a cleanup check
  (one worktree, HEAD and `git status --porcelain` of the task repo unchanged). Prints PASS/FAIL per case and ALL PASS; exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$redProof = Join-Path $repoRoot 'scripts/red-proof.ps1'
$reviewPack = Join-Path $repoRoot 'scripts/review-pack.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('red-proof-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$psExe = if (Get-Command powershell -ErrorAction SilentlyContinue) { 'powershell' } else { 'pwsh' }
$script:fail = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" } else { Write-Output "FAIL $name :: $detail"; $script:fail++ }
}
function RGit([string]$dir, [string[]]$a) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = @(& git -C $dir @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    if ($code -ne 0) { throw "git $($a -join ' ') failed: $($out -join ' ')" }
    return $out
}
function Put([string]$dir, [string]$rel, [string]$text) {
    $p = Join-Path $dir $rel
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $p) | Out-Null
    [IO.File]::WriteAllText($p, $text, $utf8)
}
# Stub gate: build exits 1 when tests/BROKEN exists; test writes a minimal trx with the outcomes of tests/outcomes.txt and records the filter.
$stub = @'
param([string]$Stage, [switch]$NoRestore, [switch]$NoLint, [string]$Filter)
$root = Split-Path -Parent $PSScriptRoot
if ($Stage -eq 'build') { if (Test-Path -LiteralPath (Join-Path $root 'tests/BROKEN')) { exit 1 }; exit 0 }
if ($Stage -ne 'test') { exit 2 }
$tmpDir = [IO.Path]::GetTempPath()
[IO.File]::WriteAllText((Join-Path $tmpDir 'ryzhuk-verify-stub-filter.txt'), $Filter)
# One trx per source file; a line is `Class.Method Outcome [Namespace]` (namespace defaults to T, the one the test files declare).
function Write-Trx([string]$src) {
    $defs = ''; $res = ''; $bad = 0
    foreach ($l in @(Get-Content -LiteralPath $src | Where-Object { $_.Trim() })) {
        $p = $l.Trim() -split '\s+'
        $c, $m = $p[0] -split '\.'
        $outcome = $p[1]
        $ns = 'T'; if ($p.Count -gt 2) { $ns = $p[2] }
        $id = [guid]::NewGuid().ToString()
        $defs += "<UnitTest name=`"$m`" id=`"$id`"><TestMethod className=`"$ns.$c`" name=`"$m`" /></UnitTest>"
        $res += "<UnitTestResult testId=`"$id`" outcome=`"$outcome`" />"
        if ($outcome -eq 'Failed') { $bad++ }
    }
    $xml = '<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>' + $res + '</Results><TestDefinitions>' + $defs + '</TestDefinitions></TestRun>'
    [IO.File]::WriteAllText((Join-Path $tmpDir ('ryzhuk-verify-stub-' + [guid]::NewGuid().ToString('N') + '.trx')), $xml)
    return $bad
}
$bad = Write-Trx (Join-Path $root 'tests/outcomes.txt')
foreach ($e in @(Get-ChildItem -LiteralPath (Join-Path $root 'tests') -Filter 'extra-*.txt' -File | Sort-Object Name)) { $bad += Write-Trx $e.FullName }
if ($bad -gt 0) { exit 1 }
exit 0
'@
# Stub that declares -StageBelowMB and records the value it received for the test stage.
$stubStage = $stub.Replace('[string]$Filter)', '[string]$Filter, [int]$StageBelowMB = -1)').Replace('if ($Stage -ne ''test'') { exit 2 }', 'if ($Stage -ne ''test'') { exit 2 }; [IO.File]::WriteAllText((Join-Path ([IO.Path]::GetTempPath()) ''ryzhuk-verify-stub-stage.txt''), "$StageBelowMB")')
# Repo with main (stub gate) and branch task/X holding the given commits: each item is @{ Msg; Files = @{ rel = text } }.
function New-Repo([string]$name, $commits, [string]$stubText = $stub) {
    $dir = Join-Path $tmp $name
    New-Item -ItemType Directory -Path $dir | Out-Null
    [void](RGit $dir @('init', '-q', '-b', 'main'))
    [void](RGit $dir @('config', 'user.email', 'selftest@example.invalid'))
    [void](RGit $dir @('config', 'user.name', 'selftest'))
    [void](RGit $dir @('config', 'commit.gpgsign', 'false'))
    Put $dir 'scripts/verify.ps1' $stubText
    Put $dir 'README.md' 'base'
    [void](RGit $dir @('add', '-A')); [void](RGit $dir @('commit', '-q', '-m', 'chore: base'))
    [void](RGit $dir @('checkout', '-q', '-b', 'task/X'))
    foreach ($c in $commits) {
        foreach ($k in $c.Files.Keys) { Put $dir $k $c.Files[$k] }
        [void](RGit $dir @('add', '-A')); [void](RGit $dir @('commit', '-q', '-m', $c.Msg))
    }
    return $dir
}
function Test-Commit([string]$outcomes, [bool]$broken = $false, [hashtable]$extra = @{}) {
    $f = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = "namespace T;`npublic class FooTests { [Fact] public void Bar() { } [Fact] public void Baz() { } }`n"; 'tests/outcomes.txt' = $outcomes }
    if ($broken) { $f['tests/BROKEN'] = 'x' }
    foreach ($k in $extra.Keys) { $f[$k] = $extra[$k] }
    return @{ Msg = 'test: foo'; Files = $f }
}
# A test: commit that adds one file per class (each with a [Fact] Bar) plus helper classes without a test method.
function Multi-Commit([string[]]$classes, [string]$outcomes, [string[]]$helpers = @()) {
    $f = @{ 'tests/outcomes.txt' = $outcomes }
    foreach ($c in $classes) { $f["tests/Ryzhuk.Assistant.Tests/$c.cs"] = "namespace T;`npublic class $c { [Fact] public void Bar() { } [Fact] public void Baz() { } }`n" }
    foreach ($c in $helpers) { $f["tests/Ryzhuk.Assistant.Tests/$c.cs"] = "namespace T;`npublic class $c { public void Setup() { } }`n" }
    return @{ Msg = 'test: multi'; Files = $f }
}
function Invoke-Rp([string[]]$a) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = @(& $psExe -NoProfile -File $redProof @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    [pscustomobject]@{ Code = $code; Text = ($out -join "`n"); Lines = $out }
}
function Test-Cleanup([string]$case, [string]$dir, [string]$head) {
    $wt = @(RGit $dir @('worktree', 'list')).Count
    $st = @(RGit $dir @('status', '--porcelain')).Count
    $h = @(RGit $dir @('rev-parse', 'HEAD'))[0]
    Check "cleanup $case" ($wt -eq 1 -and $st -eq 0 -and $h -eq $head) "worktrees=$wt status-lines=$st head-same=$($h -eq $head)"
}
function Head([string]$dir) { return @(RGit $dir @('rev-parse', 'HEAD'))[0] }
function Sha12([string]$d) { return @(RGit $d @("rev-parse", "--short=12", "HEAD"))[0] }
try {
    # 1 assert
    $d = New-Repo 'assert' @(Test-Commit "FooTests.Bar Failed`nFooTests.Baz Failed`n"); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'assert' ($r.Code -eq 0 -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Bar$' -and $r.Lines[-1] -eq 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    $fp = Join-Path ([IO.Path]::GetTempPath()) 'ryzhuk-verify-stub-filter.txt'
    $flt = if (Test-Path -LiteralPath $fp) { [IO.File]::ReadAllText($fp) } else { '(no filter recorded)' }
    Check 'assert filter names the changed class' ($flt -eq 'FullyQualifiedName~.FooTests.') $flt
    Test-Cleanup 'assert' $d $h

    # 2 compile-only
    $d = New-Repo 'compile' @(Test-Commit "FooTests.Bar Failed`n" $true); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'compile-only' ($r.Code -eq 1 -and $r.Text -match ('(?m)^RED-COMPILE ' + (Sha12 $d) + '$') -and $r.Text -match '(?m)^RED-PROOF FAIL' -and $r.Text -notmatch 'RED-ASSERT') "code=$($r.Code) [$($r.Text)]"
    Test-Cleanup 'compile-only' $d $h

    # 3 green, then guard
    $d = New-Repo 'green' @(Test-Commit "FooTests.Bar Passed`nFooTests.Baz Failed`n"); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'green' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Bar$' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'green' $d $h
    $brief = Join-Path $tmp 'brief.md'
    [IO.File]::WriteAllText($brief, "Acceptance`n- 1. regression guard: Bar stays green`n", $utf8)
    $r = Invoke-Rp @('-Repo', $d, '-Brief', $brief)
    Check 'guard' ($r.Code -eq 0 -and $r.Text -match '(?m)^GREEN-GUARD FooTests\.Bar$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Baz$' -and $r.Text -notmatch '(?m)^GREEN ' -and $r.Lines[-1] -eq 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'guard' $d $h

    # 4 no test commit, usage
    $d = New-Repo 'notest' @(@{ Msg = 'feat: code'; Files = @{ 'src/A.cs' = 'class A {}' } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'no-test-commit' ($r.Code -eq 1 -and $r.Text -match '(?m)^NO-TEST-COMMIT') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'no-test-commit' $d $h
    $notRepo = Join-Path $tmp 'plain'; New-Item -ItemType Directory -Path $notRepo | Out-Null
    $r1 = Invoke-Rp @('-Repo', $notRepo)
    $r2 = Invoke-Rp @('-Repo', $d, '-Base', 'no-such-ref')
    $r3 = Invoke-Rp @('-Repo', $d, '-Brief', (Join-Path $tmp 'missing-brief.md'))
    $r4 = Invoke-Rp @()
    Check 'usage' ($r1.Code -eq 2 -and $r2.Code -eq 2 -and $r3.Code -eq 2 -and $r4.Code -eq 2) "codes=$($r1.Code),$($r2.Code),$($r3.Code),$($r4.Code)"
    Test-Cleanup 'usage' $d $h

    # 5 review fixes (PROC1127C round 1)
    # foreign-trx (M1): a trx of another run (same short class in another namespace, extra classes) never decides the outcome
    $d = New-Repo 'foreign' @(Test-Commit "FooTests.Bar Passed`n" $false @{ 'tests/extra-1.txt' = "FooTests.Bar Failed Other`n"; 'tests/extra-2.txt' = "FooTests.Bar Failed T`nZedTests.Zed Failed T`n" }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'foreign-trx' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Bar$' -and $r.Text -notmatch '(?m)^RED-ASSERT ' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'foreign-trx' $d $h

    # ambiguous (M1c): two valid own trx fail closed
    $d = New-Repo 'ambiguous' @(Test-Commit "FooTests.Bar Failed`n" $false @{ 'tests/extra-1.txt' = "FooTests.Bar Failed`n" }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'ambiguous' ($r.Code -eq 1 -and $r.Text -match ('(?m)^NO-RESULTS ' + (Sha12 $d) + ' \(ambiguous: 2 trx\)$') -and $r.Text -notmatch '(?m)^RED-ASSERT ') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'ambiguous' $d $h

    # skipped-class (M2): a changed class with only Skipped results does not hide behind another class that has a RED-ASSERT
    $d = New-Repo 'skipped' @(Multi-Commit @('FooTests', 'BazTests') "FooTests.Bar Failed`nBazTests.Bar Skipped`n"); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'skipped-class' ($r.Code -eq 1 -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Bar$' -and $r.Text -match 'no RED-ASSERT in BazTests' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'skipped-class' $d $h
    # no-results-class (M2): a changed test class without any result fails, a helper class without [Fact] is ignored
    $d = New-Repo 'noclass' @(Multi-Commit @('FooTests', 'BazTests') "FooTests.Bar Failed`n" @('HelperX')); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'no-results-class' ($r.Code -eq 1 -and $r.Text -match '(?m)^NO-RESULTS-CLASS BazTests$' -and $r.Text -notmatch 'NO-RESULTS-CLASS HelperX') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'no-results-class' $d $h

    # old-tests (M3): old Passed tests of a modified class are not GREEN; the new Failed one is the proof
    $oldFile = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old1()`n    {`n    }`n`n    [Fact]`n    public void Old2()`n    {`n    }`n}`n"
    $newFile = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old1()`n    {`n    }`n`n    [Fact]`n    public void Old2()`n    {`n    }`n`n    [Fact]`n    public void New1()`n    {`n    }`n}`n"
    $d = New-Repo 'old' @(@{ Msg = 'feat: old tests'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $oldFile } }, @{ Msg = 'test: new one'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $newFile; 'tests/outcomes.txt' = "FooTests.Old1 Passed`nFooTests.Old2 Passed`nFooTests.New1 Failed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'old-tests' ($r.Code -eq 0 -and $r.Text -match '(?m)^RED-ASSERT FooTests\.New1$' -and $r.Text -match '(?m)^OLD-PASS count=2$' -and $r.Text -notmatch '(?m)^GREEN ' -and $r.Lines[-1] -eq 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'old-tests' $d $h

    # guard-case (L1): wrong capitals, wrong class or a non-unique bare name do not explain a GREEN; the right class does
    $d = New-Repo 'guardcase' @(Test-Commit "FooTests.Bar Passed`nFooTests.Baz Failed`n"); $h = Head $d
    $b1 = Join-Path $tmp 'brief-case.md'; [IO.File]::WriteAllText($b1, "- 1. Regression Guard: Bar stays green`n", $utf8)
    $b2 = Join-Path $tmp 'brief-class.md'; [IO.File]::WriteAllText($b2, "- 1. regression guard: OtherTests.Bar stays green`n", $utf8)
    $b3 = Join-Path $tmp 'brief-right.md'; [IO.File]::WriteAllText($b3, "- 1. regression guard: FooTests.Bar stays green`n", $utf8)
    $r1 = Invoke-Rp @('-Repo', $d, '-Brief', $b1); $r2 = Invoke-Rp @('-Repo', $d, '-Brief', $b2); $r3 = Invoke-Rp @('-Repo', $d, '-Brief', $b3)
    Check 'guard-case' ($r1.Code -eq 1 -and $r1.Text -match '(?m)^GREEN FooTests\.Bar$' -and $r2.Code -eq 1 -and $r2.Text -match '(?m)^GREEN FooTests\.Bar$' -and $r3.Code -eq 0 -and $r3.Text -match '(?m)^GREEN-GUARD FooTests\.Bar$') "codes=$($r1.Code),$($r2.Code),$($r3.Code) [$($r1.Text)] [$($r2.Text)] [$($r3.Text)]"
    Test-Cleanup 'guard-case' $d $h
    $d = New-Repo 'guardbare' @(Multi-Commit @('FooTests', 'QuxTests') "FooTests.Bar Passed`nQuxTests.Bar Passed`nFooTests.Baz Failed`n"); $h = Head $d
    $b4 = Join-Path $tmp 'brief-bare.md'; [IO.File]::WriteAllText($b4, "- 1. regression guard: Bar stays green`n", $utf8)
    $r = Invoke-Rp @('-Repo', $d, '-Brief', $b4)
    Check 'guard-bare-ambiguous' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Bar$' -and $r.Text -match '(?m)^GREEN QuxTests\.Bar$' -and $r.Text -notmatch 'GREEN-GUARD') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'guard-bare' $d $h

    # 7 review fixes (PROC1127C round 2)
    # no-diff-attr (N1): a `-diff` attribute and color.ui=always must not hide the added lines: a new passing test stays GREEN
    $d = New-Repo 'nodiff' @(Test-Commit "FooTests.Bar Passed`nFooTests.Baz Failed`n" $false @{ '.gitattributes' = "*.cs -diff`n" }); $h = Head $d
    [void](RGit $d @('config', 'color.ui', 'always'))
    $r = Invoke-Rp @('-Repo', $d)
    Check 'no-diff-attr' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Bar$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Baz$' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'no-diff-attr' $d $h

    # nested-helper (N2): a nested type before the tests neither hides the class (NO-RESULTS-CLASS) nor steals the added lines
    $nh = "namespace T;`npublic class FooTests`n{`n    private sealed record Row(int A);`n`n    [Fact]`n    public void Old()`n    {`n    }`n"
    $nhNew = "`n    [Fact]`n    public void Red()`n    {`n    }`n}`n"
    $nhWeak = "`n    [Fact]`n    public void Weak()`n    {`n    }`n"
    $d = New-Repo 'nested' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = ($nh + "}`n") } }, @{ Msg = 'test: red'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = ($nh + $nhNew); 'tests/outcomes.txt' = "FooTests.Old Passed`nFooTests.Red Failed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'nested-helper' ($r.Code -eq 0 -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$' -and $r.Text -notmatch 'NO-RESULTS-CLASS' -and $r.Text -notmatch '(?m)^GREEN ' -and $r.Lines[-1] -eq 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'nested-helper' $d $h
    $d = New-Repo 'nestedweak' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = ($nh + "}`n") } }, @{ Msg = 'test: weak'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = ($nh + $nhWeak + $nhNew); 'tests/outcomes.txt' = "FooTests.Old Passed`nFooTests.Weak Passed`nFooTests.Red Failed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'nested-helper-weak' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Weak$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$' -and $r.Text -notmatch '(?m)^GREEN FooTests\.Old$' -and $r.Text -notmatch 'NO-RESULTS-CLASS') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'nested-helper-weak' $d $h

    # lone-cr (R3-1): a lone CR in an unchanged comment shifts PowerShell line numbers against the VCS hunks: a new passing test stays GREEN
    $crc = "    // a`r// b`r// c`r// d`r// e`n"
    $arr = "    private static void Arrange()`n    {`n        int a = 1;`n        int b = 2;`n        int c = 3;`n        int d = 4;`n    }`n"
    $lcOld = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old()`n    {`n    }`n" + $crc + $arr + "}`n"
    $lcNew = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Red() { Assert.True(false); }`n    [Fact]`n    public void Old()`n    {`n    }`n" + $crc + $arr + "    [Fact] public void Weak() => Assert.True(true);`n}`n"
    $d = New-Repo 'lonecr' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $lcOld } }, @{ Msg = 'test: weak'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $lcNew; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`nFooTests.Weak Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'lone-cr' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Weak$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'lone-cr' $d $h

    # verbatim-braces (R3-2): braces inside a multi-line verbatim string must not move method extents (file not analysable: fail closed)
    $vbOld = "namespace T;`npublic class FooTests`n{`n    private static void Json()`n    {`n        var s = @`"`n{`";`n    }`n`n    [Fact(Skip = `"later`")]`n    public void Weak() => Assert.True(true);`n}`n"
    $vbNew = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Red() { Assert.True(false); }`n    private static void Json()`n    {`n        var s = @`"`n{`";`n    }`n`n    [Fact]`n    public void Weak() => Assert.True(true);`n}`n"
    $d = New-Repo 'verbatim' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $vbOld } }, @{ Msg = 'test: unskip'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $vbNew; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Weak Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'verbatim-braces' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Weak$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'verbatim-braces' $d $h
    # the common JSON shape: an assert added after the literal to an old passing test is not dropped
    $vjOld = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old()`n    {`n        var json = @`"{`n  `"`"a`"`": 1`n}`";`n        Assert.NotNull(json);`n    }`n}`n"
    $vjNew = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Red() { Assert.True(false); }`n    [Fact]`n    public void Old()`n    {`n        var json = @`"{`n  `"`"a`"`": 1`n}`";`n        Assert.NotNull(json);`n        Assert.Contains(`"a`", json);`n    }`n}`n"
    $d = New-Repo 'verbjson' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $vjOld } }, @{ Msg = 'test: assert'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $vjNew; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'verbatim-json' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Old$' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'verbatim-json' $d $h

    # p5-repeat (R4-1): lone CRs above a block-comment copy of the new test must not let a shifted line match: the new passing test stays GREEN
    $jn = { param([string[]]$l) return (($l -join "`n") + "`n") }
    $p5cr = '    // a' + "`r" + '// b' + "`r" + '// c' + "`r" + '// d' + "`r" + '// e'
    $p5arr = @('    private static void Arrange()', '    {', '        /*', '    [Fact]', '    public void Weak() => Assert.True(true);', '        */', '    }')
    $p5Old = & $jn (@('namespace T;', 'public class FooTests', '{', $p5cr) + $p5arr + @('}'))
    $p5New = & $jn (@('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', $p5cr) + $p5arr + @('    [Fact]', '    public void Weak() => Assert.True(true);', '}'))
    $d = New-Repo 'p5' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p5Old } }, @{ Msg = 'test: weak'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p5New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Weak Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p5-repeat' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Weak$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$' -and $r.Text -notmatch 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p5-repeat' $d $h

    # p6-interp-hole (R4-2): an interpolated string whose hole spans lines leaves a string open at end of line: file not analysable, the added assert is not dropped
    $p6Old = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Old()', '    {', '        var s = $"{', '            1}";', '        Assert.NotNull(s);', '    }', '}')
    $p6New = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '    [Fact]', '    public void Old()', '    {', '        var s = $"{', '            1}";', '        Assert.NotNull(s);', '        Assert.Contains("1", s);', '    }', '}')
    $d = New-Repo 'p6' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p6Old } }, @{ Msg = 'test: assert'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p6New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p6-interp-hole' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Old$' -and $r.Text -notmatch 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p6-interp-hole' $d $h

    # p7-interp-helper (R4-2): two multi-line holes hide a real closing brace of a helper: the un-skipped test must not be credited to the helper
    $p7h = @('    private static void Arrange()', '    {', '        if (true) {', '        var s = $"{', '            1}{', '            2}"; } }', '')
    $p7Old = & $jn (@('namespace T;', 'public class FooTests', '{') + $p7h + @('    [Fact(Skip = "later")]', '    public void Weak() => Assert.True(true);', '}'))
    $p7New = & $jn (@('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }') + $p7h + @('    [Fact]', '    public void Weak() => Assert.True(true);', '}'))
    $d = New-Repo 'p7' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p7Old } }, @{ Msg = 'test: unskip'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p7New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Weak Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p7-interp-helper' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^GREEN FooTests\.Weak$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p7-interp-helper' $d $h

    # modified-attr (P4): the `-diff` attribute and color.ui=always on an EXISTING modified file must not hide the added lines
    $maOld = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old()`n    {`n    }`n}`n"
    $maNew = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old()`n    {`n    }`n`n    [Fact]`n    public void Weak()`n    {`n    }`n`n    [Fact]`n    public void Red()`n    {`n        Assert.True(false);`n    }`n}`n"
    $d = New-Repo 'modattr' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $maOld; '.gitattributes' = "*.cs -diff`n" } }, @{ Msg = 'test: weak'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $maNew; 'tests/outcomes.txt' = "FooTests.Old Passed`nFooTests.Weak Passed`nFooTests.Red Failed`n" } }); $h = Head $d
    [void](RGit $d @('config', 'color.ui', 'always'))
    $r = Invoke-Rp @('-Repo', $d)
    Check 'modified-attr' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Weak$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$' -and $r.Text -notmatch '(?m)^GREEN FooTests\.Old$' -and $r.Text -match '(?m)^RED-PROOF FAIL') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'modified-attr' $d $h

    # collection-line (N3): a `[` line inside a method body belongs to that method, not to the next one
    $cOld = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old()`n    {`n    }`n}`n"
    $cNew = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void New()`n    {`n        int[] xs =`n        [`n            1,`n        ];`n    }`n`n    [Fact]`n    public void Old()`n    {`n    }`n}`n"
    $d = New-Repo 'collection' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $cOld } }, @{ Msg = 'test: new'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $cNew; 'tests/outcomes.txt' = "FooTests.New Failed`nFooTests.Old Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'collection-line' ($r.Code -eq 0 -and $r.Text -match '(?m)^RED-ASSERT FooTests\.New$' -and $r.Text -notmatch '(?m)^GREEN ' -and $r.Text -match '(?m)^OLD-PASS count=1$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'collection-line' $d $h
    # symmetric: a change made only of `[` lines inside an old test counts for that test, not for the next one
    $sOld = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old()`n    {`n        int a = 1;`n    }`n`n    [Fact]`n    public void Next()`n    {`n    }`n}`n"
    $sNew = "namespace T;`npublic class FooTests`n{`n    [Fact]`n    public void Old()`n    {`n        int a = 1;`n        int[] xs =`n        [`n            1,`n        ];`n    }`n`n    [Fact]`n    public void Next()`n    {`n    }`n}`n"
    $d = New-Repo 'collectionsym' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $sOld } }, @{ Msg = 'test: edit'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $sNew; 'tests/outcomes.txt' = "FooTests.Old Passed`nFooTests.Next Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'collection-line-symmetric' ($r.Code -eq 1 -and $r.Text -match '(?m)^GREEN FooTests\.Old$' -and $r.Text -notmatch '(?m)^GREEN FooTests\.Next$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'collection-line-symmetric' $d $h

    # stage-flag (N4): a verify.ps1 that declares -StageBelowMB receives 0 (one trx); one that does not declare it gets no such argument (the other cases)
    $d = New-Repo 'stageflag' @(Test-Commit "FooTests.Bar Failed`nFooTests.Baz Failed`n") $stubStage; $h = Head $d
    $sp = Join-Path ([IO.Path]::GetTempPath()) 'ryzhuk-verify-stub-stage.txt'
    if (Test-Path -LiteralPath $sp) { Remove-Item -LiteralPath $sp -Force }
    $r = Invoke-Rp @('-Repo', $d)
    $sv = if (Test-Path -LiteralPath $sp) { [IO.File]::ReadAllText($sp) } else { '(not recorded)' }
    Check 'stage-flag' ($r.Code -eq 0 -and $sv -eq '0') "code=$($r.Code) stageBelowMB=[$sv] $($r.Text)"
    Test-Cleanup 'stage-flag' $d $h

    # undeclared-trx (N5): a trx naming a method the changed files do not declare is another run's: discarded
    $d = New-Repo 'undeclared' @(Test-Commit "FooTests.Bar Failed`nFooTests.Ghost Failed`n"); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'undeclared-trx' ($r.Code -eq 1 -and $r.Text -match ('(?m)^NO-RESULTS ' + (Sha12 $d) + '$') -and $r.Text -notmatch '(?m)^RED-ASSERT ') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'undeclared-trx' $d $h

    # p8-diff-cr (R5-1): a lone CR in a line REMOVED from the parent (not in the commit blob) forges a hunk header in a piped diff: the new passing test stays GREEN
    $p8Arr = @('    private static void Arrange()', '    {', '        /*', '    [Fact]', '    public void Weak() => Assert.True(true);', '        */', '    }')
    $p8Rm = '    /* x' + "`r" + '@@ -1 +9,2 @@ */'
    $p8Old = & $jn (@('namespace T;', 'public class FooTests', '{') + $p8Arr + @($p8Rm, '}'))
    $p8New = & $jn (@('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }') + $p8Arr + @('    [Fact]', '    public void Weak() => Assert.True(true);', '}'))
    $d = New-Repo 'p8' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p8Old } }, @{ Msg = 'test: weak'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p8New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Weak Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p8-diff-cr' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^UNPARSED ' -and $r.Text -match '(?m)^GREEN FooTests\.Weak$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p8-diff-cr' $d $h

    # p9-raw-hole (R5-2): a raw interpolated string with a nested verbatim literal in the hole: the file is not analysable, the assert added to an old test is not dropped
    $p9Line = '        var s = $"""{@"x"""}"""; // """'
    $p9Old = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Old()', '    {', $p9Line, '        Assert.NotNull(s);', '    }', '}')
    $p9New = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '    [Fact]', '    public void Old()', '    {', $p9Line, '        Assert.NotNull(s);', '        Assert.Contains("x", s);', '    }', '}')
    $d = New-Repo 'p9' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p9Old } }, @{ Msg = 'test: assert'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $p9New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p9-raw-hole' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^UNPARSED ' -and $r.Text -match '(?m)^GREEN FooTests\.Old$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.Red$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p9-raw-hole' $d $h

    # unparsed-all-results (real defect, 3e2e08c shape): a `}` inside a multi-line raw string ends the class extent early, so two tests look undeclared; every result of the class must still count (UNPARSED, no NO-RESULTS)
    $uaOld = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Old1()', '    {', '        var s = """', '            }', '            """;', '    }', '', '    [Fact]', '    public void Old2()', '    {', '    }', '}')
    $uaNew = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Old1()', '    {', '        var s = """', '            }', '            """;', '    }', '', '    [Fact]', '    public void Old2()', '    {', '    }', '', '    [Fact]', '    public void New1()', '    {', '    }', '}')
    $d = New-Repo 'unparsedall' @(@{ Msg = 'feat: old'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $uaOld } }, @{ Msg = 'test: new'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/FooTests.cs' = $uaNew; 'tests/outcomes.txt' = "FooTests.Old1 Passed`nFooTests.Old2 Passed`nFooTests.New1 Failed`n" } }); $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'unparsed-all-results' ($r.Code -eq 1 -and $r.Text -match '(?m)^UNPARSED tests\?Ryzhuk\.Assistant\.Tests\?FooTests\.cs$' -and $r.Text -match '(?m)^RED-ASSERT FooTests\.New1$' -and $r.Text -match '(?m)^GREEN FooTests\.Old1$' -and $r.Text -match '(?m)^GREEN FooTests\.Old2$' -and $r.Text -notmatch 'NO-RESULTS' -and $r.Text -notmatch 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'unparsed-all-results' $d $h

    # round 6 stub: like $stub but only the results whose Namespace.Class.Method contains a -Filter term are written (as the real test runner does)
    $stubFilter = $stub.Replace('if ($p.Count -gt 2) { $ns = $p[2] }', 'if ($p.Count -gt 2) { $ns = $p[2] }; $hit = $false; foreach ($t in @($Filter -split ''\|'' | ForEach-Object { $_ -replace ''^FullyQualifiedName~'', '''' })) { if ("$ns.$c.$m".Contains($t)) { $hit = $true } }; if (-not $hit) { continue }')
    $ft = 'tests/Ryzhuk.Assistant.Tests/FooTests.cs'

    # p10-hidden-class (R6-1): a multi-line verbatim string holding /* desyncs the lexer; BarTests (a new passing test) is never filtered, never run
    $p10 = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '    private const string S = @"', '/*', '";', '}', 'public class BarTests', '{', '    [Fact]', '    public void Weak() => Assert.True(true);', '}')
    $d = New-Repo 'p10' @(@{ Msg = 'test: hidden'; Files = @{ $ft = $p10; 'tests/outcomes.txt' = "FooTests.Red Failed`nBarTests.Weak Passed`n" } }) $stubFilter; $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p10-hidden-class' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^UNPARSED ' -and ($r.Text -match '(?m)^MISSING-TESTS [0-9a-f]{12} expected>=2 got 1$' -or $r.Text -match '(?m)^GREEN BarTests\.Weak$')) "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p10-hidden-class' $d $h

    # p11-attr-class (R6-1): an attribute on the class line defeats the type regex of a parsed file; the raw attribute count exposes the missing test
    $p11 = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '}', '[System.Serializable] public class BarTests', '{', '    [Fact]', '    public void Weak() => Assert.True(true);', '}')
    $d = New-Repo 'p11' @(@{ Msg = 'test: attr'; Files = @{ $ft = $p11; 'tests/outcomes.txt' = "FooTests.Red Failed`nBarTests.Weak Passed`n" } }) $stubFilter; $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p11-attr-class' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^MISSING-TESTS [0-9a-f]{12} expected>=2 got 1$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p11-attr-class' $d $h

    # p12-ifdef (R6-2): a } inside a skipped #if section closes the extent of Old early; the assert added after it must not be dropped
    $p12Old = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Old()', '    {', '#if NEVER', '    }', '#endif', '        Assert.True(true);', '    }', '}')
    $p12New = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '    [Fact]', '    public void Old()', '    {', '#if NEVER', '    }', '#endif', '        Assert.True(true);', '        Assert.NotNull(new object());', '    }', '}')
    $d = New-Repo 'p12' @(@{ Msg = 'feat: old'; Files = @{ $ft = $p12Old } }, @{ Msg = 'test: ifdef'; Files = @{ $ft = $p12New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`n" } }) $stubFilter; $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p12-ifdef' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^UNPARSED ' -and $r.Text -match '(?m)^GREEN FooTests\.Old$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p12-ifdef' $d $h

    # p13-interhunk (R6-3): repo config diff.interHunkContext fuses -U0 hunks and shifts the line numbers of later added lines onto an identical helper line
    $p13Fill = @(1..12 | ForEach-Object { "    private static void F$_() { }" })
    $p13Old = & $jn (@('namespace T;', 'public class FooTests', '{', '    private static void Helper()', '    {', '        Assert.NotNull(new object());', '    }', '    [Fact]', '    public void Old()', '    {', '        Assert.True(true);', '    }') + $p13Fill + @('}'))
    $p13New = & $jn (@('namespace T;', 'public class FooTests', '{', '    private static void Helper()', '    {', '        System.GC.KeepAlive(new object());', '        Assert.NotNull(new object());', '    }', '    [Fact]', '    public void Old()', '    {', '        Assert.True(true);', '        Assert.NotNull(new object());', '    }') + $p13Fill + @('    [Fact]', '    public void Red() { Assert.True(false); }', '}'))
    $d = New-Repo 'p13' @(@{ Msg = 'feat: old'; Files = @{ $ft = $p13Old } }, @{ Msg = 'test: interhunk'; Files = @{ $ft = $p13New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`n" } }) $stubFilter; $h = Head $d
    [void](RGit $d @('config', 'diff.interHunkContext', '7'))
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p13-interhunk' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^GREEN FooTests\.Old$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p13-interhunk' $d $h

    # p14-only-hidden (R7-1): the hidden class is alone in its own test: commit; NO-TEST-CLASS must not skip the raw attribute count
    $p14Foo = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '}')
    $p14Bar = & $jn @('namespace T;', '[System.Serializable] public class BarTests', '{', '    [Fact]', '    public void Weak() => Assert.True(true);', '}')
    $d = New-Repo 'p14' @(@{ Msg = 'test: red'; Files = @{ $ft = $p14Foo; 'tests/outcomes.txt' = "FooTests.Red Failed`nBarTests.Weak Passed`n" } }, @{ Msg = 'test: weak'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/BarTests.cs' = $p14Bar } }) $stubFilter; $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p14-only-hidden' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^MISSING-TESTS [0-9a-f]{12} expected>=1 got 0$') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p14-only-hidden' $d $h

    # p15-attr-list (R7-1): [Trait("k","v"), Fact] (also [method: Fact], global::Xunit.Fact, an alias, a subclass) is counted in the raw text
    $p15Head = @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '}', '[System.Serializable] public class BarTests', '{')
    $p15Tail = @('    public void Weak() => Assert.True(true);', '}')
    $p15Forms = @('    [Trait("k", "v"), Fact]', '    [method: Fact]', '    [global::Xunit.Fact]')
    $p15i = 0
    foreach ($form in $p15Forms) {
        $p15i++
        $p15 = & $jn ($p15Head + @($form) + $p15Tail)
        $d = New-Repo "p15f$p15i" @(@{ Msg = 'test: attr'; Files = @{ $ft = $p15; 'tests/outcomes.txt' = "FooTests.Red Failed`nBarTests.Weak Passed`n" } }) $stubFilter; $h = Head $d
        $r = Invoke-Rp @('-Repo', $d)
        Check "p15-attr-list form $p15i" ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^MISSING-TESTS [0-9a-f]{12} expected>=2 got 1$') "code=$($r.Code) $($r.Text)"
        Test-Cleanup "p15-attr-list form $p15i" $d $h
    }
    $p15Extra = @('using MyFact = Xunit.FactAttribute;', 'public sealed class MyFactAttribute : Xunit.FactAttribute { }')
    $p15j = 0
    foreach ($ex in $p15Extra) {
        $p15j++
        $p15 = & $jn @('namespace T;', $ex, 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '}')
        $d = New-Repo "p15x$p15j" @(@{ Msg = 'test: alias'; Files = @{ $ft = $p15; 'tests/outcomes.txt' = "FooTests.Red Failed`n" } }) $stubFilter; $h = Head $d
        $r = Invoke-Rp @('-Repo', $d)
        Check "p15-attr-list alias or subclass $p15j" ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^MISSING-TESTS [0-9a-f]{12} .*\(alias or subclass\)$') "code=$($r.Code) $($r.Text)"
        Test-Cleanup "p15-attr-list alias or subclass $p15j" $d $h
    }

    # p16-region-comment (R7-2): the compiler takes the rest of a #region line as text; the lexer would open a comment there and hide the #if
    $p16Old = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Old()', '    {', '#region /*', '#if NEVER', '*/', '    }', '#endif', '#endregion', '        Assert.True(true);', '    }', '}')
    $p16New = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '    [Fact]', '    public void Old()', '    {', '#region /*', '#if NEVER', '*/', '    }', '#endif', '#endregion', '        Assert.True(true);', '        Assert.NotNull(new object());', '    }', '}')
    $d = New-Repo 'p16' @(@{ Msg = 'feat: old'; Files = @{ $ft = $p16Old } }, @{ Msg = 'test: region'; Files = @{ $ft = $p16New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`n" } }) $stubFilter; $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p16-region-comment' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^UNPARSED ') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p16-region-comment' $d $h

    # p17-unicode-newline (R7-2): U+2028 is a C# line terminator, not an LF: the file is not analysable
    $ls = [string][char]0x2028
    $p17Old = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Old()', '    {', ('        Assert.True(true);' + $ls + '#if NEVER'), '    }', '#endif', '        Assert.True(true);', '    }', '}')
    $p17New = & $jn @('namespace T;', 'public class FooTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '    [Fact]', '    public void Old()', '    {', ('        Assert.True(true);' + $ls + '#if NEVER'), '    }', '#endif', '        Assert.True(true);', '        Assert.NotNull(new object());', '    }', '}')
    $d = New-Repo 'p17' @(@{ Msg = 'feat: old'; Files = @{ $ft = $p17Old } }, @{ Msg = 'test: nl'; Files = @{ $ft = $p17New; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Old Passed`n" } }) $stubFilter; $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p17-unicode-newline' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK' -and $r.Text -match '(?m)^UNPARSED ') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p17-unicode-newline' $d $h

    # p18-inherited-skip (R7-1): a NotExecuted result inherited from an unchanged base class must not offset a hidden class in the count
    $p18Base = & $jn @('namespace T;', 'public abstract class BaseTests', '{', '    [Fact(Skip = "later")]', '    public void Pending() { }', '}')
    $p18 = & $jn @('namespace T;', '// note """', 'public class FooTests : BaseTests', '{', '    [Fact]', '    public void Red() { Assert.True(false); }', '}', 'public class', '    BarTests', '{', '    [Fact]', '    public void Weak() => Assert.True(true);', '}')
    $d = New-Repo 'p18' @(@{ Msg = 'feat: base'; Files = @{ 'tests/Ryzhuk.Assistant.Tests/BaseTests.cs' = $p18Base } }, @{ Msg = 'test: inherited'; Files = @{ $ft = $p18; 'tests/outcomes.txt' = "FooTests.Red Failed`nFooTests.Pending NotExecuted`nBarTests.Weak Passed`n" } }) $stubFilter; $h = Head $d
    $r = Invoke-Rp @('-Repo', $d)
    Check 'p18-inherited-skip' ($r.Code -eq 1 -and $r.Text -notmatch 'RED-PROOF OK') "code=$($r.Code) $($r.Text)"
    Test-Cleanup 'p18-inherited-skip' $d $h

    # 6 review-pack: with the switch the pack has the section, without it does not
    $d = New-Repo 'pack' @(Test-Commit "FooTests.Bar Failed`nFooTests.Baz Failed`n"); $h = Head $d
    $outOn = Join-Path $tmp 'out-on'; $outOff = Join-Path $tmp 'out-off'
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $null = & $psExe -NoProfile -File $reviewPack -Id X -Branch task/X -Repo $d -Out $outOn -RedProof 2>&1; $c1 = $LASTEXITCODE
    $null = & $psExe -NoProfile -File $reviewPack -Id X -Branch task/X -Repo $d -Out $outOff 2>&1; $c2 = $LASTEXITCODE
    $ErrorActionPreference = $prev
    $on = if (Test-Path (Join-Path $outOn 'review-X.md')) { [IO.File]::ReadAllText((Join-Path $outOn 'review-X.md'), $utf8) } else { '' }
    $off = if (Test-Path (Join-Path $outOff 'review-X.md')) { [IO.File]::ReadAllText((Join-Path $outOff 'review-X.md'), $utf8) } else { '' }
    Check 'review-pack' ($c1 -eq 0 -and $c2 -eq 0 -and $on -match '(?m)^## Red proof \(scripts/red-proof\.ps1, exit 0\)' -and $on -match '(?m)^RED-ASSERT FooTests\.Bar$' -and $off.Length -gt 0 -and $off -notmatch '## Red proof') "codes=$c1,$c2 on-len=$($on.Length) off-len=$($off.Length)"
    Test-Cleanup 'review-pack' $d $h
}
finally {
    foreach ($f in @(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter 'ryzhuk-verify-stub-*' -File -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue }
    if ($tmp.StartsWith([IO.Path]::GetTempPath(), [StringComparison]::OrdinalIgnoreCase)) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fail -gt 0) { Write-Output "FAILED: $($script:fail) case(s)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
