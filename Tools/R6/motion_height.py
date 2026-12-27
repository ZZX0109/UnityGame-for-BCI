"""Visible height above a surveyed ground plane plus a constrained pose update."""

from pathlib import Path
import hashlib, sys
from concurrent.futures import ProcessPoolExecutor
import numpy as np
from motion_prior import (
    Hybrid,
    Prior,
    files,
    load_clip,
    examples,
    SWAP,
    MANIFEST,
    NAMES,
    bound,
)
from motion_fusion import Fusion, mirror, dynamics, additional, EXTRA, DEVELOP
from sparse import evaluate
from mask_audit import study
from prior_study import summary
from trial import ROOT, revision, dump


def extend(x, h):
    # Height and hand clearance make bending distinguishable from level walking.
    q = x.reshape(len(x), -1, 4, 3)
    floor = q[:, 0, :3, 1] + h.reshape(-1, 1)
    return np.column_stack((dynamics(x), floor, h * h, np.maximum(0, 1.45 - h)))


def train_ground(raw, clips):
    parts = []
    frames = 0
    for stem in clips:
        q = load_clip(raw, stem)
        frames += len(q)
        for motion in (q, q[:, SWAP] * [-1, 1, 1]):
            for n in (3, 4):
                x, y = examples(motion, n)
                parts.append((x[::2], y[::2], motion[::2, NAMES.index("head"), 1]))
    x, y, h = [np.concatenate(k) for k in zip(*parts)]
    return Fusion(Prior(x, y), Prior(dynamics(x), y)), Prior(extend(x, h), y), frames


class Ground(Hybrid):
    def __init__(self, cfg, model, net, *, floor, weight=0.70, legs=0.38):
        super().__init__(cfg, model, legs)
        if not np.isfinite(floor):
            raise ValueError("surveyed floor in metres required")
        self.floor = floor
        self.net = net
        self.weight = weight
        self.trunk_weight = 0.74 if len(self.observed) == 3 else 0.42

    def refine_hips(self, joints, prior, trust):
        # Rotate the pair about the pelvis without changing its span or midpoint.
        a, b = joints["Lhip"], joints["Rhip"]
        direction = prior["Lhip"] - prior["Rhip"]
        width = np.linalg.norm(a - b)
        if np.linalg.norm(direction) < 1e-6:
            return
        axis = (a - b) + 0.65 * trust * bound(
            direction * (width / np.linalg.norm(direction)) - (a - b), width
        )
        if np.linalg.norm(axis) < 1e-6:
            return
        mid = (a + b) * 0.5
        half = axis * (width * 0.5 / np.linalg.norm(axis))
        joints["Lhip"], joints["Rhip"] = mid + half, mid - half

    def prediction(self, x, samples):
        baseline = super().prediction(x, samples)
        height = samples[0, 0, 1] - self.floor
        if not 0.55 <= height <= 2.35:
            return baseline
        inp = extend(np.vstack([x, mirror(x)]), np.full(2, height))
        a, b = self.net.infer(inp)
        pose = (a + b[SWAP] * [-1, 1, 1]) / 2
        delta = pose - baseline
        # Attenuate disagreement in the lower limb without suppressing head-height
        # evidence about an unobserved pelvis. Compute left and right symmetrically.
        gain = self.weight / (
            1.0 + (np.linalg.norm(delta, axis=1, keepdims=True) / 0.20) ** 2
        )
        pose = baseline + gain * delta
        if len(self.observed) == 4:
            # Restore the measured root in head-local coordinates before deriving
            # thoracic landmarks, weighting by distance down the spine.
            pelvis = x.reshape(len(x), -1, 4, 3)[0, 0, 3]
            error = bound(pelvis - pose[NAMES.index("pelvis")], 0.16 * self.scale)
            for name, w in (
                ("spine", 0.82),
                ("chest", 0.40),
                ("Lshoulder", 0.34),
                ("Rshoulder", 0.34),
            ):
                pose[NAMES.index(name)] += w * error
        return pose

    def root_adjustment(self, residual, trust):
        # Trust the calibrated height most when wrists are separated.
        return trust * bound(residual, 0.31 * self.scale) * 0.9

    def leg_weight(self, trust):
        # An unseen ankle is never an anchor. Solve the same fixed length chain.
        if len(self.observed) == 4:
            return super().leg_weight(trust)
        return trust * (
            0.18 + 0.34 * min(1.0, np.linalg.norm(self.vel) / (0.85 * self.scale))
        )


EXTENDED = MANIFEST.with_name("cmu-extended.json")


