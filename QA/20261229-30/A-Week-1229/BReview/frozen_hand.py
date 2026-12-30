"""Read-only replay of archived Unity evidence. All new reports stay in BReview."""
import argparse, csv, hashlib, math, os, re, sys
from collections import Counter
from pathlib import Path
from xml.etree import ElementTree as ET

sys.dont_write_bytecode=True
HERE=Path(__file__).resolve().parent
WEEK=HERE.parent
ARCH=WEEK.parent/'A-Verify-1229-1008'
PROJ=WEEK.parent/'A-Sim-1229'
sys.path[:0]=[str(PROJ/'Tools/Integration'),str(WEEK/'Compare'),str(ARCH/'Compare')]
import hold_windows as hands
from verify_exchange import audit

def read(path):
    return path.read_text('utf-8-sig').strip()

def csvrows(path):
    with path.open(encoding='utf-8-sig',newline='') as f:
        return list(csv.DictReader(f))

def save(dest,file,rows):
    with (dest/file).open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(dict.fromkeys(k for r in rows for k in r)) or ['无记录'])
        w.writeheader()
        w.writerows(rows)

def check(ok,msg):
    if not ok:raise ValueError(msg)

def rel(path):
    return os.path.relpath(path,HERE).replace('\\','/')

def batch(name):
    check(re.fullmatch('[a-zA-Z0-9_-]+',name),'请输入 A-Week-1229 下的单个批次名称')
    path=(WEEK/name).resolve()
    check(path.parent==WEEK and path.is_dir(),f'不存在的批次 {name}')
    return path

def metadata(d):
    sha=read(d/'base.txt')
    check(re.fullmatch('[0-9a-f]{40}',sha),f'{d.name} 缺完整 SHA')
    return sha, (d/'tracked.patch').stat().st_size, int(read(d/'exit.txt')), read(d/'args.txt').splitlines()

def result(t):
    return t.get('result') if t is not None else '缺项'

def lines(t):
    return (t.findtext('output') or '').splitlines() if t is not None else []

def group(name):
    if '.G2.' in name:return 'G2'
    if '.Hoi' in name or '.KitchenHullCheck.' in name or '.AdlPresetChecks.' in name or '.TallVesselChecks.' in name:return 'B 日常操作'
    if '.R19.' in name or '.PhysicalGrasp.' in name:return '掌内与交接'
    if '.R4Interaction.' in name or '.Rehab.Tests.ArmPhysics.' in name:return '搬运'
    if '.VirtualHand.' in name or name.startswith(('DualDeskTests.','HandShelfChecks.')):return '虚拟手其他'
    return '其他'

class Run:
    def __init__(self,d,role,mode='PlayMode',full=True):
        d=d.resolve()
        self.d,self.role,self.mode=d,role,mode
        self.sha,self.diff,self.code,args=metadata(d)
        check('-runTests' in args and args[args.index('-testPlatform')+1]==mode,d.name+' 平台不符')
        if full:
            project=Path(args[args.index('-projectPath')+1].strip('"')).resolve()
            check(project==(PROJ if d.parent==WEEK else WEEK.parent/'Opt'),d.name+' 目标工程不符')
            check(not any(a in args for a in ('-testFilter','-testCategory','-assemblyNames','-testNames')),
                  d.name+' 有筛选参数')
            check(not self.diff,d.name+' 含 tracked.patch，不能用作冻结全量')
        root=ET.parse(d/'tests.xml').getroot()
        rows=list(root.iter('test-case'))
        self.cases={t.get('fullname'):t for t in rows}
        self.count=Counter(map(result,rows))
        check(rows and None not in self.cases and len(rows)==len(self.cases)==int(root.get('total')) and
              (not full or len(rows)==int(root.get('testcasecount'))),
              d.name+' XML 空、总数不符或同名冲突')
        for status in ('Passed','Failed','Skipped','Inconclusive'):
            check(int(root.get(status.lower()))==self.count[status],d.name+' XML 计数不符')
        check(self.code==(2 if self.count['Failed'] else 0),d.name+' Unity 退出码与 XML 不符')
        self.start,self.end=root.get('start-time'),root.get('end-time')
        self.xmlhash=hashlib.sha256((d/'tests.xml').read_bytes()).hexdigest()
    def test(self,short):
        return next((t for t in self.cases.values() if t.get('name')==short),None)
    def summary(self):
        return dict(用途=self.role,批次=self.d.name,平台=self.mode,SHA=self.sha,产品补丁字节=self.diff,
            总数=len(self.cases),通过=self.count['Passed'],失败=self.count['Failed'],跳过=self.count['Skipped'],
            不确定=self.count['Inconclusive'],退出码=self.code,开始UTC=self.start,结束UTC=self.end,
            XML相对BReview=rel(self.d/'tests.xml'),XML_SHA256=self.xmlhash)

