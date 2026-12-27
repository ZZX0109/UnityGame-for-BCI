"""Replay the original locked M3c confirmation cohort with two separate cue controls."""
import argparse
import json
from pathlib import Path
import sys

PRIMARY = "spatial"
CONTROLS = ("precue","posterior_evoked")
METHODS = (PRIMARY,*CONTROLS)
SEED = 8446
DRAWS = 20000


def require(ok,reason):
    if not ok:
        raise ValueError(reason)


def blocks(truth, choices):
    """One block has one of each label. Its hit fraction equals macro recall."""
    require(len(truth)==75 and set(choices)==set(METHODS),"expected 15 balanced blocks")
    require(all(len(p)==75 for p in choices.values()),"incomplete prediction")
    for series in [truth,*choices.values()]:
        require(all(type(y) is int and y in range(5) for y in series),"unknown digit")
    result=[]
    for start in range(0,75,5):
        require(set(truth[start:start+5])==set(range(5)),"invalid cue order")
        result.append([sum(truth[i]==choices[k][i] for i in range(start,start+5)) for k in METHODS])
    return result


def intervals(data, seed=SEED, draws=DRAWS):
    """Within-person conditional block bootstrap. Paired draws for all methods."""
    import numpy as np
    a=np.asarray(data)
    require(a.ndim==3 and a.shape[1:]==(15,3) and len(a)>0 and np.issubdtype(a.dtype,np.integer)
            and a.min()>=0 and a.max()<=5,"bad blocks")
    r=np.random.default_rng(seed)
    boot=sum(t[r.integers(0,15,size=(draws,15))].sum(axis=1) for t in a)
    n=len(a)*75
    boot=boot/n
    hits=a.sum(axis=(0,1))
    def ci(samples):
        return np.quantile(samples,[.025,.975]).tolist()
    rates={m:dict(hits=int(hits[j]),balanced_accuracy=float(hits[j]/n),ci95=ci(boot[:,j]))
           for j,m in enumerate(METHODS)}
    delta={m:dict(delta=float((hits[0]-hits[j])/n),ci95=ci(boot[:,0]-boot[:,j]))
           for j,m in enumerate(CONTROLS,1)}
    return dict(n=n,rates=rates,paired_delta=delta)


def audit(data, root):
    # Existing M3c code performs channel, cue-clock, checksum and model validation.
    import numpy as np
    sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"EEGHand"))
    import finger_confirm as conf
    from finger_spatial_check import digest,load,validate_files
    fs=conf.fs
    path=root/"confirmation"
    lock=path/"protocol.json"
    require(load(lock)==dict(conf.PROTOCOL, subjects=list(fs.NEW[8:]),hashes=conf.identity(root)),
            "different frozen protocol or upstream version")
    records=load(path/"scores.json")
    require(records["protocol"]==digest(lock) and records["selected"]==PRIMARY,"different primary")
    expected=[s for s in fs.NEW[8:] if s!="sub-18"]
    require(records["subjects"]==expected and set(records["excluded"])=={"sub-18"},"changed cohort")
    seen=set()
    fitted={}
    for group, people in conf.GROUPS.items():
        src=path/f"batch{group}.json"
        require(load(src.with_suffix(".lock"))==dict(protocol=digest(lock),model=digest(src)),
                "model changed after lock")
        doc=load(src)
        require(set(doc["models"])==set(people)-{"sub-18"} and
                set(doc["excluded"])==set(people)&{"sub-18"},"unexpected IDs")
        pins={k:v for k,v in fs.targets(False,people).items() if k.startswith("sub-")}
        validate_files(data,doc["sources"],pins,seen)
        fitted.update(doc["models"])
    pins={k:v for k,v in fs.targets(True,expected).items() if k.startswith("sub-")}
    validate_files(data,records["sources"],pins,seen)
    per={}
    raw=[]
    for i,s in enumerate(expected):
        train,y,_,_=fs.read(data,s,1)
        # Refit only as a source check. No R02 data can select or fit a model.
        for name in METHODS:
            reproduced=fs.mi.train(train[name],y)
            for key,value in reproduced.items():
                np.testing.assert_allclose(value,fitted[s][name][key],rtol=1e-8,atol=1e-9)
        x,truth,_,_=fs.read(data,s,2)
        pred=fs.infer(fitted[s],x)
        decisions={k:pred[k].argmax(axis=1).tolist() for k in METHODS}
        row=blocks(truth.tolist(),decisions)
        summary=intervals([row],seed=SEED+i+1)
        for name in (PRIMARY,"precue"):
            require(summary["rates"][name]["hits"]==records["methods"][name]["hits_per_subject"][i],
                    "upstream replay mismatch")
        per[s]=summary
        raw.append(row)
    return dict(schema="finger-cue-review/1",dataset="ds008446 v1.0.1",license="CC0",
                source="public historical replay",seed=SEED,draws=DRAWS,method=PRIMARY,
                lock_sha256=digest(lock),subjects=per,excluded=["sub-18"],
                all_subjects=intervals(raw),independent_visual_only_condition=False,
                new_participants=False,actuation_enabled=False)


if __name__=="__main__":
    from threadpoolctl import threadpool_limits
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--data",type=Path,required=True,help="M3c data parent of ds008446")
    cli.add_argument("--root",type=Path,required=True,help="M3c directory containing confirmation/")
    cli.add_argument("--out",type=Path,required=True)
    args=cli.parse_args()
    with threadpool_limits(limits=1):
        result=audit(args.data/"ds008446",args.root)
    with args.out.open("x",encoding="utf8") as stream:
        json.dump(result,stream,indent=2,allow_nan=False)
