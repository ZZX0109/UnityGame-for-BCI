"""Y-up right-handed metres. +X anatomical left, +Z forward. No hidden pose input."""

from dataclasses import dataclass, asdict
from pathlib import Path
import json
import numpy as np
from trial import Trial, finite, dump


def length(v):
    return float(np.linalg.norm(v))


def unit(v):
    return v / max(length(v), 1e-10)


Y = np.array([0.0, 1.0, 0.0])
Z = np.array([0.0, 0.0, 1.0])
SIDES = {"L": 1.0, "R": -1.0}
MASKS = [
    ("head", "Lwrist", "Rwrist"),
    ("head", "Lwrist", "Rwrist", "pelvis"),
    ("head", "Lwrist", "Rwrist", "pelvis", "Lankle", "Rankle"),
]


@dataclass
class Profile:
    height: float = 1.72
    shoulder: float = 0.38
    upper: tuple = (0.30, 0.30)
    fore: tuple = (0.26, 0.26)
    thigh: tuple = (0.42, 0.42)
    shin: tuple = (0.43, 0.43)
    hand: tuple = (0.17, 0.17)
    pelvis: tuple = (0.0, 0.53, 0.0)
    head: tuple = (0.0, 0.68, 0.0)
    source: str = "default"
    confidence: float = 0.4
    unit: str = "m"
    seated: bool = True

    def __post_init__(self):
        if (
            not finite(asdict(self))
            or self.unit != "m"
            or not 0 <= self.confidence <= 1
            or not 1 < self.height < 2.5
            or not 0.18 < self.shoulder < 0.7
            or len(self.pelvis) != 3
            or len(self.head) != 3
        ):
            raise ValueError("profile")
        for pair in [self.upper, self.fore, self.thigh, self.shin, self.hand]:
            if len(pair) != 2 or not all(0.04 < v < 0.9 for v in pair):
                raise ValueError("length")

    def save(self, path):
        dump(path, asdict(self))

    @classmethod
    def load(cls, path):
        return cls(**json.loads(Path(path).read_text()))

    @classmethod
    def size(cls, f):
        return cls(
            1.72 * f,
            0.38 * f,
            (0.30 * f, 0.295 * f),
            (0.26 * f, 0.265 * f),
            (0.42 * f,) * 2,
            (0.43 * f,) * 2,
            (0.17 * f,) * 2,
            (0.0, 0.53 * f, 0.0),
            (0.0, 0.68 * f, 0.0),
            "synthetic",
            1.0,
        )


def calibrate(neutral):
    def measure(a, b):
        return tuple(length(neutral[s + a] - neutral[s + b]) for s in SIDES)

    root = neutral["pelvis"]
    return Profile(
        shoulder=length(neutral["Lshoulder"] - neutral["Rshoulder"]),
        upper=measure("shoulder", "elbow"),
        fore=measure("elbow", "wrist"),
        thigh=measure("hip", "knee"),
        shin=measure("knee", "ankle"),
        hand=measure("wrist", "hand"),
        pelvis=tuple(root),
        head=tuple(neutral["head"] - root),
        seated=False,
        source="first_frame; height default",
        confidence=0.75,
    )


def chain(a, target, l1, l2, pole):
    d = target - a
    axis = unit(d) if length(d) > 1e-8 else Z
    low = np.sqrt(l1 * l1 + l2 * l2 + 2 * l1 * l2 * np.cos(np.deg2rad(155)))
    r = float(np.clip(length(d), low, l1 + l2))
    along = (l1 * l1 - l2 * l2 + r * r) / (2 * r)
    ortho = pole - axis * (pole @ axis)
    if length(ortho) < 1e-6:
        b = np.eye(3)[np.argmin(abs(axis))]
        ortho = b - axis * (b @ axis)
    joint = a + axis * along + unit(ortho) * np.sqrt(max(l1 * l1 - along * along, 0))
    return joint, a + r * axis, abs(r - length(d))


