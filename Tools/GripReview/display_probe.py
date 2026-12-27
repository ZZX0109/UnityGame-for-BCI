"""V10/V11 isolated display-copy geometry. Coordinates in mm, no physics/ownership writes."""
import argparse
from copy import deepcopy
import hashlib
import json
from math import cos, sin, hypot, dist, exp, radians, degrees
from pathlib import Path

from w02 import number, rows_from


def check(ok):
    if not ok:
        raise ValueError("invalid display-probe/1 record or discontinuous time")


def point(v):
    check(isinstance(v,list) and len(v)==3 and all(number(x) and abs(x)<100000 for x in v))
    return v


def sub(a,b):
    return [x-y for x,y in zip(a,b)]


def add(a,b,s=1):
    return [x+y*s for x,y in zip(a,b)]


def dot(a,b):
    return sum(x*y for x,y in zip(a,b))


def cross(a,b):
    x,y,z=a
    i,j,k=b
    return [y*k-z*j,z*i-x*k,x*j-y*i]


def unit(a):
    d=hypot(*a)
    check(d>1e-9)
    return [x/d for x in a]


def segment_gap(a,b,c):
    v=sub(b,a)
    length2=dot(v,v)
    check(length2>1e-6)
    t=max(0,min(1,dot(v,sub(c,a))/length2))
    p=add(a,v,t)
    return dist(p,c),p


def clearance(chain,c,r):
    d,p=min((segment_gap(a,b,c) for a,b in zip(chain,chain[1:])),key=lambda pair:pair[0])
    return d-r,p


def rotate(chain,axis,angle):
    # One rigid rotation about the knuckle, preserving every segment length.
    out=[]
    for pt in chain:
        v=sub(pt,chain[0])
        target=add(add([x*cos(angle) for x in v],cross(axis,v),sin(angle)),
                   axis,dot(axis,v)*(1-cos(angle)))
        out.append(add(chain[0],target))
    return out


def project(chain,palm,r,prior,dt):
    g,p=clearance(chain,palm,r)
    lever=sub(p,chain[0])
    axis=cross(lever,sub(p,palm))
    if hypot(*axis)<1e-6:
        lever=sub(chain[1],chain[0])
        basis=min(([1,0,0],[0,1,0],[0,0,1]),key=lambda v:abs(dot(v,lever)))
        axis=cross(lever,basis)
    axis=unit(axis)
    if prior:
        last_axis,last_angle=prior
        # Relax the old correction before applying the contact constraint.
        angle=last_angle*exp(-dt/.060)
        candidate=rotate(chain,last_axis,angle)
        if clearance(candidate,palm,r)[0]>=0:
            return candidate,last_axis,angle
    if g>=0:
        return deepcopy(chain),axis,0
    # Find the first admissible arc on each side. If even 35 degrees is
    # insufficient (e.g. the knuckle itself is buried), report the residual.
    best=(g,chain,0)
    for i in range(1,36):
        for direction in (1,-1):
            angle=radians(i*direction)
            candidate=rotate(chain,axis,angle)
            gap,_=clearance(candidate,palm,r)
            if gap>=0:
                return candidate,axis,angle
            if gap>best[0]:
                best=(gap,candidate,angle)
    return best[1],axis,best[2]


def cup_gap(p,radius,half,wall):
    # Signed distance to an annular side wall with a square lip; no base.
    rho=hypot(p[0],p[2])
    side=abs(rho-(radius-wall*.5))-wall*.5
    cap=abs(p[1])-half
    return hypot(max(side,0),max(cap,0))+min(max(side,cap),0)


def surface(row):
    radius,half,wall=(row[k] for k in ("radiusMm","halfHeightMm","wallMm"))
    check(all(number(x) and 0<x<=500 for x in (radius,half,wall)) and wall<radius)
    measurements={}
    for s in row["samples"]:
        area,source,phase=s["area"],s["surface"],s["phase"]
        check(area in ("lip","palm","digits") and source in ("mesh","proxy")
              and phase in ("before","after"))
        key=(area,source,phase)
        check(key not in measurements)
        pad=s["padMm"]
        check(number(pad) and 0<=pad<100 and (source!="mesh" or pad==0))
        points=s["cupLocalMm"]
        check(isinstance(points,list) and points)
        measurements[key]=(min(cup_gap(point(p),radius,half,wall)-pad for p in points),points)
    probes=[]
    for (area,source,phase),(gap,points) in measurements.items():
        crossing=None
        before=measurements.get((area,source,"before"))
        if phase=="after" and before:
            check(len(points)==len(before[1]))
            crossing=0
            for a,b in zip(before[1],points):
                ra,rb=hypot(a[0],a[2]),hypot(b[0],b[2])
                if max(abs(a[1]),abs(b[1]))<half and min(ra,rb)<radius-wall and max(ra,rb)>radius:
                    crossing+=1
        probes.append(dict(schema="grip-surface/1",attempt=row["attempt"],id=row["id"],hand=row["hand"],
                           step=row["step"],epoch=row["epoch"],area=area,surface=source,phase=phase,
                           valid=True,gapMm=round(gap,5),crossings=crossing,samples=len(points)))
    return probes


