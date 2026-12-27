"""Top-down grasp planning with a movable blocker, a neighboring object and a table."""
from dataclasses import dataclass, field
from math import ceil

import numpy as np

from arm import (SHOULDER, TOOL, LOW, HIGH, PAD, PALM, PALM_Z, PAYLOAD_HEIGHT,
                 OPEN, JAW_W, VELOCITY, batch_fk, fk, ik, rz)

NEIGHBOR = np.array([.225, .018, .05])
BLOCK_RADIUS = .040
STEP = .005


@dataclass
class Task:
    seed: int
    shape: str
    width: float
    mass: float
    friction: float
    pick: np.ndarray
    place: np.ndarray
    yaw: float
    final_yaw: float
    obstacle: str
    lift: float = .215


def generate(seed, obstacle=None, shape=None):
    rng = np.random.default_rng(seed)
    shape = shape or ("box", "cylinder")[seed % 2]
    width = rng.uniform(.048, .073)
    return Task(seed, shape, width, rng.uniform(.110, .260), rng.uniform(.54, .96),
                np.array([rng.uniform(.30, .477), -rng.uniform(.162, .237), .050]),
                np.array([rng.uniform(.315, .477), rng.uniform(.162, .230), .052]),
                rng.uniform(-.45, .45), rng.uniform(-.42, .42),
                obstacle or ("clear", "moving", "moving", "clear")[seed % 4])


@dataclass
class Motion:
    phase: str
    start: np.ndarray
    end: np.ndarray
    duration: float
    carry: bool
    start_time: float

    def at(self, t):
        f = np.minimum(1., np.maximum(0., t/self.duration))
        return self.start + smooth(f)*(self.end-self.start)


def smooth(t):
    return t*t*t*(10+t*(-15+6*t))


def duration(q0, q1):
    delta = np.abs(q1-q0)
    # Peak derivative 1.875 and peak second derivative < 5.78 for the quintic.
    seconds = max(.35, 1.875*np.max(delta/VELOCITY), np.sqrt(5.78*np.max(delta)/4.))
    return ceil(seconds*100)/100.


@dataclass
class Plan:
    task: Task
    initial: np.ndarray | None = None
    moves: list = field(default_factory=list)
    reason: str = "ok"
    route: str = "direct"
    detected: str | None = None
    attempted: list = field(default_factory=list)
    blocker: np.ndarray | None = None
    trigger: float | None = None
    min_clearance: float = float("inf")
    samples: int = 0
    solves: int = 0
    iterations: int = 0
    max_mm: float = 0.
    max_deg: float = 0.

    @property
    def total_time(self):
        return sum(m.duration for m in self.moves)

    @property
    def current(self):
        return self.moves[-1].end if self.moves else self.initial

    def obstacle_at(self, elapsed):
        offset = .024*np.sin((np.asarray(elapsed)-self.trigger)*2.4)
        return self.blocker+np.expand_dims(offset, -1)*np.array([1., 0., 0.])

    def pose(self, location, yaw, previous=None):
        solution = ik(location, rz(yaw), previous)
        self.solves += 1
        self.iterations += solution.iterations
        if solution.q is None:
            self.reason = solution.reason
        else:
            self.max_mm = max(self.max_mm, solution.position_mm)
            self.max_deg = max(self.max_deg, solution.angle_deg)
        return solution.q

    def append(self, label, q, carry, seconds=None):
        if q is None:
            return False
        movement = Motion(label, self.current, q, seconds or duration(self.current, q),
                          carry, self.total_time)
        reason, gap, count = sweep(self, movement)
        self.samples += count
        if reason:
            self.reason = reason
            return False
        self.min_clearance = min(self.min_clearance, gap)
        self.moves.append(movement)
        return True


def segment_distance(points, a, b):
    delta = b-a
    frac = np.sum((points-a)*delta, axis=1)/np.sum(delta*delta, axis=1)
    return np.linalg.norm(points-a-delta*np.clip(frac, 0., 1.)[:, None], axis=1)


def box_distance(centers, point, frame, half):
    local = np.einsum('nji,nj->ni', frame, point-centers)
    return np.linalg.norm(np.maximum(np.abs(local)-half, 0.), axis=1)


