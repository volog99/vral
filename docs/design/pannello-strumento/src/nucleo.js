/* =====================================================================
   NUCLEO shell (spec §5) — header, modes, docked detail column, bottom strip
   (ticker · 24 h timeline · vitals), invisible-observation rules, live state.
   Events come from Ticker (prototype: generated; product: GET /graph/events).
   ===================================================================== */
const FAM = { assistant_core: 'core', model: 'model', provider: 'model', executor: 'agent', ryzhuk_os: 'agent', task: 'agent', tool: 'tool', mcp_server: 'tool', memory: 'mem', permission: 'sec', audit: 'sec', event: 'event' };
const FAMC = { core: '--c-core', model: '--c-model', agent: '--c-agent', tool: '--c-tool', mem: '--c-mem', sec: '--c-sec', event: '--c-event' };
const FAMN = { core: 'Nucleo', model: 'Modelli', agent: 'Agenti e lavori', tool: 'Strumenti', mem: 'Memoria', sec: 'Sicurezza e permessi', event: 'Eventi' };
const TYPEN = { assistant_core: 'nucleo', model: 'modello', provider: 'fornitore API', executor: 'esecutore', ryzhuk_os: 'sistema collegato', task: 'missione', tool: 'strumento', mcp_server: 'server MCP', memory: 'memoria', permission: 'permesso', audit: 'registro', event: 'evento' };

/* ---------- Ticker: one event source for Rete, Comunicazioni, strip ---------- */
const TPL = [
  { f: 'assistant_core', to: 'model:qwen2.5-7b', type: 'chat.turn', text: 'risposta al proprietario · 412 token', tok: [380, 520], ms: [900, 1800], ctx: 'chat' },
  { f: 'assistant_core', to: 'executor:claude-code', type: 'mission.step', text: 'M-118 passo 2/4 «Raccogliere fonti pubbliche»', tok: [900, 1400], ms: [200, 400], ctx: 'mission' },
  { f: 'tool:fs.read', to: 'permission:read_files', type: 'policy.check', text: 'consentito · leggere ./sito/contenuti (R-07)', tok: [0, 0], ms: [2, 9], ctx: 'policy' },
  { f: 'assistant_core', to: 'tool:web.fetch', type: 'tool.call', text: 'ricerca «studi di architettura Milano»', tok: [60, 90], ms: [700, 1600], ctx: 'tool' },
  { f: 'tool:web.fetch', to: 'assistant_core', type: 'tool.result', text: '7 fonti pubbliche · 1 istruzione nascosta ignorata', tok: [2100, 3200], ms: [5, 20], ctx: 'result' },
  { f: 'assistant_core', to: 'memory', type: 'memory.recall', text: '5 ricordi pertinenti su «budget»', tok: [20, 40], ms: [30, 80], ctx: 'recall' },
  { f: 'assistant_core', to: 'model:openrouter-mix', type: 'model.route', text: 'valutazione clienti → OpenRouter · stima 0,02 €', tok: [0, 0], ms: [3, 6], ctx: 'route' },
  { f: 'tool:shell.run', to: 'permission:execute_commands', type: 'policy.check', text: 'NEGATO · email.send senza approvazione (R-12)', tok: [0, 0], ms: [2, 6], ctx: 'deny', denied: true },
  { f: 'permission:execute_commands', to: 'audit', type: 'audit.append', text: 'firma #a91f · catena integra', tok: [0, 0], ms: [1, 3], ctx: 'audit' },
  { f: 'model:openrouter-mix', to: 'provider:openrouter', type: 'calls_api', text: 'POST /chat/completions · 0,01 €', tok: [600, 900], ms: [900, 2400], ctx: 'api' },
];
const Ticker = {
  items: [], seq: 1000, timer: null, r: rng(42),
  reset() {
    this.items = []; clearInterval(this.timer);
    if (D.real) REAL.events.forEach(e => this.items.unshift({ id: this.seq++, t: new Date(e.time), from: 'assistant_core', to: e.subject.split('/').pop(), type: e.type.replace('rz.assistant.', ''), text: (e.data.action || '') + ' · rischio ' + ({ low: 'basso', medium: 'medio', high: 'alto' }[e.rzrisk] || e.rzrisk), tok: 0, ms: 0, ctx: 'real', raw: e }));
    else for (let i = 0; i < 40; i++) this.push(new Date(NOW - (40 - i) * 1700), true);
    if (D.rate && !D.status.stopped && !D.status.offline) this.timer = setInterval(() => { if (!document.hidden) for (let k = 0; k < Math.max(1, Math.round(D.rate * this.r())); k++) this.push(new Date()); }, 900);
  },
  push(t, silent) {
    const p = TPL[this.r() * TPL.length | 0], a = p.tok, b = p.ms;
    const e = { id: this.seq++, t, from: p.f, to: p.to, type: p.type, text: p.text, tok: a[0] + (this.r() * (a[1] - a[0]) | 0), ms: b[0] + (this.r() * (b[1] - b[0]) | 0), ctx: p.ctx, denied: !!p.denied };
    this.items.unshift(e); if (this.items.length > 400) this.items.pop();
    if (!silent) { Bus.emit('evt', e); if (e.denied || this.r() < .08) Logo.kick(); }
  },
};
Bus.on('data', () => Ticker.reset());

