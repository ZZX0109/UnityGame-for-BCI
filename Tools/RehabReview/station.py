"""Generate a W02 supervisor profile, or inspect the paired, same-frame wrist and tip locations."""
import argparse
from collections import Counter
from datetime import datetime, timezone
import json
import hashlib
import math
from pathlib import Path
from statistics import median

from protocol import digest, plan, scalar, stamp, verify
from review import read, require

POSES = ("neutral", "cross", "reach", "turn")
TIPS = (5, 10, 15, 20, 25)


def observation(config, locked, now):
    cal, cfg = config["calibration"], config["protocol"]
    verify(cal, config["current"], now)
    require(digest(plan(cal, cfg, now)) == digest(locked), "冻结计划和标定不匹配")
    require(cal["schema"] == "reach-cal/2" and cfg["scene"] == "w02-pour", "需要 W02 和桌前缘标定")
    require(cfg["gap_ms"] <= 150 and cfg["limit_ms"] >= cfg["gap_ms"], "请复核 W02 150 ms 帧龄上限")
    return dict(schema="w02-observation/1", source=cal["source"], scene=cfg["scene"],
                side=cfg["setup"]["side"], build=cfg["setup"]["build"], session=cfg["session"],
                plan=locked["fingerprint"], validFrom=math.ceil(stamp(cal["at"]).timestamp()*1000),
                expires=int(stamp(cal["expires"]).timestamp()*1000), limitMs=cfg["limit_ms"],
                restMs=cfg["rest_ms"], maxAgeMs=cfg["gap_ms"], lowMm=cal["workspace_mm"][0],
                highMm=cal["workspace_mm"][1])


def xyz(v):
    return [scalar(v[k], -100, 100) for k in "xyz"]


def transform(anchor):
    origin = xyz(anchor["origin"])
    x,y,z,w = [scalar(anchor["axes"][k], -1, 1) for k in "xyzw"]
    length = math.hypot(x,y,z,w)
    require(abs(length-1)<1e-4, "桌面方向不是单位四元数")
    x,y,z,w = (v/length for v in (x,y,z,w))
    # Dot with each local basis in tracking space (inverse of local-to-tracking).
    axes = ((1-2*(y*y+z*z),2*(x*y+z*w),2*(x*z-y*w)),
            (2*(x*y-z*w),1-2*(x*x+z*z),2*(y*z+x*w)),
            (2*(x*z+y*w),2*(y*z-x*w),1-2*(x*x+y*y)))
    def project(pose):
        delta = [1000*(v-o) for v,o in zip(xyz(pose["position"]), origin)]
        return [round(sum(a*b for a,b in zip(axis, delta)),4) for axis in axes]
    return project


def labels(ranges):
    result = []
    for name, bounds in ranges.items():
        require(name in POSES and len(bounds)==2)
        a,b = (scalar(v,0,2**31-1,True) for v in bounds)
        require(a<=b and all(b<i or a>j for i,j,_ in result), "姿势帧区间重叠或倒序")
        result.append((a,b,name))
    return result


def same_profile(actual,expected):
    require(set(actual)==set(expected),"运行参数不完整")
    for k,target in expected.items():
        if k in ("lowMm","highMm"):
            require(len(actual[k])==3 and all(math.isclose(scalar(x,-2000,2000),y,abs_tol=.0005)
                    for x,y in zip(actual[k],target)), "实际工作区与计划不符")
        else:
            require(type(actual[k]) is type(target) and actual[k]==target,"实际参数与计划不符")


