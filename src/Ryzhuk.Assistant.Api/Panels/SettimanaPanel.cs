namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANELNEW1-B (c): the read-only «Settimana» card of the Soldi lens, fed by <c>GET /summary/week</c> (no write, no ledger entry).
/// Every server string is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as markup, and capped in length;
/// there is no inline handler and no timer. It uses its own <c>fetch</c> (not <c>api()</c>) so a 401, a 403, a 404, a 503 and an
/// unreachable service each get their own Italian sentence; a 401 stops the automatic loads until the next connect.
/// </summary>
internal static class SettimanaPanel
{
    public const string SectionHtml = """
<section class="card" id="settimana">
  <h2>Settimana</h2>
  <p class="help">Gli ultimi 7 giorni in breve, con la previsione di spesa rispetto al tetto del mese. Sola lettura: non cambia nulla.</p>
  <div class="toolbar"><button id="wkRefresh" type="button">Aggiorna</button></div>
  <p id="wkStatus" class="help" role="status"></p>
  <div id="wkBody" aria-live="polite"><div class="empty">Premi “Aggiorna” per vedere la settimana.</div></div>
</section>
""";

    public const string Script = """
// Settimana (PANELNEW1-B). Server strings are always textContent, never markup; own fetch to tell the statuses apart.
const wkStates={nessun_tetto:"Nessun tetto fissato",sotto_controllo:"Sotto controllo",a_rischio:"A rischio",superato:"Superato"};
let wkStopped=false,wkBusy=false;
const wkOrigin={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
function wkText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>600?s.slice(0,600)+"…":s;}
function wkEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=wkText(text);return e;}
function wkRow(label,value,help){const r=wkEl("div","tile");r.append(wkEl("div","small muted",label),wkEl("div",null,value),wkEl("div","help",help));return r;}
function wkSay(text,kind){const s=$("wkStatus");s.textContent=text;s.className="help "+(kind||"");}
function wkMoney(c){if(c===null||c===undefined)return "non disponibile";const n=Number(c);return Number.isFinite(n)?(n/100).toLocaleString("it-IT",{style:"currency",currency:"EUR"}):"non disponibile";}
function wkDay(v){const d=new Date(String(v)+"T00:00:00");return Number.isNaN(d.getTime())?String(v):d.toLocaleDateString("it-IT");}
async function wkFetch(){let r;
try{r=await fetch("/v1/assistant/summary/week",{headers:{...wkOrigin,...authHeaders()},credentials:"same-origin"});}catch{throw new Error("Il servizio non risponde.");}
if(r.status===401){wkStopped=true;throw new Error("Accesso scaduto: inserisci di nuovo il token del proprietario.");}
if(r.status===403)throw new Error("Solo il proprietario può vedere questo.");
if(r.status===404)throw new Error("Funzione non trovata su questo servizio.");
if(r.status===503)throw new Error("Servizio non disponibile ora: riprova più tardi.");
if(!r.ok)throw new Error("Il servizio ha risposto con un errore ("+r.status+").");
try{return await r.json();}catch{throw new Error("Risposta del servizio non leggibile.");}}
function wkRender(d){const box=$("wkBody");const budget=d&&typeof d==="object"&&d.budget&&typeof d.budget==="object"?d.budget:null;const text=d&&typeof d==="object"?d.text_it:null;
if(!budget&&!text){box.replaceChildren(wkEl("div","empty","Nessun riepilogo disponibile per ora."));return;}
const rows=[];
if(text)rows.push(wkRow("Riepilogo",text,"Il racconto della settimana in poche righe: cosa è stato fatto, cosa aspetta te e come va la spesa."));
if(budget){const st=String(budget.status??"");
rows.push(wkRow("Stato del tetto",Object.hasOwn(wkStates,st)?wkStates[st]:(st||"sconosciuto"),"Dice se la spesa del mese sta dentro il tetto. «A rischio»: al ritmo degli ultimi 7 giorni il tetto finirà prima della fine del mese. «Superato»: l'hai già superato."));
rows.push(wkRow("Il tetto finisce il",budget.cap_reached_on?wkDay(budget.cap_reached_on):"Con questo ritmo il tetto non viene raggiunto","Il giorno in cui il tetto del mese si esaurisce se continui a spendere come negli ultimi 7 giorni."));
rows.push(wkRow("Speso negli ultimi 7 giorni",wkMoney(budget.spent_7d_cents),"Quanto hai speso in totale negli ultimi 7 giorni."));
rows.push(wkRow("Media al giorno",wkMoney(budget.avg_per_day_cents),"La spesa totale degli ultimi 7 giorni divisa per 7: serve a stimare il ritmo."));}
box.replaceChildren(...rows);}
async function wkLoad(manual){if(manual===true)wkStopped=false;if(wkStopped)return;if(!hasAuth())return;if(wkBusy)return;wkBusy=true;wkSay("…","");
try{wkRender(await wkFetch());wkSay("","");}catch(e){wkSay(e&&e.message?e.message:"Il servizio non risponde.","bad");}finally{wkBusy=false;}}
function wkWatch(){const sheet=$("settimana").closest(".sheet");const isOpen=()=>!!sheet&&sheet.classList.contains("open");
if(sheet)new MutationObserver(()=>{if(isOpen())wkLoad();}).observe(sheet,{attributes:true,attributeFilter:["class"]});
document.addEventListener("panel:connected",()=>{wkStopped=false;if(isOpen())wkLoad();});
$("wkRefresh").addEventListener("click",()=>wkLoad(true));}
wkWatch();
""";
}
