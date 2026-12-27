"""Equivalent broad-phase timing and paired page-selection test."""

from pathlib import Path
import sys, random, time
from trial import ROOT, revision, dump
from historical import pairs, digest
import pages, fabric


def study(dest, mode):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("outside repo")
    folder.mkdir(exist_ok=False)
    if mode == "fold":
        items = []
        for n, (case, sub) in enumerate(
            [
                ("dual", 4),
                ("dual", 2),
                ("dual", 8),
                ("lost", 4),
                ("single", 4),
                ("asymmetric", 4),
                ("relift", 4),
                ("loss", 4),
            ]
        ):
            times = {}
            other = None
            for compact in [n % 2 == 0, n % 2 != 0]:
                trace = []
                v = fabric.towel(case, sub=sub, trace=trace, compact=compact)
                times["vector" if compact else "hash"] = v.pop("ms95")
                if other is not None and (other != trace or prior != v):
                    raise ValueError((case, sub))
                other, prior = trace, v
            items.append(dict(**v, ms95=times, frames=len(trace)))
            dump(folder / f"{case}-{sub}.json", trace)
            print(case, sub, times, flush=True)
        dump(folder / "fold.json", dict(sha=revision(), cmd=sys.argv, rows=items))
        return
    seeds = {"dev": range(71000, 71020), "confirm": range(80000, 80100)}[mode]
    rows = []
    arms = ["nearest", "swept"]
    seen = set()
    for k in seeds:
        r = random.Random(k + 203)
        inputs = [
            r.uniform(a, b)
            for a, b in [
                (-0.012, 0.012),
                (-0.006, 0.006),
                (0.002, 0.010),
                (0.001, 0.004),
                (0.1, 0.55),
            ]
        ]
        h = digest(inputs)
        if h in seen:
            raise ValueError("duplicate")
        seen.add(h)
        row = []
        for arm in arms:
            start = time.process_time()
            v = pages.turn(k + 203, material_contact=True, approach=arm == "swept")
            v.update(
                cpu_ms=1000 * (time.process_time() - start),
                arm=arm,
                reason=(
                    ""
                    if v["ok"]
                    else (
                        "stop"
                        if v["stop"]
                        else "double" if v["double"] else "not_turned"
                    )
                ),
            )
            row.append(v)
        rows.append(row)
        dump(
            folder / f"page-{k}.json",
            dict(sha=revision(), seed=k, input=inputs, input_hash=h, rows=row),
        )
        if len(rows) % 10 == 0:
            print(k, flush=True)
    result = pairs(rows, arms)[0]
    for key in ["recovered", "regressions"]:
        result[key] = [seeds[i] for i in result[key]]
    dump(
        folder / "page.json",
        dict(
            sha=revision(),
            cmd=sys.argv,
            **result,
            double=[sum(r[j]["double"] for r in rows) for j in range(2)],
        ),
    )


if __name__ == "__main__":
    study(*sys.argv[1:])
