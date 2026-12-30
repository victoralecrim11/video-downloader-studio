const {test}=require("node:test");
const assert=require("node:assert/strict");
const vm=require("node:vm"),fs=require("node:fs"),path=require("node:path");
const {classifyMedia,pickForwardedHeaders,headerFromResponse,mediaLabel,normalizeDownloadFormat,DOWNLOAD_FORMATS,parseHls,audioFor,visibleDetected,embedSource,safeFileName}=require("./media-types.js");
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
 const chrome={webRequest:{onResponseStarted:{addListener:f=>listener=f}},tabs:{get:async()=>({url:"https://curso.test/aula",title:"Aula"}),onRemoved:{addListener(){}}},runtime:{id:"t",onMessage:{addListener:f=>receive=f}},storage:{local:area(local),session:area(session)},downloads:{download:async()=>1},scripting:{executeScript:async()=>[{result:{title:"Aula"}}]}};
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

test("reads qualities, separate audio, live and protection from HLS playlists",()=>{
 const base="https://cdn.test/v/master.m3u8";
 const master=parseHls('#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="a",NAME="PT",DEFAULT=YES,URI="audio.m3u8"\n#EXT-X-STREAM-INF:BANDWIDTH=900,RESOLUTION=640x360,AUDIO="a"\nlow.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=3000,RESOLUTION=1920x1080,AUDIO="a"\nhigh.m3u8',base);
 assert.deepEqual(master.variants.map(v=>v.height),[1080,360]);
 assert.equal(audioFor(master,master.variants[0]).url,"https://cdn.test/v/audio.m3u8");
 const vod=parseHls("#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:7\n#EXTINF:4,\n#EXT-X-BYTERANGE:10@5\na.ts\n#EXTINF:2.5,\n#EXT-X-BYTERANGE:20\na.ts\n#EXT-X-ENDLIST",base);
 assert.equal(vod.live,false);assert.equal(vod.duration,6.5);
 assert.deepEqual(vod.segments.map(s=>[s.seq,s.range.start,s.range.length]),[[7,5,10],[8,15,20]]);
 assert.equal(parseHls("#EXTM3U\n#EXTINF:4,\na.ts",base).live,true);
 const key=k=>parseHls("#EXTM3U\n#EXT-X-KEY:"+k+"\n#EXTINF:4,\na.ts\n#EXT-X-ENDLIST",base);
 assert.equal(key('METHOD=AES-128,URI="k.key"').drm,false);
 assert.equal(key('METHOD=SAMPLE-AES,URI="skd://x",KEYFORMAT="com.apple.streamingkeydelivery"').drm,true);
 assert.throws(()=>parseHls("<html>",base));
});

test("lists a master once and makes safe file names",()=>{
 const items=[{url:"https://c.test/m.m3u8",children:["https://c.test/720.m3u8"]},{url:"https://c.test/720.m3u8?t=9"},{url:"https://c.test/leg.m3u8",hidden:true},{url:"https://c.test/outro.mp4"}];
 assert.deepEqual(visibleDetected(items).map(x=>x.url),["https://c.test/m.m3u8","https://c.test/outro.mp4"]);
 assert.equal(safeFileName('Aula 1: "ação"/fim?'),"Aula 1 ação fim");
 assert.equal(safeFileName("CON"),"video");assert.equal(safeFileName(" .. "),"video");
});

// Synthetic 0.4 s clip (test pattern and a tone), gzip of an MPEG-TS file.
const CLIP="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";
function engine(){
 const ctx=vm.createContext({URL,console,TextEncoder,crypto,AbortSignal,AbortController,setTimeout,clearTimeout});
 for(const f of ["media-types.js","mp4.js","downloader.js"])vm.runInContext(fs.readFileSync(path.join(__dirname,f),"utf8"),ctx);
 return vm.runInContext("VideoDownload",ctx);
}
function memorySink(){
 const sink={data:Buffer.alloc(0),write:async b=>{sink.data=Buffer.concat([sink.data,Buffer.from(b)]);},patch:async(o,b)=>{Buffer.from(b).copy(sink.data,o);},restart:async()=>{sink.data=Buffer.alloc(0);}};
 return sink;
}
const served=(files,seen=[])=>async url=>{seen.push(url);const f=files[new URL(url).pathname];return f===undefined?new Response("",{status:404}):new Response(f);};

