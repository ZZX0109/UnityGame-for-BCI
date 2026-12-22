"""Decouple movement detection and direction scoring. Never use labels to infer activity."""
import numpy as np
from scipy.signal import lfilter
from .contract import obj,sha
from .diagnose import verify
from . import pair_fit as fit
from . import personal as p


def heads(probs):
    activity=probs[:,0]+probs[:,1]
    direction=probs[:,1]/np.maximum(activity,1e-15)
    return activity,direction


def combine(activity,direction):
    return np.column_stack((activity*(1-direction),activity*direction,1-activity))


def collect(root,split):
    references=obj(root/f"ref-{split[0]}.json")
    records=[]
    for j,(s,r,c,z) in enumerate(fit.evaluate(root,split)):
        i=j%2
        file=root/f"ref{s}-{split[0]}.npz"
        verify(sha(file)==references[str(s)],"reference scores changed")
        with np.load(file,allow_pickle=False) as ref:
            for name,t in (("cue",c),("stream",z)):
                t["aligned"]=ref[f"{name}{i}"]
                for k in ("svm","spatial","tangent"):
                    t["old_"+k]=ref[f"{k}_{name}{i}"]
        trials=[p.old.gdf.Trial(str(ident),int(at),p.LABELS[int(y)]) for ident,at,y in
                zip(r["ids"],r["cue"],r["y"],strict=True)]
        verify(np.all(np.diff(r["grid"])==p.HOP),"interrupted trace")
        records.append((s,trials,c,r["grid"],z))
    return records


def smooth(x,memory):
    verify(0<=memory<1 and np.isfinite(x).all(),"invalid stream")
    return lfilter([1-memory],[1,-memory],x,axis=0)


def score_heads(table,detector,direction):
    a=np.mean([heads(table[k])[0] for k in detector],axis=0)
    b=np.mean([heads(table[k])[1] for k in direction],axis=0)
    return a,b


def decode(table,detector,direction,cut,memory=0.,bias=0.):
    a,b=score_heads(table,detector,direction)
    if memory:
        a=smooth(a,memory)
        b=.5+smooth(b-.5,memory)
    cmd=np.where(a>=cut,(b>=.5+bias).astype(int),2)
    return cmd,a,b


def baseline(t):
    z=smooth(t["aligned"],.45)
    return np.where(z.max(1)>=.375,z.argmax(1),3)


def points(rows,cmd):
    return p.score_stream([(int(t),label) for t,label in zip(rows[3],np.asarray(p.LABELS+("REJECT",))[cmd],
                                                             strict=True)],rows[1])


def fused_cue(c):
    a,b=heads(c["aligned"])
    e,_=heads(c["energy"])
    vote=np.mean([heads(c[k])[1] for k in ("duration","template","stack")],axis=0)
    direction=(b+2*vote)/3
    movement=(a+e)/2
    return np.where(movement+abs(direction-.5)>=.70,direction>=.5,2),movement,direction


def fused_stream(z,adjust=True,veto=True):
    prev=baseline(z)
    active=prev<2
    if adjust:
        _,direction=heads(smooth(z["aligned"],.45))
        _,late=heads(smooth(z["late"],.45))
        prev=np.where(active,(direction+.1*(late-.5)>=.5).astype(int),prev)
    if veto:
        movement,_=heads(smooth(z["old_spatial"],.45))
        prev=np.where(active&(movement<.20),3,prev)
    return prev
