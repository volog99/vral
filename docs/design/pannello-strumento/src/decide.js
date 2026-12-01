/* =====================================================================
   DA DECIDERE (spec §4.4) — sorted by urgency, similar requests grouped,
   deadline row always present, only the top card has a filled primary.
   ===================================================================== */
const RISK = { low: ['rischio basso', '--calm'], medium: ['rischio medio', '--warn'], high: ['rischio alto', '--danger'], external: ['esterno', '--warn'] };
const Decide = {
  groups() {
    const by = new Map();
    D.decisions.forEach(d => { const k = d.risk === 'high' ? d.id : `${d.area}|${d.kind}|${d.risk}`; (by.get(k) || by.set(k, []).get(k)).push(d); });
    return [...by.values()].map(list => ({ head: list[0], list, n: list.reduce((s, d) => s + (d.group || 1), 0) }))
      .sort((a, b) => (b.head.urgent ? 1 : 0) - (a.head.urgent ? 1 : 0) || (a.head.deadline ?? 1e9) - (b.head.deadline ?? 1e9));
  },
  render() {
    const side = $('#side'), gs = this.groups(), total = D.decisions.reduce((s, d) => s + (d.group || 1), 0);
    side.replaceChildren(h('div.sideh', h('h2#sideH', 'Da decidere'), total ? h('span.cnt', { 'aria-label': `${total} in attesa` }, String(total)) : null, h('span.lbl', total ? 'la più urgente in cima' : '')));
    if (!gs.length) side.append(h('div.empty', h('b', 'Niente da decidere.'), 'Quando servirà una tua scelta la trovi qui, con il motivo e cosa succede se non rispondi. Ti avviso io.'));
    gs.forEach((g, i) => side.append(this.card(g, i === 0)));
    side.append(h('h3.lbl.sec', 'Fatto da solo oggi'));
    if (D.done.length) side.append(h('ul.feed', D.done.map(x => h('li', h('time', hhmm(x.t)), x.d))), h('p.src', 'Ogni azione è nel registro firmato · ', h('a', { href: '#', onclick: e => { e.preventDefault(); openView('sicurezza', { tab: 'registro' }); } }, 'apri il registro')));
    else side.append(h('p.note', 'Ancora nessuna azione autonoma oggi.'));
  },
  card(g, top) {
    const d = g.head, [rl, rc] = RISK[d.risk];
    const many = g.n > 1, pri = top ? 'btn.pri' : 'btn.pri-ghost';
    const due = d.deadline == null ? ['Nessuna scadenza: resta qui finché decidi.', 'calm'] : [`Se non rispondi entro ${fmtMin(d.deadline)}: ${d.dflt || 'non faccio nulla e ti riavviso'}.`, d.deadline <= 120 ? 'attention' : 'calm'];
    return h('article.dec', { style: { '--rc': `var(${rc})` }, 'aria-label': d.title },
      h('div.top', h('span.lbl', `${d.area} · ${d.kind}`), many ? h('span.badge', { style: { color: 'var(--text)' } }, '×' + g.n) : null, h('span.badge', { style: { color: `var(${rc})`, marginLeft: many ? '0' : 'auto' } }, rl)),
      h('h3', many ? `Approvi ${g.n} richieste simili di ${d.kind}?` : d.title),
      h('dl.dl', h('dt', 'Perché'), h('dd', d.why), h('dt', 'Effetto'), h('dd', d.effect)),
      many ? h('div.prev', g.list.slice(0, 3).map(x => h('div', '· ' + x.title.replace(/\?$/, ''))), g.list.length > 3 ? h('div', h('b', `e altre ${g.list.length - 3}`)) : null)
        : d.preview ? h('div.prev', d.preview.map(([k, v]) => h('div', h('b', k + ': '), v))) : null,
      h('div.acts', d.risk === 'high' || !many
        ? [h('button.' + pri, { onclick: () => this.decide(g, 'approva') }, d.risk === 'high' ? 'Conferma' : 'Approva'), h('button.btn', { onclick: () => this.decide(g, 'rifiuta') }, 'Rifiuta'), h('button.btn.quiet', { onclick: () => askAbout(d.title) }, 'Chiedi')]
        : [h('button.' + pri, { onclick: () => this.decide(g, 'approva') }, 'Approva tutte'), h('button.btn', { onclick: () => this.decide(g, 'una') }, 'Una per una')]),
      h('div.due', { 'data-l': due[1] }, sq(), h('span', due[0])));
  },
  decide(g, what) {
    if (what === 'una') { D.decisions = D.decisions.flatMap(d => g.list.includes(d) && d.group ? Array.from({ length: d.group }, (_, i) => ({ ...d, id: d.id + '-' + i, group: null, kind: d.kind + ' ' + (i + 1) })) : [d]); }
    else { D.decisions = D.decisions.filter(d => !g.list.includes(d)); D.done.unshift({ t: new Date(), d: `${what === 'approva' ? 'Approvata' : 'Rifiutata'} da te: ${g.head.title}` }); announce(what === 'approva' ? 'Approvato.' : 'Rifiutato.'); }
    Bus.emit('decided');
  },
};
Bus.on('data', () => Decide.render());
Bus.on('decided', () => { Decide.render(); renderBattito(); renderRail(); Logo.draw(); });
