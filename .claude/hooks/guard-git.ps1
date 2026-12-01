# PreToolUse guard for Bash|PowerShell (process v2 stage 7b): git history safety for agents.
# Parses the command like the shell it guards: quotes are removed from tokens (not blanked), commands split on unquoted
# && || ; | & newline ( ) { } and backtick, $(...) is parsed recursively (quoted or not), heredoc bodies and herestrings are
# read, and EVERY git invocation of every segment is checked (case-insensitive, optional .exe, path or quoted forms, `&` call
# operator). Text that only MENTIONS a push inside quotes is not a command, except: the body of a $(...) / `...`, the string
# given to a shell (bash/sh/cmd/powershell/pwsh -c|-Command|-EncodedCommand, eval, iex), `git submodule foreach` and
# `Start-Process git -ArgumentList`, and a heredoc body. A quoted-delimiter heredoc read by `cat` inside the argument of a
# `git commit` (the usual `-m "$(cat <<'EOF' ... EOF)"`) is data.
# Blocks (exit 2, reason on stderr): `git push`/`send-pack` with --force / -f / --force-with-lease / --mirror / --all /
# --branches (or any long-option prefix), a +refspec, a glob or ':' refspec, a push to main/master by any refspec form
# (refs/ and heads/ stripped), a bare/HEAD push while the cwd branch is main/master, any -c/--config-env on a push;
# `git -c alias.*|include.*|includeIf.*`; GIT_CONFIG* / HOME / XDG_CONFIG_HOME / USERPROFILE assignments; `git config`
# writes of alias.*, include*, push.*, remote.*.push|mirror|pushurl, url.*.pushInsteadOf, branch.*.pushRemote, -e/edit;
# `git update-ref` of main/master or --stdin; `git branch` force-delete (-D, -d -f, --delete --force, any spelling) of any
# branch other than the one checked out in the payload cwd (no cwd/branch known = block). Fail closed: a push/send-pack/
# update-ref/branch/config/submodule word holding a $variable, backslash, backtick or control char, or a git segment cut
# mid-word by ( ) { } or backtick (unless its subcommand is read-only/safe), or a guarded subcommand with no literal git.
# Unparseable (unterminated quote, substitution or heredoc) command that mentions git = block. Unreadable payload: blocks
# only when the raw text itself shows a force push or a push to main (fail closed where it matters), else allows.
# Round 3: `git remote add --mirror*` / `remote set-url --push`; a git whose subcommand word is cut by { } , ( or an
# expression/splat (@x); a bare/HEAD push or an own-branch delete in a command that changes the repo (cd/pushd/popd/
# Set-Location/sl/chdir, --git-dir/--work-tree, GIT_DIR/GIT_WORK_TREE, -C twice); a guarded subcommand after xargs/
# parallel/find -exec (arguments added at run time); a force-delete with no name; -c/config of exec-capable keys
# (core.fsmonitor|sshCommand|hooksPath|pager|editor|askPass|gitProxy, credential helpers, protocol.*); --receive-pack/
# --upload-pack/--exec (clone/ls-remote -u); update-ref of HEAD/@ or -d of a branch; `push <local path>` deleting a
# branch; checkout -B / switch -C of main/master.
# SETTINGS2: a deleting push (--delete, -d, ':ref') is blocked to ANY remote (settings rules see raw text, quotes and TABs
# included, so their deny globs miss a quoted ':ref').
# DEC-038 (PERMASK1, owner 2026-10-29: zero permission prompts): this hook never asks. The only push that passes is
# `git push [-q|--quiet|-u|--set-upstream]... origin task/<name>` (or task/<name>:task/<name>), in a repo that can be
# verified, where `git remote get-url --push --all origin` in the cwd prints exactly one line matching the pinned owner
# repo ($PinnedOriginRe); PERMASK1FIX2: when $env:CLAUDE_CODE_REMOTE is exactly 'true' (Claude Code cloud session) the one
# line may instead be the cloud git proxy http://local_proxy@127.0.0.1:<port>/git/RyzhukAI/RyzhukAssistant[.git]
# ($CloudProxyOriginRe); force, delete, main/master and --repo still block there. Every other push or send-pack (other
# flag, remote, URL, --repo, refspec, unpinned or unreadable origin, cd/-C variable/--git-dir) is blocked with the accepted form. Self-test: scripts/tests/guard-git-push-selftest.ps1.
# git config writes of remote.*/url.* (set, --add, --replace-all, --unset*,
# --rename-section, --remove-section, or a --get placed after the key) are blocked.
# Exit codes: 0 allow, 2 block. Never 1: any unexpected exception is trapped and blocks (exit 2).
# Self-test: guard-git.selftest.ps1.
trap { try { [Console]::Error.WriteLine('Blocked: guard-git internal error (fail closed).') } catch { }; exit 2 }
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib/common.ps1')

