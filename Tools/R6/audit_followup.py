"""Rebuild the supplemental paired ledger from per-seed synthetic records only."""

import sys, csv, json, hashlib, random
from pathlib import Path
from collections import Counter, defaultdict
from itertools import combinations
from trial import ROOT, dump, finite
from historical import digest
import coupled, unlock
from pressure import setup

SERIES = {
    "F": 79000,
    "turn": 79000,
    "nominal": 79000,
    "page": 80000,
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
}


def check(value, where):
    if not value:
        raise ValueError(where)


def audit(src, dst):
    folder = Path(src)
    out = Path(dst).resolve()
    if out.is_relative_to(ROOT):
        raise ValueError("external reports only")
    records = {}
    files = {}
    hashes = {}
    stages = defaultdict(Counter)

    def load(name):
        f = folder / name
        check(f.is_file() and not f.is_symlink(), name)
        b = f.read_bytes()
        files[name] = hashlib.sha256(b).hexdigest()
        q = json.loads(b)
        check(finite(q), name)
        return q

    def add(task, seed, arm, h, sha, r):
        uid = f"{task}-{seed}-{arm}"
        check(uid not in records and (r["ok"] or r["reason"]), uid)
        events = sorted(r.get("entries", {}).items(), key=lambda x: x[1])
        for i, (key, time) in enumerate(events):
            s = stages[task, arm, key]
            s["enter"] += 1
            s["advance"] += int(i + 1 < len(events) or r["ok"])
            s["ms"] += (
                events[i + 1][1] if i + 1 < len(events) else 20 * (r["steps"] - 1)
            ) - time
        records[uid] = dict(
            trial_id=uid,
            source="synthetic",
            sha=sha,
            input_hash=h,
            task=task,
            seed=seed,
            arm=arm,
            ok=int(r["ok"]),
            reason=r["reason"],
            stage=r.get("stage", ""),
            steps=r.get("steps", ""),
            slip_mm=r.get("slip_mm", ""),
        )

    def paired(name, q, k, inputs, group, arms, rows):
        check(q["seed"] == k and q["sha"] == meta["sha"], name)
        h = digest(inputs)
        check(h == q.get("input_hash", q.get("hash")), name)
        key = (group, h)
        check(key not in hashes or hashes[key] == k, name)
        hashes[key] = k
        check(len(rows) == len(arms), name)
        for a, r in zip(arms, rows):
            check(r.get("arm", a) == a, name)
            if group == "key" and r["ok"]:
                check(
                    r["returned"]
                    and r["turned"]
                    and r["stage"] == "done"
                    and r["steps"] <= 441
                    and r["slip_mm"] <= 8
                    and r["retries"] <= 3,
                    k,
                )
            if group == "pressure" and r["ok"]:
                check(
                    all(r[s] for s in ["lift", "hold", "move", "lower", "release"])
                    and r["slip_mm"] <= 8
                    and not r["false_hold"],
                    k,
                )
            if group == "reach" and r["ok"]:
                check(
                    r["error_mm"] <= 35
                    and r["peak"] <= 2
                    and r["aid"] <= 10
                    and r["maxaxis_mm"] <= 15
                    and not r["early"],
                    k,
                )
            identity = q.get(
                "script_hash", digest([inputs, q.get("mu"), q.get("fault")])
            )
            add(name, k, a, identity, q["sha"], r)
        return [int(r["ok"]) for r in rows]

    for name, start in {**SERIES, "reduced": 78000, "slick": 78000}.items():
        pad = name in ("reduced", "slick")
        series = "pressure" if pad else name
        meta = load(f"{series}/{series}.json")
        stats = (
            [meta[name]["all"]] if pad else [meta] if name == "page" else meta["pairs"]
        )
        group = (
            "reach"
            if name in ("F", "effort", "economy")
            else series if pad or name == "page" else "key"
        )
        table = []
        n = 300 if pad or name == "economy" else 100
        for k in range(start, start + n):
            item = load(f"{series}/{name}-{k}.json")
            arms = (
                meta["arms"]
                if pad
                else meta["pair"] if name == "page" else list(meta["totals"])
            )
            if pad:
                check(item["input"] == setup(k), k)
            elif name == "page":
                generator = random.Random(k + 203)
                expected = [
                    generator.uniform(a, b)
                    for a, b in [
                        (-0.012, 0.012),
                        (-0.006, 0.006),
                        (0.002, 0.010),
                        (0.001, 0.004),
                        (0.1, 0.55),
                    ]
                ]
                check(expected == item["input"], k)
            else:
                check(
                    item["s"]
                    == (coupled.scene(k) if group == "reach" else unlock.scenario(k)),
                    k,
                )
                fault = (
                    "recover"
                    if name
                    in (
                        "turn",
                        "jitter",
                        "corner",
                        "ramp",
                        "fixed",
                        "relief",
                        "relief_fixed",
                    )
                    else ""
                )
                check(item["fault"] == fault, k)
                if start >= 82000:
                    check("script_hash" in item, k)
            if "script_hash" in item:
                tick = (
                    random.Random(612170 + k).randint(150, 175)
                    if name in ("jitter", "ramp", "relief")
                    else 162
                )
                check(
                    item["script_hash"] == digest([item["s"], item["fault"], tick]), k
                )
                check(item["loss_tick"] == (tick if item["fault"] else None), k)
            if pad:
                check(item["mu"] == (0.18 if name == "reduced" else 0.04), k)
            check(item.get("arms", arms) == arms, k)
            table.append(
                paired(
                    name,
                    item,
                    k,
                    item.get("s", item.get("input")),
                    group,
                    arms,
                    item["runs"] if pad else item["rows"],
                )
            )
        check(len(stats) == len(list(combinations(arms, 2))), name)
        for (i, j), p in zip(combinations(range(len(arms)), 2), stats):
            check(p["pair"] == [arms[i], arms[j]] and n == p["n"], name)
            cells = Counter(f"{row[i]}{row[j]}" for row in table)
            check(
                cells == Counter(p["cells"])
                and p["before"] == cells["10"] + cells["11"]
                and p["after"] == cells["01"] + cells["11"],
                name,
            )
            for field, delta in [("regressions", -1), ("recovered", 1)]:
                check(
                    p[field]
                    == [
                        start + x
                        for x, row in enumerate(table)
                        if row[j] - row[i] == delta
                    ],
                    name,
                )
    meta = load("vertical/vertical.json")
    counts = Counter()
    for k in range(81000, 81100):
        q = load(f"vertical/{k}.json")
        rng = random.Random(k + 51100)
        h = hashlib.sha256(
            json.dumps([k % 2] + [rng.random() for _ in range(5)]).encode()
        ).hexdigest()
        check(
            h == q["input_hash"] and q["sha"] == meta["sha"] and len(q["pairs"]) == 6, k
        )
        for pair in q["pairs"]:
            check([r["arm"] for r in pair] == ["Preload", "TimedLift"], k)
            for r in pair:
                ok = r["outcome"] == "placed" and not r["stop"] and r["max_lag_mm"] <= 8
                check(r["strict"] == ok and r["seed"] == k, k)
                c = r["condition"]
                a = "preload" if r["arm"] == "Preload" else "timed"
                reason = (
                    ""
                    if ok
                    else r["stop"]
                    or ("lag" if r["outcome"] == "placed" else r["outcome"])
                )
                add(
                    "vertical-" + c + "-" + r["mode"],
                    k,
                    a,
                    h,
                    q["sha"],
                    dict(ok=ok, reason=reason, steps=264),
                )
                for band in [c] + ([c + "_heavy"] if r["mass_g"] >= 200 else []):
                    counts[band, a, "n"] += 1
                    counts[band, a, "ok"] += int(ok)
    for band, s in meta["summary"].items():
        for arm in ("preload", "timed"):
            check(
                s["n"] == counts[band, arm, "n"]
                and s[arm]["strict"] == counts[band, arm, "ok"],
                band,
            )

    out.mkdir(exist_ok=False)

    def write(name, rows):
        with (out / name).open("w", newline="") as f:
            w = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator="\n")
            w.writeheader()
            w.writerows(rows)

    write("trials.csv", list(records.values()))
    write(
        "stages.csv",
        [dict(task=t, arm=a, stage=s, **row) for (t, a, s), row in stages.items()],
    )
    dump(out / "hashes.json", files)
    report = dict(
        sha_by_run={q["task"]: q["sha"] for q in records.values()},
        rows=len(records),
        files=len(files),
        tasks=Counter(q["task"] for q in records.values()),
        success=sum(q["ok"] for q in records.values()),
        reasons=Counter(q["reason"] for q in records.values() if not q["ok"]),
    )
    dump(out / "audit.json", report)
    print(len(files), len(records), report["success"])


if __name__ == "__main__":
    audit(*sys.argv[1:])
