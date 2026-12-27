"""Independent contact, timing, command and motion audit of the PhysX traces."""

import json, sys, math
from collections import Counter
from pathlib import Path
import numpy as np
from trial import ROOT, dump


def audit_case(case, trace):
    if len(trace) != 264 or [s["k"] for s in trace] != list(range(264)):
        raise ValueError("clock")
    loads = np.array([s["loads"] for s in trace])
    forces = np.array([s["forces"] for s in trace])
    pos = np.array([[s[k] for k in ("x", "y", "h")] for s in trace])
    pads = np.array([[s["left"], s["right"]] for s in trace])
    if (
        any(not np.isfinite(x).all() for x in (loads, forces, pos, pads))
        or loads.min() < 0
    ):
        raise ValueError("sensor")
    if np.max(abs(forces[:, ::2])) > 9.6 or np.max(abs(forces[:, 1::2])) > 40:
        raise ValueError("motor")
    both = np.all(loads[:, :2] > 0.002, axis=1)
    support = loads[:, 2] > 0.002
    up = (pos[:, 2] > 0.09) & ~support
    raised = [i for i, s in enumerate(trace) if s["lift"] > 0 and both[i]]
    r = case["release"]
    if any(s["release"] != (r if i >= r else -1) for i, s in enumerate(trace)):
        raise ValueError("release latch")
    if r >= 0 and (r < 3 or not support[r - 3 : r].all()):
        raise ValueError("release support")
    relative = pos.copy()
    relative[:, [0, 2]] -= pads[:, :, :2].mean(axis=1)
    slip = 0.0
    if raised and (r < 0 or r > raised[0]):
        segment = relative[raised[0] : (r if r >= 0 else None)]
        slip = np.linalg.norm(segment - segment[0], axis=1).max()
    landing = math.hypot(pos[-1, 0] - pos[95, 0] - 0.032, pos[-1, 1] - pos[95, 1])
    result = dict(
        stable=np.sum((both & up)[118:150]),
        supported=np.sum((both & support)[211:218]),
        opened=np.sum(
            support[254:]
            & (loads[254:, :2].max(1) <= 0.002)
            & (abs(pos[254:, 2] - 0.04) < 0.002)
        ),
        moved_mm=1000 * (pos[149, 0] - pos[95, 0]),
        landing_mm=1000 * landing,
        lag_mm=1000 * max(0, 0.104 - pos[118:150, 2].min()),
        pad_slip_mm=slip * 1000,
        drop=int(np.any(support[:150] & np.maximum.accumulate(up[:150]))),
    )
    for k, v in result.items():
        if abs(v - case[k]) > 1e-6:
            raise ValueError((case["seed"], k, v, case[k]))
    passed = bool(
        not case["reason"]
        and raised
        and r >= 0
        and up.any()
        and not result["drop"]
        and result["stable"] >= 30
        and result["moved_mm"] >= 25
        and result["supported"] > 0
        and result["opened"] >= 8
        and max(
            result["pad_slip_mm"],
            case["slip_mm"],
            result["lag_mm"],
            result["landing_mm"],
        )
        <= 8
        and not case["pad_table"]
    )
    if passed != case["passed"]:
        raise ValueError("score")


def run(src, out):
    folder, path = Path(src), Path(out).resolve()
    if path.is_relative_to(ROOT) or path.exists():
        raise ValueError("new external output")
    data = json.loads((folder / "summary.json").read_text())
    records = {}
    for row in data["rows"]:
        k, mu, mode = row["seed"], row["mu"], row["mode"]
        record = json.loads((folder / f"{k}-{mu}-{mode}.json").read_text())
        if row != record["case"] or (k, mu, mode) in records:
            raise ValueError("identity")
        audit_case(row, record["trace"])
        records[k, mu, mode] = row
    if len(set(data["seeds"])) * 6 != len(records):
        raise ValueError("count")
    results = {}
    for mu in (0.55, 0.18, 0.04):
        pairs = [[records[k, mu, m] for m in ("pd", "new")] for k in data["seeds"]]
        if any(
            any(a[k] != b[k] for k in ("dx", "dy", "mass", "width")) for a, b in pairs
        ):
            raise ValueError("mismatched geometry")
        for heavy in (False, True):
            subset = [(a, b) for a, b in pairs if not heavy or a["mass"] >= 0.2]
            if not subset:
                continue
            after = [b for a, b in subset]
            gains = np.array([b["passed"] - a["passed"] for a, b in subset])
            ci = np.random.default_rng(611).choice(gains, (5000, len(gains))).mean(1)
            results[str(mu) + ("_heavy" if heavy else "")] = dict(
                n=len(subset),
                cells=Counter(str(a["passed"]) + str(b["passed"]) for a, b in subset),
                passed=[sum(r["passed"] for r in seq) for seq in zip(*subset)],
                ci95_pp=np.percentile(100 * ci, [2.5, 97.5]),
                drop=sum(b["drop"] for b in after),
                peak_N=max(b["peak_N"] for b in after),
                penetration_mm=max(b["penetration_mm"] for b in after),
                worst=max(
                    (max(b["slip_mm"], b["pad_slip_mm"]), b["seed"]) for b in after
                ),
                failure=Counter(
                    b["reason"] or "score" for b in after if not b["passed"]
                ),
            )
    dump(
        path,
        dict(
            sha=data["sha"],
            version=data["version"],
            cases=len(records),
            steps=len(records) * 264,
            results=results,
        ),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
