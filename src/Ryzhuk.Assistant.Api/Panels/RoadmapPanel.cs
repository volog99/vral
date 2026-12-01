namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "A che punto siamo": the roadmap section of <c>/assistant</c> with the automatic per-task agent list and the secondary
/// costs section (TASK-006), kept apart from <see cref="DashboardEndpoints"/> so the page
/// shell stays small. The roadmap is untrusted data: every dynamic value is rendered with <c>textContent</c> /
/// <c>createElement</c>, never <c>innerHTML</c>. All CSS is scoped under <c>#roadmap</c> so it cannot leak into other sections.
/// </summary>
internal static class RoadmapPanel
{
    public const string Css = """
#roadmap{--todo:#93a1bb;--note:#2a2614;--noteLine:#6b5a22;overflow-wrap:anywhere}
#roadmap .rm-head{display:flex;flex-wrap:wrap;justify-content:space-between;align-items:center;gap:8px}
#roadmap .rm-title{font-size:22px;margin:8px 0 0}
#roadmap .lead{margin:2px 0 0;color:var(--muted)}
#roadmap .count{display:flex;flex-wrap:wrap;gap:6px 18px;margin:12px 0 0;font-size:14.5px;color:var(--muted)}
#roadmap .count b{color:var(--text)}
#roadmap h3.rm-sub{font-size:14px;text-transform:uppercase;letter-spacing:.06em;color:var(--muted);margin:26px 0 10px;font-weight:600}
#roadmap .now{border:1px solid var(--line);border-left:4px solid var(--accent);border-radius:12px;padding:14px 16px;background:#0e1628;display:grid;gap:10px}
#roadmap .now+.now{margin-top:12px}
#roadmap .now.pause{border-left-color:var(--warn)}
#roadmap .now h4{margin:0;font-size:17px}
#roadmap .now p{margin:0}
#roadmap .steps{display:flex;gap:4px}
#roadmap .steps i{flex:1;height:7px;border-radius:9px;background:var(--line)}
#roadmap .steps i.d{background:var(--ok)}
#roadmap .steps i.a{background:var(--accent)}
#roadmap .chip{display:inline-block;font-size:12.5px;font-weight:600;padding:1px 9px;border-radius:99px;border:1px solid currentColor;white-space:nowrap;vertical-align:2px}
#roadmap .c-done{color:var(--ok)}#roadmap .c-now{color:var(--accent)}#roadmap .c-pause{color:var(--warn)}#roadmap .c-block{color:var(--bad)}#roadmap .c-todo{color:var(--todo)}
#roadmap .phase{margin:0 0 6px;font-weight:650;font-size:17px}
#roadmap .phase span{color:var(--muted);font-weight:400;font-size:14.5px}
#roadmap ol.road{list-style:none;margin:0 0 22px;padding:0 0 0 22px;border-left:2px solid var(--line);display:grid;gap:10px}
#roadmap ol.road>li{position:relative;min-width:0}
#roadmap ol.road>li::before{content:"";position:absolute;left:-30px;top:17px;width:12px;height:12px;border-radius:50%;background:var(--bg);border:2px solid var(--todo)}
#roadmap ol.road>li.s-done::before{background:var(--ok);border-color:var(--ok)}
#roadmap ol.road>li.s-now::before{background:var(--accent);border-color:var(--accent)}
#roadmap ol.road>li.s-pause::before{border-color:var(--warn)}
#roadmap ol.road>li.s-block::before{border-color:var(--bad)}
#roadmap details{border:1px solid var(--line);border-radius:12px;background:#0e1628}
#roadmap summary{list-style:none;cursor:pointer;padding:12px 16px;display:grid;grid-template-columns:minmax(0,1fr) auto;gap:2px 12px;align-items:baseline}
#roadmap summary::-webkit-details-marker{display:none}
#roadmap summary:focus-visible{outline:2px solid var(--accent);outline-offset:2px;border-radius:12px}
#roadmap summary .t{font-weight:650;min-width:0}
#roadmap summary .id{color:var(--muted);font-weight:400;font-size:13.5px;margin-right:6px}
#roadmap summary .s{grid-column:1/-1;color:var(--muted);font-size:14.5px}
#roadmap .rm-body{padding:0 16px 16px;display:grid;gap:14px}
#roadmap .rm-body h5{margin:0 0 4px;font-size:13px;text-transform:uppercase;letter-spacing:.05em;color:var(--muted);font-weight:600}
#roadmap .who,#roadmap .sub{list-style:none;margin:0;padding:0;display:grid;gap:8px}
#roadmap .who li{display:grid;grid-template-columns:160px minmax(0,1fr);gap:2px 12px;font-size:14.5px}
#roadmap .who .r{font-weight:600}
#roadmap .note{border:1px solid var(--noteLine);background:var(--note);border-radius:10px;padding:10px 12px;font-size:14.5px}
#roadmap .note b{color:var(--warn)}
#roadmap .note+.note{margin-top:8px}
#roadmap .res{margin:0;font-size:14.5px;color:var(--muted)}
#roadmap .sub{gap:6px;font-size:14.5px}
#roadmap .sub li{display:grid;grid-template-columns:22px minmax(0,1fr);gap:8px}
#roadmap .sub .m{font-weight:700}
#roadmap .sub .m.d{color:var(--ok)}#roadmap .sub .m.p{color:var(--accent)}#roadmap .sub .m.t{color:var(--todo)}
#roadmap .rm-note{font-size:13px;color:var(--muted);margin:10px 0 0}
#roadmap .rm-body{grid-template-columns:minmax(0,1fr)}
#roadmap .ag-list{list-style:none;margin:0;padding:0;display:grid;gap:8px}
#roadmap .ag{display:grid;gap:2px;min-width:0;font-size:14.5px}
#roadmap .ag.d1,#roadmap .ag.d2,#roadmap .ag.d3{padding-left:10px;border-left:2px solid var(--line)}
#roadmap .ag.d1{margin-left:16px}#roadmap .ag.d2{margin-left:32px}#roadmap .ag.d3{margin-left:48px}
#roadmap .ag-meta{color:var(--muted);font-size:13.5px}
#roadmap .rm-extra{display:grid;gap:12px;margin-top:22px}
#roadmap .rm-extra .toolbar{margin:0}
#roadmap .rm-extra p{margin:0}
#roadmap .rm-scroll{overflow-x:auto;max-width:100%;min-width:0}
#roadmap .rm-table{border-collapse:collapse;width:100%;font-size:14px}
#roadmap .rm-table th,#roadmap .rm-table td{text-align:left;padding:6px 10px;border-bottom:1px solid var(--line);white-space:nowrap}
#roadmap .rm-table th{color:var(--muted);font-weight:600}
@media(max-width:560px){#roadmap .who li{grid-template-columns:1fr}#roadmap .rm-title{font-size:19px}}
""";

