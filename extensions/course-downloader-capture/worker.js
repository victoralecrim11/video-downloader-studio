importScripts("network-diagnostics.js","media-types.js");
const CACHE_KEY="captureCacheV2", MAX_AGE=24*60*60*1000, HEADERS_KEY="capturedHeaders";
// Referer/Origin/User-Agent/Cookie of each captured item live only in session storage (memory, cleared
// when the browser closes). They go to the Studio through native messaging and never into exported files.
async function loadHeaders(){return (await chrome.storage.session.get(HEADERS_KEY))[HEADERS_KEY]||{};}
async function saveHeaders(map){await chrome.storage.session.set({[HEADERS_KEY]:map});}
async function pruneHeaders(items){
 const map=await loadHeaders();const keep=new Set(items.map(x=>x.url));
 const next=Object.fromEntries(Object.entries(map).filter(([url])=>keep.has(url)));
 if(Object.keys(next).length!==Object.keys(map).length)await saveHeaders(next);
}
async function loadCache(){
 const data=await chrome.storage.local.get(CACHE_KEY);
 if(data[CACHE_KEY]){
  const c=data[CACHE_KEY];
  if(Date.now()-c.updatedAt>=MAX_AGE){
   await saveCache({items:[],settings:c.settings||{}});
   await saveHeaders({});
   // Do not silently restart a previously authorized capture after expiry.
   const {session}=await chrome.storage.session.get("session");
   if(session?.active)await chrome.storage.session.set({session:{...session,active:false}});
   return {items:[],settings:c.settings||{}};
  }
  return {items:c.items||[],settings:c.settings||{}};
 }
 // Migrate the old browser-session list if it still exists.
 const {items=[],settings={}}=await chrome.storage.session.get(["items","settings"]);
 if(items.length||Object.keys(settings).length){
  await saveCache({items,settings});
  await chrome.storage.session.remove(["items","settings"]);
 }
 return {items,settings};
}
async function saveCache(cache){
 await chrome.storage.local.set({[CACHE_KEY]:{items:cache.items,settings:cache.settings,updatedAt:Date.now()}});
}
function makeManifest(cache,headers=null){
 const aulas=cache.items.filter(x=>x.selected!==false).map((x,i)=>({ordem:i+1,titulo:x.titulo||"Aula "+(i+1),modulo:x.modulo||null,url:x.url,duracao:x.duracao??null,tipo:x.tipo||"hls",...(headers?.[x.url]?{cabecalhos:headers[x.url]}:{})}));
 if(!aulas.length)throw Error("Selecione pelo menos uma aula antes de exportar.");
 const formato=normalizeDownloadFormat(cache.settings.formato);
 const audioOnly=cache.items.filter(x=>x.selected!==false).some(x=>x.tipo==="audio");
 if(audioOnly&&!DOWNLOAD_FORMATS.find(f=>f.id===formato).audio)throw Error("A lista tem itens só de áudio. Escolha MP3, M4A ou Opus como formato do download.");
 return {curso:cache.settings.course?.trim()||"Curso",modulo:null,formato,aulas};
}
async function downloadManifest(cache,format){
 const m=makeManifest(cache);
 const json=format==="json";
 const text=json?JSON.stringify(m,null,2):m.aulas.map(a=>a.titulo.replace(/[\r\n|]/g," ")+" | "+a.url).join("\n")+"\n";
 const bytes=new TextEncoder().encode(text);
 if(bytes.length>1400000)throw Error("Lista muito grande para exportar de uma vez. Selecione menos aulas.");
 let binary="";
 for(let i=0;i<bytes.length;i+=8192)binary+=String.fromCharCode(...bytes.subarray(i,i+8192));
 const name="aulas."+(json?"json":"txt");
 const id=await chrome.downloads.download({url:"data:"+(json?"application/json":"text/plain")+";charset=utf-8;base64,"+btoa(binary),filename:name,saveAs:true,conflictAction:"uniquify"});
 if(!Number.isInteger(id))throw Error("O navegador não confirmou o início da exportação.");
 return {downloadId:id};
}

