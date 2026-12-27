"""Paired transport, comparing bounded redistribution with the original adaptive solver."""

import sys, time, json
from pathlib import Path
import numpy as np
from trial import ROOT, dump, revision
from historical import digest, pairs
from rigid import transport, setup

ARMS = ("adaptive", "reserve")


def scored(scene, arm, mu, fault=""):
    trace = []
    t = time.process_time()
    result = transport(scene, arm, mu, trace, fault)
    cost = (time.process_time() - t) * 1000
    impulse = peak = friction = 0.0
    for frame in trace:
        for c in frame["contacts"]:
            if "force" not in c:
                continue
            force = c["force"]
            fn = force @ c["normal"]
            limit = min(c["cap"], frame["max_fn"])
            margin = mu * fn - np.linalg.norm(force - fn * c["normal"])
            if fn < -1e-8 or fn > limit + 1e-8 or margin < -1e-8:
                raise ValueError("contact bound")
            peak = max(fn, peak)
            impulse += 0.02 * fn
            friction = min(margin, friction)
    if result["ok"] and (
        not all(result[s] for s in ["lift", "hold", "move", "lower", "release"])
        or result["slip_mm"] > 8
        or result["false_hold"]
    ):
        raise ValueError("incomplete sequence")
    return dict(
        **result,
        arm=arm,
        cpu_ms=cost,
        peak_normal_N=peak,
        normal_impulse_Ns=impulse,
        min_margin_N=friction,
    )


def report(rows):
    r = pairs([x["runs"] for x in rows], ARMS)[0]
    for k in ["regressions", "recovered"]:
        r[k] = [rows[x]["seed"] for x in r[k]]
    for i, a in enumerate(ARMS):
        data = [x["runs"][i] for x in rows]
        r[a] = dict(
            **{
                k: sum(int(v[k]) for v in data)
                for k in ("reject", "drop", "false_hold", "ok")
            },
            max_normal_N=max(v["peak_normal_N"] for v in data),
            mean_impulse_Ns=np.mean([v["normal_impulse_Ns"] for v in data]),
            p50_p95_cpu_ms=np.percentile([v["cpu_ms"] for v in data], [50, 95]),
            slip_failures=sum(v["reason"] == "slip" for v in data),
        )
    return r


def run(folder, split):
    path = Path(folder).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("external report only")
    path.mkdir(exist_ok=False)
    seeds = {"dev": range(71000, 71020), "confirm": range(78000, 78300)}[split]
    hashes = (
        {digest(setup(s)) for s in [*range(73000, 73300), *range(71000, 71020)]}
        if split == "confirm"
        else set()
    )
    summary = dict(sha=revision(), cmd=sys.argv, split=split, arms=ARMS)
    data = {k: [] for k in ("reduced", "slick")}
    for seed in seeds:
        s = setup(seed)
        h = digest(s)
        if h in hashes:
            raise ValueError("duplicate")
        hashes.add(h)
        for c, mu in [("reduced", 0.18), ("slick", 0.04)]:
            row = dict(
                sha=revision(),
                seed=seed,
                input=s,
                mu=mu,
                input_hash=h,
                runs=[scored(s, a, mu) for a in ARMS],
            )
            dump(path / f"{c}-{seed}.json", row)
            data[c].append(row)
        if seed % 20 == 19:
            print(seed, flush=True)
    for c, items in data.items():
        summary[c] = dict(
            all=report(items),
            heavy=report([r for r in items if r["input"]["mass"] >= 0.2]),
        )
    dump(path / "pressure.json", summary)


if __name__ == "__main__":
    run(*sys.argv[1:])
