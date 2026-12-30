"""Offline, read-only observation of a single pour trace. No physics or scoring changes."""
from pathlib import Path
import argparse
from collections import Counter
import csv
import hashlib
import json
import math
import re

OUT=Path(__file__).resolve().parent
WINDOW=.5
TOL=1e-6


def records(path):
    with path.open("rb") as stream:
        for line_num,line in enumerate(stream,1):
            if not line.strip():
                continue
            try:
                row=json.loads(line)
            except ValueError as exc:
                raise ValueError(f"{path} 第 {line_num} 行不可解析") from exc
            yield row,line


def rows_csv(path,rows,columns):
    with path.open("x",encoding="utf-8-sig",newline="") as file:
        w=csv.DictWriter(file,fieldnames=columns,extrasaction="ignore")
        w.writeheader()
        w.writerows(rows)


def write_json(path,value):
    with path.open("x",encoding="utf-8-sig") as file:
        json.dump(value,file,ensure_ascii=False,indent=2,allow_nan=False)


def merge(fields,row,keys):
    fields.update({k:row[k] for k in keys if k in row})


def step_of(row):
    return row.get("step",row.get("FixedStepIndex",row.get("physicsStep")))


def collect(directory):
    if directory.is_file():
        directory=directory.parent
    raw=directory/"events.ndjson"
    index=directory/"index.ndjson"
    if not raw.exists():
        raise FileNotFoundError(raw)
    paths=[raw]+([index] if index.exists() else [])
    frames={}
    markers=[]
    caps=[]
    checksums={}
    kinds=Counter()
    source=None
    sessions=set()
    latest=None
    for path in paths:
        sha=hashlib.sha256()
        for r,line in records(path):
            sha.update(line)
            k=r.get("kind",r.get("RecordKind",""))
            kinds[k]+=1
            i=step_of(r)
            if i is None or k in ("render","ui_repaint"):
                continue
            f=frames.setdefault(i,{"step":i})
            if k=="input":
                if latest is not None and (i<=latest or r["fixedS"]<=frames[latest]["fixedS"]):
                    raise ValueError(f"输入物理步或固定时钟未递增 {directory} {i}")
                latest=i
                merge(f,r,["fixedS","receivedS","dt","render","left","right","source","session","rightSource","contactAndPhysicsMs"])
                source=r.get("source")
            elif k=="step_cost":
                merge(f,r,["armMs","manualMs","observerMs"])
            elif k=="task":
                merge(f,r,["task","bothSupported","pourInterrupted","receivedL","spillL","poured","paused"])
                if r.get("pourInterrupted"):
                    markers.append((i,"task.pourInterrupted"))
            elif k=="capture_cost":
                cap=dict(r)
                cap["totalMs"]=(r["end"]-r["begin"])*1000
                caps.append(cap)
                f["capture"]=r["key"]
                f["captureMs"]=cap["totalMs"]
            elif k=="hand_sample":
                side="L" if r["Hand"]==0 else "R"
                f[side+"Stamp"]=r["SourceTimestamp"]
                f[side+"Valid"]=r["Validity"]
            elif k=="grasp_transition":
                obj=str(r["ObjectId"])
                f[obj+"Transition"]=r["GraspTransition"]
                f[obj+"Preview"]=r["PreviewCommand"]
                if r["GraspTransition"]=="GraspCancelled":
                    markers.append((i,obj+".GraspCancelled"))
            elif k=="skin" and (r["id"],r["hand"]) in ((601,0),(602,1)):
                obj=str(r["id"])
                for key in ("held","generation","mask","minimumFullSkinM","state"):
                    if key in r:
                        f[obj+key]=r[key]
            elif k=="grasp":
                sessions.add((r.get("runId"),r.get("session")))
                if source and r.get("input") and source!=r["input"]:
                    raise ValueError("索引输入来源与原始输入不符")
                obj=str(r["objectId"])
                for key in ("phase","reason","tracked","supported","supportMask","explicitOpen","holdId"):
                    if key in r:
                        f[obj+key]=r[key]
                if r["phase"]=="cancel" and r.get("reason")!="recording_ended":
                    markers.append((i,obj+".cancel/"+r.get("reason","")))
                elif r["phase"] in ("start","hold") and not r["tracked"]:
                    markers.append((i,obj+".notTracked"))
        checksums[path.name]=sha.hexdigest()
    if len(sessions)>1:
        raise ValueError("索引中出现多个会话，拒绝合并")
    frames={i:frames[i] for i in sorted(frames) if "fixedS" in frames[i]}
    if not frames:
        raise ValueError("未找到 input.fixedS")
    prev=None
    for i,f in frames.items():
        if prev:
            for key in ("fixedS","receivedS","LStamp","RStamp"):
                if key in prev and key in f:
                    f[key+"DeltaMs"]=1000*(f[key]-prev[key])
            if prev.get("bothSupported") and f.get("bothSupported") is False and not f.get("poured"):
                markers.append((i,"task.bothSupportedLost"))
        prev=f
    markers.sort()
    return paths,frames,caps,markers,checksums,kinds


