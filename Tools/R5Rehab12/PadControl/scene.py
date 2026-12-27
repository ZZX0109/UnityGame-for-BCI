"""M11 virtual test bed. Same object generator, contact thresholds and windows as PadStudy."""

import random
import sys
from pathlib import Path
from typing import NamedTuple

import pybullet as p

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "PadStudy"))
import grasp as base

JOINTS = tuple(range(6))
GAINS = [0.4] * 6
STEPS = 264
LIMIT = 0.002


class Sensors(NamedTuple):
    stage: float
    z: float
    thumb: float
    opposing: float
    support: float
    x: float = 0.0
    y: float = 0.0

    @property
    def both(self):
        return self.thumb > LIMIT and self.opposing > LIMIT


class Command(NamedTuple):
    lift: float
    pads: tuple
    load: float


def reference(k, load=4.8, inactive=False):
    up = 0.064 * (base.smooth((k - 64) / 54) - base.smooth((k - 150) / 54))
    close = 0.038 * (base.smooth((k - 8) / 45) - base.smooth((k - 218) / 34))
    return Command(up, (0.0 if inactive else close, close, close, close, close), load)


def setup(seed, mode, condition):
    """Reproduce PadStudy.trial initialization. Here both controllers use the identical reset."""
    rng = random.Random(51100 + seed)
    shape = "box" if seed % 2 else "cylinder"
    width = rng.uniform(0.039, 0.078)
    mass = rng.uniform(0.05, 0.26)
    mu = rng.uniform(0.45, 0.9)
    dx = rng.uniform(-0.004, 0.004)
    dy = rng.uniform(-0.004, 0.004)
    p.resetSimulation()
    p.setGravity(0, 0, -9.81)
    p.setPhysicsEngineParameter(
        fixedTimeStep=1 / base.HZ, numSolverIterations=45, deterministicOverlappingPairs=1
    )
    plane = p.createMultiBody(0, p.createCollisionShape(p.GEOM_PLANE))
    if shape == "box":
        geom = p.createCollisionShape(p.GEOM_BOX, halfExtents=[width / 2, 0.041, 0.04])
    else:
        geom = p.createCollisionShape(p.GEOM_CYLINDER, radius=width / 2, height=0.08)
    obj = p.createMultiBody(mass, geom, basePosition=(dx, dy, 0.0402))
    mu = {"slick": 0.04, "reduced": 0.18}.get(condition, mu)
    p.changeDynamics(obj, -1, lateralFriction=mu, restitution=0)
    rig = base.hand(mode)
    if condition == "no_thumb":
        p.setCollisionFilterPair(rig, obj, 1, -1, 0)
    meta = {
        "seed": seed,
        "mode": mode,
        "condition": condition,
        "shape": shape,
        "width_mm": round(width * 1000, 3),
        "mass_g": round(mass * 1000, 3),
        "mu": round(mu, 4),
    }
    return rig, obj, plane, meta


def advance(rig, n, action):
    targets = [action.lift, *action.pads[: n + 1], *([0.0] * (4 - n))]
    forces = [80.0, action.load] + [action.load / n] * n + [2.0] * (4 - n)
    p.setJointMotorControlArray(
        rig, JOINTS, p.POSITION_CONTROL, targetPositions=targets, forces=forces, positionGains=GAINS
    )
    p.stepSimulation()


def observe(rig, obj, plane, n):
    pos = p.getBasePositionAndOrientation(obj)[0]
    z = pos[2] - 0.04
    pads = set()
    thumb = opposing = 0.0
    for point in p.getContactPoints(rig, obj):
        link = point[3]
        force = point[9]
        if force > LIMIT:
            pads.add(link)
            if link == 1:
                thumb += force
            elif 2 <= link <= n + 1:
                opposing += force
    table = sum(c[9] for c in p.getContactPoints(obj, plane) if c[9] > LIMIT)
    stage = p.getJointState(rig, 0)[0]
    return Sensors(stage, z, thumb, opposing, table, pos[0], pos[1]), pads, pos


