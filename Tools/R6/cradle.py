"""Disjoint transfer with a dual-column fingertip and an encoder-based approach cap."""

import hashlib, json, sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
from rim_study import (
    HASH as BASE,
    Launch,
    Traction,
    simulate,
    jittered,
    setup,
    reduce_batch,
    MODES,
    inputs,
    scene_hash,
    p,
)
from trial import ROOT, dump, revision


class Governed:
    def step(self, k, s, encoders):
        out = super().step(k, s, encoders)
        if k < 54 and not self.stop and not self.contact_run:
            return out._replace(
                pads=tuple(
                    min(z + self.cap, t)
                    for z, t in zip(encoders, out.pads, strict=True)
                )
            )
        return out


class Approach(Governed, Launch):
    cap = 0.0045


class ApproachRim(Governed, Traction):
    cap = 0.0026


ARMS = {
    "launch": ("compact", Launch, setup, False),
    "braked": ("compact", Approach, setup, False),
    "cradle": ("cradle", Launch, setup, False),
    "registered": ("compact", Traction, jittered, True),
    "lateral": ("cradle", Traction, jittered, True),
    "gentle": ("cradle", ApproachRim, jittered, True),
}
GROUPS = {"reduced": ["launch", "braked", "cradle"], "slick": list(ARMS)}
COMPARE = {
    "reduced": [(0, 1), (0, 2)],
    "slick": [(0, 1), (0, 2), (3, 4), (4, 5), (3, 5)],
}
CONFIG = dict(
    base=BASE,
    arms=GROUPS,
    comparisons=COMPARE,
    side_mm=6,
    cap_m=[Approach.cap, ApproachRim.cap],
    until=54,
)
HASH = hashlib.sha256(json.dumps(CONFIG, sort_keys=True).encode()).hexdigest()


def single(k, mode, cond, arm, trace=None):
    if arm not in GROUPS[cond]:
        raise ValueError("arm")
    return simulate(k, mode, cond, arm, *ARMS[arm], trace=trace)


def worker(args):
    folder, k, sha, groups, config_hash, runner = args
    p.connect(p.DIRECT)
    try:
        rows = [
            [runner(k, m, c, a) for a in arms]
            for m in MODES
            for c, arms in groups.items()
        ]
    finally:
        p.disconnect()
    dump(
        folder / f"{k}.json",
        dict(
            rows=rows,
            sha=sha,
            config=config_hash,
            seed=k,
            input_hash=scene_hash(k),
            inputs=inputs(k),
        ),
    )
    return k


def run(dest, split):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external only")
    folder.mkdir(exist_ok=False)
    ids = list({"dev": range(116000, 116020), "confirm": range(122000, 122300)}[split])
    sha = revision()
    meta = dict(sha=sha, cmd=sys.argv, config=CONFIG, seeds=ids)
    dump(folder / "manifest.json", meta)
    with ProcessPoolExecutor(3) as pool:
        for i, _ in enumerate(
            pool.map(worker, [(folder, k, sha, GROUPS, HASH, single) for k in ids]), 1
        ):
            if i % 20 == 0:
                print(i, flush=True)
    dump(
        folder / "summary.json",
        dict(meta, results=reduce_batch(folder, ids, sha, GROUPS, HASH, COMPARE)),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
