"""Ordered Ofner ME screening for reference quality. No EEG training or imputation."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys

import mne
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from glove_cohort_fetch import CANDIDATES, DOI, INITIAL, manifest, verify
from grip_decode import schedule
import finger_reference as fr


RULES = dict(fr.RULES, initial_directional_trials=9, initial_directional_runs=2,
             high_at_least=fr.HIGH, displacement_above=fr.JUMP, max_high_displacements=0)
STAGES = {"pilot": (1,), "screen": (1, 2), "train": (1, 2, 3, 4, 5, 6), "val": (7, 8), "test": (9, 10)}
LITTLE = fr.SENSORS[-1]


def stages(subject):
    return [s for s in STAGES if s != "pilot" or subject not in INITIAL]


def read(data, metadata, subject, stage):
    rows = manifest(metadata, subject)
    records, files = [], []
    for n in STAGES[stage]:
        row = rows[n]
        path = data / row["key"]
        verify(path, row)
        with path.open("rb") as stream:
            sha = hashlib.file_digest(stream, "sha256").hexdigest()
        with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
            _, aux = fr.native_signals(raw)
            if aux is None or raw.info["sfreq"] != fr.FS or aux.shape[1]*fr.RATIO != raw.n_times:
                raise ValueError("Unexpected EEG / glove clock")
            events = fr.cue_events(raw, Counter(map(str, raw.annotations.description)))
            if Counter(c for _, c in events) != {c: 6 for c in range(1536, 1543)}:
                raise ValueError("Expected six trials of each action")
            schedule(events, n, raw.n_times)
            channels = fr.grip._channels(raw.ch_names, aux)
            records.append(({name: aux[i].copy() for name, i in channels.items()}, events))
        files.append(dict(run=n, name=path.name, md5=row["checksum"], sha256=sha))
    return records, files


def trials(record, name):
    signals, events = record
    x = signals[name]
    for cue, code in events:
        if code not in fr.ACTIONS:
            continue
        first = fr._tick(cue)
        if first < 48 or first+192 > x.size:
            raise ValueError("Incomplete trial timeline")
        pre, post = x[first-48:first-8], x[first:first+192]
        zero = fr._baseline(x, first)
        delta = np.where(fr.grip._valid(post), post, np.nan)-zero
        yield fr.ACTIONS[code], pre[fr.grip._valid(pre)]-zero, post, delta


def anomalies(record, name):
    return int(sum(np.count_nonzero((post >= fr.HIGH) & (np.abs(delta) > fr.JUMP))
                   for _, _, post, delta in trials(record, name)))


def screen_channel(records, name):
    """M3 gates prorated to one or two runs, plus the high plateau veto."""
    if len(records) not in (1, 2):
        raise ValueError("Screening expects R01 or R01 and R02")
    required_trials = (RULES["initial_directional_trials"]*len(records)+1)//2
    noise, pooled, hold, counts = [], [], [], []
    boundaries = 0
    for record in records:
        per_run = {a: [] for a in fr.ACTIONS.values()}
        counts.append(anomalies(record, name))
        for action, pre, post, delta in trials(record, name):
            valid = np.isfinite(delta)
            if not np.any(valid):
                continue
            noise.extend(np.abs(pre))
            pooled.extend(delta[valid])
            boundaries += int(np.sum((post[valid] == 0) | (post[valid] == 1)))
            values = delta[64:160]
            if np.isfinite(values).sum() >= RULES["minimum_trial_samples"]:
                per_run[action].append(float(np.nanmedian(values)))
        hold.append(per_run)
    levels = [{a: float(np.median(v)) if v else None for a, v in run.items()} for run in hold]
    contrasts = [run["CLOSE"]-run["OPEN"] for run in levels if None not in run.values()]
    direction = int(np.sign(np.median(contrasts))) if contrasts else 0
    threshold = max(RULES["min_delta"], RULES["noise_multiplier"] *
                    (float(np.percentile(noise, 95)) if noise else 0))
    lo, hi = (map(float, np.percentile(np.asarray(pooled)*direction, (5, 95)))
              if pooled else (None, None))
    reasons, evidence = [], {}
    for a, sign in (("CLOSE", 1), ("OPEN", -1)):
        consistent = sum(r[a] is not None and r[a]*sign*direction > threshold for r in levels)
        count = sum(x*sign*direction > threshold for r in hold for x in r[a])
        evidence[a] = dict(directional_runs=consistent, directional_trials=count)
        if consistent < len(records) or count < required_trials:
            reasons.append(f"unreliable {a} polarity")
    if len(pooled) < len(records)*18*192*RULES["minimum_valid_fraction"]:
        reasons.append("insufficient valid samples")
    if pooled and boundaries/len(pooled) > RULES["maximum_boundary_fraction"]:
        reasons.append("frequent sensor boundary")
    if lo is None or min(-lo, hi) < RULES["minimum_half_span"]:
        reasons.append("insufficient two-sided range")
    if sum(counts):
        reasons.append("high plateau with extreme displacement")
    return dict(accepted=not reasons, reasons=reasons, direction=direction, q05=lo, q95=hi,
                min_response=threshold, valid=len(pooled), total=len(records)*18*192, boundary=boundaries,
                direction_counts=evidence, run_median_displacements=levels, high_displacements=counts)


def screen(records):
    sensors = {name: screen_channel(records, name) for name in LITTLE}
    return dict(passed=any(s["accepted"] for s in sensors.values()), channels=sensors)


def fit(records, allow_little_only=False):
    if len(records) != 6:
        raise ValueError("Calibration expects R01 through R06")
    channels, digits = {}, {}
    for digit, pair in zip(fr.DIGITS, fr.SENSORS, strict=True):
        selected = []
        for name in pair:
            # Leave the original calibration fields intact for inspection.
            cfg = fr._fit_channel(records, name)
            counts = [anomalies(record, name) for record in records]
            channels[name] = dict(cfg, high_displacements=counts)
            if cfg["accepted"] and not sum(counts):
                selected.append(name)
        digits[digit] = selected
    decision = dict(passed=all(digits.values()), channels=channels, selected=digits)
    if allow_little_only:
        decision.update(whole_passed=all(digits.values()), passed=bool(digits["little"]))
    return decision



def reference(record, cfg, channels):
    """M3 scaling on this subject only. Neither the current class nor other digits enter."""
    if not channels:
        return np.full((18, 192), np.nan)
    output = []
    for name in channels:
        fit_channel = cfg["channels"][name]
        if not fit_channel["accepted"] or sum(fit_channel["high_displacements"]):
            raise ValueError("Ineligible training channel")
        changes = np.stack([d for _, _, _, d in trials(record, name)])
        signed = fit_channel["direction"]*changes
        gain = np.where(signed < 0, -fit_channel["q05"], fit_channel["q95"])
        output.append(np.clip(.5 + .5*signed/gain, 0., 1.))
    return fr.grip._median(np.stack(output))


def evaluate(records, calibration, stage, allow_little_only=False, whole=True):
    if stage not in ("val", "test") or not calibration["passed"]:
        raise ValueError("Requires eligible frozen calibration and evaluation stage")
    reports, pass_by_digit = [], {}
    for run, record in zip(STAGES[stage], records, strict=True):
        classes = np.asarray([fr.ACTIONS[c] for _, c in record[1] if c in fr.ACTIONS])
        for digit, pair in zip(fr.DIGITS, fr.SENSORS, strict=True):
            if not whole and digit != "little":
                continue
            selected = calibration["selected"][digit]
            if not selected or any(name not in pair for name in selected):
                raise ValueError("Cross-digit reference or missing channel")
            values = reference(record, calibration, selected)
            bad = {name: anomalies(record, name) for name in selected}
            row = fr._summary(values[:, ::8].ravel(), classes, run, digit, "M3_relative")
            row.update(selected=selected, high_displacements=bad,
                       native_frames=values.size, native_valid=int(np.isfinite(values).sum()))
            row["passed"] = (row["coverage"] >= RULES["minimum_valid_fraction"]
                             and not sum(bad.values())
                             and None not in (row["OPEN"], row["REST"], row["CLOSE"])
                             and row["OPEN"] < row["REST"] < row["CLOSE"])
            pass_by_digit[digit] = pass_by_digit.get(digit, True) and row["passed"]
            if digit == "little":
                hold = values[:, 64:160]
                row["native_hold"] = {}
                for action, code in (("OPEN", -1), ("REST", 0), ("CLOSE", 1)):
                    group = hold[classes == action]
                    levels = [float(np.nanmedian(a)) for a in group
                              if np.isfinite(a).sum() >= RULES["minimum_trial_samples"]]
                    row["native_hold"][action] = dict(
                        total=group.size, valid=int(np.isfinite(group).sum()),
                        covered_trials=len(levels), trial_medians=levels,
                        directional_trials=(sum((v-.5)*code > 0 for v in levels) if code else None))
            reports.append(row)
    decision = dict(passed=all(pass_by_digit.values()), pass_by_digit=pass_by_digit, rows=reports)
    if allow_little_only:
        decision.update(whole_passed=whole and all(pass_by_digit.values()),
                        passed=pass_by_digit["little"])
    return decision


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def save(path, obj):
    payload = json.dumps(obj, indent=2, allow_nan=False, sort_keys=True) + "\n"
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.exists():
        if path.read_text(encoding="utf-8") != payload:
            raise ValueError(f"Refusing to alter frozen report {path}")
        return
    with path.open("x", encoding="utf-8", newline="\n") as stream:
        stream.write(payload)


def report_path(out, subject, stage):
    return out / f"S{subject:02}" / f"{stage}.json"


def previous(out, subject, stage):
    """Require recorded failures for earlier candidates and all upstream pass decisions."""
    if subject not in CANDIDATES or stage not in stages(subject):
        raise ValueError("Unexpected candidate or stage")
    history = {}
    for candidate in CANDIDATES:
        for step in stages(candidate)[:-1]:
            if candidate == subject and step == stage:
                return history
            path = report_path(out, candidate, step)
            if not path.exists():
                raise ValueError(f"Required decision missing: {path}")
            report = json.loads(path.read_text(encoding="utf-8"))
            if (report["subject"] != f"S{candidate:02}" or report["stage"] != step
                    or report["rules"] != RULES or report["prior"] != history):
                raise ValueError(f"Stage chain or thresholds changed: {path}")
            history[f"S{candidate:02}/{step}"] = digest(path)
            if not report["passed"]:
                if candidate == subject:
                    raise ValueError("Cannot advance a failed candidate")
                break
        else:
            if candidate != subject:
                raise ValueError("An earlier candidate has already qualified")
            return history
    raise ValueError("Unknown candidate")


def run(data, metadata, out, subject, stage):
    prior = previous(out, subject, stage)
    selected = out / "selection.json"
    sid = f"S{subject:02}"
    if stage == "test":
        lock = json.loads(selected.read_text(encoding="utf-8"))
        if lock != dict(subject=sid, frozen=prior):
            raise ValueError("No matching frozen selection")
    elif selected.exists() and json.loads(selected.read_text(encoding="utf-8"))["subject"] != sid:
        raise ValueError("Selection already frozen")
    records, files = read(data, metadata, subject, stage)
    extended = subject not in INITIAL
    if stage in ("pilot", "screen"):
        if extended and stage == "screen":
            pilot = json.loads(report_path(out, subject, "pilot").read_text(encoding="utf-8"))
            if files[:1] != pilot["files"]:
                raise ValueError("R01 changed since pilot")
        decision = screen(records)
    elif stage == "train":
        initial = json.loads(report_path(out, subject, "screen").read_text(encoding="utf-8"))
        if files[:2] != initial["files"]:
            raise ValueError("Training recordings differ from screening")
        decision = fit(records, allow_little_only=extended)
    else:
        calibration = json.loads(report_path(out, subject, "train").read_text(encoding="utf-8"))
        whole = calibration.get("whole_passed", True)
        if stage == "test":
            val = json.loads(report_path(out, subject, "val").read_text(encoding="utf-8"))
            whole = whole and val.get("whole_passed", True)
        decision = evaluate(records, calibration, stage, allow_little_only=extended, whole=whole)
    result = dict(dataset="Ofner2017", subject=sid, session="ME", side="R", doi=DOI,
                  authors="P. Ofner, A. Schwarz, J. Pereira, G. R. Mueller-Putz (2017)",
                  license="CC BY 4.0", manifest_sha256=digest(metadata),
                  stage=stage, prior=prior, files=files, rules=RULES, **decision)
    if extended:
        result["protocol"] = "R01 requires five of six trials per class and a consistent run. " \
                             "The added cohort permits a standalone little finger reference."
    if stage == "test":
        result["selection_sha256"] = digest(selected)
    save(report_path(out, subject, stage), result)
    if stage == "val" and decision["passed"]:
        save(selected, dict(subject=sid, frozen=previous(out, subject, "test")))
    return decision


def summary(out):
    """Summarize decisions only once the declared candidates are exhausted or locked."""
    result = dict(candidate_order=[f"S{n:02}" for n in CANDIDATES], rules=RULES, candidates=[],
                  selected_subject=None, test_passed=None, dataset="Ofner2017", session="ME",
                  doi=DOI, purpose="Sensor reference quality only. No EEG decoder is scored. "
                  "No S02 observation is replaced. Passing a joint high and displacement check "
                  "does not exclude shorter excursions below 0.95.",
                  procedure=[
                      "Screen R01 and R02 for at least one eligible little finger channel. "
                      "Require both run medians and at least nine of twelve trials per action.",
                      "Calibrate each finger independently on R01 through R06 using the frozen "
                      "M3 direction, noise, coverage, boundary and signed range rules.",
                      "Veto a sensor with any sample in the three-second hand trial at or above "
                      "0.95 whose displacement from the pre-cue median exceeds 0.4 in magnitude. "
                      "Counts are samples, not transitions. This gate is additional to M3.",
                      "S01, S03 and S04 require an eligible channel on each finger. "
                      "For S05 to S09 first require five of six trials per action on R01. "
                      "The extension allows a standalone little finger outcome. "
                      "On both validation runs "
                      "require 90 percent coverage at 8 Hz and ordered OPEN, REST, CLOSE levels "
                      "with no high-displacement veto. Lock the first passing subject before test.",
                      "Retain every test outcome. Never select a new subject from test quality."
                  ])
    for n in CANDIDATES:
        candidate = dict(subject=f"S{n:02}", stages=[])
        result["candidates"].append(candidate)
        for stage in stages(n):
            path = report_path(out, n, stage)
            report = json.loads(path.read_text(encoding="utf-8"))
            if (report["prior"] != previous(out, n, stage) or report["rules"] != RULES
                    or report["stage"] != stage or report["subject"] != candidate["subject"]):
                raise ValueError("Inconsistent decision trail")
            entry = dict(stage=stage, passed=report["passed"], runs=STAGES[stage], sha256=digest(path))
            candidate["stages"].append(entry)
            if stage in ("pilot", "screen", "train"):
                entry["little"] = {}
                for name in LITTLE:
                    channel = report["channels"][name]
                    reasons = list(channel["reasons"])
                    high = sum(channel["high_displacements"])
                    veto = "high plateau with extreme displacement"
                    if high and veto not in reasons:
                        reasons.append(veto)
                    entry["little"][name] = dict(
                        eligible=not reasons, reasons=reasons, high_displacement_samples=high,
                        total_samples=channel["total"], direction=channel["direction"],
                        directional_trials={action: r["directional_trials"]
                                            for action, r in channel["direction_counts"].items()},
                        trials_per_class=6*len(STAGES[stage]))
                if stage == "train":
                    entry["selected_channels"] = report["selected"]
            if "whole_passed" in report:
                entry["whole_passed"] = report["whole_passed"]
            if stage == "test":
                if report["selection_sha256"] != digest(out / "selection.json"):
                    raise ValueError("Selection changed after test")
                result.update(selected_subject=candidate["subject"], test_passed=report["passed"])
                result["scope"] = "whole" if report.get("whole_passed", True) else "little only"
                result["evaluation"] = report["rows"]
                return result
            if not report["passed"]:
                break
    result["conclusion"] = ("No candidate qualified. No validation or test measurement is inferred "
                            "from a failed training stage. Missing S02 data remain missing.")
    return result


def sensitivity(data, metadata, out):
    """Post-test quality diagnostic only. Do not fit, reselect or replace a reference."""
    decision = summary(out)
    sid = decision["selected_subject"]
    if not sid:
        raise ValueError("Complete the selected subject's test before this diagnostic")
    subject = int(sid[1:])
    train = json.loads(report_path(out, subject, "train").read_text(encoding="utf-8"))
    rows = []
    for stage in ("train", "val", "test"):
        report = json.loads(report_path(out, subject, stage).read_text(encoding="utf-8"))
        records, files = read(data, metadata, subject, stage)
        if report["files"] != files:
            raise ValueError("Diagnostic input differs from frozen data")
        for n, record in zip(STAGES[stage], records, strict=True):
            for name in train["selected"]["little"]:
                cfg = train["channels"][name]
                values = list(trials(record, name))
                classes = np.asarray([t[0] for t in values])
                raw = np.stack([t[2] for t in values])
                delta = np.stack([t[3] for t in values])
                spike = np.abs(delta) > fr.JUMP
                excluded = spike | (raw >= fr.HIGH)
                masked = np.where(excluded, np.nan, delta)*cfg["direction"]
                gain = np.where(masked < 0, -cfg["q05"], cfg["q95"])
                normalized = np.clip(.5+.5*masked/gain, 0., 1.)
                row = fr._summary(normalized[:, ::8].ravel(), classes, n, "little",
                                  "post_test_sensitivity")
                row.update(stage=stage, channel=name, native_frames=delta.size,
                           native_valid=int(np.isfinite(masked).sum()),
                           raw_boundary=int(np.sum((raw == 0) | (raw == 1))),
                           adjacent_jumps=int(np.sum(np.abs(np.diff(raw, axis=1)) > fr.JUMP)),
                           displacements=int(spike.sum()),
                           original_high_displacements=anomalies(record, name),
                           noise_gate=cfg["min_response"], actions={})
                for action, sign in (("OPEN", -1), ("CLOSE", 1), ("REST", 0)):
                    ix = classes == action
                    hold = masked[ix, 64:160]
                    before = delta[ix, 64:160]*cfg["direction"]
                    info = dict(displacements=int(spike[ix].sum()),
                                native_hold_frames=hold.size,
                                native_hold_valid=int(np.isfinite(hold).sum()))
                    for label, samples in (("before", before), ("masked", hold)):
                        levels = [float(np.nanmedian(x)) for x in samples
                                  if np.isfinite(x).sum() >= RULES["minimum_trial_samples"]]
                        info[label] = dict(
                            covered_trials=len(levels), signed_trial_medians=levels,
                            directional_trials=sum(v*sign > cfg["min_response"] for v in levels)
                            if sign else None)
                    row["actions"][action] = info
                rows.append(row)
    return dict(subject=sid, session="ME", selected_sha256=digest(out/"selection.json"),
                test_sha256=digest(report_path(out, subject, "test")), rows=rows,
                purpose="Post-test sensitivity only. Original selection and results are unchanged. "
                "No S02 imputation. These are sensor observations during whole-hand movements.",
                method="Flag raw values at least 0.95 OR absolute displacement over 0.4. "
                "No interpolation. Keep the original per-cue neutral, directions and gains. "
                "Adjacent jumps are counted separately within each three-second trial. "
                "Native action counts require 87 of 96 samples in [1, 2.5) seconds and signed "
                "median displacement beyond the original training response threshold. "
                "The 8 Hz levels require eleven of twelve samples for a trial median.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, default=Path("../EEG-Data/GloveCohort"))
    parser.add_argument("--metadata", type=Path, default=Path("../EEG-Data/metadata.json"))
    parser.add_argument("--out", type=Path, default=Path("../EEG-Evidence/M3b/GloveCohort"))
    parser.add_argument("--subject", type=int, choices=CANDIDATES)
    parser.add_argument("--stage", choices=(*STAGES, "summary", "sensitivity"), required=True)
    args = parser.parse_args()
    if args.stage == "summary":
        save(args.out / "summary.json", summary(args.out))
        return
    if args.stage == "sensitivity":
        save(args.out / "sensitivity.json", sensitivity(args.data, args.metadata, args.out))
        return
    if args.subject is None:
        parser.error("Choose --subject when running a stage")
    decision = run(args.data, args.metadata, args.out, args.subject, args.stage)
    print(f"S{args.subject:02} {args.stage}: passed={decision['passed']}")
    if "channels" in decision:
        for name, row in decision["channels"].items():
            print(name, row["accepted"], row["reasons"], row["high_displacements"])
    if "rows" in decision:
        for row in decision["rows"]:
            print(row["run"], row["digit"], row["coverage"], row["OPEN"], row["REST"],
                  row["CLOSE"], row["high_displacements"], row["passed"])


if __name__ == "__main__":
    main()
