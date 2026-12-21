"""Post-hoc evaluation only. Trial labels never feed the predictor or confirmation gate."""
from collections import defaultdict
from statistics import median
import math
from .contract import aligned,audit,finite
from .fusion import run

MODES=("E","G","EG","EGH")


def score(trials,labels):
    groups=defaultdict(list)
    for trial in trials:
        r=trial[0]
        ident=(r["session"],r["trial"])
        label=labels.get(ident)
        if (not label or r["source"]=="sim" or not label.get("synchronized_measured")
                or label.get("clock")!=r["clock"] or not aligned(trial) or not label.get("subject")
                or label.get("command") not in ("CLOSE","REST","OPEN") or not label.get("target_id")):
            continue
        for mode in MODES:
            groups[label["subject"],ident[0],mode].append((trial,label))
    reports=[]
    for (subject,session,mode),items in groups.items():
        valid=selected=matched=wrong=missed=rejected=rest_us=starts=0
        latency=[]
        for rows,truth in items:
            relevant=[r for r in rows if (r["kind"]=="intent" and "E" in mode or
                      r["kind"]=="gaze" and "G" in mode or r["kind"]=="motion" and "H" in mode)]
            if not relevant or audit(relevant) or any(not any(r["kind"]==kind for r in relevant)
                       for code,kind in zip("EGH",("intent","gaze","motion")) if code in mode):
                continue
            result=run(rows,mode)
            if any(r["reason"] in ("missing_approach","unknown_approach") for r in result):
                continue
            valid+=1
            chosen=[d for d in result if d["state"] in ("confirmed","selected","requested")]
            first=chosen[0] if chosen else None
            selected+=int(bool(first and first["target_id"]==truth["target_id"]))
            correct=bool(first and first["target_id"]==truth["target_id"] and truth["command"]=="CLOSE")
            matched+=int(correct)
            rejected+=int(any(d["command"]=="REJECT" for d in result))
            wrong+=sum(truth["command"]!="CLOSE" or ("G" in mode and d["target_id"]!=truth["target_id"]) for d in chosen)
            missed+=int(truth["command"]=="CLOSE" and not chosen)
            if first and first["state"]=="confirmed" and type(truth.get("onset_us"))==int:
                elapsed=first["t_us"]-truth["onset_us"]
                if elapsed>=0:
                    latency.append(elapsed/1000)
            # Only labelled valid rest intervals; protocol requires non-overlap.
            for a,b in truth.get("valid_rest_us",[]):
                if b<=a:
                    raise ValueError("invalid_rest_interval")
                rest_us+=b-a
                starts+=sum(a<=d["t_us"]<b for d in chosen)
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
