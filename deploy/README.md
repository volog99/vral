# deploy/

| path | what it is |
|---|---|
| `deploy/searxng/docker-compose.yml` | Docker Compose service `searxng` (pinned image, published on 127.0.0.1:8888, read-only settings mount, capabilities dropped) |
| `deploy/searxng/settings.yml` | SearXNG settings mounted into the container |

Operating notes: `docs/operations/searxng.md`. The compose file is not started by any build or test.
