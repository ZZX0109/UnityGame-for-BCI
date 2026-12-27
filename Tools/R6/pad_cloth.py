"""Reduced paired jaws at a free cloth edge. XY friction, opposed Z squeeze with bounded centering force."""

from pathlib import Path
import sys
import numpy as np
from soft import norm
from fabric import Surface
from trial import ROOT, revision, dump


class Jaws:
    def __init__(self, point, mu=0.55, load=0.5, feedback=True):
        self.center = np.array(point, dtype=float)
        if (
            self.center.shape != (3,)
            or not np.isfinite(self.center).all()
            or not (0 <= mu <= 1 and 0 <= load <= 2)
        ):
            raise ValueError("pad")
        self.v = np.zeros(3)
        self.mass = 0.04
        self.limit = 2 * mu * load
        self.normal = load
        self.normal_peak = 0.0
        self.feedback = feedback
        self.force = np.zeros(3)
        self.residual = 0.0
        self.contacts = 0
        self.closed = False
        self.peak = 0.0
        self.command = self.center.copy()
        self.stop = False
        self.anchors = {}

    def exchange(self, sheet, w, h):
        # Gravity-compensated carriage, finite servo acceleration. Integrate even if traction is lost.
        drive = 140 * (self.command - self.center) - 4 * self.v
        self.v += drive * min(1, 2 / max(norm(drive), 1e-10)) * h / self.mass
        self.force.fill(0)
        self.contacts = 0
        if not self.closed:
            self.anchors.clear()
        if self.closed:
            d = sheet.x - self.center
            weights = (
                np.maximum(0, 1 - norm(d[:, :2]) / 0.045) ** 2
                * np.maximum(0, 1 - np.abs(d[:, 2]) / 0.006)
                * (w > 0)
            )
            self.contacts = int(np.count_nonzero(weights))
            # Keep a finite tangential contact history only while the same patch overlaps.
            # Limit the shear memory to 2 mm so sliding does not wind up a tether.
            self.anchors = {
                i: self.anchors.get(i, d[i].copy()) for i in np.flatnonzero(weights)
            }
            if self.contacts:
                weights /= sum(weights)
                shear = np.zeros(3)
                for i, anchor in self.anchors.items():
                    e = anchor - d[i]
                    e[2] = 0
                    e *= min(1, 0.002 / max(1.0e-12, norm(e)))
                    self.anchors[i] = d[i] + e
                    shear += weights[i] * e
                relative = self.v - weights @ sheet.v + 0.4 * shear / h
                relative[2] = (
                    self.v[2] - weights @ sheet.v[:, 2] - 0.4 * (weights @ d[:, 2]) / h
                )
                inverse = 1 / self.mass if self.feedback else 0.0
                impulse = relative / (inverse + (weights**2) @ w)
                impulse[:2] *= min(1, self.limit * h / max(norm(impulse[:2]), 1.0e-12))
                impulse[2] = np.clip(impulse[2], -h * self.normal, h * self.normal)
                self.normal_peak = max(self.normal_peak, abs(impulse[2]) / h)
                delta = impulse * (weights * w)[:, None]
                sheet.v += delta
                before = self.v.copy()
                self.v -= inverse * impulse
                self.force = -impulse / h
                if self.feedback:
                    free = w > 0
                    balance = (delta[free] / w[free, None]).sum(axis=0) + self.mass * (
                        self.v - before
                    )
                    self.residual = max(self.residual, float(norm(balance)))
                self.peak = max(self.peak, float(norm(self.force[:2])))
        self.center += self.v * h

    def step(self, sheet, command, closed=True, valid=True):
        if (
            self.stop
            or sheet.stop
            or not valid
            or np.shape(command) != (3,)
            or not np.isfinite(command).all()
            or norm(command - self.command) > 0.05
        ):
            sheet.clear(sheet.stop or "invalid_pad")
        else:
            self.closed = closed
            self.command = np.array(command, dtype=float)
            if sheet.step(contact_step=self.exchange):
                return True
        self.anchors.clear()
        self.stop = True
        self.v.fill(0)
        self.force.fill(0)
        self.closed = False
        self.contacts = 0
        return False


def exercise(mode, case, sub=4, trace=None):
    net = Surface(7, 2, sub)
    start = net.x[0].copy()
    jaw = Jaws(
        start,
        mu=0 if case == "zero" else 0.04 if case == "slick" else 0.55,
        feedback=mode == "coupled",
    )
    peak = 0.0
    for k in range(105):
        t = min(k / 30.0, 1.0)
        pos = start + [0, 0.04 * t * t * (3 - 2 * t), 0]
        ok = jaw.step(net, pos, closed=k < 45, valid=not (case == "loss" and k == 24))
        peak = max(peak, float(net.x[0, 1] - start[1]))
        if trace is not None:
            trace.append(
                dict(
                    step=k,
                    active=jaw.closed,
                    jaw=jaw.center.copy(),
                    edge=net.x[0].copy(),
                    reaction=jaw.force.copy(),
                    contacts=jaw.contacts,
                    stop=net.stop,
                )
            )
        if not ok:
            break
        if k >= 45 and (jaw.contacts or jaw.anchors or jaw.force.any() or net.pins):
            raise ValueError("residual grip")
    if (
        jaw.peak > jaw.limit + 1e-10
        or jaw.residual > 1e-10
        or jaw.normal_peak > jaw.normal + 1.0e-10
    ):
        raise ValueError("force balance")
    return dict(
        case=case,
        mode=mode,
        sub=sub,
        frames=k + 1,
        peak_mm=1000 * peak,
        rest_mm=1000 * (net.x[0, 1] - start[1]),
        tangent_N=jaw.peak,
        normal_peak_N=jaw.normal_peak,
        limit_N=jaw.limit,
        impulse_residual_Ns=jaw.residual if jaw.feedback else None,
        stop=net.stop,
        active=jaw.closed,
        pins=len(net.pins),
        contacts=jaw.contacts,
    )


def run(dest):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external only")
    folder.mkdir(exist_ok=False)
    rows = []
    for case in ("normal", "slick", "zero", "loss"):
        for mode in ("one_way", "coupled"):
            for sub in ((2, 4, 8) if case == "normal" else (4,)):
                trace = []
                r = exercise(mode, case, sub, trace)
                dump(folder / f"{case}-{mode}-{sub}.json", trace)
                rows.append(r)
                print(case, mode, sub, r["peak_mm"], r["rest_mm"], flush=True)
    dump(folder / "cloth.json", dict(sha=revision(), cmd=sys.argv, rows=rows))


if __name__ == "__main__":
    run(sys.argv[1])
