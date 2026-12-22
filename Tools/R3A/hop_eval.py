"""Validate endpoint and rolling policies independently, then apply one locked rule to all users."""
import argparse
from pathlib import Path
import numpy as np
import mne
from threadpoolctl import threadpool_limits
from . import direction_eval as ev
from . import direction_cohort as co
from . import hop_features as hf
from . import personal as p
from .experiment import TRAIN, VAL, TEST
from .contract import csv_write, fresh, obj, sha, write_json
from .diagnose import verify


def load(folder,cache,s,k):
    with np.load(folder/f"S{s:02}"/f"{k}.npz",allow_pickle=False) as f:
        d = dict(f)
    manifest = obj(cache/f"S{s:02}"/("test.json" if k in TEST else "development.json"))
    verify(d["code"]==sha(Path(hf.__file__)) and d["sha"]==manifest["files"][str(k)],"stale features")
    with np.load(cache/f"S{s:02}"/f"{k}.npz",allow_pickle=False) as ref:
        verify(np.array_equal(d["target"],ref["target"]),"label mismatch")
        expected = ((ref["cue"][:,None]+np.arange(3,11)*p.HOP).ravel() if k in TRAIN
                    else np.r_[ref["cue"]+p.END,ref["grid"]])
        verify(np.array_equal(d["ends"],expected),"time mismatch")
    return d


def fit(training):
    data = {key:np.concatenate([r[key] for r in training]) for key in ("target","power","erp")}
    y = np.repeat(data["target"],8)
    move = y!="REST"
    x = np.column_stack((data["erp"],data["power"]))
    # Two heads share neither the classifier nor the decision threshold.
    gate = ev.m.logistic(data["power"],move,.002)
    pair = ev.m.logistic(x[move],y[move]=="OPEN",.001)
    full = ev.m.logistic(x,y,.001)
    end = np.arange(7,len(y),8)
    local = ev.m.logistic(x[end],y[end],.002)
    verify(tuple(local.classes_)==tuple(full.classes_)==p.LABELS,"label order")
    return gate,pair,full,local


def predict(models,d):
    gate,pair,full,local = models
    x = np.column_stack((d["erp"],d["power"]))
    a = gate.predict_proba(d["power"])[:,1]
    b = pair.predict_proba(x)[:,1]
    return {"heads":np.column_stack((a*(1-b),a*b,1-a)),
            "rolling":full.predict_proba(x),"endpoint":local.predict_proba(x)}


def packets(folder,cache,s,split):
    models=fit([load(folder,cache,s,k) for k in TRAIN])
    base=ev.packets_for(cache,s,split)
    for k,(_,cue,_,stream,_) in zip(split,base,strict=True):
        d=load(folder,cache,s,k)
        for key,x in predict(models,d).items():
            cue[key],stream[key]=x[:18],x[18:]
        for t in (cue,stream):
            t["spectral"]=(t["spatial"]+t["tangent"]+t["multi"])/3
            t["committee"]=(t["svm"]+t["blend"]+t["endpoint"])/3
            t["detector"]=(t["heads"]+t["rolling"]+t["spectral"])/3
            t["mixed"]=(t["heads"]+t["rolling"]+t["committee"])/3
            t["combined"]=(t["rolling"]+t["multi"])/2
            t["paired"]=(t["endpoint"]+t["heads"]+t["direction"])/3
    return base


def stream_rows(rows,config):
    key,lo,hi=config
    out=[]
    for trials,_,grid,probs,_ in rows:
        verify(np.all(np.diff(grid)==p.HOP),"grid")
        commands=co.stable(probs[key],lo,hi)
        out.extend(p.score_stream([(int(t),ev.LABELS[j]) for t,j in zip(grid,commands,strict=True)],trials))
    return out


def sources():
    return dict(**ev.sources(),**{f.name:sha(f) for f in
                (Path(__file__),Path(hf.__file__),Path(co.__file__))})


