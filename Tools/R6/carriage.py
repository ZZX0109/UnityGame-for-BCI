"""Additional PyBullet transfer task. Two finite-force wrist rails, no object commands."""

import sys, math, time
from pathlib import Path
from load_guard import LoadGuard, p, base, LIMIT, scene_hash, aggregate
from scene import setup, Sensors
from trial import ROOT, dump, revision


def digit(sign):
    """Lower corner contact on the finger only. Distances in metres."""
    roots = [-0.0017, 0.0017]
    toes = [[sign * (0.006 + 0.00012 - 0.00027), y, 0.00055 - 0.043] for y in roots]
    # The shank ends 1 mm above the table. Thin struts join both tips to it.
    stems = [[sign * 0.00492, y, -0.0423] for y in roots]
    return p.createCollisionShapeArray(
        shapeTypes=[p.GEOM_SPHERE] * 5 + [p.GEOM_BOX] * 3,
        radii=[0.006] * 3 + [0.00027] * 2 + [0] * 3,
        halfExtents=[[0, 0, 0]] * 5
        + [[0.004, 0.003, 0.021]]
        + [[0.001, 0.00025, 0.00035]] * 2,
        collisionFramePositions=[[0, 0, z] for z in (0.010, -0.010, -0.036)]
        + toes
        + [[0, 0, -0.021]]
        + stems,
    )


def mount(mode, pad_type="flat", preposition=0.0):
    # Two convex pads fixed to one finger link. No joints or constraints on the object.
    scale = 0.72 if pad_type in ("compact", "cradle", "toe") else 1.0
    offsets = [scale * y for y in base.GRASPS[mode]]
    opposing = offsets + [0.060 + 0.017 * k for k in range(4 - len(offsets))]
    if pad_type == "toe":
        pad = digit(-1)
    elif pad_type == "flat":
        pad = p.createCollisionShape(p.GEOM_BOX, halfExtents=(0.006, 0.007, 0.016))
    elif pad_type in ("twin", "compact", "cradle"):
        pad = p.createCollisionShapeArray(
            shapeTypes=[p.GEOM_SPHERE] * 2,
            radii=[0.006] * 2,
            collisionFramePositions=[[0, 0, 0.010], [0, 0, -0.010]],
        )
    else:
        raise ValueError("unknown pad type")
    shapes = [pad] * 5
    if pad_type == "toe":
        shapes[0] = digit(1)
    if pad_type == "cradle":
        # Two parallel columns on the thumb restrain lateral rolling. On a pinch
        # the opposite pad has the same shape. Other digits retain 12 mm width.
        shapes[0] = p.createCollisionShapeArray(
            shapeTypes=[p.GEOM_SPHERE] * 4,
            radii=[0.006] * 4,
            collisionFramePositions=[
                [0, y, z] for y in (-0.006, 0.006) for z in (0.010, -0.010)
            ],
        )
        if mode == "pinch":
            shapes[1] = shapes[0]
    if not abs(preposition) <= 0.0015:
        raise ValueError("pre-position outside fixture range")
    rig = p.createMultiBody(
        baseMass=0,
        baseCollisionShapeIndex=-1,
        basePosition=[0, 0, 0.043 + preposition],
        linkMasses=[0.18] * 3 + [0.023] * 5,
        linkCollisionShapeIndices=[-1] * 3 + shapes,
        linkVisualShapeIndices=[-1] * 8,
        linkPositions=[base.ZERO] * 3
        + [(-0.056, 0, 0)]
        + [(0.056, y, 0) for y in opposing],
        linkOrientations=[base.ROT] * 8,
        linkInertialFramePositions=[base.ZERO] * 8,
        linkInertialFrameOrientations=[base.ROT] * 8,
        linkParentIndices=[0, 1, 2] + [3] * 5,
        linkJointTypes=[p.JOINT_PRISMATIC] * 8,
        linkJointAxis=[(1, 0, 0), (0, 1, 0), (0, 0, 1), (1, 0, 0)] + [(-1, 0, 0)] * 4,
    )
    for i in range(3, 8):
        p.changeDynamics(
            rig, i, lateralFriction=0.8, spinningFriction=0.0005, restitution=0
        )
    return rig


