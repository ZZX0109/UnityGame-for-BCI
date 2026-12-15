"""Reconstruct M3 playback with no glove, changed cue labels and perturbed future EEG."""
import argparse
from collections import Counter
import json
from pathlib import Path
import sys

import mne
import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
from closure_model import digest, feature_bank, load
from finger_decode import LANES
from grip_check import predict
from grip_decode import GROUPS, schedule
from ofner import write_json
from ofner_gdf import EEG, FS, cue_events, discover


def verify(data, out):
    model = load(out/"fingers.json")
    hand = load(out/"closure.json")
    inventory = load(out/"inventory.json")
    if (inventory["model_sha256"] != digest(out/"fingers.json")
            or model["closure_sha256"] != digest(out/"closure.json")
            or hand["eeg_channels"] != EEG or model["split"] != GROUPS or tuple(model["lanes"]) != LANES):
        raise ValueError("Inconsistent model or EEG metadata")
    models = [model["regressors"][name]["model"] for name in LANES] + [hand["model"], hand["baseline"]]
    if any(m["fit_runs"] != GROUPS["train"] or m["validation_runs"] != GROUPS["val"] for m in models):
        raise ValueError("Unexpected regression split")
    files = discover(data, 2, "ME")
    runs = {r["run"]: r for r in inventory["runs"]}
    checks = []

    for n in GROUPS["test"]:
        if runs[n]["sha256"] != digest(files[n]):
            raise ValueError("GDF hash mismatch")
        with mne.io.read_raw_gdf(files[n], preload=False, verbose="ERROR") as raw:
            eeg = raw.get_data(picks=list(range(61)))
            events = cue_events(raw, Counter(map(str, raw.annotations.description)))
        swapped = {1540: 1541, 1541: 1542, 1542: 1540}
        windows = schedule([(s, swapped.get(c, c)) for s, c in events], n, eeg.shape[1])
        if windows != runs[n]["windows"]:
            raise ValueError("Relabelling changed the schedule")
        ends = [w["stop_sample_exclusive"] for w in windows]

        def reconstruct(signal):
            inputs = feature_bank(signal, ends)
            return np.column_stack([predict(m, inputs[m["family"]]) for m in models])

        def rows(name):
            path = out/name/f"R{n:02d}.jsonl"
            return [json.loads(s) for s in path.read_text(encoding="utf-8").splitlines()]

        values = reconstruct(eeg)
        for w, v, est, pred in zip(windows, values, rows("estimates"), rows("predictions"), strict=True):
            for row in (est, pred):
                if (row["seq"] != w["seq"] or row["trial_id"] != w["trial_id"]
                        or row["time_s"] != w["stop_sample_exclusive"]/FS):
                    raise ValueError("Incorrect source alignment")
            np.testing.assert_allclose(v, [*est["raw"], est["grip"], est["baseline"]], rtol=0, atol=1e-10)
            np.testing.assert_allclose(np.clip(v[:5], 0, 1), pred["values"], rtol=0, atol=1e-10)
        half = len(ends)//2
        eeg[0, ends[half-1]:] *= -1
        changed = reconstruct(eeg)
        np.testing.assert_array_equal(changed[:half], values[:half])
        if (changed[half:] == values[half:]).all(axis=0).any():
            raise ValueError("An output did not respond to changed EEG")
        checks.append(dict(run=n, matched_without_glove_and_with_changed_cues=len(ends),
                           changed_from_sample=ends[half-1], unchanged_prefix=half,
                           later_predictions_changed=True))
    return checks


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        result = verify(args.data, args.out)
    write_json(args.out/"reconstruction.json", result)
    print(result)
