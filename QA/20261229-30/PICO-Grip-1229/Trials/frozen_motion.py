"""ADL5 offline anchor diagnostics. Frozen rigid bodies, no physics rerun.

Usage from workspace: python -B -X utf8 PICO-Grip-1229/Trials/frozen_motion.py base3
"""
import argparse,bisect,math,statistics
from audit_grip import ROOT,digest,rows,save,require,text
import xml.etree.ElementTree as XML

HZ=72
START=154
CUP=(0.,.094,0.) # PourTask rim .188 m and local origin at base
CASES={'Translate':('平移 1 s',226,246),'SlowTranslate':('平移 2 s',298,318),'Rotate':('转腕往返',298,318)}
VARIANTS=('原轨迹','限步长','旋转平滑','物理同步')

def unpack(x,kind='xyz'):
    v=tuple(x[k] for k in kind)
    require(all(map(math.isfinite,v)),x)
    return v
def pos(x):return unpack(x)
def quat(x):return unit(unpack(x,'xyzw'))
def add(a,b):return tuple(x+y for x,y in zip(a,b))
def sub(a,b):return tuple(x-y for x,y in zip(a,b))
def scale(a,f):return tuple(x*f for x in a)
def dot(a,b):return sum(x*y for x,y in zip(a,b))
def norm(a):return math.sqrt(dot(a,a))
def unit(a):return scale(a,1/norm(a))
def inv(q):return -q[0],-q[1],-q[2],q[3]
def mul(q,t):
    x,y,z,w=q;a,b,c,d=t
    return x*d+w*a+y*c-z*b,y*d+w*b+z*a-x*c,z*d+w*c+x*b-y*a,w*d-x*a-y*b-z*c
def rot(q,p):return mul(mul(q,p+(0.,)),inv(q))[:3]
def slerp(q,t,a):
    if dot(q,t)<0:t=scale(t,-1)
    theta=math.acos(min(1.,dot(q,t)))
    if theta<1e-7:return unit(add(q,scale(sub(t,q),a)))
    return unit(add(scale(q,math.sin((1-a)*theta)),scale(t,math.sin(a*theta))))
def lerp(a,b,t):
    return add(a[0],scale(sub(b[0],a[0]),t)),slerp(a[1],b[1],t)
def angle(q,t):
    x=mul(inv(q),t)
    return math.degrees(2*math.atan2(norm(x[:3]),abs(x[3])))
def pose(r,what):return pos(r[what+'_position_m']),quat(r[what+'_rotation_xyzw'])
def compose(p,r):return add(p[0],rot(p[1],r[0])),unit(mul(p[1],r[1]))
def anchor(d,r):
    q=unit(mul(d[1],inv(r[1])))
    return sub(d[0],rot(q,r[0])),q
def centre(p):return add(p[0],rot(p[1],CUP))
def mm(a,b):return math.dist(a,b)*1000
def hmove(a,b):
    v=sub(a,b)
    return math.hypot(v[0],v[2])*1000
def pct(data,f=.95):
    xs=sorted(data);return xs[max(0,math.ceil(len(xs)*f)-1)]
def round6(x):return round(x,6) if isinstance(x,float) else x
def row(**fields):return {k:round6(v) for k,v in fields.items()}

def timeline(path,case):
    target=CASES[case][2]
    raw=[e for e in rows(path/'executor.ndjson') if e['object_id']==1]
    step=[e for e in raw if e['event_type']=='physics_step' and 144<=e['source_revision']<=target]
    trace={x['revision']:x for x in rows(path/'trace.ndjson') if 144<=x['frame']<=target}
    require(list(trace)==list(range(144,target+1)),path)
    require(all(x['bound'] and x['target']==1 and not x['fault'] and x['owner']=='Left' for x in trace.values()),path)
    require(all(r['source']=='UNITY_SIMULATION' and r['hand']=='Left' and r['binding_generation']==trace[r['source_revision']]['generation'] and r['accepted'] and r['source_epoch']==1 for r in step),path)
    require(len(step)>50 and step[0]['source_revision']<=146 and step[-1]['source_revision']>=target-2,path)
    for r,s in zip(step,step[1:]):
        require(s['host_physics_step']==r['host_physics_step']+1 and 0<=s['source_revision']-r['source_revision']<=2,path)
        require(abs(s['timestamp_s']-r['timestamp_s']-s['physics_step_dt_s'])<1e-6,path)
    return step

