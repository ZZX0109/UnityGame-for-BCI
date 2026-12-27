"""XPBD contact diagnostics. Sample swept face/edge constraints in spatial bins."""

import itertools, math, random
import numpy as np
from soft import Net, unit, norm, simulate
from fold import Cloth, fold_step
from mechanism import Machine, commands
from trial import dump


class Surface(Cloth):
    def __init__(self, n=7, material=2, sub=4, *, compact=True, stable_normal=False):
        self.stable_normal = stable_normal
        super().__init__(n, material, sub)
        tri = []
        for i, j in itertools.product(range(n - 1), repeat=2):
            a = i * n + j
            tri.extend([(a, a + 1, a + n), (a + 1, a + n + 1, a + n)])
        self.tri = np.array(tri)
        self.edges = np.array(
            sorted(
                set(
                    tuple(sorted((a, b)))
                    for t in tri
                    for a, b in itertools.combinations(t, 2)
                )
            )
        )
        self.worst = (0.0, [], [])
        self.reaction = np.zeros(3)
        self.friction = 0.26
        self.cells = 0.04
        self.near = (
            np.maximum(
                abs(np.arange(n * n)[:, None] // n - np.arange(n * n) // n),
                abs(np.arange(n * n)[:, None] % n - np.arange(n * n) % n),
            )
            <= 1
        )
        self.counts = [0, 0]
        # Small grids allow a precomputed topology mask. Keep spatial hashing for large grids.
        self.pair_masks = []
        if compact and n <= 9:
            verts = np.arange(n * n)[:, None]
            for a, b in ((verts, self.tri), (self.edges, self.edges)):
                ok = np.ones((len(a), len(b)), bool)
                for i in a.T:
                    for j in b.T:
                        ok &= ~self.near[i[:, None], j[None, :]]
                if a is b:
                    ok = np.triu(ok, k=1)
                self.pair_masks.append((a, b, ok))

    def candidates(self, prev):
        if not self.pair_masks:
            return self.broad(prev)
        lo = np.minimum(self.x, prev)
        hi = np.maximum(self.x, prev)
        out = []
        for l, r, topology in self.pair_masks:
            ok = topology.copy()
            low = lo[l].min(1)
            high = hi[l].max(1)
            low2, high2 = (low, high) if l is r else (lo[r].min(1), hi[r].max(1))
            for j in range(3):
                ok &= low[:, None, j] - high2[None, :, j] < 2 * self.thick
                ok &= low2[None, :, j] - high[:, None, j] < 2 * self.thick
            i, k = np.nonzero(ok)
            out.append(np.column_stack((l[i], r[k])))
        return tuple(out)

    def broad(self, prev):
        """Hash overlapping swept AABBs. Exclude shared vertices and one-ring neighbours."""
        lo = np.minimum(self.x, prev)
        hi = np.maximum(self.x, prev)

        def bins(index):
            lookup = {}
            low = np.floor((lo[index].min(1) - self.thick) / self.cells).astype(int)
            high = np.floor((hi[index].max(1) + self.thick) / self.cells).astype(int)
            for i, (a, b) in enumerate(zip(low.tolist(), high.tolist())):
                for cell in itertools.product(*(range(x, y + 1) for x, y in zip(a, b))):
                    lookup.setdefault(cell, []).append(i)
            return lookup

        vb = bins(np.arange(len(lo))[:, None])
        tb = bins(self.tri)
        eb = bins(self.edges)
        vp = set()
        ep = set()
        for k, l in vb.items():
            vp.update(itertools.product(l, tb.get(k, ())))
        for l in eb.values():
            ep.update(itertools.combinations(l, 2))

        def prune(l, r, items):
            if not items:
                return np.empty((0, 4), int)
            i, j = np.array(sorted(items)).T
            a, b = l[i], r[j]
            ok = ~self.near[a[:, :, None], b[:, None, :]].any((1, 2))
            for u, v in [(a, b), (b, a)]:
                ok &= (lo[u].min(1) - hi[v].max(1) < 2 * self.thick).all(1)
            return np.column_stack((a[ok], b[ok]))

        return prune(np.arange(len(lo))[:, None], self.tri, vp), prune(
            self.edges, self.edges, ep
        )

    def resolve(self, old, w, ids, edge=False):
        if not len(ids):
            return
        dot = lambda x, y: (x * y).sum(1)
        a, b, c, d = self.x[ids].transpose(1, 0, 2)
        u, v = (b - a, d - c) if edge else (c - b, d - b)
        origin = c - a if edge else a - b
        uu, vv, uv = dot(u, u), dot(v, v), dot(u, v)
        det = uu * vv - uv**2
        den = np.maximum(det, 1e-15)
        s = (dot(origin, u) * vv - dot(origin, v) * uv) / den
        t = (dot(origin, v) * uu - dot(origin, u) * uv) / den
        if edge:
            s = np.clip(s, 0, 1)
            t = np.clip(-t, 0, 1)
            weights = np.stack([1 - s, s, t - 1, -t], axis=1)
            valid = np.ones(len(s), bool)
        else:
            weights = np.stack([np.ones_like(s), s + t - 1, -s, -t], axis=1)
            valid = (s >= 0) & (t >= 0) & (s + t <= 1) & (det > 1e-15)
        rel = lambda x: np.einsum("ij,ijk->ik", weights, x[ids])
        now = rel(self.x)
        before = rel(old)
        delta = now - before
        time = np.clip(-dot(before, delta) / np.maximum(1e-14, dot(delta, delta)), 0, 1)
        near = before + time[:, None] * delta
        normal = unit(now)
        crossed = dot(before, now) < 0
        if self.stable_normal:
            # At exact coplanarity the sign of a round-off residual is not a side.
            # Choose the last resolved side first, then the oriented primitive.
            crossed |= norm(now) < 1e-10
        normal[crossed] = unit(before[crossed])
        if self.stable_normal:
            coincident = crossed & (norm(before) < 1e-10)
            if coincident.any():
                normal[coincident] = unit(np.cross(u[coincident], v[coincident]))
        depth = 2 * self.thick - dot(now, normal)
        use = valid & (norm(near) < 2 * self.thick) & (depth > 0)
        if not use.any():
            return
        where = np.argmax(np.where(use, depth, -1))
        if depth[where] > self.worst[0]:
            self.worst = (
                float(depth[where]),
                ids[where].tolist(),
                self.x[ids[where, 0]].tolist(),
            )
        self.counts[int(edge)] += int(use.sum())
        vel = delta - normal * dot(normal, delta)[:, None]
        dx = (
            normal * depth[:, None]
            - unit(vel) * np.minimum(norm(vel), self.friction * depth)[:, None]
        )
        scale = (
            weights * w[ids] / np.maximum(1e-10, (weights**2 * w[ids]).sum(1))[:, None]
        )
        np.add.at(self.x, ids[use], 0.42 * scale[use, :, None] * dx[use, None, :])

    def swept(self, old, w, h):
        vt, ee = self.candidates(old)
        self.resolve(old, w, vt)
        self.resolve(old, w, ee, True)

    def pad(self, center, velocity, mass, h, active=True):
        """Finite pad impulse exchange. No permanent bindings."""
        self.reaction[:] = 0
        if not active or self.stop:
            return velocity
        if mass <= 0 or h <= 0:
            raise ValueError("pad")
        d = self.x - center
        r = norm(d)
        weights = np.maximum(0.045 - r, 0) ** 2 * (self.w > 0)
        if sum(weights) == 0:
            return velocity
        weights /= sum(weights)
        diff = velocity - weights @ self.v
        impulse = diff / (1 / mass + (self.w * weights**2).sum())
        self.v += impulse * (weights * self.w)[:, None]
        self.reaction = -impulse / h
        return velocity - impulse / mass


def towel(case="dual", n=7, sub=4, material=2, trace=None, *, compact=True):
    c = Surface(n, material, sub, compact=compact)
    peak = 0
    elapsed = []
    for k in range(160):
        if k == 45 and case == "lost":
            c.pins.pop("L", None)
        if k == 121 and case == "relift":
            j = int(c.grid[-1, 0, -1])
            c.grip("R", j, c.x[j])
        c.worst = (0.0, [], [])
        if case == "relift" and 121 <= k < 140 and "R" in c.pins:
            c.step({"R": c.pins["R"][1] + [0, 0.002, 0]})
        else:
            fold_step(
                c,
                k,
                single=case == "single",
                asym=0.009 if case == "asymmetric" else 0,
                valid=not (case == "loss" and k == 22),
            )
        metrics = c.metrics()
        peak = max(peak, c.worst[0], metrics["collision"])
        elapsed.append(c.seconds)
        if trace is not None:
            trace.append(dict(k=k, **metrics, worst=c.worst, pins=list(c.pins)))
        if c.stop:
            break
    ok = (
        not c.stop
        and not c.pins
        and metrics["overlap"] > 0.5
        and metrics["stretch"] <= 0.1
        and peak <= 0.003
    )
    return dict(
        ok=bool(ok),
        case=case,
        n=n,
        material=material,
        sub=sub,
        peak=peak,
        contacts=c.counts,
        ms95=np.percentile(elapsed, 95) * 1000,
        **metrics,
        reason="" if ok else c.stop or "fold_unstable"
    )


def rim(offset, mode="deform", fault="", trace=None):
    """Compliant eyelet proxy, not a garment/button solver."""
    from cloth_hole import inside, pass_button

    if not np.isfinite(offset):
        return dict(ok=False, reason="invalid_offset", cut=0, steps=0, aid=0)
    if mode not in ("deform", "proxy", "cloth"):
        raise ValueError(mode)
    m = Machine("scissors")
    for k, q in enumerate(commands("scissors")):
        if fault == "back":
            q["edge"] = "back"
        m.step(k, **q)
    if len(m.cuts) != 1:
        return dict(ok=False, reason="back_or_miss", cut=0, steps=k + 1, aid=0)
    if mode == "cloth":
        return pass_button(offset, fault, trace)
    a = np.arange(24) * np.pi / 12
    radial = np.column_stack([np.sin(a), np.cos(a)])
    rest = 0.013 * radial
    x = rest.copy()
    v = np.zeros_like(x)
    peak = 0
    crossed = 0
    prev = 0
    reason = ""
    h = 0.005
    for k, z in enumerate(np.linspace(-0.03, 0.03, 49)):
        if fault == "support" and k == 12 or fault == "late_loss" and k == 48:
            reason = "support_lost"
            break
        if fault == "reverse":
            z = -z
        if fault == "partial":
            z = min(z, 0.004)
        d = x - [offset, 0]
        r = np.sqrt(norm(d) ** 2 + z * z)
        gap = np.maximum(0, 0.010 - r)
        if mode == "deform":
            force = (
                400 * (rest - x)
                + 80 * (np.roll(x, 1, 0) + np.roll(x, -1, 0) - 2 * x)
                + 750 * unit(d) * gap[:, None]
            )
            v = 0.72 * v + force * h / 0.05
            x += v * h
        pen = float(gap.max())
        peak = max(peak, pen)
        if prev < 0 <= z:
            crossed = 1
            if not inside(x, [offset, 0]):
                reason = "outside_aperture"
        if prev > 0 >= z:
            crossed = -1
        prev = z
        if trace is not None:
            trace.append(dict(k=k, z=z, penetration=pen, radial=norm(x)))
    if not reason and crossed == 1 and z < 0.01:
        reason = "incomplete"
    ok = not reason and crossed == 1 and peak <= 0.003
    return dict(
        ok=bool(ok),
        reason="" if ok else reason or ("reverse" if crossed < 0 else "rim_collision"),
        cut=len(m.cuts),
        peak=peak,
        direction=crossed,
        steps=k + 1,
        aid=0,
    )
