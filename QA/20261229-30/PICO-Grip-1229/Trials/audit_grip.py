"""Read completed PicoGripJourneyTests recordings. Supports one run or a matched pair.
Run e.g. python -B -X utf8 PICO-Grip-1229/Trials/audit_grip.py baseline candidate
A sole batch with daily/Legacy/PicoGrip is treated as a same-build paired trial.
The optional --out must point to a new child directory of Trials. No live records."""
import argparse,csv,hashlib,json,math,statistics,sys,re
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parent
CASES={
 'Spike':'CheckBothAndOneSpike','Sustained':'CheckSustainedSpike','Lift':'CheckCupLift',
 'ImmediateLift':'CheckImmediateLift','Stationary':'CheckStaticTenSeconds','Translate':'CheckTranslation',
 'SlowTranslate':'CheckSlowTranslation','Rotate':'CheckWristRotation','Release':'CheckRelease',
 'TableRelease':'CheckTableRelease','Calibration':'CalibrateGripPositions'}
NAMES=dict(Spike='双手独立，左腕一次异常',Sustained='双手独立，左腕连续异常',Lift='确认后抬起',
 ImmediateLift='立即抬起',Stationary='悬空静持 10 秒',Translate='1 秒平移 20 cm',
 SlowTranslate='2 秒平移 20 cm',Rotate='转腕 45° 往返',Release='悬空张手',
 TableRelease='放回桌面再张手',Calibration='姿势标定')
def text(p):return p.read_text(encoding='utf-8-sig').strip()
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def rows(p):
 with p.open(encoding='utf-8-sig') as f:
  for line in f:
   if line.strip():yield json.loads(line)
def require(ok,why):
 if not ok:raise ValueError(str(why))
def first(seq,pred):return next((t for t in seq if pred(t)),None)
def index(t):return t['frame'] if t else None
def mm(a,b):return round(1000*math.dist([a[k] for k in 'xyz'],[b[k] for k in 'xyz']),5)
def turn(a,b):
 q=sum(a[k]*b[k] for k in 'xyzw')
 norm=lambda x:math.sqrt(sum(x[k]**2 for k in 'xyzw'))
 return 2*math.degrees(math.acos(min(1,abs(q)/norm(a)/norm(b))))
def numeric(xs):return [v for v in xs if v is not None]
def peak(xs):
 vs=numeric(xs)
 return round(max(vs),5) if vs else None
def middle(xs):
 vs=numeric(xs)
 return round(statistics.median(vs),5) if vs else None

UNMEASURED='未测'

def contact_metrics(t,legacy=False):
 # These fields were absent from early captures. Missing observations must
 # never become zero-depth, no-score or safety-off claims.
 out={k:UNMEASURED for k in (
   '穿透','桌杯已测帧','桌杯正深度帧','桌杯正深度首帧','桌杯峰值帧','桌杯峰值采样序号','桌杯峰值物理时间秒','桌杯峰值阶段',
   '桌杯绑定前峰值mm','桌杯持有峰值mm','桌杯解绑后峰值mm','桌杯解绑后峰值帧',
   '任务误计分','误判成功帧','误判成功首帧','计分物理步首值','计分物理步末值','计分步数倒退',
   '防护','防护不符帧','防护切换次数')}
 def complete(k):return t and all(k in x and x[k]!=None for x in t)
 if complete('tablePenetrationMm'):
  field='tablePenetrationMm'
  require(all(isinstance(x[field],(float,int)) and math.isfinite(x[field]) and x[field]>=0 for x in t),'bad table depth')
  high_index,high=max(enumerate(t,1),key=lambda k:k[1][field])
  positives=[x for x in t if x[field]>0]
  first_bound=index(first(t,lambda x:x['bound']))
  def phase(x):
   if x['bound']:return '持有'
   if first_bound is not None and x['frame']>first_bound:return '解绑后'
   return '绑定前'
  out.update(穿透=high[field],桌杯已测帧=len(t),桌杯正深度帧=len(positives),
    桌杯正深度首帧=index(first(positives,lambda x:True)),桌杯峰值帧=index(high) if positives else None,
    桌杯峰值采样序号=high_index if positives else None,桌杯峰值物理时间秒=high.get('fixedTime',UNMEASURED) if positives else None,
    桌杯峰值阶段=phase(high) if positives else None)
  for key in ('绑定前','持有','解绑后'):
   sample=max((x for x in t if phase(x)==key),key=lambda x:x[field],default=None)
   out['桌杯'+key+'峰值mm']=sample[field] if sample else UNMEASURED
   if key=='解绑后' and sample:out['桌杯解绑后峰值帧']=index(sample) if sample[field]>0 else None
 if complete('success'):
  require(all(type(x['success']) is bool for x in t),'bad task flag')
  bad=[x for x in t if x['success']]
  out.update(任务误计分=int(bool(bad)),误判成功帧=len(bad),误判成功首帧=index(bad[0]) if bad else None)
 if complete('scoredSteps'):
  steps=[x['scoredSteps'] for x in t]
  require(all(type(v) is int and v>=0 for v in steps),'bad step counter')
  out.update(计分物理步首值=steps[0],计分物理步末值=steps[-1],计分步数倒退=sum(a>b for a,b in zip(steps,steps[1:])))
 if complete('protection'):
  g=[x['protection'] for x in t]
  require(all(type(v) is bool for v in g),'bad guard flag')
  out.update(防护='开' if all(g) else '关' if not any(g) else '有切换',
    防护不符帧=sum(v==legacy for v in g),防护切换次数=sum(a!=b for a,b in zip(g,g[1:])))
 return out

