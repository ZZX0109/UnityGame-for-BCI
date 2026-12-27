"""Replay the same frozen scenes in Arm3D's original Bullet harness."""
import argparse
import csv
from dataclasses import asdict
from hashlib import sha256
import json
from math import atan2, dist, degrees, radians
from multiprocessing import get_context
from pathlib import Path

from arm_source import ARM_DIR
import pybullet as pb

from dynamics import arm_tip, simulate
from task import generate, route

OLD_STOPS = (10087, 10098, 10103, 10132)
START = 52000
COUNT = 192
PAIRED = 24
FAULTS = ("cancel", "wrong", "weak", "no_contact")


def jobs(start=START, count=COUNT, paired=PAIRED):
    if start < 20000 or not 1 <= paired <= count:
        raise ValueError("need disjoint, positive held-out and fault cohorts")
    yield from (("prior", seed, "normal") for seed in OLD_STOPS)
    yield from (("new", seed, "normal") for seed in range(start, start+count))
    for seed in range(start, start+paired):
        yield from (("controls", seed, mode) for mode in FAULTS)


class Monitor:
    """Read-only contact diagnostics. The 400 Hz safety logic lives in Arm3D."""
    def __init__(self, plan, save=False):
        self.plan = plan
        self.robot = self.item = None
        self.save = save
        self.trace = []
        self.min_direction = self.min_gated_load = self.min_raw_load = None
        self.max_eccentricity = self.max_delta = self.max_yaw_rate = 0.
        self.disagreements = self.observations = 0
        self.prev = None
        self.last = 0.
        self.phase = None
        self.final_yaw = None

    def __call__(self, time, phase, tip, obj, left, right, state, obstacle):
        if self.robot is None:
            ids = [pb.getBodyUniqueId(i) for i in range(pb.getNumBodies())]
            self.robot, = [i for i in ids if pb.getNumJoints(i) == 8]
            self.item, = [i for i in ids if abs(pb.getDynamicsInfo(i, -1)[0]-self.plan.task.mass)<1e-10]
        if phase == "fall":
            return
        self.last, self.phase = time, phase
        if phase == "settle":
            self.final_yaw = pb.getEulerFromQuaternion(pb.getBasePositionAndOrientation(self.item)[1])[2]
        if phase not in ("lift", "outbound", "transfer", "detour", "lower", "pause"):
            return
        _, axis = arm_tip(self.robot)
        normals = [None, None]
        loads = [0., 0.]
        for p in pb.getContactPoints(self.robot, self.item):
            index = p[3]-6
            if index not in (0, 1) or p[9] <= 0.:
                continue
            loads[index] += p[9]
            alignment = (2*index-1)*sum(a*b for a,b in zip(p[7], axis))
            normals[index] = max(normals[index] if normals[index] is not None else -1., alignment)
        self.observations += 1
        if None not in normals:
            quality = min(normals)
            if self.min_direction is None or quality < self.min_direction:
                self.min_direction = quality
        self.min_gated_load = min(left, right) if self.min_gated_load is None else min(left, right, self.min_gated_load)
        self.min_raw_load = min(loads) if self.min_raw_load is None else min(*loads, self.min_raw_load)
        self.disagreements += int(min(left, right) <= .08 and min(loads) > .08)
        self.max_delta = max(self.max_delta, abs(loads[0]-loads[1]))
        self.max_eccentricity = max(self.max_eccentricity, dist(tip, obj))
        yaw = atan2(axis[1], axis[0])
        if self.prev is not None:
            self.max_yaw_rate = max(self.max_yaw_rate, abs(yaw-self.prev[1])/(time-self.prev[0]))
        self.prev = time, yaw
        if self.save:
            self.trace.append(dict(ms=round(time*1000, 1), phase=phase, yawDeg=round(degrees(yaw), 4),
                                   cosMinus=rounded(normals[0]), cosPlus=rounded(normals[1]),
                                   rawMinusN=rounded(loads[0]), rawPlusN=rounded(loads[1]),
                                   gatedMinusN=rounded(left), gatedPlusN=rounded(right),
                                   offsetMm=rounded(dist(tip, obj)*1000)))

    def summary(self):
        offset = self.max_eccentricity*1000 if self.observations else None
        final_error = abs(degrees(self.final_yaw-self.plan.task.final_yaw)) if self.final_yaw is not None else None
        return dict(stopPhase=self.phase, lastMs=round(self.last*1000, 1),
                    sampledHolds=self.observations, gatedLossSamples=self.disagreements,
                    minCos=rounded(self.min_direction), minGatedN=rounded(self.min_gated_load),
                    minRawN=rounded(self.min_raw_load), peakOffsetMm=rounded(offset),
                    maxPadDifferenceN=rounded(self.max_delta) if self.observations else None,
                    peakYawRadS=rounded(self.max_yaw_rate) if self.observations else None,
                    finalYawErrorDeg=rounded(final_error))


