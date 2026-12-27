"""Cross-check independent unit discovery, physical trial records and solver parity."""

import hashlib, json, re, sys
from pathlib import Path
from collections import Counter
from pad_geometry import MODES, inputs, verify
from carriage import scene_hash
from trial import ROOT, dump, revision


def require(ok, source):
    if not ok:
        raise ValueError(source)


def regression(root):
    report = json.loads((root / "complete/tests.json").read_text())
    started = []
    passed = []
    ids = []
    subs = 0
    for group, v in report["tests"].items():
        require(
            not v["failed"]
            and not v["skipped"]
            and v["run"] == v["discovered"] == len(v["ids"]),
            group,
        )
        ids += v["ids"]
        started += v["started"]
        passed += v["passed"]
        subs += len(v["subtests"])
    log = (root / "ids.log").read_text()
    independent = re.findall(r"^test_\S+ \(([^)]+)\) \.\.\. ok$", log, re.M)
    require(
        log.rstrip().endswith("OK")
        and len(ids) == len(set(ids)) > 0
        and Counter(ids) == Counter(started) == Counter(passed) == Counter(independent),
        "test ID mismatch",
    )
    return dict(
        sha=report["sha"],
        unique=len(ids),
        subtests=subs,
        skipped=0,
        id_sha256=hashlib.sha256("\n".join(sorted(ids)).encode()).hexdigest(),
    )


def run(source, dest, suite=None):
    root = Path(source).resolve()
    target = Path(dest).resolve()
    if target.is_relative_to(ROOT) or target.exists():
        raise ValueError("new output outside repo required")

    def read(k):
        return json.loads((root / k).read_text())

    seen = set()
    objects = set()
    physical = {}
    for name, n, count in [
        ("shape", 300, 5400),
        ("light", 60, 540),
        ("rim", 300, 8100),
        ("cradle", 300, 8100),
        ("payload", 200, 2400),
    ]:
        s = read(name + "/summary.json")
        require(len(s["seeds"]) == n, name)
        totals = Counter()
        for k in s["seeds"]:
            b = read(f"{name}/{k}.json")
            digest = b["input_hash"]
            require(
                k not in seen
                and digest not in objects
                and b["inputs"] == inputs(k)
                and digest == scene_hash(k)
                and b["seed"] == k
                and b["sha"] == s["sha"],
                k,
            )
            objects.add(digest)
            seen.add(k)
            trials = set()
            for group in b["rows"]:
                for row in group:
                    verify(row)
                    a = row.get("variant", row["pad"])
                    c = row["condition"]
                    key = c, row["mode"], a
                    require(
                        key not in trials
                        and row["seed"] == k
                        and row["mode"] in MODES
                        and row["mu"] == {"slick": 0.04, "reduced": 0.18}[c],
                        key,
                    )
                    trials.add(key)
                    if row["strict"]:
                        require(row["outcome"] == "placed", key)
                    require(row["mass_g"] == round(1000 * inputs(k)["mass"], 3), k)
                    for band in (
                        [c, c + "_heavy"]
                        if row["mass_g"] >= 200 and c + "_heavy" in s["results"]
                        else [c]
                    ):
                        for metric in ("strict", "drop", "refuse", "false_hold"):
                            totals[band, a, metric] += int(row[metric])
                        totals[band, a, "n"] += 1
            expected = {
                (c, m, a)
                for c, arms in s["results"].items()
                if not c.endswith("_heavy")
                for a, v in arms.items()
                if "n" in v
                for m in MODES
            }
            require(trials == expected, k)
        for (c, a, metric), v in totals.items():
            require(s["results"][c][a][metric] == v, (name, c, a, metric))
        require(
            sum(
                v
                for (c, a, m), v in totals.items()
                if m == "n" and not c.endswith("_heavy")
            )
            == count,
            name,
        )
        physical[name] = dict(sha=s["sha"], objects=n, trials=count)

    pairs = {}
    for name, count in [
        ("pilot-confirm", 888),
        ("finger-confirm", 300),
        ("guard", 200),
        ("transfer-confirm", 450),
    ]:
        d = read(name + "/parity.json")
        v = d["summary"]
        require(
            not v["failed"]
            and len(d["cases"]) == v["cases"] == count
            and v["steps"] > 0,
            name,
        )
        require(
            all(
                not (
                    r.get("mismatch")
                    or r.get("first") is not None
                    and name == "transfer-confirm"
                    or r.get("diff")
                )
                for r in d["cases"]
            ),
            name,
        )
        pairs[name] = dict(
            sha=v["sha"], cases=count, steps=v["steps"], failed=v["failed"]
        )
    for n in (5, 7, 9):
        d = read(f"sweep{n}/parity.json")
        require(
            d["grid"] == n
            and d["stable_normal"]
            and len(d["rows"]) == 12
            and d["steps"] == 1920,
            n,
        )
        require(
            all(
                not any([r["first"], r["post"], r["event_steps"]])
                and r["mm"] <= 1
                and r["python_ok"] == r["cs_ok"]
                for r in d["rows"]
            ),
            n,
        )
        pairs[f"grid{n}"] = dict(sha=d["sha"], cases=12, steps=d["steps"], failed=0)
    for batch in ["poses", "fusion"]:
        d = read(f"{batch}/faults.json")
        require(
            len(d["rows"]) == 24 and not any(r["untrusted_enabled"] for r in d["rows"]),
            batch,
        )
    for name, n in [("new", 5), ("old", 2), ("additional", 4)]:
        d = read(f"fusion/{name}.json")
        held = {s[:2] for s in d["motions"]}
        require(
            len(held) == len(d["motions"]) == n
            and not held & {s[:2] for s in d["training"]},
            name,
        )
        for stem, v in d["motions"].items():
            require(
                len(v["fk"]) == 3
                and max(x["max_mm"] for x in v["fk"]) <= 0.01
                and len(v["rows"]) == 6,
                stem,
            )
            if name != "additional":
                prior = read(f"poses/{name}.json")["motions"][stem]
                for m in (3, 4, 6):
                    measure = lambda motion: next(
                        u["mean_mm"]
                        for u in motion["rows"]
                        if u["mode"] == "hybrid" and u["mask"] == m
                    )
                    require(measure(prior) == measure(v), stem)
    tests = regression(Path(suite).resolve() if suite else root)
    print(
        "records",
        len(seen),
        sum(x["trials"] for x in physical.values()),
        "steps",
        sum(x["steps"] for x in pairs.values()),
        tests,
    )
    dump(
        target,
        dict(
            sha=revision(), cmd=sys.argv, physical=physical, parity=pairs, tests=tests
        ),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
