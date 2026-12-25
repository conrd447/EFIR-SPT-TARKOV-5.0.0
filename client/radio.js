'use strict';
const $=id=>document.getElementById(id);
const esc=value=>String(value).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
const icon=c=>'<svg aria-hidden="true"><use href="#'+esc(c.icon)+'"/></svg>';
const tabs=['Tasks','Contacts','Archive','Log'];
const types=['All tasks','Main tasks','Side tasks'];
const maps=['All locations','Ground Zero','Multiple locations','Any location',
 ...new Set(cards.flatMap(c=>c.places).filter(m=>m!=='Ground Zero'))];
let tab=0,type=0,place=0,selected=cards[0],preview=false;
function newSession(){
 return {active:new Set(),done:new Set(),progress:new Map(),people:new Map(),events:[]};
}
let normal=newSession(),sandbox=newSession();
let {active,done,progress,people,events}=normal;
function switchSession(test){
 preview=test;
 ({active,done,progress,people,events}=preview?sandbox:normal);
 back();selected=cards[0];
}
const now=()=>new Date().toLocaleTimeString('en-GB',{hour:'2-digit',minute:'2-digit'});
function tick(){document.querySelector('time').textContent=now()}
tick();setInterval(tick,10000);
function log(message){
 events.unshift(now()+'　'+message);
 $('notice').textContent=message;
}
const mapOpen=name=>preview||name==='Ground Zero'||[...done].some(c=>c.unlocks.includes(name));
const availablePlaces=c=>c.places.filter(mapOpen);
const storyAllows=c=>preview||c.after.every(id=>[...done].some(q=>q.id===id));
const accessible=c=>storyAllows(c)&&(!c.places.length||availablePlaces(c).length>0);
const unlocked=c=>accessible(c)&&(preview||!c.gated);
const canAccept=c=>unlocked(c)&&!active.has(c)&&!done.has(c);
const count=g=>Math.min(g.value,progress.get(g.id)||0);
const ready=c=>c.goals.every(g=>count(g)===g.value);
const visible=g=>g.requires.every(id=>selected.goals.some(p=>p.id===id&&count(p)===p.value));
const fits=(c,t,m)=>accessible(c)&&(!t||(t===1)===c.story)&&(!m||m===2&&c.places.length>1||m===3&&!c.places.length||
 (m!==2&&m!==3&&mapOpen(maps[m])&&(!c.places.length||c.places.includes(maps[m]))));
