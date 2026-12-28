"""Training-run model selection for S02 MI, followed by one exploratory R07/08 comparison."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import sys

import mne
from mne.decoding import CSP
import numpy as np
from scipy.signal import welch
import sklearn
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ofner
from ofner_gdf import EEG, FS, read_run
from mi_experiment import IDENTITY, LABELS, TRAIN, VALIDATION, source_paths
from score import classification


CENTRAL = "FC5 FC3 FC1 FCz FC2 FC4 FC6 C5 C3 C1 Cz C2 C4 C6 CP5 CP3 CP1 CPz CP2 CP4 CP6".split()
INDEX = [EEG.index(ch) for ch in CENTRAL]
BANDS = ((8, 13), (13, 20), (20, 30))
CANDIDATES = {
    "hierarchy": "Two binary CSP(6) + standardized shrinkage LDA classifiers. "
                 "Equal priors, REST vs movement, then CLOSE vs OPEN on movement trials.",
    "tangent": "Centered trace-normalized covariance on 21 central channels, 1% identity shrinkage. "
               "Whiten at the training log-Euclidean mean, take symmetric matrix log and vectorize.",
    "power": "Log Welch powers of 61 channels. Hann, 512 samples, half overlap, 8–13/13–20/20–30 Hz.",
}
M1 = "M1"
PROTOCOL = {
    **IDENTITY, "train": TRAIN, "validation": VALIDATION, "seed": 42, "classes": LABELS,
    "preprocessing": "M1 per-run 61-channel CAR, causal order-4 Butterworth SOS 8–30 Hz, [0.5,2.5) s",
    "baseline": "Original M1 fit and infer, included as a comparator only.",
    "candidates": CANDIDATES, "central": CENTRAL, "power_bands_hz": BANDS,
    "tangent_and_power": "StandardScaler plus balanced L2 logistic regression, C=0.1, max_iter=1000.",
    "selection": "Leave one training run out. Rank candidates by pooled out-of-fold balanced accuracy, "
                 "macro F1, CLOSE recall, lower REST false activation rate, then declaration order.",
    "interpretation": "Exploratory S02 MI validation. R07/08 were previously inspected. "
                      "R09/10 are outside the experiment. No independent generalization claim.",
    "scores": "Uncalibrated class scores. A movement score is gate score times conditional class score.",
    "versions": dict(numpy=np.__version__, sklearn=sklearn.__version__, mne=mne.__version__),
    "attribution": ofner.ATTRIBUTION,
}


def read_group(directory, runs, seen_hashes):
    paths = source_paths(directory)
    data, sources = {}, []
    for run in runs:
        if run not in paths:
            raise ValueError(f"R{run:02} is outside this experiment")
        audit = {}
        data[run] = read_run(paths[run], run, audit, True)
        if audit["sha256"] in seen_hashes:
            raise ValueError("Identical GDF contents under different run numbers")
        seen_hashes.add(audit["sha256"])
        sources.append({k: audit[k] for k in ("run", "file", "sha256", "accepted", "windows", "exclusions")})
    return data, sources


def folds():
    for held in TRAIN:
        yield tuple(n for n in TRAIN if n != held), held


def powers(x):
    freq, spectrum = welch(x, fs=FS, window="hann", nperseg=FS, noverlap=FS // 2, axis=-1)
    power = np.concatenate([spectrum[..., (freq >= lo) & (freq < hi)].sum(axis=-1)
                            for lo, hi in BANDS], axis=1)
    return np.log(np.maximum(power, np.finfo(float).tiny))


def covariances(x):
    centered = x[:, INDEX, :]
    centered = centered - centered.mean(axis=2, keepdims=True)
    cov = centered @ centered.transpose(0, 2, 1)
    trace = np.trace(cov, axis1=1, axis2=2)
    if not np.isfinite(trace).all() or np.any(trace <= 0):
        raise ValueError("Invalid central-channel covariance")
    return 0.99 * cov / trace[:, None, None] + 0.01 * np.eye(len(INDEX)) / len(INDEX)


def spectral(matrix, function):
    values, axes = np.linalg.eigh(matrix)
    return (axes * function(values)[..., None, :]) @ axes.swapaxes(-1, -2)


def tangent_features(cov, whitening):
    tangent = spectral(whitening @ cov @ whitening.T, np.log)
    i, j = np.triu_indices(len(INDEX))
    return tangent[:, i, j] * np.where(i == j, 1, np.sqrt(2))


def binary_model():
    return make_pipeline(CSP(n_components=6, reg="ledoit_wolf", log=True, norm_trace=False),
                         StandardScaler(), LinearDiscriminantAnalysis(
                             solver="lsqr", shrinkage="auto", priors=[0.5, 0.5]))


def fit_model(name, data, runs, *, features_by_run=None):
    if not runs or not set(runs).issubset(TRAIN) or len(set(runs)) != len(runs):
        raise ValueError("Only unique R01–06 runs may be used for fitting")
    if name == M1:
        return name, ofner.fit(data, runs)[0], None
    y = np.array([t.action for n in runs for t in data[n].trials])
    if set(y) != set(LABELS):
        raise ValueError("Training requires all three classes")
    if name == "hierarchy":
        x = np.concatenate([data[n].windows for n in runs])
        moving = y != "REST"
        with mne.use_log_level("ERROR"):
            gate = binary_model().fit(x, moving.astype(int))
            action = binary_model().fit(x[moving], (y[moving] == "CLOSE").astype(int))
        return name, gate, action
    if name not in ("tangent", "power"):
        raise ValueError(f"Unknown candidate {name}")
    # Only cache stateless operations on individual trials. Fit whitening,
    # normalization and classifiers separately inside every training fold.
    transform = covariances if name == "tangent" else powers
    if features_by_run is None:
        features = transform(np.concatenate([data[n].windows for n in runs]))
    else:
        blocks = []
        for n in runs:
            key = (name, n)
            if key not in features_by_run:
                features_by_run[key] = transform(data[n].windows)
            blocks.append(features_by_run[key])
        features = np.concatenate(blocks)
    whitening = None
    if name == "tangent":
        cov = features
        whitening = spectral(-0.5 * spectral(cov, np.log).mean(axis=0), np.exp)
        features = tangent_features(cov, whitening)
    classifier = make_pipeline(StandardScaler(), LogisticRegression(
        C=0.1, class_weight="balanced", max_iter=1000, random_state=42))
    classifier.fit(features, y)
    return name, classifier, whitening


def predict(fitted, windows):
    """The only inference argument other than the frozen model is the M1 EEG tensor."""
    name, model, auxiliary = fitted
    if name == M1:
        return ofner.infer(model, windows)[0]
    if name == "hierarchy":
        movement = model.predict_proba(windows)[:, list(model.classes_).index(1)]
        close = auxiliary.predict_proba(windows)[:, list(auxiliary.classes_).index(1)]
        return [("REST", float(1 - m)) if m <= 0.5 else
                ("CLOSE", float(m * c)) if c > 0.5 else ("OPEN", float(m * (1 - c)))
                for m, c in zip(movement, close, strict=True)]
    features = powers(windows) if name == "power" else tangent_features(covariances(windows), auxiliary)
    scores = model.predict_proba(features)
    return [(str(model.classes_[j]), float(p[j])) for j, p in zip(scores.argmax(axis=1), scores, strict=True)]


def measure(run, batch, models):
    decisions = {name: predict(fitted, batch.windows) for name, fitted in models.items()}
    rows = []
    for i, trial in enumerate(batch.trials):
        row = dict(run=run, trial_id=trial.trial_id, cue=trial.action,
                   cue_s=trial.sample / FS, available_s=trial.sample / FS + 2.5)
        for name, pairs in decisions.items():
            row[name], row[name + "_score"] = pairs[i]
        rows.append(row)
    return rows


def summarize(rows, names, runs):
    output = {}
    for run in (None, *runs):
        subset = [r for r in rows if run is None or r["run"] == run]
        expected = [r["cue"] for r in subset]
        if set(expected) != set(LABELS):
            raise ValueError("Every evaluated group must include all three cues")
        output["pooled" if run is None else f"R{run:02}"] = {
            name: classification(expected, [r[name] for r in subset], LABELS) for name in names}
    return output


def select(pooled):
    def rank(name):
        m = pooled[name]
        return (m["balanced_accuracy"], m["macro_f1"], m["recall"]["CLOSE"],
                -m["rest_false_activation_rate"])
    return max(CANDIDATES, key=rank)


def cross_validate(data):
    if set(data) != set(TRAIN):
        raise ValueError("Cross-validation requires exactly R01–06")
    names = (M1, *CANDIDATES)
    rows = []
    features_by_run = {}
    for fit_runs, held in folds():
        models = {name: fit_model(name, data, fit_runs, features_by_run=features_by_run)
                  for name in names}
        rows.extend(measure(held, data[held], models))
        print(f"Held out training run R{held:02}", flush=True)
    metrics = summarize(rows, names, TRAIN)
    return select(metrics["pooled"]), metrics, rows


def refit_selected(selection, directory):
    """Rebuild the frozen choice from the six verified GDFs. Pair with predict(model, windows)."""
    saved = json.loads(Path(selection).read_text(encoding="utf-8"))
    if saved["candidate"] not in CANDIDATES or saved["train"] != list(TRAIN):
        raise ValueError("Unexpected candidate or training split")
    with threadpool_limits(limits=1):
        data, sources = read_group(Path(directory), TRAIN, set())
        if [s["sha256"] for s in sources] != saved["training_hashes"]:
            raise ValueError("Training inputs have changed")
        return fit_model(saved["candidate"], data, TRAIN)


def write_csv(file, rows):
    with file.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)


def describe(group, metrics):
    for name, m in metrics["pooled"].items():
        print(group, name, f"BA={m['balanced_accuracy']:.4f} macroF1={m['macro_f1']:.4f} "
              f"CLOSE={m['recall']['CLOSE']:.4f} RESTfalse={m['rest_false_activation_rate']:.4f}",
              m["confusion"], flush=True)


HOLDOUT = (9, 10)


def with_close_counts(metrics):
    """Keep the original confusion tables and separate rest mistakes from all false closes."""
    for group in metrics.values():
        for m in group.values():
            close, rest, opened = [m["classes"].index(a) for a in ("CLOSE", "REST", "OPEN")]
            matrix = m["confusion"]
            false = matrix[rest][close] + matrix[opened][close]
            negatives = m["support"]["REST"] + m["support"]["OPEN"]
            m.update(rest_as_close=matrix[rest][close], open_as_close=matrix[opened][close],
                     correct_closes=matrix[close][close], false_closes=false,
                     non_close_cues=negatives, false_close_rate=false / negatives)
    return metrics


def frozen_models(directory, selection):
    if selection["candidate"] != "power" or selection["train"] != list(TRAIN):
        raise ValueError("Expected the frozen R01–06 power selection")
    training, train_sources = read_group(directory, TRAIN, set())
    if [s["sha256"] for s in train_sources] != selection["training_hashes"]:
        raise ValueError("Training inputs have changed")
    return {name: fit_model(name, training, TRAIN) for name in (M1, selection["candidate"])}


def evaluate_frozen(directory, out):
    """An explicit follow-up. Never run selection or update production predictions."""
    if any((out / filename).exists() for filename in ("holdout.json", "holdout.csv")):
        raise ValueError("Frozen holdout evidence already exists")
    files = ("protocol.json", "selection.json", "sources.json", "validation.json")
    raw = {f: (out / f).read_bytes() for f in files}
    protocol, selection, sources, validation = [json.loads(raw[f]) for f in files]
    original_sha = protocol.pop("script_sha256")
    if protocol != json.loads(json.dumps(PROTOCOL)):
        raise ValueError("The saved validation protocol or software versions differ")
    if ([s["run"] for s in sources] != list(TRAIN + VALIDATION)
            or [s["sha256"] for s in sources[:len(TRAIN)]] != selection["training_hashes"]):
        raise ValueError("Mismatched frozen run inventory")
    seen = {s["sha256"] for s in sources}
    rows, held_sources = [], []
    np.random.seed(protocol["seed"])
    with threadpool_limits(limits=1):
        models = frozen_models(directory, selection)
        for run in HOLDOUT:
            audit = {}
            batch = read_run(directory / f"motorimagination_subject2_run{run}.gdf", run, audit, True)
            if audit["sha256"] in seen:
                raise ValueError(f"Repeated recording in R{run:02}")
            seen.add(audit["sha256"])
            held_sources.append({k: audit[k] for k in ("run", "file", "sha256", "accepted", "exclusions")})
            rows.extend(measure(run, batch, models))
    results = with_close_counts(summarize(rows, models, HOLDOUT))
    report = dict(**IDENTITY, train=TRAIN, validation_runs=VALIDATION, holdout_runs=HOLDOUT,
                  candidate=selection["candidate"], reference="task cue", production_changed=False,
                  interpretation="R09/10 were excluded from model fitting and selection, but their M1 "
                                 "outcomes were known during development. This is a retrospective "
                                 "comparison and cannot establish an independent gain.",
                  definitions=dict(rest_false_activations="REST to either OPEN or CLOSE",
                                   rest_as_close="REST to CLOSE only",
                                   false_closes="OPEN or REST to CLOSE, denominator all non-CLOSE cues"),
                  source_files=held_sources, original_script_sha256=original_sha,
                  evaluation_script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                  frozen_artifact_hashes={f: hashlib.sha256(payload).hexdigest() for f, payload in raw.items()},
                  validation=with_close_counts(validation), holdout=results)
    write_csv(out / "holdout.csv", rows)
    ofner.write_json(out / "holdout.json", report)
    describe("R07/08", validation)
    describe("R09/10", results)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True, help="S02_MI directory")
    parser.add_argument("--out", type=Path, required=True,
                        help="Empty investigation folder, or an existing frozen selection for evaluation")
    parser.add_argument("--evaluate-frozen", action="store_true",
                        help="Score the frozen R01–06 power model and M1 on R09/10 without reselection")
    args = parser.parse_args(argv)
    out = args.out
    if args.evaluate_frozen:
        return evaluate_frozen(args.data, out)
    if out.exists() and any(out.iterdir()):
        raise ValueError("Use an empty evidence directory")
    np.random.seed(PROTOCOL["seed"])
    ofner.write_json(out / "protocol.json", dict(PROTOCOL, script_sha256=hashlib.sha256(
        Path(__file__).read_bytes()).hexdigest()))
    seen = set()
    with threadpool_limits(limits=1):
        training, train_sources = read_group(args.data, TRAIN, seen)
        choice, cv, rows = cross_validate(training)
        write_csv(out / "training_oof.csv", rows)
        ofner.write_json(out / "training_cv.json", cv)
        describe("CV", cv)
        # Freeze the choice and refit before opening either validation GDF.
        ofner.write_json(out / "selection.json", dict(candidate=choice, train=TRAIN,
                         training_hashes=[s["sha256"] for s in train_sources]))
        fitted = {name: fit_model(name, training, TRAIN) for name in (M1, choice)}
        validation, val_sources = read_group(args.data, VALIDATION, seen)
        ofner.write_json(out / "sources.json", train_sources + val_sources)
        rows = [row for run in VALIDATION for row in measure(run, validation[run], fitted)]
    results = summarize(rows, fitted, VALIDATION)
    ofner.write_json(out / "validation.json", results)
    write_csv(out / "validation.csv", rows)
    describe("R07/08", results)


if __name__ == "__main__":
    main()
