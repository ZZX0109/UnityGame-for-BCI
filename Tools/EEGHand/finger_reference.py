"""S02 ME finger references relative to a causal, per-cue neutral position."""
import argparse
from collections import Counter
import csv
import json
from pathlib import Path
import sys

import mne
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import grip_reference as grip
from ofner_gdf import ACTIONS, FS, cue_events, discover, native_signals


DIGITS, SENSORS = grip.DIGITS, grip.SENSORS
RATIO = FS // grip.RATE
RULES = dict(neutral_s=[-0.75, -0.125], minimum_baseline_samples=36,
             minimum_trial_samples=87, minimum_valid_fraction=0.90,
             maximum_boundary_fraction=0.20, minimum_half_span=0.02,
             min_delta=0.005, noise_multiplier=3, minimum_repeated_runs=5,
             minimum_directional_trials_per_class=27)
HIGH = 0.95
JUMP = 0.4


def _tick(cue):
    return (cue + RATIO - 1) // RATIO


def _baseline(x, first):
    # Exactly the 40 native ticks falling in [cue - .75, cue - .125).
    if first < 48 or first > x.size:
        return np.nan
    pre = x[first-48:first-8]
    valid = pre[grip._valid(pre)]
    if valid.size < RULES["minimum_baseline_samples"]:
        return np.nan
    return float(np.median(valid))


def _fit_channel(records, name):
    centered, noise, trials = [], [], []
    valid = total = boundary = 0
    for n, (signals, events) in zip(grip.TRAIN, records, strict=True):
        x = signals[name]
        per_run = {action: [] for action in ACTIONS.values()}
        for sample, code in events:
            if code not in ACTIONS:
                continue
            first = _tick(sample)
            zero = _baseline(x, first)
            total += 192
            if not np.isfinite(zero) or first+192 > x.size:
                continue
            pre = x[first-48:first-8]
            noise.extend(np.abs(pre[grip._valid(pre)] - zero))
            samples = x[first:first+192]
            good = samples[grip._valid(samples)]
            valid += good.size
            boundary += int(np.count_nonzero((good == 0) | (good == 1)))
            centered.extend(good - zero)
            hold = samples[64:160]
            hold = hold[grip._valid(hold)]
            if hold.size >= RULES["minimum_trial_samples"]:
                per_run[ACTIONS[code]].append(float(np.median(hold) - zero))
        trials.append(per_run)
    jitter = float(np.percentile(noise, 95)) if noise else None
    threshold = max(RULES["min_delta"], (jitter or 0) * RULES["noise_multiplier"])
    summaries = [{a: float(np.median(values)) if values else None for a, values in run.items()}
                 for run in trials]
    contrasts = [r["CLOSE"] - r["OPEN"] for r in summaries if None not in r.values()]
    direction = int(np.sign(np.median(contrasts))) if contrasts else 0
    lo, hi = (map(float, np.percentile(np.asarray(centered)*direction, [5, 95]))
              if centered else (None, None))
    quality, reasons = {}, []
    for action, sign in (("OPEN", -1), ("CLOSE", 1)):
        values = [v for r in trials for v in r[action]]
        agreeing = sum(sign * direction * v > threshold for v in values)
        repeated = sum(r[action] is not None and sign * direction * r[action] > threshold
                       for r in summaries)
        quality[action] = dict(observed=len(values), directional_trials=agreeing,
                               directional_runs=repeated, positive=sum(v > threshold for v in values),
                               negative=sum(v < -threshold for v in values))
        if (repeated < RULES["minimum_repeated_runs"]
                or agreeing < RULES["minimum_directional_trials_per_class"]):
            reasons.append(f"unreliable {action} polarity")
    if not total or valid < total * RULES["minimum_valid_fraction"]:
        reasons.append("insufficient valid samples")
    if valid and boundary / valid > RULES["maximum_boundary_fraction"]:
        reasons.append("frequent sensor boundary")
    if lo is None or min(-lo, hi) < RULES["minimum_half_span"]:
        reasons.append("insufficient two-sided range")
    return dict(accepted=not reasons, reasons=reasons, direction=direction,
                q05=lo, q95=hi, noise95=jitter, min_response=threshold,
                valid=valid, total=total, boundary=boundary, direction_counts=quality,
                run_median_displacements=summaries)