LIMITS={
    'CupInputOnlyAdl':'601 左杯必须绑定。腕 IK 目标容差 0.3 mm 与 5°，指距取原始几何',
    'EmptyCloseSwitchResetAndOpen':'中心高误差 ≤ 0.01 mm，核对自由杯 50 与正式杯 94 mm',
    'TwistInHandAndLift':'检查原查询 612 与正式瓶盖 607、瓶体 606 的 ID，再定位持有失败',
    'CapturePourControlReplay':'几何、输入顺序一致并完成 finished',
    'IndependentLoadPosePauseLandingAndReturn':'原固定腕返回误差 < 0.15 mm',
    'FixedAndFreeWristSameLanding':'自由腕 < 0.15 mm，固定腕对照 > 10 mm，落位误差 < 0.2 mm',
    'WrapEvidence':'需授权网格，核对该批 G2 初始化 mesh 与 HS21 输出',
    'InvalidSurfaceStopsWristUntilFreshSample':'失效 12 步位移 ≤ 0.001 mm，恢复后抬升 > 1 mm',
    'TraySecondaryReleaseKeepsOwnerReference':'保持单一主手与代次，跳变 ≤ 0.001 mm，转角 ≤ 0.06°',
    'C_CutFreeSurfaces':'两手各 12 步，接近与释放接触数均为 0',
    'C_CutSliceRest':'释放后连续 12 步及完整余程，切片可见面到板 ≥ −0.001 mm',
    'C_CutRenderedHullCoverage':'ClosestPoint 超过 1 µm 的尾料与切片顶点数为 0，根球单列',
    'C_CutRenderedRayCoverage':'射线超 1 µm 的尾料与切片顶点数为 0',
    'C_CutRenderedChordCoverage':'双向弦距 ≤ 1 µm，每点 2 个外部对照，缺失与越界均为 0',
}
def diagnostic(t):
    name=t.get('name')
    msg=' '.join((t.findtext('failure/message') or t.findtext('reason/message') or '').split())
    pos=re.search(r'([^\\/\s]+\.cs:\d+)', t.findtext('failure/stack-trace') or '')
    limit=LIMITS.get(name,'')
    if 'No left cup binding' in msg:limit=LIMITS['CupInputOnlyAdl']
    if not limit and 'HoiBilateralControlTests' in t.get('fullname') and result(t)=='Failed':
        limit='核对原绑定与双手状态，实测进入距离见五指窗口'
    if not limit and 'Expected:' in msg:limit=msg.split('But was:')[0].split('Expected:')[-1].strip()
    evidence=''
    kind=''
    if result(t)=='Failed':
        out=lines(t)
        if 'geometry_changed' in msg:kind='历史轨迹的几何校验拒绝'
        elif name=='EmptyCloseSwitchResetAndOpen' and '0.043999' in msg:kind='正式杯中心比旧断言高 44 mm'
        elif name=='TwistInHandAndLift' and 'no matching' in msg:kind='查找旧目标失败'
        elif name=='C_CutRenderedHullCoverage':kind='最近点覆盖异常'
        elif name=='IndependentLoadPosePauseLandingAndReturn':kind='原固定腕落位异常'
        elif name=='WrapEvidence':kind='G2 包覆，核查本批网格'
        elif any(s.startswith('Wrist refusal') for s in out):kind='腕部命令拒绝'
        elif any(s.startswith('INPUT ') and 'held=False' in s for s in out):kind='接近期间存在未持有观测'
        else:kind='原始断言或异常'
        for s in out:
            if s.startswith('[KitchenHull]') and ('region=Root' in s or not re.search('outside=[1-9]',s)):continue
            if s.startswith(('Wrist refusal','INPUT ','[KitchenHull]','[TrayRelease]','[G2] ready','HOI input','HOI movie','[ADL Result]')) or (
                s.startswith('[SurfaceStop]') and float(fields(s)['peakMm'])>.001):
                evidence=s
                break
    return dict(异常分类=kind,判据或核对项=limit,首条相关日志=evidence,首异常定位=pos.group(1) if pos else '',原始断言=msg)

def fields(s):
    return dict(re.findall(r'(\w+)=([^\s]+)',s))

def tagged(t,prefix):
    return [s for s in lines(t) if s.startswith(prefix)]

