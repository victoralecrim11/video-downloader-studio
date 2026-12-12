// Integration fixture: only synthetic HTTP on loopback, in disposable browser profiles.
// No existing browser profile, cookies, user media, external URLs or production permission changes.
const puppeteer=require(process.env.STUDIO_PUPPETEER_MODULE||"puppeteer");
const fs=require("node:fs"),os=require("node:os"),path=require("node:path"),http=require("node:http"),assert=require("node:assert/strict");
const source=path.resolve(process.argv[2]||path.join(__dirname,"../../extensions/course-downloader-capture"));
const tmp=fs.mkdtempSync(path.join(os.tmpdir(),"studio-three-origin-"));
const servers=[];
const listen=async(host,fn)=>{
 const s=http.createServer(fn);servers.push(s);
 await new Promise((resolve,reject)=>{s.once("error",reject);s.listen(0,host,resolve);});
 return "http://"+host+":"+s.address().port;
};
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
async function run(){
 const media=await listen("127.0.0.3",(req,res)=>{
  res.setHeader("Access-Control-Allow-Origin","*");res.setHeader("Cache-Control","no-store");
  if(req.url!=="/fixture.m3u8"){res.writeHead(404);res.end();return;}
  res.setHeader("Content-Type","application/vnd.apple.mpegurl");
  res.end("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:1\n#EXT-X-ENDLIST\n");
 });
 const player=await listen("127.0.0.2",(req,res)=>{
  res.setHeader("Content-Type","text/html");res.end("<title>Player sintético</title><h1>Player local</h1>");
 });
 const main=await listen("127.0.0.1",(req,res)=>{
  res.setHeader("Content-Type","text/html");res.end('<title>Curso sintético</title><h1>Aula local</h1><iframe src="'+player+'"></iframe>');
 });
 async function scenario(name,grantMedia,scopeMedia,expected){
  const root=path.join(tmp,name);fs.mkdirSync(root);
  for(const n of ["manifest.json","worker.js","network-diagnostics.js","media-types.js","origins.js","options.html","options.js","popup.html","popup.js","style.css","diagnostics.js","frame-diagnostics.js","session-status.js"])
   fs.copyFileSync(path.join(source,n),path.join(root,n));
  const m=JSON.parse(fs.readFileSync(path.join(root,"manifest.json")));
  m.name="Synthetic loopback fixture "+name;
  m.host_permissions=["http://127.0.0.1/*","http://127.0.0.2/*",...(grantMedia?["http://127.0.0.3/*"]:[])];
  delete m.optional_host_permissions;
  fs.writeFileSync(path.join(root,"manifest.json"),JSON.stringify(m));
  let browser;
  try{
   browser=await puppeteer.launch({
    ...(process.env.STUDIO_CHROME_BIN?{executablePath:process.env.STUDIO_CHROME_BIN}:{}),
    headless:true,enableExtensions:[root],userDataDir:path.join(tmp,"profile-"+name),
    args:["--no-first-run","--no-default-browser-check"]
   });
   const target=await browser.waitForTarget(t=>t.type()==="service_worker"&&t.url().startsWith("chrome-extension://"),{timeout:15000});
   const sw=await target.worker(),page=await browser.newPage();await page.goto(main);
   // Set the synthetic session only inside the disposable fixture profile.
   await sw.evaluate(async({main,player,media,scopeMedia})=>{
    const tab=(await chrome.tabs.query({})).find(t=>t.url===main+"/");
    if(!tab)throw Error("Missing fixture tab");
    await chrome.storage.session.set({session:{active:true,tabId:tab.id,pageOrigin:main,origins:[main,player,...(scopeMedia?[media]:[])],auto:false,module:"Teste"},networkRows:[]});
   },{main,player,media,scopeMedia});
   const fetchFixture=async()=>{
    const f=page.frames().find(f=>f.url().startsWith(player));assert.ok(f);
    const status=await f.evaluate(async u=>(await fetch(u,{cache:"no-store"})).status,media+"/fixture.m3u8");
    assert.equal(status,200);
   };
   const read=()=>sw.evaluate(async()=>({
    count:(await chrome.storage.local.get("captureCacheV2")).captureCacheV2?.items?.length||0,
    rows:(await chrome.storage.session.get("networkRows")).networkRows||[]
   }));
   await fetchFixture();
   if(expected){for(let i=0;i<40;i++){if((await read()).count===1)break;await sleep(100);}}
   else await sleep(1200);
   let result=await read();assert.equal(result.count,expected);
   if(expected){
    assert.ok(result.rows.some(r=>r.outcome==="Registrada"));
    await page.reload();await fetchFixture();
    for(let i=0;i<40;i++){if((await read()).rows.some(r=>r.outcome==="Duplicada"))break;await sleep(100);}
    result=await read();assert.equal(result.count,1);assert.ok(result.rows.some(r=>r.outcome==="Duplicada"));
   }else assert.equal(result.rows.length,0);
   console.log("PASS",name,"count="+result.count,"outcomes="+result.rows.map(r=>r.outcome).join(","));
  }finally{if(browser)await browser.close();}
 }
 await scenario("full_local_grants",true,true,1);
 await scenario("no_media_grant",false,true,0);
 await scenario("outside_session_scope",true,false,0);
}
run().catch(e=>{console.error("FAIL",e.stack);process.exitCode=1;})
 .finally(()=>{for(const s of servers)s.close();fs.rmSync(tmp,{recursive:true,force:true});});
