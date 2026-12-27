"""Run the roll planner in both solvers. Only initial conditions and stimuli cross runtimes."""

import csv, hashlib, random, subprocess, sys
from collections import Counter, defaultdict
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation
from finger_plan import test
from trial import ROOT, revision, dump


def run(dest, split):
    base, n = {
        "dev": (120000, 10),
        "confirm": (121000, 100),
        "retry": (121000, 100),
        "guard": (126000, 100),
    }[split]
    path = Path(dest).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("external")
    path.mkdir(exist_ok=False)
    inputs, out = path / "stimuli.csv", path / "frames.csv"
    policies = ("manual", "hint", "plan")
    if split in ("retry", "guard"):
        policies += ("guard",)
    specs = [
        (k, mode)
        for k in range(base, base + n)
        for mode in (policies[-2:] if len(policies) == 4 else policies)
    ]
    with inputs.open("w", newline="") as f:
        w = csv.writer(f)
        for i, (seed, mode) in enumerate(specs):
            rng = random.Random(seed + 8190)
            initial, rate = rng.uniform(-46, -24), rng.uniform(0.6, 1.12)
            for k in range(94):
                w.writerow(
                    [
                        i,
                        k,
                        policies.index(mode),
                        initial,
                        rate if 15 <= k < 45 else 0,
                        rng.gauss(0, 0.8),
                        int(seed % 2 == 1 and 46 <= k < 53),
                    ]
                )
    subprocess.run(
        [
            sys.executable,
            "-B",
            Path(__file__).with_name("core_check.py"),
            "fingers",
            inputs,
            out,
        ],
        check=True,
    )
    groups = defaultdict(list)
    with out.open() as f:
        for line in csv.reader(f):
            groups[int(line[0])].append(line)
    if set(groups) != set(range(len(specs))):
        raise ValueError("missing cases")
    rows = []
    bad = []
    outcomes = Counter()
    choices = Counter()
    peak = np.zeros(4)
    for i, (seed, mode) in enumerate(specs):
        trace = []
        r = test(seed, mode, seed % 2 == 1, trace)
        outcomes[mode] += int(r["ok"])
        choices.update(r["actions"])
        a = groups[i]
        first = None
        for k, (v, line) in enumerate(zip(trace, a)):
            if int(line[1]) != k:
                raise ValueError("order")
            y = np.asarray(line[7:], float)
            if len(y) != 23 or not np.isfinite(y).all():
                raise ValueError("bad frame")
            z = v["state"]
            d = max(abs(y[12] - z["slip_mm"]), 1000 * np.linalg.norm(y[:3] - z["p"]))
            angle = np.degrees(
                Rotation.from_matrix(z["R"].T @ y[3:12].reshape(3, 3).T).magnitude()
            )
            err = np.array(
                [
                    d,
                    angle,
                    abs(y[14] - z["force_residual"]),
                    np.max(abs(y[15:20] - np.r_[v["wrist"], v["applied_deg"]])),
                ]
            )
            peak = np.maximum(peak, err)
            if first is None and (
                line[2:6] != [v["hint"], z["phase"], z["owner"] or "", z["reason"]]
                or y[13] != len(z["contacts"])
                or bool(y[22]) != v["support"]
                or np.any(err > [1, 1, 1e-4, 1e-6])
                or y[20] > 50 + 1e-10
                or y[21] > 2
            ):
                first = [
                    k,
                    err,
                    line[2:6],
                    [v["hint"], z["phase"], z["owner"] or "", z["reason"]],
                ]
        if first is None and (
            len(a) != len(trace)
            or bool(int(a[-1][6])) != r["ok"]
            or abs(y[20] - r["aid"]) > 1e-6
            or abs(y[21] - r["peak"]) > 1e-6
        ):
            first = ["end", len(a), len(trace), a[-1][6], r["ok"]]
        if first is not None:
            bad.append([i, seed, mode, first])
        rows.append(
            dict(seed=seed, mode=mode, loss=bool(seed % 2), mismatch=first, **r)
        )
    summary = dict(
        sha=revision(),
        cmd=sys.argv,
        inputs=hashlib.sha256(inputs.read_bytes()).hexdigest(),
        cases=len(specs),
        steps=sum(map(len, groups.values())),
        failed=len(bad),
        first=bad[:1],
        success=outcomes,
        actions=choices,
        peak=peak,
    )
    dump(path / "parity.json", dict(summary=summary, cases=rows))
    print(summary)
    if bad:
        raise ValueError("controller mismatch")


if __name__ == "__main__":
    run(*sys.argv[1:])
