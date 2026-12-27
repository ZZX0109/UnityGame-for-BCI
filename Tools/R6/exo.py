"""Passive, gravity-balanced virtual plant. No device backends. Internal SI/radians."""

import numpy as np
from body import Profile, reference, unit, length
from trial import Trial, finite

MODES = ("none", "fixed", "need", "teach")
TARGETS = {
    "lift": (0, 95),
    "horizontal": (46, 75),
    "low": (26, 65),
    "mid": (45, 85),
    "high": (62, 97),
    "home": (0, 20),
}
DT = 0.01


class Plant:
    # diagonal equivalent inertia; independent flexion axes with passive springs
    inertia = np.array([0.24, 0.095])
    damping = np.array([2.3, 1.1])
    spring = np.array([5.0, 3.0])
    rest = np.deg2rad([0.0, 20.0])

    def __init__(
        self,
        profile=None,
        mode="need",
        side="R",
        offset=0.0,
        tilt=0.0,
        device_side="R",
        elbow_only=False,
    ):
        if mode not in MODES:
            raise ValueError("mode")
        self.profile = profile or Profile()
        self.mode = mode
        self.side = side
        self.q = self.rest.copy()
        self.omega = np.zeros(2)
        self.aid = np.zeros(2)
        self.user = np.zeros(2)
        self.last = -1
        self.stop = ""
        self.stop_latency = None
        self.on_ms = 0
        self.work = np.zeros(2)
        self.elbow_only = elbow_only
        self.start_ms = None
        self.offset = offset
        self.tilt = tilt
        self.previous_goal = None
        self.joints = reference(self.profile, 0)
        if (
            side != device_side
            or side not in ("L", "R")
            or not finite([offset, tilt])
            or abs(offset) > 0.015
            or abs(tilt) > 8
        ):
            self.freeze("misalignment")
        self.anchor = (
            self.joints[side + "shoulder"].copy() if side in ("L", "R") else np.zeros(3)
        )
        self.i = 1 if side == "R" else 0

    def freeze(self, reason):
        self.stop = reason
        self.aid.fill(0)
        self.omega.fill(0)
        self.user.fill(0)
        return False

    def energy(self):
        return float(
            0.5
            * (self.inertia @ self.omega**2 + self.spring @ (self.q - self.rest) ** 2)
        )

    def geometry(self, q):
        a, b = q

        def direction(x):
            return np.array([0.0, -np.cos(x), np.sin(x)])

        j = self.anchor + self.profile.upper[self.i] * direction(a)
        return j, j + self.profile.fore[self.i] * direction(a + b)

    def state(self, target):
        j, w = self.geometry(self.q)
        s = self.side
        pose = dict(self.joints)
        pose[s + "elbow"] = j
        pose[s + "wrist"] = w
        pose[s + "hand"] = w + unit(w - j) * self.profile.hand[self.i]
        axis = j + np.array([self.offset, 0, 0])
        return dict(
            q_deg=np.rad2deg(self.q),
            feedback_rad=self.q.copy(),
            velocity=self.omega.copy(),
            preset_Nm=self.user.copy(),
            assist_Nm=self.aid.copy(),
            elbow=j,
            wrist=w,
            target=target,
            axis=axis,
            tilt_deg=self.tilt,
            offset=self.offset,
            cuff_slip=length(axis - j)
            + self.profile.fore[self.i] * 0.5 * abs(np.sin(np.deg2rad(self.tilt))),
            joints=pose,
            error=length(target - w),
            work_J=self.work.copy(),
            assist_ms=self.on_ms,
            start_ms=self.start_ms,
            stop_ms=self.stop_latency,
        )

    def step(
        self,
        k,
        goal,
        intent,
        arrival=None,
        cancel_at=None,
        valid=True,
        stuck=False,
        sensor=None,
    ):
        if self.stop:
            return False
        now = k * 10
        arrival = now if arrival is None else arrival
        if (
            not finite([goal, intent, arrival, cancel_at, sensor])
            or not valid
            or k != self.last + 1
        ):
            return self.freeze("loss")
        if cancel_at is not None and cancel_at <= now:
            self.stop_latency = now - cancel_at
            return self.freeze("cancel")
        if (
            np.shape(goal) != (2,)
            or np.shape(intent) != (2,)
            or (sensor is not None and np.shape(sensor) != (2,))
        ):
            return self.freeze("shape")
        goal = np.asarray(goal, dtype=float)
        intent = np.asarray(intent, dtype=float)
        if not 0 <= now - arrival <= 50:
            return self.freeze("stale")
        if stuck:
            return self.freeze("jam")
        if sensor is not None and np.max(np.abs(sensor - self.q)) > 0.08:
            return self.freeze("sensor")
        if np.any(goal < 0) or np.any(goal > np.deg2rad([100, 145])):
            return self.freeze("unreachable")
        if (
            self.previous_goal is not None
            and np.max(abs(goal - self.previous_goal)) > 0.25
        ):
            return self.freeze("target_jump")
        self.previous_goal = goal.copy()
        self.last = k
        err = goal - self.q
        if np.dot(intent, goal - self.rest) < -0.2:
            return self.freeze("reverse")
        self.user = intent.copy()
        if self.elbow_only:
            self.user[0] = 0
        if self.mode == "teach":
            self.user.fill(0)
            self.q = goal.copy()
            self.omega.fill(0)
            return True
        active = np.abs(self.user) > 0.03
        if np.any(active) and self.start_ms is None:
            self.start_ms = now
        requested = np.zeros(2)
        if self.mode == "fixed":
            requested = np.where(active, np.sign(self.user) * 0.42, 0.0)
        if self.mode == "need":
            slow = np.clip(1.0 - self.omega * np.sign(err) / 1.8, 0.0, 1.0)
            requested = np.where(
                active & (np.abs(err) > 0.035) & (err * self.user > 0),
                6 * err * slow,
                0,
            )
        if self.elbow_only:
            requested[0] = 0.0
        self.aid += np.clip(np.clip(requested, -2.0, 2.0) - self.aid, -0.06, 0.06)
        if np.max(abs(self.aid)) > 1e-6:
            self.on_ms += 10
        acc = (
            self.user
            + self.aid
            - self.damping * self.omega
            - self.spring * (self.q - self.rest)
        ) / self.inertia
        self.omega += DT * acc
        dq = DT * self.omega
        work = self.aid * dq
        self.work += [np.maximum(work, 0).sum(), np.minimum(work, 0).sum()]
        next_q = self.q + dq
        if (
            not np.isfinite(next_q).all()
            or np.any(next_q < -0.08)
            or np.any(next_q > np.deg2rad([100, 145]))
        ):
            return self.freeze("limit")
        self.q = next_q
        return True


