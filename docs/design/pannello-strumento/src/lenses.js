/* =====================================================================
   LENTI (spec §3.1, §4.6, §4.8) — one sheet over the Filo (Filo inert),
   tabs + 12-column widgets + "Chiedi su questa lente". "Unknown" ≠ zero.
   ===================================================================== */
const S = (tag, attrs = {}, ...kids) => { const e = document.createElementNS('http://www.w3.org/2000/svg', tag); Object.entries(attrs).forEach(([k, v]) => e.setAttribute(k, v)); kids.flat().forEach(k => k != null && e.append(k instanceof Node ? k : document.createTextNode(String(k)))); return e; };
const W = (span, title, ...kids) => h('section.w.tick' + (span ? '.s' + span : ''), h('h4.lbl', title), kids);
const unk = (t = 'non ancora rilevato') => h('span.lbl', { style: { textTransform: 'none', letterSpacing: '.02em' } }, t);
const big = (v, cls = '') => h('div.big' + cls, v);
const meterRow = (label, val, max, txt, warnAt = .6) => {
  if (val == null || !max) return h('div.meter', h('span', label), h('div.tr'), h('span.val.u', txt || 'non impostato'));
  const p = val / max, c = p > .85 ? '.d' : p > warnAt ? '.w' : '';
  return h('div.meter', h('span', label), h('div.tr', { role: 'meter', 'aria-valuenow': Math.round(p * 100), 'aria-valuemin': 0, 'aria-valuemax': 100, 'aria-label': label }, h('i' + c, { style: { width: Math.min(100, p * 100) + '%' } })), h('span.val', txt));
};
const st = (s, t) => h('span.st', { 'data-s': s }, sq(), t);
const table = (cols, rows) => h('table.t', h('thead', h('tr', cols.map(c => h('th' + (c.r ? '.r' : ''), { scope: 'col' }, c.t)))), h('tbody', rows.map(r => h('tr', r.map((v, i) => h('td' + (cols[i].r ? '.r' : '') + (cols[i].m ? '.m' : ''), v))))));
const emptyW = (span, title, what, action) => W(span, title, h('div.empty', h('b', what), action));

/* Soldi chart: flat 10% area, solid dashed cap line labelled, day ticks, end value */
function moneyChart(b) {
  const W0 = 640, H0 = 170, L = 40, R = 60, T = 12, B = 22, cap = b.settings.limits.per_month || null, n = b.series.length, days = new Date(NOW.getFullYear(), NOW.getMonth() + 1, 0).getDate();
  const ymax = Math.max(cap || 0, ...b.series, 1) * 1.1, x = d => L + (d / (days - 1)) * (W0 - L - R), y = v => T + (1 - v / ymax) * (H0 - T - B);
  const g = S('svg', { viewBox: `0 0 ${W0} ${H0}`, width: '100%', class: 'chart', role: 'img', 'aria-label': `Spesa cumulata del mese: ${eur(b.spent_month)}${cap ? ' su un tetto di ' + eur(cap) : ''}. Previsione a fine mese ${eur(b.forecast_month)}.` });
  [0, .5, 1].forEach(f => { const v = ymax / 1.1 * f; g.append(S('line', { x1: L, x2: W0 - R, y1: y(v), y2: y(v), stroke: cssv('--line'), 'stroke-width': 1 }), S('text', { x: L - 6, y: y(v) + 3, 'text-anchor': 'end' }, Math.round(v))); });
  [1, 8, 15, 22, days].forEach(d => g.append(S('text', { x: x(d - 1), y: H0 - 6, 'text-anchor': 'middle' }, d)));
  if (n) {
    const pts = b.series.map((v, i) => `${x(i)},${y(v)}`).join(' ');
    g.append(S('polygon', { points: `${x(0)},${y(0)} ${pts} ${x(n - 1)},${y(0)}`, fill: cssv('--accent'), 'fill-opacity': .1 }), S('polyline', { points: pts, fill: 'none', stroke: cssv('--accent'), 'stroke-width': 1.5 }));
    if (b.forecast_month) g.append(S('line', { x1: x(n - 1), y1: y(b.series[n - 1]), x2: x(days - 1), y2: y(b.forecast_month), stroke: cssv('--accent'), 'stroke-dasharray': '2 4', 'stroke-width': 1.5 }));
    g.append(S('rect', { x: x(n - 1) - 3, y: y(b.series[n - 1]) - 3, width: 6, height: 6, fill: cssv('--text') }), S('text', { x: x(n - 1) + 8, y: y(b.series[n - 1]) + 4, fill: cssv('--text') }, eur(b.series[n - 1])));
  }
  if (cap) g.append(S('line', { x1: L, x2: W0 - R, y1: y(cap), y2: y(cap), stroke: cssv('--danger'), 'stroke-dasharray': '5 4', 'stroke-width': 1.5 }), S('text', { x: W0 - R + 6, y: y(cap) + 4, fill: cssv('--danger') }, 'tetto ' + cap + ' €'));
  return g;
}

