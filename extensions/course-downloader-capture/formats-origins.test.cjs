const {test}=require("node:test");
const assert=require("node:assert/strict");
const vm=require("node:vm"),fs=require("node:fs"),path=require("node:path");
const {classifyMedia,pickForwardedHeaders,headerFromResponse,mediaLabel,normalizeDownloadFormat,DOWNLOAD_FORMATS}=require("./media-types.js");
const {normalizeOrigin,registerOrigin,unregisterOrigin,loadOrigins,ORIGINS_KEY}=require("./origins.js");

test("classifies playlists from any request and direct files only from media elements",()=>{
 assert.equal(classifyMedia("https://cdn.test/a/master.m3u8?t=1","xmlhttprequest"),"hls");
 assert.equal(classifyMedia("https://cdn.test/a/manifest.mpd","xmlhttprequest"),"dash");
 assert.equal(classifyMedia("https://cdn.test/aula.mp4","media"),"video");
 assert.equal(classifyMedia("https://cdn.test/aula.WEBM","media"),"video");
 assert.equal(classifyMedia("https://cdn.test/podcast.mp3","media"),"audio");
 assert.equal(classifyMedia("https://cdn.test/podcast.opus","media"),"audio");
 // Segments and files fetched by player scripts are not lessons.
 assert.equal(classifyMedia("https://cdn.test/seg-1.mp4","xmlhttprequest"),null);
 assert.equal(classifyMedia("https://cdn.test/seg-1.m4a","fetch"),null);
 assert.equal(classifyMedia("https://cdn.test/seg-1.ts","media"),null);
 assert.equal(classifyMedia("https://cdn.test/page.html","main_frame"),null);
 assert.equal(classifyMedia("https://user:pw@cdn.test/a.m3u8","xmlhttprequest"),null);
 assert.equal(classifyMedia("ftp://cdn.test/a.mp4","media"),null);
 assert.equal(mediaLabel("audio"),"Áudio");assert.equal(mediaLabel(undefined),"HLS");
});
test("without a known extension the Content-Type decides, segments never count",()=>{
 assert.equal(classifyMedia("https://cdn.test/play?id=1","xmlhttprequest","application/vnd.apple.mpegURL; charset=utf-8"),"hls");
 assert.equal(classifyMedia("https://cdn.test/manifest","fetch","application/dash+xml"),"dash");
 assert.equal(classifyMedia("https://cdn.test/stream/42","media","video/mp4"),"video");
 assert.equal(classifyMedia("https://cdn.test/podcast/42","media","audio/mpeg"),"audio");
 assert.equal(classifyMedia("https://cdn.test/stream/42","xmlhttprequest","video/mp4"),null);
 assert.equal(classifyMedia("https://cdn.test/seg?n=1","media","video/mp2t"),null);
 assert.equal(classifyMedia("https://cdn.test/seg-1.ts","xmlhttprequest","application/vnd.apple.mpegurl"),null);
 assert.equal(classifyMedia("https://cdn.test/page","main_frame","text/html"),null);
 assert.equal(classifyMedia("https://cdn.test/play.txt","xmlhttprequest","application/x-mpegurl"),"hls");
 assert.equal(headerFromResponse([{name:"Content-Type",value:"audio/mpeg"}],"content-type"),"audio/mpeg");
});
test("keeps only forwarded request headers and drops unsafe values",()=>{
 assert.deepEqual(pickForwardedHeaders([{name:"referer",value:"https://a.test/"},{name:"COOKIE",value:" a=1 "},{name:"user-agent",value:"UA"},{name:"Origin",value:"https://a.test"},{name:"Authorization",value:"x"}]),
  {"Referer":"https://a.test/","Cookie":"a=1","User-Agent":"UA","Origin":"https://a.test"});
 assert.equal(pickForwardedHeaders([{name:"Cookie",value:"a=1\r\nX: y"}]),null);
 assert.equal(pickForwardedHeaders(undefined),null);
});
test("download format defaults to MP4 and only accepts known ids",()=>{
 assert.deepEqual(DOWNLOAD_FORMATS.map(f=>f.id),["mp4","mkv","webm","mp3","m4a","opus"]);
 assert.equal(normalizeDownloadFormat(".MP3"),"mp3");assert.equal(normalizeDownloadFormat("exe"),"mp4");assert.equal(normalizeDownloadFormat(undefined),"mp4");
});
test("normalizes exact origins and rejects paths, wildcards, credentials and other schemes",()=>{
 assert.equal(normalizeOrigin(" https://Media.Exemplo.com/ "),"https://media.exemplo.com");
 assert.equal(normalizeOrigin("media.exemplo.com"),"https://media.exemplo.com");
 assert.equal(normalizeOrigin("http://127.0.0.1:9000"),"http://127.0.0.1:9000");
 for(const bad of ["","https://a.com/path","https://a.com/?x=1","*.a.com","https://*.a.com","ftp://a.com","https://u:p@a.com","https://intranet","chrome-extension://abc","https://a.com/#x"])
  assert.throws(()=>normalizeOrigin(bad),Error,bad);
});
function fakeApi(answer=true){
 const state={},grants=new Set(),requests=[];
 return {state,grants,requests,storage:{local:{get:async k=>k in state?{[k]:structuredClone(state[k])}:{},set:async d=>Object.assign(state,structuredClone(d))}},
  permissions:{request:async q=>{requests.push(...q.origins);if(answer)q.origins.forEach(o=>grants.add(o));return answer;},remove:async q=>{q.origins.forEach(o=>grants.delete(o));return true;}}};
}
test("registers an origin only after the browser grants that single origin",async()=>{
 const denied=fakeApi(false);
 await assert.rejects(registerOrigin(denied,"https://media.exemplo.com"),/não concedeu/);
 assert.deepEqual(await loadOrigins(denied.storage.local),[]);assert.deepEqual(denied.requests,["https://media.exemplo.com/*"]);
 const api=fakeApi(true);
 assert.equal(await registerOrigin(api,"https://media.exemplo.com/"),"https://media.exemplo.com");
 await registerOrigin(api,"media.exemplo.com");await registerOrigin(api,"http://127.0.0.1:9000");
 assert.deepEqual(await loadOrigins(api.storage.local),["https://media.exemplo.com","http://127.0.0.1:9000"]);
 await assert.rejects(registerOrigin(api,"https://a.com/x"),/caminho/);assert.equal(api.requests.length,3);
});
test("removing an origin drops it from the list and returns the browser permission",async()=>{
 const api=fakeApi(true);await registerOrigin(api,"https://media.exemplo.com");await registerOrigin(api,"https://player.exemplo.com");
 assert.deepEqual(await unregisterOrigin(api,"https://media.exemplo.com"),["https://player.exemplo.com"]);
 assert.equal(api.grants.has("https://media.exemplo.com/*"),false);
 await unregisterOrigin(api,"https://player.exemplo.com",true);assert.equal(api.grants.has("https://player.exemplo.com/*"),true);
 api.state[ORIGINS_KEY]=["https://ok.exemplo.com","javascript:alert(1)","https://ok.exemplo.com/"];
 assert.deepEqual(await loadOrigins(api.storage.local),["https://ok.exemplo.com"]);
});

