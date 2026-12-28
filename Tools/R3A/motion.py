"""Event times and wrist samples are independent observations. All intervals are half open."""
import math
from itertools import groupby
from statistics import median
from .contract import aligned, audit, key, point, finite, METHOD

INTERRUPT = {"lost","stop","tracking_lost","disconnect","gap","focus_lost"}


def trajectory(samples):
    lengths = [math.dist(a["p_m"],b["p_m"]) for a,b in zip(samples,samples[1:])]
    dt = [(b["t_us"]-a["t_us"])/1e6 for a,b in zip(samples,samples[1:])]
    if not dt or min(dt)<=0:
        return {}
    speed = [l/d for l,d in zip(lengths,dt)]
    plateau = [v for v,_ in groupby(round(x,10) for x in speed)]
    peaks = sum(a<b>c for a,b,c in zip(plateau,plateau[1:],plateau[2:]))
    straight = math.dist(samples[0]["p_m"],samples[-1]["p_m"])
    length = sum(lengths)
    return dict(length_mm=length*1000,straight_mm=straight*1000,
                efficiency=straight/length if length else None,peak_m_s=max(speed),
                speed_peaks=peaks,median_hz=1/median(dt))


def union(intervals):
    out=[]
    for a,b in sorted(intervals):
        if b<=a:
            continue
        if out and a<=out[-1][1]:
            out[-1][1]=max(b,out[-1][1])
        else:
            out.append([a,b])
    return out


def support(rows):
    ev=[r for r in rows if r.get("name") in ("support_start","support_end")]
    if not ev or not aligned(ev) or not all(r["valid"] for r in ev):
        return None
    starts={}
    spans={"L":[],"R":[]}
    for r in sorted(ev,key=lambda r:r["t_us"]):
        side=r["hand"]
        if side not in spans:
            return None
        if r["name"]=="support_start":
            if side in starts:
                return None
            starts[side]=r["t_us"]
        else:
            if side not in starts or r["t_us"]<=starts[side]:
                return None
            spans[side].append((starts.pop(side),r["t_us"]))
    if starts or not all(spans.values()):
        return None
    left,right=spans.values()
    common=union((max(a,c),min(b,d)) for a,b in left for c,d in right)
    total=sum(b-a for a,b in union(left+right))
    if not total:
        return None
    overlap=sum(b-a for a,b in common)
    lead=(left[0][0]-right[0][0])/1e6
    return dict(intersection_s=overlap/1e6,union_s=total/1e6,iou=overlap/total,
                left_minus_right_s=lead,intervals_us=common,first="L" if lead<0 else "R" if lead>0 else "both")


