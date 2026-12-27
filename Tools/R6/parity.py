"""Independent calculations on the same generated input. No recorded human data."""

import csv, math, subprocess, sys
import numpy as np
from pathlib import Path
from emg import Window
from exo import Plant
from rigid import Rigid, pads
from trial import dump, revision


def fixture(path, net=False):
    r = np.random.default_rng(6123)
    with path.open("x") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["r61.local.relu", 48] if net else ["r61.local.8x7"])
        w.writerow(np.arange(24) * 0.0005)
        w.writerow(np.r_[np.ones(16) * 0.05, np.ones(8) * 10])
        weights = r.normal(0, 0.012, (7, 25))
        weights[0, -1] = 3
        weights[1, 0:8] = 0.55
        if net:
            # Signed identity pair reconstructed through ReLU; deliberately not trained.
            w.writerows(np.c_[np.r_[np.eye(24), -np.eye(24)], np.zeros(48)])
            weights = np.c_[weights[:, :24], -weights[:, :24], weights[:, 24]]
        w.writerows(weights)
        w.writerow([0.32, 0.27, 1, 0.54])
        y = 0.0
        for i in range(3401):
            v = 0.05 if 300 <= i < 1300 else 0
            x = r.normal(0, 0.09 if 400 < i < 1620 else 0.011, 8)
            target = math.pi / 9 + min(1, i / 1200)
            w.writerow(
                [
                    i,
                    *x,
                    y,
                    v,
                    int(i < 1600),
                    target,
                    2.55 * (target - math.pi / 9),
                    int(i == 3000),
                ]
            )
            if i % 20 == 0:
                y += 0.02 * v


def independent(path):
    w = Window()
    arm = Plant(mode="need", elbow_only=True)
    b = Rigid()
    last = decision = count = actions = 0
    halt = False
    A = np.zeros(24)
    scores = np.zeros(7)
    output = []
    with path.open() as f:
        header = next(f).strip().split(",")
        vector = lambda: np.fromstring(next(f), sep=",")
        mean = vector()
        scale = vector()
        hidden = (
            np.array([vector() for _ in range(int(header[1]))])
            if header[0] == "r61.local.relu"
            else None
        )
        W = np.array([vector() for _ in range(7)])
        threshold, stay, dwell, close = vector()
        for row in csv.reader(f):
            v = np.array(row, float)
            t = int(v[0])
            if v[14]:
                halt = True
                decision = 0
                b.stop()
                arm.freeze("cancel")
            if not halt:
                feat = w.feed(t, v[1:9])
                actions += 1
                if feat is not None:
                    A = feat
                    features = (A - mean) / scale
                    if hidden is not None:
                        features = np.maximum(hidden @ np.r_[features, 1], 0)
                    scores = W @ np.r_[features, 1]
                    pred = int(np.argmax(scores)) + 1
                    threshold_now = close if pred == 2 else threshold
                    if decision == pred:
                        threshold_now = min(stay, threshold_now)
                    label = (
                        pred
                        if 1 / np.exp(scores - max(scores)).sum() >= threshold_now
                        else 0
                    )
                    count = count + 1 if label and label == last else 1
                    last = label
                    decision = label if count >= (2 if label == 2 else dwell) else 0
                if t % 10 == 0:
                    arm.step(t // 10, [0, v[12]], [0, v[13]])
                if t % 20 == 0:
                    p = pads(
                        [0, b.rest + v[9] + v[10] * 0.02, 0],
                        0,
                        b.r,
                        "key",
                        mode="pinch",
                    )
                    b.step({"R": (p, 1.0)} if v[11] else {}, bool(v[11]), False)
            if t % 10 == 0 or v[14]:
                output.append(
                    np.r_[
                        t,
                        actions,
                        decision,
                        b.p[1] - b.rest,
                        int(b.owner is not None),
                        arm.q[1],
                        arm.aid[1],
                        arm.work[0],
                        A,
                        scores,
                    ]
                )
    return np.array(output)


def run(path, net=False):
    src = path / "synthetic.csv"
    fixture(src, net)
    exe = Path(__file__).with_name("core_check.py")
    subprocess.run(
        [sys.executable, str(exe), str(src), str(path / "net.csv")], check=True
    )
    left = independent(src)
    right = np.loadtxt(path / "net.csv", delimiter=",")
    np.savetxt(path / "python.csv", left, delimiter=",")
    if left.shape != right.shape:
        raise ValueError("record count")
    err = np.abs(left - right)
    tol = np.r_[0, 0, 0, 0.001, 0, np.deg2rad(1), 1e-6, 1e-6, np.repeat(1e-7, 31)]
    bad = np.where(np.any(err > tol, 1))[0]
    first = (
        None
        if not len(bad)
        else dict(ms=left[bad[0], 0], columns=np.flatnonzero(err[bad[0]] > tol))
    )
    report = dict(
        sha=revision(),
        samples=len(left),
        first=first,
        max_mm=err[:, 3].max() * 1000,
        max_deg=np.degrees(err[:, 5].max()),
        max_aid=err[:, 6].max(),
        max_work=err[:, 7].max(),
        max_features=err[:, 8:32].max(),
        max_logits=err[:, 32:].max(),
        accepted=sorted(set(right[:, 2])),
        post_stop=np.ptp(right[right[:, 0] >= 3000, 1]),
    )
    dump(path / "parity.json", report)
    print(report)
    if first or report["post_stop"] or not np.isfinite(err).all():
        raise ValueError("parity")
