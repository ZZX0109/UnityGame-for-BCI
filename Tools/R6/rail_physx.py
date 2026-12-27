"""Exercise RailTrial against CPU PhysX (SAPIEN, not Unity). No graphics or assets."""

import random, sys, subprocess, os, math
from collections import Counter
from pathlib import Path
import numpy as np
import sapien as s
from sapien import physx as px
from trial import ROOT, dump, revision


def box(scene, name, half, pos, mass, friction):
    entity = s.Entity()
    entity.name = name
    body = px.PhysxRigidDynamicComponent() if mass else px.PhysxRigidStaticComponent()
    shape = px.PhysxCollisionShapeBox(half, px.PhysxMaterial(friction, friction, 0))
    shape.contact_offset = 0.0002
    body.attach(shape)
    if mass:
        body.mass = mass
        body.inertia = mass * (np.sum(np.square(half)) - np.square(half)) / 3
        body.solver_position_iterations = 45
        body.solver_velocity_iterations = 8
        body.linear_damping = body.angular_damping = 0.0
        body.sleep_threshold = 0.0
        if name != "object":
            body.set_locked_motion_axes([False, True, False, True, True, True])
    entity.add_component(body)
    entity.pose = s.Pose(pos)
    scene.add_entity(entity)
    return body


def read(body):
    x, _, z = body.pose.p
    a, _, b = body.linear_velocity
    return [x, z, a, b]


def query(pipe, line):
    pipe.stdin.write(line + "\n")
    pipe.stdin.flush()
    reply = pipe.stdout.readline().strip().split(",")
    if not reply[0]:
        raise RuntimeError("controller exit")
    return reply


def case(pipe, seed, mu, trace, mode):
    # x right, z vertical. Symmetric average yields .8*mu at fingers and .5*mu
    # at the table. Unity uses PhysicMaterialCombine.Multiply instead.
    rng = random.Random(51100 + seed)
    w = rng.uniform(0.039, 0.078)
    m = rng.uniform(0.05, 0.26)
    rng.uniform(0.45, 0.9)
    dx, dy = rng.uniform(-0.004, 0.004), rng.uniform(-0.004, 0.004)
    scene = s.Scene([px.PhysxCpuSystem()])
    scene.set_timestep(1 / 240)
    table = box(scene, "table", [0.5, 0.5, 0.01], [0, 0, -0.01], 0, 0.2 * mu)
    obj = box(scene, "object", [w / 2, 0.041, 0.04], [dx, dy, 0.0402], m, 0.8 * mu)
    pads = [
        box(scene, name, [0.006, 0.007, 0.016], [x, 0, 0.043], 0.023, 0.8 * mu)
        for name, x in (("left", -0.056), ("right", 0.056))
    ]
    reply = query(pipe, mode)
    peak = normal = 0
    floor_hits = 0
    released = False
    for k in range(264):
        step, lx, lh, rx, rh, lift, release, limit = map(float, reply)
        if not (
            step == k
            and max(abs(lx), abs(rx)) <= limit <= 9.6
            and max(abs(lh), abs(rh)) <= 40
            and lift <= 0.064
        ):
            raise ValueError("force budget or tick")
        if release == k:
            if k == 0 or trace[-1]["loads"][2] <= 0.002:
                raise ValueError("airborne release")
            released = True
        for b, x, z in zip(pads, (lx, rx), (lh, rh)):
            b.add_force_torque([x, 0, z], [0, 0, 0])
        scene.step()
        forces = dict(left=0.0, right=0.0, table=0.0)
        for c in scene.get_contacts():
            pair = [b.entity.name for b in c.bodies]
            if "object" not in pair:
                floor_hits += int(
                    "table" in pair
                    and any(np.linalg.norm(p.impulse) > 0 for p in c.points)
                )
                continue
            pair.remove("object")
            for pt in c.points:
                forces[pair[0]] += abs(float(pt.normal @ pt.impulse)) * 240
                peak = max(peak, -float(pt.separation))
        left, right = map(read, pads)
        x, y, z = obj.pose.p
        loads = list(forces.values())
        normal = max(normal, *loads[:2])
        trace.append(
            dict(
                k=k,
                x=float(x),
                y=float(y),
                h=float(z),
                left=list(map(float, left)),
                right=list(map(float, right)),
                rotation=list(map(float, obj.pose.q)),
                loads=loads,
                forces=[lx, lh, rx, rh],
                lift=lift,
                release=int(release),
            )
        )
        reply = query(
            pipe, ",".join(str(float(v)) for v in [*left, *right, x, z, y, *loads])
        )
    (
        end,
        passed,
        reason,
        release,
        slip,
        lag,
        moved,
        landing,
        stable,
        supported,
        opened,
        drop,
        pad_slip,
    ) = reply
    if end != "end" or (
        passed == "1"
        and (
            not released
            or floor_hits
            or reason
            or int(stable) < 30
            or int(opened) < 8
            or int(supported) < 1
            or float(moved) < 0.025
            or max(map(float, [slip, lag, landing, pad_slip])) > 0.008
            or int(drop)
        )
    ):
        raise ValueError("inconsistent score")
    return dict(
        seed=seed,
        mode=mode,
        pad_slip_mm=1000 * float(pad_slip),
        mu=mu,
        mass=m,
        width=w,
        dx=dx,
        dy=dy,
        passed=int(passed),
        reason=reason,
        release=int(release),
        slip_mm=1000 * float(slip),
        lag_mm=1000 * float(lag),
        moved_mm=1000 * float(moved),
        landing_mm=1000 * float(landing),
        stable=int(stable),
        supported=int(supported),
        opened=int(opened),
        drop=int(drop),
        penetration_mm=peak * 1000,
        peak_N=normal,
        pad_table=floor_hits,
    )


def run(dest, split):
    path = Path(dest).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("external output")
    ids = {"dev": range(130000, 130020), "confirm": range(131000, 131100)}[split]
    path.mkdir(exist_ok=False)
    rows = []
    meta = dict(
        sha=revision(), cmd=sys.argv, version=s.__version__, seeds=list(ids), hz=240
    )
    dump(path / "manifest.json", meta)
    with subprocess.Popen(
        [sys.executable, "-B", Path(__file__).with_name("core_check.py"), "rails"],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        text=True,
        env=dict(os.environ, PYTHONUNBUFFERED="1"),
    ) as pipe:
        if pipe.stdout.readline().strip() != "ready":
            raise RuntimeError("build")
        try:
            for seed in ids:
                for mu in (0.55, 0.18, 0.04):
                    for mode in ("pd", "new"):
                        trace = []
                        r = case(pipe, seed, mu, trace, mode)
                        rows.append(r)
                        dump(
                            path / f"{seed}-{mu}-{mode}.json", dict(case=r, trace=trace)
                        )
                print(seed, flush=True)
        finally:
            pipe.stdin.close()
    if pipe.returncode:
        raise RuntimeError("child")
    for mu in (0.55, 0.18, 0.04):
        print(
            mu,
            Counter(
                (r["mode"], r["reason"] or ("ok" if r["passed"] else "score"))
                for r in rows
                if r["mu"] == mu
            ),
        )
    dump(path / "summary.json", dict(meta, rows=rows))


if __name__ == "__main__":
    run(*sys.argv[1:])
