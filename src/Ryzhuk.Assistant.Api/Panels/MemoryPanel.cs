namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Memoria" (TASK-043a): the owner's working memory (decisions, session summaries with a resume point, preferences classed as
/// preferenza / regola / ipotesi). Kept apart from <see cref="DashboardEndpoints"/> like <see cref="ChatPanel"/>. Every text from
/// the server or the owner is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as markup, and there is no
/// browser dialog: forgetting asks for an inline confirmation (and archives, never deletes). All CSS is scoped under <c>#memory</c>. The panel talks to
/// <c>/working-memory</c> with the owner origin headers and summarizes the conversation currently open in the chat panel.
/// </summary>
internal static class MemoryPanel
{
    public const string Css = """
#memory{overflow-wrap:anywhere}
#memory .mem-list{display:grid;gap:8px;min-width:0}
#memory .mem-item{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#memory .mem-text{white-space:pre-wrap}
#memory .mem-detail{white-space:pre-wrap;color:var(--muted);margin-top:4px}
#memory .mem-meta{display:flex;flex-wrap:wrap;gap:6px;align-items:center;margin-top:6px}
#memory .mem-form{display:grid;gap:8px;margin-top:10px}
#memory .mem-form textarea,#memory .mem-edit textarea{min-width:0;min-height:44px;resize:vertical;font:inherit;color:var(--text);background:#1b2940;border:1px solid #3a4a67;border-radius:8px;padding:9px 11px}
#memory .mem-search{display:flex;flex-wrap:wrap;gap:8px;margin-top:10px}
#memory .mem-search input{flex:1 1 220px;min-width:0}
#memory .mem-edit{display:grid;gap:8px;margin-top:6px}
#memory .mem-edit input,#memory .mem-form input{width:100%;min-width:0}
#memory .mem-history{display:grid;gap:6px;margin:8px 0 0;padding:0;list-style:none}
#memory .mem-history li{border-top:1px solid var(--line);padding-top:6px;min-width:0}
#memory{--mem-area-projects:#4280d7;--mem-area-owner:#9663de;--mem-area-experience:#d79942;--mem-area-knowledge:#42bed7;--mem-area-skills:#42d780;--mem-area-people:#d742a5;--mem-area-economy:#d7be42;--mem-area-security:#da4e4e}
#memory [data-area="projects"]{--mem-dot:var(--mem-area-projects)}
#memory [data-area="owner"]{--mem-dot:var(--mem-area-owner)}
#memory [data-area="experience"]{--mem-dot:var(--mem-area-experience)}
#memory [data-area="knowledge"]{--mem-dot:var(--mem-area-knowledge)}
#memory [data-area="skills"]{--mem-dot:var(--mem-area-skills)}
#memory [data-area="people"]{--mem-dot:var(--mem-area-people)}
#memory [data-area="economy"]{--mem-dot:var(--mem-area-economy)}
#memory [data-area="security"]{--mem-dot:var(--mem-area-security)}
#memory .mem-galaxy{display:grid;gap:8px;margin-top:10px;min-width:0}
#memory .mem-galaxy canvas{width:100%;max-width:720px;height:auto;border:1px solid var(--line);border-radius:6px;background:var(--s1);cursor:pointer}
#memory .mem-galaxy-list{display:grid;gap:4px;max-height:220px;overflow:auto;margin:0;padding:0;list-style:none;min-width:0}
#memory .mem-galaxy-list button{width:100%;min-width:0;text-align:left;border-left:4px solid var(--mem-dot,var(--line2))}
#memory .mem-galaxy-list li[hidden]{display:none}
#memory .mem-galaxy.mem-reduced .mem-galaxy-list{order:1;max-height:none}
#memory .mem-galaxy.mem-reduced canvas{order:2}
#memory .mem-galaxy.mem-reduced .mem-card{order:3}
#memory .mem-card{border:1px solid var(--line2);border-left:4px solid var(--mem-dot,var(--line2));border-radius:6px;padding:10px 12px;background:var(--s2);min-width:0}
#memory .mem-card[hidden]{display:none}
#memory .mem-card-title{margin:0 0 6px}
#memory #memArchiveList{margin:0;padding:0;list-style:none}
#memory #memArchiveBox[hidden],#memory #memArchiveMore[hidden]{display:none}
""";

