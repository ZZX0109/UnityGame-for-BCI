"""Audit paired input identity and outcome counts before publishing the second follow-up."""

import sys, json, hashlib, random
from collections import Counter
from pathlib import Path
from trial import dump, revision


def read(file):
    return json.loads(file.read_text())


def require(valid, where):
    if not valid:
        raise ValueError(str(where))


def audit(root):
    out = {}
    seen = set()
    for name, start in [
        ("guard", 94000),
        ("light", 95000),
        ("carry", 103000),
        ("brake", 104000),
        ("edge", 108000),
        ("traction", 110000),
    ]:
        d = root / name
        full = name in ("carry", "brake", "edge", "traction")
        main = read(d / ("carriage.json" if full else "guard.json"))
        seeds = main["seeds"]
        if name == "light":
            require(len(seeds) == len(set(seeds)) == 60, name)
        else:
            require(seeds == list(range(start, start + 300)), name)
        require(len(list(d.glob("[0-9]*.json"))) == len(seeds), name)
        groups = {"slick": []} if name == "light" else {"reduced": [], "slick": []}
        for k in seeds:
            block = read(d / f"{k}.json")
            rng = random.Random(51100 + k)
            digest = hashlib.sha256(
                json.dumps([k % 2] + [rng.random() for _ in range(5)]).encode()
            ).hexdigest()
            require(
                block["seed"] == k
                and block["sha"] == main["sha"]
                and block["input_hash"] == digest
                and digest not in seen,
                (name, k),
            )
            seen.add(digest)
            expected = {(m, c) for m in ("pinch", "tripod", "wrap") for c in groups}
            for a, b in block["pairs"]:
                cond = b["condition"]
                expected.remove((b["mode"], cond))
                require(
                    k == b["seed"]
                    and all(
                        a[j] == b[j]
                        for j in [
                            "condition",
                            "seed",
                            "mode",
                            "mu",
                            "mass_g",
                            "shape",
                            "width_mm",
                        ]
                    ),
                    (name, k),
                )
                groups[cond].append([a, b])
                for r in [a, b]:
                    if full:
                        complete = (
                            not r["stop"]
                            and not r["drop"]
                            and r["stable"] >= 30
                            and r["supported"] > 0
                            and r["opened"] >= 8
                            and r["release"] >= 0
                            and r["moved_mm"] >= 25
                            and r["landing_mm"] <= 8
                            and max(r["slip_mm"], r["lag_mm"]) <= 8
                        )
                        require(r["strict"] == complete, (name, k, r))
                    else:
                        require(
                            not r["strict"]
                            or (
                                r["accepted"]
                                and r["max_lag_mm"] <= 8
                                and r["stable_frames"] >= 30
                            ),
                            (name, k),
                        )
            require(not expected, k)
        for cond, data in groups.items():
            for heavy in (False, True):
                sub = [v for v in data if not heavy or v[0]["mass_g"] >= 200]
                if not sub:
                    continue
                group = cond + ("_heavy" if heavy else "")
                result = main["summary"][group]
                row = dict(
                    n=len(sub),
                    sha=main["sha"],
                    ci95_pp=result["ci95_pp"],
                    cells=Counter(
                        "".join(str(int(x["strict"])) for x in pair) for pair in sub
                    ),
                )
                require(len(sub) == result["n"], group)
                for i in (0, 1):
                    rs = [v[i] for v in sub]
                    arm = rs[0]["arm"]
                    q = result[
                        {
                            "Differential": "differential",
                            "LoadGuard": "guard",
                            "Preload": "preload",
                            "Brake": "brake",
                            "EdgeRelief": "relief",
                            "Traction": "traction",
                        }[arm]
                    ]
                    counts = {
                        key: sum(r[key] for r in rs)
                        for key in [
                            "strict",
                            "accepted",
                            "drop",
                            "refuse",
                            "false_hold",
                        ]
                    }
                    require(
                        all(q[k] == v for k, v in counts.items()), (name, group, arm)
                    )
                    row[arm] = dict(
                        **counts,
                        modes={
                            m: sum(r["mode"] == m and r["strict"] for r in rs)
                            for m in ("pinch", "tripod", "wrap")
                        },
                        failure=Counter(
                            r["stop"] or r["outcome"] for r in rs if not r["strict"]
                        ),
                        above_static=sum(
                            r["mass_g"] * 0.00981 > 2 * 9.6 * 0.8 * r["mu"] for r in rs
                        ),
                        max_reaction=max(r["peak_reaction"] for r in rs),
                        reaction_over_12=sum(r["peak_reaction"] > 12 for r in rs),
                        reaction_over_20=sum(r["peak_reaction"] > 20 for r in rs),
                        peak_id=max(
                            ((r["peak_reaction"], r["seed"], r["mode"]) for r in rs)
                        ),
                        relief_active=sum(r.get("edge_relief", 0) > 0 for r in rs),
                        wrap_peak=max(
                            r["peak_reaction"] for r in rs if r["mode"] == "wrap"
                        ),
                    )
                    if full:
                        row[arm]["cpu_ms"] = sum(r["cpu_ms"] for r in rs) / len(rs)
                        failed = [r for r in rs if r["refuse"]]
                        if failed:
                            row[arm]["mean_refusal_slip_mm"] = sum(
                                r["slip_mm"] for r in failed
                            ) / len(failed)
                        early = [r for r in rs if r["stop"] == "traction_shortfall"]
                        require(
                            all(not r["strict"] and 0 < r["abort_tick"] < 96 for r in early),
                            (name, group, arm),
                        )
                        row[arm]["early_vs_success"] = sum(
                            pair[i]["stop"] == "traction_shortfall" and pair[0]["strict"]
                            for pair in sub
                        )
                        wrong = [r for r in rs if r["accepted"] and not r["strict"]]
                        if wrong:
                            row[arm]["worst_accepted"] = max(
                                wrong, key=lambda v: v["slip_mm"]
                            )
                out[name + "_" + group] = row
    for name in ["pages", "pages2", "hole", "hole2"]:
        d = root / name
        q = read(d / "summary.json")
        start = 106000 if name.endswith("2") else 101000
        entries = [read(d / f"{k}.json") for k in range(start, start + 100)]
        require(
            len(list(d.glob("[0-9]*.json"))) == 100
            and len({r["input_hash"] for r in entries}) == 100,
            name,
        )
        require(
            all(
                r["sha"] == q["sha"] and r["seed"] == start + i
                for i, r in enumerate(entries)
            ),
            name,
        )
        cells = Counter("".join(str(int(v["ok"])) for v in r["rows"]) for r in entries)
        require(all(q["cells"][k] == cells[k] for k in q["cells"]), name)
        if "loss" in q:
            require(
                all(v["stop"] and not v["pins"] and not v["ok"] for v in q["loss"]),
                name,
            )
        if "negative" in q:
            require(not any(v["ok"] for v in q["negative"]), name)
        out[name] = dict(
            cells=cells,
            extra_probes=sum(r["rows"][1].get("retries", 0) for r in entries),
        )
    return dict(sha=revision(), cmd=sys.argv, objects=len(seen), audit=out)


if __name__ == "__main__":
    dump(sys.argv[2], audit(Path(sys.argv[1])))
