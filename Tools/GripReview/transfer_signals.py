"""Rigid-coordinate synchronization, position/orientation jitter and release-aligned traces."""
from collections import defaultdict
from math import acos, degrees, dist, hypot, sqrt
from statistics import mean

from hand_debugger import summarize
from transfer_comparison import require
from w02 import depth, number, p95


def vector(obj, axes):
    if not isinstance(obj, dict):
        return None
    values = [obj.get(k) for k in axes]
    if not all(number(v) and abs(v)<1000 for v in values):
        return None
    if axes == "xyzw":
        n = hypot(*values)
        return [v/n for v in values] if abs(n-1) < .01 else None
    return [v*1000 for v in values]


def local(p, centre, q):
    # Inverse quaternion rotation of a world displacement in mm.
    a,b,c = (x-y for x,y in zip(p,centre))
    x,y,z,w = q
    i, j, k = 2*(z*b-y*c), 2*(x*c-z*a), 2*(y*a-x*b)
    return [a+w*i+z*j-y*k, b+w*j+x*k-z*i, c+w*k+y*i-x*j]


def angle(a,b):
    return degrees(2*acos(min(1., abs(sum(i*j for i,j in zip(a,b))))))


def pose_stats(points, rotations):
    if len(points)<2:
        return None,None
    centre = [mean(axis) for axis in zip(*points)]
    aligned = [[s*x for x in q] for q in rotations
               for s in [1 if sum(x*y for x,y in zip(q,rotations[0]))>=0 else -1]]
    q = [mean(axis) for axis in zip(*aligned)]
    q = [x/hypot(*q) for x in q]
    return (round(sqrt(mean(dist(p,centre)**2 for p in points)),4),
            round(sqrt(mean(angle(p,q)**2 for p in rotations)),4))


def stability(frames, phase):
    rows = [f for f in frames if f["valid"] and f["phase"]==phase and not f["assisted"]]
    hands, objects, slips = [], [], []
    previous = origin = None
    for f in rows:
        if f["object"] and f["rotation"]:
            objects.append((f["object"],f["rotation"]))
        if f["palm"] and f["palmQ"]:
            hands.append((f["palm"],f["palmQ"]))
            if f["object"]:
                rel = local(f["object"], f["palm"], f["palmQ"])
                if previous is None or f["step"]!=previous+1:
                    origin=rel
                else:
                    slips.append(dist(rel,origin))
                    f["slipMm"]=round(slips[-1],4)
                previous=f["step"]
    a,b = pose_stats(*zip(*hands)) if hands else (None,None)
    c,d = pose_stats(*zip(*objects)) if objects else (None,None)
    return dict(positionRmsMm=a, angleRmsDeg=b, objectRmsMm=c, objectAngleRmsDeg=d,
                handSamples=len(hands), objectSamples=len(objects), slipSamples=len(slips),
                slipP95Mm=round(p95(slips),4) if slips else None)


def rigid(m):
    if not isinstance(m, dict):
        return None
    rows = [[m.get(f"e{i}{j}",m.get(f"m{i}{j}")) for j in range(4)] for i in range(4)]
    if not all(number(x) for r in rows for x in r) or rows[3] != [0,0,0,1]:
        return None
    if any(abs(sum(a*b for a,b in zip(rows[i][:3],rows[j][:3]))-int(i==j))>1e-4
           for i in range(3) for j in range(3)):
        return None
    a,b,c,_ = rows
    det=sum(a[i]*(b[(i+1)%3]*c[(i+2)%3]-b[(i+2)%3]*c[(i+1)%3]) for i in range(3))
    return rows[:3] if abs(det-1)<1e-4 else None


