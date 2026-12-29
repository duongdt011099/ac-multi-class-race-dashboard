// Page translations, separate from the dashboard app's own localization.
// English is the source text and lives in index.html; every other language is docs/i18n/<code>.js,
// which sets window.ERD_I18N[code] to a flat map of the keys used in the page's attributes:
//   data-i18n="key"          text content
//   data-i18n-html="key"     inner HTML (for headings with a highlighted <span class="hl">)
//   data-i18n-alt="key"      image alt text
//   data-i18n-aria="key"     aria-label
//   data-i18n-content="key"  meta content
// A key missing from a language falls back to English. The language comes from ?lang=, then the
// visitor's last choice, then the browser languages, then English.
(function(){
  const LANGS=[
    ['en','English'],['es','Español'],['fr','Français'],['de','Deutsch'],['pt-BR','Português (Brasil)'],
    ['zh-Hans','简体中文'],['ja','日本語'],['ko','한국어'],['vi','Tiếng Việt'],['ar','العربية']];
  const RTL=new Set(['ar']);
  const KEY='erd-docs-lang';
  const root=document.documentElement;

  function match(code){
    if(!code)return null;
    const c=code.toLowerCase();
    const exact=LANGS.find(([k])=>k.toLowerCase()===c);
    if(exact)return exact[0];
    const base=c.split('-')[0];
    if(base==='zh')return 'zh-Hans';
    const b=LANGS.find(([k])=>k.split('-')[0].toLowerCase()===base);
    return b?b[0]:null;
  }
  function detect(){
    const q=new URLSearchParams(location.search).get('lang');
    let saved=null;try{saved=localStorage.getItem(KEY)}catch(e){}
    return match(q)||match(saved)||(navigator.languages||[navigator.language]).map(match).find(Boolean)||'en';
  }
  function setRoot(code){root.lang=code;root.dir=RTL.has(code)?'rtl':'ltr'}

  const cache={};
  let current='en',dict={},source=null;
  const ATTRS=[['i18n','text'],['i18nHtml','html'],['i18nAlt','alt'],['i18nAria','aria-label'],['i18nContent','content']];

  // remember the English text of every tagged element, so switching back needs no file
  function captureSource(){
    source=new Map();
    document.querySelectorAll('[data-i18n],[data-i18n-html],[data-i18n-alt],[data-i18n-aria],[data-i18n-content]').forEach(el=>{
      const s={};
      for(const [ds,kind] of ATTRS){
        const key=el.dataset[ds];if(!key)continue;
        s[key]=kind==='text'?el.textContent:kind==='html'?el.innerHTML:el.getAttribute(kind);
      }
      source.set(el,s);
    });
  }
  function t(key,vars){
    let s=dict[key];
    if(s==null){for(const m of source?.values()||[])if(key in m){s=m[key];break}}
    if(s==null)s=EN_EXTRA[key]??key;
    if(vars)s=s.replace(/\{(\w+)\}/g,(_,k)=>vars[k]??'');
    return s;
  }
  // strings the page builds in script rather than in markup
  const EN_EXTRA={'hero.pill':'Latest release','hero.isOut':'{v} is out','gal.enlarge':'Enlarge'};

  function apply(){
    if(!source)captureSource();
    source.forEach((orig,el)=>{
      for(const [ds,kind] of ATTRS){
        const key=el.dataset[ds];if(!key)continue;
        const val=dict[key]??orig[key];
        if(kind==='text'||kind==='html')el.classList.toggle('untranslated',!(key in dict));
        if(kind==='text')el.textContent=val;
        else if(kind==='html')el.innerHTML=val;
        else el.setAttribute(kind,val);
      }
    });
    const btn=document.querySelector('#lang .lang-code');if(btn)btn.textContent=current.split('-')[0].toUpperCase();
    document.querySelectorAll('#lang [role=option]').forEach(o=>o.setAttribute('aria-selected',o.dataset.code===current));
    document.dispatchEvent(new CustomEvent('i18n:change',{detail:{lang:current}}));
  }

  // a <script> tag rather than fetch(), because fetch() is blocked when the page is opened from file://
  function load(code){
    if(code==='en')return Promise.resolve({});
    const store=window.ERD_I18N||(window.ERD_I18N={});
    if(store[code])return Promise.resolve(store[code]);
    return cache[code]||(cache[code]=new Promise((ok,fail)=>{
      const s=document.createElement('script');
      s.src='i18n/'+code+'.js';
      s.onload=()=>store[code]?ok(store[code]):fail(new Error('empty '+code));
      s.onerror=()=>{delete cache[code];fail(new Error('missing '+code))};
      document.head.appendChild(s);
    }));
  }

  async function set(code,save){
    code=match(code)||'en';
    try{dict=await load(code)}catch(e){code='en';dict={}}
    current=code;setRoot(code);
    if(save){try{localStorage.setItem(KEY,code)}catch(e){}}
    apply();
    root.classList.remove('i18n-wait');
  }

  function buildMenu(){
    const box=document.getElementById('lang');if(!box)return;
    const btn=box.querySelector('.lang-btn'),menu=box.querySelector('.lang-menu');
    LANGS.forEach(([code,name])=>{
      const li=document.createElement('li');
      li.setAttribute('role','option');li.dataset.code=code;li.tabIndex=-1;li.lang=code;
      li.innerHTML='<span></span><small></small>';
      li.firstChild.textContent=name;li.lastChild.textContent=code.split('-')[0].toUpperCase();
      li.onclick=()=>{close();set(code,true)};
      li.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();li.click()}};
      menu.appendChild(li);
    });
    const items=()=>[...menu.children];
    function open(){menu.hidden=false;btn.setAttribute('aria-expanded','true');(items().find(i=>i.dataset.code===current)||items()[0]).focus()}
    function close(){menu.hidden=true;btn.setAttribute('aria-expanded','false')}
    btn.onclick=()=>menu.hidden?open():close();
    menu.addEventListener('keydown',e=>{
      const l=items(),i=l.indexOf(document.activeElement);
      if(e.key==='ArrowDown'){e.preventDefault();l[(i+1)%l.length].focus()}
      else if(e.key==='ArrowUp'){e.preventDefault();l[(i-1+l.length)%l.length].focus()}
      else if(e.key==='Escape'){close();btn.focus()}
    });
    document.addEventListener('click',e=>{if(!box.contains(e.target))close()});
  }

  const start=detect();
  setRoot(start);
  if(start!=='en'){
    // hide the page briefly so English does not flash before the translation lands
    root.classList.add('i18n-wait');
    setTimeout(()=>root.classList.remove('i18n-wait'),1500);
  }
  window.I18N={get lang(){return current},t,set:c=>set(c,true),langs:LANGS};
  document.addEventListener('DOMContentLoaded',()=>{buildMenu();captureSource();set(start,false)});
})();
