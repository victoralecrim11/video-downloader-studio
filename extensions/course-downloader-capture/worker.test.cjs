const {test}=require("node:test");
const assert=require("node:assert/strict");
const vm=require("node:vm");
const fs=require("node:fs");
const path=require("node:path");
const KEY="captureCacheV2";
const sessionValue={active:true,tabId:17,pageOrigin:"https://example.test",origins:["https://example.test","https://media.example.test"],auto:true,module:"Default",moduleSelector:"[data-module-title]"};
function fixture(local={},session={session:structuredClone(sessionValue),items:[]},firefox=false){
 const downloads=[];
 function area(state){return {get:async keys=>Object.fromEntries((Array.isArray(keys)?keys:[keys]).filter(k=>k in state).map(k=>[k,structuredClone(state[k])])),set:async data=>Object.assign(state,structuredClone(data)),remove:async keys=>{for(const k of Array.isArray(keys)?keys:[keys])delete state[k];}};}
 let listener,receive,removed,sendListener;
 const chrome={webRequest:{onResponseStarted:{addListener:f=>listener=f},onSendHeaders:{addListener:f=>sendListener=f},onErrorOccurred:{addListener(){}}},tabs:{get:async()=>({url:"https://example.test/lesson",title:"Aula teste"}),onRemoved:{addListener:f=>removed=f}},runtime:{id:"test",onMessage:{addListener:f=>receive=f}},storage:{local:area(local),session:area(session)},downloads:{download:async options=>{downloads.push(options);return downloads.length;}},scripting:{executeScript:async()=>[{result:{title:"Introdução à aula",module:"Módulo teste",duration:60}}]}};
 const ctx=vm.createContext({chrome,URL,console,TextEncoder,btoa,...(firefox?{browser:chrome}:{importScripts:(...files)=>{for(const f of files)vm.runInContext(fs.readFileSync(path.join(__dirname,f),"utf8"),ctx);}})});
 if(firefox)for(const f of ["network-diagnostics.js","media-types.js","course-structure.js"])vm.runInContext(fs.readFileSync(path.join(__dirname,f),"utf8"),ctx);
 vm.runInContext(fs.readFileSync(path.join(__dirname,"worker.js"),"utf8"),ctx);
 return {ctx,local,session,downloads,chrome,async emit(url,tabId=17,statusCode=200,initiator="https://example.test",extra={}){listener({url,tabId,statusCode,initiator,...extra});await vm.runInContext("chain",ctx);},sendHeaders(details){sendListener(details);},async send(action,fields={}){return new Promise(resolve=>receive({action,...fields},{id:"test"},resolve));},async closeTab(){removed(17);await vm.runInContext("chain",ctx);}};
}
const first="https://media.example.test/playlist.m3u8";
const second="https://example.test/other.m3u8";
test("Firefox background page respects initiator origin and tab scope",async()=>{
 const f=fixture({}, {session:structuredClone(sessionValue)},true);
 await f.emit(first,17,200,null,{originUrl:"https://example.test/lesson",documentUrl:"https://example.test/lesson"});
 await f.emit(second,18,200,null,{originUrl:"https://example.test/lesson"});
 await f.emit(second,-1,200,null,{originUrl:"https://example.test/lesson"});
 await f.emit(second,17,200,null,{originUrl:"https://unapproved.example.test/lesson"});
 assert.equal(f.local[KEY].items.length,1);
 assert.equal(f.session.networkRows[0].outcome,"Iniciador fora do escopo");
 assert.equal((await f.send("manifest")).manifest.aulas[0].url,first);
});
test("captures authorized playlists only in the selected tab and preserves metadata",async()=>{
 const f=fixture();
 await f.emit(first);await f.emit(second);await f.emit(first);
 await f.emit("https://unapproved.example.test/playlist.m3u8");
 await f.emit("https://media.example.test/other.m3u8",18);
 await f.emit("https://media.example.test/failed.m3u8",17,403);
 await f.emit("https://media.example.test/unapproved-initiator.m3u8",17,200,"https://unapproved.example.test");
 assert.equal(f.local[KEY].items.length,2);assert.equal(f.local[KEY].items[0].titulo,"Introdução à aula");assert.equal(f.local[KEY].items[0].modulo,"Módulo teste");
 await f.closeTab();await f.emit("https://media.example.test/paused.m3u8");assert.equal(f.local[KEY].items.length,2);
});
test("durable list survives a new worker and a cleared browser session, but capture does not resume",async()=>{
 const f=fixture();await f.emit(first);await f.send("settings",{value:{course:"Curso teste"}});await f.send("edit",{url:first,key:"titulo",value:"Título editado"});
 const restarted=fixture(f.local,{});
 const r=await restarted.send("get");assert.equal(r.items.length,1);assert.equal(r.items[0].titulo,"Título editado");assert.equal(r.settings.course,"Curso teste");assert.equal(r.session,null);
 await restarted.emit(second);assert.equal(restarted.local[KEY].items.length,1);
 await restarted.send("session",{value:sessionValue});await restarted.emit(second);assert.equal(restarted.local[KEY].items.length,2);
});
test("migrates session cache if present and explicit clear persists across restart",async()=>{
 const f=fixture({}, {session:structuredClone(sessionValue),items:[{ordem:1,titulo:"Aula antiga",url:first}],settings:{course:"Antigo"}});
 assert.equal((await f.send("get")).items.length,1);assert.equal(f.session.items,undefined);
 await f.send("clear");assert.equal((await fixture(f.local,{}).send("get")).items.length,0);
});
test("expired cache clears records and pauses capture",async()=>{
 const f=fixture({[KEY]:{updatedAt:Date.now()-25*3600000,items:[{url:first}],settings:{course:"Curso"}}});
 const r=await f.send("get");assert.equal(r.items.length,0);assert.equal(r.session.active,false);assert.equal(r.settings.course,"Curso");
});
test("exports selected ordered items using UTF-8 JSON and TXT via browser downloads",async()=>{
 const f=fixture();await f.emit(first);await f.emit(second);await f.send("settings",{value:{course:"Curso de programação"}});
 await f.send("edit",{url:second,key:"selected",value:false});await f.send("edit",{url:first,key:"titulo",value:"Ação | teste"});
 for(const format of ["json","txt"]){const r=await f.send("export",{format});assert.equal(r.ok,true);assert.ok(r.downloadId);}
 const decode=o=>Buffer.from(o.url.split(",")[1],"base64").toString("utf8");
 const j=JSON.parse(decode(f.downloads[0]));assert.equal(j.curso,"Curso de programação");assert.equal(j.aulas.length,1);assert.equal(j.aulas[0].titulo,"Ação | teste");assert.equal(j.aulas[0].modulo,"Módulo teste");
 assert.equal(decode(f.downloads[1]),"Ação   teste | "+first+"\n");
 assert.equal(f.downloads[0].saveAs,true);assert.equal(f.downloads[1].filename,"aulas.txt");
 await f.send("edit",{url:first,key:"selected",value:false});assert.equal((await f.send("export",{format:"txt"})).ok,false);
});
test("missing course has fallback and download rejection is reported without losing list",async()=>{
 const f=fixture();await f.emit(first);assert.equal((await f.send("manifest")).manifest.curso,"Curso");
 f.chrome.downloads.download=async()=>{throw Error("Download recusado pelo navegador");};
 const result=await f.send("export",{format:"json"});assert.equal(result.ok,false);assert.match(result.error,/recusado/);assert.equal(f.local[KEY].items.length,1);
});

