"""Reduced Hill-type antagonists. All coefficients describe synthetic actuators."""
from dataclasses import dataclass

import numpy as np

from arm_chain import CHANNELS, LIMITS, vector
from elbow import number


# Each coordinate has a positive and a negative group. Radii and slack geometry
# are idealized; the visualization offsets are NOT the force application model.
RADIUS = np.repeat([.030, .026, .018, .026, .012, .014, .010], 2)
MOMENT = RADIUS * np.tile([1., -1.], 7)
OPTIMAL = np.repeat([.18, .15, .14, .14, .11, .10, .09], 2)
FMAX = np.array([1100., 900., 1000., 900., 650., 650., 1050., 900.,
                 420., 380., 460., 410., 400., 360.])
MID = np.repeat(LIMITS.mean(axis=1), 2)
TOLERANCE_NM = .05
RISE_S, FALL_S = .030, .060


@dataclass(frozen=True)
class Calibration:
    """Explicit, local flexor/extensor EMG normalization for the elbow only."""
    rest_uv: tuple
    reference_uv: tuple
    weight: float
    side: int
    electrode_site: str

    def __post_init__(self):
        for key in ("rest_uv", "reference_uv"):
            value = vector(getattr(self, key), 2, key)
            object.__setattr__(self, key, tuple(value.tolist()))
        if (min(self.rest_uv) < 0 or max(self.reference_uv) > 1e6
                or np.any(np.array(self.reference_uv) <= self.rest_uv)
                or not 0 < number(self.weight, "weight") <= 1
                or type(self.side) is not int or self.side not in (1, 2)
                or not isinstance(self.electrode_site, str) or not self.electrode_site.strip()):
            raise ValueError("invalid EMG calibration")


def emg_drive(emg, cal, side, t_s):
    """One pre-aligned RMS pair or a pre-filtered window ending exactly at t_s."""
    if not isinstance(emg, dict) or not isinstance(cal, Calibration):
        raise ValueError("EMG needs explicit samples and calibration")
    if (type(emg.get("side")) is not int or emg["side"] != side or cal.side != side
            or emg.get("electrode_site") != cal.electrode_site or emg.get("quality") != "ok"
            or number(emg["t_s"], "emg time") != t_s):
        raise ValueError("EMG side, site, timestamp or quality mismatch")
    if "window_uv" in emg:
        fs = number(emg["sample_hz"], "sample_hz")
        rows = emg["window_uv"]
        if ("rms_uv" in emg or not isinstance(rows, list) or not 200 <= fs <= 10000
                or not .02 <= len(rows) / fs <= .25):
            raise ValueError("need one 20..250 ms EMG window")
        values = np.stack([vector(row, 2, "window_uv") for row in rows])
        if np.max(np.abs(values)) > 1e6:
            raise ValueError("check EMG units")
        rms = np.sqrt(np.mean((values - values.mean(axis=0))**2, axis=0))
    else:
        rms = vector(emg["rms_uv"], 2, "rms_uv")
        if min(rms) < 0 or max(rms) > 1e6:
            raise ValueError("invalid EMG RMS")
    level = (rms - cal.rest_uv) / (np.array(cal.reference_uv) - cal.rest_uv)
    return np.clip(level, 0., 1.), bool(np.any((level < 0) | (level > 1)))


