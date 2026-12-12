// Manually registered origins (player / CDN). Each entry is added only by an explicit user action in the
// options page, together with the browser's own permission prompt for that single origin.
const ORIGINS_KEY="allowedOriginsV1",MAX_ORIGINS=50;
function normalizeOrigin(raw){
 let text=String(raw||"").trim();
 // Convenience: "media.exemplo.com" means https://media.exemplo.com.
 if(text&&!text.includes("://")&&/^[a-z0-9.\-\[\]:]+$/i.test(text))text="https://"+text;
 if(!text)throw Error("Informe uma origem, por exemplo https://media.exemplo.com.");
 if(/[*\s]/.test(text))throw Error("Use uma origem exata, sem curingas (*) ou espaços.");
 let url;try{url=new URL(text);}catch{throw Error("Origem inválida. Use o formato https://servidor.exemplo.com.");}
 if(!/^https?:$/.test(url.protocol))throw Error("Somente origens http:// ou https:// são aceitas.");
 if(url.username||url.password)throw Error("A origem não pode conter usuário ou senha.");
 if(url.search||url.hash||(url.pathname&&url.pathname!=="/"))throw Error("Informe só o protocolo, o servidor e a porta, sem caminho ou parâmetros.");
 const host=url.hostname;
 if(!host||host.endsWith(".")||(!host.includes(".")&&host!=="localhost"&&!host.startsWith("[")))throw Error("Informe um servidor completo, como media.exemplo.com.");
 return url.origin;
}
function originPattern(origin){return origin+"/*";}
async function loadOrigins(storage){
 const data=await storage.get(ORIGINS_KEY);
 const list=Array.isArray(data[ORIGINS_KEY])?data[ORIGINS_KEY]:[];
 const clean=[];for(const o of list){try{const n=normalizeOrigin(o);if(!clean.includes(n))clean.push(n);}catch{}}
 return clean.slice(0,MAX_ORIGINS);
}
async function saveOrigins(storage,list){await storage.set({[ORIGINS_KEY]:list.slice(0,MAX_ORIGINS)});}
// Adds only after the browser confirms the permission for this exact origin. The permission request runs
// first, before any other await, so it stays inside the user's click as Chrome requires.
async function registerOrigin(api,raw){
 const origin=normalizeOrigin(raw);
 const granted=await api.permissions.request({origins:[originPattern(origin)]});
 if(!granted)throw Error("O navegador não concedeu permissão para "+origin+". Nada foi cadastrado.");
 const list=await loadOrigins(api.storage.local);
 if(list.includes(origin))return origin;
 if(list.length>=MAX_ORIGINS)throw Error("Limite de "+MAX_ORIGINS+" origens cadastradas. Remova alguma antes de adicionar.");
 list.push(origin);await saveOrigins(api.storage.local,list);
 return origin;
}
// Removes the entry and returns the browser permission, unless keepPermission (the page of an active session).
async function unregisterOrigin(api,origin,keepPermission=false){
 const list=(await loadOrigins(api.storage.local)).filter(o=>o!==origin);
 await saveOrigins(api.storage.local,list);
 if(!keepPermission)await api.permissions.remove({origins:[originPattern(origin)]}).catch(()=>false);
 return list;
}
if(typeof module!=="undefined")module.exports={normalizeOrigin,originPattern,loadOrigins,saveOrigins,registerOrigin,unregisterOrigin,ORIGINS_KEY,MAX_ORIGINS};
