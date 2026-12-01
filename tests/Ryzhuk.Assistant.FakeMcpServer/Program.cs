using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using System.ComponentModel;

// Server MCP finto, solo per i test di T-016 (requisito 4/10): espone 2 tool via
// stdio, cosi' i test di integrazione possono registrare un vero server MCP (nessun
// finto in-process: McpServerRegistry parla davvero con questo processo tramite
// l'SDK ufficiale ModelContextProtocol) e verificare discovery + invocazione reale.
// Il log va su stderr: stdout e' il canale del protocollo MCP, non va mai sporcato.
//
// Modalita' "--hang" (revisione del Direttore su T-016, requisito 2 BLOCCANTE,
// "server MCP stdio che non risponde"): non avvia affatto il server MCP e non legge
// mai da stdin, cosi' l'handshake JSON-RPC del client non riceve mai risposta e il
// timeout di connect di McpGatewayClient scatta davvero, terminando questo processo.
if (args.Contains("--hang"))
{
    await Task.Delay(Timeout.Infinite);
    return;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();

namespace Ryzhuk.Assistant.FakeMcpServer
{
    [McpServerToolType]
    public static class FakeTools
    {
        [McpServerTool, Description("Ripete il testo dato.")]
        public static string Echo([Description("Testo da ripetere")] string text) => text;

        [McpServerTool, Description("Somma due interi.")]
        public static int Add([Description("Primo addendo")] int a, [Description("Secondo addendo")] int b) => a + b;
    }
}