def validation(folder,cache,dest):
    joint,old_cue,old_trace=[],[],[]
    for s in hf.CAL:
        rows=packets(folder,cache,s,VAL)
        plan=ev.choose(rows)
        old_cue.extend(ev.score_cue(rows,(plan["cued"],.6,"single")))
        old_trace.extend(ev.score_trace(rows,(plan["stream"],.6,{1:"single",2:"double",3:"triple"}[plan["count"]])))
        joint.extend(rows)
    refs=[ev.cue_quality(old_cue),ev.cue_quality(ev.score_cue(joint,ev.ORIGINAL))]
    trace_refs=[ev.trace_quality(old_trace),ev.trace_quality(ev.score_trace(joint,ev.ORIGINAL))]
    print(refs,trace_refs,flush=True)
    cue,stream=[],[]
    for name in ("heads","rolling","endpoint","committee","detector","mixed","combined","paired"):
        for i in range(14,25):
            cut=i/40
            c=ev.cue_quality(ev.score_cue(joint,(name,cut,"single")))
            cue.append(dict(model=name,cut=cut,**c))
            for increment in (0,.05,.10,.15):
                t=ev.trace_quality(stream_rows(joint,(name,cut,cut+increment)))
                stream.append(dict(model=name,lo=cut,hi=cut+increment,**t))
    for file,items in (("cue",cue),("trace",stream)):
        csv_write(dest/(file+".csv"),list(items[0]),items)
    write_json(dest/"baseline.json",dict(cue=refs,trace=trace_refs))

# Selected on S01–12 R07/08 only. R09/10 of S01–12 are historical regression checks.
RULE = dict(cue=["paired","committee",.4],trace=["committee","heads",.375,.45])


def smooth(scores, memory):
    from scipy.signal import lfilter
    verify(0 <= memory < 1 and np.isfinite(scores).all(), "invalid smoothing input")
    # Zero initial state for each run. Current score gets 55% weight.
    return lfilter([1-memory],[1,-memory],scores,axis=0)


def candidate(rows):
    left,right,cut=RULE["cue"]
    first,second,threshold,memory=RULE["trace"]
    combined=[]
    for ts,c,g,z,d in rows:
        combined.append((ts,dict(c,aligned=(c[left]+c[right])/2),g,
                         dict(z,aligned=smooth((z[first]+z[second])/2,memory)),d))
    return ev.score_cue(combined,("aligned",cut,"single")),stream_rows(combined,("aligned",threshold,threshold))


def score(rows,plan):
    cue,trace=candidate(rows)
    pooled,continuous=co.evaluate(rows,co.RULE)
    return {"original":(ev.score_cue(rows,ev.ORIGINAL),ev.score_trace(rows,ev.ORIGINAL)),
            "previous":(ev.score_cue(rows,(plan["cued"],.6,"single")),
                        ev.score_trace(rows,(plan["stream"],.6,{1:"single",2:"double",3:"triple"}[plan["count"]]))),
            "pooled":(pooled,continuous),"aligned":(cue,trace)}


def group(scored):
    result={}
    for name in scored[0]:
        trials=[r for d in scored for r in d[name][0]]
        segments=[r for d in scored for r in d[name][1]]
        c=ev.cue_quality(trials)
        c["raw_correct"]=sum(r["prediction"]==r["actual"] for r in trials)
        t=ev.trace_quality(segments)
        t["clean_hits"]=sum(r["actual"]!="REST" and r["hit"] and not r["opposite"] for r in segments)
        result[name]={"cue":c,"trace":t}
    return result


def passes(after,before):
    c,b=after["cue"],before["cue"]
    t,r=after["trace"],before["trace"]
    return (ev.protect_cue(c,b) and c["direct"]>=b["direct"] and c["rest_active"]<b["rest_active"]
            and ev.protect_trace(t,r) and t["entries"]<r["entries"] and t["clean_hits"]>=r["clean_hits"])


