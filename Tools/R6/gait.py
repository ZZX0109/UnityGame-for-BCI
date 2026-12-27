"""Causal standing priors for the sparse IK. Only actual tracked markers are observations."""

import sys
from pathlib import Path
import numpy as np
from sparse import Sparse, evaluate
from heading import horizontal
from body import Y, chain, check_contacts, unit, length
from mask_audit import study
from trial import dump, revision


class SupportIK(Sparse):
    def __init__(self, cfg, *, swing=True, terrain=True, align=True, dynamic=True):
        super().__init__(cfg)
        self.scale = cfg["scale"]
        self.swing = swing
        self.terrain = terrain
        self.align = align
        self.dynamic = dynamic
        self.tracking = None
        self.vel = np.zeros(3)
        self.away = np.zeros(3)
        self.last_clock = None
        self.neutral_y = cfg["head"][1]
        self.initial = {k: v.copy() for k, v in self.bind.items()}

    def bend(self, fw, motion):
        return 0.09 * fw + 0.60 * motion * self.away

    def solve(self, obs, confidence=1.0):
        if (
            not {"head", "Lwrist", "Rwrist"} <= set(obs)
            or self.seat is not None
            or "Lankle" in obs
        ):
            self.tracking = None
            self.bind = {k: v.copy() for k, v in self.initial.items()}
            return super().solve(obs, confidence)
        prev = self.prev
        s = self.scale
        h = np.array(obs["head"])
        root = obs.get("pelvis", h)
        dt = (
            (self.last_ms - self.last_clock) * 0.001
            if self.last_clock is not None and self.last_ms > self.last_clock
            else 1 / 120
        )
        self.last_clock = self.last_ms
        reset = self.tracking is None or self.lost or dt > 0.08
        if reset:
            self.vel.fill(0)
            self.away.fill(0)
        else:
            change = horizontal(root - self.tracking) / dt
            self.vel += (1 - np.exp(-dt / 0.13)) * (change - self.vel)
        self.tracking = np.array(root, copy=True)
        speed = length(self.vel)
        walk = float(np.clip((speed / s - 0.18) / 0.8, 0, 1))
        fw = np.cross(self.left, Y)
        center = (obs["Lwrist"] + obs["Rwrist"]) / 2
        # Arms hanging near the hips give a weak horizontal proxy for trunk flexion.
        down = np.clip(((h - center) @ Y / s - 0.50) / 0.22, 0, 1)
        lead = horizontal(h - center) / s
        self.away += (1 - np.exp(-dt / 0.10)) * (
            down * unit(lead) * min(0.18, length(lead)) - self.away
        )
        if "pelvis" not in obs:
            # Ignore wrist offsets in quasi-static reaching. Travel direction still
            # requires agreement with the tracked wrist axis before aligning yaw.
            motion = np.clip((speed / s - 0.45) / 0.65, 0, 1) if self.dynamic else 1.0
            bend = self.bend(fw, motion)
            # Keep a fixed trunk length while bending.
            trunk = (
                np.array(
                    [
                        bend @ self.left,
                        np.sqrt(
                            (0.65**2 + 0.09**2 if self.terrain else 0.68**2)
                            - bend @ bend
                        ),
                        bend @ fw,
                    ]
                )
                * s
            )
            for key, r in [
                ("head", 1),
                ("spine", 0.18),
                ("chest", 0.54),
                ("Lshoulder", 0.66),
                ("Rshoulder", 0.66),
            ]:
                self.bind[key] = self.initial[key] + r * (trunk - self.initial["head"])
        if self.align and walk and fw @ self.vel > 0:
            if self.terrain:
                walk *= max(0.0, float(fw @ unit(self.vel))) ** 4
            self.left = unit(self.left + walk * unit(np.cross(Y, self.vel)))
        r = super().solve(obs, confidence)
        if r is None:
            return None
        j = r["joints"]
        fw = np.cross(self.left, Y)
        fore = (obs["Lwrist"] - obs["Rwrist"]) @ fw
        # Contralateral arm swing is informative only for forward walking with lowered arms.
        stride = 0.0
        if self.swing:
            stride = (
                down
                * walk
                * float(np.clip(fw @ unit(self.vel), 0, 1))
                * float(np.clip(fore * 0.65, -0.25 * s, 0.25 * s))
            )
        for i, k in enumerate("LR"):
            hip = j[k + "hip"]
            a, b = self.p.thigh[i], self.p.shin[i]
            d = (2 * i - 1) * stride
            offset = (d - 0.04 * s) * fw
            # Allow a shallow knee bend and shorten the vertical projection on long strides.
            reach = np.sqrt(max(0, (a + b - 0.009 * s) ** 2 - offset @ offset))
            depression = np.clip((self.neutral_y - h[1]) / s - 0.06, 0, 0.18)
            if self.terrain:
                # Head height alone cannot distinguish a change of terrain from squatting.
                # Use the calibrated vertical projection and a small symmetric base of support.
                offset = (d - 0.08 * s) * fw + (0.025 * s * (1 - 2 * i)) * self.left
                reach = min(
                    0.78 * s, np.sqrt(max(0, (a + b - 0.01 * s) ** 2 - offset @ offset))
                )
                depression = 0.0
            goal = hip + offset - (reach - depression * s) * Y
            if prev is not None and not self.lost and dt < 0.08:
                old = prev[k + "ankle"]
                if length(old - goal) < 0.10 * s:
                    goal += np.exp(-dt / 0.035) * (old - goal)
            knee, ankle, _ = chain(hip, goal, a, b, fw)
            j[k + "knee"], j[k + "ankle"] = knee, ankle
            j[k + "toe"] = ankle + (0.18 * fw - 0.06 * Y) * s
            j[k + "heel"] = j[k + "toe"] - 0.21 * fw * s
            r["angles"][k + "knee"] = float(
                np.degrees(
                    np.arccos(np.clip(unit(knee - hip) @ unit(ankle - knee), -1, 1))
                )
            )
            r["drift"] = max(
                r["drift"], abs(length(knee - hip) - a), abs(length(ankle - knee) - b)
            )
            r["errors"].pop(k + "ankle", None)
        r.update(
            limits=sum(x > 155.00001 for x in r["angles"].values()),
            flags=check_contacts(j, prev),
            estimated_legs=True,
        )
        return r


