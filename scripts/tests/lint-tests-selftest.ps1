<#
.SYNOPSIS
  Self-test of scripts/lint-tests.ps1 (raw audit-count rule + TOOLS1 rules: raw read of the live audit log, File.Delete
  followed by Directory.CreateDirectory of the same path) on fixture .cs files under a throwaway %TEMP% dir (non-ASCII
  path). The production default invocation reads the real tests/ (read-only). Prints PASS/FAIL per case, exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$target = Join-Path $scripts 'lint-tests.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-lint-tests-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$testsDir = Join-Path $tmp 'tests-città'
$proj = Join-Path $testsDir 'Proj'
$allow = Join-Path $tmp 'allow.txt'
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$hostExe = $null
foreach ($c in @((Join-Path $PSHOME 'powershell.exe'), (Join-Path $PSHOME 'pwsh.exe'), (Join-Path $PSHOME 'pwsh'))) {
    if (-not $hostExe -and (Test-Path -LiteralPath $c)) { $hostExe = $c }
}
if (-not $hostExe) { Write-Output 'FAIL no PowerShell host found'; exit 1 }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& $hostExe -NoProfile -File $target @a 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n"); Lines = $o }
}
function Cs([string]$name, [string[]]$lines, [string]$eol = "`n", [bool]$bom = $false) {
    [IO.File]::WriteAllText((Join-Path $proj $name), (($lines -join $eol) + $eol), (New-Object System.Text.UTF8Encoding($bom)))
}
function Flagged($r, [string]$fileLine) { return ($r.Text -match ('(?m)^  Proj/' + [regex]::Escape($fileLine) + ': ')) }

