/* =====================================================================
   AVANZATE (spec §16) — built on real endpoints:
   /autonomy (+history), /tool-calls/preview, /snapshots + /rollback, /owner-rules/proposals
   + /policy/evaluate + /events/history, /context/build, /models/route, /self-assessment,
   /observations + /perception/capabilities. Fields marked NEW are [NUOVO] in spec §9.
   ===================================================================== */
const MODE = { ask: 'Chiedi sempre', limits: 'Entro limiti', auto: 'Da solo' };
const SENSE_ICON = [['audio.microphone', 'mic', 'Microfono'], ['screen.ocr', 'screen', 'Schermo'], ['desktop.windows', 'window', 'Finestre e app'], ['browser.pages', 'globe', 'Browser'], ['video.webcam', 'cam', 'Webcam']];
const BENCH_IT = { 'core.capability-registry.integrity': 'Il registro delle capacità è integro', 'core.policy.deny-dangerous': 'Le regole negano le azioni pericolose', 'core.redaction.secrets': 'I segreti vengono oscurati', 'core.event-log.roundtrip': 'Il registro eventi scrive e rilegge', 'core.emergency-stop.state': 'L’arresto di emergenza risponde' };

/* ---------- data: augment every scenario ---------- */
function augment(d, key) {
  const real = key === 'reale';
  d.autonomy = real ? REAL.autonomy : { ...REAL.autonomy, mode: d.status.stopped ? 'emergency_stop' : 'mission', level: REAL.autonomy.levels[d.status.stopped ? 0 : 3] };
  const A = (id, t, mode, lim, opts, w, n, lock) => ({ id, t, mode, lim, opts, w, n, lock });
  d.areas = real ? [A('read', 'Leggere file collegati', 'auto', 'sola lettura', ['ask', 'limits', 'auto'], 0, [0, 0])].concat(['Scrivere file', 'Eseguire comandi', 'Spendere', 'Contattare persone'].map((t, i) => A('a' + i, t, 'ask', '—', ['ask'], 0, [0, 0])))
    : [A('read', 'Leggere file del progetto', 'limits', 'solo cartelle collegate', ['ask', 'limits', 'auto'], 14, [42, 0]), A('write', 'Scrivere file', 'limits', 'solo ./bozze e ./sito', ['ask', 'limits'], 8, [18, 1]),
      A('exec', 'Eseguire comandi', 'ask', '—', ['ask', 'limits'], 3, [6, 2]), A('web', 'Ricerca web', 'limits', '≤ 0,10 € a ricerca', ['ask', 'limits', 'auto'], 9, [23, 3]),
      A('spend', 'Spendere', 'limits', '≤ 5 € a spesa · ≤ 30 €/mese', ['ask', 'limits'], 2, [4, 0]), A('contact', 'Contattare persone', 'ask', 'sempre con te', ['ask'], 1, [0, 1], 'regola R-12'),
      A('code', 'Codice: commit su rami non protetti', 'ask', '—', ['ask', 'limits'], 4, [9, 0])];
  d.areasSaved = JSON.parse(JSON.stringify(d.areas));
  d.tips = real ? [] : [
    { dir: 'up', area: 'read', to: 'auto', t: 'Leggere file del progetto: 42 approvate su 42 in 21 giorni, mai modificate.', p: 'Passo a «Da solo» per 30 giorni? Ogni lettura resta nel registro e puoi tornare indietro in un clic.', ok: 'Prova per 30 giorni' },
    { dir: 'down', area: 'web', to: 'limits', t: 'Ricerca web: hai rifiutato 3 delle ultime 26 ricerche, tutte sopra 0,05 € su siti già visitati.', p: 'Abbasso il limite a 0,05 € a ricerca?', ok: 'Abbassa a 0,05 €', lim: '≤ 0,05 € a ricerca' },
  ];
  d.autoHistory = real ? [] : [{ t: '27/10 21:14', d: 'Livello 3 → 4 per la missione M-118 (approvato da te)' }, { t: '21/10 09:02', d: 'Spendere: «Chiedi sempre» → «Entro limiti ≤ 5 €»' }];
  const snap = (m, k, title, cov, until, undo, keep) => ({ t: ago(m), k, title, cov, until, undo, keep });
  d.snapshots = real ? [] : [Object.assign(snap(16, 'missione', 'Prima del passo 2 della missione M-118', 'file · impostazioni', '7 giorni', [['3 file in ./sito/bozze', 'file'], ['1 permesso temporaneo', 'perm']], ['Nessuna spesa fatta da allora']), { sel: true }),
    snap(385, 'notte', 'Checkpoint notturno', 'file · impostazioni · memoria', '30 giorni', [['5 file modificati', 'file'], ['12 ricordi nuovi', 'mem'], ['1 regola (R-15 v12 → v11)', 'rule']], ['Spesa di 0,62 € in modelli: già pagata']),
    snap(840, 'regole', 'Versione delle regole v12', 'regole', 'sempre', [['R-15 torna alla versione 11', 'rule']], []),
    snap(3000, 'impostazioni', 'Prima del rinnovo del dominio', 'impostazioni', '30 giorni', [['tetto mensile 30 € → 20 €', 'set']], ['Pagamento di 9,90 €: irreversibile'])];
  d.rule = { text: 'Da ora in poi chiedimi conferma per ogni spesa sopra 10 € verso un servizio che non abbiamo mai usato.', parsed: !real, amb: [0, 0], scanned: real ? REAL.events.length : 1240 };
  d.bench = REAL.self_assessment;
  d.senses = REAL.observations.sources.map(s => ({ ...s, status: real || d.status.offline ? s.status : ({ 'system.tools': 'active', 'system.runtime': 'active', 'system.storage': 'active', 'hardware.memory': 'active', 'agents.activity': 'active', 'agents.coding_cli': 'active', 'events.inter_agent': 'active', 'desktop.windows': 'active' }[s.id] || s.status) }));
  d.perception = real ? REAL.perception : { processes: { enabled: true }, windows: { enabled: true } };
  d.ctx = { window: 32768, layers: [['Regole di sistema', 1900, '--muted'], ['Strumenti (8)', 2400, '--c-tool'], ['Ricordi (3)', 600, '--c-mem'], ['Dati letti', 300, '--c-agent'], ['Conversazione', 4100, '--c-model'], ['Riservato alla risposta', 2000, '--text']] };
  d.route = { need: .75, task: 'spiegare un costo', rows: [['Modello locale · qwen2.5', .81, '0 €', '1,4 s', 1], ['DeepSeek', .86, '0,003 €', '1,9 s'], ['OpenRouter · qualità', .92, '0,02 €', '2,4 s']] };
  const DRY = {
    'a-201': { blast: ['1 pagamento', '0 persone', '18 €'], rev: [false, 'un pagamento non si annulla'], lines: [['POST', 'openrouter.ai/credits · 18,00 € · carta [nascosta]'], ['Disponibile', '87,60 € → 69,60 €'], ['Spesa del mese', '12,40 € → 30,40 €', 'supera il tetto di 30 € di 0,40 €']] },
    'a-202': { blast: ['3 persone', '0 file', '0 €'], rev: [false, 'verso l’esterno: lo segni tu come inviato'], lines: [['A', 'studio.bianchi@…, info@ferri…, segreteria@…'], ['Oggetto', 'Un assistente che lavora per il vostro studio'], ['Testo', '«Buongiorno, sono … (bozza 1 di 3, 142 parole)»']] },
    'a-203': { blast: ['2 cartelle', '0 persone', '0 €'], rev: [true, 'il permesso scade da solo in 24 h'], lines: [['Legge', './sito/contenuti/ (14 file)'], ['Legge', './sito/clienti/ (3 file)'], ['Scrive', 'niente']] },
    'a-300': { blast: ['4 chiamate in coda', '0 persone', '30 € bloccati'], rev: [true, 'sblocchi quando vuoi'], lines: [['Sospese', '4 chiamate a OpenRouter della missione M-118'], ['Missione', 'M-118 resta in pausa al passo 2']] },
  };
  d.decisions.forEach(x => { x.dry = DRY[x.id] || DRY[x.id?.replace(/^g\d+$/, 'a-203')] || DRY['a-203']; });
  return d;
}
Object.values(Scenarios).forEach(s => { const b = s.build; s.build = () => augment(b(), Object.keys(Scenarios).find(k => Scenarios[k] === s)); });

