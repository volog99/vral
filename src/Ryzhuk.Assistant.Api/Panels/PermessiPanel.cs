namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Permessi" (TASK-044a): the four autonomy levels, the one in force highlighted, and the recent changes of the mode. READ ONLY: the
/// panel has no control that changes the level, it only says where to change it. TASK-044b2 adds the "Limiti livello 4" block: the
/// owner's global caps (shown, or "non impostati: livello 4 negato") with a small form that PUTs the four numbers, and the limits
/// changes / limit hits of the missions, with the current limits of each mission shown read only (no control raises a mission limit
/// here, and nothing resumes a mission). Kept apart from <see cref="DashboardEndpoints"/> like
/// <see cref="GoalsPanel"/>. Every text from the server is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as
/// markup; there is no inline handler. All CSS is scoped under <c>#permessi</c>. The panel talks to <c>/autonomy</c> with the owner
/// origin headers.
/// </summary>
internal static class PermessiPanel
{
    public const string Css = """
#permessi{overflow-wrap:anywhere}
#permessi .perm-levels{display:grid;gap:8px;min-width:0}
#permessi .perm-level{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#permessi .perm-level.current{border-color:var(--ok);background:#1b3a2e}
#permessi .perm-meta{display:flex;flex-wrap:wrap;gap:6px;align-items:center}
#permessi .perm-history{display:grid;gap:6px;min-width:0}
#permessi .perm-entry{border-top:1px solid var(--line);padding:6px 0}
#permessi .perm-form{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:8px;align-items:end;min-width:0}
#permessi .perm-form label{display:grid;gap:4px;min-width:0}
#permessi .perm-form input{min-width:0;width:100%}
""";

    public const string SectionHtml = """
<section class="card" id="permessi">
  <h2>Permessi</h2>
  <p class="help">Il livello di autonomia dell'assistente, da 1 a 4. È solo una lettura: il livello segue la modalità in uso e non concede nulla in più dei permessi.</p>
  <p id="permStatus" class="help" role="status"></p>
  <div id="permCurrent" class="perm-meta" aria-live="polite"><span class="empty">Premi “Collega e aggiorna”.</span></div>
  <div id="permLevels" class="perm-levels"></div>
  <p class="help">Per cambiare livello usa la configurazione (modalità).</p>
  <h3>Limiti livello 4</h3>
  <p class="help">I tetti globali delle missioni di livello 4: budget, durata, passi e cicli di revisione. Senza questi valori il livello 4 è negato. Ogni missione resta entro questi tetti; alzare un limite non riprende la missione.</p>
  <div id="permLimits" aria-live="polite"><div class="empty">non impostati: livello 4 negato</div></div>
  <div class="perm-form" id="permLimitsForm">
    <label>Budget massimo (EUR)<input id="permCapBudget" type="text" inputmode="decimal" autocomplete="off" placeholder="100"></label>
    <label>Durata massima (ore)<input id="permCapHours" type="text" inputmode="numeric" autocomplete="off" placeholder="24"></label>
    <label>Passi massimi<input id="permCapSteps" type="text" inputmode="numeric" autocomplete="off" placeholder="200"></label>
    <label>Cicli di revisione massimi<input id="permCapCycles" type="text" inputmode="numeric" autocomplete="off" placeholder="3"></label>
    <button id="permCapsSave" type="button">Salva i tetti</button>
  </div>
  <h3>Limiti delle missioni</h3>
  <div id="permLimitEvents" class="perm-history" aria-live="polite"><div class="empty">Nessun cambio di limiti né limite raggiunto.</div></div>
  <h3>Ultimi cambi di modalità</h3>
  <div id="permHistory" class="perm-history" aria-live="polite"><div class="empty">Nessun cambio registrato.</div></div>
</section>
""";

