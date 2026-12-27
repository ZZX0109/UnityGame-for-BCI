"""Full local pose servo and fixture parity, without copying reference trajectory outputs."""

import csv, sys, hashlib, subprocess
from pathlib import Path
from collections import defaultdict, Counter
import numpy as np
from scipy.spatial.transform import Rotation
from socket6 import scene, run
from trial import ROOT, revision, dump

POLICIES = ("manual", "hint", "bounded")
FAULTS = (
    "",
    "occlusion",
    "profile",
    "unloaded",
    "camout",
    "reverse",
    "friction",
    "tilt",
    "noise",
)
KEYS = ("hand", "scale", "offset", "grip", "yaw", "tilt", "roll", "noise")


def specs(split):
    start, count = {"dev": (118000, 20), "confirm": (119000, 100)}[split]
    for kind in ("key", "driver"):
        for k in range(start, start + count):
            for f in (FAULTS if k < start + 6 else [""]):
                q = scene(k, kind)
                if f == "tilt":
                    q.update(tilt=10)
                if f == "noise":
                    q.update(noise=0.0004)
                if f == "camout":
                    q.update(offset=0, tilt=0, roll=0)
                for mode in POLICIES:
                    yield k, kind, mode, q, f


def evaluate(path, split):
    folder = Path(path).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external")
    folder.mkdir(exist_ok=False)
    cases = list(specs(split))
    inputs = folder / "inputs.csv"
    with inputs.open("w", newline="") as f:
        writer = csv.writer(f)
        for i, (k, kind, mode, q, fault) in enumerate(cases):
            writer.writerow(
                [
                    i,
                    int(kind == "driver"),
                    POLICIES.index(mode),
                    *[q[x] for x in KEYS],
                    FAULTS.index(fault),
                ]
            )
    out = folder / "steps.csv"
    subprocess.run(
        [
            sys.executable,
            "-B",
            Path(__file__).with_name("core_check.py"),
            "pilot",
            inputs,
            out,
        ],
        check=True,
    )
    by = defaultdict(list)
    with out.open() as f:
        for row in csv.reader(f):
            by[int(row[0])].append(row)
    if set(by) != set(range(len(cases))):
        raise ValueError("missing cases")
    rows = []
    worst = np.zeros(4)
    failures = []
    totals = Counter()
    for i, (seed, kind, mode, q, fault) in enumerate(cases):
        trace = []
        r = run(kind, q, mode, fault, trace, guarded=True)
        cs = by[i]
        first = None
        peak = np.zeros(4)
        for k, (v, line) in enumerate(zip(trace, cs)):
            if int(line[1]) != k:
                raise ValueError("order")
            y = np.array(line[7:], float)
            if len(y) != 29 or not np.isfinite(y).all():
                raise ValueError("invalid frame")
            if fault == "occlusion" and k == 5:
                if (
                    line[5] != "tracking"
                    or any(y[7:13])
                    or not np.array_equal(y[17:], np.asarray(cs[k - 1][24:], float))
                ):
                    raise ValueError("tracking")
                continue
            tip = v["truth"]
            point = np.r_[tip["xy"], tip["depth"]]
            dp = np.linalg.norm(point - y[:3]) * 1000
            da = abs((tip["roll"] - y[4] + 180) % 360 - 180)
            angle = Rotation.from_matrix(
                v["basis"].T @ y[20:29].reshape(3, 3).T
            ).magnitude()
            errors = [
                max(
                    dp,
                    np.linalg.norm(y[17:20] - v["center"]) * 1000,
                    abs(y[6] - v["feed"]) * 1000,
                ),
                max(
                    da,
                    abs(tip["tilt"] - y[3]),
                    abs(y[5] - v["angle"]),
                    np.degrees(angle),
                ),
                np.linalg.norm(y[7:10] - v["cmd"]) * 1000,
                np.degrees(np.linalg.norm(y[10:13] - v["rotation"])),
            ]
            if mode == "hint" and not line[5]:
                errors[2] = max(errors[2], np.linalg.norm(y[15:17] - v["hint"]) * 1000)
            peak = np.maximum(peak, errors)
            if first is None and (
                max(errors) > 1
                or line[2] != v["stage"]
                or line[3] != v["contact"]
                or int(line[4]) != v["retries"]
            ):
                first = [k, v["stage"], v["contact"], line[2], line[3], errors]
        end = cs[-1]
        if first is None and (
            len(trace) != len(cs)
            or bool(int(end[6])) != r["ok"]
            or end[5] != r["reason"]
            or abs(float(end[20]) * 1000 - r["aid"]) > 1
            or abs(float(end[21]) - r["deg"]) > 1
        ):
            first = [
                min(len(trace), len(cs)) - 1,
                r["reason"],
                end[5],
                len(trace),
                len(cs),
            ]
        if first is not None:
            failures.append([i, seed, kind, mode, fault, first])
        if not fault:
            totals[kind + "_" + mode] += int(r["ok"])
        rows.append(
            dict(
                id=i,
                seed=seed,
                kind=kind,
                mode=mode,
                fault=fault,
                **r,
                mismatch=first,
                peakErrors=peak
            )
        )
        worst = np.maximum(worst, peak)
    meta = dict(
        sha=revision(),
        cmd=sys.argv,
        inputs=hashlib.sha256(inputs.read_bytes()).hexdigest(),
        cases=len(rows),
        steps=sum(map(len, by.values())),
        peak=worst,
        post=0,
        failed=len(failures),
        first=failures[:1],
        success=totals,
    )
    dump(folder / "parity.json", dict(summary=meta, cases=rows))
    print(meta, failures[:3])
    if failures:
        raise ValueError("controller mismatch")


if __name__ == "__main__":
    evaluate(*sys.argv[1:])