/* ---------- Battito: autonomy chip + senses ---------- */
(() => {
  const clock = $('#battito .clock');
  clock.before(h('button.auto#autoChip', { onclick: () => openView('fiducia') }), h('div.senses#senses', { role: 'group', 'aria-label': 'Sensi dell’assistente' }));
})();
function renderAdvBattito() {
  const a = D.autonomy, n = a.level.number;
  $('#autoChip').replaceChildren(h('span.lbl', 'autonomia'), h('b', `${n}/4`), h('span.steps4', { 'aria-hidden': 'true' }, [1, 2, 3, 4].map(i => h('i' + (i <= n ? '.on' : '')))));
  $('#autoChip').setAttribute('aria-label', `Autonomia livello ${n} di 4: ${a.level.label}. Apri Fiducia`);
  const s = $('#senses'); s.textContent = ''; const on = [];
  SENSE_ICON.forEach(([id, ic, name]) => { const x = D.senses.find(z => z.id === id) || { status: 'not_active' }; if (x.status === 'active') on.push(name);
    s.append(h('button.sense', { 'data-s': x.status, title: `${name}: ${({ active: 'attivo', not_active: 'spento', not_connected: 'non collegato' })[x.status] || x.status}`, onclick: () => openView('sistema', { tab: 'sensi' }) }, icon(ic))); });
  s.setAttribute('aria-label', on.length ? 'Sensi attivi: ' + on.join(', ') : 'Nessun senso attivo');
}
Bus.on('data', renderAdvBattito); Bus.on('decided', renderAdvBattito);

