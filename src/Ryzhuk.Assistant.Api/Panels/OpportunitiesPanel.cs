namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Opportunità" (TASK-045e-b3p): the top five open opportunities with the numbers the owner entered, the score breakdown, the evidence
/// links, "Metti in lista" / "Candidata" / "Scarta" (inline reason and confirmation, no browser dialog) and the on-demand "Cerca
/// opportunità" with the scout status. Kept apart from <see cref="DashboardEndpoints"/> like <see cref="GoalsPanel"/>. Every text from the
/// server (titles, categories, evidence, error messages are free text) is rendered with <c>createElement</c> and <c>textContent</c> ONLY,
/// never as markup; there is no inline handler. An evidence link becomes an anchor only after URL parsing confirms http or https, with the
/// host as visible text. All CSS is scoped under <c>#opportunities</c>. The panel talks to <c>/opportunities</c> with the owner origin headers.
/// </summary>
internal static class OpportunitiesPanel
{
    public const string Css = """
#opportunities{overflow-wrap:anywhere}
#opportunities .opp-list{display:grid;gap:8px;min-width:0}
#opportunities .opp-item{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#opportunities .opp-meta{display:flex;flex-wrap:wrap;gap:6px 10px;align-items:center;margin-top:6px}
#opportunities .opp-score{font-weight:650;color:var(--ok)}
#opportunities .opp-num{font-size:12px;color:var(--muted);border:1px solid var(--line);border-radius:999px;padding:1px 8px}
#opportunities .opp-ev a{color:var(--accent)}
#opportunities .opp-ask{display:grid;gap:6px;margin-top:8px}
#opportunities .opp-ask input{width:100%;min-width:0}
#opportunities .opp-ask .opp-meta{margin-top:0}
#opportunities .opp-switch{border:1px solid var(--line);border-radius:12px;padding:8px 12px;margin:8px 0}
#opportunities .opp-ack{display:flex;gap:6px;align-items:center;margin-top:6px}
#opportunities .opp-ana{margin-top:8px;display:grid;gap:6px}
#opportunities .opp-ana-text{white-space:pre-wrap;border-left:2px solid var(--line);padding-left:8px}
""";

    public const string SectionHtml = """
<section class="card" id="opportunities">
  <h2>Opportunità</h2>
  <p class="help">Le cinque idee di guadagno più promettenti, ordinate per punteggio. Il punteggio è calcolato dai numeri inseriti (costo, ricavo, probabilità, ore, tempi, rischio, fit) e mostrato con i suoi passaggi. “Cerca opportunità” avvia subito una ricerca sul web (se accesa in Ricerca web). Con Ricerca web accesa l'assistente ne avvia anche una da solo ogni settimana. L'assistente propone soltanto: non avvia missioni e non spende denaro.</p>
  <div class="toolbar"><button class="primary" id="oppScout" type="button">Cerca opportunità</button><button id="oppRefresh" type="button">Aggiorna</button></div>
  <p id="oppScoutLine" class="help"></p>
  <div class="opp-switch"><div class="opp-meta"><span class="label">Analisi con modello:</span><span id="oppAnaState" class="pill">Non verificata</span><button id="oppAnaToggle" type="button">Accendi</button></div>
  <label class="opp-ack" id="oppAnaAckRow"><input type="checkbox" id="oppAnaAck" aria-label="Conferma di accendere l'analisi con modello"><span>Ho capito: accendo l'analisi con modello</span></label>
  <p class="help">Solo quando premi “Analizza” un modello commenta l'opportunità; può chiedere prima la tua approvazione. Il testo del modello è da leggere e basta: non è un ordine e non cambia il punteggio. È spenta di base e si spegne subito.</p></div>
  <p id="oppMessage" class="help" role="status"></p>
  <div id="oppList" class="opp-list" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
</section>
""";

