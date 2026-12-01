# Self-test for guard-tests.ps1: PreToolUse Edit|Write blocker for weakened tests. Prints PASS/FAIL, exit 1 on any FAIL.
$hook = Join-Path $PSScriptRoot 'guard-tests.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-guard-tests-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:bad = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string]$raw, [hashtable]$envs = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', "-NoProfile -File `"$hook`""
    $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardOutput = $true
    $null = $psi.EnvironmentVariables.Remove('RZ_ALLOW_TEST_EDIT')
    foreach ($k in $envs.Keys) { $psi.EnvironmentVariables[$k] = $envs[$k] }
    $p = [System.Diagnostics.Process]::Start($psi)
    $b = (New-Object System.Text.UTF8Encoding($false)).GetBytes($raw)
    $p.StandardInput.BaseStream.Write($b, 0, $b.Length); $p.StandardInput.Close()
    $err = $p.StandardError.ReadToEnd(); $null = $p.StandardOutput.ReadToEnd(); $p.WaitForExit()
    [pscustomobject]@{ Code = $p.ExitCode; Text = $err.Trim() }
}
function Edit([string]$file, [string]$old, [string]$new, [hashtable]$envs = @{}) {
    Run (@{ tool_name = 'Edit'; tool_input = @{ file_path = $file; old_string = $old; new_string = $new } } | ConvertTo-Json -Compress) $envs
}
function WriteFile([string]$file, [string]$content) {
    Run (@{ tool_name = 'Write'; tool_input = @{ file_path = $file; content = $content } } | ConvertTo-Json -Compress)
}
try {
    $tdir = Join-Path $tmp 'tests/Ryzhuk.X.Tests'
    New-Item -ItemType Directory -Force -Path $tdir | Out-Null
    $existing = Join-Path $tdir 'FooTests.cs'
    [IO.File]::WriteAllText($existing, "class FooTests { }`n")
    $fact = "[Fact]`npublic void A() { Assert.Equal(1, 1); Assert.True(true); }"
    $r = Edit $existing $fact "public void A() { Assert.Equal(1, 1); Assert.True(true); }"
    Check 'deleting a [Fact] blocks (exit 2, message on stderr)' ($r.Code -eq 2 -and $r.Text) "exit=$($r.Code)"
    $r = Edit $existing "Assert.Equal(1, 1); Assert.True(true);" "Assert.Equal(1, 1);"
    Check 'fewer Assert. calls blocks' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Edit $existing '[Fact]' '[Fact(Skip = "later")]'
    Check 'adding Skip blocks' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Edit $existing 'int x = 1;' "#if false`nint x = 1;`n#endif"
    Check 'adding #if false blocks' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Edit $existing "[Theory]`n[InlineData(1)]" "[InlineData(1)]"
    Check 'deleting a [Theory] blocks' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Edit $existing $fact "[Fact]`npublic void Renamed() { var v = 1; Assert.Equal(1, v); Assert.True(true); }"
    Check 'refactoring that keeps the counts passes' ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    $r = Edit $existing 'int a;' "[Fact]`npublic void More() { Assert.True(true); }"
    Check 'adding tests passes' ($r.Code -eq 0) "exit=$($r.Code)"
    $r = Edit $existing $fact 'class Gone {}' @{ RZ_ALLOW_TEST_EDIT = '1' }
    Check 'RZ_ALLOW_TEST_EDIT=1 lets a weakening edit pass' ($r.Code -eq 0) "exit=$($r.Code)"
    $r = Edit $existing $fact 'class Gone {}' @{ RZ_ALLOW_TEST_EDIT = '0' }
    Check 'RZ_ALLOW_TEST_EDIT=0 does not' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = Edit (Join-Path $tmp 'src/Foo.cs') $fact 'class Gone {}'
    Check 'file outside tests/ is not this hook''s business' ($r.Code -eq 0) "exit=$($r.Code)"
    $r = WriteFile (Join-Path $tdir 'NewTests.cs') '[Fact] public void A() { Assert.True(true); }'
    Check 'Write of a NEW test file passes' ($r.Code -eq 0) "exit=$($r.Code)"
    [IO.File]::WriteAllText($existing, "[Fact] public void A() { Assert.True(true); Assert.True(true); }`n")
    $r = WriteFile $existing 'class FooTests { }'
    Check 'Write replacing an existing test file with fewer tests blocks' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = WriteFile $existing '[Fact] public void A() { Assert.True(true); Assert.True(true); Assert.True(true); }'
    Check 'Write replacing with equal-or-more passes' ($r.Code -eq 0) "exit=$($r.Code)"
    # ORDINE2A: MultiEdit (edits[]) gets the same decision as the equivalent Edit
    function MultiEdit([string]$file, [string]$old, [string]$new) {
        Run (@{ tool_name = 'MultiEdit'; tool_input = @{ file_path = $file; edits = @(@{ old_string = $old; new_string = $new }) } } | ConvertTo-Json -Compress -Depth 5)
    }
    $r = MultiEdit $existing '[Fact]' '[Fact(Skip = "later")]'
    Check 'MultiEdit adding Skip blocks like Edit' ($r.Code -eq 2) "exit=$($r.Code)"
    $r = MultiEdit $existing 'Assert.True(true); Assert.True(true);' 'Assert.True(true); Assert.True(true); Assert.True(true);'
    Check 'MultiEdit adding an assert passes like Edit' ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    # ORDINE2AT: NotebookEdit targets notebook_path and never a .cs file; this hook allows it without touching the test
    $r = Run (@{ tool_name = 'NotebookEdit'; tool_input = @{ notebook_path = $existing; new_source = 'x' } } | ConvertTo-Json -Compress)
    Check 'NotebookEdit payload is not this hook''s business (exit 0)' ($r.Code -eq 0) "exit=$($r.Code)"
    $r = Run 'not json {'
    Check 'unreadable payload does not trap the agent (exit 0)' ($r.Code -eq 0) "exit=$($r.Code)"
    $r = Run ''
    Check 'empty payload exits 0' ($r.Code -eq 0) "exit=$($r.Code)"
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:bad) { Write-Output "SELFTEST FAIL ($script:bad)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