def contact_group(group):
 def checked(k):return [x[k] for x in group if x[k] not in (UNMEASURED,None)]
 def aggregate(k,fun):
  vs=checked(k)
  return fun(vs) if vs else UNMEASURED
 def maximum(k):return aggregate(k,max)
 def total(k):return aggregate(k,sum)
 def flag(k):return aggregate(k,lambda values:'/'.join(sorted(set(values))))
 q=max((x for x in group if x['穿透']!=UNMEASURED),key=lambda x:x['穿透'],default=None)
 return dict(桌杯已测试次=len(checked('穿透')) if checked('穿透') else UNMEASURED,
      桌杯已测帧=total('桌杯已测帧'),桌杯正深度帧=total('桌杯正深度帧'),
      穿透=maximum('穿透'),桌杯峰值轮次=q['轮次'] if q and q['穿透']>0 else (None if q else UNMEASURED),
      桌杯峰值采样序号=q['桌杯峰值采样序号'] if q else UNMEASURED,桌杯峰值物理时间秒=q['桌杯峰值物理时间秒'] if q else UNMEASURED,
      桌杯峰值帧=q['桌杯峰值帧'] if q else UNMEASURED,桌杯峰值阶段=q['桌杯峰值阶段'] if q else UNMEASURED,
      桌杯绑定前峰值mm=maximum('桌杯绑定前峰值mm'),桌杯持有峰值mm=maximum('桌杯持有峰值mm'),桌杯解绑后峰值mm=maximum('桌杯解绑后峰值mm'),
      任务误计分=total('任务误计分'),任务已测试次=len(checked('任务误计分')) if checked('任务误计分') else UNMEASURED,
      误判成功帧=total('误判成功帧'),计分物理步末值最小=aggregate('计分物理步末值',min),
      计分物理步末值最大=maximum('计分物理步末值'),计分步数倒退=total('计分步数倒退'),
      防护=flag('防护'),防护不符帧=total('防护不符帧'),防护切换次数=total('防护切换次数'))

def contact_notes(summary):
 def fmt(v):
  if v is None:return '—'
  if isinstance(v,float):return f'{v:.6f}'
  return str(v)
 lines=['## 杯体与桌面接触、倒奶任务结果及防护','',
  '| 批次 | 场景 | 已测帧 | 正深度帧 | 峰值 mm | 持有峰值 mm | 解绑后峰值 mm | 峰值轮次及帧 | 误报任务成功次数 | 计分物理步末值 | 防护 | 状态不符帧 |',
  '|---|---|---:|---:|---:|---:|---:|---|---:|---|---|---:|']
 for x in summary:
  q=fmt(x['桌杯峰值轮次'])+'/'+fmt(x['桌杯峰值帧']) if x['桌杯峰值轮次']!=UNMEASURED else UNMEASURED
  counts=fmt(x['计分物理步末值最小'])
  if x['计分物理步末值最小']!=x['计分物理步末值最大']:counts+='～'+fmt(x['计分物理步末值最大'])
  vals=[x['批次'],x['动作'],x['桌杯已测帧'],x['桌杯正深度帧'],x['穿透'],x['桌杯持有峰值mm'],x['桌杯解绑后峰值mm'],q,
       x['任务误计分'],counts,x['防护'],x['防护不符帧']]
  lines+=['| '+' | '.join(map(fmt,vals))+' |']
 lines+=['',
  '深度是动态采样帧上 Physics.ComputePenetration 对杯子的有效非触发碰撞体与桌面给出的最大值，单位 mm。所有大于零的原始值均计入正深度帧，数值噪声和短时接触也包含在内。该测量不覆盖手指、手掌、杯与奶瓶或采样间隙，不能用来判定手部穿模。按每帧绑定状态分段，未出现的阶段和旧版缺少的字段标为未测。','',
  '该采样使用碰撞体 Transform 位姿，刚体插值可能使同一物理步的两次可见深度不同。此表不主张等同于逐物理步的峰值。失追会令来源帧重复，定位时同时核对轨迹采样序号和物理时间。','',
  '此处各试次均不完成倒奶任务。任务误计分指 success 曾为真的试次数。scoredSteps 是允许调用 PourTask.Tick 的物理步累计值，正值本身不意味着分数增长或任务成功。防护取每帧 guardGrip，Legacy 预期关闭，候选预期开启。']
 return lines

