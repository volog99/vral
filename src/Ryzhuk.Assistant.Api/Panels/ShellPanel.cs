namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANEL-P1 (Strumento shell). <see cref="Css"/> holds the design tokens (spec §7.1), the legacy aliases the section CSS still uses, the page base (background grid, font, mono,
/// focus, reduced motion) and the shell layout; <see cref="RailHtml"/> is the rail of lenses. No shadow, blur or glow anywhere (spec §7). Placed after
/// <see cref="PanelFonts.FontFaceCss"/> and before the page base block, so the later page rules only add layout.
/// </summary>
internal static class ShellPanel
{
    public const string Css = """
:root{color-scheme:dark;--bg:#08090b;--s1:#0e1013;--s2:#14171c;--s3:#1c2027;--line:#1f232a;--line2:#2c313a;--ctl:#575d68;--text:#ededef;--muted:#a3a8b3;--dim:#7b818d;--faint:#5f6570;--accent:#4f8cff;--calm:#2fd08a;--warn:#f5a524;--danger:#ff4d5e;--panel:var(--s1);--ok:var(--calm);--bad:var(--danger);--sans:"Inter","Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;--mono:"JetBrains Mono","Cascadia Mono",Consolas,ui-monospace,monospace}
body{background-color:var(--bg);background-image:linear-gradient(rgba(255,255,255,.026) 1px,transparent 1px),linear-gradient(90deg,rgba(255,255,255,.026) 1px,transparent 1px);background-size:32px 32px;color:var(--text);font:14px/1.5 var(--sans)}
code,kbd,pre,.mono{font-family:var(--mono);font-variant-ligatures:none}
:focus-visible{outline:1px solid var(--accent);outline-offset:2px}
html{height:100%}
body{display:grid;grid-template-rows:64px auto minmax(0,1fr);height:100dvh;overflow:hidden}
.battito{display:flex;align-items:center;gap:14px;min-width:0;padding:0 18px;border-bottom:1px solid var(--line);background:var(--s1)}
.battito h1{font-size:15px;font-weight:600;margin:0;white-space:nowrap}
.conn{display:flex;flex-wrap:wrap;align-items:center;gap:8px 12px;padding:8px 18px;border-bottom:1px solid var(--line);background:var(--s1)}
.conn label{display:flex;flex-wrap:wrap;align-items:center;gap:8px}
.conn .help{margin:0}
.cols{display:grid;grid-template-columns:76px minmax(0,1fr);min-height:0}
.rail{display:flex;flex-direction:column;gap:2px;padding:10px 6px;border-right:1px solid var(--line);background:var(--s1);overflow-y:auto}
.rail-filo{display:none}
.rail-sp{flex:1}
.lens,.rail-filo{display:flex;flex-direction:column;align-items:center;justify-content:center;gap:4px;min-height:44px;padding:8px 2px;border:1px solid transparent;border-radius:4px;color:var(--muted);font-size:11px;text-decoration:none}
.lens:hover,.rail-filo:hover{color:var(--text);border-color:var(--line2)}
.lens[aria-current="true"]{color:var(--accent);border-color:var(--line2);background:var(--s2)}
.lens svg{fill:none;stroke:currentColor;stroke-width:1.6;stroke-linecap:round;stroke-linejoin:round}
.main{position:relative;min-width:0;min-height:0;overflow:hidden}
.filo{height:100%;overflow:auto;padding:18px;display:flex;flex-direction:column;gap:10px}
.filo>footer{flex:none;margin:0}
.sheet{position:absolute;inset:0;display:flex;flex-direction:column;background:var(--bg);opacity:0;pointer-events:none;transition:opacity .12s}
.sheet.open{opacity:1;pointer-events:auto}
.sh-head{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:10px 18px;border-bottom:1px solid var(--line);background:var(--s1)}
.sh-head h2{margin:0}
.sh-body{flex:1;min-height:0;overflow:auto;padding:18px}
.btn{color:var(--text);text-decoration:none;border:1px solid var(--line2);border-radius:4px;background:var(--s2);padding:6px 10px;font-size:13px}
.btn:hover{border-color:var(--accent)}
.btn kbd{font-size:11px;color:var(--dim)}
@media (max-width:820px){.cols{grid-template-columns:minmax(0,1fr);grid-template-rows:minmax(0,1fr) 60px}.rail{grid-row:2;flex-direction:row;align-items:stretch;gap:4px;padding:0 6px;border-right:0;border-top:1px solid var(--line);overflow-x:auto;overflow-y:hidden}.main{grid-row:1}.rail-filo{display:flex}.lens,.rail-filo{flex:0 0 auto;min-width:64px;min-height:44px}.rail-sp{display:none}.conn,.sh-body,.filo{padding:12px}}
.conn.is-connected{padding:4px 18px}
.conn.is-connected label{display:none}
.conn.is-connected button{padding:4px 10px}
@media (prefers-reduced-motion:reduce){*,*::before,*::after{animation:none!important;transition:none!important}}
""";

    /// <summary>The rail of lenses: «Filo» first (shown only on narrow screens, not a lens), the seven lenses in order, Memoria last after a spacer.</summary>
    public const string RailHtml = """
<nav class="rail" id="rail" aria-label="Lenti">
<a class="rail-filo" href="#filo">Filo</a>
<a class="lens" href="#nucleo" data-lens="nucleo" aria-current="false"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24"><circle cx="12" cy="12" r="3"/><circle cx="12" cy="12" r="9"/></svg>Nucleo</a>
<a class="lens" href="#adesso" data-lens="adesso" aria-current="false"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24"><circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/></svg>Adesso</a>
<a class="lens" href="#lavori" data-lens="lavori" aria-current="false"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24"><path d="M4 7h16M4 12h16M4 17h10"/></svg>Lavori</a>
<a class="lens" href="#soldi" data-lens="soldi" aria-current="false"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24"><circle cx="12" cy="12" r="9"/><path d="M12 7v10M9.5 9.5h4a1.5 1.5 0 0 1 0 3h-3a1.5 1.5 0 0 0 0 3h4"/></svg>Soldi</a>
<a class="lens" href="#sicurezza" data-lens="sicurezza" aria-current="false"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24"><path d="M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z"/></svg>Sicurezza</a>
<a class="lens" href="#sistema" data-lens="sistema" aria-current="false"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24"><rect x="4" y="5" width="16" height="11" rx="1"/><path d="M9 20h6M12 16v4"/></svg>Sistema</a>
<span class="rail-sp"></span>
<a class="lens" href="#memoria" data-lens="memoria" aria-current="false"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24"><ellipse cx="12" cy="6" rx="7" ry="3"/><path d="M5 6v12c0 1.7 3.1 3 7 3s7-1.3 7-3V6"/></svg>Memoria</a>
</nav>
""";

    /// <summary>
    /// The layer manager (inert, focus, Esc), the lens sheets, hash routing and the connection row. Appended at the very end of the page script
    /// (after the last legacy listener): it uses <c>$</c>, declared by the legacy core. No markup sinks: it only toggles classes, attributes and
    /// focus, and sets scroll positions from bounding rects (never <c>scrollIntoView</c>, which would scroll <c>#main</c> too).
    /// </summary>
    public const string Script = """
const Layers=(()=>{
  const stack=[];
  const has=id=>stack.some(l=>l.id===id);
  const heading=el=>el.querySelector('h2[tabindex="-1"]');
  const covered=u=>stack.some(l=>l.under.includes(u));
  function open(id,el,opts){
    const o=opts||{};
    if(has(id))close(id,true);
    const layer={id,el,under:o.under||[],invoker:o.invoker||null,afterClose:o.afterClose||null,dismiss:o.dismiss||null};
    stack.push(layer);
    el.inert=false;
    for(const u of layer.under)u.inert=true;
    const h=heading(el);
    if(h)h.focus({preventScroll:true});
  }
  function close(id,keepFocus){
    const i=stack.findIndex(l=>l.id===id);
    if(i<0)return;
    const layer=stack.splice(i,1)[0];
    layer.el.inert=true;
    for(const u of layer.under)if(!covered(u))u.inert=false;
    if(layer.afterClose)layer.afterClose();
    if(keepFocus)return;
    const usable=n=>!!n&&n.isConnected&&!n.closest('[inert]');
    const top=stack[stack.length-1];
    const target=[layer.invoker,top?heading(top.el):null,$('chInput')].find(usable);
    if(target)target.focus({preventScroll:true});
  }
  function closeTop(){
    const t=stack[stack.length-1];
    if(!t)return false;
    if(t.dismiss)t.dismiss();else close(t.id);
    return true;
  }
  document.addEventListener('keydown',e=>{if(e.key==='Escape'&&closeTop())e.preventDefault();});
  return {open,close,closeTop,has};
})();
const Lenses=(()=>{
  let current=null;
  const railItem=id=>document.querySelector('#rail .lens[data-lens="'+id+'"]');
  function of(sectionId){const el=$(sectionId);const s=el?el.closest('.sheet'):null;return s?s.dataset.lens:null;}
  function show(sheet,sectionId){
    const body=sheet.querySelector('.sh-body');
    const t=sectionId?$(sectionId):null;
    body.scrollTop=t&&body.contains(t)?body.scrollTop+t.getBoundingClientRect().top-body.getBoundingClientRect().top:0;
  }
  function close(){if(Layers.has('lens'))Layers.close('lens');}
  function open(lensId,sectionId){
    const sheet=$('lens-'+lensId);
    if(!sheet||!sheet.classList.contains('sheet'))return;
    if(current&&current.id===lensId){show(sheet,sectionId);$('main').scrollTop=0;return;}
    let invoker=null;
    if(current){invoker=current.invoker;Layers.close('lens',true);}
    else{const a=document.activeElement;invoker=a&&a!==document.body&&!a.closest('.sheet')?a:null;}
    const item=railItem(lensId);
    sheet.classList.add('open');
    if(item)item.setAttribute('aria-current','true');
    current={id:lensId,invoker};
    Layers.open('lens',sheet,{
      under:[$('filo')],
      invoker,
      afterClose:()=>{sheet.classList.remove('open');if(item)item.setAttribute('aria-current','false');current=null;},
      dismiss:()=>{if(location.hash==='#filo')close();else location.hash='#filo';}
    });
    show(sheet,sectionId);
    $('main').scrollTop=0;
  }
  return {open,close,of};
})();
let shellRouted=false;
function route(){
  const key=location.hash.slice(1).split(/[\/?]/)[0];
  if(!key){if(shellRouted)Lenses.close();shellRouted=true;return;}
  shellRouted=true;
  const sheet=$('lens-'+key);
  if(sheet&&sheet.classList.contains('sheet')){Lenses.open(key);return;}
  const lens=Lenses.of(key);
  if(lens)Lenses.open(lens,key);else Lenses.close();
}
window.addEventListener('hashchange',route);
document.addEventListener('panel:connected',()=>{$('conn').classList.add('is-connected');});
route();
""";
}
