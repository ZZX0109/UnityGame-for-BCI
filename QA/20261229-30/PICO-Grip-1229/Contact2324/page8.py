from pathlib import Path
import json, csv, html, hashlib
y=Path(__file__).resolve().parent
root=y.parent/'edge8Prod3'
def read(name):
 with (root/(name+'.csv')).open(encoding='utf-8-sig') as f:return list(csv.DictReader(f))
def trace(f):return list(map(json.loads,f.read_text(encoding='utf-8-sig').splitlines()))
rows=read('cap-times')
links=[]
doc=['''<!doctype html><html lang="zh-Hans"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>ADL 5 | 杯瓶指尖间隙对照</title><style>
*{box-sizing:border-box}body{font:16px/1.65 system-ui,"Microsoft YaHei",sans-serif;margin:0;color:#1c3648;background:#f3f6f8}
main{max-width:1270px;margin:auto;padding:26px 3%}h1{font-size:clamp(24px,3vw,40px);margin:12px 0}p{max-width:68em}a{color:#006460}article{margin:24px 0;background:white;padding:20px;border:1px solid #d6e1e8;border-radius:10px}h2{font-size:21px;margin:0 0 8px}strong{color:#09635e}
figure{margin:0}img{width:100%;border-radius:6px}figcaption{margin-bottom:6px;font-weight:600}section{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(365px,100%),1fr));gap:12px}table{border-collapse:collapse;width:100%;font-variant-numeric:tabular-nums}td,th{padding:.45em;border-bottom:1px solid #dee9ed;text-align:right}td:first-child,th:first-child{text-align:left}header{font-size:14px;color:#37606b}.tbl{overflow-x:auto}small{color:#415c69}</style>
<main><header>Neuralife　/　ADL 5　/　倒牛奶　·　Unity 合成输入　·　df67beee</header>
<h1>食指和小指更靠近杯壁，解绑时刻相同</h1>
<p><strong>PICO 未复测。</strong>以下为同一输入、同一时序的 Unity 原图。A 沿用掌面避让，B 在此基础上调整食指和小指的显示碰撞半径。两组均为 50 ms 练习，关闭松手保位。指尖间隙取显示网格末节到圆柱外包络的最近距离，不能当作支撑或物权证据。点击图片可查看原图。</p>
<p><a href="../edge8Prod3/cap-times.csv">逐帧读数</a>　<a href="../edge8Prod3/geometry8-pairs.csv">输入摘要及绑定</a>　<a href="../edge8Prod3/tests.xml">Unity 结果</a></p>''']
for case,side,title,typ,idx in [('Rotate','Left','左手转杯','back',226),('BottleReturn','Right','右手持奶瓶','bottle',111),('Rotate','Left','左手转回后张开','back',322)]:
 froot=root/'daily/ProbeP8Edge'
 rel=case+'-1'
 dirs=[froot/'Reference/PicoGrip'/rel,froot/'PicoGrip'/rel]
 for f in ('cadence.txt','synthetic-pair.jsonl'):
  assert (dirs[0]/f).read_bytes()==(dirs[1]/f).read_bytes()
 t,z=(trace(d/'trace.ndjson') for d in dirs)
 assert len(t)==len(z)
 flag='bound' if side=='Left' else 'other'
 rr={int(x['slot']):x for x in rows if x['case']==case and x['side']==side and x['trial']=='1'}
 first=next(i for i,q in rr.items() if float(q['displayDeltaMm'])>0)
 bind=next(x['frame'] for x in t if x[flag])
 end=next(x['frame'] for x in t if x['frame']>bind and not x[flag])
 assert all(i[flag]==j[flag] for i,j in zip(t,z))
 doc.append(f'<article><h2>{title} · 第 1 对 · 输入 {idx} · 物理步 {rr[idx]["step"]}</h2><section>')
 for arm,d,label in zip('AB',dirs,['原掌面方案','食指和小指调整后']):
  img=d/f'{typ}-{idx}.png'
  assert img.is_file();links.append(img)
  src='../'+img.relative_to(y.parent).as_posix()
  tip=float(rr[idx]['index'+arm])
  doc.append(f'<figure><figcaption>{arm}　{label}　食指 {tip:.3f} mm</figcaption><a href="{src}"><img src="{src}" alt="{title} {label}"></a></figure>')
 doc.append('</section><div class="tbl"><table><thead><tr><th>输入槽</th><th>状态</th><th>食指 A → B (mm)</th><th>小指 A → B (mm)</th><th>两组刚体距离 (mm)</th></tr></thead><tbody>')
 for i in sorted({first-1,first,bind,idx,end-1,end,end+1}):
  x=rr[i]
  state='持有' if t[i-1][flag] else '已释放' if i>=end else '接近'
  doc.append(f'<tr><td>{i}</td><td>{state}</td>'+''.join(f'<td>{float(x[k+"A"]):.3f} → {float(x[k+"B"]):.3f}</td>' for k in ('index','little'))+f'<td>{float(x["bodyMm"]):.6f}</td></tr>')
 doc.append(f'</tbody></table></div><small>首次显示差异在第 {first} 槽。首次绑定在第 {bind} 槽，解除在第 {end} 槽。表内包含接近及释放期，图片仅对应标题所示时刻。</small></article>')
doc.append('''<p>背侧图仍可见持瓶指形较直。仅凭这一角度无法确认指腹接触、连续曲面穿透或操作自然性。第 1 对的刚体差异不代表全部试次，其他试次解绑后仍出现细小差异。</p></main></html>''')
with (y/'指尖对照.html').open('x',encoding='utf8')as f:f.write('\n'.join(doc))
print(len(links),'Unity captures linked')