def coverage(frames,center,clock):
    begin,end=next(iter(frames.values()))[clock],next(reversed(frames.values()))[clock]
    target=frames[center][clock]
    before,after=target-begin,end-target
    return {"前有记录秒":min(WINDOW,round(before,6)),"后有记录秒":min(WINDOW,round(after,6)),
            "前窗不足":before+TOL<WINDOW,"后窗不足":after+TOL<WINDOW}


def snapshot(folder,step):
    paths,frames,caps,markers,sums,kinds=collect(folder)
    if step is None:
        if not markers:
            raise ValueError("未见自动判据中的异常。如需检查指定帧，请传入 --step 或 --control-step")
        step=markers[0][0]
    if step not in frames:
        raise ValueError(f"{folder} 缺少物理步 {step} 的 input")
    current=frames[step]
    when=current["fixedS"]
    # The closed interval includes 25 steps either side at nominal 50 Hz.
    chosen={i:f for i,f in frames.items() if abs(f["fixedS"]-when)<=WINDOW+TOL}
    start,end=min(chosen),max(chosen)
    missing=sorted(set(range(start,end+1))-chosen.keys())
    previous=frames.get(step-1,{})
    for cap in caps:
        next_frame=frames.get(cap["step"]+1,{})
        cap["nextReceivedGapMs"]=next_frame.get("receivedSDeltaMs")
        cap["nextLeftGapMs"]=next_frame.get("LStampDeltaMs")
        cap["nextRightGapMs"]=next_frame.get("RStampDeltaMs")
        cap["nextBothSupported"]=next_frame.get("bothSupported")
    summary={"来源":str(paths[0].parent),"输入SHA256":sums,"源记录数":kinds,
             "索引存在":len(paths)>1,"中心步":step,
             "首次异常步":markers[0][0] if markers else None,
             "首次判据":[m for i,m in markers if i==markers[0][0]],
             "中心步判据":[m for i,m in markers if i==step],
             "固定时钟窗口":[start,end],"有效输入步数":len(chosen),"区间缺步":missing,
             "固定时间覆盖":coverage(frames,step,"fixedS"),"接收时间覆盖":coverage(frames,step,"receivedS"),
             "前一步":previous,"中心":current,"采集开销":caps}
    return summary,paths,chosen


def archive(out,data):
    summary,paths,chosen=data
    out.mkdir()
    write_json(out/"summary.json",summary)
    columns=list(dict.fromkeys(k for row in chosen.values() for k in row))
    rows_csv(out/"物理步.csv",chosen.values(),columns)
    rows_csv(out/"capture_cost.csv",summary["采集开销"],
             ["step","frame","key","begin","end","totalMs","meshMs","nextReceivedGapMs","nextLeftGapMs","nextRightGapMs","nextBothSupported"])
    for path in paths:
        digest=hashlib.sha256()
        with (out/path.name).open("xb") as stream:
            for r,line in records(path):
                digest.update(line)
                if step_of(r) in chosen:
                    stream.write(line)
        if digest.hexdigest()!=summary["输入SHA256"][path.name]:
            raise ValueError(f"{path} 在留档期间改变，请勿对正在写入的试次分析")
    print(out.name,summary["中心步"],summary["首次判据"],summary["固定时间覆盖"])


def compare(out,case,ref):
    columns=["相对步","观察步","对照步","字段","观察值","对照值","观察减对照"]
    def entries():
        x,y=case[0]["中心步"],ref[0]["中心步"]
        offsets={i-x for i in case[2]}|{i-y for i in ref[2]}
        for d in sorted(offsets):
            a,b=case[2].get(x+d,{}),ref[2].get(y+d,{})
            for key in sorted(set(a)|set(b)):
                av,bv=a.get(key),b.get(key)
                delta=av-bv if all(type(v)in(int,float) and math.isfinite(v) for v in (av,bv)) else ""
                yield dict(zip(columns,(d,a.get("step"),b.get("step"),key,av,bv,delta)))
    rows_csv(out/"按相对步对照.csv",entries(),columns)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder",type=Path,help="含 events.ndjson 与可选 index.ndjson 的 pour-* 目录")
    parser.add_argument("name",help="写入 Compare 下新建的留档子目录")
    parser.add_argument("--step",type=int,help="指定中心物理步，默认自动取首次异常")
    parser.add_argument("--control",type=Path,help="独立同任务试次目录")
    parser.add_argument("--control-step",type=int,help="对照中心物理步，省略时采用观察组的中心步")
    args=parser.parse_args()
    if not re.fullmatch(r"[\w.-]+",args.name) or args.name.startswith("."):
        parser.error("留档名不能包含路径")
    if args.control_step is not None and args.control is None:
        parser.error("--control-step 需与 --control 配套使用")
    out=OUT/args.name
    if out.exists():
        parser.error("请指定未使用的留档名")
    case=snapshot(args.folder.resolve(),args.step)
    if args.control:
        ref=snapshot(args.control.resolve(),args.control_step if args.control_step is not None else case[0]["中心步"])
    out.mkdir()
    archive(out/"观察",case)
    if args.control:
        archive(out/"对照",ref)
        compare(out,case,ref)


if __name__=="__main__":
    main()
