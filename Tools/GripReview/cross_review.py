"""Offline verification of W02 cross-palm/1 projections. Logs never leave the host."""
import argparse
from collections import Counter
from hashlib import sha256
import json
import math
from pathlib import Path

from display_probe import clearance, rotate
from hand_debugger import SIDES, mm
from w02 import number, p95, ratio, rows_from


def require(ok, reason="invalid cross-palm/1 data"):
    if not ok:
        raise ValueError(reason)


def vector(v, scale=1000):
    row = [v[a] for a in "xyz"]
    require(all(number(x) and abs(x)<100 for x in row))
    return [x*scale for x in row]


def points(row, key):
    poses = row[key]
    require(len(poses)==26)
    return [mm(x) for x in poses]


def aligned(row, other):
    r = row["crossPalm"]
    before = [vector(v) for v in r["before"]]
    require(len(before)==26)
    shift = vector(r["wristShift"])
    after = [[a+b for a,b in zip(v,shift)] for v in points(row,"corrected")]
    model = points(row,"model")
    palm = vector(r["oppositePalm"])
    require(math.dist(palm,points(other,"model")[1])<.025, "wrong opposite palm centre")
    require(number(r["oppositeRadius"]) and .012<=r["oppositeRadius"]<=.029)
    require(all(len(r[k])==5 for k in ("radii","axes","degrees")))
    require(type(r["blockedMask"]) is int and 0<=r["blockedMask"]<32)
    depths = [0.0,0.0,0.0]
    for f in range(5):
        start = 2+5*f
        pad = r["radii"][f]
        angle = r["degrees"][f]
        axis = vector(r["axes"][f],1)
        require(number(pad) and .003<=pad<=.014 and number(angle) and abs(angle)<=35)
        if not r["enabled"] or r["blockedMask"] & (1<<f):
            require(angle==0, "disabled turn")
        require(angle==0 or abs(math.hypot(*axis)-1)<1e-4)
        a,b,c = (x[start:start+4] for x in (before,after,model))
        expected = rotate(a,axis,math.radians(angle)) if angle else a
        require(max(map(math.dist,expected,b))<.025, "rotation or bone length mismatch")
        gaps = [clearance(x,palm,(pad+r["oppositeRadius"])*1000)[0] for x in (a,b,c)]
        require(gaps[1]>=min(0,gaps[0])-.025, "increased proxy penetration")
        for i,gap in enumerate(gaps):
            depths[i] = max(depths[i],-gap)
    require(all(math.dist(before[i],after[i])<.025 for i in (0,1,6,11,16,21)))
    error = max(map(math.dist,after,model))
    shift_mm = max(map(math.dist,before,after))
    for k,value in zip(("depthBeforeMm","depthAfterMm","displacementMm"),(*depths[:2],shift_mm)):
        require(number(r[k]) and abs(r[k]-value)<.025, "runtime aggregate mismatch")
    return depths,(before,after,model),error


def update(digest, fields):
    digest.update(json.dumps(fields,sort_keys=True,allow_nan=False,separators=(",",":")).encode()+b"\n")


