"""Synthetic socket and annulus checks using only fixture-local inputs."""

import sys, hashlib, csv, subprocess
from pathlib import Path
import numpy as np
from socket6 import Gauge
from cloth_hole import pass_button
from trial import revision, ROOT, dump


def inputs(out):
    rows = []
    for case, (offset, aid) in enumerate(
        (d, a)
        for a in (0, 1)
        for d in [-0.009, -0.004, 0, 0.004, 0.006, 0.009, 0.013, 0.021, 0.03]
    ):
        tr = []
        v = pass_button(offset, trace=tr, responsive=bool(aid), coast=bool(aid))
        peak = strain = 0
        for k, t in enumerate(tr):
            out.writerow([case, k, 0, 1, 1, 1, offset, aid])
            peak = max(peak, t["penetration"])
            strain = max(strain, t["strain"])
            rows.append(
                (
                    [str(case), str(k), str(k + 1), v["reason"] if k == 48 else ""],
                    [t["shift"], strain, peak, *t["lip"].ravel()],
                )
            )
    for case, dx in enumerate(
        [0, 0.0025, 0.00495, 0.00505, 0.0075, 0.01, 0.09, 0, 0, 0, 0, 0], 18
    ):
        m = Gauge("key")
        for k in range(44):
            roll = min(60, max(0, min(k - 7, 31 - k) * 5))
            depth = min(0.021, -0.006 + k * 0.004, 0.021 - (k - 33) * 0.004)
            if case == 26 and k == 17:
                roll += 30
            if case == 28 and k == 17:
                depth = -0.004
            tilt = 9 if case == 25 else 2
            profile = case != 27
            contact = not (case == 29 and k == 14)
            out.writerow(
                [
                    case,
                    k,
                    1,
                    dx,
                    0,
                    depth,
                    np.radians(tilt),
                    roll,
                    int(profile),
                    int(contact),
                ]
            )
            sensor = m.sense(
                k,
                dict(xy=np.array([dx, 0]), depth=depth, tilt=tilt, roll=roll),
                profile=profile,
                contact=contact,
            )
            rows.append(
                (
                    [str(case), str(k), sensor, str(int(m.passed()))],
                    [m.angle, m.peak, m.intrusion],
                )
            )
    return rows


def run(dest):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external")
    folder.mkdir(exist_ok=False)
    path = folder / "commands.csv"
    with path.open("w") as f:
        ref = inputs(csv.writer(f))
    output = folder / "cs.csv"
    subprocess.run(
        [
            sys.executable,
            "-B",
            Path(__file__).with_name("core_check.py"),
            "fixture3",
            path,
            output,
        ],
        check=True,
    )
    first = None
    events = 0
    peak = np.zeros(3)
    with output.open() as f:
        for (expected, y), line in zip(ref, csv.reader(f), strict=True):
            a = np.abs(np.asarray(line[4:], float) - np.array(y))
            if not np.isfinite(a).all():
                raise ValueError("nonfinite")
            if len(a) == 3:
                err = [max(a[1:]) * 1e3, a[0], 0]
            else:
                err = [
                    max(
                        a[0], a[2], np.max(np.linalg.norm(a[3:].reshape(-1, 3), axis=1))
                    )
                    * 1000,
                    0,
                    a[1],
                ]
            peak = np.maximum(peak, err)
            if expected != line[:4] or max(err[:2]) > 1 or err[2] > 1e-5:
                events += 1
                if not first:
                    first = dict(expected=expected, cs=line[:4], error=err)
    result = dict(
        sha=revision(),
        cmd=sys.argv,
        input_sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
        steps=len(ref),
        disagreement=events,
        first=first,
        max_mm_deg_strain=peak.tolist(),
    )
    print(result)
    dump(folder / "parity.json", result)
    if events:
        raise SystemExit(1)


if __name__ == "__main__":
    run(sys.argv[1])