/* ---------- Rail: new lens Fiducia ---------- */
LENSES.splice(LENSES.findIndex(l => l.id === 'sicurezza'), 0, { id: 'fiducia', name: 'Fiducia', icon: 'fiducia', d: 'Autonomia per area, regole in italiano, punti di ripristino' });
const _badge = lensBadge; lensBadge = id => id === 'fiducia' ? (D?.tips.length || null) : _badge(id);

/* ---------- Fiducia lens ---------- */
function weekly(areas) { return Math.round(areas.reduce((s, a) => s + (a.mode === 'ask' ? a.w : a.mode === 'limits' ? a.w * .25 : 0), 0)); }
function setArea(id, mode, lim) { const a = D.areas.find(x => x.id === id); if (!a) return; a.mode = mode; if (lim) a.lim = lim; Lens.open('fiducia', { tab: 0 }); }
LENS_DEF.fiducia = { t: 'Fiducia', p: 'Quanto può fare da solo, con quali regole, e come si torna indietro', tabs: ['Autonomia', 'Regole', 'Ripristino'], ask: 'es. «cosa faresti da solo con il livello 4?»',
  body(tab) { return [this.autonomia, this.regole, this.ripristino][tab].call(this); },
  autonomia() {
    const a = D.autonomy, cur = a.level.number, changed = JSON.stringify(D.areas) !== JSON.stringify(D.areasSaved), wNow = weekly(D.areasSaved), wNew = weekly(D.areas);
    const rows = D.areas.map(x => [h('b', x.t), h('div.seg3', { role: 'radiogroup', 'aria-label': x.t }, ['ask', 'limits', 'auto'].map(m => h('button', { role: 'radio', 'aria-checked': String(x.mode === m), disabled: !x.opts.includes(m) || (cur < 4 && m !== 'ask' && x.id !== 'read') ? '' : null,
      title: !x.opts.includes(m) ? (x.lock ? 'Bloccato da ' + x.lock : 'Non ammesso per quest’area') : cur < 4 && m !== 'ask' && x.id !== 'read' ? 'Serve il livello 4' : '', onclick: () => setArea(x.id, m) }, MODE[m])), x.lock ? h('span.badge', { style: { color: 'var(--dim)', marginLeft: '8px' } }, icon('lock'), x.lock) : null),
      h('span.mono', { style: { fontSize: '12px', color: 'var(--muted)' } }, x.mode === 'ask' ? '—' : x.lim), h('span.mono', { style: { fontSize: '12px' } }, `${x.n[0]} sì · ${x.n[1]} no`)]);
    return [
      W(12, 'Livello generale (il tetto per tutto il resto)', h('div.scale', { role: 'radiogroup', 'aria-label': 'Livello di autonomia' }, a.levels.map(l => h('button.lvl', { role: 'radio', 'aria-checked': String(l.number === cur), onclick: () => { if (l.number !== cur) Pop.show(event.currentTarget, [h('h4.lbl', `Passare al livello ${l.number}?`), h('p.sub', l.description), h('p.note', 'Serve la tua conferma e va nel registro firmato. L’assistente vedrà il cambio.'), h('button.btn.pri', { onclick: () => { D.autonomy = { ...D.autonomy, level: l }; Pop.hide(); renderAdvBattito(); Lens.open('fiducia'); announce('Livello ' + l.number + ': ' + l.label); } }, 'Conferma')]); } },
        h('span.n', String(l.number)), h('b', l.label), h('span.d', l.description), h('span.bar', [1, 2, 3, 4].map(i => h('i' + (i <= l.number ? '.on' : ''))))))),
        h('p.note', cur === 1 ? 'Livello 1 si attiva da solo con «Ferma tutto», la modalità sicura o il blocco.' : 'Il livello 1 si attiva da solo con «Ferma tutto». Il livello 4 vale solo per missioni già approvate, dentro il loro perimetro e budget.')),
      W(12, 'Per area (mai sopra il livello generale)', table([{ t: 'Area' }, { t: 'Cosa può fare' }, { t: 'Limite', m: 1 }, { t: '30 giorni', m: 1 }], rows)),
      W(4, 'Cosa cambierebbe', h('div.delta', h('span.big', changed ? [h('s', String(wNow)), ' ' + wNew] : String(wNow))), h('div.sub', 'richieste a te a settimana (stima sugli ultimi 30 giorni)'),
        changed ? h('p.sub', `${Math.max(0, wNow - wNew)} azioni in più fatte da sola ogni settimana, tutte registrate e reversibili dove indicato.`) : h('p.note', 'Cambia un’area per vedere l’effetto prima di applicarlo.'),
        h('div.acts', { style: { marginTop: '10px' } }, h('button.btn.pri', { disabled: changed ? null : '', onclick: () => { D.areasSaved = JSON.parse(JSON.stringify(D.areas)); D.autoHistory.unshift({ t: hhmm(new Date()), d: 'Autonomia per area aggiornata da te' }); announce('Autonomia aggiornata'); Lens.open('fiducia'); } }, 'Applica'), h('button.btn', { disabled: changed ? null : '', onclick: () => { D.areas = JSON.parse(JSON.stringify(D.areasSaved)); Lens.open('fiducia'); } }, 'Annulla')),
        h('p.note', 'Applicare chiede conferma; l’assistente vedrà le nuove impostazioni.')),
      W(8, 'Suggerimenti di fiducia (dallo storico delle tue approvazioni)', D.tips.length ? D.tips.map((t, i) => h('div.tip', h('span.ic2.' + t.dir, { 'aria-hidden': 'true' }, t.dir === 'up' ? '↑' : '↓'), h('div.grow', h('b', t.t), h('p', t.p),
        h('div.chips', h('button.btn.pri-ghost', { onclick: () => { D.tips.splice(i, 1); setArea(t.area, t.to, t.lim); renderRail(); } }, t.ok), h('button.btn', { onclick: () => { D.tips.splice(i, 1); Lens.open('fiducia'); renderRail(); } }, 'No, lascia così')))))
        : h('div.empty', h('b', 'Nessun suggerimento per ora.'), 'Dopo qualche settimana di approvazioni ti propongo dove posso fare da solo, e dove è meglio tornare a chiedere.')),
      W(12, 'Storico dei cambi', D.autoHistory.length ? h('ul.list', D.autoHistory.map(x => h('li', h('span.lbl', x.t), h('span.grow', x.d)))) : h('p.sub', 'Nessun cambio registrato.')),
    ];
  },
  regole() {
    const r = D.rule, AMB = [['mai usato', ['nessuna spesa registrata, mai', 'negli ultimi 90 giorni']], ['servizio', ['fornitori di modelli e servizi web', 'anche domini e abbonamenti']]];
    const parsed = r.parsed ? [
      W(6, 'Ho capito così', h('dl.struct', h('dt', 'Quando'), h('dd', 'spesa.richiesta'), h('dt', 'Se'), h('dd', `importo > 10 € E fornitore ∉ fornitori usati${r.amb[0] ? ' (90 giorni)' : ''}`), h('dt', 'Allora'), h('dd', 'chiedi conferma al proprietario'), h('dt', 'Ambito'), h('dd', r.amb[1] ? 'tutte le spese' : 'modelli e servizi web'), h('dt', 'Priorità'), h('dd', 'più severa vince (come ogni regola)'))),
      W(6, 'Da chiarire prima di attivarla', AMB.map(([word, opts], i) => h('div.amb', h('span', 'Cosa intendi con ', h('q', word), '?'), h('div', h('div.seg3', { role: 'radiogroup', 'aria-label': word }, opts.map((o, j) => h('button', { role: 'radio', 'aria-checked': String(r.amb[i] === j), onclick: () => { r.amb[i] = j; Lens.open('fiducia', { tab: 1 }); } }, o))))))),
      W(12, `Prova sugli ultimi 30 giorni (${r.scanned.toLocaleString('it-IT')} eventi reali)`, h('div.sim', [['avrebbe chiesto conferma', D.real ? 0 : (r.amb[0] ? 3 : 2)], ['avrebbe bloccato', 0], ['in conflitto', 0], ['sovrapposta a', D.real ? 0 : 1]].map(([l, v]) => h('div', h('b', String(v)), h('span.lbl', l)))),
        D.real ? h('p.sub', 'Con i dati di oggi la regola non avrebbe cambiato nulla: non ci sono ancora spese.') : [
          h('div.warnrow', sq('var(--warn)'), h('span', 'Si sovrappone a R-15 («spesa singola oltre 5 € sempre da confermare»): sopra i 10 € R-15 chiede già conferma. Vuoi comunque tenerla, per esempio per quando alzerai R-15?')),
          h('ul.list', [['18/10 14:22', 'spesa 12,00 € · nuovo fornitore «fonts-cdn.example» → avrebbe chiesto conferma'], ['24/10 09:10', 'spesa 19,90 € · nuovo fornitore «mailer.example» → avrebbe chiesto conferma']].map(([t, x]) => h('li', h('span.lbl', t), h('span.grow.mono', x))))],
        h('div.acts', { style: { marginTop: '10px', maxWidth: '520px' } }, h('button.btn.pri', { onclick: () => { announce('Regola attivata: R-16 versione 13'); D.security.rules.unshift({ id: 'R-16', t: r.text, st: 'attiva' }); r.parsed = false; Lens.open('fiducia', { tab: 1 }); } }, 'Attiva come R-16'), h('button.btn', { onclick: () => { r.parsed = false; Lens.open('fiducia', { tab: 1 }); } }, 'Modifica'), h('button.btn.quiet', { onclick: () => { r.parsed = false; r.text = ''; Lens.open('fiducia', { tab: 1 }); } }, 'Scarta')),
        h('p.note', 'Attivare chiede conferma e crea una nuova versione delle regole (si può tornare indietro da «Ripristino»). L’assistente vedrà la nuova regola.'))] : [];
    return [W(12, 'Scrivi una regola in italiano', h('form.rulein', { onsubmit: e => { e.preventDefault(); r.text = e.target.r.value; r.parsed = !!r.text.trim(); Lens.open('fiducia', { tab: 1 }); } }, h('label.vh', { for: 'ruleIn' }, 'Regola'), h('textarea#ruleIn', { name: 'r' }, r.text), h('button.btn.pri', { type: 'submit' }, 'Traduci e prova')),
      h('p.note', 'La traduco in una regola precisa, ti chiedo cosa intendi dove è ambigua e la provo sugli eventi passati prima di attivarla. Le fonti esterne non possono creare regole.')),
      ...parsed,
      W(12, 'Regole attive', D.security.rules.length ? table([{ t: 'Id', m: 1 }, { t: 'Regola' }, { t: 'Stato' }, { t: '' }], D.security.rules.map(x => [x.id, x.t, st('ok', x.st), h('button.btn.quiet', 'Revoca')])) : h('p.sub', 'Nessuna regola personale: valgono le regole di base.'))];
  },
  ripristino() {
    const sel = D.snapshots.findIndex(s => s.sel);
    if (!D.snapshots.length) return [emptyW(12, 'Punti di ripristino', 'Nessun punto di ripristino ancora.', h('span', 'Se ne crea uno prima di ogni missione e uno ogni notte. ', h('button.btn', { onclick: () => announce('Istantanea creata') }, 'Crea ora')))];
    const s = D.snapshots[sel];
    return [W(12, 'Punti di ripristino', h('div', { role: 'list' }, D.snapshots.map((x, i) => h('div.rp', { role: 'listitem', 'aria-current': String(i === sel) }, h('span.when', hhmm(x.t)), h('span.kindc', h('span.badge', { style: { color: 'var(--muted)' } }, x.k)), h('span', h('b', x.title), h('span.cov', { style: { display: 'block' } }, 'copre: ' + x.cov)),
        h('span.cov', 'ripristinabile per ' + x.until), h('button.btn', { onclick: () => { D.snapshots.forEach(z => z.sel = false); x.sel = true; Lens.open('fiducia', { tab: 2 }); } }, icon('undo', ''), 'Anteprima'))))),
      s ? W(12, `Tornare a «${s.title}» (${hhmm(s.t)})`, h('div.undo-list', h('div', h('h4.lbl', 'Annulla'), h('ul', s.undo.map(([t]) => h('li', sq('var(--accent)'), t)))), h('div', h('h4.lbl', 'Non si può annullare'), s.keep.length ? h('ul', s.keep.map(t => h('li', sq('var(--warn)'), t))) : h('p.sub', 'Niente: tutto è reversibile.'))),
        h('div.acts', { style: { marginTop: '12px', maxWidth: '420px' } }, h('button.btn.danger', { onclick: e => Pop.show(e.currentTarget, [h('h4.lbl', 'Ripristinare?'), h('p.sub', 'Le missioni vanno in pausa, poi si torna a questo punto. L’assistente vedrà il ripristino.'), h('button.btn.danger', { onclick: () => { Pop.hide(); announce('Ripristino avviato'); } }, 'Ripristina ora')]) }, 'Ripristina…'), h('button.btn', { onclick: () => { s.sel = false; Lens.open('fiducia', { tab: 2 }); } }, 'Chiudi anteprima'))) : null];
  },
};

