"""Synthetic-only asynchronous experiment. Select on development seeds, freeze, test once."""
import json
from pathlib import Path
import sys
import numpy as np
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.linear_model import LogisticRegression
from eeg_simulator import synthesize, CHANNELS_32, _state_vector, STATES

FS=250
MOTOR=[CHANNELS_32.index(c) for c in ('C3','C4','Cz')]


def stream(seed,fault=None,rest=2,*,mu_hz=10.):
    x,valid,events,_=synthesize(60,FS,seed,3.,50.,12.,0.,rest,3.,fault=fault,mu_hz=mu_hz)
    labels=np.array(STATES)[_state_vector(events,FS,len(x))]
    return x,valid,labels


def features(x,valid,window,hop,*,trailing=False):
    ends=np.arange(window,len(x)+1,hop)
    w=np.lib.stride_tricks.sliding_window_view(x,window,axis=0)[::hop]
    clean=np.lib.stride_tricks.sliding_window_view(valid,window)[::hop].all(1)
    clean &= np.isfinite(w).all((1,2)) & (np.abs(w).max((1,2))<150)
    w=np.nan_to_num(w[:,MOTOR])
    clean &= (w.std(2).min(1)>1) & (np.ptp(w[:,:,-hop:],axis=2).min(1)>1)
    freq=np.fft.rfftfreq(window,1/FS)
    ps=np.abs(np.fft.rfft((w-w.mean(2,keepdims=True))*np.hanning(window)))**2
    y=np.column_stack([np.log1p(ps[:,:, (lo<=freq)&(freq<hi)].sum(2))
                       for lo,hi in ((0,4),(8,13),(15,25),(30,45))])
    if trailing:
        # Same input and fault mask. Give the classifier the amplitude that
        # the gate already observes, without consulting events or future data.
        mu=recent_mu(np.nan_to_num(x),ends)
        y=np.column_stack((y,mu))
    return ends,clean,y


def rest_activity(truth,result,hop):
    """Endpoint windows on the decision grid, not wall time or event labels."""
    rest=truth=='REST'
    moving=np.isin(result,['OPEN','CLOSE'])
    active=rest & moving
    prior=np.r_[False,moving[:-1]]
    carried=active & prior & np.r_[False,~rest[:-1]] & (result==np.roll(result,1))
    return dict(rest_windows=int(rest.sum()),active_in_rest=int(active.sum()),
                carry_in_events=int(carried.sum()),active_in_rest_s=float(active.sum()*hop/FS),
                active_rest_fraction=float(active.sum()/rest.sum()) if rest.any() else None)


def recent_mu(x,ends,frequency=10.):
    """Causal 400 ms C3 amplitude at a fixed or previously calibrated frequency."""
    length=FS*2//5
    if np.any(ends<length) or np.any(ends>len(x)):
        raise ValueError('incomplete trailing window')
    windows=np.lib.stride_tricks.sliding_window_view(x[:,MOTOR[0]],length)[ends-length]
    wave=np.exp(-2j*np.pi*frequency*np.arange(length)/FS)
    return (2/length)*np.abs(windows@wave)


def pure_windows(y,ends,n):
    labels=np.lib.stride_tricks.sliding_window_view(y,n)[ends-n]
    return (labels==labels[:,-1:]).all(1)


def direction_errors(truth,result):
    """Wrong command occupancy and entries by true direction, on the endpoint grid."""
    errors={}
    for action,other in (('OPEN','CLOSE'),('CLOSE','OPEN')):
        selected=truth==action
        wrong=selected & (result==other)
        starts=wrong & np.r_[True,result[:-1]!=other]
        carried=wrong & np.r_[False,~selected[:-1]] & ~starts
        errors[action]=dict(windows=int(selected.sum()),correct=int((selected & (result==action)).sum()),
                            wrong=int(wrong.sum()),wrong_entries=int(starts.sum()),carry_in=int(carried.sum()),
                            rejected=int((selected & (result=='REJECT')).sum()))
    return errors