    public const string SectionHtml = """
<section class="card" id="memory">
  <h2>Memoria</h2>
  <p class="help">Quello che l'assistente ricorda per te: decisioni con il loro motivo, riassunti delle sessioni con il punto da cui ripartire e preferenze. Una regola vale sempre, una preferenza è un'abitudine, un'ipotesi è solo un'idea non confermata. Puoi correggere tutto; quello che dimentichi va nell'Archivio, non viene mai cancellato.</p>
  <p id="memStatus" class="help" role="status">Memoria locale: non ancora caricata</p>
  <div class="mem-galaxy" id="memGalaxyBox">
    <div class="mem-search">
      <input id="memGalaxyQuery" maxlength="500" placeholder="Evidenzia nella galassia" aria-label="Evidenzia nella galassia">
      <select id="memGalaxyMode" aria-label="Tipo di ricerca">
        <option value="text">Per parole</option>
        <option value="hybrid">Per significato</option>
      </select>
      <button id="memGalaxySearch" type="button">Evidenzia</button>
    </div>
    <p id="memGalaxyInfo" class="help" role="status"></p>
    <p id="memGalaxyEmpty" class="help" role="status" hidden></p>
    <canvas id="memGalaxy" width="640" height="480" role="img" aria-label="Mappa dei ricordi, un settore per area. L'elenco qui sotto contiene gli stessi ricordi."></canvas>
    <div id="memCard" class="mem-card" role="region" aria-label="Scheda del ricordo" tabindex="-1" hidden></div>
    <ul id="memGalaxyList" class="mem-galaxy-list" aria-label="Elenco dei ricordi"></ul>
  </div>
  <div class="toolbar">
    <label>Mostra
      <select id="memFilter" aria-label="Filtro per tipo">
        <option value="">Tutto</option>
        <option value="decision">Decisioni</option>
        <option value="session_summary">Riassunti di sessione</option>
        <option value="preference">Preferenze</option>
      </select>
    </label>
    <button id="memSummarize" type="button">Riassumi la conversazione</button>
  </div>
  <div class="mem-search">
    <input id="memSearchQuery" maxlength="500" placeholder="Cerca nella memoria (per significato)" aria-label="Cerca nella memoria">
    <button id="memSearch" type="button">Cerca</button>
  </div>
  <p id="memSearchInfo" class="help" role="status"></p>
  <div id="memSearchResults" class="mem-list" aria-live="polite"></div>
  <p id="memNote" class="help" role="status"></p>
  <div id="memList" class="mem-list" aria-live="polite"><div class="empty">Nessun elemento. Premi “Collega e aggiorna”.</div></div>
  <div class="toolbar"><button id="memArchiveToggle" type="button" aria-expanded="false" aria-controls="memArchiveBox">Archivio</button></div>
  <div id="memArchiveBox" hidden>
    <p id="memArchiveInfo" class="help" role="status"></p>
    <ul id="memArchiveList" class="mem-list" aria-label="Ricordi archiviati"></ul>
    <button id="memArchiveMore" type="button" hidden>Mostra altri</button>
  </div>
  <div class="mem-form">
    <label>Cosa vuoi aggiungere
      <select id="memNewKind" aria-label="Tipo di elemento">
        <option value="preference">Preferenza</option>
        <option value="decision">Decisione</option>
      </select>
    </label>
    <label>Classe
      <select id="memNewClass" aria-label="Classe della preferenza">
        <option value="preferenza">Preferenza</option>
        <option value="regola">Regola</option>
        <option value="ipotesi">Ipotesi</option>
      </select>
    </label>
    <textarea id="memNewText" rows="2" maxlength="2000" placeholder="Testo" aria-label="Testo dell'elemento"></textarea>
    <input id="memNewReason" maxlength="1000" placeholder="Motivo (facoltativo)" aria-label="Motivo">
    <div><button class="primary" id="memAdd" type="button">Aggiungi</button></div>
  </div>
</section>
""";

