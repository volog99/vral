<#
.SYNOPSIS
  Mechanical docs sync after a task closes (AUTO1-C, no AI): sets the task's "status" in docs/ROADMAP.json from structured
  data, records the merge hash, then runs scripts/status.ps1 so NEXT.md and docs/PROJECT_STATUS.md follow.
.DESCRIPTION
  -Id       task id exactly as in ROADMAP.json (a bare `045e` also matches `TASK-045e`); must identify ONE object.
  -Outcome  done | partial
  -Merge    7-40 hex digits (stored lower-case in a "merge" field; "completed_on" gets the date for `done` only when absent)
  -Repo     repo root (default: the parent of scripts/); -Roadmap (default <Repo>/docs/ROADMAP.json)
  -Now      ISO timestamp for "updated_at" (default: the current time); a test hook
  -Renderer status (default, scripts/status.ps1) | rz (process v2: `python -I scripts/rz docs --write`, same blocks
            plus the docs/AI-HANDOFF.md GENERATED block); the old renderer stays the default until rz is switched on
  The roadmap is edited as TEXT (a tokenizer finds the string values), never re-serialised: key order, indentation, newline style,
  BOM and non-ASCII text stay byte-for-byte, only the intended values/lines change; "updated_at" at the top is bumped only when
  something changed. The result is re-checked (it must parse and show the new values) before it replaces the file atomically.
  Idempotent: an identical second run changes nothing and prints `NO CHANGE`. CHANGELOG-DECISIONS.md (decisions only) is never touched.
  Concurrent callers are serialised by a named mutex around read-modify-write and status.ps1.
  Exit codes: 0 ok / NO CHANGE, 1 post-edit check or status.ps1 failed (a status.ps1 failure keeps the roadmap edit), 2 usage /
  unreadable or invalid roadmap / id missing or ambiguous, 3 -Merge is not 7-40 hex digits.
.EXAMPLE
  powershell -NoProfile -File scripts/docs-sync.ps1 -Id AUTO1 -Outcome done -Merge 1a2b3c4