class TravelIK(SupportIK):
    """Short horizon forward lean. No side detection from a hidden stance foot."""

    def __init__(self, cfg, *, stance=True):
        super().__init__(cfg)
        self.stance = stance
        self.planted = {}

    def bend(self, fw, motion):
        return 0.09 * fw + 0.075 * min(1.6, length(self.vel) / self.scale) * unit(
            self.vel
        )

    def solve(self, obs, confidence=1.0):
        before = self.prev
        reset = (
            self.tracking is None
            or self.lost
            or (self.last_clock is not None and self.last_ms - self.last_clock > 80)
        )
        r = super().solve(obs, confidence)
        if not r or not r.get("estimated_legs") or reset:
            self.planted.clear()
            return r
        j = r["joints"]
        if self.stance:
            for i, name in enumerate("LR"):
                hip = j[name + "hip"]
                goal = j[name + "ankle"]
                # Smooth short stance intervals with a bounded world-space anchor.
                # Do not force a flat global floor in a multi-level scene.
                fixed = self.planted.get(name, goal)
                radius = 0.055 * self.scale
                delta = goal - fixed
                fixed = goal - unit(delta) * min(radius, length(delta))
                self.planted[name] = fixed.copy()
                target = goal + 0.65 * confidence * (fixed - goal)
                a, b = self.p.thigh[i], self.p.shin[i]
                mid, end, _ = chain(hip, target, a, b, np.cross(self.left, Y))
                for k in ("toe", "heel"):
                    j[name + k] += end - goal
                j[name + "knee"], j[name + "ankle"] = mid, end
                r["angles"][name + "knee"] = float(
                    np.rad2deg(
                        np.arccos(np.clip(unit(mid - hip) @ unit(end - mid), -1, 1))
                    )
                )
                r["drift"] = max(
                    r["drift"], abs(length(mid - hip) - a), abs(length(end - mid) - b)
                )
            r.update(
                flags=check_contacts(j, before),
                limits=sum(a > 155.00001 for a in r["angles"].values()),
            )
        return r


if __name__ == "__main__":
    folder = Path(sys.argv[1])
    extra = [
        (
            "support",
            lambda cfg: SupportIK(cfg, swing=False, terrain=False, dynamic=False),
        ),
        ("swing", lambda cfg: SupportIK(cfg, terrain=False, dynamic=False)),
        (
            "terrain",
            lambda cfg: SupportIK(cfg, align=False, swing=False, dynamic=False),
        ),
        ("aligned", lambda cfg: SupportIK(cfg, dynamic=False)),
        ("dynamic", SupportIK),
    ]
    rows = {
        code: evaluate(folder, code, include_old=False, extra=extra)
        for code in ["01", "11"]
    }
    dump(
        sys.argv[2],
        dict(sha=revision(), motions=rows, faults=study(folder, factory=SupportIK)),
    )
