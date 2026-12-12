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
 let listener,receive,removed;
 const chrome={webRequest:{onCompleted:{addListener:f=>listener=f}},tabs:{get:async()=>({url:"https://example.test/lesson",title:"Aula teste"}),onRemoved:{addListener:f=>removed=f}},runtime:{id:"test",onMessage:{addListener:f=>receive=f}},storage:{local:area(local),session:area(session)},downloads:{download:async options=>{downloads.push(options);return downloads.length;}},scripting:{executeScript:async()=>[{result:{title:"Introdução à aula",module:"Módulo teste",duration:60}}]}};
 const ctx=vm.createContext({chrome,URL,console,TextEncoder,btoa,importScripts:(...files)=>{for(const f of files)vm.runInContext(fs.readFileSync(path.join(__dirname,f),"utf8"),ctx);}});
 vm.runInContext(fs.readFileSync(path.join(__dirname,"worker.js"),"utf8"),ctx);
 return {local,session,downloads,chrome,async emit(url,tabId=17,statusCode=200,initiator="https://example.test"){listener({url,tabId,statusCode,initiator});await vm.runInContext("chain",ctx);},async send(action,fields={}){return new Promise(resolve=>receive({action,...fields},{id:"test"},resolve));},async closeTab(){removed(17);await vm.runInContext("chain",ctx);}};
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
