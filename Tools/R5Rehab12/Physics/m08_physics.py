"""Run M08 synthetic gripper samples in independent PyBullet DIRECT worlds."""
from argparse import ArgumentParser
import csv
from dataclasses import dataclass
from hashlib import sha256
from importlib.metadata import version
import json
from math import acos, degrees, dist, isfinite
from pathlib import Path

import pybullet as pb


DT_MS = 2
DT = DT_MS / 1000.
CUPS = {"A": (.245, .075, 0.), "B": (.344, .075, 0.)}
GOAL = (.450, .075, 0.)
UNIT = (0., 0., 0., 1.)
FORCE_LIMIT = 6.  # PyBullet fixed constraint solver setting, not an actuator rating.


@dataclass(frozen=True)
class Sample:
    phase: str
    ms: int
    x: float
    y: float
    grip: int


def read(path):
    trials = {"A": [], "B": [], "cancel": []}
    with path.open(encoding="utf-8-sig", newline="") as f:
        rows = csv.DictReader(f)
        if rows.fieldnames != ["trial", "phase", "tMs", "x", "y", "grip"]:
            raise ValueError("M08 trajectory header")
        for row in rows:
            group = trials[row["trial"]]
            s = Sample(row["phase"], int(row["tMs"]), float(row["x"]), float(row["y"]),
                       int(row["grip"]))
            if (s.ms != len(group)*20 or s.grip not in (0, 1) or
                    not all(map(isfinite, (s.x, s.y)))):
                raise ValueError(f"invalid trajectory at CSV line {rows.line_num}")
            group.append(s)
    if any(len(v) < 2 for v in trials.values()):
        raise ValueError("missing trajectory")
    return trials


def interpolate(samples):
    # Commands are held until the next timestamp. Only the Cartesian reference
    # is interpolated. The cups are driven by the solver at all times.
    for one, two in zip(samples, samples[1:]):
        for t in range(one.ms, two.ms, DT_MS):
            f = (t-one.ms) / (two.ms-one.ms)
            yield Sample(one.phase, t, one.x+(two.x-one.x)*f, one.y+(two.y-one.y)*f, one.grip)
    yield samples[-1]


def box(size, center, kg=0.):
    shape = pb.createCollisionShape(pb.GEOM_BOX, halfExtents=[v/2 for v in size])
    body = pb.createMultiBody(kg, shape, basePosition=center)
    pb.changeDynamics(body, -1, lateralFriction=.55, restitution=0.)
    return body


def contact_force(body, other, side=0):
    # Normal on the jaw must point inward, towards the cup, with loaded contact.
    return sum(pt[9] for pt in pb.getContactPoints(bodyA=body, bodyB=other)
               if pt[8] <= 0. and (not side or side*pt[7][2] < -.9))


def pose(body):
    return pb.getBasePositionAndOrientation(body)[0]


def speed(body):
    linear, _ = pb.getBaseVelocity(body)
    return dist(linear, (0., 0., 0.))


def tilt(body):
    _, q = pb.getBasePositionAndOrientation(body)
    return degrees(acos(max(-1., min(1., pb.getMatrixFromQuaternion(q)[4]))))


def mm(metres):
    return round(metres*1000., 4)