const filtered=(t=type,m=place)=>cards.filter(c=>done.has(c)===(tab===2)&&fits(c,t,m));
const category=c=>c.story?'Main task':'Side task';
const locationName=c=>c.places.length>1?maps[2]:c.places[0]||maps[3];
const status=c=>done.has(c)?'Completed':active.has(c)?ready(c)?'Ready to turn in':'In progress':unlocked(c)?'New':'Locked';
const button=(key,i,label,on=false,cls='',disabled=false)=>'<button data-'+key+'="'+i+'" class="'+cls+(on?' on':'')+'"'+(disabled?' disabled':'')+'>'+label+'</button>';
const action=(key,label,primary=false,disabled=false)=>button('act',key,label,false,'action'+(primary?' primary':''),disabled);
function filters(key,labels,index){
 return labels.map((name,i)=>button(key,i,esc(name)+'<span>'+filtered(key==='type'?i:type,key==='place'?i:place).length+'</span>',index===i,'',key==='place'&&i>=4&&!mapOpen(name))).join('');
}
function routeControls(g,index,running){
 const completed=count(g)===g.value;
 const buttons=g.outcomes.map((outcome,i)=>{
   const n=progress.get(g.id+':'+i)||0;
   const label=i===0?'Extract':'Killed or missing';
   const html='<b>'+(n===outcome.limit?'☑':'☐')+'</b><span>'+label+
     '<br><small>'+esc(outcome.statuses.join(' · '))+'</small></span>'+
     '<progress max="'+outcome.limit+'" value="'+n+'"></progress>'+n+'/'+outcome.limit;
   return button('result',index+'-'+i,html,false,'goal',!running||completed);
 });
 return '<div class="entry">'+esc(g.text)+'</div>'+buttons.join('');
}
function recordOutcome(c,key){
 if(!active.has(c)||!unlocked(c))return;
 const [index,choice]=key.split('-').map(Number);
 const g=c.goals[index],option=g?.outcomes?.[choice];
 if(!option||!visible(g)||count(g)===g.value)return;
 const counter=g.id+':'+choice;
 const n=(progress.get(counter)||0)+1;
 progress.set(counter,n);
 if(n===option.limit)advance(g);
 log(c.title+' · '+(choice===0?'Extract':'Killed or missing')+' · '+n+'/'+option.limit);
}
function banner(c){
 const location=availablePlaces(c).includes(maps[place])?maps[place]:availablePlaces(c)[0];
 return location==='Ground Zero'?'01　/　GROUND ZERO':location==='Interchange'?'02　/　INTERCHANGE':(location||maps[3]).toUpperCase();
}
function render(){
 persist();
 $('tabs').innerHTML=tabs.map((name,i)=>button('tab',i,name,tab===i)).join('');
 $('filters').innerHTML=filters('type',types,type)+'<div class="row">Locations</div>'+filters('place',maps,place)+
 '<label class="row"><input type="checkbox" id="preview" '+(preview?'checked':'')+'>Preview all tasks</label>'+
 '<label>Demo · No profile connected</label>';
 if(tab===1||tab===3){
   $('list').innerHTML='<h2>'+tabs[tab]+'</h2><p>Local radio network<br>Tasks · 01</p>';
   const lines=tab===1?[...people.values()]:events;
   $('detail').innerHTML='<h1>'+tabs[tab]+'</h1>'+lines.map(s=>'<div class="entry">'+esc(s)+'</div>').join('')+
    (!lines.length?'<p>Contacts appear as you progress through the story.</p>':'')+action('back','Back to tasks');
   return;
 }
 const list=filtered();
 if(!list.includes(selected))selected=list[0];
 $('list').innerHTML='<h2>'+tabs[tab]+' ('+list.length+')</h2>'+list.map(c=>
  button('card',cards.indexOf(c),portrait(c,people.get(c.trader))+'<span>'+esc(c.title)+'<small>'+category(c)+' · '+esc(locationName(c))+'</small></span><em class="'+
  (active.has(c)||done.has(c)?'good':unlocked(c)?'':'locked')+'">'+status(c)+demoMeter(c)+'</em>',selected===c,'card')).join('');
 const c=selected;
 if(!c){$('detail').innerHTML='<h2>No matching tasks</h2>'+action('back','Show all tasks');return}
 const eligible=list.filter(canAccept);
 const sender=people.get(c.trader)||'Radio channel';
 const gated=!unlocked(c);
 const running=active.has(c)&&unlocked(c);
 $('detail').innerHTML='<div class="row">'+portrait(c,people.get(c.trader))+'<div><h1>'+esc(c.title)+'</h1><small>'+category(c)+'　 /　'+
 esc(sender)+'</small></div><em>'+status(c)+demoMeter(c)+'</em></div>'+
 '<div class="banner"><svg viewBox="0 0 800 150"><use href="#city"/></svg><b>'+esc(banner(c))+'</b></div>'+
 '<p>'+briefText(c.brief)+'</p><h3>'+esc(availablePlaces(c).join('　·　')||maps[3])+'</h3>'+
 (gated?'<p class="muted">Requires further progress. Enable “Preview all tasks” to simulate access.</p>':'')+
 '<h3>Objectives　<small>'+(running?'Click an objective to simulate progress':'')+'</small></h3>'+
 c.goals.map((g,i)=>visible(g)?g.outcomes?routeControls(g,i,running):button('goal',i,'<b>'+(count(g)===g.value?'☑':'☐')+'</b><span>'+esc(g.text)+
 (g.old!==g.value?' <small>('+g.old+' → '+g.value+')</small>':'')+'</span><progress max="'+g.value+'" value="'+count(g)+'"></progress>'+
 count(g)+'/'+g.value,false,'goal',!running||count(g)===g.value):'<div class="entry muted">Complete the previous step to reveal this objective</div>').join('')+
 (running&&c.goals.some(g=>g.common)?action('scav','Scav killed · Ground Zero',false,!sharedGoals().length):'')+
 '<h3>Rewards</h3><div class="rewards">'+c.rewards.map(r=>'<div class="reward">'+esc(r)+'</div>').join('')+'</div>'+
 '<div class="actions">'+(tab===2?action('back','Back to tasks'):
 action('all','Accept available ('+eligible.length+')',false,!eligible.length)+
 (running?ready(c)?action('finish','Claim rewards',true):eligible.length?action('next','Next',true):
 action('blocked','In progress',false,true):action('accept','Accept',true,gated)))+'</div>';
}
function sharedGoals(){return [...active].filter(c=>unlocked(c)&&fits(c,0,1)).flatMap(c=>c.goals.filter(g=>g.common&&count(g)<g.value&&!g.requires.length))}
function accept(c){if(canAccept(c)){active.add(c);log('Accepted · '+c.title)}}
function advance(g){if(count(g)<g.value)progress.set(g.id,count(g)+1)}
function back(){tab=type=place=0}
$('reset').onclick=()=>{normal=newSession();sandbox=newSession();switchSession(false);

 try{localStorage.removeItem(modeKey)}catch{}
 startDemo();log('Demo reset');render()};
