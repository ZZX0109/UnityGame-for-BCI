"""Run-level evaluation. The last two runs are opened only in the score command."""
from pathlib import Path
import argparse

import numpy as np
from threadpoolctl import threadpool_limits

from .contract import csv_write, obj, write_json, fresh, sha
from .diagnose import verify
from .experiment import VAL, TEST
from .direction_features import DEV, NEW
from . import direction_models as m
from . import personal as p
from .compare_personal import choose

LABELS = p.LABELS+("REJECT",)
ORIGINAL = ("tangent", .6, "single")


def cue_quality(rows):
    d = p.score_cued(rows)
    mat = d.pop("matrix")
    return dict(**d, cross=mat[0][1]+mat[1][0],
                direct=sum(r["actual"] != "REST" and r["direct"] == r["actual"] for r in rows))


def trace_quality(rows):
    stats = p.stream_stats(rows)
    for cls in ("OPEN","CLOSE"):
        sub = [r for r in rows if r["actual"] == cls]
        for key in ("hit","correct_start","opposite"):
            stats[cls+"_"+key] = sum(r[key] for r in sub)
    return stats


def score_cue(packets, config):
    method, threshold, _ = config
    result = []
    for trials, scores, _, _, _ in packets:
        base = method.removeprefix("resolve_")
        probs = scores[base]
        best = probs[:, :2].argmax(1)
        for row, i, expert in zip(p.cued(probs, trials, threshold), best, scores["expert"], strict=True):
            # Gate and its reported scores stay untouched. Only re-route accepted movements.
            if base != method and max(expert[:2]) >= .7*sum(expert[:2]):
                i = int(expert[:2].argmax())
                if row["command"] in LABELS[:2]:
                    row["command"] = LABELS[i]
            result.append(dict(row, direct=LABELS[i]))
    return result


def score_trace(packets, config):
    method, threshold, policy = config
    result = []
    for trials, _, grid, probs, _ in packets:
        verify(np.all(np.diff(grid) == p.HOP), "non-contiguous trace")
        if policy == "triple":
            result.extend(p.score_stream(p.stream(grid,probs[method],3,threshold),trials))
            continue
        cmd = m.decide(probs[method], threshold, policy)
        result.extend(p.score_stream([(int(t),LABELS[i]) for t,i in zip(grid, cmd, strict=True)],trials))
    return result


def packets_for(cache, subject, split):
    # Transfer donors never include the target or any additional subject.
    donor = m.fit_transfer(cache, tuple(s for s in DEV if s != subject))
    local = m.Local(cache, subject)
    packets = []
    for r in m.read_cache(cache,subject,split):
        scores = local.predict({k:r[k] for k in m.BASES+m.FEATURES}, donor)
        trials = [p.old.gdf.Trial(str(i), int(t), str(label)) for i,t,label in
                  zip(r["ids"],r["cue"],r["target"],strict=True)]
        packets.append((trials, {k:x[:18] for k,x in scores.items()}, r["grid"],
                        {k:x[18:] for k,x in scores.items()}, ""))
    return packets


def protect_cue(s, ref):
    return (all(s[k]>=ref[k] for k in ("open_tp","close_tp","correct"))
            and s["cross"]<=ref["cross"] and s["rest_active"]<=ref["rest_active"])


def protect_trace(s, ref):
    return (all(s[k]>=ref[k] for k in ("OPEN_hit","CLOSE_hit","correct_start"))
            and all(s[k]<=ref[k] for k in ("opposite","entries","rest_hops","rest_trials_active")))


def calibrate(cache, s):
    packets = packets_for(cache, s, VAL)
    legacy = choose(packets)
    cue = {ORIGINAL:cue_quality(score_cue(packets, ORIGINAL))}
    trace = {ORIGINAL:trace_quality(score_trace(packets, ORIGINAL))}
    for method in m.CUE_MODELS:
        for threshold in (.6,.5,.4):
            key = (method,threshold,"single")
            cue[key] = cue_quality(score_cue(packets,key))
    for threshold in (.5,.6):
        key = ("resolve_"+legacy["cued"],threshold,"single")
        cue[key] = cue_quality(score_cue(packets,key))
    for method in m.TRACE_MODELS:
        for threshold in (.6,.5,.45):
            for gate in ("single","support","double","weak"):
                key = (method,threshold,gate)
                trace[key] = trace_quality(score_trace(packets,key))
    for gate in ("open_only", "close_only"):
        key = ("tangent", .6, gate)
        trace[key] = trace_quality(score_trace(packets,key))
    return packets,legacy,cue,trace