def analyse(rows):
    flags=audit(rows)
    order=sorted(rows,key=lambda r:r["t_us"])
    events=[r for r in order if r["kind"]=="event"]
    def event(*names):
        return next((r for r in events if r["name"] in names),None)
    start,end=event("reach_start"),event("first_contact")
    grip,place=event("stable_grip"),event("placed")
    ret=event("Return","returned","return_end")
    cue=event("Cue","cue","prompt")
    outcome=next((r["outcome"] for r in reversed(events) if r.get("outcome")),None)
    first=rows[0]
    sides={r["hand"] for r in rows if r["hand"]!="none"}
    side="both" if len(sides)>1 else next(iter(sides),"none")
    context=dict(session=first["session"],trial=first["trial"],task=first.get("task","fixture"),
                 source=first["source"],hand=side,assist="|".join(sorted({r["assist"] for r in rows})))
    result={}
    def add(name,val,unit,why="",n=None,total=None,hand=None,method=METHOD):
        result[name]=dict(context,hand=hand or side,metric=name,value=val,unit=unit,valid=val is not None,
                          reason="" if val is not None else why or "unavailable",
                          n_valid=len(rows)-len(flags) if n is None else n,
                          n_total=len(rows) if total is None else total,method=method)
    def interval(a,b):
        if not a or not b:
            return "missing_event"
        if not aligned([a,b]):
            return "clock_unmapped"
        if b["t_us"]<a["t_us"]:
            return "clock_backwards"
        if a.get("object_id") and b.get("object_id") and a["object_id"]!=b["object_id"]:
            return "object_changed"
        for r in events:
            if a["t_us"]<=r["t_us"]<=b["t_us"]:
                if r["name"] in INTERRUPT:
                    return "interrupted"
                if key(r) in flags:
                    return flags[key(r)][0]
        return ""
    def duration(name,a,b):
        why=interval(a,b)
        add(name,None if why else (b["t_us"]-a["t_us"])/1e6,"s",why)
    duration("reaction_s",cue,start)
    duration("duration_s",start,end)
    duration("contact_stable_s",end,grip)
    duration("stable_placed_s",grip,place)
    duration("return_s",end,ret)
    stop=next((r for r in events if grip and r["t_us"]>=grip["t_us"] and
               r["name"] in ("release","drop","lost","ownership_change","tracking_lost","stop")),None)
    duration("stable_s",grip,stop)
    drops=0
    releasing=False
    for r in events:
        if r["name"] in ("stable_grip","Acquired"):
            releasing=False
        if r["name"]=="release":
            releasing=True
        if r["name"]=="drop" and not releasing and not r.get("intentional",False):
            drops+=1
    # Absence of an observed event is not a physical sensor measurement.
    for name,number in (("drop_events",drops),("lost_events",sum(r["name"] in INTERRUPT for r in events)),
                        ("ownership_changes",sum(r["name"]=="ownership_change" for r in events))):
        add(name,number if events else None,"events","no_events",method="observed_events")
    add("grasp_success",1 if grip and end and not interval(end,grip) else None,
        "flag","no_stable_evidence")
    lateral=None if event(*INTERRUPT) or any(key(r) in flags for r in events) else support(rows)
    for name,unit in (("intersection_s","s"),("union_s","s"),("iou","ratio"),("left_minus_right_s","s")):
        add(name,lateral[name] if lateral else None,unit,"support_unavailable_or_unaligned")
    tracks=[]
    def segment(a,b,hand,prefix):
        wrist=[r for r in rows if r["kind"]=="motion" and r["hand"]==hand and r.get("point")=="wrist"]
        partial=[r for r in wrist if (not a or r["t_us"]>=a["t_us"]) and (not b or r["t_us"]<=b["t_us"])]
        why=interval(a,b)
        if not wrist:
            why="missing_wrist"
        if partial and not aligned(partial+[r for r in (a,b) if r]):
            why="clock_unmapped"
        frames={r.get("frame") for r in partial}
        if len(frames)>1 or (partial and not all(frames)):
            why="frame_changed"
        if len({r["stream"] for r in partial})>1:
            why="multiple_tracks"
        bad=next((flags[key(r)][0] for r in partial if key(r) in flags),None)
        if bad:
            why=bad
        good=[r for r in partial if r["valid"] and point(r.get("p_m"))]
        dt=[y["t_us"]-x["t_us"] for x,y in zip(good,good[1:])]
        if dt and min(dt)<=0:
            why="nonincreasing_motion_time"
        rate=wrist[0].get("hz") if wrist else None
        if not why and dt and finite(rate) and rate>0 and max(dt)>1.5e6/rate:
            why="time_gap"
        if not why and (len(good)<2 or good[0]["t_us"]!=a["t_us"] or good[-1]["t_us"]!=b["t_us"]):
            why="incomplete_boundaries"
        calc={} if why else trajectory(good)
        for name,unit in (("length_mm","mm"),("straight_mm","mm"),("efficiency","ratio"),
                          ("peak_m_s","m/s"),("speed_peaks","count"),("median_hz","Hz")):
            add(prefix+name,calc.get(name),unit,why or "zero_path",len(good),len(partial),
                hand,method="wrist_raw_dt_no_interpolation")
        if not why:
            tracks.append(dict(segment=prefix or "reach",hand=hand,frame=good[0]["frame"],
                               nature=good[0]["nature"],points=[[r["t_us"],*r["p_m"]] for r in good]))
    for hand in (("L","R") if side=="both" else (side,)):
        prefix=hand+"_" if side=="both" else ""
        segment(start,end,hand,prefix)
        if ret or context["task"].lower()=="touch":
            segment(end,ret,hand,prefix+"return_")
    # Only hand-relative object positions can support slip measurements.
    samples=[r for r in order if r["kind"]=="motion" and grip and stop and
             grip["t_us"]<=r["t_us"]<=stop["t_us"] and r.get("object_in_hand_m") is not None]
    def continuous(points):
        if not points or any(key(r) in flags for r in points) or not aligned(points):
            return False
        if len({(r["stream"],r.get("object_id"),r["hand"],r.get("frame")) for r in points})!=1:
            return False
        rate=points[0].get("hz")
        return all(b["seq"]==a["seq"]+1 and 0<b["t_us"]-a["t_us"]
                   and (not finite(rate) or rate<=0 or b["t_us"]-a["t_us"]<=1.5e6/rate)
                   for a,b in zip(points,points[1:]))
    relative=(len(samples)>1 and continuous(samples) and not interval(grip,stop) and aligned([grip,*samples,stop])
              and samples[0]["t_us"]==grip["t_us"] and samples[-1]["t_us"]==stop["t_us"]
              and all(point(r["object_in_hand_m"]) and r.get("object_id")==grip.get("object_id")
                      and r["hand"]==grip["hand"] for r in samples))
    add("slip_mm",max(math.dist(s["object_in_hand_m"],samples[0]["object_in_hand_m"])
                       for s in samples)*1000 if relative else None,"mm","missing_relative_pose")
    depths=[r for r in order if finite(r.get("depth_mm"))]
    depth_ok=continuous(depths) and not event(*INTERRUPT)
    add("depth_mm",max(0,max(r["depth_mm"] for r in depths)) if depth_ok else None,
        "mm","no_valid_depth")
    longest=current=0
    for a,b in zip(depths,depths[1:]):
        current=current+b["t_us"]-a["t_us"] if min(a["depth_mm"],b["depth_mm"])>0 else 0
        longest=max(current,longest)
    add("penetration_s",longest/1e6 if depth_ok and len(depths)>1 else None,"s","no_contiguous_depth")
    angles={}
    for r in rows:
        if r.get("calibration_id") and r.get("axis_definition") and r["valid"] and finite(r.get("angle_deg")):
            k=(r["hand"],r["axis_definition"],r["nature"],r["calibration_id"])
            angles.setdefault(k,[]).append(r["angle_deg"])
    for (h,axis,nature,cal),vals in angles.items():
        add(f"rom_{h}_{axis}_{nature}_{cal}",max(vals)-min(vals) if len(vals)>1 and not flags else None,
            "deg","insufficient_calibrated_angles",len(vals),len(vals),h,"calibrated_axis_range")
    if not angles:
        add("rom_deg",None,"deg","no_calibrated_joint_angles")
    add("trunk_compensation",None,"deg","no_calibrated_trunk_reference")
    return dict(context=context,metrics=list(result.values()),support=lateral,tracks=tracks,
                outcome=outcome,retry=first.get("retry"),object_id=(end or {}).get("object_id"))


def fixture(rows):
    metrics={m["metric"]:m for m in analyse(rows)["metrics"]}
    return dict(valid=metrics["efficiency"]["valid"],reason=metrics["efficiency"]["reason"],
                **{k:metrics[k]["value"] for k in ("duration_s","length_mm","straight_mm","efficiency","grasp_success")})
