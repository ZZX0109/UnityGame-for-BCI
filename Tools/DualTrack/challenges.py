"""Independent challenge conditions, referenced to S04, S06, P02, P03 and P04.
All thresholds are simulation test conditions and have no physical interpretation.
"""
import dataclasses as dc
import itertools
import math
import json
from pathlib import Path
import random
from .common import (Domain, TIMEOUT, OBJECTS, Contact, digest, external_motor, freeze,
                     pose, require, save, table)
from .experiment import run,script


def opposed(kind,side,seed,fault=''):
    # A separate opposed closing path, with a 2 mm nominal pad compression.
    # Seed controls the initial hand offset. The table, objects and scorer are frozen.
    amplitude=(.061-OBJECTS[kind][0]/2+.002)/.058
    rng=random.Random(seed)
    perturbation=rng.uniform(-.001,.001)
    for row in script(side,fault,seed):
        x,y,z=row.wrist
        yield dc.replace(row,wrist=(x,y,z+perturbation),
                         controls=pose(amplitude*row.controls[0]/.79))


def motor_gate(path,reference):
    # Command source and kinematic source are independent, no measured effort is inferred.
    # The validated decoder contract must end with STOP. Never prolong or stitch a file.
    packets=external_motor(path)
    require(reference and reference[0].ms==0 and reference[0].side=='right','right_reference')
    require(packets[-1]['tMs']<=reference[-1].ms,'missing_reference')
    idx=0
    for packet in packets:
        t=packet['tMs']
        while idx+1<len(reference) and reference[idx+1].ms<=t:
            idx+=1
        sample=reference[idx]
        sample.validate()
        require(sample.side=='right' and t-sample.ms<=TIMEOUT and sample.received<=t,'missing_reference')
        cmd=packet['command']
        require(cmd!='OPEN' or max(sample.controls[::4])<.1,'contradictory_intent')
        yield dc.replace(sample,seq=packet['seq'],ms=t,received=t,command=cmd,
                         decision=packet['decision'],origin='motor/1',
                         confidence=packet.get('score') if packet.get('score') is not None else 1.)


def duration_check(stamps,start,end,step):
    # All times are integer milliseconds. The right boundary is exclusive.
    require(end>start and step>0 and len(stamps)>0,'interval')
    require(all(x<y for x,y in zip(stamps,stamps[1:])),'order')
    missing=next((x+step for x,y in zip(stamps,stamps[1:]) if x+step<y and y>start and x<end),None)
    left=max(0,stamps[0]-start)
    right=max(0,end-stamps[-1]-step)
    return dict(start_ms=start,end_ms=end,missing_start_ms=left,missing_end_ms=right,
                first_gap=missing,eligible=not (left or right or missing is not None))


def fault_trial(mode,loaded,issue):
    # Protection after loss of authority. The mobile body keeps inertia and may fall.
    # These are only synthetic dynamics downstream of command arbitration.
    d=Domain(mode)
    d.align('right',1)
    lease=d.arm()
    samples=tuple(script())
    d.accept(lease,0,[samples[0]],loaded,not loaded)
    start_count=d.count
    x=0.
    v=.07
    level=.065 if loaded else 0.
    vy=0.
    loss=False
    log=[]
    for ms in range(10,601,10):
        if issue in ('supervisor','host'):
            if ms>50: d.stop(ms,issue,loaded,not loaded)
        elif issue in ('power','jam','overload','focus','shutdown','sensor','polarity'):
            d.stop(ms,issue,loaded,not loaded)
        else:
            raise ValueError(issue)
        if d.terminal:
            require(d.accept(lease,ms,[samples[0]]) is None and d.count==start_count,'after_stop')
            if issue=='power' and loaded:
                loss=True
            if issue=='jam':
                v=0.
            else:
                v*=.6 if mode=='R' else .75
        x+=.01*v
        if loss:
            vy-=.0981
            level=max(0.,level+.01*vy)
        log.append(dict(ms=ms,residual_m=x,object_height_m=level,locked=bool(d.terminal)))
    first=d.terminal
    require(first is not None and len(d.audit)==1,'latch')
    new=d.reset()
    require(new.state=='uncalibrated' and new.session!=d.session,'recovery')
    return dict(mode=mode,loaded=loaded,problem=issue,injected_ms=0,detected_ms=first['ms'],
                action=first['action'],loss=loss,drop=loss and level==0.,residual_m=x,
                task_complete=False,post_stop_commands=d.count-start_count,recovery=new.state),log


def manual_path(samples):
    # Serialized UI path adapter. A programmatic exercise of this adapter is a replay.
    for f in samples:
        f.validate()
        require(f.origin in ('script','manual-replay'),'not_manual_path')
        yield dc.replace(f,origin='manual-replay')


def suite(out,revision):
    out.mkdir()
    records=[]
    for kind,seed,fault in itertools.product(OBJECTS,(1701,1702,1703),('','graze','empty','unknown','early','friction','stream')):
        for mode,side in [('R','left'),('R','right'),('T','right')]:
            frames=tuple(opposed(kind,side,seed,fault))
            trial=run(frames,mode,kind=kind,fault=fault,seed=seed,grip='opposed')
            s=trial['summary']
            require(not (fault and s['completed']),'unexpected_pass')
            records.append(dict(fault=fault,**s))
            if not fault and seed==1701:
                save(out/f'{kind}-{side}-{mode}.json',dict(input=freeze(frames),**trial))
    table(out/'opposed.csv',records)
    paired=[]
    for mode,side,policy,strength in [('R','right','none',1.),('R','left','none',1.),
                                     ('R','right','need_slew',.55),('T','right','none',1.)]:
        for i in range(3):
            data=run(tuple(manual_path(script(side))),mode,policy,strength)
            paired.append(dict(repeat=i,**data['summary']))
    table(out/'manual-adapter.csv',paired)
    faults=[]
    for mode,loaded,issue in itertools.product('RT',(True,False),
            ('power','jam','overload','host','supervisor','focus','shutdown','sensor','polarity')):
        result,log=fault_trial(mode,loaded,issue)
        faults.append(result)
        if loaded: table(out/f'{mode}-{issue}.csv',log)
    table(out/'protection.csv',faults)
    # synthetic duration check only, never a replacement for a missing EMG recording.
    windows=[dict(source='synthetic_time_grid',**duration_check(range(2000,7000,10),2000,end,10))
             for end in (8280,6500)]
    table(out/'windows.csv',windows)
    summary=dict(revision=revision,opposed=len(records),normal=sum(not r['fault'] for r in records),
                 successful=sum(r['completed'] for r in records),faults=len(faults),
                 replay=sum(s['completed'] for s in paired),replay_total=len(paired))
    save(out/'report.json',summary)
    return summary
