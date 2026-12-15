"""Independently score S02 ME M3 exports. Read only JSONL and the window manifests."""

import argparse
import math
from pathlib import Path
from statistics import correlation, mean, median
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from grip_score import FINGERS, KEY, check_inventory, unit
from score import jsonl, number, write_json


ID = dict(dataset="Ofner2017", subject="S02", session="ME")
HAND = ("grip", "baseline", "mean", "template")
COMMON = {*KEY, "seq", "duration_s", "source"}
FIELDS = {
    "prediction": COMMON | {"schema", "side", "mode", "values"},
    "estimate": COMMON | {"raw", *HAND},
    "glove": COMMON | {"fingers", "grip_ref", "little_proxy"},
}
STREAMS = {"predictions": "prediction", "reference": "glove", "estimates": "estimate"}


def validate(row, source, run, where):
    if row.keys() != FIELDS[source] or row["source"] != source:
        raise ValueError(f"{where}: unexpected fields or source for {source}")
    if (any(row[k] != v for k, v in ID.items()) or type(row["run"]) is not int
            or row["run"] != run or type(row["seq"]) is not int or row["seq"] < 1
            or not isinstance(row["trial_id"], str) or not row["trial_id"].strip()
            or not number(row["time_s"]) or row["time_s"] < 0 or row["duration_s"] != .125):
        raise ValueError(f"{where}: invalid S02 ME run, trial, sequence or timestamp")
    field = {"prediction": "values", "estimate": "raw", "glove": "fingers"}[source]
    vector = row[field]
    if not isinstance(vector, list) or len(vector) != 5:
        raise ValueError(f"{where}: expected five entries in {field}")
    if source == "prediction":
        if (row["schema"] != "eeg-hand/1" or row["side"] != "R" or row["mode"] != "fingers"
                or not all(unit(v) for v in vector)):
            raise ValueError(f"{where}: invalid right-hand fingers prediction")
    elif source == "estimate":
        if not all(number(x) for x in vector + [row[k] for k in HAND]):
            raise ValueError(f"{where}: nonfinite or missing model estimate")
    else:
        if vector[4] is not None:
            raise ValueError(f"{where}: S02 little-finger proxy cannot enter primary references")
        refs = [v for v in vector if v is not None]
        if not all(unit(v) for v in refs) or (row["little_proxy"] is not None and not unit(row["little_proxy"])):
            raise ValueError(f"{where}: invalid glove reference")
        grip = row["grip_ref"]
        if ((len(refs) < 3 and grip is not None) or
                (len(refs) >= 3 and (not unit(grip) or not math.isclose(
                    grip, median(refs), abs_tol=1e-12, rel_tol=0)))):
            raise ValueError(f"{where}: grip_ref must be the median of at least three primary references")


def load(directory, runs, hashes):
    streams = {}
    for folder, source in STREAMS.items():
        path = directory / folder
        paths = {path / f"R{n:02}.jsonl": n for n in runs}
        if set(path.glob("*.jsonl")) != paths.keys():
            raise ValueError(f"{path}: expected only runs {runs}")
        records = {}
        for file, run in paths.items():
            last = None
            for where, row in jsonl(file, hashes):
                validate(row, source, run, where)
                key = tuple(row[k] for k in KEY)
                if key in records or (last and (row["seq"] <= last["seq"] or
                                                 row["time_s"] < last["time_s"] + last["duration_s"])):
                    raise ValueError(f"{where}: duplicate, unordered or overlapping frame")
                records[key] = last = row
            if last is None:
                raise ValueError(f"{file}: no records")
        streams[source] = records
    check = check_inventory(directory, ID, streams, hashes)
    if not check["verified"] or sorted(check["runs"]) != list(runs):
        raise ValueError(f"{directory}: required M3 inventory or split missing or inconsistent")
    pairs = []
    for key, pred in streams["prediction"].items():
        est, ref = streams["estimate"][key], streams["glove"][key]
        if any(not math.isclose(min(1., max(0., x)), y, rel_tol=0., abs_tol=1e-6)
               for x, y in zip(est["raw"], pred["values"], strict=True)):
            raise ValueError(f"{key}: prediction differs from clipped raw estimate")
        pairs.append((est, ref))
    return pairs, check


