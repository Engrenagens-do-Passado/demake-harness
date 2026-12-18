namespace helengine.demake.unreal3.ReferenceWindow;
internal static class EventPage {
    internal const string Html="""
<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none';style-src 'unsafe-inline';script-src 'unsafe-inline';img-src 'self' file:;media-src 'self' file:">
<title>Antes e depois · Menus no PC</title>
<style>
*{box-sizing:border-box}body{background:#10161f;color:#f4f6ff;margin:auto;padding:clamp(1rem,2.5vw,2.5rem);max-width:1620px;font:clamp(18px,1.65vw,25px)/1.45 'Segoe UI',sans-serif}
header,nav,footer,.row{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:.65rem}
header{padding-bottom:1rem;border-bottom:1px solid #49576a}nav{justify-content:start}
h1,h2,p,figure{margin:0}h1{font-size:clamp(27px,2.8vw,46px);letter-spacing:-.025em}h2{font-size:1.28em;line-height:1.2}
small,.note{font-size:.82em;color:#c3cddd}button{border:1px solid #586982;color:white;background:#202d40;border-radius:12px;padding:.5em .8em;cursor:pointer;font:600 .86em 'Segoe UI',sans-serif;min-height:47px}
button:hover{background:#354865}button:focus-visible,video:focus-visible{outline:4px solid #ffd984;outline-offset:3px}
button[aria-pressed=true],#play{background:#a4f0de;color:#09242b;border-color:#a4f0de}button:disabled{opacity:.45;cursor:default}
.row{margin:1.25rem 0}.grid{display:grid;grid-template-columns:1fr 1fr;gap:1.1rem}
figure{background:#182231;border-radius:14px;overflow:hidden}figcaption{display:flex;justify-content:space-between;gap:.4rem;padding:.5em .8em;font-variant-numeric:tabular-nums}
#pre figcaption b{color:#ffda96}#post figcaption b{color:#a4f0de}
img{display:block;width:100%;aspect-ratio:16/9;object-fit:contain;background:black}
[data-missing]{padding:3rem 1rem}
#movie{width:min(100%,1050px);margin:0 auto}video{display:block;width:100%;max-height:55vh;background:black;border-radius:12px}
footer{margin:1rem 0;padding-bottom:1rem;border-bottom:1px solid #49576a}
#measure{font-weight:600}#groups{gap:.45rem}#groups button{min-width:2.8em}#clocks{font-variant-numeric:tabular-nums}
[hidden]{display:none!important}@media(max-width:840px){.grid{grid-template-columns:1fr}.row{gap:1rem}footer{gap:.8rem}}
</style></head>
<body>
<header><div><small>Revisão privada do PC</small><h1>Antes e depois dos cliques</h1></div><nav aria-label="Jogo" id="games"></nav></header>
<div class="row"><div aria-live="polite"><h2 id="title"></h2><p id="clocks" class="note"></p></div>
<nav aria-label="Navegar pelos grupos"><button id="prev">← Anterior</button><button id="next">Próximo →</button><button id="play">▶ Ver trecho</button></nav></div>
<main>
<div id="pair" class="grid"><figure id="pre"><figcaption><b>Antes</b><span></span></figcaption><div></div></figure>
<figure id="post"><figcaption><b>Depois</b><span></span></figcaption><div></div></figure></div>
<div id="movie" hidden><video controls playsinline preload="metadata" aria-label="Trecho da gravação original"></video></div>
<footer><div><p id="measure"></p><p id="context" class="note"></p></div><nav id="groups" aria-label="Grupos de cliques"></nav></footer>
<p id="why" class="note"></p><p class="note">Animações e cortes também mudam a imagem. Esta comparação não mede a latência.</p>
</main>
<script>
const data=__REVIEW_DATA__,el=id=>document.getElementById(id),v=document.querySelector('video'),time=n=>n.toFixed(2).replace('.',',')+' s';
let game=0,group=0,stop=null;
function choose(parent,name,aria,act){const b=document.createElement('button');b.textContent=name;b.setAttribute('aria-label',aria);b.onclick=act;el(parent).append(b);return b}
function mark(id,i){[...el(id).children].forEach((b,j)=>b.setAttribute('aria-pressed',String(j===i)))}
function image(id,x){
 const figure=el(id),box=figure.querySelector('div');box.replaceChildren();figure.querySelector('span').textContent=x?time(data[game].from+x.pts):'';
 if(x){const img=new Image();img.src=x.file;img.alt=figure.querySelector('b').textContent+' · '+data[game].title;box.append(img)}
 else{const hint=document.createElement('p');hint.setAttribute('data-missing','');hint.textContent='Sem quadro isolado neste intervalo.';box.append(hint)}
}
function still(){v.pause();stop=null;el('pair').hidden=false;el('movie').hidden=true;el('play').textContent='▶ Ver trecho'}
function show(i){
 const a=data[game];if(i<0||i>=a.pairs.length)return;
 group=i;still();const p=a.pairs[i],r=p.range;
 el('title').textContent=(r.first===r.last?'Clique '+r.first:'Cliques '+r.first+' a '+r.last)+'  ·  '+(i+1)+' de '+a.pairs.length+' grupos';
 el('clocks').textContent='Intervalo estimado de '+time(a.from+r.start)+' a '+time(a.from+r.end);
 el('prev').disabled=!i;el('next').disabled=i===a.pairs.length-1;
 image('pre',p.before);image('post',p.after);mark('groups',i);
 el('measure').textContent=p.luma?p.luma.percent.toFixed(1).replace('.',',')+'% dos pixels mudaram de brilho':'Comparação incompleta';
 el('context').textContent=p.luma?'Diferença de pelo menos '+p.luma.threshold+' em 255 níveis de cinza.':'Veja o vídeo para inspecionar a sequência.';
 el('why').textContent='As duas estimativas de horário diferem em '+time(a.spread)+'. Agrupamos cliques quando os intervalos se sobrepõem.';
}
function select(i){
 game=i;const a=data[i];mark('games',i);el('groups').replaceChildren();v.src=a.file;
 a.pairs.forEach((p,j)=>choose('groups',String(j+1),'Ver grupo '+(j+1),()=>show(j)));show(0)
}
el('prev').onclick=()=>show(group-1);el('next').onclick=()=>show(group+1);
el('play').onclick=()=>{
 if(!el('movie').hidden){still();return}
 el('pair').hidden=true;el('movie').hidden=false;el('play').textContent='Voltar aos quadros';
 const p=data[game].pairs[group];stop=p.stopAt;v.currentTime=p.playFrom;v.play().catch(()=>{if(!el('movie').hidden)el('context').textContent='Use os controles do vídeo para iniciar a reprodução.'});
};
v.ontimeupdate=()=>{if(stop!==null && v.currentTime>=stop){stop=null;v.pause()}};
document.onkeydown=e=>{if(!el('movie').hidden||e.ctrlKey||e.altKey||e.metaKey)return;
 if(e.key==='ArrowLeft')show(group-1);if(e.key==='ArrowRight')show(group+1)};
data.forEach((x,i)=>choose('games',x.title,x.title,()=>select(i)));select(0);
</script></body></html>
""";
}