function worker(){
 const local={},session={session:{active:true,tabId:3,pageOrigin:"https://curso.test",origins:["https://curso.test","https://cdn.test"],auto:false,module:""}};
 const area=state=>({get:async keys=>Object.fromEntries((Array.isArray(keys)?keys:[keys]).filter(k=>k in state).map(k=>[k,structuredClone(state[k])])),set:async d=>Object.assign(state,structuredClone(d)),remove:async()=>{}});
 let listener,receive;
 const chrome={webRequest:{onCompleted:{addListener:f=>listener=f}},tabs:{get:async()=>({url:"https://curso.test/aula",title:"Aula"}),onRemoved:{addListener(){}}},runtime:{id:"t",onMessage:{addListener:f=>receive=f}},storage:{local:area(local),session:area(session)},downloads:{download:async()=>1},scripting:{executeScript:async()=>[{result:{title:"Aula"}}]}};
 const ctx=vm.createContext({chrome,URL,console,TextEncoder,btoa,importScripts:(...f)=>f.forEach(n=>vm.runInContext(fs.readFileSync(path.join(__dirname,n),"utf8"),ctx))});
 vm.runInContext(fs.readFileSync(path.join(__dirname,"worker.js"),"utf8"),ctx);
 return {local,async emit(url,type,statusCode=200){listener({url,tabId:3,statusCode,type,initiator:"https://curso.test"});await vm.runInContext("chain",ctx);},send:(action,f={})=>new Promise(r=>receive({action,...f},{id:"t"},r))};
}
test("captures DASH, direct video and audio with their type and sends the chosen format",async()=>{
 const w=worker();
 await w.emit("https://cdn.test/a.m3u8","xmlhttprequest");await w.emit("https://cdn.test/b.mpd","xmlhttprequest");
 await w.emit("https://cdn.test/c.mp4","media",206);await w.emit("https://cdn.test/c.mp4","media",206);
 await w.emit("https://cdn.test/seg-9.mp4","xmlhttprequest");await w.emit("https://cdn.test/d.mp3","media");
 await w.emit("https://other.test/e.mp4","media");
 const items=(await w.send("get")).items;
 assert.deepEqual(items.map(i=>i.tipo),["hls","dash","video","audio"]);
 await w.send("settings",{value:{course:"Curso",formato:"mp4"}});
 const refused=await w.send("manifest");assert.equal(refused.ok,false);assert.match(refused.error,/só de áudio/);
 await w.send("settings",{value:{course:"Curso",formato:"M4A"}});
 const m=(await w.send("manifest")).manifest;
 assert.equal(m.formato,"m4a");assert.deepEqual(m.aulas.map(a=>a.tipo),["hls","dash","video","audio"]);
 await w.send("edit",{url:"https://cdn.test/d.mp3",key:"selected",value:false});
 await w.send("settings",{value:{course:"Curso",formato:"webm"}});
 assert.equal((await w.send("manifest")).manifest.formato,"webm");
});