const LENS_DEF = {
  adesso: { t: 'Adesso', p: 'Cosa sta succedendo in questo momento', tabs: ['In corso', 'Agenti', 'Eventi'], ask: 'es. «cosa sta facendo Claude Code?»',
    body(tab) {
      const w = D.work, ex = D.executors;
      if (tab === 0) return [W(4, 'Lavori in corso', big(String(w.missions.filter(m => m.state === 'in corso').length)), h('div.sub', `${w.missions.length} in totale`)),
        W(4, 'Agenti disponibili', big(`${ex.filter(e => e.is_available).length}/${ex.length}`), h('div.sub', ex.filter(e => !e.is_available).map(e => e.display_name.split(' (')[0]).join(', ') + (ex.some(e => !e.is_available) ? ' non pronti' : ''))),
        W(4, 'Messaggi nella rete', D.rate ? big(String(60 * D.rate + 14)) : big('0', '.u'), h('div.sub', D.rate ? 'al minuto · ' : 'nessun traffico · ', h('a', { href: '#', onclick: e => { e.preventDefault(); openView('nucleo', { mode: 'com' }); } }, 'apri Comunicazioni'))),
        w.missions.length ? W(12, 'Missioni', h('ul.list', w.missions.map(m => h('li', h('span.grow', h('b', m.title), h('span.d', `${m.step} · passo ${m.n} di ${m.of} · ${m.exec} · stima ${eur(m.cost)}`)), h('div.mbar', h('div.tr', h('i', { style: { width: m.pct + '%' } })), h('span.lbl', m.pct + '%')), st(m.state === 'in corso' ? 'ok' : 'warn', m.state)))))
          : emptyW(12, 'Missioni', 'Nessuna missione in corso.', 'Dai un obiettivo nel Filo e l’assistente propone un piano da confermare.')];
      if (tab === 1) return [W(12, 'Esecutori', table([{ t: 'Chi' }, { t: 'Tipo', m: 1 }, { t: 'Stato' }, { t: 'Lavori', r: 1 }, { t: 'Costo finora', r: 1 }],
        ex.map(e => [e.display_name, e.kind, e.is_available ? st('ok', 'pronto') : st('warn', e.reason || 'non pronto'), String(e.run_count ?? 0), eur(e.cost_to_date_eur)])))];
      return [W(12, 'Eventi recenti', Ticker.items.length ? h('ul.list', Ticker.items.slice(0, 12).map(x => h('li', h('span.lbl', hhmmss(x.t)), h('span.grow.mono', x.type + ' → ' + x.text)))) : h('div.empty', h('b', 'Nessun evento negli ultimi minuti.'), 'Gli eventi compaiono qui appena l’assistente lavora.'))];
    } },
  lavori: { t: 'Lavori', p: 'Obiettivi, opportunità, ricerche, codice e roadmap', tabs: ['Obiettivi', 'Opportunità', 'Ricerche', 'Codice', 'Roadmap'], ask: 'es. «qual è il prossimo passo per i clienti?»',
    body(tab) {
      const w = D.work;
      const lists = [
        () => w.goals.length ? [W(12, 'Obiettivi', w.goals.map(g => h('div', { style: { padding: '10px 0', borderBottom: '1px solid var(--line)' } }, h('div', { style: { display: 'flex', gap: '12px', alignItems: 'center' } }, h('b.grow', g.t), h('div.mbar', h('div.tr', h('i', { style: { width: g.pct + '%' } })), h('span.lbl', g.pct + '%'))), h('div.sub', `Prossima azione: ${g.next} · scadenza ${g.due}`))))] : [emptyW(12, 'Obiettivi', 'Nessun obiettivo ancora.', 'Scrivi nel Filo cosa vuoi ottenere, con un numero e una data.')],
        () => w.opportunities.length ? [W(12, 'Opportunità', table([{ t: 'Opportunità' }, { t: 'Punteggio', r: 1, m: 1 }, { t: 'Stato' }], w.opportunities.map(o => [o.t, String(o.score), o.st])))] : [emptyW(12, 'Opportunità', 'Nessuna opportunità trovata.', 'La ricerca automatica parte quando la attivi da Sistema → Funzioni.')],
        () => w.research.length ? [W(12, 'Ricerche web', h('ul.list', w.research.map(r => h('li', h('span.grow', h('b', r.t), h('span.d', r.n)), st(r.st === 'completata' ? 'ok' : 'warn', r.st)))))] : [emptyW(12, 'Ricerche web', 'Nessuna ricerca.', 'Chiedi nel Filo: «cerca …».')],
        () => w.coding.length ? [W(12, 'Compiti di programmazione', h('ul.list', w.coding.map(r => h('li', h('span.grow', h('b', r.t), h('span.d', r.who)), st(r.st === 'fatto' ? 'ok' : 'warn', r.st)))))] : [emptyW(12, 'Codice', 'Nessun compito.', '')],
        () => w.roadmap.length ? [W(12, 'Roadmap del progetto', w.roadmap.map(r => meterRow(r.t, r.pct, 100, r.st, 2)))] : [emptyW(12, 'Roadmap', 'Roadmap non disponibile.', '')],
      ];
      return lists[tab]();
    } },
  soldi: { t: 'Soldi', p: 'Capitale, spese, incassi e limiti. Solo tu cambi i limiti.', tabs: ['Panoramica', 'Movimenti', 'Limiti', 'Previsioni'], ask: 'es. «quanto spenderò a novembre?»',
    body(tab) {
      const b = D.budget, L0 = b.settings.limits, setOr = v => v ? eur(v, 0) : null;
      if (tab === 0) return [W(4, 'Disponibile', big(eur(b.available), '.g'), h('div.sub', `su ${eur(b.capital)} di capitale`)),
        W(4, 'Speso nel mese', big(eur(b.spent_month)), h('div.sub', b.forecast_month ? `previsione fine mese ${eur(b.forecast_month)}` : 'previsione non disponibile')),
        W(4, 'Crediti modelli', b.credits.length ? big(eur(b.credits.reduce((s, c) => s + c.v, 0))) : big('—', '.u'), h('div.sub', b.credits.length ? b.credits.map(c => `${c.n} ${eur(c.v)}`).join(' · ') : 'nessun credito registrato')),
        W(8, 'Andamento del mese', b.series.length ? moneyChart(b) : h('div.empty', h('b', 'Nessuna spesa registrata.'), 'Il grafico compare dalla prima voce.')),
        W(4, 'Limiti', meterRow('Mese', L0.per_month ? b.spent_month : null, L0.per_month, setOr(L0.per_month) && `${eur(b.spent_month, 0)} / ${eur(L0.per_month, 0)}`), meterRow('Oggi', L0.per_day ? b.spent_today : null, L0.per_day, setOr(L0.per_day) && `${eur(b.spent_today)} / ${eur(L0.per_day, 0)}`), meterRow('Singola spesa', null, 0, L0.per_operation ? `max ${eur(L0.per_operation, 0)}` : 'non impostato'),
          (!L0.per_month || !L0.per_day) ? h('p.note', 'Un limite non impostato non vuol dire zero: significa che nessuna soglia ti protegge.') : null)];
      if (tab === 1) return [b.entries.length ? W(12, 'Ultimi movimenti', table([{ t: 'Quando', m: 1 }, { t: 'Voce' }, { t: 'Come' }, { t: 'Importo', r: 1, m: 1 }], b.entries.map(e => [e.t.toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }), e.d, e.k, eur(e.v)]))) : emptyW(12, 'Movimenti', 'Nessun movimento.', 'Registra una spesa con «Nuova voce» o con Ctrl K.')];
      if (tab === 2) return [W(6, 'Tetti di spesa', ...[['Al mese', L0.per_month], ['Al giorno', L0.per_day], ['Per singola spesa', L0.per_operation]].map(([l, v]) => h('div.meter', h('span', l), h('span.lbl', v ? eur(v, 0) : 'non impostato'), h('button.btn', 'Cambia')))),
        W(6, 'Come funzionano', h('p.sub', 'Sotto la soglia l’assistente spende da solo e lo registra. Sopra la soglia ti chiede conferma in «Da decidere». Un cambio dei limiti è sempre tuo e va nel registro firmato.'))];
      return [W(12, 'Previsioni', b.forecast_month ? h('p', `Al ritmo attuale chiudi il mese a ${eur(b.forecast_month)}. I crediti OpenRouter finiscono tra circa 5 giorni.`) : h('div.empty', h('b', 'Dati insufficienti per una previsione.'), 'Servono almeno 7 giorni di movimenti.'))];
    } },
  sicurezza: { t: 'Sicurezza', p: 'Permessi, regole, registro firmato, accessi ed emergenza', tabs: ['Permessi', 'Regole', 'Registro', 'Accessi', 'Emergenza'], ask: 'es. «chi può eseguire comandi?»',
    body(tab) {
      const s = D.security, P = REAL.permissions;
      if (tab === 0) return [W(4, 'Azioni negate oggi', big(String(s.denied_today))), W(4, 'Firme del registro valide', s.signatures_ok == null ? big('—', '.u') : big(s.signatures_ok + '%', '.g'), s.signatures_ok == null ? h('div.sub', 'nessuna verifica ancora') : null), W(4, 'Permessi attivi', big(`${Object.values(P).filter(p => p.state === 'on').length}/${Object.keys(P).length}`)),
        W(12, 'Permessi', table([{ t: 'Permesso', m: 1 }, { t: 'Stato' }, { t: 'Ambito', m: 1 }, { t: 'Solo su tuo comando' }], Object.entries(P).map(([k, p]) => [k, st(p.state === 'on' ? 'ok' : 'unknown', p.state === 'on' ? 'attivo' : 'spento'), p.scope.join(', ') || '—', p.owner_command_only ? 'sì' : 'no'])))];
      if (tab === 1) return [s.rules.length ? W(12, 'Regole del proprietario', h('ul.list', s.rules.map(r => h('li', h('span.lbl', r.id), h('span.grow', r.t), st('ok', r.st))))) : emptyW(12, 'Regole', 'Nessuna regola personale.', 'Valgono le regole di base. Puoi aggiungerne dal Filo: «da ora in poi…».')];
      if (tab === 2) return [s.audit.length ? W(12, 'Registro firmato', h('ul.list', s.audit.map(a => h('li', h('span.lbl', hhmm(a.t)), h('span.grow.mono', a.d), st(a.s, a.s === 'ok' ? 'firma valida' : 'negato'))))) : emptyW(12, 'Registro', 'Registro vuoto.', '')];
      if (tab === 3) return [W(12, 'I tuoi accessi (solo tu li vedi)', h('p.note', 'Registro separato: nessun componente dell’assistente può leggerlo (spec §5.4).'), s.access.length ? h('ul.list', s.access.map(a => h('li', h('span.lbl', hhmm(a.t)), h('span.grow', a.d)))) : h('p.sub', 'Nessun accesso registrato.'))];
      return [W(6, 'Arresto di emergenza', h('p', D.status.stopped ? 'Attivo: tutto fermo.' : 'Non attivo.'), h('p.sub', 'Ferma subito ogni attività: missioni in pausa con checkpoint, nessuna nuova chiamata a modelli o strumenti. Si attiva tenendo premuto «Ferma tutto» per un secondo.'), h('p.sub', 'Ultima prova: ' + (s.estop.last_test || 'mai eseguita'))), W(6, 'Osservazione invisibile', Nucleo.rules())];
    } },
  sistema: { t: 'Sistema', p: 'Salute, PC, modelli, esecutori e funzioni disponibili', tabs: ['Salute', 'PC', 'Modelli', 'Funzioni'], ask: 'es. «perché Docker è giallo?»',
    body(tab) {
      const y = D.system, hl = y.health;
      if (tab === 0) return [W(12, `Salute · controllata alle ${hhmm(new Date(hl.checked_at_utc))}`, h('ul.list', hl.checks.map(c => h('li', st(c.status, ''), h('span.grow', h('b', c.title_it), h('span.d', c.detail_it + (c.action_it ? ' ' + c.action_it : ''))), c.status !== 'ok' ? h('button.btn', { onclick: () => askAbout('Come risolvo: ' + c.title_it + '?', 'Sistema') }, 'Chiedi') : null))))];
      if (tab === 1) { const w = y.hw; return [W(6, 'Risorse', meterRow('CPU', w.cpu, 100, w.cpu == null ? null : w.cpu + '%'), meterRow('GPU', w.gpu, 100, w.gpu == null ? null : w.gpu + '%'), meterRow('RAM', w.ram?.[0], w.ram?.[1], w.ram && `${w.ram[0]} / ${w.ram[1]} GB`), meterRow('Disco', w.disk?.[0], w.disk?.[1], w.disk && `${w.disk[0]} / ${w.disk[1]} GB`), w.cpu == null ? h('p.note', 'Campionamento delle risorse: non ancora rilevato (spec §9, NUOVO).') : null),
        W(6, 'Modello locale', w.tps == null ? big('—', '.u') : big(w.tps + ' tok/s'), h('div.sub', w.tps == null ? 'nessun modello locale' : 'velocità media dell’ultima ora'))]; }
      if (tab === 2) return [y.models.length ? W(12, 'Modelli', table([{ t: 'Modello', m: 1 }, { t: 'Dove' }, { t: 'Ruolo' }, { t: 'Stato' }, { t: 'Latenza', r: 1, m: 1 }], y.models.map(m => [m.id, m.where, m.role, st(m.st, m.st === 'ok' ? 'risponde' : m.st), m.lat]))) : emptyW(12, 'Modelli', 'Nessun modello configurato.', 'Installa Ollama per un modello locale gratuito, oppure aggiungi una chiave API. Chiedimi «configura un modello».')];
      return [y.caps.length ? W(12, 'Funzioni disponibili', h('ul.list', y.caps.map(c => h('li', st(c.st, ''), h('span.grow', h('b', c.t), c.d ? h('span.d', c.d) : null))))) : emptyW(12, 'Funzioni', 'Funzioni non ancora rilevate.', '')];
    } },
  memoria: { t: 'Memoria', p: 'Cosa ricorda l’assistente. Solo tu correggi o fai dimenticare.', tabs: ['Elenco'], ask: 'es. «cosa sai delle mie preferenze di spesa?»',
    body() {
      const m = D.memory; if (!m.available) return [W(12, 'Memoria', h('div.empty', h('b', 'Memoria non raggiungibile.'), `Il servizio risponde: «${m.error}». I ricordi sono conservati in Ryzhuk OS: quando torna raggiungibile li vedi qui.`))];
      return [W(12, 'Ricordi più usati', h('ul.list', [...m.items].sort((a, b) => b.uses - a.uses).slice(0, 12).map(x => h('li', sq(`var(${m.cats[x.cat].c})`), h('span.grow', x.text, h('span.d', `${m.cats[x.cat].name} · usato ${x.uses} volte · fonte: ${x.src}`)), h('button.btn', 'Correggi')))), h('div.chips', h('button.chip', { onclick: () => openView('memoria') }, 'Apri la galassia')))];
    } },
};

