"""Summarise a single contact-check-*.ndjson session. No assumed ground truth."""
from collections import Counter,defaultdict
from pathlib import Path
import json,math,argparse
import numpy as np

def performance(frames):
    if not frames:
        return None
    if any(b['frame'] <= a['frame'] for a,b in zip(frames,frames[1:])):
        raise ValueError('duplicate or reversed performance frame')
    if any(not math.isfinite(r['wallMs']) or r['wallMs'] <= 0 or
           r['contactTicks'] < 0 or r['gcCollections'] < 0 for r in frames):
        raise ValueError('invalid performance counters')
    out=dict(frames=len(frames),observed_fps=1000*len(frames)/sum(r['wallMs'] for r in frames),
             gc_gen0=sum(r['gcCollections'] for r in frames),
             contact_ticks=sum(r['contactTicks'] for r in frames))
    for field in ('wallMs','cpuMs','gpuMs','contactMs'):
        values=[r[field] for r in frames if math.isfinite(r[field]) and r[field]>0
                and (field!='contactMs' or r['contactTicks']>0)]
        out[field]={'n':len(values),'p95':float(np.percentile(values,95)) if values else None}
    return out


def paused_pour_support(rows):
    """Count fixed steps by observed cup/jug support, independent of flow credit."""
    fields=('trackedLeft','trackedRight','stale','grip','crossLeft','crossRight',
            'leftPairs','rightPairs','left','right')
    buckets=dict(neither=0,cup_only=0,jug_only=0,both=0,unobserved=0)
    masks={}
    for r in rows:
        if not r['scorePaused'] or r['id'] not in (601,602):
            continue
        if any(r.get(k) is None for k in fields):
            return None
        pair=masks.setdefault(r['step'],{})
        hand=0 if r['id']==601 else 1
        side=('left','right')[hand]
        if not r['fresh'] or r['stale']:
            pair[hand]=None
        else:
            pair[hand]=(r['owner']==hand and r['tracked'+side.title()] and r['grip']=='Held'
                        and not r['cross'+side.title()] and r[side+'Pairs']>0
                        and (r['support'] & r[side] & 31).bit_count()>=2)
    for pair in masks.values():
        if len(pair)!=2 or None in pair.values():
            buckets['unobserved']+=1
        else:
            buckets[('neither','cup_only','jug_only','both')[int(pair[0])+2*int(pair[1])]]+=1
    return buckets


def longest_overlap_ms(keys,steps):
    duration=longest=0.
    previous=None
    for k in sorted(keys):
        dt=steps[k].get('physicsDt')
        if dt is None or not math.isfinite(dt) or dt<=0:
            return None
        duration=(duration if k-1==previous else 0)+dt*1000
        longest=max(duration,longest)
        previous=k
    return longest


def knife_evidence(training,solves,skins):
    """Keep incoming, solved and visible distances separate. Never infer a
    rendered pose from a physics step, including when it is the latest step."""
    by_step={r['step']:r for r in training if r['id']==605}
    samples={}
    for obs in solves:
        k=obs['step']
        row=by_step.get(k)
        if (row is None or k in samples or not row['fresh'] or row.get('stale') or
            row['owner']<0 or not row.get('trackedRight') or
            any(obs[key]!=row[key] for key in ('epoch','id','rightSequence')) or
            not math.isfinite(obs['afterMm']) or
            not math.isclose(obs['beforeMm'],row['rightGapMm'],rel_tol=0,abs_tol=.0001)):
            raise ValueError('invalid or unmatched knife solve')
        samples[k]=obs
    def summarize(data,field):
        if not data:return None
        worst=min(data,key=lambda r:r[field])
        return dict(min_mm=worst[field],step=worst['step'],below_minus_4_5_mm=sum(r[field]<-4.5 for r in data))
    visible=[]
    for r in skins:
        if (r['hand'] not in (0,1) or r['id']!=605 or r['vertices']<=0 or
            not all(math.isfinite(r[k]) for k in ('handleMm','bladeMm'))):
            raise ValueError('invalid knife display sample')
        row=by_step.get(r['lastPhysicsStep'])
        side='rightSequence' if r['hand'] else 'leftSequence'
        matched=bool(row and r['sequence']>=0 and row['fresh'] and not row.get('stale')
                     and row.get('trackedRight' if r['hand'] else 'trackedLeft')
                     and r['sequence']==row[side] and r['epoch']==row['epoch']
                     and r['dynamicSequence']==row['dynamicSequence'])
        visible.append(dict(frame=r['frame'],hand=r['hand'],handle_mm=r['handleMm'],blade_mm=r['bladeMm'],
                            same_sample_step=r['lastPhysicsStep'] if matched else None))
    return dict(paired_steps=len(samples),incoming=summarize(solves,'beforeMm'),
                solved=summarize(solves,'afterMm'),visible_vertices=visible)


