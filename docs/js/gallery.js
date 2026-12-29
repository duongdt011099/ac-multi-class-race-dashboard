// lightbox: click any screenshot to see it full size
(function(){
  const box=document.getElementById('lightbox'),img=box.querySelector('img'),cap=box.querySelector('.lb-cap');
  const figs=[...document.querySelectorAll('.zoomable')];
  const label=()=>figs.forEach(f=>f.setAttribute('aria-label',I18N.t('gal.enlarge')+': '+f.querySelector('img').alt));
  figs.forEach(f=>{
    const inner=f.querySelector('img');
    f.tabIndex=0;f.setAttribute('role','button');
    const open=()=>{img.src=f.dataset.full||inner.src;img.alt=inner.alt;cap.textContent=inner.alt;box.showModal()};
    f.addEventListener('click',open);
    f.addEventListener('keydown',e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();open()}});
  });
  label();
  document.addEventListener('i18n:change',label);
  box.querySelector('.lb-close').onclick=()=>box.close();
  box.addEventListener('click',e=>{if(e.target===box)box.close()});
})();
