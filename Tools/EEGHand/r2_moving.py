"""MOVING v3, Mattei et al., DOI 10.5281/zenodo.17019042, CC BY 4.0.
Offline single-person pilot on horizontal LMC only. Never feeds a device.
"""
from pathlib import Path
import hashlib
import json
import sys
import warnings
from sklearn.exceptions import ConvergenceWarning
import numpy as np
import mne
from scipy.signal import butter, sosfilt
from sklearn.linear_model import Ridge
from sklearn.neural_network import MLPRegressor
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from threadpoolctl import threadpool_limits


def objects(file):
    # Bounded streaming for the original pretty-printed JSON array.
    decoder=json.JSONDecoder()
    buffer=''
    cursor=0
    first=True
    with file.open(encoding='utf-8-sig') as data:
        if data.read(1)!='[':
            raise ValueError('not a frame array')
        while True:
            if len(buffer)-cursor<131072:
                buffer=buffer[cursor:]+data.read(1024*1024)
                cursor=0
            while cursor<len(buffer) and buffer[cursor].isspace():
                cursor+=1
            if buffer[cursor:cursor+1]==']':
                if buffer[cursor+1:].strip() or data.read(1).strip():
                    raise ValueError('trailing data')
                return
            if not first:
                if buffer[cursor:cursor+1]!=',':
                    raise ValueError('missing separator or end')
                cursor+=1
                while cursor<len(buffer) and buffer[cursor].isspace():
                    cursor+=1
            first=False
            frame,cursor=decoder.raw_decode(buffer,cursor)
            yield frame


def xyz(point):
    return np.array([point[k] for k in 'xyz'],float)


def motion(path):
    samples={}
    conflicts=set()
    total=invalid=duplicates=unordered=0
    prev=-1
    for frame in objects(path):
        total+=1
        t=int(frame['Timestamp']['$numberLong'])
        unordered+=t<prev
        prev=t
        hands=[h for h in frame['Hands'] if h['IsLeft'] is False]
        if len(hands)!=1:
            invalid+=1
            continue
        hand=hands[0]
        fingers=sorted(hand['Fingers'],key=lambda row:row['Type'])
        width=hand['PalmWidth']
        if not .04<width<.16 or [f['Type'] for f in fingers]!=list(range(5)):
            invalid+=1
            continue
        palm=xyz(hand['PalmPosition'])
        values=np.r_[[np.linalg.norm(xyz(f['TipPosition'])-palm)/width for f in fingers],xyz(hand['PalmNormal'])]
        if not np.isfinite(values).all() or not .95<np.linalg.norm(values[5:])<1.05:
            invalid+=1
            continue
        if t in samples:
            duplicates+=1
            if not np.array_equal(values,samples[t]): conflicts.add(t)
        else:
            samples[t]=values
    times=sorted(set(samples)-conflicts)
    if len(times)<2: raise ValueError('empty motion series')
    return (np.subtract(times,times[0])*1e-6,np.stack([samples[t] for t in times]),
            dict(raw=total,invalid=invalid,duplicates=duplicates,unordered=unordered,
                 conflicts=len(conflicts),retained=len(times)))


def eeg(edf):
    r=mne.io.read_raw_edf(edf,verbose='ERROR')
    fs=r.info['sfreq']
    if fs!=500 or r.ch_names[-3:]!=['X','Y','Z'] or len(r.ch_names)!=35:
        raise ValueError('unexpected acquisition')
    # Real event onsets. Missing trigger zero is never synthesized.
    if list(r.annotations.description)!=['Trigger#'+str(i) for i in range(1,18)]*8:
        raise ValueError('unexpected run order')
    onsets=r.annotations.onset.reshape(8,17)
    x=r.get_data()[:32]*1e6
    x-=x.mean(axis=0)
    motor=x[[r.ch_names.index(k) for k in ('C3','C4','Cz','FC1','FC2','CP1','CP2')]]
    features=[]
    for low,high in ((.5,4),(8,13),(13,30)):
        y=sosfilt(butter(3,[low,high],fs=fs,output='sos',btype='bandpass'),motor,axis=1)
        for n in (125,500):
            c=np.cumsum(np.pad(y*y,((0,0),(1,0))),axis=1)
            power=np.maximum(0.,(c[:,n:]-c[:,:-n])/n)
            features.append(np.pad(np.log1p(power),((0,0),(n-1,0)),constant_values=np.nan))
    return onsets,np.vstack(features),fs


