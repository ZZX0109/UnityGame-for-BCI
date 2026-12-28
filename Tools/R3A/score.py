"""Post-hoc evaluation only. Trial labels never feed the predictor or confirmation gate."""
from collections import defaultdict
from statistics import median
import math
from .contract import aligned,audit,finite,key
from .fusion import run

MODES=("E","G","EG","EGH")


def score(trials,labels):
    groups=defaultdict(list)
    seen=set()
    for trial in trials:
        r=trial[0]
        ident=(r["session"],r["trial"])
        if ident in seen or any(key(row)[:2]!=ident for row in trial):
            raise ValueError("trial_link")
        seen.add(ident)
        label=labels.get(ident)
        if (not label or r["source"]=="sim" or label.get("synchronized_measured") is not True
                or any(row["nature"]=="preset" for row in trial)
                or label.get("clock")!=r["clock"] or not aligned(trial) or not label.get("subject")
                or label.get("command") not in ("CLOSE","REST","OPEN") or not label.get("target_id")):
            continue
        previous=None
        for a,b in sorted(label.get("valid_rest_us",[])):
            if (type(a)!=int or type(b)!=int or a<0 or b<=a or (previous is not None and a<previous)
                    or a<min(row["t_us"] for row in trial) or b>max(row["t_us"] for row in trial)):
                raise ValueError("invalid_rest_interval")
            previous=b
        for mode in MODES:
            groups[label["subject"],ident[0],mode].append((trial,label))
    reports=[]
    for (subject,session,mode),items in groups.items():
        valid=selected=matched=wrong=missed=rejected=rest_us=starts=0
        latency=[]
        for rows,truth in items:
            relevant=[r for r in rows if (r["kind"]=="intent" and "E" in mode or
                      r["kind"]=="gaze" and "G" in mode or r["kind"]=="motion" and "H" in mode and r.get("point")=="wrist")]
            issues=audit(rows)
            if not relevant or any(key(r) in issues for r in relevant) or any(not any(r["kind"]==kind for r in relevant)
                       for code,kind in zip("EGH",("intent","gaze","motion")) if code in mode):
                continue
            result=run(rows,mode)
            if any(r["reason"] in ("missing_approach","unknown_approach") for r in result):
                continue
            if "G" in mode and not any(r["kind"]=="gaze" and r["nature"]=="measured" for r in relevant):
                continue
            if "H" in mode and not any(r["kind"]=="motion" and r["nature"]=="measured" for r in relevant):
                continue
            valid+=1
            chosen=[d for d in result if d["state"] in ("confirmed","selected","requested")]
            first=chosen[0] if chosen else None
            target_ok=bool(first and first["target_id"]==truth["target_id"])
            selected+=int(target_ok)
            correct=(target_ok if truth["command"]=="CLOSE" else
                     not chosen and any(d["command"]==truth["command"] for d in result))
            matched+=int(correct)
            rejected+=int(any(d["command"]=="REJECT" for d in result))
            wrong+=sum(truth["command"]!="CLOSE" or ("G" in mode and d["target_id"]!=truth["target_id"]) for d in chosen)
            missed+=int(truth["command"]=="CLOSE" and not chosen)
            if first and target_ok and truth["command"]=="CLOSE" and first["state"]=="confirmed" and type(truth.get("onset_us"))==int:
                elapsed=first["t_us"]-truth["onset_us"]
                if elapsed>=0:
                    latency.append(elapsed/1000)
            # Only labelled valid rest intervals; protocol requires non-overlap.
            for a,b in truth.get("valid_rest_us",[]):
                rest_us+=b-a
                # Count idle -> action edges, not sustained HOLD or close -> open.
                active=False
                for d in result:
                    if d["command"] in ("CLOSE","OPEN"):
                        starts+=int(not active and a<=d["t_us"]<b)
                        active=True
                    elif d["command"] in ("REST","STOP","REJECT") and d["reason"]!="duplicate_close":
                        active=False
        reports.append(dict(subject=subject,session=session,mode=mode,n=len(items),valid=valid,
            coverage=valid/len(items),joint_correct=matched/valid if valid and len(mode)>1 else None,
            first_selection=selected/valid if valid and "G" in mode else None,
            rejection=rejected/valid if valid and "E" in mode else None,
            false_grasp_requests=wrong if valid and "E" in mode else None,
            missed=missed if valid and "E" in mode else None,
            rest_starts_min=starts*60e6/rest_us if rest_us and "E" in mode else None,
            latency_ms_median=median(latency) if latency else None,
            latency_ms_p95=sorted(latency)[math.ceil(.95*len(latency))-1] if latency else None))
    return reports


def summarize(rows):
    groups=defaultdict(list)
    for r in rows:
        key=tuple(r[k] for k in ("session","task","hand","source","assist","metric","unit","method"))
        groups[key].append(r)
    for keys,items in groups.items():
        v=[r["value"] for r in items if r["valid"] and finite(r["value"])]
        yield dict(zip(("session","task","hand","source","assist","metric","unit","method"),keys),
                   n=len(items),usable=len(v),median=median(v) if v else None)
