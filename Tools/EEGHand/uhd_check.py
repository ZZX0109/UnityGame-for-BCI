"""Reconstruct frozen predictions after changing label identities and all post-decision task samples."""
import argparse
import json
from pathlib import Path
import sys

import numpy as np
from scipy.io import loadmat
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import uhd_decode as core
import uhd_filterbank as spatial
import uhd_score as score
import uhd_training as training


def perturb(eeg, starts, labels):
    """Rebuild isolated events, cycling every digit code. Preserve only cue boundaries."""
    codes = np.zeros(eeg.shape[1])
    for t, k in zip(starts, labels, strict=True):
        codes[t:t+5*core.FS] = 2 + (int(k)+1) % 5
        # These samples are deliberately destroyed for all 256 channels.
        eeg[:, t+3*core.FS:t+5*core.FS] = np.nan
    shifted, other = core.schedule(np.arange(eeg.shape[1])/core.FS, codes)
    core.check(np.all(other != labels) and np.array_equal(shifted, starts), "Ineffective perturbation")
    return shifted


def reconstruct(data, root, split):
    pilot = split == "pilot"
    model_file = root/("pilot-model.json" if pilot else "spatial.json")
    if split == "development":
        model_file = root/"training/model.json"
    lock = model_file.with_suffix(".lock")
    lock_data = json.loads(lock.read_bytes())
    expected = (dict(script=core.digest(Path(core.__file__)), sha256=core.digest(model_file)) if pilot
                else dict(code=spatial.code_hashes(), model=core.digest(model_file)))
    if split == "development":
        expected = training.identity(model_file)
    core.check(lock_data == expected, "Model or code changed")
    model = json.loads(model_file.read_bytes())
    runs = score.RUNS[split]
    folder = root/split
    manifest = json.loads((folder/"sources.json").read_bytes())
    core.check(model["test"] == list(runs) and manifest["model_lock"] == core.digest(lock)
               and model["selected"] == manifest["selected"], "Wrong model assignment")
    rows, phash = score.read_rows(folder/"predictions.jsonl", runs, True)
    refs, rhash = score.read_rows(folder/"reference.jsonl", runs, False)
    saved = json.loads((folder/"scores.json").read_bytes())
    core.check(saved == score.evaluate(root, split)[0], "Independent rescore failed")
    per_run = {}
    lap = core.laplacian(data)
    for run in runs:
        eeg, starts, labels, sha = core.read(data, run)
        core.check(sha == manifest["sources"][f"S2_run{run}.mat"] and sha not in model["sources"].values(),
                   "Wrong or repeated test recording")
        original = [r for r in rows if r["run"] == run]
        truth = [r for r in refs if r["run"] == run]
        core.check(all(r["cue_sample"] == t and r["cue"] == score.FINGERS[k]
                       for r, t, k in zip(truth, starts, labels, strict=True)), "Wrong event alignment")
        t = perturb(eeg, starts, labels)
        x = core.compute(eeg, t, lap)
        if pilot:
            prob = core.predict(model["models"], x)
        else:
            matrix, _ = spatial.projection(loadmat(data/core.MONTAGE)["pos_256"])
            x["regional"], cov, x["regional_change"], rest = spatial.regional(eeg, t, matrix)
            x["logcov"] = spatial.logmap(cov)
            x["cov_change"] = x["logcov"]-spatial.logmap(rest)
            if split == "development":
                prob = spatial.infer(model["params"], x, cov)
                prob["centered"] = training.drift.center(prob[model["selected"]])
            else:
                prob = spatial.infer(model, x, cov)
        errors = {}
        for name in score.MODELS:
            source = model["selected"] if name == "selected" else name
            if name == "selected" and split == "development":
                source = "centered"
            recorded = np.asarray([r["probabilities"][name] for r in original])
            np.testing.assert_allclose(prob[source], recorded, rtol=0, atol=1e-10)
            errors[name] = float(np.abs(prob[source]-recorded).max())
        per_run[f"R{run:02}"] = dict(trials=len(starts), max_probability_difference=errors,
                                    channels=256, destroyed_samples_per_channel=2*core.FS*len(starts),
                                    median_broadband=float(np.median(x["broadband"])),
                                    median_relative=float(np.median(x["relative"])))
        del eeg
    return dict(predictions=phash, references=rhash, runs=per_run,
                procedure="Cycle all digit codes and set every 3-5 s post-cue EEG sample to NaN. "
                          "Recompute using only the changed boundaries and the frozen numerical model. "
                          "Check cue labels against the unmodified source separately.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--split", choices=("pilot", "development", "test"), required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        report = reconstruct(args.data, args.root, args.split)
    core.save(args.root/args.split/"reconstruction.json", report)
    print(report["runs"])
