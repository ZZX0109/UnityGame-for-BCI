"""Re-run review06 and compute duration across ownership changes."""
from pathlib import Path
import json,csv,sys
import review06

def depths(rows,field,who):
    peak=total=longest=span=0.
    last=None
    valid=0
    for r in rows:
        if r['phase']!='Depth' or r['observedHand']!=who: continue
        if last is None or last+1!=r['step']: span=0.
        last=r['step']
        if not r[field]:
            span=0.
            continue
        valid+=1
        v=-float(r[field])
        peak=max(peak,v)
        if v<=0: span=0.
        else:
            span+=r['fixedSeconds']
            total+=r['fixedSeconds']
            longest=max(longest,span)
    return (peak,longest,total) if valid else (None,None,None)


def collect(matrix):
    root=matrix.parent
    combined=[]
    for item in csv.DictReader(matrix.open(encoding='utf-8-sig')):
        if not item['folder']:
            combined.append(item); continue
        file=Path(item['folder'])/'events.ndjson'
        text=file.read_text(encoding='utf-8-sig').splitlines()
        report=review06.summarize(iter(text))
        with (root/(file.parent.name+'.json')).open('w') as f:json.dump(report,f,indent=2,allow_nan=False)
        assert len(report['trials'])==1
        trial=report['trials'][0]
        assert report['autonomousScore'] is None
        assert trial['result']==item['result']
        rows=list(map(json.loads,text))
        for phase in ['Contact','Acquired','Hold','Lift','Move','Release','Placed']:
            item[phase]=next((r['elapsed'] for r in rows if r['phase']==phase),None)
        for kind in ['beforeMm','afterMm']:
            for k,v in zip(['peakMm','longestS','totalS'],depths(rows,kind,item['hand'])):
                item[k+'_'+kind]=v
        p=trial['penetration'].get(item['hand']+'/Outgoing/afterMm',{})
        item.update(outgoingPeak=p.get('peakMm'),outgoingSeconds=p.get('longestS'),
            slip=trial['events'].get('Slip',0),drop=trial['events'].get('Drop',0),
            assistance=rows[-1]['assistance'],source=rows[-1]['source'],valid=rows[-1]['validCount'])
        combined.append(item)
    with (root/'metrics.csv').open('w',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(dict.fromkeys(k for row in combined for k in row)))
        w.writeheader();w.writerows(combined)
    for side in ['Left','Right']:
        for size in [40,60,80]:
            group=[r for r in combined if r['hand']==side and int(r['diameter'])==size]
            if group:
                print(side,size,len(group),[r['result'] for r in group],
                    'planned',len(group),'started',sum(bool(r.get('folder')) for r in group),
                    'placed',sum(r.get('success')=='True' for r in group),
                    'peak',max((r['peakMm_afterMm'] for r in group if r.get('peakMm_afterMm') is not None),default=None),
                    'outgoing',[r.get('outgoingPeak') for r in group])


if __name__=='__main__':collect(Path(sys.argv[1]))
