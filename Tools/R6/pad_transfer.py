"""Disjoint external check with unchanged R5 PyBullet contact physics. Vertical task only."""

import sys, collections, csv, json
from pathlib import Path
from trial import ROOT, dump, revision
from pads import run_one, p
from scene import trial
from control import Feedback


class Preload(Feedback):
    """Use only preceding opposition sensors. Never use ground-truth mass or mu."""

    def step(self, k, s, encoders):
        if 30 <= k < 64 and s.both and self.contact_run >= 3 and not self.stop:
            self.load = min(9.6, self.load + 0.35)
        return super().step(k, s, encoders)


def run(dest, split):
    path = Path(dest).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("outside")
    path.mkdir(exist_ok=False)
    seeds = {
        "legacy": range(62000, 62100),
        "dev": range(71000, 71020),
        "confirm": range(74000, 74100),
    }[split]
    old = list(csv.DictReader((ROOT / "Docs/R6/D/test.csv").open()))
    index = {(int(v["seed"]), v["mode"], v["condition"], v["arm"]): v for v in old}
    summary = collections.defaultdict(collections.Counter)
    diff = []
    p.connect(p.DIRECT)
    try:
        for seed in seeds:
            samples = []
            for mode in ("pinch", "tripod", "wrap"):
                for c in ["reduced", "slick"]:
                    for arm in (
                        ("original", "adaptive")
                        if split == "legacy"
                        else ("adaptive", "preload")
                    ):
                        if arm == "preload":
                            ctl = Preload()
                            raw = trial(seed, mode, c, ctl)
                            row = dict(
                                raw,
                                arm=arm,
                                accepted=int(
                                    raw["outcome"] == "placed" and not ctl.stop
                                ),
                                stop=ctl.stop,
                            )
                        else:
                            row = run_one(split, seed, mode, c, arm)
                        if split == "legacy":
                            prev = index[seed, mode, c, arm]
                            if (
                                int(prev["accepted"]) != int(row["accepted"])
                                or prev["outcome"] != row["outcome"]
                            ):
                                diff.append([seed, mode, c, arm])
                        samples.append(row)
                        for band in ["all"] + (
                            ["heavy"] if float(row["mass_g"]) >= 200 else []
                        ):
                            cell = summary[c + "_" + arm + "_" + band]
                            cell["n"] += 1
                            cell["ok"] += int(row["accepted"])
                            cell["strict_8mm"] += int(
                                row["accepted"] and row["max_lag_mm"] <= 8
                            )
                            cell[row["stop"] or row["outcome"]] += 1
            dump(
                path / f"{seed}.json", dict(sha=revision(), seed=seed, results=samples)
            )
            if seed % 10 == 9:
                print(seed, flush=True)
        dump(
            path / "transfer.json",
            dict(sha=revision(), split=split, cells=summary, historical_changes=diff),
        )
    finally:
        p.disconnect()


if __name__ == "__main__":
    run(*sys.argv[1:])
