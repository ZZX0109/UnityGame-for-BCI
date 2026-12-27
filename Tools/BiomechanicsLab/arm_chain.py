"""Fixed-shoulder-base rigid links. XYZ = forward, up, right. SI throughout."""
from dataclasses import dataclass
from math import cos, sin

import numpy as np

from elbow import G, number

MODEL = "arm7/1"
CHANNELS = ("shoulderFlexion", "shoulderAbduction", "shoulderRotation",
            "elbowFlexion", "forearmPronation", "wristFlexion", "wristDeviation")
# Same multiplication order as UpperLimbKinematics.ForwardUnchecked, lab geometry.
ORDER = ((1, 0, 2), (3, 4), (5, 6))
LIMITS = np.radians([[-45, 150], [-20, 130], [-90, 90], [0, 145],
                     [-90, 90], [-70, 70], [-35, 35]])
DOWN = np.array([0., -1., 0.])


def vector(values, n, key):
    if not isinstance(values, (tuple, list, np.ndarray)) or len(values) != n:
        raise ValueError(f"{key} needs {n} values")
    return np.array([number(v.item() if isinstance(v, np.generic) else v, key)
                     for v in values], dtype=float)


@dataclass(frozen=True)
class Profile:
    lengths_m: tuple = (.30, .27, .16)
    masses_kg: tuple = (1.9, 1.1, .4)
    radii_m: tuple = (.045, .035, .032)
    com_fraction: tuple = (.45, .43, .5)
    strength_scale: tuple = (1.,) * 7
    support_fraction: float = .80
    support_cap_n: float = 12.
    fatigue_per_s: float = .08
    recovery_per_s: float = .025

    def __post_init__(self):
        for key, n, bound in (("lengths_m", 3, 1), ("masses_kg", 3, 20),
                              ("radii_m", 3, .25), ("com_fraction", 3, 1),
                              ("strength_scale", 7, 5)):
            arr = vector(getattr(self, key), n, key)
            if np.any((arr <= 0) | (arr > bound)):
                raise ValueError(f"{key} values must be in (0, {bound}]")
            object.__setattr__(self, key, tuple(arr.tolist()))
        for key, bound in (("support_fraction", 1), ("support_cap_n", 200),
                           ("fatigue_per_s", 5), ("recovery_per_s", 5)):
            if not 0 <= number(getattr(self, key), key) <= bound:
                raise ValueError(f"{key} outside [0, {bound}]")

    def inertia(self, i):
        # Effective principal inertias about the chosen COM (cylinder approximation).
        m, length, r = self.masses_kg[i], self.lengths_m[i], self.radii_m[i]
        transverse = m * (length * length + 3 * r * r) / 12
        return [transverse, .5 * m * r * r, transverse]


def local_axes(side):
    if type(side) is not int or side not in (1, 2):
        raise ValueError("side must be 1 or 2")
    # The XYZ permutation from Unity is a reflection. Axial vectors also flip sign.
    s = 1 if side == 2 else -1
    return np.array([[0., 0., 1.], [-s, 0., 0.], [0., s, 0.], [0., 0., 1.],
                     [0., s, 0.], [0., 0., 1.], [-s, 0., 0.]])


def rotation(axis, theta):
    x, y, z = axis
    k = np.array([[0., -z, y], [z, 0., -x], [-y, x, 0.]])
    return np.eye(3) + sin(theta) * k + (1 - cos(theta)) * k @ k


def jacobian(axes, origins, point):
    """Inactive (distal) axes must still be zero for an intermediate point."""
    return np.cross(axes, point - origins).T


def pose(profile, side, q):
    q = vector(q, 7, "q_rad")
    if np.any((q < LIMITS[:, 0]) | (q > LIMITS[:, 1])):
        raise ValueError("joint outside engineering ROM")
    local = local_axes(side)
    axes, origins = np.zeros((7, 3)), np.zeros((7, 3))
    joints, rotations = [np.zeros(3)], []
    rot = np.eye(3)
    for length, indices in zip(profile.lengths_m, ORDER):
        for j in indices:
            origins[j] = joints[-1]
            axes[j] = rot @ local[j]
            rot = rot @ rotation(local[j], q[j])
        rotations.append(rot)
        joints.append(joints[-1] + length * (rot @ DOWN))
    return np.stack(joints), rotations, axes, origins


