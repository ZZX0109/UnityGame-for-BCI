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


def evaluate(model,cal,data,n,h,entry,exit_score,hits):
    x,valid,y=data
    ends,good,features_=features(x,valid,n,h)
    scores=cal.predict_proba(model.decision_function(features_))
    out=[]
    last='REST'
    pending=''
    count=0
    next_allowed=0
    for tick,row,ok in zip(ends,scores,good,strict=True):
        idx=row.argmax()
        label=cal.classes_[idx]
        if not ok:
            last='STOP'
            count=0
            next_allowed=tick+FS//2
        elif label==last and row[idx]>=exit_score:
            count=0
        elif label=='REST':
            count=0
            last='REST'
        elif row[idx]<entry or tick<next_allowed:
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
                pure=good & (y[ends-1]==y[ends-n])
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
    test={k:score(evaluate(model,cal,d,*args)) for k,d in cases.items()}
    if any(r['invalid_active'] for r in test.values()):
        raise AssertionError('invalid command')
    return dict(synthetic_only=True,fs=FS,development=[c[:3] for c in choices],selected=args,test=test)


if __name__=='__main__':
    rows=run()
    Path(sys.argv[1]).write_text(json.dumps(rows,indent=2,allow_nan=False))
    print(rows['selected'],rows['test'])
