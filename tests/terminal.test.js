(()=>{
 try{
  if(chooser.open)chooser.querySelector('[data-mode="1"]').click();
  const signal=document.querySelector('.signal'),slider=$('screen-strength'),toggle=$('screen-enabled');
  const before=JSON.stringify([...document.querySelectorAll('button')].map(b=>b.getBoundingClientRect()));
  const portrait=document.querySelector('.portrait');
  const check=(ok,name)=>{if(!ok)throw Error(name)};
  signal.click();
  check($('screen-fx').matches(':popover-open'),'panel');
  for(const n of [100,0,60]){
   slider.value=n;slider.dispatchEvent(new Event('input'));
   const overlay=getComputedStyle(document.body,'::after');
   check(+overlay.opacity===n/100&&(overlay.content==='none')===(n===0),'amount '+n);
   check(portrait&&getComputedStyle(portrait).filter.includes('cold-shadows'),'independent');
   check(before===JSON.stringify([...document.querySelectorAll('button')].map(b=>b.getBoundingClientRect())),'layout');
  }
  toggle.click();check(slider.value==='0','disable');
  toggle.click();check(slider.value==='60','restore');
  $('screen-fx').hidePopover();
  document.body.dataset.test='PASS terminal';
 }catch(e){document.body.dataset.test='FAIL '+e.message}
})();