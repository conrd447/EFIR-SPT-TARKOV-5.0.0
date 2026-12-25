const modeNames=['Original','Story','Speedrun'];
const modeText=[
 'Keep the original quest requirements with the revised contract order.',
 'Keep simple tasks intact and reduce repetition in longer quests.',
 'Finish side quests faster with the lowest item and elimination counts.'
];
const imported=window.efirSnapshot;
const modeKey=window.testSlot||('efir.demo.character.v1.'+(imported?.slot||'new'));
let mode=null;
const chooser=document.createElement('dialog');
chooser.id='modes';
chooser.lang='en';
chooser.setAttribute('aria-labelledby','modeTitle');
document.body.append(chooser);
const settings=document.createElement('button');
settings.id='settings';
settings.textContent='Quest difficulty';
settings.title='Change quest difficulty (Shift+D)';
settings.setAttribute('aria-keyshortcuts','Shift+D');
document.getElementById('reset').before(settings);
function chooseMode(){
 const examples=[5,20].map(n=>balance.curve.find(row=>row[0]===n));
 chooser.innerHTML='<small>EFIR</small><h1 id="modeTitle">'+(mode===null?'Choose your quest difficulty':'Change quest difficulty')+'</h1>'+
 '<p>Only side quest requirements change. The main story, enemy difficulty and combat stay the same.</p>'+
 '<div class="choices">'+modeNames.map((name,i)=>'<button data-mode="'+i+'" class="'+(mode===i?'on':'')+'">'+
 '<small>'+(i===1?'★ Recommended':i===0?'Full requirements':'Fast progression')+'</small><h2>'+name+'</h2>'+
 '<span>'+modeText[i]+'</span><b>'+examples.map(row=>row[0]+' → '+row[i]).join('　·　')+'</b></button>').join('')+'</div>'+
 '<details><summary>More details</summary><p>Example elimination counts. Rare items and special objectives may have different limits.</p>'+
 '<table><thead><tr>'+modeNames.map(n=>'<th>'+n+'</th>').join('')+'</tr></thead><tbody>'+
 balance.curve.map(row=>'<tr>'+row.map(n=>'<td>'+n+'</td>').join('')+'</tr>').join('')+'</tbody></table></details>'+
 '<p id="modeNote">'+(mode===null?'You can change this anytime outside a raid using Quest difficulty at the bottom of EFIR.':'Current difficulty · '+modeNames[mode]+'. Your progress is backed up before each change.')+'</p>'+
 (mode===null?'':'<button class="action" data-cancel>Cancel</button>');
 if(imported&&mode===null)$('modeNote').textContent='Existing character detected. Your progress is preserved. You can change difficulty outside raids.';
 chooser.showModal();
}
function snapshot(){
 return JSON.stringify({mode,active:[...normal.active].map(c=>c.id),done:[...normal.done].map(c=>c.id),
  progress:[...normal.progress],people:[...normal.people],events:normal.events});
}
function persist(){
 if(mode===null)return;
 try{localStorage.setItem(modeKey,snapshot())}
 catch{$('notice').textContent='Storage unavailable. Progress lasts until you close this page.'}
}
function setMode(i){
 mode=i;
 for(const c of cards)for(const g of c.goals){
  const plan=plans.find(p=>p.quest===c.id&&p.condition===g.id);
  g.value=c.story?g.old:plan?.values[i]??g.old;
 }
 settings.textContent='Quest difficulty · '+modeNames[i];
}
function startDemo(){
 if(imported)for(const c of cards){
  const q=imported.quests[c.id];
  if(!q)continue;
  if(q.status===4){
   normal.done.add(c);
   c.people.forEach(p=>normal.people.set(p.key,p.name));
  }else if([2,3].includes(q.status)){
   normal.active.add(c);
   c.gated=false;
  }
  for(const g of c.goals){
   if(q.status===3||q.status===4||q.completed.includes(g.id))normal.progress.set(g.id,g.old);
   else if(q.counts[g.id])normal.progress.set(g.id,q.counts[g.id]);
  }
 }
 try{
  const saved=JSON.parse(localStorage.getItem(modeKey));
  if(saved&&[0,1,2].includes(saved.mode)){
   normal={active:new Set(cards.filter(c=>saved.active.includes(c.id))),done:new Set(cards.filter(c=>saved.done.includes(c.id))),
    progress:new Map(saved.progress),people:new Map(saved.people),events:saved.events};
   switchSession(false);setMode(saved.mode);render();return;
  }
 }catch{}
 mode=null;settings.textContent='Quest difficulty';chooseMode();
}
chooser.oncancel=e=>{if(mode===null)e.preventDefault()};
settings.onclick=chooseMode;
document.addEventListener('keydown',e=>{
 if(e.code!=='KeyD'||!e.shiftKey||e.ctrlKey||e.altKey||e.metaKey||e.repeat||
    chooser.open||document.querySelector(':popover-open')||e.target.isContentEditable)return;
 e.preventDefault();
 chooseMode();
});
chooser.onclick=e=>{
 const b=e.target.closest('button');
 if(!b)return;
 e.stopPropagation();
 if(b.hasAttribute('data-mode')){
  const i=+b.dataset.mode;
  if((mode!==null||imported)&&mode!==i){
   try{localStorage.setItem(modeKey+'.backup.'+Date.now(),snapshot())}
   catch{$('modeNote').textContent='Backup failed. Difficulty has not changed.';return}
  }
  setMode(i);log('Difficulty saved');render();
 }
 chooser.close();
};