class Drive:
    """Integrate the previous interval before applying this frame's excitation."""
    def __init__(self, profile):
        self.profile = profile
        self.activation = np.zeros(14)
        self.fatigue = np.zeros(14)
        self.excitation = None

    def _advance(self, dt):
        if self.excitation is None:
            if dt != 0:
                raise ValueError("first frame requires dt=0")
            return
        if not 0 < number(dt, "dt") <= .100000001:
            raise ValueError("non-contiguous sampling")
        a = self.activation
        self.fatigue = self._next_fatigue(dt)
        tau = np.where(self.excitation >= a, RISE_S, FALL_S)
        self.activation = self.excitation + (a - self.excitation) * np.exp(-dt / tau)

    def _next_fatigue(self, dt):
        a = self.activation
        deplete = self.profile.fatigue_per_s * a
        recover = self.profile.recovery_per_s * (1 - a)
        rate = deplete + recover
        limit = np.divide(deplete, rate, out=np.zeros_like(a), where=rate > 0)
        return limit + (self.fatigue - limit) * np.exp(-dt * rate)

    def _hill(self, q, dq, fatigue):
        length = OPTIMAL - MOMENT * (np.repeat(q, 2) - MID)
        speed = -MOMENT * np.repeat(dq, 2)
        relative = length / OPTIMAL
        v = speed / (10 * OPTIMAL)  # positive means lengthening
        fl = np.exp(-((relative - 1) / .45)**2)
        shortening = np.clip(v, -1., 0.)
        eccentric = np.maximum(v, 0.)
        fv = np.where(v <= 0, (1 + shortening) / (1 - 4 * shortening),
                      1 + .4 * eccentric / (.1 + eccentric))
        f0 = FMAX * np.repeat(self.profile.strength_scale, 2)
        capacity = f0 * fl * fv * (1 - fatigue)
        passive = f0 * .15 * (np.maximum(0., relative - 1) / .3)**2
        return length, speed, capacity, passive

    def preview_excitation(self, dt, q, dq, required):
        """Synthetic feedforward benchmark only. Needs the next planned target."""
        _, _, capacity, passive = self._hill(q, dq, self._next_fatigue(dt))
        a = self.activation
        lo = a * np.exp(-dt / FALL_S)
        hi = 1 - (1 - a) * np.exp(-dt / RISE_S)
        # Even zero excitation leaves some force. Add one agonist per coordinate
        # to compensate for the opposite group's unavoidable residual activation.
        minimum = passive + capacity * lo
        gap = np.array(required) - (MOMENT * minimum).reshape(7, 2).sum(axis=1)
        add = np.maximum(0., np.repeat(gap, 2) * np.sign(MOMENT))
        target = np.minimum(hi, lo + add / np.maximum(1e-12, RADIUS * capacity))
        tau = np.where(target >= a, RISE_S, FALL_S)
        self.excitation = np.clip(a + (target - a) / (-np.expm1(-dt / tau)), 0., 1.)
        return self.excitation

    def evaluate(self, dt, q, dq, required, axes, origins, joints_m, emg=None, weight=0.):
        self._advance(dt)
        length, speed, capacity, passive = self._hill(q, dq, self.fatigue)
        remaining = np.array(required) - (MOMENT * passive).reshape(7, 2).sum(axis=1)
        wanted = np.maximum(0., np.repeat(remaining, 2) * np.sign(MOMENT))
        available = RADIUS * capacity
        feasible = bool(np.all(wanted <= available + 1e-9))
        u = np.minimum(1., wanted / np.maximum(1e-12, available))
        if emg is not None:
            u[6:8] = (1 - weight) * u[6:8] + weight * emg
        if self.excitation is None:
            self.activation = u.copy()  # assume pre-held first sample, fresh muscle
        self.excitation = u
        force = passive + capacity * self.activation
        residual = required - (force * MOMENT).reshape(7, 2).sum(axis=1)
        muscles = []
        directions = np.diff(joints_m, axis=0) / np.array(self.profile.lengths_m)[:, None]
        for i in range(14):
            j = i // 2
            # Draw a glyph parallel to the adjacent segment, with separate
            # colors/offsets for each polar pair; not anatomical attachment points.
            stem = (0, 0, 0, 1, 1, 2, 2)[j]
            root = origins[j]
            direction = directions[stem]
            normal = np.cross(axes[j], direction)
            if np.linalg.norm(normal) < .1:
                normal = axes[0 if stem == 0 else 3]
            offset = normal / np.linalg.norm(normal) * MOMENT[i]
            span = self.profile.lengths_m[stem]
            line = [root + offset + f * span * direction for f in (.04, .86)]
            muscles.append(dict(name=CHANNELS[j] + ("+" if i % 2 == 0 else "-"),
                                joint=j, line_m=np.array(line).tolist(), moment_arm_m=float(MOMENT[i]),
                                length_m=float(length[i]), speed_m_s=float(speed[i]),
                                excitation=float(u[i]), activation=float(self.activation[i]),
                                fatigue=float(self.fatigue[i]), force_n=float(force[i]),
                                passive_n=float(passive[i]), capacity_n=float(capacity[i])))
        return dict(muscles=muscles, feasible=feasible, residual_nm=residual.tolist(),
                    balanced=bool(np.max(np.abs(residual)) <= TOLERANCE_NM))
