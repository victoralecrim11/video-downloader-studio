// Turns downloaded HLS segments into one ordinary MP4 (index at the end, seekable), copying the video and audio
// without re-encoding. Two sources: MPEG-TS with H.264/AAC, and fragmented MP4 with any codec.
class UnsupportedMedia extends Error{}
const PROTECTED_MESSAGE="Vídeo protegido por DRM: não pode ser baixado.";
function concatBytes(parts){
 if(parts.length===1)return parts[0];
 const out=new Uint8Array(parts.reduce((n,p)=>n+p.length,0));let at=0;
 for(const p of parts){out.set(p,at);at+=p.length;}
 return out;
}
const ascii=t=>Uint8Array.from(t,c=>c.charCodeAt(0));
const u16=n=>new Uint8Array([n>>>8,n]);
const u32=n=>new Uint8Array([n>>>24,n>>>16,n>>>8,n]);
const u64=n=>concatBytes([u32(Math.floor(n/4294967296)),u32(n%4294967296)]);
const zeros=n=>new Uint8Array(n);
function u32list(values){const out=new Uint8Array(values.length*4),v=new DataView(out.buffer);values.forEach((x,i)=>v.setUint32(i*4,x));return out;}
function box(type,...parts){const body=concatBytes(parts.length?parts:[zeros(0)]);return concatBytes([u32(body.length+8),ascii(type),body]);}
const fullBox=(type,version,flags,...parts)=>box(type,u32(version*16777216+flags),...parts);
const viewOf=b=>new DataView(b.buffer,b.byteOffset,b.byteLength);
const typeAt=(b,at)=>String.fromCharCode(b[at],b[at+1],b[at+2],b[at+3]);

