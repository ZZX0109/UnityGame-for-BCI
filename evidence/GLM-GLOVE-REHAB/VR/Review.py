"""Offline read-only integrity and timeline report. Unity -gloveReview replays the decision algorithm."""
import csv, json, hashlib, itertools, pathlib, sys, math
def check(d):
    def require(ok,why):
        if not ok: raise ValueError(why)
    def read(n): return json.loads((d/n).read_text('utf-8-sig'))
    def digest(n):return hashlib.sha256((d/n).read_bytes()).hexdigest()
    meta,manifest,result=map(read,['vr.json','manifest.json','result.json'])
    require(not d.name.endswith('.part') and manifest['finished'],'unfinished')
    require(manifest['sessionId']==meta['session']==read('config.json')['id'],'session mismatch')
    require(digest('wrist.jsonl')==meta['sha256'] and digest('samples.csv')==meta['coreHash'],'sidecar hash')
    names={'config.json','samples.csv','events.csv','trials.csv','poses.csv','contacts.csv','result.json'}
    require(names=={f['name'] for f in manifest['files']},'file list')
    for f in manifest['files']:require(digest(f['name'])==f['sha256'],f['name'])
    phases=[]; breaks=[]; count=0;last=-1;depth=0;minimum=math.inf;steps=0
    with (d/'samples.csv').open(encoding='utf-8-sig',newline='') as samples,(d/'wrist.jsonl').open(encoding='utf-8-sig') as wrists:
        for i,(row,entry) in enumerate(itertools.zip_longest(csv.DictReader(samples),wrists),1):
            p=json.loads(entry)
            require(p['step']==i and p['time']>=last and abs(float(row['seconds'])-p['time'])<1e-5,'time or index')
            last=p['time']; steps=i
            for k in ('left','right'):
                require(int(row[k+'Seq'] or '0')==p[k+'Seq'],'source sequence')
            require(count<=int(row['reps'])<=count+1,'counter jump')
            count=int(row['reps'])
            if p['geometry']:
                minimum=min(minimum,p['minGap']);depth=max(depth,p['depth'])
            if not phases or phases[-1]!=row['phase']:phases.append(row['phase'])
            if p['why'] and p['why']!='waiting':breaks.append([i,p['why']])
    require(count==result['count'] and steps==result['frames']==meta['rows'],'summary')
    print(json.dumps(dict(session=d.name,source=[meta['wrist'],meta['digits']],revision=meta['revision'],
        steps=steps,count=count,phases=phases,reasons=breaks,contactGapMm=minimum if math.isfinite(minimum) else None,
        maxDentMm=depth,interruptions=result['interruptions'],integrity='OK'),ensure_ascii=False))
if __name__=='__main__':
    source=pathlib.Path(sys.argv[1])
    folders=sorted({p.parent for p in source.rglob('vr.json')})
    if not folders:raise SystemExit('No complete VR records')
    for folder in folders:check(folder)
