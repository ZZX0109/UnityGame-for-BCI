"""Offline W02 pour transfer study and synchronized review. No package dependencies."""
import argparse
import hashlib
import json
from math import dist
from pathlib import Path
import re

from grip_review import holders, parse
from transfer_comparison import pair_summary, quality, require, summary
from transfer_dynamics import experiments
from transfer_signals import Signals, stability, surfaces, vector
from w02 import HERE, acquisition, number, rows_from


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def rules(path):
    obj=read(path)
    expected=read(HERE/"transfer_rules.json")
    require(obj.keys()==expected.keys() and obj["schema"]=="pour-transfer-rules/1"
            and type(obj["scene"]) is int and obj["scene"]==0, "wrong scene or rules")
    require(all(number(v) and 0<v<10000 for k,v in obj.items() if k not in ("schema","scene"))
            and obj["tableBandMm"]<obj["liftMm"], "invalid thresholds")
    return obj


def digest(file):
    h=hashlib.sha256()
    with file.open("rb") as f:
        for block in iter(lambda:f.read(1024*1024), b""):
            h.update(block)
    return h.hexdigest()


def within(root, name):
    file=(root/name).resolve()
    require(root.resolve() in file.parents, "file outside study folder")
    return file


def observe(row, previous, plan, signals, cfg, preview=False):
    h=plan["hand"]
    side=("left","right")[h]
    dt=row.get("physicsDt")
    now=row.get("observedAt")
    if not preview:
        require(number(dt) and 0<dt<=.2 and number(now) and now>=0, "need W02 clock and physicsDt")
    elif not number(dt) or dt<=0:
        dt=None
    detail=row.get("gripDetail") or {}
    if detail.get("schema"):
        require(detail["schema"]=="pour-evidence/1" and (preview or (
                detail["build"]==plan["build"] and type(detail["practice"]) is bool and
                detail["practice"]==(plan["mode"]=="practice"))), "evidence version/build/mode mismatch")
    else:
        detail={}
    require(preview or row.get("gripPolicy")==plan["policy"],"policy mismatch")
    tracked=row["tracked"+side.capitalize()]
    contiguous=previous and previous["step"]+1==row["step"] and previous["epoch"]==row["epoch"]
    valid=tracked and not row["stale"] and number(now) and now>=0 and row["epoch"]==plan["epoch"] and (
        not previous or contiguous and number(previous.get("observedAt")) and previous["observedAt"]<=now)
    if row.get("dynamicAt") is not None:
        valid=valid and 0 <= now-row["dynamicAt"] < .045
    old=holders(previous) if contiguous else set()
    new=holders(row)
    handoff=bool(old and new and old-new)
    gap=row.get(side+"GapMm")
    poses=detail.get(side+"Palm") or {}
    hands=signals.align(row,side,detail.get("build") if preview else plan["build"]) if valid else None
    gaps=dict(signals.surface[row["attempt"],row["id"],row["epoch"],h,row["step"]])
    bottom=detail.get("bottomMm")
    require(all(v is None or number(v) for v in (bottom,detail.get("radiusMm"),detail.get("heightMm"))),
            "bad vessel measurements")
    gaps.update(handObject=gap if gap!=9999 else None, objectTable=bottom,
                handHand=hands["crossMm"] if hands else None)
    dot=detail.get(side+"Dot")
    digits=row.get(side+"DigitMm") or []
    require(len(digits) in (0,5), "expected five finger gaps")
    return dict(step=row["step"],epoch=row["epoch"],dt=dt,ms=round(now*1000,4) if number(now) else None, valid=bool(valid),
        fresh=row.get("fresh") is True, held=h in new, owners=sorted(new), handoff=handoff,
        release=bool(old and not new and h in old), reason=row.get("releaseReason") if old and not new else None,
        paused=row["scorePaused"], recovery=row.get("recoveryKind"), support=row.get("support"),
        supported=bool(valid and not row["scorePaused"] and h in new and row.get("grip")=="Held"
                       and acquisition(row,h)=="confirmed_pair"),
        driftMm=row.get("anchorDriftMm"),pairs=row.get(side+"Pairs"),
        near=detail.get(side+"Near"),dot=dot if number(dot) and -1<=dot<=1 else None,
        digitMm=[d if d!=9999 else None for d in digits], gaps=gaps, hands=hands,
        object=vector(row.get("position"),"xyz"),rotation=vector(row.get("orientation"),"xyzw"),
        palm=vector(poses.get("position"),"xyz") if valid else None,
        palmQ=vector(poses.get("rotation"),"xyzw") if valid else None,
        radiusMm=detail.get("radiusMm"),heightMm=detail.get("heightMm"),
        labels=[],alerts=[],travelMm=None,slipMm=None,elevated=bottom is not None and bottom>=cfg["liftMm"])