class Differential(LoadGuard):
    def step(self, k, s, encoders):
        if k == 19 and self.weight >= 1.8:
            # Reuse the earlier closing schedule for high support loads.
            self.light = True
        return super().step(k, s, encoders)

    def correction(self, x, k):
        if k <= 95:
            self.neutral = self.prev_x = x
            return 0.0
        return self.trim(x)

    def trim(self, x):
        v = 240 * (x - self.prev_x)
        self.prev_x = x
        return max(-1.4, min(1.4, -600 * (x - self.neutral) - 18 * v))


class Brake(Differential):
    def correction(self, x, k):
        if self.start is None or k <= self.start:
            self.neutral = self.prev_x = x
            return 0.0
        return self.trim(x)

    def step(self, k, s, encoders):
        cmd = super().step(k, s, encoders)
        if self.stop or self.hold_height is not None or self.start is None:
            return cmd
        # Spread the braking impulse over the return instead of a late deceleration.
        if self.start < k < 118 and (self.weight >= 1.8 or self.weight <= 0.64):
            t = (k - self.start) / (118 - self.start)
            a = 0.85
            return cmd._replace(
                lift=0.064 * (t * t / a if t < a else 1 - (1 - t) ** 2 / (1 - a))
            )
        if 150 <= k < 210:
            t = (210 - k) / 60
            a = 0.83
            return cmd._replace(
                lift=0.064 * (t * t / a if t < a else 1 - (1 - t) ** 2 / (1 - a))
            )
        return cmd


class Traction(Brake):
    """Measure transfer of load from table to pads before the horizontal motion."""

    def __init__(self):
        super().__init__()
        self.stalled = 0

    def step(self, k, s, encoders):
        if k == 19 and self.weight >= 1.55:
            self.light = True  # select the earlier closing schedule
        cmd = super().step(k, s, encoders)
        if self.stop or self.hold_height is not None or self.start is None:
            return cmd
        # Only while still on the table. Never infer friction from the trial label.
        if self.start < k < 96:
            stalled = (
                s.both
                and s.stage - s.z > 0.001
                and s.z < 0.0005
                and self.weight > 0
                and s.support > 0.20 * self.weight
            )
            self.stalled = self.stalled + 1 if stalled else 0
            if self.stalled >= 2:
                self.abort(k, "traction_shortfall", s.stage)
                return cmd._replace(lift=s.stage)
        if not self.light or self.start >= 64:
            return cmd
        # Reduce acceleration against gravity on both outward and return strokes.
        if self.start < k < 118:
            t = (k - self.start) / (118 - self.start)
        elif 150 <= k < 214:
            t = (214 - k) / 64
        else:
            return cmd
        a = 0.89
        return cmd._replace(
            lift=0.064 * (t * t / a if t < a else 1 - (1 - t) ** 2 / (1 - a))
        )


class EdgeRelief(Brake):
    """When the outer pads advance beyond the stalled middle pair, avoid grazing a side wall."""

    factor = 0.0

    def allocate(self, positions, cmd, forces):
        middle = 0.5 * (positions[5] + positions[6])
        excess = max(positions[4], positions[7]) - middle
        self.factor = max(self.factor, base.smooth((excess - 0.003) / 0.003))
        if self.factor:
            for k in (4, 7):
                cmd[k] = min(cmd[k], max(0.0, middle + 0.007))
                share = forces[k] * self.factor * 0.9
                forces[k] -= share
                forces[5] += share * 0.5
                forces[6] += share * 0.5


