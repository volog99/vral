#Requires -PSEdition Desktop
# Self-test for scripts/mattina.ps1 in a throwaway directory. Prints ALL PASS or FAIL lines; exit 0/1.
$ErrorActionPreference = 'Stop'
$script = Join-Path (Split-Path -Parent $PSScriptRoot) 'mattina.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("mattina-test-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$reg = Join-Path $tmp 'reg.json'
$fails = 0
function Check($name, $cond) { if ($cond) { Write-Output "ok   $name" } else { Write-Output "FAIL $name"; $script:fails++ } }
function Mat {
    $ErrorActionPreference = 'Continue'
    $o = & powershell -NoProfile -File $script -File $reg -Root $tmp @args 2>&1 | ForEach-Object { "$_" }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Text = ($o -join "`n") }
}
try {
    Set-Content -LiteralPath (Join-Path $tmp 'good.ps1') -Value 'param([string]$a) Write-Output "good $a"; exit 0'
    Set-Content -LiteralPath (Join-Path $tmp 'bad.ps1') -Value 'Write-Output boom; exit 3'
    $r = Mat; Check 'empty registry prints nothing open, exit 0' ($r.Code -eq 0 -and $r.Text -match 'nothing open')
    $r = Mat -Add -Id A1 -Title 'good' -Why 'w' -Script 'good.ps1' -ScriptArgs 'x'; Check 'add esecuzione' ($r.Code -eq 0 -and $r.Text -match 'ADDED A1')
    $r = Mat -Add -Id A1 -Title 'dup' -Why 'w' -Script 'good.ps1'; Check 'duplicate id refused' ($r.Code -eq 1)
    $r = Mat -Add -Id bad/id -Title 't' -Why 'w' -Script 'good.ps1'; Check 'invalid id is a usage error' ($r.Code -eq 2)
    $r = Mat -Add -Id D1 -Title 'choose' -Why 'option a or b' -Kind decisione; Check 'add decisione without script' ($r.Code -eq 0)
    $r = Mat -Add -Id A2 -Title 'noscript' -Why 'w'; Check 'esecuzione without script is a usage error' ($r.Code -eq 2)
    $r = Mat -Add -Id A3 -Title 't' -Why 'w' -Script '..\evil.ps1'; Check 'script outside root refused' ($r.Code -eq 2)
    $r = Mat -Add -Id A4 -Title 't' -Why 'w' -Script 'C:\Windows\x.ps1'; Check 'absolute script path refused' ($r.Code -eq 2)
    $r = Mat -Add -Id A5 -Title ('x' * 201) -Why 'w' -Script 'good.ps1'; Check 'oversize title refused' ($r.Code -eq 2)
    $r = Mat -Add -Id A6 -Title 'inj' -Why 'w' -Script 'good.ps1' -ScriptArgs 'a; Remove-Item x'; Check 'args with shell syntax are plain data' ($r.Code -eq 0)
    $r = Mat -Done A6; Check 'drop the injection probe' ($r.Code -eq 0)
    $r = Mat; Check 'list shows both open items' ($r.Code -eq 0 -and $r.Text -match 'A1' -and $r.Text -match 'D1' -and $r.Text -match '2 open')
    $r = Mat -Run; Check 'run executes A1, skips decisione' ($r.Code -eq 0 -and $r.Text -match 'OK  A1' -and $r.Text -match 'SKIP D1')
    $r = Mat; Check 'A1 is now done, D1 still open' ($r.Text -match '1 open' -and $r.Text -match 'D1')
    $null = Mat -Add -Id F1 -Title 'bad' -Why 'w' -Script 'bad.ps1'; $r = Mat -Run
    Check 'failing script stops the run with exit 1 and shows output' ($r.Code -eq 1 -and $r.Text -match 'FAIL F1 exit 3' -and $r.Text -match 'boom')
    $r = Mat -Done D1; Check 'done marks a decision' ($r.Code -eq 0)
    $r = Mat -Done NOPE; Check 'done unknown id refused' ($r.Code -eq 1)
    Set-Content -LiteralPath $reg -Value '{ not json'
    $r = Mat; Check 'malformed registry is exit 2' ($r.Code -eq 2)
} finally { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue }
if ($fails -eq 0) { Write-Output 'ALL PASS'; exit 0 } else { Write-Output "$fails FAIL"; exit 1 }