def extract(t,prefix,key):
    return '/'.join(fields(s).get(key,'') for s in tagged(t,prefix)) or '—'

def compare(old,new,small):
    rows=[]
    keys=set(new.cases)|set(old.cases)
    keys.update(k for run in small if run.mode==new.mode for k in run.cases if group(k)!='其他')
    for k in sorted(keys):
        prev,now=old.cases.get(k),new.cases.get(k)
        a,b=result(prev),result(now)
        if a==b:label='维持'+a
        elif b=='缺项':label='未复测'
        elif a=='缺项':label='新增'+b
        elif a=='Passed':label='回退待查'
        elif b=='Passed':label='转绿待核条件'
        else:label=a+'→'+b
        targets=[run for run in small if run.mode==new.mode and k in run.cases]
        rows.append(dict(分组=group(k),全名=k,基线=a,本批=b,变化=label,
            小批=' / '.join(run.d.name+' '+result(run.cases[k]) for run in targets),
            基线种子=prev.get('seed') if prev is not None else '',本批种子=now.get('seed') if now is not None else '',
            本批耗时秒=now.get('duration') if now is not None else '',
            **(diagnostic(now) if now is not None else {})))
    return rows

RAW=re.compile(r'^(?:\[(?:ADL (?:Result|Steps|Timing|Solved|Release|Contact|Opens|Depth)|Kitchen(?:Scan|Pads|Hull)|Slice\w+|FreeSurface|CookWitness|TrayRelease|SurfaceStop|SurfaceResume|G2|SideCue|PairLift)\]|Wrist refusal|HOI (?:input|pinch|regrip|playback|404|movie)|INPUT \d+ |FINAL21 |HS21 mesh|free=|HeldDepth |Separated drive |Release \d+)')
def logs(run):
    for key,t in run.cases.items():
        if group(key)=='其他':continue
        for i,s in enumerate(lines(t),1):
            if RAW.match(s):
                yield dict(批次=run.d.name,全名=key,判定=result(t),输出行=i,原文=s)

def trace(run,notes):
    d=run.d
    if d.parent==ARCH:
        for row in csvrows(d/'抓取窗口'/'汇总.csv'):
            link=row.get('逐步窗口')
            if link:
                path=d/'抓取窗口'/link
                if path.is_file():
                    hit=next((x for x in csvrows(path) if x.get('step')==row.get('中心步')),None)
                    if hit:
                        row.update({'中心'+k:hit.get(k,'') for k in ('拇mm','食mm','中mm','环mm','小mm','mask','refusal')})
            yield dict(批次=d.name,**row)
        return
    lo,hi=(d/'args.txt').stat().st_mtime,(d/'exit.txt').stat().st_mtime
    for p in sorted((PROJ/'evidence/HOI').glob('*/events.ndjson')):
        if not lo<=p.stat().st_mtime<=hi or p.parent.name.rsplit('-',1)[0] not in hands.TASKS:continue
        m=hands.identify(p,list(run.cases.values()))
        if not m:
            notes.append('五指记录无法唯一配对 '+p.parent.name)
            continue
        t,prefix=m
        try:
            data=hands.read(p)
            for obj,side in hands.TASKS[prefix]:
                report,window=hands.analyse(data,(obj,side))
                center=window.get(report.get('中心步'),{})
                yield dict(批次=d.name,用例=t.get('fullname'),原结果=result(t),原始目录=p.parent.name,
                    物体=obj,手侧=side,原始记录相对BReview=rel(p),**report,
                    **{'中心'+key:center.get(key,'') for key in ('拇mm','食mm','中mm','环mm','小mm','mask','refusal')})
        except (ValueError,KeyError,OSError,TypeError,IndexError) as exc:
            notes.append('五指记录异常 '+p.parent.name+' '+str(exc))

def handovers(run,notes):
    for p in sorted((run.d/'pinch').glob('exchange-*')):
        if not p.is_dir():continue
        row=dict(批次=run.d.name,场次=p.name,相对BReview=rel(p))
        try:
            m=audit(p)
            post=m.pop('postRelease')
            row.update(连续物权='通过',**m,**{'释放后_'+k:v for k,v in post.items()})
            if post.get('negative_steps') or post.get('missing_steps') or not post.get('paired_steps'):
                notes.append(run.d.name+' '+p.name+' 检查释放后负间距或缺测')
        except (ValueError,KeyError,OSError,TypeError,IndexError) as exc:
            row.update(连续物权='未证实',异常=str(exc))
            notes.append(run.d.name+' '+p.name+' '+str(exc))
        yield row

