"""Identical synthetic joint feeds into independent Python and C# dynamics."""

import csv, hashlib, sys, subprocess
from pathlib import Path
import numpy as np
from rigid import Rigid, pads, setup
from trial import ROOT, dump, revision


def ramp(x):
    return min(max(x, 0.0), 1.0)


def exercise(stream, seed, case):
    s = setup(seed)
    kind = ["key", "cup", "box"][case % 3]
    r = 0.024 if kind == "key" else s["r"]
    m = 0.074 if kind == "key" else s["mass"]
    side = s["side"]
    mu = [0.52, 0.18, 0.04][(case // 3) % 3]
    reserve = bool(case % 2)
    mode = ["pinch", "wrap", "tripod"][(case // 9 + case) % 3]
    fault = [
        "none",
        "cancel",
        "loss",
        "push",
        "deep",
        "missing",
        "offset",
        "turn",
        "long",
    ][case % 9 if case < 9 else (case // 3 + case) % 9]
    if case < 9:
        fault = "none"
    offset = (s["dx"], 0, s["dz"]) if fault == "offset" else (0, 0, 0)
    sim = Rigid(kind, m, r, mu, side, offset, 0, reserve)
    history = []
    events = []
    previous = None
    for k in range(500 if fault == "long" else 98):
        lift = ramp((k - 12) / 24) - ramp((k - 58) / 24)
        travel = ramp((k - 36) / 22)
        ang = 30 * travel if fault == "turn" else 0
        center = np.array([0.035 * travel, sim.rest + 0.064 * lift, 0.012 * travel])
        grip = k < 86
        squeeze = (0.004 if fault == "deep" and k >= 18 else 0.002) if grip else -0.01
        points = pads(center, ang, r, kind, side, mode, squeeze)
        if fault == "missing" and k >= 32:
            points[4, 2] -= 0.1
        confidence = 0.4 if fault == "loss" and 33 <= k < 38 else 1.0
        push = [0.65, 0, 0.25] if fault == "push" and k == 40 else [0.0, 0.0, 0.0]
        cancel = fault == "cancel" and k == 29
        adaptive = case % 5 != 0
        stream.writerow(
            [
                case,
                k,
                case % 3,
                m,
                r,
                mu,
                int(side == "L"),
                offset[0],
                offset[2],
                0,
                int(reserve),
                confidence,
                int(grip),
                int(adaptive),
                *push,
                int(cancel),
                *points.ravel(),
            ]
        )
        sim.step({side: (points, confidence)}, grip, adaptive, push, cancel)
        state = [sim.phase, sim.owner or "", sim.reason]
        if previous != state:
            events.append([k, *state])
        previous = state
        nodes = []
        for c in sim.graph:
            name, zone = c["source"].split(":")[1:]
            from tracking import PROBES

            idx = next(i for nm, i, z, _ in PROBES if nm == name and zone == z)
            nodes.extend([idx, *c.get("force", np.zeros(3)), c["gap"], c["age"]])
        values = [
            len(sim.graph),
            sim.steps,
            int(sim.support),
            sim.slip,
            sim.residual,
            sim.margin,
            *sim.p,
            *sim.R.T.ravel(),
            *sim.v,
            *sim.w,
            *nodes,
        ]
        history.append((state, np.array(values)))
    return (
        dict(
            case=case,
            seed=seed,
            kind=kind,
            mode=mode,
            mu=mu,
            mass=m,
            fault=fault,
            side=side,
            reserve=reserve,
            events=events,
        ),
        history,
    )


def run(dest, split):
    path = Path(dest).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("external")
    path.mkdir(exist_ok=False)
    inputs = path / "inputs.csv"
    with inputs.open("w") as f:
        start, n = {"dev": (99000, 20), "confirm": (99100, 108)}[split]
        cases = [exercise(csv.writer(f), start + i, i) for i in range(n)]
    subprocess.run(
        [
            sys.executable,
            "-B",
            Path(__file__).with_name("core_check.py"),
            "body",
            inputs,
            path / "steps.csv",
        ],
        check=True,
    )
    rows = []
    total = 0
    with (path / "steps.csv").open() as f:
        it = csv.reader(f)
        for data, expected in cases:
            peak = np.zeros(7)
            first = None
            stopped = None
            post = 0
            mismatches = 0
            for k, (state, v) in enumerate(expected):
                line = next(it)
                assert [int(float(x)) for x in line[:2]] == [data["case"], k]
                u = np.asarray(line[5:], float)
                if not np.isfinite(u).all():
                    raise ValueError("nonfinite C#")
                if stopped is not None:
                    post += int(u[1] != stopped)
                if line[2] == "abort":
                    stopped = u[1]
                d = abs(u[:24] - v[:24])
                bad = state != line[2:5] or any(d[:3] > 0)
                node = 0.0
                if u.shape == v.shape and len(u) > 24:
                    diff = np.abs(u[24:] - v[24:]).reshape(-1, 6)
                    bad |= bool(np.any(diff[:, 0]) or np.any(diff[:, 5] > 1e-9))
                    node = float(diff[:, 1:5].max())
                angle = np.degrees(
                    2 * np.arcsin(min(1, np.linalg.norm(d[9:18]) / (2 * np.sqrt(2))))
                )
                errors = [
                    np.linalg.norm(d[6:9]) * 1000,
                    angle,
                    d[3] * 1000,
                    *d[4:6],
                    node,
                    np.linalg.norm(d[18:24]),
                ]
                peak = np.maximum(peak, errors)
                if bad or errors[0] > 1 or angle > 1 or max(errors[2:]) > 1e-4 or post:
                    mismatches += 1
                    if not first:
                        first = dict(
                            k=k,
                            python=state,
                            cs=line[2:5],
                            errors=errors,
                            contacts=[int(v[0]), int(u[0])],
                        )
                total += 1
            rows.append(
                dict(
                    data,
                    peak=peak.tolist(),
                    steps=len(expected),
                    post=post,
                    first=first,
                    divergent=mismatches,
                )
            )
        if next(it, None) != None:
            raise ValueError("extra rows")
    summary = dict(
        sha=revision(),
        args=sys.argv,
        input_sha256=hashlib.sha256(inputs.read_bytes()).hexdigest(),
        names=[
            "position_mm",
            "angle_deg",
            "slip_mm",
            "residual_N",
            "margin_N",
            "node_force_N_or_gap_m",
            "velocity_spin",
        ],
        peak=np.max([q["peak"] for q in rows], 0).tolist(),
        steps=total,
        post=sum(q["post"] for q in rows),
        failed=sum(q["first"] != None for q in rows),
    )
    print(summary)
    dump(path / "parity.json", dict(summary=summary, cases=rows))
    if summary["failed"]:
        raise SystemExit(1)


if __name__ == "__main__":
    run(*sys.argv[1:])
