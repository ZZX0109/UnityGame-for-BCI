"""M3. Lock four relative flexion regressors and a separate, exploratory little-finger proxy."""
import argparse
from pathlib import Path
import sys

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import closure_model as closure
from finger_reference import DIGITS, little_proxy
from grip_decode import ID, GROUPS, SLOTS, STEP
from ofner import check_split, write_json, write_rows
from ofner_gdf import FS, EEG, discover

LANES = (*DIGITS[:4], "little_proxy")


def infer(bank, hand, digits):
    """Only EEG features and fixed model parameters are available at inference."""
    values = np.column_stack([closure.predict(bank, digits[name]["model"]) for name in LANES])
    return values, closure.predict(bank, hand["model"]), closure.predict(bank, hand["baseline"])


def export(directory, batch, hand, digits):
    raw, grip, baseline = infer(batch.x, hand, digits)
    model = hand["model"]
    predictions, estimates, references = [], [], []
    run = batch.info["run"]

    def number(x):
        return float(x) if np.isfinite(x) else None

    for i, w in enumerate(batch.info["windows"]):
        keys = dict(ID, run=run, trial_id=w["trial_id"], seq=w["seq"],
                    time_s=w["stop_sample_exclusive"]/FS, duration_s=STEP/FS)
        predictions.append(dict(keys, schema="eeg-hand/1", source="prediction", mode="fingers",
                                side="R", values=np.clip(raw[i], 0, 1).tolist()))
        estimates.append(dict(keys, source="estimate", raw=raw[i].tolist(), grip=float(grip[i]),
                              baseline=float(baseline[i]), mean=model["mean"],
                              template=model["template"][w["slot"]]))
        references.append(dict(keys, source="glove", fingers=list(map(number, batch.fingers[i])),
                               grip_ref=number(batch.y[i]), little_proxy=number(batch.little_proxy[i])))
    for name, rows in (("predictions", predictions), ("estimates", estimates), ("reference", references)):
        write_rows(directory/name/f"R{run:02d}.jsonl", rows)


def inputs(data, out):
    files = discover(data, 2, "ME")
    check_split(GROUPS, files)
    hand = closure.load(out/"closure.json")
    if (hand["split"] != GROUPS or hand["eeg_channels"] != EEG or
            hand["calibration_sha256"] != closure.digest(out/"calibration.json")):
        raise ValueError("Changed EEG layout, split or calibration")
    cal = closure.load(out/"calibration.json")
    if [cal["digits"][k]["evaluable"] for k in DIGITS] != [True]*4 + [False]:
        raise ValueError("These S02 models require four usable fingers and a separate fifth proxy")
    return files, hand, cal


def lock(data, out):
    files, hand, cal = inputs(data, out)
    if (out/"fingers.json").exists() or (out/"validation").exists():
        raise FileExistsError("M3 models or validation outputs already present")
    batches = {n: closure.read(files[n], n, cal, little_proxy) for n in GROUPS["train"]+GROUPS["val"]}
    if {b.info["file"]: b.info["sha256"] for b in batches.values()} != hand["data_sha256"]:
        raise ValueError("Development files changed after closure validation")
    training = [batches[n] for n in GROUPS["train"]]
    validation = [batches[n] for n in GROUPS["val"]]
    digits = {}
    for i, name in enumerate(LANES):
        chosen = closure.select(training, validation, i if i < 4 else name)
        family = chosen["chosen"]
        digits[name] = {k: chosen[k] for k in ("chosen", "validation", "model")}
        result = chosen["validation"][family]
        print(name, family, "alpha", result["alpha"], "validation", result["valid"],
              "MAE", result["mae"], "r", result["r"])
    write_json(out/"development.json", dict(ID, runs=[b.info for b in batches.values()]))
    write_json(out/"fingers.json", dict(ID, lanes=LANES, split=GROUPS, regressors=digits,
               closure_sha256=closure.digest(out/"closure.json"),
               development_sha256=closure.digest(out/"development.json"),
               note="Lane five learns from valid distal samples only. Missing in the primary reference."))
    for batch in validation:
        export(out/"validation", batch, hand, digits)
    write_json(out/"validation"/"lock.json", dict(ID, model_sha256=closure.digest(out/"fingers.json")))


def evaluate(data, out):
    """No fitting here. The development files and model selection are already frozen."""
    files, hand, cal = inputs(data, out)
    saved = closure.load(out/"fingers.json")
    lockfile = closure.load(out/"validation"/"lock.json")
    if (lockfile["model_sha256"] != closure.digest(out/"fingers.json") or
            saved["split"] != GROUPS or tuple(saved["lanes"]) != LANES or
            saved["closure_sha256"] != closure.digest(out/"closure.json") or
            saved["development_sha256"] != closure.digest(out/"development.json")):
        raise ValueError("Changed development metadata or closure model")
    if any((out/name).exists() for name in ("predictions", "reference", "estimates", "inventory.json")):
        raise FileExistsError("Refusing to replace held-out outputs")
    runs = closure.load(out/"development.json")["runs"]
    test = [closure.read(files[n], n, cal, little_proxy) for n in GROUPS["test"]]
    if any(len(batch.y) != SLOTS*18 for batch in test):
        raise ValueError("Incomplete held-out run")
    runs.extend(b.info for b in test)
    if len({r["sha256"] for r in runs}) != len(runs):
        raise ValueError("Identical source files across runs")
    write_json(out/"inventory.json", dict(ID, runs=runs, model_sha256=closure.digest(out/"fingers.json")))
    write_json(out/"split.json", dict(ID, **GROUPS, trials={
        r["run"]: [w["trial_id"] for w in r["windows"] if w["slot"] == 0] for r in runs}))
    for batch in test:
        export(out, batch, hand, saved["regressors"])
        print("R%02d" % batch.info["run"], len(batch.y), "predictions",
              np.isfinite(batch.fingers).sum(axis=0), "primary references,",
              np.isfinite(batch.little_proxy).sum(), "proxy samples")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--evaluate-frozen", action="store_true")
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        (evaluate if args.evaluate_frozen else lock)(args.data, args.out)
