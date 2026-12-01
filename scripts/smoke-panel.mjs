// Headless Chrome/Edge (CDP) smoke test for the /assistant panel. Node 24, no npm deps.
// Usage: node smoke-panel.mjs --token-file <path> --out <dir> [--port 8812] [--cdp-port 9333] [--browser <exe>] [--source-root <temp dir the host reads docs/ROADMAP.json from>] [--data-dir <throwaway data dir of the host; one hostile usage row is booked into its assistant.db>]
// The owner token is read from a file (never argv) and is never printed.
import { spawn } from 'node:child_process';
import { readFileSync, writeFileSync, mkdtempSync, mkdirSync, existsSync, rmSync, realpathSync, lstatSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve, dirname, relative, isAbsolute, sep } from 'node:path';

const argv = process.argv.slice(2);
const opt = (name, def) => { const i = argv.indexOf(`--${name}`); return i >= 0 ? argv[i + 1] : def; };
const tokenFile = opt('token-file');
const outDir = opt('out');
const port = Number(opt('port', '8812'));
const cdpPort = Number(opt('cdp-port', '9333'));
const dataDirArg = opt('data-dir');

// --source-root is deleted from and rewritten in place (rmSync/writeFileSync), so it must be a disposable directory: strictly under the OS
// temp dir (after resolve + realpath, so a symlink or junction cannot point outside) and never a checkout (no .git entry in it or in a parent
// below the temp dir). Only the returned real path is used afterwards, and the checks are repeated right before every write (TOCTOU).
const refuse = why => { console.error(`FAIL --source-root refused: ${why}`); process.exit(1); };
const strictlyUnder = (base, path) => { const rel = relative(base, path); return !!rel && rel !== '..' && !rel.startsWith('..' + sep) && !isAbsolute(rel); };
function assertDisposableSourceRoot(dir) {
  let real, tmpReal;
  try { real = realpathSync(resolve(dir)); tmpReal = realpathSync(tmpdir()); } catch { return refuse('the path does not exist or cannot be resolved'); }
  if (!strictlyUnder(tmpReal, real)) return refuse('it is not strictly under the OS temp directory');
  for (let cur = real; cur !== tmpReal && cur !== dirname(cur); cur = dirname(cur)) {
    if (existsSync(join(cur, '.git'))) return refuse('it contains a .git entry');
  }
  return real;
}
// Re-checks the root and returns the roadmap file path, refusing a docs folder or ROADMAP.json that leads outside the root.
function checkedRoadmapFile(realRoot) {
  const root = assertDisposableSourceRoot(realRoot);
  let docs;
  try { docs = realpathSync(join(root, 'docs')); } catch { return refuse('its docs folder does not exist or cannot be resolved'); }
  if (!strictlyUnder(root, docs)) return refuse('its docs folder is a link that leads outside the source root');
  const file = join(docs, 'ROADMAP.json');
  const entry = lstatSync(file, { throwIfNoEntry: false });
  if (entry?.isSymbolicLink()) return refuse('docs/ROADMAP.json is a symbolic link');
  // A hard link shares its content with another file, so rewriting it in place would change that file too.
  if (entry && entry.nlink > 1) return refuse('docs/ROADMAP.json is a hard link');
  return file;
}
const sourceRootArg = opt('source-root');
const sourceRoot = sourceRootArg ? assertDisposableSourceRoot(sourceRootArg) : undefined;
// --check-source-root: run the write-time checks only (used to prove the refusals by hand), touch nothing, exit 0 when accepted.
if (argv.includes('--check-source-root')) { if (!sourceRoot) refuse('--source-root is required'); checkedRoadmapFile(sourceRoot); console.log('OK source root accepted'); process.exit(0); }
if (!tokenFile || !outDir) { console.error('FAIL usage: --token-file <path> --out <dir>'); process.exit(2); }
mkdirSync(outDir, { recursive: true });
const token = readFileSync(tokenFile, 'utf8').trim();
const base = `http://127.0.0.1:${port}`;

// Fully qualified only: on Windows path.isAbsolute also accepts "\x" (drive-relative); a drive letter plus separator is required.
const fullyQualified = p => !!p && (process.platform === 'win32' ? /^[A-Za-z]:[\\/]/.test(p) : isAbsolute(p));
// POSIX paths only on Linux (on Windows "/opt/..." is the current drive root, plantable by any local user); Windows paths elsewhere.
const platformCandidates = process.platform === 'linux'
  ? ['/opt/pw-browsers/chromium', '/usr/bin/chromium', '/usr/bin/google-chrome']
  : [
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
    fullyQualified(process.env.LOCALAPPDATA) && `${process.env.LOCALAPPDATA}/Google/Chrome/Application/chrome.exe`,
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
  ];
const candidates = [
  opt('browser'),
  fullyQualified(process.env.RYZHUK_TEST_BROWSER) && process.env.RYZHUK_TEST_BROWSER,
  ...platformCandidates,
].filter(Boolean);
const browser = candidates.find(p => existsSync(p));
if (!browser) { console.error('FAIL no Chrome/Edge found; tried: ' + candidates.join(', ')); process.exit(2); }

const sleep = ms => new Promise(r => setTimeout(r, ms));
const profile = mkdtempSync(join(outDir, 'browser-profile-'));
const proc = spawn(browser, ['--headless=new', `--remote-debugging-port=${cdpPort}`, `--user-data-dir=${profile}`,
  '--no-first-run', '--disable-extensions', 'about:blank'], { stdio: 'ignore' });
let ws;
const cleanup = () => { try { ws?.close(); } catch {} try { proc.kill(); } catch {} };
process.on('exit', cleanup);

