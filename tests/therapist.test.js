try{
 let passed=0;
 const check=(ok,name)=>{if(!ok)throw Error(name);passed++};
 function choose(id,value){$(id).value=value;$(id).dispatchEvent(new Event('change',{bubbles:true}))}
 function open(title){[...document.querySelectorAll('.card')].find(b=>b.textContent.includes(title)).click()}
 check(document.querySelectorAll('.card').length===4,'live list');
 check($('filters').textContent.includes('Customs') && $('filters').textContent.includes('Woods'),'maps');
 const snapshot={rows,busy:false,notice:'Journal connected'};
 choose('issuer','Therapist');
 check(document.querySelectorAll('.card').length===2,'Therapist');
 open('Supply Plans');
 check(document.querySelector('[data-act=all]').disabled,'no bulk conflict');
 check(!document.querySelector('[data-act=accept]').disabled,'manual accept');
 document.querySelector('[data-act=accept]').click();
 check(window.efirTick(null)==='accept:596a0e1686f7741ddf17dbee','single request');
 window.efirTick(snapshot);
 choose('status','In progress');
 check(document.querySelectorAll('.card').length===1,'status');
 open('Operation Aquarius');
 check($('detail').textContent.includes('water stockpile') && $('detail').textContent.includes('0/3'),'water objectives');
 check($('detail').textContent.includes('Good afternoon')&&!document.querySelector('[data-act=accept]'),'original description and no duplicate');
 choose('status','');
 choose('issuer','');
 open('Operation Aquarius');
 document.body.dataset.test='PASS '+passed;
}catch(e){document.body.dataset.test='FAIL '+e.message}