try {
    New-Item -ItemType Directory -Force -Path $proj | Out-Null
    Cs 'Raw.cs' @(
        'class Raw {',
        '    var a = File.ReadAllText(_host.AuditLogPath);',
        '    var b = File.ReadAllLines(Path.Combine(dir, "audit.jsonl"));',
        '    foreach (var l in File.ReadLines(AuditLogPath)) { }',
        '    var c = TestDirectories.ReadSharedText(_host.AuditLogPath);',
        '    var d = File.ReadAllText(Path.Combine(dir, "audit.json"));',
        '    Assert.True(File.Exists(AuditLogPath)); var e = File.ReadAllText(settingsPath);',
        '    var f = File.ReadAllText(_host.AuditLogPath);',
        '    var g = File.ReadAllText(Path.Combine(dir, "allowed-audit.jsonl"));',
        '}')
    Cs 'Replace.cs' @(
        'class Replace {',
        '    File.Delete(auditPath);',
        '    Directory.CreateDirectory(auditPath);',
        '    File.Delete(Path.Combine(_root, "audit.jsonl"));',
        '',
        '    _ = Directory.CreateDirectory(Path.Combine(_root, "audit.jsonl"));',
        '    File.Delete(Path.Combine(_workTree, "gone.txt"));',
        '    Directory.CreateDirectory(Path.Combine(_workTree, "sub", "deep"));',
        '    File.Delete(other);',
        '    Touch();',
        '    Directory.CreateDirectory(other);',
        '    File.Delete(allowedPath);',
        '    Directory.CreateDirectory(allowedPath);',
        '    File.Delete(last);',
        '}')
    Cs 'Crlf.cs' @('class Crlf {', '    // città', '    File.Delete(p);', '    Directory.CreateDirectory(p);', '    var t = File.ReadAllText(AuditLogPath);', '}') "`r`n" $true
    Cs 'Hostile.cs' @(('// ' + ('x' * 100000)), ("var n = 1;" + [char]0 + " // nul"), '    var h = File.ReadAllText(_host.AuditLogPath);', '    var h = File.ReadAllText(_host.AuditLogPath);', '    Assert.Equal(3, _audit.ReadAll().Count);')
    Cs 'Pool.cs' @(
        'class Pool {',
        '    var a = new SqliteConnection("Data Source=x.db");',
        '    var b = new SqliteConnection("Data Source=x.db;Pooling=False");',
        '    var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = p, POOLING =  FALSE }.ToString());',
        '    var d = new SqliteConnection(cs);',
        '    var e = new SqliteConnection(allowedCs);',
        '    using (var f = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = p }.ToString()))',
        '    {',
        '        var g = 1; var h = "Pooling = false";',
        '    }',
        '    var i = new SqliteConnection(',
        '        new SqliteConnectionStringBuilder { DataSource = p, Pooling = false }.ToString());',
        '    // var j = new SqliteConnection("Data Source=x.db");',
        '    var k = new SqliteConnection(cs); // Pooling = false',
        '    var l = SqliteConnectionFactory.Open(cs);',
        '    var n = new SqliteConnection("Data Source=x.db;Pooling=true");',
        '    var o = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = p,',
        '        Pooling = true }.ToString()); var q = "Pooling = false";',
        '    var z = new SqliteConnection(')
    Cs 'Pool2.cs' @(
        'class Pool2 {',
        '    var a = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=x.db");',
        '    var b = new global::Microsoft.Data.Sqlite.SqliteConnection("Data Source=x.db");',
        '    var c = new SqliteConnection',
        '        ("Data Source=x.db");',
        '    var d = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = p, Pooling = false }.ToString());',
        '    var e = new global::Microsoft.Data.Sqlite.SqliteConnection("Data Source=x.db;Pooling=False");',
        '    var f = new SqliteConnection',
        '        ("Data Source=x.db;Pooling=False");',
        '    var g = new SqliteConnection("Data Source=a(b.db");',
        '    var p1 = "Pooling = false"; M());',
        '    var j = new SqliteConnection(@"Data Source=a(""b.db");',
        '    var p2 = "Pooling = false"; M());',
        '    var m = new SqliteConnection(path + ''('');',
        '    var p3 = "Pooling = false"; M());',
        '    var r = new SqliteConnection("""Data Source=a(b.db""");',
        '    var p4 = "Pooling = false"; M());',
        '}')
    [IO.File]::WriteAllText($allow, (@(
                '# comment',
                'Proj/Raw.cs :: var g = File.ReadAllText(Path.Combine(dir, "allowed-audit.jsonl")); :: fixture reason',
                'Proj/Replace.cs :: File.Delete(allowedPath); :: fixture reason',
                'Proj/Replace.cs :: File.Delete(allowedPath); :: duplicate entry',
                'Proj/Pool.cs :: var e = new SqliteConnection(allowedCs); :: fixture reason',
                'Proj/Raw.cs :: var f = File.ReadAllText(_host.AuditLogPath);') -join "`n"), $utf8)

    $r = Run @('-TestsDir', $testsDir, '-AllowFile', $allow, '-MaxLines', '100')
    Check 'lint_fail_exit_1' ($r.Code -eq 1 -and $r.Lines.Count -gt 0 -and $r.Lines[0] -like 'LINT FAIL*') "code $($r.Code): $($r.Text)"
    Check 'rawread_hit_readalltext_auditlogpath' (Flagged $r 'Raw.cs:2') $r.Text
    Check 'rawread_hit_readalllines_audit_jsonl' (Flagged $r 'Raw.cs:3') $r.Text
    Check 'rawread_hit_readlines' (Flagged $r 'Raw.cs:4') $r.Text
    Check 'rawread_nearmiss_shared_helper' (-not (Flagged $r 'Raw.cs:5')) $r.Text
    Check 'rawread_nearmiss_other_file' (-not (Flagged $r 'Raw.cs:6')) $r.Text
    Check 'rawread_nearmiss_mention_before_call' (-not (Flagged $r 'Raw.cs:7')) $r.Text
    Check 'rawread_malformed_allow_line_does_not_allow' (Flagged $r 'Raw.cs:8') $r.Text
    Check 'rawread_allowlisted' (-not (Flagged $r 'Raw.cs:9')) $r.Text
    Check 'replace_hit' (Flagged $r 'Replace.cs:2') $r.Text
    Check 'replace_hit_blank_line_and_discard' (Flagged $r 'Replace.cs:4') $r.Text
    Check 'replace_nearmiss_different_path' (-not (Flagged $r 'Replace.cs:7')) $r.Text
    Check 'replace_nearmiss_statement_between' (-not (Flagged $r 'Replace.cs:9')) $r.Text
    Check 'replace_allowlisted_duplicate_entry' (-not (Flagged $r 'Replace.cs:12')) $r.Text
    Check 'replace_delete_at_eof_no_crash' (-not (Flagged $r 'Replace.cs:14')) $r.Text
    Check 'crlf_bom_nonascii_line_numbers' ((Flagged $r 'Crlf.cs:3') -and (Flagged $r 'Crlf.cs:5')) $r.Text
    Check 'hostile_long_line_nul_duplicate_lines' ((Flagged $r 'Hostile.cs:3') -and (Flagged $r 'Hostile.cs:4') -and (Flagged $r 'Hostile.cs:5')) $r.Text
    Check 'pooling_hit_default_pool' (Flagged $r 'Pool.cs:2') $r.Text
    Check 'pooling_nearmiss_pooling_false_any_case' (-not (Flagged $r 'Pool.cs:3') -and -not (Flagged $r 'Pool.cs:4')) $r.Text
    Check 'pooling_hit_connection_string_variable' (Flagged $r 'Pool.cs:5') $r.Text
    Check 'pooling_allowlisted' (-not (Flagged $r 'Pool.cs:6')) $r.Text
    Check 'pooling_hit_using_block_later_pooling_false_does_not_excuse' (Flagged $r 'Pool.cs:7') $r.Text
    Check 'pooling_nearmiss_multiline_argument' (-not (Flagged $r 'Pool.cs:11')) $r.Text
    Check 'pooling_nearmiss_comment_and_factory' ((-not (Flagged $r 'Pool.cs:13')) -and (-not (Flagged $r 'Pool.cs:15'))) $r.Text
    Check 'pooling_hit_trailing_comment_does_not_excuse' (Flagged $r 'Pool.cs:14') $r.Text
    Check 'pooling_hit_pooling_true' (Flagged $r 'Pool.cs:16') $r.Text
    Check 'pooling_hit_multiline_pooling_true_with_later_text' (Flagged $r 'Pool.cs:17') $r.Text
    Check 'pooling_hit_unterminated_at_eof_no_crash' (Flagged $r 'Pool.cs:19') $r.Text
    Check 'pooling_hit_fully_qualified_type' (Flagged $r 'Pool2.cs:2') $r.Text
    Check 'pooling_hit_global_qualified_type' (Flagged $r 'Pool2.cs:3') $r.Text
    Check 'pooling_hit_paren_on_next_line' (Flagged $r 'Pool2.cs:4') $r.Text
    Check 'pooling_nearmiss_qualified_pooling_false' ((-not (Flagged $r 'Pool2.cs:6')) -and (-not (Flagged $r 'Pool2.cs:7'))) $r.Text
    Check 'pooling_nearmiss_paren_on_next_line_pooling_false' (-not (Flagged $r 'Pool2.cs:8')) $r.Text
    Check 'pooling_hit_paren_in_string_literal_not_excused_by_later_pooling_false' (Flagged $r 'Pool2.cs:10') $r.Text
    Check 'pooling_hit_paren_in_verbatim_literal' (Flagged $r 'Pool2.cs:12') $r.Text
    Check 'pooling_hit_paren_in_char_literal' (Flagged $r 'Pool2.cs:14') $r.Text
    Check 'pooling_hit_paren_in_raw_literal' (Flagged $r 'Pool2.cs:16') $r.Text
    Check 'rule_messages_name_helpers' (($r.Text -match 'TestDirectories\.ReadSharedText/ReadSharedLines') -and ($r.Text -match 'TestDirectories\.ReplaceFileWithDirectory') -and ($r.Text -match 'AuditAssert\.CountByAction') -and ($r.Text -match 'SqliteConnectionFactory\.Open')) $r.Text
    Check 'output_lines_capped' (@($r.Lines | Where-Object { $_.Length -gt 400 }).Count -eq 0) ''

    $r = Run @('-TestsDir', $testsDir, '-AllowFile', $allow, '-MaxLines', '1')
    Check 'maxlines_reports_more' ($r.Code -eq 1 -and $r.Text -match '\.\.\. \d+ more') $r.Text

    $r = Run @('-TestsDir', (Join-Path $tmp 'missing'), '-AllowFile', $allow)
    Check 'usage_missing_tests_dir_exit_2' ($r.Code -eq 2) "code $($r.Code): $($r.Text)"
    $allowDir = Join-Path $tmp 'allow-is-a-dir'
    New-Item -ItemType Directory -Force -Path $allowDir | Out-Null
    $r = Run @('-TestsDir', $testsDir, '-AllowFile', $allowDir)
    Check 'unreadable_allow_file_fails_closed_exit_2' ($r.Code -eq 2) "code $($r.Code): $($r.Text)"

    # clean fixture tree -> LINT PASS
    $clean = Join-Path $tmp 'clean'
    New-Item -ItemType Directory -Force -Path $clean | Out-Null
    [IO.File]::WriteAllText((Join-Path $clean 'Ok.cs'), "var t = TestDirectories.ReadSharedText(AuditLogPath);`nTestDirectories.ReplaceFileWithDirectory(p);`n", $utf8)
    $r = Run @('-TestsDir', $clean, '-AllowFile', $allow)
    Check 'clean_tree_lint_pass' ($r.Code -eq 0 -and $r.Text -eq 'LINT PASS') "code $($r.Code): $($r.Text)"

    # real tree: the helper itself is the only rule-b hit and is allow-listed; production default -> LINT PASS
    $empty = Join-Path $tmp 'empty-allow.txt'
    [IO.File]::WriteAllText($empty, '', $utf8)
    $realTests = Join-Path (Split-Path $scripts -Parent) 'tests'
    $r = Run @('-TestsDir', $realTests, '-AllowFile', $empty, '-MaxLines', '100')
    Check 'real_tree_helper_found_without_allow' ($r.Text -match 'TestDirectories\.cs:\d+: File\.Delete\(path\);') $r.Text
    $r = Run @()
    Check 'production_default_lint_pass' ($r.Code -eq 0 -and $r.Text -eq 'LINT PASS') "code $($r.Code): $($r.Text)"
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "lint-tests selftest: $($script:fails) FAIL"; exit 1 }
Write-Output 'lint-tests selftest: all PASS'
exit 0
