"""Threshold comparison restricted by construction to the validation runs.
Fit on one run, score on the other, swap. No change to production thresholds.
"""
import json
import sys
from collections import Counter
from pathlib import Path
import mne
from threadpoolctl import threadpool_limits
from r2_ofner import load, fit, predict, bank, truth, gdf
from r2_signal_audit import metrics
from signal_connector import verify_record, THRESHOLD


def score(rows, cutoff):
    scored = [dict(row, command=row['prediction'] if row['score'] >= cutoff else 'REJECT')
              for row in rows]
    m = metrics(scored, 'command')
    m['cutoff'] = cutoff
    n = len(rows) - m['rejected']
    m['accepted_accuracy'] = m['correct'] / n if n else None
    m['overall_accuracy'] = m['correct'] / len(rows)
    return m


def crossfit(rows):
    # Predeclared equal penalty for two rejects and one error. Ties prefer coverage.
    def cost(t):
        item = score(rows, t)
        return (item['n'] - item['correct'] - 0.5 * item['rejected'], item['rejected'], t)
    return min((0., .4, .5, .6, .7, .8, .9), key=cost)


def compare(rows):
    if set(r['run'] for r in rows) != {7, 8}:
        raise ValueError('validation only')
    folded = []
    thresholds = {}
    for k in (7, 8):
        other = [r for r in rows if r['run'] != k]
        thresholds[k] = t = crossfit(other)
        folded.extend(dict(r, command=r['prediction'] if r['score'] >= t else 'REJECT')
                      for r in rows if r['run'] == k)
    cv = metrics(folded, 'command')
    cv['cutoff'] = thresholds
    n = cv['n'] - cv['rejected']
    cv['accepted_accuracy'] = cv['correct']/n if n else None
    cv['overall_accuracy'] = cv['correct']/cv['n']
    return dict(raw=score(rows, 0), frozen=score(rows, THRESHOLD), calibrated=cv)


def evaluate(root, subject):
    paths = gdf.discover(root, subject, 'MI')
    seen = set()
    data = {}
    counts = {}
    for run in (*bank.TRAIN, 7, 8):
        verify_record(paths[run], subject, run)
        data[run] = load(paths[run], run, seen)
        counts[run] = Counter(truth(data[run][0]))
        if sum(counts[run].values()) != 18 or len(counts[run]) != 3:
            raise ValueError((run, counts))
    trained = fit({k: data[k] for k in bank.TRAIN})
    report = dict(labels_per_run=counts)
    for name in ('tangent', 'fbcsp'):
        rows = []
        for k in (7, 8):
            batch, bands, features, _ = data[k]
            out = predict(name, trained[name], batch.windows, bands, features)
            for actual, (prediction, p) in zip(truth(batch), out, strict=True):
                rows.append(dict(run=k, actual=actual, prediction=prediction, score=float(p)))
        report[name] = compare(rows)
    return report


if __name__ == '__main__':
    with threadpool_limits(1), mne.use_log_level('ERROR'):
        results = {f'S{i:02}':evaluate(Path(sys.argv[i]), i) for i in (1, 2)}
        with Path(sys.argv[3]).open('x') as f:
            json.dump(results, f, indent=2, allow_nan=False)