#>
[CmdletBinding()]
param(
    [string]$Id = '',
    [string]$Outcome = '',
    [string]$Merge = '',
    [string]$Repo = '',
    [string]$Roadmap = '',
    [string]$Now = '',
    [string]$Renderer = 'status'
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$strictUtf8 = New-Object System.Text.UTF8Encoding($false, $true)
$maxBytes = 10MB

function Fail([int]$code, [string]$msg) { [Console]::Error.WriteLine("docs-sync: $msg"); exit $code }

# ---- arguments (nothing is read or written before every check passed)
if ($Id -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._ -]{0,63}\z' -or $Id.Contains('..') -or $Id.EndsWith(' ')) { Fail 2 "bad -Id (letters, digits, . _ - and inner spaces; 1-64 chars): '$Id'" }
if ($Outcome -cne 'done' -and $Outcome -cne 'partial') { Fail 2 "-Outcome must be done or partial: '$Outcome'" }
if (-not $Merge) { Fail 2 '-Merge is required (7-40 hex digits)' }
if ($Merge -cnotmatch '\A[0-9a-fA-F]{7,40}\z') { Fail 3 '-Merge must be 7-40 hex digits' }
$Merge = $Merge.ToLowerInvariant()
if (-not $Now) { $Now = [DateTimeOffset]::Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", [Globalization.CultureInfo]::InvariantCulture) }
if ($Now -cnotmatch '\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}[+-]\d{2}:\d{2}\z') { Fail 2 "bad -Now timestamp: '$Now'" }
if (-not $Repo) { $Repo = Split-Path -Parent $PSScriptRoot }
if (-not (Test-Path -LiteralPath $Repo -PathType Container)) { Fail 2 "repo directory not found: $Repo" }
$Repo = [IO.Path]::GetFullPath($Repo).TrimEnd('\', '/')
if (-not $Roadmap) { $Roadmap = Join-Path $Repo 'docs/ROADMAP.json' }
if (-not (Test-Path -LiteralPath $Roadmap -PathType Leaf)) { Fail 2 "roadmap not found: $Roadmap" }
$Roadmap = [IO.Path]::GetFullPath($Roadmap)
$statusScript = Join-Path $Repo 'scripts/status.ps1'
if (-not (Test-Path -LiteralPath $statusScript -PathType Leaf)) { Fail 2 "scripts/status.ps1 not found under $Repo" }
$pyExe = ''
if ($Renderer -ceq 'rz') {
    if (-not (Test-Path -LiteralPath (Join-Path $Repo 'scripts/rz/__main__.py') -PathType Leaf)) { Fail 2 "scripts/rz not found under $Repo" }
    $py = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $py) { Fail 2 'python not found on PATH (needed by -Renderer rz)' }
    $pyExe = $py.Source
}
elseif ($Renderer -cne 'status') { Fail 2 "-Renderer must be status or rz: '$Renderer'" }
$today = $Now.Substring(0, 10)

# ---- tokenizer: finds, for every JSON object, its direct keys and the span of their values (no re-serialisation)
$tokenRx = New-Object System.Text.RegularExpressions.Regex('"(?:[^"\\]|\\.)*"|[{}\[\],:]|[^\s{}\[\],:"]+', 'Singleline')
function Get-Objects([string]$text) {
    $stack = New-Object System.Collections.Generic.List[object]
    $objects = New-Object System.Collections.Generic.List[object]
    foreach ($m in $tokenRx.Matches($text)) {
        $t = $m.Value; $c = $t[0]
        $top = if ($stack.Count) { $stack[$stack.Count - 1] } else { $null }
        if ($c -eq '{' -or $c -eq '[') {
            if ($top -and $top.Type -eq 'o') { $top.Expect = 'comma' }
            $stack.Add([pscustomobject]@{ Type = $(if ($c -eq '{') { 'o' } else { 'a' }); Start = $m.Index; End = 0; Expect = 'key'; Pending = $null; Keys = @{}; Dups = @{}; Depth = $stack.Count })
        }
        elseif ($c -eq '}' -or $c -eq ']') {
            if (-not $top) { throw 'unbalanced' }
            $top.End = $m.Index + 1
            $stack.RemoveAt($stack.Count - 1)
            if ($top.Type -eq 'o') { $objects.Add($top) }
        }
        elseif ($c -eq ',') { if ($top -and $top.Type -eq 'o') { $top.Expect = 'key'; $top.Pending = $null } }
        elseif ($c -eq ':') { if ($top -and $top.Type -eq 'o') { $top.Expect = 'value' } }
        elseif ($top -and $top.Type -eq 'o') {
            if ($top.Expect -eq 'key' -and $c -eq '"') { $top.Pending = $t.Substring(1, $t.Length - 2); $top.Expect = 'colon' }
            elseif ($top.Expect -eq 'value') {
                $info = [pscustomobject]@{ ValStart = $m.Index; ValEnd = $m.Index + $t.Length; IsString = ($c -eq '"'); Raw = $(if ($c -eq '"') { $t.Substring(1, $t.Length - 2) } else { $t }) }
                if ($top.Keys.ContainsKey($top.Pending)) { $top.Dups[$top.Pending] = $true }
                $top.Keys[$top.Pending] = $info
                $top.Expect = 'comma'
            }
        }
    }
    if ($stack.Count -ne 0) { throw 'unbalanced' }
    return $objects
}
function Find-Targets($objects, [string]$wanted) {
    @($objects | Where-Object { $_.Keys.ContainsKey('id') -and $_.Keys['id'].IsString -and $_.Keys['id'].Raw -ceq $wanted })
}

# ---- everything from here runs under the mutex (read-modify-write + status.ps1)
$sha = [BitConverter]::ToString([Security.Cryptography.SHA1]::Create().ComputeHash($utf8.GetBytes($Roadmap.ToLowerInvariant()))).Replace('-', '')
$mutex = New-Object System.Threading.Mutex($false, "Local\ryzhuk-docs-sync-$sha")
$held = $false
try {
    try { $held = $mutex.WaitOne(60000) } catch [System.Threading.AbandonedMutexException] { $held = $true }
    if (-not $held) { Fail 1 'another docs-sync holds the roadmap lock (waited 60 s)' }

    $size = (Get-Item -LiteralPath $Roadmap).Length
    if ($size -gt $maxBytes) { Fail 2 'roadmap is larger than 10 MB' }
    $raw = [IO.File]::ReadAllBytes($Roadmap)
    $bom = ($raw.Length -ge 3 -and $raw[0] -eq 0xEF -and $raw[1] -eq 0xBB -and $raw[2] -eq 0xBF)
    try { $text = $strictUtf8.GetString($raw, $(if ($bom) { 3 } else { 0 }), $raw.Length - $(if ($bom) { 3 } else { 0 })) } catch { Fail 2 'roadmap is not valid UTF-8' }
    if ($text.IndexOf([char]0) -ge 0) { Fail 2 'roadmap contains a NUL character' }
    try { $parsed = $text | ConvertFrom-Json; if ($null -eq $parsed) { throw 'empty' } } catch { Fail 2 'roadmap is not valid JSON' }
    try { $objects = Get-Objects $text } catch { Fail 2 'roadmap structure could not be read' }

    $targets = @(Find-Targets $objects $Id)
    if ($targets.Count -eq 0 -and $Id -cnotlike 'TASK-*') { $targets = @(Find-Targets $objects "TASK-$Id") }
    if ($targets.Count -eq 0) { Fail 2 "id not found in the roadmap: $Id" }
    if ($targets.Count -gt 1) { Fail 2 "id is ambiguous in the roadmap ($($targets.Count) objects): $Id" }
    $t = $targets[0]
    foreach ($k in 'status', 'merge', 'completed_on') { if ($t.Dups.ContainsKey($k)) { Fail 2 "duplicate key '$k' in the task object" } }
    if (-not $t.Keys.ContainsKey('status') -or -not $t.Keys['status'].IsString) { Fail 2 'the task object has no string "status"' }
    foreach ($k in 'merge', 'completed_on') { if ($t.Keys.ContainsKey($k) -and -not $t.Keys[$k].IsString) { Fail 2 "\"$k\" is not a string in the task object" } }
    $root = @($objects | Where-Object { $_.Depth -eq 0 })
    if ($root.Count -ne 1 -or -not $root[0].Keys.ContainsKey('updated_at') -or -not $root[0].Keys['updated_at'].IsString -or $root[0].Dups.ContainsKey('updated_at')) { Fail 2 'the roadmap has no top-level string "updated_at"' }

    # ---- planned edits: (Start, End, Text) over the original text
    $edits = New-Object System.Collections.Generic.List[object]
    function Add-Replace($info, [string]$value) {
        if ($info.Raw -cne $value) { $edits.Add([pscustomobject]@{ Start = $info.ValStart + 1; End = $info.ValEnd - 1; Text = $value }) }
    }
    Add-Replace $t.Keys['status'] $Outcome
    $nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
    $newMembers = New-Object System.Collections.Generic.List[object]
    if ($t.Keys.ContainsKey('merge')) { Add-Replace $t.Keys['merge'] $Merge } else { $newMembers.Add(@('merge', $Merge)) }
    if ($Outcome -ceq 'done' -and -not $t.Keys.ContainsKey('completed_on')) { $newMembers.Add(@('completed_on', $today)) }
    if ($newMembers.Count -gt 0) {
        $sv = $t.Keys['status']
        $keyStart = $text.LastIndexOf('"status"', $sv.ValStart, [StringComparison]::Ordinal)
        $lineStart = $text.LastIndexOf("`n", [Math]::Max(0, $keyStart - 1)) + 1
        $prefix = $text.Substring($lineStart, $keyStart - $lineStart)
        $after = $sv.ValEnd
        while ($after -lt $text.Length -and ($text[$after] -eq ' ' -or $text[$after] -eq "`t")) { $after++ }
        $hasComma = ($after -lt $text.Length -and $text[$after] -eq ',')
        $rest = $after + $(if ($hasComma) { 1 } else { 0 })
        while ($rest -lt $text.Length -and ($text[$rest] -eq ' ' -or $text[$rest] -eq "`t")) { $rest++ }
        $ownLine = ($prefix.Trim() -eq '') -and ($rest -ge $text.Length -or $text[$rest] -eq "`r" -or $text[$rest] -eq "`n")
        $ins = New-Object System.Text.StringBuilder
        foreach ($mem in $newMembers) {
            $pair = '"' + $mem[0] + '": "' + $mem[1] + '"'
            if ($ownLine) { [void]$ins.Append($(if ($hasComma) { $nl + $prefix + $pair + ',' } else { ',' + $nl + $prefix + $pair })) }
            else { [void]$ins.Append($(if ($hasComma) { ' ' + $pair + ',' } else { ', ' + $pair })) }
        }
        $pos = if ($hasComma) { $after + 1 } else { $sv.ValEnd }
        $edits.Add([pscustomobject]@{ Start = $pos; End = $pos; Text = $ins.ToString() })
    }
    if ($edits.Count -eq 0) {
        Write-Output "NO CHANGE $Id already $Outcome (merge $Merge)"
        exit 0
    }
    Add-Replace $root[0].Keys['updated_at'] $Now

    $new = $text
    foreach ($e in @($edits | Sort-Object -Property Start -Descending)) { $new = $new.Substring(0, $e.Start) + $e.Text + $new.Substring($e.End) }

    # ---- re-check the result before touching the file
    try {
        $check = $new | ConvertFrom-Json
        $tt = @(Find-Targets (Get-Objects $new) $t.Keys['id'].Raw)
        if ($null -eq $check -or $tt.Count -ne 1 -or $tt[0].Keys['status'].Raw -cne $Outcome -or $tt[0].Keys['merge'].Raw -cne $Merge) { throw 'mismatch' }
    }
    catch { Fail 1 'post-edit check failed; the roadmap was not changed' }

    $bytes = $utf8.GetBytes($new)
    if ($bom) { $bytes = [byte[]](0xEF, 0xBB, 0xBF) + $bytes }
    $tmp = Join-Path (Split-Path -Parent $Roadmap) ('.' + [IO.Path]::GetFileName($Roadmap) + '.' + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.tmp')
    try {
        [IO.File]::WriteAllBytes($tmp, $bytes)
        [IO.File]::Replace($tmp, $Roadmap, [NullString]::Value)
    }
    catch { if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }; Fail 2 "cannot write the roadmap: $($_.Exception.Message)" }
    Write-Output "SYNCED $Id $Outcome merge $Merge"

    # ---- NEXT.md / PROJECT_STATUS.md follow from the roadmap
    if ($Renderer -ceq 'rz') {
        # process v2: `rz docs --write` renders the same blocks (byte-identical) plus the AI-HANDOFF GENERATED block
        $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $statusOut = (& $pyExe '-I' (Join-Path $Repo 'scripts/rz') 'docs' '--write' '--repo' $Repo | Out-String)
        $code = $LASTEXITCODE
        $ErrorActionPreference = $old
    }
    else {
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = 'powershell.exe'
        $psi.Arguments = '-NoProfile -File "' + $statusScript.Replace('"', '') + '"'
        $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
        $p = [Diagnostics.Process]::Start($psi)
        $errTask = $p.StandardError.ReadToEndAsync()
        $statusOut = $p.StandardOutput.ReadToEnd()
        $p.WaitForExit()
        $code = $p.ExitCode; $p.Dispose()
    }
    foreach ($line in @($statusOut -split '\r?\n' | Where-Object { $_ } | Select-Object -First 6)) { Write-Output $line }
    if ($code -ne 0) { Fail 1 "status.ps1 exited $code (the roadmap edit is kept; run scripts/status.ps1)" }
    exit 0
}
finally {
    if ($held) { try { $mutex.ReleaseMutex() } catch { } }
    $mutex.Dispose()
}
