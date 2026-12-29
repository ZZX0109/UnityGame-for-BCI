"""B2: fixed-factor screen with finite capsule witnesses. No safety or manufacturing limits."""
from dataclasses import replace
from itertools import product
import argparse
import math
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation
from .common import ROOT, pose, save, require, table
from .geometry import configurations, gestures, drawings
from .envelope import inspect, articulated, gaps, A

MECH=('link','tendon','capture')
GRID=tuple(product((-.003,0.,.003),(-.04,0.,.04)))
POSES=dict(gestures())


def nominal(m,mech):
    return replace(m,mount=(0.,0.,.016)) if mech=='tendon' else m


def part_checks(m,q,mech,back,angle):
    h,c,d=articulated(m,q,mech,back)
    radius=.001 if mech=='tendon' else .002
    # Diagnostic keep-out volumes only; the strap attachments are excluded.
    web=gaps(d[A],d[A+1],h[[3]],h[[7]]).min()-radius-.005
    palm=gaps(d[A],d[A+1],np.array([[-.03,.05,-.01]]),np.array([[.03,.05,-.01]])).min()-radius-.009
    tangent=d[A+1]-d[A]
    tangent/=np.linalg.norm(tangent,axis=1)[:,None]
    tangent=tangent.reshape(5,3,3)
    bend=np.arccos(np.clip((tangent[:,1:]*tangent[:,:-1]).sum(axis=2),-1,1)).max()
    cuff=Rotation.from_euler('y',angle).apply(np.array([d[0],d[0]+[0,0,.025]]))
    rest=np.array([[-.055,-.03,-.01],[.055,-.03,-.01]])
    arm=gaps(cuff[:1],cuff[1:],rest[:1],rest[1:]).min()-.019
    return dict(web_gap_mm=1000*web,palm_gap_mm=1000*palm,cuff_rest_mm=1000*arm,
                bend_rad=float(bend) if mech=='tendon' else None,
                cable_limit='unknown' if mech=='tendon' else 'NA',
                tip_x_m=float(h[10,0]),tip_y_m=float(h[10,1]),tip_z_m=float(h[10,2]))


def cell(m,mech,q,back=False,angle=0):
    raw=inspect(m,q,mech,back,True)
    extra=part_checks(m,q,mech,back,angle)
    return dict(side=m.side,size=m.size,mechanism=mech,shift_mm=m.shift*1000,
                tilt_rad=m.tilt,guide_mm=m.mount[2]*1000,returning=back,wrist_rad=angle,
                **raw,**extra,additional_clash=bool(min(extra[k] for k in ('web_gap_mm','palm_gap_mm','cuff_rest_mm'))<0))


def trajectory(name,t,backlash):
    a,b={'pinch':('open','pinch'),'cylinder':('open','cylinder'),
         'turn':('open','fist'),'withdraw':('cylinder','open')}[name]
    k=2*min(t,1-t) if name in ('pinch','cylinder') else min(1,2*t) if name=='turn' else t
    k=k*k*(3-2*k)
    q=tuple((1-k)*x+k*y for x,y in zip(POSES[a],POSES[b]))
    returning=backlash and (name=='withdraw' or (name in ('pinch','cylinder') and t>.5))
    angle=math.pi*.4*max(0,2*t-1) if name=='turn' else 0.
    return q,returning,angle


def dynamic(m,mech,name,backlash):
    samples={}
    def add(i):
        if i not in samples:
            q,back,angle=trajectory(name,i/64,backlash)
            row=cell(m,mech,q,back,angle)
            samples[i]=dict(action=name,backlash=backlash,frame=i,ms=1000*i/64,
                            withdraw_m=.08*i/64 if name=='withdraw' else 0.,**row)
        return samples[i]
    history=[]
    for step in (8,4,2,1):
        if step==8:
            for i in range(0,65,step):add(i)
        else:
            indices=sorted(samples)
            for i,j in zip(indices,indices[1:]):
                x,y=add(i),add(j)
                speed=math.dist([x[k] for k in ('tip_x_m','tip_y_m','tip_z_m')],
                                [y[k] for k in ('tip_x_m','tip_y_m','tip_z_m')])
                if speed>.003 or abs(x['wrist_rad']-y['wrist_rad'])>.05 or min(x['clearance_mm'],y['clearance_mm'])<1:
                    add((i+j)//2)
        history.append(min(r['clearance_mm'] for r in samples.values()))
    rows=[samples[i] for i in sorted(samples)]
    worst=min(rows,key=lambda r:r['clearance_mm'])
    duration=sum((y['ms']-x['ms'])*(int(x['clash'])+int(y['clash']))*.5 for x,y in zip(rows,rows[1:]))
    return rows,dict(**worst,clash_ms=duration,refined_min_mm=history,samples=len(rows))


def study(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    rows=[];control=[];effects=[];motion=[];summary=[]
    for base,mech in product(configurations(),MECH):
        m=nominal(base,mech)
        drawings(out,m,mech,articulated,'-screen',skin_radius_mm=6)
        for name,q in POSES.items():
            by={}
            for shift,tilt in GRID:
                case=replace(m,shift=shift,tilt=tilt)
                idx=f'{m.side}-{m.size}-{mech}-{name}-{shift*1000:+.0f}-{tilt:+.2f}'
                row=dict(config=idx,pose=name,**cell(case,mech,q))
                rows.append(row)
                by[shift,tilt]=row['clearance_mm']
            ref=by[0,0]
            x=by[.003,0]-ref
            a=by[0,-.04]-ref
            effects.append(dict(side=m.side,size=m.size,mechanism=mech,pose=name,
                           ref_mm=ref,shift_mm=x,tilt_mm=a,interaction_mm=by[.003,-.04]-ref-x-a))
            for key,profile in [('inclined',replace(m,shift=-.002,tilt=.05)),
                                ('positive',replace(m,mount=(0.,0.,0.)))]:
                control.append(dict(group=key,pose=name,**cell(profile,mech,q)))
        for action,backlash in product(('pinch','cylinder','turn','withdraw'),(False,True)):
            raw,report=dynamic(m,mech,action,backlash)
            motion.extend(raw);summary.append(report)
    require(len({r['config'] for r in rows})==len(rows)==2106,'unique')
    held=[r for r in rows if r['pose'] not in ('open','half','fist')]
    old=[sum(r['clash'] for r in held if r['shift_mm']==x and r['tilt_rad']==a)
         for x,a in [(0,0),(3,-.04)]]
    require(old==[0,109] and all(r['clash'] for r in control if r['group']=='positive'),'regression')
    for key,group in [('static',rows),('controls',control),('effects',effects),('dynamic',motion),('paths',summary)]:
        table(out/(key+'.csv'),group)
    factors={k:float(np.mean([abs(r[k]) for r in effects])) for k in ['shift_mm','tilt_mm','interaction_mm']}
    report=dict(static=len(rows),clashes=sum(r['clash'] for r in rows),dynamic=len(motion),
                paths=len(summary),additional=sum(r['additional_clash'] for r in rows),
                worst=min(rows,key=lambda r:r['clearance_mm']),mean_abs_mm=factors)
    save(out/'summary.json',report)
    print(report)


if __name__=='__main__':
    import sys
    study(Path(sys.argv[1]))