def trial(seed, mode, condition, controller=None, trace=None, constant=4.8):
    rig, obj, plane, meta = setup(seed, mode, condition)
    n = len(base.GRASPS[mode])
    lifted = opposed = supported = opened = stable = 0
    peak = slip = 0.0
    pads_seen = set()
    residual = unsupported = misheight = 0
    max_load = avg_load = 0.0
    max_command = 0.0
    max_xy2 = peak_reaction = 0.0
    first_contact = -1
    post_landing_travel = 0.0
    last = Sensors(0, 0, 0, 0, 0)
    for k in range(STEPS):
        if controller is None:
            command = reference(k, constant, condition in ("no_thumb", "parked"))
        else:
            mute = condition == "blind_thumb" or (condition == "cut_thumb" and k >= 125)
            sensors = last._replace(thumb=0.0) if mute else last
            if condition == "blind_support" and k >= 150:
                sensors = sensors._replace(support=0.0)
            positions = tuple(state[0] for state in p.getJointStates(rig, JOINTS[1:]))
            command = controller.step(k, sensors, positions)
        advance(rig, n, command)
        last, hits, pos = observe(rig, obj, plane, n)
        z = last.z
        peak = max(z, peak)
        max_command = max(max_command, command.lift)
        max_load = max(max_load, command.load)
        avg_load += command.load
        on_table = last.support > LIMIT
        both = last.both
        if both and first_contact < 0:
            first_contact = k
        max_xy2 = max(max_xy2, last.x**2 + last.y**2)
        peak_reaction = max(peak_reaction, last.thumb, last.opposing)
        if k == 217:
            anchor = pos
        if k >= 218:
            post_landing_travel = max(
                post_landing_travel, (pos[0] - anchor[0]) ** 2 + (pos[1] - anchor[1]) ** 2
            )
        if trace is not None:
            trace.append(
                dict(
                    k=k,
                    **last._asdict(),
                    lift=command.lift,
                    load=command.load,
                    pads=len(hits),
                    cmd_thumb=command.pads[0],
                    cmd_other=command.pads[1],
                    phase_stop=controller.stop if controller else "",
                    release=controller.release if controller else 218,
                    speed=p.getBaseVelocity(obj)[0][2],
                )
            )
        # Keep PadStudy's original nominal target when measuring lag, even on aborted lifts.
        if 118 <= k < 150:
            pads_seen.update(hits)
            if z > 0.05 and not on_table:
                lifted += 1
                stable += int(both)
            opposed += int(both)
            slip = max(slip, 0.064 - z)
        elif 211 <= k < 218:
            supported += int(on_table and both)
        elif 254 <= k < 264:
            opened += int(on_table and not hits and abs(z) < 0.002)
            residual += int(bool(hits))
            unsupported += int(not on_table)
            misheight += int(abs(z) >= 0.002)
    status = (
        "no_lift"
        if peak < 0.05
        else "unstable"
        if stable < 30
        else "unsupported"
        if not supported
        else "release"
        if opened < 8
        else "placed"
    )
    return dict(
        **meta,
        outcome=status,
        peak_mm=round(peak * 1000, 3),
        lift_frames=lifted,
        opposed_frames=opposed,
        stable_frames=stable,
        max_lag_mm=round(slip * 1000, 3),
        contact_pads=len(pads_seen),
        supported_frames=supported,
        release_frames=opened,
        residual_frames=residual,
        detached_frames=unsupported,
        off_height_frames=misheight,
        max_load=round(max_load, 3),
        mean_limit=round(avg_load / STEPS, 3),
        max_lift_cmd_mm=round(max_command * 1000, 3),
        displacement_mm=round(1000 * (pos[0] ** 2 + pos[1] ** 2) ** 0.5, 3),
        first_opposition=first_contact,
        peak_reaction=round(peak_reaction, 3),
        max_radius_mm=round(1000 * max_xy2**0.5, 3),
        post_217_mm=round(1000 * post_landing_travel**0.5, 3),
    )