def contacts_only(folder,dest):
 require((folder/'exit.txt').is_file() and (folder/'tests.xml').is_file(),folder)
 detail=[];groups={}
 for legacy in (True,False):
  root=folder/('daily/Legacy/PicoGrip' if legacy else 'daily/PicoGrip')
  label=folder.name+('/Legacy' if legacy else '')
  for src in sorted(root.glob('*-*/trace.ndjson')):
   case,num=src.parent.name.rsplit('-',1)
   t=list(rows(src))
   require(t and all(x['frame']<=y['frame'] for x,y in zip(t,t[1:])),src)
   row=dict(批次=label,用例=case,轮次=int(num),轨迹帧数=len(t),轨迹SHA256=digest(src),**contact_metrics(t,legacy))
   detail.append(row)
   groups.setdefault((label,case),[]).append(row)
 require(detail,folder)
 summary=[dict(批次=b,用例=k,动作=NAMES.get(k,k),总数=len(g),**contact_group(g)) for (b,k),g in groups.items()]
 dest.mkdir()
 save(dest/'逐次.csv',detail);save(dest/'汇总.csv',summary)
 notes=['# ADL5 独立接触数据复核','','PICO 未复测。仅读取已生成的合成回放轨迹，本表不判定握持成功或异常保护通过。','']+contact_notes(summary)
 (dest/'复测.md').write_text('\n'.join(notes)+'\n',encoding='utf8')
 print(dest)