def check_contacts(j, prev=None, table=0.71):
    flags = []
    for s in SIDES:
        a, b = j[s + "elbow"], j[s + "wrist"]
        for t in np.linspace(0, 1, 7):
            point = a * (1 - t) + b * t - j["pelvis"]
            if 0 < point[1] < 0.47 and length(point[[0, 2]]) < 0.142:
                flags.append(s + "torso")
                break
        if j[s + "knee"][2] > 0.24 and j[s + "knee"][1] + 0.055 > table:
            flags.append(s + "table")
        if min(j[s + "heel"][1], j[s + "toe"][1]) > 0.025:
            flags.append(s + "float")
        if prev is not None and length(a - prev[s + "elbow"]) > 0.16:
            flags.append(s + "flip")
    return flags


class Solver:
    def __init__(self, profile, full=True):
        self.p = profile
        self.full = full
        self.prev = None
        self.trunk = np.zeros(3)
        self.stopped = False

    def solve(self, obs):
        if (
            self.stopped
            or not set(MASKS[0]).issubset(obs)
            or any(np.shape(v) != (3,) for v in obs.values())
            or not finite(obs)
        ):
            self.prev = None
            self.stopped = True
            return None
        p = self.p
        head = obs["head"]
        root = np.array(obs.get("pelvis", p.pelvis))
        if not p.seated and "pelvis" not in obs:
            root = head - np.array(p.head)
        elif self.full and "pelvis" not in obs:
            root += np.clip((head - root - p.head) * 0.22, -0.04, 0.04)
        lean = np.clip(head - root - p.head, -0.24, 0.24)
        self.trunk = 0.65 * self.trunk + 0.35 * lean if self.full else np.zeros(3)
        j = dict(
            pelvis=root,
            head=head,
            spine=root + np.array(p.head) * 0.4 + 0.35 * self.trunk,
            chest=root + np.array(p.head) * 0.72 + 0.8 * self.trunk,
        )
        if "chest" in obs:
            j["chest"] = np.array(obs["chest"])
        errors = {}
        drift = []
        angles = {}
        limits = 0
        for i, (s, sign) in enumerate(SIDES.items()):
            axis = np.array([sign, 0.0, 0.0])
            hip = root + axis * 0.09 * p.height / 1.72
            goal = obs[s + "wrist"]
            shoulder = j["chest"] + axis * p.shoulder / 2
            if self.full:
                gap = length(goal - shoulder) - p.upper[i] - p.fore[i]
                shoulder = shoulder + unit(goal - shoulder) * np.clip(
                    gap + 0.02, 0, 0.045
                )
            j[s + "clavicle"] = j["chest"] + 0.33 * (shoulder - j["chest"])
            j[s + "shoulder"] = shoulder
            j[s + "hip"] = hip
            ankle = obs.get(
                s + "ankle",
                (
                    hip + Z * p.thigh[i] - Y * p.shin[i]
                    if p.seated
                    else hip - Y * (p.thigh[i] + p.shin[i])
                ),
            )
            for start, joint, end, goalpoint, a, b, pole in [
                (
                    shoulder,
                    "elbow",
                    "wrist",
                    goal,
                    p.upper[i],
                    p.fore[i],
                    axis * 0.65 - Y,
                ),
                (hip, "knee", "ankle", ankle, p.thigh[i], p.shin[i], Z),
            ]:
                h, t, res = chain(start, goalpoint, a, b, pole)
                j[s + joint] = h
                j[s + end] = t
                errors[s + end] = res
                drift.extend([abs(length(h - start) - a), abs(length(t - h) - b)])
                angles[s + joint] = float(
                    np.rad2deg(np.arccos(np.clip(unit(h - start) @ unit(t - h), -1, 1)))
                )
                limits += int(angles[s + joint] > 155.00001)
            j[s + "hand"] = (
                j[s + "wrist"] + unit(j[s + "wrist"] - j[s + "elbow"]) * p.hand[i]
            )
            j[s + "heel"] = j[s + "ankle"] - Y * 0.1 * p.height / 1.72 - Z * 0.04
            j[s + "toe"] = j[s + "heel"] + Z * 0.21
        warnings = check_contacts(j, self.prev)
        self.prev = j
        return dict(
            joints=j,
            angles=angles,
            errors=errors,
            limits=limits,
            drift=max(drift),
            flags=warnings,
            unreachable=max(errors.values()) > 0.02,
            uncertainty=(
                "estimated, multiple poses; elbow circle"
                if "chest" not in obs
                else "tracked chest"
            ),
            trunk=self.trunk.copy(),
        )


