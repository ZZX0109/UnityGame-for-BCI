"""Kinematic joints in SI length and degrees. Contact and task validity are separate."""

from dataclasses import dataclass, asdict
from trial import Trial, finite
from math import exp


@dataclass(frozen=True)
class Joint:
    axis: tuple
    maximum: float
    radius: float
    threshold: float
    origin: tuple = (0, 0, 0)
    damping: float = 12.0


JOINTS = {
    "door": Joint((0, 1, 0), 90, 0.018, 45, (-0.65, 0, 0)),
    "drawer": Joint((0, 0, 1), 0.28, 0.022, 0.15),
    "key": Joint((0, 0, 1), 0.035, 0.005, 0.02),
    "scissors": Joint((0, 0, 1), 65, 0.018, 17),
    "driver": Joint((0, 0, 1), 0.012, 0.004, 0.002),
}


@dataclass
class Key:
    id: str = "key-01"
    holder: str = "R"
    angle: float = 0.0
    x: float = 0.0
    depth: float = 0.0
    dropped: bool = False


class Machine:
    def __init__(self, kind="door", scale=1, mirror=1, key=None, rigid=False):
        if mirror not in (-1, 1) or not 0.7 <= scale <= 1.5:
            raise ValueError("geometry")
        self.kind = kind
        self.j = JOINTS[kind]
        self.scale = scale
        self.sign = mirror
        self.key = key if key is not None else Key()
        self.rigid = rigid
        self.q = 55 if kind == "scissors" else self.key.depth if kind == "key" else 0.0
        self.turn = 0.0
        self.owner = None
        self.support = None
        self.unlock = False
        self.phase = "approach"
        self.cuts = set()
        self.done = False
        self.stop = ""
        self.last = None
        self.limit = 0
        self.deposited = False
        self.reject = 0
        self.prev = None
        self.jams = 0
        self.drive = 0
        self.max_error = 0
        self.intrusion = 0.0
        self.candidate = None
        self.dwell = 0
        self.released = 0
        self.hand = False
        self.tool = False
        self.free_pose = [0.0, 0.0]
        self.wrong_unlock = 0

    def clamp(self, x, hi):
        self.limit += int(not 0 <= x <= hi)
        return max(0, min(x, hi))

    def abort(self, why):
        self.stop = why
        self.drive = 0
        self.candidate = None
        self.owner = self.support = self.prev = None
        self.dwell = 0
        self.unlock = False
        self.hand = self.tool = False
        self.done = False
        return "STOP"

    def step(self, k, **u):
        if self.stop:
            return "STOP"
        if (
            not finite([k, u])
            or not u.get("valid", True)
            or u.get("cancel")
            or u.get("slip")
            or self.last is not None
            and k != self.last + 1
        ):
            return self.abort("cancel" if u.get("cancel") else "loss_or_clock")
        self.last = k
        side = u.get("side", "R")
        grip = u.get("grip", False)
        part = u.get("part", "handle")
        if side not in ("L", "R"):
            return self.abort("side")
        distance = abs(u.get("distance", 0))
        self.hand = part == "handle" and distance <= self.scale * 0.022
        self.tool = False
        self.drive = 0
        if self.done and grip:
            return "settled"
        if self.owner and side != self.owner:
            self.support = side if self.hand and grip else None
            if not (self.support and u.get("transfer") and u.get("giver_open")):
                return "support_only"
            self.owner = side
            self.support = None
            self.prev = None
            self.released = 0
            if self.kind == "key":
                self.key.holder = side
            return "exchange"
        if not grip:
            self.candidate = None
            self.dwell = 0
            self.prev = None
            self.released += 1
            if self.released >= 2:
                self.owner = self.support = None
            if self.kind == "door":
                self.turn *= exp(-self.j.damping * 0.05)
                if self.q < 1:
                    self.unlock = False
            return "release" if self.owner is None else "pending_release"
        self.released = 0
        if not self.hand:
            if self.owner:
                return self.abort("lost_contact")
            self.candidate = None
            self.dwell = 0
            self.reject += 1
            return "no_handle"
        if self.kind == "key" and (
            self.key.dropped or self.key.holder != side or not finite(asdict(self.key))
        ):
            return self.abort("key_lost")
        if not self.owner:
            self.dwell = self.dwell + 1 if self.candidate == side else 1
            self.candidate = side
            if self.dwell < 3:
                return "dwell"
            self.owner = side
        self.drive = 1
        delta = self.sign * u.get("rotate", 0)
        pull = u.get("pull", 0)
        lateral = abs(u.get("offset", 0) + (self.key.x if self.kind == "key" else 0))
        self.max_error = max(lateral, self.max_error)
        self.intrusion = max(self.intrusion, u.get("penetration", 0))
        aligned = lateral <= self.j.radius * self.scale and abs(u.get("tilt", 0)) <= 8
        if self.rigid:
            self.free_pose[0] += pull
            self.free_pose[1] += delta
            if self.kind == "door" and pull > 0 and self.free_pose[1] < 30:
                self.wrong_unlock += 1
            return "free_body"
        if self.kind == "door":
            if not aligned:
                return "misaligned"
            self.turn = self.clamp(self.turn + delta, 55)
            if self.turn >= 30 and aligned:
                self.unlock = True
            if not self.unlock:
                return "locked"
            self.q = self.clamp(self.q + pull * 90 / (0.65 * self.scale), 90)
            self.done = self.q >= self.j.threshold
        elif self.kind == "drawer":
            if not aligned:
                self.jams += 1
                return "jam"
            self.q = self.clamp(self.q + pull, self.j.maximum * self.scale)
            # In drawer coordinates, accept a released object within the tray volume.
            if "parcel" in u:
                x, y, z = u["parcel"]
                self.deposited = bool(
                    abs(x) < 0.10 * self.scale
                    and 0 <= y < 0.04
                    and abs(z) < 0.09 * self.scale
                    and u.get("released")
                )
            if (
                self.q >= self.j.threshold
                and u.get("place")
                and self.support
                and self.deposited
            ):
                self.phase = "loaded"
            self.done = self.phase == "loaded" and self.q <= 0.005
        elif self.kind == "key":
            if (
                abs(self.key.angle - self.turn) > 5
                or not aligned
                or u.get("profile", "K") != "K"
            ):
                return "misaligned"
            if pull < 0 and abs(self.turn) > 2:
                return "blocked_extraction"
            self.q = self.clamp(self.q + pull, self.j.maximum * self.scale)
            self.key.depth = self.q
            if self.q >= self.j.threshold:
                before = self.turn
                self.turn = self.clamp(self.turn + delta, 95)
                self.key.angle += self.turn - before
                if self.turn >= 60:
                    self.phase = "turned"
                if self.phase == "turned" and self.turn <= 2:
                    self.phase = "returned"
            elif delta:
                return "shallow"
            self.done = self.phase == "returned" and self.q <= 0.001
        elif self.kind == "scissors":
            if not u.get("second_loop"):
                return "single_handle"
            old = self.q
            self.q = self.clamp(self.q - delta, self.j.maximum)
            self.tool = (
                aligned
                and u.get("edge") == "both"
                and 0.012 <= u.get("along", 0) <= 0.075 * self.scale
            )
            seg = u.get("segment")
            if (
                self.tool
                and old > self.j.threshold >= self.q
                and seg is not None
                and seg not in self.cuts
            ):
                self.cuts.add(seg)
                self.done = True
                return "cut"
        else:
            self.tool = (
                aligned and u.get("press", 0) >= 0.003 and u.get("bit") == "cross"
            )
            if not self.tool:
                self.prev = None
                return "disengaged"
            angle = u.get("angle", 0)
            if self.prev is not None:
                d = (angle - self.prev + 180) % 360 - 180
                if abs(d) >= 175:
                    return self.abort("ambiguous_turn")
                self.turn += self.sign * d
                self.q = self.clamp(
                    self.q + self.sign * d * 0.002 / 360, self.j.maximum
                )
            self.prev = angle
            self.done = self.q + 1e-12 >= self.j.threshold
        return "complete" if self.done else "drive"

    def state(self):
        return dict(
            kind=self.kind,
            q=self.q,
            handle=self.turn,
            owner=self.owner,
            support=self.support,
            unlocked=self.unlock,
            phase=self.phase,
            hand=self.hand,
            tool=self.tool,
            drive=self.drive,
            limit=self.limit,
            cuts=len(self.cuts),
            jams=self.jams,
            offset=self.max_error,
            penetration=self.intrusion,
            free=self.free_pose,
            wrong_unlock=self.wrong_unlock,
            key=asdict(self.key) if self.kind == "key" else None,
        )


