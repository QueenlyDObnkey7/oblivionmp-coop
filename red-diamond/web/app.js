'use strict';
const el = id => document.getElementById(id);
let selected = null, busy = false;
const game=globalThis.readym;
const pending=new Map();
let sequence=0;
if(game){
  el('mode').textContent='Campaign lobby';
  el('keyboard').hidden=false;
  game.onCampaignReply((id, ok, payload)=>{
    const req=pending.get(id); if(!req) return;
    pending.delete(id); clearTimeout(req.timer);
    if(!ok){req.reject(new Error(payload));return;}
    try{req.resolve(JSON.parse(payload));}catch(e){req.reject(e);}
  });
}
async function api(route, body) {
  if(game) return new Promise((resolve,reject)=>{
    const id=++sequence;
    const timer=setTimeout(()=>{pending.delete(id);reject(new Error('The server did not reply. Try again.'));},6500);
    pending.set(id,{resolve,reject,timer});game.sendCampaignRequest(id,route,JSON.stringify(body??{}));
  });
  const r = await fetch('/api/'+route, body === undefined ? {} : {method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
  const data = await r.json();
  if (!r.ok) throw new Error(data.error || 'Unable to reach the campaign lobby.');
  return data;
}
async function refresh() {
  const {rooms,current} = await api('rooms');
  if(current) return enter(current, false);
  enteringTicket=null;
  clearConnection();
  selected=null;
  showRoom(false);
  el('room-invite').textContent='';
  el('rooms').replaceChildren();
  el('open-rooms').replaceChildren();
  el('status').textContent = rooms.some(r=>r.member!==false) ? '' : 'No saved campaigns yet. Create a room or join a party to begin.';
  el('open-status').textContent = rooms.some(r=>r.member===false && !r.inviteOnly) ? '' : 'No public rooms available right now.';
  for (const room of rooms) {
    if(room.inviteOnly && room.member===false) continue;
    const li = document.createElement('li'); li.className='card';
    const info = document.createElement('div'), title=document.createElement('strong'), detail=document.createElement('p');
    title.textContent=room.name;
    const roomId=document.createElement('code');
    roomId.textContent='Room ID  '+room.id;
    const saved=room.updated?' · Saved '+new Date(room.updated).toLocaleDateString():'';
    detail.textContent=(room.inviteOnly?'Private':'Public')+' · '+room.active+'/'+room.capacity+' players'+saved;
    info.append(title,detail,roomId);
    const button=document.createElement('button'); button.textContent=room.active>=room.capacity?'Party Full':room.member===false?'Join room':'Continue'; button.disabled=room.active>=room.capacity;
    button.onclick=()=>run(async()=>enter(await api('resume',{id:room.id})));
    li.append(info,button); el(room.member===false?'open-rooms':'rooms').append(li);
  }
}
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
let poll=0, refocus=false, hasCamp=false;
// A fresh focus event may replace an outstanding poll during the native load.
// Only the first successful arrival for each visit should close the overlay.
let enteringTicket=null;
function passage(waiting) {
  const active=!!(waiting && selected?.seamless);
  el('passage').hidden=!active;
  el('in-room').classList.toggle('transit',active);
  el('campaign-id').hidden=active || !selected?.seamless;
  el('room-invite').hidden=active || !selected?.inviteCode;
}
function travelError(message) {
  passage(false);
  el('room-info').textContent='Travel could not be confirmed.';
  el('room-error').textContent=message;
  el('retry').hidden=false;
  el('retry').textContent='Check again';
  if(selected?.seamless && !selected.leaving) el('leave').hidden=false;
  focusLobby();
}
function showRoom(open) {
  el('directory').hidden=open;
  el('in-room').hidden=!open;
}
function loading(message) {
  passage(true);
  el('room-info').textContent=message;
  for(const id of ['travel','play','leave','retry']) el(id).hidden=true;
}
function enter(room, first=true) {
  clearConnection();
  selected=room;
  if(!room.seamless || room.leaving) enteringTicket=null;
  else if(first || room.arrived===false) enteringTicket=room.ticket;
  else if(enteringTicket!==room.ticket) enteringTicket=null;
  el('room-name').textContent=room.name;
  el('campaign-id').textContent=room.seamless?'Room ID  '+room.id:'';
  el('room-kind').textContent=room.inviteOnly?'Private campaign':'Open campaign';
  el('room-invite').hidden=!room.inviteCode;
  el('room-invite').textContent=room.inviteCode?'Invite code  ·  '+room.inviteCode:'';
  el('room-error').textContent='';
  showRoom(true);
  loading(room.leaving?'Returning to the lobby…':room.seamless?'Entering Cyrodiil…':'Waiting for your character to arrive…');
  if(!room.seamless && (room.preparing || room.connection)) {
    void checkHost(room);
    return;
  }
  void awaitArrival(room, first);
}

function maskPassword(){
  el('password').textContent='••••••••';
  el('reveal').textContent='Reveal';
  el('reveal').setAttribute('aria-expanded','false');
}
function clearConnection(){
  el('connection').hidden=true;
  el('room-id').textContent=el('address').textContent='';
  maskPassword();
  el('retry').textContent='Check campaign';
}
el('reveal').onclick=()=>{
  if(el('reveal').getAttribute('aria-expanded')==='true') return maskPassword();
  el('password').textContent=selected.password;
  el('reveal').textContent='Hide';
  el('reveal').setAttribute('aria-expanded','true');
};
window.addEventListener('blur',maskPassword);

// A dedicated room owns an independent world, character store and quest log.
// A prepared host is not a dimension visit. There is no travel ticket to release.
async function checkHost(room){
  const token=++poll;
  const stale=()=>token!==poll || selected!==room;
  el('room-error').textContent='';
  loading('Preparing the room…');
  el('leave').hidden=false;
  el('leave').focus();
  let data=room;
  try {
    for(let attempt=0; data.preparing && attempt<60; attempt++){
      await wait(1500);
      if(stale()) return;
      data=await api('host',{id:room.id});
      if(stale()) return;
      if(data.id && data.id!==room.id) throw new Error('The server returned a different room. Check the room ID.');
    }
    if(data.preparing) throw new Error('The room is still starting. Check again in a moment.');
    if(!data.connection) throw new Error('No connection details received. Check the room again.');
    selected={...room,...data,preparing:false};
    el('room-info').textContent='Your room is ready.';
    el('room-id').textContent=room.id;
    el('address').textContent=selected.connection;
    el('reveal').hidden=!selected.password;
    if(selected.password) maskPassword();
    else el('password').textContent='None required';
    el('room-invite').hidden=!selected.inviteCode;
    el('room-invite').textContent=selected.inviteCode?'Invite code  ·  '+selected.inviteCode:'';
    el('connection').hidden=false;
    if(selected.password) el('reveal').focus();
  } catch(e) {
    if(stale()) return;
    el('room-info').textContent='Could not confirm the room.';
    el('room-error').textContent=e.message;
    el('retry').textContent='Check room again';
    el('retry').hidden=false;
    el('retry').focus();
  }
}
function details(data) {
  passage(false);
  el('room-info').textContent=game
    ? data.present+' of '+selected.capacity+' players here  ·  Alt+L opens this page in game'
    : 'Browser preview  ·  Sample route and campsite only';
  el('travel').hidden=el('leave').hidden=false;
  el('play').hidden=!game;
  el('retry').hidden=true;
  el('camp-name').textContent=data.campUnavailable?'Camp unavailable':data.camp||'No camp yet';
  el('camp-hint').textContent=data.campUnavailable?'Your previous camp has been left untouched.'
    :data.canReturn?'Return once this visit, or continue from where you are.'
    :data.camp?'You can return here the next time you join this campaign.'
    :'Save your position now to come back on your next visit. Only you can use it.';
  el('return').hidden=!data.canReturn;
  hasCamp=!!data.camp;
  el('mark').disabled=!!data.campUnavailable;
  el('mark').textContent=data.camp?'Move camp here':'Set camp here';
  el('recent').replaceChildren(...data.recent.map(stop=>{
    const li=document.createElement('li'); li.textContent=stop; return li;
  }));
  el('route-hint').textContent=data.journalUnavailable?'The travel journal is unavailable.'
    :data.recent.length?'Most recent stop first.':'Visit a landmark together to start your journal.';
}
async function back() {
  ++poll;
  enteringTicket=null;
  clearConnection();
  selected=null;
  showRoom(false);
  el('rooms').replaceChildren();
  el('open-rooms').replaceChildren();
  el('status').textContent='Checking your campaigns…';
  el('room-invite').textContent='';
  if(game) await wait(220);
  await refresh();
  focusLobby();
}
async function awaitArrival(room, first) {
  const token=++poll;
  let failures=0;
  let failure='';
  for(let i=0;i<90;i++) {
    // Keep server read throttling intact but make the common short load responsive.
    await wait(i ? room.seamless && i<12 ? 300 : 1100 : game ? 220 : 20);
    if(token!==poll || selected!==room) return;
    if(busy) continue;
    let data;
    try {
      data=await api('arrival',{ticket:room.ticket});
      failures=0;
      failure='';
    } catch(e) {
      if(token!==poll || selected!==room) return;
      failure=e.message;
      if(++failures<3) continue;
      break;
    }
    if(token!==poll || selected!==room) return;
    if(data.left) { await run(back); return; }
    if(room.seamless && data.problem) return travelError(data.problem);
    if(data.ready && !data.leaving && !data.returning && !room.leaving) {
      if(game && room.seamless && room.ticket && enteringTicket===room.ticket) {
        enteringTicket=null;
        game.sendCampaignEntered();
        return;
      }
      details(data);
      if(game && first && !room.seamless && !data.canReturn) game.sendCampaignEntered();
      else focusLobby();
      return;
    }
    if(data.returning) loading('Travelling to camp…');
    else if(data.leaving) loading('Returning to the lobby…');
    else if(room.seamless && data.loading) loading(data.loading);
  }
  if(token!==poll || selected!==room) return;
  travelError(failure || 'Check again in a moment.');
}
async function run(fn, error=el('status')) {
  if(busy) return;
  busy=true; error.textContent='';
  try { await fn(); }
  catch(e) {
    if(selected?.seamless && !el('passage').hidden) return travelError(e.message);
    (selected?el('room-error'):error).textContent=e.message;
    if(selected) el('retry').hidden=false;
  } finally {
    busy=false;
    if(refocus) { refocus=false; sync(); }
  }
}
function sync() {
  ++poll;
  if(busy) { refocus=true; return; }
  if(!selected?.seamless && selected?.connection) { maskPassword(); return; }
  if(!selected?.seamless && selected?.preparing) { void checkHost(selected); return; }
  if(selected) loading('Checking campaign…');
  run(refresh,selected?el('room-error'):el('status'));
}
el('new').onclick=()=>{el('create-error').textContent='';el('create').showModal();};
el('join-code').onclick=()=>{el('invite-error').textContent='';el('invite').showModal();};
el('cancel-code').onclick=()=>{if(!busy)el('invite').close();};
el('invite-form').onsubmit=e=>{e.preventDefault();run(async()=>{
  const code=el('code').value.trim();
  const invite=/^[a-f0-9]{24}$/i.test(code);
  if(!invite && !/^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/i.test(code))
    throw new Error('Enter the full room ID or a 24-character invite code.');
  const room=invite?await api('invite',{code}):await api('resume',{id:code.toLowerCase()});
  el('invite').close();e.target.reset();enter(room);
},el('invite-error'));};
el('cancel').onclick=()=>{if(!busy)el('create').close();};
el('refresh').onclick=()=>run(refresh);
el('new-room').onsubmit=e=>{e.preventDefault();run(async()=>{
  const room=await api('create',{name:el('name').value,capacity:Number(el('capacity').value),private:el('privacy').value==='private'});
  el('create').close(); e.target.reset(); enter(room);
},el('create-error'));};
el('leave').onclick=()=>run(async()=>{
  if(!selected.seamless && (selected.preparing || selected.connection)) return back();
  const data=await api('leave',{ticket:selected.ticket});
  if(data.left) await back();
  else enter({...selected,leaving:true},false);
},el('room-error'));
el('retry').onclick=sync;
el('play').onclick=()=>{if(game && !busy) game.sendCampaignEntered();};
el('return').onclick=()=>run(async()=>{
  await api('return',{ticket:selected.ticket});
  loading('Travelling to camp…');
  if(game) game.sendCampaignEntered();
  else enter(selected,false);
},el('room-error'));
function mark(){
  run(async()=>{
    const data=await api('mark',{ticket:selected.ticket});
    if(!data.ready) return enter(selected,false);
    details(data);
    el('camp-hint').textContent='Camp saved. You can return here on your next visit.';
  },el('room-error'));
}
el('mark').onclick=()=>{
  if(busy) return;
  if(hasCamp) {
    el('replace').returnValue='';
    el('replace').showModal();
  } else mark();
};
el('replace').onclose=()=>{if(el('replace').returnValue==='move') mark();};
function focusLobby(){
  if(document.querySelector('dialog[open]')) return;
  if(!el('splash').hidden) el('continue').focus();
  else if(!selected) el('new').focus();
  else for(const id of ['retry','reveal','return','play','leave']) {
    if(!el(id).hidden && el(id).getClientRects().length) { el(id).focus(); break; }
  }
}
function continueToLobby(){
  if(el('splash').hidden) return;
  el('splash').hidden=true;
  el('lobby').hidden=false;
  focusLobby();
  run(refresh);
}
el('continue').onclick=continueToLobby;
document.addEventListener('keydown', e=>{
  if(e.key==='Enter' && !el('splash').hidden && !e.altKey && !e.ctrlKey && !e.metaKey && !e.repeat){
    e.preventDefault();continueToLobby();
  } else if(game && e.key==='Escape' && !e.repeat && !document.querySelector('dialog[open]')){
    e.preventDefault();++poll;maskPassword();game.sendCampaignDismiss();
  }
});
if(game){
  game.onCampaignFocus(mouse=>{
    if(mouse) el('keyboard').textContent='Click to select · Tab and Enter also work · Esc to close';
    el('splash').classList.add('reveal');
    if(el('splash').hidden && !document.querySelector('dialog[open]')) sync();
    focusLobby();
  });
  game.sendCampaignPageReady();
}else el('splash').classList.add('reveal');
focusLobby();
