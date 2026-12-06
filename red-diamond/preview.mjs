import http from 'node:http';
import {readFileSync,mkdirSync,writeFileSync,renameSync} from 'node:fs';
import {join,dirname} from 'node:path';
import {fileURLToPath} from 'node:url';
import {randomUUID} from 'node:crypto';
const root=dirname(fileURLToPath(import.meta.url));
const save=process.env.COOP_PREVIEW_STORE||join(root,'.local','campaigns.json');
let rooms=[];
try {rooms=JSON.parse(readFileSync(save,'utf8'));} catch(e){if(e.code!=='ENOENT') throw e;}
const sessions=new Map();
function persist(next){mkdirSync(dirname(save),{recursive:true});writeFileSync(save+'.tmp',JSON.stringify(next,null,2),{mode:0o600});renameSync(save+'.tmp',save);rooms=next;}
const files={'/':['index.html','text/html'], '/style.css':['style.css','text/css'], '/app.js':['app.js','text/javascript'], '/crest.svg':['crest.svg','image/svg+xml'], '/red-diamond-wordmark.webp':['red-diamond-wordmark.webp','image/webp']};
function reply(res, status,data){res.writeHead(status,{'Content-Type':'application/json','Cache-Control':'no-store'});res.end(JSON.stringify(data));}
function identity(req){return (req.headers.cookie||'').match(/(?:^|; )coop=([0-9a-f-]{36})(?:;|$)/)?.[1];}
function member(room,id){return !!id&&(room.owner===id||(room.members||[]).includes(id));}
function card(room,id){return {id:room.id,name:room.name,capacity:room.capacity,updated:room.updated,member:member(room,id),inviteCode:id&&room.owner===id?room.code:null,active:[...sessions.values()].filter(s=>s.room===room.id).length};}
const server=http.createServer(async(req,res)=>{
 try {
  const path=req.url;
  if(req.method==='GET'&&Object.hasOwn(files,path)){
   const [file,type]=files[path];res.writeHead(200,{'Content-Type':type,'Content-Security-Policy':"default-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'"});return res.end(readFileSync(join(root,'web',file)));
  }
  if(req.method==='GET'&&path==='/api/rooms')return reply(res,200,{rooms:rooms.filter(r=>!r.code||member(r,identity(req))).map(r=>card(r,identity(req)))});
  if(req.method!=='POST'||!['/api/create','/api/resume','/api/invite','/api/leave'].includes(path))return reply(res,404,{error:'Not found'});
  if(req.headers['content-type']!=='application/json'||(req.headers.origin&&req.headers.origin!=='http://'+req.headers.host))return reply(res,403,{error:'Use the local lobby to change a campaign.'});
  let body=''; for await(const chunk of req){body+=chunk;if(body.length>4096)return reply(res,413,{error:'Request too large.'});}
  let input;try{input=JSON.parse(body);}catch{return reply(res,400,{error:'Invalid request.'});}
  if(!input||typeof input!=='object'||Array.isArray(input))return reply(res,400,{error:'Invalid request.'});
  const now=Date.now(); for(const [k,v] of sessions) if(now-v.seen>3600000) sessions.delete(k);
  let session=identity(req);
  if(!session){session=randomUUID();res.setHeader('Set-Cookie','coop='+session+'; Path=/; HttpOnly; SameSite=Strict');}
  if(path==='/api/leave'){sessions.delete(session);return reply(res,200,{});}
  let room;
  if(path==='/api/create'){
   const name=typeof input.name==='string'?input.name.trim():'';
   if(!name||name.length>48||/[\p{Cc}\p{Cf}]/u.test(name)||![2,3,4].includes(input.capacity))return reply(res,400,{error:'Enter a name of up to 48 characters and choose a party size.'});
   if(rooms.length>=40)return reply(res,409,{error:'This preview can store up to 40 campaigns.'});
   room={id:randomUUID(),name,capacity:input.capacity,owner:session,members:[],code:input.private===true?randomUUID().replaceAll('-','').slice(0,24).toUpperCase():null,updated:new Date().toISOString()};persist([...rooms,room]);
  }else{
   room=path==='/api/invite'&&typeof input.code==='string'
     ? rooms.find(x=>x.code&&x.code===input.code.trim().toUpperCase())
     : path==='/api/resume'?rooms.find(x=>x.id===input.id&&(!x.code||member(x,session))):null;
   if(!room)return reply(res,404,{error:'Campaign not found.'});
   if(card(room).active>=room.capacity&&sessions.get(session)?.room!==room.id)return reply(res,409,{error:'This party is full.'});
   room={...room,members:member(room,session)?room.members:[...(room.members||[]),session],updated:new Date().toISOString()};persist(rooms.map(r=>r.id===room.id?room:r));
  }
  sessions.set(session,{room:room.id,seen:now});return reply(res,200,card(room,session));
 }catch{if(!res.headersSent)reply(res,500,{error:'The campaign could not be saved. Try again.'});else res.end();}
});
server.listen(Number(process.env.PORT||8098),'127.0.0.1',()=>console.log('Preview: http://127.0.0.1:'+server.address().port));
