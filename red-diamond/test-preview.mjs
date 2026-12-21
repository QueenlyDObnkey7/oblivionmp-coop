import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {once} from 'node:events';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const dir=mkdtempSync(join(tmpdir(),'rd-coop-'));
let child,url,cookie;
async function start(){
 child=spawn(process.execPath,['preview.mjs'],{env:{...process.env,PORT:'0',COOP_PREVIEW_STORE:join(dir,'save.json')},stdio:['ignore','pipe','inherit']});
 const [bytes]=await once(child.stdout,'data');url=String(bytes).trim().split(' ').at(-1);
}
async function stop(){if(child?.exitCode===null){child.kill();await once(child,'exit');}}
async function call(path, body, token){
 const r=await fetch(url+'/api/'+path,body===undefined?{headers:token?{Cookie:token}:{}}:{method:'POST',headers:{'Content-Type':'application/json',...(token?{Cookie:token}:{})},body:JSON.stringify(body)});
 return [r.status,await r.json(),r.headers.get('set-cookie')?.split(';')[0]];
}
try{
 await start();
 assert.match(await (await fetch(url)).text(), /Presented by Red Diamond RP/i);
 const art=await fetch(url+'/red-diamond-wordmark.webp');assert.equal(art.status,200);assert.equal(art.headers.get('content-type'),'image/webp');assert.ok((await art.arrayBuffer()).byteLength>1000);
 assert.deepEqual((await call('rooms'))[1].rooms,[]);
 assert.equal((await call('create',{name:'',capacity:3}))[0],400);
 assert.equal((await call('create',{name:'Test',capacity:9}))[0],400);
 const [status,a,one]=await call('create',{name:'Kvatch Company',capacity:2});assert.equal(status,200);assert.ok(one);
 const [,b,two]=await call('create',{name:'Wellspring Party',capacity:4});assert.notEqual(a.id,b.id);assert.ok(two);
 const [,inA,three]=await call('resume',{id:a.id});assert.equal(inA.active,2);
 assert.equal((await call('resume',{id:a.id}))[0],409);
 assert.equal((await call('resume',{id:a.id},three))[0],200);
 assert.equal((await call('resume',{id:'missing'}))[0],404);
 assert.equal((await call('mark',{ticket:a.ticket},one))[1].camp,'Weynon Priory');
 assert.equal((await call('arrival',{ticket:inA.ticket},three))[1].camp,null);
 assert.equal((await call('return',{ticket:a.ticket},one))[0],409);
 assert.equal((await call('leave',{ticket:a.ticket},one))[0],200);
 assert.equal((await call('leave',{ticket:inA.ticket},three))[0],200);
 assert.equal((await call('rooms'))[1].rooms.find(x=>x.id===a.id).active,0);
 const [,privateRoom,host]=await call('create',{name:'Private Party',capacity:2,private:true});assert.ok(privateRoom.inviteCode);
 assert.equal((await call('rooms'))[1].rooms.some(r=>r.id===privateRoom.id),false);
 assert.equal((await call('resume',{id:privateRoom.id}))[0],404);
 assert.equal((await call('invite',{code:'not a code'}))[0],404);
 assert.equal((await call('rooms',undefined,host))[1].rooms.find(r=>r.id===privateRoom.id).inviteCode,privateRoom.inviteCode);
 const [inviteOk,joined,guest]=await call('invite',{code:privateRoom.inviteCode.toLowerCase()});assert.equal(inviteOk,200);assert.equal(joined.id,privateRoom.id);assert.equal(joined.inviteCode,null);assert.equal(joined.member,true);
 assert.equal((await call('invite',{code:privateRoom.inviteCode}))[0],409);
 await call('leave',{ticket:privateRoom.ticket},host);
 await call('leave',{ticket:joined.ticket},guest);
 await stop(); await start();
 const savedGuest=(await call('rooms',undefined,guest))[1].rooms.find(r=>r.id===privateRoom.id);
 assert.equal(savedGuest.member,true);assert.equal(savedGuest.active,0);assert.equal(savedGuest.inviteCode,null);
 assert.equal((await call('resume',{id:privateRoom.id},guest))[0],200);

 const after=(await call('rooms'))[1].rooms;
 assert.equal(after.length,2);
 assert.equal(after.find(x=>x.id===b.id).active,0);
 const [,resumed]=await call('resume',{id:a.id},one);
 assert.equal(resumed.name,'Kvatch Company');
 assert.equal((await call('leave',{ticket:a.ticket},one))[0],409);
 assert.equal((await call('rooms',undefined,one))[1].current.ticket,resumed.ticket);
 assert.equal((await call('resume',{id:b.id},one))[0],409);
 assert.equal((await call('arrival',{ticket:resumed.ticket},one))[1].canReturn,true);
 assert.equal((await call('return',{ticket:resumed.ticket},one))[0],200);
 assert.equal((await call('return',{ticket:resumed.ticket},one))[0],409);
 console.log('PASS: public drop-in, invite-only visibility, rejected room-ID and bad-code joins, capacity, owner-only code, guest resume after process restart without host.');
} finally {await stop();rmSync(dir,{recursive:true,force:true});}
