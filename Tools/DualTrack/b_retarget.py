"""B6. Palm-frame offsets fixed at open hand. O04/13/15 and dex-retargeting position vs vector."""
import itertools
import sys
from pathlib import Path
import time
import numpy as np
from scipy.optimize import least_squares
from .common import ROOT, DIGITS, CHANNELS, pose, require, table, save
from .geometry import Calibration, gestures
from .teleop import named, fk, operator_feature, HUMAN_TO_G2, HI, LO, optimize

M=Calibration('right','M')
NEUTRAL=pose(0.)
OPEN=fk(named(CHANNELS,NEUTRAL))[0]
TIP=[5,10,15,20,25]
H=M.joints(NEUTRAL)[TIP]@HUMAN_TO_G2.T
PAIRS=list(itertools.combinations(range(5),2))
TERMS=('position','normal','temporal','margin','pads')


def palm(q):
    # Fixed nominal G2 palm calibration + per-pad neutral offsets. Thumb is
    # not an anchor here. These are simulated targets, not physical errors.
    goal=operator_feature(M,q)
    return OPEN[:,:3]+M.joints(q)[TIP]@HUMAN_TO_G2.T-H,goal[15:].reshape(5,3)/.015


def solve(x0,prior,target,level,*,budget=16):
    xyz,norm=target
    def fun(x):
        p=fk(x)[0]
        losses=[(p[:,:3]-xyz).ravel()/.020]
        if level>=1:losses.append((p[:,3:]-norm).ravel()/.75)
        if level>=2:losses.append(.2*(x-prior)/.30)
        if level>=3:
            margin=np.minimum(x-LO,HI-x)/(HI-LO)
            losses.append(.15*np.maximum(.04-margin,0.)/.04)
        if level>=4:
            # Pad-centre proximity proxy only. No full-link collision claim.
            losses.append(np.array([max(0,.010-np.linalg.norm(p[i,:3]-p[j,:3]))/.004 for i,j in PAIRS]))
        return np.concatenate(losses)
    result=least_squares(fun,x0,bounds=(LO,HI),max_nfev=budget)
    return result.x,result.nfev,result.status


def motion():
    q=dict(gestures())
    for a,b in [('open','cylinder'),('cylinder','open'),('open','pinch'),('pinch','open')]:
        for k in range(1,11):
            yield b+'-'+str(k),tuple(np.asarray(q[a])+(np.asarray(q[b])-q[a])*k/10)


def study(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    save(out/'plan.json',dict(palm='synthetic open calibration; no absolute measured precision',
        axes=HUMAN_TO_G2.tolist(),position_m=.020,normal=.75,smooth_rad=.30,margin=.04,
        pad_exclusion_m=.010,baseline='optimized',holdout='reverse, reset, continuous',
        primary='median and worst independent palm error, no new limit or convergence failures'))
    poses=list(gestures())
    rows=[];groups=[]
    for series,sequence in [('forward',poses),('reverse',poses[::-1]),('reset',poses),('continuous',list(motion()))]:
        for method in ('scalar','named','optimized',*TERMS):
            prev=np.zeros(13);older=None;batch=[];first=None
            for n,(name,q) in enumerate(sequence):
                target=palm(q)
                seed=named(CHANNELS,q)
                old=np.zeros(13) if series=='reset' else prev
                start=time.perf_counter()
                if method in TERMS:
                    initial=prev if n and series=='continuous' else seed
                    x,calls,status=solve(initial,old,target,TERMS.index(method))
                elif method=='optimized':
                    x=optimize(operator_feature(M,q),old,seed)
                    calls=status=None
                else:
                    x=seed if method=='named' else named(CHANNELS,pose(sum(q[::4])/5))
                    calls=status=None
                ms=1000*(time.perf_counter()-start)
                p,followers=fk(x)
                require(len(followers)==5 and np.isfinite(p).all() and np.all((LO<=x)&(x<=HI)),'bounds')
                if first is None:first=p.copy()
                rel=p[:,:3]-target[0]
                errors=np.linalg.norm(rel,axis=1)*1000
                legacy=np.linalg.norm(rel-rel[0],axis=1)*1000
                angle=np.arccos(np.clip((p[:,3:]*target[1]).sum(axis=1),-1,1))
                near=lambda a:int(np.argmin(np.linalg.norm(a[1:,:3]-a[0,:3],axis=1)))+1
                row=dict(series=series,method=method,frame=n,gesture=name,palm_mm=errors.tolist(),
                    angle_rad=angle.tolist(),legacy_mm=legacy.tolist(),relative4_mm=float(legacy[1:].mean()),
                    correct_nearest=near(p)==near(target[0]),nearest=DIGITS[near(p)],q=x.tolist(),
                    followers=followers.tolist(),saturated=int(((x<=LO+1e-5)|(x>=HI-1e-5)).sum()),
                    max_change=float(abs(x-prev).max()),jitter_rad=None if older is None else float(abs(x-2*prev+older).max()),
                    pad_gap_mm=1000*min(np.linalg.norm(p[i,:3]-p[j,:3]) for i,j in PAIRS)-10,
                    calls=calls,status=status,elapsed_ms=ms)
                batch.append(row);rows.append(row)
                older=prev;prev=x
            for i,digit in enumerate(DIGITS):
                e=np.array([r['palm_mm'][i] for r in batch])
                groups.append(dict(method=method,series=series,digit=digit,n=len(batch),median_mm=float(np.median(e)),
                    p95_mm=float(np.percentile(e,95)),max_mm=float(max(e)),worst=batch[int(np.argmax(e))]['gesture'],
                    mean_angle_rad=float(np.mean([r['angle_rad'][i] for r in batch])),
                    saturation_frames=sum(r['saturated']>0 for r in batch),
                    nonconverged=sum(r['status']==0 for r in batch) if method in TERMS else None,
                    reopen_mm=1000*float(np.linalg.norm(p[i,:3]-OPEN[i,:3])) if series=='continuous' else None))
    table(out/'fits.csv',rows);table(out/'per_digit.csv',groups)
    ref=[r for r in rows if r['method']=='optimized' and r['series']=='forward']
    require(abs(np.mean([r['relative4_mm'] for r in ref])-19.29)<.01,'relative_baseline')
    # Isolate reference-motion artifacts, holding all other human joints fixed.
    target,_=palm(dict(poses)['opposition'])
    change=target-OPEN[:,:3]
    table(out/'thumb_only.csv',[dict(digit=d,absolute_mm=1000*np.linalg.norm(change[i]),
        relative_mm=1000*np.linalg.norm(change[i]-change[0])) for i,d in enumerate(DIGITS)])
    print(len(rows),'fits',len(groups),'groups')


if __name__=='__main__':
    study(Path(sys.argv[1]))
