"""Freeze on 01–06 / 07–08, then evaluate all 09–10 decisions without exclusions."""
import hashlib
import sys
from collections import Counter
from pathlib import Path
import mne
import numpy as np
from threadpoolctl import threadpool_limits
from .contract import ROOT,write_json,dump,sha,csv_write

sys.path.insert(0,str(ROOT/"Tools/EEGHand"))
import r2_ofner as old
import s21_validation as selection
import r2_stream as engine
from signal_connector import File,FS,THRESHOLD

METHODS=("tangent","fbcsp")
TRAIN=(1,2,3,4,5,6)
VAL=(7,8)
TEST=(9,10)


def fingerprint(model,name):
    if name=="tangent":
        _,pipe,whitening=model
        parts=(whitening,pipe[0].mean_,pipe[0].scale_,pipe[1].coef_,pipe[1].intercept_)
    else:
        bank,pipe=model
        parts=(*(m.filters_ for m in bank),pipe[0].mean_,pipe[0].scale_,pipe[1].coef_,pipe[1].intercept_)
    h=hashlib.sha256()
    for arr in parts:
        h.update(np.ascontiguousarray(arr,dtype="<f8").tobytes())
    return h.hexdigest()


def load(root,subject,runs,seen,checks):
    paths=old.gdf.discover(root,subject,"MI")
    records={}
    if not (paths[1].parent/"provenance.json").is_file():
        raise ValueError("verified Ofner folder required")
    for k in runs:
        path=paths[k]
        src=File(path,subject,k)
        if not (path.parent/"provenance.json").exists():
            raise ValueError("missing per-file provenance")
        rec=old.load(path,k,seen)
        epochs=rec[0]
        triggers=engine.events(path)
        trial_data=[(f"{k:03}-{idx:03}",s,old.gdf.ACTIONS[c]) for idx,(s,c) in enumerate(triggers,1)
                    if c in old.gdf.ACTIONS]
        counts=Counter(old.truth(epochs))
        if (rec[3]!=src.sha256 or len(triggers)!=42 or counts!=dict.fromkeys(old.LABELS,6)
                or trial_data!=[(tr.trial_id,tr.sample,tr.action) for tr in epochs.trials]
                or epochs.windows.shape!=(18,61,1024) or not np.isfinite(epochs.windows).all()):
            raise ValueError(f"unexpected assignment S{subject} R{k}")
        clean=np.isfinite(src.data).all(axis=0)
        if np.any(np.diff(clean.astype(int))>0):
            raise ValueError("internal nonfinite samples")
        checks.append(dict(subject=subject,run=k,sha256=src.sha256,counts=counts,
            cues=len(triggers),codes=dict(Counter(c for _,c in triggers)),hz=FS,
            names=old.gdf.EEG,units=src.units,all_samples=clean.size,nonfinite=int((~clean).sum()),
            window=[256,1280],window_signature=hashlib.sha256(repr(trial_data).encode()).hexdigest(),
            epoch_shape=epochs.windows.shape,split="train" if k in TRAIN else "validation" if k in VAL else "holdout"))
        records[k]=rec
    return records


def infer(models,records,runs,subject,group):
    rows={name:[] for name in METHODS}
    for k in runs:
        batch,bands,features,source_hash=records[k]
        for name in METHODS:
            # No reference labels, filenames, subject, trial number or device data in the inference call.
            pairs=old.predict(name,models[name],batch.windows,bands,features)
            for t,(label,score) in zip(batch.trials,pairs,strict=True):
                if label not in old.LABELS or not 0<=score<=1:
                    raise ValueError("bad_prediction")
                rows[name].append(dict(subject=subject,group=group,run=k,trial=t.trial_id,model=name,
                    sample=t.sample+1280,score=float(score),prediction=label,actual=t.action,
                    source_sha256=source_hash,origin="replay",nature="estimated",assist="none"))
    return rows


def summarize(rows,threshold):
    m=selection.score(rows,threshold)
    m["by_run"]={str(k):selection.score([r for r in rows if r["run"]==k],threshold)
                 for k in sorted({r["run"] for r in rows})}
    return m


