"""Create per-scenario, per-target and paired summaries without extrapolating to real devices."""
import os
import argparse
import collections
import csv
import json
from pathlib import Path
import statistics
import subprocess

T = Path(__file__).resolve().parent
D = T.parents[1]/'Docs/R5Rehab12'


def write_table(path, rows):
    with path.open('w', encoding='utf-8', newline='') as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator='\n')
        writer.writeheader()
        writer.writerows(rows)


def search_records(case):
    targets = {}
    for f in case['frames']:
        d = f['data']
        key = d['target']
        if key is None:
            continue
        t = targets.setdefault(key, dict(case=case['label'], target=key, bodyDeg=None,
            screenDeg=None, fixMs=None, touchAfterFixMs=None, result='unsampled'))
        m = d['metrics']
        if not d['valid']:
            t['result'] = 'excluded'
        if f['key']=='cover':
            t['result'] = 'occluded'
        if m.get('bodyDeg') is not None:
            t.update(bodyDeg=m['bodyDeg'], screenDeg=m['screenDeg'])
            if t['result']=='unsampled':
                t['result']='visible_unselected' if abs(m['screenDeg'])<=45 else 'out_of_view'
        if m.get('firstFixMs') is not None:
            t.update(fixMs=m['firstFixMs'],result='fixated')
        if m.get('fixToTouchMs') is not None:
            t.update(touchAfterFixMs=m['fixToTouchMs'],result='completed')
    return list(targets.values())


def generate(out):
    out.mkdir(parents=True,exist_ok=True)
    data=json.loads(subprocess.check_output([os.environ.get('NEURALIFE_DOTNET8','dotnet'),T/'bin/Debug/net8.0/R5.dll','scenarios']))
    trials=[]
    search=[]
    errors=[]
    for item in data:
        for example in item['examples']:
            last=example['frames'][-1]['data']
            metrics=last['metrics']
            trials.append(dict(module=item['id'],case=example['label'],source=last['source'],
                steps=len(example['frames']),logicalMs=last['sampleMs'],validAtEnd=int(last['valid']),
                completed=int(last['complete']),event=last['event'],reason=last['reason'],
                metrics=json.dumps(metrics,separators=(',',':'))))
            if item['id']=='M04':
                search.extend(search_records(example))
            if item['id']=='M05' and last['complete'] and last['valid']:
                errors.append(metrics['errorMm'])
    write_table(out/'trials.csv', trials)
    write_table(out/'search.csv', search)
    groups=collections.defaultdict(list)
    with (D/'paired.csv').open(encoding='utf-8') as f:
        for row in csv.DictReader(f):
            groups[row['module'],row['condition']].append(row)
    results={}
    for key,rows in groups.items():
        entry=dict(started=len(rows),valid=sum(r['valid']=='1' for r in rows))
        if key[0]=='M02':
            entry['meanMirrorErrorMm']=statistics.mean(float(r['errorMm']) for r in rows)
        else:
            entry.update(success=sum(r['success']=='1' for r in rows),
                         failedIds=[r['id'] for r in rows if r['success']=='0'])
            if key[0]=='M12':
                ms=sum(int(r['restMs']) for r in rows)
                starts=sum(int(r['restStarts']) for r in rows)
                entry.update(restMs=ms,falseStarts=starts,startsPerMinute=60000*starts/ms if ms else None,
                             clinicalAccuracy=None,displayLatencyMs=None)
            else:
                entry.update(wrong=sum(int(r['wrong']) for r in rows),collisions=sum(int(r['collisions']) for r in rows))
        results['/'.join(key)]=entry
    med=statistics.median(errors)
    results['M05/valid_examples']=dict(n=len(errors),medianMm=med,madMm=statistics.median(abs(v-med) for v in errors),
                                       trackingErrorMm=None)
    (out/'summary.json').write_text(json.dumps(results,indent=2,allow_nan=False)+'\n')
    print(len(trials),'traces,',len(search),'search records,',len(results),'metric groups')


if __name__=='__main__':
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('output',type=Path)
    generate(ap.parse_args().output)