test("unrelated tab traffic does not touch expired cache or pause the authorized session",async()=>{
 const f=fixture({[KEY]:{updatedAt:Date.now()-25*3600000,items:[{url:first}],settings:{course:"Curso"}}});
 await f.emit(first,18);
 assert.equal(f.local[KEY].items.length,1);assert.equal(f.session.session.active,true);
 await f.emit(first);
 assert.equal(f.local[KEY].items.length,0);assert.equal(f.session.session.active,false);
});
test("same tab remains active when page reloads at same origin",async()=>{
 const f=fixture();await f.emit(first);
 f.chrome.tabs.get=async()=>({url:"https://example.test/reloaded",title:"Aula recarregada"});
 await f.emit(second);
 assert.equal(f.local[KEY].items.length,2);assert.equal(f.session.session.active,true);
});

test("network diagnostics distinguish saved, duplicate and non-successful response",async()=>{
 const f=fixture();await f.emit(first);await f.emit(first);await f.emit(second,17,302);
 assert.equal(f.local[KEY].items.length,1);
 assert.deepEqual(f.session.networkRows.map(r=>r.outcome),["Resposta HTTP não elegível","Duplicada","Registrada"]);
});
test("failed cache write is not counted as recorded; subsequent event can succeed",async()=>{
 const f=fixture();const set=f.chrome.storage.local.set;
 f.chrome.storage.local.set=async()=>{throw Error("synthetic storage error");};
 await f.emit(first);
 assert.equal(f.local[KEY],undefined);
 assert.equal(f.session.networkRows[0].outcome,"Falha ao salvar");
 f.chrome.storage.local.set=set;await f.emit(first);
 assert.equal(f.local[KEY].items.length,1);assert.equal(f.session.networkRows[0].outcome,"Registrada");
});

