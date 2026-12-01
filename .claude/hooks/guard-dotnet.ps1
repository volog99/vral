# PreToolUse guard for Bash/PowerShell commands:
# 1. Running the assistant host (serve / token / infra) must target a throwaway data dir set in
#    the SAME command: shell env does not persist between tool calls, and the default data dir
#    holds the owner's real token, audit key and database (incident 2026-10-13: token rotated).
# 2. Block verbose raw `dotnet build|test` (huge output, wasted tokens) and steer to
#    scripts/verify.ps1. Only the script itself passes (no quiet-flag escape: raw runs skip the lint, lock and gate-time log); `dotnet restore` is allowed.
$ErrorActionPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'lib/common.ps1')
# Stdin is read as UTF-8 bytes. If the payload is unreadable or carries no string command, the real-host rule is judged on the
# RAW text: ambiguous input that mentions the host must block, never allow.
$payload = Read-HookPayload
$command = [string]$payload.tool_input.command
$ambiguous = $false
if (-not $command) {
    $raw = $script:HookRaw
    if ($raw -and $raw -match 'Ryzhuk\.Assistant\.Host') { $command = $raw; $ambiguous = $true } else { exit 0 }
}
$runsHost = $command -match 'Ryzhuk\.Assistant\.Host' -and $command -notmatch '--check\b' -and
    ($command -match '\bdotnet\s+(run|exec)\b' -or $command -match 'Ryzhuk\.Assistant\.Host(\.exe|\.dll)')