def reference(p, t, route="combined"):
    root = np.array(p.pelvis)
    f = p.height / 1.72
    lean = {"arm": 0, "combined": 0.075, "trunk": 0.145}[route] * t * f
    j = dict(
        pelvis=root,
        head=root + p.head + Z * lean,
        chest=root + 0.72 * np.array(p.head) + Z * lean * 0.8,
        spine=root + 0.4 * np.array(p.head) + Z * lean * 0.35,
    )
    for i, (s, sign) in enumerate(SIDES.items()):
        axis = np.array([sign, 0.0, 0.0])
        shoulder = j["chest"] + axis * p.shoulder / 2
        hip = root + axis * 0.09 * f
        j[s + "clavicle"] = j["chest"] + axis * p.shoulder / 6
        j[s + "hip"] = hip
        j[s + "shoulder"] = shoulder
        goal = (
            root
            + axis * 0.23 * f
            + Y * (0.20 + 0.08 * t) * f
            + Z * (0.27 + (0.205 * t if s == "R" else 0)) * f
        )
        j[s + "elbow"], j[s + "wrist"], _ = chain(
            shoulder, goal, p.upper[i], p.fore[i], axis * 0.55 - Y
        )
        j[s + "hand"] = (
            j[s + "wrist"] + unit(j[s + "wrist"] - j[s + "elbow"]) * p.hand[i]
        )
        j[s + "knee"] = hip + Z * p.thigh[i]
        j[s + "ankle"] = j[s + "knee"] - Y * p.shin[i]
        j[s + "heel"] = j[s + "ankle"] - Y * 0.1 * f - Z * 0.04
        j[s + "toe"] = j[s + "heel"] + Z * 0.21
    return j


def errors(result, truth, observed):
    j = result["joints"]
    hidden = sorted(truth.keys() & j.keys() - set(observed))
    shift = j["pelvis"] - truth["pelvis"]
    return dict(
        world=np.mean([length(j[k] - truth[k]) for k in hidden]),
        root_aligned=np.mean([length(j[k] - truth[k] - shift) for k in hidden]),
        n_hidden=len(hidden),
        wrist=max(result["errors"][s + "wrist"] for s in SIDES),
    )


def simulate(
    fault=False, baseline=False, scale=1.0, level=0, route="combined", record=True
):
    p = Profile.size(scale)
    solver = Solver(p, not baseline)
    tr = Trial("E", "reach", condition="loss" if fault else route)
    series = []
    slip = jump = 0
    prev = None
    for i in range(31):
        truth = reference(p, i / 30, route)
        obs = {k: truth[k] for k in MASKS[level]}
        if fault and i == 15:
            obs.pop("Rwrist")
        r = solver.solve(obs)
        if r is None:
            tr.log(i * 20, {}, "STOP", "lost wrist")
            break
        e = errors(r, truth, obs)
        series.append(e)
        if prev:
            slip = max(
                slip,
                *(length(prev[s + "heel"] - r["joints"][s + "heel"]) for s in SIDES),
            )
            jump = max(jump, length(r["joints"]["Rwrist"] - prev["Rwrist"]))
        prev = r["joints"]
        if record:
            tr.log(
                i * 20,
                dict(**r, **e, reference=truth),
                observed=list(obs),
                estimated=sorted(r["joints"].keys() - obs.keys()),
                assist="constrained" if not baseline else "two-bone",
            )
    avg = float(np.mean([e["world"] for e in series]))
    mx = max(e["wrist"] for e in series)
    ok = (
        not tr.stopped
        and avg <= 0.08
        and mx <= 0.02
        and r["drift"] <= 0.001
        and not r["limits"]
        and not r["flags"]
    )
    if record and not tr.stopped:
        tr.finish("success" if ok else "failed", "pose_tolerance")
    return tr, dict(
        ok=bool(ok),
        mpjpe=avg,
        max_wrist=mx,
        tracked=len(series),
        foot_slip=slip,
        jump=jump,
    )


def demo(fault=False, baseline=False, seed=1):
    return simulate(fault, baseline)[0]
