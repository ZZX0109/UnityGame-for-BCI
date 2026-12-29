"""Predefined R comparisons. O08/11/14. Stratify by independent input; never count repeats as people."""
from dataclasses import replace
import itertools
from pathlib import Path
import random
import math
import numpy as np
from .common import ROOT, freeze, save, table, require, pose
from .challenges import opposed
from .experiment import run, script, Patient, TimedPatient
from .geometry import Calibration, LENGTHS, RANGE

OLD=('none','fixed','need','need_slew','passive')
CANDIDATE='need_time'


def trial_input(kind,strength,seed,held_out):
    rng=random.Random(seed)
    side='left' if held_out else 'right'
    bias=rng.uniform(-.0007,.0007)
    phase=rng.uniform(0.,2*math.pi)
    amplitude=rng.uniform(.0002,.00065)
    for f in opposed(kind,side,seed):
        t=f.ms*.001
        # Independent lateral setup and tremor. Change the approach speed on holdout.
        x,y,z=f.wrist
        if held_out and f.ms<600:x*=1.15
        yield replace(f,wrist=(x+amplitude*math.sin(t*13+phase),y,z+bias+
                  amplitude*math.sin(t*17-phase)+(.003 if held_out else 0)))


def tip_error(trace,size):
    # Desk model only has proximal commands. Reconstruct distal curl using
    # pose(), explicitly NOT a measured tip or the B1 independent-joint path.
    source=np.array([r['target'][3:] for r in trace])
    actual=np.array([r['model'][3:] for r in trace])
    def tip(x):
        bend=np.cumsum(x[:,:,None]*np.array([1,.8,.76])*RANGE[None,:,:3],axis=2)
        yaw=np.zeros_like(x);yaw[:,0]=.83-.15*x[:,0]*1.2
        d=(np.cos(bend)*LENGTHS).sum(axis=2)
        return np.stack([-np.sin(yaw)*d,np.cos(yaw)*d,-(np.sin(bend)*LENGTHS).sum(axis=2)],axis=2)
    return float(np.linalg.norm(tip(source)-tip(actual),axis=2).mean()*1000*size)


def metrics(data,group,instance,size):
    trace=data['frames']
    s=data['summary']
    aids=[max(map(abs,r['assist']))>1e-7 for r in trace]
    start=[r['ms'] for i,r in enumerate(trace) if aids[i] and (i==0 or not aids[i-1])]
    transition=next((r for i,r in enumerate(trace) if i and trace[i-1]['owner'] and
                     trace[i-1]['pads']&~r['pads']),None)
    return dict(group=group,instance=instance,size=size,kind=s['kind'],side=s['side'],seed=s['seed'],
        hash=s['input_hash'],policy=s['policy'],strength=s['strength'],complete=s['completed'],
        valid=s['valid'],failure=s['reason'],last_phase=s['events'][-1][0],first_ms=s['first_ms'],
        lost_ms=transition['ms'] if transition else None,interventions=len(start),
        first_aid=start[0] if start else None,assist_fraction=sum(aids)/len(trace),assist_ms=10*sum(aids),
        assist_m=.18*sum(math.hypot(*r['assist'][:3]) for r in trace),
        assist_curl=.18*sum(sum(map(abs,r['assist'][3:])) for r in trace),
        opposes=sum(any(a*b<0 for a,b in zip(r['assist'],r['active'])) for r in trace),
        opposes_open=sum(any(b>1e-7 and g<v for g,v,b in zip(r['target'][3:],r['model'][3:],
                          r['assist'][3:])) for r in trace),
        tip_proxy_mm=tip_error(trace,Calibration(s['side'],size).scale),slip_mm=s['peak_slip_mm'],
        lost_support=s['reason']=='lost_support',done_ms=s['events'][-1][1] if s['completed'] else None,
        work_j=None,demonstration=s['policy']=='passive')


