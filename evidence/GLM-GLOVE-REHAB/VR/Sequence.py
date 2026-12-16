"""Embed the unmodified JPEG frames captured by the Unity proof player."""
from pathlib import Path
from base64 import b64encode
import sys,json
proof=Path(sys.argv[1])
frames=sorted((proof/'frames').glob('*.jpg'))
assert frames and all(f.stem==f'{i:04}' for i,f in enumerate(frames,1))
out=Path(sys.argv[2])
page="""<!doctype html><html lang="zh"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Neuralife · 右手虚拟接触训练</title>
<style>
*{box-sizing:border-box}body{background:#edf4fc;color:#103957;margin:0;font:16px/1.55 "Microsoft YaHei",sans-serif}
main{max-width:1000px;margin:auto;padding:24px}h1{font-size:25px;margin:0}small{color:#45677d}img{display:block;width:100%;border-radius:14px;background:#cde0f2}
header,section,nav{display:flex;align-items:center;gap:10px;flex-wrap:wrap;margin:14px 0}
header{justify-content:space-between}header b{color:#0769cf;letter-spacing:2px}section{background:white;padding:14px;border-radius:16px}
input{accent-color:#008a9c;flex:1;min-width:120px}button{cursor:pointer;background:white;color:#205279;padding:8px 14px;font:inherit;border:1px solid #ccddea;border-radius:12px}
button:hover,button.active{background:#d9f5fa}#play{color:white;background:#0769cf;border:0;min-width:80px}output{font-variant-numeric:tabular-nums}
</style><main><header><b>NEURALIFE　/　VR</b><small>Windows 模拟输入 · Unity 实际渲染</small></header>
<h1>右手握球 · 中断与恢复</h1><p>固定球直径 72 mm。第二轮保持中注入腕部失追，恢复后重新张开，完成三次对握。</p>
<img id="screen" width="960" style="aspect-ratio:1.6" alt="第一人称坐姿训练画面">
<section><button id="play">暂停</button><input type="range" min="1" id="slider" value="1" aria-label="选择画面"><output></output></section>
<nav></nav><small>按采集顺序播放，每秒 10 张。对齐、提示与结果页作短暂停留。记录中的四秒中断已缩短。无头显和真实手套输入。</small>
</main><script>
const frames=__FRAMES__,img=document.querySelector('img'),p=document.querySelector('#play'),s=document.querySelector('input'),o=document.querySelector('output')
const steps=[[1,'坐姿对齐'],[22,'对握保持'],[40,'分离计次'],[59,'模拟失追'],[67,'恢复张开'],[83,'重新对握'],[129,'本次结果']]
let i=1,running=true
s.max=frames.length
function show(v){i=v;s.value=i;img.src='data:image/jpeg;base64,'+frames[i-1];o.textContent=i+' / '+frames.length;let step=steps.filter(([n])=>n<=i).length-1;document.querySelectorAll('nav button').forEach((b,j)=>b.classList.toggle('active',step===j))}
function toggle(v){running=v;p.textContent=v?'暂停':i===frames.length?'重播':'播放'}
for(let [n,label] of steps){let b=document.createElement('button');b.textContent=label;b.onclick=()=>{show(n);toggle(false)};document.querySelector('nav').append(b)}
p.onclick=()=>{if(i===frames.length)show(1);toggle(!running)}
s.oninput=()=>{show(Number(s.value));toggle(false)}
show(1);setInterval(()=>{if(running){if(i<frames.length)show(i+1);else toggle(false)}},100)
</script></html>"""
out.write_text(page.replace('__FRAMES__',json.dumps([b64encode(f.read_bytes()).decode() for f in frames])),encoding='utf8')
print(out, len(frames))