// ---------------------------------------------------------------- writer
class Mp4Writer{
 // sink: write(bytes) appends; patch(position,bytes) rewrites.
 constructor(sink){this.sink=sink;this.position=0;this.tracks=[];}
 async write(bytes){await this.sink.write(bytes);this.position+=bytes.length;}
 async start(){
  await this.write(box("ftyp",ascii("isom"),u32(512),ascii("isomiso2mp41")));
  this.mdat=this.position;
  await this.write(concatBytes([u32(1),ascii("mdat"),u64(16)]));
 }
 track(kind,timescale){
  const t={kind,timescale,entries:[],keys:[],dts:[],cts:[],sizes:[],sync:[],chunks:[]};
  this.tracks.push(t);return t;
 }
 // Codec description (stsd entry). A stream that changes resolution gets one entry per version.
 entry(t,bytes){
  const key=bytes.join();let i=t.keys.indexOf(key);
  if(i<0){t.keys.push(key);t.entries.push(bytes);i=t.keys.length-1;}
  return i+1;
 }
 // samples: {dts,cts,size,key} in the track's timescale; data: the bytes of all of them, in order.
 async chunk(t,samples,data,entry){
  if(!samples.length)return;
  t.chunks.push({offset:this.position,count:samples.length,entry});
  for(const s of samples){
   const last=t.dts.length?t.dts[t.dts.length-1]:-Infinity;
   const dts=Math.max(s.dts,last+1);
   t.dts.push(dts);t.cts.push(s.cts+s.dts-dts);t.sizes.push(s.size);
   if(s.key||t.dts.length===1)t.sync.push(t.dts.length);
  }
  await this.write(data);
 }
 async finish(){
  const tracks=this.tracks.filter(t=>t.dts.length);
  if(!tracks.length)throw Error("Nenhum vídeo ou áudio foi encontrado nos trechos baixados.");
  await this.sink.patch(this.mdat+8,u64(this.position-this.mdat));
  const SCALE=10000,startOf=t=>(t.dts[0]+t.cts[0])/t.timescale,base=Math.min(...tracks.map(startOf));
  let longest=0;
  const traks=tracks.map((t,index)=>{
   const n=t.dts.length,delta=n>1?t.dts[n-1]-t.dts[n-2]:t.timescale;
   const total=t.dts[n-1]-t.dts[0]+delta;
   const runs=(values)=>{const out=[];for(const v of values){if(out.length&&out[out.length-1]===v)out[out.length-2]++;else out.push(1,v);}return out;};
   const stts=runs(t.dts.map((d,i)=>i+1<n?t.dts[i+1]-d:delta));
   const ctts=t.cts.some(c=>c)?runs(t.cts):null,negative=ctts&&t.cts.some(c=>c<0);
   const stsc=[];t.chunks.forEach((c,i)=>{if(!i||c.count!==t.chunks[i-1].count||c.entry!==t.chunks[i-1].entry)stsc.push(i+1,c.count,c.entry);});
   const offsets=new Uint8Array(t.chunks.length*8),view=viewOf(offsets);
   t.chunks.forEach((c,i)=>view.setBigUint64(i*8,BigInt(c.offset)));
   const table=box("stbl",fullBox("stsd",0,0,u32(t.entries.length),...t.entries),fullBox("stts",0,0,u32(stts.length/2),u32list(stts)),
    ...(ctts?[fullBox("ctts",negative?1:0,0,u32(ctts.length/2),u32list(ctts))]:[]),
    ...(t.kind==="video"&&t.sync.length<n?[fullBox("stss",0,0,u32(t.sync.length),u32list(t.sync))]:[]),
    fullBox("stsc",0,0,u32(stsc.length/3),u32list(stsc)),fullBox("stsz",0,0,u32(0),u32(n),u32list(t.sizes)),fullBox("co64",0,0,u32(t.chunks.length),offsets));
   const delay=Math.round((startOf(t)-base)*SCALE),length=Math.round(total/t.timescale*SCALE);
   longest=Math.max(longest,delay+length);
   const edits=[...(delay?[concatBytes([u64(delay),new Uint8Array(8).fill(255),u32(65536)])]:[]),concatBytes([u64(length),u64(Math.max(0,t.cts[0])),u32(65536)])];
   const video=t.kind==="video",size=video?[t.entries[0].slice(32,34),zeros(2),t.entries[0].slice(34,36),zeros(2)]:[zeros(8)];
   return box("trak",
    fullBox("tkhd",0,3,zeros(8),u32(index+1),zeros(4),u32(delay+length),zeros(8),u16(0),u16(video?0:1),u16(video?0:256),zeros(2),MATRIX,...size),
    box("edts",fullBox("elst",1,0,u32(edits.length),...edits)),
    box("mdia",fullBox("mdhd",1,0,zeros(16),u32(t.timescale),u64(total),u16(0x55c4),zeros(2)),
     fullBox("hdlr",0,0,zeros(4),ascii(video?"vide":"soun"),zeros(12),ascii(video?"Video\0":"Audio\0")),
     box("minf",video?fullBox("vmhd",0,1,zeros(8)):fullBox("smhd",0,0,zeros(4)),box("dinf",fullBox("dref",0,0,u32(1),fullBox("url ",0,1))),table)));
  });
  await this.write(box("moov",fullBox("mvhd",0,0,zeros(8),u32(SCALE),u32(longest),u32(65536),u16(256),zeros(10),MATRIX,zeros(24),u32(tracks.length+1)),...traks));
 }
}
const MATRIX=u32list([65536,0,0,0,65536,0,0,0,1073741824]);

