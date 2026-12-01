namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Obiettivi" and "Piano" (TASK-041b): the owner's goals with metric, target, progress bar, criteria, nested sub-goals and deadline,
/// the activities under each goal, forms to add a goal / sub-goal / activity, status buttons, and the plan (the next actions that can be
/// worked on now). Kept apart from <see cref="DashboardEndpoints"/> like <see cref="BudgetPanel"/>. Every text from the server or the
/// owner (titles, criteria, next actions are free text) is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as
/// markup; there is no inline handler: deleting asks for an inline confirmation, and handing an activity to an executor (TASK-046b, which can
/// cost money) asks the one browser <c>confirm</c> dialog before the POST. Each goal also lists its "Registro agenti" (the agent-message registry of that goal). All CSS is scoped under
/// <c>#goals</c>. The panel talks to <c>/goals</c> with the owner origin headers.
/// </summary>
internal static class GoalsPanel
{
    public const string Css = """
#goals{overflow-wrap:anywhere}
#goals .goal-list{display:grid;gap:8px;min-width:0}
#goals .goal-item{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#goals .goal-sub{display:grid;gap:8px;margin:8px 0 0 12px;padding-left:10px;border-left:2px solid var(--line)}
#goals .goal-meta{display:flex;flex-wrap:wrap;gap:6px;align-items:center;margin-top:6px}
#goals .goal-bar{height:8px;border-radius:999px;background:#26334b;overflow:hidden;margin-top:6px}
#goals .goal-bar>div{height:100%;background:var(--ok)}
#goals .goal-crit{margin:6px 0 0;padding-left:18px}
#goals .goal-acts{margin-top:8px}
#goals .goal-act{border-top:1px solid var(--line);padding:6px 0}
#goals .goal-form{display:grid;gap:8px;margin-top:10px}
#goals .goal-form label{display:grid;gap:3px}
#goals .goal-form input,#goals .goal-form select,#goals .goal-form textarea{width:100%;min-width:0}
#goals .goal-form textarea{min-height:44px;resize:vertical;font:inherit;color:var(--text);background:#1b2940;border:1px solid #3a4a67;border-radius:8px;padding:9px 11px}
#goals .goal-num{width:110px}
#goals details{margin-top:12px}
#goals .goal-msg{border-top:1px solid var(--line);padding:6px 0}
""";

    public const string SectionHtml = """
<section class="card" id="goals">
  <h2>Obiettivi</h2>
  <p class="help">I tuoi obiettivi con un numero da raggiungere, i criteri di successo e le attività per arrivarci. La percentuale è calcolata: un obiettivo con sotto-obiettivi è la media dei suoi sotto-obiettivi. L'assistente registra e calcola soltanto: non avvia missioni e non cambia nulla da solo.</p>
  <p id="goalStatus" class="help" role="status"></p>
  <h3>Piano: cosa fare adesso</h3>
  <div id="goalNext" class="goal-list" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
  <h3>Obiettivi</h3>
  <div id="goalList" class="goal-list" aria-live="polite"><div class="empty">Nessun obiettivo.</div></div>
  <details open>
    <summary>Aggiungi un obiettivo o un sotto-obiettivo</summary>
    <div class="goal-form">
      <input id="goalTitle" maxlength="200" placeholder="Titolo" aria-label="Titolo dell'obiettivo">
      <label>Sotto-obiettivo di
        <select id="goalParent" aria-label="Obiettivo padre"><option value="">Nessuno (obiettivo principale)</option></select>
      </label>
      <input id="goalMetric" maxlength="60" placeholder="Cosa misuri (es. ricavi)" aria-label="Metrica">
      <input id="goalUnit" maxlength="60" placeholder="Unità (es. euro)" aria-label="Unità">
      <label>Valore da raggiungere
        <input id="goalTarget" inputmode="decimal" maxlength="20" placeholder="es. 1000" aria-label="Valore da raggiungere">
      </label>
      <label>Valore di partenza (vuoto = 0)
        <input id="goalCurrent" inputmode="decimal" maxlength="20" aria-label="Valore di partenza">
      </label>
      <label>Scadenza (facoltativa)
        <input id="goalDeadline" type="date" aria-label="Scadenza">
      </label>
      <label>Criteri di successo (uno per riga)
        <textarea id="goalCriteria" rows="3" maxlength="4000" aria-label="Criteri di successo"></textarea>
      </label>
      <div><button class="primary" id="goalAdd" type="button">Aggiungi obiettivo</button></div>
    </div>
  </details>
  <details>
    <summary>Aggiungi un'attività</summary>
    <div class="goal-form">
      <label>Obiettivo
        <select id="goalActGoal" aria-label="Obiettivo dell'attività"></select>
      </label>
      <input id="goalActTitle" maxlength="200" placeholder="Titolo dell'attività" aria-label="Titolo dell'attività">
      <input id="goalActNext" maxlength="300" placeholder="Prossima azione concreta (facoltativa)" aria-label="Prossima azione">
      <label>Dipende da (facoltativa)
        <select id="goalActDep" aria-label="Dipendenza"><option value="">Nessuna dipendenza</option></select>
      </label>
      <label>Scadenza (facoltativa)
        <input id="goalActDeadline" type="date" aria-label="Scadenza dell'attività">
      </label>
      <div><button class="primary" id="goalActAdd" type="button">Aggiungi attività</button></div>
    </div>
  </details>
</section>
""";

