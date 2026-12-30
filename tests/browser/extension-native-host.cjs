// Integration harness: real extension scripts (worker + popup) talking to the real Studio
// native host through a Chrome-style Native Messaging bridge. Only synthetic data.
// It runs in a disposable HOME and never touches a real browser profile or external URLs.
//
// Usage: node tests/browser/extension-native-host.cjs /absolute/path/CourseDownloaderStudio.Avalonia
// Requires: an unlocked Secret Service (for example gnome-keyring inside dbus-run-session)
// and the host registered with scripts/register-native-host-linux.sh chromium <id> <exe>.
const fs=require("node:fs"),path=require("node:path"),vm=require("node:vm"),assert=require("node:assert/strict");
const {spawn}=require("node:child_process");
const ext=path.resolve(process.env.STUDIO_EXTENSION_DIR||path.join(__dirname,"../../extensions/course-downloader-capture"));
const EXTENSION_ID=process.env.STUDIO_EXTENSION_ID||"abcdefghijklmnopabcdefghijklmnop";
const HOST="com.coursestudio.capture";
const hostDirs=[path.join(process.env.HOME,".config/chromium/NativeMessagingHosts"),path.join(process.env.HOME,".config/google-chrome/NativeMessagingHosts")];

// Mirrors Chrome's Linux lookup and framing: manifest by name, allowed_origins check,
// executable started with the caller origin as first argument, 4-byte length prefix.
function sendNativeMessage(name,message){
 const file=hostDirs.map(d=>path.join(d,name+".json")).find(f=>fs.existsSync(f));
 if(!file)return Promise.reject(Error("Specified native messaging host not found."));
 const manifest=JSON.parse(fs.readFileSync(file,"utf8"));
 const origin="chrome-extension://"+EXTENSION_ID+"/";
 if(manifest.name!==name||manifest.type!=="stdio"||!path.isAbsolute(manifest.path)||!manifest.allowed_origins?.includes(origin))
  return Promise.reject(Error("Access to the specified native messaging host is forbidden."));
 return new Promise((resolve,reject)=>{
  const child=spawn(manifest.path,[origin],{stdio:["pipe","pipe","pipe"]});
  const chunks=[];child.stdout.on("data",c=>chunks.push(c));
  const timer=setTimeout(()=>{child.kill("SIGKILL");reject(Error("Native host timeout"));},45000);
  child.on("error",e=>{clearTimeout(timer);reject(e);});
  child.on("close",()=>{
   clearTimeout(timer);
   const out=Buffer.concat(chunks);
   if(out.length<4)return reject(Error("Native host has exited."));
   const len=out.readUInt32LE(0);
   try{resolve(JSON.parse(out.subarray(4,4+len).toString("utf8")));}catch(e){reject(e);}
  });
  const body=Buffer.from(JSON.stringify(message)),head=Buffer.alloc(4);head.writeUInt32LE(body.length);
  child.stdin.end(Buffer.concat([head,body]));
 });
}

function storageArea(state){return {
 get:async keys=>{if(keys==null)return structuredClone(state);return Object.fromEntries((Array.isArray(keys)?keys:[keys]).filter(k=>k in state).map(k=>[k,structuredClone(state[k])]));},
 set:async data=>{Object.assign(state,structuredClone(data));},
 remove:async keys=>{for(const k of Array.isArray(keys)?keys:[keys])delete state[k];}
};}

// Minimal DOM: only what popup.js uses. Elements are created on demand by id.
function fakeDocument(){
 const els=new Map();
 function el(tag="div"){
  const e={tagName:tag,value:"",checked:false,disabled:false,textContent:"",open:false,children:[],listeners:{},className:"",
   append(...c){this.children.push(...c);},replaceChildren(...c){this.children=[...c];},contains:()=>false,
   addEventListener(t,f){(this.listeners[t]??=[]).push(f);},
   async fire(t){for(const f of this.listeners[t]||[])await f();}};
  return e;
 }
 return {els,activeElement:null,getElementById(id){if(!els.has(id))els.set(id,el());return els.get(id);},createElement:el,createTextNode:t=>({textContent:t})};
}

