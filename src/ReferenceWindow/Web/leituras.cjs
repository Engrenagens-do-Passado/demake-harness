// Materialize local script files so a file:// page needs no server or fetch permissions.
'use strict'
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto')
const json=file=>JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''))
const validRatio=x=>Number.isFinite(x)&&x>=0&&x<=1
function moduleFile(file,payload){
 const body='window.locadoraLeitura('+JSON.stringify(payload)+');\n'
 const id=crypto.createHash('sha256').update(body).digest('hex').slice(0,16)
 if(!fs.existsSync(file)||fs.readFileSync(file,'utf8')!==body)fs.writeFileSync(file,body)
 return id
}
function rows(file){
 return fs.readFileSync(file,'utf8').trimEnd().split(/\r?\n/).slice(1).map(s=>s.split(','))
}
function hud(folder,actions){
 const dir=path.join(folder,'hud')
 if(!fs.existsSync(path.join(dir,'intervalos.csv')))return []
 const state=rows(path.join(dir,'intervalos.csv')).map(([at,end,hp,suit,weapon,clip,reserve,q])=>[+at,+end,hp,suit,weapon,clip,reserve,+q])
 if(!state.length||state[0][0]!==0||state.at(-1)[1]!==3600||state.some(([a,b],i)=>!(a<b)||i&&a!==state[i-1][1]))throw Error('Invalid HUD intervals')
 const name={fire:'Disparo provável',reload:'Reposição de munição',switch:'Arma visível'}
 const weaponName=w=>({weapon_9mmAR:'MP5',weapon_crowbar:'Pé de cabra',weapon_shotgun:'Espingarda',
  weapon_9mmhandgun:'Pistola',weapon_handgrenade:'Granada'})[w]||w
 for(const [at,end,kind,gun,from,to,n,q] of rows(path.join(dir,'eventos.csv'))){
  if(!name[kind]||!validRatio(+q)||!(+at>=0&&+end>+at&&+end<=3600))throw Error('Invalid HUD action')
  const action=name[kind]+' · '+weaponName(gun)
  const evidence=kind==='switch'?'A arma aparece ou muda no visor.':'Contador de munição de '+from+' para '+to+'. A variação estimada é de '+n+'.'
  actions.push({at:+at,action,confidence:+q,uncertainty:null,evidence,hud:true})
 }
 return state
}
function readings(folder,key){
 const file=path.join(folder,'entradas-visiveis.json')
 if(!fs.existsSync(file))return
 const {game,source,spans,actions}=json(file)
 if(game!==key || source!=='referencia.mp4'||!Array.isArray(spans)||!Array.isArray(actions))throw Error('Wrong observation file for '+key)
 for(const [i,x] of spans.entries()){
  if(!(x.start>=0&&x.end<=3600&&x.start<x.end&&x.start>=(i?spans[i-1].end:0)&&x.label&&
   ['menu','cinematic','loading','dialogue','vehicle','gameplay','unknown'].includes(x.mode)&&validRatio(x.confidence)))
     throw Error('Invalid interval '+key+'/'+i)
 }
 for(const [i,x] of actions.entries()){
  if(!(x.at>=0&&x.at<3600&&x.at>=(i?actions[i-1].at:0)&&x.action&&x.evidence&&validRatio(x.confidence)&&
     (x.uncertainty==null||Number.isFinite(x.uncertainty)&&x.uncertainty>=0)))throw Error('Invalid action '+key+'/'+i)
 }
 const observed=actions.length
 const states=key==='meia-vida'?hud(folder,actions):[]
 actions.sort((a,b)=>a.at-b.at)
 const helen=require('./helenui.cjs').readProfile(folder,key)
 const id=moduleFile(path.join(folder,'leituras.js'),{id:key,actions,spans,states,helen})
 const summary={id,observed,actions:actions.length,spans:spans.length,states:states.length}
 if(helen)summary.helen={frames:helen.frames,cues:helen.cues.length,observed:helen.observed,
  ambiguous:helen.ambiguous,depth:!!helen.depth,poses:helen.cameras.reduce((n,c)=>n+c.frames.length,0)}
 const motion=path.join(folder,'movimento.json')
 if(fs.existsSync(motion)){
  const report=json(motion),movie=json(path.join(folder,'referencia.json'))
  if(report.sourceSha256!==movie.sha256 || report.frames!==movie.frames || report.game!==key ||
     !fs.existsSync(path.join(folder,'movimento.js')) || !fs.existsSync(path.join(folder,'movimento.csv')) ||
     crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex')!==report.annotationsSha256)
     throw Error('Motion series has wrong source for '+key)
  summary.motion=report.hash.slice(0,16)
 }
 return summary
}

// The v5 reference uses map XY in inches, while checkpoints use engine XZ in metres.
// Never bridge a gap in the pose observations, a scene boundary or a moving cabin.
function positionChecks(run,samples,points){
 if(run.game!=='meia-vida'||run.estimate?.Method!=='visual-motion-maps-v5')return
 const valid=(t,map)=>{
  const s=samples[t]
  return s?.[8]===map&&map!=='hidden'&&map!=='cabin'&&+s[5]>=.5&&+s[5]<=1&&
   [s[1],s[2]].every(v=>String(v).trim()!==''&&Number.isFinite(+v))
 }
 const checks=[]
 let last=-1
 for(const {Tick:t,Map:map,X,Z,Health,Armor} of points){
  if(!Number.isSafeInteger(t)||t<0||t>run.ticks||t<last||!map||
     ![X,Z,Health,Armor].every(Number.isFinite))throw Error('Invalid route checkpoint')
  last=t
  if(!valid(t,map))continue
  const cm=Math.round(100*Math.hypot(samples[t][1]*.0254-X,samples[t][2]*.0254+Z))
  const prev=checks.at(-1)
  if(prev?.[0]===t)checks.pop()
  else if(prev&&prev[4]>=t)prev[4]=t-1
  let end=t
  while(end<run.ticks&&end+1<t+run.hz&&valid(end+1,map))end++
  checks.push([t,cm,Health,Armor,end])
 }
 return checks
}
function commands(folder,run,points){
 const tape=fs.readFileSync(path.join(folder,'route.hctp'))
 const offset=32+tape.readUInt16LE(6)
 if(tape.toString('ascii',0,4)!=='HCTP'||tape.length!==offset+run.ticks*32+32||
    !tape.subarray(-32).equals(crypto.createHash('sha256').update(tape.subarray(0,-32)).digest()))
  throw Error('Incompatible Helengine command tape')
 const samples=rows(path.join(folder,'observations.csv')).slice(1)
 const column=run.spaceFirst?6:5
 if(samples.length!==run.ticks+1||samples.some((s,i)=>+s[0]!==i))throw Error('Truncated observation series')
 const switches=[],aim=[]
 for(let i=0;i<run.ticks;i++){
  const at=offset+32*i
  const f=tape.readFloatLE(at),r=tape.readFloatLE(at+4)
  const pressed=Number(tape.readBigUInt64LE(at+16)),held=Number(tape.readBigUInt64LE(at+24))
  const last=switches.at(-1)
  if(!last||f!==last[1]||r!==last[2]||pressed!==last[3]||held!==last[4])switches.push([i,f,r,pressed,held])
  // Each recorded video frame is shown after the fourth 100 Hz command.
  if(i%4===3||i===run.ticks-1){
   const yaw=Math.round(tape.readFloatLE(at+8)*1800/Math.PI)
   const pitch=Math.round(tape.readFloatLE(at+12)*1800/Math.PI)
   const weight=Number(samples[i+1][column])
   if(!validRatio(weight))throw Error('Invalid observation support')
   aim.push([yaw,pitch,Math.round(weight*100)])
  }
 }
 const checks=positionChecks(run,samples,points)
 return moduleFile(path.join(folder,'teclas.js'),{id:'run-'+run.id,switches,aim,checks,hz:run.hz,ticks:run.ticks,firstBlock:run.firstBlock})
}
// This recording was made by the native player. Its input stream is sampled
// at 60 Hz, two updates per frame. Values in the trace are relative to spawn.
function arrival(folder,run){
 if(run.control)return hangar(folder,run)
 const csv=fs.readFileSync(path.join(folder,'track.csv'),'utf8').split(/\r?\n/,run.ticks+1)
 if(csv.length!==run.ticks+1 || !csv[0].includes('pair,yawLeftDeg,pitchUpDeg,angleSupport,forwardGuess,rightGuess,axisConfidence'))
  throw Error('Missing native input track')
 const switches=[],aim=[]
 let yaw=180,up=0
 for(let i=0;i<run.ticks;i++){
  const row=csv[i+1].split(',')
  const [left,rise,quality,f,r,weight]=row.slice(6,12).map(Number)
  if(+row[0]!==i || +row[2]!==0 || Math.abs(+row[1]-i/run.hz)>.0001 ||
     row.slice(6,12).some(x=>!x||!Number.isFinite(+x)) || row.length!==14 ||
     !validRatio(quality)||!validRatio(weight)||Math.abs(f)>1||Math.abs(r)>1||
     Math.abs(left)>=12||Math.abs(rise)>=11)
    throw Error('Invalid native input at '+i)
  yaw+=left
  up+=rise
  const prior=switches.at(-1)
  if(!prior||f!==prior[1]||r!==prior[2])switches.push([i,f,r,0,0])
  if((i+1)%run.stride===0)aim.push([Math.round(yaw*10),Math.round(up*10),Math.round(100*quality),Math.round(100*weight)])
 }
 return moduleFile(path.join(folder,'teclas.js'),{id:'run-'+run.id,switches,aim,hz:run.hz,ticks:run.ticks,stride:run.stride})
}
// Longer native runs already have absolute angles. The recorded pitch uses
// positive down, while the review page shows positive elevation.
function hangar(folder,run){
 const csv=rows(path.join(folder,'control.csv')),eyes=rows(path.join(folder,'eyes.csv'))
 const switches=[],aim=[]
 if(run.hz!==60||run.stride!==2||csv.length!==run.ticks||eyes.length!==1+run.ticks/run.stride)
   throw Error('Native duration mismatch')
 for(const [i,row] of eyes.entries()){
  const [step,t,x,y,z,frame,pixels]=row
  if(row.length!==7||row.slice(0,5).some(v=>!v||!Number.isFinite(+v))||
     +step!==i*run.stride||Math.abs(+t-step/run.hz)>.00001||
     (i?(frame!==String(i-1)||!/^[a-f0-9]{64}$/.test(pixels)):(frame||pixels)))
    throw Error('Invalid eye sample at '+i)
 }
 let gaps=0,gap=false
 for(const [i,row] of csv.entries()){
  const [tick,time,f,r,yaw,pitch,fire,axis,angle]=row.slice(0,9).map(Number)
  const method=row[9],mask=fire?4:0
  if(row.length!==10||row.slice(0,9).some(x=>!x||!Number.isFinite(+x))||tick!==i||
     Math.abs(time-i/run.hz)>.00001||Math.abs(f)>1||Math.abs(r)>1||Math.abs(pitch)>90||
     ![0,1].includes(fire)||!validRatio(angle)||!validRatio(axis)||
     !['continuous','survey','survey-gap'].includes(method)||(i<run.continuous)!==(method==='continuous'))
   throw Error('Invalid native command at '+i)
  if(method==='survey-gap'){gaps++;gap=true}
  const prior=switches.at(-1)
  if(!prior||prior[1]!==f||prior[2]!==r||prior[4]!==mask)switches.push([i,f,r,mask,mask])
  if((i+1)%run.stride===0){
   aim.push([Math.round(yaw*10),Math.round(-pitch*10),Math.round(angle*100),Math.round(axis*100),gap?1:0])
   gap=false
  }
 }
 if(gaps!==run.gaps)throw Error('Missing input gap labels')
 return moduleFile(path.join(folder,'teclas.js'),{id:'run-'+run.id,switches,aim,hz:run.hz,ticks:run.ticks,stride:run.stride,control:true})
}
module.exports={readings,commands,arrival,positionChecks}
