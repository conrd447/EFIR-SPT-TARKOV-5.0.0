'use strict';
// Live UI only. Native state is the sole source of progress and rewards.
const $=id=>document.getElementById(id);
const esc=s=>String(s).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
const tabs=['Tasks','Contacts','Archive','Log'];
const types=['All tasks','Main tasks','Side tasks'];
let maps=['All locations','Ground Zero','Multiple locations','Any location',
 ...new Set(cards.flatMap(c=>c.places).filter(m=>m!=='Ground Zero'))];
let rows=[],tab=0,type=0,place=0,selected='',command='',busy=false,connected=false,lastNotice='';
const messages=[];
let issuer='',status='',pendingSelection='';
let order=[],waitingUntil=0;
const ordered=()=>filtered().sort((a,b)=>Number(!!ready(b))-Number(!!ready(a)));
function nextOffer(list,id){
 for(const key of order){
  const next=list.find(r=>r.card.id===key&&r.canAccept&&key!==id);
  if(next)return next;
 }
 const pos=list.findIndex(r=>r.card.id===id)+1;
 return list.slice(pos).concat(list.slice(0,pos)).find(r=>r.canAccept);
}
function picker(key,label,values,current){
 return '<select aria-label="'+label+'" id="'+key+'"><option value="">'+label+'</option>'+
 values.map(s=>'<option'+(s===current?' selected':'')+'>'+esc(s)+'</option>').join('')+'</select>';
}
document.addEventListener('change',e=>{
 if(e.target.id==='issuer')issuer=e.target.value;
 else if(e.target.id==='status')status=e.target.value;
 else return;
 order=[];pendingSelection='';
 $('list').scrollTop=$('detail').scrollTop=0;render();
});
const now=()=>new Date().toLocaleTimeString('en-GB',{hour:'2-digit',minute:'2-digit'});
const tick=()=>document.querySelector('time').textContent=now();
tick();setInterval(tick,10000);
$('reset').textContent='Back to Tasks';
$('notice').textContent='Reading journal…';
function button(key,value,label,cls='',disabled=false){
 return '<button data-'+key+'="'+esc(value)+'" class="'+cls+'"'+(disabled?' disabled':'')+'>'+label+'</button>';
}
const mapOpen=m=>m<4||rows.some(r=>r.places.includes(maps[m]));
function filtered(t=type,m=place){
 return rows.filter(r=>r.archived===(tab===2)&&(!issuer||r.sender===issuer)&&(!status||r.status===status)&&(!t||(t===1)===r.card.story)&&
  (!m||m===2&&r.card.places.length>1||m===3&&!r.card.places.length||
   m!==2&&m!==3&&mapOpen(m)&&(r.places.includes(maps[m])||!r.card.places.length)));
}
function filters(key,values,index){
 return values.map((name,i)=>button(key,i,esc(name)+'<span>'+filtered(key==='type'?i:type,key==='place'?i:place).length+'</span>',
   index===i?'on':'',key==='place'&&!mapOpen(i))).join('');
}
const category=c=>c.story?'Main task':'Side task';
const locationName=c=>c.places.length>1?maps[2]:c.places[0]||maps[3];
const icon=c=>'<svg><use href="#'+esc(c.icon)+'"/></svg>';
const action=(key,label,primary=false,disabled=false)=>button('act',key,label,'action'+(primary?' primary':''),disabled);
const contactList=()=>[...new Set(rows.flatMap(r=>r.card.story?r.nativeStatus===4?r.card.people.map(p=>p.name):[]:r.sender==='Radio channel'?[]:[r.sender]))].sort();
const progressLabel=r=>!window.efirPreview&&[2,3,4].includes(r.nativeStatus)?meter(r.percent||0):'';
const ready=r=>!window.efirPreview&&!r.archived&&r.goals?.some(g=>g.canGive&&!g.complete);
function contact(name){
 const tasks=rows.filter(r=>r.sender===name&&!r.archived);
 const card=tasks[0]?.card||rows.find(r=>r.sender===name)?.card;
 const count=tasks.filter(ready).length;
 return button('contact',name,(card?portrait(card,name):'')+'<span>'+esc(name)+
  '<small>'+tasks.length+' tasks</small></span>'+(count?'<em class="available">✓ Hand over · '+count+'</em>':''),'card',!tasks.length);
}
function render(){
 $('tabs').innerHTML=tabs.map((name,i)=>button('tab',i,name,tab===i?'on':'')).join('');
 if(!window.efirPreview){
  const sections={main:'Story',side:'Side quests',daily:'Daily & weekly',notes:'Notes',items:'Quest items',all:'Journal'};
  $('tabs').insertAdjacentHTML('beforeend',Object.entries(sections).map(([id,name])=>button('journal',id,name)).join(''));
 }
 const source=rows.filter(r=>r.archived===(tab===2));
 const senders=[...new Set(source.map(r=>r.sender))].sort();
 const statuses=[...new Set(source.map(r=>r.status))].sort();
 if(!senders.includes(issuer))issuer='';
 if(!statuses.includes(status))status='';
 $('filters').innerHTML=filters('type',types,type)+
 (tab%2?'':picker('issuer','All contacts',senders,issuer)+picker('status','All statuses',statuses,status))+'<div class="row">Locations</div>'+filters('place',maps,place);
 if(tab===1||tab===3){
  $('list').innerHTML='<h2>'+tabs[tab]+'</h2><p>Local radio network<br>Tasks · 01</p>';
  const items=tab===1?contactList():messages;
  $('detail').innerHTML='<h1>'+tabs[tab]+'</h1>'+(items.length?items.map(tab===1?contact:s=>'<div class="entry">'+esc(s)+'</div>').join(''):'<p>No entries yet.</p>')+action('back','Back to tasks');
  return;
 }
 const list=ordered();
 const row=list.find(r=>r.card.id===selected)||list.find(ready)||list.find(r=>r.canAccept)||list.find(r=>r.nativeStatus===2)||list[0];
 selected=row?.card.id||'';
 $('list').innerHTML='<h2>'+tabs[tab]+' ('+list.length+')</h2>'+list.map(r=>button('card',r.card.id,
  portrait(r.card,r.sender)+'<span>'+esc(r.card.title)+(ready(r)?'<strong class="available">✓ Hand over</strong>':'')+'<small>'+category(r.card)+' · '+esc(locationName(r.card))+(r.sender!=='Radio channel'?' · '+esc(r.sender):'')+'</small></span><em class="'+
  (r.canAccept?'':r.nativeStatus>=2&&r.nativeStatus<=4?'good':'locked')+'">'+esc(r.status)+progressLabel(r)+'</em>','card'+(ready(r)?' ready':'')+(r===row?' on':''))).join('');
 if(!row){$('detail').innerHTML='<h2>No matching tasks</h2>'+action('back','Show all tasks');return}
 const c=row.card;
 const placeName=row.places.includes(maps[place])?maps[place]:row.places[0]||maps[3];
 const eligible=list.filter(r=>r.canAccept&&!r.card.singleOnly);
 const single=window.efirPreview?'':row.canAccept?action('accept','Accept',true,busy):row.canFinish?action('finish','Claim rewards',true,busy):
   row.nativeStatus===2&&nextOffer(list,selected)?action('next','Next',true,busy):
   action('blocked',row.nativeStatus===2?'In progress':row.archived?row.status:row.reason||row.status,false,true);
 $('detail').innerHTML='<div class="row">'+portrait(c,row.sender)+'<div><h1>'+esc(c.title)+'</h1><small>'+category(c)+'　 /　'+
 esc(row.sender)+'</small>'+(ready(row)?'<strong class="available">✓ Hand over</strong>':'')+'</div><em>'+esc(row.status)+progressLabel(row)+'</em></div>'+
 '<div class="banner"><svg viewBox="0 0 800 150"><use href="#city"/></svg><b>'+esc(placeName==='Ground Zero'?'01　/　GROUND ZERO':placeName.toUpperCase())+'</b></div>'+
 (c.brief?'<p>'+briefText(c.brief)+'</p>':'')+'<h3>'+esc(row.places.join('　·　')||maps[3])+'</h3>'+
 (row.reason?'<p class="muted">'+esc(row.reason)+'</p>':'')+'<h3>Objectives</h3>'+
 (window.efirPreview?c.goals.map(g=>({text:g.text,complete:false,target:g.value,count:0})):row.goals).map(g=>'<div class="goal'+(g.canGive?' ready':'')+'"><b>'+(g.complete?'☑':'☐')+'</b><span>'+esc(g.text)+'</span><progress max="'+g.target+'" value="'+g.count+'"></progress>'+g.count+'/'+g.target+(g.canGive?action('give:'+g.id,'Hand over',true,busy):'')+'</div>').join('')+
 '<h3>Rewards</h3><div class="rewards">'+c.rewards.map(r=>'<div class="reward">'+esc(r)+'</div>').join('')+'</div>'+
 '<div class="actions">'+(window.efirPreview?action('back','Clear filters'):tab===2?action('back','Back to tasks')+action('blocked',row.status,false,true):action('all','Accept available ('+eligible.length+')',false,busy||!eligible.length)+single)+'</div>';
}
let nativeBridge=false;
function flush(){
 if(!nativeBridge||!command)return;
 try{window.vuplex.postMessage('EFIR:'+command);command=''}
 catch{nativeBridge=false}
}
const controls=new Map();
window.efirControl=value=>{
 if(nativeBridge){window.vuplex.postMessage('EFIR:'+value);return}
 controls.set(value.split(':')[0],value);
};
function connect(){
 window.vuplex.addEventListener('message',e=>{
  if(e.data==='EFIR:connected'){nativeBridge=true;flush();for(const value of controls.values())window.efirControl(value);controls.clear();return}
  if(typeof e.data==='string'&&e.data.startsWith('EFIR:mode:')){
   window.efirModeResult(JSON.parse(e.data.slice(10)));return;
  }
  if(typeof e.data==='string'&&e.data.startsWith('EFIR:{'))window.efirTick(JSON.parse(e.data.slice(5)));
 });
 const acknowledge=()=>window.vuplex.postMessage('EFIR:ready');
 if(window.efirDisplay&&document.readyState==='loading')document.addEventListener('DOMContentLoaded',acknowledge,{once:true});
 else acknowledge();
}
document.addEventListener('click',e=>{
 const b=e.target.closest('button');
 if(!b||b.disabled)return;
 const d=b.dataset;
 if(b.closest('#screen-fx'))return;
 if(!Object.keys(d).length&&b.id!=='reset')return;
 if(['tab','card','place','type','contact'].some(k=>k in d)||d.act==='back'){order=[];pendingSelection=''}
 if(b.closest('#modes'))return;
 if(d.act==='next'&&!busy){
  selected=nextOffer(ordered(),selected)?.card.id||selected;order=[];pendingSelection="";
  $('detail').scrollTop=0;render();
  $('list').querySelector('.card.on')?.scrollIntoView({block:'nearest'});return;
 }
 if(window.efirPreview&&b.id==='reset'){tab=type=place=0;issuer=status=selected='';render();return}
 if(d.journal){if(!command)command='journal:'+d.journal;flush();return}
 if(b.id==='reset'){if(!command)command='close';flush();return}
 if('tab' in d){tab=+d.tab;type=place=0;issuer=status=''}
 if('type' in d){if(tab%2)tab=0;type=+d.type}
 if('place' in d){if(tab%2)tab=0;place=+d.place}
 if('contact' in d){
  tab=type=place=0;issuer=d.contact;selected=status='';
 }
 if('contact' in d||'tab' in d||'type' in d||'place' in d||d.act==='back')$('list').scrollTop=0;
 if('card' in d)selected=d.card;
 if(!d.act||d.act==='back')$('detail').scrollTop=0;
 if(d.act==='back'){tab=type=place=0;issuer=status=''}
 if(d.act?.startsWith('give:')&&!busy&&!command){
  command='give:'+selected+':'+d.act.slice(5);
  busy=true;flush();
 }
 if(['accept','all','finish'].includes(d.act)&&!busy&&!command){
  const ids=d.act==='all'?filtered().filter(r=>r.canAccept&&!r.card.singleOnly).map(r=>r.card.id):[selected];
  if(ids.length){
   if(ids.includes(selected)||d.act==='all'){
    pendingSelection=selected;waitingUntil=performance.now()+8000;
    const visible=ordered(),i=visible.findIndex(r=>r.card.id===selected)+1;
    order=visible.slice(i).concat(visible.slice(0,i)).filter(r=>r.canAccept&&r.card.id!==selected).map(r=>r.card.id);
   }
   command=(d.act==='finish'?'finish:':d.act==='all'?'bulk:':'accept:')+ids.join(',');busy=true;
   if(d.act==='all'){
    $('detail').querySelectorAll('[data-act]').forEach(button=>button.disabled=true);
    flush();return;
   }
   $('notice').textContent='Sending request…';flush()
  }
 }
 render();
});
window.efirTick=state=>{
 if(state){
  // A quest can temporarily disappear while EFT replaces its offer with the active record.
  const prior=rows.find(r=>r.card.id===pendingSelection);
  rows=state.rows;
  if(prior&&selected===pendingSelection&&!rows.some(r=>r.card.id===selected)&&performance.now()<waitingUntil){
   rows=[...rows,{...prior,canAccept:false,canFinish:false,reason:'Waiting for the journal…'}];
  }
  const previous=maps[place];
  maps=[...maps.slice(0,4),...new Set(rows.flatMap(r=>r.places).filter(m=>m!=='Ground Zero').sort())];
  place=Math.max(0,maps.indexOf(previous));
  busy=state.busy||!!command; connected=true;
  if(pendingSelection){
   const accepted=rows.find(r=>r.card.id===pendingSelection);
   if(selected===pendingSelection&&[2,3,4].includes(accepted?.nativeStatus)){
    if(status&&status!==accepted.status)status='';
    if(accepted.archived)tab=2;
    if(issuer&&accepted.sender!==issuer)issuer='';
    pendingSelection='';
   }else if(!busy&&/SPT journal|not recorded|Request denied|unavailable/.test(state.notice)){pendingSelection='';order=[]}
  }
  if(state.notice!==lastNotice||!busy&&$('notice').textContent!==state.notice){
   lastNotice=state.notice;
   messages.unshift(now()+'　'+lastNotice);
   $('notice').textContent=lastNotice;
  }
  if(!mapOpen(place))place=0;
  render();
 }
 const result=command;command='';
 return result||'ready';
};
window.efirPoll=state=>{
 let result=window.efirTick(state);
 if(result==='ready'&&controls.size){
  const [key,value]=controls.entries().next().value;
  controls.delete(key);result=value;
 }
 return 'EFIR:'+result+':END';
};
if(window.vuplex)connect();else window.addEventListener('vuplexready',connect,{once:true});
