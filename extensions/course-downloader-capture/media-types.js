// Classifies media URLs already visible to webRequest. Origin scope and authorization are checked elsewhere.
// Direct files are only accepted from media elements (<video>/<audio>) so HLS/DASH segments fetched by
// players (XHR/fetch) never flood the list. Playlists and manifests are accepted from any request type.
const MEDIA_TYPES={
 hls:{label:"HLS",extensions:[".m3u8"],anyRequest:true},
 dash:{label:"DASH",extensions:[".mpd"],anyRequest:true},
 video:{label:"Vídeo",extensions:[".mp4",".webm",".mkv",".mov",".m4v"],anyRequest:false},
 audio:{label:"Áudio",extensions:[".mp3",".m4a",".aac",".ogg",".oga",".opus",".wav",".flac",".weba"],anyRequest:false}
};
const DOWNLOAD_FORMATS=[
 {id:"mp4",label:"MP4 (vídeo, padrão)",audio:false},
 {id:"mkv",label:"MKV (vídeo)",audio:false},
 {id:"webm",label:"WebM (vídeo VP9/Opus)",audio:false},
 {id:"mp3",label:"MP3 (somente áudio)",audio:true},
 {id:"m4a",label:"M4A (somente áudio AAC)",audio:true},
 {id:"opus",label:"Opus (somente áudio)",audio:true}
];
// Without a known extension the response Content-Type decides (e.g. /play?id=1 served as
// application/vnd.apple.mpegurl). Segment containers never count, even with a media Content-Type.
const SEGMENT_EXTENSIONS=[".ts",".m4s",".m4f",".cmfv",".cmfa",".vtt",".webvtt",".key",".jpg",".jpeg",".png",".gif",".svg",".js",".css",".json",".html",".htm"];
const SEGMENT_TYPES=["video/mp2t","video/iso.segment","audio/iso.segment","text/vtt"];
const HLS_TYPES=["application/vnd.apple.mpegurl","application/x-mpegurl","audio/mpegurl","audio/x-mpegurl"];
function contentTypeOf(value){return String(value||"").split(";")[0].trim().toLowerCase();}
function classifyByContentType(contentType,requestType){
 const type=contentTypeOf(contentType);
 if(!type||SEGMENT_TYPES.includes(type))return null;
 if(HLS_TYPES.includes(type))return "hls";
 if(type==="application/dash+xml")return "dash";
 if(requestType!=="media")return null;
 if(type.startsWith("video/"))return "video";
 if(type.startsWith("audio/"))return "audio";
 return null;
}
function classifyMedia(rawUrl,requestType,contentType){
 let url;try{url=new URL(rawUrl);}catch{return null;}
 if(!/^https?:$/.test(url.protocol)||url.username||url.password)return null;
 const path=url.pathname.toLowerCase();
 for(const [tipo,spec] of Object.entries(MEDIA_TYPES)){
  if(!spec.extensions.some(ext=>path.endsWith(ext)))continue;
  if(!spec.anyRequest&&requestType!=="media")return null;
  return tipo;
 }
 if(SEGMENT_EXTENSIONS.some(ext=>path.endsWith(ext)))return null;
 return classifyByContentType(contentType,requestType);
}
// Request headers the Studio forwards to N_m3u8DL-RE, yt-dlp and FFmpeg. Nothing else is kept.
const FORWARDED_HEADERS={"referer":"Referer","origin":"Origin","user-agent":"User-Agent","cookie":"Cookie"};
function pickForwardedHeaders(requestHeaders){
 const out={};
 for(const h of Array.isArray(requestHeaders)?requestHeaders:[]){
  const name=FORWARDED_HEADERS[String(h?.name||"").toLowerCase()];
  const value=typeof h?.value==="string"?h.value.trim():"";
  if(!name||!value||/[\x00-\x1f\x7f]/.test(value)||value.length>(name==="Cookie"?16384:4096))continue;
  out[name]=value;
 }
 return Object.keys(out).length?out:null;
}
function headerFromResponse(responseHeaders,name){
 const h=(Array.isArray(responseHeaders)?responseHeaders:[]).find(x=>String(x?.name||"").toLowerCase()===name);
 return h?.value||"";
}
function mediaLabel(tipo){return tipo==="pagina"?"Player incorporado":MEDIA_TYPES[tipo]?.label||"HLS";}
function normalizeDownloadFormat(value){
 const id=String(value||"").trim().toLowerCase().replace(/^\./,"");
 return DOWNLOAD_FORMATS.some(f=>f.id===id)?id:"mp4";
}
// ---- Automatic detection: helpers shared by the worker, the popup and the download page. ----
// The Firefox build loads a fixed list of background scripts, so these live here instead of a new file.
const ID_PARAMS=["v","id","video","videoid","video_id","file","media","key","name","path"];
// Same media with a renewed token: only the query changed. Without a known extension the video may be in the query.
function sameMedia(a,b){
 try{
  const x=new URL(a),y=new URL(b);
  if(x.origin!==y.origin||x.pathname!==y.pathname)return false;
  const ids=u=>JSON.stringify([...u.searchParams].filter(([k])=>ID_PARAMS.includes(k.toLowerCase())).sort());
  return ids(x)===ids(y);
 }catch{return false;}
}
// Players that the Studio opens with yt-dlp, same list as the course scraper. Returns the address to send, or null.
const EMBED_PLAYERS=[
 [/^player\.vimeo\.com$/,/^\/video\/\d+/],
 [/^(www\.)?dailymotion\.com$/,/^\/embed\/video\/\w+/],
 [/^geo\.dailymotion\.com$/,/^\/player/, "video"],
 [/^(www\.)?loom\.com$/,/^\/embed\/[\da-f]{32}/],
 [/^fast\.wistia\.(net|com)$/,/^\/embed\/iframe\/\w+/],
 [/^streamable\.com$/,/^\/[es]\/\w+/],
 [/^players\.brightcove\.net$/,/\/index\.html$/, "videoId"],
 [/^play\.vidyard\.com$/,/^\/[\w-]{8,}/],
 [/^videos\.sproutvideo\.com$/,/^\/embed\/[\da-f]+/],
 [/^drive\.google\.com$/,/^\/file\/d\/[\w-]+\/preview/],
];
function embedSource(value){
 let url;try{url=new URL(value);}catch{return null;}
 if(url.protocol!=="https:"||url.username||url.password)return null;
 if(/^(www\.)?youtube(-nocookie)?\.com$/.test(url.hostname)){
  const id=/^\/embed\/([\w-]{11})$/.exec(url.pathname.replace(/\/$/,""));
  return id&&id[1]!=="videoseries"?"https://www.youtube.com/watch?v="+id[1]:null;
 }
 return EMBED_PLAYERS.some(([host,path,param])=>host.test(url.hostname)&&path.test(url.pathname)&&(!param||url.searchParams.get(param)))?url.href.split("#")[0]:null;
}
function hlsAttributes(text){
 const out={};
 for(const m of String(text).matchAll(/([A-Z0-9-]+)=("[^"]*"|[^",]*)/g))out[m[1]]=m[2].startsWith('"')?m[2].slice(1,-1):m[2].trim();
 return out;
}
// "10@200" -> {start:200,length:10}. Without "@" the range continues where the previous one of the same file ended.
function hlsRange(text,url,last){
 const [length,start]=String(text).split("@").map(Number);
 const from=Number.isFinite(start)?start:last?.url===url?last.end:0;
 return {start:from,length};
}
// Reads a master or media playlist. drm is set for any protection that needs a licence (never bypassed);
// METHOD=AES-128 with an ordinary key address is plain HLS encryption that every player opens.
function parseHls(text,baseUrl){
 const lines=String(text||"").replace(/^\uFEFF/,"").split(/\r?\n/).map(l=>l.trim());
 if(!lines[0]?.startsWith("#EXTM3U"))throw Error("A resposta não é uma playlist HLS.");
 const abs=u=>new URL(u,baseUrl).href;
 const variants=[],audios=[],segments=[];
 let drm=false,stream=null,duration=null,range=null,key=null,map=null,disc=false,sequence=0,target=0,ended=false,vod=false,lastRange=null;
 for(const line of lines){
  if(!line)continue;
  if(!line.startsWith("#")){
   const url=abs(line);
   if(stream){
    const [width,height]=(stream.RESOLUTION||"").split("x").map(Number);
    if(!variants.some(v=>v.url===url))variants.push({url,width:width||0,height:height||0,bandwidth:Number(stream["AVERAGE-BANDWIDTH"]||stream.BANDWIDTH)||0,fps:Math.round(Number(stream["FRAME-RATE"])||0),codecs:stream.CODECS||"",audio:stream.AUDIO||""});
    stream=null;
   }else if(duration!==null){
    const r=range===null?null:hlsRange(range,url,lastRange);
    lastRange=r?{url,end:r.start+r.length}:null;
    segments.push({url,duration,range:r,key,map,disc,seq:sequence+segments.length});
    duration=null;range=null;disc=false;
   }
   continue;
  }
  const at=line.indexOf(":"),tag=at<0?line:line.slice(0,at),value=at<0?"":line.slice(at+1);
  if(tag==="#EXT-X-STREAM-INF")stream=hlsAttributes(value);
  else if(tag==="#EXT-X-MEDIA"){const a=hlsAttributes(value);if(a.TYPE==="AUDIO"&&a.URI)audios.push({url:abs(a.URI),group:a["GROUP-ID"]||"",name:a.NAME||"",language:a.LANGUAGE||"",isDefault:a.DEFAULT==="YES"});}
  else if(tag==="#EXTINF")duration=parseFloat(value)||0;
  else if(tag==="#EXT-X-BYTERANGE")range=value;
  else if(tag==="#EXT-X-DISCONTINUITY")disc=true;
  else if(tag==="#EXT-X-MEDIA-SEQUENCE")sequence=parseInt(value,10)||0;
  else if(tag==="#EXT-X-TARGETDURATION")target=parseFloat(value)||0;
  else if(tag==="#EXT-X-ENDLIST")ended=true;
  else if(tag==="#EXT-X-PLAYLIST-TYPE")vod=value.trim()==="VOD";
  else if(tag==="#EXT-X-MAP"){const a=hlsAttributes(value);if(a.URI){const url=abs(a.URI);map={url,range:a.BYTERANGE?hlsRange(a.BYTERANGE,url,null):null,key};}}
  else if(tag==="#EXT-X-KEY"||tag==="#EXT-X-SESSION-KEY"){
   const a=hlsAttributes(value),method=a.METHOD||"NONE";
   const plain=method==="AES-128"&&/^(identity)?$/.test(a.KEYFORMAT||"")&&!/^(skd|data):/i.test(a.URI||"");
   if(tag==="#EXT-X-KEY"){
    if(method==="NONE")key=null;
    else if(plain&&a.URI)key={url:abs(a.URI),iv:a.IV||""};
    else drm=true;
   }else if(method!=="NONE"&&!plain)drm=true;
  }
 }
 if(variants.length)return {master:true,drm,variants:variants.sort((a,b)=>b.height-a.height||b.bandwidth-a.bandwidth),audios};
 return {master:false,drm,segments,live:!ended&&!vod,target:target||6,duration:segments.reduce((n,s)=>n+s.duration,0),subtitles:segments.length>0&&segments.every(s=>/\.(web)?vtt$/i.test(new URL(s.url).pathname))};
}
// The audio playlist a variant needs, when the video comes without sound.
function audioFor(master,variant){
 const group=master.audios.filter(a=>a.group===variant.audio&&variant.audio);
 return group.find(a=>a.isDefault)||group[0]||null;
}
function qualityLabel(v){return v.height?v.height+"p"+(v.fps>30?v.fps:""):v.bandwidth?Math.round(v.bandwidth/1000)+" kbps":"Única";}
// What the popup lists: the qualities and audio tracks of a master playlist are part of it, not other videos.
function visibleDetected(items){
 const list=items||[];
 const childOf=(x,m)=>m!==x&&(m.children||[]).some(c=>c===x.url||(sameMedia(c,x.url)&&!sameMedia(m.url,x.url)));
 // The player's own stream, when seen, is better than the address of the player.
 const streamed=x=>x.tipo==="pagina"&&list.some(m=>m.tipo!=="pagina"&&m.from&&m.from===new URL(x.url).origin);
 return list.filter(x=>!x.hidden&&!streamed(x)&&!list.some(m=>childOf(x,m)));
}
function safeFileName(value,fallback="video"){
 const name=String(value||"").replace(/[\x00-\x1f\x7f<>:"/\\|?*~]/g," ").replace(/\s+/g," ").trim().replace(/^\.+|[. ]+$/g,"").slice(0,120).trim();
 return !name||/^(con|prn|aux|nul|com\d|lpt\d)$/i.test(name)?fallback:name;
}
// Rule that repeats, on the extension's own requests, the Referer/Origin the page's player had sent.
function refererRule(id,headers,extensionHost,tabId){
 const set=name=>headers?.[name]?{header:name.toLowerCase(),operation:"set",value:headers[name]}:{header:name.toLowerCase(),operation:"remove"};
 return {id,priority:1,action:{type:"modifyHeaders",requestHeaders:[set("Referer"),set("Origin")]},condition:{initiatorDomains:[extensionHost],tabIds:[tabId],resourceTypes:["xmlhttprequest"]}};
}
if(typeof module!=="undefined")module.exports={classifyMedia,pickForwardedHeaders,headerFromResponse,mediaLabel,normalizeDownloadFormat,DOWNLOAD_FORMATS,MEDIA_TYPES,sameMedia,parseHls,audioFor,qualityLabel,visibleDetected,embedSource,safeFileName,refererRule};
