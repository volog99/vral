# Costruisce l'immagine sandbox node22-pnpm e stampa l'ID 'sha256:...' da mettere in
# 'containerImage' (command-allowlist 1.2): un ID immagine locale e' immutabile.
# Argomenti aggiuntivi passati cosi' come sono a 'docker build' (es. dietro un proxy:
#   .\build.ps1 --network host --build-arg HTTPS_PROXY=... --secret id=ca,src=<ca.crt>)
$ErrorActionPreference = 'Stop'
docker build @args -t rz-sandbox-node22-pnpm:local $PSScriptRoot | Out-Host
if ($LASTEXITCODE -ne 0) { throw "docker build fallito (exit $LASTEXITCODE)" }
$id = docker image inspect --format '{{.Id}}' rz-sandbox-node22-pnpm:local
if ($LASTEXITCODE -ne 0) { throw "docker image inspect fallito (exit $LASTEXITCODE)" }
Write-Output $id
