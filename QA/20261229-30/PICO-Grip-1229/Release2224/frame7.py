from pathlib import Path
import math,csv,json,statistics,hashlib
p=Path(__file__).resolve().parent.parent
b=p/'r7Ten'
def get(f):return list(csv.DictReader((b/(f+'.csv')).open(encoding='utf-8-sig')))
def load(f):return list(map(json.loads,f.read_text(encoding='utf-8-sig').splitlines()))
def point(x):return [x[k]for k in 'xyz']
def dist(x,y):return math.dist(point(x),point(y))*1000
pairs=get('release-pairs');rel=get('release');imp=get('impacts');rows=[];cards=[]
checked=load(b/'retire-validated.ndjson')
assert len(pairs)==70 and len(rel)==len(imp)==140
for item in pairs:
 case=item['case']; n=item['n']
 row=dict(case=case,n=int(n),order=item['order'],inputSha=item['source'],matched=item['matchingConsumed'],sameDecisions=item['sameDecisions'])
 assert item['matchingConsumed']==item['matchingCadence']=='True'
 t={};stages={};peaks={};r={}
 for arm in 'AB':
  d=b/'daily/ProbeRetire'/('Reference' if arm=='A'else '')/'PicoGrip'/(case+'-'+n)
  t[arm]=load(d/'trace.ndjson')
  stages[arm]=[x for x in checked if (b/x['raw']).parent==d]
  z=next(x for x in rel if (x['case'],x['n'],x['arm'])==(case,n,arm))
  hit=next(x for x in imp if (x['case'],x['n'],x['arm'])==(case,n,arm))
  r[arm]=int(z['end'])
  assert len(stages[arm])==4 and z['normal']=='True' and z['wrongScore']==z['early']==z['rebound']=='False'
  peaks[arm]=int(z['peakAt'])
  assert peaks[arm]==int(hit['peakAt'])
  for k,f in [('JumpMm','terminalMm'),('JumpDeg','terminalDeg'),('ScreenDelta','screenMm'),('PeakMm','maxTable')]:row[arm+k]=float(z[f])
  row[arm+'PeakFrame']=peaks[arm];row[arm+'FirstImpulse']=int(hit['firstImpulse'])
  row[arm+'FirstOverlap']=int(hit['firstPos']) if hit['firstPos']else None
  row[arm+'SpeedChange']=float(z['terminalSpeedDiff'])
  row[arm+'SpinChange']=float(z['terminalSpinDiff'])
 assert r['A']==r['B']
 stop=r['A']
 a,c=t['A'],t['B'];assert len(a)==len(c)
 row.update(frame=stop,beforeReleaseMm=dist(stages['A'][0]['body']['position'],stages['B'][0]['body']['position']),
    beforeRenderMm=dist(stages['A'][0]['screen']['position'],stages['B'][0]['screen']['position']),
    preMaxMm=float(item['preDeltaMm']),firstNonidentical=next((i+1 for i,(x,y)in enumerate(zip(a,c)) if x['position']!=y['position']),None),
    firstDepthDifference=next((i+1 for i,(x,y)in enumerate(zip(a,c)) if i+1>=stop and x['bodyPenetrationMm']!=y['bodyPenetrationMm']),None),
    depthDelta=row['BPeakMm']-row['APeakMm'])
 rows.append(row)
 if case not in ('RollOpen','ReverseOpen','TiltedRelease'):continue
 def textPose(pos):return ' / '.join(f'{x*1000:.6f}'for x in point(pos))
 table=''
 for i,name in enumerate(('原绑定','六轴解除驱动','处理连接','移除关节')):
  table+=f'<tr><td>{name}</td>'+''.join(f'<td>{textPose(stages[arm][i]["body"]["position"])}</td>'for arm in 'AB')+'</tr>'
 peak=max(.02,row['APeakMm'],row['BPeakMm'])*1.15
 s='<svg role="img" aria-label="松手前后杯底对桌重叠深度" viewBox="0 0 880 216"><path d="M64 16V175H850 M457 16V175" fill="none" stroke="#95a5bb" stroke-dasharray="4 2"/><g font-size="13" fill="#505f71"><text x="10" y="21">'+f'{peak:.3f}'+'</text><text x="40" y="177">0</text><text x="64" y="200">−500 ms</text><text x="429" y="200">解绑帧</text><text x="786" y="200">+500 ms</text></g>'
 for arm,color in [('A','#c86723'),('B','#066c84')]:
  pts=' '.join(f'{457+393*(i+1-stop)/36:.2f},{175-158*t[arm][i]["bodyPenetrationMm"]/peak:.3f}'for i in range(stop-37,stop+36))
  s+=f'<polyline fill="none" stroke="{color}" stroke-width="2.3" points="{pts}"/>'
 s+='</svg>'
 title={'RollOpen':'正向转腕张手','ReverseOpen':'反向转腕张手','TiltedRelease':'静态倾斜张手'}[case]
 header=f'{title} · 第 {n} 对 · {item["order"]}　解绑位移 {row["AJumpMm"]:.5f} → {row["BJumpMm"]:.5f} mm　落桌峰值 {row["APeakMm"]:.5f} → {row["BPeakMm"]:.5f} mm'
 cards.append((row['depthDelta'],f'<summary>{header}</summary><section>第 {stop} 帧 · 杯底刚体中心 XYZ，单位 mm · 解绑前两组位置差 {row["beforeReleaseMm"]:.6f} mm<table><thead><tr><th>采样点</th><th class="a">A 原路径</th><th class="b">B 保位</th></tr></thead><tbody>{table}</tbody></table><p>首个非零冲量在 A 第 {row["AFirstImpulse"]} 帧、B 第 {row["BFirstImpulse"]} 帧。重叠峰值在第 {peaks["A"]} / {peaks["B"]} 帧。曲线纵轴为实际碰撞重叠深度，单位 mm，按本对峰值缩放。</p>{s}</section>'))
