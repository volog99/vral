/* =====================================================================
   SHELL — Battito, rail delle Lenti, banner di stato, tab del telefono,
   logo, Ferma tutto (tieni premuto 1 s), selettore di scenario (solo prototipo).
   ===================================================================== */
const LENSES = [
  { id: 'nucleo', name: 'Nucleo', icon: 'nucleo', d: 'La rete dal vivo, i messaggi, la memoria' },
  { id: 'adesso', name: 'Adesso', icon: 'adesso', d: 'Lavori in corso, agenti, eventi' },
  { id: 'lavori', name: 'Lavori', icon: 'lavori', d: 'Obiettivi, opportunità, ricerche, codice' },
  { id: 'soldi', name: 'Soldi', icon: 'soldi', d: 'Capitale, spese, limiti, previsioni' },
  { id: 'sicurezza', name: 'Sicurezza', icon: 'sicurezza', d: 'Permessi, regole, registro, emergenza' },
  { id: 'sistema', name: 'Sistema', icon: 'sistema', d: 'Salute, PC, modelli, esecutori' },
  { id: 'memoria', name: 'Memoria', icon: 'memoria', d: 'Cosa ricorda e perché', bottom: true },
];
const View = { current: 'filo' };   // 'filo' | lens id | 'nucleo'

function lensBadge(id) {
  if (!D) return null;
  if (id === 'soldi') return D.decisions.filter(x => x.area === 'Soldi').length || null;
  if (id === 'sicurezza') return D.decisions.filter(x => x.area === 'Sicurezza').length || null;
  if (id === 'sistema') return D.health.overall !== 'ok' ? '!' : null;
  return null;
}
function renderRail() {
  const rail = $('#rail'); rail.textContent = '';
  LENSES.forEach(l => {
    if (l.bottom) rail.append(h('div.sp'));
    const n = lensBadge(l.id);
    rail.append(h('button.lens', { 'data-lens': l.id, 'aria-current': View.current === l.id ? 'true' : 'false', title: l.d, onclick: () => openView(l.id) },
      icon(l.icon), l.name, n ? h('span.n', { 'aria-label': `${n} da guardare` }, String(n)) : null));
  });
}

function renderBattito() {
  const s = Modules.state(), st = $('#state');
  st.dataset.l = s.level;
  $('#stateT').textContent = { calm: 'Tutto tranquillo', attention: 'Serve attenzione', urgent: 'Urgente', offline: 'Non collegato', stopped: 'Fermato' }[s.level];
  $('#stateW').textContent = s.reason ? '· ' + s.reason : '';
  const v = $('#vitals'); v.textContent = '';
  Modules.vitals().slice(0, 3).forEach((x, i) => v.append(h('div.vital.v' + (i + 1), { 'data-l': x.level || 'calm' }, h('span.lbl', x.label), h('b', x.value),
    x.meter != null ? h('span.bar', { 'aria-hidden': 'true' }, h('i', { style: { width: Math.min(100, x.meter) + '%', background: x.meter > 85 ? 'var(--danger)' : x.meter > 60 ? 'var(--warn)' : 'var(--calm)' } })) : null)));
  const up = D.status.since ? Math.round((NOW - D.status.since) / 3600000) : null;
  $('#upt').textContent = up == null ? '—' : `${Math.floor(up / 24)}g ${String(up % 24).padStart(2, '0')}h`;
  const b = $('#banner');
  if (D.status.offline) { b.hidden = false; b.dataset.l = 'offline'; b.replaceChildren(sq('var(--faint)'), h('span.grow', `Servizio non raggiungibile. Mostro l'ultimo stato noto delle ${hhmm(D.status.lastSeen)}, in sola lettura.`), h('span.lbl', 'riprovo tra 8 s'), h('button.btn', { onclick: () => setScenario('normale') }, 'Riprova ora')); }
  else if (D.status.stopped) { b.hidden = false; b.dataset.l = 'stopped'; b.replaceChildren(sq('var(--danger)'), h('span.grow', `Hai fermato tutto alle ${hhmm(D.status.stoppedAt)}. Nessuna attività è in corso; le missioni sono in pausa con checkpoint.`), h('button.btn.pri', { onclick: () => setScenario('normale') }, 'Riprendi')); }
  else b.hidden = true;
  const n = D.decisions.length; const tn = $('#tabN'); tn.textContent = n || ''; tn.hidden = !n;
}

