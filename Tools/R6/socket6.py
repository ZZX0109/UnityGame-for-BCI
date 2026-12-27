"""B. Tool measurements and corrections are in the fixture's local frame."""

import random
import numpy as np
from scipy.spatial.transform import Rotation as R
from mechanism import JOINTS
from rigid import clamp, norm, rot
from trial import finite


def scene(seed, kind):
    rng = random.Random(seed + int(kind == "driver") * 25197)
    return dict(
        scale=rng.uniform(0.85, 1.18),
        hand=rng.choice([-1, 1]),
        offset=rng.uniform(-0.024, 0.024),
        grip=rng.uniform(0.052, 0.084),
        yaw=rng.uniform(-100, 100),
        noise=rng.uniform(-0.0004, 0.0004),
        tilt=rng.uniform(-3, 3),
        roll=rng.uniform(-4, 4),
    )


def pose(center, basis, grip, port, frame):
    local = frame.T @ basis
    p = frame.T @ (center + grip * basis[:, 2] - port)
    a = R.from_matrix(local).as_rotvec()
    spin = np.degrees(np.arctan2(local[1, 0], local[0, 0]))
    tilt = np.degrees(np.arccos(np.clip(local[2, 2], -1, 1)))
    return dict(
        xy=p[:2], depth=float(p[2]), tilt=float(tilt), roll=float(spin), swing=a[:2]
    )


class Gauge:
    """Fixture provides contact, interlocks and shaft angle. Never writes tool pose."""

    def __init__(self, kind, scale=1, sign=1):
        self.kind = kind
        self.radius = JOINTS[kind].radius * scale
        self.sign = sign
        self.peak = self.angle = self.feed = self.intrusion = 0.0
        self.last = None
        self.engaged = self.returned = self.turned = self.inserted = False
        self.hit = None
        self.withdrawn = False

    def sense(self, k, p, profile=True, contact=True):
        d = p["depth"]
        roll = p["roll"] * self.sign
        driver = self.kind == "driver"
        threshold = 0.003 if driver else 0.02
        valid = (
            profile
            and contact
            and norm(p["xy"]) <= self.radius + 1e-10
            and p["tilt"] <= 8 + 1e-9
        )
        seated = valid and (abs(roll) <= 5 + 1e-9 or self.engaged)
        if d >= -1e-8 and self.hit is None:
            self.hit = k
        if d >= -1e-8 and not seated:
            self.intrusion = max(self.intrusion, d)
            self.last = None
            if driver:
                self.engaged = False
            return "blocked"
        if d < threshold - 1e-8:
            self.last = None
            if driver:
                self.engaged = False
            if self.engaged and not self.returned and abs(self.angle) > 2:
                return "extraction_lock"
            if d < -0.003 and self.returned:
                self.withdrawn = True
            return "clear" if d < -0.000001 else "mouth"
        self.peak = max(self.peak, d)
        if not self.engaged:
            self.last = roll
            self.inserted = True
            self.engaged = True
        if self.last is not None:
            delta = (roll - self.last + 180) % 360 - 180
            if abs(delta) > 12:
                return "rotation_jump"
            self.angle += delta
            if driver:
                self.feed = max(0, self.feed + delta / 360 * 0.002)
        self.last = roll
        if (driver and self.feed >= 0.002 - 1e-10) or (not driver and self.angle >= 60):
            self.turned = True
        if self.turned and abs(self.angle) <= 2:
            self.returned = True
        return "engaged"

    def passed(self):
        return (
            bool(self.inserted and self.turned and self.returned and self.withdrawn)
            if self.kind == "key"
            else bool(self.inserted and self.turned and self.feed >= 0.002 - 1e-10)
        )


class Guide:
    def __init__(self, arm, kind="key", sign=1, guarded=False):
        self.guarded = guarded
        self.arm = arm
        self.sign = sign
        self.stage = "approach"
        self.retries = 0
        self.cost = self.angular = 0.0
        self.reason = ""
        self.driver = kind == "driver"
        self.hint = np.zeros(2)

    def step(self, sensor, p, angle=0, valid=True):
        dp = np.zeros(3)
        da = np.zeros(3)
        if self.reason or self.stage == "done":
            return dp, da
        if not valid or not finite(p):
            self.reason = "tracking"
            return dp, da
        if sensor in ("extraction_lock", "rotation_jump"):
            self.reason = sensor
            return dp, da
        # Retry only at the mouth. If a rotated engaged key loses alignment,
        # extraction is forbidden even while the port reports a blocked axis.
        if (
            sensor == "blocked"
            and not self.driver
            and self.stage in ("turn", "return", "withdraw")
        ):
            self.reason = "locked_contact_loss"
            return dp, da
        if sensor == "blocked" and self.stage != "retreat":
            if self.retries >= 3:
                self.reason = "retry_limit"
                return dp, da
            self.stage = "retreat"
            self.retries += 1
        if self.stage == "retreat":
            # In the cross-runtime controller require clearance past the boundary.
            if p["depth"] > -0.004 - (1e-10 if self.guarded else 0):
                dp[2] = -0.002
            elif (
                self.driver
                and abs(p["roll"]) > 5 - (1e-9 if self.guarded else 0)
                and self.arm == "bounded"
                and self.angular < 180
            ):
                da[2] = np.radians(np.clip(-p["roll"], -5, 5))
                self.angular += abs(np.degrees(da[2]))
            else:
                self.stage = "correct"
        elif self.stage == "correct":
            self.hint = -clamp(p["xy"], 0.008)
            if self.arm == "bounded":
                dp[:2] = self.hint
                da[:2] = -clamp(p["swing"], np.radians(4))
                da[2] = np.radians(np.clip(-p["roll"], -4, 4))
                self.cost += norm(dp)
                self.angular += np.degrees(norm(da))
            self.stage = "approach"
        elif self.stage in ("approach", "insert"):
            if sensor == "engaged":
                self.stage = "turn"
            else:
                if sensor == "mouth":
                    self.stage = "insert"
                dp[2] = (
                    min(0.002, max(0.0001, -p["depth"]))
                    if p["depth"] < -0.00001
                    else 0.002
                )
        elif self.stage == "turn":
            if sensor != "engaged":
                self.reason = "disengaged"
            elif angle >= (361 if self.driver else 64):
                self.stage = "done" if self.driver else "return"
            else:
                da[2] = self.sign * np.radians(5)
        elif self.stage == "return":
            if sensor != "engaged":
                self.reason = "lost_contact"
            elif abs(angle) <= 1:
                self.stage = "withdraw"
            else:
                da[2] = -self.sign * np.radians(min(5, angle))
        elif self.stage == "withdraw":
            if p["depth"] < -0.003:
                self.stage = "done"
            else:
                dp[2] = -0.002
        return dp, da


