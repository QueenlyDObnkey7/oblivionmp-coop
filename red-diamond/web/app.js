'use strict';
const el = id => document.getElementById(id);
let selected = null, busy = false;
const game=globalThis.readym;
const pending=new Map();
let sequence=0;
if(game){
  el('mode').textContent='ISOLATED TEST BUILD';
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
  if (selected) return;
  const {rooms} = await api('rooms');
  el('rooms').replaceChildren();
  el('open-rooms').replaceChildren();
  el('status').textContent = rooms.some(r=>r.member!==false) ? '' : 'No saved campaigns yet. Create one or join another party.';
  el('open-status').textContent = rooms.some(r=>r.member===false) ? '' : 'No open campaigns right now.';
  for (const room of rooms) {
    const li = document.createElement('li'); li.className='card';
    const info = document.createElement('div'), title=document.createElement('strong'), detail=document.createElement('p');
    title.textContent=room.name; detail.textContent=`${room.active}/${room.capacity} in room · Saved ${new Date(room.updated).toLocaleDateString()}`;
    info.append(title,detail);
    const button=document.createElement('button'); button.textContent=room.active>=room.capacity?'Party Full':room.member===false?'Join Campaign':'Resume Campaign'; button.disabled=room.active>=room.capacity;
    button.onclick=()=>run(async()=>enter(await api('resume',{id:room.id})));
    li.append(info,button); el(room.member===false?'open-rooms':'rooms').append(li);
  }
}
function enter(room) {
  selected=room; el('room-name').textContent=room.name;
  el('room-info').textContent=game?'Loading this campaign’s world…':'Campaign selected. This preview tests saved rooms only; the game is not connected.';
  el('room-invite').hidden=!room.inviteCode;
  el('room-invite').textContent=room.inviteCode?'Share this invite code with friends: '+room.inviteCode:'';
  if(game) void awaitArrival(room);
  for (const cls of ['hero','library']) for (const n of document.getElementsByClassName(cls)) n.hidden=n.id!=='in-room';
}
async function awaitArrival(room){
  for(let i=0;i<45;i++){
    await new Promise(r=>setTimeout(r,1100));
    if(selected!==room)return;
    if(busy)continue;
    try{
      const {ready}=await api('arrival',{});
      if(selected!==room)return;
      if(ready){el('room-info').textContent='Campaign loaded. Press Alt+L in game to return to this screen.';game.sendCampaignEntered();return;}
    }catch{}
  }
  if(selected===room)el('room-info').textContent='Arrival is not confirmed. Return to the lobby and resume this campaign to try again.';
}
async function run(fn, error=el('status')) {
  if (busy) return;
  busy=true; error.textContent='';
  try { await fn(); } catch(e){error.textContent=e.message;} finally{busy=false;}
}
el('new').onclick=()=>{el('create-error').textContent='';el('create').showModal();};
el('join-code').onclick=()=>{el('invite-error').textContent='';el('invite').showModal();};
el('cancel-code').onclick=()=>{if(!busy)el('invite').close();};
el('invite-form').onsubmit=e=>{e.preventDefault();run(async()=>{
  const room=await api('invite',{code:el('code').value.trim()});
  el('invite').close();e.target.reset();enter(room);
},el('invite-error'));};
el('cancel').onclick=()=>{if(!busy)el('create').close();};
el('refresh').onclick=()=>run(refresh);
el('new-room').onsubmit=e=>{e.preventDefault();run(async()=>{
  const room=await api('create',{name:el('name').value,capacity:Number(el('capacity').value),private:el('privacy').value==='private'});
  el('create').close(); e.target.reset(); enter(room);
},el('create-error'));};
el('leave').onclick=()=>run(async()=>{
  await api('leave',{});
  selected=null; for (const cls of ['hero','library']) for (const n of document.getElementsByClassName(cls)) n.hidden=n.id==='in-room';
  if(game) await new Promise(r=>setTimeout(r,450));
  await refresh();
},el('room-info'));
setTimeout(()=>{el('splash').hidden=true;el('lobby').hidden=false;el('new').focus();run(refresh);}, matchMedia('(prefers-reduced-motion: reduce)').matches?50:1450);