/* core module: status, health, money, workload */
Modules.register({
  id: 'core',
  state() {
    if (D.status.stopped) return { level: 'stopped', reason: 'alle ' + hhmm(D.status.stoppedAt) };
    if (D.status.offline) return { level: 'offline', reason: 'ultimo contatto ' + hhmm(D.status.lastSeen) };
    const urgent = D.decisions.find(x => x.urgent);
    if (urgent) return { level: 'urgent', reason: urgent.title.replace(/:.*$/, '') };
    const n = D.decisions.length, soon = D.decisions.filter(x => x.deadline != null).sort((a, b) => a.deadline - b.deadline)[0];
    if (n) return { level: 'attention', reason: `${n} ${n === 1 ? 'decisione' : 'decisioni'}${soon ? ', la prima entro ' + fmtMin(soon.deadline) : ''}` };
    if (D.health.overall !== 'ok') { const w = D.health.checks.filter(c => c.status !== 'ok'); return { level: 'attention', reason: `${w.length} controlli da guardare (${w.map(c => c.title_it.split(' (')[0]).slice(0, 2).join(', ')})` }; }
    return { level: 'calm', reason: D.working ? `${D.working} lavori in corso` : 'nessun lavoro in corso' };
  },
  vital() { const ok = D.health.checks.filter(c => c.status === 'ok').length, t = D.health.checks.length; return { order: 1, label: 'salute', value: `${ok}/${t}`, level: D.health.overall === 'ok' ? 'calm' : 'attention' }; },
}, );
Modules.register({ id: 'money', vital() { const cap = D.budget.settings.limits.per_month; return { order: 2, label: 'spesa mese', value: eur(D.budget.spent_month), meter: cap ? D.budget.spent_month / cap * 100 : null, level: cap && D.budget.spent_month > cap ? 'urgent' : 'calm' }; } });
Modules.register({ id: 'work', vital() { return { order: 3, label: 'al lavoro', value: D.working ? `${D.working} agenti` : 'nessuno', level: D.working ? 'calm' : 'unknown' }; } });
const fmtMin = m => m < 60 ? `${m} min` : `${Math.round(m / 60)} h`;

/* ---------- logo: still by default, one short pulse on activity (WCAG 2.2.2) ---------- */
const Logo = {
  pulse: 0,
  draw() {
    const c = $('#logo'), x = c.getContext('2d'), lvl = Modules.state().level;
    const col = { calm: cssv('--calm'), attention: cssv('--warn'), urgent: cssv('--danger'), offline: cssv('--faint'), stopped: cssv('--danger') }[lvl];
    x.clearRect(0, 0, 64, 64); x.lineWidth = 2;
    const cats = ['--c-model', '--c-agent', '--c-tool', '--c-mem', '--c-model', '--c-agent', '--c-tool'].map(cssv);
    for (let i = 0; i < 7; i++) {
      const a = i / 7 * Math.PI * 2 - Math.PI / 2 + this.pulse * .9, r = 22 + Math.sin(this.pulse * Math.PI) * 3, px = 32 + Math.cos(a) * r, py = 32 + Math.sin(a) * r;
      x.strokeStyle = 'rgba(237,237,239,.28)'; x.beginPath(); x.moveTo(32, 32); x.lineTo(px, py); x.stroke();
      x.fillStyle = cats[i]; x.fillRect(Math.round(px - 3), Math.round(py - 3), 6, 6);
    }
    x.fillStyle = cssv('--bg'); x.strokeStyle = col; x.lineWidth = 3; x.beginPath(); x.arc(32, 32, 10, 0, 7); x.fill(); x.stroke();
    x.fillStyle = col; x.beginPath(); x.arc(32, 32, 4.5, 0, 7); x.fill();
  },
  kick() {
    if (!Motion.live || this.busy) return; this.busy = true; const t0 = performance.now();
    const step = t => { this.pulse = Math.min(1, (t - t0) / 1400); this.draw(); if (this.pulse < 1) requestAnimationFrame(step); else { this.pulse = 0; this.draw(); this.busy = false; } };
    requestAnimationFrame(step);
  },
};

