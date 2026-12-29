"""B1 SI kinematic replay (O04, O15–17). Cup distances are analytical proxies."""
from dataclasses import replace
import math
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation
from .common import CHANNELS, DIGITS, ROOT, TIMEOUT, ordered, pose, require, save, table
from .geometry import Calibration, RANGE, channels_report, mirror
from .envelope import articulated, ROOTS
from .experiment import script

TIPS=np.array(ROOTS)+3
# Local X along the cup axis, local Y distal, local Z dorsal. Inputs specify
# the grip frame. The wrist is the local origin displaced from the grip.
GRIP=np.array([0.,.059,-.040])
BASIS=np.array([[0.,0.,1.],[1.,0.,0.],[0.,1.,0.]])
SPREAD=np.tile([0.,0.,0.,.5],5)


def glove(values,side,expected,model,age_ms,previous=None):
    require(side==expected and side in ('left','right') and 0<=age_ms<=TIMEOUT,'side_or_age')
    require(model in ('equal','proximal','return'),'model')
    def vector(v):
        require(v is not None and len(v)==5 and all(type(x) in (int,float)
                and 0<=x<=1 for x in v),'aggregate')
        return np.asarray(v)
    q=vector(values)
    if model=='proximal':
        curl=np.clip(3*q[:,None]-np.arange(3),0.,1.)
    elif model=='return':
        # Opposite order on opening. Preserve the measured mean.
        split=np.clip(3*q[:,None]-np.arange(3),0.,1.)
        curl=np.where((q<vector(previous))[:,None],split[:,::-1],split)
    else:
        curl=np.repeat(q[:,None],3,axis=1)
    return tuple(np.column_stack((curl,np.full(5,.5))).flatten())


def frame(m,f,names=CHANNELS,reverse=(),kind='link',back=False):
    f.validate()
    require(m.side==f.side and f.valid and 0<=f.received-f.ms<=TIMEOUT,'side_or_age')
    c=np.asarray(ordered(names,f.controls))
    for name in reverse:
        c[CHANNELS.index(name)]=1-c[CHANNELS.index(name)]
    h,centers,guides=articulated(m,c,kind,back)
    r=Rotation.from_quat(f.rotation).as_matrix()@BASIS
    def world(a):
        return (a-GRIP*m.scale)@r.T+f.wrist
    # Radial signed distance to a finite cylinder, with 6 mm proxy pads.
    tips=world(h)[TIPS]
    d=np.stack([np.linalg.norm(tips[:,[0,2]],axis=1)-.04,
                abs(tips[:,1])-.06875],axis=1)
    gaps=np.linalg.norm(np.maximum(d,0),axis=1)+np.minimum(0,d.max(axis=1))-.006
    return dict(q_rad=(c-SPREAD)*RANGE.flatten(),human_m=world(h),
                axes_m=world(centers),guide_m=world(guides),tips=tips,
                gaps=gaps,nearest=int(np.argmin(abs(gaps))),contact=gaps<=0)


def sensitivity():
    rows=[]
    for side in ('right','left'):
        m=Calibration(side,'M')
        for tag,x in (('neutral',0.),('half',.5),('limit',.98)):
            f=replace(next(script(side)),wrist=(0.,)*3,controls=tuple([x,x,x,.5]*5))
            ref=frame(m,f)
            for i,key in enumerate((*CHANNELS,'x','y','z','rx','ry','rz')):
                for sign in (-1,1):
                    delta=np.zeros(3)
                    if i<20:
                        q=list(f.controls)
                        q[i]=float(np.clip(q[i]+.15*sign,0.,1.))
                        g=replace(f,controls=tuple(q))
                    else:
                        delta[(i-20)%3]=sign*(.003 if i<23 else .15)
                        g=(replace(f,wrist=tuple(delta)) if i<23 else
                           replace(f,rotation=tuple(Rotation.from_rotvec(delta).as_quat())))
                    obs=frame(m,g)
                    tips=np.linalg.norm(ref['tips']-obs['tips'],axis=1)*1000
                    joint=float(np.max(abs(ref['q_rad']-obs['q_rad'])))
                    rot=(Rotation.from_quat(g.rotation)*Rotation.from_quat(f.rotation).inv()).magnitude()
                    rows.append(dict(side=side,pose=tag,channel=key,sign=sign,received=True,
                        changed_input=g!=f,joint_rad=joint,wrist_rad=rot,wrist_m=math.dist(g.wrist,f.wrist),
                        joint_moved=bool(joint or rot or g.wrist!=f.wrist),
                        tip_moved=bool(tips.max()>1e-8),nearest_before=DIGITS[ref['nearest']],
                        nearest_after=DIGITS[obs['nearest']],
                        contact_changed=not np.array_equal(obs['contact'],ref['contact']),
                        reason='limit' if g==f else 'moving' if tips.max()>1e-8 else 'axis',
                        **dict(zip(DIGITS,tips))))
    return rows


