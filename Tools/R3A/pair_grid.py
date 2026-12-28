"""R07–08 exploration only. Count transitions on the full decision history."""
from pathlib import Path
import argparse
import numpy as np
from . import pair_policy as pol
from . import pair_models as m
from . import personal as p
from .contract import csv_write
from .experiment import VAL
from .diagnose import verify

GATES=[("stack",),("energy",),("aligned",),("stack","aligned"),("stack","energy"),
       ("stack","old_svm"),("stack","old_spatial"),("stack","aligned","old_spatial")]
DIRECTIONS=[("stack",),("white",),("rbf",),("aligned",),("stack","aligned"),
            ("stack","old_svm"),("stack","old_spatial"),("stack","old_svm","aligned")]


def truth(rows):
    return np.array([p.LABELS.index(t.action) for r in rows for t in r[1]])


def cue(y,cmd,b):
    return dict(correct=int((y==cmd).sum()),op=int(((y==1)&(cmd==1)).sum()),
                cl=int(((y==0)&(cmd==0)).sum()),cross=int(((y!=cmd)&(y!=2)&(cmd<2)).sum()),
                false=int(((y==2)&(cmd<2)).sum()),direct=int((y==(b>=.5)).sum()))


def crop(row):
    # Include the preceding output, including any carry-in from outside the interval.
    grid=row[3]
    idx=np.searchsorted(grid,[t.sample+p.FS//2 for t in row[1]],side="right")[:,None]+np.arange(-1,8)
    verify(idx.min()>=0 and idx.max()<len(grid),"incomplete trace")
    return idx


def trace(y,cmd):
    z=cmd[:,1:]
    act=z<2
    active=y!=2
    rise=act&(cmd[:,:-1]>=2)
    hit=(z==y[:,None])&act
    opposite=(act&~hit).any(1)&active
    clean=hit.any(1)&~opposite
    return dict(op=int(hit[y==1].any(1).sum()),cl=int(hit[y==0].any(1).sum()),
                clean=int(clean.sum()),clean_op=int(clean[y==1].sum()),clean_cl=int(clean[y==0].sum()),
                starts=int((hit&rise).any(1).sum()),opposite=int(opposite.sum()),
                entries=int(rise[~active].sum()),hops=int(act[~active].sum()),
                affected=int(act[~active].any(1).sum()))


def grid(root):
    rows=pol.collect(root,VAL)
    y=truth(rows)
    crops=[crop(r) for r in rows]
    results=[]
    cues=[]
    def score_cue(d,k,cut,a,b):
        cmd=np.where(a>=cut,b>=.5,2)
        cues.append(dict(gate="+".join(d),direction="+".join(k),cut=cut,**cue(y,cmd,b)))
    def score_trace(d,k,cut,w,cmd):
        results.append(dict(gate="+".join(d),direction="+".join(k),cut=cut,memory=w,**trace(y,cmd)))
    def stack(score,kind,keys,memory):
        values=[]
        for r,idx in zip(rows,crops,strict=True):
            table=r[kind]
            h=np.mean([pol.heads(table[k])[score] for k in keys],axis=0)
            values.append(h if kind==2 else pol.smooth(h-score*.5,memory)[idx]+score*.5)
        return np.concatenate(values)
    c=np.concatenate([r[2]["aligned"] for r in rows])
    ref=cue(y,np.where(c.max(1)>=.4,c.argmax(1),3),pol.heads(c)[1])
    cues.append(dict(gate="reference",direction="reference",cut=.4,**ref))
    score_trace(("reference",),("reference",),.375,.45,
                np.concatenate([pol.baseline(r[4])[idx] for r,idx in zip(rows,crops,strict=True)]))
    for k in m.BASE+("stack",):
        score_cue((k,),(k,),.5,stack(0,2,(k,),0),stack(1,2,(k,),0))
    for w in (0.,.25,.5,.65):
        dirs={k:stack(1,4,k,w) for k in DIRECTIONS}
        for d in GATES:
            a=stack(0,4,d,w)
            for k,b in dirs.items():
                for cut in np.arange(45,76,2)/100:
                    score_trace(d,k,cut,w,np.where(a>=cut,b>=.5,2))
                if not w:
                    u,v=stack(0,2,d,0),stack(1,2,k,0)
                    for cut in np.arange(40,71,2)/100:
                        score_cue(d,k,cut,u,v)
    for filename,data in (("grid-cue",cues),("grid-trace",results)):
        csv_write(root/f"{filename}.csv",list(data[0]),data)


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    a.add_argument("--root",type=Path,required=True)
    grid(a.parse_args().root)
