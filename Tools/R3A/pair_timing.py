"""Late-window contrasts and an EEG-only detector of time-locked evoked activity."""
import numpy as np
from scipy.linalg import solve
from scipy.special import expit
from . import pair_models as m
from . import pair_signals as bank
from .experiment import TRAIN


def contrast(x,n,active,y,alpha):
    mu=x[:n][active].mean(0)
    sd=x[:n][active].std(0).clip(1e-12)
    z=m.unit((x-mu)/sd)
    a=z[:n][active]
    K=a@a.T
    beta=solve(K+alpha*np.eye(len(a)),y,assume_a="pos") if alpha else y
    score=z[n:]@(a.T@beta)
    return score


def timing(train,held):
    # Fit on exact endpoints and predict at every rolling hop, without event times.
    X,B,Y=m.stack(train)
    n=len(Y)
    W,_=m.fit_map(X[:n])
    x,p,_=m.stack(held)
    x=np.concatenate((X[:n],x)).astype(float)
    p=np.concatenate((B[:n],p)).astype(float)
    move=Y!=2
    z=W@m.basic(x[:,:,32:48])
    out={}
    for name,features,alpha in (("template",z,0.),("late",p[:,:,:,6:].mean(-1),.2),
                                ("duration",p[:,:,:,2:].mean(-1),.2)):
        direction=contrast(features,n,move,2.*Y[move]-1,alpha)
        activity=contrast(features,n,np.ones_like(move),np.where(move,.5,-1.),alpha)
        out[name]=np.column_stack((activity,direction))
    # A single class-blind template. It is a comparator for stimulus-related confounding.
    # Each trial's normalized waveform contributes once irrespective of the class.
    normalized=m.unit(W@m.basic(x[:,:,16:]))
    mean=normalized[:n].mean(0)
    out["evoked"]=normalized[n:]@mean
    return out


def augment(root,records,split):
    for s in bank.PEOPLE:
        x=timing(list(m.read(root,s,TRAIN)),list(m.read(root,s,split)))
        start=36
        for j in range(2):
            person,_,cue,grid,stream=records[(s-1)*2+j]
            if person!=s:
                raise ValueError("unexpected subject")
            for d,idx in ((cue,slice(j*18,(j+1)*18)),(stream,slice(start,start+len(grid)))):
                for name,values in x.items():
                    if name=="evoked":
                        d[name]=values[idx]
                        continue
                    a=expit(values[idx,0])
                    b=expit(values[idx,1])
                    d[name]=np.column_stack((a*(1-b),a*b,1.-a))
            start+=len(grid)
    return records
