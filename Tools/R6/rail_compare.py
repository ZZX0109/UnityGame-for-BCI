"""Compare a real NativeTransfer CSV against a matching SAPIEN confirmation trace."""

import csv, json, sys, math
from pathlib import Path
import numpy as np
from trial import ROOT, dump


def edges(v):
    return np.flatnonzero(np.diff(np.r_[False, v].astype(int)))


def compare(rows, record):
    if len(rows) != 264 or len(record["trace"]) != 264:
        raise ValueError("full run required")
    case = record["case"]
    px = record["trace"]
    if any(t["k"] != i for i, t in enumerate(px)):
        raise ValueError("solver clock")

    def col(key):
        a = np.array([float(r[key]) for r in rows])
        if not np.isfinite(a).all():
            raise ValueError(key)
        return a

    for key, expected in zip(
        ["mass_kg", "mu", "width_m", "dx_m", "dz_m", "compensated"],
        [
            case["mass"],
            case["mu"],
            case["width"],
            case["dx"],
            case["dy"],
            int(case["mode"] == "new"),
        ],
    ):
        if np.max(np.abs(col(key) - expected)) > 1e-7:
            raise ValueError("input mismatch " + key)
    if (
        not np.array_equal(col("tick"), np.arange(264))
        or np.max(np.abs(col("time_s") - (np.arange(264) + 1) / 240)) > 1e-7
    ):
        raise ValueError("Unity clock")

    def matrix(*keys):
        return np.column_stack([col(k) for k in keys])

    errors = {}
    for key, a, b in [
        ("object", matrix("x", "y", "z"), [[r["x"], r["h"], r["y"]] for r in px]),
        ("left", matrix("leftX", "leftY"), [r["left"][:2] for r in px]),
        ("right", matrix("rightX", "rightY"), [r["right"][:2] for r in px]),
    ]:
        errors[key + "_mm"] = 1000 * np.linalg.norm(a - b, axis=1)
    # Swap y and z (reflection). Quaternion vector parts are axial vectors.
    q = matrix("qx", "qy", "qz", "qw")
    ref = np.asarray([r["rotation"] for r in px])[:, [1, 3, 2, 0]] * [-1, -1, -1, 1]
    if not np.isfinite(ref).all() or any(
        np.max(abs(np.linalg.norm(a, axis=1) - 1)) > 1e-4 for a in (q, ref)
    ):
        raise ValueError("rotation")
    errors["angle_deg"] = np.degrees(
        2
        * np.arccos(
            np.clip(
                abs(np.sum(q * ref, axis=1))
                / (np.linalg.norm(q, axis=1) * np.linalg.norm(ref, axis=1)),
                0,
                1,
            )
        )
    )
    if not np.isfinite(list(errors.values())).all():
        raise ValueError("state")
    events = {}
    for i, key in enumerate(("thumb_N", "opposing_N", "table_N", "release")):
        u = edges(col(key) > 0.002 if i < 3 else col(key) >= 0)
        p = edges([r["loads"][i] > 0.002 if i < 3 else r["release"] >= 0 for r in px])
        events[key] = dict(
            unity=u, physx=p, match=len(u) == len(p) and bool(np.all(abs(u - p) <= 1))
        )
    passed = col("passed")
    status = (
        not np.any(passed[:-1])
        and passed[-1] == case["passed"]
        and rows[-1]["abort"] == case["reason"]
    )
    failed = np.flatnonzero(np.max(list(errors.values()), axis=0) > 1.0)
    limits = bool(
        np.max(abs(matrix("Lx_N", "Rx_N"))) <= 9.60001
        and np.max(abs(matrix("Ly_N", "Ry_N"))) <= 40.00001
    )
    return dict(
        seed=case["seed"],
        match=bool(
            status
            and limits
            and not len(failed)
            and all(v["match"] for v in events.values())
        ),
        completed=bool(passed[-1]),
        outcome_agrees=bool(status),
        budget=limits,
        first_pose_mismatch=int(failed[0]) if len(failed) else None,
        max_error={k: float(max(a)) for k, a in errors.items()},
        events=events,
    )


def run(source, ref, out):
    path = Path(out).resolve()
    if path.is_relative_to(ROOT) or path.exists():
        raise ValueError("fresh external report")
    with open(source, encoding="utf-8-sig") as f:
        result = compare(list(csv.DictReader(f)), json.loads(Path(ref).read_text()))
    dump(path, result)
    if not result["match"]:
        raise SystemExit(1)


if __name__ == "__main__":
    run(*sys.argv[1:])
