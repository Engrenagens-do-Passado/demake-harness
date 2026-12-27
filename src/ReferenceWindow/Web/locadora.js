'use strict';
const $=id=>document.getElementById(id), q=new URLSearchParams(location.search);
function setLink(options={}){
 try{history.replaceState(null,'','?'+new URLSearchParams({jogo:key,...options}))}catch{}
}
let revision='',data,chosen,key=q.get('jogo')||'meia-vida',historyFilter='all',index=0,media='',pending;
const pretty={embarque:'Embarque no bonde',recepcao:'Recepção',balcao:'Guarda da recepção',guarda:'Confronto com o zumbi',passarela:'Passarela do laboratório',central:'Feixe central',feixes:'Ativação dos feixes',amostra:'A amostra',emissao:'O experimento',contato:'Contato da amostra',poco:'Poço do elevador',despertar:'Depois do acidente',queda:'Queda do guarda',pistola:'Coleta da pistola',grade:'Entrada nos dutos',teto:'Saída pelo teto',hostis:'Chegada ao depósito',torre:'Torre vermelha',ponte:'Ponte',eclusa:'Eclusa',guindaste2:'Guindaste',hechave:'Botão do traje',hev:'Traje HEV',retina:'Leitor de retina',experimento:'O laboratório'};
const names=['Viagem de bonde','Materiais anômalos','Consequências imprevistas','Complexo de escritórios','Temos companhia'];
const chapter=map=>map.startsWith('c0a0')?0:map==='c1a0c'||map.startsWith('c1a1')?2:map.startsWith('c1a0')?1:map.startsWith('c1a2')?3:map.startsWith('c1a3')?4:5;
const label=s=>pretty[s]||s[0].toUpperCase()+s.slice(1).replace(/[-_]/g,' ');
const time=(tick,hz=100)=>{const sec=Math.floor(tick/hz);return [Math.floor(sec/3600),Math.floor(sec/60)%60,sec%60].map(n=>String(n).padStart(2,'0')).slice(sec>=3600?0:1).join(':')};
const clock=new Intl.DateTimeFormat('pt-BR',{dateStyle:'short',timeStyle:'medium',timeZone:'America/Sao_Paulo'});
function dated(value,caption='Arquivo atualizado'){
 const node=el('time','','fileDate');
 if(!value||!Number.isFinite(Date.parse(value))){node.hidden=true;return node}
 node.dateTime=value;node.textContent=clock.format(new Date(value)).replace(',',' ·');
 node.title=caption+' em '+node.textContent+' (Brasília)';
 return node;
}
const clipDate=(g,c)=>data.modified?.['primeira-hora/'+g.key+'/'+c.file];
function currentDate(value,label='Vídeo atualizado'){
 const node=$('mediaDate'),when=dated(value,label);
 node.hidden=when.hidden;node.replaceChildren(label+' em ',when,' (Brasília)');
}
const el=(tag,txt='',cls='')=>{const e=document.createElement(tag);if(cls)e.className=cls;e.textContent=txt;return e};
const path=(run,file)=>'sessoes/'+encodeURIComponent(run.id)+'/'+encodeURIComponent(file);
function thumbnail(run,i){
 const img=el('img');img.alt='';img.src=path(run,run.shots[i][0]);img.loading='lazy';return img;
}
const game=()=>data.games.find(g=>g.key===key);
const runs=()=>data.runs.filter(r=>r.game===key);
const latestVideo=()=>runs().find(r=>r.videos.length);
const latestPath=()=>runs().find(r=>!r.start)||runs()[0];
function longestRecording(){
 let best;
 for(const run of runs()){
  if(!run.estimate||run.start||!(run.hz>0))continue;
  for(const clip of run.videos){
   if(clip.start!==0||clip.end<=0)continue;
   const seconds=clip.end/run.hz;
   if(!best||seconds>best.seconds)best={run,clip,seconds};
  }
 }
 return best;
}
const runType=run=>run.estimate?'Comandos estimados do vídeo':run.start?'Teste isolado':'Travessia por roteiro';
function titleFor(run){return run.start?'Teste isolado em '+run.start:runType(run)+' · '+run.crossings+' transições'}
function posterIndex(run,clip){
 const inside=run.shots.map((s,i)=>[s,i]).filter(([s])=>s[1]>=clip.start&&s[1]<=clip.end&&s[3]!=='intervalo');
 const pick=inside.find(([s])=>['guarda','emissao','torre','feixes','balcao','hostis'].includes(s[3]))||inside.at(-1);
 if(pick)return pick[1];
 return run.shots.reduce((best,s,i)=>Math.abs(s[1]-clip.start)<Math.abs(run.shots[best][1]-clip.start)?i:best,0)
}
function locationText(run,clip){
 const i=posterIndex(run,clip);
 return label(run.shots[i][3]);
}
const err=s=>{$('message').textContent=s;$('message').hidden=!s};
function stop(){
 $('mediaDate').hidden=true;
 window.leituras.close();
 closePair();
 const v=$('video');v.pause();activeVideo=null;v.ontimeupdate=v.onseeking=null;v.onpause=v.onplay=v.onended=v.onerror=v.onloadedmetadata=null;
 v.removeAttribute('src');v.removeAttribute('poster');v.load();
 for(const id of ['video','frame','start','full','stepper','download','placeholder'])$(id).hidden=true;
}
function tab(id){
 media=id;
 for(const t of ['clip','still','source','inferred','compare','before'])$(t).setAttribute('aria-pressed',String(t===id));
}
function clearPicture(text){
 stop();tab('');$('placeholder').hidden=false;$('placeholder').textContent=text;
}
function video(run,clip,ref=false,depth=false){
 stop();tab(ref?'source':'clip');const v=$('video');v.hidden=false;
 setLink(ref?{original:'1'}:{sessao:run.id,video:clip.file});
 const src=ref?(game().cut||game().ref):path(run,clip.file);
 currentDate(data.modified?.[src],ref?(game().cut?'Recorte atualizado':'Arquivo original atualizado'):'Vídeo atualizado');
 if(!ref){
  v.poster=path(run,run.shots[posterIndex(run,clip)][0]);
  $('download').hidden=false;$('download').href=src;
  $('caption').textContent=run.videos.length===1?run.title:locationText(run,clip);
  $('description').textContent=runType(run)+' · '+time(clip.start,run.hz)+' – '+time(clip.end,run.hz)+' · '+clip.width+' × '+clip.height+' · '+clip.fps+' fps';
 }else{
  $('caption').textContent=game().original+' · Longplay de referência';
  $('description').textContent=game().cut?'Primeira hora · Original sem áudio · Capítulos no arquivo':'Gravação do jogo original, sem áudio. Serve para comparar o percurso.';
  if(game().cut){$('download').hidden=false;$('download').href=src}
 }
 v.onerror=()=>{clearPicture('Vídeo indisponível. Verifique o arquivo local ou selecione outra captura.');$('download').hidden=false;$('download').href=src};
 $('download').textContent=ref?(game().cut?'Salvar primeira hora':'Abrir original'):'Salvar MP4';v.src=src;v.controls=true;$('start').hidden=false;
 v.onplay=()=>{$('start').hidden=true};
 v.onended=()=>{$('start').hidden=false};
 $('start').onclick=()=>v.play().catch(()=>err('O navegador não conseguiu reproduzir este vídeo. Use o link para salvar o arquivo.'));
 if(!ref){activeVideo=clip;showClips(run,clip)}else{showClips();watchHour()}
 if(ref&&game().readings||run?.estimate)showReadings(v,run,depth);
}
function showClips(run,active){
 const target=$('clips');target.replaceChildren();target.hidden=!run||run.videos.length<2;if(target.hidden)return;
 run.videos.forEach((clip,i)=>{
  const button=el('button');button.append(thumbnail(run,posterIndex(run,clip)),el('span',locationText(run,clip)));
  button.lastChild.append(dated(data.modified?.[path(run,clip.file)]));
  button.setAttribute('aria-pressed',String(clip===active));
  button.onclick=()=>{video(run,clip);$('clips').children[i].focus({preventScroll:true})};target.append(button);
 });
}
function shot(run,at){
 if(!run)return;
 stop();tab('still');showClips();chosen=run;index=at;
 currentDate(run.at,'Teste registrado');
 setLink({sessao:run.id,captura:at+1});
 const [file,tick,map,tag,hp,suit,weapon,ammo,reserve]=run.shots[at], url=path(run,file);
 $('frame').src=url;$('frame').alt=label(tag)+' em '+map+' na Helengine';$('frame').hidden=false;
 $('caption').textContent=label(tag);
 $('description').textContent=[map,time(tick,run.hz),hp+' de vida',suit+' de traje',weapon&&ammo>0?ammo+'/'+reserve+' munição':''].filter(Boolean).join(' · ');
 $('number').textContent=(at+1)+' / '+run.shots.length;
 $('stepper').hidden=false;$('left').disabled=at===0;$('right').disabled=at===run.shots.length-1;
 $('full').hidden=!$('screen').requestFullscreen;$('download').hidden=false;$('download').href=url;$('download').textContent='Salvar imagem';
 document.querySelectorAll('.chapter').forEach(b=>b.classList.toggle('selected',+b.dataset.chapter===chapter(map)));
}
function scrollPlayer(){
 if($('screen').getBoundingClientRect().top<0)$('player').scrollIntoView({block:'start',behavior:matchMedia('(prefers-reduced-motion:reduce)').matches?'instant':'smooth'});
}
function turnClip(run){
 const view=run.view;
 return view?.maxYawExcursion>0 && run.videos.find(c=>c.start<=view.startTick && c.end>=view.endTick);
}
function showTurn(run,play=false){
 const clip=turnClip(run);
 if(!clip)return;
 video(run,clip);
 const v=$('video'),from=Math.max(0,(run.view.startTick-clip.start)/run.hz-1.5);
 v.currentTime=from;
 setLink({sessao:run.id,giro:1});
 if(play){
  scrollPlayer();
  v.play().catch(()=>err('Use o botão do player para assistir.'));
 }
}
function renderPath(run){
 const target=$('chapters');target.replaceChildren();target.classList.remove('moments');$('pathLabel').textContent='Percurso';
 if(!run){
  $('scope').textContent=game().info;$('runtime').textContent=game().step;
  $('disclaimer').textContent='Ainda não há partidas registradas para este jogo.';return;
 }
 $('runtime').textContent=time(run.ticks,run.hz);
 $('scope').textContent=(run.start?'Teste isolado em '+run.start:runType(run))+' · '+run.shots.length+' capturas';
 const groups=new Map();
 run.shots.forEach((s,i)=>{
   const k=chapter(s[2]);if(!groups.has(k))groups.set(k,[]);groups.get(k).push(i);
 });
 for(const [k,ids] of groups){
  const b=el('button','','chapter'), span=el('span');
  const pick=ids.find(i=>['guindaste2','emissao','guarda','vidro','torre'].includes(run.shots[i][3]))??ids[0];
  const first=run.shots[ids[0]];
  span.append(el('strong',names[k]||first[2]),el('span',time(first[1],run.hz)+' · '+ids.length+(ids.length===1?' captura':' capturas'),'meta'));
  b.dataset.chapter=k;b.append(thumbnail(run,pick),span,$('right').firstElementChild.cloneNode(true));
  b.onclick=()=>{if(media==='clip'&&activeVideo&&chosen===run&&first[1]>=activeVideo.start&&first[1]<=activeVideo.end+run.hz){const v=$('video');v.currentTime=Math.max(0,Math.min(v.duration-1,(first[1]-activeVideo.start)/run.hz));v.play().catch(()=>err('Use o botão do player para assistir.'));document.querySelectorAll('.chapter').forEach(c=>c.classList.toggle('selected',c===b))}else{shot(run,ids[0]);renderHistory()}scrollPlayer()};target.append(b);
 }
 $('disclaimer').textContent=run.estimate?'Movimento reconstruído com a física da Helengine. A fita repete a simulação. A correspondência com o vídeo ainda está em conferência.':run.start?'O teste usa a posição inicial deste mapa.':'O roteiro testa a travessia. Os comandos foram escritos para o teste. O original chega à torre em uma hora.';
 if(run.view){
  const fmt=(x,n)=>x.toLocaleString('pt-BR',{minimumFractionDigits:n,maximumFractionDigits:n});
  const info=$('disclaimer'),view=run.view;
  info.append(' A câmera virou até '+fmt(view.maxTurn,2)+'° por passo e percorreu até '+fmt(view.maxYawTravelPerSecond,1)+'° na horizontal em um segundo. A medição exclui rotações do mapa.');
  if(view.maxYawExcursion>0){
   info.append(' Em uma janela de '+fmt(view.windowTicks/run.hz,0)+' s a câmera chegou a virar '+fmt(view.maxYawExcursion,1)+'°, incluindo as pausas. ');
   if(view.maxUninterruptedYaw!=null){
    info.append('A maior amplitude entre pausas foi de '+fmt(view.maxUninterruptedYaw,1)+'°. Uma pausa dura pelo menos '+fmt(view.pauseTicks/run.hz,2)+' s a até '+fmt(view.pauseRate,0)+'°/s. ');
    if(view.maxDirectedYaw!=null){
     info.append('O maior giro num sentido foi de '+fmt(view.maxDirectedYaw,1)+'°. A mudança de sentido conta quando a mira volta pelo menos '+fmt(view.reversalDegrees,0)+'° e permanece além desse limite por '+fmt(view.reversalTicks/run.hz,2)+' s. ');
    }
   }
   if(turnClip(run)){
    const link=el('a','Ver a virada aos '+time(view.startTick,run.hz));
    link.href='?'+new URLSearchParams({jogo:key,sessao:run.id,giro:1});
    link.onclick=e=>{
     if(e.ctrlKey||e.metaKey||e.shiftKey||e.altKey)return;
     e.preventDefault();showTurn(run,true);
    };
    info.append(link);
   }
  }
 }
}
function renderHistory(){
 const target=$('runs');target.replaceChildren();
 for(const trial of game().trials||[]){
  const measured=trial.kind==='partida';
  if(historyFilter!=='all'&&(historyFilter==='full')!==measured)continue;
  const button=el('button','','catalogClip trialRow'),name=el('span');
  name.append(el('strong',trial.title),dated(trial.at));
  button.append(name,el('span',trialLabel(trial)+' · '+time(trial.seconds,1),'status'),$('right').firstElementChild.cloneNode(true));
  button.setAttribute('aria-pressed',String(pairActive&&activePair===trial));
  button.onclick=()=>{compareAt(0,false,true,null,trial);scrollPlayer()};target.append(button);
 }
 for(const run of runs().filter(r=>historyFilter==='all'||(historyFilter==='part')===!!r.start)){
  const row=el('article','','test'+(run===chosen?' active':'')), button=el('button'), name=el('span');
  name.append(el('strong',run.title),el('span',titleFor(run),'meta'));
  button.append(thumbnail(run,run.videos.length?posterIndex(run,run.videos[0]):run.shots.length-1),name);
  const when=dated(run.at,'Teste registrado');
  const details=el('div',time(run.ticks,run.hz)+' · '+run.finish);details.append(el('span',run.hp+' de vida · '+run.suit+' de traje','meta'));
  const result=el('div',run.replay?'Replay conferido':'Teste concluído','status');
  result.append(el('span',(run.videos.length?run.videos.length+(run.videos.length===1?' vídeo · ':' vídeos · '):'')+run.shots.length+' capturas','meta'));
  const link=el('a','Registro');link.href=path(run,'ficha.json');link.title='Abrir dados do teste em JSON';link.target='_blank';link.rel='noopener';
  row.append(button,details,result,when,link);
  const info=el('div','','run-info');
  if(run===chosen) {
   const p=el('p',run.note);info.append(p);
   const files=[['Comandos','route.hctp'],['Eventos','route.json'],['Hashes','SHA256SUMS']];
   if(run.estimate)files.splice(1,0,['Medições','observations.csv']);
   if(run.view)files.splice(2,0,['Câmera','view.json']);
   for(const [text,file] of files){
    const a=el('a',text);a.href=path(run,file);a.download=file;info.append(a);
   }
   row.append(info);
  }
  button.onclick=()=>{selectRun(run);scrollPlayer()};target.append(row)
 }
 if(!target.childElementCount&&!(game().hour?.clips.length&&historyFilter!=='full'))target.append(el('p',runs().length?'Nenhum teste neste filtro. Selecione Todos para ver o histórico.':'Sem testes de gameplay publicados para este jogo.'));
 externalHistory(target);
}
function selectRun(run,usePath=run) {
 chosen=run;index=0;
 if(run?.videos.length){
  const picked=run.videos.find(v=>locationText(run,v)==='O experimento')||run.videos.at(-1);
  video(run,picked);
 }else if(run)shot(run,run.shots.length-1);
 else if(game().hour?.clips.length)externalClip(game().hour.clips[0]);
 else if(game().ref)video(null,null,true);
 else {
  clearPicture('Aguardando a primeira gravação deste jogo.');
  $('caption').textContent=game().original;$('description').textContent=game().platform;showClips();
 }
 if(run||media==='')renderPath(usePath);renderHistory();
}
function trialLabel(t){return t.kind==='partida'?'Partida':'Diagnóstico'}
function latestLink(g){
 const t=g.trials?.[0];
 if(t)return {url:'?'+new URLSearchParams({jogo:g.key,partida:t.id}),label:trialLabel(t)+' · '+time(t.seconds,1),
  at:t.at,kind:t.kind,title:t.title,marks:t.marks.length};
 const selected=data.runs.find(r=>r.game===g.key&&r.estimate&&r.videos.length);
 if(selected){
  const v=selected.videos.at(-1);
  return {url:clipAddress(g.key,selected.id,v.file,v.start/selected.hz),label:'Replay · '+time((v.end-v.start)/selected.hz,1),
   kind:'replay',title:selected.title,at:data.modified?.[path(selected,v.file)]||selected.at};
 }
 if(g.inferred)return {url:'?'+new URLSearchParams({jogo:g.key,estimativa:1}),label:'Comandos estimados'};
 if(g.compare)return {url:'?'+new URLSearchParams({jogo:g.key,comparar:1}),label:g.compare.kind==='gameplay'?'Roteiro de teste':kindName[g.compare.kind]};
}
function loadGame(next) {
 err('');key=data.games.some(g=>g.key===next)?next:'meia-vida';$('games').value=key;
 const g=game(),path=latestPath(),featured=latestVideo()||path;
 $('compare').hidden=!g.compare;
 $('compare').textContent=g.inferred?'Roteiro e original':'Comparar';
 $('inferred').hidden=!g.inferred;
 $('before').hidden=!g.before;
 $('title').textContent=g.name;document.title=g.name+' · Locadora do Ralo';
 const summary=$('summary'),movie=longestRecording();
 summary.textContent=path?'Helengine · '+(path.estimate?'Último teste até '+time(path.ticks,path.hz):path.start?'Último teste isolado':path.crossings+' transições no roteiro'):g.original+' · '+g.platform+' · '+g.step;
 if(movie){
  const {run,clip}=movie;
  const link=el('a','Vídeo contínuo de '+time(clip.end,run.hz));
  link.href='?'+new URLSearchParams({jogo:key,sessao:run.id,video:clip.file});
  summary.append(' · ',link);
 }
 const recent=$('recent'),target=latestLink(g);
 recent.replaceChildren();recent.hidden=!target;
 if(target){
  const link=el('a','Ver lado a lado · '+target.label);
  link.href=target.url;recent.append(link);
  if(target.at){
   const stamp=dated(target.at);recent.append('  ·  ',stamp);
  }
 }
 $('clip').disabled=!localVideo(g);$('clip').textContent='Vídeo da Helengine';$('source').textContent=g.readings?'Original e ações':g.hour?'Primeira hora do original':'Longplay de referência';$('still').disabled=!path;$('source').disabled=!g.ref;
 for(const f of document.querySelectorAll('[data-filter]'))f.setAttribute('aria-pressed',String(f.dataset.filter==='all'));
 historyFilter='all';
 selectRun(featured,path);renderBatch();
}
function apply(rev,d,params=new URLSearchParams(location.search)){
 data=d;revision=rev;pending=null;$('new').hidden=true;
 const select=$('games');select.replaceChildren();
 for(const g of [...d.games].sort((a,b)=>a.name.localeCompare(b.name,'pt-BR'))){
  const option=el('option',g.name+' · '+g.platform);option.value=g.key;select.append(option);
 }
 $('totals').textContent=d.games.length+' jogos · '+d.count+' vídeos de referência';
 loadGame(key);
 const session=runs().find(r=>r.id===params.get('sessao'));
 const clip=game().hour?.clips.find(v=>v.file===params.get('video'));
 const trial=game().trials?.find(t=>t.id===params.get('partida'));
 if(trial)compareAt(Number(params.get('marco')||1)-1,false,true,params.has('tempo')?Number(params.get('tempo')):null,trial);
 else if(params.has('estimativa')&&game().inferred)compareAt(Number(params.get('estimativa'))-1,false,true,
   params.has('tempo')?Number(params.get('tempo')):null);
 else if(params.has('camera')&&game().before)compareAt(Number(params.get('camera'))-1,true);
 else if(params.has('comparar')&&game().compare)compareAt(Number(params.get('comparar'))-1);
 else if((params.has('entradas')||params.has('profundidade'))&&game().readings)
  readAt(Number(params.get('entradas')),false,params.get('profundidade')==='1');
 else if(params.has('original')&&game().ref)video(null,null,true);
 else if(session){
  const capture=Number(params.get('captura'))-1,selected=session.videos.find(v=>v.file===params.get('video'));
  chosen=session;index=0;
  if(Number.isInteger(capture)&&capture>=0&&capture<session.shots.length)shot(session,capture);
  else if(params.has('giro')&&turnClip(session))showTurn(session);
  else if(selected&&params.get('junto')==='1'&&session.estimate&&game().cut)
   compareClip(session,selected,Number(params.get('tempo')));
  else if(selected)video(session,selected);
  else selectRun(session);
  renderPath(session);renderHistory();
 }else if(clip)externalClip(clip);
 else if(game().trials?.length&&!params.has('video')&&!params.has('sessao'))compareAt(0,false,true,null,game().trials[0]);
}
window.locadoraRegistro=(rev,d)=>{
 if(!revision){
  const anchor=location.hash;
  apply(rev,d,q);
  if(['#lote','#historico','#player'].includes(anchor))requestAnimationFrame(()=>{
   document.querySelector(anchor).scrollIntoView({block:'start'});
   try{history.replaceState(null,'',location.search+anchor)}catch{}
  });
 }
 else if(rev!==revision){pending=[rev,d];$('new').hidden=false}
 else{pending=null;$('new').hidden=true}
 $('last').textContent='Consultado às '+new Date().toLocaleTimeString('pt-BR',{hour:'2-digit',minute:'2-digit'});
};
let fetching=false;
function refresh(){
 if(fetching)return;
 fetching=true;$('reload').disabled=true;const script=document.createElement('script');
 const done=()=>{fetching=false;$('reload').disabled=false;script.remove()};
 script.onload=()=>{done();err('')};
 script.onerror=()=>{done();err('O registro local não respondeu. Verifique a pasta da Locadora e tente atualizar de novo.');$('last').textContent='Falha na leitura'};
 script.src='registro.js?v='+Date.now();document.head.append(script);
}
$('reload').onclick=refresh;
$('new').onclick=()=>{if(pending)apply(...pending)};
$('games').onchange=e=>switchGame(e.target.value);
$('source').onclick=()=>video(null,null,true);
$('clip').onclick=()=>selectRun(latestVideo(),latestPath());
$('still').onclick=()=>{const r=chosen?.shots.length?chosen:latestPath();renderPath(r);shot(r,index);renderHistory()};
$('left').onclick=()=>shot(chosen,Math.max(0,index-1));
$('right').onclick=()=>shot(chosen,Math.min(chosen.shots.length-1,index+1));
$('full').onclick=async()=>{try{if(document.fullscreenElement)await document.exitFullscreen();else await $('screen').requestFullscreen()}catch{err('O navegador não permitiu ampliar esta captura.')}};
document.addEventListener('keydown',e=>{
 if(media!=='still'||e.target.matches('input,select,textarea')||e.altKey||e.ctrlKey||e.metaKey)return;
 if(e.key==='ArrowLeft'||e.key==='ArrowRight'){e.preventDefault();$(e.key==='ArrowLeft'?'left':'right').click()}
});
for(const b of document.querySelectorAll('[data-filter]'))b.onclick=()=>{
 historyFilter=b.dataset.filter;
 for(const f of document.querySelectorAll('[data-filter]'))f.setAttribute('aria-pressed',String(b===f));
 if(data)renderHistory();
};
document.addEventListener('visibilitychange',()=>{if(!document.hidden)refresh()});
let category='all',activeVideo=null;
const kindName={gameplay:'Gameplay',modelo:'Modelo 3D',menu:'Menu',cena:'Cenário',partida:'Partida',diagnostico:'Diagnóstico',replay:'Replay',reference:'Só referência'};
function localVideo(g){
 return !!g.trials?.length||data.runs.some(r=>r.game===g.key&&r.videos.length)||(g.hour?.clips.length||0)>0
}
// Reviewed intervals in different takes overlap at zero. Never add their
// durations or use the length of a capture as evidence of verification.
function confirmedSeconds(g){
 return (g.trials||[]).reduce((best,t)=>t.kind==='partida'&&t.marks?.[0]?.[0]===0&&
  Number.isFinite(t.verified)&&t.verified<=t.seconds&&t.code?.length?Math.max(best,t.verified):best,0);
}
$('recentFirst').onclick=()=>{
 const b=$('recentFirst');
 b.setAttribute('aria-pressed',String(b.getAttribute('aria-pressed')!=='true'));
 if(data)renderBatch();
};
function renderBatch(){
 const target=$('list');target.replaceChildren();
 const games=(data.batch||[]).map(k=>data.games.find(g=>g.key===k)).filter(Boolean);
 $('jump').hidden=$('lote').hidden=!games.length;
 $('jump').textContent='Primeira leva ('+games.length+')';
 const links=new Map(games.map(g=>[g.key,latestLink(g)]));
 const categoryOf=g=>links.get(g.key)?.kind||(!localVideo(g)?'reference':g.hour?.clips?.[0]?.kind||'gameplay');
 const updated=g=>links.get(g.key)?.at||g.latestClipAt;
 if($('recentFirst').getAttribute('aria-pressed')==='true')
  games.sort((a,b)=>(Date.parse(updated(b))||0)-(Date.parse(updated(a))||0));
 for(const filter of document.querySelectorAll('[data-batch]')){
  const value=filter.dataset.batch;
  const count=games.filter(g=>value==='all'||value===categoryOf(g)).length;
  filter.hidden=!count&&value!==category;
  filter.dataset.label??=filter.textContent;
  filter.textContent=filter.dataset.label+' ('+count+')';
 }
 const complete=games.filter(g=>confirmedSeconds(g)>=1800).length;
 $('batchInfo').replaceChildren(el('strong',complete+' de '+games.length+' jogos com 30 min validados'),
  ' · '+games.filter(g=>links.get(g.key)).length+' comparações. A duração é a do vídeo.');
 for(const g of games){
  const pair=links.get(g.key),kind=categoryOf(g);
  if(category!=='all'&&category!==categoryOf(g))continue;
  const button=el('button','','entry');
  const badge=el('span',kindName[kind]||kind,kind==='reference'?'refKind':'videoKind');
  const name=el('span');name.append(el('strong',g.name),el('span',g.original+' · '+g.platform,'meta'));
  if(updated(g)){const latest=el('span','Vídeo de ','latest');latest.append(dated(updated(g),'Vídeo desta comparação'));name.append(latest)}
  const marks=pair?.marks??(kind==='replay'?null:g.hour?.landmarks.length);
  const hours=marks!=null?marks+(marks===1?' marco':' marcos'):kind==='replay'?'Em revisão':'Em análise';
  button.setAttribute('aria-current',String(key===g.key));
  button.append(name,badge,el('span',hours,'stamp'),$('right').firstElementChild.cloneNode(true));
  button.onclick=()=>{switchGame(g.key);$('title').scrollIntoView({block:'start'})};
  const row=el('div','','batchRow');row.append(button);
  if(pair?.title)row.append(el('p',pair.title,'takeTitle'));
  const seconds=confirmedSeconds(g);
  if(seconds>0)row.append(el('span',time(seconds,1)+' validados desde o início','confirmed'));
  if(pair){
   const link=el('a','Lado a lado · '+pair.label,'pairLink');link.href=pair.url;link.setAttribute('aria-label',g.name+' · '+link.textContent);
   row.append(link);
  }
  target.append(row);
 }
 if(!target.childElementCount)target.append(el('p','Não há jogos neste filtro.'));
}
function switchGame(k){
 loadGame(k);setLink();
 if(game().trials?.length)compareAt(0,false,true,null,game().trials[0]);
}
function showReadings(v,run,depth=false){
 const isolated=run?.estimate&&v===$('video')&&activeVideo;
 const start=isolated?isolated.start/run.hz:v===pairScreens[0]?activePair?.clipStart||0:0;
 const clipLink=isolated&&game().cut?at=>clipAddress(key,run.id,isolated.file,at):null;
 const sourceTime=!run?null:v===pairScreens[0]?
  (t=>pairStart.length?referenceTime(t):null):run.estimate?(t=>t+start):null;
 window.leituras.open(game(),v,run,(at)=>readAt(at,true),err,depth,()=>{
  if(media==='source'&&v.readyState)setReadingLink(v.currentTime);
 },sourceTime,start,clipLink)
}
function setReadingLink(at){
 setLink($('depthPanel').open?{entradas:at,profundidade:1}:{entradas:at});
}
function readAt(at,keep=false,depth=false){
 if(!game().readings)return;
 const position=Number.isFinite(at)?Math.max(0,Math.min(3599.999,at)):0;
 if(!keep||media!=='source')video(null,null,true,depth);
 const v=$('video');
 const go=()=>{if(media==='source'){v.pause();v.currentTime=position;$('start').hidden=true;setReadingLink(position)}};
 if(v.readyState)go();else v.addEventListener('loadedmetadata',go,{once:true});
}
function watchHour(){
 const g=game(),h=g.hour;
 $('pathLabel').textContent=h?'Primeira hora':'Referência';
 $('runtime').textContent=h?'1:00:00':'';
 $('scope').textContent=h?h.version:g.info;
 const list=$('chapters');list.replaceChildren();list.classList.add('moments');
 $('disclaimer').textContent=h?'Os tempos contam desde o início da seleção. A reprodução termina em uma hora.':'A seleção de uma hora ainda está em análise.';
 if(!h)return;
 const offset=g.cut?h.start:0,first=h.start-offset,last=h.end-offset;
 const full=el('a','Abrir longplay completo');full.href=g.ref;full.target='_blank';full.rel='noopener';
 $('disclaimer').append(' ',full);
 const v=$('video');let buttons=[];
 for(const p of h.landmarks){
  const btn=el('button','','moment');
  btn.append(el('span',time(Math.round((p.at-h.start)*1000),1000),'stamp'),el('span',p.title));
  btn.onclick=()=>{
   if(v.readyState===0)return;
   v.currentTime=Math.min(p.at-offset,last-1/25);
   if(p.at<h.end)v.play().catch(()=>err('Use o botão do player para assistir.'));else v.pause();
   scrollPlayer()
  };buttons.push(btn);list.append(btn)
 }
 v.onloadedmetadata=()=>{v.currentTime=first};
 v.ontimeupdate=()=>{
  const t=v.currentTime;if(t>=last&&!v.paused){v.pause();v.currentTime=last}
  const active=h.landmarks.findLastIndex(m=>m.at<=t+offset+(t>=last-.05 ? .05 : .005));
  buttons.forEach((btn,i)=>btn.classList.toggle('selected',i===active))
 };
 v.onseeking=()=>{if(v.currentTime<first-.01)v.currentTime=first;else if(v.currentTime>last+.01)v.currentTime=last};
 v.onplay=()=>{if(v.currentTime>=last-.05)v.currentTime=first;$('start').hidden=true};
}
function externalClip(clip){
 stop();showClips();tab('clip');const g=game(),v=$('video');
 setLink({video:clip.file});
 currentDate(clipDate(g,clip));
 v.hidden=false;v.controls=true;v.src='primeira-hora/'+g.key+'/'+clip.file;
 v.onerror=()=>clearPicture('Vídeo local indisponível. Confira a ficha do jogo e atualize.');
 $('caption').textContent=clip.title;
 $('description').textContent='Helengine · '+kindName[clip.kind]+' · '+time(clip.seconds,1)+' · '+clip.proof;
 $('start').hidden=false;$('start').onclick=()=>v.play().catch(()=>err('Abra o vídeo usando o botão do player.'));
 v.onplay=()=>{$('start').hidden=true};v.onended=()=>{$('start').hidden=false};
 $('download').hidden=false;$('download').href=v.src;$('download').textContent='Salvar MP4';
 const info=g.hour;$('runtime').textContent=g.step;$('pathLabel').textContent='Na Helengine';
 $('scope').textContent=info.build;$('disclaimer').textContent=info.limit;
 if(g.inferred?.input&&g.inferred.url.endsWith('/'+clip.file))showReadings(v,g.inferred.input);
 const list=$('chapters');list.replaceChildren();list.classList.remove('moments');
 for(const item of info.clips){
  const btn=el('button','','moment');btn.classList.toggle('selected',item===clip);
  const title=el('span',item.title);title.append(dated(clipDate(g,item)));
  btn.append(el('span',time(item.seconds,1),'stamp'),title);btn.onclick=()=>externalClip(item);list.append(btn)
 }
}
function externalHistory(target){
 const g=game(),h=g.hour;
 if(h&&h.clips.length&&historyFilter!=='full'){
  for(const item of h.clips){
   const button=el('button','','catalogClip');
   const name=el('span');name.append(el('strong',item.title),dated(clipDate(g,item)));
   button.append(name,el('span',kindName[item.kind]+' · '+time(item.seconds,1),'status'),$('right').firstElementChild.cloneNode(true));
   button.onclick=()=>{externalClip(item);scrollPlayer()};target.append(button)
  }
 }
 if(h){
  const info=el('details','','analysis');
  info.append(el('summary','O que foi verificado em '+g.name));
  info.append(el('p',h.build),el('p',h.limit));const list=el('ul');
  for(const line of h.evidence)list.append(el('li',line));
  info.append(list);target.append(info)
 }
}
for(const b of document.querySelectorAll('[data-batch]'))b.onclick=()=>{
 category=b.dataset.batch;
 for(const f of document.querySelectorAll('[data-batch]'))f.setAttribute('aria-pressed',String(b===f));
 if(data)renderBatch()
};

