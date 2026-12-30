// Download tab: writes to the browser's private storage as pieces arrive (memory stays low even in long videos)
// and hands the finished file to the browser's downloads.
const webext=globalThis.browser??globalThis.chrome;
const $=id=>document.getElementById(id);
const jobId=location.hash.slice(1),FILE_PREFIX="download-";
let job=null,controller=null,current=null,running=false,saved=null;
class FileSink{
 async open(name){this.root=await navigator.storage.getDirectory();this.name=name;this.handle=await this.root.getFileHandle(name,{create:true});this.stream=await this.handle.createWritable();this.at=0;return this;}
 async write(bytes){await this.stream.write({type:"write",position:this.at,data:bytes});this.at+=bytes.length;}
 async patch(position,bytes){await this.stream.write({type:"write",position,data:bytes});}
 async restart(){await this.stream.truncate(0);this.at=0;}
 async close(){await this.stream.close();return this.handle.getFile();}
 async discard(){await this.stream.abort().catch(()=>{});await this.root.removeEntry(this.name).catch(()=>{});}
}
// Files left by a tab that was closed in the middle. A download still running holds its lock.
async function cleanLeftovers(){
 const root=await navigator.storage.getDirectory(),names=[];
 for await(const name of root.keys())if(name.startsWith(FILE_PREFIX))names.push(name);
 for(const name of names)await navigator.locks.request(name,{ifAvailable:true},async lock=>{if(lock)await root.removeEntry(name).catch(()=>{});});
}
const megabytes=n=>(n/1e6).toLocaleString("pt-BR",{maximumFractionDigits:n<1e8?1:0})+" MB";
function clock(seconds){const s=Math.max(0,Math.round(seconds)),h=Math.floor(s/3600),m=Math.floor(s%3600/60);return (h?h+":"+String(m).padStart(2,"0"):m)+":"+String(s%60).padStart(2,"0");}
const speed={at:0,bytes:0,value:0};
function show(p){
 const now=performance.now();
 if(now-speed.at<500)return;
 const rate=speed.at?(p.bytes-speed.bytes)/((now-speed.at)/1000):0;
 speed.value=speed.value?speed.value*0.7+rate*0.3:rate;speed.at=now;speed.bytes=p.bytes;
 const fraction=p.live?null:p.total?p.seconds/p.total:p.size?p.bytes/p.size:null,bar=$("bar");
 if(fraction===null)bar.removeAttribute("value");else bar.value=Math.min(1,fraction);
 const parts=p.live?["Gravando ao vivo",clock(p.seconds)]:fraction===null?["Baixando"]:[Math.floor(fraction*100)+"%"];
 parts.push(megabytes(p.bytes),megabytes(Math.max(0,speed.value))+"/s");
 if(fraction>0.02&&fraction<1&&speed.value>0){const left=p.bytes*(1/fraction-1)/speed.value;parts.push("faltam "+clock(left));}
 if(p.lost)parts.push(p.lost+" trecho(s) perdido(s)");
 $("state").textContent=parts.join(" · ");
 document.title=(p.live?"● "+clock(p.seconds):fraction===null?"Baixando":Math.floor(fraction*100)+"%")+" · "+job.title;
 $("stop").hidden=!p.live||current?.stopped;
}
function finishState(text,{retry=false}={}){
 running=false;$("bar").hidden=true;$("stop").hidden=true;$("retry").hidden=!retry;$("cancel").textContent="Fechar";$("state").textContent=text;$("hint").hidden=true;
}
async function save(file,name){
 const url=URL.createObjectURL(file);
 const ask=filename=>webext.downloads.download({url,filename,conflictAction:"uniquify",saveAs:false});
 // A system without support for accents refuses the title: the video is saved with a plain name.
 const id=await ask(name).catch(e=>{if(!/filename/i.test(e.message))throw e;name="video."+name.split(".").pop();return ask(name);});
 await new Promise((resolve,reject)=>{
  const settle=(state,error)=>{
   if(state!=="complete"&&state!=="interrupted")return;
   webext.downloads.onChanged.removeListener(changed);
   if(state==="complete")resolve();else reject(Error("O navegador não salvou o arquivo ("+(error||"interrompido")+"). O vídeo já foi baixado: clique em Tentar de novo para salvar."));
  };
  const changed=d=>{if(d.id===id&&d.state)settle(d.state.current,d.error?.current);};
  webext.downloads.onChanged.addListener(changed);
  // A small file can finish before the listener exists.
  webext.downloads.search({id}).then(([d])=>settle(d?.state,d?.error),reject);
 });
 URL.revokeObjectURL(url);
 return name;
}
async function start(){
 const name=FILE_PREFIX+jobId;
 await navigator.locks.request(name,async()=>{
  const tab=await webext.tabs.getCurrent(),ruleId=1+Math.floor(Math.random()*2e9);
  let sink=null;
  running=true;controller=new AbortController();
  $("retry").hidden=true;$("cancel").textContent="Cancelar";$("hint").hidden=false;$("bar").hidden=false;$("bar").removeAttribute("value");
  try{
   if(!saved){
    speed.at=0;speed.value=0;
    await webext.declarativeNetRequest.updateSessionRules({addRules:[refererRule(ruleId,job.headers,location.hostname,tab.id)]});
    sink=await new FileSink().open(name);
    current=new VideoDownload({fetch:(...a)=>fetch(...a),sink,signal:controller.signal,onProgress:show});
    const extension=job.tipo==="hls"?await current.hls(job.url,job.quality):await current.file(job.url);
    $("state").textContent="Salvando na pasta de downloads...";$("stop").hidden=true;
    saved={file:await sink.close(),name:safeFileName(job.title)+"."+extension,lost:current.progress.lost,extension,sink};
   }
   saved.name=await save(saved.file,saved.name);
   await saved.sink.root.removeEntry(name).catch(()=>{});
   await webext.storage.session.remove("job:"+jobId);
   document.title="Concluído · "+job.title;
   finishState("Concluído: "+saved.name+" ("+megabytes(saved.file.size)+") está na pasta de downloads do navegador."
    +(saved.extension==="ts"?" O vídeo usa um codec antigo e ficou em .ts; o Studio e o VLC abrem.":"")+(saved.lost?" "+saved.lost+" trecho(s) da transmissão não chegaram e ficaram de fora.":""));
  }catch(e){
   if(!saved)await sink?.discard();
   if(controller.signal.aborted){finishState("Download cancelado. Nada foi salvo.",{retry:true});return;}
   document.title="Falhou · "+job.title;
   finishState(e?.name==="QuotaExceededError"?"Não há espaço livre suficiente no disco para este vídeo.":e?.message||"O download falhou.",{retry:true});
  }finally{await webext.declarativeNetRequest.updateSessionRules({removeRuleIds:[ruleId]}).catch(()=>{});}
 });
}
$("cancel").onclick=()=>{if(running)controller.abort(new DOMException("Cancelado","AbortError"));else window.close();};
$("stop").onclick=()=>{$("stop").hidden=true;$("state").textContent="Encerrando a gravação...";current?.stop();};
$("retry").onclick=()=>start();
window.addEventListener("beforeunload",e=>{if(running)e.preventDefault();});
(async()=>{
 job=(await webext.storage.session.get("job:"+jobId))["job:"+jobId];
 if(!job){$("title").textContent="Download encerrado";finishState("Volte à página do vídeo e clique em Baixar de novo.");return;}
 $("title").textContent=job.title;document.title=job.title;
 await cleanLeftovers().catch(()=>{});
 await start();
})().catch(e=>finishState(e.message));
