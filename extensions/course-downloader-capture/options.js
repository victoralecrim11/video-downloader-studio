const webext = globalThis.browser ?? globalThis.chrome;
const $=id=>document.getElementById(id);
function say(text){$("originStatus").textContent=text;}
async function render(){
 const list=await loadOrigins(webext.storage.local);
 const {session}=await webext.storage.session.get("session").catch(()=>({}));
 const root=$("originList");root.replaceChildren();
 if(!list.length){const li=document.createElement("li");li.textContent="Nenhuma origem cadastrada.";root.append(li);return;}
 for(const origin of list){
  const granted=await webext.permissions.contains({origins:[originPattern(origin)]});
  const li=document.createElement("li"),info=document.createElement("div"),name=document.createElement("strong"),state=document.createElement("div");
  name.textContent=origin;state.className="state"+(granted?"":" pending");
  state.textContent=granted?"Permissão concedida":"Permissão pendente: clique em Conceder para pedir ao navegador";
  info.append(name,state);
  const actions=document.createElement("div");actions.className="row-actions";
  if(!granted){
   const grant=document.createElement("button");grant.textContent="Conceder";
   grant.onclick=async()=>{try{const ok=await webext.permissions.request({origins:[originPattern(origin)]});say(ok?"Permissão concedida para "+origin+".":"O navegador não concedeu a permissão.");}catch(e){say(e.message);}await render();};
   actions.append(grant);
  }
  const remove=document.createElement("button");remove.textContent="Remover";remove.className="danger";
  remove.onclick=async()=>{
   try{
    // The page origin of an active capture keeps its grant; any other grant goes back to the browser.
    const pageOfSession=Boolean(session?.active&&session.pageOrigin===origin);
    await unregisterOrigin(webext,origin,pageOfSession);
    say("Origem removida: "+origin+"."+(pageOfSession?" A permissão continua porque é a página da captura ativa; pause a captura para liberá-la.":" A permissão do navegador foi devolvida."));
   }catch(e){say(e.message);}
   await render();
  };
  actions.append(remove);
  li.append(info,actions);root.append(li);
 }
}
$("originForm").addEventListener("submit",async event=>{
 event.preventDefault();
 // The permission request must run inside this user gesture.
 try{const origin=await registerOrigin(webext,$("newOrigin").value);$("newOrigin").value="";say("Origem cadastrada com permissão: "+origin+".");}
 catch(e){say(e.message);}
 await render();
});
webext.storage.onChanged.addListener((changes,area)=>{if(area==="local"&&changes[ORIGINS_KEY])render().catch(e=>say(e.message));});
render().catch(e=>say(e.message));
