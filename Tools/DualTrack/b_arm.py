"""B6 offline feasibility on the exact ArmSceneTests goals. O11/O13/O15.
Keep original failed paths separate. Never apply a solution to a runtime.
"""
import json
import sys
from functools import lru_cache
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation
from .common import ROOT, require, save, table
from .reach import load, origin, compose, inverse, dex_bound, vector
from .teleop import fk, LO, HI, G2

MODEL=load()
LIMIT=dex_bound(MODEL)
MOUNT=compose(compose(origin(MODEL['fh']),origin(MODEL['hp'])),inverse(origin(MODEL['sp'])))
FLANGE=inverse(MOUNT)
JOINTS=MODEL['joints']
AXES=np.array([j['axis'] for j in JOINTS])
FIXED=[origin(j) for j in JOINTS]
LOW,HIGH=np.array([[j[k] for j in JOINTS] for k in ('lo','hi')])
RADII=np.array([.046,.045,.044,.04,.037,.03,.029])
SEED=np.array([-.40934496,-1.0199395,.83649357,-1.65415231,.31345032,.4474135,.02364271])
DELTA=np.array([.18,-.16,.3,.1,.34,-.11,.25])
SENSORS=[i for i,n in enumerate(G2['nodes']) if n['link'].endswith('_force_sensor')][:5]


def chain(q):
    p,r=np.array(MODEL['bench']),Rotation.identity()
    points=[];axes=[]
    for (x,a),axis,t in zip(FIXED,AXES,Rotation.from_rotvec(AXES*q[:,None])):
        p=p+r.apply(x)
        r=r*a
        points.append(p)
        axes.append(r.apply(axis))
        r=r*t
    return (p,r),np.array(points),np.array(axes)


def solve(target,q):
    if LIMIT(target)>1e-8:
        return None,0,'outside'
    goal,rot=compose(target,FLANGE)
    q=q.copy()
    step=np.zeros(7)
    for n in range(49):
        (p,r),points,axes=chain(q)
        d=goal-p
        w=(rot*r.inv()).as_rotvec()
        if np.linalg.norm(d)<(15e-6 if n==48 else .6e-6) and np.degrees(np.linalg.norm(w))<(.003 if n==48 else .0002):
            return q,n,''
        if n==48:break
        axes[((q<=LOW+1e-6)&(step<0))|((q>=HIGH-1e-6)&(step>0))]=0
        jac=np.hstack([np.cross(axes,p-points),.13*axes]).T
        step=jac.T@np.linalg.solve(jac@jac.T+9e-6*np.eye(6),np.r_[d,.13*w])
        q=np.clip(q+step/max(1.,np.linalg.norm(step)/.38),LOW,HIGH)
    return None,n,'IK'


@lru_cache(maxsize=5000)
def hand(values):
    # G2 serialized float end stops can be within one ULP of the double limits.
    q=np.clip(values,LO,HI)
    require(len(q)==13 and np.max(abs(q-values))<1e-6,'hand_limit')
    links=[]
    pads=fk(q,links)[0][:,:3]
    points=[[.026,(6-i)*.023,.111] for i in range(5,8)]
    for i in SENSORS:
        for j in (i-3,i-2):
            a,b=links[j][0],links[j+1][0]
            points.extend(a+t*(b-a) for t in (.25,.5,.75))
    return np.vstack((pads,points))


# Same spatial samples, joint seam and table as ArmClearance. No plate or aperture
# in these ten original logs. The recorded hand is exogenous at each tick.
def clearance(q,local):
    flange,v,_=chain(q)
    end,r=compose(flange,MOUNT)
    edge=np.diff(np.vstack((v,end)),axis=0)
    n=np.ceil(np.linalg.norm(edge,axis=1)/.009).astype(int)
    idx=np.repeat(np.arange(7),n+1)
    param=(np.arange(len(idx))-np.repeat(np.cumsum(n+1)-(n+1),n+1))/n[idx]
    p=v[idx]+edge[idx]*param[:,None]
    radius=RADII[idx]+.0045
    box=abs(p+[0,0,.006])-[.24,.34,.006]
    table_gap=np.linalg.norm(np.maximum(0.,box),axis=1)+np.minimum(0.,box.max(axis=1))-radius
    a,b=np.where(idx[:,None]+2<=np.arange(7))
    t=edge[b]
    rel=p[a]-v[b]
    u=np.sum(rel*t,axis=1)/np.sum(t*t,axis=1)
    seam=(idx[a]==4)&(b==6)
    u[seam]=np.maximum(u[seam],.020/np.linalg.norm(edge[6]))
    links=np.linalg.norm(rel-t*u.clip(0.,1.)[:,None],axis=1)-radius[a]-RADII[b]
    links[seam&(np.linalg.norm(p[a]-v[5],axis=1)<.020)]=np.inf
    from scipy.spatial.distance import cdist
    near=idx<6
    fingers=cdist(p[near],end+r.apply(local)).min(axis=1)-radius[near]-.006
    return float(min(table_gap.min(),links.min(),fingers.min()))


