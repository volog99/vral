namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Chat" (TASK-040a): the owner's single Italian conversation with the assistant. Kept apart from <see cref="DashboardEndpoints"/>
/// like <see cref="HealthPanel"/>. Every text from the server or the owner is rendered with <c>createElement</c> and
/// <c>textContent</c> ONLY, never as markup. All CSS is scoped under <c>#chat</c>. The conversation id is generated here
/// (random, not secret) and lives only in the page memory, like the token.
/// </summary>
internal static class ChatPanel
{
    public const string Css = """
#chat{overflow-wrap:anywhere;flex:1 1 0;min-height:0;margin:0;display:flex;flex-direction:column;gap:8px;padding:12px}
#chat h2{margin:0;font-size:15px}
#chat .ch-list{display:grid;align-content:start;gap:8px;flex:1 1 0;min-height:0;overflow:auto;padding:4px 0;min-width:0}
#chat .ch-msg{border:1px solid var(--line);border-radius:6px;padding:9px 12px;max-width:85%;min-width:0}
#chat .ch-msg.owner{justify-self:end;background:var(--s3)}
#chat .ch-msg.assistant{justify-self:start;background:var(--s2)}
#chat .ch-msg.system{justify-self:center;color:var(--warn);background:transparent}
#chat .ch-text{white-space:pre-wrap}
#chat .ch-meta{display:flex;flex-wrap:wrap;gap:6px;align-items:center;margin-top:6px}
#chat .ch-steps{margin:6px 0 0;padding-left:20px}
#chat .ch-prop{margin-top:8px;display:grid;gap:6px;border:1px solid var(--line2);border-radius:6px;background:var(--bg);padding:8px 10px}
#chat .ch-prop-head{display:flex;justify-content:space-between;gap:8px;align-items:baseline}
#chat .ch-prop-title{font-size:13px;font-weight:600}
#chat .ch-prop-state{font-family:var(--mono);font-size:12px;color:var(--dim)}
#chat .ch-prop-steps{margin:0;padding-left:20px}
#chat .ch-prop-more,#chat .ch-prop-repo,#chat .ch-prop-mission,#chat .ch-prop-help{font-size:12px;color:var(--dim)}
#chat .ch-prop-act{display:flex;gap:8px;align-items:center}
#chat #chStatus{margin:0}
#chat .ch-form{flex:none;display:flex;flex-wrap:wrap;gap:8px;align-items:flex-end;margin:0;border-top:1px solid var(--line);padding-top:8px}
#chat .ch-form textarea{flex:1 1 220px;min-width:0;min-height:44px;max-height:120px;resize:vertical;font:inherit;color:var(--text);background:var(--s2);border:1px solid var(--line2);border-radius:4px;padding:9px 11px}
#chat .ch-voice{display:flex;flex-wrap:wrap;gap:8px;align-items:center}
#chat .vc-talk{touch-action:none;user-select:none;-webkit-user-select:none}
#chat .vc-talk.live{background:#7a2a2a;border-color:#b55}
#chat .ch-hint{font-size:12px;color:var(--dim)}
#chat .ch-hint[hidden]{display:none}
#chat .ch-morning{flex:none;max-height:30vh;overflow:auto;display:grid;gap:6px;border:1px solid var(--line);border-radius:6px;background:var(--s2);padding:9px 12px}
#chat .ch-morning[hidden]{display:none}
#chat .ch-mo-head{display:flex;justify-content:space-between;gap:8px;align-items:baseline}
#chat .ch-mo-head h3{margin:0;font-size:13px}
#chat .ch-mo-time{font-family:var(--mono);font-size:12px;color:var(--dim)}
#chat .ch-mo-text{margin:0}
#chat .ch-mo-chips{display:flex;flex-wrap:wrap;gap:6px;align-items:center}
#chat .ch-mo-chips button{font-size:12px;padding:4px 10px}
#chat .ch-mo-src,#chat .ch-mo-plain,#chat .ch-mo-err{font-size:12px;color:var(--dim)}
#chat .ch-mo-err[hidden]{display:none}
#chat .ch-mo-foot{display:flex;flex-wrap:wrap;gap:8px;align-items:center}
#chat .ch-ctx{flex:none;margin:0;font-family:var(--mono);font-size:12px;color:var(--dim)}
@media (max-width:820px){#chat{flex:1 0 auto}#chat .ch-list{min-height:140px}}
#voce .vc-box,#profilo .prf-box{margin:0}
#voce .vc-row{display:flex;flex-wrap:wrap;gap:10px;align-items:center}
#voce .vc-switch{display:flex;gap:6px;align-items:center}
#profilo .prf-sum{display:grid;gap:2px;margin:6px 0}
#profilo .prf-form{display:grid;gap:8px;margin-top:8px;max-width:420px}
#profilo .prf-form label{display:grid;gap:3px}
""";

