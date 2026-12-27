// Build a standalone private page from completed route receipts and the existing local catalogue.
// node publicar.cjs <collection> [<recording> <project> <run-id> <title> [<note>] [<verified replay>]]
const fs=require('node:fs'), path=require('node:path'), crypto=require('node:crypto');
const {readings,commands,arrival}=require('./leituras.cjs');
const [collection,recording,game,id,title,note='',repeat]=process.argv.slice(2);
if(!collection)throw Error('Pass the catalogue directory');
const root=fs.realpathSync(collection), media=path.join(root,'sessoes');
const read=file=>JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''));
const digest=f=>{
 const hash=crypto.createHash('sha256'),file=fs.openSync(f,'r'),buffer=Buffer.allocUnsafe(1024*1024);
 try{for(let n;(n=fs.readSync(file,buffer,0,buffer.length,null))>0;)hash.update(buffer.subarray(0,n))}
 finally{fs.closeSync(file)}
 return hash.digest('hex');
};
const catalogue=read(path.join(root,'catalogo.json'));
const refs=read(path.join(root,catalogue.longplays));
const entries=require('./catalogo.cjs').entriesByNumber(catalogue);
const games=[...entries].map(([number,entry])=>{
 const video=refs.referencias.find(v=>v.catalogo===number && v.original===entry.original && v.verificacao?.audioStreams===0 && v.arquivo);
 return {key:entry.projeto||'jogo-'+number,name:entry.apelido,original:entry.original,platform:entry.plataforma,
  step:entry.etapa,info:entry.observacao,ref:video && /^videos\/[\w .()-]+\.(?:mp4|webm|mkv)$/i.test(video.arquivo)?'longplays/'+video.arquivo:null};
});
fs.mkdirSync(media,{recursive:true});
if(recording){
 if(!/^[a-z0-9][a-z0-9_-]{0,79}$/.test(id)||!games.some(g=>g.key===game)||!title)throw Error('Unexpected game, run id or title');
 const input=fs.realpathSync(recording), folder=path.join(media,id), full=name=>path.join(input,name);
 const report=read(full('route.json')), fin=report.Final, freq=report.Frequency;
 if(!fin?.Map||!Number.isInteger(fin.Tick)||!(freq>0)||!report.Checkpoints.length)throw Error('Incomplete recording');
 const files=fs.readdirSync(input).filter(f=>/^\d{3,}-\d{6,}-[\w-]+\.png$/.test(f)).sort();
 const marks=report.Marks.filter(m=>m.Shot);
 if(!marks.length||marks.length!==files.length)throw Error('Incomplete screenshots');
 const shots=marks.map((mark,i)=>{
   const frame=files[i],match=frame.match(/^(\d+)-(\d+)-([a-z0-9_]+)-([\w-]+)\.png$/i);
   if(!match||+match[1]!==i+1||+match[2]!==mark.Tick||match[4]!==mark.Shot)throw Error('Shot mismatch '+frame);
   const state=report.Checkpoints.find(s=>s.Tick===mark.Tick&&s.Map===match[3]);
   if(!state)throw Error('No observation '+frame);
   return [frame,state.Tick,state.Map,mark.Shot,state.Health,state.Armor,state.Weapon,state.Clip,state.Reserve];
 });
 const videos=fs.readdirSync(input).flatMap(f=>{
   const m=f.match(/^video-(\d+)-(\d+)\.mp4$/);
   if(!m)return [];
   const probe=require('node:child_process').execFileSync('ffprobe',['-v','error','-count_packets','-show_entries','stream=codec_type,codec_name,width,height,nb_read_packets,avg_frame_rate,duration','-of','json',full(f)],{windowsHide:true,encoding:'utf8'});
   const {streams}=JSON.parse(probe), s=streams[0];
   if(streams.length!==1||s.codec_type!=='video'||s.codec_name!=='h264'||s.avg_frame_rate!=='25/1'||+s.nb_read_packets*freq!==(m[2]-m[1])*25||+m[2]>fin.Tick)throw Error('Bad clip '+f);
   return [{file:f,start:+m[1],end:+m[2],width:s.width,height:s.height,frames:+s.nb_read_packets,fps:25}];
 });
 const proof=[...files,'route.json','route.hctp'];
 if(fs.existsSync(full('view.json')))proof.push('view.json');
 const items=[...proof,...videos.map(v=>v.file)];
 if(report.Estimate){
   const observed=report.Estimate;
   const source=read(path.join(root,'primeira-hora',game,'referencia.json'));
   if(!repeat || observed.SourceSha256.toLowerCase()!==source.sha256.toLowerCase() ||
      observed.ObservationsSha256.toLowerCase()!==digest(full('observations.csv')) ||
      observed.Samples!==fin.Tick+1 || observed.Weak<0 || observed.Weak>observed.Samples ||
      observed.Moving<0 || observed.Moving>fin.Tick || !observed.Method)
     throw Error('Recording does not match the observations or video');
   items.push('observations.csv');
 }
 if(repeat)for(const name of proof)if(digest(full(name))!==digest(path.join(repeat,name)))throw Error('Replay differs at '+name);
 const result={game,id,title,note,at:fs.statSync(full('route.json')).mtime.toISOString(),start:report.StartScene||null,
  hz:freq,finish:fin.Map,ticks:fin.Tick,hp:fin.Health,suit:fin.Armor,events:report.Events.length,points:report.Checkpoints.length,
  crossings:report.Events.filter(e=>e.Name.startsWith('crossed ')).length,shots,videos,replay:repeat?proof.length:0,profile:report.Profile};
 if(report.Estimate)result.estimate=report.Estimate;
 if(fs.existsSync(path.join(folder,'ficha.json')) && read(path.join(folder,'ficha.json')).game!==game)throw Error('Different game already recorded');
 fs.mkdirSync(folder,{recursive:true});
 let sums='';
 for(const name of items){
   const dest=path.join(folder,name), hash=digest(full(name));
   if(!fs.existsSync(dest))fs.copyFileSync(full(name),dest,fs.constants.COPYFILE_EXCL);
   if(digest(dest)!==hash)throw Error('Different recording or copy error at '+dest);
   sums+=hash+'  '+name+'\n';
 }
 fs.writeFileSync(path.join(folder,'SHA256SUMS'),sums);
 fs.writeFileSync(path.join(folder,'ficha.json'),JSON.stringify(result));
 console.log('RECORD_OK',id,shots.length,'shots',videos.length,'clips',result.replay,'matched');
}
const runs=fs.readdirSync(media,{withFileTypes:true}).flatMap(dir=>{
 if(!dir.isDirectory()||!/^[\w-]+$/.test(dir.name))return [];
 const meta=path.join(media,dir.name,'ficha.json');
 if(!fs.existsSync(meta))return [];
 const run=read(meta),view=path.join(media,dir.name,'view.json');
 if(run.estimate){
   const {Estimate:check,Checkpoints:points}=read(path.join(media,dir.name,'route.json'));
   if(JSON.stringify(check)!==JSON.stringify(run.estimate) ||
      digest(path.join(media,dir.name,'observations.csv'))!==check.ObservationsSha256.toLowerCase() ||
      read(path.join(root,'primeira-hora',run.game,'referencia.json')).sha256!==check.SourceSha256.toLowerCase())
      throw Error('Invalid estimated source for '+dir.name);
   run.commandRevision=commands(path.join(media,dir.name),run,points);
 }
 if(run.id!==dir.name||!games.some(g=>g.key===run.game))throw Error('Unrecognised recording '+dir.name);
 if(fs.existsSync(view)){
  const angles=read(view);
  if('maxYawExcursion' in angles&&(
     !Number.isFinite(angles.maxYawExcursion)||angles.maxYawExcursion<0||
     ![angles.startTick,angles.endTick,angles.windowTicks].every(Number.isSafeInteger)||
     angles.startTick<0||angles.endTick>run.ticks||angles.endTick<angles.startTick||
     angles.windowTicks<=0||angles.endTick-angles.startTick>angles.windowTicks))
     throw Error('Invalid horizontal turn interval in '+dir.name);
  if('maxUninterruptedYaw' in angles&&(
     ![angles.maxUninterruptedYaw,angles.pauseRate].every(n=>Number.isFinite(n)&&n>=0)||
     ![angles.sweepStart,angles.sweepEnd,angles.pauseTicks].every(Number.isSafeInteger)||
     angles.sweepStart<0||angles.sweepEnd>run.ticks||angles.sweepStart>angles.sweepEnd||angles.pauseTicks<=0))
     throw Error('Invalid continuous turn interval in '+dir.name);
  if('maxDirectedYaw' in angles&&(
     ![angles.maxDirectedYaw,angles.maxUninterruptedYaw,angles.reversalDegrees].every(n=>Number.isFinite(n)&&n>=0)||
     ![angles.directedStart,angles.directedEnd,angles.reversalTicks].every(Number.isSafeInteger)||
     angles.directedStart<0||angles.directedEnd>run.ticks||angles.directedEnd<angles.directedStart||
     angles.reversalTicks<=0||angles.reversalDegrees<=0||angles.maxDirectedYaw>angles.maxUninterruptedYaw+1e-6))
     throw Error('Invalid directed turn interval in '+dir.name);
  if(angles.frequency!==run.hz||angles.ticks!==run.ticks||
    ![angles.maxTurn,angles.maxYawTravelPerSecond].every(n=>Number.isFinite(n)&&n>=0)||
    angles.routeSha256?.toLowerCase()!==digest(path.join(media,dir.name,'route.json')))
     throw Error('Camera report does not match session '+dir.name);
  run.view=angles;
 }
 return [run];
}).sort((a,b)=>b.at.localeCompare(a.at));
const firstHour=path.join(root,'primeira-hora');
const batchFile=path.join(firstHour,'lote.json');
const batch=fs.existsSync(batchFile)?read(batchFile):[];
if(new Set(batch).size!==batch.length)throw Error('Duplicate game in batch');
for(const key of batch){
 const game=games.find(g=>g.key===key);
 if(!game || !/^[a-z0-9_-]+$/.test(key))throw Error('Unknown game in batch '+key);
 const file=path.join(firstHour,key,'ficha.json');
 if(!fs.existsSync(file))continue;
 const info=read(file),listing=entries.get(info.number);
 if(info.game!==key || listing?.projeto!==key || !(info.start>=0) || !Number.isFinite(info.end) ||
    Math.abs(info.end-info.start-3600)>.25 || !game.ref || !Array.isArray(info.landmarks)||info.landmarks.length<2)
   throw Error('Invalid one-hour selection '+key);
 let before=-1;
 for(const point of info.landmarks){
   if(!Number.isFinite(point.at)||point.at<info.start-.01||point.at>info.end+.01||point.at<before||!point.title)throw Error('Invalid marker '+key+' '+point.at);
   before=point.at;
 }
 for(const clip of info.clips){
  if(!/^[a-zA-Z0-9][\w.-]*\.mp4$/.test(clip.file)||!['gameplay','cena','modelo','menu'].includes(clip.kind)||
    !(clip.seconds>0)||!clip.proof||!clip.title||!fs.statSync(path.join(firstHour,key,clip.file)).isFile())
    throw Error('Invalid engine clip '+key);
 }
 const reference=refs.referencias.find(v=>'longplays/'+v.arquivo===game.ref);
 if(reference.verificacao.duration+0.1<info.end || !fs.existsSync(path.join(root,game.ref)))throw Error('Incomplete reference '+key);
 const cut=path.join(firstHour,key,'referencia.json');
 if(fs.existsSync(cut)){
  const receipt=read(cut),src='primeira-hora/'+key+'/referencia.mp4';
  if(receipt.game!==key || receipt.type!=='referencia' || receipt.seconds!==3600 || receipt.audioStreams!==0 ||
     receipt.start!==info.start || receipt.end!==info.end || receipt.source!==reference.arquivo ||
     receipt.sourceSha256!==reference.verificacao.sha256.toLowerCase() || fs.statSync(path.join(root,src)).size!==receipt.size)
     throw Error('Reference copy does not match reviewed hour '+key);
  game.cut=src;
  game.trials=require('./partidas.cjs').list(path.dirname(cut),key,receipt.sha256);
  game.readings=readings(path.dirname(cut),key);
  const reading=runs.find(r=>r.game===key&&r.estimate&&r.videos.some(v=>v.start===0));
  if(reading){
   const clip=reading.videos.find(v=>v.start===0);
   const labels=key!=='meia-vida'?[[0,'Início da gravação']]:[[0,'Embarque'],[5.3,'Primeiro olhar à esquerda'],[8.1,'Virada para os bancos'],[9.3,'Passos no corredor'],
     [13,'Janela traseira'],[15,'Volta para a frente'],[24,'Plataforma lateral'],[39,'Primeira transição'],
     [54,'Janela da cabine'],[83,'Segunda transição'],[94,'Passagem na plataforma'],[117.5,'Desfiladeiro'],
     [169,'Galeria'],[222,'Passos na curva'],[262,'Cabine ao lado'],[286,'Chegada à estação'],[310,'Porta do bonde'],[320,'Desembarque'],
     [322.7,'Pela passarela'],[335,'Guarda no painel'],[349,'Abertura da eclusa'],[353,'Caminhada até a porta'],[359,'Passagem para a recepção'],
     [369,'Porta da recepção'],[374,'No balcão'],[397,'Saída do balcão'],[413,'Sala envidraçada'],[435,'Salto'],
     [449,'Interruptor'],[459,'O cientista reacende a luz'],[463.62,'Virada com pausas'],[480,'Computadores'],
     [493,'Corredor dos painéis'],[501,'Vestiário'],[526,'Abertura da cápsula'],[532,'Coleta do traje'],
     [555,'Volta pelo vestiário'],[587,'Corredor do elevador'],[596,'Chamada do elevador'],[603,'Botão interno'],
     [611,'Descida ao laboratório'],[640,'Corredor inferior'],[656,'Curva no corredor'],[710,'Painel da segunda cabine'],
     [719,'Entrada na cabine'],[721,'Descida com rotação'],[733,'Caminho até o laboratório'],[739,'Porta do laboratório'],
     [742,'Sala dos cientistas'],[785,'Leitura de retina'],[796,'Entrada na câmara'],[799,'Salto no canal'],
     [805,'Primeira subida'],[813,'Passarela'],[837,'Botão do motor'],[864,'Feixe central'],
     [893,'Descida da passarela'],[920,'Chegada da amostra'],[928,'Volta pelo carrinho'],[931,'Contato da amostra'],
     [933,'Salto de saída'],[937,'Segunda subida'],[944,'Acidente'],[957,'Antes do apagão'],
     [973,'Retorno à câmara'],[978,'Primeira visão externa'],[987,'Caverna'],[999,'Laboratório avariado'],
     [1003,'Saída da plataforma'],[1008,'Passagem pelo vão'],[1011,'Leitor avariado'],[1020,'Porta da câmara'],
     [1036,'Destroços no corredor'],[1043,'Subida na cabine'],[1052,'Cientista junto ao painel'],
     [1083,'Pedido de ajuda'],[1093,'Leitor de retina'],[1099,'Primeiro laser'],[1107,'Vidro estilhaçado'],
     [1113,'Saída entre os feixes'],[1116,'Outro laboratório'],[1122,'Curva do cano'],
     [1135,'Coleta do pé de cabra'],[1137,'Primeira vidraça'],[1143,'Elevador avariado'],
     [1147,'Vidro do poço'],[1151,'Escada do poço'],[1156,'Saída no andar de cima'],
     [1159,'Guarda e zumbi'],[1165,'Pistola no chão'],[1167,'Primeiro disparo'],[1172,'Fim da sequência de tiros'],
     [1181,'Chegada ao corredor'],[1191,'Troca de arma'],[1193.3,'Disparos no corredor'],
     [1194.867,'Recuo na grelha'],[1198.2,'Avanço pelo corredor'],[1204.6,'Rastro de sangue'],
     [1213.8,'Entrada no vestiário'],[1223,'Desvio pelo corredor'],[1227.6,'Pias do vestiário'],
     [1232.2,'Posto médico'],[1242.4,'Virada no entroncamento'],[1245,'Pausa no entroncamento'],
     [1246,'Subida da rampa'],[1251.1,'Primeiros destroços'],[1255.6,'Passagem sob a chapa'],
     [1259.8,'Saída dos destroços'],[1269,'Painel do corredor'],[1273,'Sala de controle'],
     [1282.8,'Passagem baixa'],[1289,'Primeira bancada'],[1290.86,'Segunda bancada'],
     [1292.7,'Entrada do duto'],[1295,'Saída do duto'],[1297,'Abertura na parede'],
     [1299.4,'Disparos na abertura'],[1301.7,'Mira na rampa'],[1309,'Desvio pelo escritório'],
     [1319.6,'Interruptor do escritório'],[1322.2,'Porta do escritório'],[1325.9,'Pistola do guarda'],
     [1328.1,'Queda do guarda'],[1333.3,'Passagem agachada'],[1335.333,'Saída da eclusa'],
     [1338.4,'Entrada no salão'],[1340.9,'Reação ao primeiro tiro'],[1342.78,'Quebra do vidro'],
     [1345.1,'Passagem junto à parede'],[1347.95,'Segundo encontro'],[1348.8,'Segunda salva'],
     [1366.7,'Segunda sala'],[1368.7,'Janela quebrada'],[1369.5,'Disparos na janela'],
     [1372.69,'Onda de choque'],[1375.96,'Tiro na entrada norte'],[1378.4,'Recarga no salão'],
     [1384.8,'Volta à porta'],[1386.4,'Ataque na passagem'],[1394.1,'Caixas na saída'],
     [1395.3,'Explosões em sequência'],[1399.7,'Curva do corredor'],[1403.8,'Cientista no canto'],
     [1408.3,'Passarela iluminada'],[1417.45,'Confronto atrás da porta'],[1422.6,'Volta ao cientista'],
     [1430.1,'Granadas na bancada'],[1437.1,'Cartaz do cientista'],[1439.1,'Estojo de granadas'],
     [1457.34,'Beirada da escada'],[1459.55,'Corredor verde'],[1474.2,'Barricada'],
     [1481.25,'Tampa da caçamba'],[1489.5,'Porta vermelha'],
     [1493.32,'Munição junto à porta'],[1499.1,'Disparos na grade'],[1502.1,'Queda no poço'],
     [1504.6,'Curva do tubo'],[1508.65,'Salto até a válvula'],[1509.73,'Abrir a válvula'],
     [1511.53,'Início da inundação'],
     [1512.55,'Curva na corrente'],[1518.5,'Saída pela abertura'],
     [1523.27,'Zumbi de costas'],[1524.9,'Último disparo no zumbi'],
     [1528.31,'Entrada do esgoto'],[1535.15,'Munição da plataforma'],
     [1537.25,'Alavanca da descida'],[1542.73,'Agachar na plataforma'],
     [1569.1,'Passagem sob a rampa'],[1590.51,'Caixa na base do poço'],
     [1616.87,'Caixas com o pé de cabra'],[1635.73,'Da plataforma à passarela'],
     [1638,'Posto médico da passarela'],[1642.9,'Salto de volta'],
     [1659.33,'Caixote na saída'],[1669.41,'Queda da passarela'],
     [1675.03,'Subida pelos canos'],[1679.37,'Pé de cabra no duto'],
     [1680.03,'Primeira grelha do duto'],[1682.72,'Curva do duto'],
     [1688.03,'Segunda grelha do duto'],[1692.06,'Bateria nas caixas'],
     [1695.47,'Pé de cabra no canal'],[1700.97,'Disparos na água'],
     [1708.53,'Na curva da passarela'],[1718.35,'Patamar da escada'],
     [1724.93,'Corredor inferior'],[1726.47,'Tiros após a descida'],
     [1731.67,'Empurrão na caixa'],[1733.5,'Salto sobre o canal'],
     [1734.28,'Segundo apoio sobre a água'],[1736,'Porta depois do salto'],
     [1739.4,'Entrada da galeria'],[1745.87,'Primeira escada alta'],
     [1749.42,'Segunda escada alta'],[1752.37,'Salto na passarela'],
     [1753.5,'Corrimão'],[1756.97,'Salto entre as caixas'],
     [1760.2,'Cabos da galeria'],[1764.8,'Descida pelas caixas'],
     [1768.98,'Porta inferior'],[1773.1,'Escada da galeria'],
     [1775.4,'Inversão no alto'],[1780.9,'Volta ao esgoto'],
     [1791.93,'Primeiro botão do elevador'],[1795.2,'Segundo botão do elevador'],
     [1797.7,'Entrada dos escritórios'],[1806.28,'Portas do elevador'],
     [1810.23,'Kit médico e bateria'],
     [1814.18,'Descarga nos fios'],[1820.63,'Quarta descarga'],
     [1823.59,'Piso quebrado'],[1825.03,'Grelha norte'],
     [1828.53,'Rampa no duto'],[1832.23,'Grelha de saída'],
     [1836.65,'Abertura no teto'],[1840.6,'Cientista ao lado do sofá'],
     [1854.47,'Pistola no salão'],[1856.73,'Primeiro alvo no teto'],
     [1860.27,'Segundo alvo no teto'],[1864,'Aproximação do cientista'],
     [1870.39,'Portas do armário'],[1871.9,'Interruptor do ventilador'],
     [1876.44,'Retorno à sala de bebidas'],[1887.53,'Pé de cabra na janela'],
     [1893,'Vidro quebrado'],[1893.72,'Salto para oeste'],
     [1898.63,'Volta pela janela'],[1900.6,'Terceiro salto pela janela'],
     [1904.97,'Tiros no escritório'],[1911.6,'Porta arrombada'],
     [1915,'Pino da granada'],[1915.5,'Lançamento no corredor'],
     [1918,'Explosão na passagem'],[1920.92,'Salto na moldura'],
     [1926.57,'Caixas antes do depósito'],[1929.72,'Entrada do depósito'],
     [1931.3,'Primeiro caixote do depósito'],
     [1939.6,'Retorno ao escritório'],[1942.81,'Segunda entrada no depósito'],
     [1944.16,'Sequência com o pé de cabra'],[1947.16,'Caixote grande quebrado'],
     [1950.77,'Pistola no corredor das caixas'],[1955.57,'Espingarda no baú'],
     [1959.17,'Salto do baú'],[1961.53,'Disparo duplo'],
     [1965.08,'Porta do guarda'],[1969.85,'Cartuchos na sala'],
     [1973.29,'Ataque pelo teto'],[1977.83,'Espingarda no arsenal'],
     [1982.94,'Kit médico do arsenal'],[1992,'Descida para o estoque'],
     [1994.4,'Primeira caixa do estoque'],[1997.17,'Caixa junto ao pilar'],
     [1998.79,'Bateria do estoque'],[2001.3,'Subida pelo verso da escada'],
     [2002.7,'Saída no patamar'],[2008.8,'Último tiro no depósito'],
     [2009.63,'Volta ao corredor'],[2010.57,'Disparo no corredor'],
     [2016.37,'Caixa do escritório'],[2020.33,'Espingarda de volta'],
     [2030.3,'Janela da sala inundada'],[2031.87,'Primeiro apoio sobre a água'],
     [2034.07,'Travessia pelos móveis'],[2035.46,'Curva na parede norte'],
     [2037.63,'Salto até a mesa'],[2040.21,'Borda da mesa'],
     [2041,'Saída da mesa'],[2046.93,'Primeiro alvo no duto'],
     [2048.77,'Divergência no primeiro tiro de pistola'],[2049.2,'Segundo tiro na passagem'],
     [2052.53,'Recarga da pistola'],[2052.64,'Bloqueio na subida'],
     [2057.5,'A curva que a partida perdeu']];
   const marks=labels.filter(([at])=>at<clip.end/reading.hz).map(([at,label])=>[at,at,label]);
   game.inferred={run:reading.id,url:'sessoes/'+reading.id+'/'+clip.file,kind:'gameplay',marks,note:reading.note};
  }
 }
 const comparisons=path.join(firstHour,key,'comparacao.json');
 if(fs.existsSync(comparisons) && game.cut){
  const pair=read(comparisons);
  const run=pair.run ? runs.find(r=>r.id===pair.run&&r.game===key) : null;
  const movie=pair.run ? run?.videos.find(v=>v.file===pair.file) : info.clips.find(v=>v.file===pair.file);
  const duration=run&&movie?(movie.end-movie.start)/run.hz:movie?.seconds;
  if(!(duration>0)||!Array.isArray(pair.marks)||!pair.marks.length||
     !pair.marks.every(([a,b,title])=>Number.isFinite(a)&&a>=0&&a<duration&&Number.isFinite(b)&&b>=0&&b<3600&&typeof title==='string'&&title.length))
     throw Error('Invalid side-by-side selection for '+key);
  game.compare={url:(run?'sessoes/'+run.id+'/':'primeira-hora/'+key+'/')+movie.file,kind:run?'gameplay':movie.kind,marks:pair.marks};
 }
 game.hour=info;
 const trials=path.join(firstHour,key,'estimativa.json');
 if(fs.existsSync(trials)){
  const pair=read(trials),clip=info.clips.find(c=>c.file===pair.file);
  if(!clip||clip.kind!=='gameplay'||!game.cut||!pair.id||!/^[a-z0-9-]+$/.test(pair.id)||game.inferred)
   throw Error('Invalid measured clip for '+key);
  const folder=path.join(media,pair.id);
  if(pair.native){
   const proof=read(path.join(folder,'native.json')),stage=proof.stage;
   const movie=read(path.join(folder,'video.json')),src=movie.reference;
   const controlled=pair.control===true;
   const check=read(cut),track=digest(path.join(folder,controlled?'control.csv':'track.csv'));
   if(controlled){
    const review=read(path.join(folder,'review.json'));
    if(proof.nativeExecution!==true||proof.synthetic!==false||proof.estimated!==true||
       proof.exitCode!==0||proof.renderer!=='directx9'||proof.protocol!=='HELENGINE_WINDOWS_HARNESS_V1'||
       proof.step!==stage.commands||proof.frames!==movie.frames||proof.stride!==2||
       proof.prefixFramesMatched*proof.stride!==movie.continuousTicks||
       movie.sessionSha256!==movie.nativeSha256||review.sessionSha256!==movie.sessionSha256||
       movie.eyeSha256!==proof.eyesSha256||digest(path.join(folder,'eyes.csv'))!==movie.eyeSha256||
       proof.surveySha256!==digest(path.join(folder,'survey.json'))||proof.source!==check.sha256||
       proof.playerSha256!==movie.playerSha256||movie.firstStep!==2||movie.lastStep!==proof.step)
      throw Error('Unverified native controls for '+key);
   }else if(movie.sessionSha256!==proof.first.report||movie.frames!==proof.identicalFrames||
      !proof.second?.report||proof.first.pid===proof.second.pid||proof.nativeFrameHashes.length!==movie.frames||
      proof.frameStep!==2||movie.firstStep!==proof.firstStep||proof.firstStep!==2||proof.lastStep!==movie.lastStep)
     throw Error('Unverified native capture pair for '+key);
   if(key!=='doom3'||movie.game!==key||movie.source!=='helengine-native'||movie.audio!==false||
      movie.interpolated!==false||movie.sha256!==digest(path.join(firstHour,key,clip.file))||
      movie.nativeSha256!==digest(path.join(folder,'native.json'))||movie.inputsSha256!==track||
      movie.playerSha256!==stage.playerSha256||movie.packageSha256!==proof.packageSha256||
      !stage.typedInputReadback||!stage.restoredOriginal||stage.trackHash!==track||
      stage.sourceHash!==check.sha256||src.sha256!==check.sha256||src.cutStart!==check.start||
      proof.hz!==60||movie.simulationHz!==proof.hz||movie.fps!==30||
      stage.commands!==movie.lastStep||movie.frames*2!==stage.commands||
      Math.abs(movie.frames/movie.fps-clip.seconds)>.0001||Math.abs(src.firstSample-1/movie.fps)>.0001||
      Math.abs(src.lastSample-clip.seconds)>.0001||
      !pair.marks?.length||pair.marks.some(([a,b,title])=>!(a>=0&&a<clip.seconds&&title)||
        !Number.isFinite(b)||Math.abs(b-a-src.firstSample)>.0001))
     throw Error('Incompatible native replay evidence for '+key);
   const input={id:pair.id,hz:proof.hz,ticks:stage.commands,stride:controlled?proof.stride:proof.frameStep,native:true};
   if(controlled)Object.assign(input,{control:true,gaps:movie.gapTicks,continuous:movie.continuousTicks});
   input.commandRevision=arrival(folder,input);
   game.inferred={input,url:'primeira-hora/'+key+'/'+clip.file,kind:clip.kind,marks:pair.marks,note:pair.note};
  }else{
  const study=read(path.join(folder,'study.json')),proof=read(path.join(folder,'validacao.json'));
  const duration=clip.seconds,windows=proof.sourceWindows;
  if(proof.game!==key||!proof.sameReplayTrajectory||proof.originalInputs!==false||
     study.mode!=='replay'||!study.film||study.hz!==100||study.first<4||study.first%4||
     study.ticks<study.end||study.frames*4!==study.end-study.first||
     proof.simulationHz!==study.hz||proof.videoHz!==25||proof.frames!==study.frames||study.frames!==duration*25||
     study.profile!==proof.profile||study.sourceSha256!==proof.sourceSha256||
     proof.sourceSha256!==read(cut).sha256||proof.movieSha256!==digest(path.join(firstHour,key,pair.file))||
     proof.tapeSha256!==digest(path.join(folder,'route.hctp'))||
     study.observationsSha256!==digest(path.join(folder,'observations.csv'))||
     proof.trajectorySha256!==digest(path.join(folder,'trajectory.csv'))||
     proof.trajectorySha256!==digest(path.join(folder,'trajectory-fit.csv')))
    throw Error('Incompatible replay evidence for '+key);
  if(!Array.isArray(windows)||!windows.length||windows[0][0]!==0||
     Math.abs(windows.at(-1)[1]-duration)>.001||windows.some(([a,b,x,y],i)=>
       ![a,b,x,y].every(Number.isFinite)||a>=b||x<0||y>3600||
       Math.abs(b-a-(y-x))>.001||(i&&(a!==windows[i-1][1]||x<windows[i-1][3])))||
     !Array.isArray(pair.marks)||!pair.marks.length||!pair.marks.every(([a,b,label])=>
       typeof label==='string'&&label&&a>=0&&a<duration&&b>=0&&b<3600))
    throw Error('Invalid comparison windows for '+key);
  const input={id:pair.id,hz:study.hz,ticks:study.ticks,firstBlock:study.first-4,spaceFirst:true};
  input.commandRevision=commands(folder,input);
  game.inferred={input,url:'primeira-hora/'+key+'/'+clip.file,kind:clip.kind,marks:pair.marks,
     windows,note:pair.note};
  }
 }
 const changes=path.join(firstHour,key,'anterior.json');
 if(fs.existsSync(changes)){
  const prior=read(changes);
  if(prior.before===prior.after||!Array.isArray(prior.marks)||!prior.marks.length)
    throw Error('Invalid session comparison '+key);
  const [now,then]=[prior.after,prior.before].map((id,column)=>{
   const run=runs.find(r=>r.game===key&&r.id===id);
   const video=run?.videos.find(v=>!v.start&&v.end>=run.ticks-3);
   if(!video||!prior.marks.every(m=>Number.isFinite(m[column])&&m[column]>=0&&m[column]*run.hz<video.end&&
      typeof m[2]==='string'&&m[2]))throw Error('Invalid session comparison '+key+' '+id);
   return 'sessoes/'+id+'/'+video.file;
  });
  game.before={url:now,other:then,marks:prior.marks};
 }
}
// Snapshot the actual file timestamps. Republishing the index must not re-date a clip.
const modified={};
for(const g of games){
 const paths=(g.hour?.clips||[]).map(c=>'primeira-hora/'+g.key+'/'+c.file);
 for(const t of g.trials||[])paths.push(t.url);
 for(const r of runs.filter(r=>r.game===g.key))for(const c of r.videos)paths.push('sessoes/'+r.id+'/'+c.file);
 for(const src of [...paths,g.cut,g.ref])if(src)modified[src]=fs.statSync(path.join(root,src)).mtime.toISOString();
 g.latestClipAt=paths.map(p=>modified[p]).sort().at(-1);
}
const bundle={games,runs,batch,modified,count:refs.resumo.arquivos,referenceAt:refs.atualizacaoUTC};
function batchReport(){
 const lines=['# Primeira leva da Locadora do Ralo','',
  '[Abrir na Locadora](acompanhar.html#lote) · [Acervo completo](index.html) · [Histórico do Meia-Vida](acompanhar.html?jogo=meia-vida#historico)','',
  'O tempo de uma hora é o da referência. A coluna da Helengine indica o que já foi gravado em cada projeto. Todos os vídeos são locais e sem áudio.','',
  '| Jogo | Helengine | Primeira hora | Comparação | Marcos |',
  '| --- | --- | --- | --- | ---: |'];
 const names={gameplay:'Gameplay',cena:'Cenário',modelo:'Modelo',menu:'Menu'};
 const details=[];
 for(const key of batch){
  const g=games.find(game=>game.key===key),url='acompanhar.html?jogo='+key;
  const clips=g.hour?.clips||[],recordings=runs.filter(r=>r.game===key&&r.videos.length);
  const total=clips.length+recordings.reduce((n,r)=>n+r.videos.length,0);
  const text=recordings.length?'Gameplay':names[clips[0]?.kind]||'Em análise';
  const cut=g.cut?'[MP4]('+g.cut+')':'Em preparação';
  const compare=g.compare?'['+g.compare.marks.length+' pontos]('+url+'&comparar=1)':'Em análise';
  const link=g.hour?'['+g.hour.landmarks.length+'](primeira-hora/'+key+'/ficha.json)':'—';
  lines.push('| ['+g.name+']('+url+') | '+text+' · '+total+(total===1?' vídeo':' vídeos')+' | [Assistir]('+url+'&original=1) · '+cut+' | '+compare+' | '+link+' |');
  if(!g.hour)continue;
  details.push('','## '+g.name,'',g.hour.build+' '+g.hour.limit,'');
  if(g.before)details.push('[Comparar as duas câmeras]('+url+'&camera=1)','');
  for(const run of recordings){
   details.push('- ['+run.title+']('+url+'&sessao='+run.id+') · '+(run.estimate?'Comandos estimados do vídeo':run.start?'Teste isolado em '+run.start:'Travessia por roteiro')+' · [Registro](sessoes/'+run.id+'/ficha.json)');
  }
  for(const clip of clips)details.push('- ['+clip.title+']('+url+'&video='+clip.file+') · '+names[clip.kind]+' · [MP4](primeira-hora/'+key+'/'+clip.file+')');
 }
 return [...lines,...details,''].join('\n');
}
if(batch.length){
 const report=path.join(root,'PRIMEIRA-LEVA.md'),body=batchReport();
 if(!fs.existsSync(report)||fs.readFileSync(report,'utf8')!==body)fs.writeFileSync(report,body);
}
const content=JSON.stringify(bundle).replace(/</g,'\\u003c');
const revision=crypto.createHash('sha256').update(content).digest('hex').slice(0,16);
for(const name of ['acompanhar.html','locadora.css','entradas.js','locadora.js']){
 const src=path.join(__dirname,name);
 if(fs.existsSync(src))fs.copyFileSync(src,path.join(root,name));
}
const js='window.locadoraRegistro("'+revision+'",'+content+');\n';
const file=path.join(root,'registro.js');
if(!fs.existsSync(file)||fs.readFileSync(file,'utf8')!==js)fs.writeFileSync(file,js);
console.log('PAGE_OK',games.length,'titles',runs.length,'runs',revision);