def extra_training(folder):
    import json

    base, extra, extension = [
        json.loads(p.read_text()) for p in (MANIFEST, EXTRA, EXTENDED)
    ]
    if any(
        m[key] != base[key]
        for m in (extra, extension)
        for key in ["repository", "commit"]
    ):
        raise ValueError("CMU source")
    seen = {v["sha256"] for m in (base, extra) for v in m["files"].values()}
    names = []
    for key, meta in sorted(extension["files"].items()):
        if (
            key in base["files"]
            or key in extra["files"]
            or Path(key).name != key
            or not key.endswith(".amc")
            or meta["split"] != "train"
            or base["files"][key[:2] + ".asf"]["split"] != "train"
            or meta["sha256"] in seen
        ):
            raise ValueError("extended split")
        data = (folder / key).read_bytes()
        if (
            len(data) != meta["size"]
            or hashlib.sha256(data).hexdigest() != meta["sha256"]
        ):
            raise ValueError(key)
        seen.add(meta["sha256"])
        names.append(key[:-4])
    return names


class Blend:
    def __init__(self, baseline, expanded):
        self.baseline, self.expanded = baseline, expanded

    def infer(self, x):
        return 0.5 * (self.baseline.infer(x) + self.expanded.infer(x))


def measure(args):
    raw, stem, model, net, dev, larger = args
    code, clip = stem.split("_")
    methods = [
        ("fusion", lambda c: Hybrid(c, model)),
        ("ground", lambda c: Ground(c, model, net, floor=0.0)),
    ]
    if larger:
        both = Blend(model, larger[0])
        heads = Blend(net, larger[1])
        methods = [
            methods[1],
            ("expanded", lambda c: Ground(c, both, heads, floor=0.0)),
        ]
    elif dev:
        methods.append(
            ("bounds", lambda c: Ground(c, model, net, floor=0.0, weight=0.0))
        )
    result = evaluate(
        raw, code, clip=clip, include_old=False, landmarks=False, extra=methods
    )
    if max(r["max_mm"] for r in result["fk"]) > 0.01:
        raise ValueError("FK")
    return stem, result


def run(raw, old, dest, split, variant="base"):
    raw, old, path = map(lambda x: Path(x).resolve(), (raw, old, dest))
    if (
        variant not in ("base", "extended")
        or path.is_relative_to(ROOT)
        or split not in ("dev", "confirm")
    ):
        raise ValueError("path or split")
    path.mkdir(exist_ok=False)
    dev = split == "dev"
    clips = files(raw, "train")
    if dev:
        clips = [k for k in clips if k[:2] not in {x[:2] for x in DEVELOP}]
        batches = [("dev", raw, DEVELOP)]
    else:
        batches = [
            ("old", old, ["01_01", "11_01"]),
            ("new", raw, files(raw, "new")),
            ("additional", raw, additional(raw)),
        ]
    more = extra_training(raw) if variant == "extended" else []
    if dev:
        more = [k for k in more if k[:2] not in {d[:2] for d in DEVELOP}]
    for _, _, ids in batches:
        if {k[:2] for k in clips + more} & {k[:2] for k in ids}:
            raise ValueError("participant leakage")
    model, net, count = train_ground(raw, clips)
    larger = train_ground(raw, clips + more) if more else None
    meta = dict(
        sha=revision(),
        cmd=sys.argv,
        training=clips,
        frames=count,
        floor_y_m=0,
        loss=[m.loss for m in (model.original, model.relative, net)],
        manifests=[
            hashlib.sha256(p.read_bytes()).hexdigest() for p in (MANIFEST, EXTRA)
        ],
    )
    if larger:
        meta.update(
            extended=more,
            extended_frames=larger[2],
            extra_manifest=hashlib.sha256(EXTENDED.read_bytes()).hexdigest(),
        )
    dump(path / "manifest.json", meta)
    if not dev:
        base, head = (
            (Blend(model, larger[0]), Blend(net, larger[1])) if larger else (model, net)
        )
        faults = study(old, factory=lambda cfg: Ground(cfg, base, head, floor=0.0))
        dump(path / "faults.json", faults)
        if any(r["untrusted_enabled"] for r in faults["rows"]):
            raise ValueError("unsafe control")
    with ProcessPoolExecutor(3) as pool:
        for group, folder, ids in batches:
            motions = {}
            for stem, result in pool.map(
                measure, [(folder, k, model, net, dev, larger) for k in ids]
            ):
                motions[stem] = result
                dump(path / (stem + ".json"), dict(meta, stem=stem, metrics=result))
            report = (
                {}
                if dev
                else summary(
                    motions, ("ground", "expanded") if larger else ("fusion", "ground")
                )
            )
            dump(path / (group + ".json"), dict(meta, motions=motions, summary=report))


if __name__ == "__main__":
    run(*sys.argv[1:])
