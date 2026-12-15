"""Summarize measured training states, including failures and incomplete actions."""
import csv
import gzip
import json
from pathlib import Path
import sys


def summarize(directory):
    with gzip.open(directory / "events.ndjson.gz", "rt", encoding="utf8") as stream:
        rows = [json.loads(line) for line in stream if '"kind":"training"' in line]
    if not rows:
        raise ValueError(f"No training records in {directory}")
    if any(b["step"] != a["step"] + 1 for a, b in zip(rows, rows[1:])):
        raise ValueError(f"Non-contiguous fixed steps in {directory}")
    holding = [r for r in rows if r['mask']]
    def first(predicate):
        return next((r["step"] for r in rows if predicate(r)), "N/A")

    return dict(session=directory.name, source="SyntheticDesktop", task=rows[0]["action"],
                steps=len(rows), start=rows[0]["step"], end=rows[-1]["step"],
                first_support=first(lambda r: r["mask"]),
                first_A=first(lambda r: r["firstBand"]),
                support_change=first(lambda r: r["alternated"]),
                success_step=first(lambda r: r["phase"] == "Achieved"),
                masks=" ".join(map(str, sorted(set(r["mask"] for r in holding)))) or "N/A",
                observed_angle_deg_max=max((r["angle"] for r in holding if r["action"]=="DiceFlip"), default="N/A"),
                start_mm=next((round(r["projection"]*1000, 4) for r in rows if r["firstBand"]), "N/A"),
                forward_mm_max=max((round(1000*r["shift"], 4) for r in rows if r["firstBand"]),default="N/A"),
                last_target_updates=rows[-1]["requests"], last_phase=rows[-1]["phase"],
                last_refusal=rows[-1]["refusal"], stable_steps_max=max((r["stableSteps"] for r in rows if "stableSteps" in r), default="N/A"))


if __name__=="__main__":
    trials = [summarize(Path(arg)) for arg in sys.argv[1:]]
    with Path("evidence/HOI/training.csv").open("w", encoding="utf8", newline="") as file:
        writer=csv.DictWriter(file, fieldnames=trials[0].keys())
        writer.writeheader()
        writer.writerows(trials)
