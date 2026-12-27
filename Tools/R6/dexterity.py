"""Reduced planar rolling model, separate palm-relative and world angles."""

from dataclasses import dataclass, asdict
from mechanism import Key
from trial import Trial, finite

TIPS = (5, 10, 15, 20, 25)
NAMES = ("thumb", "index", "middle", "ring", "little")
GOAL = {"key": 0.0, "coin": 90.0, "pen": 45.0, "button": 0.0}


@dataclass
class Pad:
    force: float
    speed: float
    zone: str = "pad"


class Palm:
    def __init__(self, kind="key", angle=-60, side="R", key=None):
        self.kind = kind
        self.side = side
        self.sign = 1 if side == "R" else -1
        self.obj = key or Key(id=kind + "-01", holder=side, angle=angle)
        self.start = self.obj.angle
        self.wrist = 0.0
        self.travel = 0.0
        self.slip = 0.0
        self.stop = ""
        self.graph = {}
        self.switches = 0
        self.last = None
        self.aid = 0.0
        self.phase = "contact"
        self.age = 0
        self.penetration = 0
        self.touch = 0
        self.lost = []
        self.pivot = set()

    def abort(self, why):
        self.stop = why
        self.obj.dropped = True
        self.lost = list(self.graph)
        self.graph = {}
        return "STOP"

    def step(
        self,
        k,
        pads,
        wrist=0.0,
        move=0.0,
        aid=0.0,
        valid=True,
        cross=False,
        table=False,
        mu=0.55,
        mass=0.075,
        offset=0.0,
        insert=0.0,
        support=True,
        release=False,
    ):
        if self.stop:
            return "STOP"
        if (
            not valid
            or cross
            or table
            or (self.last is not None and k != self.last + 1)
        ):
            return self.abort("tracking_or_support")
        if (
            not finite(
                [
                    k,
                    wrist,
                    move,
                    aid,
                    mu,
                    mass,
                    offset,
                    insert,
                    [(p.speed, p.force) for p in pads.values()],
                ]
            )
            or mass <= 0
            or mu < 0
            or not finite(asdict(self.obj))
            or abs(wrist - self.wrist) > 28
            or abs(move) > 0.01
            or abs(aid) > 2
            or any(abs(p.speed) > 0.25 or p.force < 0 for p in pads.values())
        ):
            return self.abort("jump")
        self.last = k
        self.wrist = wrist
        if self.kind == "button" and not support:
            return self.abort("board_lost")
        if release:
            if self.kind == "button" and self.phase == "straight":
                self.phase = "released"
                self.graph = {}
                return "released"
            return self.abort("drop")
        graph = {}
        for i, n in enumerate(NAMES):
            p = pads.get(n, Pad(0, 0))
            if p.force > 0.05:
                graph[n] = dict(
                    joint=TIPS[i] - (1 if p.zone == "pad" else 0),
                    zone=p.zone,
                    direction=self.sign * (1 if i == 0 else -1),
                    speed=p.speed,
                    normal_proxy=p.force,
                    lost=False,
                )
        if self.graph and graph.keys() != self.graph.keys():
            self.switches += 1
        self.graph = graph
        if "thumb" not in graph or len(graph) < 2:
            return self.abort("no_opposition")
        others = [pads[n] for n in graph if n != "thumb"]
        self.pivot.update(set(graph) - {"thumb"})
        self.touch += 1
        capacity = 2 * mu * min(pads["thumb"].force, sum(p.force for p in others))
        self.slip += max(0.0, 9.81 - capacity / mass) * 0.02**2 / 2
        if self.slip > 0.008:
            return self.abort("slip")
        relative = (
            pads["thumb"].speed - sum(p.speed for p in others) / len(others)
        ) * self.sign
        da = relative * 0.02 / (2 * 0.012) * 57.29577951308232
        self.obj.angle += da + aid
        self.aid += abs(aid)
        self.travel += move
        if abs(self.travel) > 0.065:
            return self.abort("outside_palm")
        if self.kind == "button":
            if abs(offset) > 0.004:
                return self.abort("hole_offset")
            if self.phase == "contact" and abs(self.obj.angle) >= 25:
                self.phase = "tilted"
            if (
                self.phase == "tilted"
                and abs(self.obj.angle) >= 25
                and 0 < insert <= 0.015
            ):
                self.phase = "partial"
            if self.phase == "partial" and abs(self.obj.angle) <= 5:
                self.phase = "straight"
        return "slide" if self.slip else "roll" if abs(da) > 0.01 else "hold"

    def score(self):
        raw = abs(self.obj.angle - GOAL[self.kind]) <= 5
        extra = {
            "key": abs(self.start - self.obj.angle) >= 20,
            "coin": self.travel >= 0.025,
            "pen": self.switches > 0 and len(self.pivot) > 1,
            "button": self.phase == "released",
        }[self.kind]
        return bool(
            raw
            and extra
            and self.touch >= 4
            and not self.stop
            and not self.obj.dropped
            and self.slip <= 0.008
        )

    def state(self):
        return dict(
            kind=self.kind,
            relative=self.obj.angle,
            world=self.wrist + self.obj.angle,
            wrist=self.wrist,
            travel=self.travel,
            slip=self.slip,
            contacts=self.graph,
            lost=self.lost,
            palm_support=False,
            switches=self.switches,
            aid=self.aid,
            phase=self.phase,
            drop=self.obj.dropped,
            touch_ms=self.touch * 20,
            palm_joint=1,
            object_x=self.obj.x,
        )


