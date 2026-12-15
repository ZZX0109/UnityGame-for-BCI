"""Exploratory ECoG follow-up. Reuse the first benchmark without changing its results."""
import argparse
import json
from pathlib import Path
import sys
from zipfile import ZipFile

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import flex_benchmark as bench
import flex_score


# None is the explicit no-independent-motion fallback.
GRID = (0., .025, .05, .075, .1, .15, .2, .25, None)


def center(x):
    return x - x.mean(axis=-1, keepdims=True)


def shrink(raw, threshold):
    """Each frame uses its five estimates alone. Preserve predicted mean before wire clipping."""
    if raw.shape[-1] != 5 or not np.isfinite(raw).all() or threshold not in GRID:
        raise ValueError("Invalid digit estimates or threshold")
    if threshold == 0:
        return raw.copy()
    avg = raw.mean(axis=-1, keepdims=True)
    if threshold is None:
        return np.broadcast_to(avg, raw.shape).copy()
    dev = raw - avg
    return avg + center(np.sign(dev) * np.maximum(np.abs(dev)-threshold, 0.))


def select(pred, ref):
    shape = (bench.VAL.stop-bench.VAL.start, bench.SLOTS, 5)
    if pred.shape != shape or ref.shape != shape:
        raise ValueError("Expected 30 validation trials")
    valid = np.isfinite(ref).all(axis=-1)
    if not valid.any():
        raise ValueError("No complete validation frames")
    y = center(ref[valid])
    losses = [float(np.abs(center(shrink(pred[valid], t))-y).mean()) for t in GRID]
    return dict(threshold=GRID[int(np.argmin(losses))], validation_mae=losses,
                valid_frames=int(valid.sum()))


def load(file):
    return json.loads(file.read_bytes())


def lock(archive, root, out):
    if out.exists() and any(out.iterdir()):
        raise FileExistsError("Use an empty directory for exploratory results")
    bench.verify(archive)
    manifest = load(root/"lock.json")
    settings = {}
    with ZipFile(archive) as z:
        for record, sha in manifest["qualified"].items():
            path = root/record/"model.json"
            if bench.sha(path) != sha:
                raise ValueError("Changed original model")
            model = load(path)
            source = bench.read(z, record, ("data", "cue", "flex"))
            starts, _ = bench.schedule(source["cue"])
            cut = model["fit_stop_exclusive"]
            if cut != starts[bench.TEST.start]-bench.FS:
                raise ValueError("Unexpected sample cutoff")
            val = starts[bench.VAL]
            bank = bench.features(source["data"][:cut], val)
            pred = bench.infer(model, bank)[0][:, :, :5]
            ref = bench.references(source["flex"][:cut], val, model["gains"])
            settings[record] = select(pred, ref)
            del source
    bench.save(out/"settings.json", dict(
        **bench.ORIGIN, purpose="Exploratory. Original test results already seen. No new holdout.",
        rule="Minimize centered MAE on complete frames in trials 91-120 only. First minimum.",
        original_lock=bench.sha(root/"lock.json"), grid=GRID, settings=settings))
    bench.save(out/"lock.json", dict(sha256=bench.sha(out/"settings.json"),
               qualified=manifest["qualified"], modality="ECoG", test=manifest["test"]))
    print("Validation thresholds", {k: v["threshold"] for k, v in settings.items()})


def evaluate(root, out):
    if bench.sha(out/"settings.json") != load(out/"lock.json")["sha256"]:
        raise ValueError("Settings changed")
    cfg = load(out/"settings.json")
    original = load(root/"lock.json")
    if (cfg["original_lock"] != bench.sha(root/"lock.json") or
            cfg["settings"].keys() != original["qualified"].keys()):
        raise ValueError("Unexpected source")
    if (out/"scores.json").exists() or any(out.glob("*/test.jsonl")):
        raise FileExistsError("Already evaluated")
    counts, hashes = {}, {}
    trials = {k: flex_score.load(root/k/"test.jsonl", hashes) for k in cfg["settings"]}
    if hashes != load(root/"scores.json")["sha256"]:
        raise ValueError("Original held-out predictions changed since scoring")
    for record, setting in cfg["settings"].items():
        rows = [row for trial in trials[record] for row in trial]
        new = shrink(np.array([r["raw"] for r in rows]), setting["threshold"])
        counts[record] = int((np.ptp(new, axis=1) > 1e-10).sum())
        bench.write_rows(out/record/"test.jsonl",
                         [dict(r, raw=p.tolist()) for r, p in zip(rows, new, strict=True)])
    result = flex_score.score(out)
    bench.save(out/"coverage.json", dict(distinct_digits=counts, frames_per_record=480,
               note="Frames with unequal predictions before clipping. Not an accuracy measure."))
    print(counts, result["pooled"]["main"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--evaluate-frozen", action="store_true")
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        if args.evaluate_frozen:
            evaluate(args.root, args.out)
        else:
            lock(args.archive, args.root, args.out)
