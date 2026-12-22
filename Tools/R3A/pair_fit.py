"""Build training-only, out-of-fold calibration margins and validation scores."""
import argparse
from pathlib import Path
import numpy as np
from threadpoolctl import threadpool_limits
from . import pair_models as m
from . import pair_signals as signals
from .contract import sha,write_json,obj
from .diagnose import verify
from .experiment import TRAIN,VAL,TEST


def sources():
    return {f.name:sha(f) for f in (Path(m.__file__),Path(signals.__file__),Path(__file__))}


def prepare(root):
    stats=m.templates(root)
    for s in signals.PEOPLE:
        c,z,y=m.crossfit(root,s,stats)
        val=m.outputs(list(m.read(root,s,TRAIN)),list(m.read(root,s,VAL)),m.Donor(stats,s))
        np.savez(root/f"base{s}.npz",c=c,z=z,y=y,cval=val[0],zval=val[1])
        print("held out each training run",s,flush=True)
    write_json(root/"margin.json",dict(sources=sources(),files={s:sha(root/f"base{s}.npz") for s in signals.PEOPLE},
               dev={s:sha(root/f"bank/S{s:02}/dev.json") for s in signals.PEOPLE}))


def models(root):
    manifest=obj(root/"margin.json")
    verify(manifest["sources"]==sources(),"margin source changed")
    data={}
    for s in signals.PEOPLE:
        file=root/f"base{s}.npz"
        verify(sha(file)==manifest["files"][str(s)] and
               sha(root/f"bank/S{s:02}/dev.json")==manifest["dev"][str(s)],"calibration changed")
        with np.load(file,allow_pickle=False) as f:
            data[s]=dict(f)
    def array(k):
        return np.concatenate([r[k] for r in data.values()])
    y=array("y")
    return (m.Stack(array("c"),y),m.Stack(array("z"),np.repeat(y,8))),data


def evaluate(root,split):
    verify(split in (VAL,TEST),"unexpected split")
    (single,continuous),margins=models(root)
    donors=m.templates(root) if split==TEST else None
    seen=set()
    for s in signals.PEOPLE:
        runs=list(m.read(root,s,split))
        if split==VAL:
            c,z=margins[s]["cval"],margins[s]["zval"]
        else:
            tr=list(m.read(root,s,TRAIN))
            c,z=m.outputs(tr,runs,m.Donor(donors,s))
        c,z=single.predict(c),continuous.predict(z)
        offset=0
        for i,r in enumerate(runs):
            digest=str(r["digest"])
            verify(digest not in seen,"duplicate run")
            seen.add(digest)
            end=offset+len(r["grid"])
            yield s,r,{k:v[i*18:i*18+18] for k,v in c.items()},{k:v[offset:end] for k,v in z.items()}
            offset=end
        verify(offset==len(z["stack"]),"grid mismatch")


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    a.add_argument("--root",type=Path,required=True)
    with threadpool_limits(1):
        prepare(a.parse_args().root)
