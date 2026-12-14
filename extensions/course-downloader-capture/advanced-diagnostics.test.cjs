const {test}=require("node:test");
const assert=require("node:assert/strict");
const {inspectFrameInventory}=require("./frame-diagnostics.js");
const {summarizeObservedRequest}=require("./network-diagnostics.js");
const tab={id:17,url:"https://course.example.test/lesson?private=secret"};
function fixture(inventory=true) {
 const inspected=[];
 const api={
  permissions:{contains:async p=>p.permissions?inventory:p.origins[0]==="https://player.example.test/*"},
  webNavigation:{getAllFrames:async()=>[
   {frameId:0,parentFrameId:-1,url:tab.url},
   {frameId:1,parentFrameId:0,url:"https://player.example.test/embed?token=secret"},
   {frameId:2,parentFrameId:1,url:"https://media.example.test/player"},
   {frameId:3,parentFrameId:0,url:"https://other.example.test/frame"},
   {frameId:4,parentFrameId:0,url:"about:blank"}
  ]},
  scripting:{executeScript:async ({target})=>{const frameId=target.frameIds[0];inspected.push(frameId);return [{frameId,result:{origins:[],playlists:0,blobs:0,frames:0}}];}}
 };
 return {api,inspected};
}
test("inventory respects consent and browser permissions independently per frame",async()=>{
 const {api,inspected}=fixture();
 const report=await inspectFrameInventory(api,tab,["https://player.example.test","https://media.example.test"],()=>{});
 assert.deepEqual(inspected,[0,1]);
 assert.equal(report.frames[2].state,"Sem permissão do navegador");
 assert.equal(report.frames[3].state,"Fora das origens selecionadas");
 assert.equal(report.frames[4].origin,null);
 assert.equal(report.limited,false);
 assert.ok(!JSON.stringify(report).includes("secret"));
});
test("optional navigation denial falls back to main document",async()=>{
 const {api,inspected}=fixture(false);
 const report=await inspectFrameInventory(api,tab,[],()=>{});
 assert.equal(report.limited,true);assert.deepEqual(inspected,[0]);assert.equal(report.frames.length,1);
});
test("a failed frame injection does not abort diagnostics for other frames",async()=>{
 const {api,inspected}=fixture();
 const original=api.scripting.executeScript;
 api.scripting.executeScript=async args=>{if(args.target.frameIds[0]===1)throw Error("Denied");return original(args);};
 const report=await inspectFrameInventory(api,tab,["https://player.example.test"],()=>{});
 assert.equal(report.frames[0].state,"Inspecionado");assert.match(report.frames[1].state,/indisponível/);
});
test("network aggregates only approved requests associated with the monitored tab",()=>{
 const session={active:true,tabId:17,origins:["https://player.example.test","https://media.example.test"]};
 const details={tabId:17,frameId:2,initiator:"https://player.example.test",url:"https://media.example.test/test.m3u8?token=secret",fromCache:true};
 let rows=summarizeObservedRequest([],details,session,"https://media.example.test","Observada");
 rows=summarizeObservedRequest(rows,details,session,"https://media.example.test","Observada");
 assert.equal(rows[0].count,2);assert.equal(rows[0].frameId,2);assert.equal(rows[0].cached,true);
 assert.ok(!JSON.stringify(rows).includes("secret"));
 for(const tabId of [-1,18])assert.equal(summarizeObservedRequest(rows,{...details,tabId},session,"https://media.example.test","Observada"),rows);
 assert.equal(summarizeObservedRequest(rows,{...details,initiator:"https://other.example.test"},session,"https://media.example.test","Observada"),rows);
 assert.equal(summarizeObservedRequest(rows,details,{...session,active:false},"https://media.example.test","Observada"),rows);
 for(let frameId=3;frameId<60;frameId++)rows=summarizeObservedRequest(rows,{...details,frameId},session,"https://media.example.test","Observada");
 assert.equal(rows.length,40);
});

test("origin discovery identifies HLS, DASH, iframe and media origins without leaking URLs",()=>{
 const fs=require("node:fs"),vm=require("node:vm"),path=require("node:path");
 const script=fs.readFileSync(path.join(__dirname,"diagnostics.js"),"utf8");
 const nodes=[
  {tagName:"IFRAME",currentSrc:"",getAttribute:()=>"https://player.test/embed?secret=abc"},
  {tagName:"VIDEO",currentSrc:"blob:https://course.test/id",getAttribute:()=>null},
  {tagName:"SOURCE",currentSrc:"",getAttribute:()=>"https://assets.test/movie.mp4?token=x"}
 ];
 const context=vm.createContext({URL,document:{baseURI:"https://course.test/a",querySelectorAll:()=>nodes},performance:{getEntriesByType:()=>[
  {name:"https://cdn.test/master.m3u8?token=secret"},
  {name:"https://cdn.test/manifest.mpd?token=secret"},
  {name:"https://metrics.test/beacon"},
  {name:"https://cdn.test/chunk.m4s"}
 ]}});
 vm.runInContext(script,context);
 const result=vm.runInContext("inspectMediaOrigins()",context);
 assert.equal(result.playlists,1);assert.equal(result.dash,1);
 assert.equal(result.blobs,1);assert.equal(result.frames,1);
 assert.deepEqual([...result.origins.map(x=>x.origin)].sort(),["https://assets.test","https://cdn.test","https://player.test"]);
 assert.deepEqual([...result.origins.find(x=>x.origin==="https://cdn.test").kinds].sort(),["M3U8/HLS","MPD/DASH"]);
 assert.ok(!JSON.stringify(result).includes("secret"));
 assert.ok(!JSON.stringify(result).includes("metrics.test"));
});
