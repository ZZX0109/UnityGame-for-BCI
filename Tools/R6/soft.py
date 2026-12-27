"""Small CPU XPBD nets. Y up. Colliders move particles only."""

from time import perf_counter
import numpy as np
from trial import Trial

MATERIALS = (0.00002, 0.0002, 0.002)
DT = 1 / 60


def norm(x):
    return np.linalg.norm(x, axis=-1)


def unit(x):
    return x / np.maximum(norm(x)[..., None], 1e-10)


class Net:
    def __init__(self, kind="sponge", n=4, material=1, sub=2, iterations=6):
        if (
            n < 3
            or n > 12
            or sub not in (1, 2, 4, 8)
            or kind not in ["sponge", "towel", "page", "rope"]
        ):
            raise ValueError("mesh")
        self.cfg = dict(
            kind=kind, n=n, material=material, sub=sub, iterations=iterations
        )
        self.kind = kind
        self.n = n
        self.sub = sub
        self.iterations = iterations
        self.thick = 0.003
        self.mass = 0.075 if kind == "sponge" else 0.035
        self.pins = {}
        self.stop = ""
        self.contacts = []
        self.cuts = set()
        self.seconds = 0
        self.post = np.array([0.0, 0.0])
        self.radius = 0.036
        shape = {
            "sponge": (n, n, n),
            "towel": (n, 1, n),
            "page": (n, 1, n),
            "rope": (4 * n + 1, 1, 1),
        }[kind]
        ijk = np.indices(shape).reshape(3, -1).T
        self.grid = np.arange(len(ijk)).reshape(shape)
        size = {
            "sponge": [0.09, 0.06, 0.09],
            "towel": [0.20, 0, 0.14],
            "page": [0.16, 0, 0.12],
            "rope": [0.36, 0, 0],
        }[kind]
        self.x = ijk * size / np.maximum(1, np.array(shape) - 1)
        self.x[:, 1] += self.thick
        if kind == "rope":
            self.x[:, 0] -= 0.18
            self.x[:, 2] = -0.04
        self.base = self.x.copy()
        self.v = np.zeros_like(self.x)
        self.w = np.full(len(ijk), len(ijk) / self.mass)
        if kind in ["sponge", "page"]:
            self.w[self.grid[:, 0, :] if kind == "sponge" else self.grid[0, 0, :]] = 0
        # Axial and shear springs include interior and body diagonals. Two-hop distances resist bending.
        i, j = np.triu_indices(len(ijk), 1)
        diff = np.abs(ijk[i] - ijk[j])
        bend = (diff.max(1) == 2) & (diff.sum(1) == 2)
        edges = (diff.max(1) == 1) | bend
        self.a = i[edges]
        self.b = j[edges]
        self.bend = bend[edges]
        self.rest = norm(self.x[self.a] - self.x[self.b])
        self.alpha = MATERIALS[material] * np.where(
            self.bend, 20 if kind == "page" else 100, 1
        )
        self.lam = np.zeros(len(self.a))
        self.degree = np.bincount(np.r_[self.a, self.b])
        self.relax = 1.55 / np.maximum(self.degree[self.a], self.degree[self.b])
        self.prev_depth = 0.0
        self.volume0 = self.volume().sum()

    def volume(self):
        if self.kind != "sponge":
            return np.ones(1)
        x = self.x[self.grid]
        o = x[:-1, :-1, :-1]
        return np.linalg.det(
            np.stack(
                (x[1:, :-1, :-1] - o, x[:-1, 1:, :-1] - o, x[:-1, :-1, 1:] - o), axis=-1
            )
        )

    def grip(self, side, index, point):
        if (
            self.stop
            or index < 0
            or index >= len(self.x)
            or self.w[index] == 0
            or not np.isfinite(point).all()
            or norm(self.x[index] - point) > 0.012
        ):
            return False
        if any(i == index and key != side for key, (i, _) in self.pins.items()):
            return False
        self.pins[side] = (index, np.array(point, dtype=float))
        return True

    def clear(self, reason=""):
        self.pins.clear()
        self.contacts.clear()
        self.lam.fill(0)
        self.v.fill(0)
        self.prev_depth = 0.0
        self.stop = reason

    def cut(self, row):
        if (
            self.kind == "page"
            and row["event"] == "cut"
            and row["valid"]
            and row["state"]["tool"]
        ):
            self.cuts.add(row["object_id"])

    def cylinder(self, w):
        # Project closest point on each entire segment, including endpoint contacts.
        p = self.x[:, [0, 2]] - self.post
        d = np.diff(p, axis=0)
        t = np.clip(
            -np.sum(p[:-1] * d, axis=1) / np.maximum(1e-12, np.sum(d * d, axis=1)), 0, 1
        )
        q = p[:-1] + t[:, None] * d
        depth = np.maximum(0, self.radius + self.thick - norm(q))
        direction = unit(q)
        direction[norm(q) < 1e-9] = [0, -1]
        amount = (depth / np.maximum(w[:-1] * (1 - t) ** 2 + w[1:] * t**2, 1e-10))[
            :, None
        ] * direction
        self.x[:-1, ::2] += amount * ((1 - t) * w[:-1])[:, None]
        self.x[1:, ::2] += amount * (t * w[1:])[:, None]
        return float(max(depth))

    def capsule(self, p0, p1, radius, w):
        p0, p1 = map(np.asarray, (p0, p1))
        d = p1 - p0
        t = np.clip(((self.x - p0) @ d) / max(1e-12, d @ d), 0, 1)
        q = self.x - p0 - t[:, None] * d
        push = np.maximum(0, radius + self.thick - norm(q))
        direction = unit(q)
        direction[norm(q) < 1e-9] = [0, -1, 0]
        self.x += direction * (push * (w > 0))[:, None]
        return float(max(push))

    def step(
        self, targets=None, depth=0.0, center=0.045, valid=True, capsules=(), palm=None,
        *, contact_step=None, contact_project=None
    ):
        if self.stop:
            return False
        targets = targets or {}
        if (
            not valid
            or not np.isfinite([depth, center]).all()
            or not 0 <= depth <= 0.032
            or any(
                not np.isfinite(t).all()
                or s not in self.pins
                or norm(self.pins[s][1] - t) > 0.05
                for s, t in targets.items()
            )
        ):
            self.clear("loss_or_jump")
            return False
        if (
            any(not np.isfinite(np.r_[a, b, r]).all() or r <= 0 for a, b, r in capsules)
            or palm is not None
            and not np.isfinite(palm).all()
        ):
            self.clear("invalid_contact")
            return False
        w = self.w.copy()
        start = perf_counter()
        h = DT / self.sub
        for i, _ in self.pins.values():
            w[i] = 0
        wa, wb = w[self.a], w[self.b]
        a = self.alpha / h**2
        self.pen = 0.0
        self.contacts = []
        for sub in range(1, self.sub + 1):
            prev = self.x.copy()
            self.lam.fill(0)
            self.v[:, 1] -= 9.81 * h
            if contact_step is not None:
                contact_step(self,w,h)
            free = w > 0
            self.x[free] += self.v[free] * h
            for s, (i, p) in self.pins.items():
                self.x[i] = p + (np.asarray(targets.get(s, p)) - p) * sub / self.sub
            for _ in range(self.iterations):
                d = self.x[self.a] - self.x[self.b]
                dl = (
                    self.relax * (-(norm(d) - self.rest) - a * self.lam) / (wa + wb + a)
                )
                self.lam += dl
                dx = unit(d) * dl[:, None]
                np.add.at(self.x, self.a, dx * wa[:, None])
                np.add.at(self.x, self.b, -dx * wb[:, None])
                if self.kind == "sponge" and depth:
                    mask = (np.abs(self.base[:, 0] - center) <= 0.034) & free
                    roof = 0.063 - (
                        self.prev_depth + (depth - self.prev_depth) * sub / self.sub
                    )
                    self.x[mask, 1] = np.minimum(roof, self.x[mask, 1])
                if palm is not None:
                    x, y, z = palm
                    mask = (
                        (np.abs(self.x[:, 0] - x) < 0.04)
                        & (np.abs(self.x[:, 2] - z) < 0.04)
                        & free
                    )
                    self.x[mask, 1] = np.minimum(self.x[mask, 1], y - self.thick)
                if contact_project is not None:
                    contact_project(self,w,h)
                for cap in capsules:
                    self.capsule(*cap, w)
                if self.kind == "rope":
                    self.pen = self.cylinder(w)
                if self.kind == "towel" and hasattr(self, "separate"):
                    self.separate(w)
                self.x[free, 1] = np.maximum(self.thick, self.x[free, 1])
            if hasattr(self, "swept"):
                self.swept(prev, w, h)
                self.x[free, 1] = np.maximum(self.thick, self.x[free, 1])
            if (
                not np.isfinite(self.x).all()
                or np.any(self.volume() <= 0)
                or np.max(np.abs(self.x)) > 3
            ):
                self.x = prev
                self.clear("inversion_or_divergence")
                return False
            self.v = (self.x - prev) / h * np.exp(-9 * h)
            self.v[self.x[:, 1] <= self.thick, ::2] *= 0.65
        for s, t in targets.items():
            self.pins[s] = (self.pins[s][0], np.array(t))
        self.prev_depth = depth
        self.seconds = perf_counter() - start
        self.pen = max(self.pen, float(max(0, self.thick - self.x[:, 1].min())))
        return True

    def state(self):
        g = self.x[self.grid]
        d = norm(self.x[self.a] - self.x[self.b])
        out = dict(
            kind=self.kind,
            particles=self.x.round(6),
            cfg=self.cfg,
            pins=list(self.pins),
            pen=self.pen if hasattr(self, "pen") else 0,
            strain=float(np.max(np.abs(d / self.rest - 1))),
            cuts=len(self.cuts),
        )
        if self.kind == "sponge":
            out.update(
                volume=self.volume().sum() / self.volume0,
                compression=0.063 - g[:, -1, :, 1].min(),
            )
        if self.kind == "towel":
            p = g[:, 0, :, ::2]
            u = p[1:, :-1] - p[:-1, :-1]
            v = p[:-1, 1:] - p[:-1, :-1]
            out["area"] = float(
                np.abs(u[:, :, 0] * v[:, :, 1] - u[:, :, 1] * v[:, :, 0]).sum() / 0.028
            )
            out["overlap"] = float(np.mean(norm(p[0] - p[-1]) < 0.025))
        if self.kind == "page":
            out["turned"] = bool(
                np.all(g[-1, :, :, 0] < -0.06) and np.max(g[-1, :, :, 1]) < 0.012
            )
        if self.kind == "rope":
            out["length_error"] = float(
                abs(norm(np.diff(self.x, axis=0)).sum() / 0.36 - 1)
            )
            out["sweep"] = float(
                np.ptp(np.unwrap(np.arctan2(self.x[:, 2], self.x[:, 0]))) * 180 / np.pi
            )
        return out


