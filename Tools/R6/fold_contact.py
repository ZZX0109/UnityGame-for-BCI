"""Whole-sheet folding using finite-mass grippers, without particle pins."""

import sys, time
from pathlib import Path
import numpy as np
from fabric import Surface
from pad_cloth import Jaws
from trial import ROOT, dump, revision


class FrictionJaw(Jaws):
    """Projected position impulses, accumulated within one XPBD substep only."""

    def exchange(self, sheet, w, h):
        self.force.fill(0)
        drive = 140 * (self.command - self.center) - 4 * self.v
        self.v += (
            drive * min(1.0, 2 / max(1e-12, np.linalg.norm(drive))) * h / self.mass
        )
        d = sheet.x - self.center
        weights = (
            np.maximum(0.0, 1.0 - np.linalg.norm(d[:, :2], axis=1) / 0.045) ** 2
            * np.maximum(0.0, 1.0 - abs(d[:, 2]) / 0.006)
            * (w > 0)
        )
        if not self.closed:
            weights.fill(0.0)
        self.indices = np.flatnonzero(weights)
        self.contacts = len(self.indices)
        retained = {}
        for i in self.indices:
            # Memory belongs to this contact patch; slide after 2 mm of shear.
            e = self.anchors.get(i, d[i]) - d[i]
            e[2] = 0
            retained[i] = d[i] + e * min(1, 0.002 / max(1e-12, np.linalg.norm(e)))
        self.anchors = retained
        self.center += h * self.v
        if self.contacts:
            self.weights = weights[self.indices] / weights.sum()
            self.rest = self.weights @ np.array(list(retained.values()))
            self.rest[2] = 0
            self.inverse = 1.0 / self.mass if self.feedback else 0.0
            self.effective = self.inverse + (self.weights**2) @ w[self.indices]
            self.total = np.zeros(3)

    def project(self, sheet, w, h):
        if not self.contacts:
            return
        I = self.indices
        error = self.weights @ sheet.x[I] - self.center - self.rest
        lam = self.total - error / self.effective
        lam[:2] *= min(1.0, self.limit * h * h / max(1e-14, np.linalg.norm(lam[:2])))
        lam[2] = np.clip(lam[2], -self.normal * h * h, self.normal * h * h)
        delta = lam - self.total
        shift = (self.weights * w[I])[:, None] * delta
        sheet.x[I] += shift
        before = self.v.copy()
        self.center -= self.inverse * delta
        self.v -= self.inverse * delta / h
        self.total = lam
        self.force = -lam / h**2
        self.peak = max(self.peak, float(np.linalg.norm(self.force[:2])))
        self.normal_peak = max(self.normal_peak, float(abs(self.force[2])))
        if self.feedback:
            balance = np.sum(shift / w[I, None], 0) / h + self.mass * (self.v - before)
            self.residual = max(self.residual, float(np.linalg.norm(balance)))


class Pair:
    def __init__(self, sheet, mu, load, feedback, project):
        self.sheet = sheet
        self.corners = [int(sheet.grid[-1, 0, j]) for j in (0, -1)]
        self.projected = project
        cls = FrictionJaw if project else Jaws
        self.jaws = [cls(sheet.x[i], mu, load, feedback) for i in self.corners]

    def project(self, net, w, h):
        for jaw in self.jaws:
            jaw.project(net, w, h)

    def exchange(self, net, w, h):
        for jaw in self.jaws:
            jaw.exchange(net, w, h)

    def step(self, targets, closed, valid):
        if self.sheet.stop:
            return False
        valid = valid and len(targets) == len(closed) == 2
        for jaw, q, hold in zip(self.jaws, targets, closed):
            valid = (
                valid
                and np.shape(q) == (3,)
                and np.isfinite(q).all()
                and np.linalg.norm(q - jaw.command) <= 0.05
            )
            if valid:
                jaw.command = np.array(q)
            jaw.closed = hold
        if self.sheet.step(
            valid=valid,
            contact_step=self.exchange,
            contact_project=self.project if self.projected else None,
        ):
            return True
        for jaw in self.jaws:
            jaw.stop = True
            jaw.closed = False
            jaw.anchors.clear()
            jaw.v.fill(0)
            jaw.force.fill(0)
            jaw.contacts = 0
        return False


