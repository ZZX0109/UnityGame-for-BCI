"""Score continuous Ofner ME grip samples on their original run timelines."""

import argparse
import hashlib
import math
from pathlib import Path
import re
from statistics import correlation, mean, median
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from score import jsonl, number, read_object, write_csv, write_json


KEY = ("dataset", "subject", "session", "run", "trial_id", "time_s")
COMMON = {*KEY, "seq", "duration_s", "source"}
FIELDS = {
    "prediction": COMMON | {"schema", "side", "mode", "values"},
    "glove": COMMON | {"grip_ref", "valid_fingers", "fingers"},
    "estimate": COMMON | {"raw", "mean", "template"},
}
FINGERS = ("thumb", "index", "middle", "ring", "little")
SERIES = ("raw", "display", "mean", "template")
COLUMNS = (*KEY, "duration_s", "seq", "reference_seq", "estimate_seq", "status",
           "time_bias_s", "valid_fingers", "grip_ref", *SERIES, *FINGERS)


def unit(x):
    return number(x) and 0 <= x <= 1


def validate(row, source, where):
    fields = FIELDS[source]
    if fields != row.keys() or row.get("source") != source:
        raise ValueError(f"{where}: expected source={source}, missing={sorted(fields - row.keys())}, "
                         f"unexpected={sorted(row.keys() - fields)}")
    if (row["dataset"] != "Ofner2017" or row["session"] != "ME"
            or any(not isinstance(row[k], str) or not row[k].strip() for k in ("subject", "trial_id"))
            or any(type(row[k]) is not int or row[k] <= 0 for k in ("run", "seq"))
            or not number(row["time_s"]) or row["time_s"] < 0
            or not number(row["duration_s"]) or row["duration_s"] <= 0
            or not math.isfinite(row["time_s"] + row["duration_s"])):
        raise ValueError(f"{where}: invalid Ofner ME identity, sequence, time or duration")
    if source == "prediction":
        values = row["values"]
        if (row["schema"] != "eeg-hand/1" or row["mode"] != "grip" or row["side"] != "R"
                or not isinstance(values, list) or len(values) != 1 or not unit(values[0])):
            raise ValueError(f"{where}: expected one normalized right-hand grip prediction")
    elif source == "glove":
        fingers = row["fingers"]
        if (not isinstance(fingers, list) or len(fingers) != 5
                or any(x is not None and not unit(x) for x in fingers)
                or type(row["valid_fingers"]) is not int
                or row["valid_fingers"] != sum(x is not None for x in fingers)
                or (row["grip_ref"] is not None and not unit(row["grip_ref"]))):
            raise ValueError(f"{where}: inconsistent glove reference or finger values")
        valid = [x for x in fingers if x is not None]
        if len(valid) < 3:
            if row["grip_ref"] is not None:
                raise ValueError(f"{where}: grip_ref requires at least three valid fingers")
        elif row["grip_ref"] is None or not math.isclose(
                row["grip_ref"], median(valid), rel_tol=0, abs_tol=1e-12):
            raise ValueError(f"{where}: grip_ref differs from the median of valid fingers")
    elif not number(row["raw"]) or not unit(row["mean"]) or not unit(row["template"]):
        raise ValueError(f"{where}: invalid estimate or baseline")


def load(directory, source, digests):
    if not directory.is_dir():
        raise ValueError(f"{directory}: missing {source} directory")
    records, runs = {}, set()
    for path in sorted(directory.glob("*.jsonl")):
        prev = None
        for where, row in jsonl(path, digests):
            validate(row, source, where)
            key = tuple(row[k] for k in KEY)
            if key in records:
                raise ValueError(f"{where}: duplicate {source} frame {key}")
            if prev is None:
                if row["run"] in runs:
                    raise ValueError(f"{where}: multiple files for the same run")
                if re.fullmatch(r"R[0-9]+", path.stem) and int(path.stem[1:]) != row["run"]:
                    raise ValueError(f"{where}: run does not match filename")
                runs.add(row["run"])
            elif row["run"] != prev["run"]:
                raise ValueError(f"{where}: runs mixed within file")
            elif row["seq"] <= prev["seq"]:
                raise ValueError(f"{where}: duplicate or decreasing seq")
            elif (row["time_s"] <= prev["time_s"]
                  or row["time_s"] < prev["time_s"] + prev["duration_s"] - 1e-10):
                raise ValueError(f"{where}: decreasing or overlapping times")
            records[key] = prev = row
        if prev is None:
            raise ValueError(f"{path}: empty file")
    return records