def _direction_stats(x, threshold, sign):
    good = x[np.isfinite(x)]
    active = good[np.abs(good) > threshold]
    correct = int(np.sum(sign*active > 0))
    return dict(total=x.size, valid=good.size, active=active.size, correct=correct,
                agreement=correct / active.size if active.size else None)


def _proxy_config(records, cfg):
    # Use every available training sample, including fragments of incomplete trials.
    hold = {a: [] for a in ACTIONS.values()}
    pooled = []
    for signals, events in records:
        x = signals["litte_far"]
        for cue, code in events:
            if code not in ACTIONS:
                continue
            first = _tick(cue)
            samples = x[first:first+192]
            delta = np.where(grip._valid(samples), samples, np.nan) - _baseline(x, first)
            hold[ACTIONS[code]].extend(delta[64:160])
            pooled.extend(delta[np.isfinite(delta)])
    threshold = cfg["min_response"]
    direction = cfg["direction"]
    stats = {a: _direction_stats(np.asarray(hold[a]), threshold, sign * direction)
             for a, sign in (("OPEN", -1), ("CLOSE", 1))}
    signed = np.asarray(pooled)*direction
    down, up = signed[signed < 0], signed[signed > 0]
    lo = float(np.percentile(down, 5)) if down.size else None
    hi = float(np.percentile(up, 95)) if up.size else None
    accepted = (direction == 1 and lo is not None and hi is not None
                and min(-lo, hi) >= RULES["minimum_half_span"]
                and all(r["active"] >= .10*r["total"] and (r["agreement"] or 0) >= .90
                        for r in stats.values()))
    return dict(accepted=accepted, direction=direction, q05=lo, q95=hi, min_response=threshold,
                min_active_fraction=.10, min_agreement=.90, training_hold_frames=stats,
                negative_samples=down.size, positive_samples=up.size,
                method="Exploratory only. Independent lower and upper percentiles of all "
                "valid negative and positive training displacements. Neutral maps to 0.5. "
                "Missingness depends on movement. Never combine with the primary reference.")


def _little_audit(records):
    """Keep offline jump diagnostics separate from the strictly causal reference."""
    jumped, causal, stats = [], [], []
    for n, (signals, events) in zip(grip.TRAIN, records, strict=True):
        x = signals["litte_far"]
        high = x >= HIGH
        mask = high.copy()
        edges = np.flatnonzero(np.abs(np.diff(x)) > JUMP)
        mask[edges] = mask[edges + 1] = True
        jumped.append(({"litte_far": np.where(mask, np.nan, x)}, events))
        clean = np.where(high, np.nan, x)
        for sample, code in events:
            if code not in ACTIONS:
                continue
            tick = _tick(sample)
            zero = _baseline(clean, tick)
            current = clean[tick:tick + 192]
            current[np.abs(current - zero) > JUMP] = np.nan
        causal.append(({"litte_far": clean}, events))
        stats.append(dict(run=n, jumps=int(edges.size), high_samples=int(high.sum())))
    cfg = _fit_channel(causal, "litte_far")
    return dict(high_at_or_above=HIGH, jump_over=JUMP, runs=stats, proxy=_proxy_config(causal, cfg),
                diagnostic_only_both_edge_samples_removed=_fit_channel(jumped, "litte_far"),
                causal_current_minus_neutral=cfg)


def fit_reference(data: Path):
    """Fit static directions and gains solely on R01–06, returning plain JSON data."""
    records, digests = grip._training_data(Path(data))
    channels = {name: _fit_channel(records, name) for pair in SENSORS for name in pair}
    digits = {}
    for digit, pair in zip(DIGITS, SENSORS):
        selected = [name for name in pair if channels[name]["accepted"]]
        digits[digit] = dict(accepted=selected, evaluable=bool(selected))
    return dict(dataset="Ofner2017", subject="S02", session="ME", side="R", sampling_hz=64,
                fit_runs=list(grip.TRAIN), sha256=digests, rules=dict(RULES), digits=digits,
                channels=channels, little_audit=_little_audit(records),
                method="Signed change from neutral. Negative and positive gains "
                "use pooled training q05 and q95. Neutral maps to 0.5. No pooling across digits.")