// ---------------------------------------------------------------- H.264 / AAC descriptions
class BitReader{
 constructor(bytes){this.b=bytes;this.p=0;}
 bit(){const v=(this.b[this.p>>3]>>(7-(this.p&7)))&1;this.p++;return v;}
 bits(n){let v=0;while(n--)v=v*2+this.bit();return v;}
 ue(){let z=0;while(!this.bit()&&z<32)z++;return 2**z-1+this.bits(z);}
 se(){const v=this.ue();return v&1?(v+1)/2:-v/2;}
}
function parseSps(nal){
 const clean=[];for(let i=1;i<nal.length;i++){if(i>2&&nal[i]===3&&!nal[i-1]&&!nal[i-2])continue;clean.push(nal[i]);}
 const r=new BitReader(clean),profile=r.bits(8);r.bits(16);r.ue();
 let chroma=1,luma=0,chromaDepth=0,separate=0;const high=[100,110,122,244,44,83,86,118,128,138,139,134,135].includes(profile);
 if(high){
  chroma=r.ue();if(chroma===3)separate=r.bit();luma=r.ue();chromaDepth=r.ue();r.bit();
  if(r.bit())for(let i=0;i<(chroma!==3?8:12);i++)if(r.bit()){let last=8,next=8;for(let j=0;j<(i<6?16:64);j++){if(next)next=(last+r.se()+256)%256;last=next||last;}}
 }
 r.ue();const poc=r.ue();
 if(poc===0)r.ue();else if(poc===1){r.bit();r.se();r.se();const n=r.ue();for(let i=0;i<n;i++)r.se();}
 r.ue();r.bit();
 const w=r.ue()+1,h=r.ue()+1,frame=r.bit();if(!frame)r.bit();r.bit();
 let crop=[0,0,0,0];if(r.bit())crop=[r.ue(),r.ue(),r.ue(),r.ue()];
 const cx=!separate&&(chroma===1||chroma===2)?2:1,cy=(!separate&&chroma===1?2:1)*(2-frame);
 return {width:w*16-(crop[0]+crop[1])*cx,height:(2-frame)*h*16-(crop[2]+crop[3])*cy,high,chroma,luma,chromaDepth};
}
function avcEntry(sps,pps){
 const s=parseSps(sps[0]),sets=list=>list.flatMap(n=>[u16(n.length),n]);
 const avcC=box("avcC",new Uint8Array([1,sps[0][1],sps[0][2],sps[0][3],255,224|sps.length]),...sets(sps),new Uint8Array([pps.length]),...sets(pps),
  ...(s.high?[new Uint8Array([252|s.chroma,248|s.luma,248|s.chromaDepth,0])]:[]));
 return box("avc1",zeros(6),u16(1),zeros(16),u16(s.width),u16(s.height),u32(4718592),u32(4718592),zeros(4),u16(1),zeros(32),u16(24),u16(65535),avcC);
}
const AAC_RATES=[96000,88200,64000,48000,44100,32000,24000,22050,16000,12000,11025,8000,7350];
function aacEntry(a){
 const config=new Uint8Array([(a.object<<3)|(a.rateIndex>>1),((a.rateIndex&1)<<7)|(a.channels<<3)]);
 const tag=(id,...parts)=>{const body=concatBytes(parts);return concatBytes([new Uint8Array([id,body.length]),body]);};
 const esds=fullBox("esds",0,0,tag(3,u16(0),zeros(1),tag(4,new Uint8Array([64,21,0,0,0]),zeros(8),tag(5,config)),tag(6,new Uint8Array([2]))));
 return box("mp4a",zeros(6),u16(1),zeros(8),u16(a.channels||2),u16(16),zeros(4),u32(a.rate*65536),esds);
}
function adtsHeader(b,at){
 if(at+7>b.length||b[at]!==255||(b[at+1]&0xf6)!==0xf0)return null;
 const rateIndex=(b[at+2]>>2)&15,size=((b[at+3]&3)<<11)|(b[at+4]<<3)|(b[at+5]>>5),head=b[at+1]&1?7:9;
 if(!AAC_RATES[rateIndex]||size<=head)return null;
 return {object:(b[at+2]>>6)+1,rateIndex,rate:AAC_RATES[rateIndex],channels:((b[at+2]&1)<<2)|(b[at+3]>>6),size,head};
}
function splitNals(b){
 const starts=[];let i=0;const end=b.length-2;
 while(i<end){if(b[i+2]>1)i+=3;else if(b[i+2]===1){if(!b[i]&&!b[i+1]){starts.push(i);i+=3;}else i+=3;}else i++;}
 return starts.map((s,k)=>{let e=k+1<starts.length?starts[k+1]:b.length;while(e>s+3&&!b[e-1])e--;return b.subarray(s+3,e);}).filter(n=>n.length);
}

