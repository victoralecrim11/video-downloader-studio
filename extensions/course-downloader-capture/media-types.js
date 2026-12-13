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
function mediaLabel(tipo){return MEDIA_TYPES[tipo]?.label||"HLS";}
function normalizeDownloadFormat(value){
 const id=String(value||"").trim().toLowerCase().replace(/^\./,"");
 return DOWNLOAD_FORMATS.some(f=>f.id===id)?id:"mp4";
}
if(typeof module!=="undefined")module.exports={classifyMedia,pickForwardedHeaders,headerFromResponse,mediaLabel,normalizeDownloadFormat,DOWNLOAD_FORMATS,MEDIA_TYPES};
