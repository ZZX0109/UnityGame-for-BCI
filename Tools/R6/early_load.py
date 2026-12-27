"""Earlier closure on high support readings. No label, friction or seed in the controller."""

import hashlib, json, sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
from carriage import base
from cradle import Approach, HASH as BASE, worker
from rim_study import simulate, setup, inputs, reduce_batch
from trial import ROOT, dump, revision


class Early(Approach):
    def __init__(self):
        super().__init__()
        self.initial_load = 0.0

    def step(self, k, s, encoders):
        r = super().step(k, s, encoders)
        if self.stop or self.hold_height is not None:
            return r
        # The first three table impulses include touchdown. Sample before initiating
        # the faster stroke, when the two sides have yet to touch the object.
        if 4 <= k <= 7:
            self.initial_load += s.support / 4
        if k < 8 or self.initial_load < 2.25:
            return r
        if k < 54:
            aim = min(0.038, (k - 2) * 0.00142)
            pads = tuple(
                min(z + self.cap, aim) if not self.contact_run else aim
                for z in encoders
            )
            r = r._replace(pads=pads)
            if self.contact_run >= 2:
                self.load = max(self.load, min(9.6, 4.8 + (self.contact_run - 2) * 1.6))
                ramp = 0.55 + (self.load - 0.55) * base.smooth(
                    (self.contact_run - 1) / 6
                )
                r = r._replace(load=max(r.load, ramp))
        if self.start is None and k >= 14 and self.contact_run >= 4 and r.load >= 9.599:
            self.start = k
        if self.start is not None and self.start < k < 118:
            t = (k - self.start) / (118 - self.start)
            a = 0.91
            r = r._replace(
                lift=0.064 * (t * t / a if t < a else 1 - (1 - t) ** 2 / (1 - a))
            )
        return r


GROUPS = {k: ["braked", "early"] for k in ("reduced", "slick")}
PAIRS = {k: [(0, 1)] for k in GROUPS}
CONFIG = dict(
    base=BASE,
    groups=GROUPS,
    threshold_N=2.25,
    sample=[4, 7],
    speed=0.00142,
    build=6,
    accel=0.91,
    min_mass_g=200,
)
HASH = hashlib.sha256(json.dumps(CONFIG, sort_keys=True).encode()).hexdigest()


def single(k, mode, cond, arm, trace=None):
    ctl = {"braked": Approach, "early": Early}[arm]
    return simulate(k, mode, cond, arm, "compact", ctl, setup, False, trace=trace)


def run(dest, split):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external reports only")
    folder.mkdir(exist_ok=False)
    start, end, threshold, n = {
        "dev": (116020, 116900, 0.238, 30),
        "confirm": (123000, 125000, 0.2, 200),
    }[split]
    ids = [i for i in range(start, end) if inputs(i)["mass"] >= threshold][:n]
    if len(ids) != n:
        raise ValueError("incomplete band")
    sha = revision()
    meta = dict(sha=sha, cmd=sys.argv, config=CONFIG, seeds=ids, band=threshold)
    dump(folder / "manifest.json", meta)
    with ProcessPoolExecutor(2) as pool:
        for i, _ in enumerate(
            pool.map(worker, [(folder, k, sha, GROUPS, HASH, single) for k in ids]), 1
        ):
            if i % 20 == 0:
                print(i, flush=True)
    dump(
        folder / "summary.json",
        dict(meta, results=reduce_batch(folder, ids, sha, GROUPS, HASH, PAIRS)),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