def lift(
    seed,
    mode,
    condition,
    controller,
    trace,
    align=True,
    *,
    pad_type="flat",
    audit=False,
    isolate_unused=False,
    scene_factory=setup,
    preposition=0.0,
    substeps=1,
    proximity=False,
    interpolate=True,
):
    start = time.process_time()
    old, obj, plane, meta = scene_factory(seed, mode, condition)
    p.removeBody(old)
    if substeps not in (1, 2, 4):
        raise ValueError("physics subdivisions")
    if substeps != 1:
        p.setPhysicsEngineParameter(fixedTimeStep=1 / (240 * substeps))
    rig = mount(mode, pad_type, preposition)
    min_clearance = math.inf
    tip_depth = all_depth = 0.0
    gain = 1 / (1 + 1.5 * substeps) if interpolate else 1 - 0.6 ** (1 / substeps)
    previous = [0.0] * 8
    n = len(base.GRASPS[mode])
    # Parked links retain their mass but cannot catch a tipping box after a drop.
    # All three geometry arms use the same mask. Historical runs stay unchanged.
    if isolate_unused:
        for link in range(4 + n, 8):
            p.setCollisionFilterGroupMask(rig, link, 0, 0)
    ctl = controller()
    indices = tuple(range(8))
    last = Sensors(0, 0, 0, 0, 0)
    target = 0.0
    ax = ay = 0.0
    stable = open_frames = supported = 0
    high = False
    drop = False
    lag = slip = 0.0
    reaction = 0.0
    charge = 0.0
    anchor = None
    origin = None
    cross = False
    arrival = None
    max_depth = max_tilt = off_axis = 0.0
    min_contacts = n + 1
    contact_frames = 0
    stray = floor_contact = 0
    first_over = None
    normal_hold = 0.0
    for k in range(264):
        joint = [q[0] for q in p.getJointStates(rig, indices)]
        if k == 1 and align:
            ax, ay = last.x, last.y
        if not ctl.stop and k >= 96 and not cross:
            if last.both and last.support <= LIMIT and last.z > 0.025:
                cross = True
            else:
                ctl.abort(k, "transfer_interlock", last.stage)
        action = ctl.step(k, last, joint[3:])
        if (
            action.load > 9.6
            or action.lift > 0.064
            or (ctl.release == k and last.support <= LIMIT)
        ):
            raise ValueError("budget or release")
        delta = (
            ctl.correction(last.x, k)
            if isinstance(ctl, Differential) and not ctl.stop and ctl.release < 0
            else 0.0
        )
        thumb_limit = action.load + min(0.0, delta)
        other_limit = action.load - max(0.0, delta)
        if min(thumb_limit, other_limit) < 0:
            raise ValueError("negative load")
        charge += (thumb_limit + other_limit) * 0.5
        if cross and not ctl.stop:
            target = 0.032 * base.smooth((k - 96) / 53)
        centering = base.smooth((k - 1) / 13)
        cmd = [
            ax * centering + target,
            ay * centering + getattr(ctl, "lateral", 0.0),
            action.lift,
            *action.pads[: n + 1],
            *([0.0] * (4 - n)),
        ]
        forces = (
            [80.0, 80.0, 80.0, thumb_limit] + [other_limit / n] * n + [2.0] * (4 - n)
        )
        if n == 4 and isinstance(ctl, EdgeRelief) and not ctl.stop and ctl.release < 0:
            ctl.allocate(joint, cmd, forces)
        if sum(forces[4 : 4 + n]) > 9.6000001:
            raise ValueError("motor budget")
        if proximity and k < 64 and not ctl.stop and ctl.release < 0:
            # Short range near-field sensor. Never use object dimensions or ground truth
            # labels. Slow the approach only, keep loaded fingers under force control.
            for i in range(3, 4 + n):
                d = min(
                    (pt[8] for pt in p.getClosestPoints(rig, obj, 0.003, linkIndexA=i)),
                    default=0.003,
                )
                if 0.00001 < d < 0.003:
                    cmd[i] = min(cmd[i], joint[i] + max(0.00047, 1.12 * d))
        for sub in range(substeps):
            dest = cmd
            if substeps > 1 and interpolate and sub + 1 < substeps:
                dest = [
                    a + (b - a) * (sub + 1) / substeps for a, b in zip(previous, cmd)
                ]
            p.setJointMotorControlArray(
                rig,
                indices,
                p.POSITION_CONTROL,
                targetPositions=dest,
                forces=forces,
                positionGains=[gain] * 8,
            )
            p.stepSimulation()
            if pad_type == "toe":
                stage = p.getJointState(rig, 2)[0] + preposition
                min_clearance = min(min_clearance, stage + 0.00025)
                for point in p.getContactPoints(rig, obj):
                    if point[9] > LIMIT:
                        all_depth = max(all_depth, -point[8])
                        if point[5][2] - stage < 0.001:
                            tip_depth = max(tip_depth, -point[8])
            if audit and sub < substeps - 1:
                floor_contact += int(
                    any(pt[9] > LIMIT for pt in p.getContactPoints(rig, plane))
                )
                stray += sum(
                    pt[9] > LIMIT and not 3 <= pt[3] <= 3 + n
                    for pt in p.getContactPoints(rig, obj)
                )
        previous = cmd
        x, y, h = [q[0] for q in p.getJointStates(rig, indices[:3])]
        pos, orientation = p.getBasePositionAndOrientation(obj)
        active = set()
        if audit:
            tilt = math.degrees(
                math.acos(max(-1, min(1, 1 - 2 * sum(q * q for q in orientation[:2]))))
            )
            max_tilt = max(tilt, max_tilt)
            floor_contact += int(
                any(pt[9] > LIMIT for pt in p.getContactPoints(rig, plane))
            )
        thumb = opp = up_force = 0.0
        for point in p.getContactPoints(rig, obj):
            if point[9] <= LIMIT:
                continue
            if audit:
                active.add(point[3])
                # PyBullet normal on object B points to A. Reaction on B has opposite sign.
                up_force -= point[7][2] * point[9]
                stray += int(not 3 <= point[3] <= 3 + n)
                max_depth = max(max_depth, -point[8])
                off_axis = max(off_axis, abs(point[7][2]))
            if point[3] == 3:
                thumb += point[9]
            elif 4 <= point[3] <= 3 + n:
                opp += point[9]
        reaction = max(reaction, thumb, opp)
        support = sum(c[9] for c in p.getContactPoints(obj, plane) if c[9] > LIMIT)
        z = pos[2] - 0.04
        last = Sensors(h, z, thumb, opp, support, pos[0] - x, pos[1] - y)
        on = support > LIMIT
        if k == 95:
            origin = pos
        if k == 149:
            arrival = pos
        if action.lift > 0 and last.both and anchor is None:
            anchor = (last.x, last.y, z - h)
        if anchor and (ctl.release < 0 or k < ctl.release):
            slip = max(slip, math.dist(anchor, (last.x, last.y, z - h)))
            if slip > 0.008 and first_over is None:
                first_over = k
        if z > 0.05 and not on:
            high = True
        if high and on and k < 150:
            drop = True
        if 118 <= k < 150:
            stable += int(z > 0.05 and last.both and not on)
            if audit:
                normal_hold += up_force / 32
                min_contacts = min(min_contacts, len(active))
                contact_frames += int(len(active) == n + 1)
            lag = max(lag, 0.064 - z)
        if 211 <= k < 218:
            supported += int(on and last.both)
        if k >= 254:
            open_frames += int(on and not (thumb or opp) and abs(z) < 0.002)
        if trace is not None:
            trace.append(
                dict(
                    k=k,
                    position=pos,
                    wrist=[x, y, h],
                    target=cmd,
                    load=action.load,
                    correction=delta,
                    motor_limits=forces[3 : 4 + n],
                    sensors=last._asdict(),
                    release=ctl.release,
                    stop=ctl.stop,
                    slip=slip,
                    **(
                        dict(
                            tick_s=(k + 1) / 240,
                            active=sorted(active),
                            tilt=tilt,
                            rotation=orientation,
                            upward_normal_N=up_force,
                            penetration_m=max_depth,
                        )
                        if audit
                        else {}
                    ),
                )
            )
    moved = arrival[0] - origin[0]
    landing = math.hypot(pos[0] - origin[0] - 0.032, pos[1] - origin[1])
    failures = [
        (not high or anchor is None, "no_lift"),
        (drop, "drop"),
        (stable < 30, "unstable"),
        (moved < 0.025 or landing > 0.008, "transfer"),
        (not supported, "unsupported"),
        (open_frames < 8 or ctl.release < 0, "release"),
        (max(lag, slip) > 0.008, "lag_or_slip"),
    ]
    outcome = next((name for fail, name in failures if fail), "placed")
    strict = not ctl.stop and outcome == "placed"
    return dict(
        meta,
        arm=controller.__name__,
        **(
            dict(
                substeps=substeps,
                clearance_mm=min_clearance * 1000,
                tip_mm=tip_depth * 1000,
                all_depth_mm=all_depth * 1000,
            )
            if pad_type == "toe"
            else {}
        ),
        **(
            dict(
                pad=pad_type,
                peak_mm=max_depth * 1000,
                tilt_deg=max_tilt,
                max_vertical_normal=off_axis,
                inactive_hits=stray,
                floor_hits=floor_contact,
                first_over=first_over,
                min_contacts=min_contacts,
                all_frames=contact_frames,
                hold_normal_N=normal_hold,
            )
            if audit
            else {}
        ),
        stop=ctl.stop,
        abort_tick=ctl.stop_tick,
        accepted=not ctl.stop and not any(b for b, _ in failures[:-1]),
        strict=strict,
        outcome=outcome,
        refuse=bool(ctl.stop and not high),
        drop=drop,
        false_hold=bool(strict and (drop or not cross)),
        stable=stable,
        lag_mm=lag * 1000,
        slip_mm=slip * 1000,
        moved_mm=moved * 1000,
        landing_mm=landing * 1000,
        release=ctl.release,
        supported=supported,
        opened=open_frames,
        mean_limit=charge / 264,
        peak_reaction=reaction,
        edge_relief=getattr(ctl, "factor", 0.0),
        cpu_ms=(time.process_time() - start) * 1e3,
    )


