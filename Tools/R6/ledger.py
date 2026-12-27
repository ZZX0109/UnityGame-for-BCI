"""Join complete synthetic batches, preserving units and grouped trials. No raw human data."""

import csv, sys, json, hashlib, collections
from pathlib import Path
import numpy as np
from trial import dump, finite
from historical import digest, pairs
from bench import write, generate


def read(path):
    return json.loads(path.read_text(encoding="utf8"))


def assemble(main, supp, out):
    main, supp, out = map(Path, (main, supp, out))
    out.mkdir(exist_ok=False, parents=True)
    scores = []
    cross = {}
    cases = []
    ledger = []
    stages = []
    index = []
    seen = set()
    bytool = []

    def load(path):
        f = read(path)
        index.append(
            [
                path.parent.name + "/" + path.name,
                hashlib.sha256(path.read_bytes()).hexdigest(),
            ]
        )
        if not finite(f):
            raise ValueError(path)
        return f

    def group(task, seeds, arms, batch):
        if len(batch) != len(seeds):
            raise ValueError(task)
        sha = batch[0][0]
        for i, (ref, h, rows) in enumerate(batch):
            if ref != sha or len(rows) != len(arms) or (task, h) in seen:
                raise ValueError((task, i))
            seen.add((task, h))
            for arm, v in zip(arms, rows):
                if bool(v["ok"]) == bool(v["reason"]):
                    raise ValueError((task, i, arm))
                ledger.append(
                    [
                        task,
                        seeds[i],
                        arm,
                        h,
                        ref,
                        int(v["ok"]),
                        v["reason"],
                        v.get("stage", ""),
                        v.get("steps", ""),
                        v.get("aid", ""),
                    ]
                )
        tab = [x[2] for x in batch]
        cross[task] = pairs(tab, arms)
        for i, a in enumerate(arms):
            rows = [r[i] for r in tab]
            fail = [(seed, r) for seed, r in zip(seeds, rows) if not r["ok"]]
            scores.append(
                dict(
                    task=task,
                    arm=a,
                    started=len(rows),
                    valid=len(rows),
                    passed=len(rows) - len(fail),
                    sha=sha[:9],
                    failures=" / ".join(
                        f"{k} {v}"
                        for k, v in collections.Counter(
                            r["reason"] for _, r in fail
                        ).items()
                    ),
                )
            )

            def rank(r):
                return max(
                    abs(float(r.get(k, 0) or 0))
                    for k in (
                        "error_mm",
                        "slip_mm",
                        "mm",
                        "angle",
                        "max_lag_mm",
                        "penetration_mm",
                        "peak",
                        "compression",
                        "offset",
                    )
                )

            if fail:
                worst = max(fail, key=lambda p: rank(p[1]))
                cases.append(
                    dict(
                        task=task,
                        arm=a,
                        first=fail[0][0],
                        worst=worst[0],
                        reason=worst[1]["reason"],
                        stage=worst[1].get("stage", ""),
                        regressed=" ".join(
                            str(seed)
                            for seed, r in zip(seeds, tab)
                            if r[0]["ok"] and not r[i]["ok"]
                        ),
                    )
                )
            for stage in sorted(set(s for r in rows for s in r.get("entries", {}))):
                take = [r for r in rows if stage in r["entries"]]
                passed = sum(r["ok"] or r["stage"] != stage for r in take)
                times = [r["entries"][stage] for r in take]
                stages.append(
                    dict(
                        task=task,
                        arm=a,
                        stage=stage,
                        entered=len(take),
                        passed=passed,
                        rate=round(passed / len(take), 4),
                        enter_ms_p50=np.median(times),
                    )
                )
            if task.startswith("B"):
                for lo, hi in [
                    (0, 4),
                    (4, 8),
                    (8, 12),
                    (12, 16),
                    (16, 20),
                    (20, 24.01),
                ]:
                    take = [r for r in rows if lo <= r["offset"] < hi]
                    if not take:
                        continue
                    times = [
                        r["contact_ms"] for r in take if r["contact_ms"] is not None
                    ]
                    bytool.append(
                        dict(
                            task=task,
                            arm=a,
                            lo_mm=lo,
                            n=len(take),
                            first=sum(r["first"] for r in take),
                            passed=sum(r["ok"] for r in take),
                            retries=np.mean([r["retries"] for r in take]),
                            peak_intrusion_mm=max(r["penetration_mm"] for r in take),
                            mean_aid_mm=np.mean([r["aid"] for r in take]),
                            median_ms=np.median(times) if times else "NA",
                        )
                    )

    meta = load(main / "run.json")
    cfg = meta["config"]
    if not meta["complete"] or digest(cfg) != meta["hash"]:
        raise ValueError("incomplete run")
    for task, arms in cfg["tasks"].items():
        start, n = cfg["pad" if task in ("Dreduced", "Dslick") else "main"]
        seeds = range(start, start + n)
        batch = []
        for seed in seeds:
            q = load(main / f"{task}-{seed}.json")
            if (
                q["seed"] != seed
                or q["task"] != task
                or q["sha"] != meta["sha"]
                or q["input"] != generate(task, seed)
                or digest(q["input"]) != q["input_hash"]
                or q["config_hash"] != meta["hash"]
                or [v["strategy"] for v in q["records"]] != arms
            ):
                raise ValueError((task, seed))
            batch.append((q["sha"], q["input_hash"], q["records"]))
        group(task, seeds, arms, batch)
    if len(ledger) != meta["trials"]:
        raise ValueError("row count")
    for name, d, prefix, start, arms in [
        ("Csponge", "Ctest", "sponge", 72000, ["2x6", "4x6"]),
        ("Cpage", "Ctest", "page", 72000, ["all", "nearest"]),
        ("X03", "Ctest", "X03", 72000, ["proxy", "deform"]),
        ("F", "Ftest", "F", 72000, ["none", "fixed", "need", "bounded"]),
        (
            "Xcoupled",
            "xtest",
            "XV",
            75000,
            ["need", "bounded", "prompted", "loss", "regrasp", "early", "early_guided"],
        ),
        ("Dactions", "searchtest", "roll", 76000, ["manual", "hint", "plan"]),
        ("Xlanding", "landtest", "land", 77000, ["old", "brake"]),
    ]:
        seeds = range(start, start + 100)
        batch = []
        for seed in seeds:
            q = load(supp / d / f"{prefix}-{seed}.json")
            inp = q.get("s", q.get("input", dict(rng=seed + 8190)))
            if (
                q["seed"] != seed
                or q.get("input_hash", digest(inp)) != digest(inp)
                or q.get("arms", q.get("strategies", q.get("methods", arms))) != arms
            ):
                raise ValueError((name, seed))
            batch.append((q["sha"], digest(inp), q["rows"]))
        group(name, seeds, arms, batch)
    pb = collections.defaultdict(list)
    for i in range(74000, 74100):
        q = load(supp / "pbtest" / f"{i}.json")
        if q["seed"] != i or len(q["results"]) != 12:
            raise ValueError("PyBullet coverage")
        for a, b in zip(q["results"][::2], q["results"][1::2]):
            key = lambda z: [
                z[k] for k in ("seed", "mode", "condition", "mass_g", "width_mm")
            ]
            if key(a) != key(b) or a["arm"] != "adaptive" or b["arm"] != "preload":
                raise ValueError(key(a))
            for v in (a, b):
                v.update(
                    ok=bool(v["accepted"]),
                    reason="" if v["accepted"] else v["stop"] or v["outcome"],
                )
            pb["PB_" + a["condition"]].append((q["sha"], digest(key(a)), [a, b]))
    for k, batch in pb.items():
        group(
            k,
            [
                str(i) + "-" + m
                for i in range(74000, 74100)
                for m in ("pinch", "tripod", "wrap")
            ],
            ["adaptive", "preload"],
            batch,
        )
        # All three hand types share a seed. Bootstrap blocks, not hand frames.
        delta = (
            np.array([int(t[2][1]["ok"]) - int(t[2][0]["ok"]) for t in batch])
            .reshape(100, 3)
            .mean(1)
        )
        idx = np.random.default_rng(712).integers(100, size=(2000, 100))
        cross[k][0].update(
            ci95_pp=np.percentile(delta[idx].mean(1) * 100, [2.5, 97.5]), clusters=100
        )
    for name, rows in [
        ("scores", scores),
        ("cases", cases),
        ("stages", stages),
        ("insertion", bytool),
    ]:
        write(out / (name + ".csv"), rows)
    dump(out / "paired.json", cross)
    with (out / "trials.csv").open("x") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(
            "task seed arm input_hash sha ok reason phase steps aid".split()
        )
        writer.writerows(ledger)
    dump(out / "files.json", dict(files=index, started=len(ledger), episodes=len(seen)))
    print("checked", len(seen), "episodes", len(ledger), "strategy runs")


if __name__ == "__main__":
    assemble(*sys.argv[1:])
