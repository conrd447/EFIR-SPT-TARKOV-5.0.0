try{
 let passed=0;
 function check(ok,label){if(!ok)throw Error(label);passed++}
 const send=()=>window.efirPoll(null);
 window.efirModeResult({ok:true,mode:-1});
 check($('modes').open&&$('modes').querySelectorAll('[data-mode]').length===3,'initial prompt');
 $('modes').querySelector('summary').click();
 check($('modes').querySelectorAll('tbody tr').length===8,'comparison');
 for(const n of [1,2,0]){
  if(!$('modes').open)$('settings').click();
  $('modes').querySelector('[data-mode="'+n+'"]').click();
  check(send()==='EFIR:mode:'+n+':END'&&$('modes').open,'wait for mode');
  window.efirModeResult({ok:true,mode:n});
  check(send()==='EFIR:journal-visible:END','painted journal');
  check(!$('modes').open&&$('settings').textContent.includes(['Original','Story','Speedrun'][n]),'show mode');
 }
 check(document.querySelector('.anonymous')?.alt==='Unknown Contact','anon');
 check($('issuer').textContent.includes('Unknown Contact'),'unknown in filters');
 check($('volume').value==='28','volume');
 check($('screen-strength').value==='48'&&getComputedStyle(document.body,'::after').opacity==='0.48','screen 48');
 check(getComputedStyle(document.querySelector('.anonymous')).filter==='none','unaltered anonymous contact');
 check(getComputedStyle(document.querySelector('.portrait:not(.anonymous)')).filter.includes('cold-shadows'),'known portrait filter');
 $('sound-on').click();check(send()==='EFIR:volume:-28:END','mute');
 $('sound-on').click();check(send()==='EFIR:volume:28:END','unmute');
 for(const n of [0,48,100,48]){
  $('screen-strength').value=n;$('screen-strength').dispatchEvent(new Event('input'));
  check(!!$('tracking-layer')===(n>0),'effect switch');
 }
 const pick=rows.find(r=>r.canAccept&&!r.card.singleOnly);
 const sample=structuredClone(pick);
 const third=structuredClone(pick);
 sample.card.id='next';third.card.id='third';
 const tick=rows=>window.efirTick({rows,busy:false,notice:'Journal connected'});
 tick([third,pick,sample]);document.querySelector('[data-card="'+pick.card.id+'"]').click();
 document.querySelector('[data-act=accept]').click();
 check(send()==='EFIR:accept:'+pick.card.id+':END','exact id');
 tick([third,sample]);check(selected===pick.card.id,'retain disappearing row');
 Object.assign(pick,{canAccept:false,status:'In progress',nativeStatus:2});
 tick([third,sample,pick]);check(selected===pick.card.id,'retain reordered row');
 document.querySelector('[data-act=next]').click();check(selected==='next'&&send()==='EFIR:ready:END','next after reorder');
 document.body.dataset.test='PASS '+passed;
}catch(e){document.body.dataset.test='FAIL '+e.message}
