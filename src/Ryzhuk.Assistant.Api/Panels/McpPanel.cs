namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Server MCP" (MCP1BB): the registered MCP servers and, for each, the tools read from it with one toggle each (inside / outside the
/// owner allowlist) and a "Salva" button that calls <c>PUT /mcp/servers/{id}/allowlist</c>. The names sent are always the <c>name</c> of
/// the <c>GET /tools</c> entries of that server, never typed text. A pending approval (202) is said as such and the toggles go back to the
/// server state; an error shows its message and does the same. Every server text is rendered with <c>createElement</c> and
/// <c>textContent</c> ONLY; there is no inline handler. All CSS is scoped under <c>#mcp</c>. Calls carry the owner origin headers.
/// </summary>
internal static class McpPanel
{
    public const string Css = """
#mcp{overflow-wrap:anywhere}
#mcp .ex-list{display:grid;gap:8px;min-width:0}
#mcp .ex-item{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#mcp .ex-meta,#mcp .mcp-tool{display:flex;flex-wrap:wrap;gap:6px;align-items:center}
#mcp .mcp-tool{margin:4px 0}
#mcp .help.ok{color:var(--ok)}#mcp .help.warn{color:var(--warn)}#mcp .help.bad{color:var(--bad)}
""";

    public const string SectionHtml = """
<section class="card" id="mcp">
  <h2>Server MCP</h2>
  <p class="help">Gli strumenti che ogni server MCP offre. Uno strumento acceso qui entra nell'allowlist del server: solo gli strumenti nell'allowlist possono essere usati. Premi “Salva” per inviare la lista; se serve la tua approvazione, la modifica resta in attesa finché non la approvi.</p>
  <p id="mcpStatus" class="help" role="status"></p>
  <div id="mcpList" class="ex-list" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
</section>
""";

    public const string Script = """
// Server MCP (MCP1BB). Reads GET /mcp/servers and GET /tools; writes only PUT /mcp/servers/{id}/allowlist. Texts are always textContent.
const mcpHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
let mcpData=null;
function mcpEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function mcpSay(text,kind){const s=$("mcpStatus");s.textContent=text;s.className="help "+(kind||"");}
function mcpRender(){const list=$("mcpList");list.replaceChildren();if(!mcpData)return;const {servers,tools}=mcpData;
if(!servers.length){list.append(mcpEl("div","empty","Nessun server MCP registrato."));return;}
for(const s of servers){const allow=new Set(Array.isArray(s.tool_allowlist)?s.tool_allowlist:[]);const row=mcpEl("div","ex-item");const head=mcpEl("div","ex-meta");
head.append(mcpEl("span","label",s.name||s.id),mcpEl("span","muted",s.id));row.append(head);
const mine=tools.filter(t=>t.source_server===s.id);const boxes=[];
if(!mine.length)row.append(mcpEl("div","muted","Nessuno strumento letto da questo server: aggiorna il server per vederli."));
for(const t of mine){const line=mcpEl("label","mcp-tool");const box=document.createElement("input");box.type="checkbox";box.checked=allow.has(t.name);
line.append(box,mcpEl("span","label",t.name));if(t.description)line.append(mcpEl("span","muted","Descrizione dichiarata dal server (non verificata): "+String(t.description).slice(0,200)));row.append(line);boxes.push({box,name:t.name});}
const missing=[...allow].filter(n=>!mine.some(t=>t.name===n));
if(missing.length)row.append(mcpEl("div","help","Nell'allowlist ma non letti dal server (al salvataggio vengono tolti): "+missing.join(", ")));
if(mine.length||missing.length){const save=mcpEl("button","primary","Salva");save.type="button";save.addEventListener("click",()=>mcpSave(s.id,boxes,save));row.append(save);}
list.append(row);}}
async function mcpSave(id,boxes,btn){if(btn.disabled)return;btn.disabled=true;mcpSay("Salvataggio in corso…","");
try{const res=await api("/mcp/servers/"+encodeURIComponent(id)+"/allowlist",{method:"PUT",headers:{...mcpHeaders,"Content-Type":"application/json"},body:JSON.stringify({allowlist:boxes.filter(b=>b.box.checked).map(b=>b.name)})});
if(res&&res.approval_id){mcpSay("Richiesta registrata, in attesa di approvazione: l'allowlist del server non cambia finché non la approvi.","warn");mcpRender();return;}
if(await mcpLoad())mcpSay("Allowlist salvata per "+id+".","ok");else mcpSay("Allowlist salvata, ma la lista non si è ricaricata: premi “Collega e aggiorna”.","warn");}
catch(e){mcpSay(e&&e.message?e.message:"Allowlist non salvata.","bad");mcpRender();}
finally{btn.disabled=false;}}
async function mcpLoad(){try{const [servers,tools]=await Promise.all([api("/mcp/servers",{headers:{...mcpHeaders}}),api("/tools",{headers:{...mcpHeaders}})]);
if(!Array.isArray(servers)||!Array.isArray(tools))throw new Error("Risposta non valida dal servizio.");mcpData={servers,tools};mcpRender();mcpSay("","");return true;}
catch(e){mcpData=null;$("mcpList").replaceChildren(mcpEl("div","empty","Server MCP non caricati."));mcpSay(e&&e.message?e.message:"Server MCP non caricati.","bad");return false;}}
""";
}