// ---------------------------------------------------------------- MPEG-TS (or bare AAC) -> samples
const CLOCK=90000,WRAP=2**33;
class TsDemuxer{
 constructor(){this.pmt=-1;this.streams=new Map();this.last=null;this.rest=null;this.next=null;this.config=null;}
 // Position of the first packet: some servers put a fake image header before it.
 static sync(b){for(let i=0;i+188<=b.length&&i<65536;i++)if(b[i]===71&&(i+188>=b.length||b[i+188]===71)&&(i+376>=b.length||b[i+376]===71))return i;return -1;}
 unwrap(t){if(this.last!==null){while(t-this.last<-WRAP/2)t+=WRAP;while(t-this.last>WRAP/2)t-=WRAP;}this.last=t;return t;}
 reset(){this.last=null;this.rest=null;this.next=null;}
 // One segment -> [{kind,timescale,entry,samples,data}], times still on the stream's own clock.
 segment(b){
  let at=TsDemuxer.sync(b);
  if(at<0)return this.bareAudio(b);
  const packets=new Map(),units=new Map();
  const flush=pid=>{const parts=packets.get(pid);if(parts?.length)(units.get(pid)||units.set(pid,[]).get(pid)).push(this.pes(concatBytes(parts)));packets.delete(pid);};
  for(;at+188<=b.length;at+=188){
   if(b[at]!==71){const skip=TsDemuxer.sync(b.subarray(at));if(skip<0)break;at+=skip-188;continue;}
   const start=b[at+1]&64,pid=((b[at+1]&31)<<8)|b[at+2],control=(b[at+3]>>4)&3;
   if(b[at+3]&192)throw Error(PROTECTED_MESSAGE);
   let p=at+4;if(control&2)p+=1+b[p];
   if(!(control&1)||p>=at+188)continue;
   if(pid===0||pid===this.pmt){if(start)this.table(b,p+1+b[p],at+188,pid===0);continue;}
   if(!this.streams.has(pid))continue;
   if(start)flush(pid);
   if(start||packets.has(pid))(packets.get(pid)||packets.set(pid,[]).get(pid)).push(b.subarray(p,at+188));
  }
  for(const pid of [...packets.keys()])flush(pid);
  const out=[];
  for(const [pid,list] of units){const good=list.filter(Boolean);if(good.length)out.push(this.streams.get(pid)==="video"?this.video(good):this.audio(good));}
  return out.filter(x=>x?.samples.length);
 }
 table(b,at,end,isPat){
  const last=Math.min(end,at+3+(((b[at+1]&15)<<8)|b[at+2])-4);
  if(isPat){for(let p=at+8;p+4<=last;p+=4)if(b[p]||b[p+1]){this.pmt=((b[p+2]&31)<<8)|b[p+3];return;}return;}
  const streams=new Map();
  for(let p=at+12+(((b[at+10]&15)<<8)|b[at+11]);p+5<=last;p+=5+(((b[p+3]&15)<<8)|b[p+4])){
   const type=b[p],pid=((b[p+1]&31)<<8)|b[p+2];
   if(type===0x1b){if(![...streams.values()].includes("video"))streams.set(pid,"video");}
   else if(type===0x0f){if(![...streams.values()].includes("audio"))streams.set(pid,"audio");}
   else if(type===0xdb||type===0xcf)throw Error(PROTECTED_MESSAGE);
   else if([1,2,3,4,0x10,0x11,0x24,0x42,0x81,0x87].includes(type))throw new UnsupportedMedia("codec "+type.toString(16));
  }
  if(streams.size)this.streams=streams;
 }
 pes(b){
  if(b.length<9||b[0]||b[1]||b[2]!==1)return null;
  const time=p=>(b[p]&14)*536870912+((b[p+1]<<22)|((b[p+2]&254)<<14)|(b[p+3]<<7)|(b[p+4]>>1));
  const flags=b[7]>>6;let pts=null,dts=null;
  if(flags&2){pts=time(9);dts=flags===3?time(14):pts;dts=this.unwrap(dts);while(pts-dts<-WRAP/2)pts+=WRAP;}
  return {pts,dts,data:b.subarray(9+b[8])};
 }
 video(units){
  const samples=[],parts=[];let entry=null;
  for(const u of units){
   const nals=splitNals(u.data),sps=nals.filter(n=>(n[0]&31)===7),pps=nals.filter(n=>(n[0]&31)===8);
   if(sps.length&&pps.length)this.avc=avcEntry(sps,pps);
   if(!this.avc)continue; // nothing can be decoded before the first parameter set
   entry??=this.avc;
   const same=entry===this.avc||entry.join()===this.avc.join();
   // Another resolution inside the same segment stays described in the stream itself.
   const kept=nals.filter(n=>{const t=n[0]&31;return t!==9&&t!==12&&(same?t!==7&&t!==8:true);});
   if(!kept.some(n=>[1,2,3,4,5].includes(n[0]&31))||u.dts===null)continue;
   let size=0;for(const n of kept){parts.push(u32(n.length),n);size+=n.length+4;}
   samples.push({dts:u.dts,cts:u.pts-u.dts,size,key:nals.some(n=>(n[0]&31)===5)||sps.length>0});
  }
  return samples.length&&{kind:"video",timescale:CLOCK,entry,samples,data:concatBytes(parts)};
 }
 audio(units){
  const samples=[],parts=[];
  for(const u of units){
   let b=this.rest?concatBytes([this.rest,u.data]):u.data;
   if(!this.rest&&u.pts!==null)this.clock(u.pts);
   this.rest=null;let at=0;
   while(at<b.length){
    const h=adtsHeader(b,at);
    if(!h){if(b.length-at<7){this.rest=b.slice(at);break;}at++;continue;}
    if(at+h.size>b.length){this.rest=b.slice(at);break;}
    if(!this.config||this.config.rateIndex!==h.rateIndex||this.config.channels!==h.channels||this.config.object!==h.object){
     if(this.config&&this.config.rateIndex!==h.rateIndex)throw new UnsupportedMedia("taxa de áudio variável");
     this.config=h;if(u.pts!==null&&this.next===null)this.clock(u.pts);
    }
    if(this.next===null)this.next=0;
    parts.push(b.subarray(at+h.head,at+h.size));samples.push({dts:this.next,cts:0,size:h.size-h.head,key:true});
    this.next+=1024;at+=h.size;
   }
  }
  return samples.length&&{kind:"audio",timescale:this.config.rate,entry:aacEntry(this.config),samples,data:concatBytes(parts)};
 }
 // Follows the stream's clock, ignoring rounding smaller than one and a half frames.
 clock(pts){
  if(!this.config)return void(this.next=null);
  const at=Math.round(pts*this.config.rate/CLOCK);
  if(this.next===null||Math.abs(at-this.next)>1536)this.next=at;
 }
 // Audio-only HLS: ADTS frames, with the start time in an ID3 tag.
 bareAudio(b){
  let at=0,pts=null;
  while(b[at]===73&&b[at+1]===68&&b[at+2]===51){
   const size=10+((b[at+6]<<21)|(b[at+7]<<14)|(b[at+8]<<7)|b[at+9]),owner=ascii("com.apple.streaming.transportStreamTimestamp\0");
   for(let i=at;i+owner.length+8<=at+size&&i+owner.length+8<=b.length;i++)if(owner.every((c,k)=>b[i+k]===c)){const v=viewOf(b);pts=(v.getUint32(i+owner.length)%2)*4294967296+v.getUint32(i+owner.length+4);break;}
   at+=size;
  }
  if(!adtsHeader(b,at))throw new UnsupportedMedia("formato de trecho desconhecido");
  const found=this.audio([{pts:pts===null?null:this.unwrap(pts),data:b.subarray(at)}]);
  return found?[found]:[];
 }
}

