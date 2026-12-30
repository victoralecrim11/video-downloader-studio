const webext = globalThis.browser ?? globalThis.chrome;
const isFirefox = typeof importScripts !== "function" && !!globalThis.browser;
if(typeof importScripts==="function") importScripts("network-diagnostics.js","media-types.js","course-structure.js");
const CACHE_KEY="captureCacheV2", MAX_AGE=24*60*60*1000, HEADERS_KEY="capturedHeaders";
// Referer/Origin/User-Agent/Cookie of each captured item live only in session storage (memory, cleared
// when the browser closes). They go to the Studio through native messaging and never into exported files.
async function loadHeaders(){return (await webext.storage.session.get(HEADERS_KEY))[HEADERS_KEY]||{};}
async function saveHeaders(map){await webext.storage.session.set({[HEADERS_KEY]:map});}
async function pruneHeaders(items){
 const map=await loadHeaders();const keep=new Set(items.map(x=>x.url));
 const next=Object.fromEntries(Object.entries(map).filter(([url])=>keep.has(url)));
 if(Object.keys(next).length!==Object.keys(map).length)await saveHeaders(next);
}
async function loadCache(){
 const data=await webext.storage.local.get(CACHE_KEY);
 if(data[CACHE_KEY]){
  const c=data[CACHE_KEY];
  if(Date.now()-c.updatedAt>=MAX_AGE){
   await saveCache({items:[],settings:c.settings||{},structure:null});
   await saveHeaders({});
   // Do not silently restart a previously authorized capture after expiry.
   const {session}=await webext.storage.session.get("session");
   if(session?.active)await webext.storage.session.set({session:{...session,active:false}});
   return {items:[],settings:c.settings||{},structure:null};
  }
  return {items:c.items||[],settings:c.settings||{},structure:c.structure||null};
 }
 // Migrate the old browser-session list if it still exists.
 const {items=[],settings={}}=await webext.storage.session.get(["items","settings"]);
 if(items.length||Object.keys(settings).length){
  await saveCache({items,settings});
  await webext.storage.session.remove(["items","settings"]);
 }
 return {items,settings,structure:null};
}
async function saveCache(cache){
 await webext.storage.local.set({[CACHE_KEY]:{items:cache.items,settings:cache.settings,structure:cache.structure||null,updatedAt:Date.now()}});
}
function makeManifest(cache,headers=null){
 const selected=cache.items.filter(x=>x.selected!==false);
 const courseOrder=selected.every(x=>Number.isInteger(x.aula))&&new Set(selected.map(x=>x.aula)).size===selected.length;
 const aulas=selected.map((x,i)=>({ordem:courseOrder?x.aula:i+1,titulo:x.titulo||"Aula "+(i+1),modulo:x.modulo||null,url:x.url,duracao:x.duracao??null,tipo:x.tipo||"hls",...(headers?.[x.url]?{cabecalhos:headers[x.url]}:{})}));
 if(!aulas.length)throw Error(cache.items.length?"Selecione pelo menos uma aula antes de exportar.":cache.structure?"Nenhuma aula capturada ainda: a lista precisa do link do vídeo de cada aula, e a estrutura lida só tem os títulos. Dê play em cada aula com o monitoramento ativo, ou use Capturar curso pelo navegador no Studio.":"Nenhuma playlist capturada ainda. Inicie o monitoramento na aba do curso e dê play no vídeo.");
 const formato=normalizeDownloadFormat(cache.settings.formato);
 const audioOnly=cache.items.filter(x=>x.selected!==false).some(x=>x.tipo==="audio");
 if(audioOnly&&!DOWNLOAD_FORMATS.find(f=>f.id===formato).audio)throw Error("A lista tem itens só de áudio. Escolha MP3, M4A ou Opus como formato do download.");
 return {curso:cache.settings.course?.trim()||cache.structure?.curso||"Curso",modulo:null,formato,aulas};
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
 const id=await webext.downloads.download({url:"data:"+(json?"application/json":"text/plain")+";charset=utf-8;base64,"+btoa(binary),filename:name,saveAs:true,conflictAction:"uniquify"});
 if(!Number.isInteger(id))throw Error("O navegador não confirmou o início da exportação.");
 return {downloadId:id};
}

