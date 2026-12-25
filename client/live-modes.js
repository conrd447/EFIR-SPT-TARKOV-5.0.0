let loaded=false,sending=false;
settings.disabled=true;
function openSettings(){
 if(sending||busy)return;
 if(!loaded){settings.disabled=true;window.efirControl('mode:-1');return}
 if(!chooser.open)chooseMode();
}
settings.onclick=openSettings;
document.addEventListener('keydown',e=>{if(e.shiftKey&&e.code==='KeyD'&&!e.repeat)openSettings()});
chooser.oncancel=e=>{if(sending||mode===null)e.preventDefault()};
chooser.onclick=e=>{
 const b=e.target.closest('button');
 if(!b||sending||busy)return;
 if(b.hasAttribute('data-cancel')){chooser.close();return}
 if(!b.hasAttribute('data-mode'))return;
 const i=+b.dataset.mode;
 if(mode===i){chooser.close();return}
 sending=true;
 chooser.querySelectorAll('button').forEach(el=>el.disabled=true);
 $('modeNote').textContent='Backing up profile and saving…';
 window.efirControl('mode:'+i);
};
window.efirModeResult=result=>{
 settings.disabled=false;sending=false;
 if(!result.ok){
  window.efirControl("journal-visible");
  const msg='Difficulty unavailable. Check the SPT server and try again outside a raid.';
  if(chooser.open){
   chooser.querySelectorAll('button').forEach(el=>el.disabled=false);
   $('modeNote').textContent=msg;
   if(!chooser.querySelector('[data-cancel]'))chooser.insertAdjacentHTML('beforeend','<button class="action" data-cancel>Cancel</button>');
  }else $('notice').textContent=msg;
  return;
 }
 loaded=true;
 mode=result.mode<0?null:result.mode;
 if(mode===null){chooseMode();return}
 settings.textContent='Quest difficulty · '+modeNames[mode];
 if(chooser.open)chooser.close();
 window.efirControl("journal-visible");
 if(result.reload)$('notice').textContent='Restart the game to reload the multi-location objective.';
};