def screen(rows):
    goals=[]
    for i,r in enumerate(rows):
        a=r['solid']['arm'];s=r['setup']
        require(a['digest']==MODEL['digest'] and not s['armPlate'] and not s['barrier'] and not s['armLocks']
                and np.allclose(vector(a['basePosition']),MODEL['bench']),'different_fixture')
        goal=vector(a['goal']),Rotation.from_quat([a['rotation'][k] for k in 'xyzw'])
        gap=LIMIT(goal)
        if gap>1e-8:return [],i,gap*1000
        goals.append(goal)
    return goals,None,None


def path(goals,rows,method):
    start=np.array(rows[0]['solid']['arm']['actual'])
    seeds=[SEED] if method=='single' else [SEED,start,np.clip(SEED+DELTA,LOW,HIGH),np.clip(SEED-DELTA,LOW,HIGH)]
    last=None;steps=[]
    for n,(target,row) in enumerate(zip(goals,rows)):
        choices=[];calls=0;reason='IK'
        local=hand(tuple(row['feedback']['q']))
        if last is not None:
            seeds=[last]
            if method=='continuous':
                seeds.extend(np.clip(last+k*DELTA,LOW,HIGH) for k in (.08,-.08))
        for seed in seeds:
            q,count,issue=solve(target,seed)
            calls+=count
            if issue:continue
            dq=(q-last) if last is not None else np.zeros(7)
            jump=float(abs(dq).max())
            if jump>2.8*.025:
                reason='step_speed'
                continue
            N=max(1,int(np.ceil(np.sum(abs(dq))/.004)))
            minimum=min(clearance(q-(1.-k/N)*dq,local) for k in range(1,N+1))
            if minimum<=0:
                reason='collision'
                continue
            margin=float(np.minimum(HIGH-q,q-LOW).min())
            cost=np.linalg.norm(dq) if last is not None else -margin
            choices.append((cost,q,jump,minimum,margin))
        if not choices:
            steps.append(dict(frame=n,reason=reason,calls=calls,jump_rad=None,min_mm=None,margin=None,q=None))
            break
        _,last,jump,minimum,margin=min(choices,key=lambda x:x[0])
        steps.append(dict(frame=n,reason='',calls=calls,jump_rad=jump,min_mm=1000*minimum,margin=margin,q=last.tolist()))
    return steps


def study(folder,out,tracked=False):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    save(out/'plan.json',dict(model=MODEL['digest'],angle='rad',trajectory='observed_wrist' if tracked else 'commanded_goal',distance='mm',step_s=.025,
        primary='screen every path before IK, then legal continuous solutions with positive swept clearance',
        single='fixed seed then DLS from last',multi='four starting poses including logged start, margin selection',
        continuous='same starts then minimum change over three local seeds',
        caveat='goal path only, no acceleration simulation, force model, possession or placement credit'))
    report=[];frames=[]
    for label in ('arm','alternate'):
        for case in range(5):
            paths=list(folder.rglob(f'{label}-pair{case}.jsonl'))
            require(len(paths)==1,'unique_record')
            with paths[0].open(encoding='utf-8-sig') as f:rows=[json.loads(x) for x in f]
            require(rows and np.allclose(np.diff([r['feedback']['stamp'] for r in rows]),.025,atol=.00003),'clock')
            goals,first,gap=screen(rows)
            if tracked and goals:
                goals=[(vector(r['solid']['wrist']),Rotation.from_quat(
                    [r['solid']['wristQ'][k] for k in 'xyzw'])) for r in rows]
                require(all(LIMIT(g)<1e-8 for g in goals),'observed_out_of_bound')
            for method in (['bound'] if first is not None else ['single','multi','continuous']):
                trace=path(goals,rows,method)
                good=[s for s in trace if not s['reason']]
                key=dict(layout=label,case=case,method=method,heading=rows[0]['setup']['heading'])
                frames.extend(dict(**key,**t) for t in trace)
                result=dict(**key,total=len(rows),solved=len(good),iterations=sum(t['calls'] for t in trace),
                    complete=len(rows)==len(good),first=first if first is not None else len(good) if len(good)<len(rows) else None,
                    reason='outside' if first is not None else trace[-1]['reason'],excess_mm=gap,
                    min_mm=min((s['min_mm'] for s in good),default=None),peak_rad=max((s['jump_rad'] for s in good),default=None))
                report.append(result)
                print(label,case,method,len(good),result['reason'],flush=True)
    table(out/'paths.csv',report)
    table(out/'frames.csv',frames)
    require([r['first'] for r in report if r['method']=='bound']==[0,364,18,0],'different_bounds')


if __name__=='__main__':
    study(Path(sys.argv[1]),Path(sys.argv[2]),'--tracked' in sys.argv[3:])