with (b/'frame-deltas.csv').open('x',encoding='utf-8-sig',newline='')as f:
 w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
html="""<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>ADL 5 · 解绑帧复核</title>
<style>body{background:#f2f5f9;color:#263550;font:16px/1.65 "Microsoft YaHei",sans-serif;max-width:1024px;margin:4vw auto;padding:0 3vw}h1{font-size:1.85em;margin:.3em 0}header{color:#046078;font-weight:700}summary{padding:14px;cursor:pointer;font-weight:600}details{background:white;border:1px solid #dce4ee;margin:10px 0;border-radius:10px}section{padding:14px;overflow:auto}table{border-collapse:collapse;margin:1em 0;width:100%;text-align:left;white-space:nowrap}td,th{border-bottom:1px solid #dee6ee;padding:.48em;font-variant-numeric:tabular-nums}svg{min-width:560px;width:100%}.a{color:#ad551a}.b,a{color:#046078}</style>
<header>NEURALIFE　/　ADL 5　/　73044048　/　合成输入 · PICO 未复测</header>
<h1>解绑瞬间与落杯后的碰撞</h1>
<p><b class="a">橙线 A</b> 清空驱动后改连世界，再销毁关节。<b class="b">蓝线 B</b> 同样清空驱动，保留原锚点连接直至关节销毁。相同 50 ms 练习设置，未开启掌面避让。两条曲线可重合。</p>
<p>先按落桌重叠增量从大到小列出全部 30 对转腕或倾斜动作。展开任一行查看解绑前后实测位置。保位解决了瞬间回跳，但部分试次的落桌重叠更深。该选项默认关闭。</p>
<p><a href="frame-deltas.csv">全部 70 对</a>　<a href="release-windows.csv">逐帧位姿</a>　<a href="impact-windows.csv">碰撞及冲量</a>　<a href="retire-validated.ndjson">四阶段观测</a></p>"""
assert len(cards)==30
html+=''.join(('<details open>'if not i else '<details>')+c+'</details>' for i,(_,c) in enumerate(sorted(cards,reverse=True)))
with (b/'解绑对照.html').open('x',encoding='utf8')as f:f.write(html+'</html>')
print(len(rows),'max pre',max(x['preMaxMm']for x in rows),'same decisions',sum(x['sameDecisions']=='True'for x in rows))
print(max(rows,key=lambda x:x['depthDelta']))
