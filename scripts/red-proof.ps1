<#
.SYNOPSIS
  Mechanical proof that the tests of a task can fail (PROC1127C): puts each `test:` commit of the task in a throwaway
  detached worktree, builds it, runs only the test classes that commit changed and classifies every test (no AI).
.DESCRIPTION
  The `test:` commits are those of merge-base(Base, Head)..Head (no merges) whose subject matches ^test(\([^)]*\))?!?:
  For each one (oldest first) the changed .cs files under tests/ give the declared type names (read at that commit); the commit is
  checked out with `git worktree add --detach` under the temp folder, `scripts/verify.ps1 -Stage build` of that worktree runs, then
  `-Stage test -NoRestore [-NoLint] -Filter "FullyQualifiedName~.A.|FullyQualifiedName~.B."`; only the new trx files whose every result belongs to the filtered classes (full Namespace.Class) are read.
  `-StageBelowMB 0` is added when the commit's verify.ps1 declares it (one trx); a trx naming a method not declared in the changed files is discarded (not for a class of an UNPARSED file);
  a new file (or a diff without added lines) counts all its test methods as changed (fail closed).
  The task worktree is never touched; the temporary worktree is always removed (`worktree remove --force` + `prune`), also on error.
  Output, one line each:
    NO-TEST-COMMIT              no `test:` commit after the base
    NO-TEST-CLASS <sha12>       the commit changed no test class (it does not count)
    RED-COMPILE <sha12>         the commit does not build: weak proof, no test was run for it
    NO-RESULTS <sha12>          the test run left no readable trx
    UNPARSED <file>             the file cannot be analysed (lone CR or bad UTF-8 in the blob, its parent or the diff, a raw string, an open multi-line string/hole): every result of its classes counts as changed
    RED-ASSERT <Class.Method>   failed before the code: good
    GREEN <Class.Method>        a test this commit added/changed passed before the code: it proves nothing
    OLD-PASS count=N            Passed tests the commit did not touch (existing tests): only counted, never a failure
    NO-RESULTS <sha12> (ambiguous: N trx)  more than one trx of this run matched the filtered classes: fail closed
    NO-RESULTS-CLASS <Class>    a changed class with [Fact]/[Theory] methods has no result at all
    GREEN-GUARD <Class.Method>  passed, but a line of -Brief with lowercase `regression guard` names Class.Method (or a method name unique among the run): accepted
  Last line: `RED-PROOF OK` when every changed class with results has a RED-ASSERT and no GREEN; else `RED-PROOF FAIL: <reason>`.
  Test names keep only [A-Za-z0-9_.] (other characters become ?). Exit codes: 0 OK, 1 proof failed, 2 usage (-Repo not a git work tree,
  unknown -Base/-Head, unreadable -Brief): message on stderr, nothing created.
  Parameters: -Repo (task worktree, required), -Base (default main), -Head (default HEAD of -Repo), -Brief (optional brief file).
.EXAMPLE
  powershell -NoProfile -File scripts/red-proof.ps1 -Repo .claude/worktrees/PROC1127C
#>
[CmdletBinding()]
param(
    [string]$Repo = '',
    [string]$Base = 'main',
    [string]$Head = '',
    [string]$Brief = ''
)
$ErrorActionPreference = 'Stop'
$strictUtf8 = New-Object System.Text.UTF8Encoding($false, $true)
$maxResults = 20000

function Fail2([string]$msg) { [Console]::Error.WriteLine("red-proof: $msg"); exit 2 }

