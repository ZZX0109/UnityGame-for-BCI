"""Locked pooled-validation alternative and independent replication, subjects 09–12."""
import argparse
from pathlib import Path
import numpy as np
import mne
from threadpoolctl import threadpool_limits
from . import personal as p
from . import direction_eval as ev
from .direction_features import write_cache
from .contract import csv_write, fresh, obj, sha, write_json
from .diagnose import verify
from .experiment import VAL, TEST

INITIAL = tuple(range(1,9))
REPLICATION = (9,10,11,12)
RULE = dict(cue=["blend","direction",.425],stream=["tangent","direction",.45,.55])


def stable(probs, stable_cut, changed_cut):
    """Pure causal finite history. The previous winner affects confidence, never direction."""
    verify(np.isfinite(probs).all() and 1 >= changed_cut >= stable_cut >= 0, "invalid scores")
    raw = probs.argmax(1)
    same = np.r_[False,raw[1:] == raw[:-1]]
    threshold = np.where(same | (raw == 2), stable_cut, changed_cut)
    return np.where(probs.max(1) >= threshold, raw, 3)


def evaluate(packets, rule):
    a,b,cut = rule["cue"]
    f,g,keep,change = rule["stream"]
    combined, events = [], []
    for trials, scores, grid, current, digest in packets:
        verify(np.all(np.diff(grid) == p.HOP), "interrupted trace")
        probs = (current[f]+current[g])/2
        commands = stable(probs, keep, change)
        trace = [(int(t),ev.LABELS[i]) for t,i in zip(grid, commands, strict=True)]
        events.extend(p.score_stream(trace,trials))
        combined.append((trials, dict(scores, pooled=(scores[a]+scores[b])/2),grid,current,digest))
    cue = ev.score_cue(combined, ("pooled",cut,"single"))
    return cue, events


def population_gate(after,before):
    return (after["OPEN_hit"] >= before["OPEN_hit"] and
            after["CLOSE_hit"] >= before["CLOSE_hit"] and
            after["entries"] < before["entries"] and
            after["rest_hops"] <= before["rest_hops"] and
            after["correct_start"] >= before["correct_start"] and
            after["opposite"] <= before["opposite"])


def lock(cache, initial, dest):
    # Only R07 and R08 enter the population-level comparison. The previous experiment's
    # R09-10 failures are known, so do not treat S01–08 as independent confirmation.
    pools = []
    candidate = obj(initial)
    verify(candidate["sources"] == ev.sources(),"source mismatch")
    for s in INITIAL:
        verify(sha(cache/f"S{s:02}"/"development.json")==candidate["plans"][str(s)]["input"],
               "changed development data")
        pools.extend(ev.packets_for(cache,s,VAL))
    cue,trace = evaluate(pools,RULE)
    validation = dict(original=ev.cue_quality(ev.score_cue(pools,ev.ORIGINAL)),
                      candidate=ev.cue_quality(cue),
                      baseline_trace=ev.trace_quality(ev.score_trace(pools,ev.ORIGINAL)),
                      new_trace=ev.trace_quality(trace))
    print(validation, flush=True)
    verify(ev.protect_cue(validation["candidate"],validation["original"]) and
           population_gate(validation["new_trace"],validation["baseline_trace"]),"validation failed")
    write_json(dest/"locked.json",dict(rule=RULE,code=sha(Path(__file__)),reference=sha(initial),
               sources=ev.sources(),development=INITIAL,replication=REPLICATION,validation=validation))


def check(lockfile, initial):
    record = obj(lockfile)
    verify(record["rule"] == RULE and record["sources"]==ev.sources() and
           record["code"]==sha(Path(__file__)) and record["reference"]==sha(initial),
           "changed code or protocol")


def replicate(data,cache,initial,lockfile,out):
    check(lockfile,initial)
    plans = obj(initial)["plans"]
    for s in REPLICATION:
        folder = cache/f"S{s:02}"
        if not (folder/"development.json").exists():
            write_cache(data/f"S{s:02}_MI",s,cache,False)
        _, legacy, cue, trace = ev.calibrate(cache,s)
        plans[str(s)] = dict(**ev.pick(legacy,cue,trace),input=sha(folder/"development.json"))
    write_json(out/"personal.json",plans)
    for s in REPLICATION:
        folder = cache/f"S{s:02}"
        if not (folder/"test.json").exists():
            write_cache(data/f"S{s:02}_MI",s,cache,True)
    summary, monitor, trials, segments = [],[],[],[]
    seen = set()
    for s in INITIAL+REPLICATION:
        folder = cache/f"S{s:02}"
        config = plans[str(s)]
        test = obj(folder/"test.json")
        ids = set(test["files"].values())
        verify(len(ids)==10 and not ids.intersection(seen) and
               config["input"]==sha(folder/"development.json") and
               test["weights"]==obj(folder/"development.json")["weights"], "mismatched recordings")
        seen.update(ids)
        packets = ev.packets_for(cache,s,TEST)
        selected, events = evaluate(packets,RULE)
        for name, settings in [("original",ev.ORIGINAL),("previous",config["previous_cue"]),
                               ("personal",config["cue"]),("pooled",("pooled",RULE["cue"][2],"single"))]+[
                                   (f,(f,.6,"single")) for f in ev.m.CUE_MODELS]:
            rows = selected if name=="pooled" else ev.score_cue(packets,settings)
            stats = ev.cue_quality(rows)
            stats["raw_correct"] = sum(r["actual"] == r["prediction"] for r in rows)
            stats["method"] = settings[0]
            stats["threshold"] = settings[1]
            summary.append(dict(subject=s,model=name,**stats))
            trials.extend(dict(subject=s,model=name,**r) for r in rows)
        for name, settings in [("original",ev.ORIGINAL), ("previous",config["previous_stream"]),
                               ("personal",config["stream"]),("pooled",None),
                               ("support",("tangent",.6,"support")),("short_long",("multi",.6,"support")),
                               ("transfer",("transfer",.6,"single"))]:
            rows = events if settings is None else ev.score_trace(packets,settings)
            stats = ev.trace_quality(rows)
            monitor.append(dict(subject=s,model=name,**stats))
            segments.extend(dict(subject=s,model=name,**r) for r in rows)
        print(s, "paired", flush=True)
    for filename,rows in (("cue",summary),("trace",monitor),("trials",trials),("segments",segments)):
        csv_write(out/f"{filename}.csv",list(rows[0]),rows)
    write_json(out/"audit.json",dict(plan=sha(lockfile),files=len(seen),
               hashes={x.name:sha(x) for x in out.glob("*.csv")}))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for flag in ("cache","initial","out","locked","data"):
        parser.add_argument("--"+flag,type=Path,required=flag not in ("locked","data"))
    args=parser.parse_args()
    with mne.use_log_level("ERROR"),threadpool_limits(1):
        if args.locked:
            if not args.data:
                parser.error("--data is required with --locked")
            replicate(args.data,args.cache,args.initial,args.locked,fresh(args.out))
        else:
            lock(args.cache,args.initial,fresh(args.out))
