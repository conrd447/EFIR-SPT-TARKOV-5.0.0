try{
 let passed=0;
 const check=(ok,name)=>{if(!ok)throw Error(name);passed++};
 check(chooser.open&&mode===null,'first choice');
 const medical=cards[3],g=medical.goals[1];
 check(active.has(medical)&&count(g)===1,'existing medicine');
 const archived=[...done].map(c=>c.id).join();
 for(const i of [1,2,0,2,1,0,1]){
  if(!chooser.open)settings.click();
  chooser.querySelector('[data-mode="'+i+'"]').click();
  document.querySelector('[data-card="3"]').click();
  check(mode===i&&JSON.parse(localStorage.getItem(modeKey)).mode===i,'persist '+i);
  check($('detail').textContent.includes(i===2?'1/1':'1/3')&&progress.get(g.id)===1,'counter '+i);
  check(archived===[...done].map(c=>c.id).join()&&active.has(medical),'archive '+i);
 }
 check(Object.keys(localStorage).filter(k=>k.startsWith(modeKey+'.backup.')).length===7,'backup before each switch');
 document.body.dataset.test='PASS '+passed;
}catch(e){document.body.dataset.test='FAIL '+e.message}