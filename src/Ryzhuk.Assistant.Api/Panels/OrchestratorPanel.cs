namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Orchestratore" (TASK-046c): for every goal its delegated steps with executor, run status, cost and certainty, read from
/// <c>GET /orchestrator/overview</c>, plus a pause/resume button per goal that calls the existing <c>PATCH /goals/{id}</c>. Every server
/// string is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as markup, and capped in length; there is no inline
/// handler. It uses its own <c>fetch</c> (not <c>api()</c>) so a 401 stops the refresh timer; any other error backs off. All CSS is
/// scoped under <c>#orchestrator</c> (1px lines, no shadow, mono labels as in the panel redesign).
/// </summary>
internal static class OrchestratorPanel
{
    public const string Css = """
#orchestrator{overflow-wrap:anywhere}
#orchestrator .orc-list{display:grid;gap:8px;min-width:0}
#orchestrator .orc-goal{border:1px solid var(--line);border-radius:10px;padding:9px 12px;min-width:0}
#orchestrator .orc-head{display:flex;flex-wrap:wrap;gap:6px;align-items:center}
#orchestrator .orc-step{display:flex;flex-wrap:wrap;gap:6px;align-items:center;border-top:1px solid var(--line);padding:6px 0;min-width:0}
#orchestrator .orc-step>span{min-width:0}
#orchestrator .orc-mono{font:12px/1.4 ui-monospace,Consolas,monospace;color:var(--muted)}
""";

    public const string SectionHtml = """
<section class="card" id="orchestrator">
  <h2>Orchestratore</h2>
  <p class="help">Per ogni obiettivo: quali attività sono state affidate a un esecutore, a chi, come è andata, quanto è costata e quanto è affidabile il risultato. Puoi mettere in pausa un obiettivo: le sue attività non si possono delegare finché non lo riprendi. Si aggiorna da solo ogni 30 secondi.</p>
  <p class="help"><a href="#budCoord">Impostazioni coordinatore</a></p>
  <p id="orcStatus" class="help" role="status"></p>
  <div id="orcList" class="orc-list" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
</section>
""";

    public const string Script = """
// Orchestratore (TASK-046c). Server strings are always textContent, never markup; its own fetch so a 401 stops the timer.
const orcHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const orcGoalStates={active:"Attivo",done:"Completato",paused:"In pausa",cancelled:"Annullato"};
const orcRunStates={Completed:"Completata",Submitted:"Inviata",ApprovalRequired:"In attesa di approvazione",Refused:"Rifiutata",Failed:"Fallita"};
const orcRefreshMs=30000,orcMaxBackoffMs=300000,orcMaxText=200;
let orcTimer=null,orcDelay=orcRefreshMs,orcStopped=false,orcBusy=false;
function orcText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>orcMaxText?s.slice(0,orcMaxText)+"…":s;}
function orcEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=orcText(text);return e;}
function orcLabel(map,key){return Object.hasOwn(map,key)?map[key]:key;}
function orcSay(text,kind){const s=$("orcStatus");s.textContent=text;s.className="help "+(kind||"");}
function orcSchedule(){clearTimeout(orcTimer);orcTimer=null;if(!orcStopped)orcTimer=setTimeout(orcLoad,orcDelay);}
async function orcFetch(method,path,body){const headers={...orcHeaders,...authHeaders()};const opts={method,headers,credentials:"same-origin"};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}
const r=await fetch("/v1/assistant"+path,opts);if(r.status===401){orcStopped=true;clearTimeout(orcTimer);orcTimer=null;const e=new Error("Token non valido o sessione scaduta: aggiornamento automatico fermato.");e.unauthorized=true;throw e;}
if(!r.ok)throw new Error(r.status===403?"Accesso non autorizzato.":"Errore HTTP "+r.status);const t=await r.text();return t?JSON.parse(t):null;}
function orcCost(v){const n=Number(v);return v===undefined||v===null||!Number.isFinite(n)?"":"€ "+n.toLocaleString("it-IT",{minimumFractionDigits:2,maximumFractionDigits:4});}
function orcStep(s){const row=orcEl("div","orc-step");row.append(orcEl("span","label",s.title),orcEl("span","pill",orcLabel(orcRunStates,String(s.run_status??""))));
if(s.executor_id)row.append(orcEl("span","orc-mono","esecutore: "+s.executor_id));const cost=orcCost(s.cost_eur);if(cost)row.append(orcEl("span",null,"Costo: "+cost));
if(s.certainty)row.append(orcEl("span","pill","Certezza: "+s.certainty));return row;}
function orcToggle(g){const next=g.status==="paused"?"active":"paused";return orcRun(()=>orcFetch("PATCH","/goals/"+encodeURIComponent(g.id),{status:next}),next==="paused"?"Obiettivo in pausa.":"Obiettivo ripreso.");}
function orcGoal(g){const box=orcEl("div","orc-goal");const head=orcEl("div","orc-head");head.append(orcEl("span","label",g.title),orcEl("span","pill",orcLabel(orcGoalStates,String(g.status??""))));
if(g.status==="active"||g.status==="paused"){const b=orcEl("button",g.status==="paused"?"primary":null,g.status==="paused"?"Riprendi":"Metti in pausa");b.type="button";b.addEventListener("click",()=>orcToggle(g));head.append(b);}
box.append(head);const steps=Array.isArray(g.steps)?g.steps:[];
if(g.status!=="active")box.append(orcEl("div","help","Obiettivo non attivo: nessuna attività viene delegata."));else if(!steps.length)box.append(orcEl("div","empty","Nessuna attività."));
for(const s of steps)box.append(orcStep(s));return box;}
function orcRender(data){const list=$("orcList");const goals=Array.isArray(data&&data.goals)?data.goals:[];list.replaceChildren(...goals.map(orcGoal));
if(!goals.length)list.append(orcEl("div","empty","Nessun obiettivo."));if(data&&data.truncated)list.append(orcEl("div","help warn","Elenco troncato: mostrati al massimo 50 obiettivi e 20 attività per obiettivo."));}
async function orcLoad(keepStatus){if(!hasAuth())return;try{orcRender(await orcFetch("GET","/orchestrator/overview"));orcDelay=orcRefreshMs;if(keepStatus!==true&&!orcBusy)orcSay("","");}
catch(e){if(!e.unauthorized)orcDelay=Math.min(orcDelay*2,orcMaxBackoffMs);orcSay(e&&e.message?e.message:"Orchestratore non caricato.","bad");}finally{orcSchedule();}}
async function orcRun(work,done){if(orcBusy)return;orcBusy=true;orcSay("…","");try{await work();orcSay(done,"ok");}catch(e){orcSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}finally{orcBusy=false;}if(!orcStopped)await orcLoad(true);}
function orcStart(){orcStopped=false;orcDelay=orcRefreshMs;return orcLoad();}
""";
}
