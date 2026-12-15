"""Post-hoc reference QC only. Never refit, change predictions or shift test time."""
import argparse
import csv
from pathlib import Path
from statistics import median
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from grip_score import FINGERS, performance, SERIES
from score import write_json, write_csv


def active_digits(records):
    """Drop only entirely missing or flat normalized digits within a recorded run."""
    quality = {}
    for finger in FINGERS:
        v = [float(r[finger]) for r in records if r[finger] != ""]
        quality[finger] = dict(count=len(v), minimum=min(v, default=None), maximum=max(v, default=None),
                               boundary_fraction=sum(x in (0., 1.) for x in v)/len(v) if v else None,
                               status="missing" if not v else "flat" if max(v) == min(v) else "variable")
    return quality


def alternate_reference(row, quality):
    values = [float(row[d]) for d in FINGERS if row[d] != "" and quality[d]["status"] == "variable"]
    return median(values) if len(values) >= 3 else None


def diagnostic(source, out):
    with source.open(encoding="utf-8-sig", newline="") as f:
        records = list(csv.DictReader(f))
    if not records:
        raise ValueError("Empty score table")
    report = dict(method="Post-hoc sensitivity only, variable digits within each run, minimum three. "
                          "Original estimates, mean, time template and timestamps held fixed.", by_run={})
    all_frames, comparisons = [], []
    for run in sorted({int(row["run"]) for row in records}):
        rows = [r for r in records if int(r["run"]) == run]
        quality = active_digits(rows)
        subset = []
        changed = 0
        for r in rows:
            alternative = alternate_reference(r, quality)
            if r["status"] == "ok" and alternative is not None:
                changed += abs(alternative - float(r["grip_ref"])) > 1e-10
                subset.append(dict(grip_ref=alternative, **{k: float(r[k]) for k in SERIES}))
            comparisons.append([run, r["trial_id"], r["time_s"], r["seq"], r["grip_ref"], alternative])
        report["by_run"][f"R{run:02d}"] = dict(quality=quality, valid=len(subset), changed=changed,
                                              **{k: performance(subset, k) for k in SERIES})
        all_frames.extend(subset)
    report.update(valid=len(all_frames), total=len(records), **{k: performance(all_frames,k) for k in SERIES})
    out.mkdir(exist_ok=True, parents=True)
    write_json(out/"sensitivity.json", report)
    write_csv(out/"sensitivity.csv", ["run", "trial_id", "time_s", "seq", "original", "variable_only"], comparisons)
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pairs", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    result = diagnostic(args.pairs, args.out)
    print(result["valid"], result["raw"], result["mean"], result["template"])
