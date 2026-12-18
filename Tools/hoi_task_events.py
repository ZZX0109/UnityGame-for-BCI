"""Summarize fixed-step evidence from real recorder rows. No reconstruction of missing frames."""
import csv, gzip, json, sys
from pathlib import Path

def inspect(folder):
    source=folder/'events.ndjson.gz'
    raw=gzip.open(source,"rt",encoding="utf8") if source.exists() else (folder/'events.ndjson').open(encoding="utf8")
    holds={}
    rows={}
    last=0
    sources=set()
    acquisition=[]
    peak={}
    with raw:
        for line in raw:
            if '"kind":"task"' in line:
                row=json.loads(line)
                step=row["step"]
                if last and step!=last+1:
                    raise ValueError(f"discontinuous task sequence {folder} {step} after {last}")
                last=step
                rows[step]=row
            elif '"kind":"skin"' in line and '"digit":0,' in line:
                row=json.loads(line)
                sources.add(row.get('source') or 'unknown')
                key=(row['hand'],row['id'])
                held=row['held']
                if 'minimumFullSkinM' in row:
                    peak[key]=min(peak.get(key,float("inf")),row["minimumFullSkinM"])
                if holds.get(key,False)!=held:
                    acquisition.append((row['step'],*key,held))
                holds[key]=held
    if not rows:
        return
    stage=next(iter(rows.values()))['task']
    keys={'UnscrewLid':'unlockedAndLifted','CapPen':'inserted','PourMilk':'poured','CarryTray':'delivered','CutPotato':'slices'}
    key=keys[stage]
    previous=0
    scores=[]
    supported=0
    blocked=invalid_flow=0
    last_volume=None
    check_flow=stage=="PourMilk" and all('pourBlocked' in r for r in rows.values())
    for step,row in rows.items():
        if check_flow:
            volume=row['receivedL']+row['spillL']
            if row["pourBlocked"]:
                blocked+=1
                if (last_volume is not None and volume>last_volume) or row[key]>previous:
                    invalid_flow+=1
            last_volume=volume
        if row[key]>previous:
            scores.append((step,int(row[key])))
        if row['twoSupports']:
            supported+=1
        previous=row[key]
    def first(predicate):
        return next((step for step,row in rows.items() if predicate(row)),'N/A')
    if len(sources)>1:
        raise ValueError(f"mixed sources in {folder}")
    return dict(session=folder.name,task=stage,source=next(iter(sources),'unknown'),steps=len(rows),
        practice=rows[last].get('practice','unknown'),received_ml=round(1000*rows[last]['receivedL'],3),
        spill_ml=round(1000*rows[last]['spillL'],3),
        first_step=min(rows),last_step=max(rows),success_edges=json.dumps(scores),
        repeated_scores=max(0,len(scores)-(3 if stage=="CutPotato" else 1)),
        pour_blocked_steps=blocked if check_flow else 'N/A',
        carry_blocked_steps=sum(r["carryBlocked"] for r in rows.values())
            if check_flow and all("carryBlocked" in r for r in rows.values()) else 'N/A',
        stream_blocked_steps=sum(r["streamBlocked"] for r in rows.values())
            if check_flow and all("streamBlocked" in r for r in rows.values()) else 'N/A',
        flow_or_credit_when_blocked=invalid_flow if check_flow else 'N/A',
        shaft_blocked_steps=sum(bool(r.get("insertionBlocked")) for r in rows.values()) if stage=="CapPen" and 'insertionBlocked' in rows[last] else "N/A",
        first_two_supports=first(lambda r:r["twoSupports"]),two_support_steps=supported,
        first_unlock_turns=first(lambda r:r['turns']>=3),
        maximum_turns=round(max(r['turns'] for r in rows.values()),5),
        maximum_depth_mm=round(1000*max(r['depthM'] for r in rows.values()),4),
        last_status=rows[last]['status'],acquires=sum(held for _,_,_,held in acquisition),
        releases=sum(not held for _,_,_,held in acquisition),
        worst_other_hand_shaft_gap_mm=round(1000*peak[(0,608)],4) if (0,608) in peak else 'N/A',
        first_binding=json.dumps(next((v for v in acquisition if v[-1]),None)),
        last_binding=json.dumps(next((v for v in reversed(acquisition) if v[-1]),None)))

def main():
    entries=[inspect(Path(name)) for name in sys.argv[1:]]
    entries=[r for r in entries if r]
    if not entries:
        raise SystemExit("No task events")
    with Path("evidence/HOI/task-events.csv").open("w",newline="",encoding="utf8") as output:
        writer=csv.DictWriter(output,fieldnames=entries[0])
        writer.writeheader()
        writer.writerows(entries)
    for e in entries:
        print(e['session'],e['success_edges'],e['last_status'])

if __name__=='__main__':
    main()
