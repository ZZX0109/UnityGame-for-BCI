"""One-shot command de-duplication, no change to the classifier or saved EEG.
Only this additional analysis is exploratory after the main paired experiment.
"""
import argparse
from pathlib import Path
import numpy as np
from . import pair_eval as pe
from . import pair_policy as pol
from . import personal as p
from . import pair_signals as bank
from .contract import obj,sha,csv_write,write_json,fresh
from .diagnose import verify
from .experiment import VAL,TEST


def one_shot(cmd,rest,release=.30,gaps=1):
    """Suppress a repeated command after a brief ambiguous gap until the next release."""
    verify(len(cmd)==len(rest) and np.isfinite(rest).all() and np.isin(cmd,[0,1,2,3]).all(),
           "invalid trace")
    out=cmd.copy()
    last,gap,blocked=2,0,False
    for i,v in enumerate(cmd):
        if v>=2:
            if v==2 or rest[i]>=release or gap>=gaps:
                last,blocked=2,False
            gap+=1
            continue
        if v!=last:
            blocked=False
        elif gap:
            blocked=True
        if blocked:
            out[i]=3
        last,gap=v,0
    return out


def evaluate(root,split,dest):
    references=obj(root/f"ref-{split[0]}.json")
    policies={"aligned":None,"repeat":(.30,1)}
    if split==VAL:
        policies["extended"]=(.35,2)
    out={name:[] for name in policies}
    for s in bank.PEOPLE:
        file=root/f"ref{s}-{split[0]}.npz"
        verify(sha(file)==references[str(s)],"reference changed")
        with np.load(file,allow_pickle=False) as ref:
            for i,r in enumerate(bank.read(root,s,split)):
                x=ref[f"stream{i}"]
                cmd=pol.baseline({"aligned":x})
                rest=pol.smooth(x,.45)[:,2]
                trials=[p.old.gdf.Trial(str(k),int(t),p.LABELS[v]) for k,t,v in
                        zip(r["ids"],r["cue"],r["y"],strict=True)]
                verify(np.all(np.diff(r["grid"])==p.HOP),"signal gap")
                for name,settings in policies.items():
                    z=cmd if settings is None else one_shot(cmd,rest,*settings)
                    details=pol.points((s,trials,None,r["grid"],None),z)
                    out[name].extend(dict(subject=s,model=name,**row) for row in details)
    baseline=out["aligned"]
    def losses(rows,field):
        return [(a["subject"],a["trial"]) for a,b in zip(baseline,rows,strict=True)
                if a["actual"]!="REST" and a[field] and not b[field]]
    stats={}
    for name,rows in out.items():
        stats[name]=dict(**pe.metrics(rows),lost=losses(rows,"hit"),lost_start=losses(rows,"correct_start"))
    csv_write(dest/"segments.csv",list(baseline[0]),[r for v in out.values() for r in v])
    write_json(dest/"stats.json",stats)
    return stats


def main(args):
    path=Path(__file__)
    if args.lock:
        lock=obj(args.lock)
        verify(lock["code"]==sha(path) and lock["sources"]==pe.sources(),"rule changed")
        evaluate(args.root,TEST,fresh(args.out))
    else:
        dest=fresh(args.out)
        v=evaluate(args.root,VAL,dest)
        result=v["repeat"]
        verify(not result["lost"] and not result["lost_start"] and
               result["entries"]<v["aligned"]["entries"],"unsafe rule")
        write_json(dest/"policy.json",dict(code=sha(path),sources=pe.sources(),selected="repeat",
                   validation=sha(dest/"stats.json")))


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    for k in ("root","out","lock"):
        a.add_argument("--"+k,type=Path,required=k!="lock")
    main(a.parse_args())
