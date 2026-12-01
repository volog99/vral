/* =====================================================================
   RETE (spec §5.1) — instrument dial, family sectors, BFS rings, orphan and
   overflow aggregation (level of detail), label collision avoidance with
   knock-out backgrounds, keyboard-reachable node list in the dock.
   ===================================================================== */
const SECT = { model: -90, agent: -18, sec: 62, mem: 118, tool: 180, event: -145 };
const RING = [0, .36, .64, .88];
const MAXRING = 9;                       // more nodes than this in a ring/family → aggregate the rest
const Rete = {
  cv: null, ctx: null, W: 0, H: 0, nodes: [], edges: [], byId: {}, sel: null, parts: [], raf: 0, flash: {}, labels: [],
  model() {
    const raw = D.graph, nodes = raw.nodes.map(n => ({ ...n })), ids = new Set(nodes.map(n => n.id));
    D.executors.forEach(x => { const id = 'executor:' + x.id; if (!ids.has(id)) { nodes.push({ id, type: 'executor', label: x.display_name.replace(' (', ' · ').replace(')', ''), status: x.status || (x.is_available ? 'idle' : 'offline'), reason: x.reason, metrics: { runs: x.run_count } }); ids.add(id); } });
    const edges = raw.edges.filter(e => ids.has(e.source) && ids.has(e.target));
    const adj = {}; edges.forEach(e => { (adj[e.source] ||= []).push(e.target); (adj[e.target] ||= []).push(e.source); });
    const depth = { assistant_core: 0 }, q = ['assistant_core'];
    while (q.length) { const c = q.shift(); (adj[c] || []).forEach(n => { if (depth[n] == null) { depth[n] = depth[c] + 1; q.push(n); } }); }
    nodes.forEach(n => { n.fam = FAM[n.type] || 'event'; n.depth = depth[n.id] ?? 99; n.deg = (adj[n.id] || []).length; n.adj = adj[n.id] || []; });
    /* aggregate orphans and overflow per (family, ring) */
    const out = [], groups = {};
    nodes.forEach(n => { if (n.fam === 'core') return out.push(n); (groups[n.fam + '|' + (n.depth === 99 ? 'o' : Math.min(n.depth, 3))] ||= []).push(n); });
    Object.entries(groups).forEach(([k, list]) => {
      const [fam, d] = k.split('|'); list.sort((a, b) => (b.status === 'active') - (a.status === 'active') || b.deg - a.deg);
      let keep = d === 'o' ? [] : list.slice(0, MAXRING), rest = d === 'o' ? list : list.slice(MAXRING);
      if (rest.length === 1) { if (d === 'o') rest[0].orphan = true; keep = keep.concat(rest); rest = []; }
      out.push(...keep);
      if (rest.length) out.push({ id: 'agg:' + k, type: 'aggregate', fam, depth: d === 'o' ? 99 : +d, orphan: d === 'o', label: d === 'o' ? `${rest.length} ${fam === 'sec' ? 'permessi' : 'nodi'} senza collegamenti` : `+${rest.length} ${FAMN[fam].toLowerCase()}`, members: rest, status: 'idle', deg: 0, adj: [] });
    });
    const keepIds = new Set(out.map(n => n.id)), redirect = {};
    out.filter(n => n.members).forEach(a => a.members.forEach(m => redirect[m.id] = a.id));
    this.nodes = out; this.byId = Object.fromEntries(out.map(n => [n.id, n]));
    nodes.forEach(n => { if (!keepIds.has(n.id)) this.byId[n.id] = this.byId[redirect[n.id]]; });
    const seen = new Set();
    this.edges = edges.map(e => [this.byId[e.source], this.byId[e.target], e.type]).filter(([a, b]) => a && b && a !== b).filter(([a, b]) => { const k = a.id + '>' + b.id; if (seen.has(k)) return false; seen.add(k); return true; });
    this.raw = nodes;
  },
  layout() {
    const r = this.cv.getBoundingClientRect(), dpr = devicePixelRatio || 1; this.W = r.width; this.H = r.height;
    this.cv.width = this.W * dpr; this.cv.height = this.H * dpr; this.ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    const phone = isPhone(); this.cx = this.W / 2; this.cy = this.H / 2 - (phone ? 0 : 8);
    this.RX = (this.W / 2 - (phone ? 24 : 70)) / .9; this.RY = (this.H / 2 - 30) / .9; if (phone) this.RX = this.RY = Math.min(this.RX, this.RY);
    const P = (a, rr) => [this.cx + Math.cos(a) * rr * this.RX, this.cy + Math.sin(a) * rr * this.RY];
    const core = this.byId.assistant_core; [core.x, core.y] = [this.cx, this.cy]; core.r = 15; core.a = 0;
    const ORDER = ['model', 'agent', 'sec', 'mem', 'tool', 'event'];
    /* ring 1: the whole circle shared by families, proportional to their size, one empty slot between families */
    const r1 = this.nodes.filter(n => n.depth === 1 && n.fam !== 'core').sort((a, b) => ORDER.indexOf(a.fam) - ORDER.indexOf(b.fam) || (b.status === 'active') - (a.status === 'active'));
    const fams = [...new Set(r1.map(n => n.fam))], slots = r1.length + fams.length, step = Math.PI * 2 / Math.max(slots, 8);
    let k = 0; const famA = {};
    const first = r1.filter(n => n.fam === fams[0]).length, a0 = -Math.PI / 2 - (first - 1) * step / 2;
    fams.forEach(f => { const list = r1.filter(n => n.fam === f); famA[f] = a0 + (k + (list.length - 1) / 2) * step; list.forEach(n => { n.a = a0 + k * step; [n.x, n.y] = P(n.a, RING[1]); n.r = 7; k++; }); k++; });
    /* deeper rings: at the mean angle of their parents, then pushed apart (min arc 38 px) */
    [2, 3].forEach(d => {
      const ring = this.nodes.filter(n => !n.orphan && (n.depth === d || (d === 3 && n.depth > 3 && n.depth < 99)));
      ring.forEach(n => { const ps = n.adj.map(id => this.byId[id]).filter(q => q && q.depth < n.depth && q.a != null); n.a = ps.length ? Math.atan2(ps.reduce((t, q) => t + Math.sin(q.a), 0), ps.reduce((t, q) => t + Math.cos(q.a), 0)) : famA[n.fam] ?? 0; });
      const rad = RING[d] * Math.min(this.RX, this.RY), min = 38 / rad;
      ring.sort((x, y) => x.a - y.a);
      for (let it = 0; it < 30; it++) for (let i = 0; i + 1 < ring.length; i++) { const x = ring[i], y = ring[i + 1], gap = y.a - x.a; if (gap < min) { const m = (min - gap) / 2; x.a -= m; y.a += m; } }
      ring.forEach(n => { [n.x, n.y] = P(n.a, RING[d]); n.r = n.type === 'aggregate' ? 9 : 6; });
    });
    /* orphans: outer ring, next to their family's sector */
    this.nodes.filter(n => n.orphan).forEach(n => { n.a = (famA[n.fam] ?? SECT[n.fam] * Math.PI / 180) + .35; [n.x, n.y] = P(n.a, RING[3]); n.r = 9; });
    this.placeLabels();
  },
  placeLabels() {
    const c = this.ctx; c.font = '500 11px ' + cssv('--mono'); this.labels = [];
    const boxes = this.nodes.map(n => [n.x - n.r - 3, n.y - n.r - 3, n.x + n.r + 3, n.y + n.r + 3]);
    const hit = (b, list) => list.some(o => b[0] < o[2] && b[2] > o[0] && b[1] < o[3] && b[3] > o[1]);
    const order = [...this.nodes].sort((a, b) => (a === this.sel ? -1 : 0) || a.depth - b.depth || b.deg - a.deg);
    order.forEach(n => {
      const t = (n.type === 'aggregate' ? n.label : n.label).toUpperCase(), w = c.measureText(t).width + 8, hh = 16;
      const cands = [[n.x - w / 2, n.y + n.r + 5], [n.x - w / 2, n.y - n.r - 5 - hh], [n.x + n.r + 6, n.y - hh / 2], [n.x - n.r - 6 - w, n.y - hh / 2]];
      for (const [x, y] of cands) { const b = [x, y, x + w, y + hh]; if (x < 2 || y < 2 || x + w > this.W - 2 || y + hh > this.H - 2) continue; if (!hit(b, this.labels.map(l => l.b)) && !hit(b, boxes.filter((_, i) => this.nodes[i] !== n))) { this.labels.push({ n, t, x, y, w, hh, b }); return; } }
    });
  },
  mount(opts) {
    const st = $('#stage'); st.textContent = '';
    this.model();
    this.cv = h('canvas', { role: 'img', 'aria-label': `Rete dell’assistente: ${this.raw.length} nodi, ${this.edges.length} collegamenti. L’elenco navigabile è nel pannello a destra.` }); this.ctx = this.cv.getContext('2d');
    st.append(this.cv, h('div.ovl.n-legend', { style: { top: 'auto', bottom: '12px' } }, h('span', 'Colori e nodi: elenco a destra · tratteggio = non raggiungibile · doppio clic su un filo = i suoi messaggi')));
    if (!D.rate) st.append(h('div.ovl.n-empty', h('b', D.status.stopped ? 'Tutto fermo.' : D.status.offline ? 'Servizio scollegato.' : 'Nessun messaggio negli ultimi minuti.'), D.real ? 'La rete reale ha 31 nodi: 5 strumenti collegati e 19 permessi ancora inutilizzati. I messaggi compaiono qui appena l’assistente lavora.' : 'La rete è a riposo: i messaggi compaiono qui appena qualcosa si muove.'));
    this.cv.addEventListener('click', e => this.pick(e)); this.cv.addEventListener('dblclick', e => this.pickEdge(e));
    this.ro = new ResizeObserver(() => { this.layout(); this.draw(); }); this.ro.observe(st);
    this.layout(); this.sel = opts.node ? this.byId[opts.node] : null; this.dock(); this.kick();
  },
  stop() { cancelAnimationFrame(this.raf); this.raf = 0; this.ro?.disconnect(); },
  kick() { if (!this.cv) return; if (Motion.live) { if (!this.raf) this.loop(); } else { cancelAnimationFrame(this.raf); this.raf = 0; this.draw(); } },
  loop() { this.draw(); this.raf = Motion.live && Nucleo.mode === 'rete' && Layers.has('nucleo') ? requestAnimationFrame(() => this.loop()) : 0; },
  draw() {
    const c = this.ctx, W = this.W, H = this.H; if (!c) return; c.clearRect(0, 0, W, H); c.lineWidth = 1;
    /* dial */
    [1, 2, 3].forEach(i => { c.setLineDash(i === 2 ? [2, 4] : []); c.strokeStyle = 'rgba(255,255,255,.07)'; c.beginPath(); c.ellipse(this.cx, this.cy, RING[i] * this.RX, RING[i] * this.RY, 0, 0, 7); c.stroke(); }); c.setLineDash([]);
    const ox = .97 * this.RX, oy = .97 * this.RY; c.strokeStyle = 'rgba(255,255,255,.16)';
    for (let i = 0; i < 72; i++) { const a = i / 72 * Math.PI * 2, l = i % 6 ? 4 : 9; c.beginPath(); c.moveTo(this.cx + Math.cos(a) * ox, this.cy + Math.sin(a) * oy); c.lineTo(this.cx + Math.cos(a) * (ox + l), this.cy + Math.sin(a) * (oy + l)); c.stroke(); }
    c.fillStyle = cssv('--faint'); c.font = '11px ' + cssv('--mono'); c.textAlign = 'center';
    [['270', 0, -1], ['000', 1, 0], ['090', 0, 1], ['180', -1, 0]].forEach(([t, dx, dy]) => c.fillText(t, this.cx + dx * (ox + 24), this.cy + dy * (oy + 18) + 4));
    if (D.rate && !D.status.stopped) { const s = Motion.live ? (performance.now() / 20000 * Math.PI * 2) % (Math.PI * 2) : -Math.PI / 2; c.strokeStyle = cssv('--accent'); c.lineWidth = 2; c.beginPath(); c.ellipse(this.cx, this.cy, ox + 4, oy + 4, 0, s - .05, s + .05); c.stroke(); c.lineWidth = 1; }
    /* edges */
    const now = performance.now();
    this.edges.forEach(([a, b]) => { const f = Math.max(this.flash[a.id] || 0, this.flash[b.id] || 0) > now; const s = this.sel && (a === this.sel || b === this.sel);
      c.strokeStyle = f || s ? cssv(FAMC[a.fam === 'core' ? b.fam : a.fam]) : 'rgba(255,255,255,.12)'; c.globalAlpha = f || s ? .9 : 1; c.beginPath(); c.moveTo(a.x, a.y); c.lineTo(b.x, b.y); c.stroke(); c.globalAlpha = 1; });
    /* particles */
    this.parts = this.parts.filter(p => { const t = Math.min(1, (now - p.t0) / p.d); for (let k = 0; k < 8; k++) { const u = Math.max(0, t - k * .025), x = p.a.x + (p.b.x - p.a.x) * u, y = p.a.y + (p.b.y - p.a.y) * u, z = k ? 1.6 : 3.2; c.fillStyle = p.c; c.globalAlpha = 1 - k / 8; c.fillRect(Math.round(x - z / 2), Math.round(y - z / 2), z, z); } c.globalAlpha = 1; if (t >= 1) { this.flash[p.b.id] = now + 900; return false; } return true; });
    /* nodes */
    this.nodes.forEach(n => {
      const col = cssv(FAMC[n.fam]), off = n.status === 'offline', fl = (this.flash[n.id] || 0) - now;
      if (fl > 0) { c.strokeStyle = col; c.globalAlpha = fl / 900; c.beginPath(); c.arc(n.x, n.y, n.r + 4 + (1 - fl / 900) * 12, 0, 7); c.stroke(); c.globalAlpha = 1; }
      if (n.type === 'aggregate') { c.fillStyle = cssv('--bg'); c.strokeStyle = col; c.setLineDash([2, 2]); c.fillRect(n.x - 9, n.y - 9, 18, 18); c.strokeRect(n.x - 8.5, n.y - 8.5, 17, 17); c.setLineDash([]); c.fillStyle = col; c.font = '600 10px ' + cssv('--mono'); c.fillText(String(n.members.length), n.x, n.y + 3.5); return; }
      c.fillStyle = cssv('--bg'); c.beginPath(); c.arc(n.x, n.y, n.r, 0, 7); c.fill(); c.strokeStyle = col; c.lineWidth = 1.5; if (off) c.setLineDash([2, 2]); c.stroke(); c.setLineDash([]); c.lineWidth = 1;
      if (!off) { c.fillStyle = col; c.beginPath(); c.arc(n.x, n.y, n.fam === 'core' ? 5 : 2.6, 0, 7); c.fill(); }
      if (n.fam === 'core') for (let i = 0; i < 36; i++) { const a = i / 36 * Math.PI * 2, r1 = n.r + 4, r2 = n.r + (i % 3 ? 7 : 11); c.strokeStyle = 'rgba(237,237,239,.55)'; c.beginPath(); c.moveTo(n.x + Math.cos(a) * r1, n.y + Math.sin(a) * r1); c.lineTo(n.x + Math.cos(a) * r2, n.y + Math.sin(a) * r2); c.stroke(); }
      if (n === this.sel) { const q = n.r + 8; c.strokeStyle = cssv('--text'); [[-1, -1], [1, -1], [1, 1], [-1, 1]].forEach(([sx, sy]) => { c.beginPath(); c.moveTo(n.x + sx * q, n.y + sy * (q - 5)); c.lineTo(n.x + sx * q, n.y + sy * q); c.lineTo(n.x + sx * (q - 5), n.y + sy * q); c.stroke(); }); }
    });
    /* labels with knock-out */
    c.font = '500 11px ' + cssv('--mono'); c.textAlign = 'left';
    this.labels.forEach(l => { c.fillStyle = cssv('--bg'); c.fillRect(l.x, l.y, l.w, l.hh); c.fillStyle = l.n === this.sel ? cssv('--text') : l.n.status === 'offline' ? cssv('--dim') : '#c9ced8'; c.fillText(l.t, l.x + 4, l.y + 12); });
  },
  onEvt(e) {
    const a = this.byId[e.from], b = this.byId[e.to]; if (!a || !b || !this.cv) return;
    if (Motion.live) this.parts.push({ a, b, c: cssv(FAMC[a.fam === 'core' ? b.fam : a.fam]), t0: performance.now(), d: 700 + Math.random() * 500 });
    else { this.flash[b.id] = performance.now() + 900; this.draw(); }
  },
  nearest(e) { const r = this.cv.getBoundingClientRect(), x = e.clientX - r.left, y = e.clientY - r.top; return { x, y, n: this.nodes.find(n => Math.hypot(n.x - x, n.y - y) < n.r + 10) }; },
  pick(e) { const { n } = this.nearest(e); if (n) this.select(n); },
  pickEdge(e) { const { x, y } = this.nearest(e); let best = null, bd = 10; this.edges.forEach(([a, b]) => { const t = Math.max(0, Math.min(1, ((x - a.x) * (b.x - a.x) + (y - a.y) * (b.y - a.y)) / ((b.x - a.x) ** 2 + (b.y - a.y) ** 2 || 1))), d = Math.hypot(a.x + t * (b.x - a.x) - x, a.y + t * (b.y - a.y) - y); if (d < bd) { bd = d; best = [a, b]; } }); if (best) Nucleo.setMode('com', { pair: [best[0].id, best[1].id] }); },
  select(n) { this.sel = n; this.placeLabels(); this.draw(); this.dock(); if (isPhone()) $('#dock').classList.add('open'); $('#dock h3')?.focus(); },
  dock() {
    const d = $('#dock'); d.textContent = ''; const n = this.sel;
    if (!n) {
      d.append(h('h3', { tabindex: '-1' }, 'Nodi della rete'), h('p.note', 'Scegli un nodo qui o sul disegno.'));
      ['core', 'model', 'agent', 'tool', 'mem', 'sec'].forEach(f => { const list = this.nodes.filter(x => x.fam === f); if (!list.length) return;
        d.append(h('div', h('div.lbl', { style: { margin: '6px 0 4px' } }, FAMN[f]), h('div', { style: { display: 'flex', flexDirection: 'column', gap: '2px' } }, list.map(x => h('button.btn.quiet', { style: { justifyContent: 'flex-start' }, onclick: () => this.select(x) }, sq(`var(${FAMC[f]})`), x.label, x.status === 'offline' ? h('small', '· non raggiungibile') : null))))); });
      return;
    }
    const kind = n.type === 'aggregate' ? 'gruppo' : TYPEN[n.type] || n.type, act = ['task', 'executor'].includes(n.type);
    const msgs = Ticker.items.filter(e => this.byId[e.from] === n || this.byId[e.to] === n);
    d.append(dockClose(), h('button.btn.quiet', { style: { alignSelf: 'flex-start' }, onclick: () => { this.sel = null; this.placeLabels(); this.draw(); this.dock(); } }, '← Tutti i nodi'),
      h('div', h('div.kind', `${kind.toUpperCase()} · ${FAMN[n.fam]}`), h('h3', { tabindex: '-1' }, n.label)),
      n.members ? h('ul.list', n.members.slice(0, 30).map(m => h('li', h('span.grow.mono', m.label), h('span.lbl', m.status)))) : null,
      n.members ? null : h('div.rows', h('div', 'Stato', h('b', { style: { color: n.status === 'active' ? 'var(--calm)' : n.status === 'offline' ? 'var(--warn)' : 'var(--text)' } }, { active: 'al lavoro', idle: 'a riposo', offline: 'non raggiungibile' }[n.status] || n.status)),
        n.reason ? h('div', 'Motivo', h('b', n.reason)) : null, h('div', 'Messaggi (ultimi 400)', h('b', String(msgs.length))), h('div', 'Collegamenti', h('b', String(n.adj.length))),
        n.risk_level ? h('div', 'Rischio', h('b', n.risk_level)) : null, n.metrics?.latency_ms ? h('div', 'Latenza', h('b', (n.metrics.latency_ms / 1000).toLocaleString('it-IT') + ' s')) : null),
      h('div.acts', h('button.btn', { onclick: () => Nucleo.setMode('com', { node: n.id }) }, 'Messaggi di questo nodo', h('small', String(msgs.length))),
        h('button.btn', { onclick: () => askAbout(`Cosa sta facendo «${n.label}»?`, 'Nucleo') }, 'Chiedi cosa sta facendo'),
        act ? h('button.btn', { 'aria-describedby': 'nPauseN' }, 'Metti in pausa', h('small', 'si vede')) : null), act ? h('p.note#nPauseN', 'L’assistente vedrà la pausa: intervenire non è invisibile.') : null);
  },
};
Bus.on('evt', e => { if (Layers.has('nucleo') && Nucleo.mode === 'rete') Rete.onEvt(e); if (Layers.has('nucleo') && Nucleo.mode === 'mem') Mem.onEvt(e); });
