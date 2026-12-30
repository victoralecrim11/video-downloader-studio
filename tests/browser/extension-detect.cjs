// Ponta a ponta da detecção automática: extensão real num Chromium descartável, só com servidores locais e mídia
// gerada pelo FFmpeg. O servidor de mídia exige o Referer do player, como fazem as CDNs.
//   NODE_PATH=<pasta com playwright ou playwright-core> STUDIO_CHROME_BIN=<chromium> node tests/browser/extension-detect.cjs
// STUDIO_SHOTS=<pasta> salva as telas do popup e do download.
const fs=require("node:fs"),os=require("node:os"),path=require("node:path"),http=require("node:http"),assert=require("node:assert/strict");
const {execFileSync}=require("node:child_process");
let chromium;try{({chromium}=require("playwright"));}catch{({chromium}=require("playwright-core"));}
const source=path.join(__dirname,"../../extensions/course-downloader-capture");
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"studio-detect-")),media=path.join(tmp,"media"),ext=path.join(tmp,"ext");
const ffmpeg=(...a)=>execFileSync(process.env.COURSE_STUDIO_TEST_FFMPEG||"ffmpeg",["-v","error","-y",...a],{encoding:"utf8"}).trim();
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
async function until(what,check){for(let i=0;i<75;i++){const v=await check();if(v)return v;await sleep(200);}throw Error("Tempo esgotado: "+what);}
const servers=[];
const listen=fn=>new Promise(r=>{const s=http.createServer(fn);servers.push(s);s.listen(0,"127.0.0.1",()=>r("http://127.0.0.1:"+s.address().port));});
async function run(){
 fs.mkdirSync(media);
 const input=["-f","lavfi","-i","testsrc2=s=640x360:r=30:d=8","-f","lavfi","-i","sine=440:r=44100:d=8"],codec=["-c:v","libx264","-preset","ultrafast","-g","30","-pix_fmt","yuv420p","-c:a","aac"];
 ffmpeg(...input,...codec,"-f","hls","-hls_time","1","-hls_playlist_type","vod",path.join(media,"alta.m3u8"));
 ffmpeg(...input,"-s","320x180",...codec,"-f","hls","-hls_time","1","-hls_playlist_type","vod",path.join(media,"baixa.m3u8"));
 ffmpeg(...input,...codec,"-movflags","+faststart",path.join(media,"direto.mp4"));
 fs.writeFileSync(path.join(media,"master.m3u8"),"#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=640x360\nalta.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=300000,RESOLUTION=320x180\nbaixa.m3u8\n");
 fs.writeFileSync(path.join(media,"drm.m3u8"),'#EXTM3U\n#EXT-X-TARGETDURATION:1\n#EXT-X-KEY:METHOD=SAMPLE-AES,URI="skd://x",KEYFORMAT="com.apple.streamingkeydelivery"\n#EXTINF:1,\nalta0.ts\n#EXT-X-ENDLIST\n');
 let site="",player="",liveStart=0;
 const cdn=await listen((req,res)=>{
  const name=path.basename(new URL(req.url,"http://x").pathname),file=path.join(media,name);
  res.setHeader("Access-Control-Allow-Origin","*");
  if(![site+"/",player+"/"].includes(req.headers.referer)){res.writeHead(403).end();return;}
  if(name==="live.m3u8"){
   // Ao vivo: um trecho novo por segundo, janela de 3.
   liveStart||=Date.now();const n=Math.min(5,Math.floor((Date.now()-liveStart)/1000));
   res.end("#EXTM3U\n#EXT-X-TARGETDURATION:1\n#EXT-X-MEDIA-SEQUENCE:"+n+"\n"+[n,n+1,n+2].map(i=>"#EXTINF:1,\nalta"+i+".ts\n").join(""));return;
  }
  if(name==="preso.mp4"){res.writeHead(200,{"Content-Type":"video/mp4","Content-Length":500000000});res.write(fs.readFileSync(path.join(media,"direto.mp4")).subarray(0,200000));return;}
  if(!fs.existsSync(file)){res.writeHead(404).end();return;}
  const data=fs.readFileSync(file),range=/bytes=(\d+)-(\d*)/.exec(req.headers.range||"");
  if(name.endsWith(".mp4"))res.setHeader("Content-Type","video/mp4");
  if(range){const a=+range[1],b=range[2]?+range[2]:data.length-1;res.writeHead(206,{"Content-Range":`bytes ${a}-${b}/${data.length}`,"Content-Length":b-a+1});res.end(data.subarray(a,b+1));}
  else {res.setHeader("Content-Length",data.length);res.end(data);}
 });
 // Player com service worker que busca a mídia no lugar da página.
 const playerPage=(req,res)=>{
  if(req.url==="/sw.js"){res.setHeader("Content-Type","text/javascript");res.end(`self.addEventListener("install",()=>self.skipWaiting());self.addEventListener("activate",e=>e.waitUntil(clients.claim()));self.addEventListener("fetch",e=>{if(e.request.url.includes("/via/"))e.respondWith(fetch("${cdn}/alta.m3u8",{referrer:"/sw"}));});`);return true;}
  if(req.url!=="/sw")return false;
  res.end('<!doctype html><title>Player</title><script>(async()=>{await navigator.serviceWorker.register("/sw.js");await navigator.serviceWorker.ready;if(!navigator.serviceWorker.controller)await new Promise(r=>navigator.serviceWorker.oncontrollerchange=r);await fetch("/via/x")})()</script>');return true;
 };
 player=await listen((req,res)=>{res.setHeader("Content-Type","text/html; charset=utf-8");if(!playerPage(req,res))res.writeHead(404).end();});
 site=await listen((req,res)=>{
  res.setHeader("Content-Type","text/html; charset=utf-8");res.setHeader("Referrer-Policy","origin");
  const body={"/hls":`<title>Aula 1: Introdução</title><script>(async()=>{for(const f of ["master","alta"])await fetch("${cdn}/"+f+".m3u8")})()</script>`,
   "/mp4":`<title>Vídeo direto</title><video src="${cdn}/direto.mp4" preload="auto" muted autoplay></video>`,
   "/grande":`<title>Vídeo grande</title><video src="${cdn}/preso.mp4" preload="auto" muted autoplay></video>`,"/quadro":`<title>Aula com player</title><iframe src="${player}/sw"></iframe>`,
   "/live":`<title>Transmissão</title><script>fetch("${cdn}/live.m3u8")</script>`,"/drm":`<title>Protegido</title><script>fetch("${cdn}/drm.m3u8")</script>`}[req.url];
  if(req.url==="/lenta"){res.write("<!doctype html><title>Lenta</title>"+`<script>fetch("${cdn}/alta.m3u8")</script>`+" ".repeat(2000));setTimeout(()=>res.end("<p>fim"),900);return;}
  if(playerPage(req,res))return;
  res.end("<!doctype html>"+(body||"<title>Vazia</title>"));
 });
 fs.cpSync(source,ext,{recursive:true});
 // Só na cópia: a permissão que o usuário daria no botão "Ligar detecção automática".
 const manifest=JSON.parse(fs.readFileSync(path.join(ext,"manifest.json")));
 manifest.host_permissions=manifest.optional_host_permissions;delete manifest.optional_host_permissions;
 fs.writeFileSync(path.join(ext,"manifest.json"),JSON.stringify(manifest));
 const context=await chromium.launchPersistentContext(path.join(tmp,"perfil"),{headless:true,env:{...process.env,LC_ALL:"C.UTF-8"},acceptDownloads:true,viewport:{width:1000,height:620},
  ...(process.env.STUDIO_CHROME_BIN?{executablePath:process.env.STUDIO_CHROME_BIN}:{channel:"chromium"}),args:["--disable-extensions-except="+ext,"--load-extension="+ext]});
 try{
  const worker=context.serviceWorkers()[0]||await context.waitForEvent("serviceworker"),id=new URL(worker.url()).host;
  const page=context.pages()[0];
  const tabId=()=>worker.evaluate(async s=>(await chrome.tabs.query({})).find(t=>t.url.startsWith(s))?.id,site);
  const detected=async()=>worker.evaluate(async t=>(await chrome.storage.session.get("detected:"+t))["detected:"+t]?.items||[],await tabId());
  const badge=async()=>worker.evaluate(t=>chrome.action.getBadgeText({tabId:t}),await tabId());
  await page.goto(site+"/hls");await sleep(600);
  assert.equal((await detected()).length,0);console.log("PASS desligada: nada é registrado");
  await worker.evaluate(()=>chrome.storage.local.set({autoDetect:true}));

  // O popup real, aberto numa aba e apontado para a aba do vídeo.
  const popup=async()=>{
   const p=await context.newPage(),errors=[];p.on("pageerror",e=>errors.push(e.message));p.errors=errors;await p.setViewportSize({width:410,height:560});
   const target=await tabId();
   await p.addInitScript(t=>{const query=chrome.tabs.query.bind(chrome.tabs);chrome.tabs.query=async q=>q.active?[await chrome.tabs.get(t)]:query(q);},target);
   await p.goto(`chrome-extension://${id}/popup.html`);await sleep(400);return p;
  };
  const shot=async(p,name)=>{if(process.env.STUDIO_SHOTS)await p.screenshot({path:path.join(process.env.STUDIO_SHOTS,name+".png")});};
  // O download sai pelo navegador de verdade; o arquivo é achado pelo próprio Chromium.
  const download=async(p,button,during)=>{
   const [tab]=await Promise.all([context.waitForEvent("page"),p.getByRole("button",{name:button,exact:true}).click()]);
   const errors=[];tab.on("pageerror",e=>errors.push(e.message));
   if(during)await during(tab);
   await until("download",async()=>/Concluído|cancelado|falh|recusou|não/i.test(await tab.locator("#state").textContent())).catch(async e=>{throw Error(e.message+": "+await tab.locator("#state").textContent()+" "+errors);});
   const text=await tab.locator("#state").textContent();assert.match(text,/^Concluído/);assert.deepEqual(errors,[]);
   const item=await worker.evaluate(async()=>(await chrome.downloads.search({orderBy:["-startTime"],limit:1}))[0]);
   const rules=await worker.evaluate(()=>chrome.declarativeNetRequest.getSessionRules());assert.equal(rules.length,0);
   await shot(tab,"download");await tab.close();return {file:item.filename,text};
  };
  const md5=(file,map)=>ffmpeg("-i",file,"-map","0:"+map,"-f","md5","-");

  await page.goto(site+"/hls");
  await until("HLS",async()=>(await detected()).length===2);
  assert.equal(await badge(),"1");console.log("PASS mestre e qualidade contam como um vídeo só");
  let p=await popup();assert.deepEqual(p.errors,[]);
  assert.equal(await p.locator("#quickItems article").count(),1);
  assert.deepEqual(await p.locator("#quickItems option").allTextContents(),["360p (melhor)","180p"]);await shot(p,"popup");
  let d=await download(p,"Baixar");
  assert.match(path.basename(d.text),/Aula 1 Introdução\.mp4/);
  for(const map of ["v","a"])assert.equal(md5(d.file,map),md5(path.join(media,"alta.m3u8"),map));
  console.log("PASS HLS em MP4, idêntico ao original: "+d.text);
  await p.locator("#quickItems select").selectOption({label:"180p"});d=await download(p,"Baixar");
  assert.equal(md5(d.file,"v"),md5(path.join(media,"baixa.m3u8"),"v"));console.log("PASS qualidade escolhida");await p.close();

  await page.goto(site+"/mp4");await until("MP4",async()=>(await detected()).length===1);
  p=await popup();d=await download(p,"Baixar");
  assert.ok(fs.readFileSync(d.file).equals(fs.readFileSync(path.join(media,"direto.mp4"))));console.log("PASS arquivo direto igual ao do servidor");await p.close();

  // Casos de site real: o MP4 grande não termina de carregar, a página termina depois do vídeo, e o player
  // busca a playlist por um service worker, que não tem aba.
  await page.goto(site+"/grande");await until("MP4 que ainda está carregando",async()=>(await detected()).length===1);console.log("PASS MP4 detectado antes de terminar de carregar");
  await page.goto(site+"/lenta");await sleep(500);assert.equal((await detected()).length,1);console.log("PASS página que termina depois do vídeo não apaga a lista");
  await page.goto(site+"/sw");await until("service worker",async()=>(await detected()).length===1);console.log("PASS playlist pedida por service worker");
  await page.goto(site+"/quadro");await until("service worker do player",async()=>(await detected()).length===1);console.log("PASS service worker de um player incorporado");

  await page.goto(site+"/live");await until("ao vivo",async()=>(await detected())[0]?.live);
  p=await popup();
  d=await download(p,"Gravar",async tab=>{await until("gravação",async()=>/Gravando ao vivo · 0:0[4-9]/.test(await tab.locator("#state").textContent()));await shot(tab,"ao-vivo");await tab.locator("#stop").click();});
  const seconds=Number(execFileSync("ffprobe",["-v","error","-show_entries","format=duration","-of","csv=p=0",d.file],{encoding:"utf8"}));
  assert.ok(seconds>=3.9&&seconds<9,"duração "+seconds);assert.equal(md5(d.file,"v").length,36);console.log("PASS ao vivo parado e salvo: "+seconds+" s");await p.close();

  await page.goto(site+"/drm");await until("DRM",async()=>(await detected())[0]?.drm);
  p=await popup();assert.equal(await p.getByRole("button",{name:"Baixar",exact:true}).count(),0);assert.match(await p.locator("#quickItems").textContent(),/Protegido por DRM/);console.log("PASS DRM só avisa");await p.close();
  await page.goto(site+"/vazia");await until("limpeza",async()=>(await detected()).length===0&&await badge()==="");console.log("PASS lista limpa ao trocar de página");
 }finally{await context.close();}
}
run().catch(e=>{console.error("FAIL",e.stack);process.exitCode=1;}).finally(()=>{for(const s of servers)s.close();fs.rmSync(tmp,{recursive:true,force:true});});