let chain = Promise.resolve();
// Request headers seen just before each request; matched to the response by requestId, then dropped.
const sentHeaders = new Map();
function normalizeRequest(details){
  if(details.initiator || !isFirefox) return details;
  // Firefox supplies originUrl/documentUrl instead of Chromium's initiator.
  const raw=details.originUrl || details.documentUrl;
  if(!raw) return details;
  try { const u=new URL(raw); return {...details,initiator:u.origin}; } catch { return {...details,initiator:"null"}; }
}
function rememberHeaders(details){
  details=normalizeRequest(details);
  if(isFirefox && details.tabId<0)return;
  if (details.tabId < 0 && !details.initiator) return;
  const picked = pickForwardedHeaders(details.requestHeaders);
  if (!picked) return;
  sentHeaders.set(details.requestId, picked);
  if (sentHeaders.size > 300) sentHeaders.delete(sentHeaders.keys().next().value);
}
// Chrome only exposes Cookie/Referer with "extraHeaders"; browsers without it still get Referer/User-Agent.
try { webext.webRequest.onSendHeaders?.addListener(rememberHeaders,{urls:["https://*/*","http://*/*"]},["requestHeaders","extraHeaders"]); }
catch { webext.webRequest.onSendHeaders?.addListener(rememberHeaders,{urls:["https://*/*","http://*/*"]},["requestHeaders"]); }
webext.webRequest.onErrorOccurred?.addListener(details=>sentHeaders.delete(details.requestId),{urls:["https://*/*","http://*/*"]});
// ---- Automatic detection. Off until the user turns it on in the popup; kept in session storage (memory), per tab. ----
const DETECTED="detected:", MAX_DETECTED=60, MIN_DIRECT_BYTES=100*1024;
let detectChain=Promise.resolve();
function detectTask(work){detectChain=detectChain.catch(()=>{}).then(work).catch(()=>{});return detectChain;}
async function loadDetected(tabId){return (await webext.storage.session.get(DETECTED+tabId))[DETECTED+tabId]||{items:[]};}
async function saveDetected(tabId,value){
 await webext.storage.session.set({[DETECTED+tabId]:value});
 const count=visibleDetected(value.items).length;
 await webext.action?.setBadgeText({tabId,text:count?String(count):""}).catch(()=>{});
}
function responseSize(details){
 const total=/\/(\d+)\s*$/.exec(headerFromResponse(details.responseHeaders,"content-range"))?.[1];
 return Number(total||(details.statusCode===200&&headerFromResponse(details.responseHeaders,"content-length")))||0;
}
// Reads the playlist once, as the page's player did, to know qualities, duration, live and protection.
async function inspectPlaylist(url,headers){
 const id=1+Math.floor(Math.random()*2e9),rules=webext.declarativeNetRequest;
 try{
  await rules?.updateSessionRules({addRules:[refererRule(id,headers,new URL(webext.runtime.getURL("")).hostname,-1)]});
  const response=await fetch(url,{credentials:"include",cache:"no-store",signal:AbortSignal.timeout(15000)});
  if(!response.ok)return {};
  const info=parseHls((await response.text()).slice(0,5000000),response.url||url);
  if(info.master)return {drm:info.drm,children:[...info.variants,...info.audios].map(x=>x.url).slice(0,60),qualities:info.variants.map(v=>({url:v.url,label:qualityLabel(v),height:v.height,bandwidth:v.bandwidth})).slice(0,20)};
  return {drm:info.drm,live:info.live,duration:info.live?0:info.duration,hidden:info.subtitles};
 }catch{return {};}
 finally{await rules?.updateSessionRules({removeRuleIds:[id]}).catch(()=>{});}
}
// A player that fetches through a service worker has no tab: the tab is the one showing the page, or a frame, of that origin.
async function ownerTab(details){
 if(details.tabId>=0)return webext.tabs.get(details.tabId).catch(()=>null);
 if(!/^https?:/.test(details.initiator||""))return null;
 const tabs=await webext.tabs.query({}),all=await webext.storage.session.get(tabs.map(t=>DETECTED+t.id));
 const originOf=url=>{try{return new URL(url).origin;}catch{return "";}};
 const owners=tabs.filter(t=>originOf(t.url)===details.initiator||all[DETECTED+t.id]?.frames?.includes(details.initiator));
 return owners.find(t=>t.active)||owners[0]||null;
}
function rememberFrame(details){
 let origin;try{origin=new URL(details.url).origin;}catch{return;}
 detectTask(async()=>{
  if(!(await webext.storage.local.get("autoDetect")).autoDetect)return;
  const found=await loadDetected(details.tabId),frames=found.frames||[];
  if(frames.includes(origin)||frames.length>=40)return;
  await saveDetected(details.tabId,{...found,frames:[...frames,origin]});
 });
}
function detect(details,tipo,sent){
 if(details.initiator===new URL(webext.runtime.getURL?.("")||"about:blank").origin)return;
 const okStatus=(details.statusCode>=200&&details.statusCode<300)||details.statusCode===304;
 if(!okStatus)return;
 const size=responseSize(details);
 if((tipo==="video"||tipo==="audio")&&size&&size<MIN_DIRECT_BYTES)return;
 detectTask(async()=>{
  if(!(await webext.storage.local.get("autoDetect")).autoDetect)return;
  const tab=await ownerTab(details);
  if(!tab)return;
  const tabId=tab.id??details.tabId,found=await loadDetected(tabId);
  const known=found.items.find(x=>x.url===details.url||sameMedia(x.url,details.url));
  if(known){
   // Renewed token of the same media: the newest address is the one that still works.
   if(known.url!==details.url){known.url=details.url;if(sent)known.headers=sent;await saveDetected(tabId,found);}
   return;
  }
  if(found.items.length>=MAX_DETECTED)return;
  const item={url:details.url,tipo,size,title:tab.title||"",page:tab.url||"",headers:sent||null,from:details.initiator||"",at:Date.now()};
  if(tipo==="hls")Object.assign(item,await inspectPlaylist(details.url,sent));
  found.items.push(item);
  await saveDetected(tabId,found);
 });
}
function forgetDetected(tabId){
 return detectTask(async()=>{
  await webext.storage.session.remove(DETECTED+tabId);
  await webext.action?.setBadgeText({tabId,text:""}).catch(()=>{});
 });
}
// The download page removes its own rule; this covers a tab closed or crashed in the middle.
async function dropTabRules(tabId){
 const rules=await webext.declarativeNetRequest?.getSessionRules()||[];
 const ids=rules.filter(r=>r.condition.tabIds?.includes(tabId)).map(r=>r.id);
 if(ids.length)await webext.declarativeNetRequest.updateSessionRules({removeRuleIds:ids});
}
// Response started, not completed: a large MP4 is still loading while it plays, and a page can finish after its video starts.
webext.webRequest.onResponseStarted.addListener(details => {
  details=normalizeRequest(details);
  if(isFirefox && details.tabId<0)return;
  const sent = sentHeaders.get(details.requestId); sentHeaders.delete(details.requestId);
  // A prerendered page is not the one on screen, and an attachment does not replace the page.
  if (details.type === "main_frame" && details.tabId >= 0 && details.documentLifecycle !== "prerender" && !/^\s*attachment/i.test(headerFromResponse(details.responseHeaders, "content-disposition"))) forgetDetected(details.tabId);
  if (details.type === "sub_frame" && details.tabId >= 0) {
    rememberFrame(details);
    const embedded = embedSource(details.url);
    if (embedded) { detect({...details, url: embedded}, "pagina", sent); return; }
  }
  const tipo = classifyMedia(details.url, details.type, headerFromResponse(details.responseHeaders, "content-type"));
  if (!tipo) return;
  detect(details, tipo, sent);
  const url = new URL(details.url);
  chain = chain.catch(()=>{}).then(async () => {
    const {session,networkRows=[]} = await webext.storage.session.get(["session","networkRows"]);
    if (!session?.active) return;
    // Some players fetch from a service worker, which has no tab. Such a request counts for the
    // monitored tab only when both the player that asked for it and the media origin were authorized.
    if (details.tabId < 0) {
      if (!details.initiator || !originAllowed(session.origins, details.initiator) || !originAllowed(session.origins, url.origin)) return;
      details = {...details, tabId: session.tabId, frameId: null};
    }
    if (session.tabId !== details.tabId) return;
    if (!originAllowed(session.origins, url.origin)) {
      // Only the media origin is kept, so the popup can suggest it; the URL itself is not stored.
      const {skippedOrigins={}} = await webext.storage.session.get("skippedOrigins");
      const next = {...skippedOrigins, [url.origin]: (skippedOrigins[url.origin]||0) + 1};
      if (Object.keys(next).length <= 20) await webext.storage.session.set({skippedOrigins: next});
      return;
    }


    const tab = await webext.tabs.get(details.tabId).catch(()=>null);
    if (!tab?.url || new URL(tab.url).origin !== session.pageOrigin) return;
    if (details.initiator && !originAllowed(session.origins, details.initiator)) {
      await webext.storage.session.set({networkRows:summarizeObservedRequest(networkRows,{...details,initiator:null},session,url.origin,"Iniciador fora do escopo")});
      return;
    }
    const cache=await loadCache();const {items}=cache;
    const current=await webext.storage.session.get("session");
    if(!current.session?.active)return;
    const limit = cache.structure ? Math.max(500, cache.structure.aulas.length) : 500;
    const okStatus = Number.isInteger(details.statusCode) && ((details.statusCode >= 200 && details.statusCode < 300) || details.statusCode === 304);
    const outcome = !okStatus ? "Resposta HTTP não elegível" :
      items.some(x => x.url === details.url) ? "Duplicada" : items.length >= limit ? "Limite atingido" : "Observada";
    async function record(result){await webext.storage.session.set({networkRows:summarizeObservedRequest(networkRows,details,session,url.origin,result)});}
    if (outcome !== "Observada"){await record(outcome);return;}
    let meta = {};
    try {
      const result = await webext.scripting.executeScript({target:{tabId:details.tabId},args:[session.moduleSelector||"[data-module-title]"],func: (selector) => ({
        title: document.querySelector("h1")?.textContent?.trim() || document.title,
        module: document.querySelector(selector)?.textContent?.trim() || "",
        duration: document.querySelector("video")?.duration
      })});
      meta = result[0]?.result || {};
    } catch {}
    // Preserve top-level lesson metadata and use the authorized player frame for duration.
    if (Number.isInteger(details.frameId) && details.frameId > 0 && details.initiator && originAllowed(session.origins, details.initiator)) {
      try {
        const result=await webext.scripting.executeScript({target:{tabId:details.tabId,frameIds:[details.frameId]},args:[session.origins],func:(origins)=>origins.some(o=>o===location.origin||(o.includes("://*.")&&location.origin.endsWith(o.split("://*")[1])&&location.protocol===o.split("//")[0]))?document.querySelector("video,audio")?.duration:null});
        const frameDuration=result[0]?.result;
        if(Number.isFinite(frameDuration)&&frameDuration>0)meta.duration=frameDuration;
      } catch {}
    }
    const seconds = Number.isFinite(meta.duration) ? Math.floor(meta.duration) : 0;
    const duration = seconds > 0 ? [Math.floor(seconds/3600),Math.floor(seconds%3600/60),seconds%60].map(v=>String(v).padStart(2,"0")).join(":") : null;
    // Guided capture: the lesson open in the tab gets the playlist, with the course title and module.
    let lessonIndex = cache.structure ? matchLesson(cache.structure, tab.url, meta.title || tab.title) : -1;
    if (cache.structure && lessonIndex < 0) {
      // Lesson opened with "Abrir próxima aula pendente" on a list without links: trust it for 15 minutes.
      const {expect} = await webext.storage.session.get("expect");
      // It is tied to the page where its first playlist showed up, so a lesson opened by hand later is not mixed in.
      if (expect && Date.now() - expect.at < 15*60*1000 && (!expect.url || expect.url === tab.url)) {
        lessonIndex = cache.structure.aulas.findIndex(a => a.ordem === expect.ordem);
        if (!expect.url) await webext.storage.session.set({expect:{...expect,url:tab.url}});
      }
    }
    const lesson = lessonIndex >= 0 ? cache.structure.aulas[lessonIndex] : null;
    let result = "Registrada";
    const existing = lesson ? items.find(x => x.aula === lesson.ordem) : null;
    if (existing) {
      // One playlist per lesson. A refreshed token (same path) replaces the old URL; other playlists of
      // the same lesson (variants, audio, previews) are ignored so the list never repeats a lesson.
      if (!sameMediaPath(existing.url, details.url)) { await record("Aula já capturada"); return; }
      const old = existing.url; existing.url = details.url; existing.tipo = tipo; if (duration) existing.duracao = duration;
      result = "Atualizada";
      try { const map = await loadHeaders(); delete map[old]; if (sent) map[details.url] = sent; await saveHeaders(map); } catch {}
    } else {
      items.push({ordem:items.length+1,titulo:(lesson?.titulo || meta.title || tab.title || "Aula").slice(0,250),modulo:(lesson ? lesson.modulo || session.module || "" : session.auto && meta.module ? meta.module : session.module || "").slice(0,150),url:details.url,duracao:duration,tipo,...(lesson?{aula:lesson.ordem}:{})});
      if (cache.structure) { cache.items = sortByStructure(items); if (!lesson) result = "Registrada fora da estrutura"; }
      if (sent) { try { const map = await loadHeaders(); map[details.url] = sent; await saveHeaders(map); } catch {} }
    }
    try{await saveCache(cache);}catch{await record("Falha ao salvar");return;}
    await record(result);
  }).catch(() => console.warn("Falha ao registrar playlist autorizada."));
},{urls:["https://*/*","http://*/*"]},["responseHeaders"]);
webext.tabs.onRemoved.addListener(id=>{
 forgetDetected(id);dropTabRules(id).catch(()=>{});
 chain=chain.catch(()=>{}).then(async()=>{
  const {session}=await webext.storage.session.get("session");
  if(session?.tabId===id)await webext.storage.session.set({session:{...session,active:false}});
 });
});
webext.runtime.onMessage.addListener((msg,sender,reply)=>{
 if(sender.id!==webext.runtime.id||sender.tab||!msg||!["get","settings","edit","move","remove","clear","session","export","manifest","structure","clearStructure","expect"].includes(msg.action))return;
 chain=chain.catch(()=>{}).then(async()=>{
  const cache=await loadCache();const {items}=cache;
  const {session}=await webext.storage.session.get("session");
  if(msg.action==="get")return {items,settings:cache.settings,session:session||null,structure:cache.structure||null};
  if(msg.action==="structure"){
   cache.structure=sanitizeStructure(msg.value);
   // Lessons captured before the structure was read are matched by title.
   for(const x of items){const i=matchLesson(cache.structure,null,x.titulo);const ordem=i>=0?cache.structure.aulas[i].ordem:null;
    if(ordem&&!items.some(y=>y!==x&&y.aula===ordem)){x.aula=ordem;x.titulo=cache.structure.aulas[i].titulo;x.modulo=cache.structure.aulas[i].modulo||x.modulo;}else delete x.aula;}
   cache.items=sortByStructure(items);
   if(!cache.settings.course&&cache.structure.curso)cache.settings={...cache.settings,course:cache.structure.curso};
   await saveCache(cache);return {structure:cache.structure};
  }
  if(msg.action==="expect"){
   if(!cache.structure?.aulas.some(a=>a.ordem===msg.value))throw Error("Aula não encontrada na estrutura.");
   await webext.storage.session.set({expect:{ordem:msg.value,at:Date.now()}});return {};
  }
  if(msg.action==="clearStructure"){cache.structure=null;for(const x of items)delete x.aula;await saveCache(cache);return {};}
  if(msg.action==="settings"){
   const v=msg.value||{};
   cache.settings={course:String(v.course||"").slice(0,250),module:String(v.module||"").slice(0,150),auto:v.auto!==false,moduleSelector:String(v.moduleSelector||"").slice(0,500),lessonSelector:String(v.lessonSelector||"").slice(0,500),origin:String(v.origin||"").slice(0,4000),formato:normalizeDownloadFormat(v.formato)};
   await saveCache(cache);return {};
  }
  if(msg.action==="session"){
   const value=msg.value;
   if(value?.active){
    if(!Number.isInteger(value.tabId)||!Array.isArray(value.origins)||!value.origins.includes(value.pageOrigin))throw Error("Sessão inválida.");
    await webext.storage.session.set({session:value,networkRows:[],skippedOrigins:{}});
   }else await webext.storage.session.set({session:value});
   return {};
  }
  if(msg.action==="clear"){cache.items=[];await saveCache(cache);await webext.storage.session.set({networkRows:[],[HEADERS_KEY]:{}});return {};}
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
  if(msg.action==="move"&&[1,-1].includes(msg.delta)&&items[index+msg.delta]){
   [items[index],items[index+msg.delta]]=[items[index+msg.delta],items[index]];
   // Moving by hand means the user's order wins over the course numbering.
   if(Number.isInteger(items[index].aula)&&Number.isInteger(items[index+msg.delta].aula))[items[index].aula,items[index+msg.delta].aula]=[items[index+msg.delta].aula,items[index].aula];
  }
  items.forEach((x,i)=>x.ordem=i+1);
  await saveCache(cache);return {};
 });
 // Do not hold the storage queue while the browser file picker is open.
 chain.then(async result=>{if(result.exportCache)return downloadManifest(result.exportCache,result.format);return result;}).then(result=>reply({ok:true,...result}),error=>reply({ok:false,error:error?.message||"Falha na operação."}));
 return true;
});