def check_inventory(directory, identity, streams, hashes):
    """Independently reconstruct the M2 schedule for every exported stream."""
    group = "val" if directory.name.casefold() == "validation" else "test"
    root = directory
    if group == "val" and not (directory / "inventory.json").is_file():
        root = directory.parent
    if not (root / "inventory.json").is_file():
        return {"verified": False, "reason": "No inventory.json. Coverage uses observed frames only."}

    def manifest(name):
        path = root / name
        payload = path.read_bytes()
        hashes[name] = hashlib.sha256(payload).hexdigest()
        obj = read_object(payload.decode("utf-8-sig"), path)
        if any(obj.get(k) != v for k, v in identity.items()):
            raise ValueError(f"{path}: dataset, subject or session mismatch")
        return obj

    inventory = manifest("inventory.json")
    split = manifest("split.json")
    assigned = set()
    for name in ("train", "val", "test"):
        runs = split.get(name, [])
        if (not isinstance(runs, list) or any(type(r) is not int or r < 1 for r in runs)
                or len(runs) != len(set(runs)) or assigned.intersection(runs)):
            raise ValueError(f"split.json: invalid or overlapping {name} runs")
        assigned.update(runs)
    expected_runs = split.get(group)
    if not expected_runs or not isinstance(inventory.get("runs"), list):
        raise ValueError(f"Missing {group} runs or inventory.json run list")
    records = {}
    for record in inventory["runs"]:
        run = record.get("run") if isinstance(record, dict) else None
        if type(run) is not int or run in records:
            raise ValueError("inventory.json: duplicate or invalid run")
        records[run] = record
    expected = set()
    for run in expected_runs:
        record = records.get(run, {})
        windows = record.get("windows")
        if (not isinstance(windows, list) or not windows or record.get("sampling_hz") != 512
                or record.get("frames", len(windows)) != len(windows)):
            raise ValueError(f"inventory.json: missing or inconsistent windows for R{run:02}")
        trials = []
        for seq, w in enumerate(windows, 1):
            if (not isinstance(w, dict) or type(w.get("seq")) is not int or w["seq"] != seq
                    or not isinstance(w.get("trial_id"), str) or not w["trial_id"]
                    or type(w.get("stop_sample_exclusive")) is not int or w["stop_sample_exclusive"] < 512):
                raise ValueError(f"inventory.json: invalid R{run:02} window {seq}")
            if not trials or trials[-1] != w["trial_id"]:
                trials.append(w["trial_id"])
            # M2 exports 64 samples per step at 512 Hz. Never infer the duration
            # from predicted timestamps, which can have gaps between trials.
            expected.add((run, w["trial_id"], seq, w["stop_sample_exclusive"] / 512, 64 / 512))
        if "trials" in split and (not isinstance(split["trials"], dict)
                                  or split["trials"].get(str(run)) != trials):
            raise ValueError(f"split.json: R{run:02} trials differ from inventory.json")
    for source, data in streams.items():
        actual = {(r["run"], r["trial_id"], r["seq"], r["time_s"], r["duration_s"])
                  for r in data.values()}
        if actual != expected:
            missing, extra = expected - actual, actual - expected
            raise ValueError(f"{source}: {group} inventory mismatch. Missing {len(missing)} "
                             f"{sorted(missing)[:1]}, unexpected {len(extra)} {sorted(extra)[:1]}")
    return {"verified": True, "group": group, "runs": expected_runs, "expected_frames": len(expected)}


def frames(pred, truth, estimates):
    # Sequence matches only diagnose timestamp skew. Never realign samples for scoring.
    cue_times = {(*k[:-1], r["seq"]): r["time_s"] for k, r in truth.items()}
    for key in sorted(pred.keys() | truth.keys() | estimates.keys(), key=lambda k: (k[3], k[5], k[4])):
        p, t, e = pred.get(key), truth.get(key), estimates.get(key)
        row = dict(zip(KEY, key))
        row.update(duration_s=(p or t or e)["duration_s"])
        if p:
            row.update(seq=p["seq"], display=p["values"][0])
            ref_time = cue_times.get((*key[:-1], p["seq"]))
            if ref_time is not None:
                row["time_bias_s"] = p["time_s"] - ref_time
        if t:
            row.update(reference_seq=t["seq"], valid_fingers=t["valid_fingers"], grip_ref=t["grip_ref"])
            row.update(zip(FINGERS, t["fingers"]))
        if e:
            row.update(estimate_seq=e["seq"], raw=e["raw"], mean=e["mean"], template=e["template"])
        if not p and not t:
            status = "estimate_only"
        elif not p:
            status = "missing_prediction"
        elif not t:
            status = "missing_reference"
        elif p["seq"] != t["seq"] or p["duration_s"] != t["duration_s"]:
            status = "reference_mismatch"
        elif not e:
            status = "missing_estimate"
        elif p["seq"] != e["seq"] or p["duration_s"] != e["duration_s"]:
            status = "estimate_mismatch"
        elif not math.isclose(row["display"], min(1., max(0., e["raw"])), abs_tol=1e-6):
            status = "clipping_mismatch"
        elif t["valid_fingers"] < 3 or t["grip_ref"] is None:
            status = "missing_glove"
        else:
            status = "ok"
        row["status"] = status
        yield row