def trial(samples, expected, mode="normal"):
    pb.resetSimulation()
    pb.setGravity(0., -9.81, 0.)
    pb.setTimeStep(DT)
    pb.setPhysicsEngineParameter(numSolverIterations=80, deterministicOverlappingPairs=1)
    table = box((1., .04, .4), (.3, -.02, 0.))
    cups = {name: box((.06, .15, .06), center, .15) for name, center in CUPS.items()}
    target = cups[expected]
    neighbor = cups["B" if expected == "A" else "A"]
    half_gap = .043
    jaws = {side: box((.034, .050, .010), (0., .4, side*.048)) for side in (-1, 1)}
    for jaw in jaws.values():
        # Soft finger pads avoid an unbounded rigid squeeze at closed width.
        pb.changeDynamics(jaw, -1, contactStiffness=2800., contactDamping=24.)

    constraint = None
    attached_at = released_at = collision_at = pause_start = None
    pause_drift = neighbor_drift = slip = max_height = 0.
    touches = set()
    contact_ms = None
    loaded_steps = missing_steps = gap = longest_gap = 0
    loads = []
    settle = []
    for s in interpolate(samples):
        if mode == "cancel" and s.phase == "supported_pause" and pause_start is None:
            pause_start = pose(target)
            pause_ms = s.ms
        if not s.grip and constraint is not None:
            pb.removeConstraint(constraint)
            constraint, released_at = None, s.ms

        closed = .037 if mode == "no_contact" else .0295
        demand = closed if s.grip else .043
        half_gap += max(-.08*DT, min(.08*DT, demand-half_gap))
        for side, jaw in jaws.items():
            pb.resetBasePositionAndOrientation(jaw, (s.x, s.y, side*(half_gap+.005)), UNIT)

        if constraint is not None:
            anchor = (s.x+offset[0], s.y+offset[1], offset[2])
            pb.changeConstraint(constraint, anchor, orientation, maxForce=FORCE_LIMIT)

        pb.stepSimulation()
        if collision_at is None and contact_force(target, neighbor) > .01:
            collision_at = s.ms
        neighbor_drift = max(neighbor_drift, dist(pose(neighbor), CUPS["B" if expected == "A" else "A"]))
        center = pose(target)
        max_height = max(max_height, center[1])
        if pause_start is not None:
            pause_drift = max(pause_drift, dist(center, pause_start))
        if constraint is not None:
            slip = max(slip, dist(center, anchor))

        if s.grip:
            pressure = {key: [contact_force(cup, jaw, side) for side, jaw in jaws.items()]
                        for key, cup in cups.items()}
            loaded = {key for key, forces in pressure.items() if min(forces) > .05}
            touches.update(loaded)
            if loaded and contact_ms is None:
                contact_ms = s.ms
            if loaded - {expected}:
                # Reject mismatches, including simultaneous contact with both cups.
                break
            if constraint is not None:
                loaded_steps += 1
                gap = 0 if expected in loaded else gap+1
                missing_steps += int(not loaded)
                longest_gap = max(longest_gap, gap)
            if loaded == {expected} and attached_at is None:
                loads = [round(f, 4) for f in pressure[expected]]
                offset = (center[0]-s.x, center[1]-s.y, center[2])
                orientation = pb.getBasePositionAndOrientation(target)[1]
                constraint = pb.createConstraint(target, -1, -1, -1, pb.JOINT_FIXED,
                                                 (0., 0., 0.), (0., 0., 0.), center,
                                                 childFrameOrientation=orientation)
                pb.changeConstraint(constraint, center, orientation, maxForce=FORCE_LIMIT)
                attached_at = s.ms
        if s.ms >= samples[-1].ms-500:
            settle.append((contact_force(target, table), speed(target), tilt(target)))

    error = dist(pose(target), GOAL)
    # Evaluate a half second of settled support, not the release frame alone.
    stable = (len(settle) == 1+500//DT_MS and all(
        f > .5 and v < .005 and angle < 1. for f, v, angle in settle))
    clear = (collision_at is None and neighbor_drift < .001 and slip < .003
             and longest_gap*DT_MS <= 20)
    if mode == "no_contact":
        ok = (not touches and attached_at is None and max_height < .076 and
              dist(pose(target), CUPS[expected]) < .001 and stable and clear)
    elif mode == "wrong_target":
        ok = touches == {"B"} and attached_at is None and max_height < .076 and clear
    elif mode == "cancel":
        ok = (pause_start is not None and s.ms-pause_ms >= 1000 and constraint is not None
              and touches == {expected} and released_at is None and center[1] > .18 and pause_drift < .002
              and speed(target) < .005 and tilt(target) < 1. and clear)
    else:
        ok = (attached_at is not None and released_at is not None and stable
              and touches == {expected} and max_height > .18 and error < .002 and clear)
    return dict(passed=ok, expected=expected, bilateral=sorted(touches),
                firstContactMs=contact_ms, constrainedSteps=loaded_steps,
                bilateralLossSteps=missing_steps, longestLossMs=longest_gap*DT_MS,
                attachMs=attached_at, jawForcesAtAttachN=loads, releaseMs=released_at,
                cupCollisionMs=collision_at, maxNeighborDriftMm=mm(neighbor_drift),
                maxServoErrorMm=mm(slip) if attached_at is not None else None, peakCenterHeightMm=mm(max_height),
                finalCenterMm=[mm(v) for v in center],
                goalErrorMm=mm(error) if mode == "normal" else None,
                stableOnTable=stable if settle else None, finalSpeedMmPerSec=mm(speed(target)),
                supportPauseMs=s.ms-pause_ms if pause_start is not None else None,
                maxPauseDriftMm=mm(pause_drift) if pause_start is not None else None,
                constrainedAtEnd=constraint is not None)


def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("trajectory", type=Path)
    parser.add_argument("--report", type=Path)
    parser.add_argument("--expect-obstruction", action="store_true",
                        help="historical fixture must fail A due to inter-cup contact")
    args = parser.parse_args()
    trials = read(args.trajectory)
    client = pb.connect(pb.DIRECT)
    try:
        cases = {"A": trial(trials["A"], "A"), "B": trial(trials["B"], "B"),
                 "cancel": trial(trials["cancel"], "A", "cancel"),
                 "no_contact": trial(trials["A"], "A", "no_contact"),
                 "wrong_target": trial(trials["B"], "A", "wrong_target")}
    finally:
        pb.disconnect(client)
    expected = all(result["passed"] for result in cases.values())
    if args.expect_obstruction:
        expected = (not cases["A"]["passed"] and cases["A"]["cupCollisionMs"] is not None
                    and all(case["passed"] for name, case in cases.items() if name != "A"))
    report = dict(source="M08 synthetic CSV / PyBullet DIRECT", pybullet=version("pybullet"),
                  dtMs=DT_MS, samples=sum(map(len, trials.values())),
                  sha256=sha256(args.trajectory.read_bytes()).hexdigest(),
                  historicalObstructionExpected=args.expect_obstruction,
                  matchedExpectation=expected, cases=cases)
    out = json.dumps(report, indent=2, sort_keys=True, allow_nan=False)
    if args.report:
        args.report.write_text(out+"\n", encoding="utf-8")
    print(out)
    if not expected:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
