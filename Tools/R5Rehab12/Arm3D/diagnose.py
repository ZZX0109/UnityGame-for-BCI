"""Replay primary protective stops and compare gated vs raw contact manifolds."""
import argparse
import csv
import json
from pathlib import Path

import pybullet as pb

from dynamics import arm_tip, simulate
from task import generate, route


def inspect(seed):
    plan = route(generate(seed))
    last = {}

    def observer(t, phase, tcp, obj, left, right, state, obstacle):
        if phase == "fall":
            return
        robot = next(i for i in range(pb.getNumBodies()) if pb.getNumJoints(i) == 8)
        item = next(i for i in range(pb.getNumBodies())
                    if abs(pb.getDynamicsInfo(i, -1)[0]-plan.task.mass) < 1e-9)
        raw = pb.getContactPoints(robot, item)
        forces, separations, alignment = [], [], []
        _, axis = arm_tip(robot)
        for pad in (6, 7):
            points = [c for c in raw if c[3] == pad and c[9] > 0.]
            dots = [(1 if pad == 7 else -1)*sum(x*y for x, y in zip(c[7], axis))
                    for c in points]
            alignment.append(round(max(dots), 6) if dots else None)
            forces.append(round(sum(c[9] for c in points), 5))
            separations.append(round(min(c[8] for c in points)*1000., 6) if points else None)
        last.update(phase=phase, timeMs=round(t*1000., 2),
                    rawN=forces, maxAlignment=alignment, gatedN=[round(left, 5), round(right, 5)],
                    closestLoadedGapMm=separations)

    result = simulate(plan, observe=observer)
    last.update(seed=seed, event=result["event"], landedAfterSlip=result["landedAfterSlip"],
                maxVerticalSlipMm=result["maxVerticalSlipMm"])
    return dict(last)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("folder", type=Path)
    folder = cli.parse_args().folder
    with (folder/"trials.csv").open(encoding="utf-8", newline="") as stream:
        stops = [int(x["seed"]) for x in csv.DictReader(stream)
                 if x["mode"] == "normal" and x["event"] == "slip"]
    connection = pb.connect(pb.DIRECT)
    try:
        samples = [inspect(seed) for seed in stops]
    finally:
        pb.disconnect(connection)
    out = json.dumps(samples, sort_keys=True, allow_nan=False, indent=2)
    (folder/"stops.json").write_text(out+"\n", encoding="utf-8")
    print(out)
    if any(x["event"] != "slip" for x in samples):
        raise SystemExit("stop no longer reproduced")
