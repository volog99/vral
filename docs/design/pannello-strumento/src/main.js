/* =====================================================================
   BOOT — scenario from ?s=, view from #hash (#nucleo/com, #soldi, …).
   ===================================================================== */
(() => {
  const qs = new URLSearchParams(location.search), key = Scenarios[qs.get('s')] ? qs.get('s') : 'normale';
  setScenario(key);
  const [v, m] = location.hash.slice(1).split('/');
  if (v === 'nucleo') openView('nucleo', { mode: m || 'rete' });
  else if (LENS_DEF[v]) openView(v, v === 'memoria' ? { list: true } : m ? { tab: m } : {});
  addEventListener('resize', () => { syncNav(); });
})();
