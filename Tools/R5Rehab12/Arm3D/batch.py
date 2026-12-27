"""Seeded, stratified numerical checks, independent of the rigid-body trials."""
import argparse
from collections import Counter
import csv
import json
from pathlib import Path

import numpy as np

from arm import LOW, HIGH, VERSION, fk, ik
from task import generate, route


def distribution(values):
    if not values:
        return None
    return dict(zip(("min", "median", "p95", "max"),
                    np.round(np.percentile(values, [0, 50, 95, 100]), 7).tolist()))


def write_csv(path, rows):
    with path.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, rows[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def study(start, count, output):
    poses, plans = [], []
    for seed in range(start, start+count):
        rng = np.random.default_rng(seed+1000000)
        q = rng.uniform(LOW+.06, HIGH-.06)
        p, r = fk(q)
        solve = ik(p, r, np.clip(q+rng.normal(0, .20, 6), LOW, HIGH))
        poses.append(dict(seed=seed, reason=solve.reason, iterations=solve.iterations,
                          mm=round(solve.position_mm, 7), degrees=round(solve.angle_deg, 7)))
        plan = route(generate(seed))
        plans.append(dict(seed=seed, shape=plan.task.shape, scene=plan.task.obstacle,
                          reason=plan.reason, route=plan.route, detected=plan.detected,
                          attempts=len(plan.attempted), samples=plan.samples,
                          clearanceMm=round(plan.min_clearance*1000, 3) if plan.moves else None,
                          goals=plan.solves, iterations=plan.iterations,
                          maxMm=round(plan.max_mm, 7), maxDegrees=round(plan.max_deg, 7),
                          durationS=round(plan.total_time, 3)))
    write_csv(output/"poses.csv", poses)
    write_csv(output/"plans.csv", plans)
    passed = [item for item in poses if item["reason"] == "ok"]
    accepted = [item for item in plans if item["reason"] == "ok"]
    changed = [item for item in plans if item["detected"]]
    summary = dict(model=VERSION, firstSeed=start, count=count,
                   fullPose=dict(outcomes=Counter(item["reason"] for item in poses),
                                 acceptedMm=distribution([x["mm"] for x in passed]),
                                 acceptedDegrees=distribution([x["degrees"] for x in passed]),
                                 acceptedIterations=distribution([x["iterations"] for x in passed])),
                   planning=dict(outcomes=Counter(item["reason"] for item in plans),
                                 routes=Counter(item["route"] for item in plans),
                                 attemptedSweepSamples=sum(item["samples"] for item in plans),
                                 acceptedDurationS=distribution([x["durationS"] for x in accepted]),
                                 acceptedObstacleClearanceMm=distribution(
                                     [x["clearanceMm"] for x in accepted]),
                                 moving=sum(x["scene"] == "moving" for x in plans),
                                 detected=len(changed), replanned=sum(x["reason"] == "ok" for x in changed)))
    result = json.dumps(summary, indent=2, sort_keys=True, allow_nan=False)
    (output/"numerical.json").write_text(result+"\n", encoding="utf-8")
    print(result)
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--count", type=int, default=1024)
    parser.add_argument("--start", type=int, default=10000)
    args = parser.parse_args()
    if args.count < 1 or args.start < 0:
        parser.error("invalid seed range")
    args.output.mkdir(exist_ok=True, parents=True)
    study(args.start, args.count, args.output)