def run(kind, s, arm, fault="", trace=None, *, guarded=False):
    origin = np.array([0.12, 0.61, 0.36])
    basis = R.from_euler("yx", [s["yaw"], 12], degrees=True).as_matrix()
    obj = (
        basis @ R.from_euler("y", s["tilt"], degrees=True).as_matrix() @ rot(s["roll"])
    )
    tip = origin + basis @ np.array([s["offset"], 0, -0.008])
    center = tip - s["grip"] * obj[:, 2]
    port = Gauge(kind, s["scale"], s["hand"])
    guide = Guide(arm, kind, s["hand"], guarded)
    initial = pose(center, obj, s["grip"], origin, basis)
    for k in range(180):
        p = pose(center, obj, s["grip"], origin, basis)
        sensor = port.sense(
            k,
            p,
            profile=fault != "profile",
            contact=fault != "unloaded" and not (fault == "camout" and k == 14),
        )
        obs = {**p, "xy": p["xy"] + s["noise"] * np.array([1.0, -0.5])}
        dp, da = guide.step(
            sensor, obs, port.angle, not (fault == "occlusion" and k == 5)
        )
        if guarded and k == 179 and not guide.reason and guide.stage != "done":
            guide.reason = "timeout"
            dp[:] = da[:] = 0
        if fault == "reverse":
            da[2] = -abs(da[2]) * s["hand"]
        if fault == "friction":
            dp *= 0.72
            da *= 0.85
        if trace is not None:
            trace.append(
                dict(
                    k=k,
                    stage=guide.stage,
                    observation=obs,
                    truth=p,
                    contact=sensor,
                    cmd=dp,
                    rotation=da,
                    retries=guide.retries,
                    hint=guide.hint if arm == "hint" else None,
                    angle=port.angle,
                    feed=port.feed,
                )
            )
        if guide.reason or guide.stage == "done":
            if trace is not None:
                trace[-1].update(center=center.copy(), basis=obj.copy())
            break
        # Tip pivot. Integrate the incremental command, never assign a target transform.
        new = basis @ R.from_rotvec(da).as_matrix() @ basis.T @ obj
        center += basis @ dp + s["grip"] * (obj[:, 2] - new[:, 2])
        obj = new
        if trace is not None:
            trace[-1].update(center=center.copy(), basis=obj.copy())
    ok = port.passed() and guide.stage == "done" and not guide.reason
    return dict(
        ok=ok,
        reason="" if ok else guide.reason or "timeout",
        stage=guide.stage,
        retries=guide.retries,
        first=ok and guide.retries == 0,
        aid=1000 * guide.cost,
        deg=guide.angular,
        offset=norm(initial["xy"]) * 1000,
        contact_ms=None if port.hit is None or not ok else (k - port.hit) * 20,
        penetration_mm=port.intrusion * 1000,
        feed_mm=1000 * port.feed,
        depth_mm=1000 * port.peak,
        steps=k + 1,
    )


def boundaries(kind):
    rows = []
    for i, z in enumerate((0, 0.5, 0.99, 1.01, 1.5, 2, 12)):
        for fault in (
            "",
            "noise",
            "tilt",
            "friction",
            "reverse",
            "occlusion",
            "unloaded",
            "profile",
            "camout",
        ):
            s = scene(71000 + i, kind)
            s.update(
                offset=z * JOINTS[kind].radius * s["scale"],
                tilt=10 if fault == "tilt" else 0,
                noise=s["noise"] if fault == "noise" else 0,
                roll=0,
            )
            for arm in ("manual", "hint", "bounded"):
                rows.append(
                    dict(
                        kind=kind,
                        ratio=z,
                        fault=fault,
                        arm=arm,
                        **run(kind, s, arm, fault)
                    )
                )
    return rows