def metrics(samples, capacity, centered=False):
    """Each sample is (run/seq, duration, estimate, reference). Count elapsed time once."""
    pred = [p for _, _, p, _ in samples]
    truth = [t for _, _, _, t in samples]
    duration = dict((k, d) for k, d, _, _ in samples)
    variable = len(set(truth)) > 1 and len(set(pred)) > 1
    result = dict(valid_frames=len(duration), valid_duration_s=math.fsum(duration.values()),
                  observations=len(samples), coverage=len(samples) / capacity,
                  mae=mean(abs(p - t) for p, t in zip(pred, truth)) if samples else None,
                  correlation=correlation(pred, truth) if variable else None)
    # Centered deviations are signed, so [0, 1] is not a valid range for them.
    if not centered:
        result["out_of_range_rate"] = mean(not unit(p) for p in pred) if pred else None
    return result


def compare(samples, residuals, capacity):
    # A copied grip estimate has exactly zero within-frame deviation for every digit.
    raw = [(k, d, p, t) for k, d, p, t, _ in samples]
    copy = [(k, d, g, t) for k, d, _, t, g in samples]
    zeros = [(k, d, 0., t) for k, d, _, t in residuals]
    return dict(evaluable=bool(samples), raw=metrics(raw, capacity), copy_grip=metrics(copy, capacity),
                residual=metrics(residuals, capacity, True), copy_residual=metrics(zeros, capacity, True))


def summarize(pairs):
    n = len(pairs)
    sample = {name: [] for name in FINGERS}
    centered = {name: [] for name in FINGERS}
    hand = {name: [] for name in HAND}
    proxy = []
    for e, t in pairs:
        key, dt = (e["run"], e["seq"]), e["duration_s"]
        if t["grip_ref"] is not None:
            for name in HAND:
                hand[name].append((key, dt, e[name], t["grip_ref"]))
        if t["little_proxy"] is not None:
            proxy.append((key, dt, e["raw"][4], t["little_proxy"]))
        mask = [i for i, v in enumerate(t["fingers"]) if v is not None]
        if len(mask) >= 2:
            target_mean = mean(t["fingers"][i] for i in mask)
            pred_mean = mean(e["raw"][i] for i in mask)
        for i in mask:
            name, p, y = FINGERS[i], e["raw"][i], t["fingers"][i]
            sample[name].append((key, dt, p, y, e["grip"]))
            if len(mask) >= 2:
                centered[name].append((key, dt, p - pred_mean, y - target_mean))

    return dict(
        frames=n,
        hand={k: metrics(v, n) for k, v in hand.items()},
        fingers={name: compare(sample[name], centered[name], n) for name in FINGERS},
        main=compare([v for name in FINGERS[:4] for v in sample[name]],
                     [v for name in FINGERS[:4] for v in centered[name]], n * 4),
        little_proxy=metrics(proxy, n))


def score(root):
    result = dict(ID, method="Unclipped predictions. Locked original timestamps. No lag search.",
                  main_definition="Pooled available thumb through ring observations. Duration counts unique frames.",
                  residual_definition="Subtract each vector's mean over the same available primary digits, minimum two.",
                  proxy_definition="Conditional little-finger diagnostic only. Excluded from all primary metrics.")
    for name, directory, runs in (("validation", root / "validation", (7, 8)), ("test", root, (9, 10))):
        hashes = {}
        pairs, check = load(directory, runs, hashes)
        result[name] = dict(
            inventory_check=check, sha256=hashes, pooled=summarize(pairs),
            by_run={f"R{n:02}": summarize([pair for pair in pairs if pair[0]["run"] == n]) for n in runs})
    write_json(root / "scores.json", result)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    args = parser.parse_args()
    try:
        report = score(args.root)
    except (ValueError, OverflowError, OSError) as exc:
        parser.error(str(exc))
    for group in ("validation", "test"):
        main = report[group]["pooled"]["main"]
        print(group, "MAE", {k: main[k]["mae"] for k in ("raw", "copy_grip", "residual", "copy_residual")})
