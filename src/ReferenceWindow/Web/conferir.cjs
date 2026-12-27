// Inspect and fully decode every clip in a private batch. Existing files are never changed.
// node conferir.cjs <collection> [--decode] [--sessions] [--clips-only] [project ...]
'use strict';
const fs=require('node:fs'),path=require('node:path'),cp=require('node:child_process'),crypto=require('node:crypto');
const [collection,...opts]=process.argv.slice(2);
if(!collection)throw Error('Pass the catalogue directory');
const root=fs.realpathSync(collection),first=path.join(root,'primeira-hora'),runs=path.join(root,'sessoes');
const read=p=>JSON.parse(fs.readFileSync(p,'utf8').replace(/^\uFEFF/,''));
const all=read(path.join(first,'lote.json')),subset=opts.filter(k=>!k.startsWith('--'));
const games=subset.length?subset:all;
const flags=['--decode','--sessions','--clips-only'];
if(opts.some(k=>k.startsWith('--')&&!flags.includes(k))||games.some(k=>!/^[a-z0-9-]+$/.test(k)||!all.includes(k)))throw Error('Unexpected option or title');
const digest=file=>{
 const fh=fs.openSync(file,'r'),buf=Buffer.allocUnsafe(1<<20),h=crypto.createHash('sha256');
 try{for(let n;(n=fs.readSync(fh,buf,0,buf.length,null));)h.update(buf.subarray(0,n))}
 finally{fs.closeSync(fh)}
 return h.digest('hex');
};
const exec=(program,args)=>cp.execFileSync(program,args,{windowsHide:true,encoding:'utf8',maxBuffer:2<<20});
const check=(ok,message)=>{if(!ok)throw Error(message)};
let videos=0,total=0,errors=0;
function run(file,fn){
 try{fn(file)}catch(e){console.error('FAIL',path.relative(root,file),e.message);errors++}
}
function verify(file,seconds,receipt,marks){
 check(/^[\w.-]+\.mp4$/.test(path.basename(file))&&seconds>0,'Invalid file or duration');
 const status=JSON.parse(exec('ffprobe',['-v','error','-count_packets','-show_streams','-show_chapters','-of','json',file]));
 const streams=status.streams.filter(s=>s.codec_type==='video'),v=streams[0];
 check(streams.length===1&&status.streams.every(s=>['video','data'].includes(s.codec_type)),'Unexpected streams');
 const [n,d]=v.avg_frame_rate.split('/').map(Number),frames=+v.nb_read_packets;
 check(v.codec_name==='h264'&&v.pix_fmt==='yuv420p'&&frames>0&&n>0&&d>0,'Unsupported video stream');
 check(Math.abs(+v.duration-seconds)<=Math.max(.01,d/n+.001),'Wrong length '+v.duration+' expected '+seconds);
 if(receipt){
  check(receipt.sha256===digest(file)&&receipt.size===fs.statSync(file).size,'Wrong video digest or size');
  check(receipt.frames===frames&&receipt.width===v.width&&receipt.height===v.height&&receipt.audioStreams===0,'Receipt mismatch');
  check(Math.abs(v.duration-3600)<.01&&Math.abs(v.start_time)<.01&&Math.abs(frames*d/n-3600)<.01,'First hour must be 3600 s');
  check(marks.start===receipt.start&&marks.end===receipt.end&&marks.game===receipt.game,'Wrong reference interval');
  const chapters=marks.landmarks.flatMap(({at,title},i,list)=>{
   const a=Math.round((at-marks.start)*1000),b=Math.round(((list[i+1]?.at??marks.end)-marks.start)*1000);
   return a===b?[]:[[a,b,title]];
  });
  check(chapters.length===receipt.chapters&&chapters.length===status.chapters.length,'Wrong chapter count');
  for(const [i,[a,b,title]] of chapters.entries()){
   const c=status.chapters[i];
   check(Math.abs(a-c.start_time*1000)<=1.001&&Math.abs(b-c.end_time*1000)<=1.001&&title===c.tags?.title,'Unexpected chapter '+i+' '+c.tags?.title);
  }
 }
 if(opts.includes('--decode')){
  const result=exec('ffmpeg',['-hide_banner','-nostdin','-v','error','-xerror','-progress','pipe:1','-nostats','-threads','4','-i',file,'-map','0:v:0','-an','-fps_mode','passthrough','-f','null','-']);
  const last=Array.from(result.matchAll(/^frame=(\d+)\s*$/gm)).at(-1);
  check(+last?.[1]===frames&&result.includes('progress=end'),'Decoded '+last?.[1]+' of '+frames+' frames');
 }
 videos++;total+=frames;
 console.log('VIDEO_OK',path.relative(root,file),frames,v.duration,receipt?receipt.chapters:0);
}
for(const key of games){
 const base=path.join(first,key),info=read(path.join(base,'ficha.json'));
 check(info.game===key,'Unexpected title');
 for(const clip of info.clips){
  check(/^[\w.-]+\.mp4$/.test(clip.file),'Unexpected filename');
  run(path.join(base,clip.file),file=>verify(file,clip.seconds));
 }
 if(!opts.includes('--clips-only'))run(path.join(base,'referencia.mp4'),file=>verify(file,3600,read(path.join(base,'referencia.json')),info));
}
if(opts.includes('--sessions')){
 for(const name of fs.readdirSync(runs)){
  if(!/^[a-z0-9_-]+$/.test(name))continue;
  const dir=path.join(runs,name),meta=path.join(dir,'ficha.json');
  if(!fs.existsSync(meta))continue;
  const session=read(meta);
  if(!games.includes(session.game))continue;
  const manifest=path.join(dir,'SHA256SUMS');
  run(manifest,file=>{
   const items=fs.readFileSync(file,'utf8').trim().split(/\r?\n/),seen=new Set();
   for(const line of items){
    const match=line.match(/^([a-fA-F0-9]{64})  ([\w.-]+)$/);
    check(match&&!seen.has(match[2])&&digest(path.join(dir,match[2]))===match[1].toLowerCase(),'Invalid checksum for '+line.slice(66));
    seen.add(match[2]);
   }
   for(const entry of [...session.shots.map(s=>s[0]),...session.videos.map(v=>v.file),'route.json','route.hctp']){
    check(seen.has(entry),'Checksum missing for '+entry);
   }
   if(fs.existsSync(path.join(dir,'view.json')))check(seen.has('view.json'),'Camera report absent');
   console.log('SESSION_OK',name,seen.size);
  });
  for(const clip of session.videos){
   check(/^[\w.-]+\.mp4$/.test(clip.file),'Unexpected session filename');
   run(path.join(dir,clip.file),file=>verify(file,(clip.end-clip.start)/session.hz));
  }
 }
}
console.log('BATCH_CHECK',JSON.stringify({games:games.length,videos,frames:total,errors,decoded:opts.includes('--decode')}));
if(errors)process.exitCode=1;