def fold(
    case="dual",
    sub=4,
    n=7,
    material=2,
    load=0.5,
    feedback=True,
    trace=None,
    project=True,
    stable_normal=False,
):
    s = Surface(n, material, sub, stable_normal=stable_normal)
    p = Pair(
        s,
        0 if case == "zero" else 0.04 if case == "slick" else 0.55,
        load,
        feedback,
        project,
    )
    peak = 0.0
    miss = [0, 0]
    times = []
    worst = 0
    max_y = 0
    for k in range(160):
        start = time.process_time()
        t = min(1, k / 90)
        goals = [
            np.array(
                [
                    0.1 + 0.1 * np.cos(t * np.pi),
                    0.003
                    + (0.109 if case == "asymmetric" and i else 0.1) * np.sin(t * np.pi)
                    + 0.006 * t,
                    s.base[j, 2],
                ]
            )
            for i, j in enumerate(p.corners)
        ]
        closed = [
            k < 100 and case != "single" and not (case == "lost" and k >= 45),
            k < 100,
        ]
        s.worst = (0.0, [], [])
        p.step(
            goals,
            closed,
            not ((case == "loss" and k == 22) or (case == "late" and k == 99)),
        )
        if s.pins:
            raise ValueError("kinematic support")
        m = s.metrics()
        depth = max(s.worst[0], m["collision"])
        if depth > peak:
            peak = depth
            worst = k
        max_y = max(max_y, float(s.x[p.corners, 1].mean()))
        for i, j in enumerate(p.jaws):
            miss[i] += int(j.closed and not j.contacts)
        times.append(1000 * (time.process_time() - start))
        if trace is not None:
            trace.append(
                dict(
                    k=k,
                    **m,
                    stop=s.stop,
                    worst=s.worst,
                    points=s.x.copy(),
                    jaws=[
                        dict(
                            position=j.center.copy(),
                            normal=j.normal,
                            force=j.force.copy(),
                            closed=j.closed,
                            contacts=j.contacts,
                        )
                        for j in p.jaws
                    ],
                )
            )
        if s.stop:
            break
    cleared = all(
        not j.closed and not j.contacts and not j.anchors and not j.force.any()
        for j in p.jaws
    )
    reasons = [
        (s.stop, "stop"),
        (not cleared, "residual"),
        (peak > 0.003, "penetration"),
        (m["stretch"] > 0.10, "stretch"),
        (m["overlap"] <= 0.5, "coverage"),
    ]
    reason = next((key for fail, key in reasons if fail), "")
    return dict(
        case=case,
        n=n,
        sub=sub,
        material=material,
        load=load,
        feedback=feedback,
        project=project,
        steps=k + 1,
        **m,
        peak=peak,
        worst=worst,
        reason=reason,
        ok=not reason,
        cleared=cleared,
        stop=s.stop,
        max_y=max_y,
        missing=miss,
        residual=max(j.residual for j in p.jaws) if feedback else None,
        shear=max(j.peak for j in p.jaws),
        normal=max(j.normal_peak for j in p.jaws),
        cpu_ms=np.percentile(times, [50, 95]),
        array_bytes=sum(
            v.nbytes for v in vars(s).values() if isinstance(v, np.ndarray)
        ),
    )


def run(dest, load):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external only")
    folder.mkdir(exist_ok=False)
    rows = []
    for case, sub, n, mat in (
        [("dual", i, 7, 2) for i in (2, 4, 8)]
        + [
            (c, 4, 7, 2)
            for c in ["single", "lost", "asymmetric", "loss", "late", "zero", "slick"]
        ]
        + [("dual", 4, n, mat) for n, mat in [(5, 2), (9, 2), (7, 0), (7, 1)]]
    ):
        for feedback, project in [(True, False), (False, True), (True, True)]:
            trace = []
            r = fold(case, sub, n, mat, float(load), feedback, trace, project)
            print(
                case,
                sub,
                n,
                mat,
                feedback,
                project,
                r["ok"],
                r["reason"],
                r["overlap"],
                r["peak"],
                r["missing"],
                flush=True,
            )
            rows.append(r)
            dump(
                folder / f"{case}-{sub}-{n}-{mat}-{int(feedback)}-{int(project)}.json",
                dict(sha=revision(), row=r, trace=trace),
            )
            if not r["cleared"] or (feedback and r["residual"] > 1e-10):
                raise ValueError("imbalance")
    dump(folder / "summary.json", dict(sha=revision(), cmd=sys.argv, rows=rows))


if __name__ == "__main__":
    run(*sys.argv[1:])