test("forwards captured Referer, Origin, User-Agent and Cookie only through the native manifest",async()=>{
 const f=fixture();
 f.sendHeaders({requestId:"1",tabId:17,url:first,requestHeaders:[{name:"Referer",value:"https://example.test/lesson"},{name:"Cookie",value:"sessao=1"},{name:"User-Agent",value:"UA/1"},{name:"Authorization",value:"Bearer x"}]});
 await f.emit(first,17,200,"https://example.test",{requestId:"1"});
 assert.equal(JSON.stringify(f.local).includes("sessao=1"),false);
 const m=(await f.send("manifest")).manifest;
 assert.deepEqual(m.aulas[0].cabecalhos,{"Referer":"https://example.test/lesson","Cookie":"sessao=1","User-Agent":"UA/1"});
 await f.send("export",{format:"json"});
 assert.equal(Buffer.from(f.downloads[0].url.split(",")[1],"base64").toString("utf8").includes("sessao"),false);
 await f.send("remove",{url:first});assert.deepEqual(f.session.capturedHeaders,{});
});
test("headers from another request or tab are not attached",async()=>{
 const f=fixture();
 f.sendHeaders({requestId:"9",tabId:-1,url:first,requestHeaders:[{name:"Cookie",value:"x=1"}]});
 await f.emit(first,17,200,"https://example.test",{requestId:"9"});
 f.sendHeaders({requestId:"2",tabId:17,url:second,requestHeaders:[{name:"Cookie",value:"y=1"}]});
 await f.emit(second,17,200,"https://example.test",{requestId:"3"});
 const m=(await f.send("manifest")).manifest;
 assert.equal(m.aulas.some(a=>a.cabecalhos),false);
 await f.send("clear");assert.deepEqual(f.session.capturedHeaders,{});
});
test("extensionless playlist is captured from its Content-Type",async()=>{
 const f=fixture();
 await f.emit("https://media.example.test/stream?id=7",17,200,"https://example.test",{type:"xmlhttprequest",responseHeaders:[{name:"Content-Type",value:"application/vnd.apple.mpegurl"}]});
 await f.emit("https://media.example.test/seg?id=8",17,200,"https://example.test",{type:"xmlhttprequest",responseHeaders:[{name:"Content-Type",value:"video/mp2t"}]});
 assert.deepEqual(f.local[KEY].items.map(x=>x.tipo),["hls"]);
});

test("ignored initiator is reported without revealing its origin",async()=>{
 const f=fixture(); await f.emit(first,17,200,"https://private.example.test",{frameId:2});
 assert.equal(f.local[KEY],undefined); assert.equal(f.session.networkRows[0].outcome,"Iniciador fora do escopo");
 assert.equal(f.session.networkRows[0].initiator,null); assert.ok(!JSON.stringify(f.session.networkRows).includes("private.example.test"));
});
test("authorized embedded player supplies duration while preserving lesson title",async()=>{
 const f=fixture(); const calls=[];
 f.chrome.scripting.executeScript=async ({target})=>{calls.push(target);return target.frameIds?[{result:125}]:[{result:{title:"Aula principal",duration:null}}];};
 await f.emit(first,17,200,"https://media.example.test",{frameId:4});
 assert.equal(f.local[KEY].items[0].titulo,"Aula principal"); assert.equal(f.local[KEY].items[0].duracao,"00:02:05"); assert.deepEqual([...calls[1].frameIds],[4]);
});

