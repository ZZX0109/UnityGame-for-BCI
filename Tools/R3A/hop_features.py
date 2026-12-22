"""Causal, grid-aligned training features for the Ofner historical replay only."""
import argparse
from pathlib import Path
import mne
import numpy as np
from scipy.signal import sosfilt, butter
from . import personal as p
from .experiment import TRAIN, VAL, TEST, FS, old, File, engine
from .contract import obj, sha, write_json
from .diagnose import verify

CAL = tuple(range(1,13))
FINAL = (13,14,15)


def features(signal, ends):
    # Average reference. Trailing bins only. Earlier 1 s of power is a moving
    # reference, not a pre-cue marker. Zero history at run onset only.
    x = signal - signal.mean(axis=0,keepdims=True)
    def band(lo,hi):
        return sosfilt(butter(4,(lo,hi),fs=FS,btype="bandpass",output="sos"),x,axis=-1)
    def bins(data,width,n):
        idx = ends[:,None] - np.arange(n,-1,-1)*width
        prefix = np.pad(np.cumsum(data,axis=-1),((0,0),(1,0)))
        return np.diff(prefix[:,idx.clip(0)],axis=-1).transpose(1,0,2)/width
    verify(ends.min()>=2*FS and ends.max()<=x.shape[1],"outside EEG")
    # Time-domain geometry of the current epoch. Normalization is per example.
    slow = bins(band(.3,5),FS//8,16)
    erp = slow / np.maximum(slow.std((1,2),keepdims=True),1e-15)
    power = []
    for limits in ((8,13),(13,30)):
        energy = bins(band(*limits)**2,FS//2,6)
        z = np.log(np.maximum(energy,1e-28))
        now = np.log(np.maximum(energy[:,:,-2:].mean(-1),1e-28))
        before = np.log(np.maximum(energy[:,:,:2].mean(-1),1e-28))
        power.extend((now,now-before,z[:,:,-1]-z[:,:,-3]))
    return dict(erp=erp.reshape(len(ends),-1),power=np.concatenate(power,axis=1))


def extract(folder,cache,s,k):
    path = old.gdf.discover(folder,s,"MI")[k]
    raw = File(path,s,k)
    match = obj(cache/f"S{s:02}"/("test.json" if k in TEST else "development.json"))
    verify(raw.sha256==match["files"][str(k)],"recording mismatch")
    valid = np.isfinite(raw.data).all(axis=0)
    n = int(valid.sum())
    verify(valid[:n].all(),"EEG gap")
    cues = [(t,old.gdf.ACTIONS[c]) for t,c in engine.events(path) if c in old.gdf.ACTIONS]
    verify(len(cues)==18,"cue count")
    target = np.array([label for t,label in cues])
    times = np.array([t for t,label in cues])
    if k in TRAIN:
        ends = (times[:,None]+np.arange(3,11)*p.HOP).ravel()
    else:
        ends = np.r_[times+p.END, np.arange(p.WINDOW,n+1,p.HOP)]
    return dict(**features(raw.data[:,:n],ends),target=target,ends=ends,sha=raw.sha256)


def build(data,cache,out,s,runs):
    dest = out/f"S{s:02}"
    dest.mkdir(parents=True,exist_ok=True)
    for k in runs:
        file = dest/f"{k}.npz"
        d = extract(data,cache,s,k)
        np.savez(file,**d,code=sha(Path(__file__)))
    print(s,runs,flush=True)


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    for name in ("s1","s2","data","cache","out"):
        a.add_argument("--"+name,required=True,type=Path)
    args=a.parse_args()
    with mne.use_log_level("ERROR"):
        for s in CAL:
            folder={1:args.s1,2:args.s2}.get(s,args.data/f"S{s:02}_MI")
            build(folder,args.cache,args.out,s,TRAIN+VAL)
