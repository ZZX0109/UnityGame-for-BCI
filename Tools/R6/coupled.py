"""Simulated two-link orthosis only. SI radians and positive actuator work."""

import csv, sys, random
from pathlib import Path
import numpy as np
from body import Profile
from exo import Plant, TARGETS, schedule, DT
from historical import pairs
from trial import dump, revision, finite


class Arm(Plant):
    def __init__(self, mode, scale=1, offset=0.0, tilt=0.0):
        super().__init__(Profile.size(scale), "none", offset=offset, tilt=tilt)
        self.policy = mode
        self.estimate = self.q.copy()
        self.previous = self.q.copy()
        self.velocity = np.zeros(2)
        self.stall = np.zeros(2)
        self.bias = np.zeros(2)
        self.peak = 0.0
        self.early = 0
        self.last_travel = None
        self.target_still = 0

    def terms(self, q, v):
        a, b = q
        u, w = v
        c = 0.035 * np.cos(b)
        s = 0.035 * np.sin(b)
        M = np.array([[0.26 + 2 * c, 0.06 + c], [0.06 + c, 0.06]])
        C = np.array([-s * (2 * u * w + w * w), s * u * u])
        gravity = 0.29 * np.sin(a + b)
        return M, C, np.array([0.9 * np.sin(a) + gravity, gravity])

    def energy(self):
        a, b = self.q
        M, _, _ = self.terms(self.q, self.omega)
        return (
            0.5
            * (self.omega @ M @ self.omega + self.spring @ (self.q - self.rest) ** 2)
            + 0.9 * (1 - np.cos(a))
            + 0.29 * (1 - np.cos(a + b))
        )

    def control(self, goal, u):
        err = goal - self.estimate
        speed = np.sign(err) * self.velocity
        active = abs(u) > 0.03
        if active.any() and self.start_ms is None:
            self.start_ms = self.last * 10
        cmd = np.zeros(2)
        if self.policy == "fixed":
            cmd = np.where(active, np.sign(u) * 0.42, 0)
        if self.policy == "need":
            cmd = np.where(
                active & (abs(err) > 0.035) & (err * u > 0),
                6 * err * np.clip(1 - speed / 1.8, 0, 1),
                0,
            )
        if self.policy in ("bounded", "trim", "settle", "fast"):
            self.stall = np.where((speed < 0.52) & active, self.stall + DT, 0.0)
            allowed = active & (err * u > 0) & (abs(err) > 0.025) & (self.stall >= 0.06)
            cmd = np.where(allowed, 11 * err - 0.55 * self.velocity, 0.0)
            if self.policy in ("trim", "settle", "fast"):
                # Correct static tracking offset only after initiated motion has stalled.
                # Do not keep winding against saturation or carry bias across intent changes.
                same = active & (err * u > 0) & (self.bias * u >= 0)
                self.bias = np.where(same, self.bias, 0.0)
                add = allowed & (abs(cmd + self.bias) < 2.0) & (speed < 0.22)
                if self.policy in ("settle", "fast"):
                    add &= (self.target_still >= 6) & (abs(err) > 0.045)
                self.bias = np.clip(
                    self.bias
                    + np.where(
                        add, (18 if self.policy == "fast" else 12) * DT * err, 0.0
                    ),
                    -0.85,
                    0.85,
                )
                cmd += self.bias
            cmd = np.where(cmd * u > 0, cmd, 0.0)
        self.aid += np.clip(np.clip(cmd, -2, 2) - self.aid, -0.06, 0.06)
        if self.policy in ("bounded", "trim", "settle", "fast"):
            self.aid = np.where(active & (self.aid * u > 0), self.aid, 0.0)
        self.early += int(self.start_ms is None and np.any(self.aid))
        self.peak = max(self.peak, max(abs(self.aid)))
        self.on_ms += 10 * int(np.any(abs(self.aid) > 1e-6))

    def advance(self, k, goal, u, obs, age=0, cancel=False, jam=False):
        if self.stop:
            return
        if cancel:
            self.stop_latency = 0
            return self.freeze("cancel")
        if k != self.last + 1 or not finite([goal, u, obs, age]) or not 0 <= age <= 50:
            return self.freeze("clock")
        if jam:
            return self.freeze("jam")
        if np.max(abs(obs - self.q)) > 0.08:
            return self.freeze("sensor")
        if (
            self.previous_goal is not None
            and max(abs(goal - self.previous_goal)) > 0.12
        ):
            return self.freeze("target_jump")
        if (goal - self.rest) @ u < -0.2:
            return self.freeze("reverse")
        self.target_still = (
            self.target_still + 1
            if self.previous_goal is not None
            and np.max(abs(goal - self.previous_goal)) < 1.0e-4
            else 0
        )
        self.previous_goal = goal.copy()
        self.last = k
        self.estimate = 0.6 * obs + 0.4 * self.previous
        self.velocity = (
            0.35 * (self.estimate - self.previous) / DT + 0.65 * self.velocity
        )
        self.previous = self.estimate.copy()
        self.user = u
        self.control(goal, u)
        M, C, g = self.terms(self.q, self.omega)
        damping = self.damping * self.omega
        acc = np.linalg.solve(
            M, u + self.aid - C - g - damping - self.spring * (self.q - self.rest)
        )
        self.omega += DT * acc
        delta = self.omega * DT
        work = self.aid * delta
        if self.work[0] + np.maximum(0, work).sum() > 10:
            return self.freeze("work")
        if (
            not finite(delta)
            or np.any(self.q + delta < -0.08)
            or np.any(self.q + delta > np.radians([100, 145]))
        ):
            return self.freeze("limit")
        self.work += [np.maximum(work, 0).sum(), np.minimum(work, 0).sum()]
        self.q += delta
        return dict(gravity=g, damping=damping, coupling=C)


