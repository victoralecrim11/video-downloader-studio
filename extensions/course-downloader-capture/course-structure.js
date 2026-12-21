// Course structure: modules, lesson titles and lesson page links read from the course page, so each
// captured playlist lands on the right lesson (guided capture). Nothing here reads video URLs or tokens.

// Injected into the main frame of the tab. Must stay self-contained (no outside references).
// Sources, in order: JSON embedded in the page, the Next.js App Router payload (self.__next_f), JSON
// responses the page already requested (re-read with GET, same credentials, no extra headers) and links.
async function readCoursePage(options){
 const MAX_JSON=5000000,MAX_TOTAL=16000000,MAX_LINKS=3000,MAX_API=40;
 const clean=t=>String(t||"").replace(/\s+/g," ").trim().slice(0,250);
 const json=[];let total=0;
 const stats={jsonScripts:0,rscChunks:0,apiTried:0,apiJson:0,links:0};
 function keep(text){if(typeof text!=="string"||text.length<20||text.length>MAX_JSON||total+text.length>MAX_TOTAL)return false;total+=text.length;json.push(text);return true;}
 for(const s of document.querySelectorAll('script#__NEXT_DATA__,script[type="application/json"],script[type="application/ld+json"]'))if(keep(s.textContent||""))stats.jsonScripts++;
 let rsc="";
 for(const s of document.scripts){
  const text=s.textContent||"";if(!text.includes("__next_f"))continue;
  for(const m of text.matchAll(/self\.__next_f\.push\(\[1,("(?:[^"\\]|\\.)*")\]\)/g)){try{rsc+=JSON.parse(m[1]);stats.rscChunks++;}catch{}}
 }
 // Flight payload lines look like `1a:{...}` or `2:["$","div",...]`; keep the JSON ones.
 for(const line of rsc.split("\n")){const i=line.indexOf(":");const body=i>0&&i<8?line.slice(i+1):"";if(/^[\[{]/.test(body))keep(body);}
 if(options?.api!==false){
  const seen=new Set();
  const entries=performance.getEntriesByType("resource").filter(e=>["fetch","xmlhttprequest"].includes(e.initiatorType)).reverse();
  for(const e of entries){
   if(seen.size>=MAX_API)break;
   let url;try{url=new URL(e.name);}catch{continue;}
   if(!/^https?:$/.test(url.protocol)||seen.has(url.href)||/\.(m3u8|mpd|ts|m4s|mp4|js|css|png|jpe?g|gif|svg|webp|woff2?)$/i.test(url.pathname)||/analytics|collect|track|sentry|hotjar|segment|clarity|google|facebook|doubleclick/i.test(url.hostname+url.pathname))continue;
   seen.add(url.href);stats.apiTried++;
   try{
    const ctrl=new AbortController();const timer=setTimeout(()=>ctrl.abort(),8000);
    const r=await fetch(url.href,{credentials:"include",signal:ctrl.signal,headers:{accept:"application/json"}});
    clearTimeout(timer);
    if(r.ok&&/json/i.test(r.headers.get("content-type")||"")&&keep(await r.text()))stats.apiJson++;
   }catch{}
  }
 }
 const headingSelector=options?.moduleSelector||"h2,h3,h4,h5,h6,summary,[role=heading],button,strong";
 // Lesson rows are never module titles (row lists made of buttons would otherwise name each other).
 let rowSet=new Set();
 function moduleOf(anchor){
  let node=anchor.parentElement;
  for(let depth=0;node&&node!==document.body&&depth<10;depth++,node=node.parentElement){
   for(const h of node.querySelectorAll(headingSelector)){
    if(h.contains(anchor)||anchor.contains(h)||[...rowSet].some(r=>r.contains(h)||h.contains(r)))continue;
    // Only headings placed before the link inside this container.
    if(!(h.compareDocumentPosition(anchor)&Node.DOCUMENT_POSITION_FOLLOWING))continue;
    // First line only, without durations or "8 aulas" counters.
    const text=clean(String(h.innerText||h.textContent||"").split("\n").map(t=>t.trim()).find(t=>/[A-Za-zÀ-ÿ]{2}/.test(t)&&!/^\d+\s+aulas?\b/i.test(t))?.replace(/(?<![\d:])\d{1,2}:\d{2}(?::\d{2})?(?![\d:])/g,""));
    if(text)return text.slice(0,150);
   }
  }
  return "";
 }
 let anchors=[];
 try{
  anchors=options?.lessonSelector?[...document.querySelectorAll(options.lessonSelector)].map(n=>n.matches("a[href]")?n:n.querySelector("a[href]")).filter(Boolean):[...document.querySelectorAll("a[href]")];
 }catch{throw Error("Seletor CSS dos links das aulas inválido.");}
 const links=[];
 for(const a of anchors){
  if(links.length>=MAX_LINKS)break;
  let url;try{url=new URL(a.getAttribute("href"),document.baseURI);}catch{continue;}
  if(url.origin!==location.origin)continue;
  links.push({href:url.origin+url.pathname+url.search,text:clean(a.textContent||a.getAttribute("title")||a.getAttribute("aria-label")),module:moduleOf(a)});
 }
 stats.links=links.length;
 // Lesson rows that are not links (buttons/divs) but show a duration, like "Aula X 00:20:31".
 const DURATION=/^\d{1,2}:\d{2}(:\d{2})?$/;
 const groups=new Map();
 for(const el of document.body.querySelectorAll("*")){
  if(el.children.length||!DURATION.test((el.textContent||"").trim()))continue;
  let row=el.parentElement;
  for(let d=0;row&&row!==document.body&&d<6;d++,row=row.parentElement){
   const lines=(row.innerText||"").split("\n").map(t=>t.trim()).filter(t=>t&&!DURATION.test(t));
   if(lines.some(t=>/[A-Za-zÀ-ÿ]{3}/.test(t)))break;
  }
  if(!row||row===document.body||!row.parentElement)continue;
  const list=groups.get(row.parentElement)||[];if(!list.includes(row))list.push(row);groups.set(row.parentElement,list);
 }
 const best=[...groups.values()].sort((a,b)=>b.length-a.length)[0]||[];
 rowSet=new Set(best.length>=2?best:[]);
 const rows=best.length>=2?best.slice(0,MAX_LINKS).map(row=>{
  const lines=(row.innerText||"").replace(/(?<![\d:])\d{1,2}:\d{2}(?::\d{2})?(?![\d:])/g,"\n").split("\n").map(t=>t.trim()).filter(Boolean);
  const a=row.closest("a[href]")||row.querySelector("a[href]");
  let href="";if(a){try{const u=new URL(a.getAttribute("href"),document.baseURI);if(u.origin===location.origin)href=u.origin+u.pathname+u.search;}catch{}}
  return {text:clean(lines.sort((x,y)=>y.length-x.length)[0]),href,module:moduleOf(row)};
 }):[];
 stats.rows=rows.length;
 // Player iframes (other origins) are offered as origins to authorize; never their URLs or tokens.
 const frameOrigins=[...new Set([...document.querySelectorAll("iframe[src]")].map(f=>{try{const u=new URL(f.getAttribute("src"),document.baseURI);return /^https?:$/.test(u.protocol)&&u.origin!==location.origin?u.origin:"";}catch{return "";}}).filter(Boolean))].slice(0,10);
 return {frameOrigins,url:location.href,title:clean(document.title),heading:clean(document.querySelector("h1")?.textContent),json,links,rows,visible:(document.body.innerText||"").slice(0,400000),custom:!!options?.lessonSelector,stats};
}

const STRUCTURE_LIMIT=2000;
// Players whose playlists come from a CDN host per customer: authorize the CDN family too.
const PLAYER_MEDIA_ORIGINS={
 "https://iframe.mediadelivery.net":["https://*.b-cdn.net","https://*.mediadelivery.net"],
 "https://player.mediadelivery.net":["https://*.b-cdn.net","https://*.mediadelivery.net"],
 "https://player.vimeo.com":["https://*.vimeocdn.com"]
};
function playerOrigins(frameOrigins){
 const out=[];
 for(const o of frameOrigins||[]){if(!/^https?:\/\/[^/]+$/.test(o))continue;out.push(o,...(PLAYER_MEDIA_ORIGINS[o]||[]));}
 return [...new Set(out)];
}
const TITLE_KEYS=["title","titulo","name","nome","label","heading"];
const LINK_KEYS=["url","href","link","path","permalink","pageUrl","lessonUrl"];
const ID_KEYS=["slug","id","uuid","lessonId","code"];
function titleOf(o){for(const k of TITLE_KEYS)if(typeof o?.[k]==="string"&&o[k].trim())return o[k].replace(/\s+/g," ").trim();return "";}
function idsOf(o){
 const ids=[];
 for(const k of ID_KEYS){const v=o?.[k];if((typeof v==="string"&&v.trim().length>=3)||(Number.isInteger(v)&&v>99))ids.push(String(v).trim());}
 return ids;
}
function linkOf(o){for(const k of LINK_KEYS)if(typeof o?.[k]==="string"&&o[k].trim()&&!/^(javascript|data):/i.test(o[k].trim()))return o[k].trim();return "";}
function isLessonLike(o){return !!o&&typeof o==="object"&&!Array.isArray(o)&&!!titleOf(o)&&(idsOf(o).length>0||!!linkOf(o));}
function lessonArrays(o){
 const found=[];
 if(!o||typeof o!=="object"||Array.isArray(o))return found;
 for(const [key,value] of Object.entries(o)){
  if(!Array.isArray(value)||!value.length)continue;
  const lessons=value.filter(isLessonLike);
  if(lessons.length&&lessons.length>=value.length*0.6)found.push({key,lessons});
 }
 return found;
}
const CHILD_HINT=/lesson|aula|video|class|item|content|children|step|unit|episod/i;
function modulesFromArray(array){
 // Array of modules: each element has a title and an array of lessons.
 const modules=[];
 for(const m of array){
  const children=lessonArrays(m).sort((a,b)=>(CHILD_HINT.test(b.key)-CHILD_HINT.test(a.key))||b.lessons.length-a.lessons.length)[0];
  if(!titleOf(m)||!children)continue;
  modules.push({titulo:titleOf(m),aulas:children.lessons});
 }
 return modules.length>=array.length*0.6?modules:null;
}
function jsonCandidates(root){
 const candidates=[];const seen=new Set();let visited=0;
 (function walk(node,parent,depth){
  if(!node||typeof node!=="object"||depth>40||seen.has(node)||++visited>200000)return;
  seen.add(node);
  if(Array.isArray(node)&&node.length){
   const modules=node.length>=1?modulesFromArray(node):null;
   if(modules){
    const count=modules.reduce((n,m)=>n+m.aulas.length,0);
    candidates.push({count,modules,curso:titleOf(parent),nested:true});
   }
   const flat=node.filter(isLessonLike);
   if(flat.length>=3&&flat.length>=node.length*0.8)candidates.push({count:flat.length,modules:[{titulo:"",aulas:flat}],curso:titleOf(parent),nested:false});
  }
  for(const value of Array.isArray(node)?node:Object.values(node))walk(value,Array.isArray(node)?parent:node,depth+1);
 })(root,null,0);
 return candidates;
}
function titleKey(t){return normalizeTitle(t).slice(0,20).trim();}
// When the visible page text is known, a JSON list only counts if at least two of its lesson titles are
// on screen; this drops site-wide lists (banners, menus, plans) that also look like lessons.
function pickJsonStructure(texts,visible){
 let best=null;
 const screen=typeof visible==="string"&&visible?" "+normalizeTitle(visible)+" ":null;
 for(const text of texts||[]){
  let root;try{root=JSON.parse(text);}catch{continue;}
  for(const c of jsonCandidates(root)){
   const seen=screen?c.modules.reduce((n,m)=>n+m.aulas.filter(a=>{const k=titleKey(titleOf(a));return k.length>=4&&screen.includes(" "+k);}).length,0):0;
   // A module tree with one visible title (the open lesson) is still accepted; flat lists need two.
   if(screen?seen<(c.nested&&c.modules.length>1?1:2):c.count<3)continue;
   // A module tree wins over a flat list unless the flat list is clearly bigger.
   const score=(screen?seen*1000:0)+c.count*(c.nested&&c.modules.length>1?1.25:1);
   if(!best||score>best.score)best={...c,score};
  }
 }
 return best;
}
function pathOf(href){try{const u=new URL(href);return u.origin+u.pathname.replace(/\/+$/,"");}catch{return "";}}
function linkPattern(href){try{const u=new URL(href);const parts=u.pathname.replace(/\/+$/,"").split("/");parts[parts.length-1]="*";return u.origin+parts.join("/");}catch{return "";}}
function resolveLink(raw,pageUrl,links,ids){
 if(raw){try{const u=new URL(raw,pageUrl);if(/^https?:$/.test(u.protocol)&&u.origin===new URL(pageUrl).origin)return u.origin+u.pathname+u.search;}catch{}}
 for(const id of ids){
  const hit=links.find(l=>{try{return new URL(l.href).pathname.split("/").includes(id);}catch{return false;}});
  if(hit)return hit.href;
 }
 return "";
}
function domStructure(raw){
 const unique=[];const seen=new Set();
 for(const l of raw.links||[]){const key=pathOf(l.href);if(!key||seen.has(key))continue;seen.add(key);unique.push(l);}
 let chosen=unique;
 if(!raw.custom){
  // Lesson links usually share one path template (/curso/x/aula/*); take the biggest group.
  const groups=new Map();
  for(const l of unique){const p=linkPattern(l.href);if(!groups.has(p))groups.set(p,[]);groups.get(p).push(l);}
  chosen=[...groups.values()].sort((a,b)=>b.length-a.length)[0]||[];
 }
 if(chosen.length<(raw.custom?1:3))return null;
 return {source:"pagina",curso:"",aulas:chosen.map(l=>({titulo:l.text,modulo:l.module||"",link:l.href,ids:[]}))};
}
function buildCourseStructure(raw){
 if(!raw||typeof raw!=="object")throw Error("Não foi possível ler a página.");
 let result=null;
 const best=raw.custom?null:pickJsonStructure(raw.json,raw.visible);
 if(best){
  const aulas=[];
  for(const m of best.modules)for(const a of m.aulas)aulas.push({titulo:titleOf(a),modulo:m.titulo,link:resolveLink(linkOf(a),raw.url,raw.links||[],idsOf(a)),ids:idsOf(a)});
  result={source:"json",curso:best.curso||"",aulas};
 }
 if(!result&&!raw.custom&&(raw.rows||[]).length>=2)result={source:"lista",curso:"",aulas:raw.rows.map(r=>({titulo:r.text,modulo:r.module||"",link:r.href||"",ids:[]}))};
 result??=domStructure(raw);
 if(!result||!result.aulas.length){
  const st=raw.stats||{};
  throw Error("Não encontrei a lista de aulas nesta página. Abra uma aula com a lista lateral de aulas aberta e tente de novo, ou informe o seletor CSS dos links das aulas. Diagnóstico: "+(st.jsonScripts??0)+" JSON na página, "+(st.rscChunks??0)+" blocos Next.js, "+(st.apiJson??0)+"/"+(st.apiTried??0)+" respostas JSON relidas, "+(st.rows??0)+" linhas com duração, "+(st.links??0)+" links.");
 }
 const aulas=result.aulas.slice(0,STRUCTURE_LIMIT).map((a,i)=>({ordem:i+1,titulo:(a.titulo||"Aula "+(i+1)).slice(0,250),modulo:(a.modulo||"").slice(0,150),link:a.link||"",ids:(a.ids||[]).slice(0,4).map(x=>x.slice(0,200))}));
 return {source:result.source,curso:(result.curso||"").slice(0,250),pagina:pathOf(raw.url),aulas,limitada:result.aulas.length>STRUCTURE_LIMIT};
}
// Checks a structure received from the popup before it is stored.
function sanitizeStructure(value){
 if(!value||!Array.isArray(value.aulas)||!value.aulas.length)throw Error("Estrutura vazia.");
 const str=(v,n)=>String(v??"").slice(0,n);
 const aulas=value.aulas.slice(0,STRUCTURE_LIMIT).map((a,i)=>{
  let link=str(a?.link,4000);try{if(link&&!/^https?:$/.test(new URL(link).protocol))link="";}catch{link="";}
  return {ordem:i+1,titulo:str(a?.titulo,250).trim()||"Aula "+(i+1),modulo:str(a?.modulo,150).trim(),link,ids:Array.isArray(a?.ids)?a.ids.slice(0,4).map(x=>str(x,200)):[]};
 });
 return {source:["json","lista"].includes(value.source)?value.source:"pagina",curso:str(value.curso,250).trim(),pagina:str(value.pagina,4000),aulas,limitada:!!value.limitada};
}
function normalizeTitle(t){return String(t||"").normalize("NFD").replace(/[\u0300-\u036f]/g,"").toLowerCase().replace(/[^a-z0-9]+/g," ").trim();}
// Finds the lesson open in the tab: same page link, then a unique id/slug in the path, then the title.
function matchLesson(structure,tabUrl,pageTitle){
 const aulas=structure?.aulas||[];
 if(!aulas.length)return -1;
 const here=pathOf(tabUrl);
 if(here){
  const exact=aulas.findIndex(a=>a.link&&pathOf(a.link)===here);
  if(exact>=0)return exact;
  let segments=[];try{segments=new URL(tabUrl).pathname.split("/").filter(Boolean);}catch{}
  const byId=aulas.map((a,i)=>a.ids.some(id=>segments.includes(id))?i:-1).filter(i=>i>=0);
  if(byId.length===1)return byId[0];
 }
 const title=normalizeTitle(pageTitle);
 if(title){
  const byTitle=aulas.map((a,i)=>normalizeTitle(a.titulo)===title?i:-1).filter(i=>i>=0);
  if(byTitle.length===1)return byTitle[0];
 }
 return -1;
}
// Same playlist with a refreshed token: only the query string changed.
function sameMediaPath(a,b){try{const x=new URL(a),y=new URL(b);return x.origin===y.origin&&x.pathname===y.pathname;}catch{return false;}}
function structureProgress(structure,items){
 const captured=new Set((items||[]).map(x=>x.aula).filter(Number.isInteger));
 const aulas=structure?.aulas||[];
 const pending=aulas.filter(a=>!captured.has(a.ordem));
 return {total:aulas.length,modules:new Set(aulas.map(a=>a.modulo).filter(Boolean)).size,captured:aulas.length-pending.length,pending};
}
// Items matched to the structure follow the course order; the rest keep their order at the end.
function sortByStructure(items){
 const matched=items.filter(x=>Number.isInteger(x.aula)).sort((a,b)=>a.aula-b.aula);
 const rest=items.filter(x=>!Number.isInteger(x.aula));
 const next=[...matched,...rest];next.forEach((x,i)=>x.ordem=i+1);
 return next;
}
if(typeof module!=="undefined")module.exports={playerOrigins,readCoursePage,buildCourseStructure,sanitizeStructure,matchLesson,sameMediaPath,structureProgress,sortByStructure,normalizeTitle};

// Injected: clicks the lesson row whose text matches the title (lists without links). Self-contained.
function clickLessonRow(title){
 const norm=t=>String(t||"").normalize("NFD").replace(/[\u0300-\u036f]/g,"").toLowerCase().replace(/[^a-z0-9]+/g," ").trim();
 const want=norm(title);if(!want)return false;
 let best=null;
 for(const el of document.body.querySelectorAll("a,button,[role=button],[role=link],li,div")){
  const text=norm(el.innerText);if(!text.includes(want.slice(0,40)))continue;
  if(!best||el.innerText.length<best.innerText.length)best=el;
 }
 if(!best)return false;
 (best.closest("a,button,[role=button],[role=link]")||best).click();
 return true;
}
if(typeof module!=="undefined")module.exports.clickLessonRow=clickLessonRow;
