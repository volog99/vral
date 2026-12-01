namespace Ryzhuk.Assistant.Api;

/// <summary>
/// PANEL-P4A (command palette, spec §4.7, first slice): a modal combobox + listbox that searches the lenses and sections and offers «Chiedi all'assistente»
/// (it only fills the composer). A <c>Layers</c> layer over the shell; no action that changes anything, no network. Entries are built from the DOM at open
/// time, every text is <c>textContent</c>. Uses <c>Layers</c>, <c>$</c> and <c>route</c> from the shell, so it is spliced after the shell script.
/// </summary>
internal static class PalettePanel
{
    public const string Css = """
.pal-scrim{position:fixed;inset:0;z-index:50;display:flex;align-items:flex-start;justify-content:center;padding:12vh 12px 12px;background:rgba(8,9,11,.72)}
.pal-scrim[hidden]{display:none}
.pal{display:flex;flex-direction:column;width:100%;max-width:640px;max-height:min(70dvh,560px);min-height:0;background:var(--s1);border:1px solid var(--line2);border-radius:6px}
.pal .pal-h{position:absolute;width:1px;height:1px;margin:0;overflow:hidden;clip:rect(0 0 0 0);white-space:nowrap}
.pal .pal-in{flex:none;width:100%;box-sizing:border-box;margin:0;padding:12px 14px;border:0;border-bottom:1px solid var(--line);border-radius:6px 6px 0 0;background:var(--s1)}
.pal .pal-list{flex:1;min-height:0;overflow-y:auto;padding:4px}
.pal .pal-gh{padding:8px 10px 4px;font-family:var(--mono);font-size:11px;color:var(--dim);text-transform:uppercase}
.pal .pal-opt{padding:8px 10px;border:1px solid transparent;border-radius:4px;color:var(--muted);cursor:pointer;overflow-wrap:anywhere}
.pal .pal-opt:hover,.pal .pal-opt[aria-selected="true"]{color:var(--text);border-color:var(--line2)}
.pal .pal-opt[aria-selected="true"]{background:var(--s3)}
.pal .pal-none{padding:10px;color:var(--dim)}
.pal .pal-help{flex:none;margin:0;padding:8px 12px;border-top:1px solid var(--line);font-family:var(--mono);font-size:11px;color:var(--dim)}
""";

    public const string Html = """
<div id="pal" class="pal-scrim" hidden inert>
<div class="pal" role="dialog" aria-modal="true" aria-labelledby="palT">
<h2 id="palT" class="pal-h" tabindex="-1">Palette dei comandi</h2>
<input id="palIn" class="pal-in" role="combobox" aria-expanded="true" aria-controls="palList" aria-autocomplete="list" aria-label="Cerca, apri o chiedi" autocomplete="off" maxlength="200">
<div id="palList" class="pal-list" role="listbox" aria-label="Risultati"></div>
<p class="pal-help">↑↓ per scegliere · Invio per aprire · Esc per chiudere</p>
</div>
</div>
""";

    public const string Script = """
// Command palette (PANEL-P4A). Entries are rebuilt from the DOM at every open; every text is textContent, never markup.
const Palette=(()=>{
  const maxItems=60;
  let items=[],sel=0;
  const norm=s=>String(s).toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g,'');
  const mk=(tag,cls,text)=>{const e=document.createElement(tag);e.className=cls;e.textContent=text;return e;};
  function entries(){
    const out=[];
    for(const s of document.querySelectorAll('.sheet[data-lens]')){
      const head=s.querySelector('.sh-head h2'),lens=head?head.textContent.trim():s.dataset.lens;
      out.push({g:'Apri',t:'Lente '+lens,target:s.dataset.lens});
      for(const c of s.querySelectorAll('section.card[id]')){const h=c.querySelector('h2'),title=h?h.textContent.trim():'';if(title)out.push({g:'Apri',t:title+' · '+lens,target:c.id});}
    }
    out.push({g:'Apri',t:'Filo (chat)',target:'filo'});
    return out;
  }
  function select(i){
    const list=$('palList'),a=$('palOpt'+i);
    sel=i;
    for(const o of list.querySelectorAll('[role="option"]'))o.setAttribute('aria-selected',String(o.id==='palOpt'+i));
    $('palIn').setAttribute('aria-activedescendant',a?a.id:'');
    if(!a)return;
    const lr=list.getBoundingClientRect(),ar=a.getBoundingClientRect();
    if(i===0)list.scrollTop=0;else if(ar.top<lr.top)list.scrollTop-=lr.top-ar.top;else if(ar.bottom>lr.bottom)list.scrollTop+=ar.bottom-lr.bottom;
  }
  function render(){
    const q=$('palIn').value.trim(),words=norm(q).split(/\s+/).filter(Boolean),list=$('palList');
    items=entries().filter(e=>{const n=norm(e.t);return words.every(w=>n.includes(w));}).slice(0,q?maxItems-1:maxItems);
    list.replaceChildren();
    if(!items.length)list.append(mk('div','pal-none','Nessun risultato.'));
    if(q)items.push({g:'Chiedi',t:"Chiedi all'assistente: «"+q+"»",ask:q});
    let group=null;
    items.forEach((it,i)=>{
      if(it.g!==group){group=it.g;const gh=mk('div','pal-gh',group);gh.setAttribute('role','presentation');list.append(gh);}
      const o=mk('div','pal-opt',it.t);
      o.id='palOpt'+i;o.setAttribute('role','option');
      if(it.target)o.dataset.target=it.target;
      o.addEventListener('mousedown',e=>e.preventDefault());
      o.addEventListener('click',()=>run(it));
      list.append(o);
    });
    select(Math.min(sel,items.length-1));
  }
  function open(){
    if(Layers.has('palette'))return;
    const a=document.activeElement,pal=$('pal');
    $('palIn').value='';sel=0;pal.hidden=false;
    Layers.open('palette',pal,{under:[$('battito'),$('conn'),document.querySelector('.cols')],invoker:a&&a!==document.body?a:null,afterClose:()=>{pal.hidden=true;}});
    render();
    $('palIn').focus({preventScroll:true});
  }
  const close=()=>Layers.close('palette');
  function run(it){
    if(!it)return;
    close();
    if(it.ask!==undefined){
      if(Layers.has('lens')){location.hash='#filo';route();}
      $('chInput').value=it.ask;
      $('chInput').focus({preventScroll:true});
      return;
    }
    const h='#'+it.target;
    if(location.hash===h)route();else location.hash=h;
  }
  $('palIn').addEventListener('input',()=>{sel=0;render();});
  $('palIn').addEventListener('keydown',e=>{
    if(e.key==='ArrowDown'||e.key==='ArrowUp'){e.preventDefault();const n=items.length;if(n)select((sel+(e.key==='ArrowDown'?1:-1)+n)%n);}
    else if(e.key==='Enter'){e.preventDefault();run(items[sel]);}
    else if(e.key==='Tab')e.preventDefault();
  });
  $('pal').addEventListener('click',e=>{if(e.target===$('pal'))close();});
  document.addEventListener('keydown',e=>{
    if((e.ctrlKey||e.metaKey)&&!e.altKey&&!e.shiftKey&&String(e.key).toLowerCase()==='k'){e.preventDefault();if(Layers.has('palette'))close();else open();}
  });
  $('chInput').addEventListener('keydown',e=>{
    if(e.key==='/'&&!e.ctrlKey&&!e.metaKey&&!e.altKey&&!e.isComposing&&$('chInput').value===''){e.preventDefault();open();}
  });
})();
""";
}
