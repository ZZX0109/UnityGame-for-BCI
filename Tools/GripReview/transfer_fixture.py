"""Synthetic W02 trials. The generated labels are test inputs, not evidence of accuracy."""
import hashlib
import json
from math import sin, cos
from pathlib import Path

from hand_debugger import demo


def pose(x,y,z,angle=0):
    return dict(position=dict(x=x,y=y,z=z),rotation=dict(x=0,y=sin(angle/2),z=0,w=cos(angle/2)))


def window(task, first,last, *pairs):
    return dict(task=task,first=first,last=last,
                events=[dict(step=s,reader1=a,reader2=a) for s,a in pairs])


def records(t):
    hand,task,policy=t["hand"],t["task"],t["policy"]
    candidate=policy=="pour_guard_1"
    side=("left","right")[hand]
    template=next(row for row in demo() if row["side"]==side.capitalize())
    unit={f"e{i}{j}":int(i==j) for i in range(4) for j in range(4)}
    sign=1 if hand else -1
    old=False
    for step in range(1,59):
        dt=.02
        at=step*dt
        seq=t["run"]*1000+step
        valid=not (task=="gap" and 19<=step<=21)
        # Twelve noise samples, approach, acquire, lift, a quiet plateau,
        # 72 mm transport, settle on the desk, release and after-observation.
        y=.018*max(0,min(1,(step-15)/3,(36-step)/2))
        if task=="drag":
            y=0
        x=.072*max(0,min(1,(step-29)/5))*sign
        if task=="obstruction" and step>=34:
            y=-.004 if not candidate else 0
        held=15<=step<44
        if task=="early" and not candidate and step in (35,38):
            held=False
        if task=="obstruction" and not candidate and step>=34:
            held=False
        if task=="negative":
            held=not candidate and 15<=step<19
            x=y=0
        if task=="gap" and step>=19:
            held=False
        if task=="normal" and not candidate and t["day"]==2 and 44<=step<52:
            held=True
        owner=hand if held else -1
        if task=="handoff" and held and step>=34:
            owner=1-hand
        release="spring_drift" if task=="obstruction" else "tracking_lost" if task=="gap" else (
            "opened" if step>=44 else "opposition_lost")
        motion=pose(x,.05+y,0)
        noise=.00014*sin(step*.6+t["day"])
        palm=pose(x+.04*sign+noise,.05+y,.07,noise*17)
        detail=dict(schema="pour-evidence/1",build=t["build"],practice=t["mode"]=="practice",
                    bottomMm=1000*y,radiusMm=37.5,heightMm=100,
                    **{side+"Palm":palm,side+"Dot":.92 if task=="negative" else -.91,
                       side+"Near":3 if 13<=step<44 else 0})
        gap=-.4 if held else 9.
        row=dict(schema="tracked-training/1",source="synthetic/test",gripPolicy=policy,step=step,
                 mode=0,attempt=t["attempt"],id=t["id"],epoch=t["epoch"],owner=owner,secondHolder=-1,
                 observedAt=at,dynamicAt=at-.005,physicsDt=dt,stale=False,scorePaused=not valid,
                 trackedLeft=valid,trackedRight=valid,leftSequence=seq,rightSequence=seq,fresh=True,
                 support=3 if held else 0,grip="Held" if held else "Free",gripDetail=detail,
                 position=motion["position"],orientation=motion["rotation"],
                 releaseReason=release if old and not held else None,anchorDriftMm=27 if
                 task=="obstruction" and not candidate and step==34 else abs(sin(step*.32))*4,
                 **{side+"Pairs":int(owner==hand),side+"GapMm":gap,
                    side+"DigitMm":[gap,gap,4,6,9999]})
        old=held
        yield row
        if step==22 and task=="obstruction":
            for source in ("proxy","mesh"):
                for phase in ("before","after"):
                    yield dict(schema="grip-surface/1",step=step,attempt=t["attempt"],id=t["id"],
                               epoch=t["epoch"],hand=hand,area="lip",phase=phase,surface=source,
                               valid=True,gapMm=-5 if phase=="before" else (-.3 if source=="mesh" else -1))
        if step==28 and task=="gap":
            continue
        yield dict(schema="bare-check/2",phase="FixedUpdate",jointSequence=seq,origin=unit,
                   side=side.capitalize(),step=step,epoch=t["epoch"],valid=valid,t=at,
                   crossGap=-.004 if step in (21,22) else .055)
        pose_row=dict(template,build=t["build"],frame=step,dynamicSequence=seq,time=at,
                      receivedTime=at-.005,clock="realtimeSinceStartup",trackingToWorld=unit,
                      isRigidOrigin=True,modelVisible=valid)
        for layer in ("tracked","corrected"):
            poses=[]
            for i,v in enumerate(template[layer]):
                p=v["position"]
                rel_x=(p["x"]-.066*sign)
                if i==5 and step in (18,19):
                    rel_x=(.030 if step==19 and layer=="tracked" else .042)*sign
                poses.append(pose(x+rel_x,.05+y+p["y"],p["z"]))
            pose_row[layer]=poses
        yield pose_row


def fixture(folder):
    plan=[]
    for pair,(day,task,hand,mode) in enumerate(((1,"early",0,"assessment"),(1,"normal",1,"assessment"),
           (1,"negative",0,"assessment"),(2,"normal",1,"assessment"),(1,"obstruction",1,"practice"),
           (1,"gap",0,"practice"),(1,"handoff",1,"practice"),(1,"drag",0,"practice"),
           (2,"early",0,"assessment")),1):
        for b,policy in enumerate(("baseline","pour_guard_1")):
            i=len(plan)+1
            t=dict(run=i, pair=pair, order=1+(pair+b)%2, repeat=1, day=day, task=task, operator=1,
                   hand=hand,mode=mode,policy=policy,build="synthetic-1",assisted=False,setup=1,
                   calibration=day,restS=30,device=1,attempt=i,id=601+hand,epoch=1,quietThrough=12)
            plan.append(t)
            if day==2 and task=="early":
                t.update(missing="no_record")
                continue
            if task=="gap":
                t["actions"]=[dict(kind="hint",step=15),dict(kind="retry",step=29)]
            path=folder/f"run-{i:02}.ndjson"
            with path.open("x",encoding="utf-8") as out:
                for r in records(t):
                    print(json.dumps(r,separators=(",",":")),file=out)
            t.update(log=path.name,sha256=hashlib.sha256(path.read_bytes()).hexdigest())
            windows=[]
            if task=="negative":
                windows=[window("avoid",13,44,(13,"avoid"))]
            elif task in ("normal","early"):
                events=[(34,"carry")]
                if task=="early" and not b:
                    events+=[(35,"accident"),(36,"grasp"),(38,"accident"),(39,"grasp")]
                windows=[window("carry",34,43,*events),window("open",44,58,(44,"place"))]
            elif task=="gap":
                windows=[window("carry",15,38,(15,"grasp"),(19,"lost"))]
            elif task=="handoff":
                windows=[window("carry",15,38,(15,"grasp"),(34,"accident"))]
                windows[0]["events"][1]["reader2"]="place"
            t["annotation"]=dict(source="synthetic",windows=windows,
                                  **{k:t[k] for k in ("build","hand","sha256","attempt","epoch","id")})
    path=folder/"study.json"
    path.write_text(json.dumps(dict(schema="grip-study/1",source="synthetic/test",runs=plan),indent=2))
    return path
