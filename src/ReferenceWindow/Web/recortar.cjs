// Local, silent first-hour copies. Each source and starting point comes from a reviewed private manifest.
// node recortar.cjs <collection> <leased-working-directory> [project ...]
'use strict';
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),cp=require('node:child_process');
const [folder,temporary,...requested]=process.argv.slice(2);
if(!folder||!temporary)throw Error('Supply collection and leased Sweet Storage directory');
const root=fs.realpathSync(folder),work=fs.realpathSync(temporary);
if(!/^C:\\sweet-temp\\[a-z0-9_-]+(?:\\|$)/i.test(work))throw Error('Expected a leased directory');
const read=f=>JSON.parse(fs.readFileSync(f,'utf8').replace(/^\uFEFF/,''));
const run=(file,args,input)=>cp.execFileSync(file,args,{input,encoding:'utf8',windowsHide:true,maxBuffer:4*1024*1024});
function hash(file){
 const fd=fs.openSync(file,'r'),buffer=Buffer.alloc(1<<20),sha=crypto.createHash('sha256');
 try{for(let n;(n=fs.readSync(fd,buffer,0,buffer.length,null));)sha.update(buffer.subarray(0,n))}
 finally{fs.closeSync(fd)}
 return sha.digest('hex');
}
const batchRoot=path.join(root,'primeira-hora');
const available=read(path.join(batchRoot,'lote.json')),selection=requested.length?requested:available;
const catalogue=read(path.join(root,'catalogo.json'));
const entries=require('./catalogo.cjs').entriesByNumber(catalogue);
const index=read(path.join(root,catalogue.longplays));
const textField=s=>String(s).replace(/[\n\r]/g,' ').replace(/[\\=;#]/g,'\\$&');
function chapters(data,title){
 const ends=[...data.landmarks.map(p=>Math.round((p.at-data.start)*1000)),3600000];
 let contents=';FFMETADATA1\ntitle='+textField(title)+'\n';
 for(let i=0;i<data.landmarks.length;i++){
  const a=ends[i],b=ends[i+1];
  if(!Number.isFinite(a)||a<0||a>b||b>3600000)throw Error('Inconsistent chapter times');
  if(a===b)continue;
  contents+='[CHAPTER]\nTIMEBASE=1/1000\nSTART='+a+'\nEND='+b+'\ntitle='+textField(data.landmarks[i].title)+'\n';
 }
 return contents;
}
function convert(key){
 if(!available.includes(key)||!/^[a-z0-9-]+$/.test(key))throw Error('Unknown game');
 const dest=path.join(batchRoot,key),data=read(path.join(dest,'ficha.json'));
 const game=entries.get(data.number);
 if(!game||game.projeto!==key)throw Error('Unknown or mismatched catalogue number '+data.number);
 const source=index.referencias.find(v=>v.catalogo===data.number&&v.original===game.original&&v.arquivo&&v.verificacao?.audioStreams===0);
 if(game.projeto!==key||data.game!==key||!(data.start>=0)||Math.abs(data.end-data.start-3600)>.001||
    !source||source.verificacao.duration<data.end||!/^videos\/[\w .()-]+\.(webm|mp4|mkv)$/i.test(source.arquivo))
    throw Error('Invalid original selection '+key);
 const target=path.join(dest,'referencia.mp4'),receipt=path.join(dest,'referencia.json');
 const original=path.join(root,'longplays',source.arquivo);
 const digest=source.verificacao.sha256.toLowerCase();
 const metadata=chapters(data,game.apelido+' | Primeira hora do original');
 const manifest=crypto.createHash('sha256').update(metadata).digest('hex');
 if(fs.existsSync(target)||fs.existsSync(receipt)){
  const prior=read(receipt);
  if(prior.sourceSha256!==digest||prior.start!==data.start||prior.chaptersSha256!==manifest||hash(target)!==prior.sha256)
   throw Error('Existing private copy differs. Preserved '+target);
  console.log('ALREADY_VERIFIED',key);return;
 }
 console.log('START',key,new Date().toISOString());
 if(hash(original)!==digest)throw Error('Input digest changed');
 const video=source.verificacao.video;
 const [num,den]=video.avg_frame_rate.split('/').map(Number),fps=num/den;
 const rate=Math.abs(fps-60)<.05?'60':Math.abs(fps-29.97)<.005?'2997/100':Math.abs(fps-30)<.005?'30':null;
 if(!rate)throw Error('Unreviewed frame rate '+fps);
 const frames=Math.round((rate==='2997/100'?29.97:+rate)*3600);
 const tmp=path.join(work,key+'-'+crypto.randomUUID()+'.mp4');
 run('ffmpeg',['-hide_banner','-loglevel','error','-xerror','-n','-threads','3','-ss',String(data.start),'-i',original,
   '-f','ffmetadata','-i','pipe:0','-map','0:v:0','-map_metadata','1','-map_chapters','1','-an','-sn','-dn',
   '-vf','fps='+rate+':start_time=0','-frames:v',String(frames),'-c:v','libx264','-threads','4','-preset','veryfast',
   '-crf','17','-g',String(Math.round(fps*2)),'-pix_fmt','yuv420p','-movflags','+faststart',tmp],metadata);
 const out=JSON.parse(run('ffprobe',['-v','error','-count_packets','-show_streams','-show_chapters','-of','json',tmp]));
 const videos=out.streams.filter(v=>v.codec_type==='video'),v=videos[0];
 if(videos.length!==1||out.streams.some(x=>!['video','data'].includes(x.codec_type))||
    v.codec_name!=='h264'||v.width!==video.width||v.height!==video.height||v.pix_fmt!=='yuv420p'||
    +v.nb_read_packets!==frames||Math.abs(+v.duration-3600)>.01||Math.abs(+v.start_time)>.01||
    out.chapters.length!==(metadata.match(/^\[CHAPTER\]$/gm)||[]).length)
    throw Error('Frame, duration, audio or chapter check failed for '+key+' '+tmp);
 const report={version:1,game:key,type:'referencia',source:source.arquivo,sourceSha256:digest,start:data.start,end:data.end,
   seconds:+v.duration,video:v.codec_name,width:v.width,height:v.height,frames,rate,chapters:out.chapters.length,
   chaptersSha256:manifest,audioStreams:0,sha256:hash(tmp),size:fs.statSync(tmp).size};
 fs.copyFileSync(tmp,target,fs.constants.COPYFILE_EXCL);
 if(hash(target)!==report.sha256)throw Error('Private copy differs from encoded file');
 fs.writeFileSync(receipt,JSON.stringify(report,null,2)+'\n',{flag:'wx'});
 console.log('HOUR_OK',key,frames,report.chapters,report.size,new Date().toISOString());
}
for(const key of selection){
 try{convert(key)}catch(error){console.error(key,error.message);process.exitCode=1}
}
