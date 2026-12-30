// Popup: videos detected in the open tab, with quality, direct download and hand-off to the Studio.
const ALL_SITES=["https://*/*","http://*/*"];
let quickTab=null,quickItems=[];
const quickMessage=t=>{$("quickStatus").textContent=t;};
const isYouTube=url=>/^https:\/\/([a-z]+\.)?(youtube\.com|youtu\.be)\//i.test(url||"");
function clock(seconds){const s=Math.round(seconds),h=Math.floor(s/3600),m=Math.floor(s%3600/60);return (h?h+":"+String(m).padStart(2,"0"):m)+":"+String(s%60).padStart(2,"0");}
function sizeText(bytes){return bytes>=1e9?(bytes/1e9).toFixed(1).replace(".",",")+" GB":Math.max(1,Math.round(bytes/1e6))+" MB";}
function describe(x){
 const parts=[x.live?"Ao vivo":mediaLabel(x.tipo)];
 if(x.duration)parts.push(clock(x.duration));
 if(x.size)parts.push(sizeText(x.size));
 try{parts.push(new URL(x.url).hostname);}catch{}
 return parts.join(" · ");
}
function quickTitle(x,i,all){
 const title=(x.title||"Vídeo").slice(0,250),same=all.filter(y=>y.title===x.title);
 return same.length>1?title+" ("+(same.indexOf(x)+1)+")":title;
}
async function loadQuick(){
 [quickTab]=await webext.tabs.query({active:true,currentWindow:true});
 const {autoDetect=false}=await webext.storage.local.get("autoDetect");
 const on=autoDetect&&await webext.permissions.contains({origins:ALL_SITES});
 const key="detected:"+quickTab?.id;
 quickItems=on?visibleDetected((await webext.storage.session.get(key))[key]?.items):[];
 $("quickOff").hidden=on;$("quickOn").hidden=!on;
 renderQuick();
}
function renderQuick(){
 const root=$("quickItems");root.replaceChildren();
 $("quickEmpty").textContent=quickItems.length?"":isYouTube(quickTab?.url)?"A extensão não baixa do YouTube. Copie o link do vídeo e cole na aba YouTube e sites do Studio.":"Nenhum vídeo detectado ainda. Recarregue a página e dê play no vídeo.";
 quickItems.forEach((x,i)=>{
  const title=quickTitle(x,i,quickItems),a=document.createElement("article"),name=document.createElement("b"),info=document.createElement("small");
  name.textContent=title;info.textContent=describe(x);a.append(name,info);
  if(x.drm){const note=document.createElement("small");note.textContent="Protegido por DRM: não pode ser baixado.";a.append(note);root.append(a);return;}
  let quality=null;
  if((x.qualities||[]).length>1){
   quality=document.createElement("select");quality.ariaLabel="Qualidade de "+title;
   const labels=x.qualities.map(q=>q.label);
   x.qualities.forEach((q,n)=>{const o=document.createElement("option");o.value=q.url;o.textContent=q.label+(labels.filter(l=>l===q.label).length>1&&q.bandwidth?" ("+Math.round(q.bandwidth/1000)+" kbps)":"")+(n?"":" (melhor)");quality.append(o);});
   a.append(quality);
  }
  const row=document.createElement("div");row.className="actions";
  const button=(text,run)=>{const b=document.createElement("button");b.textContent=text;b.onclick=()=>{Promise.resolve(run()).catch(e=>quickMessage(e.message));};row.append(b);return b;};
  if(x.tipo==="pagina"){const note=document.createElement("small");note.textContent="Este player só abre no Studio: envie, ou copie o link e cole na aba YouTube e sites.";a.append(note);}
  // The Studio joins DASH with FFmpeg; the browser alone cannot.
  if(x.tipo!=="dash"&&x.tipo!=="pagina")button(x.live?"Gravar":x.tipo==="audio"?"Baixar áudio":"Baixar",()=>startDownload(x,title,quality?.value||null)).className="primary";
  button("Enviar ao Studio",()=>sendToStudio(x,title));
  button("Copiar link",async()=>{await navigator.clipboard.writeText(x.url);quickMessage("Link copiado.");});
  a.append(row);root.append(a);
 });
}
async function startDownload(x,title,quality){
 const id=crypto.randomUUID();
 await webext.storage.session.set({["job:"+id]:{url:x.url,tipo:x.tipo,title,quality,headers:x.headers||null,page:x.page||""}});
 await webext.tabs.create({url:webext.runtime.getURL("download.html")+"#"+id,...(Number.isInteger(quickTab?.index)?{index:quickTab.index+1}:{})});
}
async function sendToStudio(x,title){
 const aula={ordem:1,titulo:title,modulo:null,url:x.url,duracao:x.duration?clock(x.duration).padStart(8,"00:00:00"):null,...(isYouTube(x.url)?{}:{tipo:x.tipo}),...(x.headers?{cabecalhos:x.headers}:{})};
 let result;
 try{result=await webext.runtime.sendNativeMessage("com.coursestudio.capture",{type:"import",manifest:{curso:title,modulo:null,formato:x.tipo==="audio"?"m4a":"mp4",aulas:[aula]}});}
 catch{throw Error("O Studio não respondeu. Registre a conexão (veja o guia da extensão) ou use Copiar link.");}
 if(!result?.ok)throw Error(result?.error||"O Studio não aceitou o vídeo.");
 quickMessage("Enviado. No Studio, abra a Biblioteca e clique em Ver lista recebida.");
}
$("quickEnable").onclick=()=>{
 // Saved before the browser's question, because the question closes this popup.
 const saved=webext.storage.local.set({autoDetect:true});
 webext.permissions.request({origins:ALL_SITES}).then(async granted=>{
  await saved;
  if(!granted){await webext.storage.local.set({autoDetect:false});quickMessage("Sem a permissão, a detecção automática fica desligada.");}
  await loadQuick();
  if(granted)quickMessage("Detecção ligada. Recarregue a página do vídeo e dê play.");
 }).catch(e=>quickMessage(e.message));
};
$("quickDisable").onclick=async()=>{
 try{
  await webext.storage.local.set({autoDetect:false});
  await webext.permissions.remove({origins:ALL_SITES}).catch(()=>false);
  await loadQuick();quickMessage("Detecção desligada e permissão devolvida.");
 }catch(e){quickMessage(e.message);}
};
$("quickReload").onclick=()=>{if(quickTab)webext.tabs.reload(quickTab.id).catch(e=>quickMessage(e.message));};
webext.storage.onChanged.addListener((changes,area)=>{
 if(area==="session"&&changes["detected:"+quickTab?.id]&&document.activeElement?.tagName!=="SELECT")loadQuick().catch(e=>quickMessage(e.message));
});
loadQuick().catch(e=>quickMessage(e.message));
$("version").textContent=webext.runtime.getManifest?.().version||"";
// A course capture in progress stays in view.
webext.storage.session.get("session").then(({session:s})=>{if(s?.active)$("course-capture").open=true;});
