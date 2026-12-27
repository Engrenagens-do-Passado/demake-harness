'use strict';
// Load per-game evidence lazily. Only the current video owns the frame callback.
window.leituras=(()=>{
 const get=id=>document.getElementById(id), loaded=new Map();
 const modes={gameplay:'Em jogo',dialogue:'Diálogo',loading:'Carregamento',vehicle:'Veículo',menu:'Menu',cinematic:'Cena',unknown:'Trecho incerto'};
 const weapons={weapon_crowbar:'Pé de cabra',weapon_9mmhandgun:'Pistola',weapon_9mmAR:'MP5',weapon_shotgun:'Espingarda',weapon_handgrenade:'Granada'};
 const format=(value,digits=1)=>value.toLocaleString('pt-BR',{maximumFractionDigits:digits,minimumFractionDigits:digits});
 const stamp=t=>[Math.floor(t/60),Math.floor(t%60)].map(n=>String(n).padStart(2,'0')).join(':')+','+String(Math.floor(t*10+.001)%10);
 const words=v=>v.replaceAll('_',' ').replace(/^./u,c=>c.toUpperCase());
 const set=(id,value)=>{if(get(id).textContent!==value)get(id).textContent=value};
 const before=(array,t,key=0)=>{
  let lo=0,hi=array.length;
  while(lo<hi){const i=(lo+hi)>>1;if(array[i][key]<=t)lo=i+1;else hi=i}
  return lo-1;
 };
 let active=0,frame,owner,draw;
 const deliveries=new WeakMap();
 window.locadoraLeitura=block=>{
  if(document.currentScript)deliveries.set(document.currentScript,block);
 };
 function read(src,id,revision){
  const name=src+'?v='+revision;
  if(loaded.has(name))return loaded.get(name);
  const job=new Promise((resolve,reject)=>{
   const script=document.createElement('script');
   script.src=name;
   script.onload=()=>{
    const block=deliveries.get(script);
    script.remove();
    if(block?.id!==id)return reject(new Error('Medições incompatíveis com esta gravação.'));
    resolve(block);
   };
   script.onerror=()=>{script.remove();reject(new Error('A leitura de comandos está indisponível.'))};
   document.head.append(script);
  });
  loaded.set(name,job);
  job.catch(()=>loaded.delete(name));
  return job;
 }
 function close(){
  active++;
  const depth=get('depthVideo'),panel=get('depthPanel');
  depth.onloadedmetadata=depth.onseeked=depth.onerror=panel.ontoggle=null;
  if(depth.getAttribute('src')){depth.pause();depth.removeAttribute('src');depth.load()}
  panel.open=false;
  panel.hidden=true;
  get('player').parentElement.classList.remove('measuring');
  get('reviewFrames').classList.remove('mapped');
  for(const id of ['depthView','mapView','cameraTools'])get(id).hidden=true;
  for(const id of ['nextFrame','prevFrame'])get(id).onclick=null;
  get('cameraLinks').replaceChildren();
  get('trackMap').onclick=get('trackMap').onkeydown=null;
  get('helenCues').onchange=null;
  get('helenEvidence').hidden=true;
  cancelAnimationFrame(frame);
  if(owner&&draw)for(const event of ['play','pause','loadedmetadata','seeked','timeupdate'])owner.removeEventListener(event,draw);
  owner=draw=null; get('trace').hidden=true;
 }
 function mediaFrame(t,n,d){
  // Media seeks can truncate by one microsecond at a frame boundary.
  return Math.max(0,Math.floor((Math.round(t*1e6)+1)*n/(d*1e6)));
 }
 function commands(block,frameIndex){
  const stride=block.stride||4;
  const frameStart=(block.firstBlock||0)+frameIndex*stride;
  const tick=Math.min(block.ticks-1,frameStart+stride-1);
  const index=Math.max(0,before(block.switches,tick));
  const [,f,r,,held]=block.switches[index];
  let pressed=0;
  // A tap shorter than the displayed frame can start and end within it.
  for(let i=index;i>=0;i--){
   pressed|=block.switches[i][3];
   if(block.switches[i][0]<=tick-tick%stride)break;
  }
  const [yaw,pitch,weight,axis,gap]=block.aim[Math.floor(tick/stride)];
  const axes={w:f>0,s:f<0,d:r>0,a:r<0};
  for(const k of get('keyRow').querySelectorAll('kbd'))k.classList.toggle('down',axes[k.dataset.dir]);
  const labels=[f>0?'Avançar':f<0?'Recuar':'',r>0?'Direita':r<0?'Esquerda':''];
  if(Math.abs(Math.max(Math.abs(f),Math.abs(r))-.375)<.001)labels.unshift('Shift');
  const buttons=['Salto','Uso','Ataque','Ataque secundário','Recarga','Agachar','Arma 1','Arma 2','Arma 3','Arma 4','Arma 5'];
  if(block.checks)buttons.push('Mergulhar','Emergir');
  buttons.forEach((name,i)=>{if((pressed|held)&(1<<i))labels.push(name)});
  set('keyLabel',labels.filter(Boolean).join(' + ')||'Sem tecla de movimento');
  set('angles','Rumo '+format(((yaw/10)%360+360)%360)+'° · Inclinação '+format(pitch/10)+'°');
  if(gap)set('tracking','Trecho sem rastreamento visual suficiente. Os comandos deste quadro são incertos.');
  else if(axis!=null){
   set('tracking','Confiança estimada no giro de '+weight+'% e na direção de movimento de '+axis+'%.');
  }else{
   let detail=weight<50?'Poucas referências na imagem. Posição incerta.':weight<75?'Posição aproximada pela imagem.':'Posição apoiada por pontos do cenário.';
   const check=block.checks?.[before(block.checks,tick+1)];
   if(check&&tick+1<=check[4]){
    const [at,cm,hp,armor]=check;
    const distance=cm<100?cm+' cm':format(cm/100,2)+' m';
    detail+=' Em '+stamp(at/block.hz)+', a distância horizontal até a posição estimada era de '+distance+'. Vida '+hp+' · Armadura '+armor+'.';
   }
   set('tracking',detail);
  }
 }
 function signals(motion,t){
  const row=motion.samples[Math.min(motion.samples.length-1,Math.max(0,Math.floor(t*motion.hz)))];
  if(!row||row[0]<1){set('motion','Movimento inconclusivo neste instante.');return}
  const [level,yaw,pitch,forward,right]=row;
  const direction=[forward>0?'frente':forward<0?'trás':'',right>0?'direita':right<0?'esquerda':''].filter(Boolean).join(' e ');
  const turn=(v,a,b)=>Math.abs(v)<3?'':format(Math.abs(v)/10)+'° '+(v<0?b:a);
  const view=[turn(yaw,'à esquerda','à direita'),turn(pitch,'para cima','para baixo')].filter(Boolean).join(' e ');
  set('motion','Câmera · '+(view||'pouco giro')+' em 0,1 s'+(direction?' · Deslocamento aparente para '+direction:'')+(level===1?' · Leitura fraca':''));
 }
 function context(block,t,seek){
  const k=before(block.spans,t,'start');
  const span=k>=0&&t<block.spans[k].end?block.spans[k]:null;
  const state=block.states[before(block.states,t)];
  const hud=state&&t<state[1]?[state[2]&&state[2]+' de vida',state[3]&&state[3]+' de traje',weapons[state[4]],state[5]&&state[5]+'/'+(state[6]||'–')].filter(Boolean):[];
  set('mode',modes[span?.mode]||(hud.length?'Visor detectado':'Modo incerto'));
  set('signalInfo',span?.label||(hud.length?'Vida, traje e arma lidos na imagem quando visíveis.':'A direção aparente pode incluir movimento do cenário.'));
  get('playerState').hidden=!hud.length;
  set('playerState',hud.join(' · '));
  const {actions}=block;
  for(const id of ['eventMoment','priorEvent','nextEvent','evidence'])get(id).hidden=!actions.length;
  if(!actions.length)return;
  const last=before(actions,t+.005,'at');
  const picked=last<0||t-actions[last].at>2&&last+1<actions.length?last+1:last;
  const x=actions[picked];
  set('eventMoment',(x.at>t+.005?'A seguir · ':'')+stamp(x.at)+' · '+words(x.action));
  const confidence=x.confidence>=.85?'forte':x.confidence>=.6?'moderada':'fraca';
  set('evidence',x.evidence+' Evidência '+confidence+(x.uncertainty!=null?' · ±'+format(x.uncertainty,2)+' s':''));
  for(const [button,i] of [['priorEvent',picked-1],['eventMoment',picked],['nextEvent',picked+1]]){
   const b=get(button);b.disabled=!actions[i];
   if(b.dataset.item!==String(i)){b.dataset.item=String(i);b.onclick=actions[i]?()=>seek(actions[i].at):null}
  }
 }
 function link(label,url){
  const a=document.createElement('a');a.href=url;a.textContent=label;a.download=url.split('/').at(-1);get('traceLinks').append(a);
 }
 function profile(h,base,g,seek,ticket,expanded,changed){
  const box=get('helenEvidence'),panel=get('depthPanel'),depth=get('depthVideo'),choices=get('helenCues');
  const plan=get('trackMap'),ctx=plan.getContext('2d'),links=get('cameraLinks');
  const guide=h.guide?new DataView(Uint8Array.from(atob(h.guide.bytes),c=>c.charCodeAt(0)).buffer):null;
  const mapped=!!guide||!!h.cameras.length;
  let turnsOnly=false,chart=null;
  box.hidden=false;
  panel.hidden=!h.depth;
  panel.querySelector('summary').textContent=mapped?'Profundidade e percurso da câmera':'Profundidade da imagem';
  link('Perfil HelenUI',base+'helenui/locadora-'+g.key+'.helenui.zip');
  link('Sinais por quadro',base+'helenui/helenui.json');
  if(h.depth)link('Profundidade MP4',base+'helenui/profundidade.mp4');
  if(guide)link('Giros e movimento com profundidade · CSV',base+'helenui/guia.csv');
  const seconds=i=>(i+.1)*h.d/h.n;
  choices.replaceChildren(new Option('Ir para um sinal do perfil',''));
  for(const [,label,,i] of [...h.cues].sort((a,b)=>a[3]-b[3])){
   choices.add(new Option(stamp(i*h.d/h.n)+' · '+label,i));
  }
  choices.onchange=()=>{
   if(choices.value==='')return;
   const i=Number(choices.value);choices.selectedIndex=0;seek(seconds(i));
  };
  links.replaceChildren();
  links.hidden=!h.cameras.length;
  let toggle;
  if(guide&&h.cameras.length){
   toggle=document.createElement('button');
   toggle.id='showTurns';
   toggle.textContent='Fixar giros';
   toggle.setAttribute('aria-pressed','false');
   toggle.onclick=()=>{turnsOnly=!turnsOnly;plot(frame)};
   links.append(toggle);
  }
  const tracks=h.cameras;
  let chosen=-1,menu,prevTrack,nextTrack;
  const label=c=>stamp(c.frames[0][0]*h.d/h.n)+' · '+c.title+(c.relative?' · relativo':'');
  function chooseTrack(index){
   if(!tracks[index]||ticket!==active)return;
   chosen=index;
   turnsOnly=false;
   seek(seconds(tracks[index].frames[0][0]));
   plot(frame);
  }
  const cameraButtons=tracks.length>5?[]:tracks.map((c,index)=>{
   const button=document.createElement('button');
   button.textContent=label(c);
   button.onclick=()=>chooseTrack(index);
   links.append(button);
   return button;
  });
  if(tracks.length>5){
   menu=document.createElement('select');
   menu.id='cameraMenu';
   menu.setAttribute('aria-label','Trecho de câmera');
   menu.add(new Option('Escolher trecho de câmera ('+tracks.length+')',''));
   menu.options[0].disabled=true;
   menu.selectedIndex=0;
   tracks.forEach((c,i)=>menu.add(new Option(label(c),String(i))));
   menu.onchange=()=>chooseTrack(menu.selectedIndex-1);
   const nav=(name,step)=>{
    const button=document.createElement('button');
    button.type='button';
    button.textContent=name;
    button.onclick=()=>chooseTrack(Number(button.dataset.track));
    button.setAttribute('aria-label',step<0?'Trecho de câmera anterior':'Próximo trecho de câmera');
    return button;
   };
   prevTrack=nav('Anterior',-1);
   nextTrack=nav('Próximo',1);
   links.prepend(menu,prevTrack,nextTrack);
  }
  const hz=h.n/h.d,half=Math.round(hz*2),left=82,right=606;
  function display(asChart){
   if(chart===asChart)return;
   chart=asChart;
   plan.setAttribute('aria-label',chart?'Giros da câmera. Use as setas para mudar de quadro.':'Percurso visto de cima e orientação da câmera');
   plan.setAttribute('role',chart?'slider':'img');
   if(chart){
    plan.tabIndex=0;
    plan.setAttribute('aria-valuemin','0');
    plan.setAttribute('aria-valuemax',String(h.frames-1));
   }else{
    for(const label of ['tabindex','aria-valuemin','aria-valuemax','aria-valuenow','aria-valuetext'])plan.removeAttribute(label);
   }
  }
  plan.onclick=e=>{
   if(!chart||ticket!==active)return;
   const r=plan.getBoundingClientRect(),x=(e.clientX-r.left)*plan.width/r.width;
   step(Math.round((Math.max(left,Math.min(right,x))-left)*2*half/(right-left))-half);
  };
  plan.onkeydown=e=>{
   if(!chart||ticket!==active)return;
   const by={ArrowRight:1,ArrowUp:1,ArrowLeft:-1,ArrowDown:-1,PageDown:-half,PageUp:half,Home:-frame,End:h.frames-1-frame}[e.key];
   if(by!==undefined){e.preventDefault();step(by)}
  };
  function turns(i){
   display(true);
   const a=Math.max(0,i-half),b=Math.min(h.frames-1,i+half);
   const x=k=>(left+right)/2+(k-i)*(right-left)/(2*half);
   const quality=k=>guide.getUint8(k*8),angle=(k,axis)=>guide.getInt16(k*8+axis,true)/100;
   const yaw='#a4edcf',pitch='#ffad79',accent='#d9ff6c',muted='#b5c7c4';
   let peak=0,n=0;
   for(let k=a;k<=b;k++)if(quality(k)>=38){
    n++;peak=Math.max(peak,Math.abs(angle(k,1))*hz,Math.abs(angle(k,3))*hz);
   }
   const bound=[15,30,60,120,240,480,960,1920].find(v=>v>=peak)||Math.ceil(peak);
   const y=speed=>182-speed*111/bound;
   function label(t,u,v,c,align='left'){
    ctx.font='23px Segoe UI';ctx.textAlign=align;ctx.fillStyle=c;ctx.fillText(t,u,v);
   }
   function line(u,v,p,q,c,w=1){
    ctx.beginPath();ctx.moveTo(u,v);ctx.lineTo(p,q);ctx.strokeStyle=c;ctx.lineWidth=w;ctx.stroke();
   }
   line(left,31,left+29,31,yaw,5);label('Horizontal',left+40,39,yaw);
   line(280,31,309,31,pitch,5);label('Vertical',319,39,pitch);
   label('°/s',right,39,muted,'right');
   for(const v of [-bound,0,bound]){
    line(left,y(v),right,y(v),v?'#284340':'#637c77',v?1:2);
    label(String(v),left-12,y(v)+7,muted,'right');
   }
   for(let j=-2;j<=2;j++){
    const u=x(i+half*j/2);
    line(u,65,u,299,j?'#284340':accent,j?1:2);
    label(j?(j>0?'+':'')+j+' s':'agora',u,334,j?muted:accent,'center');
   }
   // Gaps and weak tracks carry no angular observation. Never bridge them.
   for(const [axis,color] of [[1,yaw],[3,pitch]]){
    for(let k=a;k<=b;k++)if(quality(k)>=38){
     const u=x(k),v=y(angle(k,axis)*hz);
     if(k>a&&quality(k-1)>=38)line(x(k-1),y(angle(k-1,axis)*hz),u,v,color,3);
     ctx.fillStyle=color;ctx.beginPath();ctx.arc(u,v,k===i?7:1.8,0,Math.PI*2);ctx.fill();
    }
   }
   const q=quality(i);
   const motion=(v,pos,neg)=>format(Math.abs(v),2)+'°'+(v>0?' '+pos:v<0?' '+neg:'');
   const detail=q<38?'Sem medição confiável':motion(angle(i,1),'à esquerda','à direita')+' · '+motion(angle(i,3),'para cima','para baixo');
   const legend='Quadro '+i+' · '+detail;
   plan.setAttribute('aria-valuenow',String(i));plan.setAttribute('aria-valuetext',legend);
   set('poseText',legend);
   const support=q>=38?'Apoio visual '+q+'/100. ':'';
   set('cameraEvidence',support+n+' de '+(b-a+1)+' quadros medidos. Giros para a esquerda e para cima são positivos. Clique no gráfico para rever um instante.');
  }
  function plot(i){
   if(i<0)return;
   if(!mapped){
    set('cameraEvidence','A escala de cinza varia a cada quadro. Ainda não há um percurso 3D validado para este vídeo.');
    return;
   }
   if(toggle)toggle.setAttribute('aria-pressed',String(turnsOnly));
   function covers(c){
    const j=before(c.frames,i);
    return j>=0&&i-c.frames[j][0]<c.step;
   }
   let index=-1;
   // Respect an explicit selection in overlapping measurements. Otherwise
   // prefer world coordinates, then the finer sampling of the same moment.
   if(!turnsOnly){
    if(chosen>=0&&covers(tracks[chosen]))index=chosen;
    else tracks.forEach((c,j)=>{
     if(c.frames[0][0]>i||c.frames.at(-1)[0]+c.step<=i||!covers(c))return;
     const current=tracks[index];
     if(!current||(current.relative&&!c.relative)||
        (current.relative===c.relative&&c.step<current.step))index=j;
    });
   }
   if(menu){
    if(menu.selectedIndex!==index+1)menu.selectedIndex=index+1;
    const next=index>=0?index+1:tracks.findIndex(c=>c.frames[0][0]>i);
    const prev=index>=0?index-1:(next<0?tracks.length:next)-1;
    for(const [button,at] of [[prevTrack,prev],[nextTrack,next]]){
     if(button.dataset.track===String(at))continue;
     button.dataset.track=String(at);
     button.disabled=!tracks[at];
     button.title=tracks[at]?label(tracks[at]):'';
    }
   }
   cameraButtons.forEach((button,j)=>button.setAttribute('aria-current',String(index===j)));
   const camera=h.cameras[index],j=camera?before(camera.frames,i):-1;
   ctx.clearRect(0,0,plan.width,plan.height);
   if(guide&&j<0){turns(i);return}
   display(false);
   if(j<0||i-camera.frames[j][0]>=camera.step){
    ctx.font='26px Segoe UI';ctx.textAlign='center';ctx.fillStyle='#afbfbd';
    ctx.fillText('Sem posição medida',320,185);
    set('poseText','Escolha um trecho acima para ver o percurso.');
    set('cameraEvidence','A profundidade varia com o quadro. O percurso aparece nos trechos com medições verificadas.');
    return;
   }
   const {frames,error,angle,heldOut}=camera;
   const [source,x,y,z,yaw,pitch,rho]=frames[j];
   const xs=frames.map(a=>a[1]),ys=frames.map(a=>a[2]);
   const xmin=Math.min(...xs),ymin=Math.min(...ys),dx=Math.max(...xs)-xmin,dy=Math.max(...ys)-ymin;
   const floor=camera.relative ? .001 : 1;
   const scale=Math.min(528/Math.max(floor,dx),254/Math.max(floor,dy));
   const sx=v=>320+scale*(v-xmin-dx*.5),sy=v=>180-scale*(v-ymin-dy*.5);
   // Separate subpaths at every gap. Do not connect frames from different models.
   function route(n,color){
    ctx.beginPath();
    for(let k=0;k<=n;k++){
     const [frame,a,b]=frames[k];
     const move=!k||frame-frames[k-1][0]>camera.step;
     if(move)ctx.moveTo(sx(a),sy(b));else ctx.lineTo(sx(a),sy(b));
    }
    ctx.strokeStyle=color;ctx.lineWidth=5;ctx.lineJoin='round';ctx.stroke();
   }
   route(frames.length-1,'#536763');route(j,'#aff0d5');
   ctx.save();ctx.translate(sx(x),sy(y));ctx.rotate(-yaw*Math.PI/180);
   ctx.fillStyle='#d9ff6c';ctx.strokeStyle='#101617';ctx.lineWidth=4;
   ctx.beginPath();ctx.moveTo(24,0);ctx.lineTo(-12,15);ctx.lineTo(-6,0);ctx.lineTo(-12,-15);ctx.closePath();
   ctx.stroke();ctx.fill();ctx.restore();
   if(camera.relative){
    set('poseText','Quadro '+source+' · Rumo relativo '+format(yaw)+'° · Inclinação relativa '+format(pitch)+'°');
    const signal=camera.guided?'ao fluxo óptico com profundidade':'ao fluxo óptico';
    set('cameraEvidence','Sem escala do mapa. A câmera inicial define o plano e o rumo de cada trecho. Diferença mediana de '+format(angle,2)+'° nas '+camera.compared+' viradas comparadas '+signal+'. Correlação de profundidade de '+format(rho,2)+'.');
    return;
   }
   const units=n=>n.toFixed(1).replace('.',',');
   set('poseText','Quadro '+source+' · X '+units(x)+' · Y '+units(y)+' · Z '+units(z)+' · Rumo '+format(yaw)+'° · Inclinação '+format(pitch)+'°');
   set('cameraEvidence','Vista de cima em unidades do mapa. Erro mediano em '+heldOut+' pontos de controle de '+format(error,2)+' unidades e '+format(angle,2)+'°. Correlação de profundidade de '+format(rho,2)+'.');
  }
  function sync(){
   if(ticket!==active||!owner||!panel.open||!h.depth)return;
   if(!depth.getAttribute('src')){
    depth.src=base+'helenui/profundidade.mp4?v='+h.depth.rev;
    depth.load();
   }
   if(depth.readyState<1)return;
   if(!depth.seeking&&Math.abs(depth.currentTime-owner.currentTime)>(owner.paused ? .008 : .09)){
    depth.currentTime=owner.currentTime;
   }
   if(owner.paused||owner.ended)depth.pause();
   else{
    depth.playbackRate=owner.playbackRate;
    if(depth.paused)depth.play().catch(()=>{});
   }
  }
  let frame=-1;
  const frameAt=t=>Math.min(h.frames-1,mediaFrame(t,h.n,h.d));
  const step=by=>{if(ticket===active&&owner)seek(seconds(Math.max(0,Math.min(h.frames-1,frameAt(owner.currentTime)+by))))};
  get('prevFrame').onclick=()=>step(-1);
  get('nextFrame').onclick=()=>step(1);
  const render=t=>{
   if(ticket!==active)return;
   const i=frameAt(t);
   if(frame!==i){
    frame=i;
    const ids=h.runs[before(h.runs,i)].slice(1);
    const ambiguity=ids.filter(k=>h.cues[k][2]==='screen').length>1;
    set('helenFrame','Quadro '+i+' · '+format(h.n/h.d,h.n%h.d?2:0)+' fps');
    set('helenText',(ambiguity?'Tela ambígua · ':'')+(ids.map(k=>h.cues[k][1]).join(' · ')||'Sem sinal do perfil neste quadro.'));
    if(panel.open&&h.depth){
     set('frameClock',stamp(t)+' · '+i);
     get('prevFrame').disabled=i===0;
     get('nextFrame').disabled=i===h.frames-1;
     plot(i);
    }
   }
   sync();
  };
  panel.ontoggle=()=>{
   if(!owner||ticket!==active||!h.depth)return;
   get('player').parentElement.classList.toggle('measuring',panel.open);
   get('reviewFrames').classList.toggle('mapped',panel.open&&mapped);
   get('depthView').hidden=get('cameraTools').hidden=!panel.open;
   get('mapView').hidden=!panel.open||!mapped;
   changed();
   if(!panel.open){depth.pause();return}
   frame=-1;
   render(owner.currentTime);
   if(expanded){
    expanded=false;
    panel.scrollIntoView({block:'start'});
   }
  };
  if(expanded&&h.depth)panel.open=true;
  depth.onloadedmetadata=sync;
  depth.onseeked=sync;
  depth.onerror=()=>{if(ticket===active)set('cameraEvidence','Não foi possível abrir o vídeo de profundidade.')};
  return render;
 }
 async function open(g,v,run,seek,err,expanded=false,changed=()=>{},sourceTime=null,clipStart=0,clipLink=null){
  close();const ticket=active;
  const base='primeira-hora/'+g.key+'/',local=run?'sessoes/'+run.id+'/':null;
  const folder=run?local:base;
  try{
   const block=run?await read(local+'teclas.js','run-'+run.id,run.commandRevision):await read(base+'leituras.js',g.key,g.readings.id);
   const motion=!run&&g.readings.motion?await read(base+'movimento.js','motion-'+g.key,g.readings.motion):null;
   if(ticket!==active)return;
   get('trace').hidden=false;
   get('traceLinks').replaceChildren();
   get('keyRow').hidden=!run;
   get('sourceRow').hidden=!!run;
   get('motion').hidden=!motion;
   set('traceTitle',run?'Comandos estimados na Helengine':'Ações observadas no vídeo');
   let inspect=null,compare=null;
   if(run){
    if(clipLink){
     compare=document.createElement('a');
     compare.textContent='Comparar este trecho com o original';
     get('traceLinks').append(compare);
    }
    if(run.native){
     if(run.control){
      link('Comandos do trecho em CSV',folder+'control.csv');
      link('Percurso da câmera em CSV',folder+'eyes.csv');
     }else link('Estimativas da hora em CSV',folder+'track.csv');
     link('Execuções nativas',folder+'native.json');
     link('Verificação do vídeo',folder+'video.json');
    }else{
     link('Comandos HCTP',folder+'route.hctp');
     link('Medições CSV',folder+'observations.csv');
    }
    const a=document.createElement('a');a.textContent='Leitura da hora original';a.href='?jogo='+g.key+'&entradas=0';
    get('traceLinks').append(a);
    if(sourceTime&&g.readings?.helen?.depth){
     inspect=document.createElement('a');
     inspect.textContent='Ver profundidade neste ponto';
     inspect.hidden=true;
     get('traceLinks').append(inspect);
    }
   }else{
    const events=document.createElement('span');events.textContent=block.actions.length.toLocaleString('pt-BR')+' eventos e sinais';get('traceLinks').append(events);
    link('Evidências JSON',base+'entradas-visiveis.json');
    if(motion)link('Movimento CSV',base+'movimento.csv');
    if(block.states.length)link('Visor CSV',base+'hud/intervalos.csv');
    for(const id of ['eventMoment','priorEvent','nextEvent'])delete get(id).dataset.item;
   }
   owner=v;
   const showProfile=!run&&block.helen?profile(block.helen,base,g,seek,ticket,expanded,changed):null;
   let last=-1;
   draw=()=>{
    if(ticket!==active)return;
    cancelAnimationFrame(frame);
    // The end time is exclusive. Retain the last visible frame on pause.
    const t=run&&Number.isFinite(v.duration)?Math.max(0,Math.min(v.currentTime,v.duration-.001)):v.currentTime;
    const key=run?mediaFrame(clipStart+t,block.hz,block.stride||4):Math.round(t*100);
    if(showProfile)showProfile(t);
    if(inspect){
     const at=sourceTime(t);
     inspect.hidden=!Number.isFinite(at)||at<0||at>=3600;
     if(!inspect.hidden)inspect.href='?jogo='+g.key+'&entradas='+at.toFixed(4)+'&profundidade=1';
    }
    if(key!==last){
     // Clip time is local to the MP4. Commands and checkpoints span the
     // entire run, even when the clip starts well after the first tick.
     const elapsed=clipStart+t;
     if(compare)compare.href=clipLink(elapsed);
     last=key;set('traceTime',stamp(elapsed));
     if(run)commands(block,key);else{context(block,t,seek);if(motion)signals(motion,t)}
    }
    if(!v.paused&&!v.ended)frame=requestAnimationFrame(draw)
   };
   for(const event of ['play','pause','loadedmetadata','seeked','timeupdate'])v.addEventListener(event,draw);
   draw();
  }catch(e){if(ticket===active)err(e.message)}
 }
 return {open,close}
})();