def scene(seed):
    rng = random.Random(51261 + seed)
    return dict(
        target=rng.choice(["low", "mid", "high"]),
        strength=rng.uniform(0.72, 1.0),
        scale=rng.uniform(0.86, 1.16),
        offset=rng.uniform(-0.009, 0.009),
        tilt=rng.uniform(-5, 5),
        phase=rng.random() * 6,
    )


def run(s, arm="bounded", fault="", trace=None):
    p = Arm(arm, s["scale"], 0.035 if fault == "axis" else s["offset"], s["tilt"])
    target = p.geometry(np.radians(TARGETS[s["target"]]))[1]
    maxaxis = 0.0
    for k in range(301):
        goal, u = schedule(p, s["target"], k, s["strength"])
        # Scripted tonic support for gravity, identical across policies.
        u += p.terms(goal, [0, 0])[2] * s["strength"]
        if fault == "zero":
            u *= 0
        if fault == "reverse" and k >= 60:
            u *= -1
        if fault == "move" and k >= 80:
            goal += 0.23
        obs = p.q + 0.0015 * np.sin([s["phase"] + k * 0.21, k * 0.15])
        if fault == "sensor" and k == 70:
            obs += 0.16
        result = p.advance(
            k,
            goal,
            u,
            obs,
            age=80 if fault == "delay" and k == 65 else 0,
            cancel=fault == "cancel" and k == 90,
            jam=fault == "jam" and k == 70,
        )
        # 60 mm attachment offset from the hinge, tilted relative to the arm.
        axis = abs(p.offset) + 2 * 0.06 * abs(
            np.sin(np.radians(p.tilt) * 0.5) * np.sin(p.q[1])
        )
        maxaxis = max(maxaxis, axis)
        if axis > 0.015 and not p.stop:
            p.freeze("axis_at_cuff")
        if trace is not None:
            trace.append(
                dict(
                    ms=k * 10,
                    obs=obs,
                    estimated=p.estimate,
                    preset=u,
                    aid=p.aid.copy(),
                    terms=result,
                    q=p.q.copy(),
                    work=p.work.copy(),
                    axis=axis,
                    reason=p.stop,
                )
            )
        if p.stop:
            break
    err = np.linalg.norm(p.geometry(p.q)[1] - target)
    ok = (
        not p.stop
        and err <= 0.035
        and p.peak <= 2
        and p.work[0] <= 10
        and maxaxis <= 0.015
        and not p.early
    )
    return dict(
        ok=bool(ok),
        reason="" if ok else p.stop or "endpoint",
        steps=k + 1,
        error_mm=err * 1000,
        peak=p.peak,
        aid=p.work[0],
        on_ms=p.on_ms,
        early=p.early,
        latency=p.stop_latency,
        maxaxis_mm=1000 * maxaxis,
        tilt=s["tilt"],
    )


def andy(path):
    """Contract for reviewed local extracts, not a claim about native field names."""
    table = {}
    with Path(path).open(encoding="utf8") as f:
        for r in csv.DictReader(f):
            k = (r["subject"], r["target"])
            if not all(k) or r["passive"] not in ("0", "1"):
                raise ValueError("pair")
            row = table.setdefault(k, {})
            if r["passive"] in row:
                raise ValueError("duplicate")
            row[r["passive"]] = {
                name: float(r[name]) if r.get(name) else None
                for name in ("lift_s", "shoulder_deg", "trunk_m")
            }
            if not finite(row):
                raise ValueError("invalid")
    return [
        {
            n: d["1"][n] - x if x is not None and d["1"][n] is not None else None
            for n, x in d["0"].items()
        }
        for d in table.values()
        if len(d) == 2
    ]


def study(path, confirm=False):
    path = Path(path)
    path.mkdir(exist_ok=False)
    methods = ["none", "fixed", "need", "bounded"]
    rows = []
    inputs = []
    for i in range(72000, 72100) if confirm else range(71000, 71020):
        s = scene(i)
        inputs.append(s)
        row = [run(s, a) for a in methods]
        rows.append(row)
        dump(
            path / f"F-{i}.json",
            dict(seed=i, input=s, strategies=methods, rows=row, sha=revision()),
        )
    result = {}
    for a in ["all", "low", "mid", "high"]:
        for band in ("all", "weak", "strong"):
            subset = [
                v
                for s, v in zip(inputs, rows)
                if (a == "all" or s["target"] == a)
                and (band == "all" or (s["strength"] < 0.86) == (band == "weak"))
            ]
            if subset:
                result[a + "_" + band] = dict(
                    n=len(subset),
                    **{
                        m: dict(
                            ok=sum(z[i]["ok"] for z in subset),
                            **{
                                k: np.mean([z[i][k] for z in subset])
                                for k in ["aid", "on_ms", "error_mm", "peak", "early"]
                            },
                        )
                        for i, m in enumerate(methods)
                    },
                )
    matches = [z for z in rows if z[2]["ok"] and z[3]["ok"]]
    dump(
        path / "exo.json",
        dict(
            sha=revision(),
            pairs=pairs(rows, methods),
            strata=result,
            both_n=len(matches),
            both_mean_J=(
                [np.mean([z[i]["aid"] for z in matches]) for i in (2, 3)]
                if matches
                else None
            ),
            faults={
                f: run(scene(71001), fault=f)
                for f in [
                    "zero",
                    "reverse",
                    "cancel",
                    "delay",
                    "jam",
                    "axis",
                    "move",
                    "sensor",
                ]
            },
        ),
    )


if __name__ == "__main__":
    study(sys.argv[1], sys.argv[2] == "confirm")
