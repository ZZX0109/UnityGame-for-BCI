"""Lee et al., 2022. Predict the cued digit from the first three seconds of scalp EEG.

Pilot: R01 only for fitting/selection, R02 evaluation. Full study: R01-06 fit,
R07-08 select, R09-10 test. No glove or measured angle is available.
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys

import numpy as np
from scipy.io import loadmat
from scipy.signal import butter, lfilter, sosfilt
from scipy.special import softmax
from scipy.spatial.distance import cdist
from sklearn.linear_model import LogisticRegression
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import uhd_fetch
from uhd_score import FINGERS, MODELS, RUNS

FS = 600
MONTAGE = "montage_256_left_hemisphere.mat"
MONTAGE_SHA = "3a639170e485bb03cd131d68a0b212a5cc0233f2e567cba5d36fa0d6ebe67063"
BANDS = ((8, 13), (13, 20), (20, 30))
SOURCE = dict(dataset="LeeUHD", subject="S2", hand="right", modality="scalp EEG",
              study="https://doi.org/10.3389/fnins.2022.1009878",
              data="https://osf.io/4dwjt/", dictionary="https://api.osf.io/v2/wikis/rdcwh/content/",
              sampling_hz=FS, cue_codes=dict(zip(range(2, 7), FINGERS)), glove=False,
              note="Visually instructed digit only. Feedback avatar and cues may affect results.")


def check(ok, message):
    if not ok:
        raise ValueError(message)


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def save(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("x", encoding="utf8") as f:
        json.dump(data, f, allow_nan=False, indent=1)


def schedule(clock, events):
    check(clock.ndim == 1 and clock.shape == events.shape and len(clock) > FS
          and np.allclose(clock, np.arange(len(clock))/FS, atol=1e-8, rtol=0),
          "Expected continuous zero-based 600 Hz clock")
    check(np.isin(events, np.arange(8)).all(), "Unexpected trigger")
    changes = np.flatnonzero(np.diff(events, prepend=0) != 0)
    codes = events[changes].astype(int)
    active = (codes >= 2) & (codes <= 6)
    starts, labels = changes[active], codes[active]-2
    lengths = np.diff(np.r_[changes, len(events)])[active]
    check(len(starts) == 25 and np.all(np.bincount(labels, minlength=5) == 5)
          and np.all(lengths == 5*FS), "Expected five full extensions per finger")
    check(starts[0] >= 3*FS and np.all(np.diff(starts) >= 8*FS)
          and (changes[codes == 1] < starts[0]).all()
          and (changes[codes == 7] >= starts[-1]+5*FS).all(), "Unexpected event order")
    return starts, labels


def read(data, run):
    path = data/f"S2_run{run}.mat"
    sha = uhd_fetch.verify(path, run)
    mat = {k.rstrip("\x00"): v for k, v in loadmat(path).items() if not k.startswith("__")}
    check(set(mat) == {"y", "SR"} and mat["SR"].size == 1 and mat["SR"].item() == FS,
          "Unexpected MAT variables or sample rate")
    m = mat["y"]
    check(m.ndim == 2 and m.shape[0] == 258 and m.dtype == np.float64, "Wrong montage")
    starts, labels = schedule(m[0], m[-1])
    return m[1:-1], starts, labels, sha


def power(x):
    return np.log(np.maximum(1e-12, np.var(x, axis=-1)))


def laplacian(data):
    """Subtract the four nearest sensors by inverse-distance weighted interpolation."""
    path = data/MONTAGE
    check(digest(path) == MONTAGE_SHA, "Changed S2 electrode coordinates")
    positions = loadmat(path)["pos_256"]
    check(positions.shape == (256, 3) and np.isfinite(positions).all(), "Missing positions")
    d = cdist(positions, positions)
    ids = np.argsort(d, axis=1)[:, 1:5]
    weights = 1./np.take_along_axis(d, ids, axis=1)
    projection = np.eye(256)
    np.put_along_axis(projection, ids, -weights/weights.sum(axis=1, keepdims=True), axis=1)
    return projection


def compute(eeg, starts, projection):
    """No steady-state run statistics. Each decision reads exactly [-3, +3) seconds."""
    check(eeg.ndim == 2 and eeg.shape[0] == 256 and len(starts) > 0, "Expected 256 scalp channels")
    check(starts[0] >= 3*FS and starts[-1]+3*FS <= eeg.shape[1] and
          (np.diff(starts) >= 6*FS).all(), "Truncated or overlapping windows")
    filters = [butter(4, (a, b), fs=FS, btype="bandpass", output="sos")
               for a, b in ((8, 30), *BANDS, (.5, 7))]
    rows = []
    for t in starts:
        # The 60 Hz common component is large. Two causal ten-point boxcars suppress its harmonics.
        x = eeg[:, t-3*FS:t+3*FS]
        check(np.isfinite(x).all(), "Nonfinite scalp samples")
        x = x - x.mean(axis=0)
        x -= x[:, :1].copy()
        for _ in range(2):
            x = lfilter(np.full(10, .1), [1.], x, axis=1)
        broad, mu, beta1, beta2, slow = (sosfilt(sos, x, axis=1) for sos in filters)
        # Median reference after line suppression, insensitive to single-channel offsets.
        for band in (broad, mu, beta1, beta2, slow):
            band -= np.median(band, axis=0)
        p = 3*FS
        bands = (mu, beta1, beta2)
        local = np.concatenate([power(projection @ b[:, p:]) for b in bands])
        task = np.concatenate([power(b[:, p+FS//2:]) for b in bands])
        before = np.concatenate([power(b[:, p-2*FS:p]) for b in bands])
        dynamic = np.concatenate([power(block) for b in bands
                                  for block in np.split(b[:, p:], 3, axis=1)])
        # No sample from the post-cue period is allowed into the pre-cue negative control.
        slow_epoch = slow[:, p:p+2*FS].reshape(256, 10, -1).mean(axis=-1)
        slow_epoch -= slow[:, p-FS//2:p].mean(axis=1, keepdims=True)
        rows.append(dict(broadband=power(broad[:, p:]), precue=power(broad[:, p-2*FS:p]),
                         bands=task, relative=task-before, dynamic=dynamic, slow=slow_epoch.ravel(),
                         local=local))
    return {k: np.stack([row[k] for row in rows]) for k in rows[0]}


def fit(x, y):
    check(len(x) == len(y) and set(y) == set(range(5)), "Expected five training classes")
    center = np.median(x, axis=0)
    scale = np.maximum(1e-6, np.median(np.abs(x-center), axis=0)*1.4826)
    z = np.clip((x-center)/scale, -4., 4.)
    clf = LogisticRegression(C=10./x.shape[1], class_weight="balanced", max_iter=2000)
    clf.fit(z, y)
    return dict(center=center.tolist(), scale=scale.tolist(),
                coef=clf.coef_.tolist(), intercept=clf.intercept_.tolist())


def predict(models, features):
    out = {}
    for name, m in models.items():
        z = np.clip((features[name]-m["center"])/m["scale"], -4., 4.)
        out[name] = softmax(z @ np.asarray(m["coef"]).T + m["intercept"], axis=1)
    out["spectral"] = np.mean([out[k] for k in ("broadband", "bands", "relative", "dynamic", "local")], axis=0)
    out["combined"] = (out["spectral"]+out["slow"])/2
    return out


def select(y, probs):
    candidates = ("broadband", "bands", "relative", "dynamic", "slow", "local", "spectral", "combined")
    correct = {k: int((probs[k].argmax(axis=1) == y).sum()) for k in candidates}
    return max(correct, key=correct.get), correct


def collect(data, runs):
    sets, labels, clocks, hashes = [], [], [], {}
    project = laplacian(data)
    for run in runs:
        x, starts, y, sha = read(data, run)
        check(sha not in hashes.values(), "Repeated recording")
        sets.append(compute(x, starts, project))
        labels.extend(y)
        clocks.extend(dict(subject="S2", run=run, seq=i, trial_id=f"S2-R{run:02}-{i:03}",
                           cue_sample=int(t), stop_sample_exclusive=int(t)+3*FS)
                      for i, t in enumerate(starts, 1))
        hashes[f"S2_run{run}.mat"] = sha
        del x
    return ({k: np.vstack([bank[k] for bank in sets]) for k in sets[0]},
            np.asarray(labels), clocks, hashes)


def train(features, y):
    return {k: fit(v, y) for k, v in features.items()}


def cross_validate(features, y):
    """Only R01 for the pilot. Withhold consecutive five-trial groups, never split windows."""
    check(len(y) == 25, "Pilot calibration requires one run")
    predictions = {}
    for fold in range(5):
        val = np.arange(len(y))//5 == fold
        model = train({k: v[~val] for k, v in features.items()}, y[~val])
        prob = predict(model, {k: v[val] for k, v in features.items()})
        for k, v in prob.items():
            predictions.setdefault(k, []).append(v)
    return {k: np.vstack(v) for k, v in predictions.items()}


def write(directory, clocks, probs, selected, y):
    outputs = []
    for i, key in enumerate(clocks):
        ps = {name: probs[selected if name == "selected" else name][i] for name in MODELS}
        outputs.append(dict(key, predictions={k: FINGERS[p.argmax()] for k, p in ps.items()},
                            probabilities={k: p.tolist() for k, p in ps.items()}))
    refs = [dict(key, cue=FINGERS[label]) for key, label in zip(clocks, y, strict=True)]
    directory.mkdir(exist_ok=False, parents=True)
    for name, rows in (("predictions", outputs), ("reference", refs)):
        with (directory/(name+".jsonl")).open("x", encoding="utf8") as f:
            f.writelines(json.dumps(row, allow_nan=False)+"\n" for row in rows)


def lock(data, root, pilot):
    file = root/("pilot-model.json" if pilot else "full-model.json")
    check(not file.exists(), "Model already frozen")
    runs = (1,) if pilot else range(1, 7)
    x, y, _, sources = collect(data, runs)
    models = train(x, y)
    if pilot:
        probs = cross_validate(x, y)
    else:
        val, y, clocks, validation = collect(data, RUNS["validation"])
        check(not set(validation.values()) & set(sources.values()), "Duplicate validation")
        sources.update(validation)
        probs = predict(models, val)
    selected, counts = select(y, probs)
    save(file, dict(SOURCE, selection="Maximize correct, ties favor earlier candidate",
                    training=list(runs), validation="R01 blocked fivefold" if pilot else [7, 8],
                    test=RUNS["pilot" if pilot else "test"], candidates=counts, selected=selected,
                    sources=sources, montage_sha256=MONTAGE_SHA, models=models))
    save(file.with_suffix(".lock"), dict(script=digest(Path(__file__)), sha256=digest(file)))
    if not pilot:
        write(root/"validation", clocks, probs, selected, y)
    print("Locked", selected, counts)


def evaluate(data, root, pilot):
    split = "pilot" if pilot else "test"
    check(not (root/split).exists(), "Already evaluated")
    file = root/("pilot-model.json" if pilot else "full-model.json")
    locked = json.loads(file.with_suffix(".lock").read_bytes())
    check(locked == dict(script=digest(Path(__file__)), sha256=digest(file)), "Changed model or code")
    model = json.loads(file.read_bytes())
    check(model["test"] == list(RUNS[split]) and all(
        digest(data/k) == v for k, v in model["sources"].items()), "Changed input or split")
    x, y, clocks, sources = collect(data, RUNS[split])
    check(not set(sources.values()) & set(model["sources"].values()), "Duplicate test")
    probs = predict(model["models"], x)
    write(root/split, clocks, probs, model["selected"], y)
    save(root/split/"sources.json", dict(sources=sources, model_lock=digest(file.with_suffix(".lock")),
                                        selected=model["selected"]))
    print("Scored", split, len(clocks), model["selected"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=("lock", "evaluate"))
    parser.add_argument("--pilot", action="store_true", help="One-run calibration and R02 check")
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        (lock if args.stage == "lock" else evaluate)(args.data, args.root, args.pilot)
