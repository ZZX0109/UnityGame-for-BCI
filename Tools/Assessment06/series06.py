"""Re-run review06 and compute duration across ownership changes."""
from pathlib import Path
import json,csv,sys
if __package__:
    from . import review06
else:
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


def stage_counts(items):
    # Events are independent of the test-runner exit code and final outcome.
    counts=dict(planned=len(items),started=sum(bool(r.get("folder")) for r in items))
    for key in ("Acquired","Hold","Lift","Move","Release","Placed"):
        counts[key]=sum(r.get(key) not in (None,"") for r in items)
    counts["success"]=sum(r.get("success")=="True" and r.get("Placed") not in (None,"")
                          and r.get("result")=="Placed" and r.get("quality")=="Pass"
                          and r.get("observedLift")=="True" and r.get("interrupted")=="False" for r in items)
    return counts


def verify_baseline(item, rows):
    """Bind each matrix slot to its actual event stream, including input mapping."""
    diameter = int(item["diameter"])
    slot = {40: 0, 60: 5, 80: 10}[diameter] + int(item["repeat"])
    profile = None
    cued = False
    for row in rows:
        if (row["slot"] != slot or row["hand"] != item["hand"] or
                row["task"] != "Cylinder" or row["source"] != rows[0]["source"]):
            raise ValueError("Cylinder slot or identity mismatch")
        if row["lane"] != "Unassisted" or row["assistance"] != "None" or row["phase"] == "PracticeCurl":
            raise ValueError("Assistance in baseline")
        if row["phase"] == "ManualFlexionProfile":
            if profile or cued or not row.get("detail"):
                raise ValueError("Invalid input profile sequence")
            profile = row["detail"]
        if row["phase"] == "Cue":
            cued = True
            if f"diameterMm={diameter}" not in row["detail"].split(";"):
                raise ValueError("Cylinder cue diameter mismatch")
    if not cued and any(r["phase"] in ("Acquired", "Lift", "Placed") for r in rows):
        raise ValueError("Missing cylinder cue")
    return profile or "legacy-or-linear"


def collect(matrix, matrix30=False):
    root=matrix.parent
    combined=[]
    with matrix.open(encoding="utf-8-sig") as file:
        items=list(csv.DictReader(file))
    if matrix30:
        expected={(hand,mm,n) for hand in ("Left","Right") for mm in (40,60,80) for n in range(1,6)}
        keys={(r["hand"],int(r["diameter"]),int(r["repeat"])) for r in items}
        if len(items)!=30 or keys!=expected:
            raise ValueError("Incomplete or duplicate CylinderMatrix input")
    sessions=set()
    baseline_profile=None
    for item in items:
        if not item['folder']:
            combined.append(item); continue
        file=Path(item['folder'])/'events.ndjson'
        text=file.read_text(encoding='utf-8-sig').splitlines()
        report=review06.summarize(iter(text))
        rows=list(map(json.loads,text))
        first=rows[0]
        if first["session"] in sessions or first["task"]!="Cylinder" or first["hand"]!=item["hand"]:
            raise ValueError("Reused or mismatched cylinder session")
        if matrix30:
            profile = verify_baseline(item, rows)
            if baseline_profile is not None and profile != baseline_profile:
                raise ValueError("Mixed manual input profiles")
            item["inputProfile"] = baseline_profile = profile
        sessions.add(first["session"])
        with (root/(file.parent.name+'.json')).open('w') as f:json.dump(report,f,indent=2,allow_nan=False)
        if len(report['trials'])!=1: raise ValueError('Expected one trial')
        trial=report['trials'][0]
        if report['autonomousScore'] is not None or trial['result']!=item['result']:
            raise ValueError("Trial result mismatch")
        item["quality"]=rows[-1]["quality"]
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
    summary=[dict(hand="All",diameter="All",**stage_counts(combined))]
    for side in ['Left','Right']:
        for size in [40,60,80]:
            group=[r for r in combined if r['hand']==side and int(r['diameter'])==size]
            if group:
                summary.append(dict(hand=side,diameter=size,**stage_counts(group)))
                print(side,size,len(group),[r['result'] for r in group],
                    'planned',len(group),'started',sum(bool(r.get('folder')) for r in group),
                    'stages',stage_counts(group),
                    'peak',max((r['peakMm_afterMm'] for r in group if r.get('peakMm_afterMm') is not None),default=None),
                    'outgoing',[r.get('outgoingPeak') for r in group])


    with (root/"stages.csv").open("w",newline="") as f:
        writer=csv.DictWriter(f, fieldnames=list(summary[0]))
        writer.writeheader()
        writer.writerows(summary)
    print(summary[0])


if __name__=='__main__':
    import argparse
    parser=argparse.ArgumentParser()
    parser.add_argument('matrix',type=Path)
    parser.add_argument('--matrix30',action='store_true',help='Require the full 30-slot unaided design')
    args=parser.parse_args()
    collect(args.matrix,args.matrix30)
