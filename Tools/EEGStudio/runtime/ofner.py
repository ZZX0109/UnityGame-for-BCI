"""Offline right-hand cue classification for BNCI 001-2017, one subject/session per invocation."""
import argparse
from collections import Counter
import csv
from pathlib import Path
import json
import platform
import sys
import time

import mne
from mne.decoding import CSP
import numpy as np
import scipy
import sklearn
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

# Also support running this file with isolated Python (-I).
sys.path.insert(0, str(Path(__file__).resolve().parent))
from ofner_gdf import ACTIONS, DESCRIPTION, EEG, FS, discover, read_run

CLASSES = tuple(ACTIONS.values())
ATTRIBUTION = {
    "authors": "P. Ofner, A. Schwarz, J. Pereira, G. R. Müller-Putz (2017)",
    "data": "https://doi.org/10.5281/zenodo.834976",
    "description": DESCRIPTION,
    "license": "CC BY 4.0 https://creativecommons.org/licenses/by/4.0/",
    "changes": "Selected right-hand cues and EEG, filtered, epoched and classified.",
}


def write_json(path, obj):
    path.parent.mkdir(exist_ok=True, parents=True)
    path.write_text(json.dumps(obj, indent=2, allow_nan=False) + "\n", encoding="utf-8")


def write_rows(path, rows):
    path.parent.mkdir(exist_ok=True, parents=True)
    path.write_text("".join(json.dumps(r, allow_nan=False) + "\n" for r in rows), encoding="utf-8")


def write_auxiliary_quality(out, audits):
    """Aggregate only auxiliary quality checks, never trial targets or model features."""
    with (out / "auxiliary_quality.csv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(["index", "name", "group", "sampling_hz", "n_samples", "nonfinite",
                         "nonfinite_at_start", "nonfinite_interior", "nonfinite_at_end",
                         "flat_runs", "empty_runs", "min", "max", "max_run_fraction_at_0_or_1",
                         "max_run_fraction_outside_0_1", "max_run_fraction_at_observed_extrema"])
        for group in zip(*(run["channels"][64:] for run in audits), strict=True):
            def stat(key, operation=max):
                values = [c[key] for c in group if key in c]
                return operation(values) if values else ""
            names = sorted({c["name"] for c in group})
            totals = [stat(k, sum) for k in ("samples", "nonfinite_samples", "invalid_leading",
                                            "invalid_interior", "invalid_trailing")]
            flags = [sum(flag in c["flags"] for c in group) for flag in ("constant", "empty")]
            writer.writerow([group[0]["index"], " / ".join(names), group[0]["group"],
                             group[0]["sampling_hz"], *totals, *flags, stat("minimum", min),
                             stat("maximum"), stat("at_zero_or_one_fraction"),
                             stat("outside_zero_one_fraction"), stat("observed_extrema_fraction")])


def parse_runs(arg):
    try:
        runs = sorted(int(n) for n in arg.split(","))
    except ValueError as exc:
        raise argparse.ArgumentTypeError("Supply comma-separated run numbers") from exc
    if not runs or any(not 1 <= n <= 10 for n in runs):
        raise argparse.ArgumentTypeError("Run numbers must be in 1..10")
    return runs


def check_split(groups, files):
    runs = [r for group in groups.values() for r in group]
    if len(set(runs)) != len(runs):
        raise ValueError("Duplicate or overlapping train/val/test runs")
    missing = sorted(set(runs) - set(files))
    if missing:
        raise ValueError(f"Missing requested runs {missing}")
    return sorted(runs)


def split_manifest(identity, groups, epochs):
    seen, trials = set(), {}
    for runs in groups.values():
        for n in runs:
            trials[str(n)] = []
            for t in epochs[n].trials:
                key = (identity["subject"], identity["session"], n, t.trial_id)
                if key in seen:
                    raise ValueError(f"Duplicate trial key {key}")
                seen.add(key)
                trials[str(n)].append(t.trial_id)
    return {**identity, **groups, "trials": trials}


def fit(epochs, train):
    # Same CSP / shrinkage LDA settings as Tools/eeg_decode.py, with explicit
    # standardization of log powers fitted only on the training runs.
    x = np.concatenate([epochs[r].windows for r in train])
    y = np.array([CLASSES.index(t.action) for r in train for t in epochs[r].trials])
    counts = np.bincount(y, minlength=len(CLASSES))
    if not counts.all():
        raise ValueError("Training windows must include CLOSE, OPEN and REST")
    model = make_pipeline(
        CSP(n_components=6, reg="ledoit_wolf", log=True, norm_trace=False),
        StandardScaler(),
        LinearDiscriminantAnalysis(solver="lsqr", shrinkage="auto", priors=[1 / 3] * 3),
    )
    with mne.use_log_level("ERROR"):
        model.fit(x, y)
    return model, counts


def infer(model, windows):
    """Only the EEG tensor is passed to the classifier. No trial metadata."""
    started = time.perf_counter()
    scores = model.predict_proba(windows)
    seconds = time.perf_counter() - started
    if not np.isfinite(scores).all() or not ((scores >= 0) & (scores <= 1)).all():
        raise ValueError("Invalid class scores")
    best = scores.argmax(axis=1)
    decisions = [(CLASSES[model.classes_[j]], float(row[j]))
                 for j, row in zip(best, scores, strict=True)]
    return decisions, seconds


