namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Grafo del sistema" (TASK-015, feeds AS-3): the Neural Core graph from <c>GET /graph</c> drawn as native SVG, kept
/// current by the <c>GET /graph/events</c> stream. Kept apart from <see cref="DashboardEndpoints"/> like
/// <see cref="CodingTasksPanel"/>. Everything that comes from the graph (ids, labels, metrics, status) is untrusted text:
/// the SVG is built with <c>createElementNS</c> + <c>setAttribute</c>/<c>textContent</c> ONLY, never as markup, and the
/// look comes from classes of the nonce'd stylesheet (no inline style attributes, so the CSP stays unchanged).
/// All CSS is scoped under <c>#graph</c>.
/// </summary>
internal static class GraphPanel
{
    public const string Css = """
#graph{overflow-wrap:anywhere}
#graph .gv-live{margin-left:auto}
#graph .gv-legend{display:flex;flex-wrap:wrap;gap:6px 12px;align-items:center;font-size:13px;margin:0 0 10px}
#graph .gv-key::before{content:"\25CF ";font-size:15px}
#graph .gv-key.gv-ok{color:var(--ok)}
#graph .gv-key.gv-warn{color:var(--warn)}
#graph .gv-key.gv-error{color:var(--bad)}
#graph .gv-key.gv-unknown{color:var(--muted)}
#graph .gv-key.gv-mock{color:var(--muted);border:1px dashed var(--muted);border-radius:999px;padding:0 8px}
#graph .gv-key.gv-mock::before{content:""}
#graph .gv-canvas{max-width:100%;min-width:0;overflow:hidden;border:1px solid var(--line);border-radius:10px;background:#0e1628}
#graph .gv-svg{display:block;width:100%;height:auto;max-height:80vh}
#graph .gv-edge{stroke:#3a4a67;stroke-width:1.2;fill:none}
#graph .gv-edge.gv-mock{stroke-dasharray:4 3}
#graph .gv-node{cursor:pointer;outline:none}
#graph .gv-node circle{fill:#1b2940;stroke-width:2.5}
#graph .gv-node.gv-ok circle{stroke:var(--ok)}
#graph .gv-node.gv-warn circle{stroke:var(--warn)}
#graph .gv-node.gv-error circle{stroke:var(--bad)}
#graph .gv-node.gv-unknown circle{stroke:var(--muted)}
#graph .gv-node.gv-mock circle{stroke-dasharray:4 3}
#graph .gv-node:hover circle,#graph .gv-node.gv-sel circle{fill:#24416c;stroke-width:4}
#graph .gv-node:focus-visible circle{stroke:var(--text);stroke-width:4}
#graph .gv-label{fill:var(--text);font-size:12px;text-anchor:middle;pointer-events:none}
#graph .gv-badge{fill:var(--warn);font-size:9px;text-anchor:middle;pointer-events:none}
@media(max-width:560px){#graph .gv-svg.gv-big .gv-label,#graph .gv-svg.gv-big .gv-badge{display:none}}
#graph .gv-details{margin-top:12px;border:1px solid var(--line);border-radius:10px;padding:10px 12px;display:grid;gap:4px}
#graph .gv-details h3,#graph .gv-details h4{margin:4px 0 0}
#graph .gv-field{font-size:14px}
#graph .gv-list{list-style:none;margin:8px 0 0;padding:0;display:grid;gap:4px}
#graph .gv-list button{width:100%;text-align:left;padding:6px 9px}
""";

    public const string SectionHtml = """
<section class="card" id="graph">
  <h2>Grafo del sistema</h2>
  <p class="help">Mappa di ciò che l'assistente conosce davvero: nodi e collegamenti letti dai registri reali. Il colore del contorno indica lo stato, il tratteggio indica un elemento di prova (mock). Tocca un nodo per leggerne i dettagli; si aggiorna da solo quando qualcosa cambia.</p>
  <div class="toolbar"><button id="gvReload" type="button">Ricarica grafo</button><span id="gvUpdated" class="muted small"></span><span id="gvLive" class="pill gv-live">Live: fermo</span></div>
  <p id="gvStatus" class="help" role="status"></p>
  <div id="gvLegend" class="gv-legend"></div>
  <p id="gvNote" class="help"></p>
  <div id="gvCanvas" class="gv-canvas"><div class="empty">Premi “Collega e aggiorna” per vedere il grafo.</div></div>
  <div id="gvDetails" class="gv-details hidden" role="region" aria-label="Dettagli del nodo selezionato"></div>
  <details><summary>Elenco dei nodi (alternativa testuale al grafico)</summary><ul id="gvList" class="gv-list"></ul></details>
</section>
""";

