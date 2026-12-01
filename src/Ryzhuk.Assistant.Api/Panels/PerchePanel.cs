namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANELNEW1-A «Da decidere e missioni» (Adesso lens): the owner's pending approvals (<c>GET /decisions</c>) and the missions
/// (<c>GET /missions</c>), each row with a «Perché?» button that reads <c>GET /explain/approval/{id}</c> or <c>GET /explain/mission/{id}</c>
/// and shows the summary and the steps under the row. READ ONLY: the module only issues GET requests. Every server string is rendered with
/// <c>createElement</c> and <c>textContent</c> ONLY, never as markup, and capped in length; there is no inline handler. It uses its own
/// <c>fetch</c> (not <c>api()</c>) so a 401 can be told from a 5xx and from an unreachable service. All CSS is scoped under <c>#perche</c>.
/// </summary>
internal static class PerchePanel
{
    public const string Css = """
#perche{overflow-wrap:anywhere}
#perche .why-list{display:grid;gap:8px;min-width:0}
#perche .why-row{border:1px solid var(--line);border-radius:10px;padding:9px 12px;min-width:0}
#perche .why-head{display:flex;flex-wrap:wrap;gap:6px;align-items:center}
#perche .why-box{border-top:1px solid var(--line);margin-top:8px;padding-top:6px;min-width:0}
#perche .why-step{border-top:1px solid var(--line);padding:6px 0;min-width:0}
#perche .why-mono{font:12px/1.4 ui-monospace,Consolas,monospace;color:var(--muted)}
""";

    public const string SectionHtml = """
<section class="card" id="perche">
  <h2>Da decidere e missioni</h2>
  <p class="help">Le approvazioni che aspettano una tua decisione e le missioni dell'assistente. Premi «Perché?» su una riga per vedere, in sola lettura, che cosa è successo e perché: questo pulsante non approva, non rifiuta e non cambia nulla.</p>
  <div class="toolbar"><button id="whyRefresh" type="button">Aggiorna</button></div>
  <p id="whyStatus" class="help" role="status"></p>
  <h3>Approvazioni in attesa</h3>
  <p class="help">Ogni riga è un'azione che l'assistente non può fare senza il tuo consenso.</p>
  <div id="whyApprovals" class="why-list" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
  <h3>Missioni</h3>
  <p class="help">Ogni riga è un lavoro affidato all'assistente, con il suo stato.</p>
  <div id="whyMissions" class="why-list" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
</section>
""";