def replay(mode,frames):
    """No lookahead. 40 Hz input, 100 Hz kinematic response, no object authority."""
    require(mode in 'RT' and len(mode)==1 and len(frames)>0,'mode')
    model=Calibration(frames[0].side,'M')
    require(mode=='R' or model.side=='right','right_only')
    j=0
    q=np.asarray(pose(0.))
    state=np.asarray(frames[0].wrist)
    for t in range(0,5500,10):
        while j<len(frames) and frames[j].received<=t:
            f=frames[j]
            f.validate()
            require(f.seq==j and f.side==model.side and f.valid and f.confirmed and f.decision
                    and not f.conflict and f.command in ('OPEN','CLOSE','HOLD')
                    and (not j or f.ms>frames[j-1].ms),'invalid')
            j+=1
        require(j>0 and t-f.ms<=TIMEOUT,'timeout')
        # Same input, independent first order plants, no inferred effort.
        gain=.18*.55 if mode=='R' else .22
        state=state+gain*(np.asarray(f.wrist)-state)
        q=q+gain*(np.asarray(f.controls)-q)
        sample=replace(f,wrist=tuple(state),controls=tuple(q))
        obs=frame(model,sample)
        yield dict(ms=t,source_ms=f.ms,seq=f.seq,target=f.controls,wrist_m=sample.wrist,
                   rotation_xyzw=f.rotation,sim=q.tolist(),measured=None,source='joint-proxy/1',
                   **{k:v.tolist() for k,v in obs.items() if k!='nearest'})


def report(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    mapping=[]
    for side in ('left','right'):
        for i,item in enumerate(channels_report()):
            k=i//4
            a=ROOTS[k]+1
            mapping.append(dict(**item,side=side,source='normalized/1',neutral=SPREAD[i],
                min_rad=-SPREAD[i]*item['range_rad'],max_rad=(1-SPREAD[i])*item['range_rad'],
                segment=a+i%4 if i%4<3 else a,tip=a+3,independent_sim=True,
                tendon_relation='0.72 * previous bend before backlash' if i%4==2 else 'none',
                observed=False))
    table(out/'channel_map.csv',mapping)
    rows=sensitivity()
    table(out/'sensitivity.csv',rows)
    cells=[]
    for r in rows:
        td=''.join(f'<td style="background:rgba(36,163,158,{min(1,r[d]/13):.3f})">{r[d]:.3f}' for d in DIGITS)
        cells.append(f"<tr><td>{r['side']} {r['pose']}<td>{r['channel']} {r['sign']:+}"+td+f"<td>{r['reason']}")
    (out/'sensitivity.html').write_text('<meta charset=utf-8><title>指尖响应</title><style>body{font:15px system-ui}td{padding:4px 10px}th{position:sticky;top:0;background:#edf5f7}</style><h1>逐轴扰动 · 指尖位移 mm</h1><table><tr><th>手侧与姿态<th>输入<th>拇<th>食<th>中<th>环<th>小<th>原因'+''.join(cells)+'</table>',encoding='utf8')
    (out/'unobservable.md').write_text(
        '# 观测边界\n\n20 个归一化模拟输入，26 个有效跟踪点，编号 1–26。0 与末尾哨位不参与。'
        '触及限位时同向输入被截断。腕旋转采用 xyzw，坐标以握持中心为基准。'
        '指垫至固定有限圆柱的距离仅作运动学代理。没有力、穿戴或原生接触观测。\n\n'
        'ZRH300 仅有五个聚合弯曲量。equal、proximal、return 为三项互斥分配假设，'
        '无法辨识真实节段、独立驱动、压力或关节刚度。联动量不作为独立观测。\n',encoding='utf8')
    for mode in 'RT':
        save(out/(mode+'.json'),list(replay(mode,tuple(script()))))
    return len(rows)


def paired_probe(out):
    """Same 220 frames and perturbations as b_baseline; dynamic response of each plant."""
    out.mkdir()
    rows=[]
    ins=tuple(script())
    for mode in 'RT':
        original=list(replay(mode,ins))
        for i,key in enumerate((*CHANNELS,'rotation','position')):
            def change(f):
                if not 650<=f.ms<=1350:
                    return f
                if key=='rotation':
                    return replace(f,rotation=tuple(Rotation.from_rotvec([.15,0,0]).as_quat()))
                if key=='position':
                    return replace(f,wrist=(f.wrist[0]+.003,*f.wrist[1:]))
                c=list(f.controls)
                c[i]=min(1.,c[i]+.15)
                return replace(f,controls=tuple(c))
            trial=tuple(map(change,ins))
            delta=list(replay(mode,trial))
            def peak(field):
                d=np.asarray([a[field] for a in original])-np.asarray([b[field] for b in delta])
                return float(np.max(np.linalg.norm(d,axis=-1)))
            rows.append(dict(mode=mode,key=key,received=trial!=ins,ticks=len(delta),
                joint_rad=peak('q_rad'),wrist_m=peak('wrist_m'),
                rotation_rad=max((Rotation.from_quat(a['rotation_xyzw']).inv()*
                                  Rotation.from_quat(b['rotation_xyzw'])).magnitude()
                                 for a,b in zip(original,delta)),
                tip_mm=1000*peak('tips'),contact_changed=any(a['contact']!=b['contact']
                for a,b in zip(original,delta))))
        table(out/(mode+'.csv'),[r for r in rows if r['mode']==mode])
    require(len(rows)==44 and all(r['received'] and r['tip_mm']>0 and r['ticks']==550
                                  for r in rows),'missing_response')
    table(out/'probe.csv',rows)