function Invoke-Git([string[]]$a) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $env:GIT_TERMINAL_PROMPT = '0'
    try {
        $out = @(& git --no-pager --literal-pathspecs -C $script:Repo @a 2>$null | ForEach-Object { "$_" })
        return [pscustomobject]@{ Code = $LASTEXITCODE; Lines = $out; Text = ($out -join "`n") }
    }
    finally { $ErrorActionPreference = $prev }
}
# R4-1/R5-1: git output that carries file content is read as bytes by one process reader, never through the PowerShell pipe (which splits lines at a lone CR
# and shifts every line number). $gitArgs holds fixed words and validated hex object ids only, the repo is the working directory.
function Get-GitBytes([string]$gitArgs) {
    $none = [pscustomobject]@{ Code = 1; Bytes = [byte[]]@() }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = '--no-pager ' + $gitArgs
    $psi.WorkingDirectory = $script:Repo
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables['GIT_TERMINAL_PROMPT'] = '0'
    $ms = New-Object System.IO.MemoryStream
    try {
        $p = [System.Diagnostics.Process]::Start($psi)
        $errTask = $p.StandardError.ReadToEndAsync()
        $p.StandardOutput.BaseStream.CopyTo($ms)
        $p.WaitForExit()
        [void]$errTask.Result
        if ($p.ExitCode -ne 0) { return $none }
    }
    catch { return $none }
    return [pscustomobject]@{ Code = 0; Bytes = $ms.ToArray() }
}
# Object id of `<rev>:<path>` (hex, validated) or '' when it does not resolve.
function Resolve-Object([string]$spec) {
    $rp = Invoke-Git @('rev-parse', '--verify', '--end-of-options', $spec)
    if ($rp.Code -ne 0 -or $rp.Text -cnotmatch '\A[0-9a-f]{40,64}\z') { return '' }
    return $rp.Text
}
# Strict UTF-8 text of the bytes plus Bad = a CR not followed by LF, U+0085/U+2028/U+2029 (C# line terminators this script does not split on), or not valid UTF-8 (the content cannot be analysed line by line).
function Convert-Bytes([byte[]]$bytes) {
    $bad = $false
    for ($i = 0; $i -lt $bytes.Length; $i++) {
        if ($bytes[$i] -eq 13 -and ($i + 1 -ge $bytes.Length -or $bytes[$i + 1] -ne 10)) { $bad = $true; break }
    }
    try { $text = $strictUtf8.GetString($bytes) }
    catch { $text = [System.Text.Encoding]::UTF8.GetString($bytes); $bad = $true }
    if ($text.IndexOfAny([char[]]@([char]0x85, [char]0x2028, [char]0x2029)) -ge 0) { $bad = $true }   # R7-2
    return [pscustomobject]@{ Text = $text; Bad = $bad }
}
# The blob at the commit and (when it exists) at the parent; LoneCr = either of them is not analysable (R5-1: a removed line exists only in the parent).
function Read-Blob([string]$sha, [string]$file) {
    $none = [pscustomobject]@{ Code = 1; Text = ''; LoneCr = $true; Id = ''; ParentId = '' }
    $id = Resolve-Object "${sha}:$file"
    if (-not $id) { return $none }
    $g = Get-GitBytes ('cat-file blob ' + $id)
    if ($g.Code -ne 0) { return $none }
    $cv = Convert-Bytes $g.Bytes
    $lone = $cv.Bad
    $pid2 = Resolve-Object "${sha}^:$file"
    if ($pid2) {
        $pg = Get-GitBytes ('cat-file blob ' + $pid2)
        if ($pg.Code -ne 0) { $pid2 = ''; $lone = $true }
        elseif ((Convert-Bytes $pg.Bytes).Bad) { $lone = $true }
    }
    return [pscustomobject]@{ Code = 0; Text = $cv.Text; LoneCr = $lone; Id = $id; ParentId = $pid2 }
}
function Resolve-Commit([string]$ref) {
    if ($ref.StartsWith('-') -or $ref -match '[\x00-\x1F\x7F]') { return $null }
    $r = Invoke-Git @('rev-parse', '--verify', '--end-of-options', "$ref^{commit}")
    if ($r.Code -ne 0 -or $r.Text -cnotmatch '\A[0-9a-f]{40,64}\z') { return $null }
    return $r.Text
}

