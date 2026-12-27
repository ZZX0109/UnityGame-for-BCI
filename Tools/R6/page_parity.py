"""Rerun both 4x4 sheet solvers on identical inputs and compare all 32 particles."""

import csv
import hashlib
import random
import subprocess
import sys
from pathlib import Path

import numpy as np

from pages import turn
from trial import ROOT, dump, revision


def run(dest):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external directory required")
    folder.mkdir(exist_ok=False)
    path = folder / "inputs.csv"
    with path.open("w", newline="") as f:
        writer = csv.writer(f)
        for seed in range(106000, 106100):
            rng = random.Random(seed + 203)
            args = [rng.uniform(a, b) for a, b in (
                (-.012, .012), (-.006, .006), (.002, .010), (.001, .004), (.1, .55)
            )]
            for retry in [0, 1]:
                writer.writerow([seed, *args, retry, -1])
            if seed == 106010:
                for loss in (0, 46, 84):
                    writer.writerow([seed, *args, 1, loss])
    output = folder / "points.csv"
    subprocess.run([sys.executable, "-B", Path(__file__).with_name("core_check.py"),
                    "pages", path, output], check=True)
    commands = np.loadtxt(path, delimiter=",")
    data = np.loadtxt(output, delimiter=",")
    if data.shape != (203 * 85, 107) or not np.isfinite(data).all():
        raise ValueError("missing or nonfinite")
    rows = []
    for i, (seed, *values) in enumerate(commands):
        retry, loss = map(int, values[5:])
        trace = []
        result = turn(int(seed + 203), sweep=True, retry=bool(retry), loss=loss,
                      inputs=values[:5], material_contact=True, trace=trace)
        peak = depth = post = 0
        first = None
        for k, row in enumerate(data[85*i:85*(i+1)]):
            status, points = trace[min(k, len(trace) - 1)]
            delta = np.linalg.norm(row[11:].reshape(32, 3) - points, axis=1)
            err = float(delta.max()) * 1000
            peak = max(peak, err)
            depth = max(depth, abs(float(row[10]) - status[-1]) * 1000)
            if (err > 1 or depth > 1 or list(row[:10]) != [seed, k, *status[:-1]]) and first is None:
                first = dict(step=k, point=int(delta.argmax()), mm=err,
                             actual=row[2:11].tolist(), expected=status)
            if loss >= 0 and k >= loss and (row[2] != loss or row[6] or not row[3]):
                post += 1
        rows.append(dict(seed=int(seed), retry=retry, loss=loss, peak_mm=peak,
                         depth_error_mm=depth, first=first, post=post, **result))
    failed = [r for r in rows if r["first"] is not None or r["post"]]
    summary = dict(sha=revision(), cmd=sys.argv,
                   digest=hashlib.sha256(path.read_bytes()).hexdigest(),
                   steps=len(data), post=sum(r["post"] for r in rows),
                   failed=len(failed), peak_mm=max(r["peak_mm"] for r in rows),
                   depth_mm=max(r["depth_error_mm"] for r in rows),
                   success=[sum(r["ok"] for r in rows if r["retry"] == k) for k in (0, 1)])
    print(summary)
    dump(folder / "parity.json", dict(summary=summary, cases=rows))
    if failed or summary["success"] != [90, 100]:
        raise ValueError(failed[:1] or summary)


if __name__ == "__main__":
    run(sys.argv[1])
