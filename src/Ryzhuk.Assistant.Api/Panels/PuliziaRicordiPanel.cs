namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANELNEW1-B (d): the «Pulizia ricordi» view of the Memoria lens, fed by <c>GET /memory/hygiene</c>. It never uses the route the
/// server sends with an item: «Dimentica» reuses the existing two-step <c>memAskInvalidate</c> of the Memory script, «Correggi» only
/// points to the Memory list above (no new write). Every server string is rendered with <c>createElement</c> and <c>textContent</c>
/// ONLY; own <c>fetch</c> so a 401 stops the automatic loads; no timer. It must come after the Memory script in the page.
/// </summary>
internal static class PuliziaRicordiPanel
{
    public const string SectionHtml = """
<section class="card" id="puliziaricordi">
  <h2>Pulizia ricordi</h2>
  <p class="help">Tre elenchi di ricordi che conviene rivedere: ipotesi mai confermate, ricordi che si contraddicono e ricordi vecchi da riassumere o cancellare. Sola lettura: decidi tu cosa fare. Dopo aver confermato «Dimentica» premi “Aggiorna” per vedere l'elenco rinnovato.</p>
  <div class="toolbar"><button id="hyRefresh" type="button">Aggiorna</button></div>
  <p id="hyStatus" class="help" role="status"></p>
  <div id="hyBody" aria-live="polite"><div class="empty">Premi “Aggiorna” per cercare ricordi da pulire.</div></div>
</section>
""";

