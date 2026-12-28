"""Offline checks for loss of fast movement detail in dimensionless squared jerk."""
import argparse
from math import pi
from pathlib import Path

import numpy as np

from .contract import csv_write, fresh, write_json
from .wrist_smoothness import analyse, fixture

# For disjoint unit quintics, add 720 * (step distance / net distance)^2
# divided by the fifth power of each step's fraction of total duration.
REFERENCE = {
    "cycloid": 8 * pi**4,
    "pause": 360 / .4**5,
    "turn": 720 / .5**5,
    "late_turn": 360 * (.8**-5 + .2**-5),
}


def step(u):
    v = np.clip(u, 0., 1.)
    return v**3 * (10 + v * (-15 + 6 * v))


def trajectory(shape, u):
    x = np.zeros_like(u, dtype=float)
    y = np.zeros_like(x)
    if shape == "cycloid":
        x = u - np.sin(2*pi*u)/(2*pi)
    elif shape == "pause":
        x = .5 * (step(u/.4) + step((u-.6)/.4))
    elif shape in ("turn", "late_turn"):
        split = .5 if shape == "turn" else .8
        x = step(u/split)/np.sqrt(2)
        y = step((u-split)/(1-split))/np.sqrt(2)
    else:
        raise ValueError("unknown_shape")
    return .25 * np.column_stack((x, y, np.zeros_like(x)))


def sample(shape, hz, jitter, noise_mm, seed):
    # Reuse the same clock and position errors across shapes and both fit spans.
    rows = fixture(hz, jitter, noise_mm, seed, distance=0.)
    u = np.array([r["t_us"] for r in rows]) / 1e6
    for row, point in zip(rows, trajectory(shape, u), strict=True):
        row["trial"] = shape
        row["p_m"] = (point + row["p_m"]).tolist()
    return rows


def sweep(dest):
    runs, groups = [], []
    for shape, ref in REFERENCE.items():
        for hz in (30, 60, 90, 120):
            for jitter, noise, n in ((0., 0., 1), (.2, 0., 10), (.2, .1, 10)):
                records = [sample(shape, hz, jitter, noise, seed) for seed in range(n)]
                for span in (.15, .30):
                    case = dict(shape=shape, hz=hz, jitter=jitter, sigma_mm=noise,
                                span_s=span, reference=ref)
                    group = []
                    for seed, rows in enumerate(records):
                        values = analyse(rows, span_s=span)
                        if values["reason"] not in ("", "insufficient_fit_support"):
                            raise ValueError(values["reason"])
                        group.append(dict(**case, seed=seed, **values))
                    runs.extend(group)
                    ratios = [r["polynomial"]/ref for r in group if r["polynomial"] is not None]
                    groups.append(dict(**case, n=n, valid=len(ratios),
                                       raw_ratio=float(np.median([r["raw"]/ref for r in group])),
                                       fit_ratio=float(np.median(ratios)) if ratios else None,
                                       median_abs_error=float(np.median(np.abs(np.array(ratios)-1)))
                                       if ratios else None))
    csv_write(dest/"runs.csv", list(runs[0]), runs)
    csv_write(dest/"groups.csv", list(groups[0]), groups)
    write_json(dest/"summary.json", dict(source="synthetic", offline_only=True,
               trajectories=len(runs)//2, evaluations=len(runs), groups=len(groups),
               unsupported=sum(g["n"]-g["valid"] for g in groups), reference=REFERENCE))


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--out", type=Path, required=True)
    sweep(fresh(cli.parse_args().out))
