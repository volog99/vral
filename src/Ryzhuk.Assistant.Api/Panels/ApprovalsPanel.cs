namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANELKIT2 «Approvazioni» (Adesso lens, right after «Da decidere»): the pending approvals (<c>GET /approvals</c>) with type, risk and expiry, and
/// Approva / Nega with a two-click confirmation, on the state kit of PANELKIT1 (<c>pkFetch</c>, <c>pkSet</c>). The list state and the state of the
/// last action live in two separate elements, so a fresh read never hides «Salvato» or a refusal. Approve sends the hash shown (<c>current_hash</c>)
/// and the owner origin headers, like the Compiti card; a refusal never shows the body of the answer: 409 and 428/503 have fixed Italian texts.
/// Every server string is written with <c>createElement</c> and <c>textContent</c> ONLY, capped in length; no inline handler. It must be spliced after
/// the kit and after the legacy core. All CSS is scoped under <c>#approvals</c>. No new route: it uses the existing approvals routes.
/// </summary>
internal static class ApprovalsPanel
{
    public const string Css = """
#approvals{overflow-wrap:anywhere}
#approvals .ap-list{display:grid;gap:8px;min-width:0}
#approvals .ap-row{border:1px solid var(--line);border-radius:10px;padding:9px 12px;min-width:0}
#approvals .ap-head{display:flex;flex-wrap:wrap;gap:6px 12px;align-items:center}
#approvals .ap-meta{color:var(--muted)}
#approvals .ap-reason{margin:6px 0 0;min-width:0}
#approvals .ap-actions{display:flex;flex-wrap:wrap;gap:6px;margin-top:8px}
#approvals button[data-armed=true]{border-color:var(--warn);color:var(--warn)}
""";

    public const string SectionHtml = """
<section class="card" id="approvals">
  <h2>Approvazioni</h2>
  <p class="help">Le azioni che aspettano il tuo consenso, con il rischio e la scadenza. Approva e Nega chiedono una conferma: il primo clic prepara, il secondo invia.</p>
  <div class="toolbar"><button id="apRefresh" type="button">Aggiorna</button></div>
  <p id="apStatus" class="help"></p>
  <p id="apAction" class="help"></p>
  <div id="apList" class="ap-list" aria-live="polite"></div>
</section>
""";

