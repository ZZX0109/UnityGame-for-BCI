"""Recompute the pose goals and compare the closed form against per-seed DLS data."""
import argparse
from collections import Counter
import csv
import json
from pathlib import Path

import numpy as np

from arm import LOW, HIGH, analytic_ik, fk
from batch import distribution


def check(folder):
    with (folder/"poses.csv").open(encoding="utf-8", newline="") as stream:
        rows = list(csv.DictReader(stream))
    outcomes = Counter()
    recovered = []
    steps = []
    for row in rows:
        seed = int(row["seed"])
        rng = np.random.default_rng(seed+1000000)
        target = rng.uniform(LOW+.06, HIGH-.06)
        p, r = fk(target)
        initial = np.clip(target+rng.normal(0, .20, 6), LOW, HIGH)
        answer = analytic_ik(p, r, initial)
        outcomes[answer.reason] += 1
        if answer.q is not None:
            steps.append(float(np.linalg.norm(answer.q-initial)))
        if row["reason"] != "ok":
            recovered.append(dict(seed=seed, dls=row["reason"], dlsMm=row["mm"],
                                  dlsDegrees=row["degrees"], analytic=answer.reason,
                                  analyticMm=answer.position_mm, analyticDegrees=answer.angle_deg,
                                  jointDistanceRad=None if answer.q is None else steps[-1]))
    result = dict(n=len(rows), outcomes=outcomes, jointSpaceDistanceRad=distribution(steps),
                  dlsFailures=recovered)
    out = json.dumps(result, indent=2, sort_keys=True, allow_nan=False)
    (folder/"crosscheck.json").write_text(out+"\n", encoding="utf-8")
    print(out)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("folder", type=Path)
    check(cli.parse_args().folder)