class Signals:
    def __init__(self, records):
        self.contact = defaultdict(list)
        self.probe = defaultdict(list)
        self.surface = defaultdict(dict)
        for row in records:
            if "preDisplay" in row and "dynamicSequence" in row:
                self.contact[row.get("side"),row["dynamicSequence"]].append(row)
            if row.get("schema")=="bare-check/2" and row.get("phase")=="FixedUpdate":
                self.probe[row.get("side"),row.get("step")].append(row)
            if row.get("schema")=="grip-surface/1":
                area,source,phase=row["area"],row["surface"],row["phase"]
                require(area in ("lip","palm","digits") and source in ("proxy","mesh") and
                        phase in ("before","after") and number(row["gapMm"]) and
                        type(row["valid"]) is bool, "bad surface probe")
                key=(row["attempt"],row["id"],row["epoch"],row["hand"],row["step"])
                region=f"{area}-{source}-{phase}"
                require(region not in self.surface[key], "duplicate surface region")
                self.surface[key][region]=row["gapMm"] if row["valid"] else None

    def align(self, row, side, build):
        name=side.capitalize()
        seq=row.get(side+"Sequence")
        contacts=self.contact[name,seq]
        samples=self.probe[name,row["step"]]
        if len(contacts)!=1 or len(samples)!=1 or type(seq) is not int:
            return None
        hand,probe=contacts[0],samples[0]
        origin=rigid(hand.get("trackingToWorld"))
        if (origin is None or hand.get("isRigidOrigin") is not True or not probe.get("valid")
                or hand.get("build")!=build or hand.get("clock")!="realtimeSinceStartup"
                or probe.get("jointSequence")!=seq or probe.get("epoch")!=row["epoch"]
                or rigid(probe.get("origin"))!=origin or not row.get("fresh")
                or not all(number(r) and r>=0 for r in (row.get("dynamicAt"), row.get("observedAt"),
                          hand.get("time"), hand.get("receivedTime"),probe.get("t")))
                or abs(hand["receivedTime"]-row["dynamicAt"])>1e-5
                or not 0 <= hand["time"]-hand["receivedTime"] < .045
                or abs(probe["t"]-row["observedAt"])>.045):
            return None
        summary=summarize(hand,None)
        layers={}
        for layer in ("tracked","corrected"):
            layers[layer]=[[round(sum(m[i]*p[i] for i in range(3))+1000*m[3],3)
                             for m in origin] if p else None for p in summary["layers"][layer]]
        gap=probe.get("crossGap")
        layers["crossMm"]=gap*1000 if number(gap) and gap!=-1 else None
        layers["beforeMm"], layers["afterMm"]=summary["depth"][:2]
        return layers


def surfaces(frames, cfg):
    names=["handObject","handHand","objectTable"] + [f"{area}-{source}-{phase}"
          for area in ("lip","palm","digits") for source in ("proxy","mesh") for phase in ("before","after")]
    depths={}
    for name in names:
        samples=[(f["step"],f["epoch"],f["gaps"].get(name) if f["valid"] and f["fresh"] else None,
                  f["dt"]) for f in frames]
        depths[name]=depth(samples,cfg["proxyToleranceMm"])
    jumps={"tracked":0, "corrected":0}
    crossing=[]
    for a,b in zip(frames,frames[1:]):
        if not (b["step"]==a["step"]+1 and a["valid"] and b["valid"] and a["hands"] and b["hands"]):
            continue
        for layer in jumps:
            distances=[dist(p,q) for p,q in zip(a["hands"][layer],b["hands"][layer]) if p and q]
            if distances and max(distances)>cfg["jumpMm"]:
                jumps[layer]+=1
        if not all(f["object"] and f["rotation"] and f["radiusMm"] and f["heightMm"] for f in (a,b)):
            continue
        for i in (5,10,15,20,25):
            if not a["hands"]["tracked"][i] or not b["hands"]["tracked"][i]:
                continue
            p,q=(local(f["hands"]["tracked"][i],f["object"],f["rotation"]) for f in (a,b))
            x,y=(hypot(t[0],t[2])-b["radiusMm"] for t in (p,q))
            if max(abs(p[1]),abs(q[1]))<b["heightMm"]/2-3 and min(x,y)<-3 and max(x,y)>0:
                crossing.append(dict(step=b["step"],joint=i))
    valid=[h["hands"] for h in frames if h["valid"] and h["hands"] and h["hands"]["beforeMm"] is not None
           and h["hands"]["afterMm"] is not None]
    return dict(depths=depths, jumps=jumps, crossings=crossing, paired=len(valid),
                beforeP95Mm=p95([h["beforeMm"] for h in valid]), afterP95Mm=p95([h["afterMm"] for h in valid]))