def export(out, identity, run, trials, decisions):
    predictions, reference = [], []
    for seq, (trial, (action, score)) in enumerate(zip(trials, decisions, strict=True), 1):
        common = dict(identity, schema="eeg-hand/1", run=run, trial_id=trial.trial_id)
        cue_s = trial.sample / FS
        predictions.append(dict(common, source="prediction", mode="class", side="R",
                                seq=seq, time_s=cue_s + 2.5, duration_s=0.5,
                                action=action, score=score))
        reference.append(dict(common, source="labels", cue_time_s=cue_s, expected_action=trial.action))
    write_rows(out / "predictions" / f"R{run:02}.jsonl", predictions)
    write_rows(out / "reference" / f"R{run:02}.jsonl", reference)


def decode(out, identity, groups, epochs, seed):
    manifest = split_manifest(identity, groups, epochs)
    np.random.seed(seed)
    model, counts = fit(epochs, groups["train"])
    meta = dict(identity, seed=seed, training_counts=dict(zip(CLASSES, counts.tolist())),
                majority_action=CLASSES[counts.argmax()], majority_tie_order=CLASSES,
                fit_runs=groups["train"], labels={name: i for i, name in enumerate(CLASSES)},
                probability_column_actions=[CLASSES[i] for i in model.classes_],
                features="CAR, causal Butterworth order 4 8-30 Hz per run, log CSP(6) Ledoit-Wolf, StandardScaler",
                model="LDA lsqr, automatic shrinkage, uniform priors", rejection=False,
                score="uncalibrated predicted class score", target="task cue", channels=EEG,
                window_s=[0.5, 2.5], sampling_hz=FS, display_duration_s=0.5, attribution=ATTRIBUTION)
    for group, directory in (("val", out / "validation"), ("test", out)):
        timings = {}
        for run in groups[group]:
            batch = epochs[run]
            decisions, seconds = infer(model, batch.windows)
            export(directory, identity, run, batch.trials, decisions)
            timings[run] = dict(batch_s=seconds, trials=len(decisions))
            print(f"{group} R{run:02}: {len(decisions)} predictions in {seconds:.4f} s")
        write_json(directory / "split.json", dict(manifest, evaluation_group=group))
        write_json(directory / "model_meta.json", dict(meta, inference=timings))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    inspect_cmd = commands.add_parser("inspect")
    decode_cmd = commands.add_parser("decode")
    for cmd in (inspect_cmd, decode_cmd):
        cmd.add_argument("--data", type=Path, required=True)
        cmd.add_argument("--subject", type=int, choices=range(1, 16), default=2)
        cmd.add_argument("--session", choices=("ME", "MI"), required=True)
        cmd.add_argument("--out", type=Path, required=True)
    decode_cmd.add_argument("--train", type=parse_runs, default="1,2,3,4,5,6")
    decode_cmd.add_argument("--val", type=parse_runs, default="7,8")
    decode_cmd.add_argument("--test", type=parse_runs, default="9,10")
    decode_cmd.add_argument("--seed", type=int, default=42)
    args = parser.parse_args(argv)
    out = args.out
    identity = dict(dataset="Ofner2017", subject=f"S{args.subject:02}", session=args.session)
    for filename in ("inventory.json", "model_meta.json"):
        if (out / filename).exists():
            old = json.loads((out / filename).read_text(encoding="utf-8"))
            if any(old.get(k) != v for k, v in identity.items()):
                raise ValueError(f"{out} belongs to another dataset, subject or session")
    files = discover(args.data, args.subject, args.session)
    decoding = args.command == "decode"
    if decoding:
        groups = dict(train=args.train, val=args.val, test=args.test)
        runs = check_split(groups, files)
        for group, directory in (("test", out), ("val", out / "validation")):
            expected = {f"R{n:02}.jsonl" for n in groups[group]}
            for folder in ("predictions", "reference"):
                if any(p.name not in expected for p in (directory / folder).glob("*.jsonl")):
                    raise ValueError(f"Unexpected existing {folder} in {directory}. Use a fresh output directory")
    else:
        runs = list(files)
    audits, epochs, failures = [], {}, []
    versions = dict(python=platform.python_version(), mne=mne.__version__, numpy=np.__version__,
                    scipy=scipy.__version__, sklearn=sklearn.__version__)
    inventory = dict(identity, attribution=ATTRIBUTION, versions=versions, event_map=ACTIONS,
                     missing_runs=sorted(set(range(1, 11)) - set(files)),
                     inspected_runs=runs, runs=audits)
    for run in runs:
        audit = {}
        audits.append(audit)
        try:
            epochs[run] = read_run(files[run], run, audit, decoding)
            print(f"R{run:02} accepted", audit["accepted"], flush=True)
        except Exception as exc:
            audit["error"] = f"{type(exc).__name__}: {exc}"
            failures.append(f"R{run:02}: {audit['error']}")
    for kind in ("selected", "accepted"):
        inventory[kind] = dict(sum((Counter(a.get(kind, {})) for a in audits), Counter()))
    inventory["cue_deficit_vs_full_session"] = {
        name: max(0, 60 - inventory["selected"].get(name, 0)) for name in CLASSES
    }
    write_json(out / "inventory.json", inventory)
    if failures:
        raise ValueError("\n".join(failures))
    write_auxiliary_quality(out, audits)
    if decoding:
        hashes = [a["sha256"] for a in audits]
        if len(set(hashes)) != len(hashes):
            raise ValueError("Identical GDF bytes under different run numbers")
        decode(out, identity, groups, epochs, args.seed)
    print(out, inventory["accepted"])


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError) as error:
        sys.exit(f"ofner: {error}")