def calculate(case,attempt,step):
    variant_states={}
    hist=[];src=[]
    out=[]
    for i,e in enumerate(step):
        t=e['timestamp_s']; dt=e['physics_step_dt_s']
        rev=e['source_revision']
        require(abs(dt-.020)<1e-6,dt)
        d=pose(e,'desired');a=pose(e,'actual');rel=pose(e,'palm_relative')
        palm=anchor(d,rel)
        require(abs(mm(d[0],a[0])-1000*e['position_error_m'])<.0001,'position mismatch')
        require(abs(angle(d[1],a[1])-e['angular_error_deg'])<.07,'angle mismatch')
        if not src or src[-1]!=rev:
            src.append(rev);hist.append(palm)
        else:
            require(mm(palm[0],hist[-1][0])<.001 and angle(palm[1],hist[-1][1])<.001,'inconsistent repeated observation')
        # Reference time is a 50 Hz clock seeded by the initial observed
        # source revision. One source sample lag, never extrapolate.
        cursor=max(src[0],min(rev,src[0]-1+HZ*(t-step[0]['timestamp_s'])))
        j=bisect.bisect_right(src,cursor)-1
        synced=hist[j] if j==len(src)-1 else lerp(hist[j],hist[j+1],(cursor-src[j])/(src[j+1]-src[j]))
        for name in VARIANTS:
            prev=variant_states.get(name,palm)
            ref=palm
            if name=='限步长':
                delta=sub(palm[0],prev[0])
                ref=(add(prev[0],scale(delta,min(1,.200*dt/max(1e-12,norm(delta))))),palm[1])
            if name=='旋转平滑':
                ref=(palm[0],slerp(prev[1],palm[1],1-math.exp(-dt/.020)))
            if name=='物理同步':ref=synced
            variant_states[name]=ref
            p=compose(ref,rel)
            if name=='原轨迹':
                require(mm(d[0],p[0])<1e-7 and angle(d[1],p[1])<1e-7,'recomposition mismatch')
            if rev<START-2:continue
            out.append(dict(case=case,attempt=attempt,rev=rev,id=e['host_physics_step'],t=t,name=name,p=p,d=d,a=a,anchor=ref,
                            cursor=cursor if name=='物理同步' else rev,dt=dt))
    return out

def firsthalf(rows,key,baseline,rotating,back):
    def push(p):
        if rotating:return angle(p[1],baseline[1])
        return (centre(baseline)[0]-centre(p)[0])*1000
    threshold=22.5 if rotating else 100.
    for x,y in zip(rows,rows[1:]):
        a,b=push(x[key]),push(y[key])
        if (back and b<=threshold<a) or (not back and a<=threshold<b):
            return x['t']+(threshold-a)/(b-a)*(y['t']-x['t'])
def stats(records,case,attempt,name):
    r=[x for x in records if x['name']==name]
    initial=next(x for x in reversed(r) if x['rev']<=START)
    base=initial['d'];t0=initial['t']
    rotation=case=='Rotate'
    err=lambda k,j:[mm(centre(x[k]),centre(x[j])) for x in r]
    angerr=lambda k,j:[angle(x[k][1],x[j][1]) for x in r]
    ler=err('p','a');aer=angerr('p','a')
    orig=err('p','d');turn=angerr('p','d')
    props=[hmove(centre(x['p']),centre(base)) for x in r]
    actual=[hmove(centre(x['a']),centre(base)) for x in r]
    over=[angle(x['p'][1],base[1]) for x in r]
    lag=lambda key,back: firsthalf(r,key,base,rotation,back)
    def delayed(key,back):
        anchor=lag('d',back)
        obs=lag(key,back)
        if anchor is None or obs is None:return None
        return (obs-anchor)*1000
    trace=[]
    for i,x in enumerate(r):
        trace.append(row(用例=case,轮次=attempt,策略=name,物理步=x['id'],源序号=x['rev'],重采序号=x['cursor'],累计毫秒=1000*(x['t']-t0),
            实测杯中心水平位移mm=actual[i],候选杯中心水平位移mm=props[i],候选角度=over[i],实测角度=angle(base[1],x['a'][1]),
            冻结位置差mm=ler[i],冻结角度差=aer[i],偏离原目标mm=orig[i],偏离原目标度=turn[i]))
    ss=row(用例=case,轮次=attempt,策略=name,物理步数=len(r),重复来源步数=sum(x['rev']==y['rev'] for x,y in zip(r,r[1:])),
        最大锚点步长mm=max(mm(x['anchor'][0],y['anchor'][0]) for x,y in zip(r,r[1:])),
        最大中心步长mm=max(mm(centre(x['p']),centre(y['p'])) for x,y in zip(r,r[1:])),
        最大旋转步长度=max(angle(x['p'][1],y['p'][1]) for x,y in zip(r,r[1:])),
        目标中心位移mm=max(props),实测中心位移mm=max(actual),目标转角度=max(over),实测转角度=max(angle(base[1],x['a'][1]) for x in r),
        目标回转残角度=over[-1] if rotation else None,
        距冻结刚体峰值mm=max(ler),距冻结刚体P95mm=pct(ler),距冻结角度峰值=max(aer),距冻结角度P95=pct(aer),
        偏离原目标峰值mm=max(orig),偏离原目标峰值度=max(turn),
        候选半程增加ms=delayed('p',False),候选返程增加ms=delayed('p',True) if rotation else None,
        冻结刚体半程延迟ms=delayed('a',False),冻结刚体返程延迟ms=delayed('a',True) if rotation else None)
    return ss,trace