// Course structure + guided capture.
const structureLib=require("./course-structure.js");
const pageUrl="https://example.test/curso/banco-de-dados";
function nextData(){
 return JSON.stringify({props:{pageProps:{course:{title:"Banco de Dados",modules:[
  {id:"m1",title:"Fundamentos",lessons:[{slug:"o-que-e-sql",title:"O que é SQL"},{slug:"tabelas",title:"Tabelas"}]},
  {id:"m2",title:"Consultas",lessons:[{slug:"select",title:"SELECT"},{slug:"joins",title:"JOINs",url:"/curso/banco-de-dados/aula/joins"}]}
 ]},menu:[{id:"home",title:"Início",href:"/"}]}}});
}
const pageLinks=[
 {href:"https://example.test/",text:"Início",module:""},
 {href:"https://example.test/curso/banco-de-dados/aula/o-que-e-sql",text:"O que é SQL",module:"Fundamentos"},
 {href:"https://example.test/curso/banco-de-dados/aula/tabelas",text:"Tabelas",module:"Fundamentos"},
 {href:"https://example.test/curso/banco-de-dados/aula/select",text:"SELECT",module:"Consultas"},
 {href:"https://example.test/perfil",text:"Perfil",module:""}
];
test("structure comes from the page JSON, with modules and lesson links",()=>{
 const s=structureLib.buildCourseStructure({url:pageUrl,json:["{bad",nextData()],links:pageLinks});
 assert.equal(s.source,"json");assert.equal(s.curso,"Banco de Dados");
 assert.deepEqual(s.aulas.map(a=>[a.ordem,a.titulo,a.modulo]),[[1,"O que é SQL","Fundamentos"],[2,"Tabelas","Fundamentos"],[3,"SELECT","Consultas"],[4,"JOINs","Consultas"]]);
 assert.equal(s.aulas[1].link,"https://example.test/curso/banco-de-dados/aula/tabelas");
 assert.equal(s.aulas[3].link,"https://example.test/curso/banco-de-dados/aula/joins");
});
test("without page JSON the biggest group of lesson links is used",()=>{
 const s=structureLib.buildCourseStructure({url:pageUrl,json:[],links:[...pageLinks,pageLinks[1]]});
 assert.equal(s.source,"pagina");
 assert.deepEqual(s.aulas.map(a=>[a.titulo,a.modulo]),[["O que é SQL","Fundamentos"],["Tabelas","Fundamentos"],["SELECT","Consultas"]]);
 assert.throws(()=>structureLib.buildCourseStructure({url:pageUrl,json:[],links:pageLinks.slice(0,2)}),/Não encontrei/);
});
test("the open lesson is found by link, then id in the path, then title",()=>{
 const s=structureLib.buildCourseStructure({url:pageUrl,json:[nextData()],links:[]});
 assert.equal(structureLib.matchLesson(s,"https://example.test/curso/banco-de-dados/aula/joins/","x"),3);
 assert.equal(structureLib.matchLesson(s,"https://example.test/classroom/tabelas?t=1","x"),1);
 assert.equal(structureLib.matchLesson(s,"https://example.test/player","  o que e sql "),0);
 assert.equal(structureLib.matchLesson(s,"https://example.test/player","Outra"),-1);
});
test("guided capture puts each playlist on its lesson, once, in course order",async()=>{
 const f=fixture();
 const s=structureLib.buildCourseStructure({url:pageUrl,json:[nextData()],links:pageLinks});
 const stored=await f.send("structure",{value:s});assert.equal(stored.ok,true);
 let tabUrl="";f.chrome.tabs.get=async()=>({url:tabUrl,title:"Página"});
 tabUrl="https://example.test/curso/banco-de-dados/aula/select";
 await f.emit("https://media.example.test/select/master.m3u8?token=1");
 await f.emit("https://media.example.test/select/720p.m3u8?token=1");
 tabUrl="https://example.test/curso/banco-de-dados/aula/o-que-e-sql";
 await f.emit("https://media.example.test/sql/master.m3u8?token=1");
 await f.emit("https://media.example.test/sql/master.m3u8?token=2");
 tabUrl="https://example.test/outra-pagina";
 await f.emit("https://media.example.test/extra.m3u8");
 const items=f.local[KEY].items;
 assert.deepEqual(items.map(x=>[x.aula,x.titulo,x.modulo,x.url]),[
  [1,"O que é SQL","Fundamentos","https://media.example.test/sql/master.m3u8?token=2"],
  [3,"SELECT","Consultas","https://media.example.test/select/master.m3u8?token=1"],
  [undefined,"Introdução à aula","Módulo teste","https://media.example.test/extra.m3u8"]]);
 await f.send("remove",{url:"https://media.example.test/extra.m3u8"});
 const {manifest}=await f.send("manifest");
 assert.equal(manifest.curso,"Banco de Dados");
 assert.deepEqual(manifest.aulas.map(a=>[a.ordem,a.titulo]),[[1,"O que é SQL"],[3,"SELECT"]]);
 const rows=f.session.networkRows.map(r=>r.outcome);
 assert.ok(rows.includes("Aula já capturada"));assert.ok(rows.includes("Atualizada"));assert.ok(rows.includes("Registrada fora da estrutura"));
 const got=await f.send("get");assert.equal(got.structure.aulas.length,4);
 assert.deepEqual(structureLib.structureProgress(got.structure,got.items).pending.map(a=>a.ordem),[2,4]);
 await f.send("clearStructure");assert.equal(f.local[KEY].structure,null);assert.ok(f.local[KEY].items.every(x=>x.aula===undefined));
});
test("a stored structure is sanitized",()=>{
 const s=structureLib.sanitizeStructure({source:"x",aulas:[{titulo:"",link:"javascript:alert(1)"},{titulo:"B",link:"https://example.test/b",ids:["b"]}]});
 assert.equal(s.source,"pagina");assert.equal(s.aulas[0].titulo,"Aula 1");assert.equal(s.aulas[0].link,"");assert.equal(s.aulas[1].ordem,2);
 assert.throws(()=>structureLib.sanitizeStructure({aulas:[]}),/vazia/);
});
test("API-like JSON with name/items is read as modules and lessons",()=>{
 const api=JSON.stringify({data:{modules:[{title:"M1",items:[{id:"a1b2",name:"Aula A"},{id:"c3d4",name:"Aula B"}]},{title:"M2",items:[{id:"e5f6",name:"Aula C"}]}]}});
 const s=structureLib.buildCourseStructure({url:"https://example.test/x/lesson/c3d4",json:[JSON.stringify({user:{name:"V"}}),api],links:[]});
 assert.deepEqual(s.aulas.map(a=>[a.titulo,a.modulo]),[["Aula A","M1"],["Aula B","M1"],["Aula C","M2"]]);
 assert.equal(structureLib.matchLesson(s,"https://example.test/x/lesson/c3d4","?"),1);
 assert.throws(()=>structureLib.buildCourseStructure({url:"https://example.test/",json:[],links:[],stats:{links:1}}),/Diagnóstico: 0 JSON/);
});
test("JSON lists that are not on screen are ignored; lesson rows with durations are used",()=>{
 const banners=JSON.stringify({banners:[{id:"b1",title:"Usuários não pagantes (Não alunos)"},{id:"b2",title:"Black Friday"},{id:"b3",title:"[TOPBANNER] Do zero ao deploy"}]});
 const visible="Conteúdo\n8 aulas\nIntrodução e Análise de Mercado\n00:20:31\nPersona e Jornada de Usuário\n00:10:07\nPlataforma\n00:24:10";
 const rows=[{text:"Introdução e Análise de Mercado",href:"",module:"Conteúdo"},{text:"Persona e Jornada de Usuário",href:"",module:"Conteúdo"},{text:"Plataforma",href:"",module:"Conteúdo"}];
 const s=structureLib.buildCourseStructure({url:"https://example.test/x",json:[banners],links:[],rows,visible});
 assert.equal(s.source,"lista");assert.deepEqual(s.aulas.map(a=>a.titulo),rows.map(r=>r.text));
 const lessons=JSON.stringify({lessons:[{id:"les1",title:"Introdução e Análise de Mercado e Concorrentes"},{id:"les2",title:"Persona e Jornada de Usuário"},{id:"les3",title:"Plataforma"},{id:"les4",title:"Aula de outro módulo"}]});
 const j=structureLib.buildCourseStructure({url:"https://example.test/x",json:[banners,lessons],links:[],rows,visible});
 assert.equal(j.source,"json");assert.equal(j.aulas.length,4);assert.equal(j.aulas[0].titulo,"Introdução e Análise de Mercado e Concorrentes");
});
test("next pending lesson opened from the popup receives the playlist when the page does not identify it",async()=>{
 const f=fixture();
 const structure={source:"lista",aulas:[{titulo:"Aula A",modulo:"M"},{titulo:"Aula B",modulo:"M"}]};
 await f.send("structure",{value:structure});
 f.chrome.tabs.get=async()=>({url:"https://example.test/curso",title:"Curso"});
 assert.equal((await f.send("expect",{value:2})).ok,true);
 await f.emit("https://media.example.test/b/master.m3u8");
 await f.emit("https://media.example.test/b/720.m3u8");
 assert.deepEqual(f.local[KEY].items.map(x=>[x.aula,x.titulo]),[[2,"Aula B"]]);
 f.chrome.tabs.get=async()=>({url:"https://example.test/outra",title:"Curso"});
 await f.emit("https://media.example.test/c/master.m3u8");
 assert.equal(f.local[KEY].items[1].aula,undefined);
 assert.equal((await f.send("expect",{value:9})).ok,false);
});
test("player CDN wildcards and 304 revalidated playlists are captured",async()=>{
 const {originAllowed}=require("./network-diagnostics.js");
 assert.equal(originAllowed(["https://*.b-cdn.net"],"https://vz-1a2b.b-cdn.net"),true);
 assert.equal(originAllowed(["https://*.b-cdn.net"],"https://b-cdn.net"),false);
 assert.equal(originAllowed(["https://*.b-cdn.net"],"http://vz.b-cdn.net"),false);
 assert.equal(originAllowed(["https://*.b-cdn.net"],"https://vz.b-cdn.net.evil.test"),false);
 assert.deepEqual(structureLib.playerOrigins(["https://iframe.mediadelivery.net","bad"]),["https://iframe.mediadelivery.net","https://*.b-cdn.net","https://*.mediadelivery.net"]);
 const s={...sessionValue,origins:["https://example.test","https://iframe.mediadelivery.net","https://*.b-cdn.net"]};
 const f=fixture({}, {session:s,items:[]});
 await f.emit("https://vz-1a2b.b-cdn.net/guid/playlist.m3u8",17,304,"https://iframe.mediadelivery.net");
 await f.emit("https://other.cdn.test/guid/playlist.m3u8",17,200,"https://iframe.mediadelivery.net");
 assert.deepEqual(f.local[KEY].items.map(x=>x.url),["https://vz-1a2b.b-cdn.net/guid/playlist.m3u8"]);
});
test("playlists from a player service worker count for the monitored tab only when its origins are authorized",async()=>{
 const s={...sessionValue,origins:["https://example.test","https://iframe.mediadelivery.net","https://*.b-cdn.net"]};
 const f=fixture({}, {session:s,items:[]});
 await f.emit("https://vz-1.b-cdn.net/a/playlist.m3u8",-1,200,"https://iframe.mediadelivery.net");
 await f.emit("https://vz-1.b-cdn.net/b/playlist.m3u8",-1,200,"https://unapproved.example.test");
 await f.emit("https://vz-1.b-cdn.net/c/playlist.m3u8",-1,200,null);
 assert.deepEqual(f.local[KEY].items.map(x=>x.url),["https://vz-1.b-cdn.net/a/playlist.m3u8"]);
 const paused=fixture({}, {session:{...s,active:false},items:[]});
 await paused.emit("https://vz-1.b-cdn.net/a/playlist.m3u8",-1,200,"https://iframe.mediadelivery.net");
 assert.equal(paused.local[KEY]?.items?.length??0,0);
});
test("playlists of the monitored tab outside the authorized origins are counted by origin only",async()=>{
 const f=fixture();
 await f.emit("https://vz-9.b-cdn.net/x/playlist.m3u8");await f.emit("https://vz-9.b-cdn.net/y/video.m3u8");
 await f.emit("https://other.cdn.test/z.m3u8",18);
 assert.deepEqual(f.session.skippedOrigins,{"https://vz-9.b-cdn.net":2});
 assert.equal(JSON.stringify(f.session).includes("/x/playlist"),false);
 await f.send("session",{value:sessionValue});assert.deepEqual(f.session.skippedOrigins,{});
});
test("exporting with nothing captured explains that the structure alone has no video links",async()=>{
 const f=fixture();
 let r=await f.send("export",{format:"json"});assert.match(r.error,/Nenhuma playlist capturada/);
 await f.send("structure",{value:{curso:"Curso",source:"lista",aulas:[{ordem:1,titulo:"Aula A"},{ordem:2,titulo:"Aula B"}]}});
 r=await f.send("export",{format:"txt"});assert.match(r.error,/estrutura lida só tem os títulos/);
 assert.equal(f.downloads.length,0);
});
test("automatic detection stays off by default, then lists each video once with its qualities",async()=>{
 const f=fixture({},{}),listed=()=>f.session["detected:17"]?.items||[];
 const settled=()=>vm.runInContext("detectChain",f.ctx);
 const badges=[];f.chrome.action={setBadgeText:async b=>{badges.push(b.text);}};
 f.chrome.runtime.getURL=p=>"chrome-extension://test/"+p;f.ctx.AbortSignal=AbortSignal;
 const master="https://cdn.example.test/v/master.m3u8";
 f.ctx.fetch=async url=>({ok:true,url,text:async()=>"#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360\n360.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=3000000,RESOLUTION=1280x720\n720.m3u8\n"});
 await f.emit(master+"?t=1");await settled();
 assert.equal(listed().length,0);
 f.local.autoDetect=true;
 await f.emit(master+"?t=1");await f.emit(master+"?t=2");await f.emit("https://cdn.example.test/v/720.m3u8");
 await f.emit(master,17,403);await f.emit(master,-1);await settled();
 assert.equal(listed()[0].url,master+"?t=2","a renewed token replaces the address, it is not another video");
 assert.equal(listed()[0].qualities.map(q=>q.label).join(),"720p,360p");
 assert.equal(badges.at(-1),"1","the quality playlist belongs to the master");
 // The course capture of the same tab has its own list and scope.
 assert.equal(f.local[KEY],undefined);
 await f.emit("https://example.test/other-page",17,200,null,{type:"main_frame"});await settled();
 assert.equal(listed().length,0);assert.equal(badges.at(-1),"");
});
test("detecção: player incorporado, service worker sem aba e página pré-carregada",async()=>{
 const f=fixture({autoDetect:true},{}),listed=()=>f.session["detected:17"]?.items||[],settled=()=>vm.runInContext("detectChain",f.ctx);
 f.chrome.action={setBadgeText:async()=>{}};f.chrome.runtime.getURL=p=>"chrome-extension://test/"+p;f.ctx.AbortSignal=AbortSignal;
 f.chrome.tabs.query=async()=>[{id:17,url:"https://example.test/lesson",title:"Aula"}];f.chrome.tabs.get=async()=>({id:17,url:"https://example.test/lesson",title:"Aula"});
 f.ctx.fetch=async url=>({ok:true,url,text:async()=>"#EXTM3U\n#EXTINF:5,\na.ts\n#EXT-X-ENDLIST\n"});
 await f.emit("https://www.youtube.com/embed/aqz-KE-bpKQ",17,200,"https://example.test",{type:"sub_frame"});await settled();
 assert.deepEqual(listed().map(x=>[x.tipo,x.url]),[["pagina","https://www.youtube.com/watch?v=aqz-KE-bpKQ"]]);
 await f.emit("https://cdn.test/a.m3u8",-1,200,"https://player.test");await settled();assert.equal(listed().length,1);
 await f.emit("https://player.test/e/1",17,200,"https://example.test",{type:"sub_frame"});
 await f.emit("https://cdn.test/a.m3u8",-1,200,"https://player.test");await settled();assert.equal(listed().length,2);
 const attachment={type:"main_frame",responseHeaders:[{name:"Content-Disposition",value:"attachment"}]};
 await f.emit("https://example.test/prox",17,200,null,{type:"main_frame",documentLifecycle:"prerender"});await f.emit("https://example.test/zip",17,200,null,attachment);await settled();assert.equal(listed().length,2);
 await f.emit("https://example.test/prox",17,200,null,{type:"main_frame"});await settled();assert.equal(listed().length,0);
});
