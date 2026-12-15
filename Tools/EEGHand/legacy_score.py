"""Re-score bundled PhysioNet predictions against separate cue files, offline only."""

import argparse
from pathlib import Path

from score import check_keys, classification, jsonl, number, write_csv, write_json


INTENTS = ("rest", "left", "right", "both")
REPLAYS = Path(__file__).resolve().parents[2] / "Assets/StreamingAssets/Replays/eeg"


def _load(base, subject, source, digests):
    suffix = "truth" if source == "labels" else "predictions"
    path = base / f"eeg_{subject}_{suffix}.jsonl"
    rows = {}
    for location, row in jsonl(path, digests):
        if (type(row.get("version")) is not int or row["version"] != 1
                or row.get("source") != source or row.get("subject") != subject
                or row.get("run") not in ("R12", "R14") or row.get("intent") not in INTENTS
                or not number(row.get("time")) or row["time"] < 0
                or not number(row.get("duration")) or row["duration"] <= 0
                or not number(row.get("confidence")) or not 0 <= row["confidence"] <= 1):
            raise ValueError(f"{location}: invalid {subject} {source} record")
        key = subject, row["run"], round(row["time"] * 1000)
        if key in rows:
            raise ValueError(f"{location}: duplicate millisecond key {key}")
        rows[key] = row
    if not rows:
        raise ValueError(f"{path}: empty file")
    return rows


def audit(base, out):
    digests, subjects, trials = {}, {}, []
    for subject in ("S001", "S002", "S003"):
        pred = _load(base, subject, "prediction", digests)
        truth = _load(base, subject, "labels", digests)
        check_keys(pred, truth)
        keys = sorted(pred)
        subjects[subject] = classification([truth[k]["intent"] for k in keys],
                                           [pred[k]["intent"] for k in keys], INTENTS)
        for key in keys:
            p, t = pred[key], truth[key]
            trials.append((*key, p["time"], p["duration"], t["intent"], p["intent"],
                           p["confidence"], p["intent"] == t["intent"]))
    summary = {"dataset": "PhysioNet EEGMMIDB", "reference": "task cues",
               "n": len(trials), "subjects": subjects, "sha256": digests}
    out.mkdir(parents=True, exist_ok=True)
    write_csv(out / "trials.csv", ("subject", "run", "time_ms", "time_s", "duration_s",
                                   "expected_intent", "intent", "confidence", "correct"), trials)
    write_json(out / "metrics.json", summary)
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, default=REPLAYS)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    try:
        result = audit(args.data, args.out)
    except (OSError, ValueError, OverflowError) as exc:
        parser.error(str(exc))
    for sid, values in result["subjects"].items():
        print(f"{sid}: {values['correct']}/{values['n']} correct, "
              f"balanced accuracy {values['balanced_accuracy']:.4f}")
    print(f"{result['n']} trials -> {args.out}")
