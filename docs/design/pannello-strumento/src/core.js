'use strict';
/* =====================================================================
   CORE — DOM helper (textContent only, as the product rule demands),
   layer stack with inert + focus restore, motion policy, module registry.
   ===================================================================== */
const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];

/* h('div.cls#id', {attrs}, ...children) — strings become text nodes, never markup. */
function h(sel, attrs, ...kids) {
  const m = sel.match(/^([a-z0-9]+)?((?:[.#][\w-]+)*)$/i);
  const el = document.createElement(m[1] || 'div');
  (m[2].match(/[.#][\w-]+/g) || []).forEach(t => t[0] === '.' ? el.classList.add(t.slice(1)) : el.id = t.slice(1));
  if (attrs && (typeof attrs !== 'object' || attrs instanceof Node || Array.isArray(attrs))) { kids.unshift(attrs); attrs = null; }
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k === 'style' && typeof v === 'object') Object.entries(v).forEach(([p, x]) => el.style.setProperty(p.startsWith('--') ? p : p.replace(/[A-Z]/g, c => '-' + c.toLowerCase()), x));
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else el.setAttribute(k, v === true ? '' : v);
  }
  kids.flat(Infinity).forEach(c => { if (c == null || c === false) return; el.append(c instanceof Node ? c : document.createTextNode(String(c))); });
  return el;
}
const icon = (id, cls) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); if (cls) s.setAttribute('class', cls); s.setAttribute('aria-hidden', 'true'); const u = document.createElementNS('http://www.w3.org/2000/svg', 'use'); u.setAttribute('href', '#i-' + id); s.append(u); return s; };
const sq = c => h('i.sq', { style: { '--c': c } });
const eur = (v, d = 2) => v == null ? '—' : v.toLocaleString('it-IT', { minimumFractionDigits: d, maximumFractionDigits: d }) + ' €';
const hhmm = d => d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' });
const hhmmss = d => d.toLocaleTimeString('it-IT');
const isPhone = () => matchMedia('(max-width:820px)').matches;
const cssv = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();

/* ---------- motion policy (spec §7.4, WCAG 2.2.2) ---------- */
const Motion = {
  reduce: matchMedia('(prefers-reduced-motion: reduce)').matches,
  paused: false,           // owner pressed "Ferma animazione" in Nucleo
  get live() { return !this.reduce && !this.paused && !document.hidden; },
};
matchMedia('(prefers-reduced-motion: reduce)').addEventListener('change', e => { Motion.reduce = e.matches; Bus.emit('motion'); });
document.addEventListener('visibilitychange', () => Bus.emit('motion'));

/* ---------- tiny event bus ---------- */
const Bus = { m: {}, on(e, f) { (this.m[e] ||= []).push(f); }, emit(e, x) { (this.m[e] || []).forEach(f => f(x)); } };

/* ---------- screen-reader announcements ---------- */
const live = h('div.vh', { 'aria-live': 'polite', role: 'status' }); document.body.append(live);
const announce = t => { live.textContent = ''; setTimeout(() => live.textContent = t, 30); };

/* ---------- layer stack: Esc closes only the top layer; everything under it is inert ---------- */
const Layers = {
  stack: [],
  open(id, el, { under = [], invoker = document.activeElement, focus, onClose } = {}) {
    if (this.top() && this.top().id === id) return;
    const rec = { id, el, under, invoker, onClose };
    this.stack.push(rec);
    el.inert = false; el.removeAttribute('aria-hidden');
    under.forEach(u => u && (u.inert = true));
    requestAnimationFrame(() => focus ? focus() : (el.querySelector('[data-autofocus]') || el.querySelector('h2,[tabindex="-1"]') || el).focus?.({ preventScroll: true }));
  },
  close(id) {
    const i = this.stack.findIndex(r => r.id === id); if (i < 0) return;
    const [rec] = this.stack.splice(i, 1);
    rec.el.inert = true;
    const still = new Set(this.stack.flatMap(r => r.under));
    rec.under.forEach(u => u && !still.has(u) && (u.inert = false));
    rec.onClose && rec.onClose();
    if (rec.invoker && document.contains(rec.invoker) && !rec.invoker.closest('[inert]') && rec.invoker !== document.body) rec.invoker.focus({ preventScroll: true });
    else if (!this.stack.length) document.getElementById('msgIn')?.focus({ preventScroll: true });   // back to the Filo
  },
  top() { return this.stack[this.stack.length - 1]; },
  closeTop() { const t = this.top(); if (t) { this.close(t.id); return true; } return false; },
  has(id) { return this.stack.some(r => r.id === id); },
};
addEventListener('keydown', e => { if (e.key === 'Escape' && Layers.closeTop()) e.preventDefault(); });

/* ---------- module registry (spec §6): each area contributes vital/state/decisions/commands ---------- */
const Modules = {
  list: [],
  register(m) { this.list.push(m); },
  vitals() { return this.list.flatMap(m => m.vital ? [m.vital()].filter(Boolean) : []).sort((a, b) => (a.order || 9) - (b.order || 9)); },
  state() {
    const rank = { stopped: 5, offline: 4, urgent: 3, attention: 2, calm: 1 };
    return this.list.map(m => m.state && m.state()).filter(Boolean).sort((a, b) => rank[b.level] - rank[a.level])[0] || { level: 'calm', reason: '' };
  },
  commands() { return this.list.flatMap(m => m.commands ? m.commands() : []); },
};

/* ---------- scenario (prototype only): the data every module reads ---------- */
let D = null;                     // current scenario data
const Scenarios = {};             // filled by data.js
function setScenario(key) {
  D = Scenarios[key].build();
  D.key = key;
  Bus.emit('data');
}
