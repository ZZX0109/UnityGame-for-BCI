"""Local-only derived feature cache for reproducible historical Ofner MI comparisons."""
import argparse
from pathlib import Path

import mne
import numpy as np
from scipy.signal import butter, sosfilt
from threadpoolctl import threadpool_limits

from . import personal as p
from .contract import obj, write_json, sha
from .diagnose import verify
from .experiment import TRAIN, VAL, TEST, FS, old

DEV = (1, 2, 3, 4)
NEW = (5, 6, 7, 8)
ELECTRODES = old.prior.INDEX


def band_features(x):
    # Central channels. Log-Euclidean covariance with trace shrinkage, plus local log-powers.
    centered = x - x.mean(-1, keepdims=True)
    cov = centered @ centered.transpose(0, 2, 1)
    trace = np.trace(cov, axis1=1, axis2=2)
    verify(np.isfinite(trace).all() and trace.min() > 0, "invalid central channels")
    n = x.shape[1]
    powers = np.log(np.maximum(np.diagonal(cov, axis1=1, axis2=2)/x.shape[-1], 1e-30))
    reg = .9*cov/trace[:, None, None] + .1*np.eye(n)/n
    return old.prior.tangent_features(reg, np.eye(n)), powers


def extract(record, models, stops):
    bands = [sosfilt(butter(4, band, fs=FS, btype="bandpass", output="sos"),
                     record.fast[ELECTRODES], axis=1) for band in ((8, 13), (13, 30))]
    chunks = []
    for start in range(0, len(stops), 48):
        indices = stops[start:start+48]
        fast, slow = (p.windows(x, indices) for x in (record.fast, record.slow))
        group = p.predict(models, fast, slow)
        group["erp"] = p.low_features(slow)
        a, b = [band_features(p.windows(x, indices)) for x in bands]
        group["spatial"] = np.column_stack((a[0], b[0]))
        group["power"] = np.column_stack((a[1], b[1]))
        chunks.append(group)
    return {key: np.concatenate([r[key] for r in chunks]) for key in chunks[0]}


def write_cache(root, subject, folder, test):
    out = folder / f"S{subject:02}"
    out.mkdir(parents=True, exist_ok=True)
    runs = TEST if test else TRAIN+VAL
    train = {k:p.read_run(root, subject, k) for k in TRAIN}
    models = p.fit(train)
    identity = p.identities(models)
    hashes = {}
    if test:
        frozen = obj(out/"development.json")
        verify(identity == frozen["weights"] and all(frozen["files"][str(k)] == r.digest
                                                       for k,r in train.items()), "changed training")
        hashes.update(frozen["files"])
        train.clear()
    for k in runs:
        r = train.pop(k) if k in train else p.read_run(root, subject, k)
        verify(r.digest not in hashes.values(), "duplicate recording")
        hashes[str(k)] = r.digest
        # Cue labels are sidecar metadata only. Both grids use the same causal transforms.
        grid = np.arange(p.WINDOW, r.fast.shape[1]+1, p.HOP) if k not in TRAIN else np.array([],int)
        arrays = extract(r, models, np.r_[r.ends, grid])
        arrays.update(cue=np.array([t.sample for t in r.trials]), grid=grid,
                      target=np.array([t.action for t in r.trials]), ids=np.array([t.trial_id for t in r.trials]))
        np.savez(out/f"{k}.npz", **arrays)
    record = dict(subject=subject, files=hashes, weights=identity, code=sha(Path(__file__)),
                  artifacts={str(k):sha(out/f"{k}.npz") for k in runs})
    write_json(out/("test.json" if test else "development.json"), record)
    print(f"S{subject:02}", runs, "verified", flush=True)


def main():
    a = argparse.ArgumentParser(description=__doc__)
    for name in ("s1", "s2", "data", "out", "freeze"):
        a.add_argument("--"+name, type=Path, required=name!="freeze")
    a.add_argument("--subjects", nargs="+", type=int, choices=DEV+NEW, required=True)
    args = a.parse_args()
    with mne.use_log_level("ERROR"), threadpool_limits(1):
        for s in args.subjects:
            root = {1:args.s1, 2:args.s2}.get(s, args.data/f"S{s:02}_MI")
            if args.freeze:
                verify(sha(args.out/f"S{s:02}/development.json") ==
                       obj(args.freeze)["plans"][str(s)]["input"], "freeze mismatch")
            write_cache(root, s, args.out, args.freeze is not None)


if __name__ == "__main__":
    main()
