"""Offline cue scoring for Ofner eeg-hand/1 predictions. No Unity or model imports."""

import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
import re
from statistics import mean


ACTIONS = ("OPEN", "CLOSE", "REST")
KEY = ("dataset", "subject", "session", "run", "trial_id")
COMMON = {"schema", "source", *KEY}
PREDICTION = COMMON | {"seq", "time_s", "duration_s", "side", "mode", "action", "score"}
REFERENCE = COMMON | {"cue_time_s", "expected_action"}


def _unique_object(pairs):
    obj = {}
    for field, value in pairs:
        if field in obj:
            raise ValueError(f"duplicate JSON field {field!r}")
        obj[field] = value
    return obj


def read_object(text, location):
    try:
        row = json.loads(text, object_pairs_hook=_unique_object)
    except ValueError as exc:
        raise ValueError(f"{location}: {exc}") from exc
    if not isinstance(row, dict):
        raise ValueError(f"{location}: expected a JSON object")
    return row


def jsonl(path, digests):
    payload = path.read_bytes()
    digests[f"{path.parent.name}/{path.name}"] = hashlib.sha256(payload).hexdigest()
    for n, text in enumerate(payload.decode("utf-8-sig").splitlines(), 1):
        if text.strip():
            location = f"{path}:{n}"
            yield location, read_object(text, location)


def number(value):
    return type(value) in (int, float) and math.isfinite(value)


def _validate(row, source, location):
    fields = PREDICTION if source == "prediction" else REFERENCE
    if fields != row.keys():
        raise ValueError(f"{location}: missing={sorted(fields - row.keys())}, "
                         f"unexpected={sorted(row.keys() - fields)}")
    if row["schema"] != "eeg-hand/1" or row["source"] != source:
        raise ValueError(f"{location}: expected eeg-hand/1 source={source}")
    if (row["dataset"] != "Ofner2017" or row["session"] not in ("ME", "MI")
            or type(row["run"]) is not int or row["run"] <= 0
            or any(not isinstance(row[k], str) or not row[k].strip() for k in ("subject", "trial_id"))):
        raise ValueError(f"{location}: invalid trial identity")
    if source == "labels":
        if (row["expected_action"] not in ACTIONS or not number(row["cue_time_s"])
                or row["cue_time_s"] < 0):
            raise ValueError(f"{location}: invalid expected_action or cue_time_s")
        return
    if row["side"] != "R" or row["mode"] != "class" or row["action"] not in ACTIONS:
        raise ValueError(f"{location}: expected right-hand class prediction")
    if (type(row["seq"]) is not int or row["seq"] <= 0
            or not all(number(row[k]) for k in ("time_s", "duration_s", "score"))
            or row["time_s"] < 0 or row["duration_s"] <= 0 or not 0 <= row["score"] <= 1
            or not math.isfinite(row["time_s"] + row["duration_s"])):
        raise ValueError(f"{location}: invalid sequence, time, duration or score")


def load_runs(directory, source, digests):
    rows, seen_runs = {}, set()
    for path in sorted(directory.glob("*.jsonl")):
        previous = None
        for location, row in jsonl(path, digests):
            _validate(row, source, location)
            key = tuple(row[k] for k in KEY)
            if key in rows:
                raise ValueError(f"{location}: duplicate trial {key}")
            if previous is None:
                if row["run"] in seen_runs:
                    raise ValueError(f"{location}: run split across files")
                if re.fullmatch(r"R[0-9]+", path.stem) and int(path.stem[1:]) != row["run"]:
                    raise ValueError(f"{location}: run does not match filename")
                seen_runs.add(row["run"])
            elif row["run"] != previous["run"]:
                raise ValueError(f"{location}: multiple runs in one file")
            elif source == "prediction" and (
                    row["seq"] <= previous["seq"] or row["time_s"] <= previous["time_s"]
                    or row["time_s"] < previous["time_s"] + previous["duration_s"] - 1e-10):
                raise ValueError(f"{location}: unordered or overlapping predictions")
            rows[key] = previous = row
        if previous is None:
            raise ValueError(f"{path}: empty file")
    if not rows:
        raise ValueError(f"{directory}: no {source} JSONL records")
    if len({key[:3] for key in rows}) != 1:
        raise ValueError(f"{directory}: score one dataset, subject and session at a time")
    return rows


def check_keys(predictions, references):
    missing = references.keys() - predictions.keys()
    extra = predictions.keys() - references.keys()
    if missing or extra:
        raise ValueError(f"missing predictions ({len(missing)}): {sorted(missing)[:3]}, "
                         f"missing references ({len(extra)}): {sorted(extra)[:3]}")


def classification(expected, predicted, labels):
    """Rows are cue labels. A missing reference class has undefined recall."""
    matrix = [[0 for _ in labels] for _ in labels]
    for truth, decision in zip(expected, predicted, strict=True):
        matrix[labels.index(truth)][labels.index(decision)] += 1
    support = [sum(row) for row in matrix]
    totals = list(map(sum, zip(*matrix)))
    hits = [row[i] for i, row in enumerate(matrix)]
    recall = [h / n if n else None for h, n in zip(hits, support)]
    f1 = [2 * h / (n + p) if n + p else 0.0 for h, n, p in zip(hits, support, totals)]
    rest = next(i for i, label in enumerate(labels) if label.upper() == "REST")
    return {
        "n": sum(support), "correct": sum(hits), "accuracy": sum(hits) / sum(support),
        "classes": list(labels), "confusion": matrix, "support": dict(zip(labels, support)),
        "predicted_counts": dict(zip(labels, totals)), "recall": dict(zip(labels, recall)),
        "f1": dict(zip(labels, f1)), "macro_f1": mean(f1),
        "balanced_accuracy": mean(r for r in recall if r is not None),
        "rest_false_activations": support[rest] - hits[rest],
        "rest_false_activation_rate": ((support[rest] - hits[rest]) / support[rest]
                                       if support[rest] else None),
    }


