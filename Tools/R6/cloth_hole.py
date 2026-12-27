"""Reduced deformable annulus, metres. Fixed outer boundary, frictionless spherical button."""

import numpy as np
from soft import norm, unit


def inside(polygon, point):
    d = np.asarray(polygon)[:, :2] - np.asarray(point)[:2]
    nxt = np.roll(d, -1, axis=0)
    cross = d[:, 0] * nxt[:, 1] - d[:, 1] * nxt[:, 0]
    above = d[:, 1] > 0
    # Half-open ray crossing handles vertices on the ray.
    return bool(
        np.count_nonzero(
            (above != np.roll(above, -1)) & ((cross > 0) == (nxt[:, 1] > d[:, 1]))
        )
        % 2
    )


class Annulus:
    def __init__(self):
        n = 24
        self.n = n
        angle = np.arange(n) * 2 * np.pi / n
        radii = np.linspace(0.013, 0.037, 5)
        dirs = np.column_stack([np.cos(angle), np.sin(angle), np.zeros(n)])
        self.x = np.vstack([dirs * r for r in radii])
        self.v = np.zeros_like(self.x)
        self.w = np.full(n * 5, 1 / 0.0002)
        self.w[-n:] = 0.0
        links = []
        for row in range(5):
            for i in range(n):
                idx = row * n + i
                if row < 4:
                    links.append((idx, row * n + (i + 1) % n, 0.00018))
                    for side in (-1, 0, 1):
                        links.append((idx, (row + 1) * n + (i + side) % n, 0.00024))
                if row < 3:
                    links.append((idx, idx + 2 * n, 0.0006))
        self.a, self.b = np.asarray(links, dtype=int)[:, :2].T
        self.rest = norm(self.x[self.a] - self.x[self.b])
        self.dt = 0.005
        self.alpha = np.asarray(links)[:, 2] / self.dt**2
        self.degree = np.bincount(np.r_[self.a, self.b], minlength=len(self.x))
        self.inv = 1 / (self.w[self.a] + self.w[self.b] + self.alpha)
        self.relax = 1.6 / np.maximum(self.degree[self.a], self.degree[self.b])

    def advance(self, center):
        prev = self.x.copy()
        self.x += self.dt * self.v
        multiplier = np.zeros(len(self.a))
        for _ in range(8):
            d = self.x[self.a] - self.x[self.b]
            dl = (
                -(norm(d) - self.rest + self.alpha * multiplier) * self.inv * self.relax
            )
            multiplier += dl
            shift = unit(d) * dl[:, None]
            np.add.at(self.x, self.a, self.w[self.a, None] * shift)
            np.add.at(self.x, self.b, -self.w[self.b, None] * shift)
            sep = self.x - center
            self.x += (
                unit(sep) * (np.maximum(0, 0.010 - norm(sep)) * (self.w > 0))[:, None]
            )
        self.v = 0.84 * (self.x - prev) / self.dt
        # Include closest points between nodes; a vertex-only clearance can miss the lip.
        a = self.x[self.a] - center
        e = self.x[self.b] - self.x[self.a]
        t = np.clip(-(a * e).sum(1) / np.maximum(1.0e-12, (e * e).sum(1)), 0, 1)
        penetration = max(0.0, 0.010 - np.min(norm(a + t[:, None] * e)))
        strain = max(abs(norm(e) / self.rest - 1))
        return penetration, strain


def pass_button(offset, fault="", trace=None, *, responsive=False, coast=False):
    patch = Annulus()
    peak = stretch = 0.0
    last_inc = 0.0
    shift = 0.0
    travel = 0.0
    direction = 0
    before = None
    reason = ""
    for k, z in enumerate(np.linspace(-0.03, 0.03, 49)):
        if fault == "reverse":
            z = -z
        if fault == "partial":
            z = min(z, 0.004)
        if fault == "support" and k == 12:
            reason = "support_lost"
            break
        if fault == "late_loss" and k == 48:
            reason = "support_lost"
            break
        if responsive and k and -0.010 <= z <= 0.0:
            # Only a local measurement of the previous inner lip under compression.
            # The radial pressure imbalance pushes the carriage away from the loaded side.
            dist = norm(lip - center)
            touch = dist <= 0.010001
            if touch.any():
                signal = np.mean((center[0] - lip[touch, 0]) / 0.01)
                inc = np.clip(signal * 0.0016, -0.001, 0.001)
                last_inc = inc
            else:
                # A 5 ms half-speed decay bridges a single substep without rim contact.
                inc = 0.5 * last_inc if coast else 0.0
                last_inc = 0.0
            new = float(np.clip(shift + inc, -0.006, 0.006))
            travel += abs(new - shift)
            shift = new
        center = np.array([offset + shift, 0, z])
        pressure, strain = patch.advance(center)
        peak = max(pressure, peak)
        stretch = max(strain, stretch)
        lip = patch.x[: patch.n]
        gap = z - lip[:, 2].mean()
        if before is not None and (before < 0 <= gap or before > 0 >= gap):
            direction = 1 if before < 0 else -1
            if not inside(lip, center):
                reason = "outside_aperture"
        before = gap
        if trace is not None:
            trace.append(
                dict(
                    k=k,
                    z=z,
                    shift=shift,
                    lip=lip.copy(),
                    gap=gap,
                    penetration=pressure,
                    strain=strain,
                )
            )
    if not reason:
        if direction < 0:
            reason = "reverse"
        elif not direction or z - lip[:, 2].max() < 0.010:
            reason = "incomplete"
        elif peak > 0.003:
            reason = "rim_collision"
        elif stretch > 0.10:
            reason = "strain"
    return dict(
        ok=not reason,
        reason=reason,
        cut=1,
        steps=k + 1,
        peak=peak,
        max_strain=stretch,
        direction=direction,
        aid=travel,
    )