    public const string SectionHtml = """
<section class="card" id="chat">
  <h2>Chat</h2>
  <div id="chMorning" class="ch-morning" hidden>
    <div class="ch-mo-head"><h3>Mentre dormivi</h3><span id="chMoTime" class="ch-mo-time">—</span></div>
    <p id="chMoText" class="ch-text ch-mo-text" role="status"></p>
    <div id="chMoChips" class="ch-mo-chips"></div>
    <p id="chMoErr" class="ch-mo-err" role="status" hidden></p>
    <div class="ch-mo-foot"><span class="ch-mo-src">Fonte: riepilogo del mattino (sola lettura)</span><button id="chMoRefresh" type="button">Aggiorna</button><button id="chMoHide" type="button">Nascondi</button></div>
  </div>
  <div id="chList" class="ch-list" aria-live="polite"><div class="empty">Nessun messaggio. Scrivi qui sotto: una domanda, un ordine o un obiettivo.</div></div>
  <p id="chStatus" class="help" role="status"></p>
  <div class="ch-form">
    <textarea id="chInput" rows="2" maxlength="4000" placeholder="Scrivi un messaggio" aria-label="Messaggio per l'assistente"></textarea>
    <button class="primary" id="chSend" type="button">Invia</button>
    <button id="chNew" type="button">Nuova conversazione</button>
    <div class="ch-voice">
      <button class="vc-talk" id="vcTalk" type="button" title="Accendi il microfono in Sistema · Voce" disabled>Tieni premuto per parlare</button>
      <span class="ch-hint" id="vcHint">Accendi il microfono in Sistema · Voce</span>
      <span class="pill" id="vcState" role="status">Inattivo</span>
    </div>
  </div>
  <p class="ch-ctx">Modello: <span id="chModel">non rilevato</span> · contesto: tutto</p>
</section>
""";

    public const string VoiceHtml = """
<section class="card" id="voce">
  <h2>Voce</h2>
  <div class="vc-box" id="vcBox">
    <p class="help">Il microfono è spento finché non lo accendi tu. Con il microfono acceso, nel Filo tieni premuto il pulsante, parla, poi rilascia: la tua voce viene trascritta e inviata alla chat come un messaggio.</p>
    <div class="vc-row">
      <label class="vc-switch"><input type="checkbox" id="vcMic" aria-label="Microfono"><span>Microfono</span></label>
    </div>
    <p id="vcStatus" class="help" role="status"></p>
  </div>
</section>
""";

