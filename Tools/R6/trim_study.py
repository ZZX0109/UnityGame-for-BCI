"""Per-seed factorial check. Hold all external scripts, faults and times constant."""

from pathlib import Path
import sys, time, random
from collections import Counter
import numpy as np
from trial import ROOT, revision, dump
from historical import digest, pairs
from transfer import coupled_trial
import coupled, unlock


def summary(rows, arms, seeds):
    matches = pairs(rows, arms)
    for v in matches:
        for key in ("regressions", "recovered"):
            v[key] = [seeds[k] for k in v[key]]
        i, j = [arms.index(a) for a in v["pair"]]
        same = [r for r in rows if r[i]["ok"] and r[j]["ok"]]
        if same:
            v["both_success_J"] = [np.mean([r[k]["aid"] for r in same]) for k in (i, j)]
            work = np.asarray([r[j]["aid"] - r[i]["aid"] for r in same])
            indices = np.random.default_rng(630).integers(
                len(work), size=(5000, len(work))
            )
            v["paired_change_J_ci95"] = np.percentile(
                work[indices].mean(axis=1), [2.5, 97.5]
            )

    def metrics(rr):
        return dict(
            n=len(rr),
            success=sum(v["ok"] for v in rr),
            fail=dict(Counter(v["reason"] for v in rr if not v["ok"])),
            mean_J=np.mean([v["aid"] for v in rr]),
            p95_cpu_ms=np.percentile([v["cpu_ms"] for v in rr], 95),
            max_by_field={
                k: max(v[k] for v in rr)
                for k in [
                    "peak",
                    "axis_trim_mm",
                    "peak_relief_mm",
                    "center_mm",
                    "early",
                    "on_ms",
                    "error_mm",
                    "slip_mm",
                    "maxaxis_mm",
                ]
                if k in rr[0]
            },
        )

    return dict(
        pairs=matches,
        totals={arm: metrics([r[i] for r in rows]) for i, arm in enumerate(arms)},
    )


def run(dest, task, split):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external report only")
    folder.mkdir(exist_ok=False)
    if task not in (
        "F",
        "turn",
        "nominal",
        "effort",
        "jitter",
        "corner",
        "ramp",
        "fixed",
        "control",
        "relief",
        "relief_fixed",
        "relief_normal",
        "economy",
    ):
        raise ValueError(task)
    reach = task in ("F", "effort", "economy")
    scene = coupled.scene if reach else unlock.scenario
    start = {
        "effort": 82000,
        "jitter": 83000,
        "corner": 84000,
        "ramp": 85000,
        "fixed": 86000,
        "control": 87000,
        "relief": 88000,
        "relief_fixed": 89000,
        "relief_normal": 90000,
        "economy": 91000,
    }.get(task, 79000)
    seeds = {
        "dev": range(71000, 71020),
        "confirm": range(start, start + (300 if task == "economy" else 100)),
    }[split]
    previous = [71000, 72000, 75000, 77000] if split == "confirm" else []
    previous.extend(
        v
        for v in (79000, 82000, 83000, 84000, 85000, 86000, 87000, 88000, 89000)
        if v < start and split == "confirm"
    )
    exclude = {
        digest(scene(i))
        for start in previous
        for i in range(start, start + (20 if start == 71000 else 100))
    }
    arms = (
        ["bounded", "trim"]
        if reach
        else ["bounded", "bounded+axis", "trim", "trim+axis"]
    )
    if task == "economy":
        arms = ["trim", "settle", "fast"]
    if task == "effort":
        arms = ["bounded", "trim", "settle"]
    if task in ("jitter", "corner"):
        arms = ["trim+axis", "trim+ease+axis", "settle+ease+axis"]
    if task in ("ramp", "fixed", "control"):
        arms = ["trim+axis", "trim+ramp+axis"]
    if task.startswith("relief"):
        arms = ["trim+axis", "trim+ramp+axis", "trim+ramp+relief+axis"]
    rows = []
    fault = (
        "recover"
        if task
        in ("turn", "jitter", "corner", "ramp", "fixed", "relief", "relief_fixed")
        else ""
    )
    inputs = []
    for k in seeds:
        s = scene(k)
        tick = (
            random.Random(612170 + k).randint(150, 175)
            if task in ("jitter", "ramp", "relief")
            else 162
        )
        h = digest(s)
        if h in exclude:
            raise ValueError("duplicate")
        exclude.add(h)
        inputs.append(s)
        group = []
        for arm in arms:
            method = arm.split("+")[0]
            t = time.process_time()
            result = (
                coupled.run(s, method)
                if reach
                else coupled_trial(
                    s,
                    method,
                    fault=fault,
                    regrasp=True,
                    brake=True,
                    track_axis=arm.endswith("+axis"),
                    smooth_move="+ease" in arm,
                    ramp="+ramp" in arm,
                    relief="+relief" in arm,
                    loss_tick=tick,
                )
            )
            result["cpu_ms"] = 1000 * (time.process_time() - t)
            if result["aid"] > 10 or not result["ok"] and not result["reason"]:
                raise ValueError((arm, k))
            if reach:
                if (
                    result["early"]
                    or result["peak"] > 2
                    or result["maxaxis_mm"] > 15
                    or abs(result["tilt"]) > 8
                ):
                    raise ValueError(k)
            elif (
                result["peak_relief_mm"] > 0.60001
                or result["axis_trim_mm"] > 4.00001
                or result["center_mm"] > 24.00001
                or result["retries"] > 3
            ):
                raise ValueError((arm, k))
            group.append(result)
        rows.append(group)
        dump(
            folder / f"{task}-{k}.json",
            dict(
                sha=revision(),
                s=s,
                seed=k,
                hash=h,
                fault=fault,
                loss_tick=tick if fault else None,
                script_hash=digest([s, fault, tick]),
                arms=arms,
                rows=group,
            ),
        )
        if len(rows) % 10 == 0:
            print(task, k, flush=True)
    out = summary(rows, arms, seeds)
    if reach:
        out["strata"] = {}
        for field in ["low", "mid", "high", "weak", "strong"]:
            take = [
                i
                for i, s in enumerate(inputs)
                if field == s["target"]
                or field == ("weak" if s["strength"] < 0.86 else "strong")
            ]
            if take:
                out["strata"][field] = summary(
                    [rows[i] for i in take], arms, [seeds[i] for i in take]
                )["totals"]
    dump(
        folder / (task + ".json"),
        dict(sha=revision(), split=split, cmd=sys.argv, **out),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