def rounded(x):
    return None if x is None else round(float(x), 6)


def task_signature(task):
    spec = json.dumps(asdict(task), default=lambda x: x.tolist(), sort_keys=True, allow_nan=False)
    return sha256(spec.encode()).hexdigest()[:16]


def scene(cohort, seed):
    task = generate(seed)
    if cohort == "stress":
        # A separate, deliberately high-turn cohort. Hold position, shape,
        # material and mass fixed. Alternate signs within each shape.
        sign = 1. if (seed//4)%2 else -1.
        task.yaw = sign*radians(22.+(seed%7)*.5)
        task.final_yaw = -sign*radians(21.+(seed%11)*.3)
    return task


def trial(job, strategy="baseline", save=False):
    cohort, seed, mode = job
    if not pb.isConnected():
        pb.connect(pb.DIRECT)
    task = scene(cohort, seed)
    signature = task_signature(task)
    plan = route(task)
    if plan.reason != "ok":
        raise RuntimeError((seed, plan.reason))
    duration0 = plan.total_time
    if strategy == "baseline":
        action = "original"
    else:
        from policy import adapt
        plan, action = adapt(plan, strategy)
    if signature != task_signature(task) or signature != task_signature(plan.task):
        raise AssertionError("scene changed")
    monitor = Monitor(plan, save)
    outcome = simulate(plan, mode=mode, observe=monitor, sync=True)
    row = dict(cohort=cohort, strategy=strategy, signature=signature, **outcome,
               change=action, plannedS=rounded(plan.total_time), addedS=rounded(plan.total_time-duration0),
               turnDeg=rounded(degrees(task.final_yaw-task.yaw)), **monitor.summary())
    return row, monitor.trace


def execute(args):
    job, strategy = args
    return trial(job, strategy)[0]


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("file", type=Path)
    cli.add_argument("--strategy", choices=["baseline", "controlled"], required=True)
    cli.add_argument("--start", type=int, default=START)
    cli.add_argument("--count", type=int, default=COUNT)
    cli.add_argument("--paired", type=int, default=PAIRED)
    cli.add_argument("--workers", type=int, choices=(1, 2), default=1)
    cli.add_argument("--stress", action="store_true", help="only run 64 prescribed high-turn scenes")
    args = cli.parse_args()
    args.file.parent.mkdir(parents=True, exist_ok=True)
    batch = list(jobs(args.start, args.count, args.paired))
    if args.stress:
        batch = [("stress", seed, "normal") for seed in range(70000, 70064)]
    print("Arm3D source", ARM_DIR.name, len(batch), args.strategy, flush=True)
    with get_context("spawn").Pool(args.workers) as pool, args.file.open("w", newline="", encoding="utf-8") as f:
        queue = ((item, args.strategy) for item in batch)
        for n, row in enumerate(pool.imap(execute, queue), 1):
            if n == 1:
                writer = csv.DictWriter(f, row.keys(), lineterminator="\n")
                writer.writeheader()
            writer.writerow(row)
            f.flush()
            if not n % 32 or n == len(batch):
                print(n, "/", len(batch), flush=True)


if __name__ == "__main__":
    main()