def windows(folder):
    rows=[]
    import json
    for case,t,why in [('weak',4370,'early_release'),('need',2530,'lost_support'),('bounded',None,None)]:
        data=json.loads((folder/case/'R.json').read_text())
        s=data['summary']
        require((s['first_ms'],s['reason'])==(t,why) and s['completed']==(case=='bounded'),'baseline')
        trace=data['frames']
        pivot=t or 2530
        for i,r in enumerate(trace):
            if abs(r['ms']-pivot)>500:continue
            rows.append(dict(case=case,hash=s['input_hash'],strength=s['strength'],ms=r['ms'],
                             pads=r['pads'],lost=trace[i-1]['pads']&~r['pads'],owner=r['owner'],
                             slip_m=r['slip_m'],table=r['table'],fault=r['fault'],assist=r['assist'],
                             model=r['model'],source_ms=r['source_ms']))
    return rows


def step_comparison():
    samples=[]
    f=replace(next(script()),wrist=(.01,0,0),controls=pose(.5),command='CLOSE')
    for dt in (.005,.01,.02):
        for policy in ('need','need_time'):
            p=Patient([0,0,0],policy,.35) if policy=='need' else TimedPatient([0,0,0],.35)
            start=None
            for i in range(round(.25/dt)):
                row=p.step(f,dt)
                if row[3][0] and start is None:start=round((i+1)*dt*1000)
            samples.append(dict(dt_ms=1000*dt,policy=policy,first_ms=start))
    return samples


def study(old,out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    table(out/'original_windows.csv',windows(old))
    table(out/'timestep.csv',step_comparison())
    save(out/'plan.json',dict(schema='B4/1',old=OLD,candidate=CANDIDATE,training_seeds=[301,310],
        holdout_seeds=[809,818],main='completion, no new opposite commands, then lower aid',
        model='desk-proxy/1',grip='opposed',test='soft/left/shift/speed. S changes inferred tip metric only'))
    inputs=out/'input';inputs.mkdir()
    rows=[];matches=[]
    for held in (False,True):
        kinds=('soft',) if held else ('cup','block','cylinder')
        group='holdout' if held else 'original'
        for kind,strength in itertools.product(kinds,(.35,.55,1.)):
            hashes=set()
            for j in range(10):
                seed=(809 if held else 301)+j
                key=f'{group}-{kind}-{strength}-{seed}'
                frames=tuple(trial_input(kind,strength,seed,held))
                frozen=freeze(frames)
                hashes.add(frozen['hash'])
                save(inputs/(key+'.json'),frozen)
                case={}
                for policy in (*OLD,CANDIDATE,'need_time_fade'):
                    data=run(frames,'R',policy,strength,kind,seed=seed,grip='opposed')
                    result=metrics(data,group,key,'S' if held else 'M')
                    rows.append(result);case[policy]=result
                    require(frozen['hash']==result['hash'],'pair')
                for policy in (*OLD,'need_time_fade'):
                    a=case[policy];b=case[CANDIDATE]
                    matches.append(dict(group=group,kind=kind,strength=strength,seed=seed,instance=key,
                         original=policy,candidate=CANDIDATE,gained=not a['complete'] and b['complete'],
                         lost=a['complete'] and not b['complete'],both=a['complete'] and b['complete'],
                         time_delta_ms=b['done_ms']-a['done_ms'] if a['complete'] and b['complete'] else None,
                         aid_delta_ms=b['assist_ms']-a['assist_ms']))
            require(len(hashes)==10,'seed_insensitive')
    table(out/'trials.csv',rows)
    table(out/'paired.csv',matches)
    groups=[]
    for key,items in itertools.groupby(sorted(rows,key=lambda r:(r['group'],r['strength'],r['policy'])),
                                      key=lambda r:(r['group'],r['strength'],r['policy'])):
        batch=list(items)
        groups.append(dict(group=key[0],strength=key[1],policy=key[2],n=len(batch),
                           completed=sum(r['complete'] for r in batch),lost=sum(r['lost_support'] for r in batch),
                           assist_ms=sum(r['assist_ms'] for r in batch)/len(batch)))
    table(out/'groups.csv',groups)
    print(len(rows),'including holdout and fade controls')


if __name__=='__main__':
    import sys
    study(Path(sys.argv[1]),Path(sys.argv[2]))
