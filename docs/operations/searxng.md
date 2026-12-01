# Ricerca web locale con SearxNG (TASK-045d)

Decisione del titolare, 2026-10-16: il fornitore di ricerca è un SearxNG locale. Nessun account, nessuna chiave API, tutto privato sul tuo PC (solo `127.0.0.1`). RAM usata: circa 150-300 MB.

## Avvio

```
docker compose -f deploy/searxng/docker-compose.yml up -d
```

Prima del primo avvio sostituisci `server.secret_key` in `deploy/searxng/settings.yml` con un valore tuo (`openssl rand -hex 32`). Non committare mai il valore reale.

Controllo:

```
curl "http://127.0.0.1:8888/search?q=test&format=json"
```

## Attivazione nell'assistente

- `Research:Search:Provider` = `searxng` (default `none`: spento).
- `Research:Search:BaseUrl` (default `http://127.0.0.1:8888`): deve essere loopback (`127.0.0.0/8`, `[::1]` o `localhost`), altrimenti l'host rifiuta di avviarsi.
- `Research:Search:TimeoutSeconds` = 10 (1-60).
- `Research:Search:MaxResults` = 10 (1-20).
- `Research:Search:MaxResponseBytes` = 1048576.
- In più devi accendere `research.web` nel pannello ("Ricerca web").

## Comportamento

- Se SearxNG non risponde, la ricerca fallisce con l'errore `search_provider_unavailable`, registrato nella riga di audit `research.run.finished`. Nessun crash.
- Gli indirizzi trovati non sono fidati: ogni pagina passa comunque dalle regole SSRF di `SafeWebFetcher`. Titoli e anteprime del motore vengono scartati.

## Aggiornamenti

L'immagine è fissata a un tag preciso (mai `latest`) e dal suo digest `@sha256:...`. Per aggiornare cambia tag e digest in `docker-compose.yml` in modo deliberato.

## Futuro

Un fornitore con chiave (Brave Search API) solo se il titolare fornisce una chiave. Non è implementato.
