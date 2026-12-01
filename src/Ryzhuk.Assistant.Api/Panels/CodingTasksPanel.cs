namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Compiti di programmazione approvati" (TASK-003c step 11): the owner submits a prompt, approves the run, reviews the
/// patch in quarantine and asks for its adoption. Kept apart from <see cref="DashboardEndpoints"/> like
/// <see cref="RoadmapPanel"/>. Everything that comes from a task (error codes, result excerpt, tripwire findings, the
/// patch itself, the sensitive flags) is untrusted agent output: it is rendered with <c>createElement</c> and
/// <c>textContent</c> ONLY, never as markup. All CSS is scoped under <c>#codingtasks</c>.
/// </summary>
internal static class CodingTasksPanel
{
    public const string Css = """
#codingtasks{overflow-wrap:anywhere}
#codingtasks textarea{display:block;width:100%;min-height:96px;resize:vertical;font:inherit;color:var(--text);background:#1b2940;border:1px solid #3a4a67;border-radius:8px;padding:9px 11px}
#codingtasks .ct-form{display:grid;gap:10px;margin:8px 0 14px}
#codingtasks .ct-check{display:flex;gap:10px;align-items:flex-start}
#codingtasks .ct-check input{margin-top:4px;flex:0 0 auto}
#codingtasks .ct-risk{border:1px solid #6b5a22;background:#2a2614;border-radius:10px;padding:10px 12px;font-size:14px}
#codingtasks .ct-risk b{color:var(--warn)}
#codingtasks .ct-scroll{overflow-x:auto;max-width:100%;min-width:0}
#codingtasks .ct-table{border-collapse:collapse;width:100%;font-size:14px}
#codingtasks .ct-table th,#codingtasks .ct-table td{text-align:left;padding:8px 10px;border-bottom:1px solid var(--line);vertical-align:top}
#codingtasks .ct-table th{color:var(--muted);font-weight:600;white-space:nowrap}
#codingtasks .ct-state b{display:block}
#codingtasks .ct-note{display:block;color:var(--muted);font-size:13px}
#codingtasks .ct-flag{display:block;color:var(--warn);font-size:13.5px;font-weight:600}
#codingtasks .ct-block{display:block;color:var(--bad);font-size:13.5px;font-weight:700}
#codingtasks .ct-contract{display:block;font-size:13.5px;font-weight:600}
#codingtasks .ct-result{display:grid;gap:8px}
#codingtasks .ct-result h4{margin:0}
#codingtasks .ct-actions{display:flex;flex-wrap:wrap;gap:6px}
#codingtasks .ct-actions button{padding:6px 9px}
#codingtasks .ct-viewer{margin-top:14px;display:grid;gap:8px}
#codingtasks .ct-viewer pre{max-height:420px;overflow:auto;border:1px solid var(--line);border-radius:10px;padding:10px 12px;background:#0e1628}
#codingtasks code{font:13px/1.5 ui-monospace,Consolas,monospace}
""";

    public const string SectionHtml = """
<section class="card" id="codingtasks">
  <h2>Compiti di programmazione approvati</h2>
  <p class="help">Chiedi a Claude Code di modificare il codice dell'assistente in una copia isolata del repository. Nulla parte senza la tua approvazione e il risultato è solo una patch da rivedere: non viene applicata, né committata, né pubblicata.</p>
  <div class="ct-form">
    <label for="ctPrompt">Che cosa deve fare Claude Code</label>
    <textarea id="ctPrompt" maxlength="20000" placeholder="Descrivi il compito (da 1 a 20.000 caratteri)"></textarea>
    <div class="ct-check">
      <input type="checkbox" id="ctAllowBuildTest">
      <label for="ctAllowBuildTest">I controlli (build e test) girano nel container, mai sull'host: questa opzione non abilita comandi sull'host</label>
    </div>
    <p class="ct-risk"><b>Nota:</b> Claude non esegue build né test sul tuo PC. I controlli richiesti dal compito vengono eseguiti dopo, in un container isolato. La scelta resta parte di ciò che approvi.</p>
    <div class="toolbar"><button class="primary" id="ctSubmit" type="button">Invia per approvazione</button><button id="ctReload" type="button">Ricarica elenco</button></div>
  </div>
  <div class="ct-form">
    <label for="ctMergeTarget">Branch di destinazione per l'unione locale</label>
    <input type="text" id="ctMergeTarget" maxlength="200" autocomplete="off" spellcheck="false" placeholder="es. dev (non il branch attualmente aperto nel tuo checkout)">
    <p class="help">Un compito adottato si unisce solo in locale, solo con una seconda approvazione, e senza toccare i tuoi file: il branch di destinazione avanza con un commit di unione. Nulla viene inviato fuori dal PC.</p>
  </div>
  <p id="ctStatus" class="help" role="status"></p>
  <div id="ctList" class="ct-scroll"><div class="empty">Premi “Collega e aggiorna” per vedere i compiti.</div></div>
  <div id="ctViewer" class="ct-viewer hidden">
    <h3 id="ctViewerTitle"></h3>
    <p id="ctViewerNote" class="help"></p>
    <div id="ctResultBox" class="ct-result hidden"></div>
    <pre id="ctViewerText"></pre>
  </div>
</section>
""";