def input_at(kind, i, initial, side="R", mode="manual", fault="", error=0.0):
    # Operator script is an input trace. Only the declared planner sees the goal.
    ticks = {"key": 20, "coin": 20, "pen": 15, "button": 10}[kind]
    rate = {"key": -initial / 20, "coin": 4.5, "pen": 3.0, "button": 3}[kind]
    if i >= ticks:
        rate = -3 if kind == "button" and 12 <= i < 22 else 0.0
    speed = (
        rate
        * (1 + error)
        * 0.012
        / 0.02
        / 57.29577951308232
        * (1 if side == "R" else -1)
    )
    finger = "index" if kind != "pen" or i < 7 else "middle"
    pads = {"thumb": Pad(1.3, speed), finger: Pad(1.4, -speed, "tip")}
    u = dict(
        pads=pads,
        move=0.0025 if kind == "coin" and i >= 20 else 0.0,
        insert=0.008 if kind == "button" and i == 11 else 0.0,
        release=kind == "button" and i == 23,
    )
    if fault == "static":
        pads["thumb"].speed = 0
    if fault == "wrist":
        for pad in pads.values():
            pad.speed = 0
        u["wrist"] = min(i + 1, ticks) * rate
    if fault == "delay" and i < 2:
        pads.clear()
    if fault == "slick":
        u.update(mu=0.04, mass=0.225)
    if i == 6:
        if fault == "no_thumb":
            del pads["thumb"]
        if fault == "cross":
            u["cross"] = True
        if fault == "jump":
            u["wrist"] = 80
        if fault == "table":
            u["table"] = True
        if fault == "loss":
            u["valid"] = False
    return u


def drive(p, i, mode="manual", fault="", error=0.0, **overrides):
    u = input_at(p.kind, i, p.start, p.side, mode, fault, error)
    if p.kind != "button" and i >= 20 and mode in ("plan", "hint", "oracle"):
        err = GOAL[p.kind] - p.obj.angle
        u["aid"] = max(-2, min(2, err)) if mode != "hint" else 0.0
    u.update(overrides)
    return p.step(i, **u)


def run(kind="key", fault="", mode="manual", initial=-60, side="R", error=0.0):
    p = Palm(kind, initial if kind == "key" else 0, side)
    tr = Trial("D", kind, condition=fault or mode, side=side)
    for i in range(24 if kind == "button" else 32):
        ev = drive(p, i, mode, fault, error)
        state = p.state()
        if mode == "hint":
            state["hint"] = (
                "clockwise" if p.obj.angle < GOAL[kind] else "counterclockwise"
            )
        tr.log(i * 20, state, ev, p.stop, action=ev, assist=mode, obj=p.obj.id)
        if p.stop:
            break
    if not p.stop:
        tr.finish("success" if p.score() else "failed", "orientation_or_slip")
    return tr


def demo(fault=False, baseline=False, seed=1):
    return run(
        fault="no_thumb" if fault else "",
        mode="manual" if baseline else "plan",
        error=0.16,
    )
