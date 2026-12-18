"""Aggregate R2 simulation exports. A batch test is not an operator trial."""
import json
import sys
from pathlib import Path
from audit_task import audit


def details(mode,rows):
    """Derived fixed-step observations only. Positions in metres, rotations XYZW."""
    import numpy as np
    frames={}
    for row in rows:
        frames.setdefault(row['step'],{})[row['id']]=row
    target=(602,605,607,608,610)[mode]
    samples=[f[target] for f in frames.values()]
    def point(row):
        return np.array([row['position'][k] for k in 'xyz'])
    def first(flag):
        return next((r['step'] for r in samples if r[flag]),None)
    def entries(predicate):
        flags=[predicate(r) for r in samples]
        return [r['step'] for i,r in enumerate(samples) if flags[i] and (i==0 or not flags[i-1])]
    def both(frame):
        return all(frame[obj]['owner']==hand and frame[obj]['support'].bit_count()>=2
                   for hand,obj in enumerate(((601,602),(603,605),(606,607),(609,608))[mode]))
    info=dict(first_success_step=first('success'))
    if mode<4:
        info['two_support_steps']=sum(both(f) for f in frames.values())
    if mode==0:
        info.update(flow_start=first('flowing'),
                    first_score_angle_deg=next((r['tiltDeg'] for r in samples if r['success']),None),
                    return_steps=[
            b['step'] for a,b in zip(samples,samples[1:]) if a['tiltDeg']>=55>b['tiltDeg']])
    elif mode==1:
        strokes=[]
        start=None
        for r in samples:
            if r['sliceReady'] and start is None:
                start=r['step']
            if not r['sliceReady'] and start is not None:
                if r['cuts']>len(strokes):
                    end=r['step']
                    span=[f for k,f in frames.items() if start<=k<=end]
                    origin=point(span[0][603])
                    strokes.append(dict(start=start,end=end,both=all(both(f) for f in span),
                        min_left_tool_gap_mm=min(f[605]['leftGapMm'] for f in span),
                        potato_shift_mm=1000*max(np.linalg.norm(point(f[603])-origin) for f in span)))
                start=None
        info.update(strokes=strokes)
    elif mode==2:
        increments=np.diff([r['turns'] for r in samples])*360
        info.update(regrips=max(0,len(entries(lambda r:r['owner']==1))-1),
                    unlock_step=first('unlocked'),max_axis_mm=max(r['axisErrorMm'] for r in samples),
                    credited_delta_deg_range=[float(increments.min()),float(increments.max())] if increments.size else None)
    elif mode==3:
        depth=max(samples,key=lambda r:r['insertMm'])
        info.update(peak_mm=depth['insertMm'],axis_at_peak_mm=depth['axisErrorMm'],
                    blocked_steps=sum(r['insertionBlocked'] for r in samples),
                    depth_reentries=max(0,len(entries(lambda r:r['insertMm']>0))-1),
                    last_status=samples[-1]['status'])
    else:
        relative=[]
        for f in frames.values():
            tray=f[610]
            q=tray['orientation']
            u=-np.array([q[k] for k in 'xyz'])
            v=point(f[611])-point(tray)
            relative.append(v+2*np.cross(u,np.cross(u,v)+q['w']*v))
        info.update(cup_relative_travel_mm=1000*max(np.linalg.norm(x-relative[0]) for x in relative),
                    dropped=any(r['trayDrop'] for r in samples),tilted=any(r['traySpill'] for r in samples),
                    support_s=[sum(r['physicsDt'] for r in samples if h in (r['owner'],r['secondHolder'])
                                   and r[k]) for h,k in enumerate(('leftPairs','rightPairs'))],
                    longest_steady_s=max(r['steadySteps']*r['physicsDt'] for r in samples))
    return info


def inspect(path):
    with path.open(encoding='utf-8-sig') as stream:
        rows = [json.loads(line) for line in stream if line.strip()]
    if not rows:
        return None
    trials = audit(rows)['trials']
    if len(trials) != 1 or trials[0]['source'] != 'Unity/batch-simulation':
        raise ValueError(f'expected one Unity simulation per file: {path}')
    trial = trials[0]
    edges = []
    prev = None
    for r in rows:
        if r['mode'] == 4 and r['owner'] != -1:
            if {r['owner'], r['secondHolder']} != {0, 1} or not (r['leftPairs'] and r['rightPairs']):
                trial['violations'].append(['one_sided_tray', r['step']])
        if r['owner'] >= 0 and r['grip'] != 'Recovering':
            if not r['leftPairs' if r['owner'] == 0 else 'rightPairs']:
                trial['violations'].append(['missing_confirmed_pair', r['step']])
        if prev and prev['step'] == r['step']:
            continue
        if r['mode'] == 0 and r['success'] and (r['flowing'] or r['tiltDeg'] >= 55):
            trial['violations'].append(['unfinished_return', r['step']])
        if prev:
            for key in ('flowing', 'sliceReady', 'cuts', 'unlocked', 'success'):
                if r[key] != prev[key]:
                    edges.append([r['step'], key, r[key]])
        prev = r
    trial.update(events=edges, max_tilt_deg=max(r['tiltDeg'] for r in rows),
                 max_steady_steps=max(r['steadySteps'] for r in rows),
                 max_rise_mm=max(r['riseMm'] for r in rows),
                 last_axis_error_mm=prev['axisErrorMm'], flow_s=prev['validFlowSeconds'])
    trial['motion']=details(rows[0]['mode'],rows)
    return trial


if __name__ == '__main__':
    out = {p.stem: t for p in sorted(Path(sys.argv[1]).glob('*.ndjson')) if (t := inspect(p))}
    if not out:
        raise SystemExit('No simulation evidence')
    print(json.dumps(out, ensure_ascii=False, indent=2, allow_nan=False))
    if any(t['violations'] or t['unsupported_object_frames'] for t in out.values()):
        raise SystemExit(2)
