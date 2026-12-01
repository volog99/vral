/* =====================================================================
   FILO (spec §4.2–§4.5) — messages, live cards from a fixed catalog,
   Pensiero in diretta with per-word confidence (tooltip: p + alternatives).
   ===================================================================== */
const Pop = {
  el: null,
  show(anchor, content, { id = 'pop' } = {}) {
    this.hide(); const r = anchor.getBoundingClientRect();
    this.el = h('div.pop', { role: 'dialog', id, 'aria-label': 'Dettaglio' }, content); document.body.append(this.el);
    const w = this.el.offsetWidth, hh = this.el.offsetHeight;
    this.el.style.left = Math.max(8, Math.min(innerWidth - w - 8, r.left)) + 'px';
    this.el.style.top = (r.bottom + hh + 8 < innerHeight ? r.bottom + 6 : r.top - hh - 6) + 'px';
    anchor.setAttribute('aria-describedby', id); this.anchor = anchor;
  },
  hide() { if (this.el) { this.el.remove(); this.el = null; this.anchor?.removeAttribute('aria-describedby'); } },
};
addEventListener('keydown', e => { if (e.key === 'Escape' && Pop.el) { Pop.hide(); e.stopImmediatePropagation(); } }, true);
addEventListener('pointerdown', e => { if (Pop.el && !Pop.el.contains(e.target) && e.target !== Pop.anchor) Pop.hide(); });

const Cards = {
  brief: c => h('section.card.tick', h('header', h('h3', c.title), h('span.lbl', c.tag)), h('ul.plain', c.items.map(t => h('li', t))),
    h('div.chips', c.chips.map(t => h('button.chip', { onclick: () => askAbout(t) }, t))), h('p.src', 'Fonte: ' + c.src)),
  money() {
    const b = D.budget, cap = b.settings.limits.per_month, tot = cap || b.capital;
    return h('section.card.tick', h('header', h('h3', 'Soldi · ' + NOW.toLocaleDateString('it-IT', { month: 'long' })), h('span.lbl', 'aggiornato ora')),
      h('div.kpis', [['Disponibile', eur(b.available), 'g'], ['Speso nel mese', eur(b.spent_month)], ['In attesa di te', eur(b.pending)]].map(([l, v, c]) => h('div.kpi', h('div.lbl', l), h('div.v' + (c ? '.' + c : ''), v)))),
      h('div.stack', { role: 'img', 'aria-label': b.by_cat.map(x => `${x.n} ${eur(x.v)}`).join(', ') + (b.pending ? `, in attesa ${eur(b.pending)}` : '') + (cap ? ` su un tetto di ${eur(cap)}` : '') },
        b.by_cat.map(x => h('i', { style: { width: x.v / tot * 100 + '%', background: `var(${x.c})` } })), b.pending ? h('i', { style: { width: b.pending / tot * 100 + '%', background: 'repeating-linear-gradient(90deg,var(--warn) 0 2px,transparent 2px 4px)' } }) : null),
      h('div.legend', b.by_cat.map(x => h('span', sq(`var(${x.c})`), x.n)), b.pending ? h('span', sq('var(--warn)'), 'In attesa') : null, cap ? h('span', 'tetto ' + eur(cap, 0)) : null),
      h('div.chips', h('button.chip', { onclick: () => openView('soldi') }, 'Apri la lente Soldi'), h('button.chip', { onclick: () => openView('soldi', { tab: 'limiti' }) }, 'Cambia un tetto')),
      h('p.src', 'Fonte: registro budget locale · ', h('a', { href: '#', onclick: e => { e.preventDefault(); openView('nucleo', { mode: 'com' }); } }, 'vedi le prove')));
  },
  mission() {
    const m = D.work.missions[0]; if (!m) return null;
    const steps = [['Definire il profilo del cliente ideale', 'done'], ['Raccogliere fonti pubbliche (12 di circa 30)', 'now'], ['Valutare e ordinare per potenziale', ''], ['Preparare le bozze', '', true]];
    return h('section.card.tick', h('header', h('h3', 'Lavoro · ' + m.title), h('span.lbl', m.exec + ' + ricerca web')),
      h('ul.steps', steps.map(([t, s, ask]) => h('li' + (s ? '.' + s : ''), h('span.ck', { 'aria-hidden': 'true' }), h('span', t), ask ? h('span.badge.ask', { style: { color: 'var(--warn)' } }, 'da approvare') : null, h('span.vh', s === 'done' ? '(fatto)' : s === 'now' ? '(in corso)' : '(da fare)')))),
      h('div.cfoot', h('span.lbl.grow', `passo ${m.n} di ${m.of} · 3 min · stima ${eur(m.cost)}`),
        h('div.acts2', h('button.btn', { onclick: () => openView('nucleo', { mode: 'com' }) }, 'Dettagli'), h('button.btn', { 'aria-describedby': 'pauseNote' }, 'Metti in pausa')), h('span.vh#pauseNote', "L'assistente vedrà la pausa.")));
  },
  thinking() {
    const steps = [['Memoria', '0,2 s'], ['Registro budget', '0,1 s'], ['Modello locale', '1,4 s'], ['Verifica', '—']];
    const el = h('section.card.tick', h('header', h('h3', 'Pensiero in diretta'), h('span.lbl', 'modello locale · qwen2.5')),
      h('div.ribbon', steps.map(([t, s], i) => [i ? h('span.rl') : null, h('span.rs', { 'data-i': i }, t, h('small', s))])),
      h('div.tokens', { 'aria-live': 'off' }),
      h('div.tmeta', h('span', 'token ', h('b.tk', '0')), h('span', 'velocità ', h('b.tps', '0 tok/s')), h('span', 'costo ', h('b', '0,00 €')), h('span', 'fonti ', h('b', '2')),
        h('span.key', 'sicurezza parola:', h('span.mid', 'media'), h('span.lo', 'bassa'))));
    Think.attach(el); return el;
  },
};