def schedule(plant, target, k, strength=0.88):
    home = plant.rest
    start = np.deg2rad(TARGETS["mid"]) if target == "home" else home
    end = np.deg2rad(TARGETS[target])
    t = min(1.0, k / 100)
    goal = start + (end - start) * (t * t * (3 - 2 * t))
    return goal, strength * plant.spring * (goal - home)


def simulate(
    mode="need",
    target="mid",
    fault="",
    scale=1.0,
    strength=0.88,
    record=True,
    offset=0.0,
    cancel_tick=83,
):
    p = Plant(
        Profile.size(scale),
        mode,
        offset=0.03 if fault == "axis" else offset,
        device_side="L" if fault == "side" else "R",
        elbow_only=target == "lift",
    )
    if target == "home":
        p.q = np.deg2rad(TARGETS["mid"])
    endpoint = np.deg2rad(TARGETS[target])
    point = p.geometry(endpoint)[1]
    tr = Trial("F", target, condition=fault or mode)
    distances = []
    peak = overshoot = 0.0
    overassist = 0
    first = None
    for k in range(301):
        goal, u = schedule(p, target, k, strength)
        options = {}
        if k == cancel_tick:
            if fault == "delay":
                options["arrival"] = k * 10 - 80
            if fault == "cancel":
                options["cancel_at"] = k * 10 - 7
            if fault == "jam":
                options["stuck"] = True
            if fault == "sensor":
                options["sensor"] = p.q + 0.2
            if fault == "loss":
                options["valid"] = False
            if fault == "reverse":
                u *= -1
            if fault == "jump":
                goal += 0.5
            if fault == "far":
                goal += 3.0
        p.step(k, goal, u, **options)
        pos = p.geometry(p.q)[1]
        distances.append(length(pos - p.geometry(goal)[1]))
        if first is None and k >= 100 and length(pos - point) <= 0.035:
            first = k * 10
        peak = max(peak, float(np.max(abs(p.aid))))
        overshoot = max(
            overshoot,
            float(np.max(np.rad2deg((p.q - endpoint) * np.sign(endpoint - p.rest)))),
        )
        overassist += int(np.dot(p.aid, goal - p.q) < -1e-8)
        if record and (k % 4 == 0 or p.stop):
            tr.log(
                k * 10,
                p.state(point),
                "STOP" if p.stop else "step",
                p.stop,
                action="simulated",
                assist=mode,
                obj="virtual-cuff",
            )
        if p.stop:
            break
    error = length(p.geometry(p.q)[1] - point)
    ok = (
        not p.stop
        and error <= 0.035
        and peak <= 2.0
        and p.work[0] <= 10
        and mode != "teach"
    )
    if record and not p.stop:
        tr.finish(
            ("success" if ok else "demonstration" if mode == "teach" else "failed"),
            "target_or_budget",
        )
    return tr, dict(
        ok=bool(ok),
        mode=mode,
        error=error,
        rmse=float(np.sqrt(np.mean(np.square(distances)))),
        peak=peak,
        offset=p.offset,
        work_J=p.work.tolist() if mode != "teach" else None,
        on_ms=p.on_ms,
        start_ms=p.start_ms,
        duration_ms=k * 10,
        reach_ms=first,
        overshoot_deg=overshoot,
        opposition_ms=overassist * 10,
        stop=p.stop,
        latency=p.stop_latency,
    )


def demo(fault=False, baseline=False, seed=1):
    return simulate("none" if baseline else "need", fault="cancel" if fault else "")[0]