def motion(net, i, depth=0.015, fold=False):
    kind = net.kind
    if kind == "sponge":
        return dict(depth=depth * min(1, (i + 1) / 18) if i < 35 else 0.0)
    if i == 0:
        for s, j in [("L", 0), ("R", -1)]:
            k = net.grid[-1, 0, j] if kind == "page" else net.grid[j, 0, 0]
            net.grip(s, int(k), net.x[k])
    if i >= 52:
        net.pins.clear()
        return {}
    t = min(1, i / 48)
    targets = {}
    for s, (k, p) in net.pins.items():
        v = net.base[k].copy()
        if kind == "towel":
            v[1] += 0.065 * np.sin(np.pi * t)
            if fold and s == "R":
                v[0] = 0.2 * (1 - t)
                v[1] += 0.05 * np.sin(np.pi * t)
        if kind == "page":
            v[0] = 0.16 * np.cos(np.pi * t)
            v[1] += 0.16 * np.sin(np.pi * t)
        if kind == "rope":
            v[0] *= 1 - 0.74 * t
            v[2] += 0.155 * t
        targets[s] = v
    return dict(targets=targets)


def simulate(
    kind="sponge",
    fault=False,
    baseline=False,
    n=4,
    material=1,
    sub=2,
    depth=0.015,
    fold=False,
    record=True,
    iterations=6,
):
    net = Net(kind, n, material, 1 if baseline else sub, iterations)
    tr = Trial("C", kind, condition="loss" if fault else "normal")
    series = []
    cost = []
    for i in range(85):
        args = motion(net, i, depth, fold)
        net.step(**args, valid=not (fault and i == 24))
        v = net.state()
        cost.append(net.seconds)
        if record:
            tr.log(
                i * 1000 / 60,
                v,
                "STOP" if net.stop else "solve",
                net.stop,
                action=list(net.pins),
                assist="one-way",
            )
        v.pop("particles")
        series.append(v)
        if net.stop:
            break
    v = series[-1]
    ok = not net.stop and max(a["pen"] for a in series) <= 0.003
    if kind == "sponge":
        ok &= (
            max(a["compression"] for a in series) > 0.005
            and abs(v["compression"]) <= 0.004
        )
    if kind == "towel":
        ok &= v["overlap"] > 0.5 if fold else v["area"] >= 0.7
    if kind == "page":
        ok &= v["turned"]
    if kind == "rope":
        ok &= v["length_error"] <= 0.1 and max(a["sweep"] for a in series) >= 180
    if tr.frames and not net.stop:
        tr.finish("success" if ok else "failed", "material_target")
    return tr, dict(
        **v,
        ok=bool(ok),
        stop=net.stop,
        p95_ms=float(np.percentile(cost, 95) * 1000),
        penetration_s=sum(a["pen"] > 0.003 for a in series) * DT,
        peak=max(a.get("compression", a.get("sweep", 0)) for a in series),
    )


def demo(fault=False, baseline=False, seed=1):
    return simulate(fault=fault, baseline=baseline)[0]