def digest(x):
    return hashlib.sha256(json.dumps(x,sort_keys=True,allow_nan=False).encode()).hexdigest()


def analyze(records):
    data=list(records)
    check(data and data[0]['source'] in ('synthetic/test','Unity/batch-simulation','XRHands/inferred')
          and all(r['source']==data[0]['source'] for r in data))
    initial=digest(data)
    frames=[]
    probes=[]
    memory={}
    original=[]
    changes=[0,0]
    for r in data:
        check(r["schema"]=="display-probe/1" and all(type(r[k]) is int and r[k]>=0
              for k in ("step","attempt","id","hand","epoch","finger")))
        check(r["hand"]<2 and r["finger"]<5 and type(r["owner"]) is int and r["owner"] in (-1,0,1))
        t=r["timeS"]
        check(number(t) and t>=0 and type(r["valid"]) is bool)
        key=tuple(r[k] for k in ("attempt","id","hand","finger","epoch"))
        last=memory.get(key)
        if last:
            check(r["step"]>last[0] and t>last[1])
        state=(r["step"], r["owner"])
        original.append(state)
        frame=dict(event=state,hand=r["hand"],finger=r["finger"],step=r["step"],
                   valid=r["valid"],beforeMm=None,afterMm=None)
        frames.append(frame)
        if not r["valid"]:
            memory[key]=(r["step"],t,None,None,None)
            continue
        chain=[point(p) for p in r["chainMm"]]
        palm=point(r["oppositePalmMm"])
        check(len(chain)==4 and number(r["fingerRadiusMm"]) and number(r["palmRadiusMm"])
              and 0<r["fingerRadiusMm"]<=18 and 0<r["palmRadiusMm"]<80)
        radius=r["fingerRadiusMm"]+r["palmRadiusMm"]
        dt=t-last[1] if last else 0
        prior=last[2] if last and last[0]+1==r["step"] and dt<.075 else None
        corrected,axis,angle=project(chain,palm,radius,prior,dt)
        if prior:
            for i,v in enumerate((chain,corrected)):
                if max(dist(a,b) for a,b in zip(v,last[i+3]))>20:
                    changes[i]+=1
        memory[key]=(r["step"],t,(axis,angle),chain,corrected)
        g0=clearance(chain,palm,radius)[0]
        g1=clearance(corrected,palm,radius)[0]
        err=max(abs(dist(a,b)-dist(c,d)) for a,b,c,d in zip(chain,chain[1:],corrected,corrected[1:]))
        check(err<1e-6 and abs(hypot(*axis)-1)<1e-6 and g1>=min(g0,0)-1e-6)
        frame.update(beforeMm=max(0,-g0),afterMm=max(0,-g1),rotationAxis=axis,angleDeg=degrees(angle),
                     maxLengthErrorMm=err,rawMm=chain,displayMm=corrected)
        if r.get("samples"):
            probes.extend(surface(r))
    check(digest(data)==initial and original==[f["event"] for f in frames])
    return dict(schema="display-comparison/1",source=data[0]["source"],inputUnchanged=True,
                ownershipTracePreserved=True,rawJumps=changes[0],displayJumps=changes[1],
                frames=frames,surfaces=probes)


def demo():
    for i in range(16):
        samples=[]
        if i==3:
            for area,y in (("lip",49),("palm",20),("digits",15)):
                for source in ("mesh","proxy"):
                    for phase,x in (("before",39),("after",33 if area=="digits" else 36)):
                        samples.append(dict(area=area,surface=source,phase=phase,padMm=0 if source=="mesh" else 4,
                                            cupLocalMm=[[x,y,0]]))
        yield dict(schema="display-probe/1",source="synthetic/test",step=i,attempt=1,id=601,hand=0,finger=1,
                   epoch=1,timeS=i*.02,valid=True,owner=0 if i<8 else -1,
                   chainMm=[[0,0,0],[25,0,0],[45,0,0],[66,0,0]],oppositePalmMm=[55,16 if i<5 else 50,0],
                   fingerRadiusMm=7,palmRadiusMm=20,samples=samples,radiusMm=37.5,halfHeightMm=50,wallMm=3)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    group=p.add_mutually_exclusive_group(required=True)
    group.add_argument("--demo",action="store_true")
    group.add_argument("--input",type=Path)
    p.add_argument("--probes",type=Path)
    args=p.parse_args()
    try:
        report=analyze(demo() if args.demo else rows_from(args.input))
        if args.probes:
            with args.probes.open("x",encoding="utf-8") as out:
                for s in report["surfaces"]:
                    print(json.dumps(s,allow_nan=False),file=out)
        print(json.dumps(report,allow_nan=False))
    except (KeyError,ValueError,IndexError,TypeError,OSError) as e:
        p.error(str(e))
