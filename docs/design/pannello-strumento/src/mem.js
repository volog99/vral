/* =====================================================================
   MEMORIA (spec §5.3) — 3D point cloud on canvas 2D. Galaxy sized to the free
   stage; cluster labels laid out in two side columns with leader lines
   (1-D relaxation, no collisions); keyboard access through the dock list.
   ===================================================================== */
const Mem = {
  cv: null, ctx: null, raf: 0, yaw: .5, pitch: -.22, vy: .0012, drag: null, sel: null, hover: null, q: '', off: new Set(), beams: [], used: [],
  mount() {
    const st = $('#stage'); st.textContent = ''; const m = D.memory;
    if (!m.available) { st.append(h('div.ovl.n-empty', h('b', 'Memoria non raggiungibile.'), `Il servizio risponde: «${m.error}». I ricordi stanno in Ryzhuk OS: quando torna raggiungibile la galassia si riempie da sola.`)); $('#dock').replaceChildren(h('h3', { tabindex: '-1' }, 'Memoria'), h('p.note', 'Nessun ricordo da mostrare. Lo stato reale è «non raggiungibile», non «vuoto».')); return; }
    this.layoutStars();
    this.cv = h('canvas.grab', { role: 'img', 'aria-label': `Galassia della memoria: ${m.items.length} ricordi in ${m.cats.length} categorie. L’elenco navigabile è nel pannello a destra.` }); this.ctx = this.cv.getContext('2d');
    st.append(this.cv, h('div.ovl.m-search', h('div.in', icon('search'), h('label.vh', { for: 'mQ' }, 'Cerca un ricordo'), h('input#mQ', { placeholder: 'Cerca un ricordo… es. «budget», «sito»', value: this.q, oninput: e => { this.q = e.target.value.toLowerCase(); this.dock(); this.kick(); } })),
      h('div.cats', m.cats.map((c, i) => h('button.cat', { style: { '--c': `var(${c.c})` }, 'aria-pressed': String(!this.off.has(i)), onclick: e => { this.off.has(i) ? this.off.delete(i) : this.off.add(i); e.currentTarget.setAttribute('aria-pressed', String(!this.off.has(i))); this.kick(); } }, sq(`var(${c.c})`), c.name, h('small', String(c.n)))))));
    const c = this.cv;
    c.addEventListener('pointerdown', e => { this.drag = { x: e.clientX, y: e.clientY, d: 0 }; c.setPointerCapture(e.pointerId); });
    c.addEventListener('pointermove', e => { if (this.drag) { const dx = e.clientX - this.drag.x, dy = e.clientY - this.drag.y; this.yaw += dx * .005; this.pitch = Math.max(-1.1, Math.min(1.1, this.pitch + dy * .004)); this.drag.x = e.clientX; this.drag.y = e.clientY; this.drag.d += Math.abs(dx) + Math.abs(dy); if (!this.raf) this.draw(); return; } const s = this.pick(e); if (s !== this.hover) { this.hover = s; c.title = s ? s.text : ''; if (!this.raf) this.draw(); } });
    c.addEventListener('pointerup', e => { if (this.drag && this.drag.d < 4) { const s = this.pick(e); if (s) this.select(s); } this.drag = null; });
    c.addEventListener('wheel', e => { e.preventDefault(); this.vy = Math.max(-.008, Math.min(.008, this.vy - e.deltaY * .00001)); }, { passive: false });
    this.ro = new ResizeObserver(() => this.resize()); this.ro.observe(st); this.resize();
    if (!this.sel) this.sel = m.items.find(x => x.imp > .9 && m.cats[x.cat].id === 'pref') || m.items[0];
    this.dock(); this.kick();
  },
  layoutStars() {
    const m = D.memory, R = 250; if (m.laid) return;
    m.cats.forEach((c, i) => { const a = i / m.cats.length * Math.PI * 2; c.cx = Math.cos(a) * R; c.cy = (i % 2 ? -1 : 1) * 60; c.cz = Math.sin(a) * R; c.spread = 40 + Math.sqrt(c.n) * 6; });
    m.items.forEach(x => { const c = m.cats[x.cat], r = rng(Math.floor(x.seed * 1e9)), g = () => (r() + r() + r() - 1.5) * c.spread; x.x = c.cx + g(); x.y = c.cy + g() * .8; x.z = c.cz + g(); });
    const byCat = m.cats.map((_, i) => m.items.filter(x => x.cat === i && x.imp > .45));
    m.items.forEach(x => { x.links = x.imp > .45 ? byCat[x.cat].filter(o => o !== x).map(o => [o, (o.x - x.x) ** 2 + (o.y - x.y) ** 2 + (o.z - x.z) ** 2]).sort((a, b) => a[1] - b[1]).slice(0, 2).map(a => a[0]) : []; });
    const named = m.items.filter(x => x.imp > .85); const r = rng(3); m.bridges = Array.from({ length: Math.min(18, named.length) }, () => [named[r() * named.length | 0], named[r() * named.length | 0]]).filter(([a, b]) => a.cat !== b.cat);
    m.laid = true;
  },
  resize() { const r = this.cv.getBoundingClientRect(), d = devicePixelRatio || 1; this.W = r.width; this.H = r.height; this.cv.width = this.W * d; this.cv.height = this.H * d; this.ctx.setTransform(d, 0, 0, d, 0, 0); this.top = isPhone() ? 104 : 64; this.side = isPhone() ? 8 : 150; this.draw(); },
  proj(x, y, z) {
    const cy = Math.cos(this.yaw), sy = Math.sin(this.yaw), cp = Math.cos(this.pitch), sp = Math.sin(this.pitch);
    const X = x * cy - z * sy, Z0 = x * sy + z * cy, Y = y * cp - Z0 * sp, Z = y * sp + Z0 * cp, f = 900, s = f / (f + Z + 420);
    const aw = this.W - 2 * this.side, ah = this.H - this.top - 10, k = Math.min(aw / 560, ah / 420);
    return [this.W / 2 + X * s * k, this.top + ah / 2 + Y * s * k, s, Z];
  },
  stop() { cancelAnimationFrame(this.raf); this.raf = 0; this.ro?.disconnect(); },
  kick() { if (!this.cv) return; if (Motion.live) { if (!this.raf) this.loop(); } else { cancelAnimationFrame(this.raf); this.raf = 0; this.draw(); } },
  loop() { if (!this.drag) this.yaw += this.vy; this.draw(); this.raf = Motion.live && Nucleo.mode === 'mem' && Layers.has('nucleo') ? requestAnimationFrame(() => this.loop()) : 0; },
  match(x) { return !this.off.has(x.cat) && (!this.q || x.text.toLowerCase().includes(this.q)); },
  draw() {
    const c = this.ctx, m = D.memory; if (!c) return; const hex = (v, a) => cssv(v) + Math.round(Math.max(0, Math.min(1, a)) * 255).toString(16).padStart(2, '0');
    c.clearRect(0, 0, this.W, this.H); c.lineWidth = 1;
    /* orbit rings + axes */
    [[0, 1, .1, []], [1, 0, .06, [2, 4]]].forEach(([ax, ay, a, dash]) => { c.strokeStyle = `rgba(255,255,255,${a})`; c.setLineDash(dash); c.beginPath(); for (let i = 0; i <= 96; i++) { const t = i / 96 * Math.PI * 2, p = ay ? this.proj(Math.cos(t) * 250, 0, Math.sin(t) * 250) : this.proj(0, Math.cos(t) * 250, Math.sin(t) * 250); i ? c.lineTo(p[0], p[1]) : c.moveTo(p[0], p[1]); } c.stroke(); }); c.setLineDash([]);
    const o = this.proj(0, 0, 0); c.font = '11px ' + cssv('--mono'); [[300, 0, 0, 'X'], [0, -230, 0, 'Y'], [0, 0, 300, 'Z']].forEach(([x, y, z, l]) => { const p = this.proj(x, y, z); c.strokeStyle = 'rgba(255,255,255,.14)'; c.beginPath(); c.moveTo(o[0], o[1]); c.lineTo(p[0], p[1]); c.stroke(); c.fillStyle = cssv('--faint'); c.fillText(l, p[0] + 4, p[1] - 4); });
    m.items.forEach(x => { const p = this.proj(x.x, x.y, x.z); x.px = p[0]; x.py = p[1]; x.ps = p[2]; x.pz = p[3]; });
    m.cats.forEach(k => { const p = this.proj(k.cx, k.cy, k.cz); k.px = p[0]; k.py = p[1]; k.ps = p[2]; c.setLineDash([1, 3]); c.strokeStyle = hex(k.c, this.off.has(m.cats.indexOf(k)) ? .1 : .45); c.beginPath(); c.arc(p[0], p[1], k.spread * 1.15 * p[2] * Math.min((this.W - 2 * this.side) / 560, (this.H - this.top) / 420), 0, 7); c.stroke(); c.setLineDash([]); });
    /* links + bridges */
    c.lineWidth = .7; m.items.forEach(x => x.links.forEach(y => { const on = this.match(x) && this.match(y); c.strokeStyle = hex(m.cats[x.cat].c, on ? .22 * x.ps : .04); c.beginPath(); c.moveTo(x.px, x.py); c.lineTo(y.px, y.py); c.stroke(); }));
    c.setLineDash([2, 5]); c.strokeStyle = 'rgba(255,214,140,.22)'; m.bridges.forEach(([a, b]) => { c.beginPath(); c.moveTo(a.px, a.py); c.lineTo(b.px, b.py); c.stroke(); }); c.setLineDash([]); c.lineWidth = 1;
    /* current thought */
    const cx = o[0], cy = o[1]; c.strokeStyle = cssv('--text'); c.beginPath(); [[-14, 0, -6, 0], [6, 0, 14, 0], [0, -14, 0, -6], [0, 6, 0, 14]].forEach(([a, b, d, e]) => { c.moveTo(cx + a + .5, cy + b + .5); c.lineTo(cx + d + .5, cy + e + .5); }); c.stroke(); c.beginPath(); c.arc(cx, cy, 18, 0, 7); c.stroke();
    /* beams */
    const now = performance.now(); this.beams = this.beams.filter(b => { const t = Math.min(1, (now - b.t0) / 900), x = b.s.px + (cx - b.s.px) * t, y = b.s.py + (cy - b.s.py) * t; c.strokeStyle = hex(m.cats[b.s.cat].c, (1 - t) * .8); c.beginPath(); c.moveTo(b.s.px, b.s.py); c.lineTo(cx, cy); c.stroke(); c.fillStyle = cssv('--text'); c.fillRect(Math.round(x - 1.5), Math.round(y - 1.5), 3, 3); return t < 1; });
    /* stars (back to front) */
    [...m.items].sort((a, b) => b.pz - a.pz).forEach(x => {
      const on = this.match(x), hl = this.q && on, r = Math.max(1, (.8 + x.imp * 2.4) * x.ps * 1.6 * (hl ? 1.5 : 1)), a = on ? (.4 + .6 * (1 - x.age * .6)) * Math.min(1, x.ps * 1.2) : .12;
      c.fillStyle = x.flash > now ? cssv('--text') : hex(m.cats[x.cat].c, a);
      if (r < 1.6) c.fillRect(Math.round(x.px - r), Math.round(x.py - r), r * 2, r * 2); else { c.beginPath(); c.arc(x.px, x.py, r, 0, 7); c.fill(); }
      if (x.flash > now) { const t = (x.flash - now) / 900; c.strokeStyle = `rgba(237,237,239,${t})`; c.beginPath(); c.arc(x.px, x.py, r + 3 + (1 - t) * 8, 0, 7); c.stroke(); }
      if (x === this.sel || x === this.hover) { const q = Math.round(r + 6); c.strokeStyle = cssv('--text'); c.strokeRect(Math.round(x.px - q) + .5, Math.round(x.py - q) + .5, q * 2, q * 2); }
    });
    /* selected star → leader to the dock edge */
    /* cluster labels: two columns, relaxed vertically */
    if (!isPhone()) this.labels(c);
  },
  labels(c) {
    const m = D.memory, cols = { l: [], r: [] }; c.font = '500 11px ' + cssv('--mono');
    m.cats.forEach((k, i) => (k.px < this.W / 2 ? cols.l : cols.r).push({ k, i, y: k.py }));
    Object.entries(cols).forEach(([side, list]) => {
      list.sort((a, b) => a.y - b.y); for (let it = 0; it < 4; it++) for (let j = 1; j < list.length; j++) if (list[j].y - list[j - 1].y < 26) list[j].y = list[j - 1].y + 26;
      const max = this.H - 16; if (list.length && list[list.length - 1].y > max) { const sh = list[list.length - 1].y - max; list.forEach(l => l.y -= sh); }
      list.forEach(({ k, i, y }) => {
        const t = `${k.name.toUpperCase()}  ${k.n}`, w = c.measureText(t).width, x = side === 'l' ? 12 : this.W - 12 - w - 8, ex = side === 'l' ? x + w + 8 : x;
        const off = this.off.has(i); c.strokeStyle = cssv(k.c); c.globalAlpha = off ? .25 : .7; const kx = ex + (side === 'l' ? 14 : -14), rr = k.spread * 1.15 * k.ps * Math.min((this.W - 2 * this.side) / 560, (this.H - this.top) / 420), dx = kx - k.px, dy = y - k.py, dl = Math.hypot(dx, dy) || 1, tx = k.px + dx / dl * rr, ty = k.py + dy / dl * rr;
        c.beginPath(); c.moveTo(ex, y + .5); c.lineTo(kx, y + .5); c.lineTo(tx, ty); c.stroke();
        c.fillStyle = cssv('--bg'); c.fillRect(x, y - 9, w + 8, 18); c.fillStyle = cssv(k.c); c.fillText(t, x + 4, y + 4); c.globalAlpha = 1;
      });
    });
  },
  pick(e) { const r = this.cv.getBoundingClientRect(), x = e.clientX - r.left, y = e.clientY - r.top; let best = null, bd = 12; D.memory.items.forEach(s => { if (!this.match(s)) return; const d = Math.hypot(s.px - x, s.py - y); if (d < bd) { bd = d; best = s; } }); return best; },
  select(s) { this.sel = s; this.dock(); if (isPhone()) $('#dock').classList.add('open'); if (!this.raf) this.draw(); $('#dock h3')?.focus(); },
  onEvt(e) { if (e.type !== 'memory.recall') return; const named = D.memory.items.filter(x => x.imp > .85), now = performance.now(); for (let k = 0; k < 3; k++) { const s = named[(e.id * 7 + k * 13) % named.length]; s.flash = now + 900; if (Motion.live) this.beams.push({ s, t0: now }); this.used.unshift(s); } this.used = [...new Set(this.used)].slice(0, 5); if (!this.raf) this.draw(); this.dock(true); },
  dock(keep) {
    const d = $('#dock'), m = D.memory, s = this.sel; if (keep && d.contains(document.activeElement)) return; d.textContent = ''; if (!m.available) return;
    if (s) {
      const k = m.cats[s.cat];
      d.append(dockClose(), h('div', h('div.kind', { style: { color: `var(${k.c})` } }, k.name.toUpperCase()), h('h3', { tabindex: '-1' }, s.text)),
        h('div.rows', h('div', 'Fonte', h('b', s.src)), h('div', 'Creato', h('b', `${1 + (s.age * 28 | 0)} giorni fa`)), h('div', 'Usato', h('b', `${s.uses} volte`)),
          h('div', 'Certezza', h('b', h('span.conf', h('i', { style: { width: Math.round(s.conf * 100) + '%' } })), s.conf > .8 ? 'alta' : s.conf > .6 ? 'media' : 'bassa')), h('div', 'Collegato a', h('b', `${s.links.length} ricordi`))),
        h('div.acts', h('button.btn', 'Correggi', h('small', 'si vede')), h('button.btn', 'Fissa', h('small', 'si vede')), h('button.btn.danger', 'Dimentica…', h('small', 'chiede conferma'))),
        h('p.note', 'Solo tu puoi correggere, fissare o far dimenticare. L’assistente vedrà la modifica, che va nel registro firmato.'));
    }
    if (this.used.length) d.append(h('div.lbl', { style: { marginTop: '6px' } }, 'Usati adesso per rispondere'), h('ul.list', this.used.map(x => h('li', sq(`var(${m.cats[x.cat].c})`), h('button.btn.quiet', { style: { justifyContent: 'flex-start', flex: '1', minWidth: '0' }, onclick: () => this.select(x) }, h('span', { style: { overflow: 'hidden', textOverflow: 'ellipsis' } }, x.text))))));
    const list = m.items.filter(x => this.match(x)).sort((a, b) => b.imp - a.imp || b.uses - a.uses).slice(0, 12);
    d.append(h('div.lbl', { style: { marginTop: '6px' } }, this.q ? `Risultati per «${this.q}»` : 'Ricordi più importanti'), list.length ? h('ul.list', list.map(x => h('li', sq(`var(${m.cats[x.cat].c})`), h('button.btn.quiet', { style: { justifyContent: 'flex-start', flex: '1', minWidth: '0' }, 'aria-current': String(x === s), onclick: () => this.select(x) }, h('span', { style: { overflow: 'hidden', textOverflow: 'ellipsis' } }, x.text))))) : h('p.note', 'Nessun ricordo corrisponde.'));
  },
};
