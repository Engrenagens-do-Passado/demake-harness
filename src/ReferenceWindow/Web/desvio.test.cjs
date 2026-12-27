'use strict'
const assert=require('node:assert/strict')
const {positionChecks}=require('./leituras.cjs')
const run={game:'meia-vida',hz:100,ticks:8,estimate:{Method:'visual-motion-maps-v5'}}
const observations=Array.from({length:9},(_,t)=>[t,30,40,0,0,.8,0,0,'test',80])
const point=Tick=>({Tick,Map:'test',X:0,Y:120,Z:0,Health:76,Armor:22})
const compare=points=>positionChecks(run,observations,points)
// XY in the reference becomes XZ with a Y sign flip and one inch per unit.
assert.deepEqual(compare([point(1),point(1),{...point(5),X:.762,Z:-1.016}]),
 [[1,127,76,22,4],[5,0,76,22,8]])
assert.deepEqual(compare([{...point(1),Map:'other'}]),[])
observations[4][8]='hidden'
observations[6][5]=.49
observations[7][8]='cabin'
assert.deepEqual(compare([point(1),point(4),point(5),point(6),point(7)]),[[1,127,76,22,3],[5,127,76,22,5]])
assert.deepEqual(compare([{...point(7),Map:'cabin'}]),[])
assert.equal(positionChecks({...run,game:'other'},observations,[point(1)]),undefined)
assert.equal(positionChecks({...run,estimate:{Method:'prior'}},observations,[point(1)]),undefined)
assert.throws(()=>compare([point(5),point(1)]))
assert.throws(()=>compare([{...point(1),X:NaN}]))
assert.throws(()=>compare([point(9)]))
assert.deepEqual(positionChecks({...run,hz:2},observations,[point(0)]),[[0,127,76,22,1]])
console.log('POSITION_CHECKS_OK')
