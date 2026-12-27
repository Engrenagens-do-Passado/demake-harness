'use strict'
// Compact, read-only HelenUI evidence for the local review page.
// Keep media, images, patch data and the full measurements outside Git.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto')
const json=f=>JSON.parse(fs.readFileSync(f,'utf8').replace(/^\uFEFF/,''))
const check=(ok,message)=>{if(!ok)throw Error('HelenUI · '+message)}
function hash(filename){
 const h=crypto.createHash('sha256'),buf=Buffer.allocUnsafe(1<<20)
 const f=fs.openSync(filename,'r')
 try{
  for(let n;(n=fs.readSync(f,buf))>0;)h.update(buf.subarray(0,n))
 }finally{fs.closeSync(f)}
 return h.digest('hex')
}
const short=n=>Math.round(n*1000)/1000
const safe=id=>typeof id==='string'&&/^[a-z][a-z0-9-]{0,55}$/.test(id)

function timeline(source,report,plan,proof){
 const {frames,sha256,game,rate}=source,s=report.source
 const [n,d=1]=String(rate).split('/').map(Number)
 check(s.slug===game&&s.sha256===sha256&&s.frames===frames&&report.first===0&&
  report.end===frames&&report.stride===1&&report.samples===frames&&s.numerator===n&&s.denominator===d,
  'clock or source mismatch')
 check(proof.slug===game&&proof.sha256===sha256&&proof.otherHits===0&&proof.uniform===256&&
  proof.profileSha256===report.profileSha256&&proof.zipSha256===report.archiveSha256,
  'wrong recognition evidence')
 const cues=plan.anchors.map(a=>[a.id,a.name,a.kind,a.frame])
 const ids=new Map(cues.map(([id],i)=>[id,i]))
 check(plan.slug===game&&ids.size===cues.length&&ids.size>0&&proof.signals.length===ids.size,'wrong cues')
 for(const [id,name,kind,frame] of cues){
  const result=proof.signals.find(c=>c.id===id)
  check(safe(id)&&name&&Number.isInteger(frame)&&frame>=0&&frame<frames&&result?.frame===frame&&
    result.kind===kind&&result.self===1&&result.near>0&&result.cross===0,'unverified cue '+id)
 }
 let next=0,observed=0,ambiguous=0
 const verified=new Set()
 const runs=report.runs.map(({start,end,signals})=>{
  check(start===next&&Number.isInteger(end)&&end>start&&end<=frames&&new Set(signals).size===signals.length&&
    signals.every(x=>ids.has(x)),'gap or unknown cue at '+start)
  const picked=signals.map(x=>ids.get(x))
  if(picked.length)observed+=end-start
  if(picked.filter(i=>cues[i][2]==='screen').length>1)ambiguous+=end-start
  for(const i of picked)if(cues[i][3]>=start&&cues[i][3]<end)verified.add(i)
  next=end
  return [start,...picked]
 })
 check(next===frames&&observed===report.visible&&ambiguous===report.ambiguous&&verified.size===cues.length,
   'incomplete scan')
 return {n,d,frames,cues,runs,observed,ambiguous}
}
function cameraTracks(id,title,q){
 const relative=q.schema==='helenui-relative-v1'
 check((relative||q.schema==='helenui-alignment-v1')&&Number.isInteger(q.offset)&&q.offset>=0&&
   Number.isInteger(q.frames)&&q.frames>0&&Number.isInteger(q.step)&&q.step>0,'camera schema')
 const picked=new Map(),result=[]
 for(const m of q.components){
  if(m.status!=='relative'&&m.status!=='accepted')continue
  check((m.status==='relative')===relative&&Number.isInteger(m.id)&&!picked.has(m.id)&&m.poses>=10&&
   Number.isFinite(m.medianAngle)&&m.medianAngle>=0&&m.medianAngle<=1&&
   Number.isFinite(m.p90Angle)&&m.p90Angle>=m.medianAngle&&m.p90Angle<=2,'camera orientation audit')
  if(relative){
   check(m.compared>=8&&m.compared*5>=m.poses-1&&m.withDepth>=8&&m.withDepth*2>=m.poses&&
    m.medianRank>=.5&&m.medianRank<=1,'camera flow audit')
  }else{
   check(m.test>=3&&m.overlap>=8&&m.scale>0&&Number.isFinite(m.scale)&&Number.isFinite(m.medianError)&&
    m.medianError>=0&&m.medianError<=6&&m.p90Error>=m.medianError&&m.p90Error<=12,'camera landmark audit')
  }
  picked.set(m.id,m)
 }
 check(q.poses.every(p=>picked.has(p.model)&&Number.isFinite(p.weight)&&p.weight>=0&&p.weight<=1),'pose outside approved track')
 for(const model of picked.values()){
  let prev=-1
  const frames=q.poses.filter(p=>p.model===model.id&&p.weight>0).map(p=>{
   check(Number.isInteger(p.frame)&&p.frame>=q.offset&&p.frame<q.offset+q.frames&&p.frame>prev&&
     (p.frame-q.offset)%q.step===0&&p.depthRho>=.25&&p.depthRho<=1.000001&&p.depthSamples>=12&&
     [p.x,p.y,p.z,p.yaw,p.pitch].every(Number.isFinite)&&Math.abs(p.pitch)<=90,'invalid camera measurement')
   prev=p.frame
   return [p.frame,...[p.x,p.y,p.z,p.yaw,p.pitch,p.depthRho].map(short)]
  })
  if(frames.length)result.push({id,title,step:q.step,component:model.id,frames,relative,guided:!!q.guideSha256,
    heldOut:relative?null:model.test,compared:relative?model.compared:null,
    error:relative?null:short(model.medianError),angle:short(model.medianAngle)})
 }
 result.sort((a,b)=>a.frames[0][0]-b.frames[0][0])
 if(result.length>1)result.forEach((r,i)=>r.title+=' · '+(i+1)+'/'+result.length)
 return result
}

