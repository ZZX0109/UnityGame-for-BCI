"""Train-only calibration for S02 execution glove recordings, sampled at 64 Hz."""
import argparse
from collections import Counter
import csv
import hashlib
import json
from pathlib import Path
import sys

import mne
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from ofner_gdf import ACTIONS, FS, cue_events, discover, native_signals


RATE = 64
TRAIN = tuple(range(1, 7))
DIGITS = ("thumb", "index", "middle", "ring", "little")
# Preserve the source's "litte" spelling. Never substitute spread, opposition or gesture.
SENSORS = (("thumb_near", "thumb_far"), ("index_near", "index_far"),
           ("middle_near", "middle_far"), ("ring_near", "ring_far"),
           ("litte_near", "litte_far"))
RULES = dict(min_valid_fraction=0.90, min_q95_minus_q05=0.02,
             max_boundary_fraction=0.20, min_contrast_fraction_of_span=0.20,
             min_consistent_runs=5, min_neutral_between_runs=4, min_fingers=3)


def _channels(names, aux):
    if len(names) != 96 or aux.ndim != 2 or aux.shape[0] != 32 or not aux.shape[1]:
        raise ValueError("Expected 96 GDF names and 32 auxiliary rows at 64 Hz")
    mapping = {}
    for pair in SENSORS:
        for name in pair:
            indices = [i for i, label in enumerate(names[64:83]) if label == name]
            if len(indices) != 1:
                raise ValueError(f"Expected exactly one glove channel {name}")
            mapping[name] = indices[0]
    return mapping


def _valid(x):
    return np.isfinite(x) & (x >= 0) & (x <= 1)


def _median(data):
    return np.ma.median(np.ma.masked_invalid(data), axis=0).filled(np.nan)


def _measure(signal, events):
    valid = _valid(signal)
    finite = signal[valid]
    levels = {}
    for code, action in ACTIONS.items():
        trials = []
        for sample, event in events:
            if event != code:
                continue
            # Ceiling, not rounding, for the first sample in [cue + 1, cue + 2.5).
            zero = (sample * RATE + FS - 1) // FS
            start, stop = zero + RATE, zero + 5 * RATE // 2
            if start < 0 or stop > signal.size:
                continue
            values = signal[start:stop][valid[start:stop]]
            if values.size >= (stop - start) * RULES["min_valid_fraction"]:
                trials.append(float(np.median(values)))
        levels[action] = float(np.median(trials)) if len(trials) >= 3 else None
    delta = None if None in levels.values() else levels["CLOSE"] - levels["OPEN"]
    return dict(levels=levels, delta=delta, total=signal.size, valid=int(valid.sum()),
                nonfinite=int((~np.isfinite(signal)).sum()),
                out_of_range=int((np.isfinite(signal) & ~valid).sum()),
                boundary=int(((finite == 0) | (finite == 1)).sum()),
                flat=bool(not finite.size or np.ptp(finite) == 0))


def _calibrate(series):
    """Per-run medians give each training recording equal weight for orientation."""
    reports = [_measure(x, events) for x, events in series]
    pool = np.concatenate([x[_valid(x)] for x, _ in series])
    low, high = map(float, np.percentile(pool, (5, 95))) if pool.size else (None, None)
    span = high - low if pool.size else 0
    fraction = pool.size / sum(r["total"] for r in reports)
    boundary = sum(r["boundary"] for r in reports) / pool.size if pool.size else None
    deltas = [r["delta"] for r in reports if r["delta"] is not None and not r["flat"]]
    contrast = float(np.median(deltas)) if deltas else 0.0
    direction = int(np.sign(contrast))
    consistent = sum(direction * d > 0 and direction * d >= span * RULES["min_contrast_fraction_of_span"]
                     for d in deltas)
    centered = 0
    for row in reports:
        levels = row["levels"]
        if row["delta"] is not None and direction * (levels["REST"] - levels["OPEN"]) > 0 \
                and direction * (levels["CLOSE"] - levels["REST"]) > 0:
            centered += 1
    reasons = []
    if fraction < RULES["min_valid_fraction"]:
        reasons.append("missing or invalid")
    if span < RULES["min_q95_minus_q05"]:
        reasons.append("insufficient dynamic range")
    if boundary is not None and boundary > RULES["max_boundary_fraction"]:
        reasons.append("frequent 0/1 boundary readings")
    if consistent < RULES["min_consistent_runs"]:
        reasons.append("weak or inconsistent CLOSE versus OPEN contrast")
    if centered < RULES["min_neutral_between_runs"]:
        reasons.append("REST not consistently between OPEN and CLOSE")
    return dict(accepted=not reasons, reasons=reasons, q05=low, q95=high, direction=direction,
                median_close_minus_open=contrast, consistent_runs=consistent, centered_runs=centered,
                valid_fraction=fraction, boundary_fraction=boundary, runs=reports)


