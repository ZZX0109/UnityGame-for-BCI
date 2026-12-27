"""External, vertical-only PyBullet check. Cluster resampling keeps all grips on one object together."""

from pathlib import Path
from collections import Counter
import sys, hashlib, random, json
import numpy as np
from trial import ROOT, dump, revision
from pad_transfer import Preload, trial, p


class TimedLift(Preload):
    def step(self, k, s, encoders):
        cmd = super().step(k, s, encoders)
        if not 64 <= k < 118 or self.stop or self.hold_height is not None:
            return cmd
        # Same total distance, move duration, peak velocity and return. Lower initial acceleration.
        t = (k - 64) / 54
        a = 0.78
        return cmd._replace(
            lift=0.064 * (t * t / a if t < a else 1 - (1 - t) ** 2 / (1 - a))
        )


def scene_hash(seed):
    g = random.Random(51100 + seed)
    return hashlib.sha256(
        json.dumps([seed % 2] + [g.random() for i in range(5)]).encode()
    ).hexdigest()


def aggregate(blocks, condition, heavy):
    pairs = [
        [
            pair
            for pair in block
            if pair[0]["condition"] == condition
            and (not heavy or pair[0]["mass_g"] >= 200)
        ]
        for block in blocks
    ]
    pairs = [g for g in pairs if g]
    flat = [a for g in pairs for a in g]
    if not flat:
        return dict(n=0)

    def metrics(rows):
        return dict(
            accepted=sum(r["accepted"] for r in rows),
            strict=sum(r["strict"] for r in rows),
            reasons=Counter(r["stop"] or r["outcome"] for r in rows),
            mean_limit=np.mean([r["mean_limit"] for r in rows]),
        )

    rng = np.random.default_rng(610)
    scores = np.array([[v["strict"] - u["strict"] for u, v in g] for g in pairs])
    ci = np.percentile(
        scores[rng.integers(len(scores), size=(5000, len(scores)))].mean(axis=(1, 2))
        * 100,
        [2.5, 97.5],
    )
    return dict(
        n=len(flat),
        objects=len(pairs),
        preload=metrics([u for u, v in flat]),
        timed=metrics([v for u, v in flat]),
        ci95_pp=ci.tolist(),
        changed=[
            [u["seed"], u["mode"], int(v["strict"]) - int(u["strict"])]
            for u, v in flat
            if u["strict"] != v["strict"]
        ],
    )


def run(dest, split):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external only")
    folder.mkdir(exist_ok=False)
    seeds = {"dev": range(71000, 71020), "confirm": range(81000, 81100)}[split]
    seen = {scene_hash(k) for base in (62000, 74000) for k in range(base, base + 100)}
    if split == "confirm":
        seen.update(map(scene_hash, range(71000, 71020)))
    sha = revision()
    blocks = []
    p.connect(p.DIRECT)
    try:
        for seed in seeds:
            block = []
            h = scene_hash(seed)
            if h in seen:
                raise ValueError("duplicate input")
            seen.add(h)
            for mode in ("pinch", "tripod", "wrap"):
                for cond in ("reduced", "slick"):
                    pair = []
                    for cls in (Preload, TimedLift):
                        ctl = cls()
                        r = trial(seed, mode, cond, ctl)
                        if r["max_load"] > 9.6 or r["max_lift_cmd_mm"] > 64:
                            raise ValueError(r)
                        ok = r["outcome"] == "placed" and not ctl.stop
                        pair.append(
                            dict(
                                r,
                                arm=cls.__name__,
                                stop=ctl.stop,
                                accepted=ok,
                                strict=ok and r["max_lag_mm"] <= 8,
                            )
                        )
                    block.append(pair)
            blocks.append(block)
            dump(folder / f"{seed}.json", dict(sha=sha, input_hash=h, pairs=block))
            if seed % 10 == 9:
                print(seed, flush=True)
    finally:
        p.disconnect()
    dump(
        folder / "vertical.json",
        dict(
            sha=sha,
            cmd=sys.argv,
            split=split,
            summary={
                c + suffix: aggregate(blocks, c, bool(suffix))
                for c in ("reduced", "slick")
                for suffix in ("", "_heavy")
            },
        ),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
