// Downloads one detected video in the browser: HLS (recorded or live) becomes an MP4; a direct file is saved as it is.
// Nothing here depends on the page, so the tests run it in Node.
const wait=(ms,signal)=>new Promise((resolve,reject)=>{
 if(signal?.aborted)return reject(signal.reason);
 const stop=()=>{clearTimeout(timer);reject(signal.reason);};
 const timer=setTimeout(()=>{signal?.removeEventListener("abort",stop);resolve();},ms);
 signal?.addEventListener("abort",stop,{once:true});
});
class HttpError extends Error{constructor(status){super(status===401||status===403||status===404||status===410
 ?"O servidor recusou o vídeo (HTTP "+status+"). O link pode ter expirado: recarregue a página do vídeo, dê play e tente de novo."
 :"O servidor respondeu com erro (HTTP "+status+").");this.status=status;}}
class VideoDownload{
 // options: {fetch, signal, sink, onProgress, parallel, retryDelay}
 constructor(options){
  Object.assign(this,{parallel:6,retryDelay:1000,onProgress(){}},options);
  this.stopped=false;this.keys=new Map();
  this.progress={bytes:0,seconds:0,total:0,size:0,live:false,lost:0};
 }
 // Live: ends the recording and keeps what was received.
 stop(){this.stopped=true;this.wake?.();}
 report(change){Object.assign(this.progress,change);this.onProgress(this.progress);}
 async request(url,range,read){
  for(let attempt=0;;attempt++){
   this.signal?.throwIfAborted();
   try{
    const limit=AbortSignal.timeout(60000);
    const response=await this.fetch(url,{credentials:"include",cache:"no-store",headers:range?{Range:"bytes="+range.start+"-"+(range.start+range.length-1)}:{},signal:this.signal?AbortSignal.any([this.signal,limit]):limit});
    if(!response.ok)throw new HttpError(response.status);
    return await read(response);
   }catch(e){
    this.signal?.throwIfAborted();
    const refused=e instanceof HttpError&&e.status>=400&&e.status<500&&e.status!==408&&e.status!==429;
    if(attempt>=(refused?1:4)){if(e instanceof HttpError)throw e;throw Error("A conexão com o servidor do vídeo falhou. Verifique a internet e tente de novo.");}
    await wait(this.retryDelay*2**attempt,this.signal);
   }
  }
 }
 async bytes(url,range){
  return this.request(url,range,async response=>{
   let data=new Uint8Array(await response.arrayBuffer());
   // A server that ignores Range sends the whole file.
   if(range&&response.status===200&&data.length>range.length)data=data.subarray(range.start,range.start+range.length);
   this.report({bytes:this.progress.bytes+data.length});
   return data;
  });
 }
 async playlist(url){
  return this.request(url,null,async response=>parseHls(await response.text(),response.url||url));
 }
 async decrypt(data,key,sequence){
  if(!key)return data;
  let raw=this.keys.get(key.url);
  if(!raw){raw=this.bytes(key.url).then(b=>{if(b.length!==16)throw Error("A chave do vídeo não foi liberada pelo servidor.");return crypto.subtle.importKey("raw",b,"AES-CBC",false,["decrypt"]);});this.keys.set(key.url,raw);raw.catch(()=>this.keys.delete(key.url));}
  const iv=new Uint8Array(16);
  if(key.iv){const hex=key.iv.replace(/^0x/i,"").padStart(32,"0");for(let i=0;i<16;i++)iv[i]=parseInt(hex.substr(i*2,2),16);}
  else new DataView(iv.buffer).setUint32(12,sequence);
  const imported=await raw;
  try{return new Uint8Array(await crypto.subtle.decrypt({name:"AES-CBC",iv},imported,data));}
  catch{throw Error("Não foi possível abrir um trecho do vídeo (chave ou arquivo inválido).");}
 }
 // Segments in order; in a live stream keeps asking the playlist for the new ones until stop().
 async *segments(url,first){
  let list=first,last=-1;
  if(list.live&&list.segments.length>3)list={...list,segments:list.segments.slice(-3)};
  for(;;){
   for(const s of list.segments){
    if(s.seq<=last)continue;
    if(last>=0&&s.seq>last+1)this.report({lost:this.progress.lost+s.seq-last-1});
    last=s.seq;yield s;
    if(this.stopped)return;
   }
   if(!list.live||this.stopped)return;
   await new Promise((resolve,reject)=>{this.wakes??=new Set();const done=()=>{this.wakes.delete(done);resolve();};this.wakes.add(done);this.wake=()=>{for(const w of [...this.wakes])w();};wait(Math.max(1,list.target/2)*this.retryDelay,this.signal).then(done,reject);});
   if(this.stopped)return;
   list=await this.playlist(url);
   if(list.drm)throw Error(PROTECTED_MESSAGE);
   // The server restarted the numbering: carry on from what it offers now.
   if(list.segments.length&&list.segments[list.segments.length-1].seq<last-10)last=list.segments[0].seq-1;
  }
 }
 // Downloads ahead (a few at a time) and hands the segments over in order.
 async *ordered(url,list,parallel){
  const queue=[],source=this.segments(url,list),maps=new Map();let pending=null,ended=false,failure=null;
  const load=async s=>{
   let map=null;
   if(s.map){
    const id=s.map.url+"|"+(s.map.range?.start??"");
    if(!maps.has(id))maps.set(id,this.bytes(s.map.url,s.map.range).then(b=>s.map.key?.iv?this.decrypt(b,s.map.key,0):b));
    map=await maps.get(id);
   }
   return {segment:s,map,data:await this.decrypt(await this.bytes(s.url,s.range),s.key,s.seq)};
  };
  const pull=()=>pending??=source.next().then(r=>{if(r.done)ended=true;else{const job=load(r.value);job.catch(()=>{});queue.push(job);}},e=>{failure=e;ended=true;}).finally(()=>{pending=null;});
  while(true){
   while(!ended&&queue.length<parallel){
    const step=pull();
    if(queue.length){const arrived=await Promise.race([step.then(()=>true),queue[0].then(()=>false,()=>false)]);if(!arrived)break;}
    else await step;
   }
   if(!queue.length){if(failure)throw failure;if(ended)return;continue;}
   const job=queue.shift();
   try{yield await job;}
   catch(e){
    this.signal?.throwIfAborted();
    // A lost piece of a live stream is not coming back; in a recorded video it would be a silent hole.
    if(!list.live)throw e;
    this.report({lost:this.progress.lost+1});
   }
  }
 }
 // quality: address of the chosen variant (null = best). Returns the file extension.
 async hls(url,quality=null){
  let list=await this.playlist(url),audio=null;
  if(list.drm)throw Error(PROTECTED_MESSAGE);
  if(list.master){
   const variant=list.variants.find(v=>v.url===quality)||(quality&&list.variants.find(v=>sameMedia(v.url,quality)))||list.variants[0];
   const track=audioFor(list,variant);
   url=variant.url;
   const [main,sound]=await Promise.all([this.playlist(url),track&&track.url!==url?this.playlist(track.url):null]);
   list=main;if(sound)audio={url:track.url,list:sound};
  }
  if(list.drm||audio?.list.drm)throw Error(PROTECTED_MESSAGE);
  if(!list.segments.length&&!list.live)throw Error("A playlist não tem nenhum trecho de vídeo.");
  this.report({live:list.live,total:list.live?0:list.duration});
  const writer=new Mp4Writer(this.sink);await writer.start();
  const flows=[{url,list,mux:new StreamMuxer(writer,audio?"video":null),main:true},...(audio?[{...audio,mux:new StreamMuxer(writer,"audio")}]:[])]
   .map(f=>({...f,source:this.ordered(f.url,f.list,f.main?this.parallel:Math.ceil(this.parallel/2)),done:0}));
  let open=[...flows],started=false;
  while(open.length){
   const flow=open.reduce((a,b)=>b.done<a.done?b:a);
   const {value,done}=await flow.source.next();
   if(done){open=open.filter(f=>f!==flow);continue;}
   try{await flow.mux.add(value.data,value.map,value.segment.disc);}
   catch(e){
    if(!(e instanceof UnsupportedMedia))throw e;
    if(started||audio||value.map)throw Error("O navegador não consegue montar o MP4 deste vídeo ("+e.message+"). Use Enviar ao Studio.");
    // Old codecs in a TS file: joined as they came, which players and the Studio open.
    return this.raw(flow,value);
   }
   started=true;flow.done+=value.segment.duration;
   if(flow.main)this.report({seconds:flow.done});
  }
  await writer.finish();
  return "mp4";
 }
 async raw(flow,first){
  await this.sink.restart();
  for(let item={value:first,done:false};!item.done;item=await flow.source.next()){
   await this.sink.write(item.value.data);flow.done+=item.value.segment.duration;this.report({seconds:flow.done});
  }
  return "ts";
 }
 // Direct file: one connection, resumed from where it stopped if it drops.
 async file(url){
  let at=0,size=0,type="",failures=0;
  for(;;){
   this.signal?.throwIfAborted();
   const from=at;
   try{
    const response=await this.fetch(url,{credentials:"include",cache:"no-store",headers:at?{Range:"bytes="+at+"-"}:{},signal:this.signal});
    if(!response.ok)throw new HttpError(response.status);
    if(at&&response.status!==206){await this.sink.restart();at=0;this.report({bytes:0});}
    type||=contentTypeOf(response.headers.get("content-type"));
    const length=Number(response.headers.get("content-length"))||0;
    // Compressed responses announce the compressed size, which says nothing about the file.
    if(length&&!response.headers.get("content-encoding")){size=at+length;this.report({size});}
    if(/^text\/|json|xml/.test(type))throw Object.assign(Error("O servidor não devolveu um vídeo. Recarregue a página do vídeo e tente de novo."),{final:true});
    const reader=response.body.getReader();
    for(;;){const {value,done}=await reader.read();if(done)break;await this.sink.write(value);at+=value.length;this.report({bytes:at});}
    if(size&&at<size)throw Error("incompleto");
    if(!at)throw Object.assign(Error("O servidor devolveu um arquivo vazio."),{final:true});
    return fileExtension(url,type);
   }catch(e){
    this.signal?.throwIfAborted();
    if(e.final||(e instanceof HttpError&&e.status<500))throw e;
    failures=at>from?1:failures+1;
    if(failures>4)throw Error("A conexão com o servidor do vídeo falhou. Verifique a internet e tente de novo.");
    await wait(this.retryDelay*2**failures,this.signal);
   }
  }
 }
}
function fileExtension(url,type){
 const byType={"video/mp4":"mp4","video/webm":"webm","video/quicktime":"mov","video/x-matroska":"mkv","audio/mpeg":"mp3","audio/mp4":"m4a","audio/ogg":"ogg","audio/webm":"weba","audio/wav":"wav","audio/flac":"flac","audio/aac":"aac"};
 const path=new URL(url).pathname.toLowerCase();
 for(const spec of [MEDIA_TYPES.video,MEDIA_TYPES.audio])for(const ext of spec.extensions)if(path.endsWith(ext))return ext.slice(1);
 return byType[type]||(type.startsWith("audio/")?"m4a":"mp4");
}
if(typeof module!=="undefined")module.exports={VideoDownload,fileExtension};
