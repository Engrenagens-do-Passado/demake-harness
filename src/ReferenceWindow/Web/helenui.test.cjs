'use strict'
const assert=require('node:assert/strict')
const {cameraTracks,packGuide}=require('./helenui.cjs')
const view={frame:149,model:0,x:0,y:0,z:0,yaw:0,pitch:0,depthRho:.78,depthSamples:12,weight:.7}
const local={id:0,status:'relative',poses:18,compared:10,medianAngle:.7,p90Angle:1.9,withDepth:13,medianRank:.58}
const world={id:0,status:'accepted',poses:24,overlap:15,test:5,medianError:2,p90Error:10,medianAngle:.4,p90Angle:1.1,scale:28}
const document={schema:'helenui-relative-v1',offset:132,frames:30,step:1,components:[local],poses:[view]}
const tracks=(q={})=>cameraTracks('clip','Clip',{...document,...q})
const absolute={schema:'helenui-alignment-v1',components:[world]}
assert.equal(tracks()[0].relative,true)
assert.equal(tracks()[0].error,null)
assert.equal(tracks()[0].compared,10)
assert.equal(tracks(absolute)[0].heldOut,5)
assert.equal(tracks(absolute)[0].error,2)
assert.equal(tracks(absolute)[0].relative,false)
assert.throws(()=>tracks({schema:'other'}))
assert.throws(()=>tracks({components:[world]}))
assert.throws(()=>tracks({...absolute,components:[local]}))
assert.throws(()=>tracks({components:[{...local,medianRank:.35}]}))
assert.throws(()=>tracks({components:[{...local,compared:7}]}))
assert.throws(()=>tracks({...absolute,components:[{...world,p90Error:17}]}))
assert.throws(()=>tracks({poses:[view,view]}))
assert.throws(()=>tracks({poses:[{...view,frame:162}]}))
assert.throws(()=>tracks({poses:[{...view,depthSamples:11}]}))
assert.throws(()=>tracks({poses:[{...view,x:NaN}]}))
assert.throws(()=>tracks({poses:[{...view,weight:-1}]}))
assert.throws(()=>tracks({poses:[{...view,model:3}]}))
assert.deepEqual(tracks({poses:[{...view,weight:0}]}),[])
assert.deepEqual(tracks({components:[{...local,status:'flow-disagreement'}],poses:[]}),[])
const csv=['frame,features,focal640,support,yawLeftDeg,pitchUpDeg,rollDeg,movementSupport,forward,right,down,errorPx,offset',
'0,0,240,0,0,0,0,0,0,0,0,0,0',
'1,81,240,.93,-1.21,.32,.04,.6,.42,-.9,0,.12,.18',
'2,28,240,.23,1.2,-.7,0,0,0,0,0,.4,0'].join('\r\n')+'\r\n'
const packed=Buffer.from(packGuide(csv,3),'base64')
assert.equal(packed.length,24)
assert.equal(packed[0],0)
assert.equal(packed[8],93)
assert.equal(packed.readInt16LE(9),-121)
assert.equal(packed.readInt16LE(11),32)
assert.deepEqual([packed[13],packed.readInt8(14),packed.readInt8(15)],[60,42,-90])
assert.equal(packed[16],23)
assert.equal(Buffer.from(packGuide(csv.replace('.23,1.2','.379,1.2'),3),'base64')[16],37)
assert.equal(Buffer.from(packGuide(csv.replace('.23,1.2','.38,1.2'),3),'base64')[16],38)
assert.throws(()=>packGuide(csv,2))
assert.throws(()=>packGuide(csv.replace('2,28','3,28'),3))
assert.throws(()=>packGuide(csv.replace('.93','1.5'),3))
assert.throws(()=>packGuide(csv.replace('-1.21','NaN'),3))
assert.throws(()=>packGuide(csv.replace(',.32,',',,'),3))
assert.throws(()=>packGuide(csv.replace(',.42,',',2,'),3))
console.log('HELEN_PUBLIC_CAMERA_OK')