def async_rest(root,subject,model):
    result={}
    for k in TEST:
        src=File(old.gdf.discover(root,subject,"MI")[k],subject,k)
        # Decode at every 128th sample. Assign reference states only afterwards.
        windows=list(engine.decisions(src,model,None,157,False,{}))
        spans=[(s+256,s+1280) for s,c in engine.events(old.gdf.discover(root,subject,"MI")[k]) if c==1542]
        count=active=valid_us=0
        last=None
        for row in windows:
            if row["quality"]!="ok":
                last=None
                continue
            cmd=row["command"] in ("OPEN","CLOSE")
            if any(a<row["sample"]<=b for a,b in spans):
                valid_us+=250000
                active+=int(cmd)
                count+=int(cmd and last is False)
            last=cmd
        mins=valid_us/60e6
        result[k]=dict(valid_rest_minutes=mins,entries=count,per_min=count/mins if mins else None,
                       active_windows=active,windows=len(windows),hop=128)
    return result


def evaluate(a):
    with mne.use_log_level("ERROR"),threadpool_limits(1):
        checks,seen,details,table=[],set(),[],[]
        reports={}
        def train(root,subject):
            records=load(root,subject,TRAIN+VAL,seen,checks)
            trained=old.fit({k:records[k] for k in TRAIN})
            val=infer(trained,records,VAL,subject,"validation")
            report={name:selection.compare(val[name]) for name in METHODS}
            thresholds={name:selection.crossfit(val[name]) for name in METHODS}
            for name in METHODS:
                for row in val[name]:
                    t=report[name]["calibrated"]["cutoff"][row["run"]]
                    details.append(dict(row,validation_fold_cutoff=t,
                        cv_command=row["prediction"] if row["score"]>=t else "REJECT"))
            return trained,thresholds,report
        def test(group,root,subject,models,cuts,records,validation=None):
            result={"subject":subject,"validation":validation,"history":{},
                    "async_rest":async_rest(root,subject,models["tangent"])}
            raw=infer(models,records,TEST,subject,group)
            for name in METHODS:
                fp=fingerprint(models[name],name)
                result["history"][name]={"weights":fp}
                for tag,t in (("raw",0.),("frozen",THRESHOLD),("val_only",cuts[name])):
                    stats=summarize(raw[name],t)
                    result["history"][name][tag]=stats
                    table.append(dict(group=group,model=name,policy=tag,
                        **{key:stats[key] for key in ("cutoff","correct","n","rejected","coverage",
                            "overall_accuracy","accepted_accuracy","balanced_accuracy","rest_active")}))
                for row in raw[name]:
                    reject=row["score"]<THRESHOLD
                    details.append(dict(row,command="REJECT" if reject else row["prediction"],weights=fp,
                        reason="below_frozen_threshold" if reject else "accepted",
                        val_only_command=row["prediction"] if row["score"]>=cuts[name] else "REJECT"))
            reports[group]=result
            print(group,[(r["model"],r["policy"],r["correct"],r["rejected"]) for r in table if r["group"]==group],flush=True)
        trained,limits,validation=train(a.s2,2)
        # Persist frozen parameters before opening a single test recording.
        write_json(a.out/"freeze.json",dict(thresholds=limits,seed=42,train=TRAIN,validation=VAL,
                   models={k:fingerprint(trained[k],k) for k in METHODS},
                   source=sha(Path(selection.__file__)),frozen=THRESHOLD))
        test("S02_history",a.s2,2,trained,limits,load(a.s2,2,TEST,seen,checks),validation)
        own,cuts,cv=train(a.s1,1)
        s1=load(a.s1,1,TEST,seen,checks)
        test("S01_held_out",a.s1,1,trained,limits,s1)
        test("S01_retrained",a.s1,1,own,cuts,s1,cv)
        if a.s3:
            test("S03_untouched",a.s3,3,trained,limits,load(a.s3,3,TEST,seen,checks))
        csv_write(a.out/"comparison.csv",list(table[0]),table)
        dump(a.out/"trials.ndjson",details)
        write_json(a.out/"audit.json",checks)
        write_json(a.out/"scores.json",reports)
        return dict(evaluations=len(reports),trial_rows=len(details),files=len(checks))
