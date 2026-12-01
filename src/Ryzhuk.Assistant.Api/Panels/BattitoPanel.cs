namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANEL-P1 Task 5 (Strumento shell): the Battito, the top strip. It holds the module registry (<c>Panel.register</c>, the P1 subset of spec §6), the core
/// module (health report, emergency-stop state, polling with backoff) and the «Ferma tutto» button (1 second hold, never a click). The script is appended
/// right after the shell script at the end of the page script: it uses <c>$</c>, <c>hasAuth()</c>, <c>authHeaders()</c> and <c>serverMessage()</c>, declared by the
/// legacy core. Its own <c>fetch</c> keeps the status code (<c>api()</c> hides it). Server text is rendered with <c>textContent</c> only.
/// </summary>
internal static class BattitoPanel
{
    public const string Css = """
.battito{position:relative}
.battito .state{display:flex;align-items:center;gap:8px;flex:1 1 0;min-width:0}
.battito .state .sq{flex:none;width:10px;height:10px;background:var(--faint)}
.battito .state[data-level="calm"] .sq{background:var(--calm)}
.battito .state[data-level="attention"] .sq{background:var(--warn)}
.battito .state[data-level="urgent"] .sq,.battito .state[data-level="stopped"] .sq{background:var(--danger)}
.battito .state b{font-size:14px;font-weight:600;white-space:nowrap}
.battito .state .why{color:var(--muted);font-size:12px;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.battito .vitals{display:flex;gap:14px;flex:none}
.battito .vital{display:flex;align-items:baseline;gap:6px;font-family:var(--mono);font-size:12px}
.battito .vital .vl{color:var(--dim);font-size:11px;text-transform:uppercase;letter-spacing:.04em}
.battito .vital[data-level="calm"] b{color:var(--calm)}
.battito .vital[data-level="attention"] b{color:var(--warn)}
.battito .vital[data-level="urgent"] b{color:var(--danger)}
.battito .vital[data-level="unknown"] b{color:var(--dim)}
.battito .stop{position:relative;overflow:hidden;flex:none;min-height:44px;padding:0 16px;border:1px solid var(--danger);border-radius:4px;background:transparent;color:var(--danger);font-weight:600;touch-action:none;user-select:none;-webkit-user-select:none}
.battito .stop::after{content:"";position:absolute;inset:0;z-index:0;background:var(--danger);opacity:.35;transform:scaleX(0);transform-origin:left;transition:transform 1s linear;pointer-events:none}
.battito .stop.holding::after{transform:scaleX(1)}
.battito .stop .stg,.battito .stop .stl{position:relative;z-index:1}
.battito .stop .stg{display:none;font-style:normal}
.vh{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0);white-space:nowrap}
.banner{flex:1 0 100%;box-sizing:border-box;display:flex;flex-wrap:wrap;align-items:center;gap:8px 12px;min-width:0;padding:8px 12px;border:1px solid var(--danger);background:var(--s2);color:var(--text);font-size:13px}
.banner[hidden]{display:none}
.banner button{padding:4px 10px}
@media (max-width:820px){
.battito{gap:10px;padding:0 12px}
.battito .state .why,.battito .vitals{display:none}
.battito .state b{min-width:0;overflow:hidden;text-overflow:ellipsis}
.battito .stop{padding:0 14px}
.battito .stop .stg{display:inline}
.battito .stop .stl{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0);white-space:nowrap}
}
""";

    /// <summary>Markup appended to the header after the brand (the page template keeps the title heading).</summary>
    public const string Html = """
<div class="state" id="state" role="status" aria-live="polite" data-level="disconnected"><i class="sq"></i><b id="stateT"></b><span class="why" id="stateW"></span></div>
<div class="vitals" id="vitals"></div>
<button class="stop" id="stop" type="button" aria-describedby="stopHelp"><i class="stg" aria-hidden="true">■</i><span class="stl">Ferma tutto</span></button>
<span class="vh" id="stopHelp">Tieni premuto per un secondo: ferma subito ogni attività dell'assistente.</span>
""";