def sample_at(t,values,q):
    # Never interpolate across a dropout or extrapolate a target.
    if (t.ndim!=1 or len(t)<2 or len(values)!=len(t) or
            not np.isfinite(t).all() or np.any(np.diff(t)<=0)):
        raise ValueError('invalid motion timestamps')
    j=np.searchsorted(t,q).clip(1,len(t)-1)
    dt=t[j]-t[j-1]
    y=values[j-1]+((q-t[j-1])/dt)[:,None]*(values[j]-values[j-1])
    # At either endpoint an actual sample exists even across a long outage.
    # Optical stamps are in microseconds. Absorb sub-nanosecond roundoff
    # at the inclusive 100 ms interpolation limit, never a missing sample.
    gap=(dt>.1+1e-10) & (q!=t[j]) & (q!=t[j-1])
    y[(q<t[0])|(q>t[-1])|gap]=np.nan
    for idx in (j-1,j):
        exact=q==t[idx]
        y[exact]=values[idx[exact]]
    return y


def alignment(t,values,training):
    if training.shape!=(4,17):
        raise ValueError('only training cycles 1..4 may estimate offset')
    # The two recordings start within the same initial rest period.
    # Estimate time offset by active vs rest tracking motion; never maximize
    # a test correlation or use a decoded prediction to synchronize the clocks.
    grid=np.arange(0,min(t[-1],training[-1,-1]+6),.05)
    v=sample_at(t,values,grid)
    speeds=np.column_stack([np.linalg.norm(np.diff(v[:,sl],axis=0),axis=1)
                            for sl in (slice(0,5),slice(5,8))])
    g=grid[1:]
    profile=[]
    for shift in np.arange(-8,8.01,.05):
        ratios=[]
        for block in training:
            for k,(a,b) in enumerate(((4,0),(10,6))):
                def energy(i):
                    part=speeds[(g+shift>=block[i])&(g+shift<block[i]+6),k]
                    if np.isfinite(part).sum()<72: return np.nan
                    return np.nanmean(part)
                ratios.append(np.log((energy(a)+1e-4)/(energy(b)+1e-4)))
        if np.isfinite(ratios).all():
            profile.append([float(np.mean(ratios)),float(shift)])
    if not profile: raise ValueError('insufficient training overlap')
    score,offset=max(profile)
    if abs(offset)>7.98 or score<np.log(1.5):
        raise ValueError('ambiguous training-only alignment')
    return dict(shift_seconds=offset,training_log_ratio=score,profile=profile)


def movement_metrics(y,p,timestamps):
    """Descriptive only. Never shift the prediction used for MAE or model selection.
    A positive lag means that the estimate trails the optical trajectory.
    """
    if y.shape!=p.shape or len(y)!=len(timestamps) or np.any(np.diff(timestamps)<=0):
        raise ValueError('incompatible trajectory clocks')
    # Restrict every pair to a contiguous piece of a single 20 Hz trial.
    run=np.r_[0,np.cumsum(~np.isclose(np.diff(timestamps),.05,rtol=0,atol=1e-6))]
    adjacent=np.diff(run)==0
    dy=np.diff(y,axis=0)[adjacent]
    dp=np.diff(p,axis=0)[adjacent]
    lags=[]
    for delta in range(-10,11):
        i=np.arange(max(0,-delta),min(len(y),len(y)-delta))
        i=i[run[i]==run[i+delta]]
        if len(i)<20: continue
        lags.append((delta*50,[correlation(u,v) for u,v in zip(y[i].T,p[i+delta].T)]))
    peaks=[]
    for k in range(y.shape[1]):
        candidates=[(r[k],-abs(ms),ms) for ms,r in lags if r[k] is not None]
        if not candidates:
            peaks.append(None)
            continue
        score,_,ms=max(candidates)
        peaks.append(dict(lag_ms=ms,peak_correlation=score,boundary=abs(ms)==500))
    return dict(lag_scan=peaks,adjacent_pairs=len(dy),
                step_distortion_mae=np.abs(dy-dp).mean(0).tolist() if len(dy) else None)


def correlation(a,b):
    if min(a.std(),b.std())<1e-10: return None
    return float(np.corrcoef(a,b)[0,1])


def metrics(y,p,timestamps):
    return dict(mae=np.abs(y-p).mean(0).tolist(),correlation=[correlation(a,b) for a,b in zip(y.T,p.T)],
                **movement_metrics(y,p,timestamps))


def tapped_features(features,q,fs):
    # 0, 100, 200 and 400 ms taps of causal EEG power only. Never index
    # from the end of a recording for a sample without sufficient history.
    index=np.floor(q*fs).astype(int)-1
    taps=np.rint(np.array([0,.1,.2,.4])*fs).astype(int)
    pos=index[:,None]-taps
    if pos.min()<0 or pos.max()>=features.shape[1]:
        raise ValueError('EEG window outside the recording')
    return features.T[pos].reshape(len(q),-1)


