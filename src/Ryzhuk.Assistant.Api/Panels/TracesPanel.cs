namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Tracce" (OBS1a): why the assistant did something and what it cost. READ ONLY: <c>GET /traces</c> lists the latest traces (mission,
/// experiment, chat turn) with tokens and cost, <c>GET /traces/{id}</c> shows the span tree. The store holds only allowlisted attributes,
/// never a prompt, an answer or an argument. Every text from the server is rendered with <c>textContent</c>, never as markup; there is no
/// inline handler. All CSS is scoped under <c>#traces</c>.
/// </summary>
internal static class TracesPanel
{
    public const string Css = """
#traces{overflow-wrap:anywhere}
#traces .tr-list{display:grid;gap:6px;min-width:0}
#traces .tr-row{display:flex;flex-wrap:wrap;gap:8px;align-items:center;min-width:0}
#traces ul.tr-tree{list-style:none;margin:0 0 0 14px;padding:0;border-left:1px solid var(--line)}
#traces ul.tr-tree>li{padding:2px 0 2px 8px}
""";

    public const string SectionHtml = """
<section class="card" id="traces">
  <h2>Tracce</h2>
  <p class="help">Per ogni missione, esperimento o risposta in chat: i passi fatti (modello, esecutore, strumento), quanti token sono stati usati e quanto è costato. Non contengono mai testi delle domande o delle risposte, né valori segreti. È solo una lettura.</p>
  <p id="trStatus" class="help" role="status"></p>
  <div id="trList" class="tr-list" aria-live="polite"></div>
  <h3>Dettaglio</h3>
  <div id="trTree"></div>
</section>
""";

    public const string Script = """
// Tracce (OBS1a). Read only: GET /v1/assistant/traces with the owner origin. Texts are always textContent, never markup.
const trHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
function trEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function trSay(text,kind){const s=$("trStatus");s.textContent=text;s.className="help "+(kind||"");}
function trKind(k){return({mission:"Missione",experiment:"Esperimento",chat_turn:"Risposta in chat",model_call:"Chiamata al modello",executor_call:"Esecutore",tool_call:"Strumento"})[k]||k;}
function trAttr(a,k){return a&&a[k]!==undefined?String(a[k]):"";}
function trLine(span){const a=span.attributes||{};const parts=[trKind(span.kind)];
const who=trAttr(a,"gen_ai.request.model")||trAttr(a,"ryzhuk.executor_id")||trAttr(a,"ryzhuk.tool_name");if(who)parts.push(who);
const tin=trAttr(a,"gen_ai.usage.input_tokens"),tout=trAttr(a,"gen_ai.usage.output_tokens");if(tin||tout)parts.push((tin||0)+"→"+(tout||0)+" token");
const cost=trAttr(a,"ryzhuk.cost_eur");if(cost)parts.push(cost+" €");const cache=trAttr(a,"ryzhuk.cache");if(cache)parts.push("cache: "+cache);
const out=trAttr(a,"ryzhuk.outcome");if(out)parts.push(out);parts.push(span.duration_ms+" ms");return parts.join(" · ");}
function trNode(node){const li=trEl("li",null,trLine(node.span));const kids=node.children||[];
if(kids.length){const ul=trEl("ul","tr-tree");for(const k of kids)ul.append(trNode(k));li.append(ul);}return li;}
async function trOpen(id){try{const data=await api("/traces/"+encodeURIComponent(id),{headers:{...trHeaders}});const box=$("trTree");box.replaceChildren();
const ul=trEl("ul","tr-tree");ul.append(trNode(data.trace));box.append(ul);trSay("","");}catch(e){trSay(e&&e.message?e.message:"Traccia non caricata.","bad");}}
function trRender(data){const box=$("trList");box.replaceChildren();const items=Array.isArray(data&&data.traces)?data.traces:[];
if(!items.length){box.append(trEl("div","empty","Nessuna traccia ancora."));return;}
for(const t of items){const row=trEl("div","tr-row");const when=new Date(t.started_at);
row.append(trEl("span","label",trKind(t.root_kind)+(t.subject_id?" "+t.subject_id:"")),
trEl("span","muted",(Number.isNaN(when.getTime())?"":when.toLocaleString("it-IT"))+" · "+t.span_count+" passi · "+t.input_tokens+"→"+t.output_tokens+" token · "+Number(t.cost_eur).toFixed(4)+" €"+(t.outcome?" · "+t.outcome:"")));
const b=trEl("button","secondary","Apri");b.type="button";b.addEventListener("click",()=>trOpen(t.trace_id));row.append(b);box.append(row);}}
async function trLoad(){try{trRender(await api("/traces",{headers:{...trHeaders}}));trSay("","");}
catch(e){trSay(e&&e.message?e.message:"Tracce non caricate.","bad");}}
""";
}
