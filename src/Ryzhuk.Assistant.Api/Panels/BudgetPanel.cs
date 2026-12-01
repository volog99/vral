namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Budget" (TASK-042a): the owner's capital, balance, reserve and invoiced-not-collected total, the Mac Studio savings target with
/// its distance, the last entries with a form to add one, the spend limits (owner-set only) and a spend check. Kept apart from
/// <see cref="DashboardEndpoints"/> like <see cref="MemoryPanel"/>. Every text from the server or the owner is rendered with
/// <c>createElement</c> and <c>textContent</c> ONLY, never as markup (descriptions are free text), there is no inline handler and no
/// browser dialog: deleting asks for an inline confirmation. All CSS is scoped under <c>#budget</c>. The panel talks to
/// <c>/budget</c> with the owner origin headers.
/// </summary>
internal static class BudgetPanel
{
    public const string Css = """
#budget{overflow-wrap:anywhere}
#budget .bud-tiles{margin:10px 0}
#budget .bud-target{margin:8px 0}
#budget .bud-bar{height:8px;border-radius:999px;background:#26334b;overflow:hidden;margin-top:6px}
#budget .bud-bar>div{height:100%;background:var(--ok)}
#budget .bud-list{display:grid;gap:8px;min-width:0}
#budget .bud-item{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#budget .bud-meta{display:flex;flex-wrap:wrap;gap:6px;align-items:center;margin-top:6px}
#budget .bud-form{display:grid;gap:8px;margin-top:10px}
#budget .bud-form label{display:grid;gap:3px}
#budget .bud-form input,#budget .bud-form select,#budget .bud-form textarea{width:100%;min-width:0}
#budget .bud-form textarea{min-height:44px;resize:vertical;font:inherit;color:var(--text);background:#1b2940;border:1px solid #3a4a67;border-radius:8px;padding:9px 11px}
#budget details{margin-top:12px}
#budget .bud-decision{margin-top:8px;font-weight:650}
#budget .bud-table-wrap{overflow-x:auto;min-width:0}
#budget .bud-table{width:100%;border-collapse:collapse;font-size:.92em}
#budget .bud-table th,#budget .bud-table td{padding:5px 8px;border-bottom:1px solid var(--line);text-align:right}
#budget .bud-table th:first-child,#budget .bud-table td:first-child{text-align:left}
#budget .bud-table td.empty{text-align:center}
#budget .bud-coord .bud-check{display:flex;gap:8px;align-items:center}
#budget .bud-coord .bud-check input{width:auto}
#budget .bud-coord .bud-controls{display:flex;flex-wrap:wrap;gap:8px;align-items:center}
#budget .bud-coord .bud-controls select{width:auto}
""";

