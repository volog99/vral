namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANELNEW1-B (e): the read-only morning cards of the Adesso lens, fed by <c>GET /summary/morning</c> (never the POST, which writes
/// the ledger). At most 7 cards are drawn even if the server sends more; the card action is shown as text, never as a link. Every server
/// string is rendered with <c>createElement</c> and <c>textContent</c> ONLY; own <c>fetch</c> so a 401 stops the automatic loads;
/// no timer.
/// </summary>
internal static class MattinoPanel
{
    public const string SectionHtml = """
<section class="card" id="mattino">
  <h2>Schede del mattino</h2>
  <p class="help">Le cose che il riepilogo del mattino ti segnala, le più importanti per prime. Sola lettura: leggerle non invia nulla e non cambia nulla.</p>
  <div class="toolbar"><button id="mtRefresh" type="button">Aggiorna</button></div>
  <p id="mtStatus" class="help" role="status"></p>
  <div id="mtList" aria-live="polite"><div class="empty">Premi “Aggiorna” per vedere le schede del mattino.</div></div>
</section>
""";

    public const string Script = """
// Schede del mattino (PANELNEW1-B). Read only; server strings are always textContent, never markup.
const mtMaxCards=7;
let mtStopped=false,mtBusy=false;
const mtOrigin={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
function mtText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>600?s.slice(0,600)+"…":s;}
function mtEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=mtText(text);return e;}
function mtRow(label,value,help){const r=mtEl("div",null);r.append(mtEl("div","small muted",label),mtEl("div",null,value),mtEl("div","help",help));return r;}
function mtSay(text,kind){const s=$("mtStatus");s.textContent=text;s.className="help "+(kind||"");}
async function mtFetch(){let r;
try{r=await fetch("/v1/assistant/summary/morning",{headers:{...mtOrigin,...authHeaders()},credentials:"same-origin"});}catch{throw new Error("Il servizio non risponde.");}
if(r.status===401){mtStopped=true;throw new Error("Accesso scaduto: inserisci di nuovo il token del proprietario.");}
if(r.status===403)throw new Error("Solo il proprietario può vedere questo.");
if(r.status===404)throw new Error("Funzione non trovata su questo servizio.");
if(r.status===503)throw new Error("Servizio non disponibile ora: riprova più tardi.");
if(!r.ok)throw new Error("Il servizio ha risposto con un errore ("+r.status+").");
try{return await r.json();}catch{throw new Error("Risposta del servizio non leggibile.");}}
function mtCard(c){const box=mtEl("div","tile");box.append(mtEl("div","label",c.text));
if(c.goal_title)box.append(mtRow("Obiettivo",c.goal_title,"L'obiettivo a cui si riferisce questa scheda."));
if(c.priority!==undefined&&c.priority!==null)box.append(mtRow("Priorità",c.priority,"Il numero più basso va visto per primo."));
if(c.action&&c.action.path)box.append(mtRow("Dove guardare",String(c.action.method??"")+" "+String(c.action.path),"Dove trovare i dettagli. Qui è solo scritto: non è un collegamento e non fa nulla da solo."));
return box;}
function mtRender(d){const box=$("mtList");const all=d&&typeof d==="object"&&Array.isArray(d.cards)?d.cards.filter(c=>c&&typeof c==="object"):[];
if(!all.length){box.replaceChildren(mtEl("div","empty","Nessuna cosa da segnalare stamattina."));return;}
const shown=all.slice(0,mtMaxCards);const extra=Math.max(0,Number(d.altre)||0)+(all.length-shown.length);
const nodes=shown.map(mtCard);if(extra>0)nodes.push(mtRow("Altre schede","altre "+extra,"Schede in più che qui non sono mostrate."));
box.replaceChildren(...nodes);}
async function mtLoad(manual){if(manual===true)mtStopped=false;if(mtStopped)return;if(!hasAuth())return;if(mtBusy)return;mtBusy=true;mtSay("…","");
try{mtRender(await mtFetch());mtSay("","");}catch(e){mtSay(e&&e.message?e.message:"Il servizio non risponde.","bad");}finally{mtBusy=false;}}
function mtWatch(){const sheet=$("mattino").closest(".sheet");const isOpen=()=>!!sheet&&sheet.classList.contains("open");
if(sheet)new MutationObserver(()=>{if(isOpen())mtLoad();}).observe(sheet,{attributes:true,attributeFilter:["class"]});
document.addEventListener("panel:connected",()=>{mtStopped=false;if(isOpen())mtLoad();});
$("mtRefresh").addEventListener("click",()=>mtLoad(true));}
mtWatch();
""";
}