def event_outcomes(labels,ends,result):
    """Attribute decisions to raw sample intervals. Carry-in is not a new selection."""
    entries=np.isin(result,['OPEN','CLOSE']) & (result!=np.concatenate((['REST'],result[:-1])))
    boundaries=np.r_[0,np.flatnonzero(labels[1:]!=labels[:-1])+1,len(labels)]
    events=[]
    for start,stop in zip(boundaries,boundaries[1:]):
        target=labels[start]
        if target not in ('OPEN','CLOSE'):
            continue
        active=(ends>start)&(ends<=stop)
        selected=active & entries
        hits=ends[selected & (result==target)]
        first=result[selected]
        events.append(dict(target=str(target),start=int(start),stop=int(stop),
                           first=str(first[0]) if len(first) else None,
                           wrong_first=bool(len(first) and first[0]!=target),
                           missed=not len(hits),rejected=int((active & (result=='REJECT')).sum()),
                           correct_entries=len(hits),
                           latency_ms=(int(hits[0])-int(start))*1000/FS if len(hits) else None))
    return events


def rest_peak(data):
    """Use only separate calibration rest periods to estimate a C3 peak."""
    x,valid,y=data
    n=len(x)//FS
    blocks=x[:n*FS,MOTOR[0]].reshape(n,FS)
    usable=(y[:n*FS].reshape(n,FS)=='REST').all(1) & valid[:n*FS].reshape(n,FS).all(1)
    blocks=blocks[usable & np.isfinite(blocks).all(1) & (np.abs(blocks).max(1)<150)]
    if not len(blocks): raise ValueError('no clean calibration rest')
    power=np.abs(np.fft.rfft((blocks-blocks.mean(1,keepdims=True))*np.hanning(FS),axis=1))**2
    band=np.median(power[:,8:14],axis=0)
    if band.max()<=0 or np.sum(band==band.max())!=1: raise ValueError('ambiguous calibration peak')
    return float(8+band.argmax())


