"""Preserve a closed, failed synthetic E50 take. Write only to its take directory.

python -B -X utf8 analyze_fail.py ../WinA2/L03/player.log
Exit 0 means that the diagnostic completed. It never marks a journey as passed.
"""
import argparse
import csv
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import sys

from check_take import csv_rows, data, once, read, records, require, verify_drive, verify_order


TERMINAL = re.compile(r"^\[E50Demo\] (PASS|FAIL) route=(B|K|L|retry) frame=(\d+) last=(\S+) reason=(.*?) trial=(.*)$",re.M)
RECORDER = re.compile(r"^\[A-Record\] (PASS|FAIL) frames=(\d+) errors=(\d+) reason=(.*)$",re.M)
FILES = ("session.json","drive.csv","events.csv","timeline.csv","input_sources.csv",
         "motion.csv","station-index.ndjson","summary.json")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_csv(path, rows):
    with path.open("w",encoding="utf-8-sig",newline="") as f:
        writer=csv.DictWriter(f,fieldnames=list(dict.fromkeys(k for row in rows for k in row)))
        writer.writeheader()
        writer.writerows(rows)


def trial_files(path,raw,backup):
    outcome,route,frame,phase,reason,location=once(TERMINAL.findall(raw),"E50 terminal")
    sha=once(re.findall(r"^\[A-Record\] ([0-9a-f]{40}) input=synthetic desktop ",raw,re.M),"SHA")
    archive=path.parent/"e50-source"
    trial=Path(location.strip()).resolve()
    sid=trial.name
    require(trial.parent.name=="Wheelchair" and re.fullmatch("[a-f0-9]{32}",sid),"unexpected trial")
    require(not backup or outcome=="FAIL","target must be an E50 failure")
    if backup: archive.mkdir(exist_ok=True)
    require(archive.resolve().parent==path.parent.resolve(),"unexpected archive path")
    sources=[trial/name for name in FILES]
    orders=[]
    for file,session,epoch in re.findall(r"^\[E50Demo\] order=(.+?) session=([a-f0-9]{32}) epoch=(\d+) input=Synthetic",raw,re.M):
        order=Path(file).resolve()
        require(order.parent==trial.parent.parent/"GooseBreakfast" and
                re.fullmatch(r"order-[a-f0-9]{32}\.jsonl",order.name),"unexpected order path")
        require(session==sid and int(epoch)==len(orders)+1,"wrong order identity")
        orders.append(order.name)
        sources.extend((order,order.with_suffix(".result.json")))
    files={p.name:p if p.is_file() else archive/p.name for p in sources}
    details=json.loads(read(files["session.json"]))
    data(details,trial_id=sid,input_source="SyntheticMouse",build_sha=sha,motion_source="simulated")
    hashes={}
    for name,p in files.items():
        if not p.exists():continue
        require(p.resolve().parent==p.parent.resolve(),"unexpected link")
        hashes[name]=digest(p)
        if backup:
            out=archive/name
            if not out.exists():
                with out.open("xb") as dst:dst.write(p.read_bytes())
            require(digest(out)==hashes[name],"archive mismatch "+name)
            files[name]=out
    info=dict(take=path.parent.name,route=route,journey=outcome,frame=int(frame),phase=phase,reason=reason,
              session=sid,build_sha=sha,trial=str(trial),input=details["input_source"],
              sha256=hashes,missing=sorted(set(files)-set(hashes)))
    return info,files,details,orders


def drive_data(info,files,details):
    drive=csv_rows(files["drive.csv"])
    inputs=csv_rows(files["input_sources.csv"])
    events=csv_rows(files["events.csv"])
    clock=csv_rows(files["timeline.csv"])
    physics=[row for row in clock if row["event"]=="physics"]
    require(len(drive)==len(inputs)==len(physics)>0,"drive/physics/input row counts differ")
    gaps=[]
    dt=details["fixed_dt_s"]
    for i,(sample,source,t) in enumerate(zip(drive,inputs,physics)):
        data(sample,trial_id=info["session"],input_source="SyntheticMouse")
        data(source,trial_id=info["session"],valid=sample["valid"],t_us=sample["t_us"])
        data(t,trial_id=info["session"],physics_tick=str(i),t_us=sample["t_us"],valid=sample["valid"])
        require(abs(int(sample["t_us"])-i*dt*1e6)<=1,"non-contiguous physics time")
        gaps.append(1000*(float(t["unity_time_s"])-float(physics[i-1]["unity_time_s"])) if i else 0)
    for e in events:data(e,trial_id=info["session"])
    ages=[1000*float(p["age_s"]) for p in drive]
    timeout=1000*details["chair_profile"]["timeout"]
    invalid=[i for i,p in enumerate(drive) if p["valid"]=="False"]
    late=[i for i,age in enumerate(ages) if age>timeout]
    info.update(steps=len(drive),timeout_ms=timeout,max_age_ms=round(max(ages),4),
                max_real_dt_ms=round(max(gaps),4),invalid_steps=invalid,over_timeout_steps=late,
                input_losses=sum(e["event_type"]=="input_lost" for e in events))
    return drive,inputs,events,physics,ages,gaps


