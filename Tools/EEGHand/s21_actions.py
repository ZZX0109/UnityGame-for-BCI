"""Join SDK action ticks to source decisions, never score heartbeat ticks."""
import csv
import json
import sys
from pathlib import Path

root, traces = map(Path, sys.argv[1:])
def obj(p): return json.loads(p.read_text(encoding='utf-8-sig'))
def lines(p):
    with p.open(encoding='utf-8-sig') as f:
        for line in f:
            yield json.loads(line)

rows=[]
for n in (9,10):
    name=f'R{n:02}'
    run=root/f'run{n}'
    meta=obj(run/'export/provenance.json')
    model=obj(run/'fast/manifest.json')['model']
    assert int(meta['run'])==n and meta['subject']=='S02'
    decisions=meta['decisions']
    source=list(lines(run/'fast/pred.jsonl'))
    assert len(source)==len(decisions)==18
    with (run/'experiment/predictions.csv').open() as f:
        actual={r['trial']:r['actual'] for r in csv.DictReader(f)
                if r['model']=='tangent' and r['group']=='historical'}
    with (run/'export/PRED/PourMilk.csv').open() as f:
        expected=list(csv.reader(f))[1:]
    ticks=list(lines(traces/(name+'.ndjson')))
    assert ticks[-1]['termination']=='file_stop'
    unique={t['sdkSeq']:(str(t['sdkSeq']),str(t['sdkMs']),t['intent']) for t in ticks}
    assert list(unique.values())==list(map(tuple,expected))
    assert all(t['source']=='history' and t['nature']=='estimated' and not t['device_authorized'] for t in ticks)
    for i,(d,p) in enumerate(zip(decisions,source)):
        assert d['trial']==p['trial'] and d['command']==p['command']
        assert round(d['available_s']*512)==p['sample']
        start=d['playback_ms']
        stop=decisions[i+1]['playback_ms'] if i+1<len(decisions) else ticks[-1]['t_ms']
        chunk=[t for t in ticks if start<=t['t_ms']<stop and t['EL'] is not None]
        assert chunk[0]['intent']==p['command'] and chunk[0]['sdkMs']==start
        def first(k):
            return next((t['t_ms']-start for t in chunk if t['EL'][k]),None)
        rows.append(dict(run=name,trial=p['trial'],sample=p['sample'],label=actual[p['trial']],
            raw=p['prediction'],command=p['command'],score=p['score'],rejected=p['command']=='REJECT',
            model=model['method'],weights=model['weights_sha256'],source_hash=meta['source_sha256'],
            sdkSeq=chunk[0]['sdkSeq'],demo_ms=start,hand='right',wrist='fixed',heartbeat='100ms',
            display_ms=meta['display_hold_ms'],peak_index_mcp=max(t['elena'][4] for t in chunk),
            **{k+'_ms':first(k) for k in ['contact','grip','lifted','released','dropped']},
            geometry_invalid_ticks=sum(not t['EL']['geometry_valid'] for t in chunk),
            peak_height=max(t['EL']['height_mm'] for t in chunk),end=ticks[-1]['termination']))
    print(name,'received',len(unique),'distinct',len(decisions),'rejected',sum(r['command']=='REJECT' for r in source))
with (traces/'causal.csv').open('w',newline='') as f:
    w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
for r in rows:
    if r['command']=='CLOSE':
        print(r['trial'],r['label'],r['peak_index_mcp'],r['grip_ms'],r['lifted_ms'],r['released_ms'],r['dropped_ms'],r['geometry_invalid_ticks'])
