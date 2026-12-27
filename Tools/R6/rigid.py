"""3-D soft fingertip nodes. Local key bow, cylindrical cup, box. SI, +Y up."""

import math, random
import numpy as np
from scipy.spatial.transform import Rotation
from tracking import PROBES
from trial import finite

DT = 0.02
G = np.array([0.0, -9.81, 0.0])


def skew(p):
    a, b, c = p
    return np.array([[0, -c, b], [c, 0, -a], [-b, a, 0]])


def norm(x):
    return float(np.sqrt(x @ x))


def clamp(x, limit):
    return x * min(1, limit / max(1e-12, norm(x)))


def rot(deg):
    return Rotation.from_euler("z", deg, degrees=True).as_matrix()


def setup(seed):
    rng = random.Random(51100 + seed)
    r = rng.uniform(0.039, 0.078) / 2
    m = rng.uniform(0.05, 0.26)
    rng.uniform(0.45, 0.9)
    return dict(
        kind="box" if seed % 2 else "cup",
        mass=m,
        r=r,
        dx=rng.uniform(-0.004, 0.004),
        dz=rng.uniform(-0.004, 0.004),
        mode=["wrap", "pinch", "tripod"][seed % 3],
        side="LR"[seed // 3 % 2],
    )


def surface(q, kind, r, h):
    if kind == "box":
        size = np.array([r, h, 0.041])
        diff = abs(q) - size
        n = q - np.clip(q, -size, size)
        d = norm(n)
        if d > 0:
            return d, n / d
        i = diff.argmax()
        n[i] = math.copysign(1, q[i])
        return diff[i], n
    i = 1 if kind == "cup" else 2
    v = q.copy()
    v[i] = 0
    length = norm(v)
    v /= max(length, 1e-10)
    a = length - r
    b = abs(q[i]) - h
    if b > 0 and a > 0:
        n = v * a
        n[i] = math.copysign(b, q[i])
        return norm(n), n / norm(n)
    if b > a:
        v[:] = 0
        v[i] = math.copysign(1, q[i])
        return b, v
    return a, v


def wrench(graph):
    return np.vstack(
        [
            np.tile(np.eye(3), len(graph)),
            np.hstack([skew(c["arm"]) for c in graph]) / 0.035,
        ]
    )


def distribute(graph, requested, mu, limit, *, preload=0.85):
    """Least norm increment from balanced preload, projected onto truncated cones.
    Moment rows scaled to equivalent N at 35 mm. No force outside this projection."""
    M = wrench(graph)
    N = np.array([c["normal"] for c in graph])
    caps = np.array([min(limit, c["cap"]) for c in graph])
    share = np.array(
        [
            1.0 if ":thumb:" in q["source"] else 1.0 / max(1, len(graph) - 1)
            for q in graph
        ]
    )
    if not 0 <= preload <= 1:
        raise ValueError("preload")
    prior = (N * (caps * share)[:, None] * preload).ravel()
    goal = np.r_[requested[:3], requested[3:] / 0.035]
    # Damp to handle unobservable rotation about two collinear contacts
    inverse = M.T @ np.linalg.inv(M @ M.T + np.eye(6) * 1e-7)
    f = prior
    for _ in range(6):
        trial = (f + inverse @ (goal - M @ f)).reshape(-1, 3)
        fn = np.sum(trial * N, 1)
        tangent = trial - N * fn[:, None]
        mag = np.linalg.norm(tangent, axis=1)
        fn = np.minimum(
            caps, np.maximum(0, np.maximum(fn, (fn + mu * mag) / (1 + mu**2)))
        )
        ft = np.minimum(mag, mu * fn)
        f = (N * fn[:, None] + tangent * (ft / np.maximum(mag, 1e-14))[:, None]).ravel()
        if norm(M @ f - goal) < 1e-5:
            break
    return f.reshape(-1, 3), norm(M @ f - goal), float(min(mu * fn - ft))


def reserve_forces(graph, requested, mu, limit):
    """Only spend the remaining compressive budget for a measured force deficit.
    No object-position correction, friction boost or contact count change.
    """
    first = distribute(graph, requested, mu, limit)
    if first[1] <= 1e-5:
        return first
    other = distribute(graph, requested, mu, limit, preload=1.0)
    return other if other[1] < first[1] - 1e-7 else first


def probes(graph, m, mu, limit):
    base = np.r_[-G * m, np.zeros(3)]
    out = {}
    for name, v in [("load", np.zeros(6))] + [
        (axis + str(i), s * np.eye(6)[i] * (0.2 if i < 3 else 0.005))
        for i in range(6)
        for s, axis in [(1, "+"), (-1, "-")]
    ]:
        out[name] = (
            distribute(graph, base + v, mu, limit)[1] if graph else norm(base + v)
        )
    return out


def pads(center, angle, r, kind, side="R", mode="tripod", squeeze=0.002):
    """Prescribed synthetic pad positions. Unused joints are outside the workspace."""
    p = np.tile(np.array(center, float) + [0, 0, -0.16], (26, 1))
    a = 1 if side == "R" else -1
    for i, s, z in [
        (4, -a, 0),
        (9, a, 0 if mode == "pinch" else -0.008),
        (14, a, 0.008),
        (19, a, 0),
    ]:
        if (i == 14 and mode == "pinch") or (i == 19 and mode != "wrap"):
            continue
        x = math.sqrt(r * r - z * z) if kind == "cup" else r
        p[i] = center + rot(angle) @ np.array([s * (x + 0.009 - squeeze), 0, z])
    return p


class Rigid:
    def __init__(
        self,
        kind="key",
        mass=0.074,
        r=0.024,
        mu=0.52,
        side="R",
        offset=(0, 0, 0),
        angle=0,
        reserve=False,
    ):
        if (
            not finite([mass, r, mu, offset, angle])
            or mass <= 0
            or r < 0.01
            or mu < 0
            or side not in ("L", "R")
        ):
            raise ValueError("invalid body")
        self.id = kind + "-1"
        self.kind = kind
        self.reserve = reserve
        self.r = r
        self.h = 0.04 if kind in ("cup", "box") else 0.015
        self.rest = self.h if kind in ("cup", "box") else r
        self.p = np.array([0, self.rest, 0]) + offset
        self.v = np.zeros(3)
        self.w = np.zeros(3)
        self.R = rot(angle)
        self.m = mass
        self.mu = mu
        self.side = side
        self.inertia = mass * np.diag(
            [(0.5 * r * r + self.h**2 / 3), (0.5 * r * r + self.h**2 / 3), r * r * 0.5]
            if kind == "key"
            else [0.001, 0.00065, 0.001]
        )
        self.age = {}
        self.prev = {}
        self.slip = 0.0
        self.bad = 0
        self.good = 0
        self.deep = 0
        self.phase = "approach"
        self.owner = None
        self.graph = []
        self.support = True
        self.extra = 0
        self.reason = ""
        self.steps = 0

    @property
    def angle(self):
        return math.degrees(math.atan2(self.R[1, 0], self.R[0, 0]))

    def stop(self, why="cancel"):
        self.reason = why
        self.phase = "abort"
        self.owner = None
        self.extra = 0
        self.graph = []
        self.prev = {}

    def contacts(self, frames):
        result = []
        ages = {}
        for side, (j, confidence) in frames.items():
            if (
                side not in ("L", "R")
                or np.shape(j) != (26, 3)
                or not np.isfinite(j).all()
                or not 0 <= confidence <= 1
            ):
                raise ValueError("tracking")
            for name, i, zone, r in PROBES:
                # Contact impulse at start of [t,t+dt]; endpoint supplies the velocity.
                start = self.prev.get(side, j)[i]
                if norm(j[i] - start) > 0.015:
                    start = j[i]
                p = start - self.p
                d, n = surface(self.R.T @ p, self.kind, self.r, self.h)
                if d - r > 1e-8:
                    continue
                local = self.R.T @ p - d * n
                normal = -self.R @ n
                arm = self.R @ local
                velocity = (j[i] - start) / DT
                relative = velocity - self.v + skew(arm) @ self.w
                key = (side, i)
                ages[key] = self.age.get(key, 0) + DT
                result.append(
                    dict(
                        source=side + ":" + name + ":" + zone,
                        local=local,
                        arm=arm,
                        normal=normal,
                        velocity=velocity,
                        tangent=relative - normal * (normal @ relative),
                        gap=d - r,
                        age=ages[key],
                        confidence=confidence,
                        cap=min(9.6, max(0, 5000 * (r - d))) * confidence,
                    )
                )
        self.age = ages
        self.prev = {s: np.array(j, copy=True) for s, (j, _) in frames.items()}
        return result

    def step(
        self,
        frames,
        intent=True,
        adapt=True,
        disturb=(0, 0, 0),
        cancel=False,
        transfer=None,
    ):
        if self.phase == "abort":
            return
        if cancel or not finite(disturb):
            return self.stop("cancel" if cancel else "invalid")
        try:
            self.graph = self.contacts(frames)
        except (TypeError, ValueError):
            return self.stop("tracking")
        self.steps += 1
        self.deep = self.deep + 1 if any(c["gap"] < -0.003 for c in self.graph) else 0
        if self.deep >= 3:
            return self.stop("sustained_penetration")

        def trusted(side):
            g = [
                q
                for q in self.graph
                if q["source"][0] == side and q["confidence"] >= 0.7 and q["cap"] > 0.02
            ]
            return (
                g
                if any(
                    ":thumb:" in a["source"]
                    and any(a["normal"] @ b["normal"] < -0.6 for b in g)
                    for a in g
                )
                else []
            )

        if transfer and intent and trusted(transfer):
            self.side = transfer
        g = trusted(self.side) if intent else []
        self.extra = min(4.8, self.extra + 0.8) if adapt and g else 0.0
        self.limit = 4.8 + self.extra
        self.margin = 0
        self.residual = self.m * 9.81
        self.speed = 0
        F = G * self.m + np.array(disturb)
        T = np.zeros(3)
        I = self.R @ self.inertia @ self.R.T
        old = self.owner
        if g:
            # Fit velocity field, no position or target pose feedback.
            M = wrench(g)
            v = np.array([q["velocity"] for q in g]).ravel()
            twist = np.linalg.lstsq(M.T, v, rcond=1e-6)[0]
            dv = clamp(twist[:3] - self.v, 0.22)
            dw = clamp(twist[3:] / 0.035 - self.w, 3.0)
            # Gravity feedforward, disturbances are unknown to the controller.
            target = np.r_[self.m * (dv / DT - G), I @ dw / DT]
            allocate = reserve_forces if self.reserve and adapt else distribute
            f, self.residual, self.margin = allocate(g, target, self.mu, self.limit)
            vec = M @ f.ravel()
            F += vec[:3]
            T += vec[3:] * 0.035
            for q, force in zip(g, f):
                q["force"] = force
        self.v += DT * F / self.m
        self.p += DT * self.v
        self.w += DT * np.linalg.solve(I, T - skew(self.w) @ I @ self.w)
        self.R = Rotation.from_rotvec(self.w * DT).as_matrix() @ self.R
        if not finite([self.p, self.w, self.v, self.R]):
            return self.stop("nonfinite")
        self.support = self.p[1] <= self.rest + 0.00001
        if self.support and self.v[1] <= 0:
            self.p[1] = max(self.rest, self.p[1])
            self.v[1] = 0
            self.v[[0, 2]] *= 0.55
            self.w *= 0.55
        if g:
            self.speed = max(
                norm(q["velocity"] - self.v + skew(q["arm"]) @ self.w) for q in g
            )
            self.slip += self.speed * DT
        poor = not g or self.speed > 0.045 or self.residual > 0.08 or self.slip > 0.008
        stable = (
            g and self.speed < 0.025 and self.residual < 0.03 and self.margin >= -1e-8
        )
        self.bad = self.bad + DT if poor else 0
        self.good = self.good + DT if stable else 0
        if not intent:
            self.phase = "release" if self.support else "drop"
            self.owner = None
        elif not g:
            self.phase = (
                "drop" if not self.support else "contact" if self.graph else "approach"
            )
            self.owner = None
        elif self.bad >= 0.04 or self.residual > 0.08:
            self.phase = "slip"
            self.owner = None
        elif self.good >= 0.06:
            self.phase = "regrasp" if self.phase in ("slip", "drop") else "hold"
            self.owner = self.side
        else:
            self.phase = "contact" if not old else "hold"

    def snapshot(self):
        return dict(
            id=self.id,
            p=self.p.copy(),
            R=self.R.copy(),
            v=self.v.copy(),
            omega=self.w.copy(),
            phase=self.phase,
            owner=self.owner,
            slip_mm=self.slip * 1000,
            force_residual=getattr(self, "residual", 0),
            margin=getattr(self, "margin", 0),
            max_fn=getattr(self, "limit", 0),
            aid=self.extra,
            table=self.support,
            reason=self.reason,
            contacts=self.graph,
        )


def plan(error, mode, slip=0, risk=0, collision=False):
    choices = [
        ("thumb", 0.8, 1),
        ("index", 1.5, 0.7),
        ("support", 1.2, 0.2),
        ("wrist", 2.0, 1.2),
    ]

    def cost(q):
        _, d, c = q
        return (
            abs(error)
            - min(abs(error), d)
            + (0.2 + slip * 100) * c
            + risk * d
            + (5 if collision and q[0] == "wrist" else 0)
            + 0.02 / d
        )

    name, deg, c = min(choices, key=cost)
    delta = np.clip(error, -deg, deg)
    return name, float(delta) if mode == "plan" else 0.0


def transport(scene, arm, mu, trace=None, fault="", accel=1.0):
    s = scene
    b = Rigid(
        s["kind"],
        s["mass"],
        s["r"],
        mu,
        s["side"],
        (s["dx"], 0, s["dz"]),
        reserve=arm == "reserve",
    )
    # Same pre-contact sensor estimate for both policies.
    origin = b.p.copy()
    offset = np.array([0.0, 0.0, 0.0])
    lift = hold = move = lower = release = False
    peak = 0
    feasible = None
    missing = False
    hover = False
    slipped = False
    grasped = False
    for k in range(90):

        def ramp(t):
            u = max(0, min(1, t))
            return u * u * (3 - 2 * u)

        rise = min(ramp((k - 9) / 18 * accel), ramp((74 - k) / 19))
        x = 0.09 * ramp((k - 31) / 22)
        c = origin + [x, 0.09 * rise, 0]
        j = pads(c, 0, b.r, b.kind, b.side, s["mode"])
        if fault == "loss" and 40 <= k < 43:
            j[4, 2] -= 0.2
        if fault == "eccentric":
            j[:, 2] += 0.005
        frames = {b.side: (j, 1.0)}
        transfer = None
        if fault == "handover" and k >= 29:
            transfer = "R" if s["side"] == "L" else "L"
            frames[transfer] = (pads(c, 0, b.r, b.kind, transfer, s["mode"]), 1.0)
            if k < 33:
                transfer = None
        close = k < 78 and not (fault == "air" and k >= 43)
        b.step(
            frames if close else {},
            close,
            arm in ("adaptive", "reserve"),
            (0.3 if k == 35 and fault == "push" else 0, 0, 0),
            transfer=transfer,
        )
        if k == 0:
            feasible = probes(b.graph, b.m, mu, 9.6)
        if trace is not None:
            trace.append(b.snapshot())
        if b.phase == "abort":
            break
        peak = max(peak, b.extra)
        grasped |= b.owner is not None
        lift |= b.p[1] > b.rest + 0.075 and bool(b.owner)
        hold |= lift and 29 <= k < 32 and bool(b.owner)
        move |= hold and b.p[0] - origin[0] > 0.08 and not b.support and bool(b.owner)
        lower |= move and k >= 70 and b.support and bool(b.owner)
        release |= lower and not close and b.support and not b.owner
        missing |= lift and not b.support and not b.owner
        hover |= bool(b.owner) and (not close or b.residual > 0.08 or len(b.graph) < 2)
        slipped |= b.slip > 0.008
        if k == 9 and not b.owner:
            break
        if lift and b.support and k < 69:
            missing = True
            break
    ok = release and not (hover or missing or slipped or b.reason)
    return dict(
        ok=bool(ok),
        reason=(
            ""
            if ok
            else b.reason
            or (
                "unsupported"
                if feasible["load"] > 0.08
                else "drop" if missing else "slip" if slipped else "incomplete"
            )
        ),
        reject=not lift,
        drop=missing,
        false_hold=hover,
        feasible=feasible,
        slip_mm=1000 * b.slip,
        aid=peak,
        steps=k + 1,
        lift=lift,
        hold=hold,
        move=move,
        lower=lower,
        release=release,
    )


def rolling(seed, mode, delay=2, bias=1, loss=(), kind="key", trace=None):
    gen = random.Random(342 * seed + 77)
    a = gen.uniform(-62, -40)
    rate = gen.uniform(0.65, 1.23)
    noise = [gen.gauss(0, 2) for _ in range(80)]
    b = Rigid(angle=a, kind=kind)
    origin = b.p.copy()
    history = []
    cost = 0
    last = 0
    budget = 0
    peak = 0
    steps = []
    for k in range(80):
        history.append(b.angle)
        seen = history[max(0, k - delay)] + bias + noise[k]
        name, delta = plan(-seen, mode, b.slip)
        manual = min(1.2, max(0, -a - (k - 10) * 1.2)) * rate if k >= 10 else 0
        if not b.owner or k in loss or k < 10:
            delta = 0
        if abs(seen) < 2:
            delta = 0
        if manual > 0 and delta > 0:
            delta = max(0, delta - manual)
        if manual and delta < 0:
            delta = max(-2, delta - manual)
        if mode != "plan":
            delta = 0
        if mode == "plan" and budget + abs(delta) > 60:
            delta = 0
        budget += abs(delta)
        peak = max(peak, abs(delta))
        # Contact motion integrated at pad centre. Compensate for pad rolling radius.
        last += (manual + delta) * b.r / (b.r + 0.007)
        center = origin + [0, 0.035 * np.clip((k - 5) / 18, 0, 1), 0]
        j = pads(center, last, b.r, kind)
        b.step({b.side: (j, 1.0)}, True, mode == "plan")
        steps.append((name, delta))
        if trace is not None:
            trace.append(
                dict(
                    **b.snapshot(),
                    guide=name if mode != "manual" else "",
                    delta=delta,
                    observed=seen if k not in loss else None
                )
            )
        if b.phase == "abort":
            break
    ok = bool(
        b.owner
        and abs(b.angle) <= 5
        and b.slip <= 0.008
        and b.p[1] - origin[1] >= 0.025
    )
    return dict(
        ok=ok,
        reason=(
            ""
            if ok
            else b.reason
            or ("contact" if not b.owner else "slip" if b.slip > 0.008 else "angle")
        ),
        angle=b.angle,
        slip_mm=b.slip * 1000,
        aid=budget,
        peak_deg=peak,
        travel_mm=1000 * (b.p[1] - origin[1]),
        steps=k + 1,
    )