    public const string Script = """
// Neural Core graph (TASK-015). Every value from /graph is untrusted text: SVG via createElementNS + setAttribute/textContent only, never markup.
// Above this viewBox size the 12-unit labels would render below ~9px on a phone (about 340px wide): CSS hides them there.
const gvLabelMaxSize=450,gvMaxNodes=150,gvMaxEdges=400,gvNs="http://www.w3.org/2000/svg";
const gvStatusClass={online:"ok",idle:"ok",running:"ok",starting:"warn",waiting_approval:"warn",blocked:"warn",degraded:"warn",error:"error",failed:"error"};
let gvData=null,gvSelected=null,gvController=null,gvStreamToken="",gvReloadTimer=null,gvPendingSince=0,gvSeq=0;
function gvEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function gvSvg(tag,attrs,text){const e=document.createElementNS(gvNs,tag);for(const k of Object.keys(attrs||{}))e.setAttribute(k,String(attrs[k]));if(text!==undefined&&text!==null)e.textContent=text;return e;}
function gvShort(v,max){const s=v===null||v===undefined?"":String(v);return s.length>max?s.slice(0,max-1)+"…":s;}
function gvCmp(a,b){return a<b?-1:a>b?1:0;}
function gvStatusOf(n){return typeof n.status==="string"&&Object.hasOwn(gvStatusClass,n.status)?gvStatusClass[n.status]:"unknown";}
function gvSay(text,kind){const s=$("gvStatus");s.textContent=text;s.className="help "+(kind||"");}
function gvLive(text){$("gvLive").textContent="Live: "+text;}
function gvError(msg){const e=new Error(msg);e.gv=true;return e;}
// Keeps only well-formed entries: a node needs a unique string id, an edge string endpoints.
function gvClean(g){const seen=new Set(),nodes=[],edges=[];
for(const n of g.nodes){if(!n||typeof n!=="object"||typeof n.id!=="string"||!n.id||seen.has(n.id))continue;seen.add(n.id);nodes.push(n);}
for(const e of g.edges){if(e&&typeof e==="object"&&typeof e.source==="string"&&typeof e.target==="string")edges.push(e);}
return {nodes,edges};}
// Deterministic order: the assistant core (or the first node) first, then the others sorted by type and id.
function gvOrder(nodes){const sorted=[...nodes].sort((a,b)=>gvCmp(String(a.type),String(b.type))||gvCmp(a.id,b.id));const core=sorted.find(n=>n.type==="assistant_core")||sorted[0];return [core,...sorted.filter(n=>n!==core)];}
// No physics: the core sits at the centre, one concentric ring per type (a crowded type spills onto further rings).
function gvLayout(nodes){const groups=[];let cur=null;
for(const n of nodes.slice(1)){const t=String(n.type);if(!cur||cur.type!==t){cur={type:t,items:[]};groups.push(cur);}cur.items.push(n);}
const pos=new Map([[nodes[0].id,{x:0,y:0}]]),r0=120,step=46,gap=34;let k=0,last=r0;
for(const g of groups){for(let i=0;i<g.items.length;){const r=r0+k*step,cap=Math.max(6,Math.floor(2*Math.PI*r/gap)),part=g.items.slice(i,i+cap),off=k*2.399963;
part.forEach((n,j)=>{const a=off+2*Math.PI*j/part.length;pos.set(n.id,{x:r*Math.cos(a),y:r*Math.sin(a)});});last=r;i+=cap;k++;}}
return {pos,half:Math.max(220,last+70)};}
function gvAria(n){const full=gvShort(n.label||n.id,60),vis=gvShort(n.label||n.id,24);return (vis===full?full:vis+" "+full)+", tipo "+gvShort(n.type,40)+", stato "+gvShort(n.status,40)+(n.mock===true?", elemento di prova":"");}
function gvRenderLegend(g){const box=$("gvLegend");box.replaceChildren();
for(const [k,t] of [["ok","In funzione"],["warn","Attenzione"],["error","Errore"],["unknown","Sconosciuto"]])box.append(gvEl("span","gv-key gv-"+k,t));
const mock=g.nodes.filter(n=>n.mock===true).length+g.edges.filter(e=>e.mock===true).length;box.append(gvEl("span","gv-key gv-mock",mock+" elementi mock"));
const counts=new Map();for(const n of g.nodes){const t=gvShort(n.type,40);counts.set(t,(counts.get(t)||0)+1);}
for(const t of [...counts.keys()].sort(gvCmp))box.append(gvEl("span","pill",t+" ("+counts.get(t)+")"));}
function renderGraph(raw){const g=gvClean(raw);gvData=g;const box=$("gvCanvas"),list=$("gvList");box.replaceChildren();list.replaceChildren();gvRenderLegend(g);
if(!g.nodes.length){$("gvNote").textContent="";box.append(gvEl("div","empty","Il grafo non contiene ancora nodi."));gvSelected=null;gvShowDetails();return;}
const shown=gvOrder(g.nodes).slice(0,gvMaxNodes),lay=gvLayout(shown),size=lay.half*2;
const svg=gvSvg("svg",{class:"gv-svg"+(size>gvLabelMaxSize?" gv-big":""),viewBox:"0 0 "+size+" "+size,width:"100%",role:"group","aria-label":"Grafo dei nodi dell'assistente"});
const edgeLayer=gvSvg("g",{class:"gv-edges"});let drawn=0,hiddenEdges=0;
for(const e of g.edges){const a=lay.pos.get(e.source),b=lay.pos.get(e.target);if(!a||!b||drawn>=gvMaxEdges){hiddenEdges++;continue;}
const line=gvSvg("line",{class:"gv-edge"+(e.mock===true?" gv-mock":""),x1:lay.half+a.x,y1:lay.half+a.y,x2:lay.half+b.x,y2:lay.half+b.y});
line.append(gvSvg("title",{},gvShort(e.type,40)+": "+gvShort(e.source,60)+" → "+gvShort(e.target,60)));edgeLayer.append(line);drawn++;}
const nodeLayer=gvSvg("g",{class:"gv-nodes"});
shown.forEach((n,i)=>{const p=lay.pos.get(n.id),x=lay.half+p.x,y=lay.half+p.y,r=i===0?16:9,mock=n.mock===true;
const grp=gvSvg("g",{class:"gv-node gv-"+gvStatusOf(n)+(mock?" gv-mock":"")+(n.id===gvSelected?" gv-sel":""),tabindex:"0",role:"button","aria-label":gvAria(n),"data-id":n.id});
grp.append(gvSvg("circle",{cx:x,cy:y,r}),gvSvg("text",{class:"gv-label",x,y:y+r+13},gvShort(n.label||n.id,24)));
if(mock)grp.append(gvSvg("text",{class:"gv-badge",x,y:y-r-4},"mock"));
grp.append(gvSvg("title",{},gvShort(n.label||n.id,200)));
grp.addEventListener("click",()=>gvSelect(n.id));
grp.addEventListener("keydown",ev=>{if(ev.key==="Enter"||ev.key===" "){ev.preventDefault();gvSelect(n.id);}});
nodeLayer.append(grp);
const li=gvEl("li");const b=gvEl("button",null,gvShort(n.label||n.id,60)+" ("+gvShort(n.type,40)+") - "+gvShort(n.status,40)+(mock?" - mock":""));b.type="button";b.addEventListener("click",()=>gvSelect(n.id));li.append(b);list.append(li);});
svg.append(edgeLayer,nodeLayer);box.append(svg);
const notes=[];if(g.nodes.length>shown.length)notes.push("+"+(g.nodes.length-shown.length)+" nodi non mostrati");if(hiddenEdges>0)notes.push("+"+hiddenEdges+" collegamenti non mostrati");$("gvNote").textContent=notes.join(" · ");
gvShowDetails();}
function gvSelect(id){gvSelected=id;gvShowDetails();}
function gvMetric(v){if(v===null||v===undefined)return "n/d";if(typeof v==="object"){try{return gvShort(JSON.stringify(v),200);}catch{return "n/d";}}return gvShort(v,200);}
function gvField(box,label,value){if(value===null||value===undefined||value==="")return;const row=gvEl("div","gv-field");row.append(gvEl("b",null,label+": "),gvEl("span",null,gvShort(value,500)));box.append(row);}
// Fills the details box for the selected node (kept across reloads while the node still exists) and marks it in the graph.
function gvShowDetails(){const box=$("gvDetails");box.replaceChildren();const n=gvData&&gvSelected!==null?gvData.nodes.find(x=>x.id===gvSelected):null;
for(const el of document.querySelectorAll("#gvCanvas .gv-node"))el.classList.toggle("gv-sel",!!n&&el.getAttribute("data-id")===n.id);
if(!n){gvSelected=null;box.classList.add("hidden");return;}
box.append(gvEl("h3",null,"Dettagli del nodo"));
for(const [k,v] of [["Identificativo",n.id],["Tipo",n.type],["Etichetta",n.label],["Proprietario",n.owner],["Stato",n.status],["Livello di rischio",n.risk_level],["Modalità di autonomia",n.autonomy_mode],["Riferimento configurazione",n.config_ref],["Riferimento permessi",n.permissions_ref],["Riferimento runtime",n.runtime_ref],["Elemento di prova (mock)",n.mock===true?"sì":"no"]])gvField(box,k,v);
const metrics=n.metrics&&typeof n.metrics==="object"?Object.entries(n.metrics):[];
if(metrics.length){box.append(gvEl("h4",null,"Metriche"));for(const [k,v] of metrics.slice(0,20))gvField(box,gvShort(k,60),gvMetric(v));if(metrics.length>20)box.append(gvEl("span","help","+"+(metrics.length-20)+" metriche non mostrate"));}
const links=gvData.edges.filter(e=>e.source===n.id||e.target===n.id);
if(links.length){box.append(gvEl("h4",null,"Collegamenti"));for(const e of links.slice(0,20))box.append(gvEl("span","gv-field",(e.source===n.id?"verso ":"da ")+gvShort(e.source===n.id?e.target:e.source,80)+" ("+gvShort(e.type,40)+")"+(e.mock===true?" - mock":"")));if(links.length>20)box.append(gvEl("span","help","+"+(links.length-20)+" collegamenti non mostrati"));}
const close=gvEl("button",null,"Chiudi dettagli");close.type="button";close.addEventListener("click",()=>{gvSelected=null;gvShowDetails();});box.append(close);
box.classList.remove("hidden");}
// Errors are short Italian messages decided here: the response body is never echoed.
async function gvFetchGraph(token){let r;try{r=await fetch("/v1/assistant/graph",{headers:authHeaders(),credentials:"same-origin"});}catch{throw gvError("Servizio non raggiungibile.");}
if(r.status===401||r.status===403)throw gvError("Token non valido o accesso non autorizzato.");
if(!r.ok)throw gvError("Il servizio non ha restituito il grafo (errore "+r.status+").");
let g;try{g=await r.json();}catch{throw gvError("Risposta del grafo non riconosciuta.");}
if(!g||!Array.isArray(g.nodes)||!Array.isArray(g.edges))throw gvError("Risposta del grafo non riconosciuta.");return g;}
async function loadGraph(){gvPendingSince=0;const token=$("token").value.trim();if(!hasAuth()){gvSay("Inserisci il token del proprietario.","warn");return;}const seq=++gvSeq;
try{const g=await gvFetchGraph(token);if(seq!==gvSeq)return;renderGraph(g);gvSay("","");$("gvUpdated").textContent="aggiornato "+new Date().toLocaleTimeString("it-IT");}
catch(e){if(seq!==gvSeq)return;gvSay(e&&e.gv?e.message:"Impossibile mostrare il grafo.","bad");}}
// Live update: any event on /graph/events only says that something changed, so reload (debounced) and never trust its payload.
// Debounced by 1s, but never later than 5s after the first pending event, so a steady burst cannot starve the refresh.
function gvScheduleReload(){const now=Date.now();if(!gvPendingSince)gvPendingSince=now;clearTimeout(gvReloadTimer);gvReloadTimer=setTimeout(loadGraph,Math.max(0,Math.min(1000,gvPendingSince+5000-now)));}
function gvIsEvent(chunk){return /^(event|data):/m.test(chunk);}
function gvSleep(ms,signal){return new Promise(res=>{if(signal.aborted){res();return;}const t=setTimeout(()=>{signal.removeEventListener("abort",done);res();},ms);function done(){clearTimeout(t);res();}signal.addEventListener("abort",done,{once:true});});}
async function gvRunStream(ctl,token){let delay=2000;
while(!ctl.signal.aborted){
try{const res=await fetch("/v1/assistant/graph/events",{headers:authHeaders(),credentials:"same-origin",signal:ctl.signal});
if(res.status===401||res.status===403){gvSay("Token non valido o accesso non autorizzato.","bad");gvLive("non autorizzato");return;}
if(!res.ok||!res.body)throw new Error("stream");
gvLive("connesso");const reader=res.body.getReader(),decoder=new TextDecoder();let buffer="";
while(true){const {value,done}=await reader.read();if(done)break;buffer+=decoder.decode(value,{stream:true});const chunks=buffer.split("\n\n");buffer=chunks.pop();if(buffer.length>65536)buffer="";
if(chunks.some(gvIsEvent)){delay=2000;gvScheduleReload();}}}
catch{if(ctl.signal.aborted)return;}
gvLive("riconnessione…");await gvSleep(delay,ctl.signal);delay=Math.min(delay*2,30000);}}
function gvStopStream(){if(gvController)gvController.abort();gvController=null;gvStreamToken="";clearTimeout(gvReloadTimer);gvReloadTimer=null;gvPendingSince=0;}
// At most one stream, bound to the token it was opened with: a different token aborts it before a new one is opened.
function gvStartStream(){const token=$("token").value.trim();if(!hasAuth()||(gvController&&gvStreamToken===token))return;gvStopStream();const ctl=new AbortController();gvController=ctl;gvStreamToken=token;gvLive("connessione…");
gvRunStream(ctl,token).finally(()=>{if(gvController===ctl){gvController=null;gvStreamToken="";}});}
$("token").addEventListener("input",()=>{if(gvController&&$("token").value.trim()!==gvStreamToken){gvStopStream();gvLive("fermo");}});
$("gvReload").addEventListener("click",async()=>{await loadGraph();gvStartStream();});
""";
}