// ---------------------------------------------------------------- fragmented MP4 -> samples
function* boxes(b,at=0,end=b.length){
 const v=viewOf(b);
 while(at+8<=end){
  let size=v.getUint32(at),head=8;
  if(size===1){size=Number(v.getBigUint64(at+8));head=16;}else if(!size)size=end-at;
  if(size<head)return;
  yield {type:typeAt(b,at+4),start:at,body:at+head,end:Math.min(end,at+size),whole:at+size<=end};
  at+=size;
 }
}
const child=(b,parent,type)=>[...boxes(b,parent.body,parent.end)].find(x=>x.type===type);
class Fmp4Demuxer{
 constructor(){this.tracks=new Map();}
 reset(){}
 init(b){
  const v=viewOf(b),moov=[...boxes(b)].find(x=>x.type==="moov");
  if(!moov)throw new UnsupportedMedia("MP4 sem cabeçalho");
  this.tracks=new Map();
  const defaults=new Map(),mvex=child(b,moov,"mvex");
  if(mvex)for(const x of boxes(b,mvex.body,mvex.end))if(x.type==="trex")defaults.set(v.getUint32(x.body+4),{duration:v.getUint32(x.body+12),size:v.getUint32(x.body+16),flags:v.getUint32(x.body+20)});
  for(const trak of boxes(b,moov.body,moov.end)){
   if(trak.type!=="trak")continue;
   const mdia=child(b,trak,"mdia"),tkhd=child(b,trak,"tkhd"),mdhd=child(b,mdia,"mdhd"),handler=typeAt(b,child(b,mdia,"hdlr").body+8);
   const kind=handler==="vide"?"video":handler==="soun"?"audio":null;
   if(!kind||[...this.tracks.values()].some(t=>t.kind===kind))continue;
   const stsd=child(b,child(b,child(b,mdia,"minf"),"stbl"),"stsd"),entry=[...boxes(b,stsd.body+8,stsd.end)][0];
   if(!entry)throw new UnsupportedMedia("MP4 sem codec");
   if(entry.type==="encv"||entry.type==="enca")throw Error(PROTECTED_MESSAGE);
   const id=v.getUint32(tkhd.body+(b[tkhd.body]?20:12));
   this.tracks.set(id,{kind,timescale:v.getUint32(mdhd.body+(b[mdhd.body]?20:12)),entry:b.slice(entry.start,entry.end),defaults:defaults.get(id)||{duration:0,size:0,flags:0},next:0});
  }
 }
 segment(b){
  if([...boxes(b)].some(x=>x.type==="moov"))this.init(b);
  const v=viewOf(b),out=new Map();
  for(const moof of boxes(b)){
   if(moof.type!=="moof")continue;
   let end=moof.start;
   for(const traf of boxes(b,moof.body,moof.end)){
    if(traf.type!=="traf")continue;
    const tfhd=child(b,traf,"tfhd"),flags=v.getUint32(tfhd.body)&0xffffff,t=this.tracks.get(v.getUint32(tfhd.body+4));
    let p=tfhd.body+8,base=flags&0x20000||end===moof.start?moof.start:end;
    if(flags&1)p+=8; // absolute position in the original file: each segment is read on its own, so it starts at moof
    if(flags&2)p+=4;
    const d={...t?.defaults};
    if(flags&8){d.duration=v.getUint32(p);p+=4;}
    if(flags&16){d.size=v.getUint32(p);p+=4;}
    if(flags&32)d.flags=v.getUint32(p);
    const tfdt=child(b,traf,"tfdt");
    let time=tfdt?b[tfdt.body]?Number(v.getBigUint64(tfdt.body+4)):v.getUint32(tfdt.body+4):t?.next||0,at=base;
    for(const trun of boxes(b,traf.body,traf.end)){
     if(trun.type!=="trun")continue;
     const f=v.getUint32(trun.body)&0xffffff,signed=b[trun.body]===1,count=v.getUint32(trun.body+4);let q=trun.body+8;
     if(f&1){at=base+v.getInt32(q);q+=4;}
     let first=null;if(f&4){first=v.getUint32(q);q+=4;}
     for(let i=0;i<count;i++){
      let duration=d.duration,size=d.size,sampleFlags=i===0&&first!==null?first:d.flags,cts=0;
      if(f&256){duration=v.getUint32(q);q+=4;}
      if(f&512){size=v.getUint32(q);q+=4;}
      if(f&1024){sampleFlags=v.getUint32(q);q+=4;}
      if(f&2048){cts=signed?v.getInt32(q):v.getUint32(q);q+=4;}
      if(t){
       if(at+size>b.length)throw Error("Trecho incompleto.");
       const o=out.get(t)||out.set(t,{kind:t.kind,timescale:t.timescale,entry:t.entry,samples:[],parts:[]}).get(t);
       o.samples.push({dts:time,cts,size,key:!(sampleFlags&0x10000)});o.parts.push(b.subarray(at,at+size));
      }
      time+=duration;at+=size;
     }
     end=at;
    }
    if(t)t.next=time;
   }
  }
  return [...out.values()].map(({parts,...o})=>({...o,data:concatBytes(parts)}));
 }
}

