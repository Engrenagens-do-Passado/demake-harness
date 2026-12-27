// Build an unordered set of HELE camera centers and a separate list of video frames.
// Positions are search hints only. Neither commands nor timings pass from a route.
'use strict'
const fs=require('node:fs')
const path=require('node:path')
const [folder,annotations,destination,step='6',observations]=process.argv.slice(2)
const read=name=>JSON.parse(fs.readFileSync(name,'utf8').replace(/^\uFEFF/,''))
if(!folder || !annotations || !destination || !Number.isInteger(+step) || +step<1)
 throw new Error('Use node Locators.cjs <surface-folder> <annotations> <new-folder> [frame-step] [HELE route.json]')
const events=read(annotations)
if(events.game!=='meia-vida'||events.source!=='referencia.mp4')throw new Error('Expected the local 30 Hz Meia-Vida reference')
const spans=events.spans.filter(s=>s.mode==='loading')
const centers=observations?read(observations).Checkpoints:[]
const frames=new Map()
let current='c0a0',start=0
for(const span of [...spans,{start:3600}]){
 const a=Math.round(start*30),b=Math.round(span.start*30)
 if(a>b||b>108000)throw new Error('Invalid transition')
 if(!frames.has(current))frames.set(current,[])
 const set=frames.get(current)
 for(let f=a;f<b;f+=+step)set.push(f)
 if(span.start===3600)break
 const pair=span.label.match(/\bde (c[01]a\d[a-z]?) para (c[01]a\d[a-z]?)\b/i)
 if(!pair||pair[1]!==current)throw new Error('Ambiguous map transition '+span.label)
 current=pair[2]
 start=span.end
}
fs.mkdirSync(destination)
const summary=[]
for(const [name,ids] of frames){
 if(name.startsWith('c0')&&name!=='c0a0e')continue
 const data=read(path.join(folder,name+'.json'))
 if(data.map!==name||!(data.scale>0))throw new Error('Bad feature manifest')
 const c=[],s=data.scale
 function insert(x,y,z,distance){
  if(![x,y,z].every(Number.isFinite))throw new Error('Invalid camera')
  if(c.some(p=>Math.hypot(p[0]-x,p[1]-y,(p[2]-z)*1.9)<distance))return
  c.push([x,y,z].map(v=>Math.round(v*1000)/1000))
 }
 for(const node of data.nodes||[])insert(node.X/s,-node.Z/s,node.Y/s+64,88)
 const navigation=c.length
 for(const point of centers.filter(o=>o.Map===name))insert(point.X/s,-point.Z/s,point.Y/s+(point.Crouched?12:28),105)
 if(!c.length)throw new Error('No search hints for '+name)
 c.sort((a,b)=>a[0]-b[0]||a[1]-b[1]||a[2]-b[2])
 const views=c.flatMap(p=>[0,90,180,270].map(yaw=>[...p,yaw,-4].join(',')))
 const write=(postfix,rows)=>fs.writeFileSync(path.join(destination,name+postfix),rows.join('\n')+'\n',{flag:'wx'})
 write('.views',views)
 write('.frames',ids)
 summary.push({name,navigation,centers:c.length,views:views.length,samples:ids.length})
}
fs.writeFileSync(path.join(destination,'coverage.json'),JSON.stringify(summary,null,2)+'\n',{flag:'wx'})
console.table(summary)
