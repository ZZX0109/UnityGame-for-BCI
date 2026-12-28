"""Freeze against R07–08, then compare all 15 users on R09–10 exactly once."""
from pathlib import Path
import argparse
import numpy as np
from threadpoolctl import threadpool_limits
from . import pair_policy as pol
from . import pair_grid as grid
from . import pair_timing as timing
from . import pair_reference as ref
from . import pair_fit as fit
from . import personal as p
from . import direction_eval as ev
from .contract import obj,write_json,sha,csv_write,fresh
from .experiment import TRAIN,VAL,TEST
from .diagnose import verify

METHODS=fit.m.BASE+("stack","template","late","duration","old_spatial","old_svm")
COHORT=fit.signals.PEOPLE


def sources():
    files=[Path(__file__),*(Path(m.__file__) for m in (pol,grid,timing,ref,ref.prev,ref.hf))]
    return {**fit.sources(),**ev.sources(),**{f.name:sha(f) for f in files}}


def check(root,path):
    lock=obj(path)
    verify(lock["code"]==sources() and lock["margins"]==sha(root/"margin.json")
           and lock["validation"]==sha(root/"ref-7.json") and lock["subjects"]==list(COHORT),
           "source or lock mismatch")


def reference_cue(c):
    x=c["aligned"]
    return np.where(x.max(1)>=.4,x.argmax(1),3),*pol.heads(x)


def metrics(rows):
    out=ev.trace_quality(rows)
    for label in ("OPEN","CLOSE"):
        out[label+"_clean"]=sum(r["actual"]==label and r["hit"] and not r["opposite"] for r in rows)
    out["clean"]=out["OPEN_clean"]+out["CLOSE_clean"]
    return out


def counts(trials,segments):
    return dict(cue=ev.cue_quality(trials),trace=metrics(segments))


def protect(result,base,strict=True):
    c,b=result["cue"],base["cue"]
    t,r=result["trace"],base["trace"]
    return dict(cue=ev.protect_cue(c,b) and c["direct"]>=b["direct"] and
                (not strict or (c["cross"]<b["cross"] and c["rest_active"]<b["rest_active"])),
                trace=ev.protect_trace(t,r) and all(t[k]>=r[k] for k in ("OPEN_clean","CLOSE_clean"))
                and (not strict or t["entries"]<r["entries"]))


def evaluate(root,split,dest):
    rows=timing.augment(root,pol.collect(root,split),split)
    trials,segments=[],[]
    for s,r,c,g,z in rows:
        for name in ("aligned","fused","veto","reroute",*METHODS):
            if name=="aligned":
                (dec,a,b),cmd=reference_cue(c),pol.baseline(z)
            elif name in ("fused","veto","reroute"):
                dec,a,b=pol.fused_cue(c)
                cmd=pol.fused_stream(z,name!="veto",name!="reroute")
            else:
                dec,a,b=pol.decode(c,[name],[name],.5)
                cmd=pol.decode(z,[name],[name],.5,.45)[0]
            verify(np.isfinite(a).all() and np.isfinite(b).all(),"bad probabilities")
            for trial,i,gate,score in zip(r,dec,a,b,strict=True):
                trials.append(dict(subject=s,model=name,trial=trial.trial_id,sample=trial.sample+p.END,
                    actual=trial.action,command=ev.LABELS[i],direct=ev.LABELS[int(score>=.5)],
                    movement=float(gate),open_given_motion=float(score)))
            result=pol.points((s,r,c,g,z),cmd)
            segments.extend(dict(subject=s,model=name,**v) for v in result)
            fast=grid.trace(grid.truth([(s,r,c,g,z)]),cmd[grid.crop((s,r,c,g,z))])
            detail=metrics(result)
            verify((fast["op"],fast["cl"],fast["entries"],fast["starts"],fast["clean"])==
                   (detail["OPEN_hit"],detail["CLOSE_hit"],detail["entries"],detail["correct_start"],
                    detail["clean"]),"transition mismatch")
    summary={}
    groups={"all":COHORT,"history":(1,2,4),"last3":(13,14,15),**{f"S{s:02}":(s,) for s in COHORT}}
    for group,people in groups.items():
        summary[group]={}
        for method in ("aligned","fused","veto","reroute",*METHODS):
            a,b=([r for r in table if r["subject"] in people and r["model"]==method]
                 for table in (trials,segments))
            verify(len(a)==len(b)==len(people)*36,"wrong trial count")
            summary[group][method]=counts(a,b)
    for k,data in (("trials",trials),("segments",segments)):
        csv_write(dest/f"{k}.csv",list(data[0]),data)
    write_json(dest/"summary.json",summary)
    decisions={k:protect(d["fused"],d["aligned"]) for k,d in summary.items()}
    write_json(dest/"guard.json",decisions)
    for k in ("aligned","fused"):
        print(k,summary["all"][k],flush=True)
    return decisions


def main(args):
    dest=fresh(args.out)
    if args.lock:
        check(args.root,args.lock)
        evaluate(args.root,TEST,dest)
        write_json(dest/"audit.json",dict(lock=sha(args.lock),
                   files={f.name:sha(f) for f in dest.iterdir() if f.is_file()}))
    else:
        passes=evaluate(args.root,VAL,dest)
        verify(all(passes["all"].values()),"validation failed")
        write_json(dest/"protocol.json",dict(code=sources(),subjects=COHORT,margins=sha(args.root/"margin.json"),
                   validation=sha(args.root/"ref-7.json"),dev_results=sha(dest/"summary.json"),
                   train=TRAIN,val=VAL,test=TEST,primary="fused",baseline="aligned"))


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    for key in ("root","out","lock"):
        a.add_argument("--"+key,type=Path,required=key!="lock")
    with threadpool_limits(1):
        main(a.parse_args())
