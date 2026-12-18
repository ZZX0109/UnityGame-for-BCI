"""Summarise a single contact-check-*.ndjson session. No assumed ground truth."""
from collections import Counter,defaultdict
from pathlib import Path
import json,math,argparse
import numpy as np

def audit(rows):
    sessions=defaultdict(list); radius=0
    for r in rows:
        if r.get('schema')=='bare-check/2':
            radius+=int(bool(r.get('missingRadiusMask')))
        if r.get('schema')!='tracked-training/1': continue
        if not all(k in r for k in ['attempt','fresh','scorePaused','anchorDriftMm','observedAt','step','mode','id','owner','support']):
            raise ValueError('Requires R2 additive fields, do not combine old/new logs')
        sessions[(r['attempt'],r['mode'])].append(r)
    if not sessions: raise ValueError('No R2 trial rows')
    result=[]
    for (attempt,mode),rs in sorted(sessions.items()):
        steps={}; prev={}; seen=set(); reasons=Counter(); drift=[]; gaps=[]; bad=[]; success=False
        cross=recovery=unsupported=0
        for r in rs:
            k=r['step']; obj=r['id']
            if (k,obj) in seen: raise ValueError('Duplicate step/object, split sessions')
            seen.add((k,obj))
            if r.get('success') and not success:
                if r['scorePaused']: bad.append(['score_during_pause',k])
                success=True
            if k not in steps:
                if steps and k<=max_step: raise ValueError('nonmonotone step')
                max_step=k
                if steps and r['scorePaused']:
                    for x in ['receivedMl','cuts','turns','insertMm']:
                        if x in r and r[x]>last.get(x,0)+1e-5: bad.append([x,k])
                steps[k]=r
                last=r
            if r['owner']>=0:
                if r.get('grip')=='Recovering':
                    recovery+=1
                    if r['support']: bad.append(['credit_in_recovery',k])
                elif (int(r['support'])&31).bit_count()<2:
                    unsupported+=1
                drift.append(r['anchorDriftMm'])
            if prev.get(obj,-1)>=0 and r['owner']==-1:
                reasons[r.get('releaseReason') or 'unknown']+=1
            prev[obj]=r['owner']
            if r['fresh']:
                crossed=bool(r.get('crossLeft') or r.get('crossRight'))
                cross+=int(crossed)
                for side in ('left','right'):
                    g=r.get(side+'GapMm',9999)
                    if g<999 and math.isfinite(g) and not r.get('cross'+side.title()):
                        gaps.append(max(0,-g))
        def pct(x): return round(float(np.percentile(x,95)),3) if len(x) else None
        times=[x['observedAt'] for x in steps.values() if x['fresh'] and x['observedAt']>=0]
        if any(t2<t1 for t1,t2 in zip(times,times[1:])): bad.append(['clock_reversal',-1])
        result.append(dict(attempt=attempt,mode=mode,source=rs[0].get('source','unknown'),steps=len(steps),
               paused_steps=sum(bool(s['scorePaused']) for s in steps.values()),task_success=success,
               fresh_interval_p95_ms=pct(np.diff(times)*1000),cross_object_frames=cross,
               unsupported_object_frames=unsupported,recovery_object_frames=recovery,
               p95_held_anchor_mm=pct(drift),max_proxy_overlap_mm=max(gaps,default=None),
               owner_losses=dict(reasons),violations=bad,final={k:last.get(k) for k in
               ('receivedMl','spilledMl','cuts','turns','insertMm','traySpill','trayDrop')}))
    return dict(radius_fallback_hand_rows=radius,trials=result)

if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('log',type=Path)
    a=p.parse_args()
    with a.log.open(encoding='utf-8-sig') as f: out=audit(json.loads(line) for line in f if line.strip())
    print(json.dumps(out,ensure_ascii=False,indent=2,allow_nan=False))
    if any(t['violations'] or t['unsupported_object_frames'] for t in out['trials']): raise SystemExit(2)
