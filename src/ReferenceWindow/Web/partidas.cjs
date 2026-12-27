'use strict';
// The reviewer supplies the scope, evidence and alignment. Never promote a
// diagnostic just because its MP4 is long or two playbacks agree.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const assert=require('node:assert/strict');
const read=f=>JSON.parse(fs.readFileSync(f,'utf8').replace(/^\uFEFF/,''));
const sha=s=>/^[a-f0-9]{64}$/.test(s);
const label=s=>typeof s==='string'&&s.trim().length>0;
const safe=s=>typeof s==='string'&&/^[a-z0-9][a-z0-9_-]*$/.test(s);
function digest(file){
 const hash=crypto.createHash('sha256'),chunk=Buffer.alloc(1024*1024),fd=fs.openSync(file,'r');
 try{for(let n;(n=fs.readSync(fd,chunk,0,chunk.length,null))>0;)hash.update(chunk.subarray(0,n))}
 finally{fs.closeSync(fd)}
 return hash.digest('hex');
}
function validate(r,key,source){
 assert(r.schema===1&&safe(key)&&r.game===key&&r.source===source&&sha(source)&&sha(r.sha256),'invalid recording identity');
 assert(/^[\w-]+\.mp4$/.test(r.file)&&Number.isSafeInteger(r.bytes)&&r.bytes>0&&
  Number.isFinite(r.seconds)&&r.seconds>0&&Number.isInteger(r.frames)&&r.frames>0,'invalid movie');
 assert(label(r.title)&&label(r.note)&&Array.isArray(r.marks)&&r.marks.length,'missing review');
 let prior=-1;
 for(const [a,b,title] of r.marks){
  assert(Number.isFinite(a)&&a>=0&&a>prior&&a<r.seconds&&Number.isFinite(b)&&b>=0&&b<3600&&label(title),'invalid sync point');
  prior=a;
 }
 if(r.kind==='partida'){
  assert(r.marks[0][0]===0&&Number.isFinite(r.verified)&&r.verified>0&&r.verified<=r.seconds&&
   Array.isArray(r.code)&&r.code.length&&r.code.every(label),'missing continuous interval or gameplay provenance');
 }else assert(r.kind==='diagnostico'&&(r.verified==null||r.verified===0),'unverified recording');
}
function list(folder,key,source){
 const root=path.join(folder,'partidas');
 if(!fs.existsSync(root))return [];
 const results=[];
 for(const dir of fs.readdirSync(root,{withFileTypes:true})){
  const id=dir.name;
  if(!dir.isDirectory()||!safe(id))continue;
  const index=path.join(root,id,'locadora.json');
  if(!fs.existsSync(index))continue;
  const r=read(index);
  validate(r,key,source);
  const video=path.join(root,id,r.file),stat=fs.statSync(video);
  assert(stat.isFile()&&stat.size===r.bytes&&stat.mtime.toISOString()===r.at&&digest(video)===r.sha256,'changed recording '+video);
  results.push({...r,id,url:'primeira-hora/'+key+'/partidas/'+id+'/'+r.file});
 }
 return results.sort((a,b)=>b.at.localeCompare(a.at));
}
function register(folder,review){
 const {game:key,file}=review;
 assert(safe(key)&&/^[\w-]+\.mp4$/.test(file)&&safe(path.basename(folder)));
 const parent=path.dirname(path.dirname(folder));
 assert(path.basename(parent)===key&&path.basename(path.dirname(folder))==='partidas');
 const original=read(path.join(parent,'referencia.json'));
 const video=path.join(folder,file),stat=fs.statSync(video);
 const probe=JSON.parse(require('node:child_process').execFileSync('ffprobe',
  ['-v','error','-count_packets','-show_entries','stream=codec_name,codec_type,nb_read_packets,duration,width,height,pix_fmt,avg_frame_rate','-of','json',video],
  {windowsHide:true,encoding:'utf8'}));
 const s=probe.streams[0];
 assert(probe.streams.length===1&&s.codec_type==='video'&&s.codec_name==='h264'&&s.pix_fmt==='yuv420p','expected silent H.264 4:2:0');
 const receipt={...review,schema:1,at:stat.mtime.toISOString(),bytes:stat.size,sha256:digest(video),
  seconds:+s.duration,frames:+s.nb_read_packets,width:s.width,height:s.height,rate:s.avg_frame_rate};
 validate(receipt,key,original.sha256);
 fs.writeFileSync(path.join(folder,'locadora.json'),JSON.stringify(receipt,null,2)+'\n',{flag:'wx'});
 return receipt;
}
module.exports={list,validate,register};
if(require.main===module){
 const r=register(fs.realpathSync(process.argv[2]),read(0));
 console.log('REVIEW_OK',r.game,r.kind,r.seconds,r.frames,r.sha256);
}
