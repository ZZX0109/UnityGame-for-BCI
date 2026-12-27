"""Exploratory moving-body IK using only current sparse observations and neutral pose."""

import sys
from pathlib import Path
import numpy as np
from trial import finite, dump, revision
from body import calibrate, length, unit, chain, check_contacts, MASKS, Y
from mocap import evaluate


def horizontal(v):
    return v - Y * (v @ Y)


def axes(left):
    return np.stack((left, Y, np.cross(left, Y)), axis=1)


class Moving:
    def __init__(self, neutral):
        self.p = calibrate(neutral)
        self.left = unit(horizontal(neutral["Lshoulder"] - neutral["Rshoulder"]))
        if length(self.left) < 0.9:
            raise ValueError("invalid neutral orientation")
        frame = axes(self.left)
        self.bind = {k: frame.T @ (v - neutral["pelvis"]) for k, v in neutral.items()}
        self.prev = None
        self.stopped = False

    def solve(self, obs):
        if (
            self.stopped
            or set(obs) not in [set(m) for m in MASKS]
            or not finite(obs)
            or any(np.shape(p) != (3,) for p in obs.values())
        ):
            self.stopped = True
            self.prev = None
            return None
        p = self.p
        # When wrists or feet cross, reject the reversed axis instead of flipping.
        suggestion = 2 * self.left
        for name in ("wrist", "ankle"):
            if "L" + name not in obs:
                continue
            side = horizontal(obs["L" + name] - obs["R" + name])
            ratio = length(side) / max(
                0.05, length(horizontal(self.bind["L" + name] - self.bind["R" + name]))
            )
            if side @ self.left > 0 and length(side) > 0.075:
                suggestion += unit(side) * min(ratio, 1 / ratio)
        self.left = unit(suggestion)
        frame = axes(self.left)
        fwd = frame[:, 2]
        root = obs.get("pelvis", obs["head"] - frame @ self.bind["head"])
        lean = obs["head"] - root - frame @ self.bind["head"]
        j = dict(pelvis=root, head=obs["head"])
        for name in ("spine", "chest", "Lshoulder", "Rshoulder", "Lhip", "Rhip"):
            v = self.bind[name]
            j[name] = (
                root + frame @ v + lean * np.clip(v[1] / self.bind["head"][1], 0, 1)
            )
        limits = 0
        errors = {}
        angles = {}
        drift = []
        for i, s in enumerate("LR"):
            side = self.left * (1 - 2 * i)
            shoulder = j[s + "shoulder"]
            wrist = obs[s + "wrist"]
            gap = wrist - shoulder
            shoulder += unit(gap) * np.clip(
                length(gap) - p.upper[i] - p.fore[i], 0, 0.045
            )
            ankle = obs.get(s + "ankle", root + frame @ self.bind[s + "ankle"])
            for anchor, joint, end, goal, a, b, pole in [
                (
                    shoulder,
                    "elbow",
                    "wrist",
                    wrist,
                    p.upper[i],
                    p.fore[i],
                    0.5 * side - 0.6 * Y - fwd,
                ),
                (j[s + "hip"], "knee", "ankle", ankle, p.thigh[i], p.shin[i], fwd),
            ]:
                mid, point, res = chain(anchor, goal, a, b, pole)
                j[s + joint], j[s + end] = mid, point
                drift.extend(
                    [abs(length(mid - anchor) - a), abs(length(point - mid) - b)]
                )
                errors[s + end] = res
                angle = float(
                    np.rad2deg(
                        np.arccos(
                            np.clip(unit(mid - anchor) @ unit(point - mid), -1, 1)
                        )
                    )
                )
                limits += int(angle > 155.00001)
                angles[s + joint] = angle
            j[s + "hand"] = (
                j[s + "wrist"] + unit(j[s + "wrist"] - j[s + "elbow"]) * p.hand[i]
            )
            foot = j[s + "ankle"] + frame @ (
                self.bind[s + "toe"] - self.bind[s + "ankle"]
            )
            j[s + "toe"] = foot
            j[s + "heel"] = foot - 0.21 * fwd
        flags = check_contacts(j, self.prev)
        self.prev = j
        return dict(
            joints=j,
            angles=angles,
            errors=errors,
            flags=flags,
            limits=limits,
            drift=max(drift),
            unreachable=max(errors.values()) > 0.02,
            uncertainty="inferred bilateral axis",
        )


def run(folder, path):
    folder = Path(folder)
    results = dict(sha=revision(), scope="exploratory reuse only")
    for code in ("01", "11"):
        rows = evaluate(
            folder / (code + ".asf"), folder / (code + "_01.amc"), factory=Moving
        )
        results[code] = rows
        dump(path, results)
        print(
            code, [(r["level"], r["world_m"], r["wrist_m"]) for r in rows], flush=True
        )


if __name__ == "__main__":
    run(*sys.argv[1:])
