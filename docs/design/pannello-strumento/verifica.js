// Checks the design prototype (not product code). Run after build.py:
//   node docs/design/pannello-strumento/verifica.js <cartella-output> [filtro]
// Prints page errors, rule violations, keyboard/palette/motion checks and canvas frame rates;
// writes one screenshot per scenario × view × width into the output folder (keep it outside the repo).
const { chromium } = require('playwright');
const path = require('path'); const fs = require('fs');
const HTML = path.join(__dirname, 'anteprima.html'), FILE = 'file://' + HTML;
const OUT = process.argv[2]; if (!OUT) { console.error('usage: node verifica.js <output-dir> [filter]'); process.exit(2); }
fs.mkdirSync(OUT, { recursive: true }); const only = process.argv[3] || '';
const CASES = [];
for (const v of ['', '#nucleo/rete', '#nucleo/com', '#nucleo/mem', '#adesso', '#lavori', '#soldi', '#sicurezza', '#sistema', '#fiducia', '#fiducia/regole', '#fiducia/ripristino', '#sistema/pagella', '#sistema/sensi']) CASES.push(['normale', v, 1440]);
for (const v of ['#fiducia', '#fiducia/regole', '#sistema/sensi']) CASES.push(['reale', v, 1440]);
CASES.push(['normale', '#fiducia', 390]);
for (const s of ['tranquillo', 'urgente', 'scollegato', 'fermato']) CASES.push([s, '', 1440]);
for (const v of ['', '#nucleo/rete', '#nucleo/mem', '#sistema', '#soldi']) CASES.push(['reale', v, 1440]);
for (const v of ['', '#nucleo/rete', '#nucleo/mem']) CASES.push(['volume', v, 1440], ['normale', v, 1280]);
for (const v of ['', '#nucleo/rete', '#nucleo/com', '#nucleo/mem', '#soldi']) CASES.push(['normale', v, 390]);
let fail = 0; const bad = m => { fail++; console.log('FAIL ' + m); };
(async () => {
  const banned = (fs.readFileSync(HTML, 'utf8').match(/box-shadow|blur\(|shadowBlur|createRadialGradient|radial-gradient/g) || []);
  if (banned.length) bad('banned visual effects (spec §7): ' + [...new Set(banned)].join(', '));
  const b = await chromium.launch();
  for (const [s, hash, w] of CASES) {
    const name = `${s}${hash.replace(/[#/]/g, '_') || '_filo'}_${w}`; if (only && !name.includes(only)) continue;
    const p = await b.newPage({ viewport: { width: w, height: w === 390 ? 844 : w === 1280 ? 800 : 900 }, deviceScaleFactor: w === 390 ? 2 : 1 });
    p.on('pageerror', e => bad(name + ': ' + e.message));
    await p.goto(FILE + '?s=' + s + hash); await p.waitForTimeout(hash.includes('nucleo') ? 2200 : 1300);
    const overflow = await p.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1); if (overflow) bad(name + ': horizontal scroll');
    await p.screenshot({ path: path.join(OUT, name + '.png') }); await p.close();
  }
  const p = await b.newPage({ viewport: { width: 1440, height: 900 } }); p.on('pageerror', e => bad('checks: ' + e.message));
  const fps = () => p.evaluate(() => new Promise(r => { let n = 0; const t0 = performance.now(); const f = () => { n++; performance.now() - t0 < 2000 ? requestAnimationFrame(f) : r(Math.round(n / 2)); }; requestAnimationFrame(f); }));
  for (const h of ['#nucleo/rete', '#nucleo/mem']) { await p.goto(FILE + '?s=volume' + h); await p.waitForTimeout(1000); const f = await fps(); console.log(`fps volume ${h}: ${f}`); if (f < 30) bad('fps below 30 on ' + h); }
  await p.goto(FILE + '?s=normale'); await p.waitForTimeout(600);
  await p.keyboard.press('Control+k'); await p.keyboard.type('soldi'); const n = await p.$$eval('#palList [role=option]', x => x.length);
  if (n < 1 || n > 6) bad('palette filter returned ' + n + ' options for "soldi"');
  await p.keyboard.press('Enter'); await p.waitForTimeout(300); if (!(await p.$eval('#sheet', x => x.classList.contains('open')))) bad('palette Enter did not open the lens');
  await p.keyboard.press('Control+k'); await p.keyboard.press('Escape'); if (!(await p.$eval('#sheet', x => x.classList.contains('open')))) bad('Esc closed more than the top layer');
  await p.keyboard.press('Escape'); if (!(await p.$eval('#sheet', x => x.inert))) bad('closed sheet is not inert');
  if (await p.evaluate(() => document.activeElement === document.body)) bad('focus lost after closing the lens');
  const q = await b.newPage({ viewport: { width: 1440, height: 900 }, reducedMotion: 'reduce' }); await q.goto(FILE + '?s=normale#nucleo/rete'); await q.waitForTimeout(600);
  if ((await q.$eval('#nLiveT', x => x.textContent)) !== 'animazione ferma') bad('reduced motion not honoured');
  await b.close();
  console.log(fail ? `${fail} problem(s)` : 'VERIFICA OK'); process.exit(fail ? 1 : 0);
})();
