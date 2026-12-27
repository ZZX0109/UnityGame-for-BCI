"""Run engineering comparisons on identical inputs. Never count a safety stop as success."""

import sys
import random
from collections import Counter
from pathlib import Path
from trial import revision, dump
import mechanism
import dexterity
import body
import exo


def compare(rows, key="ok"):
    before, after = zip(*[(int(v[0][key]), int(v[1][key])) for v in rows])
    return dict(
        n=len(rows),
        before=sum(before),
        after=sum(after),
        changes=Counter(f"{a}->{b}" for a, b in zip(before, after)),
    )


def complete(name, rows, start):
    from historical import pairs

    names = (
        ["manual", "plan", "hint"]
        if name.startswith("D-")
        else ["none", "need", "fixed"] if name == "F" else ["baseline", "candidate"]
    )
    for i, r in enumerate(rows):
        for x, label in zip(r, names, strict=True):
            x.update(strategy=label, seed=start + i)
    return dict(rows=rows, pairwise=pairs(rows, names))


def run(folder, confirm=False):
    folder = Path(folder)
    folder.mkdir(exist_ok=True, parents=True)
    for phase, seeds in [
        ("dev", range(120, 140) if confirm else range(20)),
        ("test", range(63000, 63100) if confirm else range(62000, 62100)),
    ]:
        stores = {}
        for seed in seeds:
            r = random.Random(seed)
            size = r.uniform(0.85, 1.18)
            mirror = r.choice([-1, 1])
            bias = r.uniform(-0.024, 0.024)
            for kind in mechanism.JOINTS:
                row = []
                for rigid in [True, False]:
                    tr = mechanism.run(kind, False, rigid, size, mirror, bias)
                    f = tr.frames[-1]
                    s = f["state"]
                    row.append(
                        dict(
                            ok=f["outcome"] == "success",
                            held=any(t["state"]["owner"] for t in tr.frames),
                            stop=tr.stopped,
                            ms=f["sample_ms"],
                            offset=s["offset"],
                            penetration=s["penetration"],
                            limit=s["limit"],
                            wrong=s["wrong_unlock"],
                            duplicates=max(0, s["cuts"] - 1),
                            end=s["q"],
                            free=s["free"],
                        )
                    )
                stores.setdefault("B-" + kind, []).append(row)
            angle = r.choice([-60, 45, 90])
            error = r.uniform(-0.35, 0.35)
            for kind in dexterity.GOAL:
                row = []
                for mode in ["manual", "plan", "hint"]:
                    tr = dexterity.run(kind, mode=mode, initial=angle, error=error)
                    f = tr.frames[-1]
                    s = f["state"]
                    row.append(
                        dict(
                            ok=f["outcome"] == "success",
                            raw=abs(s["relative"] - dexterity.GOAL[kind]) <= 5,
                            stop=tr.stopped,
                            ms=f["sample_ms"],
                            error=abs(s["relative"] - dexterity.GOAL[kind]),
                            travel=s["travel"],
                            slip=s["slip"],
                            aid=s["aid"],
                            switch=s["switches"],
                            drop=s["drop"],
                        )
                    )
                stores.setdefault("D-" + kind, []).append(row)
            level = r.randrange(3)
            route = r.choice(["arm", "combined", "trunk"])
            stores.setdefault("E", []).append(
                [
                    body.simulate(False, b, size, level, route, False)[1]
                    for b in (True, False)
                ]
            )
            strength = r.uniform(0.72, 1.0)
            offset = r.uniform(-0.014, 0.014)
            target = r.choice(list(exo.TARGETS))
            stores.setdefault("F", []).append(
                [
                    dict(
                        target=target,
                        strength=strength,
                        **exo.simulate(
                            mode,
                            target,
                            scale=size,
                            strength=strength,
                            record=False,
                            offset=offset,
                        )[1],
                    )
                    for mode in ["none", "need", "fixed"]
                ]
            )
            if len(stores["F"]) % 10 == 0:
                print(phase, seed, flush=True)
                for name, rows in stores.items():
                    dump(
                        folder / f"{phase}-{name}.json",
                        dict(
                            sha=revision(),
                            first_seed=seeds.start,
                            summary=compare(rows),
                            **complete(name, rows, seeds.start),
                        ),
                    )


if __name__ == "__main__":
    run(sys.argv[1], "--confirm" in sys.argv)
