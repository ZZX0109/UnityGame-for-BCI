"""Cross-solver check of all nodes, commanded time, actual contacts and jaw forces."""

import csv, hashlib, subprocess, sys
from pathlib import Path
import numpy as np
from fold_contact import fold
from trial import ROOT, revision, dump


def run(dest, n=7):
    if n not in (5, 7, 9):
        raise ValueError("grid")
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external")
    folder.mkdir(exist_ok=False)
    specs = (
        [("dual", i, 2) for i in (2, 4, 8)]
        + [
            (name, 4, 2)
            for name in (
                "zero",
                "slick",
                "loss",
                "late",
                "single",
                "lost",
                "asymmetric",
            )
        ]
        + [("dual", 4, i) for i in (0, 1)]
    )
    inputs = folder / "commands.csv"
    with inputs.open("w") as f:
        out = csv.writer(f)
        for i, (name, sub, mat) in enumerate(specs):
            for k in range(160):
                valid = not (name == "loss" and k == 22 or name == "late" and k == 99)
                left = k < 100 and name != "single" and not (name == "lost" and k >= 45)
                out.writerow(
                    [
                        i,
                        k,
                        sub,
                        min(1.0, k / 90),
                        int(left),
                        int(k < 100),
                        mat,
                        0 if name == "zero" else 0.04 if name == "slick" else 0.55,
                        int(valid),
                        0.009 if name == "asymmetric" else 0,
                        *([n] if n != 7 else []),
                    ]
                )
    path = folder / "points.csv"
    subprocess.run(
        [
            sys.executable,
            "-B",
            Path(__file__).with_name("core_check.py"),
            "fold",
            inputs,
            path,
        ],
        check=True,
    )
    x = np.loadtxt(path, delimiter=",")
    if not np.isfinite(x).all() or x.shape != (len(specs) * 160, 23 + 3 * n * n):
        raise ValueError("lost/nonfinite")
    rows = []
    for i, (name, sub, mat) in enumerate(specs):
        trace = []
        r = fold(name, sub, n=n, material=mat, trace=trace, stable_normal=True)
        first = None
        peak = force = 0.0
        post = events = 0
        within = 0
        for k, u in enumerate(x[160 * i : 160 * (i + 1)]):
            t = trace[min(k, len(trace) - 1)]
            stopped = bool(t["stop"])
            if tuple(u[:2]) != (i, k):
                raise ValueError("order")
            if k >= len(trace) and u[2] != len(trace) - 1:
                post += 1
            mismatch = bool(u[3]) != stopped or u[2] != (
                len(trace) - 1 if stopped else k + 1
            )
            p = (
                np.max(np.linalg.norm(u[23:].reshape(n * n, 3) - t["points"], axis=1))
                * 1000
            )
            df = 0.0
            for j, jaw in enumerate(t["jaws"]):
                q = u[7 + j * 8 : 15 + j * 8]
                mismatch |= bool(q[0]) != jaw["closed"] or q[1] != jaw["contacts"]
                p = max(p, np.linalg.norm(q[2:5] - jaw["position"]) * 1000)
                df = max(df, np.linalg.norm(q[5:] - jaw["force"]))
            if mismatch:
                events += 1
            if first is None and (p > 1 or mismatch or post):
                first = dict(k=k, mm=p, event=bool(mismatch))
            peak = max(p, peak)
            force = max(force, df)
            if p <= 1:
                within += 1
        c = x[160 * i : 160 * (i + 1)]
        ok = bool(
            c[-1, 3] == 0
            and c[-1, 7] == c[-1, 15] == 0
            and c[:, 4].max() <= 0.003
            and c[-1, 5] <= 0.1
            and c[-1, 6] > 0.5
        )
        row = dict(
            name=name,
            sub=sub,
            mat=mat,
            mm=peak,
            force_N=force,
            post=post,
            event_steps=events,
            first=first,
            within=within,
            python_ok=r["ok"],
            cs_ok=ok,
            cs_peak=c[:, 4].max(),
            py_peak=r["peak"],
        )
        print(name, sub, mat, peak, events, post, r["ok"], ok, flush=True)
        rows.append(row)
    dump(
        folder / "parity.json",
        dict(
            sha=revision(),
            cmd=sys.argv,
            rows=rows,
            grid=n,
            stable_normal=True,
            steps=len(x),
            sha256=hashlib.sha256(inputs.read_bytes()).hexdigest(),
        ),
    )
    if any(v["first"] or v["python_ok"] != v["cs_ok"] or v["post"] for v in rows):
        raise SystemExit(1)


if __name__ == "__main__":
    run(sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 7)