    public const string SectionHtml = """
<section class="card" id="budget">
  <h2>Budget</h2>
  <p class="help">Il tuo capitale, le spese e gli incassi. Il saldo conta solo ciò che è stato incassato: una fattura emessa resta separata finché non registri l'incasso. Le spese ricorrenti contano una volta per ogni mese (o anno) dalla data di inizio. L'assistente registra e valuta soltanto: non paga nulla e i limiti li cambi solo tu, da qui.</p>
  <p id="budStatus" class="help" role="status"></p>
  <div id="budTiles" class="grid bud-tiles"><div class="empty">Premi “Collega e aggiorna”.</div></div>
  <div id="budTarget" class="bud-target"></div>
  <h3>Ultime voci</h3>
  <div id="budList" class="bud-list" aria-live="polite"><div class="empty">Nessuna voce.</div></div>
  <details open>
    <summary>Aggiungi una voce</summary>
    <div class="bud-form">
      <label>Tipo
        <select id="budKind" aria-label="Tipo di voce">
          <option value="expense">Spesa</option>
          <option value="revenue_collected">Incasso</option>
          <option value="revenue_invoiced">Fattura emessa (non ancora incassata)</option>
          <option value="reserve">Accantonamento</option>
        </select>
      </label>
      <label>Importo in euro
        <input id="budAmount" inputmode="decimal" maxlength="14" placeholder="es. 12,50" aria-label="Importo in euro">
      </label>
      <label>Data (vuota = oggi)
        <input id="budDate" type="date" aria-label="Data">
      </label>
      <label>Ricorrenza (solo spese)
        <select id="budRecurrence" aria-label="Ricorrenza">
          <option value="none">Una tantum</option>
          <option value="monthly">Mensile</option>
          <option value="yearly">Annuale</option>
        </select>
      </label>
      <input id="budDescription" maxlength="200" placeholder="Descrizione" aria-label="Descrizione">
      <input id="budProject" maxlength="60" placeholder="Progetto (facoltativo)" aria-label="Progetto">
      <input id="budCategory" maxlength="60" placeholder="Categoria (facoltativa)" aria-label="Categoria">
      <div><button class="primary" id="budAdd" type="button">Aggiungi</button></div>
    </div>
  </details>
  <details>
    <summary>Limiti di spesa, capitale e obiettivo</summary>
    <p class="help">Li decidi solo tu. Vuoto = nessun limite. Con “Entro i limiti” l'assistente può spendere da solo finché rientra in tutti i limiti, e oltre chiede la tua approvazione; con limiti a 0 chiede sempre. Si salva tutto insieme.</p>
    <div class="bud-form">
      <label>Capitale iniziale in euro
        <input id="budCapital" inputmode="decimal" maxlength="14" aria-label="Capitale iniziale">
      </label>
      <label>Cosa può fare l'assistente con le spese
        <select id="budMode" aria-label="Modalità delle spese">
          <option value="ask_always">Chiedi sempre l'approvazione</option>
          <option value="within_limit">Entro i limiti (oltre il limite chiede)</option>
          <option value="no_confirm">Senza conferma</option>
          <option value="forbidden">Vietato</option>
        </select>
      </label>
      <label>Limite per operazione (€)
        <input id="budPerOp" inputmode="decimal" maxlength="14" placeholder="vuoto = illimitato" aria-label="Limite per operazione">
      </label>
      <label>Limite al giorno (€)
        <input id="budPerDay" inputmode="decimal" maxlength="14" placeholder="vuoto = illimitato" aria-label="Limite al giorno">
      </label>
      <label>Limite al mese (€)
        <input id="budPerMonth" inputmode="decimal" maxlength="14" placeholder="vuoto = illimitato" aria-label="Limite al mese">
      </label>
      <label>Limite mensile per progetto (una riga per progetto: nome = importo)
        <textarea id="budProjects" rows="3" maxlength="4000" placeholder="es. sito = 20" aria-label="Limiti per progetto"></textarea>
      </label>
      <label>Nome dell'obiettivo di risparmio
        <input id="budTargetName" maxlength="60" aria-label="Nome dell'obiettivo">
      </label>
      <label>Importo dell'obiettivo (€, 0 = da impostare)
        <input id="budTargetAmount" inputmode="decimal" maxlength="14" aria-label="Importo dell'obiettivo">
      </label>
      <div><button class="primary" id="budSave" type="button">Salva impostazioni</button></div>
    </div>
  </details>
  <details>
    <summary>Tetti di utilizzo e avvisi</summary>
    <p class="help">Quanto può costare o consumare (in token) una singola missione, e quanti token al giorno. Vuoto = nessun tetto: in quel caso, dentro una missione, ogni spesa chiede la tua approvazione. Quando si arriva all'80% di un tetto compare un solo avviso per missione e per giorno; se un tetto viene superato la missione si ferma e ti chiede cosa fare.</p>
    <div class="bud-form">
      <input id="budCapMissionEur" inputmode="decimal" maxlength="14" placeholder="Euro per missione (vuoto = nessun tetto)" aria-label="Tetto di spesa per missione in euro">
      <input id="budCapMissionTok" inputmode="numeric" maxlength="12" placeholder="Token per missione (vuoto = nessun tetto)" aria-label="Tetto di token per missione">
      <input id="budCapDayTok" inputmode="numeric" maxlength="12" placeholder="Token al giorno (vuoto = nessun tetto)" aria-label="Tetto di token al giorno">
      <div><button id="budCapSave" type="button">Salva tetti</button></div>
      <div id="budAlerts" class="bud-list" aria-live="polite"><div class="empty">Nessun avviso.</div></div>
    </div>
    <h3>Costo per modello (mese corrente)</h3>
    <div class="bud-table-wrap">
      <table class="bud-table">
        <thead><tr><th>Modello</th><th>Chiamate</th><th>Token in</th><th>Token out</th><th>Costo €</th></tr></thead>
        <tbody id="budByModel"><tr><td colspan="5" class="empty">Nessun utilizzo</td></tr></tbody>
      </table>
    </div>
  </details>
  <details class="bud-coord" id="budCoord" open>
    <summary>Impostazioni coordinatore</summary>
    <p class="help">Limiti e preferenze del coordinatore, decisi solo da te. Vuoto = nessun limite: il coordinatore misura soltanto e non si ferma. La quota di esplorazione è la parte del budget riservata a prove nuove. Si salvano tutti e cinque insieme.</p>
    <p id="coordStatus" class="help" role="status"></p>
    <div class="bud-form">
      <label>Limite per esecuzione (€)
        <input id="coord_run_eur" inputmode="decimal" maxlength="14" placeholder="nessun limite — solo misura" aria-label="Limite per esecuzione in euro">
      </label>
      <label>Limite per attività (€)
        <input id="coord_node_eur" inputmode="decimal" maxlength="14" placeholder="nessun limite — solo misura" aria-label="Limite per attività in euro">
      </label>
      <label>Limite al giorno (€)
        <input id="coord_day_eur" inputmode="decimal" maxlength="14" placeholder="nessun limite — solo misura" aria-label="Limite al giorno del coordinatore in euro">
      </label>
      <p id="coordHint" class="help"></p>
      <label>Quota di esplorazione (%)
        <input id="coord_explore_pct" type="number" min="0" max="100" step="1" value="10" aria-label="Quota di esplorazione in percentuale">
      </label>
      <label class="bud-check">
        <input id="coord_merge_requires_owner" type="checkbox">
        <span id="coordMergeLabel">Il merge in main richiede la mia carta</span>
      </label>
      <div><button class="primary" id="coordSave" type="button">Salva</button></div>
    </div>
    <h3>Costi misurati</h3>
    <div class="bud-controls">
      <select id="coordGroup" aria-label="Raggruppa i costi per">
        <option value="run">Per esecuzione</option>
        <option value="executor">Per esecutore</option>
        <option value="category">Per categoria</option>
        <option value="node">Per attività</option>
      </select>
      <select id="coordDays" aria-label="Periodo dei costi">
        <option value="7">Ultimi 7 giorni</option>
        <option value="30">Ultimi 30 giorni</option>
      </select>
    </div>
    <p id="coordCostsStatus" class="help" role="status"></p>
    <div class="bud-table-wrap">
      <table class="bud-table bud-coord-table">
        <thead><tr><th>Voce</th><th>Spesa €</th><th>p50 €</th><th>p90 €</th><th>Errore di stima €</th><th>Spreco €</th></tr></thead>
        <tbody id="coordCostsBody"><tr><td colspan="6" class="empty">non disponibile</td></tr></tbody>
      </table>
    </div>
  </details>
  <details>
    <summary>Verifica una spesa</summary>
    <p class="help">Chiede all'assistente cosa farebbe con una spesa, senza pagare nulla. La verifica viene registrata nel registro di audit.</p>
    <div class="bud-form">
      <input id="budCheckAmount" inputmode="decimal" maxlength="14" placeholder="Importo in euro" aria-label="Importo da verificare">
      <input id="budCheckProject" maxlength="60" placeholder="Progetto (facoltativo)" aria-label="Progetto da verificare">
      <div><button id="budCheck" type="button">Verifica</button></div>
      <div id="budDecision" class="bud-decision" role="status"></div>
    </div>
  </details>
</section>
""";