async function main(){
 const local={},session={};
 let webRequestListener,messageListener;
 const tab={id:7,url:"http://127.0.0.1:8123/curso/aula-1",title:"Aula sintética"};
 const granted=new Set(["http://127.0.0.1:8123/*","http://127.0.0.3:9000/*"]);
 const chrome={
  runtime:{id:"synthetic",onMessage:{addListener:f=>messageListener=f},
   sendMessage:msg=>new Promise(resolve=>messageListener(msg,{id:"synthetic"},resolve)),
   sendNativeMessage,openOptionsPage:async()=>{}},
  storage:{local:storageArea(local),session:storageArea(session),onChanged:{addListener(){}}},
  webRequest:{onResponseStarted:{addListener:f=>webRequestListener=f}},
  tabs:{get:async()=>tab,query:async()=>[tab],onRemoved:{addListener(){}}},
  permissions:{contains:async q=>q.origins.every(o=>granted.has(o)),request:async q=>{for(const o of q.origins||[])granted.add(o);return true;},remove:async q=>{for(const o of q.origins||[])granted.delete(o);return true;}},
  scripting:{executeScript:async()=>[{result:{title:"Aula 1 — Introdução",module:"Módulo 1",duration:125}}]},
  downloads:{download:async()=>1}
 };
 const workerCtx=vm.createContext({chrome,URL,console,TextEncoder,btoa,structuredClone,
  importScripts:(...files)=>{for(const f of files)vm.runInContext(fs.readFileSync(path.join(ext,f),"utf8"),workerCtx);}});
 vm.runInContext(fs.readFileSync(path.join(ext,"worker.js"),"utf8"),workerCtx);

 // 0) Options page: register the media origin manually, as the user would.
 const optionsDocument=fakeDocument();
 const optionsCtx=vm.createContext({chrome,URL,console,document:optionsDocument,structuredClone,module:undefined});
 for(const f of [...fs.readFileSync(path.join(ext,"options.html"),"utf8").matchAll(/<script src="([^"]+)"/g)].map(m=>m[1]))
  vm.runInContext(fs.readFileSync(path.join(ext,f),"utf8"),optionsCtx);
 const opt=id=>optionsDocument.getElementById(id);
 granted.delete("http://127.0.0.3:9000/*");
 opt("newOrigin").value="http://127.0.0.3:9000/caminho";
 for(const f of opt("originForm").listeners.submit)await f({preventDefault(){}});
 assert.match(opt("originStatus").textContent,/sem caminho/);
 opt("newOrigin").value="127.0.0.3:9000".replace(/^/,"http://");
 for(const f of opt("originForm").listeners.submit)await f({preventDefault(){}});
 assert.match(opt("originStatus").textContent,/cadastrada com permissão: http:\/\/127\.0\.0\.3:9000/);
 assert.ok(granted.has("http://127.0.0.3:9000/*"));
 console.log("PASS options: "+opt("originStatus").textContent);

 const document=fakeDocument();
 const popupCtx=vm.createContext({chrome,URL,console,document,confirm:()=>true,setTimeout,structuredClone,module:undefined});
 const popupScripts=[...fs.readFileSync(path.join(ext,"popup.html"),"utf8").matchAll(/<script src="([^"]+)"/g)].map(m=>m[1]);
 for(const f of popupScripts)vm.runInContext(fs.readFileSync(path.join(ext,f),"utf8"),popupCtx);
 const $=id=>document.getElementById(id);
 const settle=()=>new Promise(r=>setTimeout(r,50));
 // Popup buttons are bound without returning their promise; wait for the visible outcome.
 const waitFor=async(id,pattern)=>{for(let i=0;i<900;i++){if(pattern.test($(id).textContent))return;await settle();}throw Error(id+": "+$(id).textContent);};
 await settle();

 // 1) Connection test from the popup button.
 await $("ping").onclick();
 assert.equal($("connection").textContent,"Studio conectado (protocolo 1).");
 console.log("PASS ping: "+$("connection").textContent);

 // 2) Manual authorization and session start in the tab, with an extra media origin.
 // The registered origin enters the scope without typing it again in the popup.
 assert.match($("registered").textContent,/127\.0\.0\.3:9000/);
 $("course").value="Curso sintético integrado";$("origin").value="";$("authorized").checked=true;
 $("start").onclick();await waitFor("status",/Monitoramento iniciado|Permissão|inválida|Confirme/);
 assert.match($("status").textContent,/Monitoramento iniciado/);
 console.log("PASS start: "+$("status").textContent);

 // 3) Media requests as the browser would report them.
 const emit=async(url,type="xmlhttprequest",statusCode=200)=>{webRequestListener({url,tabId:tab.id,statusCode,type,initiator:"http://127.0.0.1:8123",frameId:0});await vm.runInContext("chain",workerCtx);};
 const extra=(process.env.STUDIO_EXTRA_MEDIA||"").split(/\s+/).filter(Boolean);
 await emit("http://127.0.0.3:9000/aula-1/master.m3u8");
 await emit("http://127.0.0.3:9000/aula-1/master.m3u8");
 await emit("http://127.0.0.9:9000/fora-do-escopo.m3u8");
 for(const u of extra)await emit(u.split("@")[0],u.split("@")[1]||"media",206);
 const items=(await chrome.runtime.sendMessage({action:"get"})).items;
 console.log("INFO captured: "+items.map(i=>(i.tipo||"m3u8")+" "+new URL(i.url).pathname).join(", "));
 assert.equal(items.length,1+extra.length);

 // 4) Send to the Studio host from the popup button, with the download format chosen in the popup.
 $("formato").value=items.some(i=>i.tipo==="audio")?"m4a":"mkv";
 for(const f of $("formato").listeners.change||[])await f();
 console.log("INFO format: "+$("formato").value);
 $("send").onclick();await waitFor("status",/Lista enviada|Host|Falha|não/);
 assert.match($("status").textContent,/Lista enviada/);
 console.log("PASS send: "+$("status").textContent);

 // 5) Host rejection is surfaced, not silently accepted.
 const bad=await sendNativeMessage(HOST,{type:"import",manifest:{curso:"Inválido",aulas:[{ordem:1,titulo:"x",url:"ftp://127.0.0.1/a.m3u8"}]}});
 assert.equal(bad.ok,false);
 console.log("PASS invalid list rejected by host: "+bad.error);
 console.log("PASS extension ↔ native host integration");
}
main().catch(e=>{console.error("FAIL",e.stack||e);process.exitCode=1;});