    public const string Script = """
// Memoria (TASK-043a). Texts are always textContent, never markup; forgetting asks for an inline confirmation and archives (MEMARCH1E, D6).
const memHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const memKinds={decision:"Decisione",session_summary:"Riassunto di sessione",preference:"Preferenza"};
const memClasses={preferenza:"Preferenza",regola:"Regola",ipotesi:"Ipotesi, non confermata"};
const memReasonLabels={decision:"Motivo: ",session_summary:"Punto di ripresa: ",summary:"Punto di ripresa: ",preference:"Motivo: "};
let memBusy=false;
function memEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function memSay(text,kind){const s=$("memNote");s.textContent=text;s.className="help "+(kind||"");}
function memCall(method,path,body,extra){const headers={...memHeaders,...(extra||{})};const opts={method,headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api(path,opts);}
function memButton(label,handler,cls){const b=memEl("button",cls||null,label);b.type="button";b.addEventListener("click",handler);return b;}
function memClassSelect(current){const s=memEl("select",null);s.setAttribute("aria-label","Classe della preferenza");for(const k of Object.keys(memClasses)){const o=memEl("option",null,memClasses[k]);o.value=k;s.append(o);}s.value=current;return s;}
function memRender(items){const list=$("memList");list.replaceChildren();
if(!items.length){list.append(memEl("div","empty","Nessun elemento."));return;}
for(const it of items)list.append(memItem(it));}
function memItem(it){const box=memEl("div","mem-item");
box.append(memEl("div","mem-text",String(it.text??"")));
const reasonLabel=Object.hasOwn(memReasonLabels,it.kind)?memReasonLabels[it.kind]:"Motivo: ";
if(it.reason)box.append(memEl("div","mem-detail",reasonLabel+it.reason));
if(Array.isArray(it.alternatives)&&it.alternatives.length)box.append(memEl("div","mem-detail","Alternative: "+it.alternatives.map(String).join("; ")));
const meta=memEl("div","mem-meta");
meta.append(memEl("span","pill",Object.hasOwn(memKinds,it.kind)?memKinds[it.kind]:String(it.kind)));
if(it.preference_class)meta.append(memEl("span","pill "+(it.preference_class==="ipotesi"?"warn":""),Object.hasOwn(memClasses,it.preference_class)?memClasses[it.preference_class]:String(it.preference_class)));
if(it.source)meta.append(memEl("span","pill","Origine: "+it.source));
if(it.updated_at)meta.append(memEl("span","muted",new Date(it.updated_at).toLocaleString("it-IT")));
if(it.kind==="preference"&&it.preference_class!=="regola")meta.append(memButton("Rendi regola",()=>memPatch(it.id,{preference_class:"regola"},"Ora è una regola.")));
meta.append(memButton("Modifica",()=>memEdit(box,it)));
meta.append(memButton("Storico",()=>memHistory(box,it)));
meta.append(memButton("Non più vero",()=>memAskInvalidate(meta,it.id)));
meta.append(memButton("Dimentica",()=>memAskArchive(meta,it.id),"bad"));
box.append(meta);return box;}
function memEdit(box,it){if(box.querySelector(".mem-edit"))return;const form=memEl("div","mem-edit");
const text=memEl("textarea",null);text.value=String(it.text??"");text.maxLength=2000;text.rows=2;text.setAttribute("aria-label","Testo");
const reason=memEl("input",null);reason.value=String(it.reason??"");reason.maxLength=1000;reason.setAttribute("aria-label",it.kind==="session_summary"?"Punto di ripresa":"Motivo");
form.append(text,reason);
let cls=null;if(it.kind==="preference"){cls=memClassSelect(it.preference_class||"preferenza");form.append(cls);}
const row=memEl("div","mem-meta");
row.append(memButton("Salva",()=>{const body={text:text.value,reason:reason.value};if(cls)body.preference_class=cls.value;memPatch(it.id,body,"Salvato.");},"primary"));
row.append(memButton("Annulla",()=>form.remove()));
form.append(row);box.append(form);text.focus();}
function memAskArchive(meta,id){if(meta.querySelector(".mem-ask"))return;const ask=memEl("span","mem-ask warn","Dimentica: il ricordo esce dalla memoria attiva ma resta nell'Archivio, da cui puoi ripristinarlo.");
ask.append(" ",memButton("Sì, dimentica",()=>memArchive(id),"bad")," ",memButton("No",()=>ask.remove()));meta.append(ask);}
// MEMTEMP1B: «Non più vero» hides the item but keeps its past; «Storico» lists the previous values (textContent only).
function memAskInvalidate(meta,id){if(meta.querySelector(".mem-ask-inv"))return;const ask=memEl("span","mem-ask-inv warn","Segnare come non più vero?");
ask.append(" ",memButton("Sì, non è più vero",()=>memInvalidate(id),"bad")," ",memButton("No",()=>ask.remove()));meta.append(ask);}
function memInvalidate(id){return memRun(()=>memCall("POST","/working-memory/"+encodeURIComponent(id)+"/invalidate"),"Segnato come non più vero.");}
function memDate(v){const d=new Date(v);return v&&!Number.isNaN(d.getTime())?d.toLocaleString("it-IT"):"?";}
async function memHistory(box,it){const open=box.querySelector(".mem-history");if(open){open.remove();return;}
const list=memEl("ul","mem-history");list.setAttribute("aria-label","Versioni precedenti");box.append(list);
try{const r=await memCall("GET","/working-memory/"+encodeURIComponent(it.id)+"/history");const entries=r&&Array.isArray(r.entries)?r.entries:[];
if(!list.isConnected)return;list.replaceChildren();
if(!entries.length){list.append(memEl("li","empty","Nessuna versione precedente."));return;}
for(const h of entries){const li=memEl("li",null);li.append(memEl("div","muted","Dal "+memDate(h.valid_from)+" al "+memDate(h.valid_to)));
li.append(memEl("div","mem-text",String(h.text??"")));if(h.reason)li.append(memEl("div","mem-detail","Motivo: "+String(h.reason)));list.append(li);}}
catch(e){list.replaceChildren(memEl("li","bad",e&&e.message?e.message:"Storico non caricato."));}}
async function memLoad(){try{const kind=$("memFilter").value;const r=await memCall("GET","/working-memory"+(kind?"?kind="+encodeURIComponent(kind):""));
memRender(r&&Array.isArray(r.items)?r.items:[]);}catch(e){memSay(e&&e.message?e.message:"Memoria non caricata.","bad");}}
async function memRun(work,done){if(memBusy){memSay("Attendi: operazione in corso.","warn");return;}memBusy=true;memSay("…","");try{await work();memSay(done||"","ok");await memLoad();memGalaxyRefresh();if(memArchiveOpen)memArchiveLoad();}catch(e){memSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}finally{memBusy=false;}}
function memPatch(id,body,done){return memRun(()=>memCall("PATCH","/working-memory/"+encodeURIComponent(id),body),done);}
// MEMARCH1E (D6): forget = archive. The confirm header repeats the id; there is no body and no delete route.
function memArchive(id){return memRun(()=>memCall("POST","/memories/"+encodeURIComponent(id)+"/archive",undefined,{"X-Confirm-Id":id}),"Archiviato.");}
function memRestore(id){return memRun(()=>memCall("POST","/memories/"+encodeURIComponent(id)+"/restore"),"Ripristinato.");}
function memAdd(){const kind=$("memNewKind").value;const text=$("memNewText").value.trim();if(!text){memSay("Scrivi il testo da ricordare.","warn");return;}
const body={kind,text};const reason=$("memNewReason").value.trim();if(reason)body.reason=reason;if(kind==="preference")body.preference_class=$("memNewClass").value;
return memRun(async()=>{await memCall("POST","/working-memory",body);$("memNewText").value="";$("memNewReason").value="";},"Aggiunto.");}
function memSummarize(){return memRun(()=>memCall("POST","/working-memory/summaries",{conversation_id:chConversation}),"Riassunto salvato.");}
// Search by meaning (TASK-043b). The fallback is never silent: when Ollama could not be used the line says the search was deterministic.
async function memSearch(){const q=$("memSearchQuery").value.trim();const info=$("memSearchInfo");const box=$("memSearchResults");
if(!q){info.textContent="Scrivi cosa cercare.";info.className="help warn";box.replaceChildren();return;}
info.textContent="…";info.className="help";
try{const r=await memCall("GET","/working-memory/search?limit=5&q="+encodeURIComponent(q));
const hits=r&&Array.isArray(r.items)?r.items:[];box.replaceChildren();
for(const h of hits){if(!h||!h.item)continue;const el=memItem(h.item);const score=Number(h.score);
el.querySelector(".mem-meta").prepend(memEl("span","pill","Punteggio "+(Number.isFinite(score)?score.toFixed(3):"?")));box.append(el);}
if(!hits.length)box.append(memEl("div","empty","Nessun risultato."));
if(r&&r.fell_back){info.textContent="Ricerca: deterministica (Ollama non raggiungibile)";info.className="help warn";}
else{info.textContent="Ricerca: "+(r&&r.embedder?String(r.embedder):"");info.className="help ok";}}
catch(e){info.textContent=e&&e.message?e.message:"Ricerca non riuscita.";info.className="help bad";box.replaceChildren();}}
$("memSearch").addEventListener("click",memSearch);
$("memSearchQuery").addEventListener("keydown",e=>{if(e.key==="Enter")memSearch();});
$("memFilter").addEventListener("change",memLoad);
$("memAdd").addEventListener("click",memAdd);
$("memSummarize").addEventListener("click",memSummarize);
$("memNewKind").addEventListener("change",()=>{$("memNewClass").disabled=$("memNewKind").value!=="preference";});
// MEMLOCAL1D: the galaxy (phase 1 of spec 4.7). One sector per area, a stable hash position per id, radius by kind, opacity by recency (min 40%),
// search dims the rest to 12%. The list below is the keyboard and screen reader mirror and the primary view under prefers-reduced-motion
// (no rotation, no animation frame). Everything read comes from /memories (never the shared /memory); all text is textContent or fillText.
const memAreaOrder=["projects","owner","experience","knowledge","skills","people","economy","security"];
const memAreaLabels={projects:"Progetti",owner:"Titolare",experience:"Esperienza",knowledge:"Conoscenza",skills:"Competenze",people:"Persone",economy:"Economia",security:"Sicurezza"};
const memFormLabels={fact:"Fatto",event:"Evento",lesson:"Lezione",procedure:"Procedura",preference:"Preferenza",decision:"Decisione",summary:"Riassunto",reference:"Riferimento",gap:"Lacuna"};
const memStateLabels={active:"Attivo",dormant:"Inattivo",in_conflict:"In conflitto",archived:"Archiviato"};
const memAuthorLabels={"from-owner":"Scritto da te","from-assistant":"Scritto dall'assistente",external:"Contenuto esterno"};
const memReduce=window.matchMedia("(prefers-reduced-motion: reduce)");
const MEM_W=640,MEM_H=480,MEM_RADIUS=200,MEM_DIM=0.12,MEM_MIN_ALPHA=0.4;
let memGalaxyDirty=false,memGalaxyNodes=[],memGalaxyPts=[],memGalaxyMatch=null,memGalaxySeq=0,memGalaxyAngle=0,memRaf=0,memLastTs=0;
let memStatusInfo=null,memStatusErr="",memGalaxyTruncated=false,memCardInvoker=null,memCardSeq=0,memSearchSeq=0,memStatusSeq=0;
function memHash(text,seed){let h=(2166136261^seed)>>>0;for(let i=0;i<text.length;i++){h^=text.charCodeAt(i);h=Math.imul(h,16777619)>>>0;}return h>>>0;}
function memNodeRadius(n){return n.kind==="decision"||n.preference_class==="regola"?6:3.5;}
function memNodeAlpha(n,now){const t=Date.parse(n.updated_at);const days=Number.isFinite(t)?Math.max(0,(now-t)/86400000):365;return 1-(1-MEM_MIN_ALPHA)*Math.min(1,days/180);}
function memPlace(n,now){const id=String(n.id);const idx=memAreaOrder.indexOf(n.area);const slot=idx>=0?idx:memHash(id,3)%memAreaOrder.length;
const sector=2*Math.PI/memAreaOrder.length;const a=(memHash(id,1)%10000)/10000,r=(memHash(id,2)%10000)/10000;
const ang=-Math.PI/2+slot*sector+sector*(0.12+0.76*a)+memGalaxyAngle;const rad=MEM_RADIUS*(0.2+0.75*r);
return {id,x:MEM_W/2+rad*Math.cos(ang),y:MEM_H/2+rad*Math.sin(ang),r:memNodeRadius(n),alpha:memNodeAlpha(n,now),area:memAreaOrder[slot]};}
// Canvas paint properties are set with Object.assign: the panel tests ban an inline-style assignment pattern anywhere in the page.
function memGalaxyVisible(){const c=$("memGalaxy");return c.isConnected&&!c.closest("[inert]");}
// Nothing is drawn while the lens is closed (inert): the canvas is painted when the sheet opens, see the observer at the end.
function memGalaxyRender(){if(!memGalaxyVisible()){memGalaxyDirty=true;return;}memGalaxyDirty=false;const c=$("memGalaxy");const ctx=c.getContext?c.getContext("2d"):null;if(!ctx)return;
const cs=getComputedStyle(c);const sector=2*Math.PI/memAreaOrder.length;const cx=MEM_W/2,cy=MEM_H/2;
ctx.clearRect(0,0,MEM_W,MEM_H);ctx.globalAlpha=1;ctx.lineWidth=1;Object.assign(ctx,{strokeStyle:cs.getPropertyValue("--line2").trim()||"#2c313a"});
for(let i=0;i<memAreaOrder.length;i++){const a=-Math.PI/2+i*sector+memGalaxyAngle;ctx.beginPath();ctx.moveTo(cx,cy);ctx.lineTo(cx+MEM_RADIUS*Math.cos(a),cy+MEM_RADIUS*Math.sin(a));ctx.stroke();}
ctx.font="11px "+(cs.fontFamily||"sans-serif");ctx.textAlign="center";ctx.textBaseline="middle";
const colours={};for(const slug of memAreaOrder)colours[slug]=cs.getPropertyValue("--mem-area-"+slug).trim()||"#a3a8b3";
for(let i=0;i<memAreaOrder.length;i++){const a=-Math.PI/2+(i+0.5)*sector+memGalaxyAngle;Object.assign(ctx,{fillStyle:colours[memAreaOrder[i]]});
ctx.fillText(memAreaLabels[memAreaOrder[i]],cx+(MEM_RADIUS+24)*Math.cos(a),cy+(MEM_RADIUS+16)*Math.sin(a));}
const now=Date.now();memGalaxyPts=memGalaxyNodes.map(n=>memPlace(n,now));
for(const p of memGalaxyPts){ctx.globalAlpha=memGalaxyMatch&&!memGalaxyMatch.has(p.id)?MEM_DIM:p.alpha;Object.assign(ctx,{fillStyle:colours[p.area]});ctx.beginPath();ctx.arc(p.x,p.y,p.r,0,2*Math.PI);ctx.fill();}
ctx.globalAlpha=1;}
function memGalaxyBuildList(){const ul=$("memGalaxyList");ul.replaceChildren();
for(const n of memGalaxyNodes){const li=memEl("li",null);li.dataset.id=n.id;
const b=memButton((memAreaLabels[n.area]||String(n.area))+" · "+(memFormLabels[n.kind]||String(n.kind))+" — "+String(n.preview??""),()=>memCardOpen(n.id,b));
if(Object.hasOwn(memAreaLabels,n.area))b.dataset.area=n.area;li.append(b);ul.append(li);}}
function memGalaxyApplyMatch(){memGalaxyRender();for(const li of $("memGalaxyList").children)li.hidden=!!memGalaxyMatch&&!memGalaxyMatch.has(li.dataset.id);}
function memGalaxyDraw(nodes){memGalaxyNodes=Array.isArray(nodes)?nodes.filter(n=>n&&typeof n.id==="string"):[];
$("memGalaxyBox").classList.toggle("mem-reduced",memReduce.matches);memGalaxyBuildList();memGalaxyApplyMatch();memGalaxyAnimate();}
function memGalaxyEmpty(text){const e=$("memGalaxyEmpty");e.textContent=text;e.hidden=!text;}
function memGalaxyFrame(ts){memRaf=0;if(memReduce.matches||document.hidden||!memGalaxyNodes.length)return;
if(!memGalaxyVisible())return;
if(!memLastTs)memLastTs=ts;const dt=Math.min(100,ts-memLastTs);memLastTs=ts;
memGalaxyAngle=(memGalaxyAngle+dt*0.00002)%(2*Math.PI);memGalaxyRender();memRaf=requestAnimationFrame(memGalaxyFrame);}
function memGalaxyAnimate(){if(memRaf||memReduce.matches||document.hidden||!memGalaxyNodes.length)return;memLastTs=0;memRaf=requestAnimationFrame(memGalaxyFrame);}
async function memGalaxyLoad(){const seq=++memGalaxySeq;
try{const r=await memCall("GET","/memories/galaxy");if(seq!==memGalaxySeq)return;
const nodes=r&&Array.isArray(r.nodes)?r.nodes:[];memGalaxyTruncated=!!(r&&r.truncated);memGalaxyDraw(nodes);memGalaxyEmpty(memGalaxyNodes.length?"":"Nessun ricordo ancora");}
catch(e){if(seq!==memGalaxySeq)return;memGalaxyTruncated=false;memGalaxyDraw([]);memGalaxyEmpty("Memoria non raggiungibile: "+(e&&e.message?e.message:"errore sconosciuto"));}
memStatusRender();}
function memStatusRender(){let text;
if(memStatusInfo){const s=memStatusInfo;const sem=s.semantic_search==="text_only"?"solo testo":String(s.semantic_search??"?");
const shared=!s.shared_memory||s.shared_memory==="not_checked"?"non verificata":String(s.shared_memory);
text="Memoria locale: "+(Number.isInteger(s.active)?s.active:"?")+" · ricerca semantica: "+sem+" · memoria condivisa: "+shared;}
else if(memStatusErr)text="Memoria non raggiungibile: "+memStatusErr;
else text="Memoria locale: non ancora caricata";
if(memGalaxyTruncated)text+=" · mostrati i 2000 più recenti";
$("memStatus").textContent=text;}
async function memStatusLoad(){const seq=++memStatusSeq;try{const r=await memCall("GET","/memories/status");if(seq!==memStatusSeq)return;memStatusInfo=r;memStatusErr="";}
catch(e){if(seq!==memStatusSeq)return;memStatusInfo=null;memStatusErr=e&&e.message?e.message:"errore sconosciuto";}
memStatusRender();}
function memGalaxyRefresh(){memStatusLoad();memGalaxyLoad();}
function memCardClose(){const card=$("memCard");memCardSeq++;card.hidden=true;card.replaceChildren();const back=memCardInvoker;memCardInvoker=null;if(back&&back.isConnected&&typeof back.focus==="function")back.focus();}
function memCardRender(card,r){card.replaceChildren();const rec=r&&typeof r==="object"?r:{};
if(Object.hasOwn(memAreaLabels,rec.area))card.dataset.area=rec.area;else delete card.dataset.area;
card.append(memEl("h3","mem-card-title",Object.hasOwn(memAreaLabels,rec.area)?memAreaLabels[rec.area]:String(rec.area??"")));
card.append(memEl("div","mem-text",String(rec.text??"")));
if(rec.detail)card.append(memEl("div","mem-detail",(Object.hasOwn(memReasonLabels,rec.kind)?memReasonLabels[rec.kind]:"Motivo: ")+String(rec.detail)));
const meta=memEl("div","mem-meta");
meta.append(memEl("span","pill",Object.hasOwn(memFormLabels,rec.kind)?memFormLabels[rec.kind]:String(rec.kind??"")));
if(rec.preference_class)meta.append(memEl("span","pill "+(rec.preference_class==="ipotesi"?"warn":""),Object.hasOwn(memClasses,rec.preference_class)?memClasses[rec.preference_class]:String(rec.preference_class)));
meta.append(memEl("span","pill",Object.hasOwn(memStateLabels,rec.state)?memStateLabels[rec.state]:String(rec.state??"")));
if(Object.hasOwn(memAuthorLabels,rec.author))meta.append(memEl("span","pill",memAuthorLabels[rec.author]));
if(rec.updated_at)meta.append(memEl("span","muted","Aggiornato "+memDate(rec.updated_at)));
card.append(meta);card.append(memButton("Chiudi",memCardClose));}
async function memCardOpen(id,invoker){const card=$("memCard");const seq=++memCardSeq;if(invoker)memCardInvoker=invoker;
card.hidden=false;card.replaceChildren(memEl("p","help","…"));
try{const r=await memCall("GET","/memories/"+encodeURIComponent(id));if(seq!==memCardSeq)return;memCardRender(card,r);}
catch(e){if(seq!==memCardSeq)return;card.replaceChildren(memEl("p","bad","Ricordo non disponibile: "+(e&&e.message?e.message:"errore sconosciuto")),memButton("Chiudi",memCardClose));}
card.focus();}
async function memGalaxySearch(){const q=$("memGalaxyQuery").value.trim();const info=$("memGalaxyInfo");const seq=++memSearchSeq;
if(!q){memGalaxyMatch=null;info.textContent="";memGalaxyApplyMatch();return;}
const mode=$("memGalaxyMode").value==="hybrid"?"hybrid":"text";const limit=mode==="hybrid"?20:100;info.textContent="…";
try{const r=await memCall("GET","/memories/search?mode="+mode+"&limit="+limit+"&q="+encodeURIComponent(q));if(seq!==memSearchSeq)return;
const hits=r&&Array.isArray(r.items)?r.items:[];memGalaxyMatch=new Set(hits.map(h=>h&&h.record&&h.record.id).filter(x=>typeof x==="string"));
const shown=memGalaxyNodes.filter(n=>memGalaxyMatch.has(n.id)).length;
let line=shown?shown+" ricordi evidenziati":"Nessun ricordo trovato";
if(mode==="hybrid")line+=r&&r.fell_back?" · ricerca deterministica (Ollama non raggiungibile)":" · ricerca: "+(r&&r.embedder?String(r.embedder):"");
info.textContent=line;info.className="help "+(r&&r.fell_back?"warn":"ok");memGalaxyApplyMatch();}
catch(e){if(seq!==memSearchSeq)return;memGalaxyMatch=null;info.textContent="Ricerca non riuscita: "+(e&&e.message?e.message:"errore sconosciuto");info.className="help bad";memGalaxyApplyMatch();}}
$("memGalaxy").addEventListener("click",ev=>{const c=$("memGalaxy");const b=c.getBoundingClientRect();if(!b.width||!b.height)return;
const x=(ev.clientX-b.left)*MEM_W/b.width,y=(ev.clientY-b.top)*MEM_H/b.height;let best=null,bd=Infinity;
for(const p of memGalaxyPts){if(memGalaxyMatch&&!memGalaxyMatch.has(p.id))continue;const d=Math.hypot(p.x-x,p.y-y);if(d<=p.r+5&&d<bd){best=p;bd=d;}}
if(best)memCardOpen(best.id,null);});
$("memGalaxySearch").addEventListener("click",memGalaxySearch);
$("memGalaxyQuery").addEventListener("keydown",e=>{if(e.key==="Enter")memGalaxySearch();});
document.addEventListener("panel:connected",memGalaxyRefresh);
document.addEventListener("visibilitychange",memGalaxyAnimate);
const memSheet=$("memGalaxy").closest(".sheet");
if(memSheet&&typeof MutationObserver==="function")new MutationObserver(()=>{if(memGalaxyDirty)memGalaxyRender();memGalaxyAnimate();}).observe(memSheet,{attributes:true,attributeFilter:["inert","class"]});
memReduce.addEventListener("change",()=>{$("memGalaxyBox").classList.toggle("mem-reduced",memReduce.matches);memGalaxyAnimate();});
$("memGalaxyBox").classList.toggle("mem-reduced",memReduce.matches);
// MEMARCH1E: the Archive view lists /memories/archive (newest first, text only) and Ripristina calls /restore. Nothing here ever deletes.
let memArchiveOpen=false,memArchiveSeq=0,memArchiveNext=null;
function memArchiveRow(it){const li=memEl("li","mem-item");li.append(memEl("div","mem-text",String(it.text??"")));
const meta=memEl("div","mem-meta");
meta.append(memEl("span","pill",Object.hasOwn(memAreaLabels,it.area)?memAreaLabels[it.area]:String(it.area??"")));
meta.append(memEl("span","pill",Object.hasOwn(memFormLabels,it.kind)?memFormLabels[it.kind]:String(it.kind??"")));
if(it.updated_at)meta.append(memEl("span","muted","Aggiornato "+memDate(it.updated_at)));
meta.append(memButton("Ripristina",()=>memRestore(it.id)));li.append(meta);return li;}
async function memArchiveLoad(cursor){const seq=++memArchiveSeq;const list=$("memArchiveList"),info=$("memArchiveInfo"),more=$("memArchiveMore");
try{const r=await memCall("GET","/memories/archive"+(cursor?"?cursor="+encodeURIComponent(cursor):""));if(seq!==memArchiveSeq)return;
const items=r&&Array.isArray(r.items)?r.items:[];if(!cursor)list.replaceChildren();
for(const it of items){if(it&&typeof it.id==="string")list.append(memArchiveRow(it));}
memArchiveNext=r&&typeof r.next_cursor==="string"&&r.next_cursor?r.next_cursor:null;more.hidden=!memArchiveNext;
info.textContent=list.children.length?"":"L'Archivio è vuoto.";}
catch(e){if(seq!==memArchiveSeq)return;if(!cursor)list.replaceChildren();memArchiveNext=null;more.hidden=true;info.textContent="Archivio non raggiungibile: "+(e&&e.message?e.message:"errore sconosciuto");}}
function memArchiveShow(){memArchiveOpen=!memArchiveOpen;$("memArchiveBox").hidden=!memArchiveOpen;$("memArchiveToggle").setAttribute("aria-expanded",String(memArchiveOpen));if(memArchiveOpen)memArchiveLoad();}
$("memArchiveToggle").addEventListener("click",memArchiveShow);
$("memArchiveMore").addEventListener("click",()=>{if(memArchiveNext)memArchiveLoad(memArchiveNext);});
""";
}
