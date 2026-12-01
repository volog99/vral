namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Esecutori" (EXEC1a): who the assistant can hand work to (Ryzhuk OS, Claude Code, Codex, the Anthropic and OpenAI APIs), whether each is
/// available now and why not ("chiave mancante"), and what each has cost so far. READ ONLY: no control runs an executor or edits a key; keys
/// are set with the local CLI and never shown. Kept apart from <see cref="DashboardEndpoints"/> like <see cref="ResearchPanel"/>. Every text
/// from the server is rendered with <c>createElement</c> and <c>textContent</c> ONLY, never as markup; there is no inline handler. All CSS is
/// scoped under <c>#executors</c>. The panel talks to <c>/executors</c> with the owner origin headers.
/// </summary>
internal static class ExecutorsPanel
{
    public const string Css = """
#executors{overflow-wrap:anywhere}
#executors .ex-list{display:grid;gap:8px;min-width:0}
#executors .ex-item{border:1px solid var(--line);border-radius:12px;padding:9px 12px;min-width:0;background:#16213a}
#executors .ex-item.off{opacity:.8}
#executors .ex-meta{display:flex;flex-wrap:wrap;gap:6px;align-items:center}
""";

    public const string SectionHtml = """
<section class="card" id="executors">
  <h2>Esecutori</h2>
  <p class="help">A chi può essere affidato il lavoro vero: il modello locale decide, ricorda e verifica; il lavoro lo fa un esecutore scelto prima di iniziare. È solo una lettura: le chiavi dei servizi si impostano dalla riga di comando e non vengono mai mostrate.</p>
  <p id="exStatus" class="help" role="status"></p>
  <div id="exList" class="ex-list" aria-live="polite"><div class="empty">Premi “Collega e aggiorna”.</div></div>
  <h3>Risultati per tipo di lavoro</h3>
  <p class="help">Contano solo i risultati verificati: un lavoro riuscito è quello che hai accettato o che ha superato il controllo. L'ordine di prova si adatta al rapporto tra riusciti ed euro spesi; puoi fissarlo o escludere un esecutore dall'interfaccia di programmazione (PUT /executors/rules).</p>
  <div id="exStats" class="ex-list"><div class="empty">Nessun risultato verificato ancora.</div></div>
</section>
""";

    public const string Script = """
// Esecutori (EXEC1a). Read only: GET /v1/assistant/executors with the owner origin. Texts are always textContent, never markup.
const exHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const exKinds={gateway:"modello forte di Ryzhuk OS",coding_cli:"programmazione (abbonamento)",api:"servizio a consumo"};
const exCaps={code:"codice",research:"ricerca",writing:"scrittura",planning:"pianificazione",review:"revisione"};
function exEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function exSay(text,kind){const s=$("exStatus");s.textContent=text;s.className="help "+(kind||"");}
function exMoney(v){return Number(v||0).toLocaleString("it-IT",{minimumFractionDigits:2,maximumFractionDigits:4})+" €";}
function exRender(list){const box=$("exList");box.replaceChildren();if(!list.length){box.append(exEl("div","empty","Nessun esecutore registrato."));return;}
for(const x of list){const row=exEl("div","ex-item"+(x.is_available?"":" off"));const head=exEl("div","ex-meta");
head.append(exEl("span","label",x.display_name),exEl("span","pill "+(x.is_available?"ok":"warn"),x.is_available?"disponibile":"non disponibile"));
row.append(head);if(!x.is_available&&x.reason)row.append(exEl("div","muted",x.reason));
const caps=(x.capabilities||[]).map(c=>Object.hasOwn(exCaps,c)?exCaps[c]:c).join(", ");
row.append(exEl("div","help",(Object.hasOwn(exKinds,x.kind)?exKinds[x.kind]:"")+" · "+caps));
row.append(exEl("div","muted",x.run_count+" esecuzioni · costo via Esecutori "+exMoney(x.cost_to_date_eur)));box.append(row);}}
function exRenderStats(stats,rules){const box=$("exStats");box.replaceChildren();
for(const s of stats){const row=exEl("div","ex-item");const cap=Object.hasOwn(exCaps,s.capability)?exCaps[s.capability]:s.capability;
row.append(exEl("div","label",s.executor_id+" · "+cap));
row.append(exEl("div","muted",s.verified_successes+" riusciti su "+s.attempts+" tentativi · "+exMoney(s.cost_eur)+" · "+s.avg_latency_ms+" ms in media"));box.append(row);}
const excluded=rules&&Array.isArray(rules.excluded)?rules.excluded:[];
if(excluded.length)box.append(exEl("div","help","Esclusi da te: "+excluded.join(", ")));
if(!box.childElementCount)box.append(exEl("div","empty","Nessun risultato verificato ancora."));}
async function exLoad(){try{const data=await api("/executors",{headers:{...exHeaders}});exRender(Array.isArray(data.executors)?data.executors:[]);exRenderStats(Array.isArray(data.stats)?data.stats:[],data.rules);exSay("","");}
catch(e){exSay(e&&e.message?e.message:"Esecutori non caricati.","bad");}}
""";
}