def _fit(records):
    channels, digits = {}, {}
    for digit, pair in zip(DIGITS, SENSORS):
        for name in pair:
            channels[name] = _calibrate([(x[name], events) for x, events in records])
        near, far = (channels[name] for name in pair)
        agreed = sum(a["delta"] * b["delta"] > 0
                     for a, b in zip(near["runs"], far["runs"])
                     if a["delta"] is not None and b["delta"] is not None)
        # A contradictory pair cannot establish which sensor is correct.
        if near["accepted"] and far["accepted"] and near["direction"] != far["direction"]:
            for row in (near, far):
                row["accepted"] = False
                row["reasons"].append("opposing proximal and distal directions")
        digits[digit] = dict(raw_direction_agreement_runs=agreed,
                             accepted=[name for name in pair if channels[name]["accepted"]])
    return dict(dataset="Ofner2017", subject="S02", session="ME", side="R", sampling_hz=RATE,
                fit_runs=list(TRAIN), rules=dict(RULES), digits=digits, channels=channels,
                direction_method="Median trial level in [cue+1.0, cue+2.5) s. Median CLOSE minus OPEN across runs.",
                usable=sum(bool(row["accepted"]) for row in digits.values()) >= RULES["min_fingers"])


def _training_data(data):
    files = discover(Path(data), 2, "ME")
    if not set(TRAIN).issubset(files):
        raise ValueError("S02 ME training requires R01 through R06")
    records, digests = [], {}
    for n in TRAIN:
        path = files[n]
        with path.open("rb") as stream:
            digests[path.name] = hashlib.file_digest(stream, "sha256").hexdigest()
        with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
            _, aux = native_signals(raw)
            if raw.info["sfreq"] != FS or aux is None or aux.shape[1] * FS != raw.n_times * RATE:
                raise ValueError(f"R{n:02}: EEG and auxiliary time bases disagree")
            events = cue_events(raw, Counter(map(str, raw.annotations.description)))
            mapping = _channels(raw.ch_names, aux)
            records.append(({key: aux[i].copy() for key, i in mapping.items()}, events))
    if len(set(digests.values())) != len(TRAIN):
        raise ValueError("Duplicate ME training recording")
    return records, digests


def fit_reference(data: Path):
    """Return a strict JSON-compatible calibration using only S02 ME runs 01–06."""
    records, digests = _training_data(data)
    calibration = dict(_fit(records), sha256=digests)
    summaries = []
    for run, (signals, events) in zip(TRAIN, records, strict=True):
        grip, fingers = _apply(calibration, signals)
        counts = np.isfinite(fingers).sum(axis=0)
        summary = _measure(grip, events)
        summary.update(run=run, coverage=summary["valid"] / summary["total"],
                       valid_fingers_histogram=np.bincount(counts, minlength=6).tolist())
        summaries.append(summary)
    calibration["training_reference"] = summaries
    return calibration


def apply_reference(calibration, names, aux):
    """Return grip [N] and finger traces [5,N] on the original auxiliary clock."""
    if (calibration["dataset"] != "Ofner2017" or calibration["subject"] != "S02"
            or calibration["session"] != "ME" or calibration["sampling_hz"] != RATE
            or calibration["side"] != "R" or calibration["fit_runs"] != list(TRAIN)):
        raise ValueError("Expected a right-hand S02 ME calibration fitted on R01–R06")
    mapping = _channels(names, aux)
    return _apply(calibration, {name: aux[i] for name, i in mapping.items()})


def _apply(calibration, signals):
    fingers = np.full((5, len(signals["thumb_near"])), np.nan)
    for i, pair in enumerate(SENSORS):
        streams = []
        for name in pair:
            cfg = calibration["channels"][name]
            if not cfg["accepted"]:
                continue
            x = signals[name]
            low, high = cfg["q05"], cfg["q95"]
            if not (np.isfinite(low) and np.isfinite(high) and low < high and cfg["direction"] in (-1, 1)):
                raise ValueError(f"Invalid calibration for {name}")
            norm = np.clip((np.where(_valid(x), x, np.nan) - low) / (high - low), 0, 1)
            streams.append(norm if cfg["direction"] > 0 else 1 - norm)
        if streams:
            fingers[i] = _median(np.stack(streams))
    grip = _median(fingers)
    grip[np.isfinite(fingers).sum(axis=0) < RULES["min_fingers"]] = np.nan
    return grip, fingers


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    calibration = fit_reference(args.data)
    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "calibration.json").write_text(json.dumps(calibration, indent=2, allow_nan=False) + "\n",
                                              encoding="utf-8")
    with (args.out / "training_channels.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream)
        writer.writerow(["sensor", "accepted", "direction", "q05", "q95", "consistent_runs",
                         "centered_runs", "valid_fraction", "boundary_fraction", "reasons"])
        for name, row in calibration["channels"].items():
            writer.writerow([name, row["accepted"], row["direction"], row["q05"], row["q95"],
                             row["consistent_runs"], row["centered_runs"], row["valid_fraction"],
                             row["boundary_fraction"], ", ".join(row["reasons"])])
    with (args.out / "training_coverage.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream)
        writer.writerow(["run", "samples", "valid", "coverage", "OPEN", "REST", "CLOSE"])
        for row in calibration["training_reference"]:
            writer.writerow([row["run"], row["total"], row["valid"], row["coverage"],
                             *(row["levels"][action] for action in ("OPEN", "REST", "CLOSE"))])
    print(json.dumps(calibration["digits"], indent=2))
    if not calibration["usable"]:
        raise SystemExit("Fewer than three usable training fingers")


if __name__ == "__main__":
    main()
