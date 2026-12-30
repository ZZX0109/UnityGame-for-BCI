"""Print the bounded editor trace next to the original left/601 skin sample. Read only."""
import argparse
import json
from pathlib import Path

def load(path):
    with path.open(encoding='utf-8-sig') as f:
        for line in f:
            if line.strip():
                yield json.loads(line)

def describe(row, samples):
    s, digit = row["step"], row["digit"]
    k = row["singleChannel"]
    mode = f"isolated[{k}]" if k >= 0 else "group"
    active = [i+row["firstChannel"] for i,c in enumerate('xyzw')
              if row["before"][c] != row["attempted"][c]]
    event = samples.get((s,digit))
    flags = []
    finite = row["measuredStatus"] == "finite"
    if not event:
        flags.append("NO_MATCHED_STEP")
    if finite and row["measuredM"] >= row["floorM"]:
        flags.append("NOT_BELOW_FLOOR")
    if k >= 0 and active != [k]:
        flags.append("CHECK_CHANNEL")
    if row["reason"]=="prop" and row["vertex"]>=0 and finite:
        delta = row["signedM"]-row["reserveM"]-row["measuredM"]
        if abs(delta)>1e-7:
            flags.append("PROJECTION_MISMATCH")
    floor = row["floorM"]*1000
    measured = f'{row["measuredM"]*1000:.6f}' if finite else row["measuredStatus"]
    after = f'acceptedSkin={event["minimumFullSkinM"]*1000:.6f} mm mask={event["mask"]} held={event["held"]}' if event else ''
    label = f'{row["reason"]} object={row["objectId"]} vertex={row["vertex"]}'
    if row["vertex"]>=0:
        label += f' signed={row["signedM"]*1000:.6f} mm reserve={row["reserveM"]*1000:.6f} mm'
    print(f'step={s} {row["hand"]} digit={digit} {mode} {row["joint"]} changed={active} '
          f'fraction={row["fraction"]:.7g} {label} limit={measured} mm floor={floor:.6f} mm '
          f'{after} {" ".join(flags)}')
    if row.get("weightedBones"):
        print(f'  {row["weightedBones"]} arch={row["archStartAndTrial"]} freeWrapJoints={row["freeWrapJoints"]}')
    return bool(flags)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('capture',type=Path,help='directory containing events.ndjson and finger-refusal.ndjson')
    folder=parser.parse_args().capture
    rows=list(load(folder/'finger-refusal.ndjson'))
    if not rows:
        raise SystemExit('No captured refusals. This does not establish a successful grasp.')
    if len(rows)>30:
        raise SystemExit('Unexpected trace size')
    samples={(e['step'],e['digit']):e for e in load(folder/'events.ndjson')
             if e.get('kind')=='skin' and e['id']==601 and e['hand']==0 and e['source']=='SyntheticDesktop'}
    if not samples:
        raise SystemExit('No matching SyntheticDesktop left hand samples for 601')
    issues=sum(describe(row,samples) for row in rows)
    if not any(r['singleChannel']>=0 for r in rows):
        print('No isolated joint rejection captured. Group rejections alone do not prove which joint blocked.')
    print(f'{len(rows)} refusal records, {issues} diagnostics to check.')
    return int(issues>0)

if __name__=='__main__':
    raise SystemExit(main())

