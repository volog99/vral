# LocalPersonalAI Android

Modulo Android dell'assistente personale locale. Rimane indipendente da Ryzhuk OS e dal runtime Windows/.NET già presente nel repository.

## Stato

> Nota 2026-10-31 (DEC-040): il modulo è presente ma congelato (ADR-065, spec 07 T-071). Non si sviluppa finché il titolare non lo riapre. L'elenco qui sotto descrive cosa c'è già, non lavoro in corso.

- Core Kotlin
- memoria SQLite persistente
- UI minima per verifica end-to-end
- provider OpenAI-compatible configurabile
- API key protetta tramite Android Keystore
- Tool/Action Engine con permessi e audit
- build Android automatizzata tramite GitHub Actions

## Sorgente ufficiale

La sorgente ufficiale è il branch `android-localpersonalai` di questo repository.

## Installazione

Il primo APK utilizzabile viene prodotto dalla GitHub Action `LocalPersonalAI Android`. Scarica l'artifact `localpersonalai-debug-apk` da una run riuscita, estrai `app-debug.apk` e installalo sullo smartphone.

L'installazione via Termux resta disponibile per lo sviluppo, ma non è ancora il percorso consigliato per l'utente finale.

## Stato del controllo telefono

La base per il controllo Android è presente, ma il controllo completo del telefono non è ancora abilitato. Ogni futura capacità resterà permission-gated e auditabile.