def trial_rows(t,values,onsets,features,fs):
    for trial in onsets:
        q=trial[4]+np.arange(.2,6.,.05)
        target=sample_at(t,values,q)[:,:5]
        before=sample_at(t,values,q-.1)[:,:5]
        # A causal window ending before the motion target. No XYZ, trigger or phase features.
        x=tapped_features(features,q,fs)
        ok=np.isfinite(np.column_stack([target,before,x])).all(1)
        if ok.sum()<.7*len(q): raise ValueError('insufficient synchronized observations')
        yield x[ok],target[ok],before[ok],q[ok]


def compare(t,values,onsets,features,fs):
    def group(i,j):
        rows=trial_rows(t,values,onsets[i:j],features,fs)
        return tuple(map(np.concatenate,zip(*rows)))
    if onsets.shape!=(8,17) or np.any(np.diff(onsets[:,4])<7.5):
        raise ValueError('overlapping EEG history between cycles')
    train,y,_,_=group(0,4)
    valid,val_y,_,_=group(4,6)
    width=features.shape[0]
    x,val_x=train[:,:width],valid[:,:width]
    models={}
    errors={}
    for alpha in (1,10,100,1000):
        reg=make_pipeline(StandardScaler(),Ridge(alpha=alpha)).fit(x,y)
        errors[alpha]=float(np.abs(val_y-reg.predict(val_x)).mean())
        models[alpha]=reg
    chosen=min(errors,key=errors.get)
    # Fixed small time-delay network. Do not randomly partition adjacent
    # samples for internal early stopping. Only cycles 5-6 select regularisation.
    nets={}
    net_errors={}
    rejected={}
    centre=y.mean(0)
    for alpha in (1,10,100):
        net=make_pipeline(StandardScaler(),MLPRegressor(hidden_layer_sizes=(8,),activation='tanh',
            solver='lbfgs',alpha=alpha,max_iter=800,random_state=17))
        with warnings.catch_warnings():
            warnings.simplefilter('error',ConvergenceWarning)
            try:
                net.fit(train,y-centre)
            except ConvergenceWarning as warning:
                rejected[alpha]=str(warning).splitlines()[0]
                continue
        nets[alpha]=net
        net_errors[alpha]=float(np.abs(val_y-(net.predict(valid)+centre)).mean())
    if not net_errors: raise ValueError('no converged time-delay candidate')
    best=min(net_errors,key=net_errors.get)
    test,ty,past,clock=group(6,8)
    tx=test[:,:width]
    result=dict(selected=chosen,validation=errors,n=[len(y),len(val_y),len(ty)],
                constant=metrics(ty,np.broadcast_to(centre,ty.shape),clock),
                previous_motion_100ms=metrics(ty,past,clock),ridge=metrics(ty,models[chosen].predict(tx),clock),
                tdnn=metrics(ty,nets[best].predict(test)+centre,clock),
                tdnn_selected=best,tdnn_validation=net_errors,tdnn_rejected=rejected)
    return result


def run(edf,glove,out):
    out.mkdir(exist_ok=True,parents=True)
    hashset={}
    for path in (edf,glove):
        with path.open('rb') as f: hashset[path.name]=hashlib.file_digest(f,'sha256').hexdigest()
    onsets,features,fs=eeg(edf)
    t,v,counts=motion(glove)
    print('Frames',counts,'duration',t[-1],flush=True)
    calibration=alignment(t,v,onsets[:4])
    t=t+calibration['shift_seconds']
    results=compare(t,v,onsets,features,fs)
    audit=dict(digest=hashset,counts=counts,alignment=calibration,results=results,
               notes='Single-view retrospective estimate. Not goniometry or hardware feedback. Train 1-4, validation 5-6, retrospective test 7-8. Lag peaks are descriptive only, not device latency.')
    (out/'moving.json').write_text(json.dumps(audit,indent=2,allow_nan=False))
    print(calibration['shift_seconds'],results)
    import matplotlib
    matplotlib.use('Agg')
    import matplotlib.pyplot as plt
    fig,axes=plt.subplots(3,1,sharex=True,figsize=(12,6),layout='constrained')
    q=np.arange(5.,80.,.05)
    motion_view=sample_at(t,v,q)
    axes[0].plot(q,features[21,(fs*q).astype(int)])
    axes[0].set_ylabel('C3 mu log power')
    axes[1].plot(q,motion_view[:,:5])
    axes[1].set_ylabel('Tip distance / width')
    axes[2].plot(q,motion_view[:,5:])
    axes[2].set_ylabel('Palm normal XYZ')
    for a in axes:
        for i,color in ((4,'#059669'),(10,'#2563eb')):
            a.axvspan(onsets[0,i],onsets[0,i]+6,color=color,alpha=.16)
        a.grid(alpha=.2)
    axes[2].set_xlabel('EEG seconds')
    fig.suptitle('MOVING / S01 train cycle 1     green = open-close    blue = wrist rotation   |   estimated alignment')
    fig.savefig(out/'aligned.png')


if __name__=='__main__':
    with threadpool_limits(1):
        run(*map(Path,sys.argv[1:]))
