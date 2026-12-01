# Immagine sandbox per le missioni sul repository www.ryzhukai.net (monorepo pnpm, Node 22).
# Base fissata per DIGEST (mai un tag mobile): aggiornare il digest a mano, verificandolo
# con 'docker pull node:22', e ricostruire con build.sh/build.ps1.
FROM node:22@sha256:363e1587494626837fa7f9a23bdb453d13b0ff3c67c705c2805cfc69c2d2fad7

# pnpm preparato da corepack in una cartella leggibile da tutti: nel sandbox i comandi
# girano con --user 1000:1000 e --network none, corepack non deve scaricare nulla.
# pnpm 11 legge solo pnpm_config_* (npm_config_* ignorate, https://pnpm.io/migration):
# senza, lo store sul volume di cache non veniva mai riusato.
ENV COREPACK_HOME=/opt/corepack \
    COREPACK_ENABLE_DOWNLOAD_PROMPT=0 \
    COREPACK_ENABLE_AUTO_PIN=0 \
    npm_config_store_dir=/home/mission/.local/share/pnpm/store \
    pnpm_config_store_dir=/home/mission/.local/share/pnpm/store

# Il segreto facoltativo 'ca' (certificato di un proxy aziendale, vedi build.sh) serve solo
# durante questo passo e non resta nell'immagine; senza, la build usa la rete diretta.
RUN --mount=type=secret,id=ca,required=false \
    if [ -f /run/secrets/ca ]; then export NODE_EXTRA_CA_CERTS=/run/secrets/ca; fi \
    && corepack enable \
    && corepack prepare pnpm@11.0.0 --activate \
    && chmod -R a+rX "$COREPACK_HOME" \
    && mkdir -p /home/mission/.local/share/pnpm/store \
    && chown -R 1000:1000 /home/mission \
    && git --version \
    && pnpm --version