def _inputs(calibration, names, aux, windows):
    if (calibration["fit_runs"] != list(grip.TRAIN) or calibration["session"] != "ME"
            or calibration["sampling_hz"] != 64 or calibration["side"] != "R"
            or calibration["subject"] != "S02" or calibration["dataset"] != "Ofner2017"):
        raise ValueError("Expected S02 ME training calibration")
    mapping = grip._channels(names, aux)
    first, targets = [], []
    for w in windows:
        cue, target = w["cue_sample"], w["glove_sample"]
        if (not all(isinstance(a, (int, np.integer)) and not isinstance(a, bool)
                    for a in (cue, target)) or cue < 0 or target >= aux.shape[1]
                or not _tick(cue) <= target < _tick(cue)+192
                or w.get("stop_sample_exclusive", target*RATIO) != target*RATIO):
            raise ValueError("Invalid glove sample, cue or EEG window end")
        first.append(_tick(cue))
        targets.append(target)
    distinct, inverse = np.unique(first, return_inverse=True)
    return mapping, distinct, inverse, np.asarray(targets, dtype=int)


def apply_reference(calibration, names, aux, windows):
    """One [thumb,index,middle,ring,little] row per scheduled native glove sample."""
    mapping, distinct, inverse, targets = _inputs(calibration, names, aux, windows)
    result = np.full((len(windows), 5), np.nan)
    for column, pair in enumerate(SENSORS):
        values = []
        for name in pair:
            config = calibration["channels"][name]
            if not config["accepted"]:
                continue
            x = aux[mapping[name]]
            baseline = np.array([_baseline(x, index) for index in distinct])[inverse]
            sample = x[targets]
            signed = config["direction"] * (np.where(grip._valid(sample), sample, np.nan) - baseline)
            gain = np.where(signed < 0, -config["q05"], config["q95"])
            values.append(np.clip(0.5 + 0.5 * signed / gain, 0, 1))
        if values:
            result[:, column] = grip._median(np.stack(values))
    return result


def little_proxy(calibration, names, aux, windows):
    """Experimental distal signal [N], with movement-dependent gaps, never imputed."""
    mapping, distinct, inverse, targets = _inputs(calibration, names, aux, windows)
    cfg = calibration["little_audit"]["proxy"]
    if not cfg["accepted"]:
        return np.full(len(windows), np.nan)
    x = aux[mapping["litte_far"]]
    x = np.where(grip._valid(x) & (x < HIGH), x, np.nan)
    baseline = np.array([_baseline(x, index) for index in distinct])[inverse]
    delta = cfg["direction"] * (x[targets] - baseline)
    delta[np.abs(delta) > JUMP] = np.nan
    gain = np.where(delta < 0, -cfg["q05"], cfg["q95"])
    return np.clip(0.5 + 0.5 * delta / gain, 0, 1)


def _summary(x, actions, run, digit, method):
    blocks = x.reshape(-1, 24)
    finite = x[np.isfinite(x)]
    row = dict(run=run, digit=digit, method=method, frames=x.size, valid=int(finite.size),
               coverage=float(finite.size / x.size), minimum=float(finite.min()) if finite.size else None,
               maximum=float(finite.max()) if finite.size else None,
               boundary_fraction=float(np.mean((finite == 0) | (finite == 1))) if finite.size else None)
    for action in ("OPEN", "REST", "CLOSE"):
        hold = blocks[actions == action, 8:20]
        levels = [float(np.nanmedian(a)) for a in hold if np.isfinite(a).sum() >= 11]
        row[action + "_valid"] = int(np.isfinite(hold).sum())
        row[action + "_n"] = len(levels)
        row[action] = float(np.median(levels)) if len(levels) >= 3 else None
    return row


