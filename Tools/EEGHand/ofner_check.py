"""T09/T10 audit on the recordings used by an existing Ofner decode."""
import argparse
from pathlib import Path
import json
import sys

import mne
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from ofner import check_split, fit, infer, write_json
from ofner_gdf import FS, cue_events, discover, extract, native_signals, read_run


def audit_test_run(model, raw, run, published):
    events = cue_events(raw, raw.annotations.description)
    samples, aux = native_signals(raw)
    kwargs = dict(names=raw.ch_names, data=samples, sfreq=raw.info["sfreq"], run=run, auxiliary=aux)
    original = extract(**kwargs, events=events, audit={})
    decisions, _ = infer(model, original.windows)
    for trial, decision, row in zip(original.trials, decisions, published, strict=True):
        if (row["trial_id"] != trial.trial_id or row["time_s"] != trial.sample / FS + 2.5
                or row["action"] != decision[0] or abs(row["score"] - decision[1]) > 1e-8):
            raise ValueError(f"Cannot reproduce published decision {trial.trial_id}")

    # Change labels but preserve the onsets and selection of hand cues. Replace
    # every auxiliary reading (including missing glove values) in the copy.
    altered = [(s, {1540: 1541, 1541: 1542, 1542: 1540}.get(c, c)) for s, c in events]
    samples[61:] = np.arange(samples.shape[1])
    if aux is not None:
        aux[:] = np.arange(aux.shape[1])
    perturbed = extract(**kwargs, events=altered, audit={})
    if (not np.array_equal(original.windows, perturbed.windows)
            or decisions != infer(model, perturbed.windows)[0]):
        raise ValueError(f"R{run:02}: label or auxiliary changes affected predictions")

    # Change only later EEG samples after the middle decision. The common
    # prefix must be identical and at least one later window must differ.
    count = len(decisions) // 2
    if not count:
        raise ValueError("Causality check requires at least two decisions")
    stop = original.trials[count - 1].sample + 5 * FS // 2
    samples[0, stop:] *= -1
    future = extract(**kwargs, events=events, audit={})
    if (not np.array_equal(original.windows[:count], future.windows[:count])
            or decisions[:count] != infer(model, future.windows)[0][:count]
            or np.array_equal(original.windows[count:], future.windows[count:])):
        raise ValueError(f"R{run:02}: failed future-sample perturbation test")
    return dict(run=run, matched_export=len(decisions), unchanged_after_relabel_and_aux=len(decisions),
                first_modified_eeg_sample=stop, unchanged_decisions_through_boundary=count,
                later_window_changed=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True, help="Existing decode output directory")
    args = parser.parse_args()
    split = json.loads((args.out / "split.json").read_text())
    meta = json.loads((args.out / "model_meta.json").read_text())
    runs = discover(args.data, int(split["subject"][1:]), split["session"])
    check_split({k: split[k] for k in ("train", "val", "test")}, runs)
    if not meta["fit_runs"] == split["train"]:
        raise ValueError("Training inventory and split disagree")
    np.random.seed(meta["seed"])
    training = {n: read_run(runs[n], n, {}, True) for n in split["train"]}
    model, _ = fit(training, split["train"])
    results = []
    for n in split["test"]:
        predictions = args.out / "predictions" / f"R{n:02}.jsonl"
        published = [json.loads(line) for line in predictions.read_text().splitlines()]
        with mne.io.read_raw_gdf(runs[n], preload=False, verbose="ERROR") as raw:
            results.append(audit_test_run(model, raw, n, published))
        print(results[-1])
    write_json(args.out / "isolation.json", dict(subject=split["subject"], session=split["session"],
                                                 fit_runs=split["train"], test_results=results))


if __name__ == "__main__":
    main()
