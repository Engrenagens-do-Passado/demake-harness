namespace helengine.demake.unreal3.ReferenceWindow;

internal static class ReviewPages {
    internal static readonly string Gallery = """
<!doctype html>
<html lang="pt-BR"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none';media-src 'self' file:;img-src 'self' file:;style-src 'unsafe-inline';script-src 'unsafe-inline';base-uri 'none';form-action 'none'">
<title>Sete jogos · Aberturas no PS1</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#10151e;color:#faf8ee;font:20px/1.44 "Segoe UI",Arial,sans-serif}main{width:min(1570px,96%);margin:auto;padding:1.4vh 0 3vh}header,nav,.line{display:flex;align-items:center;gap:.65rem;flex-wrap:wrap}header{justify-content:space-between;margin-bottom:1rem}header strong{font-size:1.35rem}small,#where{color:#aed1ed;font-size:1.05rem}section{display:grid;grid-template-columns:minmax(0,1fr) clamp(340px,31vw,460px);gap:2vw;align-items:start}video{display:block;width:100%;height:min(60vh,calc(46vw));background:black;object-fit:contain;border-radius:12px}aside{display:grid;gap:8px}button,a,.check{border:2px solid #506178;border-radius:10px;background:#1e2837;color:inherit;font:600 1.1rem/1.25 "Segoe UI",Arial;cursor:pointer;padding:.65rem 1rem;text-decoration:none}button:hover,a:hover{background:#344760}button[aria-current=true],button.on,#play{color:#0d2023;background:#80f2c0;border-color:#80f2c0}button:focus-visible,a:focus-visible,input:focus-visible{outline:4px solid #ffd377;outline-offset:2px}aside button{display:grid;grid-template-columns:2.1rem 1fr auto;align-items:center;text-align:left;padding:12px;min-height:72px}aside b{font-size:1.25rem}aside span{font-size:1rem;font-weight:500;display:block;opacity:.9}aside i{font-style:normal;font-size:1.05rem}h1{font-size:clamp(26px,2vw,40px);margin:.35rem 0 .2rem;line-height:1.17}p{margin:.45rem 0;font-size:1.19rem;max-width:78ch}nav{margin-top:12px}nav button{min-height:50px}#metrics{color:#93eeca;font-size:1.13rem;font-weight:650}.check{border:none;background:none;display:flex;align-items:center;gap:10px;padding:.35rem}input{width:1.3rem;height:1.3rem;accent-color:#80f2c0}#error{color:#ffc689}a{display:inline-block;font-size:1rem}#where{font-weight:650}.tag{color:#80f2c0;letter-spacing:.07em;font-weight:700;font-size:1rem}#film{min-width:0}#notice{font-size:1.04rem;color:#b5cade}#before[hidden]{display:none}
@media(max-width:930px){section{grid-template-columns:1fr}video{height:auto;max-height:56vh;aspect-ratio:4/3}aside{margin-top:.5rem}main{width:94%}header{margin-bottom:.6rem}aside button{min-height:63px}nav button{font-size:1rem;padding:.6rem}.tag{font-size:.9rem}}
</style>
<main><header><div><div class="tag">HELENGINE &nbsp; / &nbsp; PS1</div><strong>Primeiros segundos</strong></div>
<label class="check"><input type="checkbox" checked id="auto">Tocar em sequência</label></header>
<section><div id="film"><video id="video" controls playsinline preload="auto" aria-label="Vídeo selecionado"></video>
<nav><button id="play">▶ Assistir</button><button id="prev" aria-label="Vídeo anterior">← Anterior</button><button id="next">Próximo →</button><a id="direct" target="_blank">Abrir MP4</a></nav>
<div role="status" id="error"></div>
<h1 id="title"></h1><div id="where"></div>
<div id="metrics"></div><p id="note"></p>
<div class="line"><button id="after" class="on">No DuckStation</button><button id="before">Antes da emulação</button></div>
<p id="notice">Os seis testes novos usam discos separados e reproduzem só o vídeo ou a imagem inicial. O indicador de gravação pode aparecer no topo. O primeiro quadro não foi confirmado.</p>
</div><aside id="list" aria-label="Escolher jogo"></aside></section></main>
<script>
const items=__FILMS__, $=id=>document.getElementById(id), video=$('video');
let current=0;
for (const [index,item] of items.entries()){
 const row=document.createElement('button');
 row.innerHTML='<i></i><div><b></b><span></span></div><i></i>';
 row.children[0].textContent=String(index+1).padStart(2,'0');
 row.querySelector('b').textContent=item.name;
 row.querySelector('span').textContent=item.type;
 row.children[2].textContent=item.duration;
 row.onclick=()=>select(index,true); $('list').append(row);
}
function play(){video.play().catch(()=>{$('error').textContent='Clique em Assistir para iniciar o vídeo com áudio.'});}
function select(index,start,before=false){
 current=index;const item=items[index];
 for(const [i,b] of [...$('list').children].entries())b.setAttribute('aria-current',i===index);
 $('error').textContent='';$('title').textContent=item.name;$('note').textContent=item.detail;
 $('metrics').textContent=before?'Vídeo HVID decodificado no PC':item.metrics;
 $('where').textContent=(before?'Conversão da Helengine':'DuckStation · PS1 com 2 MiB')+'   /   '+item.date;
 $('before').hidden=!item.before;$('after').hidden=!item.before;
 $('before').classList.toggle('on',before);$('after').classList.toggle('on',!before);
 video.poster=item.poster;video.src=before?item.before:item.file;$('direct').href=video.src;
 if(start)play();
}
video.onplay=()=>{$('play').textContent='Pausar';$('error').textContent=''};
video.onpause=()=>{$('play').textContent='▶ Assistir'};
video.onerror=()=>{$('error').textContent='O navegador não conseguiu ler o vídeo. Use Abrir MP4.'};
video.onended=()=>{if($('auto').checked&&current+1<items.length)select(current+1,true)};
$('play').onclick=()=>video.paused?play():video.pause();
$('next').onclick=()=>select((current+1)%items.length,true);
$('prev').onclick=()=>select((current+items.length-1)%items.length,true);
$('before').onclick=()=>select(current,true,true);$('after').onclick=()=>select(current,true);
select(0,false);
</script></html>
""".ReplaceLineEndings("\n")+"\n";
    internal static readonly string Menus = """
<!doctype html><html lang="pt-BR"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none';media-src 'self' file:;img-src 'self' file:;style-src 'unsafe-inline';script-src 'unsafe-inline';base-uri 'none';form-action 'none'">
<title>Menus · Gravações de PC</title>
<style>
*{box-sizing:border-box}body{font:20px/1.5 "Segoe UI",sans-serif;background:#10151e;color:#fffaf1;margin:0}main{width:min(1540px,95%);margin:2vh auto}button,select{font:600 1.15rem "Segoe UI";background:#1f2c3d;color:inherit;padding:11px 16px;border-radius:10px;cursor:pointer;border:2px solid #586b81}button:hover,button:focus,select:focus{border-color:#fff}button[aria-current=true],#pp{background:#83f2c0;color:#0a2328;border-color:#83f2c0}header,nav{display:flex;gap:.65rem;align-items:center;flex-wrap:wrap}header{justify-content:space-between;margin-bottom:1rem}header b{color:#86eec3;letter-spacing:.06em;font-size:1rem}article{display:grid;grid-template-columns:1fr minmax(305px,26%);gap:1.5rem}aside{height:76vh;overflow-y:auto;padding-right:.6rem;scrollbar-width:auto}aside button{display:flex;justify-content:space-between;width:100%;margin-bottom:8px;align-items:center}aside b{font-size:1.23rem}aside span{font-variant-numeric:tabular-nums}video{background:#000;width:100%;aspect-ratio:16/9;max-height:61vh;display:block;margin:0 0 .8rem}section{min-width:0}p{max-width:80ch;font-size:1.18rem}#at{color:#a5ddff;font-size:1.22rem;font-weight:bold;margin:.6rem 0}h1{font-size:1.7rem;line-height:1.15;margin:0}.legend{color:#bed2ed}#note{margin:.4rem 0}#which{margin:0 0 .6rem}.small{font-size:1.05rem}button:focus-visible{outline:3px solid #ffe082;outline-offset:2px}@media(max-width:920px){article{grid-template-columns:1fr}aside{height:auto}}
</style>
<main><header><div><b>REFERÊNCIA PRIVADA · PC</b><h1>O que muda depois do clique?</h1></div><nav id="games"></nav></header>
<article><section><video controls playsinline id="v" aria-label="Trecho da gravação de PC"></video><nav><button id="pp">▶ Assistir</button><button id="back">− 1 s</button><button id="forward">+ 1 s</button><select id="speed" aria-label="Velocidade"><option value="1">1×</option><option value=".5">0,5×</option><option value=".25">0,25×</option></select></nav><div id="at"></div><p id="note"></p><p class="legend small" id="warning"></p></section><div><h1 id="which"></h1><aside id="hits" aria-label="Eventos de controle"></aside></div></article></main>
<script>
const films=__PRIVATE__, $=id=>document.getElementById(id), v=$('v'), t=x=>x.toFixed(2).replace('.',',')+' s';
let item;
function select(i) {
 item=films[i];v.pause();v.poster=item.image;v.src=item.filename;
 $('hits').replaceChildren();
 for(const [j,b] of [...$('games').children].entries())b.setAttribute('aria-current',j===i);
 $('which').textContent=item.hits.length+' eventos';
 $('note').textContent='Escolha um clique para voltar até 1,25 s antes dele. Os tempos são os da gravação original.';
 $('warning').textContent='Os horários estimados pelo nome do vídeo e pela criação do arquivo diferem em '+t(item.spread)+'. O marcador usa a criação. Não mede a latência do jogo.';
 for(const hit of item.hits){
   const b=document.createElement('button');b.innerHTML='<b></b><span></span>';
   b.firstChild.textContent=hit.label+' '+String(hit.number).padStart(2,'0');b.lastChild.textContent='≈ '+t(hit.fromFile);
   b.onclick=()=>{for(const k of $('hits').children)k.setAttribute('aria-current',k===b);v.currentTime=hit.seek;v.playbackRate=+$('speed').value;v.play()};
   $('hits').append(b);
 }
}
for(const [i,film] of films.entries()){const b=document.createElement('button');b.textContent=film.title;b.onclick=()=>select(i);$('games').append(b)}
v.ontimeupdate=()=>{const event=item.hits.filter(h=>v.currentTime>=h.at).at(-1);$('at').textContent='Vídeo original   '+t(item.from+v.currentTime)+(event?'    ·    Último evento estimado   '+event.number:'')};
$('pp').onclick=()=>v.paused?v.play():v.pause();v.onplay=()=>{$('pp').textContent='Pausar';v.playbackRate=+$('speed').value};v.onpause=()=>{$('pp').textContent='▶ Assistir'};
$('speed').onchange=()=>v.playbackRate=+$('speed').value;
$('back').onclick=()=>v.currentTime=Math.max(0,v.currentTime-1);$('forward').onclick=()=>v.currentTime+=1;
select(0);
</script></html>
""".ReplaceLineEndings("\n")+"\n";
}
