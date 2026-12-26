const webext = globalThis.browser ?? globalThis.chrome;
const $=id=>document.getElementById(id);
let items=[],session=null,settings={},structure=null,statusRevision=0,lastActiveHere=false,registered=[];
function message(t){$("status").textContent=t;}
async function refresh(){
 const data=await request("get");
 items=data.items||[];session=data.session||null;settings=data.settings||{};structure=data.structure||null;
}
async function saveSettings(){settings={course:$("course").value.trim(),module:$("module").value.trim(),auto:$("auto").checked,moduleSelector:$("moduleSelector").value.trim(),lessonSelector:$("lessonSelector").value.trim(),origin:$("origin").value.trim(),formato:normalizeDownloadFormat($("formato").value)};await request("settings",{value:settings});}
async function refreshRegistered(){
 registered=await loadOrigins(webext.storage.local);
 $("registered").textContent="Origens cadastradas nas configurações: "+(registered.length?registered.join(", "):"nenhuma")+". Elas entram no escopo quando você inicia nesta aba.";
}
// Wildcard CDN entries (https://*.b-cdn.net) stay as typed: the URL parser would turn "*" into "%2A".
const WILDCARD_ORIGIN=/^https?:\/\/\*\.[a-z0-9.-]+\.[a-z]{2,}$/i;
function originEntry(raw){const t=String(raw||"").trim().replace(/\/+$/,"");return WILDCARD_ORIGIN.test(t)?t.toLowerCase():httpOrigin(t);}
function sessionOrigins(pageOrigin){
 const origins=[pageOrigin,...registered];
 for(const raw of $("origin").value.split(/[;,\s]+/).filter(Boolean)){const extra=originEntry(raw);if(!extra)throw Error("Origem inválida: "+raw);origins.push(extra);}
 return [...new Set(origins)];
}
function render(){
 const root=$("items");root.replaceChildren();
 let module=null;
 items.forEach((x,i)=>{
  if(x.modulo!==module){module=x.modulo;const h=document.createElement("h3");h.textContent=module||"Sem módulo definido";root.append(h);}
  const a=document.createElement("article");
  const c=document.createElement("input");c.type="checkbox";c.checked=x.selected!==false;c.onchange=()=>edit(x.url,"selected",c.checked);a.append(c,document.createTextNode(" "+String(Number.isInteger(x.aula)?x.aula:i+1).padStart(3,"0")+" · "+mediaLabel(x.tipo)+(structure&&!Number.isInteger(x.aula)?" · fora da estrutura":"")));
  for(const [key,label] of [["titulo","Título"],["modulo","Módulo"]]){const l=document.createElement("label");l.textContent=label;const input=document.createElement("input");input.value=x[key]||"";input.onchange=()=>edit(x.url,key,input.value.trim());l.append(input);a.append(l);}
  for(const [label,delta] of [["↑",-1],["↓",1]]){const b=document.createElement("button");b.textContent=label;b.disabled=i+delta<0||i+delta>=items.length;b.onclick=()=>move(x.url,delta);a.append(b);}
  const b=document.createElement("button");b.textContent="Remover";b.onclick=()=>remove(x.url);a.append(b);root.append(a);
 });

 renderStructure();
 updatePermissionStatus().catch(()=>{$("permissionState").textContent="Não foi possível verificar as permissões.";});
}
async function updatePermissionStatus(restoreAuthorization=false){
 const revision=++statusRevision;
 const [tab]=await webext.tabs.query({active:true,currentWindow:true});
 const origin=httpOrigin(tab?.url);
 if(!origin){
  if(revision!==statusRevision)return;
  $("captureState").textContent="Nenhuma sessão nesta aba · "+items.length+" playlists salvas.";
  $("permissionState").textContent="Abra uma página HTTP(S).";$("scope").textContent="";$("networkState").textContent="";
  return;
 }
 const additional=[...new Set([...registered,...$("origin").value.split(/[;,\s]+/).filter(Boolean).map(originEntry).filter(Boolean)])];
 const requested=[...new Set([origin,...additional])];
 const checks=await Promise.all(requested.map(async o=>({origin:o,granted:await webext.permissions.contains({origins:[o+"/*"]})})));
 const {session:current,networkRows=[],skippedOrigins={}}=await webext.storage.session.get(["session","networkRows","skippedOrigins"]);
 if(revision!==statusRevision)return;
 const state=sessionStatus(current,tab,origin,checks,networkRows);
 if(restoreAuthorization||(!state.activeHere&&lastActiveHere))$("authorized").checked=state.activeHere;
 lastActiveHere=state.activeHere;
 $("captureState").textContent=(state.activeHere?"Monitoramento ativo nesta aba":current?.active?"Monitoramento ativo em outra aba":"Monitoramento pausado")+" · "+items.length+" playlists salvas.";
 $("scope").textContent="Página: "+origin+"\nOrigens adicionais informadas ou cadastradas (player ou servidor de mídia): "+(additional.join(", ")||"nenhuma")+"\nEscopo da sessão nesta aba: "+(state.activeHere?current.origins.join(", "):"nenhum");
 $("permissionState").textContent=state.pending.length?"Permissões pendentes nas origens informadas: "+state.pending.join(", "):"Permissões concedidas somente para as origens informadas; isso não confirma acesso a todos os servidores de mídia.";
 if(state.activeHere&&state.outside.length)$("permissionState").textContent+=" Origens informadas fora do escopo atual: "+state.outside.join(", ")+". Revise e confirme a sessão novamente.";
 $("networkState").textContent=state.activeHere?(state.count?state.count+" evento(s) M3U8 nas linhas de diagnóstico disponíveis.":"Nenhum evento M3U8 observável nesta sessão. Isso não significa ausência de vídeo; eventos anteriores, cache ou permissões insuficientes podem limitar a observação."):"A inspeção de origens não inicia o monitoramento.";
 const skipped=Object.keys(skippedOrigins);
 if(state.activeHere&&skipped.length)$("networkState").textContent+=" "+skippedNote(skippedOrigins);
}
// Playlists that the monitored tab loaded from origins outside the session: only origins and counts are kept.
function skippedNote(skippedOrigins){
 const list=Object.entries(skippedOrigins).map(([o,n])=>o+" ("+n+")").join(", ");
 return "Playlists vistas fora das origens autorizadas: "+list+". Adicione essas origens no campo de origens e clique Iniciar nesta aba de novo.";
}
async function request(action,fields={}){const result=await webext.runtime.sendMessage({action,...fields});if(!result?.ok)throw Error(result?.error||"Não foi possível alterar a lista.");return result;}
async function mutate(action,fields={}){await request(action,fields);await refresh();}
async function edit(url,key,value){try{await mutate("edit",{url,key,value});}catch(e){message(e.message);}}
async function move(url,delta){try{await mutate("move",{url,delta});render();}catch(e){message(e.message);}}
async function remove(url){try{await mutate("remove",{url});render();}catch(e){message(e.message);}}
async function start(){
 if(!$("authorized").checked)throw Error("Confirme a autorização.");
 const [tab]=await webext.tabs.query({active:true,currentWindow:true});if(!tab?.url)throw Error("Abra uma página HTTP(S).");const page=new URL(tab.url);
 if(!/^https?:$/.test(page.protocol))throw Error("Abra uma página HTTP(S).");
 const origins=sessionOrigins(page.origin);
 const granted=await webext.permissions.request({origins:origins.map(o=>o+"/*")});if(!granted)throw Error("Permissão não concedida.");
 await saveSettings();await mutate("session",{value:{active:true,tabId:tab.id,pageOrigin:page.origin,origins,module:settings.module,auto:settings.auto,moduleSelector:settings.moduleSelector}});render();message("Monitoramento iniciado nesta aba para as origens confirmadas.");
}
async function stop(){await refresh();if(session)await mutate("session",{value:{...session,active:false}});$("authorized").checked=false;await refresh();render();}
async function manifest(){await saveSettings();return (await request("manifest")).manifest;}
function bind(id,fn){$(id).onclick=()=>{try{Promise.resolve(fn()).catch(e=>message(e.message));}catch(e){message(e.message);}};}
$("authorized").addEventListener("change",async()=>{if($("authorized").checked)return;try{const [tab]=await webext.tabs.query({active:true,currentWindow:true});const {session:current}=await webext.storage.session.get("session");if(current?.active&&current.tabId===tab?.id&&current.pageOrigin===httpOrigin(tab.url))await stop();}catch(e){message(e.message);}});
bind("start",start);bind("stop",stop);bind("clear",async()=>{if(confirm("Limpar os registros salvos?")){await mutate("clear");render();}});
async function exportList(format){
 await saveSettings();await refresh();
 if(!items.some(x=>x.selected!==false))throw Error(structure?"Nenhuma aula capturada ainda: o "+format.toUpperCase()+" precisa do link do vídeo de cada aula, e a estrutura lida só tem os títulos. Dê play em cada aula com o monitoramento ativo, ou use Capturar curso pelo navegador no Studio.":"Nenhuma playlist capturada ainda. Inicie o monitoramento nesta aba e dê play no vídeo antes de exportar.");
 await request("export",{format});
 message(format.toUpperCase()+" encaminhado aos downloads do navegador. Confira a conclusão no histórico de downloads.");
}
bind("txt",()=>exportList("txt"));bind("json",()=>exportList("json"));
bind("send",async()=>{const result=await webext.runtime.sendNativeMessage("com.coursestudio.capture",{type:"import",manifest:await manifest()});if(!result?.ok)throw Error(result?.error||"Host não aceitou a lista. Exporte JSON.");message("Lista enviada. Abra a aba Extensão do Studio e atualize a caixa de entrada.");});
for(const f of DOWNLOAD_FORMATS){const o=document.createElement("option");o.value=f.id;o.textContent=f.label;$("formato").append(o);}
(async()=>{await refresh();await refreshRegistered();for(const k of ["course","module","origin","moduleSelector","lessonSelector"])$(k).value=settings[k]||"";$("formato").value=normalizeDownloadFormat(settings.formato);$("auto").checked=settings.auto!==false;render();await updatePermissionStatus(true);})().catch(e=>message(e.message));
for(const k of ["course","module","origin","moduleSelector","lessonSelector","auto","formato"])$(k).addEventListener("change",()=>saveSettings().then(updatePermissionStatus).catch(e=>message(e.message)));
bind("options",()=>webext.runtime.openOptionsPage());