document.addEventListener('change',e=>{
 if(e.target.id!=='preview')return;
 switchSession(e.target.checked);
 log(preview?'Preview enabled':'Normal progress restored');
 render();
});
document.addEventListener('click',e=>{
 const b=e.target.closest('button');
 if(!b||b.disabled)return;
 const d=b.dataset,c=selected;
 if('tab' in d){back();tab=+d.tab}
 if('type' in d){if(tab%2)back();type=+d.type}
 if('place' in d){if(+d.place>=4&&!mapOpen(maps[+d.place]))return;if(tab%2)back();place=+d.place}
 if('card' in d)selected=cards[+d.card];
 if('result' in d)recordOutcome(c,d.result);
 if('goal' in d&&active.has(c)&&unlocked(c)){
   const g=c.goals[+d.goal];
   if(!g.outcomes&&visible(g)){advance(g);log(g.text+' · '+count(g)+'/'+g.value)}
 }
 switch(d.act){
  case 'next':{
   const list=filtered(),pos=list.indexOf(c)+1;
   selected=list.slice(pos).concat(list.slice(0,pos)).find(canAccept)||c;break;
  }
  case 'back':back();break;
  case 'accept':accept(c);break;
  case 'all':{
    const batch=filtered().filter(canAccept);batch.forEach(accept);log('Tasks accepted · '+batch.length);break;
  }
  case 'scav':{
    const targets=sharedGoals();targets.forEach(advance);log('Scav on Ground Zero · objectives advanced: '+targets.length);break;
  }
  case 'finish':
   if(active.has(c)&&unlocked(c)&&ready(c)){
     active.delete(c);done.add(c);
     c.people.forEach(p=>people.set(p.key,p.name));
     const next=filtered().find(q=>q.story&&q.after.includes(c.id)&&canAccept(q));
     if(next)selected=next;
     log('Completed · '+c.title+(c.people.length?'　/　'+c.people.map(p=>p.name).join(', '):''));
   }break;
 }
 render();
});
startDemo();
log('Demo character · Ground Zero');
render();

function demoMeter(c){
 if(done.has(c))return meter(100);
 if(!active.has(c)||!c.goals.length)return '';
 return meter(Math.round(100*c.goals.reduce((sum,g)=>sum+Math.min(1,count(g)/g.value),0)/c.goals.length));
}