const results = [];
const check = (name, ok, detail = '') => { results.push({ name, ok: !!ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ' ' + detail : ''}`); };

try {
  let list;
  for (let i = 0; i < 60; i++) {
    try { list = await (await fetch(`http://127.0.0.1:${cdpPort}/json/list`)).json(); if (list.some(t => t.type === 'page')) break; } catch {}
    await sleep(250);
  }
  const page = list?.find(t => t.type === 'page');
  if (!page) throw new Error('browser CDP page not available');
  ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((res, rej) => { ws.onopen = res; ws.onerror = () => rej(new Error('CDP websocket error')); });
  let id = 0; const pending = new Map(); let logs = [];
  ws.onmessage = ev => { const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); }
    else if (m.method === 'Runtime.consoleAPICalled' && m.params.type === 'error') logs.push(`console.error: ${m.params.args.map(a => a.value ?? a.description).join(' ')}`);
    else if (m.method === 'Runtime.exceptionThrown') logs.push(`exception: ${m.params.exceptionDetails.exception?.description ?? m.params.exceptionDetails.text}`);
    else if (m.method === 'Log.entryAdded' && m.params.entry.level === 'error') logs.push(`log: ${m.params.entry.text} ${m.params.entry.url ?? ''}`); };
  const send = (method, params = {}) => new Promise(r => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });
  const ev = async expr => (await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true })).result?.result?.value;
  await send('Runtime.enable'); await send('Log.enable'); await send('Page.enable');

  // Budget per-model table: book one usage row whose source is hostile markup, straight into the throwaway host DB (no HTTP route books a
  // chosen source). The authenticated GET first makes the host create the schema. The panel must show the row as text only.
  const hostileUsageSource = '<img src=x onerror=alert(1)>';
  if (dataDirArg) {
    const dbPath = join(resolve(dataDirArg), 'assistant.db');
    const first = await fetch(`${base}/v1/assistant/budget/usage`, { headers: { Authorization: `Bearer ${token}`, 'X-Ryzhuk-Origin-Type': 'owner_command', 'X-Ryzhuk-Origin-Channel': 'assistant_owner_session' } });
    if (!first.ok || !existsSync(dbPath)) throw new Error(`usage schema not ready (HTTP ${first.status})`);
    const { DatabaseSync } = await import('node:sqlite');
    const db = new DatabaseSync(dbPath);
    try {
      db.exec('PRAGMA busy_timeout = 5000');
      const now = new Date(); const p2 = n => String(n).padStart(2, '0');
      const today = `${now.getFullYear()}-${p2(now.getMonth() + 1)}-${p2(now.getDate())}`;
      db.prepare('INSERT INTO budget_usage (day, mission_id, source, tokens_in, tokens_out, cents, created_at) VALUES (?, NULL, ?, 1234, 567, 89, ?)')
        .run(today, hostileUsageSource, now.toISOString());
    } finally { db.close(); }
  }

  // The 21 legacy sections and the chat sit in lens sheets (provisional mapping of the P1 plan; the plan table lists 21 ids, the page has 23: orchestrator and mcp added).
  const lensMap = {
    nucleo: ['graph', 'traces', 'perception'], adesso: ['overview'],
    lavori: ['roadmap', 'goals', 'orchestrator', 'opportunities', 'research', 'commercial', 'codingtasks'], soldi: ['budget'], sicurezza: ['permessi'],
    sistema: ['health', 'environment', 'agents', 'executors', 'mcp', 'quality', 'benchmarks', 'availability'], memoria: ['memory'],
  };
  // Sections sit in closed, inert sheets: open the lens that holds an element before a block clicks or measures inside it. Resolves at once for
  // an element outside every sheet (e.g. the chat); otherwise it sets the hash (a section id routes to its lens) and polls until the sheet is open.
  async function openLensFor(sectionId) {
    const id = JSON.stringify(sectionId);
    if (await ev(`(()=>{const s=document.getElementById(${id});return !!s&&!s.closest('.sheet')})()`)) return;
    await ev(`location.hash = '#' + ${id}; true`);
    for (let i = 0; i < 30; i++) {
      if (await ev(`!!document.getElementById(${id})?.closest('.sheet.open')`)) return;
      await sleep(100);
    }
  }
  async function run(label, width, height, mobile) {
    logs = [];
    await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile });
    await send('Page.navigate', { url: `${base}/assistant` }); await sleep(1500);
    await ev(`document.getElementById('token').value = ${JSON.stringify(token)}; document.getElementById('connect').click(); true`); await sleep(2500);
    for (const b of ['scanEnvironment', 'refreshAgents', 'loadEventHistory', 'startEvents']) {
      await ev(`document.getElementById('${b}')?.click(); true`); await sleep(1500);
    }
    let state = '';
    for (let i = 0; i < 20; i++) { state = await ev(`document.getElementById('eventState')?.textContent ?? ''`); if (state === 'In ascolto') break; await sleep(500); }
    await sleep(1000);
    // Review Focus 4: the event stream and the graph live stream keep running while their lens sits closed; read both before any lens opens.
    const liveClosed = await ev(`({stream:typeof gvController!=='undefined'&&gvController!==null,live:document.getElementById('gvLive')?.textContent??''})`);
    // "A che punto siamo": loaded by the connect click; wait until both fixture phases are rendered.
    let roadmapText = '';
    for (let i = 0; i < 20; i++) { roadmapText = await ev(`document.getElementById('roadmap')?.textContent ?? ''`); if (roadmapText.includes('Fase Alfa') && roadmapText.includes('Fase Beta')) break; await sleep(500); }
    await openLensFor('roadmap');
    // Agent activity (TASK-006): trigger the owner scan from the page and wait until the TASK-006 block lists main + subagent.
    await ev(`document.getElementById('refreshActivity')?.click(); true`);
    // The second run finds the rows already stored by the first, so also wait for the scan to finish (button re-enabled).
    for (let i = 0; i < 60; i++) {
      const done = await ev(`document.querySelectorAll('#roadmap li[data-task-id="TASK-006"] .rm-agents li').length === 2 && !document.getElementById('refreshActivity').disabled`);
      if (done) break;
      await sleep(500);
    }
    await openLensFor('budget');
    // Budget per-model cost table: the host has one booked usage row with a hostile source; wait until the JS render replaced the static
    // placeholder row with it (the placeholder alone must never satisfy the check).
    let budModels = null;
    for (let i = 0; i < 20; i++) {
      budModels = await ev(`(()=>{const b=document.getElementById('budByModel');if(!b)return null;const t=b.closest('table');
        return {rows:b.querySelectorAll('tr').length,text:b.textContent,head:t?[...t.querySelectorAll('th')].map(h=>h.textContent.trim()):[],imgs:document.querySelectorAll('img').length}})()`);
      if (budModels && budModels.text.includes(hostileUsageSource)) break;
      await sleep(500);
    }
    // Empty state: clear the body, then let the panel's own renderer draw it (a missing or throwing budModelsRender gives null/error).
    const budEmpty = await ev(`(()=>{try{const b=document.getElementById('budByModel');b.replaceChildren();budModelsRender({by_model:[]});
      return {rows:b.querySelectorAll('tr').length,text:b.textContent}}catch(e){return {error:String(e)}}})()`);
    const roadmap = await ev(`(()=>{const r=document.getElementById('roadmap');if(!r)return null;
      return {        nowCards:r.querySelectorAll('.now').length,nowText:r.querySelector('.now')?.textContent??'',
        stepLabels:[...r.querySelectorAll('.now .steps')].map(s=>s.getAttribute('aria-label')),stepSegments:r.querySelectorAll('.now .steps i').length,countText:r.querySelector('.count')?.textContent??'',
        chips:[...r.querySelectorAll('.chip')].map(c=>c.textContent.trim()),
        imgs:r.querySelectorAll('img').length,scripts:r.querySelectorAll('script').length,
        literalImgText:r.textContent.includes('<img src=x onerror=alert(1)>'),
        openDetails:r.querySelectorAll('details[open]').length,
        phaseHeads:[...r.querySelectorAll('.phase')].map(p=>p.textContent),
        hasWho:r.textContent.includes('Chi ci ha lavorato')&&r.textContent.includes('Ha scritto il codice.'),
        hasIssue:r.textContent.includes('Imprevisti')&&r.textContent.includes('Un test falliva su Linux; corretto.'),
        project:r.textContent.includes('Smoke Roadmap'),
        reload:!!document.getElementById('reloadRoadmap'),
        status:document.querySelector('#roadmapBody [role=status]')?.textContent??''}})()`);
    const activity = await ev(`(()=>{const r=document.getElementById('roadmap');const blk=r.querySelector('li[data-task-id="TASK-006"] .rm-agents');
      const rows=[...(blk?.querySelectorAll('li')??[])].map(li=>({text:li.textContent,cls:li.className}));
      const un=r.querySelector('details.rm-unlinked'),costs=r.querySelector('details.rm-costs');
      const wraps=[...(costs?.querySelectorAll('.rm-scroll')??[])];
      return {title:blk?.querySelector('h5')?.textContent??'',rows,
        unlinkedTitle:un?.querySelector('summary')?.textContent??'',unlinkedOpen:!!un?.open,unlinkedRows:un?.querySelectorAll('li').length??0,
        costsTitle:costs?.querySelector('summary')?.textContent??'',costsOpen:!!costs?.open,costTotal:r.querySelector('#costTotal')?.textContent??'',
        costsText:costs?.textContent??'',tables:costs?.querySelectorAll('table').length??0,
        wrapped:wraps.length>0&&wraps.every(w=>getComputedStyle(w).overflowX==='auto'&&w.querySelector('table')),
        button:document.getElementById('refreshActivity')?.textContent??'',status:document.getElementById('agentsStatus')?.textContent??'',
        statusRole:document.getElementById('agentsStatus')?.getAttribute('role')??'',imgs:r.querySelectorAll('img').length}})()`);
    // Open the secondary sections so the overflow check below also covers their tables.
    await ev(`document.querySelectorAll('#roadmap details.rm-unlinked,#roadmap details.rm-costs').forEach(d=>{d.open=true}); true`);
    await openLensFor('codingtasks');
    // TASK-003c: the approved coding tasks section renders (read-only probe, nothing is submitted).
    const coding = await ev(`(()=>{const s=document.getElementById('codingtasks');if(!s)return null;const cb=document.getElementById('ctAllowBuildTest');
      return {heading:s.querySelector('h2')?.textContent??'',submit:document.getElementById('ctSubmit')?.textContent??'',
        checkboxLabel:document.querySelector('label[for=ctAllowBuildTest]')?.textContent?.trim()??'',checked:cb?.checked??null,
        risk:s.querySelector('.ct-risk')?.textContent??'',statusRole:document.getElementById('ctStatus')?.getAttribute('role')??'',
        imgs:s.querySelectorAll('img,script').length}})()`);
    // Spec 8 #24 (behavioural): hostile task data (error code, sensitive flags, result excerpt, tripwire text) and a hostile patch must
    // render as literal text through the real panel functions, never as markup. api/fetch are stubbed only for the probe and restored.
    const hostileCoding = await ev(`(async()=>{const img='<img src=x onerror=alert(1)>',scr='<script>alert(3)</script>';const savedApi=api,savedFetch=window.fetch;
      try{renderCodingTasks([{id:'ct-hostile',status:'quarantined',error_code:img,sensitive_flags:[img],files_changed:1,duration_ms:1000,estimated_cost_usd:0.01}]);
        const list=document.getElementById('ctList');const listText=list.textContent;const listImgs=list.querySelectorAll('img,script').length;
        api=async()=>({task:{id:'ct-hostile',repository_id:'r',base_sha:'a'.repeat(40),provider:'claude_code',limits:{},result_excerpt:img,tripwire_findings:img,resource_hash_prefix:'abc'}});
        await ctShowDetail({id:'ct-hostile'});const viewer=document.getElementById('ctViewer');const detailText=document.getElementById('ctViewerText').textContent;const detailImgs=viewer.querySelectorAll('img,script').length;
        window.fetch=async()=>({ok:true,status:200,text:async()=>'+'+scr+img});
        await ctShowPatch({id:'ct-hostile'});const patchText=document.getElementById('ctViewerText').textContent;const patchNodes=viewer.querySelectorAll('img,script').length;
        return {listLiteral:listText.includes(img),listImgs,detailLiteral:detailText.includes(img),detailImgs,patchLiteral:patchText.includes(scr)&&patchText.includes(img),patchNodes}}
      catch(e){return {error:String(e)}}
      finally{api=savedApi;window.fetch=savedFetch;ctHideViewer();await loadCodingTasks();}})()`);
    await openLensFor('availability');
    // TASK-005 step 3: the observations list comes from GET /observations (no static table); real sources show a real status,
    // unimplemented ones are never active, and every row carries source/coverage, authorization and last-observation text.
    const obs = await ev(`(()=>{const list=document.getElementById('capabilityList');const rows=[...list.querySelectorAll('.row')];
      const find=t=>rows.find(r=>r.querySelector('.label')?.textContent===t);const pill=r=>r?.querySelector('.pill')?.textContent??'';
      return {count:rows.length,desktop:pill(find('File, finestre e applicazioni aperte')),mic:pill(find('Microfono e audio')),
        runtime:pill(find('Sistema operativo, runtime e processori')),runtimeText:find('Sistema operativo, runtime e processori')?.textContent??'',
        complete:rows.length>0&&rows.every(r=>r.textContent.includes('Fonte: ')&&r.textContent.includes('Autorizzazione: ')&&r.textContent.includes('Ultima osservazione: ')),
        consent:(find('Microfono e audio')?.textContent??'').includes('consenso esplicito'),imgs:list.querySelectorAll('img,script').length}})()`);
    await openLensFor('graph');
    // TASK-015: the graph view draws the real GET /graph as SVG (the connect click loads it and opens the live stream).
    for (let i = 0; i < 20; i++) { if (await ev(`document.querySelectorAll('#gvCanvas .gv-node').length > 0`)) break; await sleep(500); }
    const graph = await ev(`(async()=>{try{const s=document.getElementById('graph');if(!s)return null;const real=await api('/graph');
      const svg=s.querySelector('#gvCanvas svg');const nodes=[...s.querySelectorAll('#gvCanvas .gv-node')];
      const expected=Math.min(real.nodes.length,150);const before=document.getElementById('gvUpdated').textContent;
      const first=nodes[0];first?.dispatchEvent(new MouseEvent('click',{bubbles:true}));
      const box=document.getElementById('gvDetails');const picked=first?.getAttribute('data-id')??'';
      const clicked={visible:!box.classList.contains('hidden'),hasId:box.textContent.includes(picked),hasType:box.textContent.includes('Tipo: '),selected:first?.classList.contains('gv-sel')??false};
      gvScheduleReload();await new Promise(r=>setTimeout(r,2200));
      const kept={visible:!document.getElementById('gvDetails').classList.contains('hidden'),hasId:document.getElementById('gvDetails').textContent.includes(picked),updated:document.getElementById('gvUpdated').textContent};
      gvSelected=null;gvShowDetails();
      const chunkDetect=gvIsEvent('event: rz.assistant.graph.node_changed\\ndata: {}')&&gvIsEvent('data: {}')&&!gvIsEvent(': heartbeat')&&!gvIsEvent(': connected');
      const svgSize=Number(svg?.getAttribute('viewBox')?.split(' ')[2]??0),labelsHidden=getComputedStyle(s.querySelector('.gv-label')).display==='none';
      // A steady burst of events (one every 700ms for 6.5s) must still refresh once, within the 5s max-wait.
      const t0=document.getElementById('gvUpdated').textContent;await new Promise(r=>setTimeout(r,1100));
      for(let i=0;i<9;i++){gvScheduleReload();await new Promise(r=>setTimeout(r,700));}
      const burstUpdated=document.getElementById('gvUpdated').textContent!==t0;clearTimeout(gvReloadTimer);gvPendingSince=0;
      return {chunkDetect,svgSize,labelsHidden,burstUpdated,heading:s.querySelector('h2')?.textContent??'',
        svg:!!svg,svgWidthAttr:svg?.getAttribute('width')??'',viewBox:svg?.getAttribute('viewBox')??'',total:real.nodes.length,expected,drawn:nodes.length,
        focusable:nodes.every(n=>n.getAttribute('tabindex')==='0'&&n.getAttribute('role')==='button'&&(n.getAttribute('aria-label')??'').length>0),
        listItems:s.querySelectorAll('#gvList li').length,listInDetails:!!s.querySelector('details #gvList'),legend:document.getElementById('gvLegend').textContent,
        clicked,kept,before,stream:typeof gvController!=='undefined'&&gvController!==null,live:document.getElementById('gvLive').textContent,
        status:document.getElementById('gvStatus').textContent,imgs:s.querySelectorAll('img,script').length}}catch(e){return {error:String(e)}}})()`);
    // Hostile node text and a failing /graph: node text stays literal, the error is a short Italian message that never echoes the body.
    const graphHostile = await ev(`(async()=>{const img='<img src=x onerror=alert(1)>',savedFetch=window.fetch;try{
      renderGraph({nodes:[{id:img,type:img,label:img,owner:img,status:img,mock:true,metrics:{[img]:img}}],edges:[{id:'e',type:img,source:img,target:img,mock:true}]});gvSelect(img);
      const s=document.getElementById('graph');const text=s.textContent;const imgs=s.querySelectorAll('img,script').length;
      window.fetch=async()=>({ok:false,status:503,text:async()=>'SECRET-BODY',json:async()=>({secret:'SECRET-BODY'})});
      await loadGraph();const msg=document.getElementById('gvStatus').textContent;
      return {literal:text.includes(img),imgs,msg,echoed:s.textContent.includes('SECRET-BODY')}}
      catch(e){return {error:String(e)}}
      finally{window.fetch=savedFetch;gvSelected=null;await loadGraph();}})()`);
    await openLensFor('orchestrator');
    // TASK-046c: "Orchestratore" renders a hostile goal title as text, pause sends PATCH {"status":"paused"} and refreshes, a 401 stops the timer.
    const orcProbe = await ev(`(async()=>{const bad='</p><script>x</script>"q" <img src=x onerror=alert(1)>',savedFetch=window.fetch,calls=[];let mode='ok';try{
      const overview={goals:[{id:'gol-aaaaaaaaaaaa',title:bad,status:'active',steps:[{activity_id:'act-aaaaaaaaaaaa',title:bad,activity_status:'doing',executor_id:'anthropic-api',run_id:'run-1',run_status:'Completed',cost_eur:0.042,certainty:'alta'}]}],truncated:false};
      window.fetch=async(url,opts)=>{calls.push({url:String(url),method:opts?.method,body:opts?.body??null});if(mode==='401')return {ok:false,status:401,text:async()=>''};if(mode==='patchfail'&&opts?.method==='PATCH')return {ok:false,status:409,text:async()=>''};return {ok:true,status:200,text:async()=>JSON.stringify(String(url).includes('/orchestrator/overview')?overview:{})}};
      await orcStart();const s=document.getElementById('orchestrator');const text=s.textContent;const nodes=s.querySelectorAll('img,script').length;
      const btn=[...s.querySelectorAll('button')].find(b=>b.textContent==='Metti in pausa');const before=calls.length;btn.click();
      for(let i=0;i<50&&!calls.slice(before).some(c=>c.url.includes('/orchestrator/overview'));i++)await new Promise(r=>setTimeout(r,20));
      const patch=calls.find(c=>c.method==='PATCH');const refreshed=calls.slice(before).some(c=>c.url.includes('/orchestrator/overview'));
      mode='patchfail';const mark=calls.length;[...s.querySelectorAll('button')].find(b=>b.textContent==='Metti in pausa').click();
      for(let i=0;i<50&&!calls.slice(mark).some(c=>c.url.includes('/orchestrator/overview'));i++)await new Promise(r=>setTimeout(r,20));const failMsg=document.getElementById('orcStatus').textContent;
      mode='401';await orcLoad();const stopped=orcStopped&&orcTimer===null;
      return {literal:text.includes(bad),nodes,cost:text.includes('Costo: € 0,042'),patchUrl:patch?.url??'',patchBody:patch?.body??'',refreshed,failMsg,stopped}}
      catch(e){return {error:String(e)}}
      finally{window.fetch=savedFetch;await orcStart();}})()`);
    await openLensFor('health');
    // TASK D1: the "Salute" section shows the real GET /health (loaded by the connect click); hostile report text stays literal,
    // a rate-limited recheck (429) shows the server's Italian message and keeps the table. fetch is stubbed only for the probe and restored.
    const health = await ev(`(async()=>{const img='<img src=x onerror=alert(1)>',savedFetch=window.fetch;try{
      const s=document.getElementById('health');if(!s)return null;
      const real={rows:s.querySelectorAll('#hlList tbody tr').length,overall:document.getElementById('hlOverall').textContent,meta:document.getElementById('hlMeta').textContent,
        heading:s.querySelector('h2')?.textContent??'',button:document.getElementById('hlRecheck')?.textContent??''};
      renderHealth({checked_at_utc:'2026-10-15T12:00:00Z',overall:img,checks:[{id:img,title_it:img,status:img,detail_it:img,action_it:img}]});
      const text=s.textContent;const imgs=s.querySelectorAll('img,script').length;const cells=s.querySelectorAll('#hlList tbody tr td').length;
      window.fetch=async()=>({ok:false,status:429,text:async()=>JSON.stringify({error:'rate_limited',message:'Controllo appena eseguito: riprova tra 7 secondi.',retry_after_seconds:7})});
      document.getElementById('hlRecheck').click();await new Promise(r=>setTimeout(r,200));
      const limited={state:document.getElementById('hlStatus').dataset.pkState,status:document.querySelector('#hlStatus .pk-detail')?.textContent??'',rows:s.querySelectorAll('#hlList tbody tr').length,disabled:document.getElementById('hlRecheck').disabled};
      return {real,literal:text.includes(img),imgs,cells,limited}}
      catch(e){return {error:String(e)}}
      finally{window.fetch=savedFetch;await loadHealth(false);}})()`);
    await openLensFor('research');
    // TASK-045c: the "Ricerca web" switch shows the real state (off on a fresh data dir, loaded by the connect click); ticking the
    // acknowledgement only enables "Accendi" and no state-changing request is ever sent. fetch is wrapped only for the probe and restored.
    const research = await ev(`(async()=>{const savedFetch=window.fetch,writes=[];try{
      const s=document.getElementById('research');if(!s)return null;
      window.fetch=(u,o)=>{if(o&&o.method&&o.method!=='GET')writes.push(o.method);return savedFetch(u,o)};
      const ack=document.getElementById('rwAck'),btn=document.getElementById('rwToggle');
      const initial={state:document.getElementById('rwState').textContent,button:btn.textContent,disabled:btn.disabled,ack:ack.checked};
      ack.click();const ticked={disabled:btn.disabled,button:btn.textContent};
      ack.click();const unticked={disabled:btn.disabled};
      return {heading:s.querySelector('h2')?.textContent??'',
        help:s.querySelector('p.help')?.textContent??'',ackLabel:s.querySelector('#rwAckRow')?.textContent??'',initial,ticked,unticked,writes:writes.length}}
      catch(e){return {error:String(e)}}
      finally{window.fetch=savedFetch}})()`);
    await openLensFor('opportunities');
    // TASK-045e-b3p: the "Opportunità" section. The real scout request goes to the isolated host (research.web is off on a fresh data dir, so
    // it answers 409 and nothing is started); hostile list data and a failing list are fed through a fetch wrapper that is always restored.
    const opps = await ev(`(async()=>{const saved=window.fetch;const wait=ms=>new Promise(r=>setTimeout(r,ms));try{
      const s=document.getElementById('opportunities');if(!s)return null;
      const base={heading:s.querySelector('h2')?.textContent??'',
        button:document.getElementById('oppScout').textContent,scoutLine:document.getElementById('oppScoutLine').textContent,list:document.getElementById('oppList').textContent};
      document.getElementById('oppScout').click();await wait(1500);const scoutMessage=document.getElementById('oppMessage').textContent;
      const bad='<img src=x onerror=alert(1)>';
      const item={id:'o1',category:bad,title:bad+'x'.repeat(200),evidence:['https://ok.example/a','javascript:alert(1)','data:text/html,x','file:///c:/x'],cost_eur:1,expected_revenue_90d_eur:2,probability:0.5,owner_hours:1,time_to_first_euro_days:3,risk:0.1,fit:0.9,status:'candidate',score:1,breakdown:{ratio:1,base:1,time_factor:1,fit_factor:1,risk_factor:1,score:1}};
      window.fetch=(u,o)=>String(u).includes('/opportunities?limit=5')?Promise.resolve(new Response(JSON.stringify([item]),{status:200})):saved(u,o);
      await oppLoad();const l=document.getElementById('oppList');
      const hostile={literal:l.textContent.includes(bad),imgs:l.querySelectorAll('img').length,scripts:l.querySelectorAll('script').length,anchors:[...l.querySelectorAll('a')].map(a=>a.getAttribute('href')),
        wide:document.documentElement.scrollWidth<=document.documentElement.clientWidth};
      window.fetch=()=>Promise.resolve(new Response('boom',{status:500}));
      await oppLoad();const failed={message:document.getElementById('oppMessage').textContent,roadmapKept:document.getElementById('roadmap').textContent.includes('Fase Alfa')};
      return {...base,scoutMessage,hostile,failed}}
      catch(e){return {error:String(e)}}
      finally{window.fetch=saved;await oppLoad()}})()`);
    await openLensFor('vcBox');
    // TASK-024b: the "Voce" block shows the real state (microphone off, session idle, loaded by the connect click); the push-to-talk
    // button is disabled while the microphone is off, and loading the page sends no state-changing request.
    const voice = await ev(`(()=>{try{
      const s=document.getElementById('vcBox');if(!s)return null;
      const mic=document.getElementById('vcMic'),talk=document.getElementById('vcTalk');
      return {heading:s.querySelector('h3')?.textContent??'',micLabel:s.querySelector('.vc-switch')?.textContent??'',mic:mic.checked,talk:talk.textContent,talkDisabled:talk.disabled,
        state:document.getElementById('vcState').textContent,status:document.getElementById('vcStatus').textContent}}
      catch(e){return {error:String(e)}}})()`);
    // Single-line probe first (before injecting the long value): short 'Sconosciuto' cells.
    const probe = await ev(`[...document.querySelectorAll('.row>.value,.row>.pill')].filter(e=>/Sconosciuto/.test(e.textContent)).map(e=>({h:e.getBoundingClientRect().height,lh:parseFloat(getComputedStyle(e).lineHeight)||parseFloat(getComputedStyle(e).fontSize)*1.2}))`) ?? [];
    // Inject a long unbreakable value into a copy of the first row to test overflow handling.
    await ev(`(()=>{const r=document.querySelector('.row');if(!r)return false;const c=r.cloneNode(true);const v=c.querySelector('.value,.pill');if(v)v.textContent='C:/Users/x/'+'a1b2c3d4e5f6'.repeat(8);r.parentNode.appendChild(c);return true})()`);
    await sleep(300);
    // The injected row sits inside a lens sheet (the sheet body scrolls, not the document): open its lens and measure the body too.
    const rowSection = await ev(`document.querySelector('.row')?.closest('section')?.id ?? ''`);
    if (rowSection) await openLensFor(rowSection);
    const sheetFit = await ev(`(()=>{const b=document.querySelector('.sheet.open .sh-body');return b?{sw:b.scrollWidth,cw:b.clientWidth}:null})()`);
    const info = await ev(`({scrollW: document.documentElement.scrollWidth, clientW: document.documentElement.clientWidth, storage: Object.keys(localStorage).length + Object.keys(sessionStorage).length, leaked: JSON.stringify([Object.entries(localStorage), Object.entries(sessionStorage)]).includes(${JSON.stringify(token)})})`);
    const shot = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: true });
    writeFileSync(join(outDir, `panel-${label}.png`), Buffer.from(shot.result.data, 'base64'));
    // The deliberate scout request above gets a 409 from the host (research.web is off); the browser logs it as a failed resource load.
    const expected409 = l => /status of 409 .*\/v1\/assistant\/opportunities\/scout$/.test(l);
    const errs = [...new Set(logs)].filter(l => !expected409(l)).map(l => l.split(token).join('[redacted]'));
    const railLenses = await ev(`[...document.querySelectorAll('#rail a.lens')].map(a=>a.dataset.lens)`);
    const lensOf = await ev(`(()=>{const out={};for(const id of ${JSON.stringify(Object.values(lensMap).flat().concat('chat'))}){const s=document.getElementById(id);out[id]=s?(s.closest('.sheet')?.dataset.lens??(s.closest('#filo')?'filo':'')):'missing'}return out})()`);
    check(`${label} no-horizontal-scroll`, info.scrollW <= info.clientW && (!sheetFit || sheetFit.sw <= sheetFit.cw), `${info.scrollW}/${info.clientW} sheet=${sheetFit ? sheetFit.sw + '/' + sheetFit.cw : 'none'} (with long-hash row injected)`);
    check(`${label} no-console-errors`, errs.length === 0, errs.slice(0, 3).join(' | '));
    check(`${label} token-not-in-storage`, !info.leaked, `keys=${info.storage}`);
    check(`${label} sse-in-ascolto`, state === 'In ascolto', `state="${state}"`);
    // Battito: the state label is filled after login; no shadow effect anywhere (computed styles); the header stays inside the phone width.
    const battito = await ev(`(()=>{const t=document.getElementById('stateT');const h=document.querySelector('header');
      let effects=0,first='';for(const el of document.querySelectorAll('*')){const c=getComputedStyle(el);if(c.boxShadow!=='none'||c.textShadow!=='none'){effects++;if(!first)first=(el.id||el.tagName)}}
      return {text:t?t.textContent.trim():null,effects,first,headW:h?h.scrollWidth:-1,headC:h?h.clientWidth:-1,docW:document.documentElement.scrollWidth,docC:document.documentElement.clientWidth}})()`);
    check(`${label} battito-state-present`, !!battito?.text, `stateT="${battito?.text}"`);
    check(`${label} no-banned-effects`, battito?.effects === 0, `elements with box-shadow/text-shadow: ${battito?.effects} first=${battito?.first}`);
    if (mobile) check(`${label} battito-phone`, battito?.docW <= battito?.docC && battito?.headC > 0 && battito?.headW <= battito?.headC, `doc=${battito?.docW}/${battito?.docC} header=${battito?.headW}/${battito?.headC}`);
    check(`${label} roadmap-phases`, roadmapText.includes('Fase Alfa') && roadmapText.includes('Fase Beta'), `section=${roadmap ? 'present' : 'missing'}`);
    check(`${label} rail-has-seven-lenses`, JSON.stringify(railLenses) === JSON.stringify(Object.keys(lensMap)), `rail=${JSON.stringify(railLenses)}`);
    check(`${label} roadmap-adesso`, roadmap?.nowCards === 2 && /Compito in corso/.test(roadmap.nowText) && roadmap.nowText.includes('Stiamo scrivendo la pagina.'), `cards=${roadmap?.nowCards}`);
    check(`${label} roadmap-steps-bar-plural-singular`, roadmap?.stepLabels.includes('2 passi fatti su 3') && roadmap.stepLabels.includes('1 passo fatto su 2') && roadmap.stepSegments === 5, `labels=${roadmap?.stepLabels.join(' | ')} segments=${roadmap?.stepSegments}`);
    check(`${label} roadmap-count-plurals`, roadmap?.countText.includes('1 task fatto') && roadmap.countText.includes('2 task in lavorazione') && roadmap.countText.includes('2 task sconosciuti') && roadmap.countText.includes('1 task da fare'), `count="${roadmap?.countText}"`);
    check(`${label} roadmap-chip-sconosciuto`, roadmap?.chips.includes('sconosciuto') && roadmap.chips.includes('fatto') && roadmap.chips.includes('in corso') && roadmap.chips.includes('da fare'), `chips=${roadmap?.chips.join(',')}`);
    check(`${label} roadmap-phase-headings`, roadmap?.phaseHeads.some(p => p.includes('completata il 12/10/2026')) && roadmap.phaseHeads.some(p => p.includes('in corso')), `heads=${roadmap?.phaseHeads.join(' | ')}`);
    check(`${label} roadmap-details`, roadmap?.hasWho && roadmap.hasIssue && roadmap.project && roadmap.reload && roadmap.openDetails >= 1, `who=${roadmap?.hasWho} issue=${roadmap?.hasIssue} open=${roadmap?.openDetails}`);
    check(`${label} roadmap-no-injected-html`, roadmap?.imgs === 0 && roadmap.scripts === 0 && roadmap.literalImgText, `img=${roadmap?.imgs} script=${roadmap?.scripts} literal=${roadmap?.literalImgText}`);
    check(`${label} codingtasks-section`, coding?.heading === 'Compiti di programmazione approvati' && coding.submit === 'Invia per approvazione' && coding.statusRole === 'status' && coding.imgs === 0, `heading="${coding?.heading}" submit="${coding?.submit}"`);
    check(`${label} codingtasks-build-test-opt-in-off`, coding?.checkboxLabel.includes('questa opzione non abilita comandi') && coding.checked === false && coding.risk.length > 0, `label="${coding?.checkboxLabel}" checked=${coding?.checked}`);
    for (const [lens, ids] of Object.entries(lensMap)) for (const id of ids) check(`${label} section-in-lens:${id}`, lensOf[id] === lens, `lens="${lensOf[id]}" expected="${lens}"`);
    check(`${label} section-in-lens:chat`, lensOf.chat === 'filo', `lens="${lensOf.chat}"`);
    check(`${label} codingtasks-hostile-text-is-literal`, !hostileCoding?.error && hostileCoding.listLiteral && hostileCoding.listImgs === 0 && hostileCoding.detailLiteral && hostileCoding.detailImgs === 0, JSON.stringify(hostileCoding));
    check(`${label} codingtasks-hostile-patch-is-literal`, !hostileCoding?.error && hostileCoding.patchLiteral && hostileCoding.patchNodes === 0, JSON.stringify(hostileCoding));
    check(`${label} graph-section-and-nav`, graph?.heading === 'Grafo del sistema' && graph.imgs === 0 && graph.status === '', `heading="${graph?.heading}" status="${graph?.status}"`);
    check(`${label} graph-svg-scales-and-is-accessible`, !graph?.error && graph.svg && graph.svgWidthAttr === '100%' && /^0 0 \d+ \d+$/.test(graph.viewBox) && graph.focusable && graph.listItems === graph.drawn && graph.listInDetails, JSON.stringify(graph));
    check(`${label} graph-svg-node-count`, !graph?.error && graph.drawn >= 1 && graph.drawn === graph.expected, `drawn=${graph?.drawn} total=${graph?.total} expected=${graph?.expected}`);
    check(`${label} graph-legend-counts-mock`, !graph?.error && /\d+ elementi mock/.test(graph.legend) && graph.legend.includes('assistant_core'), `legend="${graph?.legend}"`);
    check(`${label} graph-click-fills-details`, !graph?.error && graph.clicked.visible && graph.clicked.hasId && graph.clicked.hasType && graph.clicked.selected, JSON.stringify(graph?.clicked));
    check(`${label} graph-reload-keeps-selection-and-updates-time`, !graph?.error && graph.kept.visible && graph.kept.hasId && /^aggiornato \d{2}:\d{2}:\d{2}$/.test(graph.kept.updated) && graph.kept.updated !== graph.before, `before="${graph?.before}" after="${graph?.kept?.updated}"`);
    check(`${label} graph-stream-chunk-detection-and-burst-max-wait`, !graph?.error && graph.chunkDetect && graph.burstUpdated, `chunk=${graph?.chunkDetect} burst=${graph?.burstUpdated}`);
    check(`${label} graph-labels-hidden-only-when-too-small`, !graph?.error && graph.labelsHidden === (mobile && graph.svgSize > 450), `mobile=${mobile} size=${graph?.svgSize} hidden=${graph?.labelsHidden}`);
    check(`${label} graph-live-stream-open`, !graph?.error && liveClosed.stream && liveClosed.live === 'Live: connesso', `stream=${liveClosed.stream} live="${liveClosed.live}"`);
    check(`${label} health-section-and-nav`, health?.real?.heading === 'Salute' && health.real.button === 'Ricontrolla' && health.real.rows >= 10 && /^(✔|⚠|✖|\?) \S+/.test(health.real.overall) && health.real.meta.startsWith('Controllato alle'), JSON.stringify(health?.real));
    check(`${label} health-hostile-text-is-literal`, !health?.error && health.literal && health.imgs === 0 && health.cells === 4, JSON.stringify(health));
    check(`${label} health-rate-limited-recheck-shows-italian-message`, !health?.error && health.limited.state === 'error' && health.limited.status === 'Controllo appena eseguito: riprova tra 7 secondi.' && health.limited.rows === 1 && health.limited.disabled === false, JSON.stringify(health?.limited));
    check(`${label} research-section-and-nav`, !research?.error && research?.heading === 'Ricerca web' && research.help.includes('contenuto non fidato') && research.ackLabel.includes('Ho capito: accendo la ricerca web'), JSON.stringify(research));
    check(`${label} research-off-by-default-and-needs-acknowledgement`, !research?.error && research?.initial.state === 'Spenta' && research.initial.button === 'Accendi' && research.initial.disabled === true && research.initial.ack === false && research.ticked.disabled === false && research.ticked.button === 'Accendi' && research.unticked.disabled === true, JSON.stringify(research));
    check(`${label} research-no-enable-request-sent`, !research?.error && research?.writes === 0, `writes=${research?.writes}`);
    check(`${label} opportunities-section-and-nav`, !opps?.error && opps?.heading === 'Opportunità' && opps.button === 'Cerca opportunità' && opps.scoutLine.startsWith('Ultima ricerca:') && opps.list.includes('Nessuna opportunità'), JSON.stringify(opps));
    check(`${label} opportunities-scout-409-readable`, !opps?.error && /Ricerca web spenta|motore di ricerca/.test(opps?.scoutMessage ?? ''), `message="${opps?.scoutMessage}"`);
    check(`${label} opportunities-hostile-text-is-literal`, !opps?.error && opps.hostile.literal && opps.hostile.imgs === 0 && opps.hostile.scripts === 0 && opps.hostile.anchors.length === 1 && opps.hostile.anchors[0] === 'https://ok.example/a' && opps.hostile.wide, JSON.stringify(opps?.hostile));
    check(`${label} opportunities-list-error-keeps-page`, !opps?.error && opps.failed.message === 'Errore del servizio (HTTP 500).' && opps.failed.roadmapKept, JSON.stringify(opps?.failed));
    check(`${label} voice-block-off-by-default`, !voice?.error && voice?.heading === 'Voce' && voice.micLabel.includes('Microfono') && voice.mic === false && voice.talk === 'Tieni premuto per parlare' && voice.talkDisabled === true && voice.state === 'Inattivo' && voice.status === '', JSON.stringify(voice));
    check(`${label} graph-hostile-text-and-error-body`,!graphHostile?.error && graphHostile.literal && graphHostile.imgs === 0 && /^Il servizio non ha restituito il grafo \(errore 503\)\.$/.test(graphHostile.msg) && !graphHostile.echoed, JSON.stringify(graphHostile));
    check(`${label} orchestrator-hostile-title-is-text`, !orcProbe?.error && orcProbe.literal && orcProbe.nodes === 0 && orcProbe.cost, JSON.stringify(orcProbe).slice(0, 200));
    check(`${label} orchestrator-pause-patches-and-refreshes`, !orcProbe?.error && orcProbe.patchUrl.endsWith('/v1/assistant/goals/gol-aaaaaaaaaaaa') && orcProbe.patchBody === '{"status":"paused"}' && orcProbe.refreshed, `url=${orcProbe?.patchUrl} body=${orcProbe?.patchBody}`);
    check(`${label} orchestrator-failed-patch-stays-visible`, !orcProbe?.error && orcProbe.failMsg === 'Errore HTTP 409', `msg=${orcProbe?.failMsg}`);
    check(`${label} orchestrator-401-stops-polling`, !orcProbe?.error && orcProbe.stopped, `stopped=${orcProbe?.stopped}`);
    check(`${label} observations-listed`, obs.count >= 14 && obs.complete && obs.imgs === 0, `rows=${obs.count} complete=${obs.complete}`);
    check(`${label} observations-never-claim-unimplemented`, obs.desktop === 'Non collegato' && obs.mic === 'Non attivo' && obs.consent, `desktop="${obs.desktop}" mic="${obs.mic}" consent=${obs.consent}`);
    check(`${label} observations-real-source-active-with-time`, obs.runtime === 'Attivo' && !obs.runtimeText.includes('mai o sconosciuta'), `runtime="${obs.runtime}"`);
    check(`${label} roadmap-no-error-line`, roadmap?.status === '', `status="${roadmap?.status}"`);
    check(`${label} roadmap-warning-line`, roadmapText.includes('Alcune voci della roadmap non sono complete (2 avvisi).'), 'expected two unknown_status warnings (plural)');
    const [mainRow, subRow] = activity.rows;
    check(`${label} agents-block-two-rows`, activity.title === 'Agenti al lavoro' && activity.rows.length === 2, `title="${activity.title}" rows=${activity.rows.length}`);
    check(`${label} agents-main-row`, !!mainRow && mainRow.text.includes('Coordinatore') && mainRow.text.includes('sessione principale') && mainRow.text.includes('completato') && /il \d{2}\/\d{2}\/\d{4} alle \d{2}:\d{2}/.test(mainRow.text) && /(\d+|meno di 1) min|sconosciuta/.test(mainRow.text) && /0 file modificati/.test(mainRow.text), `row="${mainRow?.text}"`);
    check(`${label} agents-subagent-indented`, !!subRow && subRow.text.includes('Implementatore') && /\bd1\b/.test(subRow.cls) && !/\bd1\b/.test(mainRow?.cls ?? ''), `row="${subRow?.text}" class="${subRow?.cls}"`);
    check(`${label} agents-description-is-text`, !!subRow && subRow.text.includes('<img src=x onerror=alert(1)>') && activity.imgs === 0, `img=${activity.imgs}`);
    check(`${label} agents-unlinked-card`, activity.unlinkedTitle.includes('Agenti non collegati a un task') && !activity.unlinkedOpen && activity.unlinkedRows === 1, `rows=${activity.unlinkedRows} open=${activity.unlinkedOpen}`);
    check(`${label} agents-refresh-button-and-status`, activity.button === 'Aggiorna elenco agenti' && activity.statusRole === 'status' && activity.status.startsWith('Ultimo aggiornamento:'), `button="${activity.button}" status="${activity.status}"`);
    check(`${label} budget-per-model-table-booked-row-is-text`, !!budModels && budModels.rows === 1 && budModels.text.includes(hostileUsageSource) && /1.?234/.test(budModels.text) && budModels.text.includes('567') && ['Modello', 'Chiamate', 'Token in', 'Token out'].every(h => budModels.head.includes(h)) && budModels.imgs === 0, `rows=${budModels?.rows} imgs=${budModels?.imgs} head=${JSON.stringify(budModels?.head)} text="${budModels?.text}"`);
    check(`${label} budget-per-model-table-empty-state`, !!budEmpty && !budEmpty.error && budEmpty.rows === 1 && budEmpty.text === 'Nessun utilizzo', JSON.stringify(budEmpty));
    check(`${label} costs-secondary-collapsed`, activity.costsTitle.includes('Costi e consumi') && !activity.costsOpen, `open=${activity.costsOpen}`);
    check(`${label} costs-total-known`, /^circa \$\d/.test(activity.costTotal) && !activity.costTotal.includes('sconosciuto'), `total="${activity.costTotal}"`);
    check(`${label} costs-price-list-and-tables`, /listino del \d{2}\/\d{2}\/\d{4} \(versione \S+\)/.test(activity.costsText) && activity.tables === 3 && activity.wrapped, `tables=${activity.tables} wrapped=${activity.wrapped}`);
    check(`${label} costs-per-model-table-and-footnote`, activity.costsText.includes('Per modello') && activity.costsText.includes('Durata media run') && activity.costsText.includes('Totale') && /Costi stimati dal listino \S+; latenza per chiamata non registrata\./.test(activity.costsText), `text="${activity.costsText.slice(-260)}"`);
    await openLensFor('roadmap');
    // Hostile activity data: a forged chain of 5000 parent links must render fully without overflowing the stack (indent capped at d3),
    // and an error while applying activity must only set the agents status line, never replace the roadmap.
    const hostile = await ev(`(async()=>{try{const runs=[];for(let i=0;i<5000;i++)runs.push({id:'s/'+i,parent_run_id:i?'s/'+(i-1):null,agent_type:'x',outcome:'running'});
      const ul=rmRunList(runs);const deepest=ul.querySelectorAll('li.d3').length;const deeper=ul.querySelectorAll('li.d4,li.d5').length;
      const saved=rmActivity;rmActivity={get tasks(){throw new Error('forged')}};renderRoadmap(await api('/roadmap'));
      const afterError={status:document.getElementById('agentsStatus').textContent,roadmapKept:document.getElementById('roadmapBody').textContent.includes('Fase Alfa')};
      rmActivity=saved;return {rows:ul.querySelectorAll('li').length,deepest,deeper,afterError}}catch(e){return {error:String(e)}}})()`);
    await ev(`loadAgentActivity().then(()=>true)`);
    check(`${label} agents-hostile-chain-and-render-error`, !hostile.error && hostile.rows === 5000 && hostile.deepest === 4997 && hostile.deeper === 0 && hostile.afterError.status === 'Elenco agenti non disponibile' && hostile.afterError.roadmapKept, JSON.stringify(hostile));
    const multi = probe.filter(p => p.h > 1.5 * p.lh);
    check(`${label} sconosciuto-single-line`, multi.length === 0, `cells=${probe.length} multiline=${multi.length}`);
    return { label, width, info: { scrollW: info.scrollW, clientW: info.clientW, storageKeys: info.storage }, sconosciutoCells: probe.length, errors: errs };
  }
  const runs = [await run('desktop', 1366, 900, false), await run('mobile', 390, 844, true)];

  // Roadmap states beyond the fixture served to the runs above. The host reads docs/ROADMAP.json on every request,
  // so the temp source root is edited in place (never the repository) and the "Ricarica" button reloads it.
  if (sourceRoot) {
    const doc = phases => JSON.stringify({ version: 1, updated_at: '2026-10-13T13:40:00+02:00', project: 'Smoke Roadmap', phases });
    const pausedOnly = doc([{ id: 'p1', title: 'Fase Pausa', status: 'in_progress', tasks: [
      { id: 'TASK-P1', title: 'Compito fermo', status: 'paused', now: 'Fermo in attesa.', steps: [{ title: 'Uno', status: 'todo' }, { title: 'Due', status: 'todo' }] },
      { id: 'TASK-P2', title: 'Stato strano', status: 'quasi' }] }]);
    const todoOnly = doc([{ id: 'p1', title: 'Fase Futura', status: 'todo', tasks: [{ id: 'TASK-F1', title: 'Compito futuro', status: 'todo' }] }]);
    const snapshot = () => ev(`(()=>{const r=document.getElementById('roadmap');return {text:r?.textContent??'',status:r.querySelector('#roadmapBody [role=status]')?.textContent??'',
      nowCards:r.querySelectorAll('.now').length,pauseCards:r.querySelectorAll('.now.pause').length,
      stepLabels:[...r.querySelectorAll('.now .steps')].map(s=>s.getAttribute('aria-label')),countText:r.querySelector('.count')?.textContent??'',
      openDetails:r.querySelectorAll('details[open]').length,scrollW:document.documentElement.scrollWidth,clientW:document.documentElement.clientWidth}})()`);
    const reload = async until => { await ev(`document.getElementById('reloadRoadmap').click(); true`);
      let s; for (let i = 0; i < 20; i++) { s = await snapshot(); if (until(s)) break; await sleep(300); } return s; };

    for (const [label, width, height, mobile] of [['desktop', 1366, 900, false], ['mobile', 390, 844, true]]) {
      logs = [];
      rmSync(checkedRoadmapFile(sourceRoot), { force: true });
      await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile });
      await send('Page.navigate', { url: `${base}/assistant` }); await sleep(1500);
      await ev(`document.getElementById('token').value = ${JSON.stringify(token)}; document.getElementById('connect').click(); true`);
      let missing; for (let i = 0; i < 20; i++) { missing = await snapshot(); if (missing.status) break; await sleep(500); }
      check(`${label} roadmap-missing-file-message`, missing.status === 'Il file della roadmap (docs/ROADMAP.json) non esiste ancora.' && missing.nowCards === 0, `status="${missing.status}"`);
      check(`${label} roadmap-missing-file-no-horizontal-scroll`, missing.scrollW <= missing.clientW, `${missing.scrollW}/${missing.clientW}`);

      writeFileSync(checkedRoadmapFile(sourceRoot), pausedOnly);
      const paused = await reload(s => s.text.includes('Compito fermo'));
      check(`${label} roadmap-paused-fallback`, paused.nowCards === 1 && paused.pauseCards === 1 && !paused.text.includes('Nessun task in corso') && paused.stepLabels.includes('0 passi fatti su 2') && paused.openDetails >= 1, `cards=${paused.nowCards} pause=${paused.pauseCards} labels=${paused.stepLabels.join('|')}`);
      check(`${label} roadmap-singular-forms`, paused.text.includes('(1 avviso).') && paused.countText.includes('1 task in pausa') && paused.countText.includes('1 task sconosciuto'), `count="${paused.countText}"`);
      check(`${label} roadmap-reload-clears-error`, paused.status === '', `status="${paused.status}"`);

      writeFileSync(checkedRoadmapFile(sourceRoot), todoOnly);
      const idle = await reload(s => s.text.includes('Compito futuro'));
      check(`${label} roadmap-no-current-task`, idle.text.includes('Nessun task in corso in questo momento.') && idle.nowCards === 0, `cards=${idle.nowCards}`);

      const errs = [...new Set(logs)].map(l => l.split(token).join('[redacted]'));
      check(`${label} roadmap-states-no-console-errors`, errs.length === 0, errs.slice(0, 3).join(' | '));
    }
  }
  writeFileSync(join(outDir, 'summary.json'), JSON.stringify({ browser, results, runs }, null, 2));
} catch (e) {
  check('smoke-run', false, String(e.message ?? e).split(token).join('[redacted]'));
}
cleanup();
try { rmSync(profile, { recursive: true, force: true }); } catch {}
const failed = results.filter(r => !r.ok).length;
console.log(`${failed ? 'FAIL' : 'PASS'} smoke-panel ${results.length - failed}/${results.length} checks; out=${outDir}`);
process.exit(failed ? 1 : 0);
