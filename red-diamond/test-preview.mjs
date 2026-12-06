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
 const r=await fetch(url+'/api/'+path,body===undefined?{}:{method:'POST',headers:{'Content-Type':'application/json',...(token?{Cookie:token}:{})},body:JSON.stringify(body)});
 return [r.status,await r.json(),r.headers.get('set-cookie')?.split(';')[0]];
}
try{
 await start();
 assert.match(await (await fetch(url)).text(), /Red Diamond presents/);
 assert.deepEqual((await call('rooms'))[1].rooms,[]);
 assert.equal((await call('create',{name:'',capacity:3}))[0],400);
 assert.equal((await call('create',{name:'Test',capacity:9}))[0],400);
 const [status,a,one]=await call('create',{name:'Kvatch Company',capacity:2});assert.equal(status,200);assert.ok(one);
 const [,b,two]=await call('create',{name:'Wellspring Party',capacity:4});assert.notEqual(a.id,b.id);assert.ok(two);
 const [,inA,three]=await call('resume',{id:a.id});assert.equal(inA.active,2);
 assert.equal((await call('resume',{id:a.id}))[0],409);
 assert.equal((await call('resume',{id:a.id},three))[0],200);
 assert.equal((await call('resume',{id:'missing'}))[0],404);
 await call('leave',{},one);await call('leave',{},three);
 assert.equal((await call('rooms'))[1].rooms.find(x=>x.id===a.id).active,0);
 await stop(); await start();
 const after=(await call('rooms'))[1].rooms;
 assert.equal(after.length,2);
 assert.equal(after.find(x=>x.id===b.id).active,0);
 assert.equal((await call('resume',{id:a.id}))[1].name,'Kvatch Company');
 console.log('PASS: splash, empty lobby, validation, independent IDs, party limit, leave, restart persistence and resume.');
} finally {await stop();rmSync(dir,{recursive:true,force:true});}
