'use strict';
const assert=require('node:assert/strict');
const http=require('node:http');
const {test}=require('node:test');
const {listen}=require('./servir.cjs');
const fs=require('node:fs'),path=require('node:path'),os=require('node:os');
test('private collection, local playback and seeking',async t=>{
 const root=fs.mkdtempSync(path.join(os.tmpdir(),'locadora-'));
 const catalog=path.join(root,'lote'),sub=path.join(catalog,'primeira-hora','cod2');
 fs.mkdirSync(sub,{recursive:true});
 fs.writeFileSync(path.join(catalog,'acompanhar.html'),'front');
 fs.writeFileSync(path.join(sub,'moscow.mp4'),'0123456789');
 fs.writeFileSync(path.join(catalog,'RESERVAS.md'),'private');
 fs.writeFileSync(path.join(root,'other.json'),'private');
 fs.symlinkSync(root,path.join(catalog,'linked'),'junction');
 t.after(()=>fs.rmSync(root,{recursive:true,force:true}));
 const server=await listen(catalog,0);
 t.after(()=>new Promise(resolve=>server.close(resolve)));
 const {port}=server.address();
 assert.equal(server.address().address,'127.0.0.1');
 function request(url,headers={},method='GET'){
  return new Promise((accept,reject)=>{
   http.request({host:'127.0.0.1',port,path:url,headers,method,agent:false},res=>{
    let text='';res.on('data',b=>text+=b);
    res.on('end',()=>accept({code:res.statusCode,text,h:res.headers}));
   }).on('error',reject).end();
  });
 }
 assert.equal((await request('/?jogo=cod2')).text,'front');
 assert.equal((await request('/acompanhar.html?jogo=cod2&video=moscow.mp4',{Host:'localhost:'+port})).text,'front');
 const movie='/primeira-hora/cod2/moscow.mp4';
 const part=await request(movie,{Range:'bytes=3-6'});
 assert.equal(part.text,'3456');assert.equal(part.code,206);
 assert.equal(part.h['content-range'],'bytes 3-6/10');
 assert.equal(part.h['accept-ranges'],'bytes');
 assert.equal(part.h['content-type'],'video/mp4');
 assert.equal((await request(movie,{Range:'bytes=-3'})).text,'789');
 assert.equal((await request(movie,{Range:'bytes=7-'})).text,'789');
 assert.equal((await request(movie,{Range:'bytes=8-99'})).text,'89');
 const bad=await request(movie,{Range:'bytes=10-'});
 assert.equal(bad.code,416);assert.equal(bad.h['content-range'],'bytes */10');
 const head=await request(movie,{},'HEAD');
 assert.equal(head.text,'');assert.equal(head.h['content-length'],'10');
 for(const item of ['/RESERVAS.md','/linked/other.json','/%2e%2e/other.json','/..%5cother.json','/primeira-hora/','/a%00.mp4','/acompanhar.html:bad.json','/%xx'])
  assert.ok((await request(item)).code>=400,item);
 assert.equal((await request(movie,{Host:'example.org'})).code,403);
 assert.equal((await request(movie,{},'POST')).code,405);
 assert.equal((await request(movie,{Origin:'https://example.org'})).code,403);
});
