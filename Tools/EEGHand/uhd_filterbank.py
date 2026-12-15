"""M3c full Lee S2 experiment. Freeze R01-06 classification parameters before scoring R09-10."""
import argparse
import json
from pathlib import Path
import sys

import numpy as np
from scipy.io import loadmat
from scipy.linalg import eigh
from scipy.signal import butter, lfilter, sosfilt
from scipy.spatial.distance import cdist
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import uhd_decode as core
from uhd_decode import FS, check, digest, save

# No model trained on pre-cue data is eligible for selection.
CANDIDATES = ("broadband", "relative", "spectral", "combined", "regional", "logcov",
              "csp", "spatial_vote", "regional_change", "cov_change", "relative_vote")
TRAIN = (1, 2, 3, 4, 5, 6)
VAL = (7, 8)
TEST = (9, 10)
BANDS = ((8, 13), (13, 20), (20, 30))


def projection(positions, n=32):
    """Choose a spatial grid from electrode coordinates only. No EEG or class inputs."""
    check(positions.shape == (256, 3) and np.isfinite(positions).all(), "Bad electrode coordinates")
    # Exclude the outer rim and concentrate on the central portion of the left array.
    x, y, z = positions.T
    mask = (x < 0) & (np.abs(y) <= 45) & (z >= 25)
    check(mask.sum() >= n, "Insufficient central electrodes")
    distance = cdist(positions, positions)
    center = np.linalg.norm(positions - positions[mask].mean(axis=0), axis=1)
    keep = [int(np.argmin(np.where(mask, center, np.inf)))]
    for _ in range(n-1):
        keep.append(int(np.argmax(np.where(mask, distance[keep].min(axis=0), -1))))
    check(len(set(keep)) == n, "Repeated electrode")
    spatial = np.exp(-.5 * (distance[keep]/9.)**2) * mask
    spatial /= spatial.sum(axis=1, keepdims=True)
    # The resulting filter rejects common mode independently for each sample.
    spatial -= spatial.mean(axis=0)
    return spatial, keep


def covariance(x):
    centered = x-x.mean(axis=1, keepdims=True)
    c = centered @ centered.T
    trace = np.trace(c)
    check(np.isfinite(trace) and trace > 0, "Invalid band covariance")
    return c/trace