test("downloads the chosen HLS quality as an MP4 with video and audio",async()=>{
 const clip=require("node:zlib").gunzipSync(Buffer.from(CLIP,"base64")),seen=[],sink=memorySink();
 const media="#EXTM3U\n#EXTINF:0.4,\nclip.ts\n#EXT-X-DISCONTINUITY\n#EXTINF:0.4,\nclip.ts\n#EXT-X-ENDLIST";
 const files={"/m.m3u8":"#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=9,RESOLUTION=1280x720\nhigh.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=3,RESOLUTION=64x48\nlow.m3u8","/high.m3u8":media,"/low.m3u8":media,"/clip.ts":clip};
 const job=new (engine())({fetch:served(files,seen),sink,retryDelay:1});
 assert.equal(await job.hls("https://c.test/m.m3u8","https://c.test/low.m3u8"),"mp4");
 assert.ok(!seen.includes("https://c.test/high.m3u8"));
 const boxes={};
 for(let at=0;at<sink.data.length;){const size=sink.data.readUInt32BE(at)===1?Number(sink.data.readBigUInt64BE(at+8)):sink.data.readUInt32BE(at);assert.ok(size>=8);boxes[sink.data.toString("latin1",at+4,at+8)]=sink.data.subarray(at,at+size);at+=size;}
 assert.ok(boxes.ftyp&&boxes.mdat&&boxes.moov);
 const moov=boxes.moov.toString("latin1");
 assert.match(moov,/avc1/);assert.match(moov,/mp4a/);
 // 4 frames per piece, two pieces: the sample count of the video track.
 const stsz=boxes.moov.indexOf("stsz");assert.equal(boxes.moov.readUInt32BE(stsz+12),8);
});

test("refuses protected videos and explains an expired link",async()=>{
 const VideoDownload=engine();
 const files={"/p.m3u8":'#EXTM3U\n#EXT-X-KEY:METHOD=SAMPLE-AES,URI="skd://x"\n#EXTINF:4,\na.ts\n#EXT-X-ENDLIST'};
 const job=()=>new VideoDownload({fetch:served(files),sink:memorySink(),retryDelay:1});
 await assert.rejects(job().hls("https://c.test/p.m3u8"),/DRM|protegido/i);
 await assert.rejects(job().hls("https://c.test/x.m3u8"),/HTTP 404/);
});
test("player incorporado vai para o Studio, menos quando o vídeo dele foi visto",()=>{
 assert.equal(embedSource("https://www.youtube.com/embed/aqz-KE-bpKQ?rel=0"),"https://www.youtube.com/watch?v=aqz-KE-bpKQ");
 assert.equal(embedSource("https://player.vimeo.com/video/76979871?h=1#t=1"),"https://player.vimeo.com/video/76979871?h=1");
 for(const url of ["https://www.youtube.com/embed/videoseries?list=x","https://geo.dailymotion.com/player.html","https://ads.test/embed/1","http://player.vimeo.com/video/1","x"])assert.equal(embedSource(url),null);
 const page={url:"https://player.vimeo.com/video/1",tipo:"pagina"};
 assert.equal(visibleDetected([page,{url:"https://cdn.test/a.m3u8",tipo:"hls",from:"https://outro.test"}]).length,2);
 assert.deepEqual(visibleDetected([page,{url:"https://cdn.test/a.m3u8",tipo:"hls",from:"https://player.vimeo.com"}]).map(x=>x.tipo),["hls"]);
});