$("ping").onclick=async()=>{
 const status=$("connection");
 status.textContent="Testando host...";
 try{
  const r=await webext.runtime.sendNativeMessage("com.coursestudio.capture",{type:"ping"});
  status.textContent=r?.ok&&r.protocol===1?"Studio conectado (protocolo 1).":"Host sem suporte a teste de conexão. Atualize o Studio.";
 }catch(e){status.textContent="Falha de conexão: "+e.message;}
};
webext.storage.onChanged.addListener((changes,area)=>{
 if(area==="local"&&changes[ORIGINS_KEY])refreshRegistered().then(updatePermissionStatus).catch(e=>message(e.message));
 if(area==="session"&&(changes.networkRows||changes.skippedOrigins))updatePermissionStatus().catch(e=>message(e.message));
 if(!((area==="local"&&changes.captureCacheV2)||(area==="session"&&changes.session)))return;
 if(document.activeElement && $("items").contains(document.activeElement))return;
 refresh().then(render).catch(e=>message(e.message));
});
bind("inspect",async()=>{
 if(!$("authorized").checked)throw Error("Confirme a autorização antes de inspecionar.");
 const [tab]=await webext.tabs.query({active:true,currentWindow:true});
 if(!tab?.url||!/^https?:/.test(tab.url))throw Error("Abra uma página HTTP(S).");
 const page=new URL(tab.url);
 const results=await webext.scripting.executeScript({target:{tabId:tab.id,frameIds:[0]},func:inspectMediaOrigins});
 const limited=true;
 const found=new Map();
 let playlists=0,dash=0,blobs=0,frames=0;
 for(const {result} of results){
  if(!result)continue;
  playlists+=result.playlists;dash+=result.dash||0;blobs+=result.blobs;frames+=result.frames;
  for(const item of result.origins){
   const kinds=found.get(item.origin)||new Set();item.kinds.forEach(k=>kinds.add(k));found.set(item.origin,kinds);
  }
 }
 const root=$("diagnostics");root.replaceChildren();
 const summary=document.createElement("small");
 summary.textContent="Inspeção: "+playlists+" referência(s) M3U8/HLS, "+dash+" MPD/DASH, "+frames+" iframe(s), "+blobs+" blob(s). Apenas origens, sem capturar URLs. "+(limited?"Inspeção do documento principal. Use o inventário avançado para verificar frames separadamente. ":"")+"As referências podem ser duplicadas ou antigas.";
 root.append(summary);
 const existing=new Set($("origin").value.split(/[;,\s]+/).filter(Boolean));
 for(const [origin,kinds] of found){
  if(origin===page.origin)continue;
  const box=document.createElement("label"),check=document.createElement("input");check.type="checkbox";
  check.checked=existing.has(origin);
  box.append(check,document.createTextNode(" "+origin+" ("+[...kinds].join(", ")+")"));
  check.onchange=()=>{if(check.checked)existing.add(origin);else existing.delete(origin);$("origin").value=[...existing].join("; ");saveSettings().then(updatePermissionStatus).catch(e=>message(e.message));message("Origem selecionada. Clique Iniciar nesta aba para confirmar as permissões e atualizar a sessão.");};
  root.append(box);
 }
 if(![...found.keys()].some(o=>o!==page.origin)){
  const note=document.createElement("small");note.textContent="Nenhuma origem adicional visível. O player pode estar em um frame sem permissão ou a referência não estar disponível.";root.append(note);
 }
 message("Diagnóstico concluído. Selecione somente as origens autorizadas e clique Iniciar nesta aba. Nenhuma permissão foi concedida automaticamente.");
});
function diagnosticLine(root, text) {
 const line=document.createElement("p");line.className="diagnostic-line";line.textContent=text;root.append(line);
}
async function renderNetwork(){
 const {session:activeSession,networkRows=[],skippedOrigins={}}=await webext.storage.session.get(["session","networkRows","skippedOrigins"]);
 const [tab]=await webext.tabs.query({active:true,currentWindow:true});
 const root=$("networkRows");root.replaceChildren();
 diagnosticLine(root,"Rede observável — apenas origens e contagens");
 if(!activeSession?.active||activeSession.tabId!==tab?.id||httpOrigin(tab.url)!==activeSession.pageOrigin){
  diagnosticLine(root,"Nenhuma sessão ativa nesta aba. A inspeção de origens não inicia o monitoramento.");return;
 }
 if(!networkRows.length)diagnosticLine(root,"Nenhum evento M3U8 observável registrado nesta sessão. A inspeção de frames não equivale a um evento de rede.");
 else {
  const totals=summarizeOutcomes(networkRows);
  diagnosticLine(root,"Eventos nas linhas disponíveis: "+totals.total+" | Registrados: "+totals.saved+" | Ignorados: "+totals.ignored+" | Falhas ao salvar: "+totals.failed+" | Anteriores: "+totals.legacy);
 }
 if(Object.keys(skippedOrigins).length)diagnosticLine(root,skippedNote(skippedOrigins));
 for(const row of networkRows){
  diagnosticLine(root,"Frame "+(row.frameId??"não informado")+" | "+(row.initiator||"Iniciador não informado")+" → "+row.destination+" | "+row.outcome+" | "+row.count+" evento(s)"+(row.cached?" | cache informado":""));
 }
}
bind("refreshNetwork",renderNetwork);
$("advanced").addEventListener("toggle",()=>{if($("advanced").open)renderNetwork().catch(e=>message(e.message));});
$("frameInventory").onclick=async()=>{
 try{
  if(!$("authorized").checked)throw Error("Confirme a autorização antes de inspecionar.");
  // Request in the user gesture; navigation access is optional and does not grant host access.
  const granted=await webext.permissions.request({permissions:["webNavigation"]});
  const [tab]=await webext.tabs.query({active:true,currentWindow:true});
  const approved=[...registered,...$("origin").value.split(/[;,\s]+/).filter(Boolean)];
  const report=await inspectFrameInventory(webext,tab,approved,inspectMediaOrigins);
  const root=$("frameRows");root.replaceChildren();
  diagnosticLine(root,"Inventário da aba: "+report.frames.length+" frame(s)"+(report.limited||!granted?" — inventário limitado":"")+(report.truncated?" — limitado a 60":""));
  for(const frame of report.frames){
   diagnosticLine(root,"Frame "+frame.frameId+(frame.parentFrameId>=0?" (pai "+frame.parentFrameId+")":" — principal")+" | "+(frame.origin||"origem indisponível")+" | "+frame.state);
   if(frame.result){
    diagnosticLine(root,"Referências: "+frame.result.playlists+" M3U8/HLS, "+(frame.result.dash||0)+" MPD/DASH, "+frame.result.blobs+" blob(s), "+frame.result.frames+" iframe(s).");
    for(const item of frame.result.origins)diagnosticLine(root,item.origin+" ("+item.kinds.join(", ")+")");
   }
  }
  await renderNetwork();
  message("Inventário concluído. Nenhuma permissão de origem foi concedida automaticamente.");
 }catch(e){message("Diagnóstico indisponível: "+e.message);}
};
function renderStructure(){
 if(!structure){$("structureState").textContent="Nenhuma estrutura lida.";return;}
 const p=structureProgress(structure,items);
 const next=p.pending[0];
 $("structureState").textContent="Estrutura: "+p.total+" aula(s)"+(p.modules?" em "+p.modules+" módulo(s)":"")+" ("+({json:"dados da página",lista:"lista de aulas da página"}[structure.source]||"links da página")+(structure.limitada?", limitada às primeiras":"")+") · "+p.captured+" capturada(s) · "+(next?"próxima pendente: "+String(next.ordem).padStart(3,"0")+" "+next.titulo:"todas capturadas")+".";
}
bind("readStructure",async()=>{
 if(!$("authorized").checked)throw Error("Confirme a autorização antes de ler a estrutura.");
 const [tab]=await webext.tabs.query({active:true,currentWindow:true});
 if(!tab?.url||!/^https?:/.test(tab.url))throw Error("Abra a página do curso (HTTP/HTTPS).");
 await saveSettings();
 const [result]=await webext.scripting.executeScript({target:{tabId:tab.id,frameIds:[0]},args:[{lessonSelector:settings.lessonSelector||"",moduleSelector:settings.moduleSelector||""}],func:readCoursePage});
 if(!result?.result)throw Error("Não foi possível ler a página. Recarregue a aba e tente de novo.");
 const built=buildCourseStructure(result.result);
 // The video usually comes from a player iframe and its CDN; add them to this tab's origins so
 // "Iniciar nesta aba" asks for those permissions too (nothing is granted here).
 const players=playerOrigins(result.result.frameOrigins);
 const current=$("origin").value.split(/[;,\s]+/).filter(Boolean);
 const added=players.filter(o=>!current.includes(o)&&!registered.includes(o));
 if(added.length){$("origin").value=[...current,...added].join("; ");await saveSettings();}
 await request("structure",{value:built});
 await refresh();
 if(settings.course)$("course").value=settings.course;
 render();
 const p=structureProgress(structure,items);
 const first=structure.aulas[0],last=structure.aulas[structure.aulas.length-1];
 const {session:running}=await webext.storage.session.get("session");
 const runningHere=running?.active&&running.tabId===tab.id;
 const playerNote=added.length?" Origens do player adicionadas: "+added.join(", ")+"."+(runningHere?" O monitoramento já estava ativo sem elas: clique Iniciar nesta aba de novo para incluí-las e depois dê play na aula.":" Clique Iniciar nesta aba para autorizá-las e depois dê play na aula."):"";
 message("Estrutura lida: "+p.total+" aula(s)"+(p.modules?" em "+p.modules+" módulo(s)":"")+", de \""+first.titulo+"\" até \""+last.titulo+"\". Se não for a lista de aulas do curso, abra uma aula com a lista lateral aberta ou informe o seletor CSS dos links e leia de novo."+playerNote);
});
bind("nextLesson",async()=>{
 if(!structure)throw Error("Leia a estrutura do curso primeiro.");
 const next=structureProgress(structure,items).pending[0];
 if(!next)throw Error("Todas as aulas já foram capturadas.");
 const [tab]=await webext.tabs.query({active:true,currentWindow:true});
 if(!tab?.url||(structure.pagina&&httpOrigin(tab.url)!==httpOrigin(structure.pagina)))throw Error("Abra esta extensão na aba do curso.");
 // The next playlist seen in this tab belongs to this lesson when the page itself does not say which one is open.
 await request("expect",{value:next.ordem});
 if(next.link&&httpOrigin(next.link)===httpOrigin(tab.url))await webext.tabs.update(tab.id,{url:next.link});
 else{
  const [clicked]=await webext.scripting.executeScript({target:{tabId:tab.id,frameIds:[0]},args:[next.titulo],func:clickLessonRow});
  if(!clicked?.result)throw Error("Não achei \""+next.titulo+"\" na lista da página. Clique nela manualmente; o próximo vídeo capturado vai para essa aula.");
 }
 message("Abrindo "+String(next.ordem).padStart(3,"0")+" "+next.titulo+". Reproduza o vídeo para capturar.");
});
bind("clearStructure",async()=>{if(confirm("Limpar a estrutura do curso? As aulas capturadas continuam na lista.")){await mutate("clearStructure");render();message("Estrutura removida.");}});
