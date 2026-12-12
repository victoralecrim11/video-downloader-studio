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
function classifyMedia(rawUrl,requestType){
 let url;try{url=new URL(rawUrl);}catch{return null;}
 if(!/^https?:$/.test(url.protocol)||url.username||url.password)return null;
 const path=url.pathname.toLowerCase();
 for(const [tipo,spec] of Object.entries(MEDIA_TYPES)){
  if(!spec.extensions.some(ext=>path.endsWith(ext)))continue;
  if(!spec.anyRequest&&requestType!=="media")return null;
  return tipo;
 }
 return null;
}
function mediaLabel(tipo){return MEDIA_TYPES[tipo]?.label||"HLS";}
function normalizeDownloadFormat(value){
 const id=String(value||"").trim().toLowerCase().replace(/^\./,"");
 return DOWNLOAD_FORMATS.some(f=>f.id===id)?id:"mp4";
}
if(typeof module!=="undefined")module.exports={classifyMedia,mediaLabel,normalizeDownloadFormat,DOWNLOAD_FORMATS,MEDIA_TYPES};
