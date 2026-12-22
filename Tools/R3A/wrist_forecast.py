"""Offline wrist-only benchmark. Does not write r3/1 replies or issue commands."""
import argparse
from bisect import bisect_left
from collections import Counter
from math import dist, isclose, hypot
from pathlib import Path
from statistics import fmean, median

from .contract import aligned, audit, csv_write, fresh, key, lines, point, sha, write_json
from .exchange import read
from .motion import INTERRUPT

HORIZON = 100_000
MAX_GAP = 150_000


def velocity(a, b):
    dt = (b["t_us"] - a["t_us"]) / 1e6
    if dt <= 0:
        raise ValueError("nonincreasing_time")
    return [(y-x)/dt for x,y in zip(a["p_m"], b["p_m"], strict=True)]


def forecast(a, b):
    """Only the last two validated wrist samples are visible here."""
    v = velocity(a, b)
    pred = [x + speed*HORIZON/1e6 for x,speed in zip(b["p_m"], v, strict=True)]
    candidates = b.get("targets_m")
    if not isinstance(candidates, dict) or not candidates:
        return pred, None, "missing_targets"
    if any(not isinstance(k,str) or not k or not point(q) for k,q in candidates.items()):
        return pred, None, "invalid_targets"
    gain = sorted(((dist(b["p_m"],q)-dist(pred,q), k) for k,q in candidates.items()), reverse=True)
    if gain[0][0] <= 1e-9:
        return pred, None, "no_approach"
    if len(gain)>1 and isclose(gain[0][0], gain[1][0], abs_tol=1e-9):
        return pred, None, "tie"
    return pred, gain[0][1], ""


def acceleration(a, b, c):
    """Velocity differences divided by the separation of interval midpoints."""
    u,v = velocity(a,b), velocity(b,c)
    dt = (c["t_us"]-a["t_us"])/2e6
    return [(x-y)/dt for x,y in zip(v,u,strict=True)]


def tracks(rows):
    flags = audit(rows)
    active = {}
    segments = []
    skipped = Counter()
    for r in rows:
        if r["kind"]=="event" and r["name"] in INTERRUPT | {"clock_jump","restart"}:
            for k in list(active):
                if k[:2]==key(r)[:2]:
                    del active[k]
            continue
        if r["kind"]!="motion" or r.get("point")!="wrist":
            continue
        k = (*key(r)[:3],r["hand"])
        if (key(r) in flags or not r.get("frame") or r["hand"] not in ("L","R")
                or not aligned([r]) or not point(r.get("p_m"))):
            active.pop(k,None)
            skipped["invalid_wrist"] += 1
            continue
        if k in active:
            prev = active[k][-1]
            continuous = (0 < r["t_us"]-prev["t_us"] <= MAX_GAP and
                          all(prev.get(f)==r.get(f) for f in ("frame","assist","nature","task")) and
                          aligned([prev,r]))
            if not continuous:
                del active[k]
                skipped["boundary"] += 1
        if k not in active:
            active[k] = []
            segments.append(active[k])
        active[k].append(r)
    return segments,skipped


def benchmark(rows):
    segments,skipped = tracks(rows)
    scored,accels = [],[]
    for seg in segments:
        times = [r["t_us"] for r in seg]
        for i in range(1,len(seg)):
            a,b=seg[i-1:i+1]
            position,target,reason=forecast(a,b)
            context=dict(session=b["session"],trial=b["trial"],stream=b["stream"],hand=b["hand"],
                         source=b["source"],nature=b["nature"],assist=b["assist"],frame=b["frame"],
                         task=b.get("task",""),seq=b["seq"],t_us=b["t_us"])
            if i>=2:
                ax,ay,az=acceleration(seg[i-2],a,b)
                accels.append(dict(**context,ax=ax,ay=ay,az=az,norm_m_s2=hypot(ax,ay,az)))
            # The future reference is only used for scoring. No extrapolation at a gap or end.
            stop=b["t_us"]+HORIZON
            j=bisect_left(times,stop,lo=i+1)
            if j==len(times):
                skipped["no_future_reference"] += 1
                continue
            left,right=seg[j-1],seg[j]
            w=(stop-times[j-1])/(times[j]-times[j-1])
            observed=[x+w*(y-x) for x,y in zip(left["p_m"],right["p_m"],strict=True)]
            scored.append(dict(**context,reference_us=stop,reference_end_seq=right["seq"],
                               hold_mm=1000*dist(b["p_m"],observed),linear_mm=1000*dist(position,observed),
                               target=target,reason=reason))
    def metrics(sub):
        if not sub:
            return dict(n=0,hold_mae_mm=None,linear_mae_mm=None)
        return dict(n=len(sub),hold_mae_mm=fmean(r["hold_mm"] for r in sub),
                    linear_mae_mm=fmean(r["linear_mm"] for r in sub))
    groups={}
    for row in scored:
        k=tuple(row[field] for field in ("session","source","nature","assist","task","hand"))
        groups.setdefault(k,[]).append(row)
    summary=dict(horizon_us=HORIZON,segments=len(segments),excluded=dict(skipped),
                 status="scored" if scored else "no_scorable_wrist",all=metrics(scored),
                 movement_over_1mm=metrics([r for r in scored if r["hold_mm"]>1.]),
                 by_condition=[dict(keys=k,**metrics(sub)) for k,sub in groups.items()],
                 target_status=dict(Counter(r["reason"] or "estimated" for r in scored)),
                 acceleration_samples=len(accels),
                 median_acceleration_m_s2=median(r["norm_m_s2"] for r in accels) if accels else None)
    return summary,scored,accels


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--input",type=Path,required=True)
    cli.add_argument("--out",type=Path,required=True)
    args=cli.parse_args()
    if args.input.is_dir():
        rows,meta=read(args.input)
        origin=dict(batch=meta["batch_id"],manifest=sha(args.input/"manifest.json"))
    else:
        rows=lines(args.input)
        origin=dict(file=sha(args.input))
    stats,scores,accels=benchmark(rows)
    dest=fresh(args.out)
    write_json(dest/"summary.json",dict(**stats,origin=origin))
    for filename,table in (("forecast",scores),("acceleration",accels)):
        if table:
            csv_write(dest/(filename+".csv"),list(table[0]),table)


if __name__=="__main__":
    main()