def audit(rows):
    timings=[]
    solves=defaultdict(list)
    skins=defaultdict(list)
    sessions=defaultdict(list); radius=0
    for r in rows:
        if r.get('schema')=='tracked-knife/1':
            solves[r['attempt']].append(r)
            continue
        if r.get('schema')=='knife-skin/1':
            skins[r['attempt']].append(r)
            continue
        if r.get('schema')=='training-perf/1':
            timings.append(r)
            continue
        if r.get('schema')=='bare-check/2':
            radius+=int(bool(r.get('missingRadiusMask')))
        if r.get('schema')!='tracked-training/1': continue
        if not all(k in r for k in ['attempt','fresh','scorePaused','anchorDriftMm','observedAt','step','mode','id','owner','support']):
            raise ValueError('Requires R2 additive fields, do not combine old/new logs')
        sessions[(r['attempt'],r['mode'])].append(r)
    if not sessions: raise ValueError('No R2 trial rows')
    if any((attempt,1) not in sessions for attempt in set(solves)|set(skins)):
        raise ValueError('orphaned knife evidence')
    result=[]
    for (attempt,mode),rs in sorted(sessions.items()):
        steps={}; prev={}; seen=set(); reasons=Counter(); drift=[]; gaps=[]; bad=[]; success=False
        cross=recovery=unsupported=0
        overlap_steps=set()
        by_pair=defaultdict(dict)
        blocked_steps=set()
        measured_steps=set()
        stream_steps=set()
        stream_measured=0
        interrupted_steps=0
        tracked_pour=mode==0 and all('trackedLeft' in r and 'trackedRight' in r for r in rs)
        for r in rs:
            k=r['step']; obj=r['id']
            if (k,obj) in seen: raise ValueError('Duplicate step/object, split sessions')
            seen.add((k,obj))
            if mode==0 and 'oppositeHandBlocked' in r:
                measured_steps.add(k)
                if r['oppositeHandBlocked']:
                    blocked_steps.add(k)
                    if not r['scorePaused'] or r.get('flowing'):
                        bad.append(['opposite_hand_during_pour',k,obj])
            if mode==0 and 'streamBlocked' in r:
                stream_measured+=1
                if r['streamBlocked']:
                    stream_steps.add(k)
                    if not r['scorePaused'] or r.get('flowing'):
                        bad.append(['stream_occluded_during_pour',k,obj])
            if tracked_pour and not success and k not in steps:
                # One Dynamic hand can remain fresh after the other one is lost.
                # Ignore pre-grasp setup and completed trials.
                missing=not (r['trackedLeft'] and r['trackedRight'])
                started=(r.get('flowing') or r.get('receivedMl',0)>0 or r.get('spilledMl',0)>0 or
                         (steps and last.get('flowing')))
                if missing and started:
                    interrupted_steps+=1
                    if r.get('flowing') or not r['scorePaused']:
                        bad.append(['activity_on_missing_hand',k])
            if r.get('success') and not success:
                if interrupted_steps:
                    bad.append(['score_after_hand_loss',k])
                if r['scorePaused']: bad.append(['score_during_pause',k])
                success=True
            if k not in steps:
                if steps and k<=max_step: raise ValueError('nonmonotone step')
                max_step=k
                if steps and r['scorePaused']:
                    for x in ['receivedMl','spilledMl','validFlowSeconds','cuts','turns','insertMm']:
                        if x in r and r[x]>last.get(x,0)+1e-5: bad.append([x,k])
                steps[k]=r
                last=r
            elif any(steps[k].get(field)!=r.get(field) for field in
                     ('observedAt','dynamicAt','dynamicSequence','fresh','stale','scorePaused')):
                bad.append(['inconsistent_step_clock',k,obj])
            if tracked_pour and steps[k] is not r and any(steps[k].get(field)!=r.get(field) for field in
                    ('trackedLeft','trackedRight','flowing','receivedMl','spilledMl','success')):
                bad.append(['inconsistent_pour_state',k,obj])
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
                        if g<0:
                            overlap_steps.add(k)
                            if r.get('tracked'+side.title(),True):
                                by_pair[obj,side][k]=(-g,r)
        def pct(x): return round(float(np.percentile(x,95)),3) if len(x) else None
        times=[x['observedAt'] for x in steps.values() if x['fresh'] and x['observedAt']>=0]
        if any(t2<t1 for t1,t2 in zip(times,times[1:])): bad.append(['clock_reversal',-1])
        # Dynamic is the Unity XR callback, not a headset capture clock.
        # Count a repeated observation as older, never as a new sensor frame.
        ages=[]
        previous_stamp=None
        stale_steps=0 if all('stale' in s for s in steps.values()) else None
        for s in steps.values():
            if s.get('stale'):
                if stale_steps is not None: stale_steps+=1
                if not s['scorePaused'] or s.get('flowing'):
                    bad.append(['activity_on_stale_tracking',s['step']])
            stamp=s.get('dynamicAt',-1)
            if stamp==-1: continue
            age=s['observedAt']-stamp
            if not math.isfinite(age) or age<0 or stamp<0:
                bad.append(['invalid_dynamic_clock',s['step']])
            elif previous_stamp is not None and stamp<previous_stamp:
                bad.append(['dynamic_clock_reversed',s['step']])
            elif s['observedAt']>=stamp+.045 and not s.get('stale'):
                bad.append(['unmarked_old_tracking',s['step']])
            elif stamp!=previous_stamp and s['fresh'] and not s.get('stale'):
                ages.append(age*1000)
            previous_stamp=stamp
        fresh=[s for s in steps.values() if s['fresh']]
        loss={side:sum(not r['tracked'+side] for r in fresh) / len(fresh)
              if fresh and all('tracked'+side in r for r in fresh) else None for side in ('Left','Right')}
        longest=longest_overlap_ms(overlap_steps,steps)
        # A grip on one object can hide the other hand's brief excursion.
        # Record a per-pair peak without treating proxy gaps as mesh crossings.
        pairs=[]
        for (obj,side),samples in sorted(by_pair.items()):
            peak=max(samples,key=lambda k:samples[k][0])
            depth,row=samples[peak]
            digits=row.get(side+'DigitMm')
            per_digit=[round(d,4) if math.isfinite(d) and d<999 else None for d in digits] if digits else None
            pairs.append(dict(id=obj,side=side,steps=len(samples),first_step=min(samples),
                              peak_digit_gaps_mm=per_digit,peak_anchor_drift_mm=row['anchorDriftMm'],
                              longest_ms=longest_overlap_ms(samples,steps),peak_mm=depth,
                              peak_step=peak,peak_owner=row['owner'],peak_grip=row.get('grip'),
                              peak_support=row['support']))
        knife=knife_evidence(rs,solves[attempt],skins[attempt]) if mode==1 else None
        result.append(dict(knife=knife,fresh_step_loss_fraction=loss,overlap_steps=len(overlap_steps),
               proxy_overlaps=pairs,longest_any_proxy_overlap_ms=longest,attempt=attempt,mode=mode,source=rs[0].get('source','unknown'),steps=len(steps),
               stale_steps=stale_steps,dynamic_to_fixed_ms_p95=pct(ages),dynamic_to_fixed_n=len(ages),
               paused_pour_support=paused_pour_support(rs) if tracked_pour else None,
               missing_hand_pour_steps=interrupted_steps if tracked_pour else None,
               stream_blocked_steps=len(stream_steps) if stream_measured==len(rs) else None,
               opposite_hand_blocked_steps=len(blocked_steps) if len(measured_steps)==len(steps) else None,
               paused_steps=sum(bool(s['scorePaused']) for s in steps.values()),task_success=success,
               fresh_interval_p95_ms=pct(np.diff(times)*1000),cross_object_frames=cross,
               unsupported_object_frames=unsupported,recovery_object_frames=recovery,
               p95_held_anchor_mm=pct(drift),max_proxy_overlap_mm=max(gaps,default=None),
               owner_losses=dict(reasons),violations=bad,final={k:last.get(k) for k in
               ('receivedMl','spilledMl','cuts','turns','insertMm','traySpill','trayDrop')}))
    return dict(radius_fallback_hand_rows=radius,trials=result,performance=performance(timings))

if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('log',type=Path)
    a=p.parse_args()
    with a.log.open(encoding='utf-8-sig') as f: out=audit(json.loads(line) for line in f if line.strip())
    print(json.dumps(out,ensure_ascii=False,indent=2,allow_nan=False))
    if any(t['violations'] or t['unsupported_object_frames'] for t in out['trials']): raise SystemExit(2)
