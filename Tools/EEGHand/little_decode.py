"""Continuous little-finger regression on the first eligible Ofner subject. Never fill S02."""
import argparse
from pathlib import Path
import sys

import mne
import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import closure_model as cm
import glove_cohort as cohort
from grip_decode import FS, Run, SLOTS, STEP, schedule
from ofner import write_rows
from ofner_gdf import EEG


def load_stage(data, metadata, folder, subject, stage, calibration):
    records, files = cohort.read(data, metadata, subject, stage)
    report = cm.load(cohort.report_path(folder, subject, stage))
    if files != report["files"]:
        raise ValueError("Changed GDF after sensor screening")
    selected = calibration["selected"]["little"]
    if not selected or not set(selected).issubset(cohort.LITTLE):
        raise ValueError("Missing little finger measurement")
    batches = []
    for record, row in zip(records, files, strict=True):
        with mne.io.read_raw_gdf(data/row["name"], preload=False, verbose="ERROR") as gdf:
            if [k.strip().casefold() for k in gdf.ch_names[:61]] != [k.casefold() for k in EEG]:
                raise ValueError("Unexpected scalp electrode layout")
            eeg = gdf.get_data(picks=list(range(61)))
        windows = schedule(record[1], row["run"], eeg.shape[1])
        bank = cm.feature_bank(eeg, [w["stop_sample_exclusive"] for w in windows])
        target = cohort.reference(record, calibration, selected)[:, ::8].ravel()
        if len(windows) != len(target) or any(
                w["glove_sample"] != (w["cue_sample"]+7)//8+8*w["slot"] for w in windows):
            raise ValueError("Glove/EEG alignment failure")
        batches.append(Run(bank, target, None, dict(row, windows=windows)))
    return batches


def measure(directory, batches, choice):
    rows, summary = [], {}
    model = choice["model"]
    for b in batches:
        values = cm.predict(b.x, model)
        baseline = cm.predict(b.x, choice["baseline"])
        for i, window in enumerate(b.info["windows"]):
            rows.append(dict(run=b.info["run"], trial_id=window["trial_id"], seq=i+1,
                             time_s=window["stop_sample_exclusive"]/FS, duration_s=STEP/FS,
                             native_sample=window["glove_sample"], raw=float(values[i]),
                             baseline=float(baseline[i]), mean=model["mean"],
                             template=model["template"][i % SLOTS],
                             reference=float(b.y[i]) if np.isfinite(b.y[i]) else None))
    for run in [b.info["run"] for b in batches] + [None]:
        group = [r for r in rows if run is None or r["run"] == run]
        truth = np.array([r["reference"] for r in group], dtype=float)
        summary["pooled" if run is None else f"R{run:02}"] = {
            key: cm.stats(truth, [r[key] for r in group]) for key in ("raw", "baseline", "mean", "template")}
    write_rows(directory/"frames.jsonl", rows)
    cohort.save(directory/"scores.json", summary)
    print(directory.name, summary["pooled"])


def run(data, metadata, folder, out, frozen):
    selection = cm.load(folder/"selection.json")
    subject = int(selection["subject"][1:])
    if selection["frozen"] != cohort.previous(folder, subject, "test"):
        raise ValueError("Changed upstream sensor decisions")
    calibration = cm.load(cohort.report_path(folder, subject, "train"))
    model_file = out/"model.json"
    if not frozen:
        if out.exists() and any(out.iterdir()):
            raise FileExistsError("Use an empty output directory")
        train = load_stage(data, metadata, folder, subject, "train", calibration)
        val = load_stage(data, metadata, folder, subject, "val", calibration)
        choice = cm.select(train, val)
        choice.update(subject=selection["subject"], selection_sha256=cohort.digest(folder/"selection.json"),
                      sensor=calibration["selected"]["little"], dataset="Ofner2017", session="ME",
                      note="Whole-hand prompts, little sensor only. Offline. Not single-finger intention.")
        cohort.save(model_file, choice)
        cohort.save(out/"lock.json", dict(sha256=cohort.digest(model_file)))
        print("selected", choice["chosen"])
        measure(out/"validation", val, choice)
    else:
        if (out/"test").exists():
            raise FileExistsError("Test already evaluated")
        choice = cm.load(model_file)
        if (cm.load(out/"lock.json")["sha256"] != cohort.digest(model_file) or
                choice["selection_sha256"] != cohort.digest(folder/"selection.json")):
            raise ValueError("Changed regression or calibration")
        test = load_stage(data, metadata, folder, subject, "test", calibration)
        measure(out/"test", test, choice)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("data", "metadata", "cohort", "out"):
        parser.add_argument("--"+arg, type=Path, required=True)
    parser.add_argument("--evaluate-frozen", action="store_true")
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        run(args.data, args.metadata, args.cohort, args.out, args.evaluate_frozen)
