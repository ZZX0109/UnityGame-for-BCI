"""Evaluation with independent video labels. One file per session and build."""
import math
import argparse, csv, json
from pathlib import Path
import numpy as np

def supported(row, holder):
    if row['scorePaused'] or row['owner'] not in (0,1) or (row['support'] & 31).bit_count()<2:
        return False
    if holder==2:
        if 'secondHolder' not in row:
            raise ValueError('two-hand labels need R2 secondHolder')
        return {row['owner'],row['secondHolder']}=={0,1} and bool(row['leftPairs'] and row['rightPairs'])
    return row['owner']==holder


def latency(index, a, m, i, start, end, accept):
    points=[index.get((a,m,k,i)) for k in range(start,end+1)]
    if not points or any(r is None or r['observedAt']<0 or not math.isfinite(r['observedAt']) for r in points):
        raise ValueError('missing step or clock')
    if any(y['observedAt']<x['observedAt'] for x,y in zip(points,points[1:])):
        raise ValueError('clock reversal')
    t=next((r['observedAt'] for r in points if accept(r)),None)
    return None if t is None else round((t-points[0]['observedAt'])*1000,2)

def score(rows,labels):
    index={}
    for r in rows:
        if r.get('schema')!='tracked-training/1': continue
        key=(r['attempt'],r['mode'],r['step'],r['id'])
        if key in index: raise ValueError('duplicate log key')
        index[key]=r
    counts={'tp':0,'fp':0,'tn':0,'fn':0,'uncertain':0,'loss_during_hold':0,'recovery_during_hold':0}
    waits=[]; releases=[]; seen=set()
    for l in labels:
        a,m,s,i,h,y=[int(l[k]) for k in ('attempt','mode','step','id','holder','held')]
        key=(a,m,s,i)
        if key not in index or key in seen: raise ValueError('unmatched or duplicated key '+str(key))
        seen.add(key)
        if y==-1: counts['uncertain']+=1;continue
        if y not in [0,1] or (y==1 and h not in (0,1,2)) or (y==0 and h!=-1): raise ValueError('bad label')
        r=index[key]
        if h==2 and m!=4: raise ValueError('two holders only for tray')
        positive=r['owner']>=0 and (int(r['support'])&31).bit_count()>=2 and not r['scorePaused']
        correct_side=supported(r,h)
        if y:
            if r['owner']<0: counts['loss_during_hold']+=1
            if r.get('grip')=='Recovering':counts['recovery_during_hold']+=1
            if positive and correct_side:counts['tp']+=1
            else:
                counts['fn']+=1
                if positive: counts['fp']+=1
        else:
            counts['fp' if positive else 'tn']+=1
        onset=l.get('visible_contact_step','').strip()
        if onset:
            if y!=1 or not 0<=int(onset)<=s:raise ValueError('bad acquisition interval')
            waits.append(latency(index,a,m,i,int(onset),s,lambda v:supported(v,h)))
        release=l.get('visible_release_step','').strip()
        if release:
            if y or not 0<=int(release)<=s: raise ValueError('bad release interval')
            before=index.get((a,m,int(release)-1,i))
            if not before or before['owner'] not in (0,1):
                raise ValueError('active release must follow a held sample')
            # Only the first unbind transition counts. A later fresh frame
            # cannot reclassify a slip or lost tracking as intentional.
            changed=next((k for k in range(int(release),s+1)
                          if index.get((a,m,k,i),{}).get('owner')!=before['owner']),None)
            # Modes 0-2 explicitly classify opening. Pen/tray currently only
            # provide the independent video label and the unbind transition.
            accepted_reasons=('opened',) if m in (0,1,2) else (None,'','opened')
            releases.append(latency(index,a,m,i,int(release),s,
                lambda v:v['step']==changed and v['owner']==-1 and v.get('secondHolder',-1)==-1 and
                v['fresh'] and not v.get('stale',False) and
                v['trackedLeft' if before['owner']==0 else 'trackedRight'] and
                (before.get('secondHolder',-1)<0 or v['trackedLeft'] and v['trackedRight']) and
                v.get('releaseReason') in accepted_reasons and
                not v['scorePaused']))
    if not seen: raise ValueError('no annotations')
    tp,fp,fn=(counts[k] for k in ('tp','fp','fn'))
    def ratio(x,n):return x/n if n else None
    ok=[x for x in waits if x is not None]
    released=[x for x in releases if x is not None]
    return dict(release_n=len(released),missed_releases=releases.count(None),
                release_p95_ms=float(np.percentile(released,95)) if released else None,
                counts=counts,precision=ratio(tp,tp+fp),recall=ratio(tp,tp+fn),
                f1=ratio(2*tp,2*tp+fp+fn),latency_n=len(ok),missed_acquisitions=waits.count(None),
                acquire_p95_ms=float(np.percentile(ok,95)) if ok else None)
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('log',type=Path);p.add_argument('labels',type=Path)
    a=p.parse_args()
    with a.log.open(encoding='utf-8-sig') as stream,a.labels.open(encoding='utf-8-sig') as labeled:
        print(json.dumps(score((json.loads(l) for l in stream if l.strip()),csv.DictReader(labeled)),indent=2))