def sweep(plan, motion):
    """Conservative discretized checks at intermediate configurations and times."""
    if (not np.isfinite(motion.duration) or motion.duration <= 0.
            or not np.isfinite(motion.start).all() or not np.isfinite(motion.end).all()
            or np.any(motion.start < LOW) or np.any(motion.start > HIGH)
            or np.any(motion.end < LOW) or np.any(motion.end > HIGH)):
        return "invalid_motion", 0., 0
    # 0.80 m bounds the radius of any point downstream of a rotary axis.
    # Oversample from the peak quintic speed and allow 6 mm for between-step motion.
    steps = max(2, ceil(1.875*.80*np.abs(motion.end-motion.start).sum()/STEP),
                ceil(motion.duration/.015))
    t = np.linspace(0., motion.duration, steps+1)
    q = motion.at(t[:, None])
    if not np.isfinite(q).all() or np.any(q < LOW-1e-9) or np.any(q > HIGH+1e-9):
        return "joint_limit", 0., len(t)
    elbow, wrist, frame, tcp = batch_fk(q)
    tool_z = frame[:, :, 2]
    palm = wrist+PALM_Z*tool_z
    # Union of all prismatic pad positions between minimum and full opening.
    pads = [tcp+sign*((.014+OPEN+JAW_W)/2)*frame[:, :, 0] for sign in (-1, 1)]
    pad_half = (PAD+[OPEN-.014, 0., 0.])/2
    components = [("palm", palm, PALM/2)] + [("jaw", p, pad_half) for p in pads]
    if motion.carry:
        components.append(("payload", tcp, np.array([plan.task.width, plan.task.width,
                                                      PAYLOAD_HEIGHT])/2))
    best = min(elbow[:, 2].min()-.04, wrist[:, 2].min()-.04)
    if best < .006:
        return "table_link", best, len(t)
    static = [(NEIGHBOR, .069, "neighbor")]
    if plan.blocker is not None:
        static.append((plan.obstacle_at(t+motion.start_time), BLOCK_RADIUS, "blocker"))
    for point, radius, label in static:
        gap = min(segment_distance(point, SHOULDER, elbow).min()-.039,
                  segment_distance(point, elbow, wrist).min()-.037,
                  np.linalg.norm(wrist-point, axis=1).min()-.042)-radius
        if gap < .006:
            return label+"_link", gap, len(t)
        best = min(best, gap)
        for part, position, half in components:
            gap = box_distance(position, point, frame, half).min()-radius
            if gap < .006:
                return label+"_"+part, gap, len(t)
            best = min(best, gap)
    if segment_distance(tcp, SHOULDER, elbow).min() < .125:
        return "self_clearance", 0., len(t)
    for part, position, half in components:
        z_min = (position[:, 2]-np.sum(abs(frame[:, 2, :])*half, axis=1)).min()
        if z_min < (-.0001 if part == "payload" else .006):
            return "table_"+part, z_min, len(t)
    return None, best, len(t)


def route(task):
    plan = Plan(task)
    if (task.shape not in ("box", "cylinder") or task.obstacle not in ("clear", "moving", "blocked")
            or not (.028 < task.width < 2*OPEN) or not (0 < task.mass < 1.)
            or not (0 < task.friction <= 2.)
            or not np.isfinite([task.yaw, task.final_yaw, task.lift]).all()
            or any(np.shape(p) != (3,) or not np.isfinite(p).all() for p in (task.pick, task.place))):
        plan.reason = "invalid_task"
        return plan
    above = task.pick.copy()
    above[2] += .085
    plan.initial = plan.pose(above, task.yaw)
    if plan.initial is None:
        return plan

    def go(label, place, angle, carried):
        return plan.append(label, plan.pose(place, angle, plan.current), carried)

    if not go("approach", task.pick, task.yaw, False):
        return plan
    if not plan.append("close", plan.current, False, .50):
        return plan
    start, end = task.pick.copy(), task.place.copy()
    start[2] = end[2] = task.lift
    if not go("lift", start, task.yaw, True):
        return plan
    destination = plan.pose(end, task.final_yaw, plan.current)
    if destination is None:
        return plan
    middle = fk((plan.current+destination)*.5)[0]
    if not plan.append("outbound", plan.current+.10*(destination-plan.current), True):
        return plan

    # Scene changes at a known zero-velocity checkpoint, not at the start of pickup.
    current = plan.current
    origin, origin_frame = fk(current)
    if task.obstacle != "clear":
        plan.trigger = plan.total_time
        plan.blocker = middle if task.obstacle == "moving" else origin.copy()
    if not plan.append("transfer", destination, True):
        plan.detected = plan.reason
        # Roll back speculative paths. A failed detour never becomes executable.
        restore, gap = len(plan.moves), plan.min_clearance
        yaw = np.arctan2(origin_frame[1, 0], origin_frame[0, 0])
        via = middle.copy()
        via[0] = max(.236, via[0]-.188)
        options = [("over", [(origin+[0., 0., .16], yaw), (end+[0., 0., .16], task.final_yaw)]),
                   ("inward", [(via, .5*(yaw+task.final_yaw))]),
                   ("around", [(via+[0., -.138, 0.], yaw),
                               (via+[0., .138, 0.], task.final_yaw)])]
        for name, waypoints in options:
            plan.attempted.append(name)
            plan.reason = "ok"
            if (all(go("detour", p, angle, True) for p, angle in waypoints)
                    and plan.append("transfer", destination, True)):
                plan.route = name
                break
            del plan.moves[restore:]
            plan.min_clearance = gap
        else:
            plan.route, plan.reason = "hold", "no_safe_route"
            return plan
    if not go("lower", task.place, task.final_yaw, True):
        return plan
    if not plan.append("release", plan.current, False, .55):
        return plan
    if not go("retract", task.place+[0., 0., .09], task.final_yaw, False):
        return plan
    plan.append("settle", plan.current, False, .50)
    return plan
