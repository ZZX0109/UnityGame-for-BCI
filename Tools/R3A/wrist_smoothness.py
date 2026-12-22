"""Offline sensitivity checks for a single outward wrist movement, never a control input."""
import argparse
from pathlib import Path

import numpy as np

from .contract import csv_write, fresh, write_json
from .wrist_forecast import MAX_GAP, tracks

WINDOW_S = .30
MIN_DISPLACEMENT_M = .001


def difference_jerk(t, pos):
    """Six times the third divided difference, exact for a cubic on uneven timestamps."""
    diff = pos
    for order in (1, 2, 3):
        diff = order * np.diff(diff, axis=0) / (t[order:] - t[:-order])[:, None]
    centers = np.lib.stride_tricks.sliding_window_view(t, 4).mean(axis=1)
    if len(diff)==1:
        return float((t[-1]-t[0])*(diff[0] @ diff[0]))
    # Differences are centered inside the record. Estimate the two end values
    # from adjacent slopes instead of extending a constant over the boundary.
    first=diff[0]+(t[0]-centers[0])*(diff[1]-diff[0])/(centers[1]-centers[0])
    last=diff[-1]+(t[-1]-centers[-1])*(diff[-1]-diff[-2])/(centers[-1]-centers[-2])
    power=np.sum(np.vstack((first,diff,last))**2,axis=1)
    return float(np.trapezoid(power,np.r_[t[0],centers,t[-1]]))


def polynomial_jerk(t, pos, span_s=WINDOW_S):
    """Offline, local fifth-degree fit with a shifted window at each endpoint."""
    if not np.isfinite(span_s) or span_s <= 0:
        raise ValueError("invalid_window")
    if t[-1]-t[0] < span_s:
        return None
    left = np.clip(t-span_s/2, t[0], t[-1]-span_s)
    lo = np.searchsorted(t, left-1e-10)
    hi = np.searchsorted(t, left+span_s+1e-10)
    if np.min(hi-lo) < 7:
        return None
    power = []
    for i,(a,b) in enumerate(zip(lo,hi)):
        u = (t[a:b]-t[i])/span_s
        X = np.vander(u, 6, increasing=True)
        coefs,_,rank,sv = np.linalg.lstsq(X, pos[a:b]-pos[i], rcond=None)
        if rank != 6 or sv[-1] < sv[0]*1e-7:
            return None
        jerk = 6*coefs[3]/span_s**3
        power.append(jerk @ jerk)
    return float(np.trapezoid(power, t))


def analyse(rows, *, span_s=WINDOW_S):
    """Input must already delimit one movement and one wrist. Reject fragmented data."""
    segments, excluded = tracks(rows)
    def missing(reason):
        return dict(reason=reason, raw=None, polynomial=None)
    if excluded or len(segments)!=1:
        return missing("invalid_or_fragmented")
    seg=segments[0]
    if len(seg)<4:
        return missing("short_segment")
    t=np.array([r["t_us"]-seg[0]["t_us"] for r in seg],dtype=float)/1e6
    if np.any(np.diff(t)<=0) or np.max(np.diff(t))>MAX_GAP/1e6+1e-10:
        return missing("invalid_time")
    pos=np.asarray([r["p_m"] for r in seg],dtype=float)
    d=np.linalg.norm(pos[-1]-pos[0])
    if d<MIN_DISPLACEMENT_M:
        return missing("small_net_displacement")
    scale=float(t[-1]**5/d**2)
    smooth=polynomial_jerk(t,pos,span_s)
    return dict(reason="" if smooth is not None else "insufficient_fit_support",
                raw=difference_jerk(t,pos)*scale,polynomial=None if smooth is None else smooth*scale)


def fixture(hz, jitter, sigma_mm, seed, duration=1., distance=.25):
    """Known quintic reach with exact start and end times; independent positional noise."""
    rng=np.random.default_rng(seed)
    n=round(duration*hz)
    ts=np.linspace(0,duration,n+1)
    ts[1:-1]+=rng.uniform(-jitter,jitter,n-1)/hz
    ticks=np.rint(ts*1e6).astype(int)
    u=ticks/ticks[-1]
    curve=distance*(10*u**3-15*u**4+6*u**5)
    pos=curve[:,None]*np.array([.6,0.,.8])+rng.normal(0,sigma_mm/1000,(n+1,3))
    return [dict(v="r3/1",session="synthetic",trial="outward",stream="wristR",seq=i,
                 hand="R",kind="motion",point="wrist",frame="bench_m",t_us=int(tick),
                 p_m=x.tolist(),assist="none",clock="sim_us",source="sim",nature="preset",
                 ref=None,valid=True) for i,(tick,x) in enumerate(zip(ticks,pos))]


def sweep(dest):
    runs=[]
    summary=[]
    for hz in (30,60,90,120):
        for jitter in (0.,.2):
            for noise in (0.,.01,.1,.5):
                group=[]
                for seed in range(10):
                    values=analyse(fixture(hz,jitter,noise,seed))
                    if values["reason"]:
                        raise ValueError(values["reason"])
                    group.append(dict(hz=hz,jitter_fraction=jitter,sigma_mm=noise,seed=seed,**values))
                runs.extend(group)
                stats=dict(hz=hz,jitter_fraction=jitter,sigma_mm=noise,n=len(group))
                for method in ("raw","polynomial"):
                    vals=np.array([r[method] for r in group])
                    stats[method+"_median"]=float(np.median(vals))
                    stats[method+"_p90"]=float(np.quantile(vals,.90))
                summary.append(stats)
    csv_write(dest/"runs.csv",list(runs[0]),runs)
    csv_write(dest/"conditions.csv",list(summary[0]),summary)
    write_json(dest/"summary.json",dict(source="synthetic",reference=720,span_s=WINDOW_S,
               seeds=10,conditions=len(summary),records=len(runs),offline_only=True))


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--out",type=Path,required=True)
    sweep(fresh(cli.parse_args().out))