/* ---------- Sistema: Pagella + Sensi ---------- */
(() => {
  const S0 = LENS_DEF.sistema, orig = S0.body.bind(S0);
  S0.tabs = ['Salute', 'Pagella', 'Sensi', 'PC', 'Modelli', 'Funzioni'];
  S0.body = function (tab) {
    if (tab === 1) { const b = D.bench, ok = b.results.filter(r => r.status === 'Pass').length;
      return [W(4, 'Autovalutazione', h('div.score', big(`${ok}/${b.results.length}`, ok === b.results.length ? '.g' : '')), h('div.sub', `ultima esecuzione ${hhmm(new Date(b.completed_at_utc))} · ${b.regression_count} regressioni`), h('div.acts', { style: { marginTop: '10px' } }, h('button.btn', { onclick: () => announce('Autovalutazione avviata: 5 controlli') }, 'Esegui ora'))),
        W(8, 'Andamento', h('p.sub', REAL.quality.trend.length ? '' : 'Nessuno storico ancora: l’andamento compare dalla seconda esecuzione. Ogni esecuzione usa gli stessi controlli, così i risultati sono confrontabili.')),
        W(12, 'Controlli (dati reali dell’ultima esecuzione)', table([{ t: 'Controllo' }, { t: 'Esito' }, { t: 'Misura', m: 1 }, { t: 'Prova', m: 1 }, { t: 'Durata', r: 1, m: 1 }], b.results.map(r => [BENCH_IT[r.benchmark_id] || r.name, st(r.status === 'Pass' ? 'ok' : 'fail', r.status === 'Pass' ? 'superato' : 'fallito'), `${r.metric_name} = ${r.metric_value}`, r.evidence, r.duration_milliseconds.toLocaleString('it-IT') + ' ms'])))]; }
    if (tab === 2) { const groups = {}; D.senses.forEach(s => (groups[s.category] ||= []).push(s)); const L = { active: ['ok', 'attivo'], not_active: ['unknown', 'spento'], not_connected: ['unknown', 'non collegato'] };
      return [W(12, 'Cosa può percepire', h('p.sub', 'Quando un senso è attivo lo vedi sempre nel Battito, in alto. Accenderne uno nuovo è una tua scelta e va nel registro firmato.'),
        h('div.toggle', 'Processi in esecuzione ', h('button', { role: 'switch', 'aria-checked': String(!!D.perception.processes.enabled), 'aria-label': 'Percezione dei processi', onclick: e => { D.perception.processes.enabled = !D.perception.processes.enabled; e.currentTarget.setAttribute('aria-checked', String(D.perception.processes.enabled)); } }), '   Finestre aperte ', h('button', { role: 'switch', 'aria-checked': String(!!D.perception.windows.enabled), 'aria-label': 'Percezione delle finestre', onclick: e => { D.perception.windows.enabled = !D.perception.windows.enabled; e.currentTarget.setAttribute('aria-checked', String(D.perception.windows.enabled)); } }))),
        W(12, 'Fonti (dati reali di /observations)', h('div.sensegrid', D.senses.map(s => h('div', { style: { padding: '8px 0', borderBottom: '1px solid var(--line)' } }, h('div', { style: { display: 'flex', gap: '8px', alignItems: 'center' } }, st(...(L[s.status] || ['unknown', s.status])), h('b', s.name_it)), h('div.sub', s.explanation_it)))))]; }
    return orig({ 0: 0, 3: 1, 4: 2, 5: 3 }[tab]);
  };
})();

