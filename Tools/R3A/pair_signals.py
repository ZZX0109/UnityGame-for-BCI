"""Causal feature bank. No trial references are used to compute the running grid."""
import argparse
from pathlib import Path
import mne
import numpy as np
from scipy.signal import butter, sosfilt
from .contract import obj, sha, write_json
from .experiment import FS, TRAIN, VAL, TEST, File, old, engine
from .personal import HOP, END, WINDOW, LABELS
from .diagnose import verify

PEOPLE = tuple(range(1,16))


def extract(x, ends):
    verify(x.shape[0]==61 and ends.min()>=WINDOW and ends.max()<=x.shape[1], "bad sample")
    x=x-x.mean(0,keepdims=True)
    def binned(lo,hi,width,n,square):
        filt=butter(4,(lo,hi),fs=FS,btype="bandpass",output="sos")
        z=sosfilt(filt,x,axis=-1)
        if square:
            z **= 2
        prefix=np.pad(z.cumsum(1),((0,0),(1,0)))
        idx=np.maximum(0,ends[:,None]-np.arange(n,-1,-1)*width)
        v=np.diff(prefix[:,idx],axis=2).transpose(1,0,2)/width
        return np.log(np.maximum(1e-28,v)) if square else v
    waveform=binned(.35,10,16,80,False)
    power=np.stack([binned(lo,hi,HOP,10,True) for lo,hi in ((8,13),(13,25))],axis=1)
    return dict(wave=waveform.astype('f4'),power=power.astype('f4'))


def build(args,s,runs):
    folder={1:args.s1,2:args.s2}.get(s,args.data/f"S{s:02}_MI")
    files=old.gdf.discover(folder,s,"MI")
    cache=args.cache/f"S{s:02}"
    meta=obj(cache/("test.json" if runs==TEST else "development.json"))
    target=args.root/"bank"/f"S{s:02}"
    target.mkdir(exist_ok=True,parents=True)
    digests={}
    for k in runs:
        raw=File(files[k],s,k)
        verify(meta["files"][str(k)]==raw.sha256,"different GDF")
        ok=np.isfinite(raw.data).all(0)
        size=int(ok.sum())
        verify(ok[:size].all(),"nonfinite gap")
        events=[(t,old.gdf.ACTIONS[c]) for t,c in engine.events(files[k]) if c in old.gdf.ACTIONS]
        cue=np.array([t for t,c in events])
        y=np.array([LABELS.index(c) for t,c in events])
        verify(np.all(np.bincount(y,minlength=3)==6),"trial count")
        grid=np.arange(WINDOW,size+1,HOP)
        check=cache/f"{k}.npz"
        verify(sha(check)==meta["artifacts"][str(k)],"changed reference")
        with np.load(check,allow_pickle=False) as ref:
            verify(np.array_equal(cue,ref["cue"]) and np.array_equal(np.array(LABELS)[y],ref["target"])
                   and (k in TRAIN or np.array_equal(grid,ref["grid"])),"trial mismatch")
            ids=ref["ids"]
        if k in TRAIN:
            # Exact endpoint plus the actual preceding eight asynchronous hops.
            stops=grid[np.searchsorted(grid,cue+FS//2,side="right")[:,None]+np.arange(8)]
            verify(np.all(stops[:,-1]<=cue+END),"future crop")
            grid=stops.ravel()
        path=target/f"{k}.npz"
        values=extract(raw.data[:,:size],np.r_[cue+END,grid])
        np.savez(path,**values,y=y,cue=cue,grid=grid,ids=ids,digest=raw.sha256)
        digests[k]=sha(path)
    write_json(target/("test.json" if runs==TEST else "dev.json"),
               dict(source=sha(Path(__file__)),digests=digests))
    print("verified",s,runs,flush=True)


def read(root,s,split):
    verify(split in (TRAIN,VAL,TEST) and s in PEOPLE,"unexpected selection")
    folder=root/"bank"/f"S{s:02}"
    spec=obj(folder/("test.json" if split==TEST else "dev.json"))
    verify(spec["source"]==sha(Path(__file__)),"features changed")
    for k in split:
        f=folder/f"{k}.npz"
        verify(sha(f)==spec["digests"][str(k)],"corrupt bank")
        with np.load(f,allow_pickle=False) as x:
            yield dict(x)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("root","s1","s2","data","cache"):
        parser.add_argument("--"+key,type=Path,required=True)
    parser.add_argument("--lock",type=Path)
    args=parser.parse_args()
    if args.lock:
        from .pair_eval import check
        check(args.root,args.lock)
    with mne.use_log_level("ERROR"):
        for subject in PEOPLE:
            build(args,subject,TEST if args.lock else TRAIN+VAL)