def run(path, split):
    folder = Path(path).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external")
    folder.mkdir(exist_ok=False)
    seeds = {
        "dev": range(102000, 102020),
        "confirm": range(103000, 103300),
        "brake-dev": range(102000, 102020),
        "brake": range(104000, 104300),
        "edge-dev": range(107000, 107020),
        "edge": range(108000, 108300),
        "traction-dev": range(109000, 109020),
        "traction": range(110000, 110300),
    }[split]
    controllers = (
        (Differential, Brake)
        if split.startswith("brake")
        else (LoadGuard, Differential)
    )
    arms = (
        ("differential", "brake")
        if split.startswith("brake")
        else ("guard", "differential")
    )
    if split.startswith("edge"):
        controllers = (Brake, EdgeRelief)
        arms = ("brake", "relief")
    if split.startswith("traction"):
        controllers = (Brake, Traction)
        arms = ("brake", "traction")
    blocks = []
    examples = set()
    seen = set()
    sha = revision()
    p.connect(p.DIRECT)
    try:
        for seed in seeds:
            block = []
            key = scene_hash(seed)
            if key in seen:
                raise ValueError("duplicate")
            seen.add(key)
            for mode in ("pinch", "tripod", "wrap"):
                for cond in ("reduced", "slick"):
                    traces = [[], []]
                    pair = [
                        lift(seed, mode, cond, cls, t)
                        for cls, t in zip(controllers, traces)
                    ]
                    block.append(pair)
                    label = cond + "".join(str(int(r["strict"])) for r in pair)
                    if label not in examples:
                        dump(
                            folder / ("example-" + label + ".json"),
                            dict(sha=sha, pair=pair, traces=traces),
                        )
                        examples.add(label)
            blocks.append(block)
            dump(
                folder / f"{seed}.json",
                dict(seed=seed, sha=sha, input_hash=key, pairs=block),
            )
            if len(blocks) % 20 == 0:
                print(len(blocks), flush=True)
    finally:
        p.disconnect()
    out = {}
    for cond in ("reduced", "slick"):
        for heavy in (False, True):
            q = aggregate(blocks, cond, heavy)
            if not q["n"]:
                continue
            q[arms[1]] = q.pop("timed")
            q[arms[0]] = q.pop("preload")
            for idx, label in enumerate(arms):
                rs = [
                    pair[idx]
                    for block in blocks
                    for pair in block
                    if pair[idx]["condition"] == cond
                    and (not heavy or pair[idx]["mass_g"] >= 200)
                ]
                q[label].update(
                    {
                        key: sum(r[key] for r in rs)
                        for key in ("refuse", "drop", "false_hold")
                    }
                )
            out[cond + ("_heavy" if heavy else "")] = q
            print(cond, heavy, q[arms[0]]["strict"], q[arms[1]], flush=True)
    dump(
        folder / "carriage.json",
        dict(cmd=sys.argv, sha=sha, seeds=list(seeds), summary=out),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
