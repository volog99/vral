using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Graph;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Ryzhuk Neural Core (T-015/AS-3, RFC-008 §6/§7): GET /graph (grafo unificato,
/// SOLO da registri reali, <see cref="GraphService"/>) e GET /graph/events (SSE,
/// stessi eventi del bus di GET /events ma filtrati a cio' che puo' davvero cambiare
/// un nodo/arco del grafo — modalita', registri, approvazioni, processi terminati,
/// raggiungibilita' di Ryzhuk OS — con battito periodico per i client dietro proxy
/// che chiudono connessioni silenziose).
/// </summary>
public static class GraphEndpoints
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Tipi di evento del bus che rappresentano davvero un cambiamento di stato di un
    /// nodo/arco del grafo (RFC-008 §11: "cambio modalita', registri, approvazioni,
    /// processi terminati, raggiungibilita' di Ryzhuk OS"). Un evento di audit puro
    /// (nessuno, per ora tutti gli eventi pubblicati sono anche rilevanti per il grafo)
    /// non verrebbe inoltrato qui.
    /// </summary>
    private static readonly HashSet<string> RelevantEventTypes = new(StringComparer.Ordinal)
    {
        "rz.assistant.starting",
        "rz.assistant.status_changed",
        "rz.assistant.config_changed",
        "rz.assistant.presence_changed",
        "rz.assistant.processes_killed",
        "rz.assistant.approval_changed",
        "rz.assistant.graph.node_changed",
    };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/graph", async (GraphService graph, CancellationToken ct) =>
            Results.Ok(await graph.BuildAsync(ct).ConfigureAwait(false)));

        group.MapGet("/graph/events", async (HttpContext context, AssistantService service) =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";
            context.Response.ContentType = "text/event-stream";

            // Manda subito gli header (stesso motivo di GET /events): StartAsync da sola non
            // basta: un commento SSE iniziale + Flush li porta davvero sul filo.
            // Iscrizione PRIMA degli header (vedi GET /events).
            var ct = context.RequestAborted;
            using var subscription = service.SubscribeEvents(out var reader);
            try
            {
                await context.Response.StartAsync(ct);
                await context.Response.WriteAsync(": connected\n\n", ct);
                await context.Response.Body.FlushAsync(ct);

                while (!ct.IsCancellationRequested)
                {
                    var envelope = await ReadNextRelevantOrTimeoutAsync(reader, ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    if (envelope is not null)
                    {
                        var json = JsonSerializer.Serialize(envelope, RyzhukJson.Options);
                        await context.Response.WriteAsync($"event: {envelope.Type}\n", ct);
                        await context.Response.WriteAsync($"data: {json}\n\n", ct);
                    }
                    else
                    {
                        // Commento SSE (riga che inizia con ':'): battito periodico, nessun
                        // evento reale, solo per tenere viva la connessione attraverso proxy
                        // che chiudono flussi silenziosi (T-015 requisito B.5).
                        await context.Response.WriteAsync(": heartbeat\n\n", ct);
                    }

                    await context.Response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException)
            {
                // client disconnesso: normale, non un errore.
            }
        });
    }

    /// <summary>
    /// Il prossimo evento rilevante per il grafo, o null se sono trascorsi
    /// <see cref="HeartbeatInterval"/> senza che ne arrivasse uno (battito). Gli eventi
    /// non rilevanti (se mai ce ne fossero) vengono scartati silenziosamente: nessuno
    /// scritto sullo stream, ma il timeout riparte da capo solo alla prossima chiamata.
    /// </summary>
    private static async Task<EventEnvelope?> ReadNextRelevantOrTimeoutAsync(System.Threading.Channels.ChannelReader<EventEnvelope> reader, CancellationToken outerCt)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        timeoutCts.CancelAfter(HeartbeatInterval);
        try
        {
            await foreach (var envelope in reader.ReadAllAsync(timeoutCts.Token).ConfigureAwait(false))
            {
                if (envelope.RzVisibility != EventVisibility.Restricted && RelevantEventTypes.Contains(envelope.Type))
                {
                    return envelope;
                }
            }

            return null;
        }
        catch (OperationCanceledException) when (!outerCt.IsCancellationRequested)
        {
            // Solo il nostro timeout e' scaduto (il client e' ancora connesso): battito.
            return null;
        }
    }
}