def pick(legacy, cues, traces):
    anchor = (legacy["cued"], .6, "single")
    reference = cues[anchor]
    safe = [k for k,v in cues.items() if protect_cue(v, reference) and
            all(v[f] >= cues[ORIGINAL][f] for f in ("open_tp","close_tp","correct"))]
    def rank(v):
        return (v["correct"]+min(v["open_tp"],v["close_tp"])-v["cross"],
                v["direct"], -v["rest_active"], -v["rejected"])
    cue = max(safe, key=lambda k: rank(cues[k])) if safe else anchor
    baseline = traces[ORIGINAL]
    candidates = [k for k,v in traces.items() if protect_trace(v,baseline) and
                  v["entries"] < baseline["entries"]]
    def penalty(v):
        return (v["entries"], -min(v["OPEN_hit"],v["CLOSE_hit"]), -v["hits"],
                v["rest_hops"], v["opposite"])
    stream = min(candidates, key=lambda k:penalty(traces[k])) if candidates else ORIGINAL
    return dict(cue=cue, stream=stream, cue_options=len(safe), stream_options=len(candidates),
                previous_cue=anchor, previous_stream=(legacy["stream"],.6,
                    {1:"single",2:"double",3:"triple"}[legacy["count"]]))


def record_scores(dest, s, mode, scores, name):
    for params, stats in scores.items():
        dest.append(dict(subject=s, mode=mode, model=name, method=params[0],
                         threshold=params[1], policy=params[2], **stats))


def sources():
    here = Path(__file__).parent
    return {name:sha(here/name) for name in ("direction_eval.py","direction_models.py",
            "direction_features.py","personal.py","compare_personal.py")}


def freeze(cache, out):
    plans, cue, trace = {}, [], []
    for s in DEV+NEW:
        _,legacy,c,t = calibrate(cache,s)
        chosen = pick(legacy,c,t)
        plans[str(s)] = dict(**chosen, input=sha(cache/f"S{s:02}"/"development.json"))
        record_scores(cue,s,"validation",c,"search")
        record_scores(trace,s,"validation",t,"search")
        print(s,chosen["cue"],chosen["stream"],flush=True)
    csv_write(out/"cue.csv", list(cue[0]), cue)
    csv_write(out/"trace.csv", list(trace[0]), trace)
    write_json(out/"selection.json",dict(sources=sources(),plans=plans,development=DEV,new=NEW))


def score(cache, out, selection):
    frozen = obj(selection)
    verify(frozen["sources"] == sources(), "implementation changed")
    cues, traces, pairs, streams = [], [], [], []
    seen = set()
    for s in DEV+NEW:
        folder = cache/f"S{s:02}"
        plan = frozen["plans"][str(s)]
        meta = obj(folder/"test.json")
        verify(plan["input"] == sha(folder/"development.json") and
               meta["weights"] == obj(folder/"development.json")["weights"],"training changed")
        ids = set(meta["files"].values())
        verify(len(ids)==10 and not seen.intersection(ids),"repeated recording")
        seen.update(ids)
        packets = packets_for(cache,s,TEST)
        for name, config in [("original",ORIGINAL), ("previous",plan["previous_cue"]),
                             ("candidate",plan["cue"])]+[(k,(k,.6,"single")) for k in m.CUE_MODELS]:
            rows = score_cue(packets,config)
            metrics = cue_quality(rows)
            raw = cue_quality(score_cue(packets,(config[0],0.,"single")))
            metrics.update(raw_correct=raw["correct"],raw_cross=raw["cross"])
            record_scores(cues,s,"test",{tuple(config):metrics},name)
            for row in rows:
                pairs.append(dict(subject=s,model=name,**row))
        for name,config in [("original",ORIGINAL),("previous",plan["previous_stream"]),
                            ("candidate",plan["stream"]),("support",("tangent",.6,"support")),
                            ("short_long",("multi",.6,"support")),("transfer",("transfer",.6,"single"))]:
            rows = score_trace(packets,config)
            record_scores(traces,s,"test",{tuple(config):trace_quality(rows)},name)
            for r in rows:
                streams.append(dict(subject=s,model=name,**r))
        print(s, "scored",flush=True)
    for title, rows in (("cue",cues),("trace",traces),("trials",pairs),("segments",streams)):
        csv_write(out/(title+".csv"), list(rows[0]), rows)
    write_json(out/"audit.json",dict(plan_sha256=sha(selection),records=len(seen),
               source="public historical MI",new=NEW,development=DEV,
               csv_sha256={x.name:sha(x) for x in out.glob("*.csv")}))


if __name__ == "__main__":
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("--cache",type=Path,required=True)
    args.add_argument("--out",type=Path,required=True)
    args.add_argument("--score-frozen",type=Path)
    a = args.parse_args()
    with threadpool_limits(1):
        if a.score_frozen:
            score(a.cache,fresh(a.out),a.score_frozen)
        else:
            freeze(a.cache,fresh(a.out))