TRANSFER={'little_overlap','ring_to_little_transfer','ring_regrasp','thumb_release_to_other_fingers',
          'other_fingers_active_translation','thumb_return_overlap','other_fingers_release_to_thumb'}
def survey(run,notes):
    for p in sorted((run.d/'survey').glob('*.steps.csv')):
        name=p.name[:-10]
        try:
            rows=csvrows(p)
            steps=[int(x['step']) for x in rows]
            check(rows and steps==list(range(steps[0],steps[0]+len(rows))),'物理步为空、缺失或重复')
            sections={'整段':rows}
            if name=='FingerTransferRegrasp':
                sections.update({'持续换指':[x for x in rows if x['phase'] in TRANSFER],
                                 '重抓后参考':[x for x in rows if x['phase']=='fresh_epoch_thumb_reference']})
            for part,sub in sections.items():
                check(sub,'缺区段 '+part)
                held=[x for x in sub if x['owned']=='True' and x['bound']=='True']
                lost=[x['step'] for x in sub if x['supportLost']=='True']
                if not held or (part!='整段' and (len(sub)!=len(held) or any(x['terminal'] for x in sub))):
                    notes.append(run.d.name+' '+name+' '+part+' 持有不足或有终止事件')
                yield dict(批次=run.d.name,场景=name,区段=part,总步=len(sub),持有步=len(held),
                    最早持有=held[0]['step'] if held else '',首次失撑=lost[0] if lost else '',失撑步数=len(lost),
                    代次数=len({x['generation'] for x in held}),
                    终止事件='，'.join(k+' × '+str(v) for k,v in Counter(x['terminal'] for x in sub if x['terminal']).items()) or '无',
                    持有最小顶点距mm=min((float(x['vertexGapMm']) for x in held if x['vertexGapMm']),default=''),
                    最大桌面重叠mm=max(float(x['tableOverlapMm']) for x in sub),
                    忽略桌面对数=sum(x['tablePairIgnored']=='True' for x in sub),相对BReview=rel(p))
        except (ValueError,KeyError,OSError,TypeError,IndexError) as exc:
            notes.append(run.d.name+' '+name+' '+str(exc))

def pinch(run,notes):
    d=run.d
    project=Path(read(d/'args.txt').splitlines()[2].strip('"'))
    check(project.resolve() in [PROJ,WEEK.parent/'Opt'],'工程路径不符')
    test=run.test('IndependentPinchAirOneDigitLiftAndSupportLoss')
    if test is None:
        notes.append(d.name+' 缺 404 捏持用例')
        return []
    lo,hi=(d/'args.txt').stat().st_mtime,(d/'exit.txt').stat().st_mtime
    files=[p for p in (project/'evidence/HOI').glob('pinch-*/events.ndjson') if
           lo<=p.stat().st_mtime<=hi and re.fullmatch('pinch-[0-9]{6}',p.parent.name)]
    if len(files)!=1:
        notes.append(d.name+' 找到 '+str(len(files))+' 个 404 捏持文件，不能唯一配对')
        return []
    p=files[0]
    events=[]
    try:
        inputs,_,geo,skin,digest=hands.read(p)
        check(404 in geo and inputs,'缺少目标或输入')
        check(hands.stamp(test.get('start-time')).strftime('%H%M%S')<=p.parent.name[-6:]<=
              hands.stamp(test.get('end-time')).strftime('%H%M%S') or test.get('start-time')[:10]!=test.get('end-time')[:10],
              '不在用例时间窗')
        check(len(inputs)==max(inputs)-min(inputs)+1,'输入缺失')
        prior=(False,0)
        for i,inp in inputs.items():
            points=skin[(404,0)][i]
            check(set(points)==set(range(5)) and all(v['valid'] and math.isfinite(v['gap']) for v in points.values()),f'第 {i} 步五指记录异常')
            first=points[0]
            now=first['held'],first['generation']
            check(all((v['held'],v['generation'])==now and v['mask']==first['mask'] for v in points.values()),'五指状态不一致')
            if now!=prior:
                events.append(dict(批次=d.name,物理步=i,持有=now[0],代次=now[1],抓握请求=inp['left'],
                    掩码=first['mask'],拒绝=first['refusal'],进入mm=round(1000*geo[404]['enter'],6),
                    最深mm=round(1000*geo[404]['deep'],6),输入SHA256=digest,相对BReview=rel(p),
                    **{f+'mm':round(1000*points[j]['gap'],6) for j,f in enumerate('拇食中环小')}))
            prior=now
        check([x['持有'] for x in events]==[True,False,True,False] and events[2]['代次']>events[0]['代次'] and
              events[1]['抓握请求'] and not events[3]['抓握请求'],'未观察到完整失撑、重抓、主动释放序列')
    except (ValueError,KeyError,OSError,TypeError,IndexError) as exc:
        notes.append(d.name+' 404 捏持 '+str(exc))
    return events