def _manifest(directory, name, digests):
    path = directory / name
    if not path.exists():
        return None
    payload = path.read_bytes()
    digests[name] = hashlib.sha256(payload).hexdigest()
    return read_object(payload.decode("utf-8-sig"), path)


def _check_split(split, keys, meta):
    group = split.get("evaluation_group", "test")
    if group not in ("val", "test"):
        raise ValueError("split.json: evaluation_group must be val or test")
    runs = split.get(group)
    if (not isinstance(runs, list) or any(type(r) is not int for r in runs)
            or len(runs) != len(set(runs)) or set(runs) != {k[3] for k in keys}):
        raise ValueError(f"split.json: {group} runs do not match scored runs")
    assigned = set()
    for name in ("train", "val", "test"):
        group_runs = split.get(name, [])
        if (not isinstance(group_runs, list) or any(type(r) is not int or r <= 0 for r in group_runs)
                or len(group_runs) != len(set(group_runs)) or assigned.intersection(group_runs)):
            raise ValueError(f"split.json: overlapping or invalid {name} runs")
        assigned.update(group_runs)
    if meta is not None and "fit_runs" in meta:
        fitted = meta["fit_runs"]
        if (not isinstance(fitted, list) or any(type(r) is not int for r in fitted)
                or sorted(fitted) != sorted(split.get("train", []))):
            raise ValueError("model_meta.json: fit_runs differ from declared training runs")
    if "trials" in split:
        trials = split["trials"]
        for run in runs:
            ids = trials.get(str(run)) if isinstance(trials, dict) else None
            if (not isinstance(ids, list) or not all(isinstance(i, str) for i in ids)
                    or sorted(ids) != sorted(k[4] for k in keys if k[3] == run)):
                raise ValueError(f"split.json: trial list mismatch for R{run:02d}")


def write_csv(path, fields, rows):
    with path.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(fields)
        writer.writerows(rows)


def write_json(path, report):
    path.write_text(json.dumps(report, indent=2, allow_nan=False) + "\n", encoding="utf-8")


def score(pred, truth, out):
    digests = {}
    predictions = load_runs(pred, "prediction", digests)
    references = load_runs(truth, "labels", digests)
    check_keys(predictions, references)
    keys = sorted(predictions, key=lambda k: (k[3], predictions[k]["seq"]))
    identity = dict(zip(KEY[:3], keys[0][:3]))
    split = _manifest(pred.parent, "split.json", digests)
    meta = _manifest(pred.parent, "model_meta.json", digests)
    for name, manifest in (("split.json", split), ("model_meta.json", meta)):
        if manifest is not None and any(manifest.get(k, v) != v for k, v in identity.items()):
            raise ValueError(f"{name}: dataset, subject or session mismatch")
    if split is not None:
        _check_split(split, keys, meta)
    majority = meta.get("majority_action") if meta is not None else None
    if meta is not None and majority not in ACTIONS:
        raise ValueError("model_meta.json: missing or invalid training majority_action")
    if meta is not None and "training_counts" in meta:
        counts = meta["training_counts"]
        if (not isinstance(counts, dict) or counts.keys() != set(ACTIONS)
                or any(type(n) is not int or n <= 0 for n in counts.values())
                or counts[majority] != max(counts.values())):
            raise ValueError("model_meta.json: invalid training counts or majority mismatch")
    for key in keys:
        if predictions[key]["time_s"] + 1e-9 < references[key]["cue_time_s"] + 2.5:
            raise ValueError(f"{key}: prediction precedes the end of the EEG window")

    def summarize(group):
        expected = [references[k]["expected_action"] for k in group]
        result = classification(expected, [predictions[k]["action"] for k in group], ACTIONS)
        result["majority_baseline"] = None if majority is None else {
            "action": majority, **classification(expected, [majority] * len(group), ACTIONS)
        }
        return result

    report = {
        **identity, **summarize(keys),
        "evaluation_group": split.get("evaluation_group", "test") if split else None,
        "reference": "task cues", "rejection_enabled": False,
        "aggregation": "Balanced accuracy averages supported classes. Macro F1 uses all classes with zero for undefined F1.",
        "by_run": {f"R{r:02d}": summarize([k for k in keys if k[3] == r])
                   for r in sorted({k[3] for k in keys})},
        "sha256": digests,
    }
    errors = []
    for k in keys:
        p, t = predictions[k], references[k]
        if p["action"] != t["expected_action"]:
            errors.append((*k, p["seq"], t["cue_time_s"], p["time_s"],
                           t["expected_action"], p["action"], p["score"]))
    out.mkdir(parents=True, exist_ok=True)
    write_csv(out / "errors.csv", (*KEY, "seq", "cue_time_s", "time_s",
                                   "expected_action", "action", "score"), errors)
    write_csv(out / "confusion.csv", ("expected/predicted", *ACTIONS),
              ((label, *row) for label, row in zip(ACTIONS, report["confusion"])))
    write_json(out / "metrics.json", report)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("pred", "truth", "out"):
        parser.add_argument("--" + name, type=Path, required=True)
    args = parser.parse_args()
    try:
        report = score(args.pred, args.truth, args.out)
    except (OSError, ValueError, OverflowError) as exc:
        parser.error(str(exc))
    print(f"{report['correct']}/{report['n']} correct, "
          f"balanced accuracy {report['balanced_accuracy']:.4f}, "
          f"macro F1 {report['macro_f1']:.4f} -> {args.out}")
    if report["majority_baseline"] is None:
        print("Training majority unavailable (model_meta.json missing).")


if __name__ == "__main__":
    main()
