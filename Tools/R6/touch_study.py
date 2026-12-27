"""Paired continuous page approach and contact-responsive insertion. Independent streams."""

from pathlib import Path
import random, time, sys
from trial import ROOT, dump, revision
from historical import pairs, digest
from cloth_hole import pass_button
from pages import turn


def run(dest, split, task):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("outside repo")
    folder.mkdir(exist_ok=False)
    page = task == "page"
    second = split.startswith("follow")
    seeds = {
        "dev": range(100000, 100020),
        "confirm": range(101000, 101100),
        "follow-dev": range(105000, 105020),
        "follow": range(106000, 106100),
    }[split]
    arms = ["approach", "sweep"] if page else ["passive", "responsive"]
    if second:
        arms = ["sweep", "retry"] if page else ["responsive", "coast"]
    seen = set()
    rows = []
    first = set()
    for seed in seeds:
        key = seed + (203 if page else 1304)
        rng = random.Random(key)
        args = (
            [
                rng.uniform(a, b)
                for a, b in [
                    (-0.012, 0.012),
                    (-0.006, 0.006),
                    (0.002, 0.010),
                    (0.001, 0.004),
                    (0.1, 0.55),
                ]
            ]
            if page
            else [rng.uniform(-0.009, 0.009)]
        )
        h = digest(args)
        if h in seen:
            raise ValueError("duplicate")
        seen.add(h)
        row = []
        traces = []
        for idx, arm in enumerate(arms):
            start = time.process_time()
            trace = []
            if page:
                v = turn(
                    key,
                    material_contact=True,
                    approach=True,
                    sweep=second or bool(idx),
                    retry=second and bool(idx),
                )
                v["reason"] = (
                    ""
                    if v["ok"]
                    else (
                        "stop"
                        if v["stop"]
                        else "double" if v["double"] else "not_turned"
                    )
                )
            else:
                v = pass_button(
                    args[0],
                    trace=trace,
                    responsive=second or bool(idx),
                    coast=second and bool(idx),
                )
            v.update(arm=arm, cpu_ms=(time.process_time() - start) * 1000)
            row.append(v)
            traces.append(trace)
        label = tuple(v["ok"] for v in row)
        dump(
            folder / f"{seed}.json",
            dict(
                sha=revision(),
                seed=seed,
                input_hash=h,
                inputs=args,
                rows=row,
                traces=traces if label not in first else [],
            ),
        )
        first.add(label)
        rows.append(row)
    q = pairs(rows, arms)[0]
    for k in ["recovered", "regressions"]:
        q[k] = [seeds[i] for i in q[k]]
    if page:
        q["double"] = [sum(r[i]["double"] for r in rows) for i in (0, 1)]
        q["loss"] = [
            turn(
                seeds[0] + 203, material_contact=True, loss=k, sweep=True, retry=second
            )
            for k in [0, 46, 84]
        ]
    else:
        q["peak_strain"] = [max(r[i]["max_strain"] for r in rows) for i in (0, 1)]
        q["mean_travel_mm"] = sum(r[1]["aid"] * 1000 for r in rows) / len(rows)
        q["negative"] = [
            pass_button(0.004, fault=f, responsive=True, coast=second)
            for f in ["support", "late_loss", "reverse", "partial"]
        ] + [pass_button(d, responsive=True, coast=second) for d in [0.021, 0.03, 0.05]]
        if any(v["ok"] for v in q["negative"]):
            raise ValueError("false pass")
    dump(folder / "summary.json", dict(q, sha=revision(), cmd=sys.argv))
    print(q)


if __name__ == "__main__":
    run(*sys.argv[1:])