def solve_position(profile, side, target_m, seed):
    """Damped, bounded local IK of hand endpoint position. No orientation target."""
    target = vector(target_m, 3, "target_m")
    if np.linalg.norm(target) > sum(profile.lengths_m) + 1e-8:
        raise ValueError("target outside maximum reach")
    q = vector(seed, 7, "seed")
    for step in range(101):
        joints, _, axes, origins = pose(profile, side, q)
        residual = target - joints[-1]
        error = np.linalg.norm(residual)
        if error < 1e-5 or step == 100:
            break
        jac = jacobian(axes, origins, joints[-1])
        # Freeze coordinates at an active bound that would move further out.
        for _ in range(8):
            direction = jac.T @ np.linalg.solve(jac @ jac.T + .01**2 * np.eye(3), residual)
            blocked = (((q <= LIMITS[:, 0]) & (direction < 0)) |
                       ((q >= LIMITS[:, 1]) & (direction > 0)))
            if not blocked.any():
                break
            jac[:, blocked] = 0
        direction *= min(1., .2 / max(1e-12, np.max(np.abs(direction))))
        for k in range(10):
            candidate = np.clip(q + direction / (2**k), *LIMITS.T)
            if np.linalg.norm(target - pose(profile, side, candidate)[0][-1]) < error:
                q = candidate
                break
        else:
            break
    return dict(q_rad=q.tolist(), error_m=float(error), iterations=step,
                converged=bool(error < 1e-5))


def load(profile, side, q, dq, ddq, payload_kg, support_n):
    """Newton-Euler inverse dynamics projected onto generalized coordinates."""
    if not 0 <= number(payload_kg, "payload_kg") <= 50:
        raise ValueError("invalid payload_kg")
    if not 0 <= number(support_n, "support_n") <= 500:
        raise ValueError("invalid support_n")
    dq = vector(dq, 7, "dq_rad_s")
    ddq = vector(ddq, 7, "ddq_rad_s2")
    if np.max(np.abs(dq)) > 50 or np.max(np.abs(ddq)) > 2000:
        raise ValueError("check angular rates, acceleration and units")
    joints, rotations, axes, origins = pose(profile, side, q)
    omega, alpha, acceleration = np.zeros((3, 3))
    active = np.zeros_like(axes)
    tau = np.zeros(7)
    for i, indices in enumerate(ORDER):
        for j in indices:
            active[j] = axes[j]
            alpha = alpha + axes[j] * ddq[j] + np.cross(omega, axes[j]) * dq[j]
            omega = omega + axes[j] * dq[j]
        link = joints[i+1] - joints[i]
        relative_acc = np.cross(alpha, link) + np.cross(omega, np.cross(omega, link))
        com = joints[i] + profile.com_fraction[i] * link
        force = profile.masses_kg[i] * (acceleration + profile.com_fraction[i] * relative_acc - G * DOWN)
        inertia = rotations[i] @ np.diag(profile.inertia(i)) @ rotations[i].T
        moment = inertia @ alpha + np.cross(omega, inertia @ omega)
        tau += jacobian(active, origins, com).T @ force + active @ moment
        acceleration = acceleration + relative_acc
        if i == 1:
            support = joints[i] + profile.support_fraction * link
            leverage = jacobian(active, origins, support).T @ (-DOWN)
    # A point payload fixed at the distal tip contributes both weight and inertia.
    tau += jacobian(active, origins, joints[-1]).T @ (payload_kg * (acceleration - G * DOWN))
    required = tau - support_n * leverage
    gain = float(leverage @ leverage)
    # This number is strictly a simulated design comparison, never a controller setpoint.
    optimum = 0. if gain < 1e-12 else float(np.clip(tau @ leverage / gain, 0., profile.support_cap_n))
    result = dict(joints_m=joints.tolist(), payload_kg=payload_kg,
                  support_point_m=support.tolist(), support_n=support_n,
                  unassisted_nm=tau.tolist(), required_nm=required.tolist(),
                  support_moment_arm_m=leverage.tolist(),
                  design_support_n=optimum, design_required_nm=(tau - optimum * leverage).tolist())
    return result, axes, origins