    public const string Script = """
// Obiettivi e Piano (TASK-041b). Texts are always textContent, never markup; deleting asks for an inline confirmation; delegating asks a browser confirmation first (TASK-046b).
const goalHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const goalStates={active:"Attivo",done:"Completato",paused:"In pausa",cancelled:"Annullato"};
const goalActStates={todo:"Da fare",doing:"In corso",done:"Fatta",blocked:"Bloccata"};
const goalMsgKinds={request:"richiesta",result:"risultato",verdict:"verdetto"};
let goalBusy=false;let goalFlat=[];const goalOpen=new Set();const goalRegOpen=new Set();
function goalEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function goalSay(text,kind){const s=$("goalStatus");s.textContent=text;s.className="help "+(kind||"");}
function goalCall(method,path,body){const headers={...goalHeaders};const opts={method,headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api(path,opts);}
function goalDate(v){if(!v)return"";const d=new Date(v);return Number.isNaN(d.getTime())?"":d.toLocaleDateString("it-IT");}
function goalIso(date){return date?date+"T00:00:00Z":null;}
function goalPct(v){const n=Number(v);return Number.isFinite(n)?Math.min(100,Math.max(0,n)):0;}
function goalNum(text,label,optional){const t=String(text??"").trim();if(!t){if(optional)return null;throw new Error(label+": inserisci un numero.");}
if(!/^\d{1,12}([.,]\d{1,6})?$/.test(t))throw new Error(label+": numero non valido (esempio 12,5).");return Number(t.replace(",","."));}
function goalBtn(label,cls,fn){const b=goalEl("button",cls,label);b.type="button";b.addEventListener("click",fn);return b;}
function goalLabel(map,key){return Object.hasOwn(map,key)?map[key]:String(key);}
function goalPath(id){return "/goals/"+encodeURIComponent(id);}
function goalOption(value,text){const o=goalEl("option",null,text);o.value=value;return o;}
function goalBar(pct){const bar=goalEl("div","goal-bar");const fill=goalEl("div",null);fill.style.width=goalPct(pct)+"%";bar.append(fill);return bar;}
function goalItem(v){const box=goalEl("div","goal-item");const head=goalEl("div","goal-meta");
head.append(goalEl("span","label",String(v.title??"")),goalEl("span","pill",goalLabel(goalStates,v.status)));if(v.deadline)head.append(goalEl("span","muted","Scadenza: "+goalDate(v.deadline)));box.append(head);
const unit=v.unit?" "+v.unit:"";box.append(goalEl("div","help",(v.metric?v.metric+": ":"")+Number(v.current).toLocaleString("it-IT")+" / "+Number(v.target).toLocaleString("it-IT")+unit+" · "+goalPct(v.progress_percent).toLocaleString("it-IT",{maximumFractionDigits:1})+"%"),goalBar(v.progress_percent));
const crit=Array.isArray(v.criteria)?v.criteria:[];if(crit.length){const ul=goalEl("ul","goal-crit");for(const c of crit)ul.append(goalEl("li",null,String(c)));box.append(ul);}
const meta=goalEl("div","goal-meta");const sub=Array.isArray(v.child_ids)&&v.child_ids.length>0;
for(const s of Object.keys(goalStates)){if(s!==v.status)meta.append(goalBtn(goalStates[s],null,()=>goalPatch(v.id,{status:s},"Obiettivo aggiornato.")));}
if(!sub){const val=goalEl("input","goal-num");val.setAttribute("aria-label","Nuovo valore attuale");val.inputMode="decimal";val.maxLength=20;val.placeholder="valore";
meta.append(val,goalBtn("Aggiorna valore","primary",()=>{try{goalPatch(v.id,{current:goalNum(val.value,"Valore",false)},"Valore aggiornato.");}catch(e){goalSay(e.message,"warn");}}));}
meta.append(goalBtn("Elimina","bad",()=>goalAskDelete(meta,v)));box.append(meta);
const det=goalEl("details","goal-acts");det.append(goalEl("summary",null,"Attività"));const acts=goalEl("div");det.append(acts);let loaded=false;
const open=()=>{if(loaded)return;loaded=true;goalLoadActs(v.id,acts);};
det.addEventListener("toggle",()=>{if(det.open){goalOpen.add(v.id);open();}else goalOpen.delete(v.id);});if(goalOpen.has(v.id)){det.open=true;open();}
box.append(det);
const reg=goalEl("details","goal-acts");reg.append(goalEl("summary",null,"Registro agenti"));const msgs=goalEl("div");reg.append(msgs);let regLoaded=false;
const openReg=()=>{if(regLoaded)return;regLoaded=true;goalLoadMsgs(v.id,msgs);};
reg.addEventListener("toggle",()=>{if(reg.open){goalRegOpen.add(v.id);openReg();}else goalRegOpen.delete(v.id);});if(goalRegOpen.has(v.id)){reg.open=true;openReg();}
box.append(reg);return box;}
function goalTime(v){const d=new Date(v);return Number.isNaN(d.getTime())?"":d.toLocaleString("it-IT");}
function goalMsg(m){const row=goalEl("div","goal-msg");const head=goalEl("div","goal-meta");
head.append(goalEl("span","muted",goalTime(m.created_at)),goalEl("span","label",String(m.sender??"?")+" → "+String(m.recipient??"?")),goalEl("span","pill",goalLabel(goalMsgKinds,m.kind)));
if(m.certainty)head.append(goalEl("span","pill","Certezza: "+m.certainty));row.append(head,goalEl("div","help",String(m.summary??"")));return row;}
async function goalLoadMsgs(goalId,box){try{const data=await goalCall("GET","/agent-messages?project="+encodeURIComponent(goalId)+"&limit=50");const list=Array.isArray(data&&data.items)?data.items:[];box.replaceChildren();
if(!list.length)box.append(goalEl("div","empty","Nessun messaggio tra agenti."));for(const m of list)box.append(goalMsg(m));}catch(e){box.replaceChildren(goalEl("div","bad",e&&e.message?e.message:"Registro non caricato."));}}
function goalDelegate(a){if(!confirm("Delegare questa attività a un esecutore? Può avere un costo."))return;goalRegOpen.add(a.goal_id);goalOpen.add(a.goal_id);let r=null;
return goalRun(async()=>{r=await goalCall("POST",goalPath(a.goal_id)+"/activities/"+encodeURIComponent(a.id)+"/delegate");},()=>r&&r.status==="Refused"?"Nessun esecutore ha accettato ("+String(r.reason)+"): l'attività resta com'è.":r&&r.status==="Failed"?"L'esecutore non ha concluso ("+String(r.reason)+"): l'attività resta com'è.":"Attività delegata"+(r?" ("+String(r.status)+")":"")+".");}
function goalAskDelete(meta,v){if(meta.querySelector(".goal-ask"))return;const ask=goalEl("span","goal-ask warn","Eliminare l'obiettivo, i suoi sotto-obiettivi e le sue attività?");
const no=goalBtn("No",null,()=>ask.remove());ask.append(" ",goalBtn("Sì, elimina","bad",()=>goalRun(()=>goalCall("DELETE",goalPath(v.id)),"Obiettivo eliminato."))," ",no);meta.append(ask);}
function goalAct(a,list){const row=goalEl("div","goal-act");const head=goalEl("div","goal-meta");
head.append(goalEl("span","label",String(a.title??"")),goalEl("span","pill",goalLabel(goalActStates,a.status)));if(a.deadline)head.append(goalEl("span","muted","Scadenza: "+goalDate(a.deadline)));row.append(head);
if(a.next_action)row.append(goalEl("div","help","Prossima azione: "+a.next_action));
if(Array.isArray(a.depends_on)&&a.depends_on.length){const names=a.depends_on.map(id=>{const d=list.find(x=>x.id===id);return d?String(d.title):"?";});row.append(goalEl("div","help","Dipende da: "+names.join(", ")));}
const meta=goalEl("div","goal-meta");if(a.status==="todo"||a.status==="blocked")meta.append(goalBtn("Delega","primary",()=>goalDelegate(a)));
for(const s of Object.keys(goalActStates)){if(s!==a.status)meta.append(goalBtn(goalActStates[s],null,()=>goalRun(()=>goalCall("PATCH","/goals/activities/"+encodeURIComponent(a.id),{status:s}),"Attività aggiornata.")));}
row.append(meta);return row;}
async function goalLoadActs(goalId,box){try{const list=await goalCall("GET",goalPath(goalId)+"/activities");box.replaceChildren();
if(!list.length)box.append(goalEl("div","empty","Nessuna attività."));for(const a of list)box.append(goalAct(a,list));}catch(e){box.replaceChildren(goalEl("div","bad",e&&e.message?e.message:"Attività non caricate."));}}
async function goalBranch(views,parent,depth){for(const v of views){goalFlat.push({id:v.id,title:String(v.title??""),depth});const box=goalItem(v);parent.append(box);
if(Array.isArray(v.child_ids)&&v.child_ids.length&&depth<4){const kids=await goalCall("GET","/goals?parent_id="+encodeURIComponent(v.id));const sub=goalEl("div","goal-sub");box.append(sub);await goalBranch(kids,sub,depth+1);}}}
function goalFillSelects(){for(const [id,first] of [["goalParent","Nessuno (obiettivo principale)"],["goalActGoal",null]]){const sel=$(id);const old=sel.value;sel.replaceChildren();
if(first!==null)sel.append(goalOption("",first));for(const g of goalFlat)sel.append(goalOption(g.id,"· ".repeat(g.depth)+g.title));if([...sel.options].some(o=>o.value===old))sel.value=old;}
goalFillDeps();}
async function goalFillDeps(){const dep=$("goalActDep");dep.replaceChildren(goalOption("","Nessuna dipendenza"));const id=$("goalActGoal").value;if(!id)return;
try{const list=await goalCall("GET",goalPath(id)+"/activities");for(const a of list)dep.append(goalOption(a.id,String(a.title)));}catch{}}
function goalRenderNext(items){const box=$("goalNext");box.replaceChildren();if(!items.length){box.append(goalEl("div","empty","Niente da fare adesso: nessuna attività sbloccata."));return;}
for(const a of items){const g=goalFlat.find(x=>x.id===a.goal_id);const row=goalEl("div","goal-item");const head=goalEl("div","goal-meta");
head.append(goalEl("span","label",String(a.title??"")),goalEl("span","pill",goalLabel(goalActStates,a.status)));if(g)head.append(goalEl("span","muted","Obiettivo: "+g.title));if(a.deadline)head.append(goalEl("span","warn","Scadenza: "+goalDate(a.deadline)));row.append(head);
if(a.next_action)row.append(goalEl("div","help","Prossima azione: "+a.next_action));
const meta=goalEl("div","goal-meta");if(a.status!=="doing")meta.append(goalBtn("Inizia","primary",()=>goalRun(()=>goalCall("PATCH","/goals/activities/"+encodeURIComponent(a.id),{status:"doing"}),"Attività avviata.")));
meta.append(goalBtn("Fatta",null,()=>goalRun(()=>goalCall("PATCH","/goals/activities/"+encodeURIComponent(a.id),{status:"done"}),"Attività completata.")));row.append(meta);box.append(row);}}
async function goalLoad(){try{const top=await goalCall("GET","/goals");goalFlat=[];const holder=goalEl("div");await goalBranch(top,holder,0);
const list=$("goalList");list.replaceChildren(...Array.from(holder.childNodes));if(!top.length)list.append(goalEl("div","empty","Nessun obiettivo."));
goalFillSelects();goalRenderNext(await goalCall("GET","/goals/next-actions"));}catch(e){goalSay(e&&e.message?e.message:"Obiettivi non caricati.","bad");}}
async function goalRun(work,done){if(goalBusy)return;goalBusy=true;goalSay("…","");try{await work();goalSay((typeof done==="function"?done():done)||"","ok");await goalLoad();}catch(e){goalSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}finally{goalBusy=false;}}
function goalPatch(id,body,done){return goalRun(()=>goalCall("PATCH",goalPath(id),body),done);}
function goalAdd(){let body;try{const title=$("goalTitle").value.trim();if(!title)throw new Error("Scrivi un titolo.");
body={title,metric:$("goalMetric").value.trim(),unit:$("goalUnit").value.trim(),target:goalNum($("goalTarget").value,"Valore da raggiungere",false),
current:goalNum($("goalCurrent").value,"Valore di partenza",true)??0,criteria:$("goalCriteria").value.split("\n").map(x=>x.trim()).filter(Boolean)};
const parent=$("goalParent").value;if(parent)body.parent_id=parent;const deadline=goalIso($("goalDeadline").value);if(deadline)body.deadline=deadline;}
catch(e){goalSay(e.message,"warn");return;}
return goalRun(async()=>{await goalCall("POST","/goals",body);$("goalTitle").value="";$("goalTarget").value="";$("goalCurrent").value="";$("goalCriteria").value="";},"Obiettivo aggiunto.");}
function goalActAdd(){let body;const goal=$("goalActGoal").value;try{if(!goal)throw new Error("Scegli un obiettivo.");const title=$("goalActTitle").value.trim();if(!title)throw new Error("Scrivi un titolo.");
body={title};const next=$("goalActNext").value.trim();if(next)body.next_action=next;const dep=$("goalActDep").value;if(dep)body.depends_on=[dep];const deadline=goalIso($("goalActDeadline").value);if(deadline)body.deadline=deadline;}
catch(e){goalSay(e.message,"warn");return;}
goalOpen.add(goal);return goalRun(async()=>{await goalCall("POST",goalPath(goal)+"/activities",body);$("goalActTitle").value="";$("goalActNext").value="";},"Attività aggiunta.");}
$("goalAdd").addEventListener("click",goalAdd);
$("goalActAdd").addEventListener("click",goalActAdd);
$("goalActGoal").addEventListener("change",goalFillDeps);
""";
}
