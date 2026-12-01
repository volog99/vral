using System.Net;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANELNEW1-A «Prova un permesso» (Sicurezza lens): a small form with three CLOSED lists (the permission names come from
/// <see cref="PermissionCatalog.Names"/>, generated here in alphabetical order and HTML-encoded; three origins; four risk levels) that calls the
/// read-only dry run <c>GET /policies/simulate</c> and shows decision, reason, note and assumptions. It says plainly that nothing is executed.
/// Every server string is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as markup; there is no inline handler. It uses
/// its own <c>fetch</c> (not <c>api()</c>) so a 401 can be told from a 5xx and from an unreachable service. All CSS is scoped under <c>#provapermesso</c>.
/// </summary>
internal static class ProvaPermessoPanel
{
    public const string Css = """
#provapermesso{overflow-wrap:anywhere}
#provapermesso .sim-form{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:8px;align-items:start;min-width:0}
#provapermesso .sim-form label{display:grid;gap:4px;min-width:0}
#provapermesso .sim-form select{min-width:0;width:100%}
#provapermesso .sim-out{border:1px solid var(--line);border-radius:10px;padding:9px 12px;margin-top:10px;min-width:0}
#provapermesso .sim-item{border-top:1px solid var(--line);padding:6px 0;min-width:0}
#provapermesso .sim-mono{font:12px/1.4 ui-monospace,Consolas,monospace;color:var(--muted)}
""";

    public static readonly string SectionHtml = Build();

    public const string Script = """
// Prova un permesso (PANELNEW1-A). Read only (GET), nothing is executed. Server strings are always textContent, never markup.
const simHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const simMaxText=300,simMaxItems=20;
const simHelp={decision:"Decisione: la risposta del controllo.",reason:"Motivo: perché il controllo ha risposto così.",note:"Nota: un avviso in più sulla prova.",assumptions:"Ipotesi: le condizioni date per vere in questa prova."};
const simDecisions={allow:"Consentito",require_approval:"Serve la tua approvazione",deny:"Negato"};
const simAssumptionHelp={in_scope:"l'azione riguarda solo cartelle e luoghi già autorizzati.",irreversible_external:"l'azione non ha effetti esterni che non si possono annullare.",untainted:"nessun contenuto non fidato è coinvolto nella richiesta.",channel:"la richiesta arriva dalla tua sessione di proprietario."};
let simStopped=false,simBusy=false;
function simText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>simMaxText?s.slice(0,simMaxText)+"…":s;}
function simEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=simText(text);return e;}
function simSay(text,kind){const s=$("simStatus");s.textContent=text;s.className="help "+(kind||"");}
function simFail(r,body){if(r.status===403)return "Solo il proprietario può vedere questo.";if(r.status===404)return "Elemento non trovato: forse è già stato chiuso.";if(r.status===503)return "Servizio non disponibile ora: riprova più tardi.";
if(r.status===400)return body&&typeof body.message==="string"&&body.message?body.message:"Richiesta non valida.";return "Il servizio non risponde.";}
async function simGet(path){let r;try{r=await fetch("/v1/assistant"+path,{method:"GET",headers:{...simHeaders,...authHeaders()},credentials:"same-origin"});}catch(e){throw new Error("Il servizio non risponde.");}
if(r.status===401){simStopped=true;const e=new Error("Accesso scaduto: inserisci di nuovo il token del proprietario.");e.unauthorized=true;throw e;}
let body=null;try{const t=await r.text();body=t?JSON.parse(t):null;}catch(e){body=null;}
if(!r.ok)throw new Error(simFail(r,body));return body;}
function simField(helpText,valueText,cls){const row=simEl("div","sim-item");row.append(simEl("div","help",helpText),simEl("div",cls||null,valueText));return row;}
function simAssumption(a){const key=String(a??"").split("=")[0];const row=simEl("div","sim-item");row.append(simEl("div","sim-mono",a));
if(Object.hasOwn(simAssumptionHelp,key))row.append(simEl("div","help",simAssumptionHelp[key]));return row;}
function simShow(x){const out=$("simResult");out.replaceChildren();const d=String(x&&x.decision!==undefined?x.decision:"");
out.append(simField(simHelp.decision,Object.hasOwn(simDecisions,d)?simDecisions[d]+" ("+d+")":d,"label"));
out.append(simField(simHelp.reason,x&&x.reason_it));
if(x&&x.note_it)out.append(simField(simHelp.note,x.note_it));
const list=(Array.isArray(x&&x.assumptions)?x.assumptions:[]).slice(0,simMaxItems);
const box=simEl("div","sim-item");box.append(simEl("div","help",simHelp.assumptions));for(const a of list)box.append(simAssumption(a));out.append(box);}
async function simRun(){if(simStopped){simSay("Accesso scaduto: inserisci di nuovo il token del proprietario. Poi premi «Collega e aggiorna» per riprovare.","bad");return;}
if(simBusy){simSay("Attendi: una prova è già in corso.","warn");return;}
if(!hasAuth()){simSay("Inserisci il token del proprietario e premi «Collega e aggiorna».","warn");return;}simBusy=true;simSay("Provo…","");
try{const x=await simGet("/policies/simulate?permission="+encodeURIComponent($("simPermission").value)+"&origin="+encodeURIComponent($("simOrigin").value)+"&risk="+encodeURIComponent($("simRisk").value));simShow(x);simSay("Prova eseguita: niente è stato eseguito davvero.","ok");}
catch(e){$("simResult").replaceChildren();simSay(e&&e.message?e.message:"Il servizio non risponde.","bad");}finally{simBusy=false;}}
document.addEventListener("panel:connected",()=>{simStopped=false;});
$("simRun").addEventListener("click",simRun);
""";

    private static string Build()
    {
        var permissions = string.Concat(PermissionCatalog.Names
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => $"<option value=\"{WebUtility.HtmlEncode(n)}\">{WebUtility.HtmlEncode(n)}</option>"));
        return $$"""
<section class="card" id="provapermesso">
  <h2>Prova un permesso</h2>
  <p class="help">È solo una prova: niente viene eseguito, niente viene approvato e non cambia nulla. Scegli un permesso, chi lo chiede e quanto è rischioso, poi premi «Prova» per vedere che cosa risponderebbe il controllo.</p>
  <div class="sim-form">
    <label>Permesso<select id="simPermission">{{permissions}}</select><span class="help">Permesso: la cosa che l'assistente vorrebbe fare, scelta dall'elenco dei permessi.</span></label>
    <label>Origine<select id="simOrigin"><option value="owner_command">Un tuo comando</option><option value="self_initiative">Iniziativa dell'assistente</option><option value="untrusted_content">Contenuto non fidato (web, file, messaggi)</option></select><span class="help">Origine: chi ha chiesto l'azione.</span></label>
    <label>Rischio<select id="simRisk"><option value="low">Basso</option><option value="medium" selected>Medio</option><option value="high">Alto</option><option value="critical">Critico</option></select><span class="help">Rischio: quanto è delicata l'azione.</span></label>
  </div>
  <div class="toolbar"><button class="primary" id="simRun" type="button">Prova</button></div>
  <p id="simStatus" class="help" role="status"></p>
  <div id="simResult" class="sim-out" aria-live="polite"></div>
</section>
""";
    }
}