def _proxy_validation(calibration, names, aux, events, run):
    """Measure availability and polarity separately, without dropping neutral responses."""
    cfg = calibration["little_audit"]["proxy"]
    x = aux[grip._channels(names, aux)["litte_far"]]
    x = np.where(grip._valid(x) & (x < HIGH), x, np.nan)
    stats = []
    for code, action in ACTIONS.items():
        if action == "REST":
            continue
        trials = []
        for cue, event in events:
            if event != code:
                continue
            first = _tick(cue)
            delta = x[first+64:first+160] - _baseline(x, first)
            delta[np.abs(delta) > JUMP] = np.nan
            trials.append(delta * cfg["direction"])
        for stride in (1, 8):
            frames = np.asarray(trials)[:, ::stride]
            row = _direction_stats(frames, cfg["min_response"], 1 if action == "CLOSE" else -1)
            row.update(run=run, action=action, hz=64//stride, trials=len(trials),
                       covered_trials=int(np.sum(np.isfinite(frames).mean(axis=1) >= .9)),
                       directional_pass=bool(row["active"] >= row["total"]*cfg["min_active_fraction"]
                                             and (row["agreement"] or 0) >= cfg["min_agreement"]))
            stats.append(row)
    return stats


def validate_training_calibration(data, calibration, previous):
    from grip_decode import schedule
    files = discover(data, 2, "ME")
    rows, proxy = [], []
    for n in (7, 8):
        with mne.io.read_raw_gdf(files[n], preload=False, verbose="ERROR") as raw:
            _, aux = native_signals(raw)
            events = cue_events(raw, Counter(map(str, raw.annotations.description)))
            if raw.info["sfreq"] != FS or aux is None or aux.shape[1]*RATIO != raw.n_times:
                raise ValueError(f"R{n:02}: mismatched sample rates")
            windows = schedule(events, n, raw.n_times)
            current = apply_reference(calibration, raw.ch_names, aux, windows)
            little = little_proxy(calibration, raw.ch_names, aux, windows)
            _, old = grip.apply_reference(previous, raw.ch_names, aux)
            old = old[:, [w["glove_sample"] for w in windows]].T
            # Cue labels are used below for diagnostic summaries only.
            classes = np.array([ACTIONS[c] for _, c in events if c in ACTIONS])
            for i, digit in enumerate(DIGITS):
                rows.append(_summary(old[:, i], classes, n, digit, "M2_absolute"))
                rows.append(_summary(current[:, i], classes, n, digit, "M3_relative"))
            rows.append(_summary(little, classes, n, "little", "experimental_proxy"))
            proxy.extend(_proxy_validation(calibration, raw.ch_names, aux, events, n))
    primary = {}
    for digit in DIGITS:
        measured = [r for r in rows if r["digit"] == digit and r["method"] == "M3_relative"]
        primary[digit] = all(r["coverage"] >= RULES["minimum_valid_fraction"]
                             and None not in (r["OPEN"], r["REST"], r["CLOSE"])
                             and r["OPEN"] < r["REST"] < r["CLOSE"] for r in measured)
    report = dict(
        validation_runs=[7, 8], fit_runs=calibration["fit_runs"], evaluation_hz=8,
        method="Each class level is the median of at least three trial medians in [1, 2.5) s, "
               "with at least 90% valid samples per trial. A primary digit needs 90% overall "
               "coverage and OPEN below REST below CLOSE on both runs. Boundary rates in the "
               "CSV describe normalized clipping, distinct from the raw sensor gate.",
        primary_pass=primary, little_proxy=proxy,
        little_proxy_directional_pass=bool(calibration["little_audit"]["proxy"]["accepted"]
                                           and all(r["directional_pass"] for r in proxy)),
        limitations="Proxy agreement only counts valid displacements outside the training noise "
                    "band. Adjacent samples are dependent. Gaps depend on movement, so directional "
                    "agreement cannot establish full-trial or independent finger tracking.")
    return rows, report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    args.out.mkdir(exist_ok=True, parents=True)
    calibration = fit_reference(args.data)
    previous = grip.fit_reference(args.data)
    (args.out / "calibration.json").write_text(
        json.dumps(calibration, indent=2, allow_nan=False) + "\n", encoding="utf-8")
    rows, report = validate_training_calibration(args.data, calibration, previous)
    (args.out / "validation_summary.json").write_text(
        json.dumps(report, indent=2, allow_nan=False) + "\n", encoding="utf-8")
    with (args.out / "validation.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    print(json.dumps(calibration["digits"], indent=2))
    for r in rows:
        if r["method"] != "M2_absolute":
            print(r["run"], r["digit"], r["method"], r["valid"], r["OPEN"], r["REST"], r["CLOSE"])


if __name__ == "__main__":
    main()
