'use strict';
// Read-only playback of the published private collection on this machine.
const fs=require('node:fs'),path=require('node:path'),http=require('node:http');
const {pipeline}=require('node:stream');
const mime=new Map(Object.entries({
 '.html':'text/html; charset=utf-8','.css':'text/css; charset=utf-8','.js':'text/javascript; charset=utf-8',
 '.mp4':'video/mp4','.webm':'video/webm','.png':'image/png','.json':'application/json; charset=utf-8',
 '.csv':'text/csv; charset=utf-8','.hctp':'application/octet-stream','.zip':'application/zip','.md':'text/plain; charset=utf-8'
}));
const proofRoot=process.env.HELEN_PROOFS||'E:/Helena-Helengine/helprojs';
const reviewedVideos=new Map([
 ['comparacao/doom3/original.mp4',path.resolve(proofRoot,'doom3-harness/pinky-live-01/review.mp4')],
 ['comparacao/doom3/pinky-10.mp4',path.resolve(proofRoot,'doom3/dx9-pinky-10-refatorado/helengine.mp4')]
]);
function resolveFile(root,url){
 const route=decodeURIComponent(url.split('?')[0]);
 if(!route.startsWith('/')||/[\\:\x00-\x1f]/.test(route))return;
 const name=route==='/'?'acompanhar.html':route.slice(1);
 if(name.split('/').some(p=>!p||p.startsWith('.')||/[. ]$/.test(p)))return;
 const ext=path.extname(name).toLowerCase();
 const type=name.endsWith('/SHA256SUMS')?'text/plain; charset=utf-8':mime.get(ext);
 if(!type||name==='RESERVAS.md')return;
 if(ext==='.html'&&!['acompanhar.html','index.html'].includes(name))return;
 if(ext==='.js'&&!/^(?:locadora|registro|entradas|primeira-hora\/[\w-]+\/(?:leituras|movimento)|sessoes\/[\w-]+\/teclas)\.js$/.test(name))return;
 // Two reviewed videos from the original private comparison. No directory mount.
 const file=reviewedVideos.get(name)||path.join(root,name);
 if(fs.realpathSync(file)!==file)return;
 const stat=fs.statSync(file);
 if(stat.isFile())return {file,type,size:stat.size,mtime:stat.mtime};
}
function range(value,size){
 const parts=/^bytes=(\d*)-(\d*)$/i.exec(value);
 if(!parts||(!parts[1]&&!parts[2]))return;
 const start=parts[1]?Number(parts[1]):Math.max(0,size-Number(parts[2]));
 const end=parts[1]&&parts[2]?Math.min(Number(parts[2]),size-1):size-1;
 if(start<=end&&start<size)return {start,end};
}
function serve(root,req,res){
 const fail=code=>{res.writeHead(code);res.end()};
 const port=req.socket.localPort;
 const allowed=['127.0.0.1:'+port,'localhost:'+port];
 const {host,origin}=req.headers;
 res.setHeader('X-Content-Type-Options','nosniff');
 res.setHeader('Cross-Origin-Resource-Policy','same-origin');
 res.setHeader('Referrer-Policy','no-referrer');
 res.setHeader('X-Frame-Options','DENY');
 res.setHeader('Cache-Control','private, no-store');
 if(!allowed.includes(host)||origin&&origin!=='http://'+host)return fail(403);
 if(!['GET','HEAD'].includes(req.method)){res.setHeader('Allow','GET, HEAD');return fail(405)}
 let item;
 try{item=resolveFile(root,req.url)}catch{return fail(404)}
 if(!item)return fail(404);
 const {file,type,size,mtime}=item;
 res.setHeader('Accept-Ranges','bytes');
 res.setHeader('Last-Modified',mtime.toUTCString());
 const requested=req.method==='GET'&&req.headers.range;
 const part=requested&&range(requested,size);
 if(requested&&!part){res.setHeader('Content-Range','bytes */'+size);return fail(416)}
 if(part)res.setHeader('Content-Range','bytes '+part.start+'-'+part.end+'/'+size);
 res.setHeader('Content-Type',type);
 res.setHeader('Content-Length',part?part.end-part.start+1:size);
 res.statusCode=part?206:200;
 if(req.method==='HEAD'||!size)return res.end();
 pipeline(fs.createReadStream(file,part||{}),res,()=>{}); // Seeking routinely cancels a stream.
}
async function listen(folder,port){
 const root=fs.realpathSync(folder);
 if(!fs.statSync(path.join(root,'acompanhar.html')).isFile())throw Error('Missing acompanhar.html');
 const server=http.createServer((req,res)=>serve(root,req,res));
 return new Promise((accept,reject)=>{
  server.once('error',reject);
  server.listen(port,'127.0.0.1',()=>accept(server));
 });
}
module.exports={listen};
if(require.main===module){
 const [folder,port='4173']=process.argv.slice(2);
 listen(folder,Number(port)).then(server=>console.log('Locadora em http://localhost:'+server.address().port+'/acompanhar.html'))
  .catch(error=>{console.error(error.message);process.exitCode=1});
}
