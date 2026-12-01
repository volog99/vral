#!/usr/bin/env sh
# Costruisce l'immagine sandbox node22-pnpm e stampa l'ID 'sha256:...' da mettere in
# 'containerImage' (command-allowlist 1.2): un ID immagine locale e' immutabile.
# Argomenti aggiuntivi passati cosi' come sono a 'docker build', es. dietro un proxy:
#   ./build.sh --network host --build-arg HTTPS_PROXY=... --secret id=ca,src=<ca.crt>
set -eu
dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
docker build "$@" -t rz-sandbox-node22-pnpm:local "$dir" >&2
docker image inspect --format '{{.Id}}' rz-sandbox-node22-pnpm:local
