<#
.SYNOPSIS
  Self-test of process v2 stage 9: `rz doctor --restart` on a THROWAWAY STATO.json under %TEMP%. Real data dir never touched.
  Prints PASS/FAIL per case and ALL PASS at the end; exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$rz = Join-Path $repo 'scripts\rz'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('pv2-restart-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$data = Join-Path $tmp 'data'
New-Item -ItemType Directory -Path $data | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fail = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" } else { Write-Output "FAIL $name :: $detail"; $script:fail++ }
}
try {
    $cfg = Join-Path $tmp 'rz.toml'
    [IO.File]::WriteAllText($cfg, "data_dir = '$data'`nport = 58999`nrepo_main = '$tmp'`nmodules = []`ndry_run = true`n", $utf8)
    $env:RZ_CONFIG = $cfg; $env:RZ_DATA = $data; $env:RZ_PORT = '58999'
    $good = Join-Path $tmp 'good.md'
    $t = "Task: X`nWorktree: C:\w`nObiettivo: t`nFile: scripts/a.ps1:1-10`nCriteri:`n1. Given a when b then c (test t1)`nErroriNoti: nessuna`nTetti: letture 10, turni 20`nStop: green`nVerifica: scripts/verify.ps1 -Stage build`nTipo: normale`n"
    [IO.File]::WriteAllText($good, $t, $utf8)
    $bad = Join-Path $tmp 'bad.md'
    [IO.File]::WriteAllText($bad, "Task: X`nObiettivo: t`n", $utf8)
    function Run([hashtable]$tasks) {
        $st = @{ versione = 1; process_version = 2
            ripartenza = @{ moduli_concordati = @('ram'); moduli_provati = @('ram'); ram_baseline = @{ free_mb = 9000 }
                vecchi_script = @{ 'guardiano_ram.py' = @{ modulo = 'ram'; attivo = $false } } }
            task = $tasks }
        $p = Join-Path $tmp 'STATO.json'
        [IO.File]::WriteAllText($p, ($st | ConvertTo-Json -Depth 8), $utf8)
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try {
            $o = @(& python -I $rz doctor --restart --state $p 2>&1 | ForEach-Object { "$_" })
            return @{ Code = $LASTEXITCODE; Text = ($o -join "`n") }
        } finally { $ErrorActionPreference = $prev }
    }
    $ok = @{ stato = 'in_coda'; area = 'src'; tipo = 'normale'; file_dichiarati = @('src/A.cs'); brief = $good }
    $r = Run @{ T1 = $ok }
    Check 'complete state -> exit 0 READY' ($r.Code -eq 0 -and $r.Text -match 'READY' -and $r.Text -notmatch 'NOT READY') $r.Text
    $noArea = @{ stato = 'in_coda'; tipo = 'normale'; file_dichiarati = @('src/A.cs'); brief = $good }
    $noFiles = @{ stato = 'in_coda'; area = 'src'; tipo = 'normale'; file_dichiarati = @(); brief = $good }
    $badBrief = @{ stato = 'in_coda'; area = 'src'; tipo = 'normale'; file_dichiarati = @('src/A.cs'); brief = $bad }
    $r = Run @{ T1 = $ok; NOAREA = $noArea; NOFILES = $noFiles; BADBRIEF = $badBrief }
    Check 'three bad tasks -> exit 1' ($r.Code -eq 1 -and $r.Text -match 'NOT READY') $r.Text
    Check 'names missing area' ($r.Text -match 'NOAREA: manca area') $r.Text
    Check 'names missing declared files' ($r.Text -match 'NOFILES: nessun file dichiarato') $r.Text
    Check 'names invalid brief (real lint-brief.ps1)' ($r.Text -match 'BADBRIEF: brief non valido') $r.Text
    Check 'valid task not blamed' ($r.Text -notmatch 'T1:') $r.Text
}
finally {
    Remove-Item Env:RZ_CONFIG, Env:RZ_DATA, Env:RZ_PORT -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
if ($script:fail -gt 0) { Write-Output "FAILED $script:fail"; exit 1 }
Write-Output 'ALL PASS'
