"""Causal synthetic stress trials. O08 O11 O14 O19. No external clocks."""
import math
import random
import statistics
import time
import tracemalloc
from .common import Domain, Sample, TIMEOUT, HZ, digest, pose, schedule, table
from .experiment import script,run


def percentiles(values):
    if not values:
        return dict(n=0,p50=None,p95=None,maximum=None)
    s=sorted(values)
    return dict(n=len(s),p50=statistics.median(s),p95=s[math.ceil(len(s)*.95)-1],maximum=s[-1])


def network(seed,delay,loss,predict=False,issue=''):
    rng=random.Random(seed)
    events=[]
    for i in range(240):
        src=i*25
        if rng.random()<loss or issue=='gap' and 80<=i<110:
            continue
        extra=rng.randint(0,15) if issue=='jitter' else 60 if issue=='reorder' and i==80 else 0
        if issue=='drift': extra+=i*2
        seq=79 if issue in ('freeze','duplicate') and i==80 else i
        t=1875 if issue=='rollback' and i==80 else src
        events.append((src+delay+extra,Sample(seq,t,src+delay+extra,
            (.05*math.sin(src*.002),0.,0.),pose(.3),'HOLD',True)))
    events.sort(key=lambda a:a[0])
    d=Domain('T')
    d.align('right',1)
    key=d.arm()
    pos=old=0.
    prev=None
    idx=0
    stage=[[],[],[]]
    errors=[]
    first=None
    # 100 Hz acceptance, a separate 40 Hz simulated plant and 60 Hz display.
    pending=[]
    observed=[]
    for tick in sorted(set(schedule(100,7))|set(schedule(40,7))|set(schedule(60,7))):
        ms=tick*1000/HZ
        if tick in range(0,7*HZ,HZ//100) and ms<=6000+delay:
            batch=[]
            while idx<len(events) and events[idx][0]<=ms:
                batch.append(events[idx][1]); idx+=1
            f=d.accept(key,ms,batch)
            if d.last is None and ms>TIMEOUT: d.stop(ms,'no_input')
            if d.terminal:
                first=d.terminal
                break
            if batch and f:
                stage[0].append(ms-f.ms)
                velocity=(f.wrist[0]-prev.wrist[0])/(f.ms-prev.ms) if prev else 0.
                goal=f.wrist[0]+(max(-.004,min(.004,velocity*min(45,ms-f.ms))) if predict else 0.)
                pending.append((ms,goal))
                prev=f
        if tick%(HZ//40)==0 and pending:
            at,cmd=pending[-1]
            pending.clear()
            old,pos=pos,pos+.42*(cmd-pos)
            if abs(pos-old)>1e-10:
                stage[1].append(ms-at)
                observed.append(ms)
                errors.append(abs(pos-.05*math.sin(ms*.002)))
        if tick%(HZ//60)==0 and observed:
            stage[2].append(ms-observed.pop())
    return dict(clock='simulation_ms',seed=seed,delay=delay,loss=loss,predict=predict,issue=issue,
                accepted=d.count,lock=first['reason'] if first else None,first_ms=first['ms'] if first else None,
                input=percentiles(stage[0]),response=percentiles(stage[1]),display=percentiles(stage[2]),
                mae_m=statistics.fmean(errors) if errors else None)


def choose(candidates,gaze,confirmed,operator,obstacle=False,cancel=False,share=0.):
    # candidates are observed object locations. Scoring accepts a separate answer.
    if cancel or obstacle or not confirmed or gaze not in candidates or len(set(candidates.values()))<len(candidates):
        return None
    x=candidates[gaze]
    return operator+max(-.012,min(.012,(x-operator)*min(.5,max(0.,share))))


def stress(out):
    rows=[network(2718,d,l,p) for d in (0,25,100,250,500) for l in (0,.01,.05,.10) for p in (False,True)]
    rows.extend(network(391,25,0,p,f) for f in ('reorder','freeze','rollback','gap','drift','jitter','duplicate') for p in (False,True))
    table(out/'latency.csv',rows)
    matches=[]
    for scenario in ('A','B','ambiguous','moved','obstacle','wrong','takeover','cancel'):
        for share in (0.,.25,.5):
            seen={'A':.04,'B':.14}
            if scenario=='moved': del seen['A']
            if scenario=='ambiguous': seen['A']=seen['B']
            selected='B' if scenario in ('B','wrong') else 'A'
            target='B' if scenario=='B' else 'A'
            command=choose(seen,selected,scenario!='wrong',.06,scenario=='obstacle',
                           scenario=='cancel',0. if scenario=='takeover' else share)
            matches.append(dict(scenario=scenario,share=share,candidate=selected,correct=target==selected,
                operator=.06,command=command,override=scenario=='takeover',wrong_aid=command not in (None,.06) and selected!=target))
    table(out/'choice.csv',matches)
    memory=soak(out,24)
    return dict(queues=len(rows),locked=sum(r['lock'] is not None for r in rows),
                runs=len(memory),choices=len(matches),elapsed_s=memory[-1]['wall_s'])


def soak(out,repeats=240):
    import gc
    start=time.perf_counter()
    memory=[]
    frames=tuple(script())
    signatures={}
    tracemalloc.start()
    for k in range(repeats):
        mode='RTTR'[k%4]
        data=run(frames,mode)
        h=digest(data)
        if signatures.setdefault(mode,h)!=h: raise AssertionError('order')
        timeline=data['frames']
        drift=timeline[-1]['ms']-10*(len(timeline)-1)
        n=len(timeline)
        del timeline,data
        if (k+1)%24==0:gc.collect()
        current,peak=tracemalloc.get_traced_memory()
        memory.append(dict(run=k,mode=mode,wall_s=time.perf_counter()-start,steps=n,missing=550-n,
                           drift_ms=drift,simulated_s=n/100,used_bytes=current,peak_bytes=peak,hash=h))
    tracemalloc.stop()
    table(out/'soak.csv',memory)
    return memory