    public const string Script = """
// Pulizia ricordi (PANELNEW1-B). Server strings are always textContent, never markup; the server's own routes are never called.
const hySections=[["stale_hypotheses","Ipotesi vecchie","Ipotesi che non confermi da più di 14 giorni: confermale, correggile o dimenticale."],["contradictions","Ricordi in contraddizione","Coppie di ricordi attivi che sembrano dire cose opposte: tieni quello giusto."],["retention_due","Da riassumere o cancellare","Ricordi vecchi che, secondo le tue impostazioni di conservazione, vanno riassunti o cancellati."]];
let hyStopped=false,hyBusy=false;
const hyOrigin={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
function hyText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>600?s.slice(0,600)+"…":s;}
function hyEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=hyText(text);return e;}
function hyRow(label,value,help){const r=hyEl("div",null);r.append(hyEl("div","small muted",label),hyEl("div",null,value),hyEl("div","help",help));return r;}
function hySay(text,kind){const s=$("hyStatus");s.textContent=text;s.className="help "+(kind||"");}
function hyDate(v){const d=new Date(String(v));return Number.isNaN(d.getTime())?String(v):d.toLocaleDateString("it-IT");}
async function hyFetch(){let r;
try{r=await fetch("/v1/assistant/memory/hygiene",{headers:{...hyOrigin,...authHeaders()},credentials:"same-origin"});}catch{throw new Error("Il servizio non risponde.");}
if(r.status===401){hyStopped=true;throw new Error("Accesso scaduto: inserisci di nuovo il token del proprietario.");}
if(r.status===403)throw new Error("Solo il proprietario può vedere questo.");
if(r.status===404)throw new Error("Funzione non trovata su questo servizio.");
if(r.status===503)throw new Error("Servizio non disponibile ora: riprova più tardi.");
if(!r.ok)throw new Error("Il servizio ha risposto con un errore ("+r.status+").");
try{return await r.json();}catch{throw new Error("Risposta del servizio non leggibile.");}}
function hyItem(it){const box=hyEl("div","tile");box.append(hyEl("div","label",it.text));
box.append(hyRow("Perché",it.why,"Il motivo per cui questo ricordo è in elenco."));
if(it.other_id)box.append(hyRow("In contrasto con",it.other_id,"Il codice dell'altro ricordo che dice il contrario: cercalo nell'elenco Memoria qui sopra."));
if(it.due_at)box.append(hyRow("Da trattare entro",hyDate(it.due_at),"La data da cui il ricordo è oltre il tempo di conservazione che hai scelto."));
const acts=new Set((Array.isArray(it.routes)?it.routes:[]).map(r=>r&&r.action));const meta=hyEl("div","small");
if(acts.has("correggi_o_conferma"))meta.append(hyEl("span","help","Correggi dall'elenco Memoria qui sopra."));
box.append(meta);
if(acts.has("dimentica")&&typeof it.id==="string"){
if(typeof it.other_id==="string"&&it.other_id){const full=String(it.text??"");const parts=full.split(" \u2194 ");const two=parts.length===2&&!full.endsWith("\u2026");
hyForget(box,it.id,"Dimentica il primo"+(two?": "+parts[0]:""));hyForget(box,it.other_id,"Dimentica il secondo"+(two?": "+parts[1]:""));}
else hyForget(box,it.id,"Dimentica");}
return box;}
// One «Dimentica» per memory, each with its own confirmation, always through the Memory script's two-step ask.
function hyForget(box,id,label){const meta=hyEl("div","small");const b=hyEl("button",null,label);b.type="button";
b.addEventListener("click",()=>{memAskInvalidate(meta,id);const ask=meta.querySelector(".mem-ask-inv");if(ask)ask.dataset.hyId=id;});meta.append(b);box.append(meta);}
// After the Memory script's own «Sì» finishes, show its outcome in this card too and close the confirmation of that memory (only when it worked).
const hyInvalidate=memInvalidate;
memInvalidate=function(id){const p=hyInvalidate(id);const asks=[...document.querySelectorAll("#puliziaricordi .mem-ask-inv")].filter(a=>a.dataset.hyId===id);
if(asks.length)Promise.resolve(p).then(()=>{const n=$("memNote");hySay(n.textContent,n.classList.contains("ok")?"ok":"bad");if(n.classList.contains("ok"))for(const a of asks)a.remove();});return p;};
function hySection(def,sec){const box=hyEl("div",null);box.append(hyEl("h3",null,def[1]),hyEl("p","help",def[2]));
if(!sec||typeof sec!=="object"||sec.available===false){box.append(hyEl("p","help warn",sec&&sec.note_it?sec.note_it:"Questa parte non è disponibile ora."));return box;}
const items=Array.isArray(sec.items)?sec.items.filter(i=>i&&typeof i==="object"):[];
if(!items.length)box.append(hyEl("div","empty","Niente da sistemare in questa parte."));
for(const it of items)box.append(hyItem(it));
if(sec.truncated)box.append(hyEl("p","help warn","Mostrati "+items.length+" di "+(Number.isFinite(Number(sec.total))?Number(sec.total):items.length)+"."));
return box;}
function hyRender(d){const box=$("hyBody");const nodes=[];if(d&&typeof d==="object"&&d.text_it)nodes.push(hyEl("p","help",d.text_it));
for(const def of hySections)nodes.push(hySection(def,d&&typeof d==="object"?d[def[0]]:null));box.replaceChildren(...nodes);}
async function hyLoad(manual){if(manual===true)hyStopped=false;if(hyStopped)return;if(!hasAuth())return;if(hyBusy)return;hyBusy=true;hySay("…","");
try{hyRender(await hyFetch());hySay("","");}catch(e){hySay(e&&e.message?e.message:"Il servizio non risponde.","bad");}finally{hyBusy=false;}}
function hyWatch(){const sheet=$("puliziaricordi").closest(".sheet");const isOpen=()=>!!sheet&&sheet.classList.contains("open");
if(sheet)new MutationObserver(()=>{if(isOpen())hyLoad();}).observe(sheet,{attributes:true,attributeFilter:["class"]});
document.addEventListener("panel:connected",()=>{hyStopped=false;if(isOpen())hyLoad();});
$("hyRefresh").addEventListener("click",()=>hyLoad(true));}
hyWatch();
""";
}
