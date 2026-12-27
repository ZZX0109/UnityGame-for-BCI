"""C. Outer step fixed to 1/60. Substeps and solver iterations are independent."""

from pathlib import Path
from itertools import product
import random, sys
import numpy as np
import fabric, pages, soft
from trial import dump, revision, ROOT
from historical import pairs


def grid(path):
    rows = []
    for kind, n, m in product(("sponge", "towel", "page", "rope"), (3, 4), range(3)):
        for sub, it in [(2, 6), (4, 6), (8, 6), (2, 12), (8, 3)]:
            v = soft.simulate(
                kind, n=n, sub=sub, material=m, iterations=it, record=False
            )[1]
            net = soft.Net(kind, n, m, sub, it)
            v.update(
                array_bytes=sum(
                    a.nbytes for a in vars(net).values() if isinstance(a, np.ndarray)
                ),
                mass=net.mass,
                alpha=net.alpha[0] / (soft.DT / sub) ** 2,
            )
            rows.append(v)
    dump(path / "grid.json", rows)
    variants = []
    for case, sub in [
        ("dual", 2),
        ("dual", 4),
        ("dual", 8),
        ("single", 4),
        ("asymmetric", 4),
        ("lost", 4),
        ("loss", 4),
        ("relift", 4),
    ]:
        t = []
        v = fabric.towel(case, sub=sub, trace=t)
        dump(path / f"{case}-{sub}.json", t)
        variants.append(v)
    dump(path / "fold.json", variants)


def run(folder, split):
    path = Path(folder).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("outside repo")
    path.mkdir(exist_ok=False)
    if split == "grid":
        return grid(path)
    if split not in ("dev", "confirm"):
        raise ValueError("split")
    result = {}
    summary = {}
    for name, methods in [
        ("sponge", ["2x6", "4x6"]),
        ("page", ["all", "nearest"]),
        ("X03", ["proxy", "deform"]),
    ]:
        tab = []
        for seed in (range(71000, 71020) if split == "dev" else range(72000, 72100)):
            rng = random.Random(seed + {"sponge": 101, "page": 203, "X03": 304}[name])
            s = dict(
                n=rng.choice([3, 4]),
                material=rng.randrange(3),
                depth=rng.uniform(0.01, 0.018),
            )
            offset = rng.uniform(-0.009, 0.009)
            if name == "sponge":
                rows = [soft.simulate(**s, sub=i, record=False)[1] for i in (2, 4)]
            elif name == "page":
                rows = [
                    pages.turn(seed + 203, i, material_contact=True)
                    for i in (False, True)
                ]
            else:
                rows = [fabric.rim(offset, mode=a) for a in methods]
            for v in rows:
                v.setdefault(
                    "reason", "" if v["ok"] else str(v.get("stop") or "material_target")
                )
            tab.append(rows)
            dump(
                path / f"{name}-{seed}.json",
                dict(
                    seed=seed,
                    task=name,
                    methods=methods,
                    input=(
                        s
                        if name == "sponge"
                        else (
                            dict(offset=offset)
                            if name == "X03"
                            else dict(rng=seed + 203)
                        )
                    ),
                    sha=revision(),
                    rows=rows,
                ),
            )
            if len(tab) % 20 == 0:
                print(name, len(tab), flush=True)
        result[name] = pairs(tab, methods)
        if name == "sponge":
            summary["max_rebound_mm"] = [
                1000 * max(abs(r[j]["compression"]) for r in tab) for j in range(2)
            ]
        if name == "page":
            summary["double"] = [sum(r[j]["double"] for r in tab) for j in range(2)]
    dump(
        path / "material.json",
        dict(split=split, sha=revision(), cmd=sys.argv, pairs=result, **summary),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