    public const string Script = """
// Approvazioni (PANELKIT2). The risk of an approval comes from GET /decisions (closed vocabulary, by source id), never from /approvals. Text only: createElement + textContent, never markup. The body of a refusal is never shown.
const apHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const apMaxItems=50,apMaxText=200,apArmMs=8000,apConfirmMinMs=400;
const apRisk={low:"BASSO",medium:"MEDIO",high:"ALTO",external:"ESTERNO"};
const apVerbs={approve:["Approva","Conferma: approva"],deny:["Nega","Conferma: nega"]};
const apProof="Serve la prova d'identità: approva dal telefono o dal flusso di conferma";
let apBusy=false,apArmed=null,apArmedAt=0,apTimer=0,apSeq=0;
function apText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>apMaxText?s.slice(0,apMaxText)+"…":s;}
function apEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=apText(text);return e;}
function apWhen(iso){const d=typeof iso==="string"?new Date(iso):null;return d&&!Number.isNaN(d.getTime())?d.toLocaleString("it-IT"):"non indicata";}
function apPaint(){for(const b of document.querySelectorAll("#apList button[data-verb]")){const armed=apArmed!==null&&apArmed.id===b.dataset.id&&apArmed.verb===b.dataset.verb;
b.dataset.armed=armed?"true":"false";b.textContent=apVerbs[b.dataset.verb][armed?1:0];b.setAttribute("aria-label",apVerbs[b.dataset.verb][armed?1:0]+": "+b.dataset.type);}}
function apLock(on){for(const b of document.querySelectorAll("#approvals button"))b.disabled=on;}
function apRow(i,risks){const row=apEl("div","ap-row");const type=apText(i.action_kind)||apText(i.kind)||"Approvazione";
const risk=risks.has(i.id)?risks.get(i.id):"non indicato";
const head=apEl("div","ap-head");head.append(apEl("strong","ap-type",type),apEl("span","ap-meta","Rischio: "+risk),apEl("span","ap-meta","Scade: "+apWhen(i.expires_at)));row.append(head);
if(typeof i.reason==="string"&&i.reason)row.append(apEl("p","ap-reason",i.reason));
const box=apEl("div","ap-actions");
for(const verb of ["approve","deny"]){const b=apEl("button","",apVerbs[verb][0]);b.type="button";b.dataset.verb=verb;b.dataset.id=String(i.id);b.dataset.type=type;b.addEventListener("keydown",e=>{if(e.repeat)e.preventDefault();});b.addEventListener("click",e=>apClick(i,verb,e));box.append(b);}
row.append(box);return row;}
async function apRisks(){const risks=new Map();const r=await pkFetch("/decisions");
if(r.state==="connected"&&r.data&&Array.isArray(r.data.items))for(const d of r.data.items){if(d&&d.source==="approval"&&typeof d.source_id==="string"&&typeof d.risk==="string"&&Object.hasOwn(apRisk,d.risk))risks.set(d.source_id,apRisk[d.risk]);}
return risks;}
async function apLoad(){if(!hasAuth())return;const my=++apSeq,st=$("apStatus");pkSet(st,"loading");const r=await pkFetch("/approvals");if(my!==apSeq)return;const risks=r.state==="connected"?await apRisks():new Map();if(my!==apSeq)return;
if(r.state==="connected"&&Array.isArray(r.data)){const items=r.data.filter(i=>i&&typeof i==="object"&&typeof i.id==="string").slice(0,apMaxItems);apArmed=null;clearTimeout(apTimer);$("apList").replaceChildren(...items.map(i=>apRow(i,risks)));apPaint();
pkSet(st,"connected",items.length+(items.length===1?" in attesa":" in attesa")+(r.data.length>apMaxItems?" (mostrate le prime "+apMaxItems+")":""));}
else if(r.state==="empty"){apArmed=null;$("apList").replaceChildren();pkSet(st,"empty","Nessuna approvazione in attesa");}
else if(r.state==="connected")pkSet(st,"error","Risposta non valida");
else pkSet(st,r.state,r.state==="error"?"Il servizio ha risposto con un errore (HTTP "+r.status+")":"");}
function apOutcome(r,verb){if(r.state==="connected"||r.state==="empty")return["saved",verb==="approve"?"Approvata.":"Negata.",false];
if(r.state==="offline")return["offline","",false];if(r.state==="no-permission")return["no-permission","",false];
if(r.status===409)return["error","Voce già risolta, scaduta o cambiata: ho riletto l'elenco.",true];
if(r.status===404)return["error","Voce non trovata: ho riletto l'elenco.",true];
if(r.status===428||r.status===503)return["error",apProof,false];
if(r.status===422)return["error","Richiesta non valida.",false];
return["error","Operazione non riuscita (HTTP "+r.status+").",false];}
// The confirm must be a second, deliberate action: a double-click, a held Enter (key auto-repeat) or a click right after arming does not count.
async function apClick(item,verb,ev){if(apBusy||typeof item.id!=="string"||!item.id)return;
if(!(apArmed&&apArmed.id===item.id&&apArmed.verb===verb)){apArmed={id:item.id,verb};apArmedAt=Date.now();clearTimeout(apTimer);apTimer=setTimeout(()=>{apArmed=null;apPaint();},apArmMs);apPaint();return;}
if((ev&&ev.detail>1)||Date.now()-apArmedAt<apConfirmMinMs)return;
clearTimeout(apTimer);apArmed=null;apPaint();apBusy=true;apLock(true);const st=$("apAction");pkSet(st,"saving");
try{const opts={method:"POST",headers:{...apHeaders}};
if(verb==="approve"&&typeof item.resource_hash==="string"&&item.resource_hash){opts.headers["Content-Type"]="application/json";opts.body=JSON.stringify({current_hash:item.resource_hash});}
const r=await pkFetch("/approvals/"+encodeURIComponent(item.id)+"/"+verb,opts);const [state,detail,reload]=apOutcome(r,verb);pkSet(st,state,detail);
if(state==="saved"||reload)await apLoad();}
finally{apBusy=false;apLock(false);}}
document.addEventListener("panel:connected",apLoad);
$("apRefresh").addEventListener("click",()=>{apArmed=null;apPaint();return apLoad();});
""";
}