def compare(config, locked, ranges, rows, journal=None):
    cal = config["calibration"]
    profile = observation(config,locked,stamp(cal["at"]))
    windows = labels(ranges)
    start = end = previous = scope = None
    output, errors, reasons = [], [], Counter()
    for row in rows:
        schema = row.get("schema")
        if schema=="w02-desk/1":
            require(start is None or end is not None, "上一会话未结束")
            if row["session"]!=profile["session"]:
                continue
            require(start is None and row["plan"]==profile["plan"], "重复会话或计划不同")
            same_profile(row["profile"],profile)
            contact_session = row["contactSession"]
            require(isinstance(contact_session,str) and contact_session,"缺少手部来源")
            project = transform(row)
            start = scalar(row["frame"],0,2**31-1,True)
            continue
        if start is None or end is not None:
            if schema=="w02-desk-end/1" and row["session"]==profile["session"]:
                raise ValueError("重复或孤立的结束标记")
            continue
        if schema=="w02-desk-end/1":
            require(row["session"]==profile["session"] and isinstance(row["reason"],str) and row["reason"])
            end = row["reason"]
            continue
        if "modelVisible" not in row or row.get("side")!=profile["side"]:
            continue
        key = (row["session"], row["source"], row["build"], row["clock"], row["trackingToWorld"])
        require(row["trial"]=="wrist02" and key[0]==contact_session and key[2]==profile["build"] and row["units"]=="m" and row["isRigidOrigin"] is True)
        require((key[1]=="synthetic" if profile["source"]=="synthetic" else key[1] in ("live","editor"))
                and key[3]=="realtimeSinceStartup" and (scope is None or scope==key), "来源、坐标或时钟变化")
        scope = key
        f = scalar(row["frame"],start,2**31-1,True)
        seq = scalar(row["dynamicSequence"],0,2**63-1,True)
        sample = scalar(row["time"],0,1e10)
        require(previous is None or (f>previous[0] and seq>=previous[1] and sample>=previous[2]),
                "重复帧或时钟回退")
        label = next((name for a,b,name in windows if a<=f<=b), "unlabelled")
        valid = row["valid"]
        require(len(valid)==26 and all(type(v) is bool for v in valid) and type(row["modelVisible"]) is bool)
        age = 1000*(sample-scalar(row["receivedTime"],-1,1e10))
        why = ("stale" if not 0<=age<profile["maxAgeMs"] else
               "duplicate" if previous and seq==previous[1] else
               "hidden" if not row["modelVisible"] else "missing" if not all(valid) else None)
        previous = (f,seq,sample)
        pair = dict(frame=f,pose=label,seq=seq,reason=why)
        output.append(pair)
        if why:
            reasons[why] += 1
            continue
        require(all(len(row[key])==26 for key in ("tracked","model","radii")))
        for layer in ("tracked","model"):
            pair[layer] = [project(row[layer][i]) for i in (0,*TIPS)]
        pair["tipRadiusMm"] = [None if not v else round(1000*v,4)
                               for v in (scalar(row["radii"][i],0,.1) for i in TIPS)]
        pair["modelDeltaMm"] = [round(math.dist(a,b),4) for a,b in zip(pair["tracked"],pair["model"])]
        pair["withinWorkspace"] = all(a<=x<=b for a,x,b in
            zip(profile["lowMm"],pair["tracked"][0],profile["highMm"]))
        if not pair["withinWorkspace"]:
            reasons["outside"] += 1
        else:
            errors.append(pair["modelDeltaMm"])
    require(start is not None, "未找到当前计划的工位标记")
    confirmed = False
    if journal is not None:
        records = list(journal)
        require(len(records) in (1,2), "观察日记损坏")
        opening = dict(schema="w02-journal/1", session=profile["session"], plan=profile["plan"],
                       event="started", complete=False)
        require(digest(records[0])==digest(opening), "日记与计划不符")
        if len(records)==2 and end:
            closing = dict(event="ended", reason=end, complete=end=="task_success")
            require(digest(records[1])==digest(closing),"日记与手部记录的结尾不一致")
            confirmed = True
    counts = Counter(r["pose"] for r in output if r.get("withinWorkspace"))
    return dict(schema="w02-station-report/1",source=scope[1] if scope else None,session=profile["session"],
                side=profile["side"],plan=profile["plan"],end=end,taskSuccess=end=="task_success",
                journalConfirmed=confirmed,complete=confirmed and end=="task_success" and bool(errors),
                units="mm",order=["wrist","thumb","index","middle","ring","little"],usable=len(errors),
                medianModelDeltaMm=[median(c) for c in zip(*errors)] if errors else None,
                observed=dict(counts),missingPoses=[v for v in POSES if not counts[v]],
                exclusions=dict(reasons),frames=output,deviceAccepted=False)


def write_profile(path,result):
    checksum=path.with_name(path.name+".sha256")
    require(not checksum.exists(),"不要覆盖原配置摘要")
    data=json.dumps(result,indent=2,allow_nan=False).encode("utf8")
    with path.open("xb") as f:
        f.write(data)
    with checksum.open("x",encoding="ascii") as f:
        f.write(hashlib.sha256(data).hexdigest()+"\n")


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--config",type=Path,required=True)
    p.add_argument("--locked",type=Path,required=True)
    p.add_argument("--log",type=Path)
    p.add_argument("--poses",type=Path)
    p.add_argument("--journal",type=Path)
    p.add_argument("--out",type=Path,required=True)
    a=p.parse_args()
    config, locked = read(a.config), read(a.locked)
    if a.log:
        with a.log.open(encoding="utf-8-sig") as f:
            journal = (map(json.loads,a.journal.read_text(encoding="utf-8-sig").splitlines())
                       if a.journal else None)
            result=compare(config,locked,read(a.poses) if a.poses else {},map(json.loads,f),journal)
    else:
        require(not a.poses and not a.journal, "姿势区间和日记需要原始日志")
        result=observation(config,locked,datetime.now(timezone.utc))
        require(result["source"]=="local", "合成标定不能进入运行时")
        write_profile(a.out,result)
        return
    with a.out.open("x",encoding="utf-8") as f:
        json.dump(result,f,indent=2,allow_nan=False)


if __name__=="__main__":
    main()