    public const string Script = """
// Opportunità (TASK-045e-b3p). Texts are always textContent, never markup; reject asks for an inline confirmation.
const oppHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const oppCardLabels={value:"Valore",reliability:"Affidabilità",data_risk:"Rischio dati",ops_risk:"Rischio operativo",cost:"Costo",owner_effort:"Impegno owner"};
const oppStates={candidate:"Candidata",shortlisted:"In lista",experimenting:"In prova",rejected:"Scartata"};
const oppErrors={capability_disabled:"Ricerca web spenta: accendila in Ricerca web.",search_provider_not_configured:"Nessun motore di ricerca configurato.",scout_busy:"Una ricerca è già in corso.",queue_full:"Troppe ricerche in coda: riprova tra poco."};
let oppBusy=false,oppScoutBusy=false,oppShown=false;
function oppEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function oppSay(text,kind){const s=$("oppMessage");s.textContent=text;s.className="help "+(kind||"");}
function oppNum(v,digits){const n=Number(v);return Number.isFinite(n)?n.toLocaleString("it-IT",{maximumFractionDigits:digits}):"?";}
function oppPct(v){const n=Number(v);return Number.isFinite(n)?oppNum(n*100,0)+"%":"?";}
function oppTime(v){if(!v)return"";const d=new Date(v);return Number.isNaN(d.getTime())?"":d.toLocaleString("it-IT");}
function oppBtn(label,cls,fn){const b=oppEl("button",cls,label);b.type="button";b.addEventListener("click",fn);return b;}
function oppFail(status,code,message){const e=new Error(message);e.status=status;e.code=code;return e;}
async function oppCall(method,path,body){if(!hasAuth())throw oppFail(0,"","Inserisci il token del proprietario.");
const headers={...oppHeaders,...authHeaders()};const opts={method,headers,credentials:"same-origin"};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}
let r;try{r=await fetch("/v1/assistant"+path,opts);}catch{throw oppFail(0,"","Servizio non raggiungibile.");}
const text=await r.text();let data=null;try{data=text?JSON.parse(text):null;}catch{}
if(!r.ok){const code=data&&typeof data.error==="string"?data.error:"";
if(r.status===401||r.status===403)throw oppFail(r.status,code,"Token non valido o accesso non autorizzato.");
if(Object.hasOwn(oppErrors,code))throw oppFail(r.status,code,oppErrors[code]);
if(data&&typeof data.message==="string"&&data.message)throw oppFail(r.status,code,data.message.slice(0,240));
throw oppFail(r.status,code,"Errore del servizio (HTTP "+r.status+").");}
return data;}
function oppPath(id,tail){return "/opportunities/"+encodeURIComponent(id)+tail;}
function oppEvidence(list){const box=oppEl("div","opp-meta opp-ev");box.append(oppEl("span","muted","Prove:"));
for(const raw of Array.isArray(list)?list:[]){const text=String(raw??"");let url=null;try{url=new URL(text);}catch{}
if(url&&(url.protocol==="https:"||url.protocol==="http:")){const a=oppEl("a",null,url.hostname);a.setAttribute("href",url.href);a.setAttribute("rel","noopener noreferrer");a.setAttribute("target","_blank");box.append(a);}
else box.append(oppEl("span","warn","Link non valido: "+text.slice(0,60)));}
return box;}
function oppNumbers(v){const b=v.breakdown&&typeof v.breakdown==="object"?v.breakdown:{};const row=oppEl("div","opp-meta");
for(const [label,value] of [["rapporto",oppNum(b.ratio,2)],["base",oppNum(b.base,2)],["tempo",oppNum(b.time_factor,2)],["fit",oppNum(b.fit_factor,2)],["rischio",oppNum(b.risk_factor,2)]])row.append(oppEl("span","opp-num",label+" "+value));
const given=oppEl("div","opp-meta");
for(const [label,value] of [["costo",oppNum(v.cost_eur,2)+" €"],["ricavo 90g",oppNum(v.expected_revenue_90d_eur,2)+" €"],["probabilità",oppPct(v.probability)],["ore",oppNum(v.owner_hours,1)],["giorni",oppNum(v.time_to_first_euro_days,0)],["rischio",oppPct(v.risk)],["fit",oppPct(v.fit)]])given.append(oppEl("span","opp-num",label+" "+value));
return [row,given];}
function oppAskReject(slot,v){if(slot.children.length)return;const ask=oppEl("div","opp-ask");ask.append(oppEl("span","warn","Scartare questa opportunità?"));
const reason=oppEl("input");reason.maxLength=500;reason.placeholder="Motivo (facoltativo)";reason.setAttribute("aria-label","Motivo dello scarto");
const row=oppEl("div","opp-meta");
row.append(oppBtn("Conferma scarto","bad",()=>{const text=reason.value.trim();oppRun(()=>oppCall("POST",oppPath(v.id,"/reject"),text?{reason:text}:{}),"Opportunità scartata.");}),oppBtn("Annulla",null,()=>slot.replaceChildren()));
ask.append(reason,row);slot.append(ask);}
function oppCard(v){const c=v.card&&typeof v.card==="object"?v.card:null;const box=oppEl("div","opp-card");if(!c||!Array.isArray(c.evaluations)){box.append(oppEl("div","warn","Scheda di valutazione non disponibile."));return box;}
const top=oppEl("div","opp-meta");top.append(oppEl("span",c.ready?"pill":"warn",c.ready?"Pronta (decide la policy)":"Non pronta: serve approvazione esplicita o scarto"),oppEl("span","opp-num","punteggio finale "+oppNum(c.final_score,2)));
if(c.config_error)top.append(oppEl("span","warn","Configurazione illeggibile: blocco di sicurezza"));
box.append(top);
for(const e of c.evaluations){const row=oppEl("div","opp-meta");row.append(oppEl("span","label",Object.hasOwn(oppCardLabels,e.name)?oppCardLabels[e.name]:String(e.name??"")),oppEl("span","opp-num",oppNum(e.score,0)+"/100"),oppEl("span","muted","fonte: "+String(e.source??"nessuna")));
if(e.initial_estimate)row.append(oppEl("span","pill","stima iniziale"));if(e.computable===false)row.append(oppEl("span","warn","non calcolabile: rischio massimo"));box.append(row);}
return box;}
function oppItem(v){const box=oppEl("div","opp-item");const head=oppEl("div","opp-meta");
head.append(oppEl("span","label",String(v.title??"")),oppEl("span","muted",String(v.category??"")),oppEl("span","pill",Object.hasOwn(oppStates,v.status)?oppStates[v.status]:String(v.status??"")),oppEl("span","opp-score","Punteggio "+oppNum(v.score,2)));
box.append(head,...oppNumbers(v),oppCard(v),oppEvidence(v.evidence));
if(v.rejected_reason)box.append(oppEl("div","help","Motivo: "+String(v.rejected_reason)));
const slot=oppEl("div");const meta=oppEl("div","opp-meta");
if(v.status==="candidate")meta.append(oppBtn("Metti in lista","primary",()=>oppRun(()=>oppCall("POST",oppPath(v.id,"/status"),{status:"shortlisted"}),"Opportunità messa in lista.")));
if(v.status==="shortlisted")meta.append(oppBtn("Candidata",null,()=>oppRun(()=>oppCall("POST",oppPath(v.id,"/status"),{status:"candidate"}),"Opportunità tornata candidata.")));
if(v.status!=="rejected")meta.append(oppBtn("Scarta","bad",()=>oppAskReject(slot,v)));
const ana=oppEl("div","opp-ana");
meta.append(oppBtn("Analizza",null,()=>oppAnaStep(ana,async()=>oppAnaResult(ana,v,await oppCall("POST",oppPath(v.id,"/analysis"))))),
oppBtn("Mostra analisi",null,()=>oppAnaStep(ana,async()=>oppAnaList(ana,await oppCall("GET",oppPath(v.id,"/analyses"))))));
box.append(meta,slot,ana);return box;}
// Analisi con modello (OPPUI1). The model text is untrusted data: textContent only, cut to oppAnaMax, never a link or an attribute.
const oppAnaMax=2000,oppAnaOffMsg="Analisi con modello spenta: accendila qui sopra.";
let oppAnaOn=false,oppAnaBusy=false,oppAnaWork=false;
function oppAnaCut(t){const s=String(t??"");return s.length>oppAnaMax?s.slice(0,oppAnaMax)+"…":s;}
async function oppAnaStep(box,work){if(oppAnaWork)return;oppAnaWork=true;box.replaceChildren(oppEl("div","help","…"));
try{await work();}catch(e){box.replaceChildren(oppEl("div","bad",e&&e.code==="capability_disabled"?oppAnaOffMsg:(e&&e.message?e.message:"Analisi non riuscita.")));}
finally{oppAnaWork=false;}}
function oppAnaResult(box,v,r){if(r&&(r.outcome==="approval_required"||r.outcome==="pending")&&typeof r.approval_id==="string"){const id=r.approval_id;
box.replaceChildren(oppEl("div","warn","In attesa della tua approvazione"),oppBtn("Raccogli",null,()=>oppAnaStep(box,async()=>oppAnaResult(box,v,await oppCall("POST",oppPath(v.id,"/analysis/"+encodeURIComponent(id)+"/collect"))))));return;}
if(!r||typeof r.text!=="string")throw new Error("Risposta non valida dal servizio.");
box.replaceChildren(oppEl("div","opp-ana-text",oppAnaCut(r.text)));}
function oppAnaList(box,list){if(!Array.isArray(list))throw new Error("Risposta non valida dal servizio.");box.replaceChildren();
if(!list.length){box.append(oppEl("div","muted","Nessuna analisi salvata."));return;}
for(const a of list.slice(0,3))box.append(oppEl("div","muted",oppTime(a&&a.at)),oppEl("div","opp-ana-text",oppAnaCut(a&&a.text)));}
// oppAnaOffOnly: the state is unknown or a switch-off left approvals open (503 deny_failed): the button only sends OFF, always safe.
let oppAnaOffOnly=false;
function oppAnaRender(on){oppAnaOn=on===true;$("oppAnaState").textContent=oppAnaOn?"Accesa":"Spenta";const off=oppAnaOn||oppAnaOffOnly;
$("oppAnaToggle").textContent=oppAnaOffOnly?"Ripeti spegnimento":oppAnaOn?"Spegni":"Accendi";$("oppAnaAckRow").style.display=off?"none":"";}
async function oppAnaLoad(){try{const s=await oppCall("GET","/opportunities/analysis-switch");oppAnaRender(!!s&&s.enabled===true);}catch{oppAnaOffOnly=true;oppAnaRender(false);$("oppAnaState").textContent="Non verificata";}}
async function oppAnaToggle(){if(oppAnaBusy)return;const want=!oppAnaOffOnly&&!oppAnaOn;
if(want&&!$("oppAnaAck").checked){oppSay("Spunta “Ho capito” per accendere l'analisi con modello.","warn");return;}
oppAnaBusy=true;oppSay("…","");
try{const s=await oppCall("PUT","/opportunities/analysis-switch",{enabled:want});oppAnaOffOnly=false;oppAnaRender(!!s&&s.enabled===true);oppSay(want?"Analisi con modello accesa.":"Analisi con modello spenta.","ok");}
catch(e){oppSay(e&&e.message?e.message:"Operazione non riuscita.","bad");if(e&&e.code==="deny_failed")oppAnaOffOnly=true;await oppAnaLoad();}
finally{oppAnaBusy=false;$("oppAnaAck").checked=false;}}
function oppRender(items){const box=$("oppList");box.replaceChildren();
const open=items.filter(v=>v&&v.status!=="rejected").slice(0,5);
if(!open.length){box.append(oppEl("div","empty","Nessuna opportunità aperta: premi “Cerca opportunità” per cominciare."));oppShown=true;return;}
for(const v of open)box.append(oppItem(v));oppShown=true;}
async function oppRefreshScout(){const line=$("oppScoutLine");
try{const s=await oppCall("GET","/opportunities/scout/status");const pending=s&&Array.isArray(s.pending)?s.pending.length:0;
const last=s&&oppTime(s.last_batch_at),next=s&&oppTime(s.next_due_at);
line.textContent="Ultima ricerca: "+(last||"mai")+" · Prossima: "+(next||"non programmata")+" · In corso: "+pending+(s&&s.research_web_enabled===false?" · Ricerca web spenta":"");}
catch(e){line.textContent="Stato della ricerca non disponibile.";}}
async function oppLoad(){try{const items=await oppCall("GET","/opportunities?limit=5");if(!Array.isArray(items))throw new Error("Risposta non valida dal servizio.");oppRender(items);}
catch(e){oppSay(e&&e.message?e.message:"Opportunità non caricate.","bad");if(!oppShown)$("oppList").replaceChildren(oppEl("div","empty","Opportunità non caricate."));}
await oppRefreshScout();await oppAnaLoad();}
async function oppRun(work,done){if(oppBusy)return;oppBusy=true;oppSay("…","");try{await work();oppSay(done||"","ok");await oppLoad();}catch(e){oppSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}finally{oppBusy=false;}}
async function oppScoutStart(){if(oppScoutBusy)return;oppScoutBusy=true;const button=$("oppScout");button.disabled=true;oppSay("Avvio della ricerca…","");
try{const r=await oppCall("POST","/opportunities/scout",{});const started=r&&Array.isArray(r.started)?r.started.length:0,skipped=r&&Array.isArray(r.skipped)?r.skipped.length:0;
if(started)oppSay("Ricerca avviata su "+started+(started===1?" categoria":" categorie")+(skipped?" ("+skipped+" saltate)":"")+". I risultati compaiono a ricerca finita: premi Aggiorna.","ok");
else oppSay("Nessuna ricerca avviata ("+skipped+" categorie saltate).","warn");}
catch(e){oppSay(e&&e.message?e.message:"Ricerca non avviata.","bad");}
finally{oppScoutBusy=false;button.disabled=false;await oppRefreshScout();}}
$("oppScout").addEventListener("click",oppScoutStart);
$("oppRefresh").addEventListener("click",()=>{oppSay("","");oppLoad();});
$("oppAnaToggle").addEventListener("click",oppAnaToggle);
""";
}