def order_data(info,files,orders):
    details=[]
    for n,name in enumerate(orders,1):
        result=Path(name).with_suffix(".result.json").name
        rows=[]
        try:
            rows=records(files[name])
            item=verify_order(rows,json.loads(read(files[result])),info["route"],info["session"],n,
                              info["route"]=="retry" and n==1)
            item.update(log=name,result=result)
        except (ValueError,KeyError,OSError) as exc:
            item=dict(epoch=n,log=name,error=str(exc),last=rows[-1].get("action") if rows else None)
        details.append(item)
    return details


def expected_cancellation(info,pairs,station,drive):
    # The retry route intentionally sends Esc at 1/2. Any other input loss
    # (including a stale sample during that epoch) is still unexpected.
    if info["route"]!="retry" or not pairs or pairs[0].get("status")!="aborted":return []
    return [r["physicsStep"] for r in station if r["kind"]=="cancel" and r["epoch"]==1
            and r["reason"]=="interrupted" and r["physicsStep"] in info["invalid_steps"]
            and r["sourceTime"]==int(drive[r["physicsStep"]]["t_us"])
            and float(drive[r["physicsStep"]]["age_s"])==0]


def compare(log,sha,route,tick):
    raw=read(log)
    rc=int(read(log.parent/"exit.txt"))
    rec=RECORDER.findall(raw)
    summary=dict(take=log.parent.name,exit=rc)
    if not rec:return dict(**summary,audit="missing recorder terminal")
    status,frames,errors,reason=once(rec,"recorder")
    summary.update(recorder=status,frames=int(frames),errors=int(errors),recorder_reason=reason)
    if not TERMINAL.search(raw):return dict(**summary,audit="no E50 terminal")
    info,files,settings,orders=trial_files(log,raw,False)
    require(info["build_sha"]==sha,"different build SHA")
    drive,inputs,events,physics,ages,gaps=drive_data(info,files,settings)
    for k in ("route","session","journey","steps","timeout_ms","max_age_ms","max_real_dt_ms","input_losses"):
        summary[k]=info[k]
    summary.update(invalid_count=len(info["invalid_steps"]),late_count=len(info["over_timeout_steps"]))
    if route==info["route"] and tick<len(drive):
        summary.update(matched_tick=tick,age_ms=round(ages[tick],4),real_dt_ms=round(gaps[tick],4),
                       x_m=drive[tick]["x_m"],z_m=drive[tick]["z_m"],v_mps=drive[tick]["actual_v"])
    if info["journey"]=="FAIL":return dict(**summary,audit="failed journey")
    require(rc==0 and status=="PASS" and int(errors)==0,"player or recorder failed")
    check=json.loads(read(log.parent/"e50-check.json"))
    data(check,passed=True,route=info["route"],session=info["session"],build_sha=sha,frames=int(frames))
    pairs=order_data(info,files,orders)
    require(len(pairs)==(2 if info["route"]=="retry" else 1) and not any("error" in x for x in pairs),"order mismatch")
    station=records(files["station-index.ndjson"])
    report=verify_drive(drive,inputs,events,station,
                        json.loads(read(files["summary.json"])),info["session"],sha,pairs)
    expected=expected_cancellation(info,pairs,station,drive)
    require(info["invalid_steps"]==expected and info["input_losses"]==len(expected)
            and not info["over_timeout_steps"],"unexpected lost or stale input")
    data(check,orders=json.loads(json.dumps(pairs)),**report)
    require(set(check["sha256"])==set(files)-{"motion.csv","timeline.csv"},"missing archived evidence")
    for name,h in check["sha256"].items():
        require(digest(log.parent/"e50-source"/name)==h==info["sha256"][name],"archive mismatch "+name)
    return dict(**summary,audit="verified",reverse_m=report["reverse_m"],expected_cancel_ticks=expected)