def trial_table(runs):
    metrics=[
        ('托盘副手退出','TraySecondaryReleaseKeepsOwnerReference','[TrayRelease]',['jumpMm','angleDeg','owner','generation']),
        ('采样失效','InvalidSurfaceStopsWristUntilFreshSample','[SurfaceStop]',['invalid','proposals','peakMm']),
        ('采样恢复','InvalidSurfaceStopsWristUntilFreshSample','[SurfaceResume]',['riseMm']),
        ('G2 原固定腕','IndependentLoadPosePauseLandingAndReturn','[G2]',['mesh']),
        ('G2 重复落点','FixedAndFreeWristSameLanding','free=',['free','errorM','pitchRad']),
        ('G2 包覆检查','WrapEvidence','HS21 mesh',[]),
        ('双手切片','C_CutFreeSurfaces','[FreeSurface]',['releaseSteps','rays','entry','open','maxMm']),
        ('切片静置','C_CutSliceRest','[SliceRest]',['steps','opening','observed','firstNegative','minMm']),
        ('凸包最近点','C_CutRenderedHullCoverage','[KitchenHull] rootSphereOutside=',['rootSphereOutside','convexOutside']),
        ('凸包射线','C_CutRenderedRayCoverage','[KitchenHull] rootSphereOutside=',['rootSphereOutside','convexOutside']),
        ('凸包弦距','C_CutRenderedChordCoverage','[CookWitness]',[])]
    for title,name,prefix,keys in metrics:
        for run in runs:
            t=run.test(name)
            if t is None:continue
            raw=tagged(t,prefix)
            data=' '.join(k+'='+extract(t,prefix,k) for k in keys)
            if name=='C_CutRenderedChordCoverage' and raw:
                f=[fields(x) for x in raw]
                data=' '.join(k+'='+str(sum(int(x[k]) for x in f)) for k in ('points','pairs','missing','exposed','controls','closestMisses','contradictions'))
                data+=f" maxUm={max(float(x['maxUm']) for x in f)} minControlUm={min(float(x['minControlUm']) for x in f)}"
            if name=='WrapEvidence':data='HS21 网格行 '+str(len(raw))
            if name=='IndependentLoadPosePauseLandingAndReturn':
                v=re.search(r'But was:\s+([0-9.Ee+-]+)f',diagnostic(t)['原始断言'])
                if v:data+=' 实测偏差 '+format(float(v.group(1))*1000,'.6f')+' mm'
            if name=='InvalidSurfaceStopsWristUntilFreshSample':
                data=' / '.join(x.split('] ',1)[-1] for x in raw)
            if name=='FixedAndFreeWristSameLanding':
                data=' / '.join(('自由' if fields(s)['free']=='True' else '固定')+
                    f" {1000*float(fields(s)['errorM']):.8g} mm，{math.degrees(float(fields(s)['pitchRad'])):.3f}°" for s in raw)
            yield dict(项目=title,批次=run.d.name,判定=result(t),观测=data or '无输出',判据=LIMITS[name],全名=t.get('fullname'))

def adl(run):
    for key,t in run.cases.items():
        if 'AdlPresetChecks.' not in key or not tagged(t,'[ADL Contact]'):continue
        def f(prefix,k):return extract(t,'[ADL '+prefix+']',k)
        yield dict(批次=run.d.name,用例=t.get('name'),判定=result(t),观测=' / '.join(tagged(t,'[ADL Result]')),
             采样=f('Contact','samples'),持有物步=f('Contact','heldObjectTicks'),持有意图中断=f('Contact','lossWithIntent'),
             深度mm=f('Contact','depthMm'),滑动mm=f('Contact','slipMm'),缺松手=f('Opens','missing'),
             求解后物体=f('Solved','id'),求解后样本=f('Solved','samples'),求解后负距=f('Solved','negative'),
             求解后最小mm=f('Solved','minMm'),求解前物体=f('Release','id'),求解前样本=f('Release','samples'),
             求解前负距=f('Release','negative'),求解前最小mm=f('Release','minMm'),同步步=f('Steps','synced'),
             未同步步=f('Steps','unsynced'),臂与手步P95ms=f('Steps','p95'),渲染间隔P95ms=f('Timing','p95'),GC0=f('Opens','gc0'))