    public const string ProfileHtml = """
<section class="card" id="profilo">
  <h2>Profilo</h2>
  <div class="prf-box" id="prfBox">
    <p class="help">Come si presenta l'assistente: cambia solo lo stile delle risposte. Le tue regole valgono sempre più del profilo. Una proposta non è in uso finché non la accetti o la modifichi tu.</p>
    <p><span class="pill" id="prfState" role="status">Non caricato</span></p>
    <h4>In uso</h4>
    <div class="prf-sum" id="prfSummary"></div>
    <h4>Proposta dell'assistente</h4>
    <div class="prf-sum" id="prfProposal"></div>
    <button class="primary" id="prfAccept" type="button" hidden>Accetta proposta</button>
    <div class="prf-form">
      <label><span>Nome (1-40 caratteri)</span><input id="prfName" type="text" maxlength="40" autocomplete="off"></label>
      <label><span>Come ti dà del</span><select id="prfAddress"><option value="tu">tu</option><option value="lei">lei</option></select></label>
      <label><span>Tono</span><select id="prfTone"><option value="cordiale">cordiale</option><option value="formale">formale</option><option value="diretto">diretto</option></select></label>
      <label><span>Stile</span><select id="prfStyle"><option value="breve">breve</option><option value="equilibrato">equilibrato</option><option value="dettagliato">dettagliato</option></select></label>
      <label><span>Tratti (fino a 5, separati da punto e virgola)</span><input id="prfTraits" type="text" autocomplete="off"></label>
      <button id="prfSave" type="button">Salva profilo</button>
    </div>
    <p id="prfMsg" class="help" role="status"></p>
  </div>
</section>
""";