// One clock per recording. A local marker ties the views together without changing playback speed.
const pairScreens=[$('localScreen'),$('refScreen')];
const pairRange=$('bothTime'), pairSelector=$('syncPoint');
let pairFrame=0,pairStart=[],pairRunning=false,pairActive=false,activePair=null;
function pausePair(){
 pairRunning=false;
 cancelAnimationFrame(pairFrame);
 for(const v of pairScreens)v.pause();
 $('bothPlay').textContent='Reproduzir';
}
function closePair(){
 if(!pairActive)return;
 pairActive=false;
 activePair=null;
 pausePair();
 for(const v of pairScreens){
  v.onloadedmetadata=v.onerror=v.onended=null;
  v.removeAttribute('src');v.load();
 }
 $('duo').hidden=true;
 $('player').parentElement.classList.remove('paired');
 setLink();
}
function showPairTime(){
 const code=s=>time(s,1)+','+Math.floor((s%1)*10);
 $('localTime').textContent=code(pairScreens[0].currentTime);
 $('refTime').textContent=code(pairScreens[1].currentTime);
 pairRange.setAttribute('aria-valuetext',Number(pairRange.value).toFixed(1).replace('.',',')+' s em relação ao marco');
}
function seekPair(offset){
 if(!pairActive||!pairStart.length)return;
 const time=pairStart[0]+offset;
 pairScreens[0].currentTime=time;
 pairScreens[1].currentTime=referenceTime(time);
 pairRange.value=offset;
 showPairTime();
}
// A clip can omit loading screens or a menu. Align source time within
// each measured span and jump the omitted intervals at their boundaries.
function referenceTime(local){
 const windows=activePair?.windows;
 if(!windows)return pairStart[1]+local-pairStart[0];
 const [first,,start]=windows.find(([,end])=>local<end)||windows.at(-1);
 return start+local-first;
}
function selectPair(at=null){
 if(!pairActive||!pairScreens.every(v=>v.readyState>=1))return;
 pausePair();
 const index=pairSelector.selectedIndex,marks=activePair.marks;
 const id=Number(pairSelector.value);
 const [a,b]=marks[id];
 pairStart=[a,b];
 const span=media==='inferred'?Infinity:16;
 const before=activePair.windows?a:Math.min(a,b,media==='inferred'?Infinity:12);
 const after=activePair.windows?pairScreens[0].duration-a:Math.min(pairScreens[0].duration-a,pairScreens[1].duration-b,span);
 if(!(before>=0&&after>0)){err('O marco fica fora da gravação.');return}
 pairRange.min=-before;
 pairRange.max=after;
 pairRange.disabled=$('bothPlay').disabled=$('bothReset').disabled=false;
 $('priorMark').disabled=index===0;$('nextMark').disabled=index===marks.length-1;
 const exact=media==='inferred'&&Number.isFinite(at)&&at>=a-before&&at<a+after;
 seekPair(exact?at-a:0);
 if(media==='inferred')savePairLink(exact?at:null);
 else setLink(media==='before'?{camera:id+1}:{comparar:id+1});
}
function savePairLink(at){
 if(activePair?.id){
  const params={partida:activePair.id,marco:Number(pairSelector.value)+1};
  if(Number.isFinite(at))params.tempo=Math.round(at*1000)/1000;
  setLink(params);return;
 }
 if(activePair?.clipStart!=null){
  setLink(clipOptions(activePair.run,activePair.clipFile,activePair.clipStart+(at||0)));
  return;
 }
 const options={estimativa:Number(pairSelector.value)+1};
 if(Number.isFinite(at))options.tempo=Math.round(at*1000)/1000;
 setLink(options);
}
function pairTick(){
 if(!pairRunning)return;
 const [a,b]=pairScreens;
 const delta=a.currentTime-pairStart[0];
 if(delta>=Number(pairRange.max)){pausePair();seekPair(+pairRange.max);return}
 const expected=referenceTime(a.currentTime);
 if(!a.seeking&&!b.seeking&&Math.abs(b.currentTime-expected)>.12)b.currentTime=expected;
 pairRange.value=delta;
 showPairTime();
 pairFrame=requestAnimationFrame(pairTick);
}
function playPair(){
 if(pairRunning){pausePair();return}
 if(+pairRange.max-Number(pairRange.value)<1)seekPair(+pairRange.min);
 pairRunning=true;
 $('bothPlay').textContent='Pausar';
 Promise.all(pairScreens.map(v=>v.play())).then(()=>{
  if(pairRunning){cancelAnimationFrame(pairFrame);pairTick()}
 }).catch(e=>{
  if(!pairRunning||e.name==='AbortError')return;
  pausePair();err('Não consegui reproduzir os dois vídeos locais. Confira os arquivos do jogo.');
 });
}
function clipOptions(id,file,at){
 return {sessao:id,video:file,junto:1,tempo:Math.round(at*1000)/1000};
}
function clipAddress(gameKey,id,file,at){
 return '?'+new URLSearchParams({jogo:gameKey,...clipOptions(id,file,at)});
}
function compareClip(run,clip,at){
 const start=clip.start/run.hz;
 const local=Number.isFinite(at)&&at>=start&&at<clip.end/run.hz?at-start:0;
 const pair={run:run.id,url:path(run,clip.file),clipStart:start,clipFile:clip.file,kind:'gameplay',
  note:run.note,marks:[[0,start,'Início do trecho · '+time(clip.start,run.hz)]]};
 compareAt(0,false,true,local,pair);
}
function compareAt(index=0,previous=false,inferred=false,at=null,selection=null){
 const g=game(),pair=selection||(inferred?g.inferred:previous?g.before:g.compare);
 if(!pair)return;
 stop();showClips();tab(inferred?'inferred':previous?'before':'compare');err('');
 pairActive=true;pairStart=[];activePair=pair;
 const what={gameplay:'Mesmo ponto do percurso',cena:'Cenário na Helengine e no original',modelo:'Modelo na Helengine e no original',menu:'Abertura nos dois vídeos'};
 $('leftLabel').textContent=previous?'Câmera nova':'Helengine';
 $('rightLabel').textContent=previous?'Câmera anterior':'Original';
 $('pairTitle').textContent=previous?'Mudanças na câmera':what[pair.kind]||'Comparar gravações';
 $('pairNote').textContent=(previous?'As duas partidas são da Helengine. A gravação anterior contém giros rápidos. ':pair.kind==='gameplay'?'Os marcos foram alinhados por cena. ':'À esquerda, um teste visual da Helengine. À direita, o jogo original. ')+
   'Os vídeos rodam em velocidade normal. Cada relógio mostra o tempo no seu arquivo.';
 const files=$('pairFiles');files.replaceChildren();files.hidden=!pair.id;
 if(pair.id){
  $('leftLabel').textContent='Helengine · '+trialLabel(pair).toLowerCase();
  $('rightLabel').textContent='Longplay · original';
  $('pairTitle').textContent=pair.title;
  $('pairNote').textContent=pair.note;
  const download=el('a','Salvar vídeo da Helengine · '+time(pair.seconds,1));download.href=pair.url;download.download=key+'-'+pair.id+'.mp4';
  const info=el('a','Dados do teste');info.href=pair.url.slice(0,pair.url.lastIndexOf('/')+1)+'locadora.json';
  info.target='_blank';info.rel='noopener';files.append(download,info);
  files.append(el('span',pair.kind==='partida'?time(pair.verified,1)+' verificados desde o início':'Diagnóstico fora da contagem de campanha'));
  renderHistory();
 }else if(inferred){
  $('leftLabel').textContent='Helengine · comandos estimados';
  $('rightLabel').textContent='Longplay · original';
  $('pairTitle').textContent='Reconstrução do vídeo';
  $('pairNote').textContent=pair.note||'As teclas vêm do replay na Helengine. Os dois vídeos rodam em tempo real. Observe as diferenças no horário do bonde e na chegada do guarda.';
  chosen=runs().find(r=>r.id===pair.run);
  renderHistory();
  showReadings(pairScreens[0],pair.input||chosen);
 }else if(g.inferred&&!previous){
  $('leftLabel').textContent='Helengine · roteiro de teste';
  $('pairNote').textContent='O roteiro serve para testar o percurso. Os marcos foram alinhados por cena, com relógios independentes.';
 }else if(previous){
  $('pairNote').textContent='Dois roteiros de teste da Helengine. A câmera anterior contém giros rápidos.';
 }
 $('player').parentElement.classList.add('paired');
 $('duo').hidden=false;
 pairRange.disabled=$('bothPlay').disabled=$('bothReset').disabled=true;
 $('priorMark').disabled=$('nextMark').disabled=true;
 $('localTime').textContent=$('refTime').textContent='…';
 pairSelector.replaceChildren();
 for(const [i,mark] of [...pair.marks.entries()].sort((a,b)=>a[1][0]-b[1][0])){
  const o=el('option',mark[2]);o.value=i;pairSelector.append(o);
  if(inferred&&!pair.id&&Number.isFinite(at)&&at>=mark[0])index=i;
 }
 if(Number.isInteger(index)&&index>=0&&index<pair.marks.length)pairSelector.value=String(index);
 else pairSelector.selectedIndex=0;
 for(const [i,v] of pairScreens.entries()){
  $(i?'rightDate':'leftDate').replaceChildren(dated(data.modified?.[i?(pair.other||g.cut):pair.url]));
  v.onloadedmetadata=()=>selectPair(at);
  v.onended=()=>{if(pairRunning)pausePair();showPairTime()};
  v.onerror=()=>{pausePair();err('Uma das gravações locais está indisponível.')};
  v.src=i?(pair.other||g.cut):pair.url;v.preload='auto';v.load();
 }
}
pairSelector.onchange=selectPair;
$('priorMark').onclick=()=>{pairSelector.selectedIndex--;selectPair()};
$('nextMark').onclick=()=>{pairSelector.selectedIndex++;selectPair()};
$('bothPlay').onclick=playPair;
$('bothReset').onclick=()=>{pausePair();seekPair(0);if(media==='inferred')savePairLink(null)};
pairRange.oninput=()=>{pausePair();seekPair(Number(pairRange.value))};
pairRange.onchange=()=>{if(media==='inferred'&&pairStart.length)savePairLink(pairStart[0]+Number(pairRange.value))};
$('inferred').onclick=()=>compareAt(0,false,true);
$('compare').onclick=()=>compareAt(-1);
$('before').onclick=()=>compareAt(0,true);

setInterval(()=>{if(!document.hidden)refresh()},20000);
refresh();
