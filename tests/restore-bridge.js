// Simulate Vuplex's push channel without supporting ExecuteJavaScript return values.
window.efirDisplay={strength:48,enabled:true,volume:28};
let receive,started=false;
window.vuplex={
 addEventListener(name,fn){if(name==='message')receive=fn},
 postMessage(data){
  if(data!=='EFIR:ready')return;
  try{
   if(document.readyState==='loading'||!document.querySelector('.card'))throw Error('journal not ready');
   const deliver=data=>receive({data:'EFIR:'+data});
   deliver('connected');
   deliver('mode:{"ok":true,"mode":-1}');
   if(!document.getElementById('modes')?.open)throw Error('missing mode window');
   deliver('mode:{"ok":true,"mode":1}');
   const cards=[...document.querySelectorAll('.card')];
   cards.find(b=>b.textContent.includes('Dressed to Kill')).click();
   started=true;
   setTimeout(()=>{
    const list=document.getElementById('list');
    const ok=started&&list.scrollHeight>list.clientHeight&&
     document.querySelectorAll('main > *').length===3&&
     document.querySelector('time')?.textContent&&document.querySelector('.signal')&&
     document.getElementById('tracking-layer')&&document.querySelector('.portrait.anonymous')&&
     document.querySelector('#detail .portrait:not(.anonymous)')&&
     document.querySelector('#detail .banner svg')&&document.querySelector('#detail progress')&&
     document.querySelector('#settings').textContent.includes('Story')&&
     document.querySelectorAll('#tabs button').length===10&&
     document.getElementById('issuer')&&document.getElementById('status');
    document.body.dataset.test=ok?'PASS full radio after 25s':'FAIL layout';
   },25000);
  }catch(e){document.body.dataset.test='FAIL '+e.message}
 }
};
