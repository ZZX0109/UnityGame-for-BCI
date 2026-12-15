"""Convert frozen Lee single-finger classifications into explicit virtual commands."""
import argparse
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import uhd_score as score


def build(rows, runs):
    """Do not read reference labels. All 25 classifications, including errors, must be routed."""
    inventory = dict(dataset="LeeUHD", session="ME", subject="S2", modality="EEG",
                     glove=False, mapping="3 s EEG decision, half-flex, single extension, half-flex",
                     runs=[])
    outputs = {}
    for run in runs:
        frames, windows = [], []
        trials = [r for r in rows if r["run"] == run]
        if [p["seq"] for p in trials] != list(range(1, 26)):
            raise ValueError("Missing or unordered decisions")
        for prediction in trials:
            score.validate(prediction, runs, True)
            digit = score.FINGERS.index(prediction["predictions"]["selected"])
            start, end = prediction["cue_sample"], prediction["stop_sample_exclusive"]
            for phase, (offset, duration) in enumerate(((0, .5), (.5, 1.), (1.5, .5))):
                values = [.5]*5
                if phase == 1:
                    values[digit] = 0.
                key = dict(trial_id=prediction["trial_id"], seq=len(frames)+1)
                # Round upward on a nanosecond grid so a command can never predate the decision.
                time = ((end*10**9+599)//600)/1e9 + offset
                frames.append(dict(key, dataset="LeeUHD", session="ME", subject="S2", run=run,
                                   schema="eeg-hand/1", source="prediction", mode="fingers", side="R",
                                   time_s=round(time, 9), duration_s=duration, values=values))
                windows.append(dict(key, cue_sample=start, stop_sample_exclusive=end,
                                    predicted_digit=digit, phase=phase))
        inventory["runs"].append(dict(run=run, sampling_hz=600, windows=windows))
        outputs[run] = frames
    return inventory, outputs


def export(root, split):
    directory = root/split
    runs = score.RUNS[split]
    rows, digest = score.read_rows(directory/"predictions.jsonl", runs, True)
    inv, outputs = build(rows, runs)
    inv["prediction_sha256"] = digest
    path = directory/"playback"
    (path/"predictions").mkdir(exist_ok=False, parents=True)
    (path/"inventory.json").write_text(json.dumps(inv, indent=2), encoding="utf8")
    for n, frames in outputs.items():
        with (path/f"predictions/R{n:02}.jsonl").open("x", encoding="utf8") as f:
            f.writelines(json.dumps(p, allow_nan=False)+"\n" for p in frames)
        print(f"R{n:02}: {len(frames)} commands")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--split", choices=("pilot", "development", "test"), required=True)
    args = parser.parse_args()
    export(args.root, args.split)
