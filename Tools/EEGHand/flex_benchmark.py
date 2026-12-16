"""Miller fingerflex engineering benchmark. Intracranial ECoG only, never pooled with scalp EEG."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import sys
import zipfile

import numpy as np
from scipy.io import loadmat
from sklearn.linear_model import Ridge, LogisticRegression
from sklearn.preprocessing import StandardScaler
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
from fetch_fingerflex import verify, SHA1

FS, STEP, SLOTS = 1000, 125, 16
RECORDS = ("bp", "cc", "ht", "jc", "jp", "mv", "wc", "wm", "zt")
TRAIN, VAL, TEST = slice(0, 90), slice(90, 120), slice(120, 150)
BANDS = ((8, 13), (13, 31), (70, 111), (125, 176))
ALPHAS = (10, 100, 1000, 10000)
DATASET = "MillerECoG"
ORIGIN = dict(dataset=DATASET, modality="ECoG", archive_sha1=SHA1,
              source="https://purl.stanford.edu/zk881ps0522", author="Kai J. Miller (2019)",
              license="https://creativecommons.org/licenses/by-sa/4.0/",
              changes="Cue segmentation, normalized digit trajectories, classification, regression and playback.")


def save(path, obj):
    path.parent.mkdir(exist_ok=True, parents=True)
    path.write_text(json.dumps(obj, allow_nan=False, indent=2)+"\n", encoding="utf8")


def write_rows(path, rows):
    path.parent.mkdir(exist_ok=True, parents=True)
    path.write_text("".join(json.dumps(r, allow_nan=False)+"\n" for r in rows), encoding="utf8")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def read(z, record, fields):
    # Never extract arbitrary paths or run any code distributed with the archive.
    name = f"fingerflex/data/{record}/{record}_fingerflex.mat"
    data = loadmat(io.BytesIO(z.read(name)), variable_names=fields, squeeze_me=True)
    if any(k not in data for k in fields):
        raise ValueError(f"Missing fields in {name}")
    return data


def schedule(cue):
    """A trial is one positive run of the original cue vector. Never use the derived stim file."""
    if cue.ndim != 1 or not np.isin(cue, np.arange(6)).all():
        raise ValueError("Unexpected cue stream")
    starts = np.flatnonzero((cue > 0) & (np.r_[0, cue[:-1]] != cue))
    ends = np.flatnonzero((cue > 0) & (np.r_[cue[1:], 0] != cue)) + 1
    if len(starts) != 150:
        raise ValueError(f"Expected 150 original trials, found {len(starts)}")
    if (starts[0] < FS or np.any(ends-starts < 2*FS) or np.any(np.diff(starts) < 3*FS)
            or ends[-1] >= len(cue)):
        raise ValueError("Truncated cue or overlapping histories")
    return starts, cue[starts].astype(int)


def displacements(glove, starts):
    """Use only each digit's own raw samples. A 25 Hz sample is repeated on the 1 kHz clock."""
    if glove.ndim != 2 or glove.shape[1] != 5:
        raise ValueError("Expected five flexion channels")
    x = glove.astype(float, copy=True)
    x[((x == 0) | ~np.isfinite(x)).all(axis=1)] = np.nan
    x[~np.isfinite(x)] = np.nan
    times = starts[:, None] + STEP * np.arange(1, SLOTS+1)
    # Last available recorded value at each update, never interpolate from the future.
    baseline = np.stack([x[t-640:t-120:40] for t in starts])
    neutral = np.ma.median(np.ma.masked_invalid(baseline), axis=1).filled(np.nan)
    neutral[np.isfinite(baseline).sum(axis=1) < 11] = np.nan
    return x[times] - neutral[:, None, :]


def references(glove, starts, gains):
    scale = np.asarray(gains)
    if scale.shape != (5,) or not np.isfinite(scale).all() or (scale <= 0).any():
        raise ValueError("Invalid flexion gains")
    return np.clip(displacements(glove, starts)/scale, 0., 1.)