def run(folder,case,attempt,verdict,legacy=False):
 label=folder.name+("/Legacy" if legacy else "")
 p=folder/("daily/Legacy/PicoGrip" if legacy else "daily/PicoGrip")/(case+'-'+str(attempt))
 src=p/'synthetic-pair.jsonl'
 result=text(p/'result.txt')
 fields=dict(re.findall(r'(?<!\S)(\w+)=(\S*)',result))
 require((fields['source'],fields['case'],fields['item'],int(fields['run']))==('SYNTHETIC_REPLAY',case,'1',attempt),p)
 t=list(rows(p/'trace.ndjson'))
 r=list(rows(p/'executor.ndjson'))
 require(t and all(a['frame']+1==b['frame'] and a['revision']<b['revision'] for a,b in zip(t,t[1:])),f'non-fresh frame {p}')
 require(t[-1]['frame']==int(fields['last']),p)
 require(all(e['source']=='UNITY_SIMULATION' for e in r),p)
 require(all(a['record_sequence']<b['record_sequence'] for a,b in zip(r,r[1:])),p)
 plan=int(fields['open'])
 onset=plan+1
 active=t[-1]['frame']
 require(all(a['fixedTime']<=b['fixedTime'] for a,b in zip(t,t[1:])),p)
 n=0;wrist={}
 for i,d in enumerate(rows(src)):
  frame=i//2+1
  require(d['frame']==frame and d['side']==('Left','Right')[i%2] and abs(d['time']-frame/72)<1e-7,p)
  require(len(d['tracked'])==26 and len(d['valid'])==26 and all(d['valid']),p)
  if i%2==0:wrist[frame]=d['tracked'][0]
  n=i+1
 require(n%2==0 and n//2>=max(active,onset),p)
 held=first(t,lambda x:x['bound'])
 other=first(t,lambda x:x['other'])
 lost=first(t,lambda x:held and x['frame']>held['frame'] and not x['bound'])
 rebound=first(t,lambda x:lost and x['frame']>lost['frame'] and x['bound'])
 peerLoss=first(t,lambda x:other and x['frame']>other['frame'] and not x['other'])
 fault=first(t,lambda x:x['fault'])
 attach=first(r,lambda e:e['event_type']=='command' and e['object_id']==1 and e['command_type']=='Attach' and e['accepted'])
 require(bool(held)==bool(attach),p)
 if attach:
  require(attach['hand']=='Left' and attach['source_revision']==held['revision'],p)
 if other:
  require(any(e['event_type']=='command' and e['object_id']==2 and e['command_type']=='Attach' and e['hand']=='Right' and e['accepted'] for e in r),p)
 idx=lambda q:[e for e in r if e['object_id']==q]
 cups=idx(1)
 stops=lambda q:[e['event_type']+'/'+e['command_type']+'/'+e['terminal'] for e in idx(q) if e['event_type']=='physical_drop' or e['command_type'] in ('Cancel','Release','Detach')]
 hit=int(fields['strike'])
 before=first(t,lambda x:x['frame']==hit-1)
 sample=first(t,lambda x:x['frame']==hit)
 if hit:
  require(before and before['bound'] and before['other'],f'no paired binding before shock {p}')
 group='局部异常' if case in ('Spike','Sustained') else ('标定' if case=='Calibration' else '正常动作')
 early=bool(lost and lost['frame']<onset)
 intentional=bool(lost and lost['frame']>=onset and lost['released'])
 owner_changed=bool(held and any(x['bound'] and x['generation']!=held['generation'] for x in t))
 held_samples=[x for x in t if x['bound'] and x['frame']<onset]
 duration=elapsed=physics_count=None
 if case=='Stationary':
  times=[x['fixedTime'] for x in held_samples if 154<=x['frame']<=plan]
  if times:
   elapsed=max(times)-min(times)
   if len(times)==plan-154+1:
    # Time.fixedDeltaTime is float32. Verify a contiguous sequence of
    # nominal 20 ms steps and report its literal timestamp span separately.
    require(all(abs(b-a)<1e-8 or abs(b-a-.02)<1e-7 for a,b in zip(times,times[1:])),p)
    physics_count=sum(b>a for a,b in zip(times,times[1:]))
    duration=physics_count/50
 open_ms=round(1000*(lost['frame']-onset)/72,3) if intentional else None
 measured=bool(held and (lost or active>=onset))
 rawY=[(wrist[k]['position']['y']-wrist[1]['position']['y'])*1000 for k in range(1,onset)]
 rawX=[(wrist[1]['position']['x']-wrist[k]['position']['x'])*1000 for k in range(1,onset)]
 rawTurn=[turn(wrist[k]['rotation'],wrist[1]['rotation']) for k in range(1,onset)]
 actualY=[(x['position']['y']-held['position']['y'])*1000 for x in held_samples]
 actualX=[(held['position']['x']-x['position']['x'])*1000 for x in held_samples]
 actualTurn=[turn(x['rotation'],held['rotation']) for x in held_samples]
 expected=next((k for k in range(1,onset) if rawY[k-1]>.1),None)
 side=case in ('SlowTranslate','Translate')
 rot=case=='Rotate'
 required=200 if side else 45 if rot else 10 if case=='Stationary' else 100
 unit='°' if rot else 's' if case=='Stationary' else 'mm'
 actual=actualX if side else actualTurn if rot else [duration] if case=='Stationary' else actualY
 reference=rawX if side else rawTurn if rot else [10.] if case=='Stationary' else rawY
 current=reference[:active] if case!='Stationary' else [max(0,min(active,plan)-154)/72]
 returned=actualTurn[-1] if actualTurn and rot and held_samples[-1]['frame']==plan else None
 maximum=max(numeric(actual),default=None)
 # A measured movement target uses the full, unrounded physical sample. No
 # tolerance is added. The program's float inputs are recorded separately.
 passed=bool(measured and maximum is not None and maximum>=required and not early and not owner_changed and
             (not rot or (returned!=None and returned<=5)) and (case not in ('Release','TableRelease') or intentional))
 if group!='正常动作':passed=None
 half=required/2
 pi=next((i+1 for i,val in enumerate(reference) if val>=half),None)
 ai=next((x['frame'] for x,val in zip(held_samples,actual) if val!=None and val>=half),None)
 if case=='Stationary':pi=ai=None
 firstStop=first(cups,lambda x:x['event_type']=='physical_drop')
 # Only normal releases confirmed both in the contact owner and by the physical executor.
 if intentional:
  require(any(e['command_type']=='Release' and e['terminal']=='Released' and e['accepted'] for e in cups),p)
 cancelled=any(e['command_type']=='Release' and e['terminal']=='Cancelled' and e['accepted'] for e in cups)
 expected_stop=case=='Sustained' and early and cancelled and hit and int(fields['count'])>=2 and not fault
 accidental=early and not expected_stop
 actual_release=case in ('Release','TableRelease')
 no_data=not held or not measured
 full_raw=max(numeric(reference),default=None)
 mask_changes=sum(x['mask']!=y['mask'] for x,y in zip(held_samples,held_samples[1:]))
 steady=[x for x in held_samples if x['frame']>=154]
 line=dict(批次=label,输入='SYNTHETIC_REPLAY',用例=case,场景=NAMES[case],分类=group,轮次=attempt,
    NUnit整组=verdict,本次=fields['result'],写入纳秒=(p/'result.txt').stat().st_mtime_ns,计划开指帧=onset,
    抬升断言mm=90 if case!='Sustained' else None,平移断言mm=190 if side else None,转角断言度=40 if rot else None,返回断言度=5 if rot else None,静持断言秒=9.999 if case=='Stationary' else None,
    原始输入未舍入=full_raw,实测未舍入=maximum,主动松手专项达标=(intentional and not rebound and not fault) if actual_release else None,
    意外失去=int(accidental),预期安全中止=int(bool(expected_stop)),意图未知=int(held is not None and no_data),失追次数=0,
    静持物理步数=physics_count,物理时间戳原差秒=elapsed,持有期掩码变化=mask_changes,
    静持起点后最大抖动mm=peak(mm(x['position'],steady[0]['position']) for x in steady) if case=='Stationary' else None,
    脚本中止=int(bool(fault or 'interrupted' in fields['result'])),**contact_metrics(t,legacy),工程目标=required,单位=unit,原始输入峰值=peak(reference),已消费输入峰值=peak(current),
    物体实测峰值=peak(actual),严格达到=passed,转回残角度=returned,首次输入半程=pi,首次实测半程=ai,
    半程滞后ms=round((ai-pi)*1000/72,3) if ai and pi else None,初次抬手离首绑定帧=expected-index(held) if held and expected else None,序列帧=n//2,轨迹末帧=active,首持有=index(held),同伴首持有=index(other),
    候选突跳=hit or None,次数=int(fields['count']),首次解绑=index(lost),同伴首次解绑=index(peerLoss),
    主动开指帧=onset if active>=onset else None,开指到解绑ms=open_ms,
    意图可判=int(measured),提前失去=int(early),主动释放=int(intentional),同伴连带=int(bool(peerLoss and peerLoss['frame']<onset)),
    重吸=index(rebound),代次更替=int(owner_changed),首次故障=index(fault),首次故障提示=fault['fault'] if fault else None,
    杯端终止='|'.join(stops(1)),瓶端终止='|'.join(stops(2)),保持时长秒=duration,
    最初误差mm=mm(attach['actual_position_m'],attach['desired_position_m']) if attach else None,
    最大抬高mm=peak((x['position']['y']-held['position']['y'])*1000 for x in held_samples),
    最大横移mm=peak((held['position']['x']-x['position']['x'])*1000 for x in held_samples),
    最大转角度=peak(turn(x['rotation'],held['rotation']) for x in held_samples),
    转腕期间杯底中心水平位移峰值mm=peak(1000*math.hypot(x['position']['x']-held['position']['x'],x['position']['z']-held['position']['z']) for x in held_samples if x['frame']>=154) if rot else None,
    位置误差峰值mm=peak(x['position_error_m']*1000 for x in cups if x['event_type']=='physics_step'),
    角度误差峰值度=peak(x['angular_error_deg'] for x in cups if x['event_type']=='physics_step'),
    滑移设定mm=round(attach['max_slip_m']*1000,4) if attach else None,
    合成输入SHA256=digest(src),轨迹SHA256=digest(p/'trace.ndjson'),执行器SHA256=digest(p/'executor.ndjson'))
 # Dump the observed transitions only. Do not fill missing frames after an abort.
 at=hit or index(lost) or onset
 window=[dict(批次=label,用例=case,轮次=attempt,相对帧=x['frame']-at,frame=x['frame'],revision=x['revision'],fixedTime=x['fixedTime'],
    杯持有=x['bound'],杯代次=x['generation'],瓶持有=x['other'],瓶代次=x['secondGeneration'],mask=x['mask'],
    桌杯穿透mm=x.get('tablePenetrationMm',UNMEASURED),倒奶成功=x.get('success',UNMEASURED),
    计分物理步=x.get('scoredSteps',UNMEASURED),防护=x.get('protection',UNMEASURED),目标=x['target'],杯实际米=json.dumps(x['position'],separators=(',',':')),瓶实际米=json.dumps(x['secondPosition'],separators=(',',':')),
    杯目标米=json.dumps(x['goal'],separators=(',',':')) if x['bound'] else '',故障=x['fault'])
    for x in t if abs(x['frame']-at)<=36]
 return line,window

def collect(folder,scope=None,legacy=False):
 require((folder/'exit.txt').is_file(),folder)
 xml=ET.parse(folder/'tests.xml').getroot()
 out={};windows=[]
 tests=[x for x in xml.iter('test-case') if '.PicoGripJourneyTests.' in x.get('fullname','') and x.get('result') in ('Passed','Failed')]
 parent=folder/('daily/Legacy/PicoGrip' if legacy else 'daily/PicoGrip')
 for case,method in CASES.items():
  if scope is not None and case not in scope:continue
  found=[x for x in tests if x.get('name')==method]
  attempts=sorted(int(q.name.split('-')[-1]) for q in parent.glob(case+'-*') if q.is_dir() and q.name.split('-')[-1].isdigit())
  if not attempts and (legacy or not found):continue
  require(len(found)==1,(folder,case,method))
  require(attempts==list(range(1,4)) or attempts==list(range(1,11)),(folder,case,attempts))
  for num in attempts:
   verdict='同一套件对照单列' if legacy else found[0].get('result')
   line,window=run(folder,case,num,verdict,legacy)
   out[case,num]=line
   windows+=window
  if not legacy:
   require((found[0].get('result')=='Passed')==all(out[case,num]['本次']=='ok' for num in attempts),(case,method))
 require(out,folder)
 if scope is not None:require(set(scope)==set(k[0] for k in out),('different scope',folder,scope))
 return out,windows

def save(path,table):
 with path.open('x',encoding='utf-8-sig',newline='') as f:
  writer=csv.DictWriter(f,fieldnames=list(table[0]));writer.writeheader();writer.writerows(table)
def span(values):
 values=numeric(values)
 if not values:return '—'
 if min(values)==max(values):return f'{min(values):.4f}'
 return f'{min(values):.4f}–{max(values):.4f}'

def report(dest,summary,allrows,paired,same_build):
 lines=['# ADL 5 抓握输入及物理实测','',
 'PICO 未复测。仅限 Unity 场景的 72 Hz 合成输入。以下以首次左手 1 号杯绑定作为实测起点。杯体原点位于底部中心。旋转为原地绕腕竖轴往返，平移为向左横移。各次均独立建场。','',
 '| 批次 | 动作 | 尝试 | 绑定 | 主动开指前失去 | 同伴提前失去 | 脚本达标 | 输入最大值或时长 | 物体最大值或时长 | 实测达目标 | 松手中位 / 最慢 ms |',
 '|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
 for s in summary:
  t=[r for r in allrows if (r['批次'],r['用例'])==(s['批次'],s['用例'])]
  v=t[0]
  delay='—' if s['松手中位ms']==None else str(s['松手中位ms'])+' / '+str(s['松手最慢ms'])
  passed=s['达到完整实测目标']
  lines.append('| '+' | '.join(map(str,[s['批次'],s['动作'],s['总数'],s['获得物权'],s['提前失去'],s['同伴提前失去'],s['成功'],
   span(r['原始输入峰值'] for r in t)+' '+v['单位'],span(r['物体实测峰值'] for r in t)+' '+v['单位'],'—' if passed==None else passed,delay]))+' |')
 lines+=['','输入列为整条合成指令的最大值。早退时已消费的部分另见逐次表。脚本达标沿用原测试的防脱落断言，包括 90 mm 持物抬升、190 mm 平移和 40° 旋转。独立实测目标按未取整的 100 mm、200 mm、45° 返回至 5° 内、悬空 10 s 判定。主动释放还须确认正常解绑。外部扰动与标定不参与目标统计。','',
 '输入为同一组合成动作时，重复试次测程序一致性，不可推广为人体成功率。Lift 与 Release 均包含悬空张手，不能把两个动作相加扩大样本量。悬空时长为要求保持期间的已绑定物理时间。松手延迟由首次开指输入帧到物理执行器解除绑定按 72 Hz 计算。','',
 '突跳发生在第 90 个动态样本，编辑器仅把已获支撑的左手候选目标上移 120 mm。连续异常时有意中止的左手释放按提前失去列出，不能当作普通动作脱落。输入序列、时间与绑定代次可在原始记录查回。','',
 '[逐次数据](逐次.csv) · [逐帧窗口](逐帧.csv) · [汇总](汇总.csv) · [证据边界](说明.md)']
 lines += ['','## 脱手与中止','',
 '| 批次 | 场景 | 建立率 | 意外脱手率 | 失追 | 持有后意图未知 | 中止 | 未建立 | 预期安全中止 | 正常松开 | 误重抓 |',
 '|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
 for s in summary:
  lines.append('| '+' | '.join(str(s[k]) for k in ('批次','动作','建立率','意外脱手率','失追','意图未知','中断提示','未获得','预期安全中止','正常主动松开','误吸附'))+' |')
 lines += ['','意外脱手率以已绑定且松手意图可判断的试次为分母。中止、未建立、误重抓单列。连续异常测试的主动保护性中止另列，任一对照批次的异常清理仍列在提前失去内。所有输入帧均完整，遮挡与失追未注入。杯桌深度与倒奶任务成功标志另见下表。','',
 '原始输入未舍入列保留 Unity 单精度数据。静持 10 秒按 720 个源帧间隔、500 个连续 20 ms 物理步核对，原始物理时间戳之差另列。悬空和桌面张手的松开判定独立于 100 mm 轨迹幅度，见主动松手专项达标列。']
 lines += ['']+contact_notes(summary)
 if paired:
  lines+=['','## 同输入配对','',f'配对 {len(paired)} 组，按动作、轮次比对原始输入文件 SHA-256，全部相同。A 为'+('同一构建关闭防护时的 Legacy，B 为候选。按 result.txt 写入时间核对先后顺序。' if same_build else '第一批次，B 为第二批次。两批分次采集，不宣称交替。'),'','[逐次配对](配对.csv) · [配对汇总](配对汇总.csv)']
  if same_build:
   lines+=['',f'奇数 AB 偶数 BA 文件顺序核对为 {sum(x["计划一致"] for x in paired)}/{len(paired)}。如文件被复制且时间有变，须回看 Unity 日志。']
 (dest/'复测.md').write_text('\n'.join(lines)+'\n',encoding='utf8')

def ratio(m,n):return f'{m}/{n} ({m/n:.1%})' if n else '— (0/0)'

def compare(left,right,same):
 require(left.keys()==right.keys(),'different sample scope')
 paired=[];groups=[]
 for pair,a in left.items():
  b=right[pair]
  for key in ('合成输入SHA256','计划开指帧','序列帧','工程目标','抬升断言mm','平移断言mm','转角断言度','返回断言度','静持断言秒'):
   require(a[key]==b[key],('unmatched',pair,key))
  case,num=pair
  order='AB' if a['写入纳秒']<b['写入纳秒'] else 'BA' if b['写入纳秒']<a['写入纳秒'] else '未知'
  planned=('AB' if num%2==1 else 'BA') if same else '分批'
  diff=lambda k: round(b[k]-a[k],6) if a[k]!=None and b[k]!=None else None
  paired.append(dict(用例=case,轮次=num,合成输入SHA256=a['合成输入SHA256'],顺序计划=planned,写入顺序=order,计划一致=(planned==order if same else None),
       A批次=a['批次'],B批次=b['批次'],A结果=a['本次'],B结果=b['本次'],A意外=a['意外失去'],B意外=b['意外失去'],
       A同伴连带=a['同伴连带'],B同伴连带=b['同伴连带'],A中止=a['脚本中止'],B中止=b['脚本中止'],
       A计划安全中止=a['预期安全中止'],B计划安全中止=b['预期安全中止'],A首持有=a['首持有'],B首持有=b['首持有'],
       A首次解绑=a['首次解绑'],B首次解绑=b['首次解绑'],A同伴解绑=a['同伴首次解绑'],B同伴解绑=b['同伴首次解绑'],
       A松手ms=a['开指到解绑ms'],B松手ms=b['开指到解绑ms'],松手变化ms=diff('开指到解绑ms'),
       A最大位置误差mm=a['位置误差峰值mm'],B最大位置误差mm=b['位置误差峰值mm'],位置误差变化mm=diff('位置误差峰值mm'),
       A角误差度=a['角度误差峰值度'],B角误差度=b['角度误差峰值度'],角误差变化度=diff('角度误差峰值度'),
       原始输入未舍入=a['原始输入未舍入'],目标=a['工程目标'],单位=a['单位'],A实测=a['实测未舍入'],B实测=b['实测未舍入'],
       A杯桌峰值mm=a['穿透'],B杯桌峰值mm=b['穿透'],A持有杯桌峰值mm=a['桌杯持有峰值mm'],B持有杯桌峰值mm=b['桌杯持有峰值mm'],
       A误判任务成功=a['任务误计分'],B误判任务成功=b['任务误计分'],A计分物理步末值=a['计分物理步末值'],B计分物理步末值=b['计分物理步末值'],
       A防护=a['防护'],B防护=b['防护'],A防护不符帧=a['防护不符帧'],B防护不符帧=b['防护不符帧'],
       A严格达到=a['严格达到'],B严格达到=b['严格达到'],A杯端终止=a['杯端终止'],B杯端终止=b['杯端终止']))
 for case in CASES:
  rr=[x for x in paired if x['用例']==case]
  if not rr:continue
  control=contact_group([v for (k,_),v in left.items() if k==case])
  trial=contact_group([v for (k,_),v in right.items() if k==case])
  groups.append(dict(用例=case,动作=NAMES[case],A杯桌峰值mm=control['穿透'],B杯桌峰值mm=trial['穿透'],
    A误报任务成功=control['任务误计分'],B误报任务成功=trial['任务误计分'],A防护=control['防护'],B防护=trial['防护'],配对数=len(rr),同输入数=len(rr),
   计划顺序一致=sum(x['计划一致'] for x in rr) if same else None,
   均通过=sum(x['A结果']=='ok' and x['B结果']=='ok' for x in rr),
   均失败=sum(x['A结果']!='ok' and x['B结果']!='ok' for x in rr),
   转为通过=sum(x['A结果']!='ok' and x['B结果']=='ok' for x in rr),
   转为失败=sum(x['A结果']=='ok' and x['B结果']!='ok' for x in rr),
   A意外=sum(x['A意外'] for x in rr),B意外=sum(x['B意外'] for x in rr),
   A同伴连带=sum(x['A同伴连带'] for x in rr),B同伴连带=sum(x['B同伴连带'] for x in rr),
   A安全中止=sum(x['A计划安全中止'] for x in rr),B安全中止=sum(x['B计划安全中止'] for x in rr),
   可比较松手次数=sum(x['松手变化ms']!=None for x in rr),松手变化中位ms=middle(x['松手变化ms'] for x in rr)))
 return paired,groups

def main():
 cli=argparse.ArgumentParser(description=__doc__)
 cli.add_argument('batch',nargs='+')
 cli.add_argument('--out')
 cli.add_argument('--contacts-only',action='store_true',help='only audit table/score/guard, including fault-injection cases')
 cli.add_argument('--require-pairs',type=int,choices=(3,10),help='fail if same-build A/B pairs or expected order are absent')
 cli.add_argument('--cases',help='explicit subset, e.g. Spike,Sustained')
 a=cli.parse_args()
 require(1<=len(a.batch)<=2,'one batch or a pair')
 dest=ROOT/(a.out or ('contacts-' if a.contacts_only else 'audit-')+'-'.join(a.batch))
 require(dest.resolve().parent==ROOT and not dest.exists(),dest)
 folders=[ROOT.parent/b for b in a.batch]
 require(all(p.resolve().parent==ROOT.parent for p in folders),folders)
 if a.contacts_only:
  require(len(folders)==1 and not a.cases and not a.require_pairs,'--contacts-only takes one entire batch')
  return contacts_only(folders[0],dest)
 same=len(folders)==1 and (folders[0]/'daily/Legacy/PicoGrip').is_dir()
 if a.require_pairs:require(same,'missing daily/Legacy/PicoGrip reference folder')
 mode=[(folders[0],True),(folders[0],False)] if same else [(f,False) for f in folders]
 allrows=[];windows=[];datasets=[];summary=[];paired=[]
 scope=a.cases.split(',') if a.cases else None
 if scope:require(all(c in CASES for c in scope),scope)
 for folder,legacy in mode:
  trials,measured=collect(folder,scope,legacy)
  scope=list(dict.fromkeys(case for case,_ in trials))
  datasets.append(trials)
  allrows+=list(trials.values());windows+=measured
  for case in CASES:
   tests=[r for (key,_),r in trials.items() if key==case]
   if not tests:continue
   durations=[r['开指到解绑ms'] for r in tests]
   acquired=sum(x['首持有']!=None for x in tests)
   measured_n=sum(x['意图可判'] for x in tests)
   accidental=sum(x['意外失去'] for x in tests)
   require(accidental<=measured_n<=acquired,(case,folder))
   summary.append(dict(批次=tests[0]['批次'],用例=case,动作=NAMES[case],总数=len(tests),成功=sum(x['本次']=='ok' for x in tests),
      获得物权=acquired,未获得=len(tests)-acquired,建立率=ratio(acquired,len(tests)),
      持有且意图可判=measured_n,提前失去=sum(x['提前失去'] for x in tests),
      意外脱手=accidental,意外脱手率=ratio(accidental,measured_n),预期安全中止=sum(x['预期安全中止'] for x in tests),
      失追=sum(x['失追次数'] for x in tests),意图未知=sum(x['意图未知'] for x in tests),**contact_group(tests),
      达到完整实测目标=sum(x['严格达到'] is True for x in tests) if tests[0]['严格达到']!=None else None,
      正常主动松开=sum(x['主动释放'] for x in tests),同伴提前失去=sum(x['同伴连带'] for x in tests),
      中断提示=sum(x['脚本中止'] for x in tests),误吸附=sum(x['重吸']!=None for x in tests),
      松手中位ms=middle(durations),松手最慢ms=peak(durations),最大位置误差mm=peak(x['位置误差峰值mm'] for x in tests),最大角度误差度=peak(x['角度误差峰值度'] for x in tests)))
 if len(datasets)==2:paired,groups=compare(*datasets,same)
 if a.require_pairs:
  require(paired and all(x['配对数']==a.require_pairs for x in groups),('unexpected pair count',a.require_pairs))
  require(all(x['A防护不符帧']==0 and x['B防护不符帧']==0 for x in paired),'missing or wrong guard mode')
  require(all(x['计划一致'] for x in paired),'check result.txt timestamps and original Unity log for pair order')
 dest.mkdir()
 save(dest/'逐次.csv',allrows);save(dest/'逐帧.csv',windows);save(dest/'汇总.csv',summary)
 if paired:
  save(dest/'配对.csv',paired)
  save(dest/'配对汇总.csv',groups)
 (dest/'说明.md').write_text("""# ADL 5 合成双手物理复测

PICO 未复测。DailyTaskLab 的 Pour 活动，左手 1 号杯，双物用例另含右手 2 号奶瓶。场景合成关节输入，72 Hz，每侧 26 点有效。时长按物理步，张手延迟按合成输入第一帧开指到实际解绑，不代表人体意图或端到端设备延迟。窗口以突跳或首次解绑为中心，最多前后各 36 帧，中止后不补帧。逐次记录输入、轨迹、执行器 SHA-256。双批量按第一批动作范围逐次核对输入一致，若使用 --cases 则仅核指定动作。

重复动作属于软件筛查，不能作为独立用户试次。各用例单列。Lift 与 Release 共享动作，不能合并分母。连续异常、瞬时突跳和标定勿与常规握持合并计算意外脱手率。未取得物权、未知、提前失去、终止故障、误吸附分列，可能重叠。无追踪中断样本，无法据此判断遮挡。仅核对已采集的杯桌碰撞及倒奶任务误报成功，不对手部穿模或全部计分规则作结论。20 mm 默认间隙不作为实际皮肤测距。

同一构建配对中，A 取 daily/Legacy/PicoGrip，B 取 daily/PicoGrip。A 是关闭防护时的对照，脚本期望失败不会代替候选的 NUnit 结论。对比两个批次时 A 取第一批，B 取第二批。两类配对均不混入其它用例。
""",encoding='utf8')
 report(dest,summary,allrows,paired,same)
 print(dest)
 for x in summary:print(x['批次'],x['用例'],x['成功'],x['总数'],'acquired',x['获得物权'],'lost',x['提前失去'],'peer',x['同伴提前失去'])
if __name__=='__main__':main()