def report(dest,folder,summary):
    lines=['# ADL5 连续运动锚点对照','',
        f'数据来自 {folder.name} 的 Unity 合成回放。每项仅重算目标，所有方案对照同一条已经记录的刚体轨迹。未重新求解物理、支撑或物权，也没有 PICO 实机数据。','',
        '表内距离单位 mm，角度单位 °，时间单位 ms。数值范围按轮汇总。位置与角度差比较候选目标与同一物理步求解前冻结的杯体。半程延迟比较候选目标与原目标。','',
        '| 动作 | 方案 | 轮次 | 中心水平位移峰值 | 转角峰值 | 中心差峰值 | 角度差峰值 | 偏离原目标中心峰值 | 偏离原目标角度峰值 | 去程增加延迟 | 返程增加延迟 |',
        '|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
    for case in CASES:
        for name in VARIANTS:
            r=[x for x in summary if (x['用例'],x['策略'])==(case,name)]
            def span(key):
                xs=[x[key] for x in r if x[key] is not None]
                if not xs:return '—'
                low,high=[('%0.3f'%v).replace('-0.000','0.000') for v in (min(xs),max(xs))]
                return low if low==high else low+'～'+high
            keys='目标中心位移mm 目标转角度 距冻结刚体峰值mm 距冻结角度峰值 偏离原目标峰值mm 偏离原目标峰值度 候选半程增加ms 候选返程增加ms'.split()
            lines.append('| '+' | '.join([CASES[case][0],name,str(len(r))]+[span(k) for k in keys])+' |')
    lines += ['','## 如何复核','',
        '1. 仅使用物权代次、目标和时序连续的 1 号杯物理步。executor.ndjson 的 physics_step 同时给出已提交目标、掌内相对姿态和当步求解前实际位姿。由目标与相对姿态逆算掌部锚点，正向合成后逐步复核。入队记录保留上次目标，不能用来还原被覆盖或拒绝的候选。','',
        '2. 保持原始 72 Hz 动作，统一以不晚于第 154 帧的最后有效步为位移基准，分析第 152 帧至预定张手之前的连续记录。第 144 帧起预热。执行器 50 Hz，相同来源序号不另计新输入。时间分轴仅在本次试次内比较。','',
        '3. 每次只改一个因素。限步长按 0.2 m/s 约束锚点，20 ms 最多 4 mm，等于快速平移的平均速度。旋转平滑为四元数球面插值，指数时间常数 20 ms。物理同步以首个可用源序号为时钟起点，每物理步按实录步长推进，保留一个来源周期缓冲。只在已收到且已提交的有效锚点间插值，不外推。所有方案仍使用每一步原始掌内相对姿态。','',
        '4. 本场景杯体原点在底部，杯口高 188 mm，中心用杯轴 94 mm 处的几何中点。水平位移用 xz 平面，中心差为三维，转角为单位四元数最短弧。半程时间按横移 100 mm 或转角 22.5° 的首次越界在相邻物理步之间线性内插，返程单列。逐次表另列原实测刚体相对原目标的固定延迟。','',
        '5. 目标向后延迟本身可以减小与旧刚体之间的差值。该量不能证明抓取改善。延迟、目标偏离、转角峰值损失应一并核对。满 20 cm 或 45° 及是否脱手仍须用相同输入重跑 Unity 单独验证。','',
        '[逐次](逐次.csv) · [逐步](逐步.csv) · [来源校验](来源.csv)']
    (dest/'对照.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')

def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument('batch')
    cli.add_argument('--out')
    opts=cli.parse_args()
    folder=ROOT.parent/opts.batch
    dest=ROOT/(opts.out or 'motion-'+opts.batch)
    require(folder.resolve().parent==ROOT.parent and (folder/'exit.txt').is_file(),folder)
    require(dest.resolve().parent==ROOT and not dest.exists(),dest)
    suite=XML.parse(folder/'tests.xml').getroot()
    summary=[];records=[];proof=[]
    for case,method in zip(CASES,('CheckTranslation','CheckSlowTranslation','CheckWristRotation')):
        require(any(x.get('name')==method and '.PicoGripJourneyTests.' in x.get('fullname','') and x.get('result')=='Passed' for x in suite.iter('test-case')),method)
        source=folder/'daily/PicoGrip'
        trials=sorted(int(d.name.split('-')[-1]) for d in source.glob(case+'-*'))
        require(trials==list(range(1,4)) or trials==list(range(1,11)),case)
        inputs=set()
        for attempt in trials:
            path=source/(case+'-'+str(attempt))
            require(text(path/'result.txt').endswith('result=ok'),path)
            inputs.add(digest(path/'synthetic-pair.jsonl'))
            step=timeline(path,case)
            calculated=calculate(case,attempt,step)
            proof.append(dict(批次=folder.name,用例=case,轮次=attempt,输入SHA256=digest(path/'synthetic-pair.jsonl'),
                执行器SHA256=digest(path/'executor.ndjson'),轨迹SHA256=digest(path/'trace.ndjson')))
            for name in VARIANTS:
                ss,trace=stats(calculated,case,attempt,name)
                summary.append(ss);records+=trace
        require(len(inputs)==1,'non-identical inputs '+case)
    dest.mkdir()
    save(dest/'逐次.csv',summary)
    save(dest/'逐步.csv',records)
    save(dest/'来源.csv',proof)
    report(dest,folder,summary)
    print(dest)
if __name__=='__main__':main()