def diagnose(log):
    raw=read(log)
    out=log.parent
    info,files,settings,orders=trial_files(log,raw,True)
    info["log_sha256"]=digest(log)
    info["recorder"]=once(RECORDER.findall(raw),"recorder")
    info["exit"]=int(read(out/"exit.txt"))
    info["orders"]=order_data(info,files,orders)
    station=[]
    if files["station-index.ndjson"].exists():
        station=records(files["station-index.ndjson"])
        for r in station:data(r,runId=info["session"],session=info["session"],build=info["build_sha"])
        info["station"]=[(r["kind"],r["physicsStep"],r["epoch"]) for r in station if r["kind"]!="locked"]
    info["summary"]=json.loads(read(files["summary.json"]))
    data(info["summary"],trial=info["session"],source="simulated")
    drive,inputs,events,physics,ages,gaps=drive_data(info,files,settings)
    info["events"]=events
    by_time={}
    for e in events:by_time.setdefault(e["t_us"],[]).append(e["event_type"])
    table=out/"frames"/"frames.tsv"
    with table.open(encoding="utf-8-sig",newline="") as f:
        images=list(csv.DictReader(f,delimiter="\t"))
    info["frames_sha256"]=digest(table)
    require(len(images)==int(info["recorder"][1]),"capture count mismatch")
    # Input first offered in Update(grip) is used by the following FixedUpdate.
    # Check this independently against the fixed-time slope and recorded tail.
    start=next(i for i,p in enumerate(images) if p["phase"]=="grip")+1
    require(start+len(drive)==len(images),"cannot map fixed steps to captured images")
    for i,p in enumerate(images[start:]):
        t=float(p["fixedTime"])-float(images[start]["fixedTime"])
        require(int(p["image"])==i+start and abs(t-int(drive[i]["t_us"])*1e-6)<.000002,
                "discontinuous frame-to-physics alignment")
    terminal=next(i for i,p in enumerate(images) if int(p["sourceFrame"])==info["frame"])-start
    require(0<=terminal<len(drive),"failure outside trial")
    expected=expected_cancellation(info,info["orders"],station,drive)
    info["expected_cancel_ticks"]=expected
    first=next((i for i in info["invalid_steps"] if i<=terminal and i not in expected),terminal)
    def sample(i):
        p=drive[i]
        image=start+i
        row=images[image]
        entry=dict(tick=i,image=image,unityFrame=row["unityFrame"],sourceFrame=row["sourceFrame"],
                   phase=row["phase"],fixedTime=row["fixedTime"],t_us=int(p["t_us"]),
                   simulation_dt_ms=(int(p["t_us"])-int(drive[i-1]["t_us"]))/1000 if i else None,
                   realtime_s=float(physics[i]["unity_time_s"]),real_dt_ms=round(gaps[i],4) if i else None,
                   age_ms=round(ages[i],4),over_timeout=ages[i]>info["timeout_ms"],
                   evidence=inputs[i]["evidence"],events="|".join(by_time.get(p["t_us"],())))
        for key in ("valid","authorized","x_m","z_m","yaw_deg","cmd_v","actual_v","stick_x","stick_y"):
            entry[key]=p[key]
        # The frame just before the step is encoded at WaitForEndOfFrame.
        # These file times are collateral observations, not IO duration.
        a,b=[table.parent/f"{k:06d}.jpg" for k in (image-2,image-1)]
        if a.is_file() and b.is_file():
            t=b.stat().st_mtime_ns
            entry.update(prev_jpg=b.name,prev_jpg_utc=datetime.fromtimestamp(t/1e9,timezone.utc).isoformat(),
                         prev_jpg_gap_ms=round((t-a.stat().st_mtime_ns)/1e6,4))
        return entry
    recovered=next((i for i in range(first+1,len(drive)) if drive[i]["valid"]=="True"),None)
    info.update(terminal_tick=terminal,first_invalid_or_terminal=sample(first),terminal_sample=sample(terminal),
                preceding_sample=sample(first-1) if first else None,
                first_valid_again=sample(recovered) if recovered and first in info["invalid_steps"] else None)
    evidence=info["first_invalid_or_terminal"]
    timed_out=evidence["over_timeout"] and evidence["valid"]=="False" and "input_lost" in evidence["events"]
    info["diagnosis"]="age exceeded timeout at input_lost" if timed_out else "inconclusive"
    info["clock_note"]=("SyntheticMouse on WindowsPlayer. The drive clock is simulated physics time. "
        "Unity timeline uses realtimeSinceStartupAsDouble. JPEG modification times are wall clock observations "
        "and cannot distinguish rendering, encoding, scheduling and disk IO delays.")
    write_csv(out/"e50-window.csv",[sample(i) for i in range(max(0,first-25),min(len(drive),first+26))])
    comparisons=[]
    for other in sorted(out.parent.glob("*/player.log")):
        if not (other.parent/"exit.txt").is_file():continue
        try:row=compare(other,info["build_sha"],info["route"],first)
        except Exception as exc:row=dict(take=other.parent.name,audit="inconsistent",error=str(exc))
        comparisons.append(row)
    write_csv(out/"e50-same-build.csv",comparisons)
    info["batch"]=comparisons
    (out/"e50-failure.json").write_text(json.dumps(info,indent=2,ensure_ascii=False),encoding="utf8")
    print(info["diagnosis"],json.dumps(evidence,ensure_ascii=False))
    for r in comparisons:print(r["take"],r["audit"],r.get("error",""),r.get("max_age_ms",""))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log",type=Path)
    args=parser.parse_args()
    try:diagnose(args.log.resolve(strict=True))
    except Exception as exc:
        print(f"incomplete diagnosis: {type(exc).__name__}: {exc}",file=sys.stderr)
        sys.exit(2)