$script:Guarded = @('push', 'send-pack', 'update-ref', 'branch', 'config', 'submodule', 'remote')
$script:RepoMoved = $false
$script:MoveWords = @('cd', 'chdir', 'pushd', 'popd', 'set-location', 'push-location', 'pop-location', 'sl')
$script:MoveRe = '(?i)(^|[\s;&|(){}])(cd|chdir|pushd|popd|set-location|push-location|pop-location|sl)([\s;&|(){}]|$)|GIT_(DIR|WORK_TREE|COMMON_DIR)|--(git-dir|work-tree)|currentdirectory'
$script:ExecCfgRe = '(?i)^\s*(core\.(fsmonitor|sshcommand|hookspath|pager|editor|askpass|gitproxy)|credential\.(.+\.)?helper|protocol\.)'
$script:GrepHeads = @('grep', 'egrep', 'fgrep', 'rg', 'select-string', 'sls', 'findstr')
$script:Shells = @('bash', 'sh', 'zsh', 'dash', 'ksh', 'fish', 'su', 'wsl', 'cmd', 'powershell', 'pwsh', 'eval', 'iex', 'invoke-expression')
$script:SafeSubs = @('status', 'log', 'diff', 'show', 'add', 'commit', 'fetch', 'merge', 'rev-parse', 'rev-list', 'ls-files', 'blame',
    'describe', 'cat-file', 'for-each-ref', 'show-ref', 'version', 'help', 'checkout', 'switch', 'restore', 'stash', 'worktree', 'tag', 'pull')

function Block([string]$what) {
    [Console]::Error.WriteLine("Blocked: $what. Pushes go through scripts/close-task.ps1 -Push (task branches only, never force, never main); a branch is deleted only by its own task flow.")
    exit 2
}

# 'mentions git' after removing what a shell drops inside a word (quotes, backslash, backtick, empty $() / ${})
function Test-MentionsGit([string]$s) { return (($s -replace '\$\(\s*\)|\$\{\s*\}|[`''"\\]', '') -match '(?i)git|powershell|pwsh|push|update-ref|send-pack') }
function Get-Leaf([string]$tok) { return (($tok -split '[\\/]')[-1].ToLowerInvariant() -replace '\.exe$', '') }
function Test-GitName([string]$tok) { return ((Get-Leaf $tok) -eq 'git') }
function Get-RefTail([string]$r) {
    $r = $r -replace '/{2,}', '/'
    if ($r -imatch '^refs/') { $r = $r.Substring(5) }
    if ($r -imatch '^heads/') { $r = $r.Substring(6) }
    return $r
}

