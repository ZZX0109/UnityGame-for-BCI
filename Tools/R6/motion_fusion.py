"""Learn motion in head-relative coordinates. Preserve the independent Hybrid reference."""

import hashlib, json, sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
import numpy as np
from motion_prior import DELAYS, SWAP, MANIFEST, Prior, Hybrid, files, training_pairs
from prior_study import summary
from mask_audit import study
from sparse import evaluate
from trial import ROOT, revision, dump

EXTRA = MANIFEST.with_name("cmu-additional.json")
DEVELOP = ("06_14", "09_12", "49_14", "49_04")


def additional(folder):
    old, more = [json.loads(p.read_text()) for p in (MANIFEST, EXTRA)]
    if any(old[k] != more[k] for k in ["repository", "commit"]):
        raise ValueError("source")
    seen = {v["sha256"] for v in old["files"].values()}
    result = []
    for k, meta in sorted(more["files"].items()):
        code = k.split("_")[0]
        if (
            not k.endswith(".amc")
            or k in old["files"]
            or old["files"][code + ".asf"]["split"] != "new"
            or meta["split"] != "additional"
            or meta["sha256"] in seen
            or Path(k).name != k
        ):
            raise ValueError("additional split")
        b = (folder / k).read_bytes()
        if len(b) != meta["size"] or hashlib.sha256(b).hexdigest() != meta["sha256"]:
            raise ValueError(k)
        seen.add(meta["sha256"])
        result.append(k[:-4])
    return result


def dynamics(x):
    q = x.reshape(-1, len(DELAYS), 4, 3)
    relative = q - q[:, :, 0:1, :]
    # The absent pelvis channel was zero-filled in the original sparse input.
    relative[:, :, 3] *= (np.linalg.norm(q[:, 0, 3], axis=1) > 0.01)[:, None, None]
    velocity = np.diff(q[:, :, 0], axis=1) / np.diff(DELAYS)[None, :, None] * 15
    swing = np.diff(relative[:, :, 1:3], axis=1)
    return np.concatenate(
        [z.reshape(len(q), -1) for z in (relative[:, :, 1:], velocity, swing)], axis=1
    )


def mirror(x):
    q = x.reshape(-1, len(DELAYS), 4, 3)
    return (q[:, :, [0, 2, 1, 3]] * [-1, 1, 1]).reshape(x.shape)


class Fusion:
    def __init__(self, original, relative, weight=0.6):
        self.original, self.relative, self.weight = original, relative, weight

    def infer(self, x):
        v = np.vstack([x, mirror(x)])
        y = (1 - self.weight) * self.original.infer(
            v
        ) + self.weight * self.relative.infer(dynamics(v))
        return 0.5 * (y[: len(x)] + y[len(x) :, SWAP] * [-1, 1, 1])


def measure(args):
    folder, stem, model, dev = args
    code, clip = stem.split("_")
    solvers = [("hybrid", model.original), ("fusion", model)]
    if dev:
        solvers.extend(
            [
                ("sym", Fusion(model.original, model.relative, 0)),
                ("relative", Fusion(model.original, model.relative, 1)),
            ]
        )
    result = evaluate(
        folder,
        code,
        clip=clip,
        include_old=False,
        landmarks=False,
        extra=[(name, lambda c, net=net: Hybrid(c, net)) for name, net in solvers],
    )
    if max(r["max_mm"] for r in result["fk"]) > 0.01:
        raise ValueError(stem)
    return stem, result


def run(raw, old, dest, split):
    raw, old, path = map(lambda x: Path(x).resolve(), (raw, old, dest))
    if path.is_relative_to(ROOT) or split not in ("dev", "confirm"):
        raise ValueError("path or split")
    path.mkdir(exist_ok=False)
    dev = split == "dev"
    clips = files(raw, "train")
    if dev:
        clips = [k for k in clips if k[:2] not in {d[:2] for d in DEVELOP}]
        batches = [("dev", raw, DEVELOP)]
    else:
        batches = [
            ("new", raw, files(raw, "new")),
            ("additional", raw, additional(raw)),
            ("old", old, ["01_01", "11_01"]),
        ]
    x, y, count = training_pairs(raw, clips)
    model = Fusion(Prior(x, y), Prior(dynamics(x), y))
    meta = dict(
        sha=revision(),
        cmd=sys.argv,
        training=clips,
        frames=count,
        augmented=len(x),
        weight=model.weight,
        loss=[m.loss for m in (model.original, model.relative)],
        epochs=[m.iterations for m in (model.original, model.relative)],
        manifests=[
            hashlib.sha256(p.read_bytes()).hexdigest() for p in (MANIFEST, EXTRA)
        ],
    )
    dump(path / "manifest.json", meta)
    if not dev:
        faults = study(old, factory=lambda cfg: Hybrid(cfg, model))
        dump(path / "faults.json", faults)
        if any(x["untrusted_enabled"] for x in faults["rows"]):
            raise ValueError("unsafe control")
    with ProcessPoolExecutor(3) as pool:
        for group, source, ids in batches:
            if not dev and len({k[:2] for k in ids}) != len(ids):
                raise ValueError("duplicate subject")
            motions = {}
            for stem, result in pool.map(
                measure, [(source, k, model, dev) for k in ids]
            ):
                motions[stem] = result
                dump(path / (stem + ".json"), dict(meta, stem=stem, metrics=result))
                print(stem, flush=True)
            report = {} if dev else summary(motions, ("hybrid", "fusion"))
            dump(path / (group + ".json"), dict(meta, motions=motions, summary=report))
            print(group, report, flush=True)


if __name__ == "__main__":
    run(*sys.argv[1:])
