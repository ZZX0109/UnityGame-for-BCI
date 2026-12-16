"""Retrospective S02 comparison. Preserve every M1 REST decision, specialize OPEN vs CLOSE."""
import argparse
from collections import Counter
from pathlib import Path
import sys

import numpy as np
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ofner
from mi_validation import (TRAIN, VALIDATION, HOLDOUT, M1, folds, powers, summarize,
                           describe, with_close_counts, write_csv)
from ofner_gdf import discover, read_run, FS

GATED = "movement_power"


def train(epochs, runs):
    if not runs or len(set(runs)) != len(runs) or not set(runs).issubset(TRAIN):
        raise ValueError("Only unique training runs may be fitted")
    base = ofner.fit(epochs, runs)[0]
    x = np.concatenate([epochs[n].windows for n in runs])
    y = np.asarray([t.action for n in runs for t in epochs[n].trials])
    moving = y != "REST"
    if set(y[moving]) != {"OPEN", "CLOSE"}:
        raise ValueError("Missing movement class")
    specialist = make_pipeline(StandardScaler(), LogisticRegression(
        C=0.1, class_weight="balanced", max_iter=1000, random_state=42))
    specialist.fit(powers(x[moving]), y[moving])
    return base, specialist


def classify(models, windows):
    """Each non-REST score is conditional on movement, not a calibrated three-way probability."""
    base, specialist = models
    original = ofner.infer(base, windows)[0]
    scores = specialist.predict_proba(powers(windows))
    if (len(specialist.classes_) != 2 or set(specialist.classes_) != {"OPEN", "CLOSE"}
            or scores.shape != (len(windows), 2) or not np.isfinite(scores).all()
            or np.any((scores < 0) | (scores > 1))
            or not np.allclose(scores.sum(axis=1), 1., rtol=0, atol=1e-7)):
        raise ValueError("Invalid movement scores or classes")
    gated = [pair if pair[0] == "REST" else (str(specialist.classes_[i]), float(row[i]))
             for pair, row, i in zip(original, scores, scores.argmax(axis=1), strict=True)]
    return original, gated


def assess(models, batch, run, out=None, identity=None):
    original, gated = classify(models, batch.windows)
    rows = []
    for t, a, b in zip(batch.trials, original, gated, strict=True):
        if (a[0] == "REST") != (b[0] == "REST"):
            raise ValueError("Changed M1 rest decision")
        rows.append(dict(run=run, trial_id=t.trial_id, cue=t.action, available_s=t.sample/FS+2.5,
                         M1=a[0], M1_score=a[1], movement_power=b[0], movement_power_score=b[1]))
    if out is not None:
        ofner.export(out, identity, run, batch.trials, gated)
    return rows


def run_comparison(directory, out, session):
    files = discover(directory, 2, session)
    if out.exists() and any(out.iterdir()):
        raise FileExistsError("Choose an empty comparison directory")
    identity = dict(dataset="Ofner2017", subject="S02", session=session)
    ofner.write_json(out/"protocol.json", dict(identity, train=TRAIN, val=VALIDATION, test=HOLDOUT,
        method="M1 REST decision. For movement, balanced binary logistic regression C=0.1 "
               "using the same three Welch bands as the MI power model. No parameter search.",
        scores="REST uses the M1 score. Movement scores are conditional on non-REST.",
        interpretation="Retrospective. The original M1 results were known. No automatic replacement.",
        attribution=ofner.ATTRIBUTION))
    sources, seen, inventory = [], set(), []

    def read(n):
        record = {}
        batch = read_run(files[n], n, record, True)
        if record["sha256"] in seen:
            raise ValueError("Duplicate source recording")
        seen.add(record["sha256"])
        sources.append({k: record[k] for k in ("run", "file", "sha256")})
        inventory.append({k: record[k] for k in ("run", "file", "sha256", "windows", "sampling_hz")})
        return batch

    def save(name, rows, runs):
        metrics = with_close_counts(summarize(rows, (M1, GATED), runs))
        write_csv(out/(name+".csv"), rows)
        ofner.write_json(out/(name+".json"), metrics)
        describe(session+" "+name, metrics)

    epochs = {n: read(n) for n in TRAIN}
    cv = []
    for subset, held in folds():
        cv.extend(assess(train(epochs, subset), epochs[held], held))
    save("training_cv", cv, TRAIN)
    models = train(epochs, TRAIN)
    counts = Counter(t.action for b in epochs.values() for t in b.trials)
    meta = dict(identity, fit_runs=TRAIN, training_counts=dict(counts),
                majority_action=max(ofner.CLASSES, key=counts.get), majority_tie_order=ofner.CLASSES,
                specialist=GATED, seed=42, rest_classifier=M1)
    for group, runs in (("validation", VALIDATION), ("holdout", HOLDOUT)):
        rows = []
        destination = out if group == "holdout" else out/group
        for run in runs:
            epochs[run] = read(run)
            rows.extend(assess(models, epochs[run], run, destination, identity))
        save(group, rows, runs)
    split = ofner.split_manifest(identity, dict(train=TRAIN, val=VALIDATION, test=HOLDOUT), epochs)
    for group, directory in (("val", out/"validation"), ("test", out)):
        ofner.write_json(directory/"split.json", dict(split, evaluation_group=group))
        ofner.write_json(directory/"model_meta.json", meta)
    ofner.write_json(out/"sources.json", sources)
    ofner.write_json(out/"inventory.json", dict(identity, runs=inventory))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--session", choices=("ME", "MI"), required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        run_comparison(args.data, args.out, args.session)