// One playlist (video, or its separate audio) written to the MP4, keeping time continuous across cuts and ads.
class StreamMuxer{
 constructor(writer,only=null){this.writer=writer;this.only=only;this.tracks=new Map();this.offset=0;this.end=null;this.map=null;}
 get time(){return this.end??-Infinity;}
 async add(bytes,map,discontinuity){
  if(!this.demuxer)this.demuxer=map||[...boxes(bytes.subarray(0,4096))].some(x=>["ftyp","styp","moof","moov","sidx"].includes(x.type))&&TsDemuxer.sync(bytes)<0?new Fmp4Demuxer():new TsDemuxer();
  if(map&&map!==this.map){this.map=map;this.demuxer.init?.(map);}
  if(discontinuity)this.demuxer.reset();
  const found=this.demuxer.segment(bytes).filter(x=>!this.only||x.kind===this.only);
  if(!found.length)return;
  const seconds=(x,s)=>(s.dts+s.cts)/x.timescale;
  const first=Math.min(...found.map(x=>seconds(x,x.samples[0])));
  if(this.end!==null&&(discontinuity||Math.abs(first+this.offset-this.end)>10))this.offset=this.end-first;
  for(const x of found){
   let t=this.tracks.get(x.kind);
   if(!t)this.tracks.set(x.kind,t=this.writer.track(x.kind,x.timescale));
   const ratio=t.timescale/x.timescale,shift=Math.round(this.offset*t.timescale);
   const samples=x.samples.map(s=>({...s,dts:Math.round(s.dts*ratio)+shift,cts:Math.round(s.cts*ratio)}));
   await this.writer.chunk(t,samples,x.data,this.writer.entry(t,x.entry));
   const last=x.samples[x.samples.length-1],before=x.samples[x.samples.length-2];
   const step=before?(last.dts-before.dts)/x.timescale:0;
   this.end=Math.max(this.end??-Infinity,last.dts/x.timescale+step+x.samples[0].cts/x.timescale+this.offset);
  }
 }
}
if(typeof module!=="undefined")module.exports={Mp4Writer,StreamMuxer,TsDemuxer,Fmp4Demuxer,UnsupportedMedia,concatBytes};
