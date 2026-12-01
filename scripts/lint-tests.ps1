<#
.SYNOPSIS
  Flags raw audit-count assertions in tests/: an assertion that counts the WHOLE audit ledger
  (e.g. Assert.Equal(8, audit.ReadAll().Count)) is flaky under load because other components append
  concurrently. Filter by action prefix instead (see tests/Ryzhuk.Assistant.Tests/AuditAssert.cs).

  Two more rules (TOOLS1):
  - raw read of the live audit log: File.ReadAllText/ReadAllLines/ReadLines(...) whose argument mentions AuditLogPath or
    audit.jsonl; the host may still be appending, so use TestDirectories.ReadSharedText/ReadSharedLines.
  - File.Delete(X); followed (next non-blank line) by Directory.CreateDirectory(X); with the same X: use
    TestDirectories.ReplaceFileWithDirectory (retries the delete while a background append holds the file).

  Fourth rule (SQLITEPOOL1): `new SqliteConnection(` in tests/ (also `new Microsoft.Data.Sqlite.SqliteConnection(`,
  `new global::...SqliteConnection(` and the `(` on the next line) whose constructor argument list lacks `Pooling = false`
  (any spacing, any case of false). The argument list is the balanced-parentheses text after the type name, up to 8 lines;
  parentheses inside string (regular, verbatim, raw) and char literals and inside comments are ignored, and comment text
  never counts as `Pooling = false`. A pooled test connection is raced by SqliteConnection.ClearAllPools() in other
  parallel test classes (flaky ObjectDisposedException on SQLitePCL.sqlite3): open with SqliteConnectionFactory.Open
  (Pooling=false forced, production pragmas) or, for an unopened/read-only/no-pragma connection, put `Pooling = false`
  in the same argument list.

.DESCRIPTION
  Prints LINT PASS or LINT FAIL + file:line list per rule (capped). Known, justified offenders are listed in
  scripts/lint-tests.allow, one per line: <relative path> :: <exact trimmed source line> :: <reason>.
  Exit codes: 0 pass, 1 offenders, 2 tests dir missing or allow file unreadable (fail closed).
#>
param(
    [string]$TestsDir,
    [string]$AllowFile,
    [int]$MaxLines = 30
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $TestsDir) { $TestsDir = Join-Path $root 'tests' }
if (-not $AllowFile) { $AllowFile = Join-Path $PSScriptRoot 'lint-tests.allow' }

# An Assert.Equal on a line that mentions an audit source and takes .Count/.Length straight off the unfiltered
# ledger (ReadAll()/Events/audit/_audit/host.Audit). Helpers with their own name (SwitchAudit(), BudgetAudit,
# AuditOf("x")) filter inside and are not matched: the audit token must not be glued to a preceding letter.
$assertEqual = [regex]'Assert\.Equal\('
$rawCount = [regex]::new('(ReadAll\(\)(\.To(List|Array)\(\))?|(?<![A-Za-z0-9])_?audit[A-Za-z0-9_]*(\(\))?|\.Events)\.(Count|Length)\b(\(\))?\s*[,)]', 'IgnoreCase')

# File.ReadAllText/ReadAllLines/ReadLines(...) (and the Async forms) whose argument names the live audit log.
$rawRead = [regex]'File\.(ReadAllText|ReadAllLines|ReadLines)(Async)?\('
$auditFile = [regex]'AuditLogPath|audit\.jsonl'
$fileDelete = [regex]'^\s*File\.Delete\((.+)\);\s*(//.*)?$'
$createDir = [regex]'^\s*(_\s*=\s*)?Directory\.CreateDirectory\((.+)\);\s*(//.*)?$'

# new SqliteConnection(...) whose statement must carry Pooling = false (SQLITEPOOL1).
$newConnection = [regex]'(?<![\w.])new\s+(global::)?([A-Za-z_]\w*\s*\.\s*)*SqliteConnection(?=\s*\(|\s*$)'
$poolingOff = [regex]::new('Pooling\s*=\s*false', 'IgnoreCase')
$maxStatementLines = 8

