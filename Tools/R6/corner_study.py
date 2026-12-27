"""Original object and table. Opposing fingertip contacts and time refinement."""

import sys, json, hashlib
from pathlib import Path
from concurrent.futures import ProcessPoolExecutor
from collections import Counter
from early_load import Early
from cradle import ApproachRim, worker
from carriage import lift
from rim_study import reduce_batch
from pad_geometry import verify, inputs
from trial import ROOT, dump, revision


class Unload(ApproachRim):
    def step(self, k, s, encoders):
        cmd = super().step(k, s, encoders)
        # Reduce squeeze near landing, leaving a mechanical stop above the table.
        return cmd._replace(
            load=min(cmd.load, 2.0 if k >= 198 else 9.6), lift=max(cmd.lift, -0.00016)
        )


class Centered(Unload):
    """Damped lateral wrist tracking of measured offset, with two hard stops."""

    def __init__(self):
        super().__init__()
        self.lateral = self.previous_y = 0.0

    def step(self, k, s, encoders):
        cmd = super().step(k, s, encoders)
        if 15 < k < 210 and not self.stop and self.release < 0:
            inc = 0.10 * s.y + 1.10 * (s.y - self.previous_y)
            self.lateral = max(
                -0.005, min(0.005, self.lateral + max(-0.001, min(0.001, inc)))
            )
        self.previous_y = s.y
        return cmd


def single(seed, mode, cond, arm, trace=None):
    variants = {
        "early": ("compact", Early, 1),
        "stop": ("compact", Unload, 1),
        "toe": ("toe", Unload, 1),
        "half": ("toe", Unload, 2),
        "quarter": ("toe", Unload, 4),
        "held": ("toe", Unload, 4),
        "follow": ("toe", Centered, 1),
        "follow2": ("toe", Centered, 2),
        "follow4": ("toe", Centered, 4),
    }
    pad, controller, n = variants[arm]
    r = lift(
        seed,
        mode,
        cond,
        controller,
        trace,
        pad_type=pad,
        audit=True,
        isolate_unused=True,
        substeps=n,
        proximity=arm != "early",
        interpolate=arm != "held",
    )
    verify(r)
    if pad == "toe" and r["clearance_mm"] <= 0:
        raise ValueError("table interference")
    return dict(r, variant=arm)


def audit(folder, ids, arms):
    # Each cell is one seed / hand. Keep failures and the nonconverged cases.
    groups = [
        g for k in ids for g in json.loads((folder / f"{k}.json").read_text())["rows"]
    ]
    good = [g[:3] for g in groups if all(r["strict"] for r in g[:3])]

    def report(g):
        return dict(
            n=len(g),
            strict_all=len([1 for a in g if all(r["strict"] for r in a)]),
            strict_by_step=[sum(a[i]["strict"] for a in g) for i in range(len(arms))],
        )

    return dict(
        arms=arms,
        **report(groups),
        by_shape={
            s: report([a for a in groups if a[0]["shape"] == s])
            for s in ("box", "cylinder")
        },
        patterns=Counter("".join(str(int(r["strict"])) for r in g) for g in groups),
        min_clearance_mm=min(r["clearance_mm"] for a in groups for r in a),
        interpolated_all=len(good),
        under_tip_radius_all=sum(max(r["tip_mm"] for r in a) <= 0.27 for a in good),
        shallow_finest=sum(a[-1]["tip_mm"] <= 0.27 for a in good),
        peak_tip_mm=[max(a[i]["tip_mm"] for a in groups) for i in range(len(arms))],
        worst_slip=[
            max((a[i]["slip_mm"], a[i]["seed"], a[i]["mode"]) for a in groups)
            for i in range(len(arms))
        ],
    )


def run(dest, split):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT) or split not in (
        "dev",
        "confirm",
        "refine",
        "debug",
        "center-dev",
        "center",
    ):
        raise ValueError("path or split")
    folder.mkdir(exist_ok=False)
    centered = split in ("center-dev", "center")
    refined = centered or split in ("refine", "debug")
    start = 129000 if split == "refine" else 127000
    if split == "center":
        start = 132000
    ids = [k for k in range(start, start + 1000) if inputs(k)["mass"] >= 0.2][
        : 100 if split in ("refine", "center") else 20
    ]
    if split == "confirm":
        ids = list(range(128000, 128300))
    arms = ["toe", "half", "quarter", "held"] if refined else ["early", "stop", "toe"]
    if centered:
        arms = ["follow", "follow2", "follow4", "toe"]
    groups = {c: arms for c in (("slick",) if refined else ("slick", "reduced"))}
    comparisons = {c: [(0, 1), (0, 2), (1, 2)] for c in groups}
    if centered:
        comparisons["slick"].append((3, 0))
    config = dict(
        groups=groups,
        source={
            k: hashlib.sha256(Path(__file__).with_name(k).read_bytes()).hexdigest()
            for k in ("corner_study.py", "carriage.py", "cradle.py", "early_load.py")
        },
    )
    digest = hashlib.sha256(json.dumps(config, sort_keys=True).encode()).hexdigest()
    sha = revision()
    meta = dict(sha=sha, cmd=sys.argv, config=config, seeds=ids)
    dump(folder / "manifest.json", meta)
    with ProcessPoolExecutor(3) as pool:
        for i, _ in enumerate(
            pool.map(worker, [(folder, k, sha, groups, digest, single) for k in ids]), 1
        ):
            if i % 20 == 0:
                print(i, flush=True)
    results = reduce_batch(folder, ids, sha, groups, digest, comparisons)
    dump(
        folder / "summary.json",
        dict(
            meta,
            results=results,
            refinement=audit(folder, ids, arms) if refined else None,
        ),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