const Lens = {
  id: null, tab: 0,
  open(id, { tab } = {}) {
    const def = LENS_DEF[id], el = $('#sheet'); this.id = id; this.tab = typeof tab === 'string' ? Math.max(0, def.tabs.findIndex(t => t.toLowerCase() === tab)) : tab || 0;
    LensGrid.close();
    el.replaceChildren(
      h('div.sh-head', h('div', h('h2#shTitle', { tabindex: '-1' }, def.t), h('p', def.p)), id === 'soldi' ? h('button.btn', { onclick: () => Palette.open('spesa') }, icon('plus', ''), 'Nuova voce') : null, h('button.btn', { onclick: () => openView('filo'), 'aria-label': 'Chiudi la lente' }, 'Chiudi', h('kbd.esc', 'Esc'))),
      def.tabs.length > 1 ? h('div.tabs', { role: 'tablist', 'aria-label': def.t }, def.tabs.map((t, i) => h('button.tab', { role: 'tab', id: 'tab-' + i, 'aria-selected': String(i === this.tab), tabindex: i === this.tab ? '0' : '-1', 'aria-controls': 'shBody', onclick: () => this.setTab(i), onkeydown: e => this.tabKey(e, i) }, t))) : null,
      h('div.sh-body#shBody', { role: def.tabs.length > 1 ? 'tabpanel' : null, 'aria-labelledby': def.tabs.length > 1 ? 'tab-' + this.tab : 'shTitle' }, def.body(this.tab)),
      h('form.sh-ask', { onsubmit: e => { e.preventDefault(); askAbout(e.target.q.value || def.ask, def.t); } }, h('label.vh', { for: 'shQ' }, 'Chiedi all’assistente su ' + def.t), h('input#shQ', { name: 'q', placeholder: 'Chiedi all’assistente su questa lente… ' + def.ask }), h('button.send', { 'aria-label': 'Chiedi all’assistente' }, icon('send'))));
    el.classList.add('open');
    if (!Layers.has('sheet')) Layers.open('sheet', el, { under: [$('#filo')], focus: () => $('#shTitle').focus(), onClose: () => { el.classList.remove('open'); if (View.current === id) { View.current = 'filo'; syncNav(); } } });
  },
  setTab(i) { this.open(this.id, { tab: i }); $('#tab-' + i).focus(); },
  tabKey(e, i) { const n = LENS_DEF[this.id].tabs.length; const j = e.key === 'ArrowRight' ? (i + 1) % n : e.key === 'ArrowLeft' ? (i - 1 + n) % n : null; if (j != null) { e.preventDefault(); this.setTab(j); } },
};
Bus.on('data', () => { if (Layers.has('sheet') && Lens.id && View.current === Lens.id) Lens.open(Lens.id, { tab: Lens.tab }); });
Bus.on('decided', () => { if (Layers.has('sheet') && Lens.id) Lens.open(Lens.id, { tab: Lens.tab }); });
