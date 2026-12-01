namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Commerciale" (TASK-047B2-panel): for one approved experiment chosen in a selector, the offers, the prospects with their pipeline
/// status, the outreach drafts with their status and the funnel metrics, with owner-only buttons that only RECORD decisions: "Chiedi
/// approvazione", "Segna come inviata" (approved drafts only, inline confirmation), "Ha risposto", "Perso" (inline confirmation),
/// "Convertito" (inline amount and date) and "Proponi bozza" / "Raccogli" (047B2-core). No button sends anything to a prospect: the owner
/// sends by hand and records it here. Kept apart from <see cref="DashboardEndpoints"/> like <see cref="OpportunitiesPanel"/>. Every server
/// text (names, subjects, bodies, sources, error messages) is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as
/// markup; there is no inline handler. A demo URL or source becomes an anchor only after URL parsing confirms https. Every request goes
/// through <c>comCall</c> with the owner origin headers; every POST path comes from the <c>comRoutes</c> table. CSS scoped under <c>#commercial</c>.
/// </summary>
internal static class CommercialPanel
{
    public const string Css = """
#commercial{overflow-wrap:anywhere}
#commercial h3{margin:14px 0 6px;font-size:15px}
#commercial select{max-width:100%;min-width:0}
#commercial a{color:var(--accent)}
#commercial .com-list{display:grid;gap:8px;min-width:0}
#commercial .com-item{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#commercial .com-meta{display:flex;flex-wrap:wrap;gap:6px 10px;align-items:center;margin-top:6px}
#commercial .com-num{font-size:12px;color:var(--muted);border:1px solid var(--line);border-radius:999px;padding:1px 8px}
#commercial .com-body{white-space:pre-wrap;margin-top:6px;padding:6px 8px;border-left:3px solid var(--line);max-height:16em;overflow:auto}
#commercial .com-ask{display:grid;gap:6px;margin-top:8px}
#commercial .com-ask input{width:100%;min-width:0}
#commercial .com-ask .com-meta{margin-top:0}
""";

    public const string SectionHtml = """
<section class="card" id="commercial">
  <h2>Commerciale</h2>
  <p class="help">Per un esperimento approvato: le offerte, i contatti con il loro stato, le bozze dei messaggi e i numeri del percorso di vendita. L'assistente non invia mai nulla ai contatti: prepara soltanto le bozze. Sei tu a inviarle a mano, fuori dall'assistente, e poi a registrarlo qui con “Segna come inviata”. Anche risposte, contatti persi e incassi li registri tu con i pulsanti.</p>
  <div class="toolbar"><label>Esperimento approvato<select id="comExperiment"><option value="">Premi “Collega e aggiorna”.</option></select></label><button id="comRefresh" type="button">Aggiorna</button></div>
  <p id="comMessage" class="help" role="status"></p>
  <div id="comMetrics" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
  <h3>Offerte</h3>
  <div id="comOffers" class="com-list"></div>
  <h3>Contatti</h3>
  <div id="comProspects" class="com-list"></div>
  <h3>Bozze</h3>
  <div id="comDrafts" class="com-list"></div>
</section>
""";

