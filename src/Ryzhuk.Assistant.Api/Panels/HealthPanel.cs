namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Salute" (TASK D1): the owner sees at a glance whether the assistant is healthy, each problem with the action to take.
/// Kept apart from <see cref="DashboardEndpoints"/> like <see cref="CodingTasksPanel"/>. The report comes from
/// <c>GET /health</c>; every value is still rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as markup.
/// All CSS is scoped under <c>#health</c>.
/// </summary>
internal static class HealthPanel
{
    public const string Css = """
#health{overflow-wrap:anywhere}
#health .hl-scroll{overflow-x:auto;max-width:100%;min-width:0}
#health .hl-table{border-collapse:collapse;width:100%;font-size:14px}
#health .hl-table th,#health .hl-table td{text-align:left;padding:8px 10px;border-bottom:1px solid var(--line);vertical-align:top}
#health .hl-table th{color:var(--muted);font-weight:600;white-space:nowrap}
#health .hl-state{white-space:nowrap;font-weight:650}
#health .hl-action{color:var(--warn)}
""";

    public const string SectionHtml = """
<section class="card" id="health">
  <h2>Salute</h2>
  <p class="help">Controlli di sola lettura sullo stato dell'assistente. Per ogni problema trovi che cosa fare. “Sconosciuto” significa che il controllo non è stato possibile o la funzione non esiste ancora, non che vada tutto bene.</p>
  <div class="toolbar"><span id="hlOverall" class="pill">Non verificato</span><button class="primary" id="hlRecheck" type="button">Ricontrolla</button><span id="hlMeta" class="muted small"></span></div>
  <p id="hlStatus" class="help" role="status"></p>
  <div id="hlList" class="hl-scroll"><div class="empty">Premi “Collega e aggiorna” per vedere lo stato di salute.</div></div>
</section>
""";

    public const string Script = """
// Health (TASK D1). Every value from the report is text: createElement + textContent only, never markup.
const hlStates={ok:["✔","Ok","ok"],warn:["⚠","Attenzione","warn"],fail:["✖","Problema","bad"],unknown:["?","Sconosciuto","warn"]};
let hlBusy=false;
function hlEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function hlState(status){return Object.hasOwn(hlStates,status)?hlStates[status]:hlStates.unknown;}
function hlTime(v){const d=new Date(v);return Number.isNaN(d.getTime())?"ora non indicata":d.toLocaleTimeString("it-IT");}
function renderHealth(report){const list=$("hlList");list.replaceChildren();const checks=report&&Array.isArray(report.checks)?report.checks:[];
const overall=hlState(report&&report.overall);const pill=$("hlOverall");pill.textContent=overall[0]+" "+overall[1];pill.className=("pill "+overall[2]).trim();
$("hlMeta").textContent=report&&report.checked_at_utc?"Controllato alle "+hlTime(report.checked_at_utc):"";
if(!checks.length){list.append(hlEl("div","empty","Nessun controllo restituito dal servizio."));return;}
const table=hlEl("table","hl-table");const head=hlEl("tr");for(const h of ["Stato","Controllo","Dettaglio","Cosa fare"])head.append(hlEl("th",null,h));const thead=hlEl("thead");thead.append(head);const body=hlEl("tbody");
for(const c of checks){const st=hlState(c.status);const tr=hlEl("tr");tr.dataset.checkId=typeof c.id==="string"?c.id:"";const state=hlEl("td","hl-state "+st[2],st[0]+" "+st[1]);const action=hlEl("td","hl-action",typeof c.action_it==="string"?c.action_it:"");
tr.append(state,hlEl("td",null,String(c.title_it??"")),hlEl("td",null,String(c.detail_it??"")),action);body.append(tr);}
table.append(thead,body);list.append(table);}
const hlDetail={offline:"Il servizio non risponde: controlla che l'assistente sia acceso.","no-permission":"Token non valido o accesso non autorizzato.",empty:"Nessun controllo restituito dal servizio."};
async function loadHealth(refresh){const st=$("hlStatus");pkSet(st,"loading");const r=await pkFetch("/health"+(refresh?"?refresh=1":""));
if(r.state==="connected"||r.state==="empty")renderHealth(r.data);
pkSet(st,r.state,r.state==="connected"?(refresh?"Controllo aggiornato.":""):r.state==="error"?(r.detail||"Controllo non riuscito."):hlDetail[r.state]);}
$("hlRecheck").addEventListener("click",async()=>{if(hlBusy)return;hlBusy=true;$("hlRecheck").disabled=true;try{await loadHealth(true);}finally{hlBusy=false;$("hlRecheck").disabled=false;}});
""";
}