    public const string Script = """
// Da decidere e missioni + «Perché?» (PANELNEW1-A). Read only (GET). Server strings are always textContent, never markup.
const whyHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const whyMaxText=300,whyMaxItems=50,whyMaxSteps=50;
const whyHelp={summary:"Sommario: in una frase, che cosa è successo e perché.",steps:"Passi: le azioni registrate che riguardano questo elemento, dalla più vecchia alla più recente.",at:"Quando: data e ora in cui il passo è stato registrato.",action:"Azione: che cosa è stato fatto o chiesto.",outcome:"Esito: come è andato il passo.",reason:"Motivo: perché il sistema ha deciso così.",capability:"Permesso: la capacità coinvolta nel passo.",risk:"Rischio: quanto è delicato il passo."};
const whyMissionStates={planned:"Pianificata",running:"In corso",paused:"In pausa",waiting_approval:"In attesa di approvazione",done:"Completata",failed:"Non riuscita",cancelled:"Annullata"};
const whyRisk={low:"BASSO",medium:"MEDIO",high:"ALTO",external:"ESTERNO"};
const whyRiskHelp={low:"Rischio basso: l'azione è poco delicata.",medium:"Rischio medio: l'azione cambia qualcosa, ma si può rimediare.",high:"Rischio alto: l'azione è delicata, valuta con attenzione.",external:"Rischio esterno: l'azione ha effetti fuori dal tuo computer, che non si annullano da qui."};
const whyExpired="Accesso scaduto: inserisci di nuovo il token del proprietario. Poi premi «Collega e aggiorna» per riprovare.";
let whyStopped=false,whyBusy=false;
function whyText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>whyMaxText?s.slice(0,whyMaxText)+"…":s;}
function whyEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=whyText(text);return e;}
function whySay(text,kind){const s=$("whyStatus");s.textContent=text;s.className="help "+(kind||"");}
function whyApprovalUrl(id){return "/explain/approval/"+encodeURIComponent(id);}
function whyMissionUrl(id){return "/explain/mission/"+encodeURIComponent(id);}
function whyFail(r,body){if(r.status===403)return "Solo il proprietario può vedere questo.";if(r.status===404)return "Elemento non trovato: forse è già stato chiuso.";if(r.status===503)return "Servizio non disponibile ora: riprova più tardi.";
if(r.status===400)return body&&typeof body.message==="string"&&body.message?body.message:"Richiesta non valida.";return "Il servizio non risponde.";}
async function whyGet(path){let r;try{r=await fetch("/v1/assistant"+path,{method:"GET",headers:{...whyHeaders,...authHeaders()},credentials:"same-origin"});}catch(e){throw new Error("Il servizio non risponde.");}
if(r.status===401){whyStopped=true;const e=new Error("Accesso scaduto: inserisci di nuovo il token del proprietario.");e.unauthorized=true;throw e;}
let body=null;try{const t=await r.text();body=t?JSON.parse(t):null;}catch(e){body=null;}
if(!r.ok)throw new Error(whyFail(r,body));return body;}
function whyLine(label,text){const row=whyEl("div","why-step");row.append(whyEl("div","help",label));row.append(whyEl("div",null,text));return row;}
function whyShow(box,x){box.replaceChildren();const summary=whyEl("div","why-summary",x&&x.summary_it);box.append(whyEl("div","help",whyHelp.summary),summary);
const steps=Array.isArray(x&&x.steps)?x.steps.slice(0,whyMaxSteps):[];box.append(whyEl("div","help",whyHelp.steps));
if(!steps.length)box.append(whyEl("div","empty","Nessun passo registrato."));
for(const s of steps){const st=whyEl("div","why-step");st.append(whyEl("div","help",whyHelp.at),whyEl("div","why-mono",s.at),whyEl("div","help",whyHelp.action),whyEl("div",null,s.action),whyEl("div","help",whyHelp.outcome),whyEl("div",null,s.outcome),whyEl("div","help",whyHelp.reason),whyEl("div",null,s.reason_it),whyEl("div","help",whyHelp.capability),whyEl("div","why-mono",s.capability),whyEl("div","help",whyHelp.risk),whyEl("div","why-mono",s.risk_class));box.append(st);}
if(x&&x.truncated)box.append(whyEl("div","help warn","Mostrati solo i passi più recenti."));
if(x&&x.ledger_verified===false)box.append(whyEl("div","help warn","Registro non verificato: la spiegazione potrebbe essere incompleta."));}
async function whyOpen(url,box,btn){if(whyStopped){box.replaceChildren(whyEl("div","help bad",whyExpired));return;}
if(whyBusy){box.replaceChildren(whyEl("div","help warn","Attendi: un'altra spiegazione è in caricamento."));return;}whyBusy=true;btn.disabled=true;box.replaceChildren(whyEl("div","help","Carico la spiegazione…"));
try{whyShow(box,await whyGet(url));}catch(e){box.replaceChildren(whyEl("div","help bad",e&&e.message?e.message:"Il servizio non risponde."));}finally{whyBusy=false;btn.disabled=false;}}
function whyRow(title,pillText,url,detail,extra){const row=whyEl("div","why-row");const head=whyEl("div","why-head");head.append(whyEl("span","label",title));if(pillText)head.append(whyEl("span","pill",pillText));
const box=whyEl("div","why-box");box.hidden=true;
if(url){const b=whyEl("button",null,"Perché?");b.type="button";b.addEventListener("click",()=>{box.hidden=false;whyOpen(url,box,b);});head.append(b);}
row.append(head);if(detail)row.append(whyEl("div","help",detail));if(extra)row.append(whyEl("div","help",extra));row.append(box);return row;}
function whyRenderApprovals(data){const list=$("whyApprovals");const items=(Array.isArray(data&&data.items)?data.items:[]).slice(0,whyMaxItems);
list.replaceChildren(...items.map(i=>whyRow(i.title||"Approvazione",Object.hasOwn(whyRisk,i.risk)?whyRisk[i.risk]:i.risk,i.source==="approval"&&i.source_id?whyApprovalUrl(i.source_id):null,i.subject,Object.hasOwn(whyRisk,i.risk)?whyRiskHelp[i.risk]:null)));
if(!items.length)list.append(whyEl("div","empty","Nessuna approvazione in attesa."));if(data&&data.truncated)list.append(whyEl("div","help warn","Elenco troncato: mostrate solo le prime approvazioni."));}
function whyRenderMissions(data){const list=$("whyMissions");const all=Array.isArray(data)?data:[];const items=all.slice(0,whyMaxItems);
list.replaceChildren(...items.map(m=>whyRow(m.goal||"Missione",Object.hasOwn(whyMissionStates,m.status)?whyMissionStates[m.status]:m.status,m.id?whyMissionUrl(m.id):null,null)));
if(!items.length)list.append(whyEl("div","empty","Nessuna missione."));if(all.length>whyMaxItems)list.append(whyEl("div","help warn","Mostrate "+whyMaxItems+" missioni: le più recenti."));}
async function whyLoad(){if(!hasAuth()||whyStopped)return;whySay("Carico…","");let bad="";
for(const [path,render] of [["/decisions",whyRenderApprovals],["/missions",whyRenderMissions]]){try{render(await whyGet(path));}catch(e){bad=e&&e.message?e.message:"Il servizio non risponde.";if(e.unauthorized)break;}}
whySay(bad,bad?"bad":"");}
function whyStart(){whyStopped=false;return whyLoad();}
document.addEventListener("panel:connected",whyStart);
$("whyRefresh").addEventListener("click",whyStart);
""";
}
