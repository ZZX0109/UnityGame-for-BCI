"""B7. Synthetic parked-seat/desk link, fixed cup and target. No physical vehicle or scene ownership."""
from dataclasses import replace
from itertools import product
import math
from pathlib import Path
import sys
from .common import ROOT, freeze, require, save, table
from .b_events import Index, EPOCHS, synthetic
from .experiment import Patient, TimedPatient, Prop, score
from .geometry import Calibration
from .rehab import compensation
from .challenges import opposed

DT=.01
CASES=('normal','unpark','stale','focus')


def linked(size,depth,offset,assist,problem='normal',strength=.35):
    require(problem in CASES and math.isfinite(depth) and math.isfinite(offset),'layout')
    cfg=Calibration('right',size).profile()
    shoulder=(offset,.16,-depth)
    # Task input is the calibrated grip centre, not the wrist joint.
    wrist_from_grip=(.04*cfg['palm_m']/.086,0.,-.059*cfg['palm_m']/.086)
    radius=cfg['upper_m']+cfg['forearm_m']
    inputs=tuple(opposed('cup','right',17))
    gate=Index('paired',EPOCHS,bindings=[(7,n+100,n) for n in range(1,17)])
    prop=Prop('cup','R','opposed')
    model=TimedPatient(inputs[0].wrist,strength) if assist else Patient(inputs[0].wrist,'none',strength)
    j=0
    trace=[];index=[];first_limit=None
    for i in range(550):
        ms=i*10
        while j+1<len(inputs) and inputs[j+1].received<=ms:j+=1
        f=inputs[j]
        parking=synthetic(ms,'C')
        if ms>=2250 and problem=='unpark':parking.update(driveLocked=False)
        if ms>=2250 and problem=='stale':parking.update(fresh=False)
        # Only simulated observation from the previous plant state.
        observation=synthetic(ms,'observer',position=model.x[0])
        batch=[parking,observation]
        if i and trace[-1]['event'] is not None:batch.append(trace[-1]['event'])
        if gate.step(ms,batch,training=False,confirm=problem!='focus' or ms<2250) is None:
            break
        delta=tuple(p+v-s for p,v,s in zip(f.wrist,wrist_from_grip,shoulder))
        span=math.hypot(*delta)
        factor=min(1.,radius/max(span,1e-9))
        if factor<1 and first_limit is None:first_limit=ms
        goal=tuple(p-(1-factor)*d for p,d in zip(f.wrist,delta))
        _,x,active,extra=model.step(replace(f,wrist=goal),DT)
        state=prop.state
        prev=bool(state.owner)
        pads,support,slip=prop.step(i,x,DT,'')
        event=None
        if state.owner or prev:
            phase=('maintain' if prev else 'begin') if state.owner else (
                'release' if state.release==state.epoch and not state.fault else 'lost')
            event=synthetic(ms+10,'A',sourceMs=ms,sourceSeq=f.seq,physicsStep=i,phase=phase,holdId=state.epoch,
                         supported=support,explicitOpen=phase=='release',pose=prop.position.copy())
        trace.append(dict(ms=ms,model=x,position=prop.position.copy(),owner=state.owner,
            table=support,pads=pads,released=state.release==state.epoch,settle_ms=state.stable*10,
            stop=None,fault=state.fault,event=event,projection_mm=1000*max(0,span-radius),slip_m=slip))
        index.append(dict(runId='B-linked',session=gate.session,epoch=gate.epoch,seq=i,
            sourceMs=f.ms,receivedMs=ms,clock='simulation_ms',source='B',version='B-index/1',
            mode='R',policy='need_time' if assist else 'none',intent=f.command,confidence=1.,
            requested=extra[:3],applied=None,unit='m',reason='progress' if any(extra) else 'none',
            sourceSeq=f.seq,synthetic_increment_m=[v*18*DT for v in extra[:3]]))
        if state.fault:break
    done,phases,why,at=score(trace)
    if gate.stopped:done=False;at,why=gate.stopped
    if done:
        ms=len(trace)*10
        gate.step(ms,[synthetic(ms,'C'),synthetic(ms,'observer'),synthetic(ms,'D',holdId=100+prop.state.epoch)],
                  training=False)
        require(gate.result=='complete','unverified_end')
    intervention=[r['receivedMs'] for r in index if r['reason']=='progress']
    # No torso channel in this trial. Do not infer compensation from the wrist.
    result=dict(size=size,depth_mm=round(1000*depth),offset_mm=round(1000*offset),problem=problem,
        policy=index[0]['policy'],strength=strength,hash=freeze(inputs)['hash'],seed=17,model='desk-proxy/1',
        complete=done,reason=why,first_ms=at,first_limit=first_limit,
        limit_mm=max(r['projection_mm'] for r in trace),worst_slip_mm=1000*max(r['slip_m'] for r in trace),
        reach_m=radius,assist_ms=10*len(intervention),first_aid=intervention[0] if intervention else None,
        compensation=compensation(None,None,None,None,None),last=phases[-1][0],
        post_stop=sum(r['receivedMs']>=gate.stopped[0] for r in index) if gate.stopped else 0)
    return result,trace,index


def study(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    rows=[]
    for size,depth,offset in product(('S','M','L'),range(240,601,40),(-160,-80,0,80,160)):
        pair=[]
        for tag in (False,True):
            r,trace,index=linked(size,depth*.001,offset*.001,tag)
            pair.append(r);rows.append(r)
            if size=='M' and depth in (240,600) and offset==0:
                save(out/f'{depth}-{tag}.json',dict(result=r,frames=trace,index=index))
        require(pair[0]['hash']==pair[1]['hash'],'input')
    table(out/'reach.csv',rows)
    bad=[]
    for issue,assist in product(CASES[1:],(False,True)):
        r,trace,index=linked('M',.24,0.,assist,issue)
        bad.append(r)
        require(not r['complete'] and r['first_ms']==2250 and not r['post_stop'],'false_success')
    table(out/'parking.csv',bad)
    print(len(rows),sum(r['complete'] for r in rows),len(bad))


if __name__=='__main__':
    study(Path(sys.argv[1]))