def performance(rows, series):
    if not rows:
        return {"mae": None, "correlation": None}
    targets = [r["grip_ref"] for r in rows]
    estimates = [r[series] for r in rows]
    variable = len(set(targets)) > 1 and len(set(estimates)) > 1
    return {"mae": mean(abs(a - b) for a, b in zip(targets, estimates)),
            "correlation": correlation(targets, estimates) if variable else None}


def ratio(n, total):
    return n / total if total else None


def summarize(rows):
    counts = {s: sum(r["status"] == s for r in rows) for s in
              ("missing_prediction", "missing_reference", "reference_mismatch", "estimate_only",
               "missing_estimate", "estimate_mismatch", "clipping_mismatch", "missing_glove", "ok")}
    union = len(rows) - counts["estimate_only"]
    unmatched = counts["missing_prediction"] + counts["missing_reference"] + counts["reference_mismatch"]
    valid = [r for r in rows if r["status"] == "ok"]
    refs = [r for r in rows if "reference_seq" in r]
    usable = [r for r in refs if r["valid_fingers"] >= 3 and r["grip_ref"] is not None]
    offsets = [r["time_bias_s"] for r in rows if "time_bias_s" in r]
    raw = [r["raw"] for r in rows if "raw" in r]
    outside = sum(not unit(x) for x in raw)
    return dict(
        union_frames=union, matched_frames=union - unmatched, unmatched_frames=unmatched,
        unmatched_rate=ratio(unmatched, union), status_counts=counts,
        prediction_frames=sum("seq" in r for r in rows), reference_frames=len(refs),
        glove_coverage=ratio(len(usable), len(refs)), usable_glove_frames=len(usable),
        finger_coverage={f: ratio(sum(r[f] is not None for r in refs), len(refs)) for f in FINGERS},
        valid_frames=len(valid), coverage=ratio(len(valid), union),
        valid_duration_s=math.fsum(r["duration_s"] for r in valid),
        raw_frames=len(raw), raw_out_of_range=outside, raw_out_of_range_rate=ratio(outside, len(raw)),
        time_comparisons=len(offsets), time_mismatches=sum(v != 0 for v in offsets),
        time_bias_s=mean(offsets) if offsets else None,
        max_abs_time_bias_s=max(map(abs, offsets), default=None),
        **{s: performance(valid, s) for s in SERIES})


def score(pred, truth, out):
    hashes = {}
    p = load(pred, "prediction", hashes)
    t = load(truth, "glove", hashes)
    e = load(pred.parent / "estimates", "estimate", hashes)
    ids = {k[:3] for k in p.keys() | t.keys() | e.keys()}
    if not (p or t) or len(ids) != 1:
        raise ValueError("Expected one nonempty dataset, subject and ME session")
    report = dict(zip(KEY[:3], ids.pop()))
    report["inventory_check"] = check_inventory(
        pred.resolve().parent, report, {"prediction": p, "glove": t, "estimate": e}, hashes)
    rows = list(frames(p, t, e))
    report.update(summarize(rows))
    report.update(
        by_run={f"R{run:02}": summarize([r for r in rows if r["run"] == run])
                for run in sorted({r["run"] for r in rows})},
        alignment="Exact trial and original time, matching seq and duration. No time shift.",
        timing="Prediction time minus reference time for the same trial and seq, diagnostics only.",
        coverage_definition="Scored frames divided by the prediction/reference union. All four series use the same frames.",
        sha256=hashes)
    out.mkdir(parents=True, exist_ok=True)
    write_csv(out / "pairs.csv", COLUMNS, ([row.get(k) for k in COLUMNS] for row in rows))
    write_json(out / "metrics.json", report)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("pred", "truth", "out"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    try:
        result = score(args.pred, args.truth, args.out)
    except (ValueError, OSError, OverflowError) as exc:
        parser.error(str(exc))
    if not result["inventory_check"]["verified"]:
        print("Unverified inventory:", result["inventory_check"]["reason"])
    print(f"{result['valid_frames']}/{result['union_frames']} scored, "
          f"raw MAE {result['raw']['mae']}, display MAE {result['display']['mae']} -> {args.out}")


if __name__ == "__main__":
    main()
