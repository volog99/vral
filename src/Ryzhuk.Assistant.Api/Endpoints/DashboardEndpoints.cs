using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Api;

public static class DashboardEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/assistant", (HttpContext context, PanelSessionStore sessions, ProductInfo product) =>
        {
            // The page is static, but every response carries its own CSP nonce for the single inline <style> and <script>.
            var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(NonceBytes));
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = BuildContentSecurityPolicy(nonce);
            headers["Referrer-Policy"] = "no-referrer";
            // USE1b: only a hint for the page script (so it does not probe a protected route and log a 401 in the console).
            // It authorizes nothing: every API call is still checked by OwnerBearerAuthMiddleware.
            // SECFIX-USE1: Peek, not IsSessionValid: this route has no Host/Sec-Fetch-Site guard, so loading it must not refresh the idle window.
            var hasSession = sessions.PeekSessionValid(context.Request.Cookies[PanelSessionStore.CookieName]);
            return Results.Content(RenderPage(product, nonce, hasSession), "text/html; charset=utf-8");
        });
    }

    /// <summary>The page with its nonce, session hint and the display name (HTML-encoded: it is configuration data, never markup).</summary>
    internal static string RenderPage(ProductInfo product, string nonce, bool hasSession) => Html
        .Replace(DisplayNamePlaceholder, WebUtility.HtmlEncode(product.DisplayName), StringComparison.Ordinal)
        .Replace(NoncePlaceholder, nonce, StringComparison.Ordinal)
        .Replace(PanelSessionPlaceholder, hasSession ? "1" : "0", StringComparison.Ordinal);

    private const int NonceBytes = 16;
    private const string NoncePlaceholder = "{{CSP_NONCE}}";
    private const string PanelSessionPlaceholder = "{{PANEL_SESSION}}";
    private const string DisplayNamePlaceholder = "{{DISPLAY_NAME}}";

    private static string BuildContentSecurityPolicy(string nonce) =>
        $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; connect-src 'self'; img-src 'self' data:; font-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    // The roadmap, coding-task and graph sections live in RoadmapPanel, CodingTasksPanel and GraphPanel; their CSS, markup and script are spliced into the page shell below.
    private static readonly string Html = PageTemplate
        .Replace("/*FONT_FACES*/", PanelFonts.FontFaceCss, StringComparison.Ordinal)
        .Replace("/*SHELL_CSS*/", ShellPanel.Css, StringComparison.Ordinal)
        .Replace("/*BATTITO_CSS*/", BattitoPanel.Css, StringComparison.Ordinal)
        .Replace("<!--BATTITO-->", BattitoPanel.Html, StringComparison.Ordinal)
        .Replace("<!--BATTITO_BANNER-->", BattitoPanel.BannerHtml, StringComparison.Ordinal)
        .Replace("<!--RAIL-->", ShellPanel.RailHtml, StringComparison.Ordinal)
        .Replace("/*SHELL_SCRIPT*/", ShellPanel.Script, StringComparison.Ordinal)
        .Replace("/*PALETTE_CSS*/", PalettePanel.Css, StringComparison.Ordinal)
        .Replace("<!--PALETTE-->", PalettePanel.Html, StringComparison.Ordinal)
        .Replace("/*PALETTE_SCRIPT*/", PalettePanel.Script, StringComparison.Ordinal)
        .Replace("/*BATTITO_SCRIPT*/", BattitoPanel.Script, StringComparison.Ordinal)
        .Replace("/*ROADMAP_CSS*/", RoadmapPanel.Css, StringComparison.Ordinal)
        .Replace("<!--ROADMAP_SECTION-->", RoadmapPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*ROADMAP_SCRIPT*/", RoadmapPanel.Script, StringComparison.Ordinal)
        .Replace("/*CODING_TASKS_CSS*/", CodingTasksPanel.Css, StringComparison.Ordinal)
        .Replace("<!--CODING_TASKS_SECTION-->", CodingTasksPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*CODING_TASKS_SCRIPT*/", CodingTasksPanel.Script, StringComparison.Ordinal)
        .Replace("/*GRAPH_CSS*/", GraphPanel.Css, StringComparison.Ordinal)
        .Replace("<!--GRAPH_SECTION-->", GraphPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*GRAPH_SCRIPT*/", GraphPanel.Script, StringComparison.Ordinal)
        .Replace("/*HEALTH_CSS*/", PanelStates.Css + HealthPanel.Css, StringComparison.Ordinal)
        .Replace("<!--HEALTH_SECTION-->", HealthPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*HEALTH_SCRIPT*/", PanelStates.Script + HealthPanel.Script, StringComparison.Ordinal)
        .Replace("/*CHAT_CSS*/", ChatPanel.Css, StringComparison.Ordinal)
        .Replace("<!--CHAT_SECTION-->", ChatPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("<!--VOICE_SECTION-->", ChatPanel.VoiceHtml, StringComparison.Ordinal)
        .Replace("<!--PROFILE_SECTION-->", ChatPanel.ProfileHtml, StringComparison.Ordinal)
        .Replace("/*CHAT_SCRIPT*/", ChatPanel.Script, StringComparison.Ordinal)
        .Replace("/*MEMORY_CSS*/", MemoryPanel.Css, StringComparison.Ordinal)
        .Replace("<!--MEMORY_SECTION-->", MemoryPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*MEMORY_SCRIPT*/", MemoryPanel.Script, StringComparison.Ordinal)
        .Replace("/*BUDGET_CSS*/", BudgetPanel.Css, StringComparison.Ordinal)
        .Replace("<!--BUDGET_SECTION-->", BudgetPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*BUDGET_SCRIPT*/", BudgetPanel.Script, StringComparison.Ordinal)
        .Replace("<!--SETTIMANA_SECTION-->", SettimanaPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*SETTIMANA_SCRIPT*/", SettimanaPanel.Script, StringComparison.Ordinal)
        .Replace("<!--MATTINO_SECTION-->", MattinoPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*MATTINO_SCRIPT*/", MattinoPanel.Script, StringComparison.Ordinal)
        .Replace("<!--PULIZIA_RICORDI_SECTION-->", PuliziaRicordiPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*PULIZIA_RICORDI_SCRIPT*/", PuliziaRicordiPanel.Script, StringComparison.Ordinal)
        .Replace("/*GOALS_CSS*/", GoalsPanel.Css, StringComparison.Ordinal)
        .Replace("<!--GOALS_SECTION-->", GoalsPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*GOALS_SCRIPT*/", GoalsPanel.Script, StringComparison.Ordinal)
        .Replace("/*ORCHESTRATOR_CSS*/", OrchestratorPanel.Css, StringComparison.Ordinal)
        .Replace("<!--ORCHESTRATOR_SECTION-->", OrchestratorPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*ORCHESTRATOR_SCRIPT*/", OrchestratorPanel.Script, StringComparison.Ordinal)
        .Replace("/*PERMESSI_CSS*/", PermessiPanel.Css, StringComparison.Ordinal)
        .Replace("<!--PERMESSI_SECTION-->", PermessiPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*PERMESSI_SCRIPT*/", PermessiPanel.Script, StringComparison.Ordinal)
        .Replace("/*PERCHE_CSS*/", PerchePanel.Css + ApprovalsPanel.Css, StringComparison.Ordinal)
        .Replace("<!--PERCHE_SECTION-->", PerchePanel.SectionHtml + ApprovalsPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*PERCHE_SCRIPT*/", PerchePanel.Script + ApprovalsPanel.Script, StringComparison.Ordinal)
        .Replace("/*PROVA_PERMESSO_CSS*/", ProvaPermessoPanel.Css, StringComparison.Ordinal)
        .Replace("<!--PROVA_PERMESSO_SECTION-->", ProvaPermessoPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*PROVA_PERMESSO_SCRIPT*/", ProvaPermessoPanel.Script, StringComparison.Ordinal)
        .Replace("/*RESEARCH_CSS*/", ResearchPanel.Css, StringComparison.Ordinal)
        .Replace("<!--RESEARCH_SECTION-->", ResearchPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*RESEARCH_SCRIPT*/", ResearchPanel.Script, StringComparison.Ordinal)
        .Replace("/*OPPORTUNITIES_CSS*/", OpportunitiesPanel.Css, StringComparison.Ordinal)
        .Replace("<!--OPPORTUNITIES_SECTION-->", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*OPPORTUNITIES_SCRIPT*/", OpportunitiesPanel.Script, StringComparison.Ordinal)
        .Replace("/*COMMERCIAL_CSS*/", CommercialPanel.Css, StringComparison.Ordinal)
        .Replace("<!--COMMERCIAL_SECTION-->", CommercialPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*COMMERCIAL_SCRIPT*/", CommercialPanel.Script, StringComparison.Ordinal)
        .Replace("/*EXECUTORS_CSS*/", ExecutorsPanel.Css, StringComparison.Ordinal)
        .Replace("<!--EXECUTORS_SECTION-->", ExecutorsPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*EXECUTORS_SCRIPT*/", ExecutorsPanel.Script, StringComparison.Ordinal)
        .Replace("/*MCP_CSS*/", McpPanel.Css, StringComparison.Ordinal)
        .Replace("<!--MCP_SECTION-->", McpPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*MCP_SCRIPT*/", McpPanel.Script, StringComparison.Ordinal)
        .Replace("/*QUALITY_CSS*/", QualityPanel.Css, StringComparison.Ordinal)
        .Replace("<!--QUALITY_SECTION-->", QualityPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*QUALITY_SCRIPT*/", QualityPanel.Script, StringComparison.Ordinal)
        .Replace("/*TRACES_CSS*/", TracesPanel.Css, StringComparison.Ordinal)
        .Replace("<!--TRACES_SECTION-->", TracesPanel.SectionHtml, StringComparison.Ordinal)
        .Replace("/*TRACES_SCRIPT*/", TracesPanel.Script, StringComparison.Ordinal);

    private const string PageTemplate = """
<!doctype html>
<html lang="it">
<head>
<meta charset="utf-8">
<meta name="ryzhuk-assistant-panel" content="1">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Pannello {{DISPLAY_NAME}}</title>
<link rel="icon" href="data:,">
<style nonce="{{CSP_NONCE}}">
/*FONT_FACES*/
/*SHELL_CSS*/
/*BATTITO_CSS*/
*{box-sizing:border-box}body{margin:0}
h2{font-size:19px;margin:0 0 4px}h3{font-size:15px;margin:0 0 8px}
p{margin:4px 0 12px}.muted,.help{color:var(--muted)}.help{font-size:13px;margin:3px 0 12px}
main{min-width:0}.card{border:1px solid var(--line);border-radius:6px;padding:17px;margin:0 0 14px;background:var(--s1)}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:10px}
.tile{border:1px solid var(--line);border-radius:10px;padding:12px;min-width:0}.value{font-size:19px;font-weight:650;overflow-wrap:anywhere}.label{font-weight:650}.pill{display:inline-block;border-radius:999px;padding:2px 8px;font-size:12px;background:#26334b;color:#dbe6ff}.ok{color:var(--ok)}.warn{color:var(--warn)}.bad{color:var(--bad)}
button,input,select{font:inherit;color:var(--text);background:var(--s2);border:1px solid var(--line2);border-radius:4px;padding:9px 11px}button{cursor:pointer}button:hover{border-color:var(--accent)}button.primary{border-color:var(--accent);color:var(--accent)}input{max-width:100%}.toolbar{display:flex;flex-wrap:wrap;gap:8px;align-items:center}.toolbar label{display:grid;gap:3px;flex:1;min-width:220px}.toolbar input,.toolbar select{width:100%}
.row{display:flex;justify-content:space-between;gap:12px;align-items:flex-start;border-bottom:1px solid var(--line);padding:10px 0}.row:last-child{border-bottom:0}.row>div:first-child{min-width:0}.row .value{font-size:14px}.row>.value,.row>.pill{flex:0 0 auto;max-width:55%;text-align:right;overflow-wrap:anywhere}.scroll{max-height:390px;overflow:auto}pre{white-space:pre-wrap;overflow-wrap:anywhere;margin:0;font-size:13px;line-height:1.5}.empty{color:var(--muted);padding:12px 0}.small{font-size:12px}.hidden{display:none}
@media(max-width:760px){.card{padding:13px}}
/*ROADMAP_CSS*/
/*CODING_TASKS_CSS*/
/*GRAPH_CSS*/
/*HEALTH_CSS*/
/*CHAT_CSS*/
/*MEMORY_CSS*/
/*BUDGET_CSS*/
/*GOALS_CSS*/
/*ORCHESTRATOR_CSS*/
/*PERMESSI_CSS*/
/*PERCHE_CSS*/
/*PROVA_PERMESSO_CSS*/
/*RESEARCH_CSS*/
/*OPPORTUNITIES_CSS*/
/*COMMERCIAL_CSS*/
/*EXECUTORS_CSS*/
/*MCP_CSS*/
/*QUALITY_CSS*/
/*TRACES_CSS*/
/*PALETTE_CSS*/
</style>
</head>
<body data-panel-session="{{PANEL_SESSION}}">
<header class="battito" id="battito"><h1>{{DISPLAY_NAME}}</h1>
<!--BATTITO--></header>
<div class="conn" id="conn">
<!--BATTITO_BANNER-->
  <label>Token proprietario
      <input id="token" type="password" autocomplete="off" placeholder="Inserisci il token locale">
      <span class="help">Serve ad autorizzare le richieste al servizio locale. Non viene salvato nel browser.</span>
  </label>
    <button class="primary" id="connect">Collega e aggiorna</button>
    <button id="panelLogout" hidden>Esci</button>
    <span id="connection" class="pill">Non collegato</span>
  <p id="message" class="help" role="status">Inserisci il token locale per caricare i dati protetti.</p>
</div>
<div class="cols">
<!--RAIL-->
<main class="main" id="main">
<section class="filo" id="filo" aria-label="Conversazione con l'assistente">
<!--CHAT_SECTION-->
<footer class="muted small">Il pannello è locale. I dati sensibili non devono essere aggiunti ai registri; il token resta solo nella memoria della pagina.</footer>
</section>
<div class="sheet" id="lens-nucleo" data-lens="nucleo" role="dialog" aria-modal="false" aria-labelledby="lens-nucleo-t" inert>
<div class="sh-head"><h2 id="lens-nucleo-t" tabindex="-1">Nucleo</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>
<div class="sh-body">
<!--GRAPH_SECTION-->
<!--TRACES_SECTION-->
<section class="card" id="perception">
  <h2>Percezioni ed eventi</h2><p class="help">Qui compaiono gli eventi che il servizio effettivamente invia: cambiamenti, attività, decisioni e segnalazioni. Gli eventi vengono salvati su disco e restano disponibili anche dopo il riavvio del servizio per 30 giorni (fino a 200 MB). Puoi caricare fino a 1.000 eventi alla volta e filtrarli per tipo (esatto, oppure con prefisso e asterisco finale, ad esempio rz.assistant.*) e per data di inizio. Non rappresenta ancora ogni messaggio intermedio fra agenti.</p>
  <div class="toolbar"><button id="loadEventHistory">Carica ultimi eventi</button><button class="primary" id="startEvents">Avvia flusso eventi</button><button id="stopEvents">Ferma flusso</button><button id="clearEvents">Svuota vista</button><span id="eventState" class="pill">Flusso fermo</span></div>
  <div class="toolbar" id="eventFilters"><label>Tipo evento<input id="eventFilterType" type="text" maxlength="200" placeholder="es. rz.assistant.*" autocomplete="off"></label><label>Da (data e ora)<input id="eventFilterSince" type="datetime-local"></label><label>Quanti<select id="eventFilterLimit"><option value="100">100</option><option value="500">500</option><option value="1000">1000</option></select></label><button id="applyEventFilters">Applica</button></div>
  <div id="events" class="scroll" tabindex="0" role="region" aria-label="Eventi"><div class="empty">Nessun evento ricevuto.</div></div>
  <details><summary>Audio, video, schermo e sensori</summary><p class="help">Questa versione del pannello non dichiara di ascoltare il microfono, vedere la webcam o registrare lo schermo. Queste fonti appariranno come attive solo quando esisteranno un modulo dedicato, un'autorizzazione esplicita e un indicatore di stato verificabile.</p></details>
</section>
</div></div>
<div class="sheet" id="lens-adesso" data-lens="adesso" role="dialog" aria-modal="false" aria-labelledby="lens-adesso-t" inert>
<div class="sh-head"><h2 id="lens-adesso-t" tabindex="-1">Adesso</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>
<div class="sh-body">
<section class="card" id="overview">
  <h2>Panoramica</h2><p class="help">Riepilogo rapido di ciò che il servizio ha effettivamente verificato.</p>
  <div class="grid">
    <div class="tile"><div class="label">Connessione al servizio</div><div id="serviceState" class="value">Non verificato</div><div class="help">Indica se l'API locale risponde a questo pannello.</div></div>
    <div class="tile"><div class="label">Stato assistente</div><div id="assistantState" class="value">Non verificato</div><div id="assistantHelp" class="help">Lo stato dichiarato dall'assistente, distinto dalla connessione.</div></div>
    <div class="tile"><div class="label">Modello principale</div><div id="primaryModel" class="value">Non rilevato</div><div class="help">Modello dichiarato dalla configurazione attuale.</div></div>
    <div class="tile"><div class="label">Ryzhuk OS</div><div id="osState" class="value">Non verificato</div><div class="help">Stato della connessione al coordinatore esterno.</div></div>
    <div class="tile" id="safeModeTile" hidden><div class="label">Modalità sicura</div><div id="safeModeBanner" class="value bad"></div><div class="help">L'assistente può solo leggere e diagnosticare; la tua modalità di autonomia salvata non è cambiata. Cambiala dal pannello per uscirne.</div></div>
    <div class="tile" id="eventLogTile" hidden><div id="eventLogLabel" class="label">Registro eventi</div><div id="eventLogDropped" class="value bad">Eventi non salvati: 0</div><div class="help">Eventi che non è stato possibile salvare su disco dall'avvio del servizio.</div></div>
    <div class="tile"><div class="label">Ultimo aggiornamento</div><div id="lastUpdate" class="value">Mai</div><div class="help">Ora locale in cui il pannello ha aggiornato i dati.</div></div>
  </div>
  <div class="toolbar"><button class="primary" id="lifecycleStart" disabled>Avvia</button><button id="lifecyclePause" disabled>Pausa</button><button id="lifecycleResume" disabled>Riprendi</button><button id="lifecycleStop" disabled>Arresta</button></div>
  <p class="help">I comandi richiedono il token proprietario. L'arresto va confermato con un secondo clic.</p>
</section>
<!--MATTINO_SECTION-->
<!--PERCHE_SECTION-->
</div></div>
<div class="sheet" id="lens-lavori" data-lens="lavori" role="dialog" aria-modal="false" aria-labelledby="lens-lavori-t" inert>
<div class="sh-head"><h2 id="lens-lavori-t" tabindex="-1">Lavori</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>
<div class="sh-body">
<!--ROADMAP_SECTION-->
<!--GOALS_SECTION-->
<!--ORCHESTRATOR_SECTION-->
<!--OPPORTUNITIES_SECTION-->
<!--RESEARCH_SECTION-->
<!--COMMERCIAL_SECTION-->
<!--CODING_TASKS_SECTION-->
</div></div>
<div class="sheet" id="lens-soldi" data-lens="soldi" role="dialog" aria-modal="false" aria-labelledby="lens-soldi-t" inert>
<div class="sh-head"><h2 id="lens-soldi-t" tabindex="-1">Soldi</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>
<div class="sh-body">
<!--BUDGET_SECTION-->
<!--SETTIMANA_SECTION-->
</div></div>
<div class="sheet" id="lens-sicurezza" data-lens="sicurezza" role="dialog" aria-modal="false" aria-labelledby="lens-sicurezza-t" inert>
<div class="sh-head"><h2 id="lens-sicurezza-t" tabindex="-1">Sicurezza</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>
<div class="sh-body">
<!--PERMESSI_SECTION-->
<!--PROVA_PERMESSO_SECTION-->
</div></div>
<div class="sheet" id="lens-sistema" data-lens="sistema" role="dialog" aria-modal="false" aria-labelledby="lens-sistema-t" inert>
<div class="sh-head"><h2 id="lens-sistema-t" tabindex="-1">Sistema</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>
<div class="sh-body">
<!--HEALTH_SECTION-->
<!--VOICE_SECTION-->
<!--PROFILE_SECTION-->
<section class="card" id="environment">
  <h2>Ambiente del PC</h2><p class="help">Inventario in sola lettura: mostra la fonte di ogni dato e segnala chiaramente ciò che non è ancora rilevato. Premi “Scansiona ambiente” per effettuare una nuova lettura.</p>
  <div class="toolbar"><button class="primary" id="scanEnvironment">Scansiona ambiente</button><span id="inventoryMeta" class="muted small">Nessuna scansione eseguita da questo pannello.</span></div>
  <div id="inventory" class="scroll" tabindex="0" role="region" aria-label="Inventario"><div class="empty">I dati appariranno qui dopo la scansione.</div></div>
  <details><summary>Dettagli tecnici della scansione</summary><p class="help">Identificativo, copertura, baseline precedente e stato del salvataggio.</p><pre id="inventoryRaw"></pre></details>
</section>
<section class="card" id="agents">
  <h2>Agenti e strumenti AI</h2><p class="help">Mostra disponibilità e stato rilevati tramite controlli di sola lettura. La presenza di un programma non significa che sia autenticato o pronto a eseguire attività.</p>
  <button id="refreshAgents">Aggiorna stato agenti</button><div id="agentsList"><div class="empty">Stato non ancora verificato.</div></div>
</section>
<!--EXECUTORS_SECTION-->
<!--MCP_SECTION-->
<!--QUALITY_SECTION-->
<section class="card" id="benchmarks">
  <h2>Autovalutazione e benchmark</h2><p class="help">Confronta risultati misurati e obiettivi. “Sconosciuto” significa che la misura non è stata eseguita, non che il valore sia zero.</p>
  <button id="runBenchmarks">Esegui controlli disponibili</button><div id="benchmarkList"><div class="empty">Nessun controllo eseguito dal pannello.</div></div>
</section>
<section class="card" id="availability">
  <h2>Cosa può osservare in questa versione</h2><p class="help">Per ogni fonte: stato, origine del dato, cosa copre, autorizzazione necessaria e ultima osservazione reale. Una fonte non collegata o sconosciuta non viene mai presentata come attiva.</p>
  <button id="refreshObservations">Aggiorna elenco</button>
  <div id="capabilityList"><div class="empty">Inserisci il token locale e premi “Collega e aggiorna” per vedere l'elenco.</div></div>
</section>
</div></div>
<div class="sheet" id="lens-memoria" data-lens="memoria" role="dialog" aria-modal="false" aria-labelledby="lens-memoria-t" inert>
<div class="sh-head"><h2 id="lens-memoria-t" tabindex="-1">Memoria</h2><a class="btn" href="#filo" data-close>Chiudi <kbd>Esc</kbd></a></div>
<div class="sh-body">
<!--MEMORY_SECTION-->
<!--PULIZIA_RICORDI_SECTION-->
</div></div>
</main>
</div>
<!--PALETTE-->
<script nonce="{{CSP_NONCE}}">
const $=id=>document.getElementById(id);
let eventController=null, eventCount=0;const seenEventIds=new Set();
const labels={
"os.description":["Sistema operativo","Nome e versione del sistema dichiarati dal runtime."],
"os.architecture":["Architettura del sistema","Architettura riportata dal sistema operativo."],
"runtime.framework":["Runtime .NET","Versione della piattaforma .NET in esecuzione."],
"runtime.version":["Versione runtime","Versione del runtime .NET attivo."],
"cpu.logical_processors":["Processori logici","Numero di processori logici visibili al processo."],
"runtime.memory_limit_bytes":["Memoria disponibile al runtime","Limite/quantità di memoria che il runtime considera disponibile; non equivale necessariamente alla RAM fisica."],
"hardware.physical_memory_bytes":["RAM fisica","Memoria RAM installata, letta da Windows. Se la lettura non riesce il valore resta Sconosciuto."],
"hardware.gpu_models":["Schede grafiche","Modelli GPU letti dal registro di Windows. Se la lettura non riesce il valore resta Sconosciuto."],
"hardware.driver_versions":["Driver hardware","Versioni dei driver grafici lette dal registro di Windows. Se la lettura non riesce il valore resta Sconosciuto."]
};
const observationStatus={active:["Attivo","ok"],partial:["Parziale","warn"],not_connected:["Non collegato",""],not_active:["Non attivo",""],degraded:["Degradato","bad"],unknown:["Sconosciuto","warn"]};
const observationAuth={none_required:"Nessuna autorizzazione richiesta",owner_token:"Richiede il token del proprietario",explicit_consent_required:"Richiede il consenso esplicito del proprietario",not_applicable:"Non applicabile"};
function observationTime(v){if(!v)return "mai o sconosciuta";const d=new Date(v);return Number.isNaN(d.getTime())?"sconosciuta":d.toLocaleString("it-IT");}
function observationRow(o){const row=document.createElement("div");row.className="row";const left=document.createElement("div");const name=document.createElement("div");name.className="label";name.textContent=o.name_it||o.id||"Fonte";const help=document.createElement("div");help.className="help";help.textContent=o.explanation_it||"";left.append(name,help);const lines=["Fonte: "+(o.source||"non indicata")+" · Copertura: "+(o.coverage_it||"non indicata"),"Autorizzazione: "+(observationAuth[o.authorization]||"non indicata"),"Ultima osservazione: "+observationTime(o.last_observed_at)+(o.detail_reason?" · Dettaglio: "+o.detail_reason:"")];for(const t of lines){const line=document.createElement("div");line.className="small muted";line.textContent=t;left.append(line);}const st=observationStatus[o.status]||["Sconosciuto","warn"];const pill=document.createElement("span");pill.className=("pill "+st[1]).trim();pill.textContent=st[0];row.append(left,pill);return row;}
async function loadObservations(){const r=await api("/observations");const items=Array.isArray(r&&r.sources)?r.sources:[];const box=$("capabilityList");box.textContent="";if(!items.length){const e=document.createElement("div");e.className="empty";e.textContent="Nessuna fonte restituita dal servizio.";box.append(e);return 0;}for(const o of items)box.append(observationRow(o));return items.length;}
async function reloadObservations(){try{await loadObservations();}catch{}}
function esc(v){return String(v??"").replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));}
function human(key){if(labels[key])return labels[key];if(key.startsWith("storage.")){const p=key.split(".");return [(p[1]||"Unità").replace(/_/g," ").toUpperCase()+(p[2]==="total_bytes"?" · Capacità totale":p[2]==="available_bytes"?" · Spazio libero":""),"Spazio rilevato dal sistema per questa unità."];}if(key.startsWith("tool.")){const tool=key.split(".")[1];return ["Strumento: "+tool,"Controlla solo la presenza dell'eseguibile; non verifica accesso, account o funzionamento."];}return [key,"Dato tecnico osservato dal servizio."];}
function formatValue(key,value,state){if(state==="Unknown"||value===null||value===undefined)return "Sconosciuto";if(key.endsWith("_bytes")){const n=Number(value);if(Number.isFinite(n))return n>=1073741824?(n/1073741824).toFixed(2)+" GB":n>=1048576?(n/1048576).toFixed(1)+" MB":n.toLocaleString("it-IT")+" byte";}if(key.endsWith(".available"))return value==="true"?"Presente":"Non trovato";return String(value);}
function setMessage(msg,kind=""){ $("message").textContent=msg;$("message").className="help "+kind;}
function serverMessage(body){try{const j=JSON.parse(body);if(j&&typeof j.message==="string")return j.message.slice(0,240);}catch{}return body.slice(0,240);}
let panelSession=false;
function hasAuth(){return $("token").value.trim().length>0||panelSession;}
function authHeaders(){const t=$("token").value.trim();return t?{Authorization:"Bearer "+t}:{};}
async function api(path,opts={}){if(!hasAuth())throw new Error("Inserisci il token del proprietario.");const headers={...(opts.headers||{}),...authHeaders()};const r=await fetch("/v1/assistant"+path,{...opts,headers,credentials:"same-origin"});const body=await r.text();if(!r.ok)throw new Error(r.status===401||r.status===403?"Token non valido o accesso non autorizzato.":serverMessage(body)||("Errore HTTP "+r.status));if(!body)return null;try{return JSON.parse(body)}catch{return body;}}
function pretty(v){return JSON.stringify(v,null,2)||"";}
function now(){return new Date().toLocaleString("it-IT");}
function translateEnum(v,kind="state"){const maps={provider:{"0":"Claude Code","1":"OpenAI Codex","ClaudeCode":"Claude Code","OpenAiCodex":"OpenAI Codex"},availability:{"0":"Disponibile","1":"Programma non trovato","2":"Autenticazione richiesta","3":"Non supportato","4":"Errore","Available":"Disponibile","Missing":"Programma non trovato","AuthRequired":"Autenticazione richiesta","Unsupported":"Non supportato","Error":"Errore"},benchmark:{"Pass":"Superato","Fail":"Fallito","Blocked":"Bloccato","NotTested":"Non testato","Inconclusive":"Non conclusivo","Regression":"Regressione"},state:{"online":"Attivo","offline":"Spento","starting":"In avvio","paused":"In pausa","error":"Errore","Running":"In esecuzione","Paused":"In pausa","Stopped":"Fermato","Ready":"Pronto","Available":"Disponibile","Unavailable":"Non disponibile","Error":"Errore"}};return (maps[kind]&&maps[kind][String(v)])||String(v??"Sconosciuto");}
function translateDetail(v){const names={"executable_not_found":"Programma non trovato sul PC","authentication_required":"Accesso all’account richiesto","required_cli_capability_unavailable":"Funzione richiesta non supportata da questa versione","provider_probe_failed":"Controllo del programma non riuscito","physical_memory_provider_unavailable":"Rilevazione della RAM fisica non ancora disponibile","gpu_inventory_provider_unavailable":"Rilevazione della scheda grafica non ancora disponibile","driver_inventory_provider_unavailable":"Rilevazione dei driver non ancora disponibile"};return names[String(v)]||String(v||"Dettaglio non disponibile");}
function translateEvent(v){const names={"rz.assistant.starting":"Avvio dell’assistente","rz.assistant.status_changed":"Stato dell’assistente modificato","rz.assistant.config_changed":"Configurazione modificata","rz.assistant.presence_changed":"Modalità di presenza modificata","rz.assistant.processes_killed":"Processi interrotti","mission.started":"Missione avviata","mission.completed":"Missione completata","mission.failed":"Missione fallita","assistant.started":"Assistente avviato","assistant.paused":"Assistente in pausa","assistant.stopped":"Assistente fermato","policy.decision":"Decisione di autorizzazione","rz.assistant.coding_task_changed":"Compito di programmazione aggiornato"};return names[v]||String(v||"Evento");}
const stateHelp={offline:"Il servizio risponde; l'assistente è spento finché non premi Avvia.",online:"L'assistente è attivo.",starting:"L'assistente si sta avviando.",paused:"L'assistente è in pausa: premi Riprendi per continuare.",error:"L'assistente è in errore: controlla gli eventi."};
async function refreshStatus(){const s=await api("/status");const st=String(s.state??s.status??"");$("serviceState").textContent="Connesso";$("serviceState").className="value ok";$("assistantState").textContent=translateEnum(st||"Sconosciuto");$("assistantHelp").textContent=stateHelp[st]||"Stato non riconosciuto dal pannello.";$("primaryModel").textContent=s.primaryModel??s.primary_model??"Non configurato";{const pm=String(s.primaryModel??s.primary_model??"").trim();$("chModel").textContent=pm||"non rilevato";}$("osState").textContent=(s.ryzhukOsReachable??s.ryzhuk_os_reachable)?"Connesso":"Non disponibile";const el=s.event_log??s.eventLog??{};const elDegraded=el.degraded===true;const elDropped=Number(el.dropped_events??el.droppedEvents??0);const elCount=Number.isFinite(elDropped)?elDropped:0;$("eventLogTile").hidden=!(elDegraded||elCount>0);$("eventLogLabel").textContent=elDegraded?"Registro eventi degradato":"Registro eventi";$("eventLogDropped").textContent="Eventi non salvati: "+elCount;const sm=s.safe_mode_reason??s.safeModeReason;const smList=Array.isArray(sm)?sm:[];const smText={forced_by_owner:"richiesta dal proprietario",repeated_crash:"arresti anomali ripetuti",invalid_config:"configurazione non valida"};$("safeModeTile").hidden=smList.length===0;$("safeModeBanner").textContent="Avvio in modalità sicura: "+smList.map(r=>smText[r]||"motivo non riconosciuto").join(", ");$("lastUpdate").textContent=now();$("connection").textContent="Connesso";$("connection").className="pill ok";}
const lifecycleHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const lifecycleButtons={start:$("lifecycleStart"),pause:$("lifecyclePause"),resume:$("lifecycleResume"),stop:$("lifecycleStop")};
let stopTimer=null;
function disarmStop(){if(stopTimer){clearTimeout(stopTimer);stopTimer=null;}lifecycleButtons.stop.textContent="Arresta";}
function updateLifecycleButtons(){const on=hasAuth();for(const b of Object.values(lifecycleButtons))b.disabled=!on;if(!on)disarmStop();}
async function lifecycle(action){const done={start:"Avvio",pause:"Pausa",resume:"Ripresa",stop:"Arresto"}[action];try{const r=await api("/"+action,{method:"POST",headers:lifecycleHeaders});const d=r&&r.decision;if(d&&d.decision&&d.decision!=="allow")setMessage((d.decision==="require_approval"?"Serve l'approvazione del proprietario: ":"Comando negato: ")+(d.reason||"nessun dettaglio"),"warn");else setMessage(done+" eseguito.","ok");}catch(e){setMessage(e.message,"bad");}try{await refreshStatus();}catch{}}
function bindLifecycle(){for(const a of ["start","pause","resume"])lifecycleButtons[a].addEventListener("click",()=>{disarmStop();lifecycle(a);});lifecycleButtons.stop.addEventListener("click",()=>{if(stopTimer){disarmStop();lifecycle("stop");return;}lifecycleButtons.stop.textContent="Conferma arresto";setMessage("Premi di nuovo “Conferma arresto” per arrestare l'assistente.","warn");stopTimer=setTimeout(disarmStop,6000);});$("token").addEventListener("input",updateLifecycleButtons);updateLifecycleButtons();}
async function scanEnvironment(){const r=await api("/environment-inventory");const values=r.current?.values||[];$("inventoryMeta").textContent=(r.is_initial_baseline?"Prima scansione": "Confronto completato")+" · "+(r.current?.collected_at_utc||"ora non indicata")+" · "+values.length+" voci · "+(r.persistence_status||"salvataggio non indicato");let html="";for(const v of values){const [name,help]=human(v.key);const val=formatValue(v.key,v.value,v.state);html+='<div class="row"><div><div class="label">'+esc(name)+'</div><div class="help">'+esc(help)+'</div><div class="small muted">Fonte: '+esc(v.source||"non indicata")+'</div></div><div class="value">'+esc(val)+'</div></div>';}if(r.changes?.length){html+='<h3>Variazioni dalla scansione precedente</h3>';for(const ch of r.changes)html+='<div class="row"><div><div class="label">'+esc(human(ch.key)[0])+'</div><div class="help">'+esc(ch.change_type)+' · precedente: '+esc(ch.previous_value??"nessun valore")+'</div></div><div class="value">'+esc(ch.current_value??"rimosso")+'</div></div>';}else if(!r.is_initial_baseline){html+='<p class="help">Nessuna variazione rilevata rispetto alla baseline.</p>';} $("inventory").innerHTML=html||'<div class="empty">Nessun dato restituito.</div>';$("inventoryRaw").textContent=pretty({snapshot_id:r.current?.snapshot_id,collected_at_utc:r.current?.collected_at_utc,coverage:r.current?.coverage,previous_baseline_status:r.previous_baseline_status,persistence_status:r.persistence_status,is_initial_baseline:r.is_initial_baseline,changes:r.changes});}
async function refreshAgents(){const r=await api("/coding-agents");const items=Array.isArray(r)?r:(r.providers||r.agents||r.results||[]);if(!items.length){$("agentsList").innerHTML='<pre>'+esc(pretty(r))+'</pre>';return;}let html="";for(const a of items){const name=a.display_name||a.displayName||translateEnum(a.provider,"provider")||a.name||"Agente AI";const state=translateEnum(a.availability??a.state??a.status??"Sconosciuto","availability");html+='<div class="row"><div><div class="label">'+esc(name)+'</div><div class="help">Stato del controllo: '+esc((a.version?"Versione "+a.version+" · ":"")+translateDetail(a.detail_code||a.detailCode||"Stato rilevato tramite controllo locale."))+'</div></div><span class="pill">'+esc(state)+'</span></div>';} $("agentsList").innerHTML=html;}
async function runBenchmarks(){const r=await api("/self-assessment");const items=r.results||r.checks||[];if(!items.length){$("benchmarkList").innerHTML='<pre>'+esc(pretty(r))+'</pre>';return;}let html="";for(const b of items){html+='<div class="row"><div><div class="label">'+esc(b.name||b.benchmark||b.id||"Controllo")+'</div><div class="help">'+esc(b.summary||b.evidence||b.message||"Controllo del sistema.")+'</div><div class="small muted">Misura attuale: '+esc(b.metric_value??"Sconosciuta")+' · Obiettivo: '+esc(b.target_value??b.threshold??"Non definito")+' · Baseline: '+esc(b.previous_baseline??"Non disponibile")+' · Variazione: '+esc(b.delta??"Non disponibile")+'</div></div><span class="pill">'+esc(translateEnum(b.status||"Non classificato","benchmark"))+'</span></div>';} $("benchmarkList").innerHTML=html;}
function addEvent(type,data){const eventId=data&&typeof data==="object"?data.id:null;if(eventId&&seenEventIds.has(eventId))return;if(eventId){seenEventIds.add(eventId);if(seenEventIds.size>2500)seenEventIds.clear();}eventCount++;const box=$("events");if(eventCount===1)box.innerHTML="";const row=document.createElement("div");row.className="row";const title=document.createElement("div");const h=document.createElement("div");h.className="label";h.textContent=type||"Evento";const d=document.createElement("pre");d.textContent=typeof data==="string"?data:pretty(data);title.append(h,d);const time=document.createElement("span");time.className="small muted";const at=data&&typeof data==="object"&&data.time?new Date(data.time):null;time.textContent=at&&!Number.isNaN(at.getTime())?at.toLocaleString():now();row.append(title,time);box.prepend(row);while(box.children.length>1000)box.removeChild(box.lastChild);}
function eventHistoryPath(){const p=new URLSearchParams();p.set("limit",$("eventFilterLimit").value);const t=$("eventFilterType").value.trim();if(t)p.set("type",t);const s=$("eventFilterSince").value;if(s){const d=new Date(s);if(Number.isNaN(d.getTime()))throw new Error("Data di inizio non valida.");p.set("since",d.toISOString());}return "/events/history?"+p.toString();}
async function loadEventHistory(){const items=await api(eventHistoryPath());if(!Array.isArray(items))throw new Error("Formato dello storico eventi non riconosciuto.");for(const item of items)addEvent(translateEvent(item.type),item);$("eventState").textContent=items.length+" eventi caricati";return items.length;}
async function startEvents(){if(eventController)eventController.abort();eventController=new AbortController();$("eventState").textContent="Connessione…";try{const res=await fetch("/v1/assistant/events",{headers:authHeaders(),credentials:"same-origin",signal:eventController.signal});if(!res.ok)throw new Error(res.status===401||res.status===403?"Token non valido o accesso non autorizzato.":"Errore HTTP "+res.status);$("eventState").textContent="In ascolto";const reader=res.body.getReader(),decoder=new TextDecoder();let buffer="";while(true){const {value,done}=await reader.read();if(done)break;buffer+=decoder.decode(value,{stream:true});const chunks=buffer.split("\n\n");buffer=chunks.pop();for(const chunk of chunks){const type=(chunk.match(/^event:\s*(.*)$/m)||[])[1]||"evento";const data=(chunk.match(/^data:\s*(.*)$/m)||[])[1]||"";if(data){try{const parsed=JSON.parse(data);addEvent(translateEvent(type),parsed);ctOnEvent(parsed)}catch{addEvent(translateEvent(type),data)}}}}}catch(e){if(e.name!=="AbortError"){ $("eventState").textContent="Flusso non disponibile";setMessage(e.message,"warn");}}finally{if(eventController?.signal.aborted)$("eventState").textContent="Flusso fermo";}}
/*ROADMAP_SCRIPT*/
/*CODING_TASKS_SCRIPT*/
/*GRAPH_SCRIPT*/
/*HEALTH_SCRIPT*/
/*CHAT_SCRIPT*/
/*MEMORY_SCRIPT*/
/*BUDGET_SCRIPT*/
/*SETTIMANA_SCRIPT*/
/*MATTINO_SCRIPT*/
/*PULIZIA_RICORDI_SCRIPT*/
/*GOALS_SCRIPT*/
/*ORCHESTRATOR_SCRIPT*/
/*PERMESSI_SCRIPT*/
/*PERCHE_SCRIPT*/
/*PROVA_PERMESSO_SCRIPT*/
/*RESEARCH_SCRIPT*/
/*OPPORTUNITIES_SCRIPT*/
/*COMMERCIAL_SCRIPT*/
/*EXECUTORS_SCRIPT*/
/*MCP_SCRIPT*/
/*QUALITY_SCRIPT*/
/*TRACES_SCRIPT*/
bindLifecycle();
$("connect").addEventListener("click",async()=>{setMessage("Collegamento in corso…");try{await refreshStatus();document.dispatchEvent(new Event("panel:connected"));setMessage("Collegato. Carico roadmap, inventario, stato agenti e cronologia eventi.");await Promise.allSettled([loadRoadmap(),loadAgentActivity(),scanEnvironment(),refreshAgents(),loadCodingTasks(),loadGraph(),loadHealth(false),loadEventHistory(),memLoad(),budLoad(),rwLoad(),vcLoad(),prfLoad(),goalLoad(),orcStart(),permLoad(),exLoad(),mcpLoad(),qaLoad(),oppLoad(),comLoad(),trLoad()]);gvStartStream();await reloadObservations();setMessage("Connessione riuscita. I dati disponibili sono stati aggiornati.","ok");}catch(e){$("connection").textContent="Errore di connessione";$("connection").className="pill bad";setMessage(e.message,"bad");}});
$("panelLogout").addEventListener("click",async()=>{try{await fetch("/v1/assistant/panel/logout",{method:"POST",credentials:"same-origin"});}catch{}location.reload();});
if(document.body.dataset.panelSession==="1"){panelSession=true;$("panelLogout").hidden=false;updateLifecycleButtons();setMessage("Sessione del pannello attiva: nessun token da inserire.","ok");$("connect").click();}
$("scanEnvironment").addEventListener("click",async()=>{try{await scanEnvironment();await reloadObservations();setMessage("Scansione ambiente completata.","ok")}catch(e){setMessage(e.message,"bad")}});
$("refreshAgents").addEventListener("click",async()=>{try{await refreshAgents();await reloadObservations();setMessage("Stato degli agenti aggiornato.","ok")}catch(e){setMessage(e.message,"bad")}});
$("runBenchmarks").addEventListener("click",async()=>{try{await runBenchmarks();await reloadObservations();setMessage("Controlli disponibili completati.","ok")}catch(e){setMessage(e.message,"bad")}});
$("loadEventHistory").addEventListener("click",async()=>{try{const n=await loadEventHistory();setMessage(n+" eventi caricati dalla cronologia del servizio.","ok")}catch(e){setMessage(e.message,"bad")}});$("applyEventFilters").addEventListener("click",async()=>{try{eventCount=0;seenEventIds.clear();$("events").innerHTML='<div class="empty">Nessun evento ricevuto.</div>';const n=await loadEventHistory();setMessage(n+" eventi caricati con i filtri indicati.","ok")}catch(e){setMessage(e.message,"bad")}});$("startEvents").addEventListener("click",startEvents);$("stopEvents").addEventListener("click",()=>{eventController?.abort();eventController=null;$("eventState").textContent="Flusso fermo"});$("clearEvents").addEventListener("click",()=>{eventCount=0;seenEventIds.clear();$("events").innerHTML='<div class="empty">Vista svuotata. I nuovi eventi appariranno qui.</div>'});
$("refreshObservations").addEventListener("click",async()=>{try{const n=await loadObservations();setMessage(n+" fonti di osservazione aggiornate.","ok")}catch(e){setMessage(e.message,"bad")}});
/*SHELL_SCRIPT*/
/*BATTITO_SCRIPT*/
/*PALETTE_SCRIPT*/
</script>
</body></html>
""";
}
