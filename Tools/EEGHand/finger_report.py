"""Build an offline Chinese M3 review from S02 ME traces and retrospective MI/ME audits."""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
from statistics import correlation, fmean, mean
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from finger_score import STREAMS, validate


def number(value):
    return type(value) in (int, float) and math.isfinite(value)


def read_rows(path, run):
    records = {}
    end = -1
    seq = 0
    for line, text in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
        if not text.strip():
            continue
        row = json.loads(text)
        validate(row, STREAMS[path.parent.name], run, f"{path}:{line}")
        trial, t, duration = row["trial_id"], row["time_s"], row["duration_s"]
        if row["seq"] != seq + 1 or t < end:
            raise ValueError(f"{path}:{line} non-consecutive or overlapping frames")
        seq, end = row["seq"], t + duration
        records[(run, trial, seq, t)] = row
    return records


def pair_run(root, run):
    estimates = read_rows(root / "estimates" / f"R{run:02}.jsonl", run)
    references = read_rows(root / "reference" / f"R{run:02}.jsonl", run)
    if not estimates or estimates.keys() != references.keys():
        raise ValueError(f"R{run:02} missing or unmatched frames")
    trials = {}
    for key, est in estimates.items():
        _, trial, seq, t = key
        ref = references[key]
        raw, fingers = est["raw"], ref["fingers"]
        group = trials.setdefault(trial, [])
        if group and abs(t - group[-1]["t"] - 0.125) > 1e-9:
            raise ValueError(f"{key} discontinuous prediction clock")
        group.append(dict(seq=seq, t=t, raw=raw, copy=est["grip"], baseline=est["baseline"],
                          fingers=fingers, proxy=ref["little_proxy"], grip_ref=ref["grip_ref"]))
    if len(trials) != 18 or any(len(group) != 24 for group in trials.values()):
        raise ValueError(f"R{run:02} expected 18 complete trials of 24 scheduled frames")
    return [dict(run=run, id=k, frames=v) for k, v in trials.items()]


def pose(values):
    if not isinstance(values, list) or len(values) != 20 or not all(number(x) for x in values):
        raise ValueError("Invalid 20-channel Unity pose")
    return values