    public const string Script = """
// Commerciale (TASK-047B2-panel). Texts are always textContent, never markup; buttons only record the owner's decisions, nothing is sent.
const comHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const comRoutes={requestApproval:"/drafts/{draftId}/request-approval",sent:"/drafts/{draftId}/sent",replied:"/prospects/{prospectId}/replied",lost:"/prospects/{prospectId}/lost",converted:"/prospects/{prospectId}/converted",propose:"/drafts/propose",collect:"/drafts/proposals/{approvalId}/collect"};
const comExternal={approve:"/approvals/{approvalId}/approve",deny:"/approvals/{approvalId}/deny",actionApprove:"/opportunity-experiments/actions/{actionId}/approve",actionDeny:"/opportunity-experiments/actions/{actionId}/deny"};
const comProspectStates={new:"Nuovo",contacted:"Contattato",replied:"Ha risposto",converted:"Convertito",lost:"Perso"};
const comDraftStates={draft:"Bozza",pending_approval:"In attesa di approvazione",approved:"Approvata",sent:"Inviata a mano",rejected:"Rifiutata"};
let comBusy=false,comShown=false,comExperiment="",comSeq=0;
function comEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function comSay(text,kind){const s=$("comMessage");s.textContent=text;s.className="help "+(kind||"");}
function comNum(v,digits){const n=Number(v);return Number.isFinite(n)?n.toLocaleString("it-IT",{maximumFractionDigits:digits}):"?";}
function comEur(v){return comNum(v,2)+" €";}
function comPct(v){const n=Number(v);return Number.isFinite(n)?comNum(n*100,0)+"%":"?";}
function comTime(v){if(!v)return"";const d=new Date(v);return Number.isNaN(d.getTime())?"":d.toLocaleString("it-IT");}
function comLabel(map,v){return Object.hasOwn(map,v)?map[v]:String(v??"");}
function comArr(v){return Array.isArray(v)?v.filter(x=>x&&typeof x==="object"):[];}
function comOpen(status){return status==="new"||status==="contacted"||status==="replied";}
function comBtn(label,cls,fn){const b=comEl("button",cls,label);b.type="button";b.addEventListener("click",fn);return b;}
function comFail(status,code,message){const e=new Error(message);e.status=status;e.code=code;return e;}
async function comCall(method,path,body){if(!hasAuth())throw comFail(0,"","Inserisci il token del proprietario.");
const headers={...comHeaders,...authHeaders()};const opts={method,headers,credentials:"same-origin"};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}
let r;try{r=await fetch("/v1/assistant"+path,opts);}catch{throw comFail(0,"","Servizio non raggiungibile.");}
const text=await r.text();let data=null;try{data=text?JSON.parse(text):null;}catch{}
if(!r.ok){const code=data&&typeof data.error==="string"?data.error:"";
if(r.status===401)throw comFail(r.status,code,"Token non valido o accesso non autorizzato.");
if(data&&typeof data.message==="string"&&data.message)throw comFail(r.status,code,data.message.slice(0,240));
if(r.status===422&&code)throw comFail(r.status,code,code.slice(0,240));
if(r.status===403)throw comFail(r.status,code,"Token non valido o accesso non autorizzato.");
throw comFail(r.status,code,"Errore del servizio (HTTP "+r.status+").");}
return data;}
function comBase(){return "/opportunity-experiments/"+encodeURIComponent(comExperiment)+"/commercial";}
function comRoute(name,id){return comBase()+comRoutes[name].replace(/\{[A-Za-z]+\}/,()=>encodeURIComponent(String(id??"")));}
function comExt(name,id){return comExternal[name].replace(/\{[A-Za-z]+\}/,()=>encodeURIComponent(String(id??"")));}
function comLink(raw){const text=String(raw??"");let url=null;try{url=new URL(text);}catch{}
if(url&&url.protocol==="https:"){const a=comEl("a",null,url.hostname);a.setAttribute("href",url.href);a.setAttribute("rel","noopener noreferrer");a.setAttribute("target","_blank");return a;}
return comEl("span","muted",text.slice(0,200));}
function comClear(text){$("comMetrics").replaceChildren(comEl("div","empty",text));for(const id of ["comOffers","comProspects","comDrafts"])$(id).replaceChildren();comShown=false;}
function comMetricsRender(m){const box=comEl("div","com-meta");
for(const [label,value] of [["Contatti",comNum(m.prospects,0)],["Contattati",comNum(m.contacted,0)],["Hanno risposto",comNum(m.replied,0)],["Convertiti",comNum(m.converted,0)],["Bozze inviate",comNum(m.drafts_sent,0)],["Conversione",comPct(m.conversion_rate)],["Incassato",comEur(m.collected_eur)]])box.append(comEl("span","com-num",label+" "+value));
const states=comEl("div","com-meta");const by=m.by_status&&typeof m.by_status==="object"?m.by_status:{};
for(const k of Object.keys(comProspectStates))if(Object.hasOwn(by,k))states.append(comEl("span","muted",comProspectStates[k]+": "+comNum(by[k],0)));
$("comMetrics").replaceChildren(box,states);}
function comOffer(o){const box=comEl("div","com-item");const head=comEl("div","com-meta");head.append(comEl("span","label",String(o.title??"")),comEl("span","com-num",comEur(o.price_eur)));box.append(head);
if(o.description)box.append(comEl("div","help",String(o.description)));
if(o.demo_url){const demo=comEl("div","com-meta");demo.append(comEl("span","muted","Demo:"),comLink(o.demo_url));box.append(demo);}
return box;}
function comAskLost(slot,p){const ask=comEl("div","com-ask");ask.append(comEl("span","warn","Segnare questo contatto come perso?"));const row=comEl("div","com-meta");
row.append(comBtn("Conferma: perso","bad",()=>comRun(()=>comCall("POST",comRoute("lost",p.id),{}),"Contatto segnato come perso.")),comBtn("Annulla",null,()=>slot.replaceChildren()));
ask.append(row);slot.replaceChildren(ask);}
function comAskConverted(slot,p){const ask=comEl("div","com-ask");ask.append(comEl("span",null,"Quanto hai incassato da questo contatto?"));
const amount=comEl("input");amount.type="number";amount.min="0.01";amount.step="0.01";amount.placeholder="Importo in €";amount.setAttribute("aria-label","Importo incassato in euro");
const date=comEl("input");date.type="date";date.setAttribute("aria-label","Data dell'incasso (facoltativa)");
const row=comEl("div","com-meta");
row.append(comBtn("Registra conversione","primary",()=>{const raw=String(amount.value).trim().replace(",",".");const n=Number(raw);if(!raw||!Number.isFinite(n)||n<0.01){comSay("Inserisci un importo di almeno 0,01 €.","bad");return;}
if(!/^\d+(\.\d{1,2})?$/.test(raw)){comSay("Importo non valido: al massimo due decimali.","bad");return;}
const day=String(date.value).trim();if(day&&!/^\d{4}-\d{2}-\d{2}$/.test(day)){comSay("Data non valida: usa il formato AAAA-MM-GG.","bad");return;}
const body={amount_eur:n};if(day)body.date=day;comRun(()=>comCall("POST",comRoute("converted",p.id),body),"Conversione registrata.");}),comBtn("Annulla",null,()=>slot.replaceChildren()));
ask.append(amount,date,row);slot.replaceChildren(ask);}
async function comCollect(approval){const c=await comCall("POST",comRoute("collect",approval),{});
if(c&&c.outcome==="pending")throw comFail(202,"pending","Esecuzione non ancora conclusa: se non l'hai approvata premi “Approva esecuzione”, poi di nuovo “Raccogli”.");}
function comAskDeny(slot,question,label,work,done){const ask=comEl("div","com-ask");ask.append(comEl("span","warn",question));const row=comEl("div","com-meta");
row.append(comBtn(label,"bad",()=>comRun(work,done)),comBtn("Annulla",null,()=>slot.replaceChildren()));
ask.append(row);slot.replaceChildren(ask);}
function comProposal(v){const box=comEl("div","com-ask");box.append(comEl("span","warn","Bozza in attesa dell'approvazione dell'esecutore esterno"));
const t=comTime(v.created_at);if(t)box.append(comEl("span","com-num","proposta il "+t));
const slot=comEl("div");const row=comEl("div","com-meta");
row.append(comBtn("Approva esecuzione","primary",()=>comRun(()=>comCall("POST",comExt("approve",v.approval_id)),"Esecuzione approvata: premi “Raccogli” quando l'esecutore ha finito.")),
comBtn("Nega","bad",()=>comAskDeny(slot,"Negare l'esecuzione? La bozza non verrà scritta.","Conferma: nega",()=>comCall("POST",comExt("deny",v.approval_id)),"Esecuzione negata.")),
comBtn("Raccogli",null,()=>comRun(()=>comCollect(v.approval_id),"Bozza proposta: rileggila prima di chiedere l'approvazione.")));
box.append(row,slot);return box;}
async function comPropose(prospectId,offerId){if(comBusy)return;if(!offerId){comSay("Scegli un'offerta.","bad");return;}comBusy=true;comSay("…","");
try{const r=await comCall("POST",comRoute("propose"),{prospect_id:prospectId,offer_id:offerId});
if(r&&r.outcome==="approval_required")comSay("Serve l'approvazione dell'esecutore esterno: premi “Approva esecuzione” qui sotto (o approvala da Telegram), poi “Raccogli”.","warn");
else comSay("Bozza proposta: rileggila prima di chiedere l'approvazione.","ok");
await comLoadSummary();}
catch(e){comSay(e&&e.message?e.message:"Bozza non proposta.","bad");}finally{comBusy=false;}}
function comProspect(p,offers,proposals){const box=comEl("div","com-item");const head=comEl("div","com-meta");
head.append(comEl("span","label",String(p.name??"")),comEl("span","pill",comLabel(comProspectStates,p.status)));
const info=comEl("div","com-meta");info.append(comEl("span","muted",String(p.channel??"")+": "+String(p.address??"")));
if(p.source){const src=comEl("span","muted","Fonte: ");src.append(comLink(p.source));info.append(src);}
for(const [label,v] of [["contattato",p.contacted_at],["risposta",p.replied_at],["convertito",p.converted_at]]){const t=comTime(v);if(t)info.append(comEl("span","com-num",label+" "+t));}
const slot=comEl("div");const meta=comEl("div","com-meta");
if(p.status==="contacted")meta.append(comBtn("Ha risposto",null,()=>comRun(()=>comCall("POST",comRoute("replied",p.id),{}),"Risposta registrata.")));
if(p.status==="contacted"||p.status==="replied")meta.append(comBtn("Convertito","primary",()=>comAskConverted(slot,p)));
if(comOpen(p.status))meta.append(comBtn("Perso","bad",()=>comAskLost(slot,p)));
if(comOpen(p.status)&&offers.length){const pick=comEl("select");pick.setAttribute("aria-label","Offerta per la bozza");
for(const o of offers){const opt=comEl("option",null,String(o.title??o.id??""));opt.value=String(o.id??"");pick.append(opt);}pick.value=String(offers[0].id??"");
meta.append(pick,comBtn("Proponi bozza",null,()=>comPropose(p.id,pick.value)));}
box.append(head,info,meta,slot,...proposals.filter(v=>v.prospect_id===p.id&&typeof v.approval_id==="string"&&v.approval_id).map(comProposal));return box;}
function comAskSent(slot,d){const ask=comEl("div","com-ask");ask.append(comEl("span","warn","L'hai inviata tu a mano?"));const row=comEl("div","com-meta");
row.append(comBtn("Sì, l'ho inviata","primary",()=>comRun(()=>comCall("POST",comRoute("sent",d.id),{}),"Bozza segnata come inviata a mano.")),comBtn("Annulla",null,()=>slot.replaceChildren()));
ask.append(row);slot.replaceChildren(ask);}
function comDraft(d,prospects,offers){const box=comEl("div","com-item");const head=comEl("div","com-meta");
head.append(comEl("span","label",String(d.subject??"")),comEl("span","pill",comLabel(comDraftStates,d.status)));
const p=prospects.find(x=>x.id===d.prospect_id),o=offers.find(x=>x.id===d.offer_id);const who=comEl("div","com-meta");
who.append(comEl("span","muted","A: "+String(p?p.name??"":d.prospect_id??"")),comEl("span","muted","Offerta: "+String(o?o.title??"":d.offer_id??"")),comEl("span","com-num","scritta da: "+String(d.created_by??"")));
const sent=comTime(d.sent_at);if(sent)who.append(comEl("span","com-num","inviata a mano il "+sent));
const slot=comEl("div");const meta=comEl("div","com-meta");
if(d.status==="draft")meta.append(comBtn("Chiedi approvazione","primary",()=>comRun(()=>comCall("POST",comRoute("requestApproval",d.id),{}),"Approvazione chiesta: premi “Approva contatto” qui sotto (o approvala da Telegram).")));
if(d.status==="pending_approval"&&typeof d.action_id==="string"&&d.action_id)meta.append(comEl("span","muted","In attesa della tua approvazione: approva o nega qui (o da Telegram)."),comBtn("Approva contatto","primary",()=>comRun(()=>comCall("POST",comExt("actionApprove",d.action_id)),"Contatto approvato: ora puoi inviarla tu a mano.")),comBtn("Nega contatto","bad",()=>comAskDeny(slot,"Negare il contatto? La bozza non potrà essere inviata.","Conferma: nega contatto",()=>comCall("POST",comExt("actionDeny",d.action_id)),"Contatto negato.")));
else if(d.status==="pending_approval")meta.append(comEl("span","muted","In attesa di approvazione."));
if(d.status==="approved")meta.append(comBtn("Segna come inviata","primary",()=>comAskSent(slot,d)));
box.append(head,who,comEl("div","com-body",String(d.body??"")),meta,slot);return box;}
function comRender(s){const offers=comArr(s.offers),prospects=comArr(s.prospects),drafts=comArr(s.drafts),proposals=comArr(s.proposals);
comMetricsRender(s.metrics&&typeof s.metrics==="object"?s.metrics:{});
$("comOffers").replaceChildren(...(offers.length?offers.map(comOffer):[comEl("div","empty","Nessuna offerta.")]));
$("comProspects").replaceChildren(...(prospects.length?prospects.map(p=>comProspect(p,offers,proposals)):[comEl("div","empty","Nessun contatto.")]));
$("comDrafts").replaceChildren(...(drafts.length?drafts.map(d=>comDraft(d,prospects,offers)):[comEl("div","empty","Nessuna bozza.")]));
comShown=true;}
async function comLoadSummary(){if(!comExperiment)return;const exp=comExperiment,seq=++comSeq;
try{const s=await comCall("GET",comBase());if(seq!==comSeq||exp!==comExperiment)return;if(!s||typeof s!=="object"||Array.isArray(s))throw new Error("Risposta non valida dal servizio.");comRender(s);}catch(e){if(seq!==comSeq)return;comSay(e&&e.message?e.message:"Dati commerciali non caricati.","bad");if(!comShown&&exp===comExperiment)comClear("Dati commerciali non caricati.");}}
async function comLoad(){const sel=$("comExperiment");let list;
try{list=await comCall("GET","/opportunity-experiments?status=approved&limit=50");if(!Array.isArray(list))throw new Error("Risposta non valida dal servizio.");}
catch(e){comSay(e&&e.message?e.message:"Esperimenti non caricati.","bad");if(!comShown)comClear("Esperimenti non caricati.");return;}
const items=list.filter(x=>x&&typeof x.id==="string"&&x.id);
if(!items.length){const none=comEl("option",null,"Nessun esperimento approvato");none.value="";sel.replaceChildren(none);sel.value="";sel.disabled=true;comExperiment="";
comClear("Nessun esperimento approvato: offerte, contatti e bozze compaiono qui quando un esperimento è approvato.");return;}
if(!items.some(x=>x.id===comExperiment)){comExperiment=items[0].id;comClear("Caricamento…");}
sel.replaceChildren(...items.map(x=>{const o=comEl("option",null,String(x.hypothesis||x.id).slice(0,120));o.value=x.id;return o;}));sel.value=comExperiment;sel.disabled=false;
await comLoadSummary();}
async function comRun(work,done){if(comBusy)return;comBusy=true;comSay("…","");try{await work();comSay(done||"","ok");await comLoadSummary();}catch(e){comSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}finally{comBusy=false;}}
$("comExperiment").addEventListener("change",()=>{comExperiment=String($("comExperiment").value||"");comSay("","");comClear("Caricamento…");comLoadSummary();});
$("comRefresh").addEventListener("click",()=>{comSay("","");comLoad();});
""";
}
