"""M2: cue-aligned, continuous S02 ME hand closure from past EEG only."""
import argparse
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
import hashlib
import platform
import sys
import time

import mne
import numpy as np
import scipy
import sklearn
from sklearn.linear_model import Ridge
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

sys.path.insert(0, str(Path(__file__).resolve().parent))
from ofner import ATTRIBUTION, check_split, write_json, write_rows
from ofner_gdf import ACTIONS, EEG, FS, cue_events, discover, native_signals
from grip_reference import apply_reference, fit_reference

ID = dict(dataset="Ofner2017", subject="S02", session="ME")
GROUPS = dict(train=[1, 2, 3, 4, 5, 6], val=[7, 8], test=[9, 10])
ALPHAS = (1., 10., 100., 1000., 10000.)
STEP = 64                 # EEG samples between updates
RATIO = FS // 64          # one glove frame per eight EEG samples
SLOTS = 24                # three seconds from the first glove tick on/after each cue


@dataclass
class Run:
    x: np.ndarray
    y: np.ndarray
    fingers: np.ndarray
    info: dict


def schedule(events, run, n_times):
    """Labels select hand trials only. No class, order or event text enters x."""
    windows = []
    if not set(ACTIONS).issubset(code for _, code in events):
        raise ValueError("Missing hand cue class")
    if any(b[0] <= a[0] for a, b in zip(events, events[1:])):
        raise ValueError("Non-increasing cue times")
    for ordinal, (cue, code) in enumerate(events, 1):
        if code not in ACTIONS:
            continue
        first = ((cue + RATIO - 1) // RATIO) * RATIO
        if ordinal < len(events) and first + SLOTS * STEP > events[ordinal][0]:
            raise ValueError("Prediction intervals overlap the next trial")
        for slot in range(SLOTS):
            end = first + slot * STEP
            if end < FS or end >= n_times:
                raise ValueError("EEG history or target outside run")
            windows.append(dict(trial_id=f"{run:03d}-{ordinal:03d}", seq=len(windows) + 1,
                                cue_sample=cue, slot=slot, start_sample=end-FS,
                                stop_sample_exclusive=end, glove_sample=end//RATIO))
    return windows


def features(eeg, ends):
    """Independent Hann spectra on [end - 512, end). No run-wide normalization."""
    if eeg.ndim != 2 or eeg.shape[0] != 61:
        raise ValueError("Expected 61 EEG channels")
    taper = np.hanning(FS)
    rows = []
    for end in ends:
        if end < FS or end > eeg.shape[1]:
            raise ValueError("Invalid EEG window")
        window = eeg[:, end-FS:end]
        if not np.isfinite(window).all():
            raise ValueError(f"Nonfinite EEG in window ending at {end}")
        if np.any(np.ptp(window, axis=1) == 0):
            raise ValueError(f"Flat EEG channel in window ending at {end}")
        window = window - window.mean(axis=0, keepdims=True)
        window -= window.mean(axis=1, keepdims=True)
        power = np.abs(np.fft.rfft(window*taper, axis=1)) ** 2
        # 1 s at 512 Hz gives integer frequency bins. Do not count 13 Hz twice.
        bands = np.concatenate([power[:, 8:13].sum(axis=1), power[:, 13:31].sum(axis=1)])
        rows.append(np.log(np.maximum(bands, np.finfo(float).tiny)))
    return np.stack(rows)


def read(path, run, calibration):
    with path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    if run in GROUPS["train"] and calibration["sha256"].get(path.name) != digest:
        raise ValueError("Reference and EEG training files disagree")
    with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
        if ([name.strip().casefold() for name in raw.ch_names[:61]] != [name.casefold() for name in EEG]
                or raw.info["sfreq"] != FS):
            raise ValueError("Expected ordered 512 Hz EEG channels")
        signals, aux = native_signals(raw)
        if aux is None or aux.shape[1] * RATIO != signals.shape[1]:
            raise ValueError("Native glove timing mismatch")
        events = cue_events(raw, Counter(map(str, raw.annotations.description)))
        windows = schedule(events, run, raw.n_times)
        ends = np.array([w["stop_sample_exclusive"] for w in windows])
        x = features(signals[:61], ends)
        grip, fingers = apply_reference(calibration, raw.ch_names, aux)
        targets = ends // RATIO
        y = grip[targets]
        details = dict(run=run, file=path.name, sha256=digest, sampling_hz=FS, glove_hz=64,
                       first_samp=int(raw.first_samp), total_cues=len(events), windows=windows,
                       valid_reference=int(np.isfinite(y).sum()), frames=len(windows),
                       trials=len(windows)//SLOTS, max_cue_rounding_s=max(
                           (w["stop_sample_exclusive"] - w["cue_sample"]) / FS
                           for w in windows if not w["slot"]))
        return Run(x, y, fingers[:, targets].T, details)


def matrix(runs):
    x = np.concatenate([r.x for r in runs])
    y = np.concatenate([r.y for r in runs])
    mask = np.isfinite(y)
    if not mask.any():
        raise ValueError("No valid reference frames")
    return x[mask], y[mask]


def fit(training, validation):
    x, y = matrix(training)
    vx, vy = matrix(validation)
    if np.ptp(y) <= 1e-8:
        raise ValueError("No variation in training grip")
    labels = np.concatenate([r.y for r in training]).reshape(-1, SLOTS)
    if not np.isfinite(labels).any(axis=0).all():
        raise ValueError("Missing training reference for a template bin")
    # Pooled across all three cue types. Uses elapsed time alone.
    template = np.nanmean(labels, axis=0)
    candidates = []
    for alpha in ALPHAS:
        model = make_pipeline(StandardScaler(), Ridge(alpha=alpha))
        model.fit(x, y)
        mae = float(np.mean(np.abs(model.predict(vx) - vy)))
        candidates.append((mae, alpha, model))
    best, chosen, model = min(candidates, key=lambda item: item[:2])
    scaler, ridge = model
    metadata = dict(fit_runs=GROUPS["train"], validation_runs=GROUPS["val"], alpha=chosen,
                    selection="minimum validation MAE before clipping", validation_mae=best,
                    candidates=[dict(alpha=a, mae=m) for m, a, _ in candidates],
                    mean=float(y.mean()), template=template.tolist(), training_frames=len(y),
                    center=scaler.mean_.tolist(), scale=scaler.scale_.tolist(),
                    coefficients=ridge.coef_.tolist(), intercept=float(ridge.intercept_))
    return model, metadata


def export(directory, batch, raw, meta):
    predictions, estimates, reference = [], [], []
    run = batch.info["run"]
    def optional(value):
        return float(value) if np.isfinite(value) else None

    for w, value, grip, digits in zip(batch.info["windows"], raw, batch.y, batch.fingers, strict=True):
        if not np.isfinite(value):
            raise ValueError("Nonfinite regression output")
        common = dict(ID, run=run, trial_id=w["trial_id"], seq=w["seq"],
                      time_s=w["stop_sample_exclusive"]/FS, duration_s=STEP/FS)
        predictions.append(dict(common, schema="eeg-hand/1", source="prediction", mode="grip",
                                side="R", values=[float(np.clip(value, 0, 1))]))
        estimates.append(dict(common, source="estimate", raw=float(value), mean=meta["mean"],
                              template=meta["template"][w["slot"]]))
        reference.append(dict(common, source="glove", grip_ref=optional(grip),
                              valid_fingers=int(np.isfinite(digits).sum()),
                              fingers=[optional(v) for v in digits]))
    for subdir, records in (("predictions", predictions), ("estimates", estimates), ("reference", reference)):
        write_rows(directory/subdir/f"R{run:02d}.jsonl", records)


def decode(data, out):
    files = discover(data, 2, "ME")
    check_split(GROUPS, files)
    if any((d/k).exists() for d in [out, out/"validation"] for k in ("predictions", "estimates", "reference")):
        raise FileExistsError("Choose a fresh M2 output directory")
    calibration = fit_reference(data)
    write_json(out/"calibration.json", calibration)
    if not calibration["usable"] or calibration["fit_runs"] != GROUPS["train"]:
        raise ValueError("Training glove calibration unsuitable")
    batches = {n: read(files[n], n, calibration) for n in GROUPS["train"] + GROUPS["val"]}
    model, meta = fit([batches[n] for n in GROUPS["train"]], [batches[n] for n in GROUPS["val"]])
    meta.update(ID, eeg_channels=EEG, window_s=1, stride_s=STEP/FS, frames_per_trial=SLOTS,
                alignment="first native glove tick >= cue, then 8 Hz. EEG end exclusive. No fitted lag.",
                features="EEG CAR, window de-mean, Hann FFT log power [8,13) then [13,30] Hz",
                versions=dict(python=platform.python_version(), mne=mne.__version__, numpy=np.__version__,
                              scipy=scipy.__version__, sklearn=sklearn.__version__),
                attribution=dict(ATTRIBUTION, changes="Calibrated glove closure and estimated it from EEG."))
    # Freeze model and validation selection before opening either held-out GDF.
    write_json(out/"model_meta.json", meta)
    print(f"Locked alpha {meta['alpha']} at validation raw MAE {meta['validation_mae']:.6f}", flush=True)
    for n in GROUPS["test"]:
        batches[n] = read(files[n], n, calibration)
    if len({b.info["sha256"] for b in batches.values()}) != len(batches):
        raise ValueError("Duplicated source GDF")
    write_json(out/"inventory.json", dict(ID, runs=[b.info for b in batches.values()]))
    write_json(out/"split.json", dict(ID, **GROUPS, trials={
        n: [w["trial_id"] for w in b.info["windows"] if w["slot"] == 0] for n, b in batches.items()}))
    timings = {}
    for group, directory in (("val", out/"validation"), ("test", out)):
        for n in GROUPS[group]:
            batch = batches[n]
            start = time.perf_counter()
            raw = model.predict(batch.x)
            timings[n] = dict(batch_s=time.perf_counter()-start, frames=len(raw))
            export(directory, batch, raw, meta)
            print(f"{group} R{n:02d}: {len(raw)} frames, {batch.info['valid_reference']} references")
    write_json(out/"inference.json", timings)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    decode(args.data, args.out)