/* ---------- Ferma tutto: press and hold 1 s ---------- */
(() => {
  const b = $('#stop'); let t = null;
  const start = e => { if (D.status.stopped) return; e.preventDefault(); b.classList.add('holding'); t = setTimeout(() => { b.classList.remove('holding'); setScenario('fermato'); announce('Hai fermato tutto. Le missioni sono in pausa.'); }, 1000); };
  const cancel = () => { clearTimeout(t); b.classList.remove('holding'); };
  b.addEventListener('pointerdown', start); ['pointerup', 'pointerleave', 'pointercancel'].forEach(ev => b.addEventListener(ev, cancel));
  b.addEventListener('keydown', e => { if ((e.key === ' ' || e.key === 'Enter') && !e.repeat) start(e); });
  b.addEventListener('keyup', e => { if (e.key === ' ' || e.key === 'Enter') cancel(); });
})();

/* ---------- views: Filo, a lens sheet, or the Nucleo ---------- */
function openView(id, opts = {}) {
  if (id === 'filo') { Layers.close('sheet'); Layers.close('nucleo'); }
  else if (id === 'nucleo' || id === 'memoria' && !opts.list) { Layers.close('sheet'); Nucleo.open(id === 'memoria' ? 'mem' : opts.mode || 'rete', opts); id = 'nucleo'; }
  else { Layers.close('nucleo'); Lens.open(id, opts); }
  View.current = id; syncNav();
}
function syncNav() {
  $$('#rail .lens').forEach(b => b.setAttribute('aria-current', String(b.dataset.lens === View.current || (View.current === 'nucleo' && b.dataset.lens === (Nucleo.mode === 'mem' ? 'memoria' : 'nucleo')))));
  const t = isPhone() && $('#app').classList.contains('show-side') ? 'dec' : View.current === 'filo' ? (Layers.has('lgrid') ? 'lenti' : 'filo') : 'lenti';
  $$('#tabbar button').forEach(b => b.setAttribute('aria-current', String(b.dataset.t === t)));
  history.replaceState(null, '', '#' + (View.current === 'nucleo' ? 'nucleo/' + Nucleo.mode : View.current));
}
$('#brand').onclick = () => openView('nucleo');
$('#tabbar').addEventListener('click', e => {
  const b = e.target.closest('button'); if (!b) return; const app = $('#app');
  app.classList.toggle('show-side', b.dataset.t === 'dec');
  if (b.dataset.t === 'lenti') { Layers.close('nucleo'); Layers.close('sheet'); View.current = 'filo'; LensGrid.open(); }
  else { LensGrid.close(); if (b.dataset.t === 'filo') openView('filo'); }
  syncNav();
});
const LensGrid = {
  open() {
    const s = $('#sheet'); s.replaceChildren(h('div.sh-head', h('div', h('h2#shTitle', { tabindex: '-1' }, 'Lenti'), h('p', 'Scegli cosa guardare'))),
      h('div.lgrid', LENSES.map(l => h('button', { onclick: () => { this.close(); openView(l.id, l.id === 'memoria' ? { list: true } : {}); } }, icon(l.icon), h('b', l.name), h('span.d', l.d)))));
    s.classList.add('open'); Layers.open('lgrid', s, { under: [$('#filo')], onClose: () => s.classList.remove('open') });
  },
  close() { Layers.close('lgrid'); },
};

/* ---------- clock + scenario selector ---------- */
setInterval(() => $('#clk').textContent = hhmmss(new Date()), 1000);
const sel = $('#scnSel'); Object.entries(Scenarios).forEach(([k, s]) => sel.append(h('option', { value: k }, s.name)));
sel.onchange = () => setScenario(sel.value);
Bus.on('data', () => { sel.value = D.key; renderBattito(); renderRail(); Logo.draw(); });
