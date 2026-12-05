// nav: solid background after scrolling, highlight the section in view
const nav=document.getElementById('nav');
const onScroll=()=>nav.classList.toggle('solid',scrollY>20);
addEventListener('scroll',onScroll,{passive:true});onScroll();
const links=[...nav.querySelectorAll('.wrap>ul a')];
const spy=new IntersectionObserver(es=>es.forEach(e=>{
  if(e.isIntersecting)links.forEach(a=>a.classList.toggle('on',a.getAttribute('href')==='#'+e.target.id));
}),{rootMargin:'-45% 0px -50% 0px'});
links.forEach(a=>{const s=document.querySelector(a.getAttribute('href'));if(s)spy.observe(s)});

// hero window settles flat once the page has loaded
addEventListener('load',()=>setTimeout(()=>document.querySelector('.hero .window')?.classList.add('in'),300));
