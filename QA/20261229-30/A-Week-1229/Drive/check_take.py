"""Cross-check one Windows E50 recording against C's drive/permit files and D's raw order logs.

Run python -B check_take.py <take>/player.log [--expect-sha SHA] [--route retry].
The player must have closed. Exit 2 means inconsistent or incomplete evidence.
"""
from pathlib import Path
import argparse
import csv
import hashlib
import json
import math
import re
import sys


def require(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    return path.read_text(encoding="utf-8-sig")


def csv_rows(path):
    with path.open(encoding="utf-8-sig",newline="") as src:
        return list(csv.DictReader(src))


def records(path):
    return [json.loads(s) for s in read(path).splitlines() if s.strip()]


def once(rows, label):
    require(len(rows)==1,f"{label}: expected one, found {len(rows)}")
    return rows[0]


def data(row, **expected):
    for key, value in expected.items():
        require(row.get(key)==value,f"{key} expected {value}, got {row.get(key)}")


def verify_order(rows, result, route, session, epoch, cancel):
    level,layout,task,goal={"B":(5,"Clear","cup",1),"K":(2,"Blocked","blocked_cup",1),
        "L":(3,"Side","cup_toast",2),"retry":(3,"Side","cup_toast",2)}[route]
    require(rows,"empty order")
    require(rows[0]["action"]=="start" and rows[0]["slot"]==0 and rows[0]["ticket"]==0 and rows[0]["ms"]==0,
            "order must start from zero")
    end="aborted" if cancel else "complete"
    require(rows[-1]["action"]==end and sum(r["action"] in {"complete","aborted"} for r in rows)==1,"terminal count")
    count=0
    tickets=[]
    prev=-1
    for n,row in enumerate(rows,1):
        data(row,runId=session,session=session,epoch=epoch,seq=n,source="Synthetic",level=level,layout=layout,
             permission="linked",assistance="mouse_lift",clock="monotonic-ms",goal=goal,slot=count,
             platform="WindowsPlayer",build=rows[0]["build"],seed=74)
        require(row["ms"]>=prev and row["ms"]==row["activeMs"],f"clock at order seq {n}")
        prev=row["ms"]
        require(row["action"] not in {"cancel","recover","view_reset"},f"unexpected interruption in order {epoch}")
        if row["action"]=="confirm":
            expected_id=601 if count==0 else 602
            require(row["objectId"]==expected_id and row["ticket"]>0 and row["ticket"] not in tickets,"duplicate/wrong item")
            ticket=row["ticket"]
            events=[r for r in rows[:n] if r["ticket"]==ticket and r["objectId"]==expected_id]
            phases=["contact","stable","lift","enter","release","settling","rest","confirm"]
            require([r["action"] for r in events]==phases,"hold/settle phases do not match")
            require(events[1]["ms"]-events[0]["ms"]>=80 and events[2]["ms"]<events[4]["ms"] and
                    events[-1]["ms"]-events[-2]["ms"]>=240,"unstable item confirmed")
            tickets.append(ticket)
            count+=1
    require(count==(1 if cancel else goal),"confirmation count")
    rejects=[(r["objectId"],r["reason"],r["slot"]) for r in rows if r["action"]=="reject"]
    expected=[]
    if route=="K":
        expected=[(601,"blocked",0)]
        cleared=once([r for r in rows if r["action"]=="cleared"],"box cleared")
        require(cleared["boxMm"]>=145 and cleared["seq"]<next(r["seq"] for r in rows if r["action"]=="contact"),
                "took cup before clearing box")
    if goal==2:
        expected=[(602,"wrong_item",0)]
        if not cancel:expected.append((601,"duplicate",1))
    require(rejects==expected,"input rejection mismatch "+str(rejects))
    data(result,session=session,runId=session,epoch=epoch,task=task,layout=layout,seed=74,
         input="Synthetic",permit="C.station",mode="linked",source="D",kind="result",
         status="aborted" if cancel else "ended",reason="interrupted" if cancel else "placed",
         handsFree=True,pending=False,attempt=rows[-1]["attempt"],holdId=str(rows[-1]["ticket"]))
    return dict(epoch=epoch,level=level,task=task,rejections=rejects,confirmed=count,status=result["status"],
                reason=result["reason"],goal=goal,order_ms=rows[-1]["ms"],build_guid=rows[0]["build"])


def verify_drive(drive,sources,events,idx,summary,session,sha,orders):
    count=len(orders)
    data(summary,trial=session,source="simulated",reached_dock=True,has_park=True,
         table_entries=count,regrips=1,departures=1,drive_input="Mouse")
    require(summary["vehicle"].startswith("E50") and not summary["first_hit"],"collision or wrong vehicle")
    require(len(drive)==len(sources)>0 and events and idx,"missing motion or permit rows")
    for n,(p,s) in enumerate(zip(drive,sources)):
        data(p,trial_id=session,input_source="SyntheticMouse")
        data(s,trial_id=session,t_us=p["t_us"],valid=p["valid"],input_source="Mouse")
        require(abs(int(p["t_us"])-n*20000)<=1,f"drive discontinuity {n}")
        require(all(math.isfinite(float(p[k])) for k in ("x_m","z_m","actual_v","actual_yaw_rate","yaw_deg","age_s")),
                "nonfinite drive sample")
        if n:
            prev=drive[n-1]
            dx=float(p["x_m"])-float(prev["x_m"])
            dz=float(p["z_m"])-float(prev["z_m"])
            # drive.csv exports rounded floats. A stopped axle is checked
            # separately using the exact serialized station pose below.
            require(abs(math.hypot(dx,dz)-abs(float(p["actual_v"])*.02))<.00001,
                    f"position discontinuity at {n}")
    require(float(drive[0]["x_m"])==float(drive[0]["z_m"])==0,"not a full approach")
    for n,e in enumerate(events,1):
        data(e,trial_id=session,event_id=str(n))
    def event(name):
        return [int(e["t_us"]) for e in events if e["event_type"]==name]
    door=once(event("door_cleared"),"door")
    require(not event("blocked_start") and len(event("drive_enabled"))==2,"collision or extra authorization")
    dock=event("docked")
    require(len(dock)==count and door<dock[0] and event("drive_enabled")[0]<door,"approach order")
    require([r["kind"] for r in idx if r["kind"]!="locked"]==
            (["enter","cancel"] if count==2 else [])+["enter","exit","reauthorized","first_motion"],
            "permit transition order")
    prior=-1
    for seq,r in enumerate(idx,1):
        data(r,runId=session,session=session,sequence=seq,vehicleId="E50",source="C",clock="physics",
             unit="us",platform="WindowsPlayer",build=sha,input="SyntheticMouse",device="Mouse")
        step=r["physicsStep"]
        require(prior<=step<len(drive) and r["sourceTime"]==int(drive[step]["t_us"]),"permit clock mismatch")
        prior=step
        require(1<=r["epoch"]<=count,"unmapped epoch")
    for n,item in enumerate(orders,1):
        trace=[r for r in idx if r["epoch"]==n and r["kind"] not in ("reauthorized","first_motion")]
        terminal="cancel" if item["status"]=="aborted" else "exit"
        require(len(trace)>2 and trace[0]["kind"]=="enter" and trace[-1]["kind"]==terminal,"bad epoch transitions")
        require(dock[n-1]<=trace[0]["sourceTime"],"permit before parking")
        if n<count:
            require(trace[-1]["sourceTime"]<dock[n],"restarted without parking")
            data(trace[-1],reason="interrupted")
        else:
            data(trace[-1]["result"],status="completed",reason="placed",task=item["task"],
                 session=session,epoch=n,pending=False,handsFree=True)
        for row in trace:
            data(row,docked=True,driveLocked=True,fresh=True,phase="table",axle=idx[0]["axle"],heading=idx[0]["heading"])
        locked=trace[1:-1]
        steps=[r["physicsStep"] for r in locked]
        require(steps==list(range(trace[0]["physicsStep"],trace[-1]["physicsStep"]+(terminal=="exit"))),
                "missing or repeated locked step")
        for step in steps:
            p=drive[step]
            data(p,authorized="False",valid="True")
            data(sources[step],evidence="DriveLocked")
            require(float(p["actual_v"])==float(p["actual_yaw_rate"])==0,"chair moved during order")
            require(abs(float(p["x_m"])-idx[0]["axle"]["x"])<.00001 and
                    abs(float(p["z_m"])-idx[0]["axle"]["z"])<.00001,"drive and C lock poses disagree")
        item.update(enter_step=trace[0]["physicsStep"],end_step=trace[-1]["physicsStep"],locked_steps=len(locked))
    arm,go=idx[-2:]
    data(arm,reason="regrip",fresh=True,driveLocked=False)
    data(go,fresh=True,driveLocked=False)
    require(orders[-1]["end_step"]<arm["physicsStep"]<go["physicsStep"],"movement before fresh regrip")
    require(event("drive_enabled")[-1]==arm["sourceTime"] and
            once(event("post_table_motion"),"post-order motion")==go["sourceTime"],"regrip event pairing")
    for p in drive[idx[0]["physicsStep"]:arm["physicsStep"]]:
        require(p["authorized"]=="False" and float(p["actual_v"])==float(p["actual_yaw_rate"])==0,
                "drive unlocked between orders")
    grip=drive[arm["physicsStep"]]
    data(grip,authorized="True",confirm="True",valid="True")
    require(math.hypot(float(grip["stick_x"]),float(grip["stick_y"]))<=.12,"grip away from centre")
    require(float(drive[go["physicsStep"]]["actual_v"])<0,"first movement not reverse")
    yaw=math.radians(arm["heading"])
    actual=(arm["axle"]["x"]-float(drive[-1]["x_m"]))*math.sin(yaw)+(arm["axle"]["z"]-float(drive[-1]["z_m"]))*math.cos(yaw)
    require(actual>.10 and float(drive[-1]["actual_v"])==0 and drive[-1]["authorized"]=="False","no stopped departure")
    return dict(drive_steps=len(drive),door_us=door,docked_us=dock,regrip_step=arm["physicsStep"],
                reverse_step=go["physicsStep"],reverse_m=round(actual,6),park_error_m=summary["park_error_m"])


def check(path,expect_sha=None,expect_route=None):
    raw=read(path)
    route,loc=once(re.findall(r"^\[E50Demo\] PASS route=(B|K|L|retry) .*? trial=([^\n]+)$",raw,re.M),"finished journey")
    require(not expect_route or route==expect_route,"wrong requested route")
    sha=once(re.findall(r"^\[A-Record\] ([0-9a-f]{40}) input=synthetic desktop ",raw,re.M),"recording SHA")
    require(not expect_sha or sha==expect_sha,"SHA mismatch")
    require("[E50Demo] FAIL" not in raw and "[A-Record] FAIL" not in raw,"rehearsal or recorder failure")
    frames=int(once(re.findall(r"^\[A-Record\] PASS frames=(\d+) errors=0 ",raw,re.M),"completed recorder"))
    trial=Path(loc.strip()).resolve(strict=True)
    session=trial.name
    require(trial.parent.name=="Wheelchair" and re.fullmatch("[a-f0-9]{32}",session),"unexpected trial folder")
    logged=re.findall(r"^\[E50Demo\] order=(.+?) session=([a-f0-9]{32}) epoch=(\d+) input=Synthetic",raw,re.M)
    require(len(logged)==(2 if route=="retry" else 1),"order count")
    details=json.loads(read(trial/"session.json"))
    data(details,trial_id=session,input_source="SyntheticMouse",build_sha=sha,motion_source="simulated",visual_revision="e50-v2.1")
    pairs=[]
    files=[trial/n for n in ("session.json","drive.csv","events.csv","input_sources.csv","station-index.ndjson","summary.json")]
    timeline=[]
    for n,(name,s,e) in enumerate(logged,1):
        source=Path(name).resolve(strict=True)
        require(source.parent==trial.parent.parent/"GooseBreakfast" and re.fullmatch(r"order-[a-f0-9]{32}\.jsonl",source.name),
                "unexpected order path")
        require(s==session and int(e)==n and source not in files,"session/epoch mismatch")
        result_path=source.with_suffix(".result.json")
        files.extend((source,result_path))
        row=records(source)
        result=json.loads(read(result_path))
        item=verify_order(row,result,route,session,n,n<len(logged))
        item.update(log=source.name,result=result_path.name)
        pairs.append(item)
        for step in row:
            timeline.append([n,"D",step["seq"],step["ms"],"order-ms",step["action"],step["reason"],
                             step["objectId"],step["ticket"],step["slot"]])
    station=records(trial/"station-index.ndjson")
    for step in station:
        if step["kind"]!="locked":
            timeline.append([step["epoch"],"C",step["sequence"],step["sourceTime"],"physics-us",
                             step["kind"],step["reason"],"","",""])
    report=verify_drive(csv_rows(trial/"drive.csv"),csv_rows(trial/"input_sources.csv"),csv_rows(trial/"events.csv"),
                        station,json.loads(read(trial/"summary.json")),session,sha,pairs)
    require(len(set(p["build_guid"] for p in pairs))==1,"different order builds")
    dest=path.parent/"e50-source"
    dest.mkdir(exist_ok=True)
    hashes={}
    for p in files:
        data_bytes=p.read_bytes()
        out=dest/p.name
        if out.exists():require(out.read_bytes()==data_bytes,"archive changed "+p.name)
        else:
            with out.open("xb") as f:f.write(data_bytes)
        hashes[p.name]=hashlib.sha256(data_bytes).hexdigest()
    with (path.parent/"e50-events.csv").open("w",encoding="utf-8-sig",newline="") as f:
        w=csv.writer(f)
        w.writerow(["epoch","source","seq","time","clock","event","reason","objectId","ticket","slotBeforeConfirm"])
        w.writerows(sorted(timeline,key=lambda row:(row[0],row[1],row[2])))
    return dict(passed=True,route=route,source="SyntheticMouse",build_sha=sha,session=session,frames=frames,
                trial=str(trial),orders=pairs,**report,sha256=hashes)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("log",type=Path)
    parser.add_argument("--expect-sha")
    parser.add_argument("--route",choices=("B","K","L","retry"))
    args=parser.parse_args()
    try: result=check(args.log,args.expect_sha,args.route)
    except Exception as exc:
        result={"passed":False,"failure":str(exc) or type(exc).__name__}
    (args.log.parent/"e50-check.json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf8")
    print(json.dumps({k:v for k,v in result.items() if k not in ("sha256","trial")},ensure_ascii=False))
    sys.exit(0 if result["passed"] else 2)