def unity_run(root, run, trials):
    name = f"R{run:02}"
    directory = root / "Unity" / f"ME-{name}"
    path = root / "ME" / "predictions" / f"{name}.jsonl"
    predictions = read_rows(path, run)
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    session = json.loads((directory / "session.json").read_text(encoding="utf-8-sig"))
    audit = json.loads((directory / "replay.json").read_text(encoding="utf-8-sig"))
    frames = [(t["id"], slot, r) for t in trials if t["run"] == run for slot, r in enumerate(t["frames"])]
    identity = dict(dataset="Ofner2017", subject="S02", session="ME", run=name)
    for info in (session, audit):
        if (any(info[k] != v for k, v in identity.items()) or info["sha256"] != digest
                or any(info[k] != len(frames) for k in ("available", "received", "submitted", "applied"))
                or info["skipped"] or info["rejected"] or info["restored"] is not True):
            raise ValueError(f"{name}: Unity source hash, session or counts mismatch")
    if (session["mode"] != "fingers" or session["side"] != "R" or session["file"] != path.name
            or audit["complete"] is not True or audit["audited"] != len(frames)
            or audit["revision"] != session["revision"] or len(predictions) != len(frames)):
        raise ValueError(f"{name}: incomplete Unity replay")
    opened, closed = pose(session["open20"]), pose(session["fist20"])
    delta = [b - a if i % 4 != 3 else 0 for i, (a, b) in enumerate(zip(opened, closed))]
    flexion = [range(i, i + 3) for i in range(0, 20, 4)]
    norms = [sum(delta[j] ** 2 for j in group) for group in flexion]
    if min(norms) <= 1e-12:
        raise ValueError(f"{name}: undefined open-to-fist direction")
    differences = []
    with (directory / "replay.csv").open(encoding="utf-8-sig", newline="") as stream:
        for (trial, slot, frame), row, p in zip(frames, csv.DictReader(stream), predictions.values(), strict=True):
            expected = [min(1, max(0, x)) for x in frame["raw"]]
            if (any(row[k] != v for k, v in identity.items()) or row["action"] != "FINGERS"
                    or row["status"] != "applied" or int(row["observed_steps"]) < 1 or int(row["slot"]) != slot
                    or not (row["trial_id"] == p["trial_id"] == trial and int(row["seq"]) == p["seq"] == frame["seq"]
                            and float(row["time_s"]) == p["time_s"] == frame["t"] and float(row["duration_s"]) == .125)
                    or json.loads(row["fingers"]) != p["values"]
                    or not all(abs(v-w) <= 1e-6 for v, w in zip(p["values"], expected, strict=True))):
                raise ValueError(f"{name} {trial} slot {slot}: mismatched replay frame")
            requested, final = pose(json.loads(row["requested20"])), pose(json.loads(row["final20"]))
            difference = max(abs(a-b) for a, b in zip(requested, final))
            target = [x + delta[j] * p["values"][j//4] for j, x in enumerate(opened)]
            if (max(abs(x-y) for x, y in zip(requested, target)) > 1e-6
                    or not math.isclose(difference, float(row["final_difference"]), abs_tol=1e-6)):
                raise ValueError(f"{name} {trial} slot {slot}: Unity pose or difference mismatch")
            frame["unity"] = [sum((final[j] - opened[j]) * delta[j] for j in group) / norm
                              for group, norm in zip(flexion, norms)]
            frame["difference"] = difference
            differences.append(difference)
    if (sum(v <= .02 for v in differences) != audit["settled"]
            or not math.isclose(max(differences), audit["max_final_difference"], abs_tol=1e-6)):
        raise ValueError(f"{name}: Unity final errors disagree with replay summary")


def unity_summary(root, trials):
    present = [(root / "Unity" / f"ME-R{run:02}").exists() for run in (9, 10)]
    if not any(present):
        return None
    if not all(present):
        raise ValueError("Unity replay requires both ME-R09 and ME-R10")
    for run in (9, 10):
        unity_run(root, run, trials)
    later = [r for t in trials for r in t["frames"][1:]]
    return dict(first_exceeded=sum(t["frames"][0]["difference"] > .02 for t in trials),
                later_settled=sum(r["difference"] <= .02 for r in later), later=len(later))


def coefficients(x, y):
    if len(x) < 2 or min(x) == max(x) or min(y) == max(y):
        return None
    return correlation(x, y)


def compare(pairs):
    """All three numbers on a row use exactly the same valid reference samples."""
    if not pairs:
        return dict(n=0, mae=None, copy=None, r=None)
    prediction, other, reference = zip(*pairs)
    return dict(n=len(pairs), mae=fmean(abs(x - y) for x, y in zip(prediction, reference)),
                copy=fmean(abs(x - y) for x, y in zip(other, reference)),
                r=coefficients(prediction, reference))


def summary(rows):
    by_digit = [[(row["raw"][i], row["copy"], row["fingers"][i]) for row in rows
                 if row["fingers"][i] is not None] for i in range(4)]
    whole = [(row["copy"], row["baseline"], row["grip_ref"]) for row in rows if row["grip_ref"] is not None]
    # Match finger_score's valid-digit mask. Repeating one grip has zero residual.
    residuals = [[] for _ in range(4)]
    for row in rows:
        observed = [i for i in range(4) if row["fingers"][i] is not None]
        if len(observed) < 2:
            continue
        estimate_center = mean(row["raw"][i] for i in observed)
        reference_center = mean(row["fingers"][i] for i in observed)
        for i in observed:
            residuals[i].append((row["raw"][i] - estimate_center, 0, row["fingers"][i] - reference_center))
    return dict(n=len(rows), fingers=[compare(pairs) for pairs in by_digit],
                four=compare([pair for pairs in by_digit for pair in pairs]), whole=compare(whole),
                residuals=[compare(pairs) for pairs in residuals],
                centered=compare([pair for pairs in residuals for pair in pairs]),
                proxy_n=sum(r["proxy"] is not None for r in rows))


def gate_comparison(root, session):
    path = root / "gate" / session / "holdout.json"
    pooled = json.loads(path.read_text(encoding="utf-8-sig"))["pooled"]
    original, staged = pooled["M1"], pooled["movement_power"]
    for result in (original, staged):
        if (result["n"] != 36 or result["classes"] != ["CLOSE", "OPEN", "REST"]
                or result["support"] != {"CLOSE": 12, "OPEN": 12, "REST": 12}):
            raise ValueError(f"{path}: expected 36 balanced R09/10 trials")
    if ([row[2] for row in original["confusion"]] != [row[2] for row in staged["confusion"]]
            or original["rest_false_activations"] != staged["rest_false_activations"]):
        raise ValueError(f"{path}: expected unchanged REST decisions by cue class")
    return pooled


def payload(root):
    trials = [trial for run in (9, 10) for trial in pair_run(root / "ME", run)]
    rows = [row for trial in trials for row in trial["frames"]]
    mi = json.loads((root / "MI" / "holdout.json").read_text(encoding="utf-8-sig"))
    if (mi["subject"] != "S02" or mi["session"] != "MI" or mi["holdout_runs"] != [9, 10]
            or mi["candidate"] != "power"):
        raise ValueError("Expected frozen S02 MI R09/10 power comparison")
    original = mi["holdout"]["pooled"]
    gate_mi, gate_me = gate_comparison(root, "MI"), gate_comparison(root, "ME")
    if gate_mi["M1"] != original["M1"]:
        raise ValueError("MI comparisons do not share the same M1 results")
    return dict(trials=trials, all=summary(rows), mi=dict(gate_mi, power=original["power"]), me=gate_me,
                unity=unity_summary(root, trials),
                by_run=[summary([r for tr in trials if tr["run"] == n for r in tr["frames"]])
                        for n in (9, 10)])


def build(root):
    root = Path(root)
    data = payload(root)
    encoded = json.dumps(data, ensure_ascii=False, allow_nan=False, separators=(",", ":")).replace("<", r"\u003c")
    template = Path(__file__).with_name("finger_view.html").read_text(encoding="utf-8")
    if template.count("/*DATA*/null") != 1:
        raise ValueError("Invalid review template")
    path = root / "index.html"
    path.write_text(template.replace("/*DATA*/null", encoded), encoding="utf-8")
    print(path, len(data["trials"]), "trials", data["all"]["n"], "frames")
    print(json.dumps(data["all"], ensure_ascii=False))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True, help="M3 folder containing ME, MI and gate")
    build(parser.parse_args().root)