def phases(frames, plan, cfg):
    events=[]
    state="approach"
    static=settle=post=support=active=0
    start=previous=abort=None
    assisted=plan["assisted"]
    flags=set()
    actions=plan.get("actions",[])
    require(not actions or plan["mode"]=="practice", "assessment settings locked")
    steps={f["step"] for f in frames}
    require(all(a["step"] in steps and a["kind"] in ("hint","reset","retry","assist","independent")
                for a in actions), "bad practice action")
    require(len({a["step"] for a in actions})==len(actions), "duplicate action step")
    actions={a["step"]:a["kind"] for a in actions}

    def emit(kind):
        events.append(dict(step=f["step"],kind=kind,activeMs=round(active,3)))

    for f in frames:
        action=actions.get(f["step"])
        if action:
            emit(action)
            if action in ("assist","independent"):
                assisted=action=="assist"
            if action in ("retry","reset"):
                height=f["gaps"]["objectTable"]
                if (not f["valid"] or f["owners"] or f["paused"] or not f["object"] or not frames[0]["object"]
                        or height is None or abs(height)>cfg["tableBandMm"]
                        or dist(f["object"],frames[0]["object"])>cfg["tableBandMm"]):
                    abort="unsafe_reset"
                    f["alerts"].append(abort)
                    f["assisted"]=True
                    f["phase"]="aborted"
                    f["supportMs"]=0
                    flags.add(True)
                    continue
                state,static,settle,post,start,abort="approach",0,0,0,None,None
                previous=None
                support=0
        f["assisted"]=assisted or action in ("hint","reset","retry")
        flags.add(f["assisted"])
        dt=f["dt"]*1000
        support=support+dt if f["supported"] else 0
        f["supportMs"]=round(support,3)
        p=f["object"]
        if start and p:
            f["travelMm"]=round(dist(p[::2],start[::2]),4)
        if not f["valid"]:
            f["alerts"].append("unobserved")
        if f["handoff"]:
            f["alerts"].append("handoff")
        if f["release"] and f["reason"] not in (None,"opened"):
            f["alerts"].append(f["reason"])
        if f["recovery"]:
            f["alerts"].append("recovery")
        if f["gaps"]["objectTable"] is not None and f["gaps"]["objectTable"] < -cfg["proxyToleranceMm"]:
            f["alerts"].append("table")
        if f["step"]<=plan["quietThrough"]:
            f["phase"]="noise"
            continue
        if state=="done" or abort:
            f["phase"]=state if not abort else "aborted"
            continue
        if not f["valid"] or f["paused"] or f["recovery"]:
            static=settle=post=0
            previous=None
            f["phase"]="paused"
            if f["release"] or f["handoff"]:
                abort="interrupted"
            continue
        active+=dt
        height=f["gaps"]["objectTable"]
        if p is None or height is None:
            abort="missing_geometry"
        if f["handoff"]:
            abort="handoff"
        if abort:
            f["phase"]="aborted"
            continue
        speed=dist(p,previous)/(f["dt"]) if previous else None
        previous=p
        still=speed is not None and speed<=cfg["staticMaxMmS"]
        table=abs(height)<=cfg["tableBandMm"]
        if state=="approach" and (f["near"] or f["pairs"]):
            state="contact"
            emit(state)
        if state=="contact" and f["supported"]:
            state="held"
            start=p
            f["travelMm"]=0
            emit(state)
        if state in ("held","lift","hold","carry","settle"):
            if not f["held"]:
                if state=="settle" and table and still and f["release"]:
                    state="release"
                    emit(state)
                else:
                    abort="early_release" if state!="settle" else "unsettled"
            elif not f["supported"]:
                static=settle=0
                f["phase"]="unsupported"
                continue
            elif state=="held":
                if f["elevated"]:
                    state="lift"
                    emit(state)
                elif f["travelMm"]>=cfg["travelMm"]:
                    abort="drag"
            elif state=="lift":
                static=static+dt if f["elevated"] and still else 0
                if static>=cfg["staticMs"]:
                    state="hold"
                    emit(state)
            elif state=="hold" and f["elevated"] and f["travelMm"]>=cfg["travelMm"]:
                state="carry"
                emit(state)
            elif state in ("carry","settle"):
                stable=table and still and f["travelMm"]>=cfg["travelMm"]
                settle=settle+dt if stable else 0
                if state=="settle" and not stable:
                    state="carry"
                if state=="carry" and settle>=cfg["settleMs"]:
                    state="settle"
                    emit(state)
        if state=="release":
            if f["owners"] or not still or not table:
                abort="unsettled"
            else:
                post+=dt
                if post>=cfg["settleMs"]:
                    state="done"
                    emit(state)
        f["phase"]="static" if state in ("lift","hold") and f["elevated"] and still and f["supported"] else state
        if abort:
            f["phase"]="aborted"
            f["alerts"].append(abort)
            emit(abort)
    complete=state=="done" and not abort
    return dict(events=events,complete=complete,abort=abort or (None if complete else "ended_"+state),
                activeMs=round(active,3),staticMs=round(sum(f["dt"]*1000 for f in frames if f["phase"]=="static"),3),
                assistance="mixed" if len(flags)>1 else "assisted" if True in flags else "independent")


