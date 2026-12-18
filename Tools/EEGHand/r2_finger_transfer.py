"""Group-by-participant validation for the existing ds008446 feature pipelines."""
import json
from pathlib import Path
import sys

import numpy as np
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import confusion_matrix
from threadpoolctl import threadpool_limits

import finger_mi
from finger_mi_replication import isolated

mi=isolated(finger_mi)
mi.SUBJECTS=tuple(f'sub-{i:02}' for i in range(1,21))
TRAIN=mi.SUBJECTS[:12]
VALID=mi.SUBJECTS[12:16]
TRANSFER=mi.SUBJECTS[16:]


def evaluate(root,out):
    excluded={}
    seen=set()
    hashes={}
    def read(subject,run):
        x,y,_,files=mi.read(root,subject,run)
        key=next(v for k,v in files.items() if k.endswith('.edf'))
        if key in seen: raise ValueError('recording reuse')
        seen.add(key)
        hashes.update(files)
        return x,y

    train=[read(s,1) for s in TRAIN]
    models={}
    for m in mi.METHODS:
        x=np.concatenate([batch[0][m] for batch in train])
        y=np.concatenate([batch[1] for batch in train])
        models[m]=make_pipeline(StandardScaler(),LogisticRegression(
            C=.1,class_weight='balanced',max_iter=1000,random_state=42)).fit(x,y)

    def measure(subjects,run):
        results={m:{} for m in mi.METHODS}
        for subject in subjects:
            try:
                x,y=read(subject,run)
            except ValueError as exc:
                if str(exc)!='Truncated recording' or subject not in TRANSFER:
                    raise
                # A partial recording cannot pass the locked 75-cue protocol.
                file=mi.source_files(root,subject,run)['eeg.edf']
                excluded[subject]=dict(reason=str(exc),run=run,bytes=file.stat().st_size,sha256=mi.digest(file))
                continue
            for m,model in models.items():
                c=confusion_matrix(y,model.predict(x[m]),labels=np.arange(5))
                results[m][subject]=dict(matrix=c.tolist(),balanced_accuracy=float(np.mean(c.diagonal()/c.sum(1))))
        if not all(results.values()): raise ValueError('empty evaluation cohort')
        for m,rows in list(results.items()):
            v=np.array([r['balanced_accuracy'] for r in rows.values()])
            means=np.random.default_rng(42).choice(v,(5000,len(v))).mean(axis=1)
            results[m]=dict(per_subject=rows,mean=float(v.mean()),subject_bootstrap95=np.quantile(means,[.025,.975]).tolist())
        return results

    validation=measure(VALID,1)
    selected=max(mi.METHODS,key=lambda m:validation[m]['mean'])
    result=dict(dataset=mi.DOI,labels=mi.DIGITS,train_R01=TRAIN,validation_R01=validation,
                selected=selected,held_people_R01=measure(TRANSFER,1),same_people_R02=measure(TRAIN,2),
                inputs=hashes,excluded=excluded,notice='Retrospective prompted digits only. No hand or joint-angle labels.')
    out.write_text(json.dumps(result,indent=2,allow_nan=False),encoding='utf8')
    print(selected,{k:result[k][selected]['mean'] for k in ('validation_R01','held_people_R01','same_people_R02')})


if __name__=='__main__':
    with threadpool_limits(1):
        evaluate(Path(sys.argv[1]),Path(sys.argv[2]))
