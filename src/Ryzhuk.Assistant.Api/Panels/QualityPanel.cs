namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Qualità" (QA1d): the last eval run, its per-category pass rate, the trend of the last runs and the failed case ids. READ ONLY: the data is
/// what <c>scripts\eval.ps1 -Publish</c> copied into the data dir; no control runs or edits anything. Kept apart from
/// <see cref="DashboardEndpoints"/> like <see cref="ExecutorsPanel"/>. Every text from the server is rendered with <c>createElement</c> and
/// <c>textContent</c> ONLY, never as markup, and there is no inline handler; the bars are plain elements whose CSS width is a clamped number.
/// All CSS is scoped under <c>#quality</c>. The panel talks to <c>/quality</c> with the owner origin headers.
/// </summary>
internal static class QualityPanel
{
    public const string Css = """
#quality{overflow-wrap:anywhere}
#quality .qa-list{display:grid;gap:6px;min-width:0}
#quality .qa-row{display:grid;grid-template-columns:minmax(0,9em) minmax(0,1fr) auto;gap:8px;align-items:center;min-width:0}
#quality .qa-track{height:10px;border-radius:5px;background:#16213a;border:1px solid var(--line);overflow:hidden;min-width:0}
#quality .qa-fill{height:100%;background:var(--ok)}
#quality .qa-fill.warn{background:var(--warn)}
#quality .qa-fill.bad{background:var(--bad)}
#quality .qa-ids{display:flex;flex-wrap:wrap;gap:6px}
""";

    public const string SectionHtml = """
<section class="card" id="quality">
  <h2>Qualità</h2>
  <p class="help">Come sta andando la valutazione automatica del lavoro dell'assistente: ultimo risultato, categorie e andamento delle ultime prove. È solo una lettura: i dati arrivano da <code>scripts\eval.ps1 -Publish</code>.</p>
  <p id="qaStatus" class="help" role="status"></p>
  <p id="qaLast" class="value">Premi “Collega e aggiorna”.</p>
  <p id="qaBase" class="help"></p>
  <h3>Categorie</h3>
  <div id="qaCats" class="qa-list" aria-live="polite"></div>
  <h3>Andamento</h3>
  <div id="qaTrend" class="qa-list" aria-live="polite"></div>
  <h3>Casi non superati</h3>
  <div id="qaFailed" class="qa-ids"></div>
  <h3>Casi proposti</h3>
  <p class="help">Sono i casi accettati da «Rivedi fallimenti»: restano in prova finché non superano 3 valutazioni verdi di fila. Vivono solo nella cartella dei dati dell'assistente e non vengono mai copiati nel repository in automatico. Per valutarli esegui <code>scripts\eval.ps1 -Proposed</code>.</p>
  <p id="qaProposedSummary" class="value"></p>
  <div id="qaProposed" class="qa-ids" aria-live="polite"></div>
  <h3>Rivedi fallimenti</h3>
  <p class="help">Ogni settimana (o quando premi il pulsante) l'assistente raggruppa i fallimenti degli ultimi sette giorni, scrive un breve riassunto in italiano e propone bozze di casi di valutazione. Non aggiunge nulla da solo: ogni bozza entra tra i casi solo se la accetti.</p>
  <div><button id="qaReview" type="button">Rivedi fallimenti</button></div>
  <p id="qaReviewSummary" class="help" role="status"></p>
  <div id="qaDrafts" class="qa-list" aria-live="polite"></div>
</section>
""";