def calibrate(glove, starts, labels):
    if len(starts) != 90 or len(labels) != 90:
        raise ValueError("Only the first 90 training trials may calibrate glove ranges")
    positive = np.maximum(displacements(glove, starts), 0.)
    gains, quality = [], []
    for i in range(5):
        active = positive[labels == i+1, :, i]
        other = positive[labels != i+1, :, i]
        if len(active) < 5 or np.isfinite(active).mean() < .9 or np.isfinite(other).mean() < .9:
            raise ValueError(f"Not enough calibration data for digit {i+1}")
        peak = np.nanpercentile(active, 90, axis=1)
        background = np.nanpercentile(other, 90, axis=1)
        gain = float(np.nanmedian(peak))
        noise = float(np.nanmedian(background))
        if not np.isfinite(gain+noise) or gain <= max(1., 2*noise):
            raise ValueError(f"Insufficient independent response for digit {i+1}")
        gains.append(gain)
        quality.append(dict(digit=i+1, train_trials=len(active), median_peak=gain, other_peak=noise))
    return gains, quality


def features(signal, starts):
    """Causal features. No glove values, cue identities or event indices in the design matrix."""
    if signal.ndim != 2 or signal.shape[1] < 2:
        raise ValueError("Invalid ECoG channel layout")
    # Four adjacent 250 ms blocks, advanced by 125 ms. At every step use only [end-1s,end).
    offsets = np.arange(-FS+STEP, 2*FS-STEP, STEP)
    taper = np.hanning(250)
    spectra = []
    for t in starts:
        if t < FS or t+2*FS > len(signal):
            raise ValueError("Short neural window")
        frames = signal[(t+offsets)[:, None]+np.arange(250)].astype(float, copy=False)
        if not np.isfinite(frames).all():
            raise ValueError("Nonfinite ECoG input")
        frames -= frames.mean(axis=2, keepdims=True)
        frames -= frames.mean(axis=1, keepdims=True)
        power = np.abs(np.fft.rfft(frames*taper[None, :, None], axis=1))**2
        # FFT bins are 4 Hz apart. Exclude 60 Hz and its 120 Hz harmonic.
        bands = [power[:, (lo+3)//4:(hi+3)//4].sum(axis=1) for lo, hi in BANDS]
        spectra.append(np.log(np.maximum(np.stack(bands, axis=1), 1e-20)))
    blocks = np.stack(spectra)
    recent = blocks[:, 6:6+SLOTS]
    history = np.stack([blocks[:, i:i+SLOTS] for i in (0, 2, 4, 6)], axis=2)
    low = history.mean(axis=2)[:, :, :2]
    high = history[:, :, :, 2:].mean(axis=3)
    return {key: v.reshape(*v.shape[:2], -1) for key, v in
            (("low", low), ("recent", recent), ("high_history", high))}


def flatten(x):
    return x.reshape(-1, x.shape[-1])


def apply(meta, x):
    x = (x - meta["center"]) / meta["scale"]
    return x @ np.array(meta["coef"]).T + meta["intercept"]


def params(scaler, model, family):
    return dict(family=family, center=scaler.mean_.tolist(), scale=scaler.scale_.tolist(),
                coef=model.coef_.tolist(), intercept=model.intercept_.tolist())


def train_regressor(bank, y):
    # Each lane uses its own valid rows. A sixth, global-mean model is the copy control.
    targets = np.concatenate((y, y.mean(axis=2, keepdims=True)), axis=2)
    choices = []
    for i in range(6):
        train, val = targets[TRAIN, :, i].ravel(), targets[VAL, :, i].ravel()
        valid, observed = np.isfinite(train), np.isfinite(val)
        if not valid.any() or not observed.any() or np.ptp(train[valid]) == 0:
            raise ValueError("Missing or constant calibration target")
        candidates = []
        for name, family in bank.items():
            tx = flatten(family[TRAIN])[valid]
            vx = flatten(family[VAL])[observed]
            scale = StandardScaler().fit(tx)
            x = scale.transform(tx)
            for alpha in ALPHAS:
                reg = Ridge(alpha=alpha).fit(x, train[valid])
                pred = reg.predict(scale.transform(vx))
                loss = float(np.mean(np.abs(pred-val[observed])))
                candidates.append((dict(family=name, alpha=alpha, validation_mae=loss),
                                   params(scale, reg, name)))
        rule, model = min(candidates, key=lambda item: item[0]["validation_mae"])
        choices.append(dict(model, **rule, candidates=[r for r, _ in candidates],
                            fit_frames=int(valid.sum())))
    return choices


def classify(model, bank):
    # Classification is a separate first-second endpoint. Never feed this result to regression.
    features = bank[model["family"]][:, 4:8].mean(axis=1)
    return np.asarray(model["classes"])[apply(model, features).argmax(axis=1)]


def train_classifier(bank, labels):
    if set(labels[TRAIN]) != {1, 2, 3, 4, 5}:
        raise ValueError("Missing training cue class")
    candidates = []
    for name, values in bank.items():
        x = values[TRAIN, 4:8].mean(axis=1)
        scale = StandardScaler().fit(x)
        clf = LogisticRegression(C=.1, class_weight="balanced", max_iter=1500).fit(
            scale.transform(x), labels[TRAIN])
        model = dict(params(scale, clf, name), classes=clf.classes_.tolist())
        validation = classify(model, bank)[VAL]
        model["validation_correct"] = int((validation == labels[VAL]).sum())
        candidates.append(model)
    return dict(base=candidates[0], selected=max(candidates, key=lambda x: x["validation_correct"]),
                validation={m["family"]: m["validation_correct"] for m in candidates})


def infer(models, bank):
    regression = np.stack([apply(m, bank[m["family"]]) for m in models["regression"]], axis=-1)
    if not np.isfinite(regression).all():
        raise ValueError("Nonfinite estimates")
    return regression, classify(models["selected"], bank), classify(models["base"], bank)


def lock(z, root):
    if root.exists() and any(root.iterdir()):
        raise FileExistsError("Use an empty Miller output folder")
    selection = dict(ORIGIN, candidates=RECORDS, train=[1, 90], validation=[91, 120], test=[121, 150],
                     rule="150 intact cue intervals. All five sensors must respond in training. "
                          "No selection on test scores. First eligible right hand for display.",
                     qualified={}, excluded={})
    save(root/"protocol.json", selection)
    for record in RECORDS:
        data = read(z, record, ("data", "cue", "flex", "locs"))
        try:
            starts, labels = schedule(data["cue"])
            if not len(data["cue"]) == len(data["data"]) == len(data["flex"]):
                raise ValueError("Unequal clocks")
            # The MATLAB payload is one continuous matrix. Slice before any fitting or processing.
            cut = starts[TEST.start]-FS
            glove = data["flex"][:cut]
            gains, quality = calibrate(glove, starts[TRAIN], labels[TRAIN])
        except ValueError as exc:
            selection["excluded"][record] = str(exc)
            print(record, exc, flush=True)
            continue
        neural = data["data"][:cut]
        bank = features(neural, starts[:TEST.start])
        y = references(glove, starts[:TEST.start], gains)
        # Contralateral movement. Only left-grid records with consistent x coordinates can drive R.
        left_grid = record in ("bp", "ht", "jc", "jp", "mv", "wc", "zt")
        eligible = left_grid and np.median(data["locs"][:, 0]) < 0
        models = dict(ORIGIN, record=record, gains=gains, calibration=quality, right=bool(eligible),
                      channels=neural.shape[1], fit_stop_exclusive=int(cut),
                      regression=train_regressor(bank, y), **train_classifier(bank, labels[:TEST.start]))
        path = root/record/"model.json"
        save(path, models)
        selection["qualified"][record] = sha(path)
        if eligible:
            selection.setdefault("display", record)
        print(record, "validation correct", models["validation"], flush=True)
        del data, glove, neural
    if "display" not in selection:
        raise ValueError("No verified right-hand recording")
    save(root/"lock.json", selection)


def playback(root, record, starts, raw):
    """Preserve intervals but remove the training/validation prefix from the playback clock."""
    origin = int(starts[0]-FS)
    identity = dict(dataset=DATASET, session="ME", subject=record)
    windows, predictions = [], []
    for i, start in enumerate(starts):
        for j in range(SLOTS):
            end = int(start+STEP*(j+1))
            key = dict(trial_id=f"{record}-{TEST.start+1+i:03d}", seq=len(windows)+1)
            windows.append(dict(key, slot=j, cue_sample=int(start), start_sample=end-FS,
                                stop_sample_exclusive=end, glove_sample=end))
            predictions.append(dict(identity, **key, schema="eeg-hand/1", source="prediction",
                                    mode="fingers", run=1, time_s=(end-origin)/FS, duration_s=STEP/FS,
                                    side="R", values=np.clip(raw[i, j, :5], 0., 1.).tolist()))
    save(root/"inventory.json", dict(identity, modality="ECoG", runs=[
        dict(run=1, origin_sample=origin, sampling_hz=FS, windows=windows)]))
    write_rows(root/"predictions/R01.jsonl", predictions)


def evaluate(z, root):
    manifest = json.loads((root/"lock.json").read_bytes())
    if (manifest["archive_sha1"] != SHA1 or manifest["test"] != [121, 150] or
            manifest["display"] not in manifest["qualified"]):
        raise ValueError("Unexpected lock file")
    for record, digest in manifest["qualified"].items():
        if record not in RECORDS or sha(root/record/"model.json") != digest:
            raise ValueError("Model changed after validation")
        if (root/record/"test.jsonl").exists():
            raise FileExistsError("Held-out predictions already exist")
    for record in manifest["qualified"]:
        models = json.loads((root/record/"model.json").read_bytes())
        data = read(z, record, ("data", "cue", "flex"))
        starts, labels = schedule(data["cue"])
        starts, labels = starts[TEST], labels[TEST]
        if (data["data"].shape[1] != models["channels"]
                or models["fit_stop_exclusive"] != starts[0]-FS or models["record"] != record):
            raise ValueError("Inconsistent neural split or layout")
        signal = data["data"]
        bank = features(signal, starts)
        raw, predicted, base = infer(models, bank)
        if record == manifest["display"]:
            if not models["right"]:
                raise ValueError("Right-hand playback requires confirmed laterality")
            playback(root, record, starts, raw)
        # These rows include references and must never be accepted as a playback stream.
        ref = references(data["flex"], starts, models["gains"])
        rows = []
        for i, start in enumerate(starts):
            for j in range(SLOTS):
                rows.append(dict(trial=TEST.start+i+1, slot=j, stop=int(start+STEP*(j+1)),
                                 cue=int(labels[i]), predicted=int(predicted[i]), base_predicted=int(base[i]),
                                 raw=raw[i, j, :5].tolist(), copy=float(raw[i, j, 5]),
                                 ref=[float(v) if np.isfinite(v) else None for v in ref[i, j]]))
        write_rows(root/record/"test.jsonl", rows)
        print(record, len(rows), "frames", int((predicted == labels).sum()), "correct trials", flush=True)
        del data, signal


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--archive", type=Path, required=True)
    p.add_argument("--root", type=Path, required=True)
    p.add_argument("--evaluate-frozen", action="store_true")
    args = p.parse_args()
    verify(args.archive)
    with zipfile.ZipFile(args.archive) as archive, threadpool_limits(limits=1):
        (evaluate if args.evaluate_frozen else lock)(archive, args.root)