    public const string Script = """
// Chat (TASK-040a). Texts are always textContent, never markup.
const chOwnerHeaders={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
const chEmpty="Nessun messaggio. Scrivi qui sotto: una domanda, un ordine o un obiettivo.";
const chIntents={domanda:"Domanda",ordine:"Ordine",obiettivo:"Obiettivo"};
let chConversation=chNewId(),chBusy=false;
function chNewId(){const b=new Uint8Array(16);crypto.getRandomValues(b);return "chat-"+Array.from(b,x=>x.toString(16).padStart(2,"0")).join("");}
function chEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}
function chSay(text,kind){const s=$("chStatus");s.textContent=text;s.className="help "+(kind||"");}
function chPost(path,body){const headers={...chOwnerHeaders};const opts={method:"POST",headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api(path,opts);}
const chPropStates={awaiting_owner_confirmation:"aspetta te",confirming:"in conferma",confirmed:"confermato"},chPropMaxSteps=12;
function chPropState(d){if(d.missionId)return "confirmed";if(d.status===undefined)return "awaiting_owner_confirmation";return typeof d.status==="string"&&Object.hasOwn(chPropStates,d.status)?d.status:"unknown";}
function chPropFill(card){const d=card.chData,state=chPropState(d);const head=chEl("div","ch-prop-head");head.append(chEl("span","ch-prop-title","Piano da confermare"),chEl("span","ch-prop-state",state==="unknown"?"stato sconosciuto":chPropStates[state]));
const parts=[head];const steps=Array.isArray(d.steps)?d.steps:[];
if(steps.length){const ol=chEl("ol","ch-prop-steps");for(const s of steps.slice(0,chPropMaxSteps))ol.append(chEl("li",null,String(s)));parts.push(ol);
if(steps.length>chPropMaxSteps){const n=steps.length-chPropMaxSteps;parts.push(chEl("div","ch-prop-more",n===1?"e un altro passo":"e altri "+n+" passi"));}}
if(d.repository)parts.push(chEl("div","ch-prop-repo","Repository: "+d.repository));
if(d.missionId)parts.push(chEl("div","ch-prop-mission","Missione "+d.missionId));
if(state==="awaiting_owner_confirmation"){parts.push(chEl("div","ch-prop-help","Conferma crea una missione con questi passi. Nulla parte prima."));
const act=chEl("div","ch-prop-act");const b=chEl("button","primary",d.busy?"Confermo…":"Conferma");b.type="button";b.disabled=d.busy;b.addEventListener("click",()=>chConfirm(card));act.append(b);parts.push(act);}
card.replaceChildren(...parts);}
function chPush(role,text,extra){const list=$("chList");const empty=list.querySelector(".empty");if(empty)empty.remove();
const box=chEl("div","ch-msg "+role);box.append(chEl("div","ch-text",String(text??"")));
const meta=chEl("div","ch-meta");
if(extra&&extra.intent)meta.append(chEl("span","pill",Object.hasOwn(chIntents,extra.intent)?chIntents[extra.intent]:String(extra.intent)));
if(extra&&extra.missionId&&!extra.proposalId)meta.append(chEl("span","pill","Missione "+extra.missionId));
if(extra&&extra.jobId)meta.append(chEl("span","pill","Lavoro "+extra.jobId));
if(extra&&extra.proposalId){const card=chEl("div","ch-prop");card.chData={proposalId:extra.proposalId,status:extra.status,missionId:extra.missionId,steps:extra.steps,repository:extra.repository,busy:false};chPropFill(card);box.append(card);}
if(meta.childNodes.length)box.append(meta);list.append(box);list.scrollTop=list.scrollHeight;return box;}
function chRender(view){const list=$("chList");list.replaceChildren();const turns=view&&Array.isArray(view.turns)?view.turns:[];const proposals=new Map();
for(const p of (view&&Array.isArray(view.proposals)?view.proposals:[]))proposals.set(p.id,p);
if(!turns.length){list.append(chEl("div","empty",chEmpty));return;}
const drawn=new Set();
for(const t of turns){const p=t.proposal_id?proposals.get(t.proposal_id):null;const first=!!t.proposal_id&&!drawn.has(t.proposal_id);if(t.proposal_id)drawn.add(t.proposal_id);
chPush(t.role==="user"?"owner":"assistant",t.text,{intent:t.role==="assistant"?t.intent:null,missionId:t.mission_id||(p&&p.mission_id),jobId:t.job_id,proposalId:first?t.proposal_id:null,status:p&&p.status?p.status:"unknown",steps:p?p.steps:null,repository:p?p.repository:null});}}
async function chReload(){try{chRender(await api("/chat/"+encodeURIComponent(chConversation)));}catch{}}
async function chSend(){if(chBusy)return;const input=$("chInput");const text=input.value.trim();if(!text)return;
chBusy=true;$("chSend").disabled=true;chSay("Sto pensando…","");chPush("owner",text,null);input.value="";
try{const r=await chPost("/chat",{conversation_id:chConversation,text});chConversation=r.conversation_id||chConversation;
chPush("assistant",r.reply,{intent:r.intent,missionId:r.mission_id,jobId:r.job_id,proposalId:r.proposal_id,repository:r.repository,steps:r.steps});chSay("","");}
catch(e){chPush("system",e&&e.message?e.message:"Messaggio non inviato.",null);chSay("","");}
finally{chBusy=false;$("chSend").disabled=false;input.focus();}}
async function chConfirm(card){const d=card.chData;if(d.busy)return;d.busy=true;chPropFill(card);chSay("Creo la missione…","");
try{const r=await chPost("/chat/proposals/"+encodeURIComponent(d.proposalId)+"/confirm");d.status="confirmed";d.missionId=r.mission_id||d.missionId;d.busy=false;chPropFill(card);
chPush("assistant",r.reply,{intent:r.intent,missionId:r.mission_id});chSay("","");await chReload();}
catch(e){const msg=e&&e.message?e.message:"Conferma non riuscita.";chSay("","");await chReload();d.busy=false;if(card.isConnected)chPropFill(card);chPush("system",msg,null);}}
$("chSend").addEventListener("click",chSend);
$("chInput").addEventListener("keydown",e=>{if(e.key==="Enter"&&!e.shiftKey){e.preventDefault();if(!e.repeat)chSend();}});
$("chNew").addEventListener("click",()=>{chConversation=chNewId();$("chList").replaceChildren(chEl("div","empty",chEmpty));chSay("Nuova conversazione.","");});

// Voce (TASK-024b). Push-to-talk: press on pointerdown, release on pointerup/pointerleave/cancel; the state label follows /voice/events.
const vcStates={idle:"Inattivo",listening:"In ascolto",transcribing:"Trascrizione",thinking:"Sto pensando",speaking:"Sto parlando"};
const vcRefusals={microphone_off:"Il microfono è spento.",emergency_stop:"Arresto di emergenza attivo.",busy:"Sto ancora elaborando la frase precedente."};
let vcHeld=false,vcQueue=Promise.resolve(),vcController=null,vcBlocked=false;
function vcSay(text,kind){const s=$("vcStatus");s.textContent=text;s.className="help "+(kind||"");}
function vcCall(method,path,body){const headers={...chOwnerHeaders};const opts={method,headers};if(body!==undefined){headers["Content-Type"]="application/json";opts.body=JSON.stringify(body);}return api(path,opts);}
function vcSync(){const on=$("vcMic").checked,talk=$("vcTalk"),hint=$("vcHint");talk.disabled=!on||vcBlocked;
const why=vcBlocked?"Arresto di emergenza attivo.":!on?"Accendi il microfono in Sistema · Voce":"";hint.textContent=why;hint.hidden=!why;talk.title=why;}
function vcShowState(name){const label=Object.hasOwn(vcStates,name)?vcStates[name]:"Inattivo";$("vcState").textContent=label;$("vcTalk").classList.toggle("live",name==="listening");}
function vcRenderMic(s){$("vcMic").checked=!!s&&s.enabled===true;vcBlocked=!!s&&s.emergency_stop===true;vcSync();}
async function vcSend(action){try{const r=await vcCall("POST","/voice/"+action);if(r&&r.accepted===false&&action==="press")vcSay(Object.hasOwn(vcRefusals,r.code)?vcRefusals[r.code]:"Non posso ascoltare adesso.","warn");else if(action==="press")vcSay("","");if(r&&r.state)vcShowState(r.state);}
catch(e){vcSay(e&&e.message?e.message:"Comando vocale non riuscito.","bad");}}
function vcPress(){if(vcHeld||$("vcTalk").disabled)return;vcHeld=true;vcQueue=vcQueue.then(()=>vcSend("press"));}
function vcRelease(){if(!vcHeld)return;vcHeld=false;vcQueue=vcQueue.then(()=>vcSend("release"));}
async function vcToggleMic(){const box=$("vcMic");const want=box.checked;box.disabled=true;
try{vcRenderMic(await vcCall("PUT","/capabilities/voice-microphone",{enabled:want}));vcSay(want?"Microfono acceso.":"Microfono spento.","ok");}
catch(e){box.checked=!want;vcSay(e&&e.message?e.message:"Operazione non riuscita.","bad");}
finally{box.disabled=false;vcSync();}}
function vcOnChunk(chunk){const type=(chunk.match(/^event:\s*(.*)$/m)||[])[1]||"";const data=(chunk.match(/^data:\s*(.*)$/m)||[])[1]||"";if(!data)return;
let env;try{env=JSON.parse(data);}catch{return;}const d=env&&env.data?env.data:{};
if(type==="voice.state_changed"&&typeof d.to==="string")vcShowState(d.to);
else if(type==="voice.error"&&typeof d.code==="string")vcSay("Errore vocale: "+d.code,"bad");
else if(type==="voice.turn_completed"&&d.outcome==="emergency_stop")vcSay(vcRefusals.emergency_stop,"warn");}
async function vcStream(){if(vcController)vcController.abort();const controller=new AbortController();vcController=controller;
try{const res=await fetch("/v1/assistant/voice/events",{headers:{...chOwnerHeaders,...authHeaders()},credentials:"same-origin",signal:controller.signal});
if(!res.ok)return;const reader=res.body.getReader(),decoder=new TextDecoder();let buffer="";
while(true){const {value,done}=await reader.read();if(done)break;buffer+=decoder.decode(value,{stream:true});const chunks=buffer.split("\n\n");buffer=chunks.pop();for(const c of chunks)vcOnChunk(c);}}
catch{}
finally{if(vcController===controller&&!controller.signal.aborted){vcController=null;vcShowState("idle");}}}
async function vcLoad(){try{vcRenderMic(await vcCall("GET","/capabilities/voice-microphone"));const s=await vcCall("GET","/voice/state");if(s&&s.state)vcShowState(s.state);vcSay("","");vcStream();}
catch(e){vcSay(e&&e.message?e.message:"Stato della voce non caricato.","bad");}}
$("vcMic").addEventListener("change",vcToggleMic);
const vcTalk=$("vcTalk");
vcTalk.addEventListener("pointerdown",e=>{e.preventDefault();try{vcTalk.setPointerCapture(e.pointerId);}catch{}vcPress();});
for(const ev of ["pointerup","pointercancel","pointerleave"])vcTalk.addEventListener(ev,vcRelease);
vcTalk.addEventListener("keydown",e=>{if(e.code==="Space"&&!e.repeat){e.preventDefault();vcPress();}});
vcTalk.addEventListener("keyup",e=>{if(e.code==="Space"){e.preventDefault();vcRelease();}});
vcTalk.addEventListener("blur",vcRelease);

// Riepilogo del mattino (PANEL-P2B). Read only (GET), loaded once per page load; server text only through textContent, chips only from a fixed path map.
const moRoutes={"/v1/assistant/approvals":"#permessi","/v1/assistant/missions":"#orchestrator","/v1/assistant/budget":"#budget","/v1/assistant/traces":"#traces"};
const moGoalsPrefix="/v1/assistant/goals/",moMaxChips=3;
let moStarted=false,moBusy=false,moGood=false;
function moText(v){const s=String(v??"").replace(/[\u0000-\u001f\u007f]+/g," ");return s.length>600?s.slice(0,600)+"…":s;}
function moTarget(c){const a=c&&c.action;if(!a||a.method!=="GET"||typeof a.path!=="string")return null;
if(Object.hasOwn(moRoutes,a.path))return moRoutes[a.path];return a.path.startsWith(moGoalsPrefix)?"#goals":null;}
function moTime(v){const d=typeof v==="string"?new Date(v):null;if(!d||Number.isNaN(d.getTime()))return "—";return d.toLocaleTimeString([],{hour:"2-digit",minute:"2-digit"});}
function moChip(label,hash){const b=chEl("button",null,label);b.type="button";b.addEventListener("click",()=>{location.hash=hash;});return b;}
function moShow(state,text,chips,time){const card=$("chMorning");moGood=state==="ready";$("chMoErr").hidden=true;card.hidden=false;card.dataset.state=state;$("chMoText").textContent=text;$("chMoTime").textContent=time||"—";$("chMoChips").replaceChildren(...(chips||[]));}
function moRender(d){const data=d&&typeof d==="object"?d:{};const text=moText(data.text).trim();
const cards=(Array.isArray(data.cards)?data.cards:[]).filter(c=>c&&typeof c==="object"&&moText(c.text).trim());const more=cards.length>moMaxChips||(Number(data.altre)||0)>0;
if(!text&&!cards.length&&!more){moShow("ready","Niente da segnalare da ieri sera.",[],moTime(data.generated_at));return;}
const chips=cards.slice(0,moMaxChips).map(c=>{const target=moTarget(c);return target?moChip(moText(c.text),target):chEl("span","ch-mo-plain",moText(c.text));});
if(more)chips.push(moChip("Tutte le schede","#mattino"));
moShow("ready",text,chips,moTime(data.generated_at));}
async function moFetch(){let r;
try{r=await fetch("/v1/assistant/summary/morning",{headers:{...chOwnerHeaders,...authHeaders()},credentials:"same-origin"});}catch{throw new Error("Riepilogo del mattino non disponibile ora.");}
if(r.status===401){throw new Error("Accesso scaduto: inserisci di nuovo il token del proprietario.");}
if(!r.ok)throw new Error("Riepilogo del mattino non disponibile ora.");
try{return await r.json();}catch{throw new Error("Riepilogo del mattino non disponibile ora.");}}
async function moLoad(){if(moBusy||!hasAuth())return;moBusy=true;
try{moRender(await moFetch());}catch(e){const msg=e&&e.message?e.message:"Riepilogo del mattino non disponibile ora.";if(moGood){const err=$("chMoErr");err.textContent=msg;err.hidden=false;}else moShow("error",msg,[],"—");}finally{moBusy=false;}}
document.addEventListener("panel:connected",()=>{if(moStarted)return;moStarted=true;moLoad();});
$("chMoRefresh").addEventListener("click",moLoad);
$("chMoHide").addEventListener("click",()=>{$("chMorning").hidden=true;});

// Profilo (task 048). Server and owner text only through textContent / input values, never markup.
const prfStatuses={proposed:"Solo una proposta, non ancora in uso",active:"In uso",none:"Nessun profilo",unavailable:"Non disponibile"};
let prfHash=null;
const prfErrors={proposal_changed:"La proposta è cambiata: ricarica il profilo e controlla prima di accettare.",profile_file_invalid:"Il file del profilo non è leggibile: salva un nuovo profilo per ripararlo."};
function prfSay(text,kind){const s=$("prfMsg");s.textContent=text;s.className="help "+(kind||"");}
function prfLines(p){const traits=Array.isArray(p.traits)?p.traits.map(String):[];
return ["Nome: "+p.name,"Ti dà del: "+p.address,"Tono: "+p.tone,"Stile: "+p.style,"Tratti: "+(traits.join("; ")||"nessuno")];}
function prfFill(box,p,none){box.replaceChildren();if(!p){box.append(chEl("div","empty",none));return;}for(const line of prfLines(p))box.append(chEl("div",null,line));}
function prfRender(v){const active=v&&v.active?v.active:null,proposal=v&&v.proposal?v.proposal:null;const st=v&&typeof v.status==="string"?v.status:"unavailable";
const state=$("prfState");state.textContent=Object.hasOwn(prfStatuses,st)?prfStatuses[st]:"Sconosciuto";state.className="pill "+(st==="active"?"ok":st==="proposed"?"":"bad");
prfHash=proposal&&v&&typeof v.proposal_hash==="string"?v.proposal_hash:null;$("prfAccept").hidden=!proposal;prfFill($("prfSummary"),active,"Nessun profilo in uso: le risposte hanno lo stile standard.");prfFill($("prfProposal"),proposal,"Nessuna proposta in attesa.");
const p=active||proposal;
if(p){$("prfName").value=String(p.name??"");$("prfAddress").value=String(p.address??"tu");$("prfTone").value=String(p.tone??"cordiale");$("prfStyle").value=String(p.style??"equilibrato");$("prfTraits").value=(Array.isArray(p.traits)?p.traits.map(String):[]).join("; ");}
if(v&&v.error)prfSay(Object.hasOwn(prfErrors,v.error)?prfErrors[v.error]:"Profilo non disponibile.","bad");}
async function prfLoad(){try{prfRender(await api("/profile",{headers:{...chOwnerHeaders}}));prfSay("","");}
catch(e){prfSay(e&&e.message?e.message:"Profilo non caricato.","bad");}}
async function prfAccept(){const b=$("prfAccept");b.disabled=true;
try{prfRender(await chPost("/profile/accept",{proposal_hash:prfHash}));prfSay("Profilo accettato: da ora guida lo stile delle risposte.","ok");}
catch(e){prfSay(e&&e.message?e.message:"Proposta non accettata.","bad");}
finally{b.disabled=false;}}
async function prfSave(){const b=$("prfSave");b.disabled=true;
const traits=$("prfTraits").value.split(";").map(t=>t.trim()).filter(t=>t.length>0);
const body={name:$("prfName").value.trim(),address:$("prfAddress").value,tone:$("prfTone").value,style:$("prfStyle").value,traits};
try{prfRender(await api("/profile",{method:"PUT",headers:{...chOwnerHeaders,"Content-Type":"application/json"},body:JSON.stringify(body)}));prfSay("Profilo salvato e in uso.","ok");}
catch(e){prfSay(e&&e.message?e.message:"Profilo non salvato.","bad");}
finally{b.disabled=false;}}
$("prfAccept").addEventListener("click",prfAccept);
$("prfSave").addEventListener("click",prfSave);
""";
}