if ($runsHost) {
    $setsData = $command -match 'RYZHUK_ASSISTANT_DATA\s*=\s*\S' -or $command -match '\$env:RYZHUK_ASSISTANT_DATA\s*=\s*\S'
    $realData = $command -match '(?i)AppData[\/]+Local[\/]+RyzhukAssistant'
    if (-not $setsData -or $realData) {
        [Console]::Error.WriteLine('Blocked: running Ryzhuk.Assistant.Host (serve/token/infra) without a throwaway RYZHUK_ASSISTANT_DATA in the same command would touch the owner''s real token, audit key and database. Prefix the same command, e.g. RYZHUK_ASSISTANT_DATA="<temp dir>" RYZHUK_ASSISTANT_PORT=0 RYZHUK_ASSISTANT_MISSIONS_DIR="<temp dir>\missions" dotnet run --project src/Ryzhuk.Assistant.Host ...; never run `token rotate` on the real data dir.')
        exit 2
    }
}
# 3. Same rule as guard-read.ps1 for the shell: dumping a large file whole (`cat f`, `Get-Content f`) is blocked.
if ($command -match '^\s*(cat|type|Get-Content|gc)\s+(-Raw\s+)?["'']?([^|;&<>"'']+?)["'']?\s*$') {
    $file = $Matches[3].Trim() -replace '^/([a-zA-Z])/', '$1:/'
    if ((Test-Path -LiteralPath $file -PathType Leaf) -and (Get-Item -LiteralPath $file).Length -gt (Get-ReadCap)) {
        [Console]::Error.WriteLine("Blocked: $file is over 24 KB; printing it whole floods the context. Locate the lines with Grep -n, then Read with offset and limit <= 400 (or sed -n 'a,bp').")
        exit 2
    }
}
# 4. Text that only MENTIONS dotnet build/test is not a command (HOOK1). Before the build/test check blank out (conservatively: anything
#    unusual stays visible and keeps blocking): (a) heredoc bodies (Bash tool only; opening line = cat/tee/git commit -F -/git commit -m "$(cat, well-formed delimiter, no `#`/open quote before `<<`, no redirect to a file; kept visible unless EVERY other line is empty, a comment or a plain git add|commit|push|status|diff|log / echo line: an allowlist, not a denylist of interpreters, see HOOK1-fix2), (b) the quoted argument of
#    `git commit -m/--message`, (c) a command that is only echo/printf/Write-Output of plain strings. Chained or substituted real commands survive.
$tok = '(?:"[^"`$\\]*"|''[^'']*''|[A-Za-z0-9._:/=,+@%-]+)'
$interp = '(?i)(?<![\w.-])(bash|sh|zsh|dash|ksh|pwsh|powershell|python[\d.]*|py|node|perl|ruby|cmd|eval|source|xargs)(\.exe)?(?![\w-])'
$scan = $command
$isBash = ([string]$payload.tool_name) -ceq 'Bash'    # heredoc blanking only for the Bash tool; a missing/other tool_name blanks no heredoc (fail closed)
function Test-QuotesBalanced([string]$s) {
    $q = ''
    for ($n = 0; $n -lt $s.Length; $n++) {
        $c = [string]$s[$n]
        if ($c -eq '\' -and $q -ne "'") { $n++; continue }
        if ($q -eq '') { if ($c -eq '"' -or $c -eq "'") { $q = $c } }
        elseif ($c -eq $q) { $q = '' }
    }
    return ($q -eq '')
}
function Test-PlainLine([string]$l, [bool]$closer) {
    $t = $l.Trim()
    if ($t -eq '' -or $t.StartsWith('#')) { return $true }
    if ($closer -and $t -ceq ')"') { return $true }
    if ($t -match '[$`;&|<>()\\\x00]') { return $false }
    if (-not (Test-QuotesBalanced $t)) { return $false }
    return ($t -match '^(?:git[ \t]+(?:add|commit|push|status|diff|log)|echo)(?![\w-])')
}
$ErrorActionPreference = 'Stop'   # any failure while blanking falls back to scanning the raw command (fail closed)
$bodyFlags = New-Object System.Collections.Generic.List[bool]    # per line of $scan: true = inside a recognised non-executing heredoc body
try {
if ($scan -match ('\A\s*(echo|printf|Write-Output|Write-Host)[ \t]+' + $tok + '([ \t]+' + $tok + ')*([ \t]*>>?[ \t]*[^\s;&|<>`$()]+)?[ \t]*\r?\n?\z')) {
    $scan = ''
}
else {
    $ls = @($scan -split '\r?\n')
    $out = New-Object System.Collections.Generic.List[string]
    $prior = New-Object System.Collections.Generic.List[string]    # lines outside any recognised heredoc (for the quote-balance check of a later opener)
    $bodyStart = -1; $bodyEnd = -1; $regionTerm = -1; $regionsOff = $false; $pendingHd = $false
    $i = 0
    while ($i -lt $ls.Count) {
        $cur = $i
        $line = $ls[$i]
        $out.Add($line)
        $bodyFlags.Add(($cur -ge $bodyStart -and $cur -le $bodyEnd))
        $i++
        if ($pendingHd) { $regionsOff = $true }    # the previous line had a `<<` that was NOT recognised as a data heredoc: no later region is trusted
        if ($cur -le $regionTerm) { continue }     # inside a recognised heredoc (body or terminator): its text is never searched for openers
        $prior.Add($line)
        $pendingHd = ($line -match '<<')
        # Heredocs exist only in the Bash tool (the PowerShell tool has none: `<<` there is plain text, so nothing is blanked).
        if (-not $isBash -or $line -match '\(\(' -or $line -match $interp) { continue }
        # The delimiter must end at whitespace, ; & | > or end of line (`<<EOF-X` / `<<'EOF'X` are other words: the shell would not end the body at `EOF`).
        $hm = [regex]::Match($line, '(?<=\s)<<(?!<)(-?)\s*(\\?)(["'']?)([A-Za-z_]\w*)\3(?=[\s;&|>]|$)')
        if (-not $hm.Success) { continue }
        $dash = $hm.Groups[1].Value; $quoted = ($hm.Groups[2].Value -or $hm.Groups[3].Value); $delim = $hm.Groups[4].Value
        # Opening line: only an allowlisted consumer of the body (cat / tee / git commit -F - / git commit -m "$(cat), no `#` or open quote before `<<`,
        # and nothing after the delimiter except an optional output redirect.
        $prefix = $line.Substring(0, $hm.Index)
        $remainder = $line.Substring($hm.Index + $hm.Length)
        if ($remainder -notmatch '^\s*$') { continue }    # nothing after the delimiter: no redirect to a file, no pipe, no chain
        $wrapper = $prefix -match '^\s*git\s+(?:-\S+\s+)*commit\b[^"''#`$\\;&|<>]*?\s(?:-[A-Za-z]*m|--message)(?:\s+|=)"\$\(\s*cat\s*$'
        $simple = $false
        if ($prefix -match '^\s*cat(?:\s+[^\s;&|<>`$()''"\\#]+)*\s*$') { $simple = $true }
        elseif ($prefix -match '^\s*tee(?:\s+-[^\s;&|<>`$()''"\\#]*)*\s*$') { $simple = $true }    # tee without a file operand writes no file
        elseif ($prefix -match '^\s*git\s+(?:-\S+\s+)*commit(?:\s+[^\s;&|<>`$()''"\\#]+)*\s*$' -and $prefix -match '\s(?:-F|--file)(?:\s+|=)-(?:\s|$)') { $simple = $true }
        # A heredoc that writes a file (cat > f / tee f): its body is never blanked, but it is still a data region (see Test-BodyMatch).
        $fileSink = (($prefix -match '^\s*cat(?:\s+-[^\s;&|<>`$()''"\\#]*)*\s+>>?\s*[^\s;&|<>`$()''"\\#-][^\s;&|<>`$()''"\\#]*\s*$') -or
            ($prefix -match '^\s*tee(?:\s+-[^\s;&|<>`$()''"\\#]*)*(?:\s+[^\s;&|<>`$()''"\\#-][^\s;&|<>`$()''"\\#]*)+\s*$'))
        if (-not $wrapper -and -not ($simple -and (Test-QuotesBalanced $prefix)) -and -not ($fileSink -and (Test-QuotesBalanced $prefix))) { continue }
        $end = -1
        for ($j = $i; $j -lt $ls.Count; $j++) {
            $t = if ($dash) { $ls[$j].TrimStart("`t") } else { $ls[$j] }
            if ($t -ceq $delim) { $end = $j; break }
        }
        if ($end -lt 0) { continue }
        $body = if ($end -gt $i) { $ls[$i..($end - 1)] -join "`n" } else { '' }
        if (-not $quoted -and $body -match '\$[(\{]|`') { continue }
        # A heredoc that writes a file is a data region ONLY if EVERY body line passes Test-PlainLine (same allowlist of heads as the rest of
        # the command): the file may be run later (`./x.sh`, `. x.sh`, `uv run`, `winpty`...), so prose-looking launcher text is not trusted.
        if ($fileSink -and -not $simple -and -not $wrapper) {
            $bodyPlain = $true
            for ($k = $i; $k -lt $end; $k++) { if (-not (Test-PlainLine $ls[$k] $false)) { $bodyPlain = $false; break } }
            if (-not $bodyPlain) { continue }
        }
        # Data region: only when no earlier text can have opened a quote or a foreign heredoc (otherwise a real command could be dressed up as body).
        $before = if ($prior.Count -gt 1) { @($prior.GetRange(0, $prior.Count - 1)) } else { @() }
        $joined = if ($wrapper) { $before } else { $before + @($prefix) }
        if (-not $regionsOff -and (Test-QuotesBalanced ($joined -join "`n"))) {
            $bodyStart = $i; $bodyEnd = $end - 1; $regionTerm = $end; $pendingHd = $false
        }
        if ($fileSink -and -not $simple -and -not $wrapper) { continue }    # writes a file: body stays visible, never blanked
        # ALLOWLIST (HOOK1-fix2): the body is blanked only if the heredoc writes no file (checked above: no redirect, tee without file) AND every
        # other line (opening line, body and terminator excluded) is empty, a comment, or a plain `git add|commit|push|status|diff|log` / `echo`
        # line with no `$`, backtick, `;`, `&`, `|`, `<`, `>`, parentheses or backslash and balanced quotes (plus the `)"` closer of the commit wrapper).
        # Anything else (make, npm, ./x, a script path, a command substitution...) might run what the heredoc wrote or the body itself: body stays visible.
        $plain = $true
        for ($k = 0; $k -lt $ls.Count; $k++) {
            if ($k -ge ($i - 1) -and $k -le $end) { continue }
            if (-not (Test-PlainLine $ls[$k] $wrapper)) { $plain = $false; break }
        }
        if (-not $plain) { continue }
        $i = $end    # body lines dropped; the terminator line is scanned as a normal line
    }
    $scan = $out -join "`n"
    for ($k = 0; $k -lt 8; $k++) {
        $next = [regex]::Replace($scan, '(?<=\bgit\s+(?:-\S+\s+)*commit\b(?:[^;&|\r\n"'']|""|'''')*\s)(?:-[A-Za-z]*m|--message)(?:\s+|=)(?:"[^"`$\\]*"|''[^'']*'')', '-m ""')
        if ($next -ceq $scan) { break }
        $scan = $next
    }
}
}
catch { $scan = $command; $bodyFlags = New-Object System.Collections.Generic.List[bool] }
$ErrorActionPreference = 'SilentlyContinue'
# 4b. VERIFYPIPE1 (DEC-044): `verify.ps1 ... | tail` hides the BUILD/TEST status (and once ran tests on stale binaries). Walk the blanked text
#     ($scan) outside quotes, split it into segments at newline ; && || & | |& (a redirect `2>&1`, `&>` is not a separator); a segment led by
#     pwsh/powershell (any path) or by verify.ps1 itself and mentioning verify.ps1, that ends in a pipe, is refused. Quoted `-Command "..| .."` text
#     is not looked into (known limit). Fail-open on its own parse error (same as the unreadable-payload path above); the dotnet rule below is unaffected.
function Test-VerifyPiped([string]$s) {
    $q = ''; $seg = New-Object System.Text.StringBuilder
    for ($n = 0; $n -le $s.Length; $n++) {
        $c = if ($n -lt $s.Length) { [string]$s[$n] } else { "`n" }
        if ($q -ne '') {
            [void]$seg.Append($c)
            if ($c -eq '\' -and $q -eq '"' -and $n + 1 -lt $s.Length) { $n++; [void]$seg.Append([string]$s[$n]) } elseif ($c -eq $q) { $q = '' }
            continue
        }
        $next = if ($n + 1 -lt $s.Length) { [string]$s[$n + 1] } else { '' }
        $prev = if ($n -gt 0) { [string]$s[$n - 1] } else { '' }
        $pipe = $false; $sep = $false
        if ($c -eq '"' -or $c -eq "'") { $q = $c }
        elseif ($c -eq '|') { $sep = $true; if ($next -eq '|') { $n++ } else { $pipe = $true; if ($next -eq '&') { $n++ } } }
        elseif ($c -eq '&') {
            if ($prev -eq '>' -or $prev -eq '<' -or $next -eq '>') { }       # redirect: 2>&1, >&2, &>file
            elseif ($seg.ToString().Trim() -eq '') { $c = ' ' }              # leading call operator `& x`
            else { $sep = $true; if ($next -eq '&') { $n++ } }
        }
        elseif ($c -eq ';' -or $c -eq "`n" -or $c -eq "`r") { $sep = $true }
        if ($sep) {
            $t = $seg.ToString().Trim(); [void]$seg.Clear()
            if ($pipe -and $t -match '(?i)verify\.ps1') {
                $head = [regex]::Match($t, '^(?:(?:time|nohup|env|timeout\s+\S+)\s+|[A-Za-z_]\w*=\S*\s+)*["'']?([^\s"'']+)').Groups[1].Value
                $leaf = ($head -split '[\\/]')[-1]
                if ($leaf -match '(?i)^(?:pwsh|powershell)(?:\.exe)?$' -or $leaf -match '(?i)^verify\.ps1$') { return $true }
            }
        }
        else { [void]$seg.Append($c) }
    }
    return $false
}
try { if ($scan -match '(?i)verify\.ps1' -and (Test-VerifyPiped $scan)) {
    [Console]::Error.WriteLine('Blocked: piping scripts/verify.ps1 into another command hides its BUILD/TEST status (and can run tests on stale binaries). Run it with Bash run_in_background and a redirect to a file (`... > file 2>&1`, timeout 7200000), then read the BUILD/TEST lines from the file.')
    exit 2
} } catch { }
$dotnetRx ='\bdotnet(\.exe)?["'']?\s+(build|test)(?![\w-])'    # optional closing quote: `"C:\...\dotnet.exe" build` is a command too
$dotnetMatches = [regex]::Matches($scan, $dotnetRx, 'IgnoreCase')
if ($dotnetMatches.Count -eq 0) { exit 0 }
# 5. PROC-AUDIT-FIX Q8/M1: ALLOWLIST. The words `dotnet build|test` are text, not a command, ONLY when the segment they sit in (text after the last
#    newline ; & | ( ) { } or backtick) starts with a command of a CLOSED set that never executes its arguments ($headRx: echo/printf/Write-Output/
#    Write-Host/cat, grep/rg family, Select-String/sls/findstr, git log|commit). Every other head blocks, known or not: git grep, find -exec, winpty,
#    time, timeout, sudo, env, git bisect run, uv run, coproc, exec, strace, `. dotnet build`, PowerShell `start`, a bare path, a VAR=1 prefix. No
#    wrapper word is ever "recognised" and stripped (that was a denylist), and no list of options is denied per head: a non-git head with ANY
#    long option (--pre, --pager...) blocks; a head that needs a special option simply blocks. The ONE exception is the body of a heredoc that cannot
#    execute it (cat/tee/git commit consumer, see $bodyFlags): there a match is text only when it is mid-sentence prose (Test-BodyMatch); the body of a
#    heredoc that WRITES a file (cat > f, tee f) counts as text only if EVERY body line passes Test-PlainLine (the file may be run later).
#    Also blocking (fail closed): an interpreter/launcher word anywhere, a function or alias definition ($defRx: `f() {`, function, alias,
#    Set-Alias, New-Alias, Set-Item alias:), a pipe into anything but a plain reader, more than 50 matches, or any error here.
#    KNOWN LIMITS (open on main too, NOT closed here): the guard only sees the literal words `dotnet build|test`, so Start-Process dotnet
#    -ArgumentList build, `$d = 'dotnet'; & $d build` and aliases/variables that assemble the command pass. This guard reduces context noise
#    (token waste); it is NOT a security boundary.
$headRx = '(?i)^(?:(?:echo|printf|write-output|write-host|cat|grep|egrep|fgrep|rg|select-string|sls|findstr)(?:\.exe)?|git[ \t]+(?:log|commit))(?=[ \t]|\z)'
$longOptRx = '(?:^|[ \t])--'    # no list of options to deny: a non-git head with ANY long option (rg --pre, grep --include...) simply blocks
$defRx = '(?i)(?<![\w.-])(?:function|alias|set-alias|new-alias|sal|nal)(?![\w-])|\balias:|[\w.:-]\s*\(\s*\)|(?<![\w.-])\(\s*\)\s*\{'    # function/alias definitions can redefine an allowed head
$proseRx = '^(?:[\p{L}\p{N}?]+(?:[.''-][\p{L}\p{N}?]+)*[,:]?[ \t]+)+$'
$segSeps = [char[]]@("`n", "`r", ';', '&', '|', '(', ')', '{', '}', '`')
$wrapRx = '(?i)(?<![\w.-])(?:(?:sudo|doas|runas|env|nice|timeout|stdbuf|setsid)(?:[ \t]+[^\s;&|(){}`]+){0,4}|(?:time|nohup|command|exec|call|start|run|then|do|else|elif|if|while|until|echo|printf|write-output|write-host|set-content|add-content|out-file|tee|cat)|[A-Za-z_]\w*=[^\s;&|(){}`]*)[ \t]*\z'
$launcherRx = '(?i)(?<![\w.-])(wsl|docker|podman|ssh|npx|runas|psexec|invoke-expression|iex|invoke-command|icm|start-process|saps|invoke-item)(\.exe)?(?![\w-])'
$sinkRx = '(?i)^(head|tail|wc|sort|uniq|grep|egrep|fgrep|rg|findstr|less|more|cut|tr|select-object|select|out-string|measure-object|measure|sort-object|where-object|cat)(\.exe)?$'
$sepChars = [char[]]@("`n", "`r", ';', '&', '|', '(', ')', '{', '}', '`', '!', '\', '/')
function Test-DataMatch([string]$s, [int]$idx) {
    if ($idx -le 0) { return $false }
    $pre = $s.Substring(0, $idx)
    $seg = $pre.Substring($pre.LastIndexOfAny($segSeps) + 1).TrimStart(" `t")
    if ($seg -notmatch $headRx) { return $false }                  # not a closed-set non-executing head: command position (fail closed)
    if ($seg -notmatch '(?i)^git[ \t]') {                          # non-git heads: no long option anywhere in the segment (before or after the match)
        $rest = $s.Substring($idx)
        $e = $rest.IndexOfAny($segSeps)
        if ($e -ge 0) { $rest = $rest.Substring(0, $e) }
        if ((($seg + ' ' + $rest) -match $longOptRx)) { return $false }
    }
    return $true
}
# A match inside the body of a heredoc that cannot execute it: text only if mid-sentence prose on its line (no flags, no punctuation, not led by a
# wrapper word). The consumer is cat/tee/git commit and the delimiter is quoted or plain, so this command never runs the body; the prose rule keeps
# `run dotnet build`, `time dotnet build`, `find . -exec dotnet build` and a line-start `dotnet build` blocking in case a later command runs the file.
function Test-BodyMatch([string]$s, [int]$idx) {
    if ($idx -le 0) { return $false }
    $ls = if ($idx -gt 0) { $s.LastIndexOf("`n", $idx - 1) + 1 } else { 0 }
    $lineText = $s.Substring($ls, $idx - $ls).TrimStart(" `t")
    if ($lineText -notmatch $proseRx) { return $false }
    $pre = $s.Substring(0, $idx)
    $p = $pre.TrimEnd(" `t")
    if ($p.Length -gt 400) { $p = $p.Substring($p.Length - 400) }
    for ($n = 0; $n -lt 12; $n++) {
        if ($p.Length -eq 0 -or $sepChars -contains $p[$p.Length - 1]) { return $false }
        $m = [regex]::Match($p, $wrapRx)
        if (-not $m.Success) { break }
        $p = $p.Substring(0, $m.Index).TrimEnd(" `t")
    }
    if ($p.Length -eq 0 -or $sepChars -contains $p[$p.Length - 1]) { return $false }
    # plain word end; non-ASCII (or the `?` an ASCII pipe turns it into) counts as a letter: the stdin decoding of the host may mangle it
    return ([string]$p[$p.Length - 1] -match '[A-Za-z0-9_.,:%?-]|[^\x00-\x7F]')
}
$allData = $false
try {
    $ErrorActionPreference = 'Stop'
    $loose = ($dotnetMatches.Count -gt 50) -or ($scan -match $interp) -or ($scan -match $launcherRx) -or ($scan -match $defRx)
    if (-not $loose) {
        foreach ($pm in [regex]::Matches($scan, '(?<!\|)\|(?!\|)[ \t]*([^\s;&|()]*)')) {
            if ($pm.Groups[1].Value -notmatch $sinkRx) { $loose = $true; break }
        }
    }
    if (-not $loose) {
        $allData = $true
        foreach ($dm in $dotnetMatches) {
            $lineNo = [regex]::Matches($scan.Substring(0, $dm.Index), "`n").Count
            $inBody = ($lineNo -lt $bodyFlags.Count) -and $bodyFlags[$lineNo]
            $isData = if ($inBody) { Test-BodyMatch $scan $dm.Index } else { Test-DataMatch $scan $dm.Index }
            if (-not $isData) { $allData = $false; break }
        }
    }
}
catch { $allData = $false }
$ErrorActionPreference = 'SilentlyContinue'
if ($allData) { exit 0 }
# Allowed only as ONE plain verify.ps1 invocation: no newline/;/&/| chaining, no quoted -Command prefix (verify.ps1 only in a comment or another segment does not count).
if ($command -match '^\s*(powershell|pwsh)(\.exe)?\s[^;&|\r\n"''`]*-File\s+\S*verify\.ps1[^;&|\r\n]*$' -and $command -notmatch '\s-c(ommand)?\s') { exit 0 }
[Console]::Error.WriteLine('Blocked: raw dotnet build/test floods the context. Use: powershell -NoProfile -File scripts/verify.ps1 [-Stage build|test] [-NoRestore] [-Filter "FullyQualifiedName~X"].')
exit 2
