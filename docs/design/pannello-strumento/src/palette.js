/* =====================================================================
   PALETTE (spec §4.7) — dialog + combobox + listbox, real filtering,
   arrows/Enter/Esc, focus stays in the dialog. Same confirmations as buttons.
   ===================================================================== */
Modules.register({ id: 'nav', commands: () => [
  ...LENSES.map(l => ({ g: 'Apri', t: 'Lente ' + l.name, k: l.d, icon: l.icon, run: () => openView(l.id, l.id === 'memoria' ? { list: true } : {}) })),
  { g: 'Apri', t: 'Nucleo · Comunicazioni', k: 'messaggi dal vivo', icon: 'nucleo', run: () => openView('nucleo', { mode: 'com' }) },
  { g: 'Apri', t: 'Nucleo · Memoria (galassia)', k: 'ricordi', icon: 'memoria', run: () => openView('memoria') },
  { g: 'Azioni', t: 'Registra una spesa', k: 'soldi nuova voce', icon: 'plus', kbd: 'S', run: () => openView('soldi', { tab: 'movimenti' }) },
  { g: 'Azioni', t: 'Nuovo obiettivo', k: 'lavori goal', icon: 'plus', kbd: 'O', run: () => askAbout('Nuovo obiettivo: ', 'Lavori') },
  { g: 'Azioni', t: 'Metti in pausa tutti i lavori', k: 'missioni pausa (l’assistente lo vedrà)', icon: 'pause', run: () => announce('Richiesta conferma: metti in pausa tutti i lavori.') },
  ...D.decisions.slice(0, 5).map(d => ({ g: 'Da decidere', t: d.title, k: d.area, icon: 'check', run: () => { if (isPhone()) { $('#app').classList.add('show-side'); syncNav(); } $('#side article')?.focus?.(); } })),
] });

const Palette = {
  el: null, sel: 0, items: [],
  open(q = '') {
    if (this.el) return;
    const input = h('input#palIn', { role: 'combobox', 'aria-expanded': 'true', 'aria-controls': 'palList', 'aria-autocomplete': 'list', 'aria-label': 'Cerca, apri o comanda', placeholder: 'Cerca, apri una lente o dai un comando…', autocomplete: 'off', 'data-autofocus': '' });
    const list = h('div#palList', { role: 'listbox', 'aria-label': 'Risultati' });
    this.el = h('div.scrim', { onpointerdown: e => { if (e.target === this.el) this.close(); } }, h('div.pal', { role: 'dialog', 'aria-modal': 'true', 'aria-label': 'Palette dei comandi' }, input, list));
    document.body.append(this.el);
    input.value = q === '/' ? '' : q;
    input.addEventListener('input', () => { this.sel = 0; this.render(); });
    input.addEventListener('keydown', e => {
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); const n = this.items.length; if (n) { this.sel = (this.sel + (e.key === 'ArrowDown' ? 1 : -1) + n) % n; this.render(); } }
      else if (e.key === 'Enter') { e.preventDefault(); this.run(this.items[this.sel]); }
      else if (e.key === 'Tab') e.preventDefault();          // focus trap: the dialog has one focusable control
    });
    Layers.open('palette', this.el, { under: [$('#app')], focus: () => input.focus(), onClose: () => { this.el.remove(); this.el = null; } });
    this.render();
  },
  close() { Layers.close('palette'); },
  render() {
    const q = $('#palIn').value.trim().toLowerCase().normalize('NFD').replace(/\p{Diacritic}/gu, '');
    const all = Modules.commands();
    this.items = all.filter(c => !q || (c.t + ' ' + (c.k || '') + ' ' + c.g).toLowerCase().normalize('NFD').replace(/\p{Diacritic}/gu, '').includes(q));
    if (q) this.items.push({ g: 'Chiedi', t: `Chiedi all’assistente: «${$('#palIn').value.trim()}»`, icon: 'ask', run: () => askAbout($('#palIn').value.trim()) });
    const list = $('#palList'); list.textContent = ''; let g = null;
    if (!this.items.length) list.append(h('div.none', 'Nessun risultato.'));
    this.items.forEach((c, i) => {
      if (c.g !== g) { g = c.g; list.append(h('div.pgh.lbl', { role: 'presentation' }, g)); }
      list.append(h('div.opt', { role: 'option', id: 'opt' + i, 'aria-selected': String(i === this.sel), onclick: () => this.run(c), onpointermove: () => { if (this.sel !== i) { this.sel = i; this.render(); } } },
        h('span.g', { 'aria-hidden': 'true' }, icon(c.icon)), h('span', c.t), c.kbd ? h('kbd', c.kbd) : null));
    });
    $('#palIn').setAttribute('aria-activedescendant', this.items.length ? 'opt' + this.sel : '');
    $('#opt' + this.sel)?.scrollIntoView({ block: 'nearest' });
  },
  run(c) { if (!c) return; this.close(); c.run(); },
};
$('#openPal').onclick = () => Palette.open();
addEventListener('keydown', e => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); Palette.el ? Palette.close() : Palette.open(); } });