# ---- usage checks (nothing is created before every check passed)
if (-not $Repo -or -not (Test-Path -LiteralPath $Repo -PathType Container)) { Fail2 "-Repo is not a directory: '$Repo'" }
$Repo = [IO.Path]::GetFullPath($Repo).TrimEnd('\', '/')
$inside = Invoke-Git @('rev-parse', '--is-inside-work-tree')
if ($inside.Code -ne 0 -or $inside.Text -cne 'true') { Fail2 "-Repo is not a git work tree: $Repo" }
if (-not $Head) { $Head = 'HEAD' }
$baseSha = Resolve-Commit $Base
if (-not $baseSha) { Fail2 "unknown -Base: '$Base'" }
$headSha = Resolve-Commit $Head
if (-not $headSha) { Fail2 "unknown -Head: '$Head'" }
$mb = Invoke-Git @('merge-base', $baseSha, $headSha)
if ($mb.Code -ne 0 -or $mb.Text -cnotmatch '\A[0-9a-f]{40,64}\z') { Fail2 "no merge-base between -Base and -Head" }
$guardLines = @()
if ($Brief) {
    try {
        if (-not (Test-Path -LiteralPath $Brief -PathType Leaf)) { throw 'not a file' }
        if ((Get-Item -LiteralPath $Brief).Length -gt 1MB) { throw 'larger than 1 MB' }
        $btext = $strictUtf8.GetString([IO.File]::ReadAllBytes($Brief))
    }
    catch { Fail2 "-Brief unreadable: $($_.Exception.Message)" }
    $guardLines = @($btext -split "`r?`n" | Where-Object { $_ -cmatch 'regression guard' })
}
$psExe = if (Get-Command powershell -ErrorAction SilentlyContinue) { 'powershell' } else { 'pwsh' }

# Namespace.Class of a trx className; a nested type `Ns.Outer+Inner` becomes `Ns.Inner` (declared names are built the same way from the file).
function Get-FullClass([string]$cls) {
    $plus = $cls.IndexOf('+')
    if ($plus -lt 0) { return $cls }
    $head = $cls.Substring(0, $plus); $dot = $head.LastIndexOf('.')
    $ns = ''; if ($dot -ge 0) { $ns = $head.Substring(0, $dot + 1) }
    return $ns + $cls.Substring($cls.LastIndexOf('+') + 1)
}
# Test classes and changed methods of one test file at one commit (M1 full names, M2 helper detection, M3 methods the commit touched).
$methodDecl = [regex]'\b(?:void|Task|ValueTask)\s+(\w+)\s*\('
$nsDecl = [regex]'^\s*namespace\s+([\w.]+)\s*(?:;|\{|$)'
$typeLine = [regex]'^\s*(?:(?:public|internal|private|protected|sealed|static|abstract|partial|readonly|file|unsafe)\s+)*(?:class|record(?:\s+(?:class|struct))?|struct|interface|enum)\s+([A-Za-z_]\w*)'
$wideType = [regex]'\b(?:class|record|struct)\s+@?([A-Za-z_]\w*)'
function Get-TypeFull($ty) { if ($ty.Ns) { return $ty.Ns + '.' + $ty.Name } return $ty.Name }
# Code of each line without strings, chars and comments (so braces inside them do not count); multi-line verbatim/raw strings are not followed: a line that opens one without closing it sets $script:codeUnparsed (R3-2, the caller fails closed).
$script:codeUnparsed = $false
function Get-CodeLines([string[]]$lines) {
    $script:codeUnparsed = $false
    $out = New-Object 'string[]' $lines.Count
    $inBlock = $false
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $s = $lines[$i]
        if (-not $inBlock -and $s.IndexOfAny([char[]]@('"', "'", '/')) -lt 0) { $out[$i] = $s; continue }
        $sb = New-Object System.Text.StringBuilder
        $j = 0; $len = $s.Length
        while ($j -lt $len) {
            $c = $s[$j]
            if ($inBlock) {
                if ($c -eq '*' -and $j + 1 -lt $len -and $s[$j + 1] -eq '/') { $inBlock = $false; $j += 2 } else { $j++ }
                continue
            }
            if ($c -eq '/' -and $j + 1 -lt $len) {
                if ($s[$j + 1] -eq '/') { break }
                if ($s[$j + 1] -eq '*') { $inBlock = $true; $j += 2; continue }
            }
            if ($c -eq '"') {
                $verbatim = ($j -gt 0 -and $s[$j - 1] -eq '@') -or ($j -gt 1 -and $s[$j - 1] -eq '$' -and $s[$j - 2] -eq '@')
                if (-not $verbatim) {
                    $run = 1; while ($j + $run -lt $len -and $s[$j + $run] -eq '"') { $run++ }
                    if ($run -ge 3) {   # R5-2: any raw string makes the file not analysable (holes may nest literals); the skip below only keeps this line's braces out of the code
                        $script:codeUnparsed = $true
                        $endAt = $s.IndexOf(('"' * $run), $j + $run, [StringComparison]::Ordinal)
                        if ($endAt -lt 0) { $script:codeUnparsed = $true; $j = $len } else { $j = $endAt + $run }
                        [void]$sb.Append('""'); continue
                    }
                }
                $interp = ($j -gt 0 -and $s[$j - 1] -eq '$') -or ($j -gt 1 -and $s[$j - 1] -eq '@' -and $s[$j - 2] -eq '$')
                $j++
                $closed = $false; $hole = 0
                while ($j -lt $len) {
                    $ch = $s[$j]
                    if ($hole -gt 0) {   # R4-2: inside an interpolation hole; a nested literal or a hole open at end of line is not tracked: file not analysable
                        if ($ch -eq '"' -or $ch -eq "'") { $script:codeUnparsed = $true; $closed = $true; break }
                        if ($ch -eq '{') { $hole++ } elseif ($ch -eq '}') { $hole-- }
                        $j++; continue
                    }
                    if ($interp -and $ch -eq '{') {
                        if ($j + 1 -lt $len -and $s[$j + 1] -eq '{') { $j += 2; continue }
                        $hole = 1; $j++; continue
                    }
                    if ($verbatim) {
                        if ($ch -eq '"' -and $j + 1 -lt $len -and $s[$j + 1] -eq '"') { $j += 2; continue }
                    }
                    elseif ($ch -eq '\') { $j += 2; continue }
                    if ($ch -eq '"') { $j++; $closed = $true; break }
                    $j++
                }
                # R4-2: a literal still open at end of line (verbatim, or an interpolated string with a multi-line hole) makes every extent unreliable
                if (-not $closed -or $hole -gt 0) { $script:codeUnparsed = $true }
                [void]$sb.Append('""'); continue
            }
            if ($c -eq "'") {
                $j++
                $closedChar = $false
                while ($j -lt $len) {
                    if ($s[$j] -eq '\') { $j += 2; continue }
                    if ($s[$j] -eq "'") { $j++; $closedChar = $true; break }
                    $j++
                }
                if (-not $closedChar) { $script:codeUnparsed = $true }
                [void]$sb.Append("''"); continue
            }
            [void]$sb.Append($c); $j++
        }
        $out[$i] = $sb.ToString()
    }
    return , $out
}
# Last line (1-based) of the declaration starting at index $start0: braces balanced from there; a declaration without a body ends at the first `;`.
function Get-Extent([string[]]$code, [int]$start0) {
    $depth = 0; $opened = $false; $end = $start0 + 1
    for ($i = $start0; $i -lt $code.Count; $i++) {
        $ln = $code[$i]
        $o = $ln.Length - $ln.Replace('{', '').Length; $cl = $ln.Length - $ln.Replace('}', '').Length
        if ($o -gt 0) { $opened = $true }
        $depth += $o - $cl
        $end = $i + 1
        if ($opened -and $depth -le 0) { break }
        if (-not $opened -and $ln -match ';\s*$') { break }
    }
    return $end
}
# $isNew: the file is new in the commit (or git gave no usable diff): every declared method counts as changed (fail closed).
# Unparsed in the result: the extents of the file cannot be trusted (the caller counts every result of its classes as changed).
function Get-FileInfo([string]$sha, [string]$file, $show, [bool]$isNew) {
    $content = $show.Text
    $lines = @(($content -split "`n") | ForEach-Object { $_.TrimEnd("`r") })   # LF only, as git counts lines
    $code = Get-CodeLines $lines
    # R3-2: an open multi-line string makes every extent unreliable; R4-1/R5-1: a lone CR or bad UTF-8 in the blob or its parent; R5-2: any raw string
    $unparsed = $script:codeUnparsed -or $show.LoneCr -or $content.Contains('"""')
    if (-not $isNew -and -not $show.ParentId) { $unparsed = $true }
    # R6-2: a preprocessor conditional makes the compiler skip sections whose braces this script would still count
    # R7-2: on the RAW lines (the lexer can disagree with the compiler, e.g. after "#region /*"); a directive line with a quote or a comment marker is not modelled either
    foreach ($rl in $lines) { if ($rl -match '^\s*#\s*(?:if|elif|else)' -or ($rl -match '^\s*#' -and $rl -match '/\*|\*/|"')) { $unparsed = $true; break } }
    $types = New-Object System.Collections.Generic.List[object]
    $meths = New-Object System.Collections.Generic.List[object]
    $ns = ''
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $ln = $code[$i]
        $nm = $nsDecl.Match($ln); if ($nm.Success) { $ns = $nm.Groups[1].Value }
        $tm = $typeLine.Match($ln)
        if ($tm.Success) { $types.Add([pscustomobject]@{ Name = $tm.Groups[1].Value; Line = $i + 1; End = (Get-Extent $code $i); Ns = $ns; Tests = $false }) }
        foreach ($mm in $methodDecl.Matches($ln)) { $meths.Add([pscustomobject]@{ Name = $mm.Groups[1].Value; Line = $i + 1; End = (Get-Extent $code $i); Owner = $null }) }
    }
    # Innermost type whose extent holds the line (nested types start later than their container).
    $ownerOf = {
        param([int]$n)
        $o = $null; foreach ($ty in $types) { if ($ty.Line -le $n -and $ty.End -ge $n) { $o = $ty } }
        return $o
    }
    $declared = New-Object System.Collections.Generic.List[string]   # "Namespace.Class|Method"
    foreach ($me in $meths) {
        $me.Owner = & $ownerOf $me.Line
        if ($null -ne $me.Owner) { $declared.Add((Get-TypeFull $me.Owner) + '|' + $me.Name) }
    }
    for ($i = 0; $i -lt $code.Count; $i++) {
        if ($code[$i] -match '\[\s*\w*(?:Fact|Theory)\b') { $o = & $ownerOf ($i + 1); if ($null -ne $o) { $o.Tests = $true } }
    }
    $changed = New-Object System.Collections.Generic.List[string]   # "Namespace.Class|Method"
    # R5-1: the -U0 diff of the two blobs is read as bytes too and split on LF only; a lone CR in it (or bad UTF-8) makes the file not analysable
    $diffLines = @(); $diffOk = $false
    if ($show.ParentId) {
        $dg = Get-GitBytes ('diff -U0 --inter-hunk-context=0 --no-color --no-ext-diff --no-textconv --text ' + $show.ParentId + ' ' + $show.Id)
        if ($dg.Code -eq 0) {
            $dv = Convert-Bytes $dg.Bytes
            if ($dv.Bad) { $unparsed = $true }
            $diffLines = @($dv.Text -split "`n"); $diffOk = $true
            if ($diffLines.Count -gt 0 -and $diffLines[$diffLines.Count - 1] -eq '') { $diffLines = @($diffLines | Select-Object -First ($diffLines.Count - 1)) }   # the text after the final LF
        }
    }
    $cur = 0; $inHunk = $false; $addedSeen = 0
    if ($diffOk) {
        foreach ($dl in $diffLines) {
            $hm = [regex]::Match($dl, '^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@')
            if ($hm.Success) { $cur = [int]$hm.Groups[1].Value; $inHunk = $true; continue }
            if ($inHunk -and -not ($dl.StartsWith('+') -or $dl.StartsWith('-') -or $dl.StartsWith('\'))) { $unparsed = $true }   # R6-3: -U0 has no context line; one means a config or a format this script does not model
            if (-not $inHunk -or -not $dl.StartsWith('+')) { continue }
            $lineNo = $cur; $cur++; $addedSeen++
            $text = $dl.Substring(1).TrimEnd("`r")
            # R3-1: the line numbers of git and of this script must agree on every added line, else every declared method counts as changed
            if ($lineNo -lt 1 -or $lineNo -gt $lines.Count -or $lines[$lineNo - 1] -cne $text) { $unparsed = $true }
            if ($text -match '^\s*[{};]*\s*$') { continue }   # blank/brace-only lines: git may slide a hunk over them, they say nothing about a body
            $cls = & $ownerOf $lineNo
            if ($null -eq $cls) { continue }
            $full = Get-TypeFull $cls
            $any = $false
            foreach ($me in $meths) {   # every method whose extent holds the line (a local function also credits its test)
                if ($me.Line -le $lineNo -and $me.End -ge $lineNo) { $any = $true; if ($null -ne $me.Owner) { $changed.Add((Get-TypeFull $me.Owner) + '|' + $me.Name) } }
            }
            if ($any -or $text -notmatch '^\s*\[') { continue }
            # attribute line outside every method body: belongs to the next declared method of the same type (none when a type starts first)
            $nx = $null; foreach ($me in $meths) { if ($me.Line -gt $lineNo) { $nx = $me; break } }
            if ($null -eq $nx) { continue }
            $typeBetween = $false; foreach ($ty in $types) { if ($ty.Line -gt $lineNo -and $ty.Line -lt $nx.Line) { $typeBetween = $true } }
            if (-not $typeBetween -and $null -ne $nx.Owner) { $changed.Add((Get-TypeFull $nx.Owner) + '|' + $nx.Name) }
        }
    }
    if ($isNew -or $unparsed -or -not $diffOk -or $addedSeen -eq 0) { $changed.Clear(); foreach ($d in $declared) { $changed.Add($d) } }
    # R6-1: the test attributes counted in the raw text (independent of the lexer); a file that cannot be analysed also gets its class names from a wider raw-line scan
    # R7-1 P15: every whole-word Fact/Theory(Attribute) token inside an attribute bracket span on any line (lists, targets, qualified names); over-counting fails closed
    $attrCount = 0
    foreach ($sp in [regex]::Matches($content, '\[(?:[^\[\]]|\[[^\[\]]*\])*')) { $attrCount += [regex]::Matches($sp.Value, '\b(?:Fact|Theory)(?:Attribute)?\b').Count }
    $aliasSub = [regex]::IsMatch($content, 'using\s+\w+\s*=\s*[\w.:]*(?:Fact|Theory)') -or [regex]::IsMatch($content, ':\s*[\w.:]*(?:Fact|Theory)Attribute\b')
    $typeList = $types.ToArray()
    if ($unparsed) {
        $known = @{}; foreach ($ty in $typeList) { $known[(Get-TypeFull $ty)] = $true }
        $extra = New-Object System.Collections.Generic.List[object]; $rns = ''
        foreach ($rl in $lines) {
            $nm = $nsDecl.Match($rl); if ($nm.Success) { $rns = $nm.Groups[1].Value }
            foreach ($wm in $wideType.Matches($rl)) {
                $wf = $wm.Groups[1].Value; if ($rns) { $wf = $rns + '.' + $wf }
                if (-not $known.ContainsKey($wf)) { $known[$wf] = $true; $extra.Add([pscustomobject]@{ Name = $wm.Groups[1].Value; Line = 0; End = 0; Ns = $rns; Tests = $false }) }
            }
        }
        $typeList = @($typeList) + $extra.ToArray()
    }
    return [pscustomobject]@{ Types = $typeList; Changed = $changed.ToArray(); Declared = $declared.ToArray(); Unparsed = $unparsed; TestAttrs = $attrCount; AliasSub = $aliasSub; Raw = $content }
}
# Results of one trx written by this run (adapted from Read-Trx of scripts/verify.ps1; here Passed results are kept too). $null when unreadable.
function Read-Trx([string]$trxPath, [datetime]$since) {
    try {
        $item = Get-Item -LiteralPath $trxPath -Force
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $null }
        if ($item.LastWriteTime -lt $since.AddSeconds(-2)) { return $null }
        if ($item.Length -gt 67108864) { return $null }
        $settings = New-Object System.Xml.XmlReaderSettings
        $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
        $settings.XmlResolver = $null
        $reader = [System.Xml.XmlReader]::Create($item.FullName, $settings)
        $kept = New-Object System.Collections.Generic.List[object]
        $defs = @{}
        $curId = $null
        try {
            while ($reader.Read()) {
                if ($reader.NodeType -eq [System.Xml.XmlNodeType]::Element) {
                    $ln = $reader.LocalName
                    if ($ln -ceq 'UnitTestResult') {
                        if ($kept.Count -ge $maxResults) { return $null }
                        $kept.Add([pscustomobject]@{ Id = $reader.GetAttribute('testId'); Outcome = $reader.GetAttribute('outcome') })
                    }
                    elseif ($ln -ceq 'UnitTest') { if (-not $reader.IsEmptyElement) { $curId = $reader.GetAttribute('id') } }
                    elseif ($ln -ceq 'TestMethod' -and $null -ne $curId) {
                        if ($defs.ContainsKey($curId)) { return $null }
                        $defs[$curId] = @($reader.GetAttribute('className'), $reader.GetAttribute('name'))
                    }
                }
                elseif ($reader.NodeType -eq [System.Xml.XmlNodeType]::EndElement -and $reader.LocalName -ceq 'UnitTest') { $curId = $null }
            }
        }
        finally { $reader.Dispose() }
        $out = New-Object System.Collections.Generic.List[object]
        foreach ($k in $kept) {
            if ($null -eq $k.Id -or -not $defs.ContainsKey($k.Id)) { return $null }
            $full = Get-FullClass "$($defs[$k.Id][0])"; $m = "$($defs[$k.Id][1])"
            $out.Add([pscustomobject]@{ Outcome = "$($k.Outcome)"; Full = $full; Class = $full.Substring($full.LastIndexOf('.') + 1); Method = $m })
        }
        return , $out.ToArray()
    }
    catch { return $null }
}
function Clean-Name([string]$s) { return [regex]::Replace($s, '[^A-Za-z0-9_.]', '?') }

function Invoke-Proof {
    $log = Invoke-Git @('log', '--reverse', '--no-merges', '--format=%H%x09%s', "$($mb.Text)..$headSha")
    $commits = @($log.Lines | Where-Object { $_ -match '^[0-9a-f]{40,64}\t' } | ForEach-Object {
            $p = $_.Split("`t", 2); [pscustomobject]@{ Sha = $p[0]; Subject = $p[1] } } |
            Where-Object { $_.Subject -cmatch '^test(\([^)]*\))?!?:' })
    if ($commits.Count -eq 0) { Write-Output 'NO-TEST-COMMIT'; Write-Output 'RED-PROOF FAIL: no test: commit after the base'; $script:code = 1; return }

    $problems = New-Object System.Collections.Generic.List[string]
    $classOk = @{}      # class -> has a RED-ASSERT
    $counted = 0; $greens = 0; $script:oldPass = 0
    foreach ($c in $commits) {
        $s12 = $c.Sha.Substring(0, 12)
        $ch = Invoke-Git @('diff-tree', '--no-commit-id', '-r', '--name-only', '-z', '--diff-filter=AM', $c.Sha)
        $files = @($ch.Text -split "`0" | Where-Object { $_ -match '^tests/.+\.cs$' -and $_ -notmatch '(^|/)(bin|obj)/' -and $_ -notmatch '(^|/)\.\.?(/|$)' })
        $nw = Invoke-Git @('diff-tree', '--no-commit-id', '-r', '--name-only', '-z', '--diff-filter=A', $c.Sha)
        $newFiles = @($nw.Text -split "`0" | Where-Object { $_ })
        $declaredSet = New-Object 'System.Collections.Generic.HashSet[string]'   # Namespace.Class|Method declared in the changed files
        $classes = New-Object System.Collections.Generic.List[object]   # Full, Short, Tests
        $changedSet = New-Object 'System.Collections.Generic.HashSet[string]'
        $unparsedSet = New-Object 'System.Collections.Generic.HashSet[string]'   # Namespace.Class of the files that cannot be analysed: every result counts as changed
        $minTests = 0   # R6-1: test attributes in the raw text of the changed files
        $aliasSub = $false; $unparsedRaw = New-Object System.Text.StringBuilder   # R7-1: alias/subclass of a test attribute; raw text of the files that cannot be analysed
        foreach ($f in $files) {
            $show = Read-Blob $c.Sha $f
            if ($show.Code -ne 0) { continue }
            $info = Get-FileInfo $c.Sha $f $show ($newFiles -ccontains $f)
            if ($info.Unparsed) { Write-Output ('UNPARSED ' + (Clean-Name $f)) }
            foreach ($ty in $info.Types) {
                $full = $ty.Name; if ($ty.Ns) { $full = $ty.Ns + '.' + $ty.Name }
                if ($info.Unparsed) { [void]$unparsedSet.Add($full) }
                $have = @($classes | Where-Object { $_.Full -ceq $full })
                if ($have.Count -eq 0) { $classes.Add([pscustomobject]@{ Full = $full; Short = $ty.Name; Tests = $ty.Tests }) }
                elseif ($ty.Tests) { $have[0].Tests = $true }
            }
            $minTests += $info.TestAttrs
            if ($info.AliasSub) { $aliasSub = $true }
            if ($info.Unparsed) { [void]$unparsedRaw.Append($info.Raw).Append("`n") }
            foreach ($ch in $info.Changed) { [void]$changedSet.Add($ch) }
            foreach ($dc in $info.Declared) { [void]$declaredSet.Add($dc) }
        }
        if ($aliasSub) { $counted++; Write-Output "MISSING-TESTS $s12 expected>=$minTests got 0 (alias or subclass)"; $problems.Add("MISSING-TESTS $s12 (alias or subclass)"); continue }
        if ($classes.Count -eq 0) {
            Write-Output "NO-TEST-CLASS $s12"
            if ($minTests -gt 0) { $counted++; Write-Output "MISSING-TESTS $s12 expected>=$minTests got 0"; $problems.Add("MISSING-TESTS $s12") }   # R7-1 P14: test attributes whose class was not found
            continue
        }
        $counted++
        $wt = Join-Path ([IO.Path]::GetTempPath()) ('red-proof-' + [Guid]::NewGuid().ToString('N').Substring(0, 12))
        $added = $false
        try {
            $add = Invoke-Git @('worktree', 'add', '--detach', $wt, $c.Sha)
            if ($add.Code -ne 0) { $problems.Add("worktree add failed for $s12"); continue }
            $added = $true
            $verify = Join-Path $wt 'scripts/verify.ps1'
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            Push-Location -LiteralPath $wt
            try {
                $built = $false
                if (Test-Path -LiteralPath $verify -PathType Leaf) {
                    & $psExe -NoProfile -File $verify -Stage build 2>&1 | Out-Null
                    $built = ($LASTEXITCODE -eq 0)
                }
                if (-not $built) { Write-Output "RED-COMPILE $s12"; $problems.Add("RED-COMPILE $s12"); continue }
                $filter = (@($classes | ForEach-Object { "FullyQualifiedName~.$($_.Short)." } | Select-Object -Unique) -join '|')
                $targs = @('-NoProfile', '-File', $verify, '-Stage', 'test', '-NoRestore')
                if (Select-String -LiteralPath $verify -Pattern '\$NoLint' -Quiet) { $targs += '-NoLint' }
                if (Select-String -LiteralPath $verify -Pattern '\$StageBelowMB' -Quiet) { $targs += @('-StageBelowMB', '0') }   # one trx, never the two-pass staged run
                $targs += @('-Filter', $filter)
                $tmpDir = [IO.Path]::GetTempPath()
                $before = @{}
                foreach ($t in @(Get-ChildItem -LiteralPath $tmpDir -Filter 'ryzhuk-verify-*.trx' -File -ErrorAction SilentlyContinue)) { $before[$t.FullName] = $true }
                $started = Get-Date
                & $psExe @targs 2>&1 | Out-Null
            }
            finally { Pop-Location; $ErrorActionPreference = $prev }
            $expected = New-Object 'System.Collections.Generic.HashSet[string]'
            foreach ($k in $classes) { [void]$expected.Add($k.Full) }
            $accepted = @()   # trx written by this run whose every result is a method declared in a filtered class of the changed files
            foreach ($t in @(Get-ChildItem -LiteralPath $tmpDir -Filter 'ryzhuk-verify-*.trx' -File -ErrorAction SilentlyContinue)) {
                if ($before.ContainsKey($t.FullName) -or $t.LastWriteTime -lt $started.AddSeconds(-2)) { continue }
                $rs = Read-Trx $t.FullName $started
                if ($null -eq $rs -or @($rs).Count -eq 0) { continue }
                $foreign = @($rs | Where-Object { -not $expected.Contains($_.Full) -or (-not $unparsedSet.Contains($_.Full) -and -not $declaredSet.Contains($_.Full + '|' + $_.Method)) })
                if ($foreign.Count -eq 0) { $accepted += , @($rs) }
            }
            if ($accepted.Count -eq 0) { Write-Output "NO-RESULTS $s12"; $problems.Add("NO-RESULTS $s12"); continue }
            if ($accepted.Count -gt 1) { Write-Output "NO-RESULTS $s12 (ambiguous: $($accepted.Count) trx)"; $problems.Add("NO-RESULTS $s12 (ambiguous: $($accepted.Count) trx)"); continue }
            $results = @($accepted[0])
            $seen = @{}
            $rawAll = $unparsedRaw.ToString()
            # R7-1 P18: only results of methods the changed files declare (or, for a file that cannot be analysed, name in their raw text) count
            $distinct = @($results | Where-Object { $declaredSet.Contains($_.Full + '|' + $_.Method) -or ($unparsedSet.Contains($_.Full) -and $rawAll -cmatch ('\b' + [regex]::Escape($_.Method) + '\s*\(')) } | ForEach-Object { $_.Full + '.' + $_.Method } | Select-Object -Unique).Count
            if ($distinct -lt $minTests) { Write-Output ("MISSING-TESTS $s12 expected>=$minTests got $distinct"); $problems.Add("MISSING-TESTS $s12") }
            $byName = [ordered]@{}   # Full.Method -> Failed wins over Passed (theory cases share a name)
            foreach ($r in $results) {
                $seen[$r.Full] = $true
                if (-not $classOk.ContainsKey($r.Full)) { $classOk[$r.Full] = $false }   # counts as soon as it has any result (also Skipped)
                if ($r.Outcome -cne 'Failed' -and $r.Outcome -cne 'Passed') { continue }
                $n = $r.Full + '.' + $r.Method
                if (-not $byName.Contains($n) -or $r.Outcome -ceq 'Failed') { $byName[$n] = $r }
            }
            foreach ($k in $classes) {
                if ($k.Tests -and -not $seen.ContainsKey($k.Full)) { Write-Output ('NO-RESULTS-CLASS ' + (Clean-Name $k.Short)); $problems.Add('NO-RESULTS-CLASS ' + (Clean-Name $k.Short)) }
            }
            foreach ($n in $byName.Keys) {
                $r = $byName[$n]
                $disp = Clean-Name "$($r.Class).$($r.Method)"
                if ($r.Outcome -ceq 'Failed') { Write-Output "RED-ASSERT $disp"; $classOk[$r.Full] = $true; continue }
                if (-not $unparsedSet.Contains($r.Full) -and -not $changedSet.Contains($r.Full + '|' + $r.Method)) { $script:oldPass++; continue }   # existing test the commit did not touch
                $uniq = @($results | Where-Object { $_.Method -ceq $r.Method } | ForEach-Object { $_.Full } | Select-Object -Unique).Count -eq 1
                $q = '(?<![A-Za-z0-9_])' + [regex]::Escape($r.Class + '.' + $r.Method) + '(?![A-Za-z0-9_])'
                $anyQ = '[A-Za-z0-9_]\.' + [regex]::Escape($r.Method) + '(?![A-Za-z0-9_])'
                $bare = '(?<![A-Za-z0-9_.])' + [regex]::Escape($r.Method) + '(?![A-Za-z0-9_])'
                $guarded = $false
                foreach ($gl in $guardLines) {
                    if ($gl -cmatch $q) { $guarded = $true; break }
                    if ($gl -cnotmatch $anyQ -and $uniq -and $gl -cmatch $bare) { $guarded = $true; break }
                }
                if ($guarded) { Write-Output "GREEN-GUARD $disp" }
                else { Write-Output "GREEN $disp"; $greens++ }
            }
        }
        finally {
            if ($added) {
                [void](Invoke-Git @('worktree', 'remove', '--force', $wt))
                if (Test-Path -LiteralPath $wt) { Remove-Item -LiteralPath $wt -Recurse -Force -ErrorAction SilentlyContinue }
            }
            [void](Invoke-Git @('worktree', 'prune'))
        }
    }
    if ($counted -eq 0) { Write-Output 'RED-PROOF FAIL: no test: commit changed a test class'; $script:code = 1; return }
    if ($script:oldPass -gt 0) { Write-Output "OLD-PASS count=$($script:oldPass)" }
    foreach ($k in @($classOk.Keys | Sort-Object)) { if (-not $classOk[$k]) { $problems.Add("no RED-ASSERT in " + $k.Substring($k.LastIndexOf('.') + 1)) } }
    if ($greens -gt 0) { $problems.Add("$greens test(s) GREEN before the code") }
    if ($problems.Count -gt 0) { Write-Output ('RED-PROOF FAIL: ' + (($problems | Select-Object -First 4) -join '; ')); $script:code = 1; return }
    if ($classOk.Count -eq 0) { Write-Output 'RED-PROOF FAIL: no test result'; $script:code = 1; return }
    Write-Output 'RED-PROOF OK'
    $script:code = 0
}

$script:code = 1
try { Invoke-Proof }
catch { Write-Output "RED-PROOF FAIL: internal error: $($_.Exception.Message)"; $script:code = 1 }
exit $script:code