    public const string Script = """
// Budget (TASK-042a). Texts are always textContent, never markup; deleting asks for an inline confirmation.
const budHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const budKinds={expense:"Spesa",revenue_collected:"Incasso",revenue_invoiced:"Fattura emessa, non incassata",reserve:"Accantonamento"};
const budRecurrences={none:"Una tantum",monthly:"Mensile",yearly:"Annuale"};
const budDecisions={allowed:["Consentita","ok"],requires_approval:["Serve la tua approvazione","warn"],denied:["Vietata","bad"]};
const budMoney=new Intl.NumberFormat("it-IT",{style:"currency",currency:"EUR"});
let budBusy=false;
function budEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function budSay(text,kind){const s=$("budStatus");s.textContent=text;s.className="help "+(kind||"");}
function budCall(method,path,body){const headers={...budHeaders};const opts={method,headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api(path,opts);}
function budEuro(v){const n=Number(v);return Number.isFinite(n)?budMoney.format(n):"?";}
function budParse(text,label,optional){const t=String(text??"").trim();if(!t){if(optional)return null;throw new Error(label+": inserisci un importo.");}
if(!/^\d{1,10}([.,]\d{1,2})?$/.test(t))throw new Error(label+": importo non valido (esempio 12,50).");return Number(t.replace(",","."));}
function budInput(value){return value===undefined||value===null?"":String(value).replace(".",",");}
function budTile(label,value,cls){const t=budEl("div","tile");t.append(budEl("div","label",label),budEl("div","value "+(cls||""),budEuro(value)));return t;}
function budRender(s){const tiles=$("budTiles");tiles.replaceChildren();
tiles.append(budTile("Capitale iniziale",s.capital),budTile("Saldo",s.balance,Number(s.balance)<0?"bad":""),budTile("Incassato",s.collected),
budTile("Fatturato da incassare",s.invoiced_open),budTile("Spese una tantum",s.expenses_one_off),budTile("Spese ricorrenti finora",s.expenses_recurring_to_date),
budTile("Ricorrenti al mese",s.recurring_monthly),budTile("Accantonato",s.reserved),budTile("Disponibile",s.available,Number(s.available)<0?"bad":"ok"));
const box=$("budTarget");box.replaceChildren();const t=s.target||{};
if(!t.is_set){box.append(budEl("div","warn",String(t.name||"Obiettivo")+": da impostare (apri “Limiti di spesa, capitale e obiettivo”)."));}
else{const pct=Number(t.progress_pct);const safePct=Number.isFinite(pct)?Math.min(100,Math.max(0,pct)):0;
box.append(budEl("div","label",String(t.name)+": obiettivo "+budEuro(t.amount_eur)),budEl("div","help","Mancano "+budEuro(t.distance_eur)+" · "+safePct.toLocaleString("it-IT")+"% raggiunto"));
const bar=budEl("div","bud-bar");const fill=budEl("div",null);fill.style.width=safePct+"%";bar.append(fill);box.append(bar);}
const list=$("budList");list.replaceChildren();const entries=Array.isArray(s.entries)?s.entries:[];
if(!entries.length)list.append(budEl("div","empty","Nessuna voce."));for(const e of entries)list.append(budItem(e));
budFillSettings(s.settings||{});}
function budItem(e){const box=budEl("div","bud-item");box.append(budEl("div",null,String(e.description??"")));
const meta=budEl("div","bud-meta");meta.append(budEl("span","pill",Object.hasOwn(budKinds,e.kind)?budKinds[e.kind]:String(e.kind)),budEl("span","value",budEuro(e.amount_eur)),budEl("span","muted",String(e.date??"")));
if(e.recurrence&&e.recurrence!=="none")meta.append(budEl("span","pill",Object.hasOwn(budRecurrences,e.recurrence)?budRecurrences[e.recurrence]:String(e.recurrence)));
if(e.project)meta.append(budEl("span","pill","Progetto: "+e.project));if(e.category)meta.append(budEl("span","pill","Categoria: "+e.category));
const del=budEl("button","bad","Elimina");del.type="button";del.addEventListener("click",()=>budAskDelete(meta,e.id));meta.append(del);box.append(meta);return box;}
function budAskDelete(meta,id){if(meta.querySelector(".bud-ask"))return;const ask=budEl("span","bud-ask warn","Eliminare la voce?");
const yes=budEl("button","bad","Sì, elimina");yes.type="button";yes.addEventListener("click",()=>budRun(()=>budCall("DELETE","/budget/entries/"+encodeURIComponent(id)),"Voce eliminata."));
const no=budEl("button",null,"No");no.type="button";no.addEventListener("click",()=>ask.remove());ask.append(" ",yes," ",no);meta.append(ask);}
function budFillSettings(st){const lim=st.limits||{};const target=st.target||{};
$("budCapital").value=budInput(st.capital);$("budMode").value=Object.hasOwn(st,"mode")?st.mode:"ask_always";
$("budPerOp").value=budInput(lim.per_operation);$("budPerDay").value=budInput(lim.per_day);$("budPerMonth").value=budInput(lim.per_month);
const projects=lim.per_project&&typeof lim.per_project==="object"?lim.per_project:{};
$("budProjects").value=Object.keys(projects).map(k=>k+" = "+budInput(projects[k])).join("\n");
$("budTargetName").value=String(target.name??"");$("budTargetAmount").value=budInput(target.amount_eur);}
async function budLoad(){try{budRender(await budCall("GET","/budget"));await budUsageLoad();}catch(e){budSay(e&&e.message?e.message:"Budget non caricato.","bad");}
await budCoordLoad();}
async function budRun(work,done){if(budBusy)return;budBusy=true;budSay("…","");try{await work();budSay(done||"","ok");await budLoad();}catch(e){budSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}finally{budBusy=false;}}
function budAdd(){let body;try{const description=$("budDescription").value.trim();if(!description)throw new Error("Scrivi una descrizione.");
body={kind:$("budKind").value,amount_eur:budParse($("budAmount").value,"Importo",false),description,recurrence:$("budRecurrence").value};
const date=$("budDate").value;if(date)body.date=date;const project=$("budProject").value.trim();if(project)body.project=project;const category=$("budCategory").value.trim();if(category)body.category=category;}
catch(e){budSay(e.message,"warn");return;}
return budRun(async()=>{await budCall("POST","/budget/entries",body);$("budAmount").value="";$("budDescription").value="";},"Voce aggiunta.");}
function budSave(){let body;try{const per_project={};
for(const raw of $("budProjects").value.split("\n")){const line=raw.trim();if(!line)continue;const m=/^(.+?)\s*[=:]\s*(.+)$/.exec(line);if(!m)throw new Error("Limite per progetto non valido: «"+line+"». Usa: nome = importo.");per_project[m[1].trim()]=budParse(m[2],"Progetto "+m[1].trim(),false);}
body={capital:budParse($("budCapital").value,"Capitale",false),mode:$("budMode").value,
limits:{per_operation:budParse($("budPerOp").value,"Limite per operazione",true),per_day:budParse($("budPerDay").value,"Limite al giorno",true),per_month:budParse($("budPerMonth").value,"Limite al mese",true),per_project},
target:{name:$("budTargetName").value.trim(),amount_eur:budParse($("budTargetAmount").value,"Obiettivo",false)}};}
catch(e){budSay(e.message,"warn");return;}
return budRun(()=>budCall("PUT","/budget/settings",body),"Impostazioni salvate.");}
async function budCheck(){const out=$("budDecision");out.textContent="";out.className="bud-decision";
try{const body={amount_eur:budParse($("budCheckAmount").value,"Importo",false)};const project=$("budCheckProject").value.trim();if(project)body.project=project;
const r=await budCall("POST","/budget/spend-check",body);const d=budDecisions[r&&r.decision]||["Esito sconosciuto","warn"];
out.textContent=d[0]+": "+String(r&&r.reason?r.reason:"");out.className="bud-decision "+d[1];}
catch(e){out.textContent=e&&e.message?e.message:"Verifica non riuscita.";out.className="bud-decision bad";}}
function budTok(text,label){const t=String(text??"").trim();if(!t)return null;if(!/^\d{1,12}$/.test(t))throw new Error(label+": inserisci un numero intero.");return Number(t);}
function budCount(v){const n=Number(v);return Number.isFinite(n)?n.toLocaleString("it-IT"):"?";}
function budModelsRender(r){const body=$("budByModel");body.replaceChildren();const rows=Array.isArray(r&&r.by_model)?r.by_model:[];
if(!rows.length){const tr=budEl("tr");const td=budEl("td","empty","Nessun utilizzo");td.colSpan=5;tr.append(td);body.append(tr);return;}
for(const m of rows){const tr=budEl("tr");tr.append(budEl("td",null,String(m.source??"")),budEl("td",null,budCount(m.calls)),budEl("td",null,budCount(m.tokens_in)),budEl("td",null,budCount(m.tokens_out)),budEl("td",null,budEuro(m.cost_eur)));body.append(tr);}}
async function budUsageLoad(){try{const r=await budCall("GET","/budget/usage");const c=r.caps||{};budModelsRender(r);
$("budCapMissionEur").value=budInput(c.mission_eur);$("budCapMissionTok").value=budInput(c.mission_tokens);$("budCapDayTok").value=budInput(c.day_tokens);
const box=$("budAlerts");box.replaceChildren();const items=Array.isArray(r.alerts)?r.alerts:[];if(!items.length)box.append(budEl("div","empty","Nessun avviso."));
const names={mission_eur:"euro della missione",mission_tokens:"token della missione",day_tokens:"token del giorno",day_eur:"euro del giorno"};
for(const a of items)box.append(budEl("div","warn","Avviso 80%: "+(names[a.metric]||String(a.metric))+" ("+String(a.subject)+"): "+a.used+" su "+a.cap));}catch(e){budSay(e&&e.message?e.message:"Tetti non caricati.","bad");}}
function budCapSave(){let body;try{body={mission_eur:budParse($("budCapMissionEur").value,"Tetto per missione",true),mission_tokens:budTok($("budCapMissionTok").value,"Token per missione"),day_tokens:budTok($("budCapDayTok").value,"Token al giorno")};}
catch(e){budSay(e.message,"warn");return;}
return budRun(()=>budCall("PUT","/budget/usage-caps",body),"Tetti salvati.");}
$("budCapSave").addEventListener("click",budCapSave);
$("budAdd").addEventListener("click",budAdd);
$("budSave").addEventListener("click",budSave);
$("budCheck").addEventListener("click",budCheck);
// Coordinator settings and measured costs (COORD13): GET/PUT /orchestrator/settings (all five fields), GET /orchestrator/costs.
const budCoordNone="nessun limite — solo misura";
const budCoordMerge="Il merge in main richiede la mia carta";
const budCoordUnreadable="Impostazioni illeggibili: nessuna assegnazione finché non le salvi di nuovo.";
const budCoordGroups=["run","executor","category","node"];
let budCoordBusy=false,budCoordSeq=0,budCoordSetSeq=0,budCoordLoaded=false;
const budCoordNotLoaded="Impostazioni non caricate: premi Collega e aggiorna";
function budCoordSay(text,kind){const s=$("coordStatus");s.textContent=text;s.className="help "+(kind||"");}
function budCoordFill(r){const unreadable=!r||r.readable===false;
for(const f of ["coord_run_eur","coord_node_eur","coord_day_eur"]){const e=$(f);e.placeholder=budCoordNone;e.value=unreadable?"":budInput(r[f]);}
$("coord_explore_pct").value=unreadable||r.coord_explore_pct===null||r.coord_explore_pct===undefined?"10":String(r.coord_explore_pct);
$("coord_merge_requires_owner").checked=!unreadable&&r.coord_merge_requires_owner===true;$("coordMergeLabel").textContent=budCoordMerge;
$("coordHint").textContent=["coord_run_eur","coord_node_eur","coord_day_eur"].some(f=>$(f).value==="")?budCoordNone:"";
if(unreadable)budCoordSay(budCoordUnreadable,"warn");return !unreadable;}
function budCoordBody(){const pct=$("coord_explore_pct").value.trim();if(!/^\d{1,3}$/.test(pct)||Number(pct)>100)throw new Error("Quota di esplorazione: inserisci un intero da 0 a 100.");
return {coord_run_eur:budParse($("coord_run_eur").value,"Limite per esecuzione",true),coord_node_eur:budParse($("coord_node_eur").value,"Limite per attività",true),coord_day_eur:budParse($("coord_day_eur").value,"Limite al giorno",true),coord_explore_pct:Number(pct),coord_merge_requires_owner:$("coord_merge_requires_owner").checked};}
function budCoordCostsRender(res){const body=$("coordCostsBody");body.replaceChildren();const rows=Array.isArray(res&&res.rows)?res.rows:[];
if(!rows.length||res.status==="non disponibile"){const tr=budEl("tr");const td=budEl("td","empty","non disponibile");td.colSpan=6;tr.append(td);body.append(tr);return;}
for(const r of rows){const tr=budEl("tr");tr.append(budEl("td",null,String(r.key??"")),budEl("td",null,budEuro(r.eur)),budEl("td",null,budEuro(r.p50_eur)),budEl("td",null,budEuro(r.p90_eur)),budEl("td",null,budEuro(r.estimate_error_eur)),budEl("td",null,budEuro(r.waste_eur)));body.append(tr);}}
async function budCoordCosts(){const group=budCoordGroups.includes($("coordGroup").value)?$("coordGroup").value:"run";const days=$("coordDays").value==="30"?"30":"7";const mine=++budCoordSeq;const say=$("coordCostsStatus");say.textContent="";say.className="help";
try{const res=await budCall("GET","/orchestrator/costs?group="+group+"&days="+days);if(mine===budCoordSeq)budCoordCostsRender(res);}
catch(e){if(mine!==budCoordSeq)return;budCoordCostsRender(null);say.textContent=e&&e.message?e.message:"non disponibile";say.className="help bad";}}
// A settings GET superseded by a newer GET or by a completed PUT is dropped (it would overwrite the form with older values); only a GET or PUT answer that filled the form marks it loaded.
async function budCoordLoad(){const mine=++budCoordSetSeq;try{const r=await budCall("GET","/orchestrator/settings");if(mine===budCoordSetSeq){budCoordFill(r);budCoordLoaded=true;}}catch(e){if(mine===budCoordSetSeq){budCoordLoaded=false;budCoordSay(e&&e.message?e.message:"non disponibile","bad");}}await budCoordCosts();}
async function budCoordSave(){if(budCoordBusy)return;if(!budCoordLoaded){budCoordSay(budCoordNotLoaded,"warn");return;}let body;try{body=budCoordBody();}catch(e){budCoordSay(e.message,"warn");return;}
budCoordBusy=true;const root=document.querySelector("#budget .bud-coord");root.setAttribute("aria-busy","true");budCoordSay("…","");try{const ok=budCoordFill(await budCall("PUT","/orchestrator/settings",body));budCoordSetSeq++;budCoordLoaded=true;if(ok)budCoordSay("Impostazioni salvate.","ok");}
catch(e){budCoordSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}finally{budCoordBusy=false;root.removeAttribute("aria-busy");}}
$("coordSave").addEventListener("click",budCoordSave);
$("coordGroup").addEventListener("change",budCoordCosts);
$("coordDays").addEventListener("change",budCoordCosts);
""";
}
