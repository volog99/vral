/* =====================================================================
   DATA — prototype scenarios. Shapes follow the real API where it exists
   (/graph, /health, /permissions, /executors, /budget, /summary/morning);
   fields marked NEW are the [NUOVO] items of spec §9.
   REAL is injected by build.py from src/dati-reali.json.
   ===================================================================== */
const rng = s => () => { s |= 0; s = s + 0x6D2B79F5 | 0; let t = Math.imul(s ^ s >>> 15, 1 | s); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
const NOW = new Date();
const ago = m => new Date(NOW - m * 60000);

/* ---------- base graph (real /graph shape) ---------- */
function baseGraph() {
  const n = (id, type, label, status = 'idle', x = {}) => ({ id, type, label, status, metrics: {}, mock: false, ...x });
  const nodes = [
    n('assistant_core', 'assistant_core', 'Ryzhuk Assistant', 'active', { autonomy_mode: 'supervised', metrics: { tasks_running: 2 } }),
    n('model:qwen2.5-7b', 'model', 'Modello locale', 'active', { metrics: { latency_ms: 840 } }),
    n('model:deepseek-chat', 'model', 'DeepSeek', 'idle'),
    n('model:openrouter-mix', 'model', 'OpenRouter', 'idle'),
    n('provider:openrouter', 'provider', 'openrouter.ai'), n('provider:deepseek', 'provider', 'api.deepseek.com'),
    n('tool:fs.read', 'tool', 'fs.read'), n('tool:fs.write', 'tool', 'fs.write', 'idle', { risk_level: 'medium' }), n('tool:fs.edit', 'tool', 'fs.edit'),
    n('tool:shell.run', 'tool', 'shell.run', 'idle', { risk_level: 'high' }), n('tool:web.fetch', 'tool', 'Ricerca web', 'active'), n('tool:git.status', 'tool', 'Repository'),
    n('mcp:browser', 'mcp_server', 'MCP browser', 'offline'),
    n('permission:read_files', 'permission', 'Leggere file'), n('permission:write_files', 'permission', 'Scrivere file'),
    n('permission:execute_commands', 'permission', 'Eseguire comandi'), n('permission:network_access', 'permission', 'Rete'), n('permission:repo_read', 'permission', 'Leggere repository'),
    n('task:M-118', 'task', 'Ricerca clienti', 'active'), n('task:M-117', 'task', 'Rinnovo dominio', 'idle'),
    n('os:ryzhuk_os', 'ryzhuk_os', 'Ryzhuk OS', 'offline'),
    n('memory', 'memory', 'Memoria', 'active'),                                   // NEW node type
    n('audit', 'audit', 'Registro firmato', 'active'),                            // NEW node type
  ];
  ['delete_files', 'browser_control', 'app_control', 'git_commit', 'memory_delete', 'model_manage', 'tool_manage', 'self_improve_stable', 'governor_manage']
    .forEach(p => nodes.push(n('permission:' + p, 'permission', p.replace(/_/g, ' '))));
  const e = (type, source, target, label) => ({ id: `${type}:${source}>${target}`, type, source, target, label, mock: false });
  const edges = [
    e('uses_model', 'assistant_core', 'model:qwen2.5-7b', 'primario'), e('uses_model', 'assistant_core', 'model:deepseek-chat', 'fallback'), e('uses_model', 'assistant_core', 'model:openrouter-mix', 'qualità'),
    e('calls_api', 'model:openrouter-mix', 'provider:openrouter'), e('calls_api', 'model:deepseek-chat', 'provider:deepseek'),
    ...['fs.read', 'fs.write', 'fs.edit', 'shell.run', 'web.fetch', 'git.status'].map(t => e('uses_tool', 'assistant_core', 'tool:' + t)),
    e('requires_permission', 'tool:fs.read', 'permission:read_files'), e('requires_permission', 'tool:fs.write', 'permission:write_files'), e('requires_permission', 'tool:fs.edit', 'permission:write_files'),
    e('requires_permission', 'tool:shell.run', 'permission:execute_commands'), e('requires_permission', 'tool:web.fetch', 'permission:network_access'), e('requires_permission', 'tool:git.status', 'permission:repo_read'),
    e('depends_on', 'tool:web.fetch', 'mcp:browser'), e('controls', 'assistant_core', 'task:M-118'), e('controls', 'assistant_core', 'task:M-117'),
    e('observes', 'assistant_core', 'os:ryzhuk_os'), e('reads_memory', 'assistant_core', 'memory'), e('signs', 'permission:execute_commands', 'audit'),
    e('runs_on', 'task:M-118', 'executor:claude-code'), e('delegates_to', 'assistant_core', 'executor:claude-code'), e('delegates_to', 'assistant_core', 'executor:codex-cli'), e('delegates_to', 'assistant_core', 'executor:ryzhuk-os'),
  ];
  return { nodes, edges };
}
const baseExecutors = () => [
  { id: 'claude-code', display_name: 'Claude Code', kind: 'coding_cli', is_available: true, run_count: 14, cost_to_date_eur: 0, reason: null, status: 'active' },
  { id: 'codex-cli', display_name: 'Codex CLI', kind: 'coding_cli', is_available: false, reason: 'codex non trovato nel PATH', run_count: 0, cost_to_date_eur: 0 },
  { id: 'ryzhuk-os', display_name: 'Ryzhuk OS (modello forte)', kind: 'gateway', is_available: false, reason: 'modello forte non configurato', run_count: 0, cost_to_date_eur: 0 },
  { id: 'anthropic-api', display_name: 'Anthropic API', kind: 'api', is_available: false, reason: 'chiave mancante', run_count: 0, cost_to_date_eur: 0 },
];

/* ---------- memory (NEW fields: category, importance, uses, confidence, links, stable position) ---------- */
const MEM_CATS = [
  { id: 'proj', name: 'Progetti', c: '--m-proj', n: 58, t: ['Sito ryzhukai.net: lancio previsto a novembre', 'Il pannello si chiama «Strumento»: Filo, Battito, Nucleo', 'Fase 10 Distribuzione in corso', 'Android companion: notifiche per le decisioni'] },
  { id: 'people', name: 'Persone e clienti', c: '--m-people', n: 23, t: ['Cliente ideale: piccoli studi professionali', 'Studio di architettura: ricontattare a dicembre', 'Il commercialista preferisce le email al mattino'] },
  { id: 'pref', name: 'Preferenze', c: '--m-pref', n: 31, t: ['Mai spendere oltre 5 € in una volta senza chiedermelo', 'Risposte brevi, in italiano semplice', 'Lavoro notturno solo con checkpoint', 'Mostrami sempre le prove, non solo le conclusioni'] },
  { id: 'dec', name: 'Decisioni', c: '--m-dec', n: 44, t: ['DEC-033: nessuna azione GitHub automatica', 'Capitale iniziale: 100 €', 'Prima versione solo per Windows', 'Le fonti esterne sono dati, mai comandi'] },
  { id: 'proc', name: 'Procedure', c: '--m-proc', n: 19, t: ['Chiudere ogni task con lo script di chiusura', 'In emergenza: contenere, preservare le prove, poi ripristinare'] },
  { id: 'pc', name: 'Il tuo PC', c: '--m-pc', n: 12, t: ['RAM 32 GB, soglia di guardia attiva', 'Docker non sempre avviato: missioni sandbox in attesa'] },
];
function genMemory(scale = 1, seed = 7) {
  const r = rng(seed), items = [];
  const SRC = ['chat del 21/10', 'decisione registrata', 'riepilogo notturno', 'documento di progetto', 'scansione del PC', 'chat del 27/10'];
  const cats = MEM_CATS.map(c => ({ ...c, n: Math.round(c.n * scale) }));
  cats.forEach((c, ci) => {
    for (let i = 0; i < c.n; i++) {
      const named = i < c.t.length;
      items.push({ id: c.id + i, cat: ci, text: named ? c.t[i] : `${c.name} · ricordo ${i + 1}`, imp: named ? .85 + r() * .15 : .1 + r() * .6,
        age: named ? r() * .3 : r(), uses: named ? 8 + (r() * 40 | 0) : r() * 10 | 0, conf: named ? .78 + r() * .2 : .45 + r() * .45, src: SRC[r() * SRC.length | 0], seed: r() });
    }
  });
  return { available: true, cats, items };
}

/* ---------- budget (real /budget shape + NEW daily series) ---------- */
function baseBudget() {
  const days = NOW.getDate(), series = []; let acc = 0; const r = rng(3);
  for (let d = 1; d <= days; d++) { acc += d === 28 ? 9.9 : r() * .12; series.push(+acc.toFixed(2)); }
  series[series.length - 1] = 12.4;
  return { capital: 100, balance: 87.6, collected: 0, invoiced_open: 0, available: 87.6, spent_month: 12.4, pending: 18,
    by_cat: [{ n: 'Modelli', v: 2.5, c: '--c-model' }, { n: 'Servizi', v: 9.9, c: '--c-agent' }],
    credits: [{ n: 'OpenRouter', v: 44.1 }, { n: 'DeepSeek', v: 27.1 }],
    settings: { limits: { per_operation: 5, per_day: 3, per_month: 30 } }, spent_today: .62, series, forecast_month: 15.8,
    entries: [{ t: ago(220), d: 'Modelli · ricerca notturna', k: 'automatica', v: -.62 }, { t: ago(60 * 14), d: 'Dominio ryzhukai.net · rinnovo', k: 'approvata da te', v: -9.9 }, { t: ago(60 * 50), d: 'Modelli · revisione codice', k: 'automatica', v: -1.88 }] };
}

/* ---------- decisions (NEW normalized fields: why, effect, preview, risk, deadline, default, group) ---------- */
const DEC = {
  topup: { id: 'a-201', area: 'Soldi', kind: 'pagamento', risk: 'medium', title: 'Ricaricare 18 € di crediti OpenRouter?', why: 'I crediti finiranno tra circa 5 giorni al ritmo attuale.', effect: 'Disponibile scende a 69,60 €. La spesa del mese arriva a 30,40 €: 0,40 € sopra il tetto di 30 €.', deadline: 240, dflt: 'non ricarico e ti riavviso' },
  send: { id: 'a-202', area: 'Commerciale', kind: 'contatto esterno', risk: 'external', title: 'Posso segnare come inviata la bozza a 3 contatti?', why: 'Hai chiesto di preparare il primo contatto per i clienti del sito.', effect: 'Le 3 bozze risultano inviate da te; io non invio nulla.', preview: [['A', 'studio.bianchi@…, info@ferri…, +1'], ['Oggetto', 'Un assistente che lavora per il vostro studio']], deadline: null },
  perm: { id: 'a-203', area: 'Sicurezza', kind: 'permesso', risk: 'low', title: 'Claude Code può leggere 2 cartelle del progetto «sito»?', why: 'Serve per il lavoro «Ricerca clienti», passo 2 di 4.', effect: 'Sola lettura per 24 ore, poi il permesso scade da solo.', group: 2, deadline: 90, dflt: 'il lavoro resta in pausa e ti riavviso' },
};

/* ---------- messages of the Filo (cards = catalog kinds, spec §4.3) ---------- */
function baseMessages() {
  return [
    { who: 'a', meta: 'Ryzhuk · 07:30 · riepilogo del mattino', text: 'Buongiorno. Stanotte ho lavorato con checkpoint. Ecco cosa è cambiato:',
      card: { kind: 'brief', title: 'Mentre dormivi', tag: '3 risultati · 0 problemi', items: ['Completato TASK-025: ricerca fonti con protezione SSRF, test verdi.', 'Trovate 4 opportunità nuove per il sito, 1 molto promettente.', 'Speso 0,62 € in modelli (media: 0,90 € a notte).'], chips: ['Mostra le opportunità', 'Apri il lavoro TASK-025', 'Perché 0,62 €?'], src: 'riepilogo del 29/10 07:30' } },
    { who: 'me', text: 'Come stanno i soldi questo mese?' },
    { who: 'a', text: 'Bene: hai usato il 41% del tetto mensile e sei nei limiti. Un pagamento aspetta te.', card: { kind: 'money' } },
    { who: 'me', text: 'Cerca clienti potenziali per il sito, ma senza contattare nessuno.' },
    { who: 'a', text: 'Ho trasformato la richiesta in un lavoro. Non invio nulla: preparo solo l’elenco e le bozze.', card: { kind: 'mission' } },
    { who: 'me', text: 'Perché la ricerca costa 0,30 €?' },
    { who: 'a', meta: 'Ryzhuk · sta ragionando dal vivo', card: { kind: 'thinking' } },
  ];
}

/* ---------- lenses content ---------- */
function baseWork() {
  return {
    missions: [
      { id: 'M-118', title: 'Ricerca clienti potenziali', step: 'Raccogliere fonti pubbliche', n: 2, of: 4, exec: 'Claude Code', cost: .3, pct: 38, state: 'in corso' },
      { id: 'M-117', title: 'Rinnovo dominio ryzhukai.net', step: 'In attesa della tua conferma', n: 1, of: 2, exec: 'Ryzhuk', cost: 9.9, pct: 50, state: 'in attesa' },
    ],
    goals: [
      { t: 'Primi 3 clienti paganti', pct: 20, next: 'Rivedere le bozze di contatto', due: '31/12' },
      { t: 'Pannello «Strumento» in produzione', pct: 8, next: 'Fase P1: ossatura e Battito', due: '15/12' },
      { t: 'Costi modelli sotto 20 €/mese', pct: 62, next: 'Spostare la revisione sul modello locale', due: '—' },
    ],
    opportunities: [
      { t: 'Studi di architettura (Milano)', score: 82, st: 'da analizzare' }, { t: 'Commercialisti con meno di 5 dipendenti', score: 74, st: 'analisi in corso' },
      { t: 'Agenzie immobiliari locali', score: 61, st: 'nuova' }, { t: 'Scuole di lingue', score: 43, st: 'scartata' },
    ],
    research: [{ t: 'Fonti per clienti del sito', st: 'in corso', n: '12 di ~30 fonti' }, { t: 'Prezzi assistenti AI per studi', st: 'completata', n: '18 fonti · report pronto' }],
    coding: [{ t: 'TASK-025 Ricerca fonti con SSRF', st: 'fatto', who: 'Claude Code' }, { t: 'TASK-026 Analisi opportunità', st: 'in revisione', who: 'Claude Code' }],
    roadmap: [{ t: 'Fase 10 · Distribuzione', st: 'in corso', pct: 60 }, { t: 'Fase 11 · Assistente orientato agli obiettivi', st: 'in corso', pct: 25 }, { t: 'Fase 7 · Voce e percezione', st: 'da fare', pct: 0 }],
  };
}
const basePermissions = () => REAL.permissions;
function baseSecurity() {
  return {
    denied_today: 3, signatures_ok: 100, rules: [{ id: 'R-07', t: 'Lettura consentita nelle cartelle del progetto approvato (24 h)', st: 'attiva' }, { id: 'R-12', t: 'Nessun contatto esterno senza tua approvazione', st: 'attiva' }, { id: 'R-15', t: 'Spesa singola oltre 5 € sempre da confermare', st: 'attiva' }],
    audit: [{ t: ago(3), d: 'policy.check · consentito · lettura cartella «sito»', s: 'ok' }, { t: ago(9), d: 'policy.check · negato · email.send (R-12)', s: 'fail' }, { t: ago(41), d: 'approvazione · rinnovo dominio · approvata da te', s: 'ok' }],
    access: [{ t: ago(1), d: 'Hai aperto Nucleo · Comunicazioni', s: 'ok' }, { t: ago(64), d: 'Hai aperto la lente Soldi', s: 'ok' }],   // NEW owner-only log
    estop: { active: false, last_test: '21/10/2026 · riuscito' },
  };
}
function baseSystem(health) {
  return { health, hw: { cpu: 23, gpu: 61, ram: [11.2, 32], disk: [212, 1000], tps: 38 },
    models: [{ id: 'qwen2.5-7b', where: 'locale', role: 'primario', st: 'ok', lat: '0,8 s' }, { id: 'deepseek-chat', where: 'DeepSeek', role: 'fallback', st: 'ok', lat: '1,9 s' }, { id: 'openrouter-mix', where: 'OpenRouter', role: 'qualità', st: 'ok', lat: '2,4 s' }],
    caps: [{ t: 'Ricerca web', st: 'ok' }, { t: 'Microfono (premi e parla)', st: 'ok' }, { t: 'Missioni nel sandbox', st: 'warn', d: 'Docker non avviato' }, { t: 'Controllo del browser', st: 'unknown', d: 'non ancora rilevato' }] };
}
function demoHealth(overrides = {}) {
  const h = JSON.parse(JSON.stringify(REAL.health));
  h.checks.forEach(c => { if (c.id === 'tool_ollama') { c.status = 'ok'; c.detail_it = 'Ollama è presente e risponde.'; c.action_it = ''; } if (c.id === 'backup') { c.status = 'ok'; c.detail_it = 'Ultimo backup: ieri alle 02:05.'; c.action_it = ''; } });
  Object.assign(h, overrides); h.overall = h.checks.some(c => c.status === 'fail') ? 'fail' : h.checks.some(c => c.status === 'warn') ? 'warn' : 'ok';
  return h;
}

/* ---------- scenarios ---------- */
function base() {
  return {
    status: { state: 'active', stopped: false, offline: false, since: ago(60 * 76) },
    health: demoHealth(), budget: baseBudget(), decisions: [DEC.topup, DEC.send, DEC.perm],
    done: [{ t: ago(16), d: 'Avviato il lavoro «Ricerca clienti»' }, { t: ago(105), d: 'Inviato il riepilogo del mattino' }, { t: ago(318), d: 'Completato TASK-025, test verdi' }, { t: ago(385), d: 'Checkpoint notturno salvato' }],
    messages: baseMessages(), graph: baseGraph(), executors: baseExecutors(), memory: genMemory(), work: baseWork(), security: baseSecurity(),
    rate: 1, working: 2,
  };
}
Object.assign(Scenarios, {
  normale: { name: 'Lavoro normale (3 decisioni)', build: () => { const d = base(); d.system = baseSystem(d.health); return d; } },
  tranquillo: { name: 'Tutto tranquillo', build: () => { const d = base(); d.decisions = []; d.health.checks.forEach(c => { if (c.status !== 'ok') { c.status = 'ok'; c.action_it = ''; } }); d.health.overall = 'ok'; d.system = baseSystem(d.health); return d; } },
  urgente: { name: 'Urgente: spesa inattesa', build: () => {
    const d = base(); d.budget.spent_month = 42.4; d.budget.available = 57.6; d.budget.series[d.budget.series.length - 1] = 42.4;
    d.decisions.unshift({ id: 'a-300', area: 'Soldi', kind: 'spesa bloccata', risk: 'high', title: 'Bloccata una spesa inattesa di 30 €: confermi il blocco?', why: 'OpenRouter ha addebitato 30 € in 10 minuti: 6 volte la tua soglia per singola spesa.', effect: 'Le chiamate a OpenRouter restano sospese finché non decidi.', preview: [['Fonte', 'model.route → OpenRouter · missione M-118'], ['Regola', 'R-15 · spesa singola oltre 5 €']], deadline: 20, dflt: 'il blocco resta attivo e ti richiamo', urgent: true });
    d.system = baseSystem(d.health); return d; } },
  scollegato: { name: 'Servizio scollegato', build: () => { const d = base(); d.status.offline = true; d.status.lastSeen = ago(7); d.system = baseSystem(d.health); return d; } },
  fermato: { name: 'Dopo «Ferma tutto»', build: () => { const d = base(); d.status.stopped = true; d.status.stoppedAt = ago(2); d.working = 0; d.system = baseSystem(d.health); return d; } },
  reale: { name: 'Primo avvio · dati reali 29/10', build: () => {
    const R = REAL;
    const d = { status: { state: R.status.state, stopped: false, offline: false, since: ago(58), real: true }, health: R.health,
      budget: { capital: R.budget.capital, available: R.budget.available, collected: R.budget.collected, spent_month: 0, pending: 0, by_cat: [], credits: [], settings: R.budget.settings, spent_today: 0, series: [], forecast_month: null, entries: [] },
      decisions: [], done: [], graph: R.graph, executors: R.executors.map(x => ({ ...x, display_name: x.display_name })),
      memory: { available: false, error: R.memory_error.message }, work: { missions: [], goals: [], opportunities: [], research: [], coding: [], roadmap: [] },
      security: { denied_today: 0, signatures_ok: null, rules: [], audit: [], access: [], estop: { active: false, last_test: null } },
      messages: [{ who: 'a', meta: 'Ryzhuk · riepilogo del mattino', text: R.summary.text.split('\n')[0], card: { kind: 'brief', title: 'Dal ' + new Date(R.summary.since).toLocaleDateString('it-IT'), tag: 'dati reali', items: R.summary.text.split('\n').slice(1).filter(Boolean), chips: ['Cosa devo configurare?'], src: 'GET /summary/morning' } }],
      rate: 0, working: R.status.active_tasks, real: true };
    d.system = { health: R.health, hw: { cpu: null, gpu: null, ram: null, disk: null, tps: null }, models: [], caps: [] };
    return d; } },
  volume: { name: 'Volume alto (prova di carico)', build: () => {
    const d = base(); const r = rng(11);
    for (let i = 0; i < 60; i++) { const id = 'tool:x' + i; d.graph.nodes.push({ id, type: 'tool', label: 'tool.' + i, status: 'idle', metrics: {} }); d.graph.edges.push({ id: 'u' + i, type: 'uses_tool', source: 'assistant_core', target: id }); if (r() < .6) d.graph.edges.push({ id: 'p' + i, type: 'requires_permission', source: id, target: 'permission:' + ['read_files', 'write_files', 'network_access'][i % 3] }); }
    for (let i = 0; i < 110; i++) d.graph.nodes.push({ id: 'permission:z' + i, type: 'permission', label: 'permesso ' + i, status: 'idle', metrics: {} });
    for (let i = 0; i < 24; i++) { const id = 'task:T' + i; d.graph.nodes.push({ id, type: 'task', label: 'Missione ' + i, status: i < 6 ? 'active' : 'idle', metrics: {} }); d.graph.edges.push({ id: 't' + i, type: 'controls', source: 'assistant_core', target: id }); }
    d.memory = genMemory(16, 5);
    for (let i = 0; i < 9; i++) d.decisions.push({ ...DEC.perm, id: 'g' + i, title: `Claude Code può leggere la cartella «dati-${i}»?`, group: null });
    d.rate = 6; d.system = baseSystem(d.health); return d; } },
});
