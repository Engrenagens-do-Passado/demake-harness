'use strict'
const assert=require('node:assert/strict')
const fs=require('node:fs')
const vm=require('node:vm')
const nodes=new Map()
function element(){
 return {classList:{remove(){}},parentElement:{classList:{remove(){}}},
  getAttribute:()=>null,querySelectorAll:()=>[],remove(){},append(){},replaceChildren(){}}
}
function get(id){
 if(!nodes.has(id))nodes.set(id,element())
 return nodes.get(id)
}
const game={key:'test'},run={id:'sample',commandRevision:'1'}
const block={id:'run-sample',ticks:6100,hz:100,
 switches:[[0,0,0,0,0],[6004,0,0,4,0],[6005,0,0,0,0]],
 aim:Array.from({length:1525},(_,i)=>[i===1501?470:40,0,90])}
const window={}
const document={getElementById:get,createElement:element,head:{append(s){
 document.currentScript=s
 window.locadoraLeitura(block)
 document.currentScript=null
 s.onload()
}}}
vm.runInNewContext(fs.readFileSync(require.resolve('./entradas.js'),'utf8'),{window,document,cancelAnimationFrame(){}})
;(async()=>{
 let draw
 const v={currentTime:0,duration:.08,paused:true,addEventListener(_,fn){draw=fn},removeEventListener(){}}
 await window.leituras.open(game,v,run,null,message=>assert.fail(message),false,undefined,null,60)
 assert.equal(get('traceTime').textContent,'01:00,0')
 const check=(t,shot)=>{
  v.currentTime=t
  draw()
  assert.equal(get('keyLabel').textContent.includes('Ataque'),shot,'clip time '+t)
  assert.equal(get('angles').textContent.includes('47,0°'),shot,'view at '+t)
 }
 // Truncated media timestamps can fall one microsecond before a frame.
 check(.0399,false)
 check(.039999,true)
 check(.04,true)
 check(.08,true)
 check(0,false)
 console.log('CLIP_COMMANDS_OK offset edge attack end rewind')
})().catch(e=>{console.error(e);process.exitCode=1})