    /// <summary>
    /// The stop banner sits inside the connection row, in the normal layout flow: an overlay would cover «Collega e aggiorna» and «Esci» on a phone, where the
    /// page does not scroll.
    /// </summary>
    public const string BannerHtml = """
<div class="banner" id="estopBanner" hidden><span id="estopText"></span><button id="estopResume" type="button">Riprendi</button><span id="estopMsg" role="status"></span></div>
""";

    public const string Script = """
const Panel=(()=>{
  const LEVELS=["stopped","disconnected","offline","urgent","attention","calm"];
  const VITAL_LEVELS=["urgent","attention","calm","unknown"];
  const MAX_VITALS=3;
  const modules=[];
  let lastKey="";
  const run=fn=>{try{return typeof fn==="function"?fn():null;}catch{return null;}};
  const cut=(v,max)=>typeof v==="string"?v.slice(0,max):"";
  function register(m){
    if(!m||typeof m.id!=="string"||!m.id||modules.some(x=>x.id===m.id))return false;
    modules.push(m);
    return true;
  }
  function render(){
    let best=null,rank=LEVELS.length;
    const vitals=[];
    for(const m of modules){
      const s=run(m.state);
      if(s&&typeof s==="object"){
        const r=LEVELS.indexOf(s.level);
        if(r>=0&&r<rank){rank=r;best={level:s.level,text:cut(s.text,80),reason:cut(s.reason,240)};}
      }
      const v=run(m.vital);
      if(v&&typeof v==="object"&&VITAL_LEVELS.includes(v.level)&&vitals.length<MAX_VITALS)vitals.push({label:cut(v.label,24),value:cut(v.value,24),level:v.level});
    }
    if(!best)best={level:"offline",text:"Nessuno stato disponibile",reason:""};
    const key=JSON.stringify([best,vitals]);
    if(key===lastKey)return;
    lastKey=key;
    $("state").dataset.level=best.level;
    $("stateT").textContent=best.text;
    $("stateW").textContent=best.reason;
    const box=$("vitals");
    box.replaceChildren();
    for(const v of vitals){
      const s=document.createElement("span");
      s.className="vital";
      s.dataset.level=v.level;
      const l=document.createElement("span");
      l.className="vl";
      l.textContent=v.label;
      const b=document.createElement("b");
      b.textContent=v.value;
      s.append(l,b);
      box.append(s);
    }
  }
  return {register,render};
})();
const Battito=(()=>{
  const HEALTH="/v1/assistant/health",STOP="/v1/assistant/emergency-stop";
  const BASE_MS=30000,MAX_MS=120000,HOLD_MS=1000,ARM_MS=4000,CONFIRM_MIN_MS=400;
  const OWNER={"X-Ryzhuk-Origin-Type":"owner_command","X-Ryzhuk-Origin-Channel":"assistant_owner_session"};
  const INFORMATIONAL=["backup","recovery"];
  let connected=false,denied=false,report=null,failed=false,failures=0,nextSeconds=0,stopActive=false,stopSince=null,stopFailed=false;
  let timer=null,gen=0,wait=BASE_MS,engaging=false,resuming=false,holdTimer=null,armed=false,armTimer=null,armedAt=0;

  async function call(path,method,extra){
    try{
      const r=await fetch(path,{method,headers:{...authHeaders(),...(extra||{})},credentials:"same-origin"});
      let text="";
      try{text=await r.text();}catch{}
      let body=null;
      try{body=text?JSON.parse(text):null;}catch{}
      return {status:r.status,text,body,retry:r.headers.get("Retry-After")};
    }catch{
      return {status:0,text:"",body:null,retry:null};
    }
  }
  const isOk=r=>r.status>=200&&r.status<300;
  const isObject=b=>!!b&&typeof b==="object"&&!Array.isArray(b);

  // Same rule as HealthDoctor.ComputeOverall: an unknown informational check (backup, recovery) is the expected state and does not count.
  function tally(rep){
    const checks=rep&&Array.isArray(rep.checks)?rep.checks:[];
    let ok=0,total=0;
    const bad=[];
    for(const c of checks){
      if(!isObject(c))continue;
      if(c.status==="unknown"&&INFORMATIONAL.includes(c.id))continue;
      total++;
      if(c.status==="ok")ok++;else bad.push(c);
    }
    return {ok,total,bad};
  }
  const shortTitle=t=>typeof t==="string"?t.replace(/\s*\([^)]*\)\s*$/,"").trim():"";
  function reasonFor(t){
    const titles=t.bad.map(c=>shortTitle(c.title_it)).filter(x=>x).slice(0,2);
    const head=t.bad.length+(t.bad.length===1?" controllo da guardare":" controlli da guardare");
    return titles.length?head+": "+titles.join(", "):head;
  }
  function state(){
    if(!connected||denied)return {level:"disconnected",text:"Accesso richiesto",reason:"inserisci il token o apri il pannello dal programma nella barra"};
    if(stopActive)return {level:"stopped",text:"Fermato",reason:"arresto di emergenza attivo"};
    if(stopFailed)return {level:"urgent",text:"Arresto non riuscito",reason:"riprova: tieni premuto Ferma tutto"};
    if(failed)return {level:"offline",text:"Non collegato",reason:"servizio non raggiungibile, riprovo tra "+nextSeconds+" s"};
    if(!report)return {level:"offline",text:"Controllo in corso…",reason:""};
    const t=tally(report);
    if(report.overall==="ok")return {level:"calm",text:"Tutto tranquillo",reason:t.total?t.ok+"/"+t.total+" controlli verdi":"nessun controllo nel rapporto"};
    if(report.overall==="fail")return {level:"urgent",text:"Urgente",reason:reasonFor(t)};
    return {level:"attention",text:"Serve attenzione",reason:report.overall==="warn"?reasonFor(t):"stato del rapporto non riconosciuto"};
  }
  function vital(){
    if(!connected||denied)return null;
    const t=report&&!failed?tally(report):null;
    if(!t||!t.total)return {label:"salute",value:"—",level:"unknown"};
    const level=report.overall==="ok"?"calm":report.overall==="fail"?"urgent":"attention";
    return {label:"salute",value:t.ok+"/"+t.total,level};
  }
  const pad=n=>String(n).padStart(2,"0");
  function syncBanner(){
    const show=connected&&!denied&&stopActive;
    const banner=$("estopBanner");
    if(banner.hidden===show)banner.hidden=!show;
    if(show){
      const text="Arresto di emergenza attivo"+(stopSince?" dalle "+pad(stopSince.getHours())+":"+pad(stopSince.getMinutes()):"");
      if($("estopText").textContent!==text)$("estopText").textContent=text;
    }else{
      disarm();
      $("estopMsg").textContent="";
    }
  }
  // data-failures is a plain counter outside the live region: tests read it to know a failure was fully processed and its retry timer set.
  function view(){syncBanner();Panel.render();$("state").dataset.failures=String(failures);}

  function clear(){
    if(timer!==null){clearTimeout(timer);timer=null;}
    gen++;
  }
  // A new loop replaces any old one: the generation check drops the answers of a loop that was cleared while its requests were in flight.
  function start(){
    clear();
    wait=BASE_MS;
    failures=0;
    denied=false;
    view();
    tick(gen);
  }
  async function tick(g){
    timer=null;
    if(!hasAuth()){connected=false;view();return;}
    let delay=MAX_MS;
    try{
      const [h,s]=await Promise.all([call(HEALTH,"GET"),call(STOP,"GET")]);
      if(g!==gen)return;
      if(h.status===401||s.status===401){denied=true;view();return;}
      if(isOk(s)&&isObject(s.body)&&typeof s.body.active==="boolean"){
        stopActive=s.body.active;
        if(!stopActive)stopSince=null;else stopFailed=false;
      }
      if(isOk(h)&&isObject(h.body)){
        report=h.body;failed=false;failures=0;wait=BASE_MS;delay=BASE_MS;
      }else if(h.status===429){
        const sec=isObject(h.body)&&typeof h.body.retry_after_seconds==="number"?h.body.retry_after_seconds:parseInt(h.retry||"",10);
        delay=Number.isFinite(sec)&&sec>0?Math.min(sec*1000,MAX_MS):BASE_MS;
      }else{
        failed=true;failures++;delay=wait;nextSeconds=Math.round(wait/1000);wait=Math.min(wait*2,MAX_MS);
      }
    }catch{
      if(g!==gen)return;
      failed=true;failures++;delay=wait;nextSeconds=Math.round(wait/1000);wait=Math.min(wait*2,MAX_MS);
    }
    view();
    timer=setTimeout(()=>tick(g),delay);
  }

  async function engage(){
    if(engaging||!hasAuth())return;
    engaging=true;
    try{
      stopFailed=false;
      const r=await call(STOP,"POST",OWNER);
      if(r.status===401){denied=true;view();return;}
      if(isOk(r))stopSince=new Date();else stopFailed=true;
      start();
    }finally{engaging=false;}
  }
  const stopBtn=$("stop");
  function cancelHold(){
    if(holdTimer!==null){clearTimeout(holdTimer);holdTimer=null;}
    stopBtn.classList.remove("holding");
  }
  // A timer, not a CSS transition event: reduced motion sets transition:none, so such an event would never fire.
  function beginHold(){
    if(holdTimer!==null)return;
    stopBtn.classList.add("holding");
    holdTimer=setTimeout(()=>{holdTimer=null;stopBtn.classList.remove("holding");engage();},HOLD_MS);
  }
  const isHoldKey=e=>e.key===" "||e.key==="Enter";
  stopBtn.addEventListener("pointerdown",e=>{if(e.button===0&&e.isPrimary!==false)beginHold();});
  for(const type of ["pointerup","pointerleave","pointercancel","blur"])stopBtn.addEventListener(type,cancelHold);
  stopBtn.addEventListener("keydown",e=>{if(!isHoldKey(e))return;e.preventDefault();if(!e.repeat)beginHold();});
  stopBtn.addEventListener("keyup",e=>{if(!isHoldKey(e))return;e.preventDefault();cancelHold();});
  stopBtn.addEventListener("contextmenu",e=>e.preventDefault());

  function disarm(){
    if(armTimer!==null){clearTimeout(armTimer);armTimer=null;}
    armed=false;
    $("estopResume").textContent="Riprendi";
  }
  async function resume(){
    resuming=true;
    try{
      const r=await call(STOP,"DELETE",OWNER);
      let msg="";
      if(r.status===401){denied=true;view();return;}
      if(r.status===200)msg="";
      else if(r.status===202)msg="La ripresa aspetta un'approvazione";
      else if(r.status===403)msg="Le regole non permettono di riprendere adesso";
      else if(r.status===409)msg=serverMessage(r.text||"");
      else msg="Ripresa non riuscita: riprova";
      $("estopMsg").textContent=msg;
      start();
    }finally{resuming=false;}
  }
  // The confirm must be a second, deliberate action: a double-click, a held Enter (key auto-repeat) or a click right after arming does not count.
  $("estopResume").addEventListener("keydown",e=>{if(e.repeat)e.preventDefault();});
  $("estopResume").addEventListener("click",e=>{
    if(resuming)return;
    if(!armed){
      armed=true;
      armedAt=Date.now();
      $("estopResume").textContent="Conferma: riprendi";
      $("estopMsg").textContent="";
      armTimer=setTimeout(disarm,ARM_MS);
      return;
    }
    if(e.detail>1||Date.now()-armedAt<CONFIRM_MIN_MS)return;
    disarm();
    resume();
  });

  document.addEventListener("panel:connected",()=>{
    connected=true;report=null;failed=false;stopFailed=false;
    start();
  });
  Panel.register({id:"core",state,vital});
  view();
  return {start};
})();
""";
}