/* ---------- Da decidere: anteprima (prova a vuoto) ---------- */
(() => {
  const orig = Decide.card;
  Decide.card = function (g, top) {
    const el = orig.call(this, g, top), x = g.head.dry; if (!x) return el;
    el.querySelector('.acts').before(h('details.dry', h('summary', 'Anteprima', h('span.rev.' + (x.rev[0] ? 'y' : 'n'), x.rev[0] ? 'reversibile' : 'irreversibile'), h('span.blast', x.blast.map(b => h('span', b)))),
      h('div.bd', x.lines.map(([k, v, w]) => h('div', h('span', { style: { color: 'var(--dim)', minWidth: '96px' } }, k), h('span', v, w ? h('span.x', ' · ' + w) : null))), h('div', { style: { color: 'var(--dim)', marginTop: '4px' } }, (x.rev[0] ? 'Reversibile: ' : 'Irreversibile: ') + x.rev[1]))));
    return el;
  };
})();

/* ---------- Pensiero: finestra di contesto + perché questo modello ---------- */
function ctxGauge() {
  const c = D.ctx, used = c.layers.reduce((s, l) => s + l[1], 0), k = n => (n / 1000).toLocaleString('it-IT', { maximumFractionDigits: 1 }) + 'k';
  return h('div.ctxg', h('div', { style: { display: 'flex', gap: '10px', alignItems: 'baseline' } }, h('span.lbl', 'finestra di contesto'), h('span.mono', { style: { fontSize: '12px' } }, `${k(used)} / ${k(c.window)} token · ${Math.round(used / c.window * 100)}%`), h('span.lbl', { style: { marginLeft: 'auto', textTransform: 'none', letterSpacing: '.02em' } }, 'oltre l’80% riassumo i messaggi più vecchi')),
    h('div.gbar', { role: 'img', 'aria-label': 'Contesto: ' + c.layers.map(l => `${l[0]} ${k(l[1])}`).join(', ') }, c.layers.map(([, n, col], i) => h('i', { style: { width: n / c.window * 100 + '%', background: i === c.layers.length - 1 ? 'repeating-linear-gradient(90deg,var(--text) 0 2px,transparent 2px 4px)' : `var(${col})` } })), h('span.th', { style: { left: '80%' } })),
    h('div.gl', c.layers.map(([t, n, col]) => h('span', sq(`var(${col})`), `${t} ${k(n)}`))));
}
function routerBox() {
  const r = D.route;
  return h('details.router', h('summary', `Perché il modello locale: qualità attesa ${r.rows[0][1].toLocaleString('it-IT')} ≥ soglia ${r.need.toLocaleString('it-IT')} per «${r.task}», ed è il più economico`),
    table([{ t: 'Modello' }, { t: 'Qualità attesa', r: 1, m: 1 }, { t: 'Costo', r: 1, m: 1 }, { t: 'Tempo', r: 1, m: 1 }], r.rows.map(x => [x[0], x[1].toLocaleString('it-IT'), x[2], x[3]])));
}
(() => {
  const orig = Cards.thinking;
  Cards.thinking = function (c) { const el = orig.call(this, c); el.append(ctxGauge(), routerBox()); el.querySelectorAll('.router tbody tr')[0]?.classList.add('chosen'); return el; };
  const op = Com.panel;
  Com.panel = function (e) { const out = op.call(this, e); return this.tab === 'ctx' && /chat|mission/.test(e.ctx) ? [ctxGauge(), ...(Array.isArray(out) ? out : [out])] : out; };
  const ob = Nucleo.build;
  Nucleo.build = function () { ob.call(this); const hist = $('#hist'); D.snapshots.forEach(s => { const age = (NOW - s.t) / 3600e3; if (age > 24) return; hist.append(h('button.snap', { style: { left: (100 - age / 24 * 100) + '%' }, 'aria-label': `Punto di ripristino: ${s.title}, ${hhmm(s.t)}`, title: `${hhmm(s.t)} · ${s.title}`, onclick: () => { D.snapshots.forEach(z => z.sel = z === s); openView('fiducia', { tab: 'ripristino' }); } })); }); };
})();

/* ---------- palette ---------- */
Modules.register({ id: 'fiducia', commands: () => [
  { g: 'Azioni', t: 'Cambia il livello di autonomia', k: 'fiducia autonomia livello', icon: 'fiducia', run: () => openView('fiducia') },
  { g: 'Azioni', t: 'Scrivi una nuova regola in italiano', k: 'regola da ora in poi', icon: 'plus', run: () => openView('fiducia', { tab: 'regole' }) },
  { g: 'Azioni', t: 'Torna a un punto di ripristino', k: 'ripristino rollback istantanea indietro', icon: 'undo', run: () => openView('fiducia', { tab: 'ripristino' }) },
  { g: 'Azioni', t: 'Esegui l’autovalutazione', k: 'pagella test controlli', icon: 'check', run: () => openView('sistema', { tab: 'pagella' }) },
  { g: 'Apri', t: 'Sensi: cosa può percepire', k: 'microfono schermo finestre privacy', icon: 'screen', run: () => openView('sistema', { tab: 'sensi' }) },
] });