/* stream with (p, alternatives) per word; a space is never underlined */
const THINK = [['La'], ['ricerca'], ['usa'], ['soprattutto', .52, ['quasi solo', .21, 'in parte', .14, 'anche', .06]], ['il'], ['modello'], ['locale,'], ['che'], ['è'], ['gratuito.'],
  ['Gli'], ['0,30', .31, ['0,25', .27, '0,40', .18, '0,20', .09]], ['€'], ['sono'], ['una'], ['stima', .58, ['previsione', .22, 'media', .1, 'somma', .05]], ['per'], ['le'], ['2', .49, ['3', .3, 'due', .12, '4', .04]],
  ['chiamate'], ['a'], ['OpenRouter'], ['previste', .55, ['stimate', .25, 'pianificate', .11, 'fatte', .03]], ['nel'], ['passo'], ['3'], ['(valutazione', .62, ['(analisi', .2, '(scelta', .1, '(stima', .04]], ['dei'], ['clienti).']];
const Think = {
  el: null, i: 0, timer: null,
  attach(el) { this.el = el; this.i = 0; clearTimeout(this.timer); this.timer = setTimeout(() => { if (!Motion.live) { this.i = THINK.length; this.finish(); } else this.tick(); }, 400); },
  word(w) {
    const [t, p, alts] = w; if (p == null) return h('span.tw', t);
    const s = h('span.tw.' + (p < .4 ? 'lo' : 'mid'), { tabindex: '0', role: 'button', 'aria-label': `${t}: sicurezza ${Math.round(p * 100)}%. Mostra alternative` }, t);
    const show = () => Pop.show(s, [h('h4.lbl', `«${t}» · ${Math.round(p * 100)}%`), h('table', h('tbody', alts.reduce((r, x, k) => k % 2 ? r : [...r, h('tr', h('td', x), h('td.r', Math.round(alts[k + 1] * 100) + '%'))], [])))]);
    s.addEventListener('mouseenter', show); s.addEventListener('focus', show); s.addEventListener('mouseleave', () => Pop.hide()); s.addEventListener('blur', () => Pop.hide());
    return s;
  },
  paint() {
    const box = this.el.querySelector('.tokens'); box.textContent = '';
    THINK.slice(0, this.i).forEach((w, k) => { if (k) box.append(' '); box.append(this.word(w)); });
    if (this.i < THINK.length) box.append(h('span.caret', { 'aria-hidden': 'true' }));
    this.el.querySelector('.tk').textContent = String(this.i * 2);
    this.el.querySelector('.tps').textContent = this.i < THINK.length ? (34 + (this.i * 7) % 9) + ' tok/s' : '37 tok/s media';
    const rs = this.el.querySelectorAll('.rs'), stage = this.i < THINK.length ? 2 : 4;
    rs.forEach((r, k) => { r.classList.toggle('done', k < stage); r.classList.toggle('now', k === stage); });
    rs[Math.min(stage, 3)]?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  },
  tick() { if (!document.contains(this.el)) return; this.i++; this.paint(); if (this.i < THINK.length) this.timer = setTimeout(() => this.tick(), Motion.live ? 110 : 0); else this.finish(); },
  finish() { this.paint(); this.el.querySelector('.tokens').setAttribute('aria-live', 'polite'); },
};

function renderFilo() {
  const s = $('#stream'); s.textContent = '';
  s.append(h('div.day.lbl', 'oggi · ' + NOW.toLocaleDateString('it-IT', { weekday: 'long', day: 'numeric', month: 'long' })));
  D.messages.forEach(m => {
    if (m.who === 'me') { s.append(h('div.msg.me', h('div.bubble', m.text))); return; }
    const card = m.card ? Cards[m.card.kind](m.card) : null;
    s.append(h('div.msg', h('div.av', { 'aria-hidden': 'true' }, h('i')), h('div.body', h('div.who.lbl', { style: { textTransform: 'none', letterSpacing: '.02em' } }, m.meta || 'Ryzhuk'), m.text ? h('div', m.text) : null, card)));
  });
  if (D.real) s.append(h('div.empty', h('b', 'Primo avvio'), 'Scrivi qui cosa vuoi ottenere. Per iniziare ti servono: un modello (locale con Ollama o via API), Docker per le missioni nel sandbox e un primo backup. Chiedimi «cosa devo configurare?».'));
  requestAnimationFrame(() => s.scrollTop = s.scrollHeight);
}
function askAbout(text, ctx) {
  openView('filo'); if (isPhone()) { $('#app').classList.remove('show-side'); syncNav(); }
  const i = $('#msgIn'); i.value = text; i.focus(); if (ctx) $('#ctxLbl').textContent = 'modello locale · contesto: ' + ctx;
}
$('#composer').addEventListener('submit', () => { const i = $('#msgIn'); if (!i.value.trim()) return; D.messages.push({ who: 'me', text: i.value.trim() }); i.value = ''; renderFilo(); });
$('#msgIn').addEventListener('keydown', e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); $('#composer').requestSubmit(); } if (e.key === '/' && !e.target.value) { e.preventDefault(); Palette.open('/'); } });
Bus.on('data', renderFilo);