    public const string Script = """
// Coding tasks (TASK-003c). Every value from a task is untrusted text: createElement + textContent only, never markup.
const ctStates={pending_approval:["In attesa di approvazione","Nulla è stato eseguito."],queued:["In coda","Approvato, parte appena il compito precedente finisce."],preparing:["Preparazione clone","Copia isolata del repository in corso."],running:["In esecuzione","Claude Code lavora nel clone; puoi annullarlo."],collecting:["Raccolta risultato","Calcolo della patch."],quarantined:["In quarantena","La patch è pronta da rivedere; nulla è stato applicato."],promotion_pending:["Promozione in attesa","Serve la tua approvazione per preparare l'adozione."],adopted:["Patch pronta","Applicala tu con il comando mostrato, poi esegui build e test."],denied:["Negato","Nessuna esecuzione."],expired:["Scaduto","Nessuna esecuzione."],failed:["Fallito","Vedi il codice errore."],timed_out:["Tempo scaduto","Vedi il codice errore."],cancelled:["Annullato","Vedi il codice errore."],discarded:["Scartato","Clone e patch rimossi."]};
// Contract status of the development result (TASK-010): awaiting_approval is the alias of quarantined/promotion_pending.
const ctContract={awaiting_approval:"In attesa di approvazione",completed:"Completato",failed:"Fallito",cancelled:"Annullato"};
const ctCheckStates={passed:"Superato",failed:"Non superato",timed_out:"Tempo scaduto",denied:"Negato",unavailable:"Non disponibile",cancelled:"Annullato"};
const ctOwnerHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const ctOpen=["pending_approval","queued","preparing","running","collecting"];
const ctPatchStates=["quarantined","promotion_pending","adopted"];
let ctReloadTimer=null,ctBusy=false;
function ctEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function ctSay(text,kind){const s=$("ctStatus");s.textContent=text;s.className="help "+(kind||"");}
// Errors from the API are JSON { error, code, message }: show the message and the specific code, never raw markup.
function ctErrorText(e){const raw=e&&e.message?String(e.message):"Operazione non riuscita.";try{const b=JSON.parse(raw);if(b&&typeof b==="object"&&typeof b.message==="string")return b.message+(typeof b.code==="string"?" ("+b.code+")":"");}catch{}return raw;}
function ctPost(path,body){const headers={...ctOwnerHeaders};const opts={method:"POST",headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api(path,opts);}
function ctDuration(ms){if(typeof ms!=="number"||!Number.isFinite(ms)||ms<0)return "n/d";const s=Math.round(ms/1000);return s<60?s+" s":Math.floor(s/60)+" min "+(s%60)+" s";}
function ctCost(v){return typeof v==="number"?"circa $"+v.toLocaleString("it-IT",{minimumFractionDigits:2,maximumFractionDigits:2}):"n/d";}
function ctStateCell(t){const td=ctEl("td","ct-state");const st=Object.hasOwn(ctStates,t.status)?ctStates[t.status]:[String(t.status),""];td.append(ctEl("b",null,st[0]));if(st[1])td.append(ctEl("span","ct-note",st[1]));
if(t.contract_status)td.append(ctEl("span","ct-contract","Esito: "+(Object.hasOwn(ctContract,t.contract_status)?ctContract[t.contract_status]:String(t.contract_status))));
if(t.error_code)td.append(ctEl("span","ct-note","Codice errore: "+t.error_code));
if(Array.isArray(t.sensitive_flags)&&t.sensitive_flags.length)td.append(ctEl("span","ct-flag","Segnalazioni sensibili: "+t.sensitive_flags.join(", ")));
if(Array.isArray(t.prior_failures)&&t.prior_failures.length)td.append(ctEl("span","ct-note","Fallimenti precedenti in questo repository: "+t.prior_failures.map(f=>String(f.code)+" ("+String(f.attempts)+(f.attempts===1?" volta":" volte")+")").join(", ")));
if(t.promotion_blocked)td.append(ctEl("span","ct-block","Possibile manomissione dell'host: adozione bloccata"));
if(t.status==="adopted"){if(typeof t.commit_branch==="string"&&t.commit_branch){td.append(ctEl("span","ct-note","Branch: "+t.commit_branch+(typeof t.commit_sha==="string"?" · commit "+t.commit_sha.slice(0,12):"")+" (non unito: revisionalo e uniscilo tu, oppure chiedi l'unione locale)"));td.append(ctEl("code",null,"git merge "+t.commit_branch));}else td.append(ctEl("code",null,"git apply --index <cartella dati>\\quarantine\\coding-tasks\\"+t.id+"\\result.patch"));ctMergeNotes(td,t);}
return td;}
function ctMergeNotes(td,t){const st=typeof t.merge_state==="string"?t.merge_state:"none";const to=typeof t.merge_target==="string"?t.merge_target:"";
if(st==="pending_approval")td.append(ctEl("span","ct-note","Unione in attesa della tua approvazione: "+t.commit_branch+" in "+to+" (solo locale, nulla viene inviato)."));
else if(st==="merged")td.append(ctEl("span","ct-note","Unito in "+to+(typeof t.merge_commit_sha==="string"?" · commit "+t.merge_commit_sha.slice(0,12):"")+" (solo locale, nulla è stato inviato)."));
else if(st==="merge_conflict"){td.append(ctEl("span","ct-block","Conflitto nell'unione con "+to+": nessuna modifica fatta."));const paths=Array.isArray(t.merge_conflict_paths)?t.merge_conflict_paths:[];if(paths.length)td.append(ctEl("span","ct-note","File in conflitto: "+paths.join(", ")));}
else if(st==="failed")td.append(ctEl("span","ct-block","Unione non eseguita"+(to?" in "+to:"")+(typeof t.merge_error==="string"&&t.merge_error?" ("+t.merge_error+")":"")+": nessuna modifica fatta."));}
function ctButton(label,run,primary){const b=ctEl("button",primary?"primary":"",label);b.type="button";b.addEventListener("click",async()=>{if(ctBusy)return;ctBusy=true;try{await run();}catch(e){ctSay(ctErrorText(e),"bad");}finally{ctBusy=false;}});return b;}
function ctActions(t){const box=ctEl("div","ct-actions");const s=t.status;
if(s==="pending_approval"){box.append(ctButton("Approva esecuzione",()=>ctResolve(t.run_approval_id,"approve","Esecuzione approvata."),true),ctButton("Nega",()=>ctResolve(t.run_approval_id,"deny","Esecuzione negata.")));}
if(ctOpen.includes(s))box.append(ctButton("Annulla",()=>ctCancel(t.id)));
if(s==="quarantined")box.append(ctButton("Vedi patch",()=>ctShowPatch(t)),ctButton("Chiedi adozione",()=>ctPromote(t.id),true),ctButton("Scarta",()=>ctDiscard(t.id)));
if(s==="promotion_pending")box.append(ctButton("Vedi patch",()=>ctShowPatch(t)),ctButton("Approva adozione",()=>ctResolve(t.promotion_approval_id,"approve","Adozione approvata: la patch è un commit sul branch rz/<id> (non unito)."),true),ctButton("Nega",()=>ctResolve(t.promotion_approval_id,"deny","Adozione negata.")));
if(s==="adopted"){box.append(ctButton("Vedi patch",()=>ctShowPatch(t)));const ms=typeof t.merge_state==="string"?t.merge_state:"none";
if(ms==="pending_approval")box.append(ctButton("Approva unione",()=>ctApproveMerge(t.merge_approval_id),true),ctButton("Nega unione",()=>ctResolve(t.merge_approval_id,"deny","Unione negata.")));
else if(ms!=="merged"&&typeof t.commit_branch==="string"&&t.commit_branch)box.append(ctButton("Chiedi unione",()=>ctMerge(t.id),true));}
box.append(ctButton("Dettagli",()=>ctShowDetail(t)));
return box;}
function ctRow(t){const tr=ctEl("tr");if(typeof t.id==="string")tr.dataset.taskId=t.id;tr.append(ctStateCell(t),ctEl("td",null,ctDuration(t.duration_ms)),ctEl("td",null,ctCost(t.estimated_cost_usd)),ctEl("td",null,Number.isInteger(t.files_changed)?String(t.files_changed):"-"));const act=ctEl("td");act.append(ctActions(t));tr.append(act);return tr;}
function renderCodingTasks(items){const box=$("ctList");box.replaceChildren();if(!Array.isArray(items)||!items.length){box.append(ctEl("div","empty","Nessun compito ancora."));return;}
const table=ctEl("table","ct-table");const head=ctEl("tr");for(const h of ["Stato","Durata","Costo stimato","File cambiati","Azioni"])head.append(ctEl("th",null,h));const thead=ctEl("thead");thead.append(head);const body=ctEl("tbody");for(const t of items)body.append(ctRow(t));table.append(thead,body);box.append(table);}
async function loadCodingTasks(){try{renderCodingTasks(await api("/coding-tasks"));}catch(e){ctSay(ctErrorText(e),"bad");}}
async function ctResolve(approvalId,verb,done){if(typeof approvalId!=="string"||!approvalId)throw new Error("Approvazione non disponibile.");await api("/approvals/"+encodeURIComponent(approvalId)+"/"+verb,{method:"POST",headers:{...ctOwnerHeaders}});ctSay(done,"ok");await loadCodingTasks();}
async function ctMerge(id){const target=$("ctMergeTarget").value.trim();if(!target){ctSay("Scrivi il nome del branch di destinazione.","warn");return;}await ctPost("/coding-tasks/"+encodeURIComponent(id)+"/merge",{target_branch:target});ctSay("Unione calcolata senza conflitti: approvala dalla tabella per far avanzare "+target+" (solo locale).","ok");await loadCodingTasks();}
async function ctApproveMerge(approvalId){if(typeof approvalId!=="string"||!approvalId)throw new Error("Approvazione non disponibile.");const r=await api("/approvals/"+encodeURIComponent(approvalId)+"/approve",{method:"POST",headers:{...ctOwnerHeaders}});const res=r&&r.result;
if(res&&res.merged===true)ctSay("Unito in "+String(res.target)+" (solo locale, nulla è stato inviato).","ok");else ctSay("Unione non eseguita"+(res&&typeof res.code==="string"?" ("+res.code+")":"")+": nessuna modifica fatta.","bad");await loadCodingTasks();}
async function ctCancel(id){await ctPost("/coding-tasks/"+encodeURIComponent(id)+"/cancel");ctSay("Annullamento richiesto.","ok");await loadCodingTasks();}
async function ctPromote(id){await ctPost("/coding-tasks/"+encodeURIComponent(id)+"/promote");ctSay("Adozione richiesta: approvala dalla tabella per preparare la patch.","ok");await loadCodingTasks();}
async function ctDiscard(id){await ctPost("/coding-tasks/"+encodeURIComponent(id)+"/discard");ctSay("Compito scartato: clone e patch rimossi.","ok");ctHideViewer();await loadCodingTasks();}
function ctHideViewer(){$("ctViewer").classList.add("hidden");$("ctViewerText").textContent="";$("ctResultBox").replaceChildren();$("ctResultBox").classList.add("hidden");}
function ctShowViewer(title,note,text){$("ctViewerTitle").textContent=title;$("ctViewerNote").textContent=note;$("ctViewerText").textContent=text;$("ctResultBox").replaceChildren();$("ctResultBox").classList.add("hidden");$("ctViewer").classList.remove("hidden");}
// Blocking reasons in Italian, from the stored findings (untrusted text, shown with textContent only).
function ctReasons(findings){const out=[];if(typeof findings!=="string")return out;for(const raw of findings.split(",")){const f=raw.trim();if(!f)continue;const rest=f.slice(f.indexOf(":")+1);
if(f.startsWith("check_not_passed:"))out.push("Check non superato: "+rest);else if(f.startsWith("path_not_allowed:")||f.startsWith("path_forbidden:")||f.startsWith("path_violations_truncated:"))out.push("Path fuori ambito: "+f);else out.push("Tripwire: "+f);}return out;}
function ctChecksTable(checks){const wrap=ctEl("div","ct-scroll");const table=ctEl("table","ct-table");const head=ctEl("tr");for(const h of ["Check","Stato","Durata"])head.append(ctEl("th",null,h));const thead=ctEl("thead");thead.append(head);const body=ctEl("tbody");
for(const c of checks){const tr=ctEl("tr");tr.append(ctEl("td",null,String(c.check_id)),ctEl("td",null,Object.hasOwn(ctCheckStates,c.status)?ctCheckStates[c.status]:String(c.status)),ctEl("td",null,ctDuration(c.duration_ms)));body.append(tr);}table.append(thead,body);wrap.append(table);return wrap;}
function ctRenderResult(d){const box=$("ctResultBox");box.replaceChildren();const r=d.result;if(!r||typeof r!=="object"){box.classList.add("hidden");return;}
box.append(ctEl("h4",null,"Esito: "+(Object.hasOwn(ctContract,r.status)?ctContract[r.status]:String(r.status))));
if(d.promotion_blocked){const why=ctReasons(d.tripwire_findings);box.append(ctEl("span","ct-block","Adozione bloccata"+(why.length?"":": patch vuota o bloccata dall'host")));for(const w of why)box.append(ctEl("span","ct-block",w));}
if(r.failure&&typeof r.failure==="object")box.append(ctEl("span","ct-block","Motivo del fallimento: "+String(r.failure.code)+" - "+String(r.failure.message)));
if(Array.isArray(d.checks)&&d.checks.length)box.append(ctEl("h4",null,"Check richiesti"),ctChecksTable(d.checks));
box.classList.remove("hidden");}
// The patch is plain text for the owner to read: fetched as text (not parsed), shown in a pre element.
async function ctShowPatch(t){if(!hasAuth())throw new Error("Inserisci il token del proprietario.");const r=await fetch("/v1/assistant/coding-tasks/"+encodeURIComponent(t.id)+"/patch",{headers:authHeaders(),credentials:"same-origin"});const text=await r.text();if(!r.ok)throw new Error(r.status===401||r.status===403?"Token non valido o accesso non autorizzato.":text.slice(0,240)||("Errore HTTP "+r.status));ctShowViewer("Patch del compito "+t.id,"Solo testo da rivedere: non è stata applicata a nulla.",text);}
async function ctShowDetail(t){const d=(await api("/coding-tasks/"+encodeURIComponent(t.id))).task;const lim=d.limits||{};const lines=["Repository: "+d.repository_id+" (base "+String(d.base_sha||"").slice(0,12)+")","Fornitore: "+d.provider,"Durata: "+ctDuration(d.duration_ms),"Costo stimato: "+ctCost(d.estimated_cost_usd),"File cambiati: "+(Number.isInteger(d.files_changed)?d.files_changed:"-"),"Turni: "+(d.num_turns??"n/d")+" · token: "+(d.input_tokens??"n/d")+" in / "+(d.output_tokens??"n/d")+" out","Opzione build/test (nessun effetto sull'host; i controlli girano nel container): "+(lim.allow_build_test?"sì":"no"),"Hash approvato: "+d.resource_hash_prefix+"…"];
if(d.tripwire_findings)lines.push("Segnalazioni dell'host: "+d.tripwire_findings);
if(d.commit_branch)lines.push("Branch dell'adozione: "+d.commit_branch+(d.commit_sha?" (commit "+String(d.commit_sha).slice(0,12)+")":"")+" - non inviato");
if(d.merge_state&&d.merge_state!=="none")lines.push("Unione locale: "+d.merge_state+(d.merge_target?" in "+d.merge_target:"")+(d.merge_commit_sha?" (commit "+String(d.merge_commit_sha).slice(0,12)+")":"")+(d.merge_error?" - "+d.merge_error:""));
lines.push("","Estratto del risultato (testo non fidato):",d.result_excerpt||"(nessun estratto)");ctShowViewer("Compito "+d.id,"Il testo del prompt non viene mostrato qui.",lines.join("\n"));ctRenderResult(d);}
async function ctSubmit(){const prompt=$("ctPrompt").value;if(!prompt.trim()){ctSay("Scrivi che cosa deve fare Claude Code.","warn");return;}
const btn=$("ctSubmit");btn.disabled=true;try{const r=await ctPost("/coding-tasks",{prompt,allow_build_test:$("ctAllowBuildTest").checked});$("ctPrompt").value="";$("ctAllowBuildTest").checked=false;ctSay("Compito inviato"+(r&&r.approval_id?" (approvazione "+r.approval_id+")":"")+": approvalo dalla tabella per farlo partire.","ok");await loadCodingTasks();}catch(e){ctSay(ctErrorText(e),"bad");}finally{btn.disabled=false;}}
// A coding_task_changed event only says that something changed: reload the list (debounced), never trust the event payload for display.
function ctOnEvent(envelope){try{if(!envelope||envelope.type!=="rz.assistant.coding_task_changed"||!hasAuth())return;clearTimeout(ctReloadTimer);ctReloadTimer=setTimeout(loadCodingTasks,300);}catch{}}
$("ctSubmit").addEventListener("click",ctSubmit);
$("ctReload").addEventListener("click",async()=>{await loadCodingTasks();});
""";
}
