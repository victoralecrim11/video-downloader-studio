const {test}=require("node:test");
const assert=require("node:assert/strict");
const vm=require("node:vm");
const fs=require("node:fs");
const path=require("node:path");
const KEY="captureCacheV2";
const sessionValue={active:true,tabId:17,pageOrigin:"https://example.test",origins:["https://example.test","https://media.example.test"],auto:true,module:"Default",moduleSelector:"[data-module-title]"};
function fixture(local={},session={session:structuredClone(sessionValue),items:[]}){
 const downloads=[];
 function area(state){return {get:async keys=>Object.fromEntries((Array.isArray(keys)?keys:[keys]).filter(k=>k in state).map(k=>[k,structuredClone(state[k])])),set:async data=>Object.assign(state,structuredClone(data)),remove:async keys=>{for(const k of Array.isArray(keys)?keys:[keys])delete state[k];}};}
 let listener,receive,removed,sendListener;
 const chrome={webRequest:{onCompleted:{addListener:f=>listener=f},onSendHeaders:{addListener:f=>sendListener=f},onErrorOccurred:{addListener(){}}},tabs:{get:async()=>({url:"https://example.test/lesson",title:"Aula teste"}),onRemoved:{addListener:f=>removed=f}},runtime:{id:"test",onMessage:{addListener:f=>receive=f}},storage:{local:area(local),session:area(session)},downloads:{download:async options=>{downloads.push(options);return downloads.length;}},scripting:{executeScript:async()=>[{result:{title:"Introdução à aula",module:"Módulo teste",duration:60}}]}};
 const ctx=vm.createContext({chrome,URL,console,TextEncoder,btoa,importScripts:(...files)=>{for(const f of files)vm.runInContext(fs.readFileSync(path.join(__dirname,f),"utf8"),ctx);}});
 vm.runInContext(fs.readFileSync(path.join(__dirname,"worker.js"),"utf8"),ctx);
 return {local,session,downloads,chrome,async emit(url,tabId=17,statusCode=200,initiator="https://example.test",extra={}){listener({url,tabId,statusCode,initiator,...extra});await vm.runInContext("chain",ctx);},sendHeaders(details){sendListener(details);},async send(action,fields={}){return new Promise(resolve=>receive({action,...fields},{id:"test"},resolve));},async closeTab(){removed(17);await vm.runInContext("chain",ctx);}};
}
const first="https://media.example.test/playlist.m3u8";
const second="https://example.test/other.m3u8";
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