const dockClose = () => isPhone() ? h('button.btn', { style: { alignSelf: 'flex-end' }, onclick: () => $('#dock').classList.remove('open') }, 'Chiudi dettaglio') : document.createTextNode('');
const Nucleo = {
  mode: 'rete', el: null, paused: false, replay: null,
  rules: () => h('div', h('p.sub', 'Guardi una copia in sola lettura. L’assistente non riceve nessun segnale che lo stai osservando.'),
    h('ol', h('li', 'Nessuna lettura dal pannello genera eventi, entra nel contesto di un modello o nella memoria.'), h('li', 'I tuoi accessi vanno in un registro separato che solo tu vedi (Sicurezza → Accessi).'),
      h('li', 'Intervenire invece si vede: pausa, blocco, correzioni e «Ferma tutto» cambiano il comportamento e restano nel registro firmato.'))),
  build() {
    const el = $('#nucleo'); this.el = el;
    el.replaceChildren(
      h('header.n-head', h('div.ttl', h('h2#nTitle', { tabindex: '-1' }, 'Nucleo'), h('p#nSub')),
        h('div.modes', { role: 'tablist', 'aria-label': 'Vista del Nucleo' }, [['rete', 'Rete'], ['com', 'Comunicazioni'], ['mem', 'Memoria']].map(([k, t]) => h('button', { role: 'tab', 'data-m': k, 'aria-selected': 'false', onclick: () => this.setMode(k), onkeydown: e => { const o = ['rete', 'com', 'mem'], i = o.indexOf(k); if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') { e.preventDefault(); const j = o[(i + (e.key === 'ArrowRight' ? 1 : 2)) % 3]; this.setMode(j); $(`.modes [data-m=${j}]`).focus(); } } }, t))),
        h('button.nbadge.stealth', { 'aria-haspopup': 'dialog', onclick: e => Pop.show(e.currentTarget, [h('h4.lbl', 'Osservazione invisibile'), this.rules()], { id: 'stealthPop' }) }, icon('eyeoff'), h('span.t', 'Osservazione invisibile')),
        h('span.nbadge.live#nLive', { role: 'status' }, h('i.sq'), h('span.t#nLiveT', 'dal vivo')),
        h('button.btn#nAnim', { onclick: () => this.toggleAnim(), 'aria-pressed': 'false' }, icon('pause', ''), h('span', 'Ferma animazione')),
        h('button.btn', { onclick: () => openView('filo'), 'aria-label': 'Chiudi il Nucleo' }, 'Chiudi', h('kbd.esc', 'Esc'))),
      h('div.n-body', h('div.stage#stage'), h('aside.dock#dock', { 'aria-label': 'Dettaglio' })),
      h('footer.n-strip', h('div.ticker#ticker', { 'aria-label': 'Ultimi eventi', role: 'log' }),
        h('div.tl', h('div.tlrow', h('span', '−24 h'), h('div.hist#hist', { role: 'img', 'aria-label': 'Densità degli eventi nelle ultime 24 ore' }), h('span', { style: { color: 'var(--danger)' } }, 'ora'), h('button.btn#nReplay', { onclick: () => this.toggleReplay() }, icon('play', ''), 'Riavvolgi')),
          h('div.vit#vit'))));
    const hist = $('#hist'); const r = rng(9);
    for (let i = 0; i < 96; i++) hist.append(h('i' + (i > 88 ? '.recent' : ''), { style: { height: (D.real ? (i > 92 ? 18 : 3) : 10 + Math.abs(Math.sin(i / 9)) * 55 + r() * 30) + '%' } }));
    hist.append(h('span.head'));
  },
  open(mode, opts = {}) {
    if (!this.el || this.el.dataset.k !== D.key) { this.build(); this.el.dataset.k = D.key; }
    this.el.hidden = false; $('#app').classList.add('wide');
    if (!Layers.has('nucleo')) Layers.open('nucleo', this.el, { under: [$('#filo'), $('#sheet')], focus: () => $('#nTitle').focus(), onClose: () => this.close() });
    this.setMode(mode, opts);
  },
  close() { this.el.hidden = true; $('#app').classList.remove('wide'); Rete.stop(); Mem.stop(); if (View.current === 'nucleo') { View.current = 'filo'; syncNav(); } },
  setMode(m, opts = {}) {
    this.mode = m;
    $$('.modes button').forEach(b => b.setAttribute('aria-selected', String(b.dataset.m === m)));
    $('#nTitle').textContent = { rete: 'Nucleo · Rete', com: 'Nucleo · Comunicazioni', mem: 'Nucleo · Memoria' }[m];
    $('#nSub').textContent = { rete: 'Chi parla con chi, adesso. Ogni scia è un messaggio vero tra modelli, agenti, strumenti, memoria e permessi.', com: 'Ogni messaggio completo: cosa ha visto, cosa ha prodotto e perché.', mem: 'Tutto ciò che l’assistente ricorda. Trascina per ruotare, scegli una stella per leggerla.' }[m];
    Rete.stop(); Mem.stop(); Pop.hide(); $('#dock').classList.remove('open');
    ({ rete: () => Rete.mount(opts), com: () => Com.mount(opts), mem: () => Mem.mount(opts) })[m]();
    this.strip(); syncNav();
  },
  strip() {
    const t = $('#ticker'); if (!t) return; t.textContent = '';
    Ticker.items.slice(0, 5).forEach(e => t.append(h('div', { style: { '--c': `var(${FAMC[FAM[(Rete.byId?.[e.from] || {}).type] || 'core'] || '--c-core'})` } }, hhmmss(e.t) + ' ', h('b', 'rz.' + e.type), ' → ' + e.text)));
    if (!Ticker.items.length) t.append(h('div', 'Nessun evento ancora.'));
    const v = $('#vit'), w = D.system.hw; v.textContent = '';
    const wave = c => { const g = S('svg', { viewBox: '0 0 72 16', 'aria-hidden': 'true' }); let d = '', y = 8; const r = rng(Ticker.seq); for (let i = 0; i < 24; i++) { y = Math.max(2, Math.min(14, y + (r() - .5) * 7)); d += (i ? 'L' : 'M') + (i * 3.1).toFixed(1) + ' ' + y.toFixed(1); } g.append(S('path', { d, fill: 'none', stroke: c, 'stroke-width': 1.2 })); return g; };
    [['CPU', w.cpu, '%', '--c-model'], ['GPU', w.gpu, '%', '--c-agent']].forEach(([l, x, u, c]) => v.append(h('span', l + ' ', x == null ? null : wave(cssv(c)), ' ', h('b', x == null ? '—' : x + u))));
    v.append(h('span', 'RAM ', h('b', w.ram ? `${w.ram[0]} / ${w.ram[1]} GB` : '—')), h('span', 'modello locale ', h('b', w.tps == null ? '—' : w.tps + ' tok/s')), h('span', 'messaggi/min ', h('b', String(D.rate ? 60 * D.rate + 14 : 0))));
    this.liveState();
  },
  liveState() {
    const b = $('#nLive'), t = $('#nLiveT'); if (!b) return;
    const s = this.replay ? 'replay' : (Motion.paused || Motion.reduce) ? 'paused' : (!D.rate || D.status.stopped || D.status.offline) ? 'quiet' : 'live';
    b.dataset.s = s; t.textContent = { live: 'dal vivo', replay: 'riproduzione ' + (this.replay ? hhmm(this.replay.t) : ''), paused: 'animazione ferma', quiet: D.status.stopped ? 'fermato' : D.status.offline ? 'scollegato' : 'nessun traffico' }[s];
    const a = $('#nAnim'); if (a) { a.setAttribute('aria-pressed', String(Motion.paused)); a.replaceChildren(icon(Motion.paused ? 'play' : 'pause', ''), h('span', Motion.paused ? 'Riprendi animazione' : 'Ferma animazione')); a.hidden = Motion.reduce; }
  },
  toggleAnim() { Motion.paused = !Motion.paused; Bus.emit('motion'); this.liveState(); },
  toggleReplay() {
    if (this.replay) { clearInterval(this.replay.iv); this.replay = null; $('#hist .head').style.right = '0'; this.liveState(); return; }
    const t0 = Date.now() - 24 * 3600e3; this.replay = { t: new Date(t0), iv: null }; let k = 0;
    this.replay.iv = setInterval(() => { k++; this.replay.t = new Date(t0 + k * 3600e3 / 4); $('#hist .head').style.right = (100 - k / 96 * 100) + '%'; if (k % 2) Ticker.push(this.replay.t); this.liveState(); if (k >= 96) this.toggleReplay(); }, Motion.reduce ? 20 : 120);
    this.liveState();
  },
};
Bus.on('evt', () => { if (Layers.has('nucleo')) { Nucleo.strip(); } });
Bus.on('motion', () => { Nucleo.liveState(); if (Layers.has('nucleo')) ({ rete: () => Rete.kick(), mem: () => Mem.kick(), com: () => 0 })[Nucleo.mode]?.(); });
