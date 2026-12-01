namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Ricerca web" (TASK-045c slice 1): the owner's switch for the <c>research.web</c> capability, which is born off. Turning it on needs a
/// second explicit step (a ticked acknowledgement), never a browser dialog. Kept apart from <see cref="DashboardEndpoints"/> like
/// <see cref="BudgetPanel"/>. Every text is rendered with <c>textContent</c> ONLY, never as markup, there is no inline handler. All CSS is
/// scoped under <c>#research</c>. The panel talks to <c>/capabilities/research-web</c> with the owner origin headers.
/// </summary>
internal static class ResearchPanel
{
    public const string Css = """
#research{overflow-wrap:anywhere}
#research .rw-state{font-size:19px;font-weight:650}
#research .rw-ack{display:flex;gap:8px;align-items:center;margin:10px 0}
#research .rw-ack input{width:auto;flex:0 0 auto}
#research .rw-ack.hidden{display:none}
""";

    public const string SectionHtml = """
<section class="card" id="research">
  <h2>Ricerca web</h2>
  <p class="help">Quando è accesa, l'assistente può scaricare pagine pubbliche dal web, ma solo quando avvii tu una ricerca. Le pagine lette dal web sono contenuto non fidato: possono contenere istruzioni ostili e l'assistente non le esegue mai. È spenta di base, puoi spegnerla quando vuoi e l'arresto di emergenza la blocca.</p>
  <div class="toolbar"><span id="rwState" class="rw-state">Non verificata</span><span id="rwMeta" class="muted small"></span></div>
  <p id="rwStatus" class="help" role="status"></p>
  <label class="rw-ack" id="rwAckRow"><input type="checkbox" id="rwAck" aria-label="Conferma di accendere la ricerca web"><span>Ho capito: accendo la ricerca web</span></label>
  <div class="toolbar"><button class="primary" id="rwToggle" type="button" disabled>Accendi</button></div>
</section>
""";

    public const string Script = """
// Ricerca web (TASK-045c). Texts are always textContent, never markup; turning on needs the ticked acknowledgement, no browser dialog.
const rwHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
let rwEnabled=false,rwBlocked=false,rwBusy=false;
function rwSay(text,kind){const s=$("rwStatus");s.textContent=text;s.className="help "+(kind||"");}
function rwCall(method,body){const headers={...rwHeaders};const opts={method,headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api("/capabilities/research-web",opts);}
function rwSync(){const ack=$("rwAck");const button=$("rwToggle");
$("rwAckRow").classList.toggle("hidden",rwEnabled);
button.textContent=rwEnabled?"Spegni":"Accendi";
button.disabled=rwBusy||(!rwEnabled&&(rwBlocked||!ack.checked));}
function rwRender(s){rwEnabled=!!s&&s.enabled===true;rwBlocked=!!s&&s.emergency_stop===true;
const state=$("rwState");
if(rwBlocked){state.textContent="Bloccata dall'arresto di emergenza";state.className="rw-state bad";}
else if(rwEnabled){state.textContent="Accesa";state.className="rw-state ok";}
else{state.textContent="Spenta";state.className="rw-state";}
let since="";if(rwEnabled&&s.enabled_at){const d=new Date(s.enabled_at);if(!Number.isNaN(d.getTime()))since="Accesa dal "+d.toLocaleString("it-IT");}
$("rwMeta").textContent=since;rwSync();}
async function rwLoad(){try{rwRender(await rwCall("GET"));rwSay("","");}catch(e){rwSay(e&&e.message?e.message:"Stato della ricerca web non caricato.","bad");}}
async function rwToggle(){if(rwBusy)return;const want=!rwEnabled;if(want&&!$("rwAck").checked)return;
rwBusy=true;rwSync();rwSay("…","");
try{rwRender(await rwCall("PUT",{enabled:want}));rwSay(want?"Ricerca web accesa.":"Ricerca web spenta.","ok");}
catch(e){rwSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}
finally{rwBusy=false;$("rwAck").checked=false;rwSync();}}
$("rwAck").addEventListener("change",rwSync);
$("rwToggle").addEventListener("click",rwToggle);
rwSync();
""";
}
