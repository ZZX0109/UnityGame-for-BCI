"""Primary smooth-wall experiment and a distinct rimmed prop study. Never pool scores."""

import hashlib
import json
import random
import sys
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np
from carriage import Traction, lift, scene_hash, p, base, aggregate, setup
from pad_geometry import inputs, verify, describe, MODES, POLICY
from trial import ROOT, dump, revision


class Launch(Traction):
    def step(self, k, s, encoders):
        c = super().step(k, s, encoders)
        if (
            self.stop
            or self.hold_height is not None
            or k < 18
            or 0.64 < self.weight < 2.25
        ):
            return c
        if k < 53:
            pos = 0.038 * base.smooth((k - 2) / 34)
            pad = c.pads[0] + (pos - c.pads[0]) * base.smooth((k - 18) / 8)
            c = c._replace(pads=(pad,) * 5)
        if self.start is None and k >= 34 and self.contact_run >= 4 and c.load >= 9.599:
            self.start = k
        if self.start is not None and self.start < k < 118:
            t = (k - self.start) / (118 - self.start)
            a = 0.935
            c = c._replace(
                lift=0.064 * (t * t / a if t < a else 1 - (1 - t) ** 2 / (1 - a))
            )
        return c


def lip_scene(seed, mode, cond, jitter=False):
    # An integral rim on a balanced training prop, not a support added to the hand.
    old, obj, plane, meta = setup(seed, mode, cond)
    pos, ori = p.getBasePositionAndOrientation(obj)
    mass = p.getDynamicsInfo(obj, -1)[0]
    p.removeBody(obj)
    r = inputs(seed)["width"] / 2
    z = 0.0214 + (random.Random(seed + 925).uniform(-0.0015, 0.0015) if jitter else 0.0)
    centers = [[0, 0, 0], [0, 0, z]]
    if meta["shape"] == "box":
        geom = p.createCollisionShapeArray(
            shapeTypes=[p.GEOM_BOX] * 2,
            halfExtents=[[r, 0.041, 0.04], [r + 0.004, 0.041, 0.002]],
            collisionFramePositions=centers,
        )
    else:
        geom = p.createCollisionShapeArray(
            shapeTypes=[p.GEOM_CYLINDER] * 2,
            radii=[r, r + 0.004],
            lengths=[0.08, 0.004],
            collisionFramePositions=centers,
        )
    obj = p.createMultiBody(mass, geom, basePosition=pos, baseOrientation=ori)
    p.changeDynamics(obj, -1, lateralFriction=meta["mu"], restitution=0)
    if p.getNumConstraints() or abs(p.getDynamicsInfo(obj, -1)[0] - mass) > 1e-9:
        raise ValueError("fixture")
    meta.update(rim_z_mm=1000 * z, overhang_mm=4)
    return old, obj, plane, meta


def jittered(*args):
    return lip_scene(*args, jitter=True)


ARMS = {
    "flat": ("flat", Traction, setup),
    "compact": ("compact", Traction, setup),
    "launch": ("compact", Launch, setup),
    "rim": ("compact", Traction, lip_scene),
    "misaligned": ("compact", Traction, jittered),
    "registered": ("compact", Traction, jittered),
}
CONDITIONS = {"reduced": ["flat", "compact", "launch"], "slick": list(ARMS)}
CONFIG = dict(
    base=POLICY,
    arms=CONDITIONS,
    launch=[34, 0.935, 0.64, 2.25],
    collar_mm=[4, 4, 21.4],
    z_tolerance_mm=1.5,
    observation_error_mm=0.3,
)
HASH = hashlib.sha256(json.dumps(CONFIG, sort_keys=True).encode()).hexdigest()


def run_one(k, mode, cond, arm, trace=None):
    pad, ctl, factory = ARMS[arm]
    return simulate(k, mode, cond, arm, pad, ctl, factory, arm == "registered", trace)


def simulate(k, mode, cond, arm, pad, ctl, factory, register, trace=None):
    # Simulated rim measurement in the fixture frame before starting the common stroke.
    reading = random.Random(k + 925).uniform(-0.0015, 0.0015) + random.Random(
        k + 1147
    ).uniform(-0.0003, 0.0003)
    dz = max(-0.0015, min(0.0015, reading)) if register else 0.0
    r = lift(
        k,
        mode,
        cond,
        ctl,
        trace,
        pad_type=pad,
        audit=True,
        isolate_unused=True,
        scene_factory=factory,
        preposition=dz,
    )
    verify(r)
    return dict(
        r,
        variant=arm,
        preposition_mm=dz * 1000,
        reading_mm=reading * 1000 if register else None,
    )


