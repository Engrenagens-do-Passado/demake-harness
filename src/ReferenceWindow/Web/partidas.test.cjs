'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict');
const {validate}=require('./partidas.cjs');
const sha='ab'.repeat(32);
const base={schema:1,game:'sample',file:'partida.mp4',source:sha,sha256:sha,bytes:2000,seconds:3,frames:90,
 kind:'diagnostico',title:'Pátio',note:'Falta conferir o chão',marks:[[0,4,'Início'],[2.2,7,'Canto']]};
test('diagnostic footage cannot be credited as verified gameplay',()=>{
 assert.doesNotThrow(()=>validate(base,'sample',sha));
 for(const change of [
  {file:'../partida.mp4'},{source:'00'.repeat(32)},{marks:[]},{marks:[[0,null,'?']]},{marks:[[0,3600,'fim']]},
  {marks:[[0,0,'início'],[3,8,'fim']]},{marks:[[2,1,'a'],[1,2,'b']]},{kind:'partida'},
  {seconds:3600,verified:1800},{kind:'modelo'},{kind:'partida',verified:4,code:['source.method']},
  {kind:'partida',verified:1,code:[]},{kind:'partida',verified:1,code:['file.m'],marks:[[1,1,'start']]}
 ])assert.throws(()=>validate({...base,...change},'sample',sha));
 assert.doesNotThrow(()=>validate({...base,kind:'partida',verified:2.5,code:['level::rule']},'sample',sha));
});
