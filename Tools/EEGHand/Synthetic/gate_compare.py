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


def stream(seed,fault=None,rest=2):
    x,valid,events,_=synthesize(60,FS,seed,3.,50.,12.,0.,rest,3.,fault=fault)
    labels=np.array(STATES)[_state_vector(events,FS,len(x))]
    return x,valid,labels


def features(x,valid,window,hop):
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


def recent_mu(x,ends):
    """Causal 400 ms C3 amplitude at the synthetic generator's 10 Hz."""
    length=FS*2//5
    if np.any(ends<length) or np.any(ends>len(x)):
        raise ValueError('incomplete trailing window')
    windows=np.lib.stride_tricks.sliding_window_view(x[:,MOTOR[0]],length)[ends-length]
    wave=np.exp(-2j*np.pi*10*np.arange(length)/FS)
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


def calibration_values(data):
    x,valid,truth=data
    ends=np.arange(FS*2//5,len(x)+1,FS//5)
    pure=np.lib.stride_tricks.sliding_window_view(valid,FS*2//5)[ends-FS*2//5].all(1)
    pure &= pure_windows(truth,ends,FS*2//5)
    amp=recent_mu(x,ends)
    values={}
    for label in ('OPEN','CLOSE','REST'):
        v=amp[pure & np.isfinite(amp) & (truth[ends-1]==label)]
        if not len(v): raise ValueError('missing calibration class')
        values[label]=v
    return values


def calibrate_rest(data):
    medians=[float(np.median(v)) for v in calibration_values(data).values()]
    if medians[-1]<=max(medians[:2]): raise ValueError('no synthetic rest separation')
    return (medians[-1]+max(medians[:2]))/2


def evaluate(model,cal,data,n,h,entry,exit_score,hits,*,diagnostics=None,rest_uv=None,entry_bounds=None):
    x,valid,y=data
    ends,good,features_=features(x,valid,n,h)
    scores=cal.predict_proba(model.decision_function(features_))
    out=[]
    last='REST'
    pending=''
    count=0
    next_allowed=0
    amp=recent_mu(x,ends) if rest_uv is not None or entry_bounds is not None else np.zeros(len(ends))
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
    moving=np.isin(result,['OPEN','CLOSE'])
    starts=moving & (result!=np.concatenate((['REST'],result[:-1])))
    return np.array([(truth=='CLOSE').sum(),((truth=='CLOSE')&(result=='CLOSE')).sum(),
                     (truth=='OPEN').sum(),((truth=='OPEN')&(result=='OPEN')).sum(),
                     (truth=='REST').sum()*h/(FS*60),((truth=='REST')&starts).sum(),
                     (moving&(truth!='REST')&(truth!=result)).sum(),(result=='STOP').sum(),
                     ((~good)&moving).sum()],float)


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
            def labeled(data):
                a,v,y=data
                ends,good,f=features(a,v,n,h)
                pure=good & pure_windows(y,ends,n)
                return f[pure],y[ends[pure]-1]
            x,y=map(np.concatenate,zip(*(labeled(t) for t in train)))
            model=LinearDiscriminantAnalysis(solver='lsqr',shrinkage='auto').fit(x,y)
            f,y=labeled(calibration)
            cal=LogisticRegression(max_iter=1000).fit(model.decision_function(f),y)
            for enter,exit_,hits in ((.60,.50,2),(.8,.6,3),(.9,.7,3)):
                args=(n,h,enter,exit_,hits)
                row=score(sum(evaluate(model,cal,d,*args) for d in dev))
                utility=(row['close']+row['open'])/2-.1*row['false_per_rest_min']-.005*row['wrong_windows']
                choices.append((utility,args,row,model,cal))
    _,args,_,model,cal=max(choices,key=lambda x:x[0])
    cases={'normal':stream(16),'long_rest':stream(17,rest=55)}
    cases.update({kind:stream(18,kind) for kind in ('clench','cable','motion','flat','disconnect')})
    test={}
    for name,data in cases.items():
        details={}
        test[name]={**score(evaluate(model,cal,data,*args,diagnostics=details)),**details}
    if any(r['invalid_active'] for r in test.values()):
        raise AssertionError('invalid command')
    # Compare a frozen, generator-specific veto on disjoint seeds. No
    # optimization on the historical regression or on these paired outputs.
    threshold=calibrate_rest(calibration)
    pairs={}
    for seed in range(19,25):
        data=stream(seed)
        pair=pairs[seed]={}
        for label,limit in (('baseline',None),('veto',threshold)):
            details={}
            metrics=score(evaluate(model,cal,data,*args,diagnostics=details,rest_uv=limit))
            pair[label]={**metrics,**details}
    veto_faults={}
    for kind,data in cases.items():
        if kind in ('normal','long_rest'): continue
        metrics=score(evaluate(model,cal,data,*args,rest_uv=threshold))
        if metrics['invalid_active'] or metrics['stop_windows']!=test[kind]['stop_windows']:
            raise AssertionError('veto changed the fault path')
        veto_faults[kind]=metrics
    # One-sided 95% calibration envelope for each direction. Veto new
    # entries only. Keep the old comparison intact and reserve new seeds.
    values=calibration_values(calibration)
    bounds={'CLOSE':[0.,float(np.percentile(values['CLOSE'],95))],
            'OPEN':[float(np.percentile(values['OPEN'],5)),threshold]}
    direction_pairs={}
    event_pairs={}
    for seed in range(25,37):
        data=stream(seed)
        cohort=direction_pairs if seed<31 else event_pairs
        pair=cohort[seed]={}
        for label,limits in (('veto',None),('entry',bounds)):
            details={}
            metrics=score(evaluate(model,cal,data,*args,diagnostics=details,rest_uv=threshold,entry_bounds=limits))
            pair[label]={**metrics,**details}
    for kind in veto_faults:
        metrics=score(evaluate(model,cal,cases[kind],*args,rest_uv=threshold,entry_bounds=bounds))
        if metrics['invalid_active'] or metrics['stop_windows']!=test[kind]['stop_windows']:
            raise AssertionError('entry check changed the fault path')
    return dict(synthetic_only=True,fs=FS,entry_bounds=bounds,direction_pairs=direction_pairs,event_pairs=event_pairs,development=[c[:3] for c in choices],selected=args,test=test,
                veto_calibration_seed=13,veto_uv=threshold,paired=pairs,veto_faults=veto_faults)


if __name__=='__main__':
    rows=run()
    Path(sys.argv[1]).write_text(json.dumps(rows,indent=2,allow_nan=False))
    print(rows['selected'],rows['test'])