    public const string Script = """
// Qualità (QA1d). Read only: GET /v1/assistant/quality with the owner origin. Texts are always textContent, never markup.
const qaHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
function qaEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function qaSay(text,kind){const s=$("qaStatus");s.textContent=text;s.className="help "+(kind||"");}
function qaPct(rate){const n=Number(rate);return Number.isFinite(n)?Math.max(0,Math.min(100,Math.round(n*100))):0;}
function qaTone(pct){return pct>=100?"":(pct>=80?"warn":"bad");}
function qaBar(rate){const pct=qaPct(rate);const track=qaEl("div","qa-track");const fill=qaEl("div","qa-fill "+qaTone(pct));fill.style.width=pct+"%";track.append(fill);return track;}
function qaDate(text){const d=new Date(text);return Number.isNaN(d.getTime())?"data sconosciuta":d.toLocaleString("it-IT");}
function qaRows(box,items,empty,label,value){box.replaceChildren();if(!items.length){box.append(qaEl("div","empty",empty));return;}
for(const x of items){const row=qaEl("div","qa-row");row.append(qaEl("span","label",label(x)),qaBar(x.pass_rate),qaEl("span","muted",value(x)));box.append(row);}}
function qaRender(data){const last=data&&data.last?data.last:null;const trend=Array.isArray(data&&data.trend)?data.trend:[];
const empty="Nessuna valutazione ancora: esegui scripts\\eval.ps1 -Publish";
if(!last){$("qaLast").textContent=empty;$("qaLast").className="value muted";}
else{const o=last.overall||{};$("qaLast").className="value";
$("qaLast").textContent="Ultima valutazione: "+o.passed+"/"+o.total+" ("+qaPct(o.pass_rate)+"%) k="+last.k+", "+qaDate(last.started_at);}
const b=data&&data.baseline?data.baseline:null;$("qaBase").textContent=b?"Riferimento salvato: "+b.passed+"/"+b.total:"";
qaRows($("qaCats"),last&&Array.isArray(last.categories)?last.categories:[],"Nessuna categoria.",c=>c.name,c=>c.passed+"/"+c.total+" ("+qaPct(c.pass_rate)+"%)");
qaRows($("qaTrend"),trend,"Nessuna prova registrata.",t=>qaDate(t.started_at),t=>t.passed+"/"+t.total);
const ids=$("qaFailed");ids.replaceChildren();const failed=last&&Array.isArray(last.failed_cases)?last.failed_cases:[];
if(!failed.length){ids.append(qaEl("div","empty",last?"Nessun caso fallito.":"—"));}
for(const f of failed){ids.append(qaEl("span","pill warn",f.id+" · "+f.category));}
qaProposedRender(data&&data.proposed?data.proposed:null);}
function qaProposedRender(p){const sum=$("qaProposedSummary"),box=$("qaProposed");box.replaceChildren();
if(!p||typeof p!=="object"){sum.textContent="Nessun caso proposto.";sum.className="value muted";return;}
sum.className="value";sum.textContent=p.passed+"/"+p.total+" superati, "+p.stable+" stabili, "+p.skipped+" saltati";
for(const c of Array.isArray(p.cases)?p.cases:[]){const n=Number(c.consecutive_passes);const streak=Number.isFinite(n)?Math.max(0,Math.min(3,n)):0;
const state=!c.passed?"non superato":(c.stable?"stabile":"in prova ("+streak+"/3)");
box.append(qaEl("span",!c.passed?"pill warn":(c.stable?"pill ok":"pill"),c.id+" · "+c.category+" · "+state));}}
function qaExpect(d){let t;try{t=JSON.stringify(d.expect);}catch(e){t=undefined;}if(typeof t!=="string")return "—";return t.length>300?t.slice(0,300)+"…":t;}
function qaDraftRow(review,d){const row=qaEl("div","qa-row");const mid=qaEl("div");mid.append(qaEl("div",null,d.input));
const exp=qaEl("div","muted");exp.append(qaEl("strong",null,"Risultato atteso: "),qaEl("code",null,qaExpect(d)));mid.append(exp);
row.append(qaEl("span","label",d.category),mid,qaEl("span","muted",d.status==="draft"?"":d.status));
if(d.status==="draft"){const ok=qaEl("button","primary","Accetta");ok.type="button";ok.addEventListener("click",()=>qaDecide(review.id,d.id,"accept"));
const no=qaEl("button",null,"Scarta");no.type="button";no.addEventListener("click",()=>qaDecide(review.id,d.id,"reject"));row.append(ok,no);}return row;}
function qaReviewRender(review){const box=$("qaDrafts");box.replaceChildren();$("qaReviewSummary").textContent=review?String(review.summary||""):"";
if(!review)return;const drafts=Array.isArray(review.drafts)?review.drafts:[];if(!drafts.length)box.append(qaEl("div","empty","Nessuna bozza proposta."));
for(const d of drafts)box.append(qaDraftRow(review,d));}
async function qaReviewLoad(){try{const r=await api("/failures/review",{headers:{...qaHeaders}});qaReviewRender(Array.isArray(r.reviews)&&r.reviews.length?r.reviews[0]:null);}catch(e){qaSay(e&&e.message?e.message:"Revisione non caricata.","bad");}}
async function qaReviewRun(){qaSay("Revisione in corso…","");try{const r=await api("/failures/review",{method:"POST",headers:{...qaHeaders}});qaReviewRender(r.review);qaSay("Revisione pronta.","ok");}catch(e){qaSay(e&&e.message?e.message:"Revisione non riuscita.","bad");}}
async function qaDecide(reviewId,draftId,verb){try{await api("/failures/review/"+encodeURIComponent(reviewId)+"/drafts/"+encodeURIComponent(draftId)+"/"+verb,{method:"POST",headers:{...qaHeaders}});await qaReviewLoad();qaSay(verb==="accept"?"Bozza accettata: è tra i casi proposti, diventa stabile dopo 3 valutazioni verdi di fila.":"Bozza scartata.","ok");}catch(e){qaSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}}
$("qaReview").addEventListener("click",qaReviewRun);
async function qaLoad(){try{const data=await api("/quality",{headers:{...qaHeaders}});qaRender(data);qaSay("","");await qaReviewLoad();}
catch(e){qaSay(e&&e.message?e.message:"Qualità non caricata.","bad");}}
""";
}
