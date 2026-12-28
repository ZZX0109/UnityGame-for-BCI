"""Offline evaluation only. Keep labels on this side of the decision boundary."""
import argparse
import copy
import csv
import json
from pathlib import Path

import mne
import numpy as np
from threadpoolctl import threadpool_limits

import ofner_gdf as gdf
from r2_stream import File, FS, THRESHOLD, decisions, events, fit, schedule

LABELS = ['CLOSE','OPEN','REST']
ACTIVE = {'CLOSE','OPEN'}


def metrics(rows, key):
    columns = LABELS + ['REJECT']
    matrix = [[0]*4 for _ in LABELS]
    entries = 0
    for row in rows:
        y, pred = row['actual'], row[key] or 'REJECT'
        matrix[LABELS.index(y)][columns.index(pred)] += 1
        if y == 'REST' and pred in ACTIVE and row.get('previous_'+key) not in ACTIVE:
            entries += 1
    recalls = [r[i]/sum(r) for i,r in enumerate(matrix)]
    rejected = sum(r[-1] for r in matrix)
    return dict(n=len(rows), correct=sum(r[i] for i,r in enumerate(matrix)),
                matrix=matrix, columns=columns, rows=LABELS, rejected=rejected,
                coverage=1-rejected/len(rows), recall=dict(zip(LABELS, recalls)),
                balanced_accuracy=sum(recalls)/3, rest_n=sum(matrix[2]),
                rest_active=sum(matrix[2][:2]), rest_entries=entries)


def compare(a, b):
    if not a or len(a) != len(b):
        raise ValueError("missing decisions")
    errors = []
    for x,y in zip(a,b,strict=True):
        for key in ('sample','prediction','command','quality'):
            if x[key] != y[key]:
                raise ValueError(f"{key} mismatch at {x['sample']}")
        if x['score'] is not None:
            errors.append(abs(x['score']-y['score']))
    if not np.isfinite(errors).all() or max(errors, default=0) > 1e-9:
        raise ValueError("numeric regression")
    return dict(status='PASS', count=len(a), max_delta=max(errors, default=0))


def reference(experiment, run):
    with (experiment/'predictions.csv').open() as f:
        for r in csv.DictReader(f):
            if (r['group'],r['model'],int(r['run'])) != ('historical','tangent',run):
                continue
            score = float(r['score'])
            yield dict(sample=round(float(r['available_s'])*FS), score=score, trial=r['trial'],
                       prediction=r['prediction'], quality='ok',
                       command=r['prediction'] if score >= THRESHOLD else 'REJECT')


def evaluate(root, subject, fitted, folder, baseline=None):
    model, params = fitted
    test = gdf.discover(root, subject, 'MI')
    out = dict(subject=subject, model=params, runs={})
    all_cued, all_async = [], []
    seen = set(params['train'].values())
    for run in (9,10):
        path = test[run]
        record = File(path,subject,run)
        if record.sha256 in seen:
            raise ValueError("duplicate recording")
        seen.add(record.sha256)
        stops = schedule(path,run)
        if len(stops) != 18:
            raise ValueError("unexpected hand trial count")
        stats = {}
        def decode(block, ends=stops, source=record):
            return list(decisions(source, model, ends, block, False, {}))
        cue = list(decisions(record, model, stops, 32, False, stats))
        # Every 128 samples from t=2s to EOF, no trial-based start/reset.
        asynchronous = decode(157, None)
        checks = dict(cued_blocks=compare(cue,decode(157)),
                      async_blocks=compare(asynchronous,decode(512,None)))
        # Replace all future EEG including the rest of the current chunk.
        pivot = cue[len(cue)//2]['sample']
        other = copy.copy(record)
        other.data = record.data.copy()
        other.data[:,pivot:] = np.random.default_rng(42).normal(size=other.data[:,pivot:].shape)
        altered = decode(157, source=other)
        checks['future'] = compare([x for x in cue if x['sample']<=pivot],
                                   [x for x in altered if x['sample']<=pivot])
        checks['future']['pivot'] = pivot
        checks['future']['changed_after'] = sum(a['score'] != b['score']
            for a,b in zip(cue,altered) if a['sample'] > pivot)
        if not checks['future']['changed_after']:
            raise ValueError("ineffective future perturbation")
        if baseline is not None:
            report = json.loads((baseline/'summary.json').read_text())
            hashes = report['sha256']
            if (report['selected'] != 'tangent' or report['subject'] != subject
                    or hashes[f'MI-{run}'] != record.sha256
                    or any(hashes[f'MI-{i}'] != v for i,v in params['train'].items())):
                raise ValueError("wrong historical comparison")
            ref = list(reference(baseline,run))
            if [r['trial'] for r in ref] != list(stops.values()):
                raise ValueError("wrong trial mapping")
            checks['baseline'] = compare(cue,ref)
        # Labels become available only for offline scoring after decoding both modes.
        truth = {s+5*FS//2:gdf.ACTIONS[c] for s,c in events(path) if c in gdf.ACTIONS}
        scored, timeline = [], []
        previous = {}
        for r in asynchronous:
            # Last sample belongs to the original 0.5–2.5 s task epoch.
            end = next((end for end in truth if end-2*FS < r['sample'] <= end), None)
            item = dict(**r, trial=stops.get(end), actual=truth.get(end),
                        previous_prediction=previous.get('prediction'), previous_command=previous.get('command'))
            if end is not None:
                scored.append(item)
            timeline.append(item)
            previous = r
        for r in cue:
            r.update(trial=stops[r['sample']], actual=truth[r['sample']])
        for mode, rows in [('cued',cue),('async',timeline)]:
            with (folder/f'R{run:02}-{mode}.jsonl').open('w') as f:
                for row in rows:
                    print(json.dumps(row, allow_nan=False), file=f)
        out['runs'][run] = dict(checks=checks, stats=stats,
            cued=metrics(cue,'command'), raw=metrics(cue,'prediction'),
            async_all=len(timeline), async_unscored=len(timeline)-len(scored),
            async_invalid=sum(r['quality']!='ok' for r in timeline),
            async_all_rejected=sum(r['command']=='REJECT' for r in timeline),
            async_scored=metrics(scored,'command'))
        all_cued.extend(cue)
        all_async.extend(scored)
    out.update(cued=metrics(all_cued,'command'), raw=metrics(all_cued,'prediction'),
               async_scored=metrics(all_async,'command'))
    return out


def audit(args):
    args.out.mkdir(parents=True,exist_ok=False)
    frozen = fit(args.root,2)
    result = {}
    def add(name,root,subject,fitted,ref=None):
        target = args.out/name
        target.mkdir()
        result[name] = evaluate(root,subject,fitted,target,ref)
        print(name,result[name]['cued'],flush=True)
        (args.out/'metrics.json').write_text(json.dumps(result,indent=2,allow_nan=False))
    add('S02_history',args.root,2,frozen,args.baseline)
    if args.extra:
        add('S01_held_out',args.extra,1,frozen)
        add('S01_retrained',args.extra,1,fit(args.extra,1))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('root',type=Path)
    p.add_argument('baseline',type=Path)
    p.add_argument('out',type=Path)
    p.add_argument('--extra',type=Path,help='S01 MI for holdout and fixed-recipe retraining')
    with threadpool_limits(1), mne.use_log_level('ERROR'):
        audit(p.parse_args())
