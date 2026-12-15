"""S02 ME. Compare EEG regressors on the same drift-corrected targets before M3."""
import argparse
from collections import Counter
from dataclasses import dataclass, replace
import hashlib
import json
from pathlib import Path
import sys

import mne
import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import finger_reference as reference
from grip_decode import ID, GROUPS, RATIO, SLOTS, STEP, Run, features, fit, schedule
from ofner import ATTRIBUTION, check_split, write_json
from ofner_gdf import EEG, FS, cue_events, discover, native_signals

# Each family gets exactly the M2 alpha grid, training-only scaling and no lag search.
FAMILIES = ("m2", "potential", "spectrum", "combined")


@dataclass
class Batch(Run):
    little_proxy: np.ndarray | None


def feature_bank(eeg, ends):
    """Use the same one-second past window in all four families."""
    original = features(eeg, ends)  # also validates shape, duration, finiteness and flatlines
    taper = np.hanning(FS)
    slow, extra = [], []
    for end in ends:
        x = eeg[:, end-FS:end]
        x = x - x.mean(axis=0)
        x -= x.mean(axis=1, keepdims=True)
        slow.append(x.reshape(61, 8, STEP).mean(axis=2).ravel())
        power = np.abs(np.fft.rfft(x*taper, axis=1))**2
        bands = np.concatenate([power[:, lo:hi].sum(axis=1)
                                for lo, hi in ((1, 4), (4, 8), (31, 46))])
        extra.append(np.log(np.maximum(bands, np.finfo(float).tiny)))
    potential = np.stack(slow)
    spectrum = np.column_stack((original, np.stack(extra)))
    return dict(m2=original, potential=potential, spectrum=spectrum,
                combined=np.column_stack((spectrum, potential)))


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def load(path):
    return json.loads(path.read_text(encoding="utf-8"))


def pool(digits):
    grip = np.ma.median(np.ma.masked_invalid(digits), axis=1).filled(np.nan)
    grip[np.isfinite(digits).sum(axis=1) < 3] = np.nan
    return grip


def read(path, run, calibration, proxy=None):
    sha = digest(path)
    if run in GROUPS["train"] and calibration["sha256"].get(path.name) != sha:
        raise ValueError("Calibration source differs from EEG training file")
    with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
        if ([s.strip().casefold() for s in raw.ch_names[:61]] != [s.casefold() for s in EEG]
                or raw.info["sfreq"] != FS):
            raise ValueError("Unexpected EEG layout or sample rate")
        eeg, aux = native_signals(raw)
        if aux is None or aux.shape[1]*RATIO != eeg.shape[1]:
            raise ValueError("Expected synchronous native 64 Hz glove")
        events = cue_events(raw, Counter(map(str, raw.annotations.description)))
        windows = schedule(events, run, raw.n_times)
        bank = feature_bank(eeg[:61], [w["stop_sample_exclusive"] for w in windows])
        digits = reference.apply_reference(calibration, raw.ch_names, aux, windows)
        grip = pool(digits)
        auxiliary = None if proxy is None else proxy(calibration, raw.ch_names, aux, windows)
        info = dict(run=run, file=path.name, sha256=sha, sampling_hz=FS, glove_hz=64,
                    first_samp=int(raw.first_samp), total_cues=len(events), windows=windows,
                    frames=len(windows), trials=len(windows)//SLOTS,
                    valid_reference=int(np.isfinite(grip).sum()))
        return Batch(bank, grip, digits, info, auxiliary)


def stats(y, pred):
    y, pred = np.asarray(y), np.asarray(pred)
    if y.shape != pred.shape or y.ndim != 1:
        raise ValueError("Expected equal-length vectors")
    mask = np.isfinite(y)
    y, pred = y[mask], pred[mask]
    if not np.isfinite(pred).all():
        raise ValueError("Nonfinite prediction")
    return dict(valid=len(y), total=len(mask), seconds=len(y)*STEP/FS,
                mae=float(np.abs(y-pred).mean()) if len(y) else None,
                r=float(np.corrcoef(y, pred)[0, 1]) if len(y) and min(np.ptp(y), np.ptp(pred)) > 1e-10 else None)


def predict(bank, meta):
    x = bank[meta["family"]]
    result = ((x - meta["center"]) / meta["scale"]) @ meta["coefficients"] + meta["intercept"]
    if not np.isfinite(result).all():
        raise ValueError("Invalid model output")
    return result


def select(training, validation, column=None):
    def target(batch):
        if column is None:
            return batch.y
        if column == "little_proxy":
            if batch.little_proxy is None or np.isfinite(batch.fingers[:, 4]).any():
                raise ValueError("Expected a separate activity proxy and no usable fifth reference")
            return batch.little_proxy
        return batch.fingers[:, column]

    def inputs(batches, family):
        return [replace(b, x=b.x[family], y=target(b)) for b in batches]

    models, comparison = {}, {}
    for family in FAMILIES:
        train, val = inputs(training, family), inputs(validation, family)
        model, meta = fit(train, val)
        meta.update(family=family)
        prediction = np.concatenate([predict(b.x, meta) for b in validation])
        np.testing.assert_allclose(prediction, model.predict(np.vstack([b.x for b in val])),
                                   rtol=1e-10, atol=1e-10)
        models[family] = meta
        comparison[family] = dict(alpha=meta["alpha"], grid=meta["candidates"],
                                  **stats(np.concatenate([v.y for v in val]), prediction))
    chosen = min(FAMILIES, key=lambda name: comparison[name]["mae"])
    return dict(chosen=chosen, validation=comparison, model=models[chosen], baseline=models["m2"])


def validate(data, out):
    files = discover(data, 2, "ME")
    check_split(GROUPS, files)
    if (out/"closure.json").exists():
        raise FileExistsError("Choose an unused output directory")
    cal = reference.fit_reference(data)
    batches = [read(files[n], n, cal) for n in GROUPS["train"] + GROUPS["val"]]
    if len({r.info["sha256"] for r in batches}) != len(batches):
        raise ValueError("Duplicate development file")
    selection = select(batches[:len(GROUPS["train"])], batches[len(GROUPS["train"]):])
    write_json(out/"calibration.json", cal)
    write_json(out/"closure.json", dict(ID, split=GROUPS, eeg_channels=EEG,
               attribution=dict(ATTRIBUTION, changes="Calibrated relative hand motion and fitted EEG regressors."),
               calibration_sha256=digest(out/"calibration.json"),
               data_sha256={r.info["file"]: r.info["sha256"] for r in batches}, **selection))
    for family, result in selection["validation"].items():
        print(family, {k: v for k, v in result.items() if k != "grid"})
    print("Locked on validation:", selection["chosen"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        validate(args.data, args.out)
