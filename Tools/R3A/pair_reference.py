"""Recompute the rolling comparator without keeping a second raw feature bank."""
import argparse
from pathlib import Path
import mne
import numpy as np
from threadpoolctl import threadpool_limits
from . import hop_eval as prev
from . import direction_eval as ev
from . import hop_features as hf
from . import pair_signals as bank
from .experiment import TRAIN, VAL, TEST
from .contract import write_json,sha
from .diagnose import verify


def prepare(args,s,split):
    folder={1:args.s1,2:args.s2}.get(s,args.data/f"S{s:02}_MI")
    models=prev.fit([hf.extract(folder,args.cache,s,k) for k in TRAIN])
    base=ev.packets_for(args.cache,s,split)
    saved={}
    for i,(k,(_,cue,grid,stream,_)) in enumerate(zip(split,base,strict=True)):
        data=hf.extract(folder,args.cache,s,k)
        verify(np.array_equal(grid,data["ends"][18:]),"grid mismatch")
        endpoint=prev.predict(models,data)
        for name,t,ids in (("cue",cue,slice(0,18)),("stream",stream,slice(18,None))):
            e=endpoint["endpoint"][ids]
            heads=endpoint["heads"][ids]
            committee=(t["svm"]+t["blend"]+e)/3
            if name=="cue":
                legacy=(committee+(e+heads+t["direction"])/3)/2
            else:
                legacy=(committee+heads)/2
            saved[f"{name}{i}"]=legacy
            saved[f"svm_{name}{i}"]=t["svm"]
            saved[f"spatial_{name}{i}"]=t["spatial"]
            saved[f"tangent_{name}{i}"]=t["tangent"]
    dest=args.root/f"ref{s}-{split[0]}.npz"
    np.savez(dest,**saved)
    return sha(dest)


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    for key in ("root","s1","s2","data","cache"):
        a.add_argument("--"+key,type=Path,required=True)
    a.add_argument("--lock",type=Path)
    args=a.parse_args()
    if args.lock:
        from .pair_eval import check
        check(args.root,args.lock)
    split=TEST if args.lock else VAL
    with mne.use_log_level("ERROR"),threadpool_limits(1):
        hashes={}
        for s in bank.PEOPLE:
            hashes[s]=prepare(args,s,split)
            print("reference",s,flush=True)
        write_json(args.root/f"ref-{split[0]}.json",hashes)