    public const string SectionHtml = """
<section class="card" id="roadmap">
  <div class="rm-head"><h2>A che punto siamo</h2><button id="reloadRoadmap" type="button">Ricarica</button></div>
  <div id="roadmapBody"><div class="empty">Inserisci il token e premi “Collega e aggiorna” per vedere la roadmap del progetto.</div></div>
  <div class="rm-extra">
    <div id="agentsUnlinked"></div>
    <div class="toolbar"><button id="refreshActivity" type="button">Aggiorna elenco agenti</button></div>
    <p id="agentsStatus" class="help" role="status"></p>
    <div id="agentsCosts"></div>
  </div>
</section>
""";

    public const string Script = """
const rmChip={done:["fatto","c-done"],in_progress:["in corso","c-now"],paused:["in pausa","c-pause"],blocked:["bloccato","c-block"],next:["prossimo","c-todo"],todo:["da fare","c-todo"],unknown:["sconosciuto","c-todo"]};
const rmLi={done:"s-done",in_progress:"s-now",paused:"s-pause",blocked:"s-block"};
const rmCount=[["done","fatto","fatti"],["in_progress","in lavorazione","in lavorazione"],["paused","in pausa","in pausa"],["blocked","bloccato","bloccati"],["next","prossimo","prossimi"],["todo","da fare","da fare"],["unknown","sconosciuto","sconosciuti"]];
const rmPhase={done:"completata",in_progress:"in corso",todo:"da fare"};
const rmErrors={source_root_not_found:"Non trovo la cartella del progetto. Avvia l'assistente dal repository oppure imposta RYZHUK_ASSISTANT_SOURCE_ROOT.",not_found:"Il file della roadmap (docs/ROADMAP.json) non esiste ancora.",too_large:"Il file della roadmap è troppo grande (massimo 256 KB).",invalid_json:"Il file della roadmap non è leggibile: va corretto.",unsupported_version:"Il file della roadmap non è leggibile: va corretto.",link_skipped:"Il file della roadmap è un collegamento: per sicurezza non viene letto.",read_failed:"Non riesco a leggere il file della roadmap."};
function rmPlural(n,one,many){return n===1?one:many;}
function rmGet(map,key){return typeof key==="string"&&Object.hasOwn(map,key)?map[key]:undefined;}
function rmEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function rmChipEl(status){const c=rmGet(rmChip,status)||rmChip.unknown;return rmEl("span","chip "+c[1],c[0]);}
function rmDay(s){const m=/^(\d{4})-(\d{2})-(\d{2})$/.exec(s||"");return m?m[3]+"/"+m[2]+"/"+m[1]:"";}
function rmUpdated(s){const d=s?new Date(s):null;return d&&!Number.isNaN(d.getTime())?d.toLocaleString("it-IT"):"data sconosciuta";}
function rmStatusLine(text){const p=rmEl("p","help",text);p.setAttribute("role","status");return p;}
function rmTasks(doc){const all=[];for(const ph of doc.phases||[])for(const t of ph.tasks||[])all.push(t);return all;}
function rmStepsBar(steps){const bar=rmEl("div","steps");const done=steps.filter(s=>s.status==="done").length;bar.setAttribute("role","img");bar.setAttribute("aria-label",done+" "+rmPlural(done,"passo fatto","passi fatti")+" su "+steps.length);for(const s of steps)bar.append(rmEl("i",s.status==="done"?"d":s.status==="in_progress"?"a":""));return bar;}
function rmNowCard(t){const card=rmEl("div","now"+(t.status==="paused"?" pause":""));const h=rmEl("h4",null,t.title+" ");h.append(rmChipEl(t.status));card.append(h);const text=t.now||t.summary;if(text)card.append(rmEl("p",null,text));if((t.steps||[]).length)card.append(rmStepsBar(t.steps));return card;}
function rmBlock(title,content){const d=rmEl("div");d.append(rmEl("h5",null,title),content);return d;}
function rmTaskBody(t){const body=rmEl("div","rm-body");
if((t.steps||[]).length){const ul=rmEl("ul","sub");for(const s of t.steps){const li=rmEl("li");const mark=s.status==="done"?["✓","d"]:s.status==="in_progress"?["▶","p"]:["○","t"];const txt=rmEl("span");txt.append(rmEl("b",null,s.title));if(s.note)txt.append(" "+s.note);li.append(rmEl("span","m "+mark[1],mark[0]),txt);ul.append(li);}body.append(rmBlock("Passi",ul));}
if((t.work||[]).length){const ul=rmEl("ul","who");for(const w of t.work){const li=rmEl("li");li.append(rmEl("span","r",w.role),rmEl("span",null,w.what));ul.append(li);}body.append(rmBlock("Chi ci ha lavorato",ul));}
if((t.issues||[]).length){const wrap=rmEl("div");for(const i of t.issues){const n=rmEl("div","note");n.append(rmEl("b",null,i.title+":")," "+i.text);wrap.append(n);}body.append(rmBlock("Imprevisti",wrap));}
if(t.result)body.append(rmBlock("Risultato",rmEl("p","res",t.result)));
return body;}
function rmTaskItem(t){const li=rmEl("li",rmGet(rmLi,t.status)||"");if(typeof t.id==="string")li.dataset.taskId=t.id;const det=rmEl("details");if(t.status==="in_progress"||t.status==="paused")det.open=true;const sum=rmEl("summary");const title=rmEl("span","t");title.append(rmEl("span","id",t.id),t.title);sum.append(title,rmChipEl(t.status));if(t.summary)sum.append(rmEl("span","s",t.summary));det.append(sum);const body=rmTaskBody(t);if(body.childElementCount)det.append(body);li.append(det);return li;}
function rmPhaseHead(ph){const p=rmEl("p","phase",ph.title+" ");const when=ph.status==="done"?(ph.completed_on?"completata il "+rmDay(ph.completed_on):"completata"):(rmGet(rmPhase,ph.status)||"stato sconosciuto");p.append(rmEl("span",null,when));return p;}
function renderRoadmap(r){const box=$("roadmapBody");box.replaceChildren();
const warnings=r&&Array.isArray(r.warnings)?r.warnings:[];
if(!r||!r.available||!r.roadmap){box.append(rmStatusLine(rmGet(rmErrors,r&&r.error)||"Non riesco a leggere il file della roadmap."));rmSafeApplyActivity();return;}
const doc=r.roadmap,tasks=rmTasks(doc);
box.append(rmEl("h3","rm-title",doc.project||"Ryzhuk Assistant"),rmEl("p","lead","Aggiornato il "+rmUpdated(doc.updated_at)));
const count=rmEl("div","count");for(const ph of doc.phases||[]){const s=rmEl("span");s.append(rmEl("b",null,ph.title)," "+(rmGet(rmPhase,ph.status)||"sconosciuta"));count.append(s);}
for(const [st,one,many] of rmCount){const n=tasks.filter(t=>t.status===st).length;if(n){const s=rmEl("span");s.append(rmEl("b",null,String(n))," task "+rmPlural(n,one,many));count.append(s);}}
box.append(count);
if(warnings.length)box.append(rmEl("p","rm-note","Alcune voci della roadmap non sono complete ("+warnings.length+" "+rmPlural(warnings.length,"avviso","avvisi")+")."));
box.append(rmEl("h3","rm-sub","Adesso"));
let current=tasks.filter(t=>t.status==="in_progress");if(!current.length)current=tasks.filter(t=>t.status==="paused");
if(current.length)for(const t of current)box.append(rmNowCard(t));else box.append(rmEl("p","res","Nessun task in corso in questo momento."));
box.append(rmEl("h3","rm-sub","Roadmap"));
for(const ph of doc.phases||[]){box.append(rmPhaseHead(ph));const ol=rmEl("ol","road");for(const t of ph.tasks||[])ol.append(rmTaskItem(t));box.append(ol);}
rmSafeApplyActivity();}
async function loadRoadmap(){try{renderRoadmap(await api("/roadmap"));}catch(e){$("roadmapBody").replaceChildren(rmStatusLine(e.message));}}
// Agent activity (TASK-006). Every value below comes from transcripts and is untrusted: text only, never HTML. Run ids contain "/" and are
// used only as Map/Set keys, never in markup or selectors. The roadmap and the activity load independently; whichever arrives last
// re-applies the shared rmActivity state, so a failing activity store never hides the roadmap.
const rmAgentLabel={main:"Coordinatore","implementatore-dotnet":"Implementatore","revisore-codice":"Revisore del codice","revisore-sicurezza":"Revisore di sicurezza","sincronizzatore-doc":"Aggiornatore documenti",esploratore:"Esploratore del progetto","riparatore-test":"Correttore test","scrittore-test":"Scrittore test","implementatore-pannello":"Implementatore pannello","implementatore-script":"Implementatore script","dotnet-implementer":"Implementatore","code-reviewer":"Revisore del codice","security-reviewer":"Revisore di sicurezza","docs-sync":"Aggiornatore documenti","repo-scout":"Esploratore del progetto",Explore:"Esploratore","claude-code-guide":"Guida Claude Code","test-fixer":"Correttore test","general-purpose":"Agente generico",Plan:"Pianificatore"};
const rmOutcome={completed:"completato",stopped_by_user:"fermato da te",running:"in corso",error:"errore",unknown:"sconosciuto"};
let rmActivity=null,rmModels=null,rmScanning=false;
function rmAgentName(type){return rmGet(rmAgentLabel,type)||String(type??"");}
function rmWhen(s){const d=s?new Date(s):null;if(!d||Number.isNaN(d.getTime()))return "data sconosciuta";return "il "+d.toLocaleDateString("it-IT",{day:"2-digit",month:"2-digit",year:"numeric"})+" alle "+d.toLocaleTimeString("it-IT",{hour:"2-digit",minute:"2-digit"});}
function rmMinutes(ms){if(typeof ms!=="number"||!Number.isFinite(ms)||ms<0)return "sconosciuta";return ms<60000?"meno di 1 min":Math.round(ms/60000)+" min";}
function rmUsd(cost){const v=cost&&cost.estimated_usd;if(typeof v!=="number")return "sconosciuto";return v>0&&v<0.005?"meno di $0,01":"circa $"+v.toLocaleString("it-IT",{minimumFractionDigits:2,maximumFractionDigits:2});}
function rmUnpriced(cost){const n=cost&&cost.calls_without_price;return cost&&typeof cost.estimated_usd==="number"&&typeof n==="number"&&n>0?"parziale: "+n+" "+rmPlural(n,"chiamata","chiamate")+" senza prezzo":"";}
function rmTokens(t){const v=t?[t.input,t.output,t.cache_write,t.cache_read].filter(x=>typeof x==="number"):[];return v.length?v.reduce((a,b)=>a+b,0).toLocaleString("it-IT"):"sconosciuti";}
function rmRunRow(run,depth){const li=rmEl("li","ag d"+Math.min(depth,3));const head=rmEl("div");head.append(rmEl("b",null,rmAgentName(run.agent_type)));
const what=run.agent_type==="main"?"sessione principale":run.description;if(what)head.append(" — ",rmEl("span",null,what));
const files=Number.isInteger(run.files_changed)&&run.files_changed>=0?run.files_changed:0;
li.append(head,rmEl("div","ag-meta",[rmWhen(run.started_at),rmMinutes(run.duration_ms),rmGet(rmOutcome,run.outcome)||"sconosciuto",files+" "+rmPlural(files,"file modificato","file modificati")].join(" · ")));return li;}
function rmRunList(runs){const ul=rmEl("ul","ag-list");const ids=new Set(runs.map(r=>r.id)),kids=new Map(),roots=[],seen=new Set();
for(const r of runs){const p=r.parent_run_id;if(p&&p!==r.id&&ids.has(p)){if(!kids.has(p))kids.set(p,[]);kids.get(p).push(r);}else roots.push(r);}
// Iterative pre-order walk (explicit stack): a forged chain of thousands of parent links cannot overflow the call stack. The rows are
// indented up to depth 3 (rmRunRow); the final pass keeps runs that sit in a parent cycle visible.
const walk=start=>{const stack=[[start,0]];while(stack.length){const [r,d]=stack.pop();if(seen.has(r.id))continue;seen.add(r.id);ul.append(rmRunRow(r,d));const c=kids.get(r.id)||[];for(let i=c.length-1;i>=0;i--)stack.push([c[i],d+1]);}};
for(const r of roots)walk(r);for(const r of runs)walk(r);return ul;}
function rmTable(headers,rows){const wrap=rmEl("div","rm-scroll"),table=rmEl("table","rm-table"),head=rmEl("tr");for(const h of headers){const th=rmEl("th",null,h);th.scope="col";head.append(th);}
const thead=rmEl("thead"),tbody=rmEl("tbody");thead.append(head);for(const cells of rows){const tr=rmEl("tr");for(const c of cells)tr.append(rmEl("td",null,String(c)));tbody.append(tr);}table.append(thead,tbody);wrap.append(table);return wrap;}
function rmCostCell(cost){const part=rmUnpriced(cost);return rmUsd(cost)+(part?" (parziale)":"");}
// Per model (TASK-030): unknown values stay "—", never 0. Run duration is the whole run, not a single call (latency per call is not recorded).
function rmDash(v){return typeof v==="number"&&Number.isFinite(v)?v.toLocaleString("it-IT"):"—";}
function rmModelCost(m){const c=m&&m.cost;if(!c||typeof c.estimated_usd!=="number")return "—";return rmUsd(c)+(c.cost_known_calls<m.api_calls?" (parziale)":"");}
function rmModelRow(m,name){const t=m.tokens||{},i=t.input||{},o=t.output||{},d=m.run_duration_ms||{};return [name,m.api_calls??0,rmDash(i.total)+" / "+rmDash(o.total),rmModelCost(m),typeof d.avg==="number"?rmMinutes(d.avg):"—"];}
function rmModelsBlock(data){const rows=(data.models||[]).map(m=>rmModelRow(m,String(m.model??"unknown")));if(data.totals)rows.push(rmModelRow(data.totals,"Totale"));
const block=rmBlock("Per modello",rmTable(["Modello","Chiamate","Token in/out","Costo stimato","Durata media run"],rows));
block.append(rmEl("p","help","Costi stimati dal listino "+(data.price_list_version||"sconosciuto")+"; latenza per chiamata non registrata."));return block;}
function rmCostsCard(report){const det=rmEl("details","rm-costs"),sum=rmEl("summary"),body=rmEl("div","rm-body");sum.append(rmEl("span","t","Costi e consumi"));det.append(sum,body);
const total=rmEl("p");const figure=rmEl("b",null,rmUsd(report.cost));figure.id="costTotal";total.append("Costo totale stimato: ",figure);const part=rmUnpriced(report.cost);if(part)total.append(" ("+part+")");body.append(total);
const src=report.sources||{};body.append(rmEl("p","help","listino del "+(rmDay(src.price_list_valid_from)||"data sconosciuta")+" (versione "+(src.price_list_version||"sconosciuta")+")"));
if(src.price_list_error)body.append(rmEl("p","help","Il file del listino prezzi non è leggibile: vale il listino predefinito."));
body.append(rmBlock("Per task",rmTable(["Task","Agenti","Token totali","Costo"],(report.tasks||[]).map(g=>[g.task_id==null?"Non collegati":g.task_id,g.run_count??0,rmTokens(g.tokens),rmCostCell(g.cost)]))));
body.append(rmBlock("Per tipo di agente",rmTable(["Agente","Volte","Durata media","Costo","Fermato da te"],(report.by_agent_type||[]).map(a=>[rmAgentName(a.agent_type),a.runs??0,rmMinutes(a.avg_duration_ms),rmCostCell(a.cost),a.stopped_by_user??0]))));
if(rmModels)body.append(rmModelsBlock(rmModels));return det;}
function rmApplyActivity(){for(const old of document.querySelectorAll("#roadmapBody .rm-agents")){const body=old.parentElement;old.remove();if(body&&body.classList.contains("rm-body")&&!body.childElementCount)body.remove();}
$("agentsUnlinked").replaceChildren();$("agentsCosts").replaceChildren();
const report=rmActivity;if(!report)return;
const byTask=new Map();let unlinked=null;
for(const g of report.tasks||[]){if(g.task_id==null)unlinked=g;else if(typeof g.task_id==="string"&&!byTask.has(g.task_id))byTask.set(g.task_id,g);}
for(const li of document.querySelectorAll("#roadmapBody li[data-task-id]")){const g=byTask.get(li.dataset.taskId),det=li.querySelector("details");if(!g||!det||!(g.runs||[]).length)continue;
let body=det.querySelector(":scope > .rm-body");if(!body){body=rmEl("div","rm-body");det.append(body);}
const block=rmBlock("Agenti al lavoro",rmRunList(g.runs));block.classList.add("rm-agents");body.append(block);}
if(unlinked&&(unlinked.runs||[]).length){const det=rmEl("details","rm-unlinked"),sum=rmEl("summary"),body=rmEl("div","rm-body");
sum.append(rmEl("span","t","Agenti non collegati a un task"),rmEl("span","chip c-todo",String(unlinked.run_count??unlinked.runs.length)));body.append(rmRunList(unlinked.runs));det.append(sum,body);$("agentsUnlinked").append(det);}
$("agentsCosts").append(rmCostsCard(report));}
// Used by renderRoadmap: an activity rendering error must only set the agents status line, never replace the roadmap body.
function rmSafeApplyActivity(){try{rmApplyActivity();}catch{$("agentsStatus").textContent="Elenco agenti non disponibile";}}
function rmScanLine(scan){if(!scan||(!scan.finished_at&&scan.state!=="running"))return "Elenco non ancora aggiornato: premi “Aggiorna elenco agenti”.";
if(scan.state==="running")return "Aggiornamento in corso…";
if(scan.state==="failed")return "Aggiornamento non riuscito"+(scan.message?": "+scan.message:"")+".";
const extra=[];if(scan.files_skipped>0)extra.push("file saltati: "+scan.files_skipped);if(scan.lines_unparsed>0)extra.push("righe illeggibili: "+scan.lines_unparsed);
const partial=scan.state==="partial";
return "Ultimo aggiornamento"+(partial?" (parziale)":"")+": "+rmUpdated(scan.finished_at)+(extra.length?" ("+extra.join(", ")+")":"")+(partial&&scan.message?" — "+scan.message:"");}
function rmActivityError(e){const m=String(e&&e.message||"");return m.includes("activity_store_unavailable")?"Archivio attività non disponibile":(m||"Elenco agenti non disponibile");}
async function loadAgentActivity(scan){try{const report=await api("/agent-activity/tasks");if(!report||typeof report!=="object")throw new Error("");rmActivity=report;rmModels=null;try{const models=await api("/agent-activity/models");if(models&&typeof models==="object"&&Array.isArray(models.models))rmModels=models;}catch{rmModels=null;}rmApplyActivity();$("agentsStatus").textContent=rmScanLine(scan||(report.sources&&report.sources.last_scan));}
catch(e){rmActivity=null;rmModels=null;rmSafeApplyActivity();$("agentsStatus").textContent=rmActivityError(e);}}
async function refreshActivity(){if(rmScanning)return;rmScanning=true;const button=$("refreshActivity");button.disabled=true;
try{$("agentsStatus").textContent="Aggiornamento in corso…";let scan=await api("/agent-activity/scan",{method:"POST"});
for(let i=0;i<60&&scan&&scan.state==="running";i++){await new Promise(r=>setTimeout(r,1000));scan=await api("/agent-activity/scan");}
if(scan&&scan.state==="running")$("agentsStatus").textContent="L'aggiornamento richiede più tempo del previsto: riprova fra poco.";else await loadAgentActivity(scan);}
catch(e){$("agentsStatus").textContent=rmActivityError(e);}
finally{rmScanning=false;button.disabled=false;}}
$("reloadRoadmap").addEventListener("click",()=>{loadRoadmap();loadAgentActivity();});
$("refreshActivity").addEventListener("click",refreshActivity);
""";
}