def commands(kind, mirror=1):
    steps = [{}, {}, {}]
    if kind == "door":
        steps += [dict(rotate=mirror * 12) for _ in range(3)] + [
            dict(pull=0.1) for _ in range(6)
        ]
    if kind == "drawer":
        steps += [
            dict(pull=0.09),
            dict(pull=0.09),
            dict(side="L"),
            dict(place=True, parcel=[0, 0.01, 0], released=True),
            dict(pull=-0.09),
            dict(pull=-0.09),
        ]
    if kind == "key":
        steps += [
            dict(pull=0.012),
            dict(pull=0.012),
            dict(rotate=65 * mirror),
            dict(rotate=-65 * mirror),
            dict(pull=-0.024),
        ]
    if kind == "scissors":
        steps += [
            dict(
                second_loop=True, rotate=15 * mirror, edge="both", along=0.04, segment=1
            )
            for _ in range(3)
        ]
    if kind == "driver":
        steps += [
            dict(angle=(i * mirror + 180) % 360 - 180, press=0.004, bit="cross")
            for i in range(0, 401, 80)
        ]
    return [dict(grip=True, **x) for x in steps]


def run(kind="door", fault=False, baseline=False, scale=1, mirror=1, bias=0, case=None):
    m = Machine(kind, scale, mirror, rigid=baseline)
    tr = Trial("B", kind, condition=case or ("fault" if fault else "normal"))
    for k, u in enumerate(commands(kind, mirror)):
        u["offset"] = bias
        if fault:
            if kind == "door":
                u["part"] = "panel"
            if kind == "drawer":
                u["offset"] = 0.07
            if kind == "key":
                u["offset"] = 0.012
            if kind == "scissors":
                u["edge"] = "back"
            if kind == "driver":
                u["bit"] = "flat"
        event = m.step(k, **u)
        tr.log(
            k * 50,
            dict(**m.state(), input=u),
            event,
            m.stop,
            action=m.owner,
            outcome="success" if m.done and kind != "door" else "running",
        )
        if m.done or m.stop:
            break
    if not m.done and not m.stop:
        tr.finish("failed", "mechanism_incomplete", m.phase)
    if kind == "door" and m.done:
        for i in range(2):
            ev = m.step(k + 1 + i, grip=False)
            tr.log(
                (k + 1 + i) * 50,
                dict(**m.state(), input={"grip": False}),
                ev,
                action=None,
                outcome="success" if m.owner is None and i == 1 else "running",
            )
    return tr


def demo(fault=False, baseline=False, seed=1):
    return run("door", fault, baseline)