# One shell word from $k (quotes removed); stops at whitespace or ; & | ( ) < >. $null when a quote is unterminated.
function Read-Word([string]$t, [int]$k) {
    $n = $t.Length; $w = New-Object System.Text.StringBuilder; $q = $false
    while ($k -lt $n -and -not [char]::IsWhiteSpace($t[$k]) -and ';&|()<>'.IndexOf($t[$k]) -lt 0) {
        $c = $t[$k]
        if ($c -eq "'" -or $c -eq '"') {
            $q = $true; $e = $t.IndexOf($c, $k + 1); if ($e -lt 0) { return $null }
            [void]$w.Append($t.Substring($k + 1, $e - $k - 1)); $k = $e + 1; continue
        }
        if ($c -eq '\') { $q = $true; if ($k + 1 -lt $n) { [void]$w.Append($t[$k + 1]) }; $k += 2; continue }
        [void]$w.Append($c); $k++
    }
    return @{ Text = $w.ToString(); End = $k; Quoted = $q }
}

# true when the tokens are `git [global options] commit ...` (-c k=v, -C dir and the other two-word options skipped)
function Test-CommitHead($tokens) {
    if ($tokens.Count -lt 2 -or -not (Test-GitName $tokens[0])) { return $false }
    $k = 1
    while ($k -lt $tokens.Count -and $tokens[$k].StartsWith('-')) {
        if ($tokens[$k] -cin '-c', '-C', '--config-env', '--git-dir', '--work-tree', '--namespace') { $k += 2 } else { $k++ }
    }
    return ($k -lt $tokens.Count -and $tokens[$k] -ceq 'commit')
}

# Reads shell text from $i into $R.Segs (@{Tokens; Touched}) and $R.Bodies (texts to scan as commands).
# Returns the index after the closing ')' ($stopParen) or the text length; -1 when something is unterminated.
function Read-Shell($R, [string]$t, [int]$i, [bool]$stopParen, [bool]$commitCtx, [int]$depth) {
    if ($depth -gt 8) { Block 'nested command substitution too deep to verify' }
    $n = $t.Length
    $tokens = New-Object System.Collections.ArrayList
    $sb = New-Object System.Text.StringBuilder
    $st = @{ Has = $false; Touch = $false; Paren = 0 }
    $docs = New-Object System.Collections.ArrayList
    $endTok = { if ($st.Has) { [void]$tokens.Add($sb.ToString()) }; [void]$sb.Clear(); $st.Has = $false }
    $endSeg = { & $endTok; if ($tokens.Count) { [void]$R.Segs.Add(@{ Tokens = [string[]]$tokens.ToArray(); Touched = $st.Touch }) }; $tokens.Clear(); $st.Touch = $false }
    while ($i -lt $n) {
        $ch = $t[$i]
        if ($ch -eq "'") {
            $j = $t.IndexOf("'", $i + 1)
            if ($j -lt 0) { return -1 }
            [void]$sb.Append($t.Substring($i + 1, $j - $i - 1)); $st.Has = $true; $i = $j + 1; continue
        }
        if ($ch -eq '"') {
            $j = $i + 1; $closed = $false; $st.Has = $true
            while ($j -lt $n) {
                $c2 = $t[$j]
                if ($c2 -eq '\' -and $j + 1 -lt $n -and '"\$`'.IndexOf($t[$j + 1]) -ge 0) { [void]$sb.Append($t[$j + 1]); $j += 2; continue }
                if ($c2 -eq '"') { $closed = $true; break }
                if ($c2 -eq '$' -and $j + 1 -lt $n -and $t[$j + 1] -eq '(') {
                    $e = Read-Shell $R $t ($j + 2) $true (Test-CommitHead $tokens) ($depth + 1)
                    if ($e -lt 0) { return -1 }
                    [void]$sb.Append('$'); $j = $e; continue
                }
                if ($c2 -eq '`') {
                    $e = $t.IndexOf('`', $j + 1)
                    if ($e -lt 0) { return -1 }
                    [void]$R.Bodies.Add($t.Substring($j + 1, $e - $j - 1)); [void]$sb.Append('$'); $j = $e + 1; continue
                }
                [void]$sb.Append($c2); $j++
            }
            if (-not $closed) { return -1 }
            $i = $j + 1; continue
        }
        if ($ch -eq "`n" -or $ch -eq "`r") {
            & $endSeg
            if ($ch -eq "`r" -or -not $docs.Count) { $i++; continue }
            $pos = $i + 1
            foreach ($d in $docs) {
                $start = $pos; $found = $false; $body = ''
                while ($true) {
                    $e = $t.IndexOf("`n", $pos); $last = $e -lt 0; if ($last) { $e = $n }
                    $line = $t.Substring($pos, $e - $pos).TrimEnd("`r")
                    if ($d.Strip) { $line = $line.TrimStart("`t") }
                    if ($line -ceq $d.Delim) { $body = $t.Substring($start, $pos - $start); $pos = [Math]::Min($e + 1, $n); $found = $true; break }
                    if ($last) { break }
                    $pos = $e + 1
                }
                if (-not $found) { return -1 }
                $isData = (($d.Cat -and $commitCtx) -or $d.Commit) -and ($d.Quoted -or $body -notmatch '\$\(|`')
                if (-not $isData) { [void]$R.Bodies.Add($body) }
            }
            $docs.Clear(); $i = $pos; continue
        }
        if ([char]::IsWhiteSpace($ch)) { & $endTok; $i++; continue }
        if ($ch -eq '\') {
            [void]$sb.Append('\'); if ($i + 1 -lt $n) { [void]$sb.Append($t[$i + 1]) }; $st.Has = $true; $i += 2; continue
        }
        if ($ch -eq '<' -and $i + 1 -lt $n -and $t[$i + 1] -eq '<' -and -not ($i + 2 -lt $n -and $t[$i + 2] -eq '<')) {
            & $endTok
            $k = $i + 2; $strip = $false
            if ($k -lt $n -and $t[$k] -eq '-') { $strip = $true; $k++ }
            while ($k -lt $n -and ($t[$k] -eq ' ' -or $t[$k] -eq "`t")) { $k++ }
            $w = Read-Word $t $k
            if ($null -eq $w -or -not $w.Text) { return -1 }
            $head = if ($tokens.Count) { Get-Leaf $tokens[0] } else { '' }
            # `git commit -F - <<'EOF'` reads its heredoc as the message: data, like `cat <<'EOF'` inside a commit argument
            [void]$docs.Add(@{ Delim = $w.Text; Strip = $strip; Quoted = $w.Quoted; Cat = ($head -ceq 'cat'); Commit = (Test-CommitHead $tokens) })
            $i = $w.End; continue
        }
        if ($ch -eq '<' -or $ch -eq '>') {
            # redirection: a glued fd number (2>) is not a word; the target is a file name, not an argument
            if ($st.Has -and $sb.ToString() -match '^(\d+|\*)$') { [void]$sb.Clear(); $st.Has = $false } else { & $endTok }
            $k = $i; $ops = ''
            while ($k -lt $n -and '<>&|'.IndexOf($t[$k]) -ge 0) { $ops += $t[$k]; $k++ }
            while ($k -lt $n -and ($t[$k] -eq ' ' -or $t[$k] -eq "`t")) { $k++ }
            $w = Read-Word $t $k
            if ($null -eq $w) { return -1 }
            if ($ops.StartsWith('<<<') -or $w.Text -match '\$\(|`') { [void]$R.Bodies.Add($w.Text) }
            $i = [Math]::Max($w.End, $i + 1); continue
        }
        if ($ch -eq '&' -or $ch -eq '|' -or $ch -eq ';') { & $endSeg; $i++; continue }
        if ('(){}`'.IndexOf($ch) -ge 0) {
            if ($ch -eq '(' -and $st.Has -and $sb.ToString().EndsWith('$')) {
                # unquoted $( ... ): parsed in place; its value is unknown, so the word keeps its '$'
                $e = Read-Shell $R $t ($i + 1) $true (Test-CommitHead $tokens) ($depth + 1)
                if ($e -lt 0) { return -1 }
                $i = $e; continue
            }
            if ($ch -eq '(') { $st.Paren++ }
            if ($ch -eq ')') {
                if ($stopParen -and $st.Paren -eq 0) { & $endSeg; return $i + 1 }
                if ($st.Paren -gt 0) { $st.Paren-- }
            }
            # a metachar touching a word (on either side) splits one shell word: both pieces are marked touched.
            # Exceptions (no word is split): a '(' that opens a segment (subshell / PowerShell grouping) does not touch
            # the word after it, and a ')' does not touch the word before it (it only touches a word glued after it).
            $nx = if ($i + 1 -lt $n) { $t[$i + 1] } else { ' ' }
            $after = -not [char]::IsWhiteSpace($nx) -and ';&|'.IndexOf($nx) -lt 0
            if ($ch -eq '(' -and -not $st.Has -and $tokens.Count -eq 0) { $after = $false }
            $before = $st.Has -and $ch -ne ')'
            if ($before -or ($after -and $ch -ne ')')) { $st.Touch = $true }
            & $endSeg
            if ($before -or $after) { $st.Touch = $true }
            $i++; continue
        }
        [void]$sb.Append($ch); $st.Has = $true; $i++
    }
    & $endSeg
    if ($stopParen -or $docs.Count) { return -1 }
    return $n
}

# long option name (before '=') is a prefix, of at least 3 chars ('--f'), of one of $full names
function Test-LongPrefix([string]$arg, [string[]]$full) {
    if (-not $arg.StartsWith('--')) { return $false }
    $name = ($arg -split '=', 2)[0]
    if ($name.Length -lt 3) { return $false }
    foreach ($f in $full) { if ($f.StartsWith($name, [StringComparison]::Ordinal)) { return $true } }
    return $false
}

function Get-CwdBranch([string]$dir) {
    # '' = unknown (callers fail closed on it). Native stderr must not turn into a terminating error under 'Stop'.
    $ErrorActionPreference = 'Continue'
    try {
        if ($dir -and (Test-Path -LiteralPath $dir -PathType Container)) {
            return ((& git -C $dir branch --show-current 2>$null) -join '').Trim()
        }
    }
    catch { }
    return ''
}

# Pinned owner repository (NEXT.md line 6 and docs/architecture/LOCAL_PERSONAL_AI_REPOSITORY.md: RyzhukAI/RyzhukAssistant).
# Never taken from git config at run time: that is the value an attacker would change.
$script:PinnedOriginRe = '^https://github\.com/RyzhukAI/RyzhukAssistant(\.git)?$'
# PERMASK1FIX2: Claude Code cloud sessions (CLAUDE_CODE_REMOTE=true, cloud-session-start.sh) push through a local git
# proxy; that origin form (port 1-5 ASCII digits) is accepted only when the env var is exactly 'true'.
$script:CloudProxyOriginRe = '^http://local_proxy@127\.0\.0\.1:[0-9]{1,5}/git/RyzhukAI/RyzhukAssistant(\.git)?\z'
# true only when `git remote get-url --push --all origin` in $dir prints exactly one line equal to the pinned repo
# (or, in a cloud session, the cloud proxy form)
function Test-OriginPinned([string]$dir) {
    $ErrorActionPreference = 'Continue'
    try {
        if (-not $dir -or -not (Test-Path -LiteralPath $dir -PathType Container)) { return $false }
        $lines = @(& git -C $dir remote get-url --push --all origin 2>$null)
        if ($LASTEXITCODE -ne 0) { return $false }
        $lines = @($lines | ForEach-Object { ([string]$_).TrimEnd("`r") } | Where-Object { $_ -ne '' })
        if ($lines.Count -ne 1) { return $false }
        if ($lines[0] -cmatch $script:PinnedOriginRe) { return $true }
        return ([string]$env:CLAUDE_CODE_REMOTE -ceq 'true' -and $lines[0] -cmatch $script:CloudProxyOriginRe)
    }
    catch { return $false }
}

# a token that changes the directory or repository the next git runs in
function Test-MoveToken([string]$tok) {
    return ((Get-Leaf $tok) -in $script:MoveWords -or $tok -match '(?i)GIT_(DIR|WORK_TREE|COMMON_DIR)|^--(git-dir|work-tree)|currentdirectory')
}

function Test-GitInvocation([string[]]$rest, [string]$cwd, [bool]$touched, $R, [bool]$runtime = $false) {
    # skip git's own options to find the subcommand
    $k = 0; $dirOpt = ''; $cfg = $false; $moved = $false; $dirCount = 0
    while ($k -lt $rest.Count -and $rest[$k].StartsWith('-')) {
        $o = $rest[$k]; $key = $null
        if ($o -ceq '-c' -or $o -ceq '--config-env') { $key = if ($k + 1 -lt $rest.Count) { $rest[$k + 1] } else { '' }; $k += 2 }
        elseif ($o -cmatch '^-c(.+)$' -or $o -cmatch '^--config-env=(.*)$') { $key = $Matches[1]; $k++ }
        if ($null -ne $key) {
            $cfg = $true
            if ($key -match '(?i)^\s*(alias|include|includeif)\.') { Block 'git -c alias.*/include.* (it can hide a forced push)' }
            if ($key -match $script:ExecCfgRe) { Block 'git -c of a key that runs a program (fsmonitor, sshCommand, hooksPath, pager, editor, credential helper, protocol)' }
            continue
        }
        if ($o -ceq '-C') { $dirCount++; if ($k + 1 -lt $rest.Count) { $dirOpt = $rest[$k + 1] }; $k += 2; continue }
        if ($o -cmatch '^-C.') { $dirCount++; $dirOpt = $o.Substring(2); $k++; continue }
        if ($o -match '(?i)^--(git-dir|work-tree)') { $moved = $true }
        if ($o -in '--git-dir', '--work-tree', '--namespace', '--exec-path', '--super-prefix', '--attr-source') { $k += 2; continue }
        $k++
    }
    if ($dirCount -gt 1) { $moved = $true }
    if ($k -ge $rest.Count) {
        if ($touched) { Block 'git whose subcommand is cut by ( ) { } , or backtick (expansion or expression)' }
        return
    }
    $sub = $rest[$k]
    $args2 = @(if ($k + 1 -lt $rest.Count) { $rest[($k + 1)..($rest.Count - 1)] })
    if ($sub -match '[\s,]') {
        # one word holding several (Start-Process git -ArgumentList 'push -f'): split it and check again
        $pre = @(if ($k) { $rest[0..($k - 1)] })
        Test-GitInvocation ([string[]](@($pre) + @($sub -split '[\s,]+' | Where-Object { $_ }) + @($args2))) $cwd $touched $R $runtime
        return
    }
    if ($sub -match '[$\\`@{}\x00-\x1f]') { Block "git subcommand '$sub' is not a literal word" }
    if ($touched -and $sub -notin $script:SafeSubs) { Block "git $sub cut by a mid-word ( ) { } or backtick (substitution, expansion or escape)" }
    if ($runtime -and $sub -in $script:Guarded) { Block "git $sub after xargs/parallel/find -exec (arguments added at run time)" }
    if ($sub -in $script:Guarded) {
        foreach ($a in $args2) {
            if ($a -match '[$\\`\x00-\x1f]') { Block "git $sub with a variable, escape or control character in an argument" }
            if ($a -match '^@[A-Za-z_]') { Block "git $sub with a PowerShell splat argument" }
        }
    }
    $workDir = $cwd
    if ($dirOpt) { $workDir = if ([IO.Path]::IsPathRooted($dirOpt) -or -not $cwd) { $dirOpt } else { Join-Path $cwd $dirOpt } }
    $ownBranchUnsafe = $moved -or $script:RepoMoved

    if ($sub -in 'push', 'send-pack', 'fetch', 'pull', 'clone', 'ls-remote', 'archive') {
        foreach ($a in $args2) {
            if (Test-LongPrefix $a @('--receive-pack', '--upload-pack', '--exec')) { Block "git $sub --receive-pack/--upload-pack/--exec (runs a program)" }
            if ($sub -in 'clone', 'ls-remote' -and $a -cmatch '^-u') { Block "git $sub -u (upload-pack program)" }
        }
    }
    if ($sub -eq 'push' -or $sub -eq 'send-pack') {
        if ($cfg) { Block 'git -c / --config-env on a push (config can change what a push does)' }
        $pos = New-Object System.Collections.ArrayList
        $skipNext = $false; $del = $false; $headDst = $false
        foreach ($a in $args2) {
            if ($skipNext) { $skipNext = $false; continue }
            if ($a -eq '-o' -or $a -in '--push-option', '--repo') { $skipNext = $true; continue }
            if (Test-LongPrefix $a @('--force', '--force-with-lease', '--force-if-includes')) { Block 'git push with --force/--force-with-lease' }
            if (Test-LongPrefix $a @('--mirror')) { Block 'git push --mirror' }
            if (Test-LongPrefix $a @('--all', '--branches')) { Block 'git push --all/--branches (includes main)' }
            # short-flag clusters (-4d, -vd4, -u4f): every flag character up to an 'o' (which takes the rest as its value)
            if ((Test-LongPrefix $a @('--delete')) -or ($a -cmatch '^-[0-9A-Za-np-z]*d')) { $del = $true }
            if ($a -cmatch '^-[0-9A-Za-np-z]*f') { Block 'git push -f' }
            if ($a.StartsWith('+') -or $a -match '(^|:)\+') { Block 'git push with a +refspec (forced update)' }
            if ($a.StartsWith('-')) { continue }
            if ($a -match '[*?\[\]{}]' -or $a -eq ':') { Block 'git push with a glob or matching refspec' }
            [void]$pos.Add($a)
            if ($a.StartsWith(':')) { $del = $true }
            $parts = $a -split ':', 2
            $dst = if ($parts.Count -eq 2 -and $parts[1]) { $parts[1] } else { $parts[0] }
            if ((Get-RefTail $dst) -imatch '^(main|master)$') { Block 'git push to main/master' }
            if ($pos.Count -ge 2 -and (Get-RefTail $dst) -imatch '^(HEAD|@)$') { $headDst = $true }
        }
        if ($del -and $pos.Count -ge 1 -and $pos[0] -match '(?i)^(\.{1,2}([\\/].*)?|[\\/~].*|[a-z]:.*|file:.*)$') {
            Block 'git push to a local repository that deletes a branch'
        }
        # SETTINGS2: settings rules match the raw text (quotes, TABs), so a quoted ':ref' or '-d' slips past their deny globs;
        # here argv is unquoted, so a deleting push is blocked for ANY remote.
        if ($del) { Block 'git push that deletes a remote branch (--delete, -d or a :ref refspec)' }
        # Anything but exactly `git push [-q|--quiet|-u|--set-upstream]... origin task/<name>` (or task/<name>:task/<name>)
        # needs the owner: ask. DEC-038: the leading -q/-u forms only change output and the local upstream setting.
        $exact = $false
        if ($sub -eq 'push') {
            $j = 0
            while ($j -lt $args2.Count -and $args2[$j] -cin '-q', '--quiet', '-u', '--set-upstream') { $j++ }
            if ($args2.Count - $j -eq 2 -and $args2[$j] -ceq 'origin') {
                $m = [regex]::Match($args2[$j + 1], '^(task/[A-Za-z0-9][A-Za-z0-9._-]*)(:(task/[A-Za-z0-9][A-Za-z0-9._-]*))?$')
                $exact = $m.Success -and ((-not $m.Groups[2].Success) -or $m.Groups[1].Value -ceq $m.Groups[3].Value)
            }
        }
        # DEC-038 (owner, 2026-10-29: zero permission prompts): this hook never asks. A push that is not the exact form is
        # refused (fail closed), naming the accepted form.
        $useForm = 'use: git push [-q|-u] origin task/<name>, or scripts/close-task.ps1 -Push'
        if (-not $exact) { Block "git $sub that is not exactly 'git push [-q|--quiet|-u|--set-upstream] origin task/<name>' ($useForm)" }
        # The name origin is only trusted when its push URL(s) are exactly the pinned owner repo; anything else is refused.
        if ($ownBranchUnsafe -or $dirOpt -match '[$`]') { Block "git push origin task/<name> whose repository cannot be verified (cd, -C variable, --git-dir) ($useForm)" }
        if (-not (Test-OriginPinned $workDir)) { Block "git push origin task/<name> where origin's push URL is not exactly the pinned repository (or, with CLAUDE_CODE_REMOTE=true, the cloud git proxy) or cannot be read ($useForm)" }
        if ($pos.Count -le 1 -or $pos[1] -in 'HEAD', '@' -or $headDst) {
            if ($ownBranchUnsafe) { Block 'git push of the current branch in a command that changes the repo (cd, Set-Location, -C twice, --git-dir, GIT_DIR)' }
            if ($dirOpt -match '[$`]') { Block 'git -C <variable> push of the current branch (branch cannot be verified)' }
            $cur = Get-CwdBranch $workDir
            if (-not $cur) { Block 'git push of the current branch, which cannot be resolved (no cwd, not a repo or detached)' }
            if ($cur -imatch '^(main|master)$') { Block 'git push of the current branch while on main/master' }
        }
    }
    elseif ($sub -eq 'update-ref') {
        $skip = $false; $delRef = $false
        foreach ($a in $args2) {
            if ($skip) { $skip = $false; continue }
            if ($a -ceq '-m') { $skip = $true; continue }
            if (Test-LongPrefix $a @('--stdin')) { Block 'git update-ref --stdin (refs cannot be verified)' }
            if ($a -ceq '-d') { $delRef = $true }
            if ($a.StartsWith('-')) { continue }
            if ((Get-RefTail $a) -imatch '^(main|master|HEAD|@)$') { Block 'git update-ref of main/master or HEAD' }
            if ($delRef -and -not ($a -imatch '^refs/' -and $a -notmatch '(?i)^refs/+heads/')) { Block "git update-ref -d of a branch ('$a')" }
            break
        }
    }
    elseif ($sub -eq 'config') {
        $first = $true
        # read-only forms (--get*, --list/-l, `config get|list`) may name remote/url keys; any other form writes them.
        # git stops parsing options at the first key, so a read option counts only BEFORE the first positional
        # (`git config remote.origin.url https://x --get` writes). Values of value-taking options are not positionals.
        $readOnly = $false
        $writeOp = $false
        $positionals = @()
        $skipNext = $false
        foreach ($a in $args2) {
            if ($skipNext) { $skipNext = $false; continue }
            if ($a.StartsWith('-')) {
                if ($positionals.Count -eq 0 -and ($a -ceq '-l' -or (Test-LongPrefix $a @('--get', '--get-all', '--get-regexp', '--get-urlmatch', '--list')))) { $readOnly = $true }
                if (Test-LongPrefix $a @('--rename-section', '--remove-section', '--unset', '--unset-all', '--replace-all', '--add')) { $writeOp = $true }
                if (($a -ceq '-f' -or $a -cin '--file', '--blob', '--type', '--default', '--comment', '--value', '--url')) { $skipNext = $true }
                continue
            }
            $positionals += $a
        }
        if ($positionals.Count -and [string]$positionals[0] -cin 'get', 'list') { $readOnly = $true }
        if ($positionals.Count -and [string]$positionals[0] -cin 'set', 'unset', 'rename-section', 'remove-section') { $writeOp = $true; $readOnly = $false }
        if ($writeOp) {
            foreach ($p in $positionals) {
                if ([string]$p -match '(?i)^(remote|url)(\.|$)') { Block "git config section/unset/add/replace write on $p (it changes where origin points; the exact task push trusts origin)" }
            }
        }
        foreach ($a in $args2) {
            if ($a -ceq '-e' -or (Test-LongPrefix $a @('--edit'))) { Block 'git config --edit' }
            if ($a.StartsWith('-')) { continue }
            if ($first -and $a -ceq 'edit') { Block 'git config edit' }
            $first = $false
            if ($a -match '(?i)^(alias\.|include\.|includeif\.|push\.|remote\.pushdefault$|remote\..*\.(push|mirror|pushurl)$|url\..*\.pushinsteadof$|branch\..*\.pushremote$)') {
                Block "git config $a (it can change what a push does)"
            }
            if (-not $readOnly -and $a -match '(?i)^(remote\..*\.url|url\..*\.insteadof)$') {
                Block "git config write of $a (it changes where origin points; the exact task push trusts origin)"
            }
            if ($a -match '(?i)^(core\.(fsmonitor|sshcommand|hookspath|editor|pager|askpass|gitproxy)|credential\.(.+\.)?helper)$') {
                Block "git config $a (it runs a program)"
            }
        }
    }
    elseif ($sub -eq 'remote') {
        $act = @($args2 | Where-Object { -not $_.StartsWith('-') } | Select-Object -First 1)
        $act = if ($act.Count) { [string]$act[0] } else { '' }
        if ($act -eq 'add' -and @($args2 | Where-Object { Test-LongPrefix $_ @('--mirror') }).Count) { Block 'git remote add --mirror (a later bare push mirrors every ref)' }
        if ($act -eq 'set-url' -and @($args2 | Where-Object { Test-LongPrefix $_ @('--push') }).Count) { Block 'git remote set-url --push (redirects later pushes)' }
        # the exact task push trusts the name origin: nothing may re-point, add, rename or remove it
        if ($act -in 'set-url', 'add', 'rename', 'remove', 'rm' -and @($args2 | Where-Object { $_ -ieq 'origin' }).Count) {
            Block "git remote $act of origin (the exact task push trusts origin)"
        }
    }
    elseif ($sub -in 'checkout', 'switch') {
        $flag = if ($sub -eq 'checkout') { 'B' } else { 'C' }
        for ($j = 0; $j -lt $args2.Count; $j++) {
            $a = $args2[$j]; $target = $null
            $nm = ($a -split '=', 2)[0]
            $fc = $sub -eq 'switch' -and $nm.StartsWith('--force-c') -and '--force-create'.StartsWith($nm)
            if ($a -ceq "-$flag" -or ($fc -and $nm -eq $a)) { $target = if ($j + 1 -lt $args2.Count) { $args2[$j + 1] } else { '' } }
            elseif ($fc) { $target = ($a -split '=', 2)[1] }
            elseif ($a -cmatch "^-[A-Za-z]*$flag(.+)$") { $target = $Matches[1] }
            if ($null -ne $target -and (Get-RefTail $target) -imatch '^(main|master)$') { Block "git $sub -$flag of main/master (resets the branch)" }
        }
    }
    elseif ($sub -eq 'submodule') {
        $fe = [array]::IndexOf([string[]]$args2, 'foreach')
        if ($fe -ge 0) { [void]$R.Bodies.Add((@($args2 | Select-Object -Skip ($fe + 1) | Where-Object { $_ -notin '--recursive', '-q', '--quiet' })) -join ' ') }
    }
    elseif ($sub -eq 'branch') {
        $forceDel = $false; $delFlag = $false; $forceFlag = $false
        foreach ($a in $args2) {
            if ($a -cmatch '^-[A-Za-z]+$') {
                if ($a.Contains('D')) { $forceDel = $true }
                if ($a.Contains('d')) { $delFlag = $true }
                if ($a.Contains('f')) { $forceFlag = $true }
            }
            elseif (Test-LongPrefix $a @('--delete')) { $delFlag = $true }
            elseif (Test-LongPrefix $a @('--force')) { $forceFlag = $true }
        }
        if ($forceDel -or ($delFlag -and $forceFlag)) {
            $names = @($args2 | Where-Object { -not $_.StartsWith('-') })
            if (-not $names.Count) { Block 'git branch force-delete with no branch name (names can be appended at run time)' }
            if ($ownBranchUnsafe) { Block 'git branch force-delete in a command that changes the repo (cd, Set-Location, -C twice, --git-dir, GIT_DIR)' }
            $cur = Get-CwdBranch $workDir
            foreach ($nm in $names) {
                if (-not $cur -or $nm -ne $cur) { Block "git branch force-delete of '$nm' (not the branch of this task)" }
            }
        }
    }
}

function Test-CommandText([string]$text, [string]$cwd, [int]$depth) {
    if ($depth -gt 4) { Block 'nested command substitution too deep to verify' }
    $R = @{ Segs = New-Object System.Collections.ArrayList; Bodies = New-Object System.Collections.ArrayList }
    if ((Read-Shell $R $text 0 $false $false 0) -lt 0) {
        if (Test-MentionsGit $text) { Block 'unparseable command (unterminated quote, substitution or heredoc) that mentions git' }
        return
    }
    # before any decision: does this text (or a body it runs, eval/iex included) change the directory or repo? Sticky.
    if (-not $script:RepoMoved) {
        # a whole-token match catches `eval 'cd x'` / `iex 'sl x'`, whose body is only queued later in the segment loop
        foreach ($seg in $R.Segs) { foreach ($tok in $seg.Tokens) { if ((Test-MoveToken $tok) -or $tok -match $script:MoveRe) { $script:RepoMoved = $true } } }
        foreach ($b in $R.Bodies) { if ($b -match $script:MoveRe) { $script:RepoMoved = $true } }
    }
    foreach ($seg in $R.Segs) {
        $tk = $seg.Tokens; $gitSeen = $false; $runtime = $false
        $grepHead = $tk.Count -and (Get-Leaf $tk[0]) -in $script:GrepHeads
        for ($gi = 0; $gi -lt $tk.Count; $gi++) {
            $tok = $tk[$gi]
            if (-not $grepHead -and $tok -notmatch '\s' -and $tok -match '(?i)GIT_CONFIG') { Block 'GIT_CONFIG* in the environment (it can change what a push does)' }
            if ($tok -match '(?i)^(export\s+)?(\$?env:)?(HOME|XDG_CONFIG_HOME|USERPROFILE)=' -or
                ($tok -match '(?i)^\$env:(HOME|XDG_CONFIG_HOME|USERPROFILE)$' -and $gi + 1 -lt $tk.Count -and $tk[$gi + 1].StartsWith('='))) {
                Block 'HOME/XDG_CONFIG_HOME/USERPROFILE change (it selects the git config a push reads)'
            }
            $leaf = Get-Leaf $tok
            if ($leaf -in $script:Shells) {
                $after = @(if ($gi + 1 -lt $tk.Count) { $tk[($gi + 1)..($tk.Count - 1)] })
                [void]$R.Bodies.Add($after -join ' ')
                if ($leaf -eq 'powershell' -or $leaf -eq 'pwsh') {
                    for ($q = 0; $q -lt $after.Count - 1; $q++) {
                        if ($after[$q] -match '^[-/]([A-Za-z]+)$') {
                            $o = $Matches[1].ToLowerInvariant()
                            if ($o -eq 'ec' -or ($o.StartsWith('e') -and 'encodedcommand'.StartsWith($o))) {
                                try { [void]$R.Bodies.Add([Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($after[$q + 1]))) }
                                catch { Block 'undecodable -EncodedCommand' }
                            }
                        }
                    }
                }
            }
            # xargs / parallel / find -exec append arguments at run time: what follows cannot be verified
            if ((Get-Leaf $tok) -in 'xargs', 'parallel' -or $tok -in '-exec', '-execdir', '-ok', '-okdir') { $runtime = $true }
            if (Test-GitName $tok) {
                $gitSeen = $true
                $rest = @(if ($gi + 1 -lt $tk.Count) { $tk[($gi + 1)..($tk.Count - 1)] })
                Test-GitInvocation $rest $cwd $seg.Touched $R $runtime
            }
        }
        if (-not $gitSeen -and $tk.Count) {
            # a git subcommand whose 'git' came from a variable, substitution or escape; brace pieces ({push,-f}) count
            if (@($tk[0] -split '[{},]' | Where-Object { $_ -in $script:Guarded }).Count) { Block "git subcommand '$($tk[0])' without a literal git" }
            if (($seg.Touched -or $tk[0] -match '[$\\`@]') -and @($tk | ForEach-Object { $_ -split '[{},]' } | Where-Object { $_ -in $script:Guarded }).Count) {
                Block 'git subcommand reached through a variable, substitution, expansion or escape'
            }
        }
    }
    foreach ($b in $R.Bodies) { Test-CommandText $b $cwd ($depth + 1) }
}

$payload = Read-HookPayload
if ($null -eq $payload) {
    $raw = $script:HookRaw
    if ($raw -match '(?i)\bgit\b[^"]*\bpush\b' -and $raw -match '(?i)--force|\s-f\b|\+\S|:main\b|\smain\b') { Block 'unreadable input that looks like a force push or a push to main' }
    exit 0
}
$command = [string]$payload.tool_input.command
if (-not $command) { exit 0 }
if (-not (Test-MentionsGit $command)) { exit 0 }
Test-CommandText $command ([string]$payload.cwd) 0
exit 0
