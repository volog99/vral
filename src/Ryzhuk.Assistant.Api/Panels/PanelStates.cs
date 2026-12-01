namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANELKIT1: the shared state kit of the panel cards. Nine closed states (RFC-008 D11), each with a fixed Italian label and a CSS
/// class; <c>pkSet(el, state, detail)</c> shows one on an element, <c>pkFetch(path, opts)</c> calls the API and classifies the answer.
/// No markup of its own: the label and the detail are written with <c>createElement</c> and <c>textContent</c> ONLY, and an unknown
/// state becomes <c>error</c> (free text never reaches a class or an attribute). The script must be spliced AFTER the legacy core
/// (it calls <c>authHeaders()</c> and <c>serverMessage()</c>) and BEFORE every card script that uses it.
/// </summary>
internal static class PanelStates
{
    public const string Css = """
.pk-state{color:var(--muted)}
.pk-state .pk-label{font-weight:650}
.pk-state.pk-error,.pk-state.pk-no-permission{color:var(--danger)}
.pk-state.pk-offline,.pk-state.pk-rollback{color:var(--warn)}
.pk-state.pk-connected,.pk-state.pk-saved{color:var(--calm)}
""";

    public const string Script = """
// Panel state kit (PANELKIT1). Text only: createElement + textContent, never markup.
const pkStates={"loading":"Caricamento…","empty":"Nessun dato","error":"Errore","no-permission":"Permesso negato","offline":"Assistente spento","connected":"Collegato","saving":"Salvataggio…","saved":"Salvato","rollback":"Annullato, ripristinato"};
function pkSet(el,state,detail){const s=typeof state==="string"&&Object.hasOwn(pkStates,state)?state:"error";
for(const k of Object.keys(pkStates))el.classList.remove("pk-"+k);el.classList.add("pk-state","pk-"+s);el.dataset.pkState=s;el.setAttribute("role","status");
const label=document.createElement("span");label.className="pk-label";label.textContent=pkStates[s];const parts=[label];
if(detail!==undefined&&detail!==null&&String(detail)!==""){const sep=document.createElement("span");sep.className="pk-sep";sep.textContent=": ";parts.push(sep);const d=document.createElement("span");d.className="pk-detail";d.textContent=String(detail);parts.push(d);}
el.replaceChildren(...parts);}
async function pkFetch(path,opts={}){const out=(state,data,status,detail)=>({state,data,status,detail:detail||""});let r;
try{r=await fetch("/v1/assistant"+path,{...opts,headers:{...(opts.headers||{}),...authHeaders()},credentials:"same-origin"});}catch(e){if(e&&e.name==="AbortError")throw e;return out("offline",null,0);}
if(r.status===401||r.status===403)return out("no-permission",null,r.status);
let body;try{body=await r.text();}catch(e){if(e&&e.name==="AbortError")throw e;return out("offline",null,r.status);}
if(!r.ok)return out("error",null,r.status,serverMessage(body));
if(body.trim()==="")return out("empty",null,r.status);
let data;try{data=JSON.parse(body);}catch{data=body;}
if(data===null||(Array.isArray(data)&&data.length===0))return out("empty",null,r.status);
return out("connected",data,r.status);}
""";
}