def markdown(headers,rows):
    def text(v):return str('—' if v is None or v=='' else v).replace('|',r'\|').replace('\n',' ')
    def line(row):return '| '+' | '.join(map(text,row))+' |'
    return '\n'.join([line(headers),line(['---']*len(headers))]+[line(r) for r in rows])

def make_report(dest,old,new,small,edit,build,example):
    runs=[old,*small,new]+([edit] if edit else [])
    notes=[]
    comp=compare(old,new,small)
    changed=[x for x in comp if x['本批']=='Failed' or x['基线']=='Failed' or x['变化'] in ('未复测','回退待查')]
    save(dest,'批次.csv',[r.summary() for r in runs])
    save(dest,'PlayMode全名对照.csv',comp)
    save(dest,'首异常.csv',[dict(批次=r.d.name,分组=group(k),全名=k,**diagnostic(t)) for r in runs for k,t in r.cases.items() if result(t)=='Failed'])
    save(dest,'原文观测.csv',list(x for r in runs for x in logs(r)))
    contacts=[x for r in (old,new) for x in trace(r,notes)]
    pinches=[x for r in (old,new) for x in pinch(r,notes)]
    overlaps=[x for r in (old,new) for x in handovers(r,notes)]
    measures=[x for r in (old,new) for x in survey(r,notes)]
    trials=list(trial_table(runs))
    presets=[x for r in runs for x in adl(r)]
    for desc,rows in [('手指触碰',contacts),('捏持重抓',pinches),('交接逐场',overlaps),('掌内逐段',measures),('专项对照',trials),('预设与性能',presets)]:
        save(dest,desc+'.csv',rows)
    for rows,fields_,title in [(contacts,('用例','物体','手侧'),'五指'),(overlaps,('场次',),'交接'),(measures,('场景','区段'),'掌内')]:
        def keys(r):
            return Counter(tuple(str(t.get(k)) for k in fields_) for t in rows if t['批次']==r.d.name)
        missing=keys(old)-keys(new)
        if missing:notes.append(title+' 证据少于基线 '+str(dict(missing)))
    for x in comp:
        if x['本批']=='缺项' and x['基线']!='缺项':
            notes.append('本批缺少基线用例 '+x['全名'])
    if not example:
        for name in ('TraySecondaryReleaseKeepsOwnerReference','InvalidSurfaceStopsWristUntilFreshSample',
                     'C_CutRenderedChordCoverage','FixedAndFreeWristSameLanding'):
            if new.test(name) is None:notes.append('本批未覆盖新增用例 '+name)
    current=[x for x in contacts if x['批次']==new.d.name]
    if not current:notes.append('本批未见配对的五指记录')
    groups=Counter(diagnostic(t)['异常分类'] for t in new.cases.values() if result(t)=='Failed')
    verdict='历史样例，不能作为冻结版验收' if example else '冻结 PlayMode 复核'
    md=['# A 组虚拟手与日常操作 · '+verdict,
        '本次对照从 '+old.d.name+' 到 '+new.d.name+'。'+('仅用于复核脚本自检。' if example else '与 Windows 构建 '+build.name+' 同源，产品 tracked.patch 均为空。')+
        '以下均来自 Unity 软件模拟。合成桌面、预设和诊断采样分列。真人体验与真实设备尚未验证。',
        '## 批次与覆盖',
        markdown(['用途','批次','SHA 前八位','补丁字节','通过','失败','跳过','不确定'],
            ([r.role,r.d.name,r.sha[:8],r.diff,*[r.count[k] for k in ('Passed','Failed','Skipped','Inconclusive')]] for r in runs)),
        '仅按完整用例名关联，不把其他批次的通过计入本批。补丁字节非零时 SHA 只表示修改前的提交。原 XML 路径、校验值与 UTC 时间见 [批次.csv](批次.csv)。',
        markdown(['本批 PlayMode','通过','失败','跳过','不确定','相对基线新增失败','缺项'],
        ([g,*[sum(x['分组']==g and x['本批']==k for x in comp) for k in ('Passed','Failed','Skipped','Inconclusive')],
          sum(x['分组']==g and x['本批']=='Failed' and x['基线']!='Failed' for x in comp),
          sum(x['分组']==g and x['本批']=='缺项' and x['基线']!='缺项' for x in comp)] for g in sorted({x['分组'] for x in comp}))),
        '## 原失败与本批异常',
        '本批失败分布为 '+('，'.join(k+' '+str(v)+' 项' for k,v in groups.items()) or '零项')+'。',
        '保留原断言。首条日志往往是接近动作的早期状态，定位以失败堆栈和手指窗口为准。详见 [首异常](首异常.csv) 与 [全量种子和同名小批](PlayMode全名对照.csv)。',
        markdown(['用例','基线 → 本批','断言位置','判断依据'],(
        [x['全名'].rsplit('.',1)[-1],x['基线']+' → '+x['本批'],x.get('首异常定位',''),x.get('判据或核对项') or x.get('原始断言','')[:128]] for x in changed)),
        '## 桌面接触、重抓与交接',
        '五指数据取合成桌面的物理步。手侧 0 为左，1 为右。间距阈值来自该次原始几何。缺指、缺步和未请求持有单列。全表见 [手指触碰](手指触碰.csv)。',
        markdown(['本批失败用例','物体 / 手','首个近指步','首个双指步','次近最小 / 进入阈值 mm','有效持有步','诊断'],(
        [x['用例'].split('.')[-1],str(x['物体'])+' / '+str(x['手侧']),x.get('首次近指步'),x.get('首次二指步'),
        (str(x['次近最小mm'])+' / '+format(float(x['进入间距mm']),'.5g')) if x.get('进入间距mm') else '',x.get('有效持有步'),x['诊断']] for x in current if x['原结果']=='Failed')),
        '杯子用例的腕部 IK 目标容差来自 ManualGraspDesk.cs。抓握判定还检查支持方向和绑定仲裁。首次接近或出现负距均不能单独证明持有。',
        '404 左手捏持、意图保留时失撑、重抓和主动释放见 [状态变化与五指数据](捏持重抓.csv)。',
        markdown(['批次','物理步','抓握请求','持有','代次','掩码','拇指 mm','食指 mm'],
        ([x[k] for k in ('批次','物理步','抓握请求','持有','代次','掩码','拇mm','食mm')] for x in pinches)),
        '本批交接逐场通过 '+str(sum(x['批次']==new.d.name and x['连续物权']=='通过' for x in overlaps))+' / '+
        str(sum(x['批次']==new.d.name for x in overlaps))+'。分母为实际找到的交接记录数，缺项见证据完整性。',
        '交接按同一物体、接手连续三步至少双指支撑、单一代次来源、取消与新持有顺序及主动释放逐项重算。释放后间距独立列出。见 [交接逐场](交接逐场.csv)。',
        markdown(['本批场次','连续物权','交接步','释放步','重叠步','释放后已配对 / 缺步','释放后负距步','最小 mm'],
        ([x['场次'],x['连续物权'],x.get('transfer'),x.get('release'),x.get('overlap'),
         str(x.get('释放后_paired_steps','—'))+' / '+str(x.get('释放后_missing_steps','—')),x.get('释放后_negative_steps'),x.get('释放后_min_mm')] for x in overlaps if x['批次']==new.d.name)),
        '## 掌内操作',
        '仅在 owned 和 bound 同时为真时计持有。整段含有意分离与新轮次，不据采集完成推定成功。任务判定仍查对应 PlayMode 用例。见 [掌内逐段](掌内逐段.csv)。',
        markdown(['批次','场景','区段','持有步 / 总步','终止事件记录数','持有最小顶点距 mm','最大桌面重叠 mm'],
        ([x['批次'],x['场景'],x['区段'],str(x['持有步'])+' / '+str(x['总步']),x['终止事件'],x['持有最小顶点距mm'],x['最大桌面重叠mm']]
         for x in measures if x['场景'] in ('FingerTransferRegrasp','CylinderRotationX','SlipDropRecovery','FingerGaiting'))),
        '\n'.join('- '+name+' '+result(new.test(name))+' '+(' '.join(tagged(new.test(name),'FINAL21 '))) for name in
        ['FingerTransfer_RebasesOnceAndKeepsOneBinding','CylinderRotation_TwoAxesAreFingerDrivenInsideWristBound','ContinuousDieRoll','ContinuousPenWalk']),
        '## B 修复、G2 与切片',
        '固定腕原测试和自由腕对照分开。G2 网格加载条件变化时，包覆结果不可直接归为算法改善。切片的最近点、射线、弦距判据与桌面支撑分别保留。见 [专项阈值](专项对照.csv)。',
        markdown(['项目','批次','原判定','实测'],([x[k] for k in ('项目','批次','判定','观测')] for x in trials)),
        '三片静置采用 C_CutSliceRest 的重置前记录。离板的切片需同时检查是否叠在另一片上，支撑探测结果按原文列出。',
        markdown(['片号','可见面距板 mm','碰撞体距板 mm','线速度 mm/s','角速度 rad/s'],
        ([fields(x).get(k) for k in ('piece','renderBoardMm','hullBoardMm','speedMm','spin')] for x in tagged(new.test('C_CutSliceRest'),'[SliceFloor] before-reset'))),
        '\n'.join('- '+x for x in tagged(new.test('C_CutSliceRest'),'[SliceSupport]')),
        '## 预设轨迹与性能',
        '松手后间距取求解完成时的采样。求解前数据、物体号及持有意图中断见 [预设与性能](预设与性能.csv)。臂与手 P95 是同步样本耗时，渲染间隔与 GC0 次数另列。批处理性能不能直接外推到演示机。',
        markdown(['批次','用例','判定','持有深度 / 滑移 mm','松手样本 / 负距数','松手最小 mm','臂与手 P95 ms','渲染间隔 P95 ms','GC0'],
        ([x['批次'],x['用例'],x['判定'],x['深度mm']+' / '+x['滑动mm'],x['求解后样本']+' · '+x['求解后负距'],x['求解后最小mm'],x['臂与手步P95ms'],x['渲染间隔P95ms'],x['GC0']] for x in presets if x['用例'] in ('A0_Cap','A1_Lid','B_Tray','B1_Pour','C_Cut'))),
        '## 证据完整性',
        '原始诊断以 [原文观测](原文观测.csv) 的批次、全名和输出行回查。表格中的横线表示无数据或不适用。']
    if edit:
        geo=[(k,t) for k,t in edit.cases.items() if '.HoiGeometryTests.' in k]
        md.append('同提交 EditMode 中 HoiGeometryTests 通过 '+str(sum(result(t)=='Passed' for _,t in geo))+' / '+str(len(geo))+'。')
    if notes:md.append('\n'.join('- '+s for s in notes))
    else:md.append('本脚本未发现交接、捏持、掌内逐步证据异常，或相对基线减少的五指窗口。测试结论以各用例原判定为准。')
    (dest/'手部复核.md').write_text('\n\n'.join(md)+'\n',encoding='utf8')
    print(dest/'手部复核.md')
    print(new.d.name,dict(new.count),'evidence_notes',len(notes),'failed',new.count['Failed'])
    return 2 if notes else 0

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('play',nargs='?',help='完整 PlayMode 批次名称')
    p.add_argument('--build',help='与 PlayMode 同源的 WinA 构建名称')
    p.add_argument('--edit',help='可选同源 EditMode 全量批次名称')
    p.add_argument('--small',action='append',default=[],help='额外的 PlayMode 小批，可重复')
    p.add_argument('--example',action='store_true',help='只用 playFull → playFinal5 作为历史样例')
    a=p.parse_args()
    if a.example:
        if a.play or a.build or a.edit:p.error('--example 不能和候选批次并用')
        build=edit=None
        old,new=Run(ARCH/'playFull','旧基线'),Run(ARCH/'playFinal5','历史样例')
    else:
        if not a.play or not a.build:p.error('需要指定 PlayMode 批次和 --build')
        old,new=Run(ARCH/'playFinal5','基线'),Run(batch(a.play),'冻结全量')
        edit=Run(batch(a.edit),'冻结全量','EditMode') if a.edit else None
        build=batch(a.build)
        sha,diff,code,args=metadata(build)
        check('UnifiedBuild.Windows' in args and Path(args[args.index('-projectPath')+1].strip('"')).resolve()==PROJ
              and code==diff==0 and (build/'Windows/Neuralife.exe').is_file(),
              '指定构建缺少播放器、非 Windows、存在产品补丁或构建失败')
        check(sha==new.sha and (not edit or sha==edit.sha),'构建和全量测试版本不符')
    small=[Run(ARCH/'convexPlay','历史专项',full=False),Run(WEEK/'entryBase','本轮专项','EditMode',False)]
    for name in dict.fromkeys(['journeyBase','weekPlay1','trayFix','badSurfaceBase','badSurfaceFix',*a.small]):
        path=batch(name)
        check(path!=new.d,'小批和全量批次重复')
        small.append(Run(path,'本轮专项',full=False))
    dest=HERE/(('示例-' if a.example else '复核-')+new.d.name)
    if dest.exists():
        count=2
        while dest.with_name(dest.name+'-'+str(count)).exists():count+=1
        dest=dest.with_name(dest.name+'-'+str(count))
    dest.mkdir()
    return make_report(dest,old,new,small,edit,build,a.example)

if __name__=='__main__':
    try:sys.exit(main())
    except (ValueError,OSError,ET.ParseError) as exc:sys.exit('证据不可用，未生成有效结论。'+str(exc))