def validate(t):
    for k in ("run","pair","repeat","operator","day","order","device","setup","hand","calibration","restS"):
        require(type(t[k]) is int and t[k]>=0, f"invalid {k}")
    require(t["hand"] in (0,1) and t["order"] in (1,2) and t["mode"] in ("practice","assessment")
            and type(t["assisted"]) is bool and t["policy"] in ("baseline","pour_guard_1")
            and t["task"] in ("normal","negative","obstruction","early","drag","gap","handoff")
            and isinstance(t["build"],str) and re.fullmatch(r"[A-Za-z0-9._-]{1,100}", t["build"]),
            "invalid condition")
    if "missing" in t:
        require(t["missing"] in ("absent","device","no_record","not_scheduled"), "missing reason required")


def analyze(path, cfg):
    manifest=read(path)
    require(manifest["schema"]=="grip-study/1" and manifest["source"] in
            ("synthetic/test","Unity/batch-simulation","XRHands/inferred"),"study version/source")
    source, plan=manifest["source"], manifest["runs"]
    require(plan and len({t["run"] for t in plan})==len(plan),"duplicate run")
    reports=[]
    cache={}
    identities=set()
    for t in plan:
        validate(t)
        if "missing" in t:
            continue
        file=within(path.parent,t["log"])
        if file not in cache:
            groups,_=parse(file)
            require({key[0] for key in groups}=={source},"mixed source")
            cache[file]=(digest(file),groups,Signals(rows_from(file)))
        actual,groups,signals=cache[file]
        require(t["sha256"]==actual,"log digest mismatch")
        for k in ("attempt","id","epoch","quietThrough"):
            require(type(t[k]) is int and t[k]>=0,"bad trial id")
        uid=(actual,t["attempt"],t["id"],t["hand"])
        require(uid not in identities,"duplicate trial")
        identities.add(uid)
        rows=groups[source,t["attempt"],0,t["id"]]
        frames=[]
        prior=None
        for _,row in rows:
            frames.append(observe(row,prior,t,signals,cfg))
            prior=row
        require(frames[0]["step"]<=t["quietThrough"]<frames[-1]["step"],"missing quiet baseline")
        label=t.get("annotation") or {}
        verified=False
        if label:
            require(all(label[k]==t[k] for k in ("build","attempt","id","hand","epoch","sha256")),
                    "annotation identity mismatch")
            if source=="synthetic/test":
                verified=label.get("source")=="synthetic"
            elif label.get("source")=="observer" and label.get("video"):
                video=within(path.parent,label["video"])
                if video.is_file() and video.stat().st_size:
                    require(digest(video)==label["videoSha256"],"video digest mismatch")
                    verified=True
        result=phases(frames,t,cfg)
        q=quality(frames,label.get("windows",[]),cfg,verified)
        for f in frames:
            if "unknown" in f["labels"] or "accident" in f["labels"]:
                f["alerts"].append("review")
        result.update({k:t[k] for k in ("run","attempt","id","hand","policy","mode","task","build","pair","sha256")})
        result.update(frames=frames,noise=stability(frames,"noise"),hold=stability(frames,"static"),
                      quality=q, surfaces=surfaces(frames,cfg))
        reports.append(result)
    require(reports,"no measured trials")
    pairs,retests=pair_summary(plan,reports)
    missing=[{k:t[k] for k in ("run","build","hand","mode","policy","task","missing")} for t in plan if "missing" in t]
    counts={key:sum(p["status"]==key for p in pairs) for key in ("better","worse","same","unknown","untested")}
    orders={k:sum(p["order"]==k and p["status"]!="untested" for p in pairs) for k in ("AB","BA")}
    return dict(schema="grip-transfer/1", source=source, rules=cfg, trials=reports, missing=missing,
                pairCounts=counts, orderCounts=orders,
                groups=summary(reports),pairs=pairs,retests=retests)


