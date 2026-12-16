"""Reconstruct held-out M2 frames from a saved linear model and raw 61-channel EEG."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys

import mne
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from grip_decode import GROUPS, features, schedule
from ofner import write_json
from ofner_gdf import cue_events, discover, FS, EEG


def predict(model, x):
    scaled = (x - np.array(model["center"])) / np.array(model["scale"])
    return scaled @ np.array(model["coefficients"]) + model["intercept"]


def verify(data, out):
    def load(name):
        return json.loads((out/name).read_text(encoding="utf-8"))

    model, split, calibration = map(load, ("model_meta.json", "split.json", "calibration.json"))
    runs = {row["run"]: row for row in load("inventory.json")["runs"]}
    if (model["fit_runs"] != GROUPS["train"] or model["validation_runs"] != GROUPS["val"]
            or calibration["fit_runs"] != GROUPS["train"] or any(split[k] != v for k,v in GROUPS.items())
            or model["eeg_channels"] != EEG):
        raise ValueError("Unexpected fit, sensor or split manifest")
    files = discover(data, 2, "ME")
    results = []
    for n in GROUPS["test"]:
        with files[n].open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != runs[n]["sha256"]:
                raise ValueError("GDF hash changed")
        # No glove, EOG, auxiliary values or exported reference required.
        with mne.io.read_raw_gdf(files[n], preload=False, verbose="ERROR") as raw:
            eeg = raw.get_data(picks=list(range(61)))
            events = cue_events(raw, Counter(map(str, raw.annotations.description)))
        codes = {1540: 1541, 1541: 1542, 1542: 1540}
        changed = [(t, codes.get(c,c)) for t,c in events]
        frames = schedule(changed, n, eeg.shape[1])
        if frames != runs[n]["windows"]:
            raise ValueError("Relabelled frame positions changed")
        ends = [w["stop_sample_exclusive"] for w in frames]
        x = features(eeg, ends)
        values = predict(model, x)
        def read_rows(directory):
            return [json.loads(line) for line in (out/directory/f"R{n:02d}.jsonl").read_text().splitlines()]
        for w, v, p, e in zip(frames, values, read_rows("predictions"), read_rows("estimates"), strict=True):
            if (p["seq"] != w["seq"] or p["trial_id"] != w["trial_id"]
                    or p["time_s"] != w["stop_sample_exclusive"] / FS
                    or not np.isclose(v, e["raw"], rtol=0, atol=1e-10)
                    or not np.isclose(np.clip(v, 0, 1), p["values"][0], rtol=0, atol=1e-10)):
                raise ValueError(f"Published frame mismatch in R{n:02d}, seq {w['seq']}")
        half = len(ends)//2
        boundary = ends[half-1]
        eeg[0, boundary:] *= -1
        future = features(eeg, ends)
        if (not np.array_equal(future[:half], x[:half])
                or not np.array_equal(predict(model, future)[:half], values[:half])
                or np.array_equal(future[half:], x[half:])):
            raise ValueError("Future sample isolation failed")
        results.append(dict(run=n, matched_without_glove_and_with_changed_cues=len(ends),
                            changed_from_sample=boundary, unchanged_prefix=half,
                            later_features_changed=True))
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    results = verify(args.data, args.out)
    write_json(args.out/"isolation.json", dict(groups=GROUPS, checks=results))
    print(results)