def seal(folder,cache,dest):
    results=[]
    for s in hf.CAL:
        rows=packets(folder,cache,s,VAL)
        results.append(score(rows,ev.choose(rows)))
    report=group(results)
    for name,d in report.items():
        print(name,d,flush=True)
    verify(passes(report["aligned"],report["previous"]),"failed validation guard")
    write_json(dest/"protocol.json",dict(rule=RULE,sources=sources(),calibration=hf.CAL,held=hf.FINAL,
               reference={s:sha(cache/f"S{s:02}"/"development.json") for s in hf.CAL},validation=report))


def test(args,dest):
    protocol=obj(args.protocol)
    verify(protocol["sources"]==sources() and protocol["rule"]==RULE and
           protocol["held"]==list(hf.FINAL),"protocol changed")
    pooled={}
    seen=set()
    for s in hf.CAL+hf.FINAL:
        folder={1:args.s1,2:args.s2}.get(s,args.data/f"S{s:02}_MI")
        ref=args.cache/f"S{s:02}"
        if s in hf.FINAL:
            if not (ref/"development.json").exists():
                co.write_cache(folder,s,args.cache,False)
            hf.build(folder,args.cache,args.hop,s,TRAIN+VAL)
        else:
            verify(sha(ref/"development.json")==protocol["reference"][str(s)],"changed calibration")
        plan=ev.choose(ev.packets_for(args.cache,s,VAL))
        if not (ref/"test.json").exists():
            co.write_cache(folder,s,args.cache,True)
        meta=obj(ref/"test.json")
        dev=obj(ref/"development.json")
        ids=set(meta["files"].values())
        verify(len(ids)==10 and not ids.intersection(seen) and meta["weights"]==dev["weights"] and
               all(meta["files"][k]==v for k,v in dev["files"].items()),"unexpected split")
        seen.update(ids)
        hf.build(folder,args.cache,args.hop,s,TEST)
        rows=packets(args.hop,args.cache,s,TEST)
        pooled[s]=score(rows,plan)
        for model,(cue,trace) in pooled[s].items():
            verify(len(cue)==len(trace)==36 and all(
                (u["trial"],u["actual"])==(v["trial"],v["actual"]) for u,v in zip(cue,trace)),
                "unpaired outputs")
        print("paired",s,flush=True)
    report={}
    for k,ids in {"history":(1,2,4),"development":hf.CAL,"held":hf.FINAL,"all":hf.CAL+hf.FINAL,
                  **{f"S{s:02}":(s,) for s in pooled}}.items():
        result=group([pooled[s] for s in ids])
        report[k]=result
    for j,name in enumerate(("trials","segments")):
        rows=[dict(subject=s,model=m,**r) for s,d in pooled.items() for m,pair in d.items() for r in pair[j]]
        csv_write(dest/(name+".csv"),list(rows[0]),rows)
    write_json(dest/"summary.json",report)
    write_json(dest/"audit.json",dict(protocol=sha(args.protocol),recordings=len(seen),
               passed={k:passes(v["aligned"],v["previous"]) for k,v in report.items()},
               outputs={f.name:sha(f) for f in dest.iterdir() if f.is_file()}))


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    for name in ("cache","hop","out","protocol","s1","s2","data"):
        a.add_argument("--"+name,type=Path,required=name in ("cache","hop","out"))
    a.add_argument("--grid",action="store_true")
    args=a.parse_args()
    with mne.use_log_level("ERROR"),threadpool_limits(1):
        if args.protocol:
            if not all([args.data,args.s1,args.s2]) or args.grid:
                a.error("scoring needs --s1 --s2 --data and no --grid")
            test(args,fresh(args.out))
        elif args.grid:
            validation(args.hop,args.cache,fresh(args.out))
        else:
            seal(args.hop,args.cache,fresh(args.out))
