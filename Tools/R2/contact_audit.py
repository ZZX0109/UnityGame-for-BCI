"""Aggregate full-frame proxy series and compare both runs without discarding denials."""
from pathlib import Path
import csv,json,itertools,sys,statistics
root=Path(sys.argv[1])
def longest(rows):
    return max([sum(1 for _ in g) for k,g in itertools.groupby(rows) if k] or [0])
def collect(p):
    out=[]
    for f in sorted(p.glob("[0-3]_*.sync.ndjson")):
        rows=[json.loads(l) for l in f.open(encoding='utf-8-sig')]
        assert len(rows)==300 and all(y['seq']==x['seq']+1 for x,y in zip(rows,rows[1:]))
        for hand in ('EL','G','RH'):
            a=[r[hand] for r in rows]
            data=dict(name=f.name.partition('.')[0],hand=hand,frames=len(a),start_x_mm=a[0]['wrist_m']['x']*1000)
            for key in ('contact','palm_support','side_wrap','grip','lifted','released','dropped'):
                data[key]=next((i for i,x in enumerate(a) if x[key]),None)
                data[key+'_ticks']=sum(x[key] for x in a)
            data.update(first_invalid=next((i for i,x in enumerate(a) if not x['geometry_valid']),None),
                        bad=sum(not x['geometry_valid'] for x in a),peak_mm=max(x['height_mm'] for x in a),
                        travel_mm=max(x['object_m']['y']*1000 for x in a),end=a[-1]['physical_state'])
            for key in ('planned_mm','solved_mm','integrated_mm'):
                depths=[max(0,-min(x[key])) for x in a]
                data[key]=max(depths)
                data[key+'_duration_ms']=25*longest(x>.025 for x in depths)
                data[key+'_detach_mm']=max((v for v,x in zip(depths,a) if x['released'] or x['dropped']),default=None)
            out.append(data)
    assert len(out)==36
    with (p/'contact_stats.csv').open('w',newline='') as f:
        w=csv.DictWriter(f,out[0]);w.writeheader();w.writerows(out)
    for mode in '23':
        for hand in ('EL','G','RH'):
            r=[x for x in out if x['name'][0]==mode and x['hand']==hand]
            print(p.name,mode,hand,'lifted',sum(x['lifted'] is not None for x in r),'bad',sum(x['bad'] for x in r),'worst mm',round(max(x['integrated_mm'] for x in r),4))
    c=list(csv.DictReader((p/'causal.csv').open()))
    assert len(c)==len(set(x['trial'] for x in c))==36
    for name in ['R09','R10']:
        rr=[x for x in c if x['run']==name]
        assert len(rr)==18 and all(int(x['sample'])<int(y['sample']) for x,y in zip(rr,rr[1:]))
        seq=[json.loads(l)['seq'] for l in (p/(name+'.ndjson')).open(encoding='utf-8-sig')]
        assert all(y==x+1 for x,y in zip(seq,seq[1:]))
    cl=[x for x in c if x['command']=='CLOSE']
    print('CLOSE',len(cl),'grip',sum(bool(x['grip_ms']) for x in cl),'lift',sum(bool(x['lifted_ms']) for x in cl),'geometry issues in CLOSE',sum(int(x['geometry_invalid_ticks']) for x in cl))
    return [tuple(x[k] for k in ['trial','sample','label','raw','score','command','source_hash','sdkSeq']) for x in c]
ref=collect(root/'preSweep')
for name in sys.argv[2:]:
    assert collect(root/name)==ref
