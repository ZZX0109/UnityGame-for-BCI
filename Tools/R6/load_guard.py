"""Matched PyBullet replication. No scene edits. Only previous-contact sensors inform control."""

from pathlib import Path
import sys, random
from collections import Counter
import numpy as np
from pad_transfer import p, Preload, trial
from bullet_timing import scene_hash, aggregate
from scene import LIMIT, base
from trial import ROOT, dump, revision


class LoadGuard(Preload):
    def __init__(self):
        super().__init__()
        self.start = None
        self.weight = 0.0
        self.light = False

    def step(self, k, s, encoders):
        if 10 <= k < 18:
            self.weight += s.support / 8
        if k == 18:
            self.light = 0 < self.weight <= 0.64
        if 20 <= k < 55 and self.contact_run >= 2 and s.both and not self.stop:
            self.load = min(9.6, self.load + 0.6)
        # Preload keeps its support, drift, speed-of-release and abort latches.
        command = super().step(k, s, encoders)
        if self.stop or self.hold_height is not None:
            return command
        if self.light and 18 <= k <= 41:
            # Blend from the actual closing reference over 8 ticks to avoid a step.
            pad = 0.038 * base.smooth((k - 2) / 39)
            pad = command.pads[0] + (pad - command.pads[0]) * base.smooth((k - 18) / 8)
            command = command._replace(pads=(pad,) * 5)
        if self.light and 41 < k < 53:
            command = command._replace(pads=(0.038,) * 5)
        if (
            self.start is None
            and k >= (39 if self.light else 50)
            and self.contact_run >= 4
            and command.load >= 9.599
        ):
            self.start = k
        if self.start is None or self.start >= 64 or k >= 150:
            return command
        if k <= 64:
            self.lost = 0 if s.both else self.lost + 1
        if k < 118 and (
            self.lost >= 3
            or s.stage - s.z > 0.009
            or (s.support > LIMIT and s.stage - s.z > 0.0025 and s.z < 0.0005)
        ):
            self.abort(k, "lost_contact" if self.lost >= 3 else "slip", s.stage)
            return command._replace(lift=s.stage)
        t = min(1.0, (k - self.start) / (118 - self.start))
        a = 0.76 if self.light else 0.72
        return command._replace(
            lift=0.064 * (t * t / a if t < a else 1 - (1 - t) ** 2 / (1 - a))
        )


def score(seed, mode, condition, cls, trace):
    c = cls()
    r = trial(seed, mode, condition, c, trace)
    if len(trace) != 264 or r["max_load"] > 9.6 or r["max_lift_cmd_mm"] > 64:
        raise ValueError("budget")
    accepted = r["outcome"] == "placed" and not c.stop
    lag = max(0.064 - v["z"] for v in trace[118:150])
    strict = accepted and lag <= 0.008
    lifted = any(v["z"] > 0.05 and v["support"] <= LIMIT for v in trace[:150])
    unsafe_open = any(
        v["release"] == v["k"] and r0["support"] <= LIMIT
        for v, r0 in zip(trace[1:], trace)
    )
    if unsafe_open:
        raise ValueError("release without support")
    return dict(
        r,
        arm=cls.__name__,
        accepted=accepted,
        strict=strict,
        stop=c.stop,
        abort_tick=c.stop_tick,
        early_start=getattr(c, "start", None),
        support_est_N=getattr(c, "weight", None),
        refuse=bool(c.stop and not lifted),
        drop=bool(lifted and any(v["support"] > LIMIT for v in trace[118:150])),
        false_hold=bool(strict and (not lifted or r["stable_frames"] < 30)),
        max_pre_release_slip_mm=max(0.0, max(v["stage"] - v["z"] for v in trace[:185]))
        * 1000,
    )


def is_light(k):
    r = random.Random(51100 + k)
    r.random()
    return r.uniform(0.05, 0.26) <= 2 * 9.6 * 0.8 * 0.04 / 9.81


def run(dest, split):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external only")
    folder.mkdir(exist_ok=False)
    options = {
        "dev": range(93000, 93020),
        "confirm": range(94000, 94300),
        "light": [k for k in range(95000, 99000) if is_light(k)][:60],
    }
    seeds = list(options[split])
    conditions = ("slick",) if split == "light" else ("reduced", "slick")
    seen = {
        scene_hash(k)
        for start, n in [
            (62000, 100),
            (71000, 20),
            (74000, 100),
            (81000, 100),
            (93100, 400),
        ]
        for k in range(start, start + n)
    }
    if split != "dev":
        seen.update(map(scene_hash, options["dev"]))
    if split == "light":
        seen.update(map(scene_hash, options["confirm"]))
    blocks = []
    sha = revision()
    examples = set()
    p.connect(p.DIRECT)
    try:
        for seed in seeds:
            h = scene_hash(seed)
            if h in seen:
                raise ValueError("duplicate input")
            seen.add(h)
            block = []
            for mode in ("pinch", "tripod", "wrap"):
                for cond in conditions:
                    a, b = [], []
                    pair = [
                        score(seed, mode, cond, cls, t)
                        for cls, t in [(Preload, a), (LoadGuard, b)]
                    ]
                    if any(
                        pair[0][k] != pair[1][k]
                        for k in ["shape", "mass_g", "mu", "width_mm"]
                    ):
                        raise ValueError(seed)
                    category = cond + "-" + "".join(str(int(t["strict"])) for t in pair)
                    if category not in examples:
                        dump(
                            folder / f"example-{category}.json",
                            dict(
                                sha=sha, seed=seed, mode=mode, pair=pair, trace=[a, b]
                            ),
                        )
                        examples.add(category)
                    block.append(pair)
            blocks.append(block)
            dump(
                folder / f"{seed}.json",
                dict(sha=sha, input_hash=h, seed=seed, pairs=block),
            )
            if len(blocks) % 10 == 0:
                print(len(blocks), flush=True)
        summary = {}
        for cond in conditions:
            for heavy in (False, True):
                out = aggregate(blocks, cond, heavy)
                if not out["n"]:
                    continue
                out["guard"] = out.pop("timed")
                for i, key in enumerate(("preload", "guard")):
                    selected = [
                        pair[i]
                        for block in blocks
                        for pair in block
                        if pair[i]["condition"] == cond
                        and (not heavy or pair[i]["mass_g"] >= 200)
                    ]
                    out[key].update(
                        {
                            k: sum(r[k] for r in selected)
                            for k in ("refuse", "drop", "false_hold")
                        }
                    )
                    out[key]["mode_ok"] = Counter(
                        r["mode"] for r in selected if r["strict"]
                    )
                    out[key]["above_static"] = sum(
                        r["mass_g"] * 0.00981 > 2 * 9.6 * 0.8 * r["mu"]
                        for r in selected
                    )
                    out[key]["lag_gt8"] = sum(
                        r["accepted"] and not r["strict"] for r in selected
                    )
                summary[cond + ("_heavy" if heavy else "")] = out
        dump(
            folder / "guard.json",
            dict(sha=sha, cmd=sys.argv, split=split, seeds=seeds, summary=summary),
        )
    finally:
        p.disconnect()


if __name__ == "__main__":
    run(*sys.argv[1:])