// Keep the 30/60 Hz sample clock on file:// without shipping the full CSV.
// Eight bytes per frame, with signed angles stored as hundredths of a degree.
function packGuide(csv,frames){
 const lines=csv.trimEnd().split(/\r?\n/)
 check(lines[0]==='frame,features,focal640,support,yawLeftDeg,pitchUpDeg,rollDeg,movementSupport,forward,right,down,errorPx,offset'&&
  Number.isInteger(frames)&&frames>0&&lines.length===frames+1,'bad guide header or length')
 const bytes=Buffer.alloc(frames*8)
 const support=q=>q<.38?Math.min(37,Math.round(q*100)):Math.round(q*100)
 for(let i=0;i<frames;i++){
  const cells=lines[i+1].split(','),row=cells.map(Number)
  const [frame,count,focal,q,yaw,pitch,roll,m,forward,right,down,error,shift]=row
  check(cells.length===13&&cells.every(s=>s.trim()!=='')&&row.every(Number.isFinite)&&frame===i&&
    Number.isInteger(count)&&count>=0&&count<=4096&&focal>=120&&focal<=1600&&q>=0&&q<=1&&m>=0&&m<=q&&
    Math.hypot(yaw,pitch,roll)<=24.001&&Math.hypot(forward,right,down)<=1.001&&error>=0&&shift>=0&&shift<=1.25&&
    (q===0?yaw===0&&pitch===0&&m===0:count>=24),'bad guide sample '+i)
  const j=i*8
  bytes[j]=support(q)
  bytes.writeInt16LE(Math.round(yaw*100),j+1)
  bytes.writeInt16LE(Math.round(pitch*100),j+3)
  bytes[j+5]=support(m)
  bytes.writeInt8(Math.round(forward*100),j+6)
  bytes.writeInt8(Math.round(right*100),j+7)
 }
 return bytes.toString('base64')
}

function readProfile(folder,key){
 const h=path.join(folder,'helenui'),f=name=>path.join(h,name)
 if(!fs.existsSync(f('helenui.json')))return null
 const movie=json(path.join(folder,'referencia.json')),proof=json(f('validation.json'))
 check(safe(key)&&key===movie.game&&hash(f('locadora-'+key+'.helenui.zip'))===proof.zipSha256,'archive mismatch')
 const data=timeline(movie,json(f('helenui.json')),json(f('recipe.json')),proof)
 data.cameras=[]
 if(fs.existsSync(f('profundidade.json'))){
  const meta=json(f('profundidade.json')),v=f('profundidade.mp4')
  check(meta.sourceSha256===movie.sha256&&meta.frames===data.frames&&meta.rate===data.n+'/'+data.d&&
   meta.audioStreams===0&&meta.size===fs.statSync(v).size&&hash(v)===meta.sha256,'depth mismatch')
  data.depth={model:meta.model,rev:meta.sha256.slice(0,16)}
 }
 if(fs.existsSync(f('guia.json'))){
  const m=json(f('guia.json')),file=f('guia.csv')
  check(data.depth&&m.schema==='helenui-guide-v1'&&m.game===key&&m.sourceSha256===movie.sha256&&
    m.frames===data.frames&&m.numerator===data.n&&m.denominator===data.d&&
    m.depthSha256===json(f('profundidade.json')).sha256&&m.profileSha256===proof.profileSha256&&
    m.scanSha256===hash(f('helenui.json'))&&m.flowSha256===hash(path.join(folder,'movimento.csv'))&&
    m.csvSha256===hash(file)&&m.lensSha256===(fs.existsSync(f('lente.json'))?hash(f('lente.json')):null)&&
    Number.isInteger(m.strong)&&m.strong>=0&&m.strong<=m.usable&&m.usable<=m.frames,'wrong motion guide')
  data.guide={strong:m.strong,sha256:m.csvSha256,bytes:packGuide(fs.readFileSync(file,'utf8'),m.frames)}
 }
 if(fs.existsSync(f('camera.json')))for(const {id,title} of json(f('camera.json'))){
  check(/^[a-zA-Z][a-zA-Z0-9-]{0,47}$/.test(id)&&title,'camera index')
  const ref=name=>f(path.join('camera',id,name)),q=json(ref('poses.json'))
  const receipt=json(ref('origem.json'))
  check(data.depth&&receipt.game===key&&receipt.sourceSha256===movie.sha256&&
    receipt.first===q.offset&&receipt.end===q.offset+q.frames&&receipt.files['poses.json']===hash(ref('poses.json'))&&
    Math.abs(q.fps-data.n/data.d)<1e-5&&q.offset+q.frames<=movie.frames&&
    q.trackSha256===hash(ref('track.json'))&&q.depthSha256===hash(ref('depth.mp4')),'camera evidence mismatch')
  if(q.schema==='helenui-relative-v1'){
   check(q.game===key&&q.sourceSha256===movie.sha256&&q.flowSha256===hash(path.join(folder,'movimento.csv')),'wrong flow source')
   if(q.guideSha256)check(data.guide&&data.guide.sha256===q.guideSha256,'wrong depth motion guide')
  }else check(q.marksSha256===hash(ref('marcos.csv')),'wrong camera anchors')
  data.cameras.push(...cameraTracks(id,title,q))
 }
 data.cameras.sort((a,b)=>a.frames[0][0]-b.frames[0][0])
 return data
}
module.exports={readProfile,timeline,cameraTracks,packGuide}
