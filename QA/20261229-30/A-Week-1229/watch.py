"""Build an offline watch page from completed A takes. Never substitute another build."""
from pathlib import Path
from collections import Counter
import csv,hashlib,json,sys,html,re
root=Path(__file__).resolve().parent
folder=sys.argv[1]
assert re.fullmatch(r'WinA\d+',folder)
b=root/folder
read=lambda p:p.read_text(encoding='utf-8-sig').strip()
js=lambda p:json.loads(read(p))
def sha(p):
 h=hashlib.sha256()
 with p.open('rb') as f:
  for block in iter(lambda:f.read(1048576),b''):h.update(block)
 return h.hexdigest()
rev=read(b/'base.txt')
assert js(b/'entry.json')['build']==rev and js(b/'entry.json')['errors']==0 and len(rev)==40
titles={'L':('双件早餐','先放咖啡，再放吐司。留意错拿和重复交付时的计数。'),
        'retry':('取消，再开一单','第一杯落稳后按 Esc。重新驻车，新订单从 0/2 开始。'),
        'K':('推开蓝盒','先尝试拿被挡住的咖啡，推开障碍后再取杯。'),
        'B':('单杯早餐','从驾驶席通过门口，停到桌边，完成一杯再倒车。'),
        'cut':('土豆切片','双手预设操作。观察每刀落下、刀具归位和松手后的三片土豆。')}
labels=dict(preview='车型预览',denied='拒绝提前接单',drive='通过门口',turn='转向桌边',docked='停稳',order='开单',blocked='取杯被挡',push='推开蓝盒',cup='拿起咖啡',half='已交一件',escape='取消',repark='重新驻车',duplicate='拒绝重复',toast='拿起吐司',confirmed='订单完成',regrip='重新握杆',reverse='倒车',departed='离桌停稳',end='轨迹结束')
labels.update({'wrong-item':'拒绝错拿','slice-0-free':'接近','slice-0-bound':'接触建立','slice-1-bound':'第一片','slice-2-bound':'第二片','slice-3-bound':'第三片','slice-3-free':'松手'})
rows=[];takes=[];sessions=set();guids=set()
for d in sorted((p.parent for p in b.glob('*/player.log')),key=lambda x:(x/'player.log').stat().st_mtime):
 name=d.name
 assert re.fullmatch(r'\w+',name)
 log=read(d/'player.log')
 assert rev in log
 if not (d/'film.json').is_file() or not (d/'exit.txt').is_file() or read(d/'exit.txt')!='0':
  rows.append([name,rev,'未通过',next((l for l in log.splitlines() if 'FAIL ' in l),'证据不完整')]);continue
 f=js(d/'film.json')
 t=f['route'];title,description=titles[t]
 movie=d/(name+'.mp4')
 assert f['sha']==rev and f['mp4_sha256']==sha(movie) and f['tsv_sha256']==sha(d/'frames/frames.tsv') and f['log_sha256']==sha(d/'player.log')
 n=int(f['stream']['nb_read_frames'])
 duration=float(f['stream']['duration'])
 assert abs(n/50-duration)<.001
 if t=='cut':
  phases=[e['phase'] for e in f['events']]
  want=['slice-0-bound','slice-1-bound','slice-2-bound','slice-3-bound','slice-3-free','end']
  assert sorted(want,key=phases.index)==want and phases[-2:] == want[-2:],phases
  stat='三片切下 ｜ 结束时绑定为零'
  src='双手预设'
  eventfile='film.json';sid='';locked=0;ret='';age=''
 else:
  c=js(d/'e50-check.json')
  assert c['build_sha']==rev and c['passed'] and c['frames']==n and c['route']==t
  src='合成鼠标'
  eventfile='e50-events.csv';sid=c['session']
  assert sid not in sessions
  sessions.add(sid)
  for file,digest in c['sha256'].items():assert sha(d/'e50-source'/file)==digest
  for o in c['orders']:guids.add(o['build_guid'])
  locked=sum(o['locked_steps'] for o in c['orders'])
  ret=c['reverse_m']
  with (d/'e50-source/drive.csv').open(encoding='utf-8-sig',newline='') as h:
   age=round(max(float(r['age_s']) for r in csv.DictReader(h))*1000,3)
  stat=' → '.join(str(o['confirmed'])+'/'+str(o['goal'])+(' 已取消' if o['status']=='aborted' else ' 已完成') for o in c['orders'])+' ｜ 倒车 %.3f m'%ret
 chapters=[[e['seconds'],labels[e['phase']]] for e in f['events'] if e['phase'] in labels]
 rows.append([name,rev,'通过',stat,src,sid,n,duration,locked,ret,age,f['mp4_sha256']])
 takes.append(dict(name=name,t=t,title=title,n=n,duration=duration,src=src,desc=description,stat=stat,chapters=chapters,url=movie.relative_to(root).as_posix(),detail=(d/eventfile).relative_to(root).as_posix()))
assert len(guids)==1 and set(x['t'] for x in takes)==set(titles)
# Preserve the chronological order of every attempt. A streak cannot span another task or failure.
byname={x['name']:x for x in takes}
best=cur=0
for row in rows:
 cur=cur+1 if byname.get(row[0],{}).get('t')=='L' else 0
 best=max(best,cur)
with (b/'录像核对.csv').open('w',newline='',encoding='utf-8-sig') as h:
 w=csv.writer(h);w.writerow(['次序','提交','本次结论','判据或原因','输入','驾驶会话','帧','秒','订单锁车物理步','倒车米','最大输入年龄毫秒','MP4 SHA256'])
 for row in rows:w.writerow(row+['']*(12-len(row)))
takes.sort(key=lambda k:list(titles).index(k['t']))
total=Counter(x['t'] for x in takes)
data=json.dumps(takes,ensure_ascii=False,separators=(',',':')).replace('<',r'\u003c')
template=read(root/'Entry/watch.template.html')
for key,value in dict(REV=rev[:8],BUILD=folder,MOVIES=data,STREAK=str(best),COUNT=str(len(takes)),ATTEMPTS=str(len(rows))).items():
 assert '@'+key+'@' in template
 template=template.replace('@'+key+'@',value)
(root/'演示回放.html').write_text(template,encoding='utf8')
print(folder,rev,'passed',len(takes),'attempts',len(rows),total,'longest consecutive L',best,'GUID',guids)