def worker(args):
    folder, k, sha = args
    rows = []
    p.connect(p.DIRECT)
    try:
        for mode in MODES:
            for cond, arms in CONDITIONS.items():
                rows.append([run_one(k, mode, cond, arm) for arm in arms])
    finally:
        p.disconnect()
    dump(
        folder / f"{k}.json",
        dict(
            rows=rows,
            sha=sha,
            config=HASH,
            seed=k,
            input_hash=scene_hash(k),
            inputs=inputs(k),
        ),
    )
    return k


def reduce_batch(
    folder, ids, sha, conditions=CONDITIONS, config_hash=HASH, comparisons=None
):
    if comparisons is None:
        comparisons = {
            "reduced": [(0, 1), (1, 2)],
            "slick": [(0, 1), (1, 2), (1, 3), (3, 4), (4, 5)],
        }
    blocks = []
    seen = set()
    for k in ids:
        d = json.loads((folder / f"{k}.json").read_text())
        if (
            d["seed"] != k
            or d["input_hash"] != scene_hash(k)
            or d["input_hash"] in seen
            or d["inputs"] != inputs(k)
            or d["config"] != config_hash
            or d["sha"] != sha
        ):
            raise ValueError(k)
        seen.add(d["input_hash"])
        expected = {(m, c) for m in MODES for c in conditions}
        for g in d["rows"]:
            m, c = g[0]["mode"], g[0]["condition"]
            expected.remove((m, c))
            for r, arm in zip(g, conditions[c], strict=True):
                verify(r)
                if (
                    r["seed"],
                    r["variant"],
                    r["mode"],
                    r["condition"],
                    r["mass_g"],
                    r["mu"],
                    r["width_mm"],
                ) != (
                    k,
                    arm,
                    m,
                    c,
                    round(inputs(k)["mass"] * 1000, 3),
                    0.04 if c == "slick" else 0.18,
                    round(inputs(k)["width"] * 1000, 3),
                ):
                    raise ValueError(r)
        if expected:
            raise ValueError(expected)
        blocks.append(d["rows"])
    results = {}
    for c, arms in conditions.items():
        for heavy in (False, True):
            selected = [
                g
                for b in blocks
                for g in b
                if g[0]["condition"] == c and (not heavy or g[0]["mass_g"] >= 200)
            ]
            if not selected:
                continue
            row = {}
            for i, arm in enumerate(arms):
                rs = [g[i] for g in selected]
                row[arm] = describe(rs)
                good = [r for r in rs if r["strict"]]
                row[arm]["normal_fraction_median"] = (
                    float(
                        np.median(
                            [r["hold_normal_N"] / (0.00981 * r["mass_g"]) for r in good]
                        )
                    )
                    if good
                    else None
                )
                row[arm]["by_shape"] = {
                    v: sum(r["shape"] == v for r in good) for v in ("box", "cylinder")
                }
            for i, j in comparisons[c]:
                pairs = [
                    [[g[i], g[j]] for g in b if g[0]["condition"] == c] for b in blocks
                ]
                a = aggregate(pairs, c, heavy)
                row[arms[i] + "_to_" + arms[j]] = dict(
                    cells=Counter(
                        str(int(g[i]["strict"])) + str(int(g[j]["strict"]))
                        for g in selected
                    ),
                    ci95_pp=a["ci95_pp"],
                    changed=a["changed"],
                )
            label = c + ("_heavy" if heavy else "")
            results[label] = row
            print(label, len(selected), [row[m]["strict"] for m in arms], flush=True)
    return results


def run(path, split):
    folder = Path(path).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external only")
    folder.mkdir(exist_ok=False)
    ids = list({"dev": range(116000, 116020), "confirm": range(117000, 117300)}[split])
    sha = revision()
    meta = dict(sha=sha, cmd=sys.argv, config=CONFIG, seeds=ids)
    dump(folder / "manifest.json", meta)
    with ProcessPoolExecutor(3) as workers:
        for i, _ in enumerate(workers.map(worker, [(folder, k, sha) for k in ids]), 1):
            if i % 20 == 0:
                print(i, flush=True)
    dump(folder / "summary.json", dict(meta, results=reduce_batch(folder, ids, sha)))


if __name__ == "__main__":
    run(*sys.argv[1:])
