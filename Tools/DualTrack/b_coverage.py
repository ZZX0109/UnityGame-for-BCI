"""B5 coverage and attribution. Do not distribute individual results (O08/09/14)."""
import sys
import math
from pathlib import Path
from .common import ROOT, require, table, save

def spans(rows):
    result=[]
    for t,v in rows:
        if not math.isfinite(t) or t<0 or v not in range(8):continue
        if result and 0<t-result[-1][1]<=70:result[-1][1]=t
        else:result.append([t,t])
    return result


def evaluate(samples,release,task,scene,app):
    from temporal import monitored, confirmed
    from unlock import trial
    intervals=spans(samples)
    events=monitored(samples,pickup=release==310)
    validated=list(confirmed(samples))
    longest=max((b[0]-a[0] for a,b in zip(samples,samples[1:])),default=None)
    last=max((t for t,v in validated if v>=0),default=None)
    first=next((t for t,v in validated if v==2),None)
    invalid=next((step for step,event in events.items() if event=='invalid'),None)
    required=(release-100)*20
    gap=max(0,required-(last if last is not None else 0))
    eligible=bool(intervals and intervals[0][0]<=270 and intervals[0][1]>=required)
    res=trial(scene,task=task,signals=events,approach=app,
              stream_id="GRABMyo decisions + preset pads and UI release",brake=True,
              regrasp=True,track_axis=True,ramp=True,relief=True)
    ok=res['times']['accepted'] is not None
    rejected=any(v<0 for t,v in samples if t<=required)
    cause=('rejected' if rejected else 'missing_input' if not eligible else 'rejected' if first is None or invalid is not None
           else 'completed' if not res['reason'] else 'contact_failure' if ok else 'control_failure')
    return dict(task=task,release_tick=release,action_ms=release*20,signal_start_ms=2000,
        required_signal_ms=required,feature_start_ms=samples[0][0] if samples else None,
        feature_end_ms=samples[-1][0] if samples else None,valid_intervals_ms=intervals,
        max_sample_interval_ms=longest,last_valid_ms=last,missing_ms=gap,
        last_event_ms=max(events)*20 if events else None,eligible=eligible,
        confirm_ms=200,first_close_ms=first,invalid_tick=invalid,
        decoded=first is not None,authorized='close' in events.values(),held=ok,
        completed=not res['reason'],result=res['reason'] or 'completed',stage=res['stage'],
        attribution=cause,elapsed_ms=20*(res['steps']-1))


def run(source,out):
    from collections import Counter
    import json
    sys.path.insert(0,str(ROOT/'Tools/R6'))
    from temporal import licensed_events
    from unlock import scenario
    from transfer import measure
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    scene=scenario(71004)
    app=measure(scene,'trim')
    rows=[]
    for cal in (False,True):
        for pid in range(2,7):
            for rest in (False,True):
                sig=licensed_events(source,pid,cal,rest)
                def duration(day,subject,gesture):
                    hea=source/f'session{day}_participant{subject}_gesture{gesture}_trial1.hea'
                    h=hea.read_text().splitlines()[0].split()
                    return 1000*int(h[3])/float(h[2])
                for task,release in [('X05',310),('X05',414),('X05_key_unlock',414)]:
                    rows.append(dict(person=pid,rest=rest,calibrated=cal,
                        raw_start_ms=0,raw_end_exclusive_ms=duration(2,pid,17 if rest else 16),
                        raw_gap_ms=max(0,(release-100)*20-duration(2,pid,17 if rest else 16)),
                        train_session=1,train_windows_ms=[[0,duration(1,pid if cal else 1,g)] for g in (16,17)],
                        **evaluate(sig,release,task,scene,app)))
    table(out/'coverage.csv',rows)
    table(out/'qualified.csv',[r for r in rows if r['eligible']])
    archive=json.loads((ROOT/'Docs/R6/R61/followup/recorded.json').read_text())
    def key(r):return tuple(r[k] for k in ('person','rest','calibrated','task','release_tick'))
    old={key(r):r for r in archive['rows']}
    changes=[key(r) for r in rows if old[key(r)]['result']!=r['result']]
    summaries=[]
    for g in archive['groups']:
        matched=[r for r in rows if all(r[k]==g[k] for k in ('rest','calibrated','task','release_tick'))]
        eligible=[r for r in matched if r['eligible']]
        summaries.append(dict(**g,qualified=len(eligible),current=sum(r['completed'] for r in matched),
            qualified_rate=sum(r['completed'] for r in eligible)/len(eligible) if eligible else None,
            attribution=dict(Counter(r['attribution'] for r in matched))))
    save(out/'summary.json',dict(changes=changes,groups=summaries))
    cases=[]
    for task in ('X05','X05_key_unlock'):
        for problem in ('complete','one_tick_short','hold_gap','before_open','reversal','rest','conflict'):
            data=[(t,2) for t in range(200,6251,50)]+[(6280,2)]
            if problem=='one_tick_short':data=data[:-1]+[(6260,2)]
            if problem=='hold_gap':data=[(t,v) for t,v in data if t!=2700]
            if problem=='before_open':data=[(t,v) for t,v in data if t<6100]
            if problem=='reversal':data=[(t,1 if t>=5500 else v) for t,v in data]
            if problem=='rest':data=[(t,0) for t,v in data]
            if problem=='conflict':data=[(t,-1 if t==2700 else v) for t,v in data]
            cases.append(dict(problem=problem,**evaluate(data,414,task,scene,app)))
    table(out/'synthetic.csv',cases)
    print('coverage',len(rows),'differences',len(changes),'synthetic',len(cases))
    require(len(rows)==60 and not changes,'historical_drift')
    require(all(r['completed'] for r in cases if r['problem']=='complete'),'positive')
    require(not any(r['completed'] and r['problem'] in ('hold_gap','before_open','reversal','rest','conflict') for r in cases),'false_success')


if __name__=='__main__':
    run(Path(sys.argv[1]),Path(sys.argv[2]))
