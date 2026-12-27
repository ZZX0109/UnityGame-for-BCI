"""Cross-language check of the live simulated shoulder and elbow, at 100 Hz."""

import sys, subprocess, csv
from pathlib import Path
import numpy as np
import coupled
from trial import ROOT, revision, dump
from exo import TARGETS
from body import Profile


def compare(out):
    path = Path(out).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("outside repo")
    path.mkdir(exist_ok=False)
    expected = []
    models = ("none", "fixed", "need", "bounded", "trim", "settle", "fast")
    with (path / "scenarios.csv").open("w") as f:
        writer = csv.writer(f)
        case = 0
        for i in range(71000, 71020):
            s = coupled.scene(i)
            arm = coupled.Plant(Profile.size(s["scale"]))
            target = arm.geometry(np.radians(TARGETS[s["target"]]))[1]
            for j, name in enumerate(models):
                writer.writerow(
                    [
                        j,
                        ["low", "mid", "high"].index(s["target"]),
                        s["strength"],
                        s["scale"],
                        s["offset"],
                        s["tilt"],
                        s["phase"],
                    ]
                )
                trace = []
                coupled.run(s, name, trace=trace)
                for k, r in enumerate(trace):
                    wrist = arm.geometry(r["q"])[1]
                    expected.append(
                        [
                            case,
                            k,
                            *r["q"],
                            *r["aid"],
                            *r["work"],
                            1000 * r["axis"],
                            1000 * np.linalg.norm(wrist - target),
                        ]
                    )
                case += 1
    subprocess.run(
        [
            sys.executable,
            "-B",
            str(Path(__file__).with_name("core_check.py")),
            "reach",
            path / "scenarios.csv",
            path / "cs.csv",
        ],
        check=True,
    )
    measured = np.loadtxt(path / "cs.csv", delimiter=",")
    ref = np.asarray(expected)
    if ref.shape != measured.shape:
        raise ValueError("missing step")
    diff = np.abs(ref - measured)
    bad = np.flatnonzero(
        (
            ~np.isfinite(diff)
            | (diff > np.array([0, 0, 1e-9, 1e-9, 1e-8, 1e-8, 1e-8, 1e-8, 1e-7, 1e-6]))
        ).any(axis=1)
    )
    row = bad[0] if len(bad) else None
    summary = dict(
        sha=revision(),
        cmd=sys.argv,
        seeds=[71000, 71019],
        models=models,
        steps=len(ref),
        cases=case,
        first=(
            None
            if row is None
            else dict(row=row, reference=ref[row], other=measured[row])
        ),
        max_abs=dict(
            zip(
                (
                    "case",
                    "step",
                    "shoulder_rad",
                    "elbow_rad",
                    "shoulder_Nm",
                    "elbow_Nm",
                    "positive_J",
                    "negative_J",
                    "axis_mm",
                    "wrist_mm",
                ),
                diff.max(axis=0),
            )
        ),
    )
    dump(path / "reach.json", summary)
    if row is not None:
        raise ValueError(summary["first"])
    print(summary["max_abs"])


if __name__ == "__main__":
    compare(sys.argv[1])