    public const string Script = """
// Permessi (TASK-044a). Read only. Texts are always textContent, never markup.
const permHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const permOutcomes={applied:"applicato",pending_approval:"in attesa di approvazione",denied:"rifiutato"};
function permEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function permSay(text,kind){const s=$("permStatus");s.textContent=text;s.className="help "+(kind||"");}
function permWhen(v){const d=new Date(v);return Number.isNaN(d.getTime())?"":d.toLocaleString("it-IT");}
function permLevelName(n,levels){const l=levels.find(x=>x.number===n);return "Livello "+n+(l?" · "+l.label:"");}
function permRenderLevels(data){const box=$("permLevels");box.replaceChildren();
for(const l of data.levels){const cur=l.number===data.level.number;const row=permEl("div","perm-level"+(cur?" current":""));const head=permEl("div","perm-meta");
head.append(permEl("span","label","Livello "+l.number+" · "+l.label));if(cur)head.append(permEl("span","pill ok","livello attuale"));row.append(head,permEl("div","help",String(l.description)));
row.append(permEl("div","muted","Modalità: "+l.modes.join(", ")));box.append(row);}}
function permRenderCurrent(data){const box=$("permCurrent");box.replaceChildren(permEl("span","label",permLevelName(data.level.number,data.levels)),permEl("span","muted","modalità "+data.mode));
if(data.stopped)box.append(permEl("span","pill bad","arresto di emergenza"));}
function permRenderHistory(entries,levels){const box=$("permHistory");box.replaceChildren();if(!entries.length){box.append(permEl("div","empty","Nessun cambio registrato."));return;}
for(const e of entries){const row=permEl("div","perm-entry");row.append(permEl("div","label",e.from_mode+" → "+e.to_mode+" ("+permLevelName(e.from_level,levels)+" → "+permLevelName(e.to_level,levels)+")"),
permEl("div","muted",permWhen(e.at)+" · "+e.actor+" · "+(Object.hasOwn(permOutcomes,e.outcome)?permOutcomes[e.outcome]:e.outcome)));box.append(row);}}
async function permLoad(){try{const data=await api("/autonomy",{headers:{...permHeaders}});permRenderCurrent(data);permRenderLevels(data);
const hist=await api("/autonomy/history?limit=20",{headers:{...permHeaders}});permRenderHistory(hist.entries,data.levels);permSay("","");
await permLoadLimits(hist.limits);}
catch(e){permSay(e&&e.message?e.message:"Livelli non caricati.","bad");}}
// Limiti livello 4 (TASK-044b2). Owner only. Texts are always textContent, never markup; the caps are sent only on the explicit button.
const permLimitKinds={budget:"budget",deadline:"scadenza",steps:"passi",review_cycles:"cicli di revisione",level4_limits_unavailable:"limiti globali non impostati"};
function permCall(method,path,body){const headers={...permHeaders};const opts={method,headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api(path,opts);}
function permCapsText(c){return "budget "+c.max_budget_eur+" EUR · durata "+c.max_duration_hours+" h · passi "+c.max_steps+" · cicli di revisione "+c.max_review_cycles;}
function permRenderCaps(data){const box=$("permLimits");box.replaceChildren();
if(!data||!data.available||!data.caps){box.append(permEl("div","empty","non impostati: livello 4 negato"));return;}
box.append(permEl("div","label",permCapsText(data.caps)));
$("permCapBudget").value=String(data.caps.max_budget_eur);$("permCapHours").value=String(data.caps.max_duration_hours);$("permCapSteps").value=String(data.caps.max_steps);$("permCapCycles").value=String(data.caps.max_review_cycles);}
function permInt(text,label){const t=String(text??"").trim();if(!/^\d{1,7}$/.test(t))throw new Error(label+": inserisci un numero intero positivo.");return Number(t);}
function permMoney(text,label){const t=String(text??"").trim();if(!/^\d{1,9}([.,]\d{1,2})?$/.test(t))throw new Error(label+": numero non valido (esempio 100 o 12,5).");return Number(t.replace(",","."));}
function permMissionText(m){return "budget "+m.budget_cap_eur+" EUR (speso "+m.spent_eur+") · scadenza "+(m.deadline_utc?permWhen(m.deadline_utc):"tetto globale")+" · passi "+(m.max_steps??"tetto globale")+" · cicli "+(m.max_review_cycles??"tetto globale");}
function permRenderLimitEvents(events,missions){const box=$("permLimitEvents");box.replaceChildren();
if(!events||!events.length){box.append(permEl("div","empty","Nessun cambio di limiti né limite raggiunto."));return;}
for(const e of events){const row=permEl("div","perm-entry");const hit=e.kind==="limit_hit";
const what=hit?"Limite raggiunto: "+(Object.hasOwn(permLimitKinds,e.limit_kind)?permLimitKinds[e.limit_kind]:"sconosciuto"):(e.scope==="caps"?"Tetti globali modificati":"Limiti della missione modificati");
row.append(permEl("div","label",what),permEl("div","muted",permWhen(e.at)+(e.mission_id?" · "+e.mission_id:"")));
const m=e.mission_id?missions.find(x=>x.id===e.mission_id):null;if(m)row.append(permEl("div","muted","Ora: "+permMissionText(m)));box.append(row);}}
async function permLoadLimits(events){try{const caps=await permCall("GET","/autonomy/limits");permRenderCaps(caps);
let missions=[];try{const list=await api("/missions",{headers:{...permHeaders}});if(Array.isArray(list))missions=list;}catch{missions=[];}
permRenderLimitEvents(events,missions);}
catch(e){permSay(e&&e.message?e.message:"Limiti non caricati.","bad");}}
async function permSaveCaps(){try{const body={max_budget_eur:permMoney($("permCapBudget").value,"Budget"),max_duration_hours:permInt($("permCapHours").value,"Durata"),
max_steps:permInt($("permCapSteps").value,"Passi"),max_review_cycles:permInt($("permCapCycles").value,"Cicli di revisione")};
const saved=await permCall("PUT","/autonomy/limits",body);permRenderCaps(saved);permSay("Tetti salvati.","ok");await permLoad();}
catch(e){permSay(e&&e.message?e.message:"Tetti non salvati.","bad");}}
const permSaveButton=$("permCapsSave");if(permSaveButton)permSaveButton.addEventListener("click",permSaveCaps);
""";
}