def audit(rows):
    frames, events = {}, []
    identity = None
    last = {}
    for r in rows:
        if r.get("schema")=="tracked-training/1":
            events.append(tuple(r[k] for k in ("attempt","mode","step","id","owner","secondHolder",
                                               "leftPairs","rightPairs","support","scorePaused","success"))+
                          (r.get("releaseReason") or None,))
        if not r.get("crossPalmMeasured"):
            continue
        x = r["crossPalm"]
        require(r["crossPalmMeasured"] is True and x["schema"]=="cross-palm/1" and type(x["enabled"]) is bool)
        scope = tuple(r[k] for k in ("source","session","trial","clock","build"))+(x["enabled"],)
        require(identity is None or scope==identity,"split different sessions, sources or policies")
        identity = scope
        side,frame = r["side"],r["frame"]
        require(side in SIDES and type(frame) is int and frame>last.get(side,-1))
        require(number(r["time"]) and r["units"]=="m" and type(r["dynamicSequence"]) is int)
        last[side] = frame
        frames.setdefault(frame,{})[side] = r
    require(frames, "no measured W02 cross-palm/1 rows")
    raw, ownership, paired = sha256(),sha256(),sha256()
    update(ownership,events)
    skip = Counter()
    samples = [[],[],[]]
    intervals, jumps = [0.,0.,0.],[0,0,0]
    maxima = []
    previous = None
    exposure = 0.
    blocked = 0
    for frame,pair in sorted(frames.items()):
        for side in SIDES:
            row = pair.get(side)
            if row:
                update(raw,[frame,side,row["time"],row["dynamicSequence"],row["valid"],row["tracked"],
                            row["head"],row["trackingToWorld"]])
        reason = None
        if len(pair)!=2:
            reason = "missing_side"
        else:
            a,b = pair["Left"],pair["Right"]
            for row in (a,b):
                if row["modelVisible"] is not True or row["isRigidOrigin"] is not True:
                    reason = "hidden_or_scaled"
                elif len(row["valid"])!=26 or any(v is not True for v in row["valid"]):
                    reason = "invalid_joint"
                elif row["crossPalm"]["status"]!="paired":
                    reason = "not_paired"
            if a["time"]!=b["time"] or a["trackingToWorld"]!=b["trackingToWorld"]:
                reason = "unsynchronized"
            if identity[0]!="replay" and (a["receivedTime"]!=b["receivedTime"] or
                    not 0<=a["time"]-a["receivedTime"]<.150):
                reason = "stale_or_unpaired"
        if reason:
            skip[reason]+=1
            previous = None
            continue
        update(paired,frame)
        both = [aligned(a,b),aligned(b,a)]
        maxima.append(max(x[2] for x in both))
        blocked+=sum(bin(row["crossPalm"]["blockedMask"]).count("1") for row in (a,b))
        now = a["time"]
        seq = (a["dynamicSequence"],b["dynamicSequence"])
        if previous:
            prev_frame,prev_time,prev_seq,prev_origin,prev_layers = previous
            dt = now-prev_time
            require(dt>=0, "nonmonotonic time")
            contiguous = (frame==prev_frame+1 and 0<dt<.075 and a["trackingToWorld"]==prev_origin
                          and all(x==y+1 for x,y in zip(seq,prev_seq)))
            if contiguous:
                exposure+=dt
                for i in range(3):
                    if samples[i][-1]>.025: intervals[i]+=dt
                    if any(max(map(math.dist,both[h][1][i],prev_layers[h][1][i]))>20 for h in range(2)):
                        jumps[i]+=1
        previous = (frame,now,seq,a["trackingToWorld"],both)
        for i in range(3):
            samples[i].append(max(x[0][i] for x in both))
    layers = {}
    for i,name in enumerate(("pre_extra","corrected","model")):
        values = samples[i]
        layers[name] = dict(depth_p95_mm=p95(values),penetration_fraction=ratio(sum(z>.025 for z in values),len(values)),
                            penetration_ms=round(intervals[i]*1000,3) if exposure else None,
                            jump_frames=jumps[i] if exposure else None)
    return dict(schema="cross-palm-review/1",source=identity[0],enabled=identity[-1],
                pairs=len(samples[0]),skipped=dict(skip),comparable_ms=round(exposure*1000,3),
                max_model_error_mm=max(maxima,default=None),blocked_digits=blocked,layers=layers,
                input_sha256=raw.hexdigest(),paired_sha256=paired.hexdigest(),
                ownership_sha256=ownership.hexdigest() if events else None,
                device_acceptance="NOT_TESTED")


def compare(a,b):
    require(a["pairs"] and b["pairs"] and not a["enabled"] and b["enabled"], "need baseline then candidate")
    require(a["source"]==b["source"] and a["input_sha256"]==b["input_sha256"], "input trace differs")
    require(a["paired_sha256"]==b["paired_sha256"], "paired frames differ")
    require(a["ownership_sha256"]==b["ownership_sha256"], "holding or scoring trace differs")
    return dict(same_input=True,same_ownership=True if a["ownership_sha256"] else None)


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log",type=Path)
    parser.add_argument("--candidate",type=Path)
    args = parser.parse_args()
    report = audit(rows_from(args.log))
    if args.candidate:
        candidate = audit(rows_from(args.candidate))
        report = dict(baseline=report,candidate=candidate,comparison=compare(report,candidate))
    print(json.dumps(report,indent=2,allow_nan=False))