def calibration_values(data,frequency=10.):
    x,valid,truth=data
    ends=np.arange(FS*2//5,len(x)+1,FS//5)
    pure=np.lib.stride_tricks.sliding_window_view(valid,FS*2//5)[ends-FS*2//5].all(1)
    pure &= pure_windows(truth,ends,FS*2//5)
    amp=recent_mu(x,ends,frequency)
    values={}
    for label in ('OPEN','CLOSE','REST'):
        v=amp[pure & np.isfinite(amp) & (truth[ends-1]==label)]
        if not len(v): raise ValueError('missing calibration class')
        values[label]=v
    return values


def rest_limit(values):
    medians=[float(np.median(v)) for v in values.values()]
    if medians[-1]<=max(medians[:2]): raise ValueError('no synthetic rest separation')
    return (medians[-1]+max(medians[:2]))/2


def direction_bounds(values,threshold):
    return {'CLOSE':[0.,float(np.percentile(values['CLOSE'],95))],
            'OPEN':[float(np.percentile(values['OPEN'],5)),threshold]}


def calibrated_gate(reference,hz):
    """Fit both amplitude thresholds on the same oscillator used at inference."""
    amplitudes=calibration_values(reference,hz)
    limit=rest_limit(amplitudes)
    bounds=direction_bounds(amplitudes,limit)
    if any(not 0<=lo<hi for lo,hi in bounds.values()):
        raise ValueError('invalid calibrated direction interval')
    return dict(gate_hz=hz,rest_uv=limit,entry_bounds=bounds)


def evaluate(model,cal,data,n,h,entry,exit_score,hits,*,diagnostics=None,rest_uv=None,entry_bounds=None,
             trailing=False,gate_hz=10.):
    x,valid,y=data
    ends,good,features_=features(x,valid,n,h,trailing=trailing)
    scores=cal.predict_proba(model.decision_function(features_))
    out=[]
    last='REST'
    pending=''
    count=0
    next_allowed=0
    amp=recent_mu(x,ends,gate_hz) if rest_uv is not None or entry_bounds is not None else np.zeros(len(ends))
    for tick,row,ok,uv in zip(ends,scores,good,amp,strict=True):
        idx=row.argmax()
        label=cal.classes_[idx]
        if not ok:
            last='STOP'
            count=0
            next_allowed=tick+FS//2
        elif rest_uv is not None and uv>=rest_uv:
            # A veto can end a command but never start one or hide a fault.
            count=0
            last='REJECT'
        elif label==last and row[idx]>=exit_score:
            count=0
        elif label=='REST':
            count=0
            last='REST'
        elif (row[idx]<entry or tick<next_allowed or
              (entry_bounds is not None and label in entry_bounds and
               not entry_bounds[label][0]<=uv<=entry_bounds[label][1])):
            count=0
            last='REJECT'
        else:
            count=count+1 if pending==label else 1
            pending=label
            last=label if count>=hits else 'REJECT'
            if count>=hits:
                count=0
                next_allowed=tick+FS//2
        out.append(last)
    result=np.array(out)
    truth=y[ends-1]
    if diagnostics is not None:
        diagnostics.update(rest_activity(truth,result,h))
        diagnostics["directions"]=direction_errors(truth,result)
        diagnostics["events"]=event_outcomes(y,ends,result)
        # Attach a short decision history only to failed events, after inference.
        for ev in diagnostics["events"]:
            if not (ev['missed'] or ev['wrong_first']): continue
            ix=np.flatnonzero((ends>ev['start']) & (ends<=ev['stop']))
            ev['decisions']=[dict(end=int(ends[i]),clean=bool(good[i]),
               predicted=str(cal.classes_[scores[i].argmax()]),prob=float(scores[i].max()),
               output=str(result[i]),mu_uv=float(amp[i]) if np.isfinite(amp[i]) and rest_uv is not None else None)
               for i in ix]
    moving=np.isin(result,['OPEN','CLOSE'])
    starts=moving & (result!=np.concatenate((['REST'],result[:-1])))
    return np.array([(truth=='CLOSE').sum(),((truth=='CLOSE')&(result=='CLOSE')).sum(),
                     (truth=='OPEN').sum(),((truth=='OPEN')&(result=='OPEN')).sum(),
                     (truth=='REST').sum()*h/(FS*60),((truth=='REST')&starts).sum(),
                     (moving&(truth!='REST')&(truth!=result)).sum(),(result=='STOP').sum(),
                     ((~good)&moving).sum()],float)


def fit_gate(train,calibration,n,h,*,trailing=False):
    def labeled(data):
        a,v,y=data
        ends,good,f=features(a,v,n,h,trailing=trailing)
        pure=good & pure_windows(y,ends,n)
        return f[pure],y[ends[pure]-1]
    x,y=map(np.concatenate,zip(*(labeled(t) for t in train)))
    model=LinearDiscriminantAnalysis(solver='lsqr',shrinkage='auto').fit(x,y)
    f,y=labeled(calibration)
    cal=LogisticRegression(max_iter=1000).fit(model.decision_function(f),y)
    return model,cal


def run():
    train=[stream(i) for i in range(10,13)]
    calibration=stream(13)
    dev=[stream(i) for i in (14,15)]
    choices=[]
    def score(rows):
        c,cp,o,op,rest,fp,wrong,stops,unsafe=rows
        return dict(close=cp/c if c else None,open=op/o if o else None,false_per_rest_min=fp/rest,
                    wrong_windows=int(wrong),stop_windows=int(stops),invalid_active=int(unsafe))
    for n in (125,250,375):
        for h in (25,50):
            model,cal=fit_gate(train,calibration,n,h)
            for enter,exit_,hits in ((.60,.50,2),(.8,.6,3),(.9,.7,3)):
                args=(n,h,enter,exit_,hits)
                row=score(sum(evaluate(model,cal,d,*args) for d in dev))
                utility=(row['close']+row['open'])/2-.1*row['false_per_rest_min']-.005*row['wrong_windows']
                choices.append((utility,args,row,model,cal))
    _,args,_,model,cal=max(choices,key=lambda x:x[0])
    cases={'normal':stream(16),'long_rest':stream(17,rest=55)}
    cases.update({kind:stream(18,kind) for kind in ('clench','cable','motion','flat','disconnect')})
    def measure(data,estimators=(model,cal),**gate):
        details={}
        metrics=score(evaluate(*estimators,data,*args,diagnostics=details,**gate))
        if metrics['invalid_active']: raise AssertionError('invalid command')
        return {**metrics,**details}

    test={name:measure(data) for name,data in cases.items()}

    def verify_faults(estimators=(model,cal),**gate):
        results={}
        for kind,data in cases.items():
            if kind in ('normal','long_rest'): continue
            metrics=score(evaluate(*estimators,data,*args,**gate))
            if metrics['invalid_active'] or metrics['stop_windows']!=test[kind]['stop_windows']:
                raise AssertionError(f'changed fault path: {kind}')
            results[kind]=metrics
        return results

    # Frozen estimates, disjoint seed cohorts and identical raw input within pairs.
    values=calibration_values(calibration)
    threshold=rest_limit(values)
    bounds=direction_bounds(values,threshold)
    fixed=dict(rest_uv=threshold,entry_bounds=bounds)
    veto_faults=verify_faults(rest_uv=threshold)
    verify_faults(**fixed)
    pairs={}
    for seed in range(19,25):
        data=stream(seed)
        pairs[seed]=dict(baseline=measure(data),veto=measure(data,rest_uv=threshold))
    direction_pairs={}
    event_pairs={}
    for seed in range(25,37):
        data=stream(seed)
        cohort=direction_pairs if seed<31 else event_pairs
        cohort[seed]=dict(veto=measure(data,rest_uv=threshold),entry=measure(data,**fixed))

    # Evaluate the additional causal feature without changing the entry gate.
    augmented=fit_gate(train,calibration,*args[:2],trailing=True)
    trailing_faults=verify_faults(augmented,trailing=True,**fixed)
    trailing_pairs={}
    for seed in range(37,49):
        hz=10. if seed<43 else 11.
        data=stream(seed,mu_hz=hz)
        trailing_pairs[seed]=dict(mu_hz=hz,entry=measure(data,**fixed),
                                  trailing=measure(data,augmented,trailing=True,**fixed))

    # New sessions. Compare whole gate calibrations with the original classifier.
    rhythm_pairs={}
    ablation={}
    for generated_hz,cal_seed,first in [(9.,61,49),(11.,62,55)]:
        reference=stream(cal_seed,mu_hz=generated_hz)
        peak=rest_peak(reference)
        adjusted=calibrated_gate(reference,peak)
        # A 2x2 control on separate seeds. Threshold-only must also calibrate
        # at 10 Hz. Using peak-derived thresholds here would confound both axes.
        gates=dict(fixed=fixed,peak_only=dict(fixed,gate_hz=peak),
                   thresholds_only=calibrated_gate(reference,10.),both=adjusted)
        for gate in gates.values(): verify_faults(**gate)
        for seed in range(first+14,first+20):
            data=stream(seed,mu_hz=generated_hz)
            ablation[seed]=dict(cal_seed=cal_seed,generated_hz=generated_hz,settings=gates,
                                results={name:measure(data,**gate) for name,gate in gates.items()})
        for seed in range(first,first+6):
            data=stream(seed,mu_hz=generated_hz)
            rhythm_pairs[seed]=dict(generated_hz=generated_hz,cal_seed=cal_seed,peak_hz=peak,
                                    fixed=measure(data,**fixed),calibrated=measure(data,**adjusted))
    return dict(synthetic_only=True,fs=FS,ablation=ablation,rhythm_pairs=rhythm_pairs,trailing_pairs=trailing_pairs,
                trailing_faults=trailing_faults,entry_bounds=bounds,direction_pairs=direction_pairs,
                event_pairs=event_pairs,development=[c[:3] for c in choices],selected=args,test=test,
                veto_calibration_seed=13,veto_uv=threshold,paired=pairs,veto_faults=veto_faults)


if __name__=='__main__':
    rows=run()
    Path(sys.argv[1]).write_text(json.dumps(rows,indent=2,allow_nan=False))
    print(rows['selected'],rows['test'])
