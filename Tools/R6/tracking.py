"""26 point palm-local contact adapter. Geometric proxy forces only, 50 Hz."""

from pathlib import Path
import sys
import numpy as np
from dexterity import Palm, Pad, TIPS, NAMES
from trial import Trial, finite

DT = 0.02
R = 0.012
PROBES = (
    [(n, t - 1, "pad", 0.009) for n, t in zip(NAMES, TIPS)]
    + [(n, t, "tip", 0.007) for n, t in zip(NAMES, TIPS)]
    + [("palm", 1, "palm", 0.024)]
)


class Tracker:
    def __init__(self, side):
        if side not in ("L", "R"):
            raise ValueError("side")
        self.palm = Palm(side=side)
        self.previous = None
        self.active = set()
        self.deep = 0

    def update(self, k, joints, basis, center, mask=(1 << 26) - 1):
        p = self.palm
        if p.stop:
            return {}
        if (
            mask != (1 << 26) - 1
            or np.shape(joints) != (26, 3)
            or np.shape(basis) != (3, 3)
            or np.shape(center) != (3,)
            or not finite([joints, basis, center])
            or abs(np.linalg.det(basis) - 1) > 1e-4
            or not np.allclose(basis.T @ basis, np.eye(3), atol=1e-5)
        ):
            p.abort("tracking")
            self.previous = None
            return {}
        local = (joints - joints[1]) @ basis
        obj = (center - joints[1]) @ basis
        rel = local - obj
        graph = {}
        pads = {}
        for name, idx, zone, radius in PROBES:
            delta = rel[idx]
            d = np.linalg.norm(delta)
            pen = radius + R - d
            if pen < 0:
                continue
            normal = -delta / max(d, 1e-12)
            speed = 0.0
            if self.previous is not None:
                a = self.previous[idx]
                # Signed contact travel around the local z axis, independent of wrist spin.
                speed = (
                    R
                    * np.arctan2(a[0] * delta[1] - a[1] * delta[0], a[:2] @ delta[:2])
                    / DT
                )
                if name != "thumb":
                    speed = -speed
            proxy = 1300 * pen
            graph[idx] = dict(
                name=name,
                zone=zone,
                normal=normal,
                penetration_m=pen,
                relative_m_s=speed,
                normal_proxy=proxy,
            )
            if name != "palm" and (name not in pads or pads[name].force < proxy):
                pads[name] = Pad(proxy, speed, zone)
        departed = sorted(self.active - set(graph))
        self.active = set(graph)
        self.previous = rel
        peak = max((v["penetration_m"] for v in graph.values()), default=0.0)
        self.deep = self.deep + 1 if peak > 0.003 else 0
        if self.deep >= 3:
            p.abort("sustained_penetration")
        elif 1 in graph:
            p.abort("palm_support")
        elif "thumb" in pads and not any(
            v["normal"] @ graph[5 if pads["thumb"].zone == "tip" else 4]["normal"]
            < -0.5
            for v in graph.values()
            if v["name"] != "thumb"
        ):
            p.abort("not_opposed")
        else:
            p.step(k, pads)
        return dict(
            **{**p.state(), "palm_support": 1 in graph},
            local_m=obj,
            contact_map=graph,
            departed=departed,
            peak_m=peak,
            deep_ms=self.deep * 20,
        )


def rot(deg):
    c, s = np.cos(np.deg2rad(deg)), np.sin(np.deg2rad(deg))
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])


def fixture(k, side, case):
    sign = 1 if side == "R" else -1
    j = np.zeros((26, 3))
    j[0] = [0, -0.055, 0]
    obj = np.array([0, 0.064, 0.045])
    if case == "support" and k >= 6:
        obj = np.array([0, 0.031, 0])
    for finger, (start, tip) in enumerate(zip([2, 6, 11, 16, 21], TIPS)):
        x = sign * (finger - 2) * 0.019
        j[start : tip + 1] = np.linspace(
            [x, 0.01, 0], [x, 0.095, -0.01], tip - start + 1
        )
    a = 0 if case == "wrist" else 3 * k * sign
    along = rot(a)[:, 0] * sign
    depth = 0.004 if case == "deep" and k >= 6 else 0.001
    j[4] = obj - along * (0.021 - depth)
    j[5] = obj - along * 0.021 + [0, 0, 0.018]
    j[10] = obj + along * (0.019 - depth)
    j[9] = obj + along * 0.028
    b = rot(2 * k)
    t = np.array([0.001 * k, 0.8, 0.19])
    return (
        j @ b.T + t,
        b,
        obj @ b.T + t,
        0 if case == "loss" and k == 6 else (1 << 26) - 1,
    )


def demo(side="R", case="normal"):
    tracker = Tracker(side)
    tr = Trial("D", "key-01", condition=case, side=side, source="synthetic-26")
    for k in range(21):
        state = tracker.update(k, *fixture(k, side, case))
        p = tracker.palm
        tr.log(
            20 * k,
            state,
            "STOP" if p.stop else "contact",
            p.stop,
            action=list(p.graph),
            outcome=("success" if p.score() else "failed") if k == 20 else "running",
        )
        if p.stop:
            break
    return tr


if __name__ == "__main__":
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    for side in ("L", "R"):
        for c in ("normal", "wrist", "loss", "support", "deep"):
            tr = demo(side, c)
            tr.save(out / (side + "-" + c + ".jsonl"))
            row = tr.frames[-1]
            print(
                side,
                c,
                row["outcome"],
                row["reason"],
                row["state"].get("relative"),
                row["state"].get("deep_ms"),
            )