let chain = Promise.resolve();
// Request headers seen just before each request; matched to the response by requestId, then dropped.
const sentHeaders = new Map();
function rememberHeaders(details){
  if (details.tabId < 0) return;
  const picked = pickForwardedHeaders(details.requestHeaders);
  if (!picked) return;
  sentHeaders.set(details.requestId, picked);
  if (sentHeaders.size > 300) sentHeaders.delete(sentHeaders.keys().next().value);
}
// Chrome only exposes Cookie/Referer with "extraHeaders"; browsers without it still get Referer/User-Agent.
try { chrome.webRequest.onSendHeaders?.addListener(rememberHeaders,{urls:["https://*/*","http://*/*"]},["requestHeaders","extraHeaders"]); }
catch { chrome.webRequest.onSendHeaders?.addListener(rememberHeaders,{urls:["https://*/*","http://*/*"]},["requestHeaders"]); }
chrome.webRequest.onErrorOccurred?.addListener(details=>sentHeaders.delete(details.requestId),{urls:["https://*/*","http://*/*"]});
chrome.webRequest.onCompleted.addListener(details => {
  const sent = sentHeaders.get(details.requestId); sentHeaders.delete(details.requestId);
  if (details.tabId < 0) return;
  const tipo = classifyMedia(details.url, details.type, headerFromResponse(details.responseHeaders, "content-type"));
  if (!tipo) return;
  const url = new URL(details.url);
  chain = chain.catch(()=>{}).then(async () => {
    const {session,networkRows=[]} = await chrome.storage.session.get(["session","networkRows"]);
    if (!session?.active || session.tabId !== details.tabId || !session.origins.includes(url.origin)) return;


    const tab = await chrome.tabs.get(details.tabId).catch(()=>null);
    if (!tab?.url || new URL(tab.url).origin !== session.pageOrigin) return;
    if (details.initiator && !session.origins.includes(details.initiator)) {
      await chrome.storage.session.set({networkRows:summarizeObservedRequest(networkRows,{...details,initiator:null},session,url.origin,"Iniciador fora do escopo")});
      return;
    }
    const cache=await loadCache();const {items}=cache;
    const current=await chrome.storage.session.get("session");
    if(!current.session?.active)return;
    const outcome = !Number.isInteger(details.statusCode) || details.statusCode < 200 || details.statusCode >= 300 ? "Resposta HTTP não elegível" :
      items.some(x => x.url === details.url) ? "Duplicada" : items.length >= 500 ? "Limite atingido" : "Observada";
    async function record(result){await chrome.storage.session.set({networkRows:summarizeObservedRequest(networkRows,details,session,url.origin,result)});}
    if (outcome !== "Observada"){await record(outcome);return;}
    let meta = {};
    try {
      const result = await chrome.scripting.executeScript({target:{tabId:details.tabId},args:[session.moduleSelector||"[data-module-title]"],func: (selector) => ({
        title: document.querySelector("h1")?.textContent?.trim() || document.title,
        module: document.querySelector(selector)?.textContent?.trim() || "",
        duration: document.querySelector("video")?.duration
      })});
      meta = result[0]?.result || {};
    } catch {}
    // Preserve top-level lesson metadata and use the authorized player frame for duration.
    if (Number.isInteger(details.frameId) && details.frameId > 0 && details.initiator && session.origins.includes(details.initiator)) {
      try {
        const result=await chrome.scripting.executeScript({target:{tabId:details.tabId,frameIds:[details.frameId]},args:[session.origins],func:(origins)=>origins.includes(location.origin)?document.querySelector("video,audio")?.duration:null});
        const frameDuration=result[0]?.result;
        if(Number.isFinite(frameDuration)&&frameDuration>0)meta.duration=frameDuration;
      } catch {}
    }
    const seconds = Number.isFinite(meta.duration) ? Math.floor(meta.duration) : 0;
    const duration = seconds > 0 ? [Math.floor(seconds/3600),Math.floor(seconds%3600/60),seconds%60].map(v=>String(v).padStart(2,"0")).join(":") : null;
    items.push({ordem:items.length+1,titulo:(meta.title || tab.title || "Aula").slice(0,250),modulo:(session.auto && meta.module ? meta.module : session.module || "").slice(0,150),url:details.url,duracao:duration,tipo});
    try{await saveCache(cache);}catch{await record("Falha ao salvar");return;}
    if (sent) { try { const map = await loadHeaders(); map[details.url] = sent; await saveHeaders(map); } catch {} }
    await record("Registrada");
  }).catch(() => console.warn("Falha ao registrar playlist autorizada."));
},{urls:["https://*/*","http://*/*"]},["responseHeaders"]);
chrome.tabs.onRemoved.addListener(id=>{
 chain=chain.catch(()=>{}).then(async()=>{
  const {session}=await chrome.storage.session.get("session");
  if(session?.tabId===id)await chrome.storage.session.set({session:{...session,active:false}});
 });
});
chrome.runtime.onMessage.addListener((msg,sender,reply)=>{
 if(sender.id!==chrome.runtime.id||sender.tab||!msg||!["get","settings","edit","move","remove","clear","session","export","manifest"].includes(msg.action))return;
 chain=chain.catch(()=>{}).then(async()=>{
  const cache=await loadCache();const {items}=cache;
  const {session}=await chrome.storage.session.get("session");
  if(msg.action==="get")return {items,settings:cache.settings,session:session||null};
  if(msg.action==="settings"){
   const v=msg.value||{};
   cache.settings={course:String(v.course||"").slice(0,250),module:String(v.module||"").slice(0,150),auto:v.auto!==false,moduleSelector:String(v.moduleSelector||"").slice(0,500),origin:String(v.origin||"").slice(0,4000),formato:normalizeDownloadFormat(v.formato)};
   await saveCache(cache);return {};
  }
  if(msg.action==="session"){
   const value=msg.value;
   if(value?.active){
    if(!Number.isInteger(value.tabId)||!Array.isArray(value.origins)||!value.origins.includes(value.pageOrigin))throw Error("Sessão inválida.");
    await chrome.storage.session.set({session:value,networkRows:[]});
   }else await chrome.storage.session.set({session:value});
   return {};
  }
  if(msg.action==="clear"){cache.items=[];await saveCache(cache);await chrome.storage.session.set({networkRows:[],[HEADERS_KEY]:{}});return {};}
  if(msg.action==="export"){
   if(!["json","txt"].includes(msg.format))throw Error("Formato inválido.");
   return {exportCache:cache,format:msg.format};
  }
  // Only the native hand-off to the Studio carries the captured headers (the Studio encrypts its inbox).
  if(msg.action==="manifest")return {manifest:makeManifest(cache,await loadHeaders())};
  const index=items.findIndex(x=>x.url===msg.url);if(index<0)throw Error("Aula não encontrada. Atualize a lista.");
  if(msg.action==="edit"){
   if(msg.key==="selected")items[index].selected=msg.value===true;
   else if(["titulo","modulo"].includes(msg.key))items[index][msg.key]=String(msg.value||"").slice(0,msg.key==="titulo"?250:150);
  }
  if(msg.action==="remove"){items.splice(index,1);await pruneHeaders(items);}
  if(msg.action==="move"&&[1,-1].includes(msg.delta)&&items[index+msg.delta]) [items[index],items[index+msg.delta]]=[items[index+msg.delta],items[index]];
  items.forEach((x,i)=>x.ordem=i+1);
  await saveCache(cache);return {};
 });
 // Do not hold the storage queue while the browser file picker is open.
 chain.then(async result=>{if(result.exportCache)return downloadManifest(result.exportCache,result.format);return result;}).then(result=>reply({ok:true,...result}),error=>reply({ok:false,error:error?.message||"Falha na operação."}));
 return true;
});