# Text of the constructor argument list that starts at $lines[$start] column $col (the `(` may be on a later line):
# balanced parentheses, at most $maxStatementLines extra lines. String (regular, verbatim, raw) and char literals are
# kept in the text (a connection string carries Pooling=...) but their parentheses are not counted; comments are
# dropped (a comment never excuses a connection). Unterminated lists return what was read (fail closed: the caller
# flags unless Pooling = false is inside).
function Get-ConstructorArguments([string[]]$lines, [int]$start, [int]$col) {
    $sb = New-Object System.Text.StringBuilder
    $depth = 0
    $begun = $false
    $rawQuotes = 0
    $verbatim = $false
    $inString = $false
    $inBlockComment = $false
    for ($li = $start; $li -lt $lines.Length -and ($li - $start) -le $maxStatementLines; $li++) {
        $text = $lines[$li]
        $p = 0
        if ($li -eq $start) { $p = $col } else { [void]$sb.Append("`n") }
        if ($inString -and $rawQuotes -eq 0 -and -not $verbatim) { $inString = $false }
        while ($p -lt $text.Length) {
            $c = $text[$p]
            if ($inBlockComment) {
                if ($c -eq '*' -and $p + 1 -lt $text.Length -and $text[$p + 1] -eq '/') { $inBlockComment = $false; $p += 2 } else { $p++ }
                continue
            }
            if ($inString) {
                [void]$sb.Append($c)
                if ($rawQuotes -gt 0) {
                    if ($c -eq '"') {
                        $n = 0
                        while ($p + $n -lt $text.Length -and $text[$p + $n] -eq '"') { $n++ }
                        if ($n -ge $rawQuotes) { [void]$sb.Append($text.Substring($p + 1, $n - 1)); $p += $n; $inString = $false; $rawQuotes = 0; continue }
                    }
                }
                elseif ($verbatim) {
                    if ($c -eq '"') {
                        if ($p + 1 -lt $text.Length -and $text[$p + 1] -eq '"') { [void]$sb.Append('"'); $p++ } else { $inString = $false; $verbatim = $false }
                    }
                }
                elseif ($c -eq '\') { if ($p + 1 -lt $text.Length) { [void]$sb.Append($text[$p + 1]); $p++ } }
                elseif ($c -eq '"') { $inString = $false }
                $p++
                continue
            }
            if ($c -eq '/' -and $p + 1 -lt $text.Length -and $text[$p + 1] -eq '/') { break }
            if ($c -eq '/' -and $p + 1 -lt $text.Length -and $text[$p + 1] -eq '*') { $inBlockComment = $true; $p += 2; continue }
            if ($c -eq '"') {
                $n = 0
                while ($p + $n -lt $text.Length -and $text[$p + $n] -eq '"') { $n++ }
                if ($n -ge 3) { $rawQuotes = $n; $inString = $true; [void]$sb.Append($text.Substring($p, $n)); $p += $n; continue }
                if ($n -eq 2) { [void]$sb.Append('""'); $p += 2; continue }
                $verbatim = ($p -gt 0 -and $text[$p - 1] -eq '@') -or ($p -gt 1 -and $text[$p - 1] -eq '$' -and $text[$p - 2] -eq '@')
                $inString = $true
                [void]$sb.Append($c); $p++
                continue
            }
            if ($c -eq "'") {
                [void]$sb.Append($c); $p++
                while ($p -lt $text.Length -and $text[$p] -ne "'") {
                    if ($text[$p] -eq '\' -and $p + 1 -lt $text.Length) { [void]$sb.Append($text[$p]); $p++ }
                    [void]$sb.Append($text[$p]); $p++
                }
                if ($p -lt $text.Length) { [void]$sb.Append("'"); $p++ }
                continue
            }
            if ($c -eq '(') { $depth++; $begun = $true }
            elseif ($c -eq ')' -and $begun) {
                $depth--
                if ($depth -eq 0) { return $sb.ToString() }
            }
            elseif (-not $begun -and -not [char]::IsWhiteSpace($c)) { return $sb.ToString() }
            [void]$sb.Append($c)
            $p++
        }
    }
    return $sb.ToString()
}

if (-not (Test-Path -LiteralPath $TestsDir -PathType Container)) {
    Write-Output "LINT ERROR: tests dir not found: $TestsDir"
    exit 2
}
$allowed = @{}
if (Test-Path -LiteralPath $AllowFile) {
    try { $allowLines = [IO.File]::ReadAllLines($AllowFile, [Text.Encoding]::UTF8) }
    catch {
        Write-Output "LINT ERROR: allow file unreadable: $AllowFile"
        exit 2
    }
    foreach ($entry in $allowLines) {
        if (-not $entry.Trim() -or $entry.TrimStart().StartsWith('#')) { continue }
        $parts = $entry -split ' :: '
        if ($parts.Count -ge 3) { $allowed[($parts[0].Trim() + '|' + $parts[1].Trim())] = $true }
    }
}

$rules = [ordered]@{
    count   = 'raw audit-count assertion(s); filter by action prefix (AuditAssert.CountByAction) or allow-list in scripts/lint-tests.allow'
    read    = 'raw read(s) of the live audit log; use TestDirectories.ReadSharedText/ReadSharedLines or allow-list in scripts/lint-tests.allow'
    pooling = 'new SqliteConnection( without Pooling = false in the statement; open with SqliteConnectionFactory.Open or add Pooling = false, or allow-list in scripts/lint-tests.allow'
    replace = 'File.Delete + Directory.CreateDirectory of the same path; use TestDirectories.ReplaceFileWithDirectory or allow-list in scripts/lint-tests.allow'
}
$offenders = @{}
foreach ($k in $rules.Keys) { $offenders[$k] = New-Object System.Collections.Generic.List[string] }
function Add-Offender([string]$rule, [string]$relative, [int]$lineNo, [string]$line) {
    if ($allowed.ContainsKey($relative + '|' + $line.Trim())) { return }
    $text = $line.Trim()
    if ($text.Length -gt 200) { $text = $text.Substring(0, 200) + '...' }
    $offenders[$rule].Add("${relative}:${lineNo}: $text")
}

$files = Get-ChildItem -LiteralPath $TestsDir -Recurse -Filter *.cs -File |
    Where-Object { $_.FullName -notmatch '[\/](bin|obj)[\/]' }
foreach ($file in $files) {
    $relative = $file.FullName.Substring($TestsDir.TrimEnd('\', '/').Length + 1).Replace('\', '/')
    $lines = [IO.File]::ReadAllLines($file.FullName, [Text.Encoding]::UTF8)
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $line = $lines[$i]
        $lineNo = $i + 1
        if ($line -match 'audit' -and $assertEqual.IsMatch($line) -and $rawCount.IsMatch($line)) { Add-Offender 'count' $relative $lineNo $line }
        foreach ($m in $rawRead.Matches($line)) {
            if ($auditFile.IsMatch($line.Substring($m.Index + $m.Length))) { Add-Offender 'read' $relative $lineNo $line; break }
        }
        if (-not $line.TrimStart().StartsWith('//')) {
            $nc = $newConnection.Match($line)
            if ($nc.Success) {
                $arguments = Get-ConstructorArguments $lines $i ($nc.Index + $nc.Length)
                if (-not $poolingOff.IsMatch($arguments)) { Add-Offender 'pooling' $relative $lineNo $line }
            }
        }
        $del = $fileDelete.Match($line)
        if ($del.Success) {
            $j = $i + 1
            while ($j -lt $lines.Length -and -not $lines[$j].Trim()) { $j++ }
            if ($j -lt $lines.Length) {
                $mk = $createDir.Match($lines[$j])
                if ($mk.Success -and (($del.Groups[1].Value -replace '\s', '') -ceq ($mk.Groups[2].Value -replace '\s', ''))) { Add-Offender 'replace' $relative $lineNo $line }
            }
        }
    }
}

$total = 0
foreach ($k in $rules.Keys) { $total += $offenders[$k].Count }
if ($total -eq 0) {
    Write-Output 'LINT PASS'
    exit 0
}
foreach ($k in $rules.Keys) {
    $list = $offenders[$k]
    if ($list.Count -eq 0) { continue }
    Write-Output "LINT FAIL: $($list.Count) $($rules[$k])"
    $list | Select-Object -First $MaxLines | ForEach-Object { Write-Output "  $_" }
    if ($list.Count -gt $MaxLines) { Write-Output "  ... $($list.Count - $MaxLines) more" }
}
exit 1
