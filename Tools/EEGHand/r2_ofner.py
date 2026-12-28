"""R2 retrospective motor imagery audit. No deployment or online claims."""
import argparse
import csv
import hashlib
import json
from pathlib import Path

import numpy as np
import mne
from scipy.signal import butter, sosfilt
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.metrics import confusion_matrix
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from threadpoolctl import threadpool_limits

import mi_validation as prior
import mi_experiment as bank
import ofner_gdf as gdf

LABELS = tuple(bank.LABELS)
SPLITS = {'train': bank.TRAIN, 'validation': bank.VALIDATION, 'historical': (9,10)}
FS = gdf.FS


def load(path, run, seen):
    with path.open('rb') as f:
        digest = hashlib.file_digest(f, 'sha256').hexdigest()
    if digest in seen:
        raise ValueError('duplicate recording across groups')
    seen.add(digest)
    audit = dict(run=run)
    with mne.io.read_raw_gdf(path, preload=False, verbose='ERROR') as raw:
        data = raw.get_data(picks=list(range(len(gdf.EEG))))
        events = gdf.cue_events(raw, set(raw.annotations.description))
        batch = gdf.extract(raw.ch_names[:61], data, raw.info['sfreq'], events, run, audit)
    n = audit['usable_prefix_samples']
    trials = batch.trials
    if any(b.sample-a.sample < 2*FS for a,b in zip(trials,trials[1:])):
        raise ValueError('overlapping task epochs')
    channels = data[:, :n] - data[:, :n].mean(axis=0)
    slow = sosfilt(butter(4,[.3,3.],fs=FS,btype='bandpass',output='sos'), channels[prior.INDEX], axis=1)
    def cut(x,offset):
        if any(t.sample+offset < 0 for t in trials):
            raise ValueError('incomplete control interval')
        return np.stack([x[:,t.sample+offset:t.sample+offset+2*FS] for t in trials])
    filtered = sosfilt(butter(4,[8.,30.],fs=FS,btype='bandpass',output='sos'), channels, axis=1)
    features = dict(power_lda=prior.powers(batch.windows),
                    slow_lda=cut(slow,FS//2).reshape(len(trials),len(prior.INDEX),8,-1).mean(-1).reshape(len(trials),-1),
                    precue_control=prior.powers(cut(filtered,-2*FS)))
    return batch,bank.filter_bank(data,trials,n),features,digest


def truth(batch):
    return [t.action for t in batch.trials]


def fit(records):
    if set(records)!=set(bank.TRAIN):
        raise ValueError('training is restricted to runs 1–6')
    batches={i:r[0] for i,r in records.items()}
    banks={i:r[1] for i,r in records.items()}
    y=np.concatenate([truth(batches[i]) for i in bank.TRAIN])
    models={}
    for name in ('power_lda','slow_lda','precue_control','permutation_control'):
        field='power_lda' if name=='permutation_control' else name
        x=np.concatenate([records[i][2][field] for i in bank.TRAIN])
        labels=np.random.default_rng(42).permutation(y) if name=='permutation_control' else y
        models[name]=make_pipeline(StandardScaler(),LinearDiscriminantAnalysis(
            solver='lsqr',shrinkage='auto',priors=[1/3]*3)).fit(x,labels)
    for name in ('M1','tangent','hierarchy'):
        models[name]=prior.fit_model(name,batches,bank.TRAIN)
    models['fbcsp']=bank.fit_bank(batches,banks)
    return models


def compensate_drift(features,train_mean):
    """One chronological run. Never update the classifier or use test labels.

    Shrink the past mean towards six training-equivalent trials to avoid
    recentering the run on a single early action. Reset on every recording.
    """
    if features.ndim!=2 or train_mean.shape!=(features.shape[1],) or not np.isfinite(features).all():
        raise ValueError('invalid drift inputs')
    corrected=np.empty(features.shape,dtype=float)
    total=np.zeros_like(train_mean,dtype=float)
    for i,row in enumerate(features):
        corrected[i]=row-total/(6+i)
        total+=row-train_mean
    return corrected


def predict(name,model,x,bands,features):
    # This interface has no trial IDs, filenames, cues or supplied classes.
    if name=='tangent_drift_control':
        _,classifier,whitening=model
        tangent=prior.tangent_features(prior.covariances(x),whitening)
        corrected=compensate_drift(tangent,classifier[0].mean_)
        p=classifier.predict_proba(corrected)
        return [(str(classifier.classes_[i]),float(row[i])) for row,i in zip(p,p.argmax(axis=1),strict=True)]
    if name=='fbcsp':
        return bank.infer_bank(model,bands)
    if name in ('M1','tangent','hierarchy'):
        return prior.predict(model,x)
    field='power_lda' if name=='permutation_control' else name
    p=model.predict_proba(features[field])
    return [(str(model.classes_[i]),float(row[i])) for row,i in zip(p,p.argmax(axis=1),strict=True)]


def summary(rows):
    matrix=confusion_matrix([r['actual'] for r in rows],[r['prediction'] for r in rows],labels=LABELS)
    if not matrix.sum(1).all():
        raise ValueError('class missing in evaluation')
    recalls=matrix.diagonal()/matrix.sum(1)
    return dict(n=len(rows),matrix=matrix.tolist(),balanced_accuracy=float(recalls.mean()),
                recall=dict(zip(LABELS,recalls.tolist())))


def run(root,out,subject=2,*,drift_control=False):
    out.mkdir(exist_ok=True,parents=True)
    seen=set()
    paths=gdf.discover(root,subject,'MI')
    if set(paths) != set(range(1, 11)):
        raise ValueError("the complete MI split needs R01–R10")
    from signal_connector import verify_record
    for idx, path in paths.items():
        verify_record(path, subject, idx)
    hashes={}
    def read(paths,session,idx):
        record=load(paths[idx],idx,seen)
        hashes[f'{session}-{idx}']=record[3]
        return record
    models=fit({i:read(paths,'MI',i) for i in bank.TRAIN})
    if drift_control:
        # The _control suffix excludes this diagnostic from model selection.
        models['tangent_drift_control']=models['tangent']
    report=dict(labels=LABELS,subject=subject,split=SPLITS,sha256=hashes,
                notice='Retrospective cued regression. Scores uncalibrated. No device.',results={})
    with (out/'predictions.csv').open('w',newline='',encoding='utf8') as stream:
        csvout=csv.DictWriter(stream,fieldnames='group run trial available_s model prediction score actual'.split())
        csvout.writeheader()
        def evaluate(group,paths,session,runs):
            rows={m:[] for m in models}
            for i in runs:
                batch,bands,features,_=read(paths,session,i)
                for name,model in models.items():
                    decisions=predict(name,model,batch.windows,bands,features)
                    for t,(label,score) in zip(batch.trials,decisions,strict=True):
                        if label not in LABELS or not 0<=score<=1: raise ValueError('invalid decision')
                        row=dict(group=group,run=i,trial=t.trial_id,available_s=t.sample/FS+2.5,
                                 model=name,prediction=label,score=score,actual=t.action)
                        rows[name].append(row)
                        csvout.writerow(row)
            result={m:dict(**summary(r),by_run={i:summary([q for q in r if q['run']==i]) for i in runs})
                    for m,r in rows.items()}
            report['results'][group]=result
            print(group, {m:r['matrix'][0] for m,r in result.items()},flush=True)
            return result
        val=evaluate('validation',paths,'MI',bank.VALIDATION)
        candidates=[m for m in models if not m.endswith('_control')]
        # Fixed ranking before touching either transfer or historical data.
        report['selected']=max(candidates,key=lambda m:(val[m]['balanced_accuracy'],val[m]['recall']['CLOSE']))
        evaluate('historical',paths,'MI',SPLITS['historical'])
        me = {}
        if any((match := gdf.FILENAME.fullmatch(p.name)) and
               match[1].lower() == 'execution' and int(match[2]) == subject
               for p in root.rglob('*.[gG][dD][fF]')):
            me = gdf.discover(root,subject,'ME')
        if me: evaluate('MI_to_ME_domain_transfer',me,'ME',sorted(me))
    report['session'] = 'MI'
    report['predictions_sha256'] = hashlib.sha256((out/'predictions.csv').read_bytes()).hexdigest()
    (out/'summary.json').write_text(json.dumps(report,allow_nan=False,indent=2),encoding='utf8')


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('root',type=Path)
    parser.add_argument('out',type=Path)
    parser.add_argument('--subject',type=lambda s: int(s.upper().removeprefix('S')),default=2)
    parser.add_argument('--drift-control',action='store_true',help='also evaluate prior-trial centering per run')
    args=parser.parse_args()
    with threadpool_limits(1),mne.use_log_level('ERROR'):
        run(args.root,args.out,subject=args.subject,drift_control=args.drift_control)