def preview_log(path,cfg):
    groups,_=parse(path)
    source={k[0] for k in groups}
    require(len(source)==1,"mixed source")
    signals=Signals(rows_from(path))
    reports=[]
    for (_,attempt,mode,obj),rows in groups.items():
        if mode!=0:
            continue
        for h in (0,1):
            frames=[]
            prior=None
            elapsed=0
            for _,row in rows:
                f=observe(row,prior,dict(hand=h,epoch=rows[0][1]["epoch"]),signals,cfg,True)
                elapsed=elapsed+f["dt"]*1000 if f["supported"] and f["dt"] else 0
                f.update(phase="preview",assisted=None,supportMs=round(elapsed,3) if f["dt"] else None)
                if not f["valid"]:
                    f["alerts"].append("unobserved")
                if f["release"] or f["handoff"]:
                    f["alerts"].append("handoff" if f["handoff"] else "release")
                frames.append(f)
                prior=row
            reports.append(dict(run=len(reports)+1,attempt=attempt,id=obj,hand=h,policy="unspecified",mode="preview",
              task="preview",assistance="unspecified",activeMs=None,staticMs=None,complete=None,abort="unspecified",
              events=[dict(step=f["step"],kind=f["alerts"][0]) for f in frames if f["alerts"]],frames=frames,
              surfaces=surfaces(frames,cfg),quality=quality(frames,[],cfg,False),
              noise=stability([],"noise"),hold=stability([],"static")))
    require(reports,"no pouring records")
    return dict(schema="grip-preview/1",source=source.pop(),rules=cfg,trials=reports,pairs=[],retests=[])


def run(path,out,config,preview=False):
    result=(preview_log if preview else analyze)(path,rules(config))
    probes=experiments()
    out.mkdir(parents=True,exist_ok=False)
    for filename,doc in (("results.json",result),("probes.json",probes)):
        (out/filename).write_text(json.dumps(doc,ensure_ascii=False,allow_nan=False),encoding="utf-8")
    encoded=json.dumps(dict(study=result,probes=probes),allow_nan=False,separators=(",",":")).replace("<","\\u003c")
    html=(HERE/"transfer.html").read_text(encoding="utf-8").replace("__REPORT__",encoded)
    (out/"index.html").write_text(html,encoding="utf-8")
    return result


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    args=cli.add_mutually_exclusive_group(required=True)
    args.add_argument("--demo",action="store_true")
    args.add_argument("--manifest",type=Path)
    args.add_argument("--log",type=Path,help="W02 倒奶日志只读预览，不计算试验结论")
    cli.add_argument("--out",type=Path,required=True)
    cli.add_argument("--rules",type=Path,default=HERE/"transfer_rules.json")
    opts=cli.parse_args()
    try:
        if opts.demo:
            from transfer_fixture import fixture
            from tempfile import TemporaryDirectory
            with TemporaryDirectory() as d:
                path=fixture(Path(d))
                report=run(path,opts.out,opts.rules)
                import shutil
                shutil.copytree(d,opts.out/"samples")
        else:
            report=run(opts.log or opts.manifest,opts.out,opts.rules,opts.log is not None)
        print(f'{report["source"]} · {len(report["trials"])} runs · {opts.out/"index.html"}')
    except (ValueError, TypeError, KeyError, OSError) as e:
        cli.error(str(e))
