"""S06 T05 P04. Recompute data quality and paired outcomes without opening Unity.
Uses RailTrial.End coordinates and thresholds. Retains aborts and failed placements.
"""
from pathlib import Path
import collections
import math
import sys
import json
from .common import require, table, save, ROOT
from .audit import csvrows


def rails(raw,out):
    rows=[]
    pairs=collections.defaultdict(dict)
    for path in sorted(raw.glob('*.csv')):
        data=csvrows(path)
        require(len(data)==264 and all(int(x['tick'])==i and abs(float(x['time_s'])-(i+1)/240)<1e-6
                                      for i,x in enumerate(data)),'rail_clock')
        f,last=data[0],data[-1]
        applied=int(f['compensated'])
        stem=path.stem.rsplit('-',1)[0]
        require(applied not in pairs[stem],'duplicate_switch')
        pairs[stem][applied]=data
        high=False
        dropped=False
        supported=opened=0
        for i,x in enumerate(data):
            support=float(x['table_N'])>.002
            if float(x['y'])-.04>.05 and not support:high=True
            if high and support and i<150:dropped=True
            if 211<=i<218 and support:supported+=1
            if i>=254 and support and max(float(x['thumb_N']),float(x['opposing_N']))<=.002 and abs(float(x['y'])-.04)<.002:opened+=1
        end=math.hypot(float(last['x'])-float(data[95]['x'])-.032,float(last['z'])-float(data[95]['z']))
        rows.append(dict(trial=path.stem,compensated=applied,kind='round' if 'round' in stem else 'box',
            mass_kg=float(f['mass_kg']),mu=float(f['mu']),completed=int(last['passed']),dropped=dropped,
            reached_lift=high,refused=bool(last['abort']) and not high,reason=last['abort'] or None,
            first_abort=next((i for i,x in enumerate(data) if x['abort']),None),
            table_support_samples_211_217=supported,open_samples_254_263=opened,
            peak_penetration_mm=max(float(x['depth_m']) for x in data)*1000,
            slip_mm=1000*max(float(x['slip_m']) for x in data),
            pad_slip_mm=1000*max(float(x['padSlip_m']) for x in data),end_mm=end*1000))
    require(len(rows)==22 and len(pairs)==11,'incomplete_matrix')
    changes=[]
    for name,p in pairs.items():
        a,b=p[0],p[1]
        require(all(a[0][k]==b[0][k] for k in ('mass_kg','mu','width_m','dx_m','dz_m')),'unmatched')
        before,after=[next(r for r in rows if r['trial'].rsplit('-',1)[0]==name and r['compensated']==i)
                      for i in (0,1)]
        changes.append(dict(trial=name,baseline=before['completed'],candidate=after['completed'],
            recovered=not before['completed'] and bool(after['completed']),
            regressed=bool(before['completed']) and not after['completed'],
            first_changed_tick=next((i for i,(u,v) in enumerate(zip(a,b)) if
                any(u[k]!=v[k] for k in ('x','y','z','qx','qy','qz','qw','abort','release'))),None),
            pad_slip_change_mm=after['pad_slip_mm']-before['pad_slip_mm'],
            end_change_mm=after['end_mm']-before['end_mm']))
    table(out/'rail-results.csv',rows)
    table(out/'rail-differences.csv',changes)
    return dict(rails=len(rows),completed=sum(x['completed'] for x in rows),dropped=sum(x['dropped'] for x in rows),
                recovered=sum(x['recovered'] for x in changes),regressed=sum(x['regressed'] for x in changes))


def release(root,out):
    require(not out.is_relative_to(ROOT) and not out.exists(),'external_only')
    out.mkdir(parents=True)
    report=rails(root/'newrails',out)
    tests=[]
    for case,n in [('cylinder-nine',4),('cylinder-compare',6),('cylProbe-sweep',6),('cyl30-sweep',30)]:
        data=csvrows(root/case/'matrix.csv')
        require(len(data)==n,'incomplete_sweep')
        require(len({(r['hand'],r['diameter'],r['repeat']) for r in data})==n,'duplicates')
        for r in data:
            ok=r['success'].lower()=='true'
            require(not ok or r['result']=='Placed' and r['observedLift']=='True'
                    and r['interrupted'].lower()=='false' and r['ikRejected']=='False','unverified_lift')
            tests.append(dict(condition=case,**{k:v for k,v in r.items() if k!='folder'}))
        report[case]=dict(started=n,completed=sum(x['success'].lower()=='true' for x in data),
                          peak_p95_ms=max(float(x['p95CoreMs']) for x in data if x['p95CoreMs']))
    table(out/'cylinder-results.csv',tests)
    save(out/'native-summary.json',report)
    print(json.dumps(report))


if __name__=='__main__':
    release(Path(sys.argv[1]).resolve(),Path(sys.argv[2]).resolve())