def regional(eeg, starts, matrix):
    """Fixed bands, windows and projection. Only history [-3, +3) enters the classifier."""
    check(len(starts) and starts[0] >= 3*FS and starts[-1]+3*FS <= eeg.shape[1]
          and np.all(np.diff(starts) >= 6*FS), "Invalid EEG times")
    filters = [butter(4, (lo, hi), fs=FS, btype="bandpass", output="sos") for lo, hi in BANDS]
    features, cov, baseline, relative = [], [], [], []
    for t in starts:
        v = matrix @ eeg[:, t-3*FS:t+3*FS]
        v -= v[:, :1].copy()
        for _ in range(2):
            v = lfilter(np.full(10, .1), [1.], v, axis=1)
        powers, matrices, rest_matrices, changes = [], [], [], []
        for sos in filters:
            filtered = sosfilt(sos, v, axis=1)
            # Split early execution from sustained extension.
            task = filtered[:, 3*FS+FS//4:]
            rest = filtered[:, FS:3*FS]
            for segment in (task[:, :3*FS//2], task[:, 3*FS//2:]):
                p = core.power(segment)
                powers.extend(p - p.mean())
                changes.extend(p - core.power(rest))
            matrices.append(covariance(task))
            rest_matrices.append(covariance(rest))
        features.append(powers)
        cov.append(matrices)
        relative.append(changes)
        baseline.append(rest_matrices)
    return np.asarray(features), np.stack(cov), np.asarray(relative), np.stack(baseline)


def logmap(cov):
    n = cov.shape[-1]
    values, vectors = np.linalg.eigh(.95*cov + .05*np.eye(n)/n)
    log = (vectors*np.log(values)[..., None, :]) @ vectors.swapaxes(-2, -1)
    i, j = np.triu_indices(n)
    return (log[..., i, j]*np.where(i == j, 1., np.sqrt(2.))).reshape(len(cov), -1)


def spatial_filters(cov, y):
    """One-vs-rest regularized CSP, two extreme pairs per class and band."""
    check(len(cov) == len(y) and set(y) == set(range(5)), "Missing training class")
    n = cov.shape[-1]
    bands = []
    for band in cov.transpose(1, 0, 2, 3):
        filters = []
        for k in range(5):
            a, b = [set_.mean(axis=0)*.9 + .1*np.eye(n)/n for set_ in (band[y == k], band[y != k])]
            _, vectors = eigh(a, a+b)
            filters.extend(vectors[:, [0, 1, -2, -1]].T)
        bands.append(filters)
    return np.stack(bands)


def csp_power(cov, filters):
    p = np.einsum("bfi,nbij,bfj->nbf", filters, cov, filters, optimize=True)
    return np.log(np.maximum(p, 1e-15)).reshape(len(cov), -1)


def extract(data, run):
    eeg, starts, y, sha = core.read(data, run)
    lap = core.laplacian(data)
    spatial, _ = projection(loadmat(data/core.MONTAGE)["pos_256"])
    bank = core.compute(eeg, starts, lap)
    bank["regional"], cov, bank["regional_change"], baseline = regional(eeg, starts, spatial)
    bank["logcov"] = logmap(cov)
    bank["cov_change"] = bank["logcov"] - logmap(baseline)
    return bank, cov, y, starts, sha


def collect(data, runs):
    banks, matrices, labels, clocks, sources = [], [], [], [], {}
    for run in runs:
        bank, cov, y, starts, sha = extract(data, run)
        check(sha not in sources.values(), "Repeated EEG")
        sources[f"S2_run{run}.mat"] = sha
        banks.append(bank)
        matrices.append(cov)
        labels.extend(y)
        clocks.extend(dict(subject="S2", run=run, seq=i, trial_id=f"S2-R{run:02}-{i:03}",
                           cue_sample=int(t), stop_sample_exclusive=int(t)+3*FS)
                      for i, t in enumerate(starts, 1))
        print(f"R{run:02} complete, {len(y)} decisions", flush=True)
    return ({k: np.vstack([b[k] for b in banks]) for k in banks[0]},
            np.vstack(matrices), np.array(labels), clocks, sources)


def fit(x, c, y):
    w = spatial_filters(c, y)
    return dict(models=core.train(dict(x, csp=csp_power(c, w)), y), filters=w.tolist())


def infer(params, x, c):
    z = dict(x, csp=csp_power(c, np.array(params["filters"])))
    p = core.predict(params["models"], z)
    p["spatial_vote"] = np.mean([p[k] for k in ("spectral", "regional", "logcov", "csp")], axis=0)
    p["relative_vote"] = np.mean([p[k] for k in ("relative", "regional_change", "cov_change")], axis=0)
    return p


def hits(probs, y):
    return {k: int((probs[k].argmax(axis=1) == y).sum()) for k in CANDIDATES}


def subset(x, keep):
    return {k: v[keep] for k, v in x.items()}


def loo(x, c, y):
    check(len(y) == len(TRAIN)*25, "Incomplete training runs")
    results = []
    for run in TRAIN:
        mask = np.arange(len(y))//25 == run-1
        params = fit(subset(x, ~mask), c[~mask], y[~mask])
        p = infer(params, subset(x, mask), c[mask])
        results.append(hits(p, y[mask]))
    return results


def code_hashes():
    return {p.name: digest(p) for p in (Path(__file__), Path(core.__file__))}


def lock(data, root):
    file = root/"spatial.json"
    check(not file.exists() and not (root/"validation").exists(), "Use a fresh output folder")
    x, c, y, _, src = collect(data, TRAIN)
    params = fit(x, c, y)
    cv = loo(x, c, y)
    v, vc, vy, clocks, val_src = collect(data, VAL)
    check(not set(src.values()) & set(val_src.values()), "Repeated validation EEG")
    prob = infer(params, v, vc)
    valid = hits(prob, vy)
    # Each training trial receives exactly one cross-fitted prediction. Give the later
    # validation runs equal aggregate weight to all six cross-validation folds.
    score = {k: sum(row[k] for row in cv) + 3*valid[k] for k in CANDIDATES}
    chosen = max(CANDIDATES, key=score.get)
    save(file, dict(core.SOURCE, train=TRAIN, validation=VAL, test=TEST, sources=src | val_src,
                    montage=core.MONTAGE_SHA, selected=chosen, candidates=CANDIDATES,
                    selection="LOO hits over R01-06 plus three times hits on R07-08. First max.",
                    loo=cv, validation_hits=valid, criterion=score, **params))
    save(root/"spatial.lock", dict(code=code_hashes(), model=digest(file)))
    core.write(root/"validation", clocks, prob, chosen, vy)
    print("CV + validation", score, "validation", valid, "selected", chosen)


def evaluate(data, root):
    check(not (root/"test").exists(), "Test already opened")
    file = root/"spatial.json"
    lock_path = root/"spatial.lock"
    check(json.loads(lock_path.read_bytes()) == dict(code=code_hashes(), model=digest(file)),
          "Changed code or model")
    model = json.loads(file.read_bytes())
    check(model["test"] == list(TEST) and all(digest(data/k) == v for k, v in model["sources"].items()),
          "Changed source")
    x, c, y, clocks, sources = collect(data, TEST)
    check(not set(sources.values()) & set(model["sources"].values()), "Duplicate test source")
    probs = infer(model, x, c)
    core.write(root/"test", clocks, probs, model["selected"], y)
    save(root/"test/sources.json", dict(sources=sources, model_lock=digest(lock_path),
                                       selected=model["selected"]))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=("lock", "evaluate"))
    parser.add_argument("--data", required=True, type=Path)
    parser.add_argument("--root", required=True, type=Path)
    opts = parser.parse_args()
    with threadpool_limits(limits=1):
        (lock if opts.stage == "lock" else evaluate)(opts.data, opts.root)
