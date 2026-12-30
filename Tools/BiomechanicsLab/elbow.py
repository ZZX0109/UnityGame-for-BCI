"""One fixed shoulder, one elbow hinge. SI units. All defaults are synthetic."""
from dataclasses import dataclass
from math import atan2, cos, hypot, isfinite, radians, sin

VERSION = "elbow-planar/1"
MAX_Q = radians(145)
G = 9.80665


def number(value, name):
    if type(value) not in (int, float) or not isfinite(value):
        raise ValueError(f"{name} must be a finite number")
    return value


def angle(q):
    if not 0 <= number(q, "elbow_rad") <= MAX_Q:
        raise ValueError("elbow outside model ROM (0..145 degrees)")
    return q


@dataclass(frozen=True)
class Arm:
    length_m: float = 0.26
    forearm_kg: float = 1.1
    forearm_com_fraction: float = 0.43
    hand_kg: float = 0.4
    hand_com_offset_m: float = 0.08

    def __post_init__(self):
        for k, v in vars(self).items():
            if number(v, k) <= 0:
                raise ValueError(f"{k} must be positive")
        if self.forearm_com_fraction > 1 or self.length_m > 1 or self.hand_com_offset_m > 0.4:
            raise ValueError("invalid COM or segment lengths, expected metres")

    @property
    def reach_m(self):
        return self.length_m + self.hand_com_offset_m

    def fk(self, q, distance=None):
        """+x forward, +y up, zero is vertically down. Origin at the elbow."""
        angle(q)
        d = self.length_m if distance is None else number(distance, "distance_m")
        if not 0 <= d <= self.reach_m:
            raise ValueError("force point outside forearm/hand model")
        return (d * sin(q), -d * cos(q))

    def ik(self, x, y):
        if abs(hypot(number(x, "x_m"), number(y, "y_m")) - self.length_m) > 1e-7:
            raise ValueError("unreachable wrist target")
        return angle(atan2(x, -y))

    def jacobian(self, q):
        x, y = self.fk(q)
        return (-y, x)

    def damped_step(self, q, dx, dy, damping=0.01):
        """One damped least-squares increment for a desired wrist displacement."""
        if number(damping, "damping") < 0:
            raise ValueError("negative damping")
        jx, jy = self.jacobian(q)
        denom = jx * jx + jy * jy + damping * damping
        if denom < 1e-12:
            raise ValueError("singular Jacobian")
        return angle(q + (jx * number(dx, "dx") + jy * number(dy, "dy")) / denom)

    def gravity_nm(self, q):
        return G * sin(angle(q)) * (
            self.forearm_kg * self.length_m * self.forearm_com_fraction
            + self.hand_kg * self.reach_m)

    def demand(self, q, forces):
        """Required flexion torque. An explicitly empty list denotes zero applied forces."""
        if not isinstance(forces, list):
            raise ValueError("external forces unknown")
        gravity = self.gravity_nm(q)
        external = 0.0
        for f in forces:
            if not isinstance(f, dict) or set(f) != {"along_m", "fx_n", "fy_n"}:
                raise ValueError("expected along_m, fx_n and fy_n in the elbow plane")
            x, y = self.fk(q, number(f["along_m"], "along_m"))
            external += x * number(f["fy_n"], "fy_n") - y * number(f["fx_n"], "fx_n")
        return {"gravity_nm": gravity, "external_nm": external,
                "required_nm": number(gravity - external, "required_nm")}


@dataclass(frozen=True)
class Path:
    name: str
    length_at_zero_m: float
    radius_m: float
    modulation_m: float
    capacity_n: float

    def geometry(self, q):
        """Idealized wrapping radius. Signed moment arm = -d(length)/dq."""
        angle(q)
        length = self.length_at_zero_m - self.radius_m * q - self.modulation_m * (1 - cos(q))
        radius = self.radius_m + self.modulation_m * sin(q)
        if length <= 0 or self.capacity_n <= 0:
            raise ValueError("invalid muscle parameters")
        return length, radius


# Six conceptual elbow paths, inspired by the Arm26 grouping only. No subject parameters.
PATHS = (
    Path("BIClong", 0.36, 0.026, 0.014, 350),
    Path("BICshort", 0.33, 0.024, 0.010, 300),
    Path("BRA", 0.16, 0.018, 0.008, 450),
    Path("TRIlong", 0.29, -0.018, -0.005, 430),
    Path("TRIlat", 0.20, -0.016, -0.003, 380),
    Path("TRImed", 0.17, -0.013, -0.003, 310),
)


def balance(q, required_nm, paths=PATHS):
    """Minimize sum of squared capacity fractions subject to bounds and torque."""
    sign = 1 if number(required_nm, "required_nm") >= 0 else -1
    geo = [muscle.geometry(q) for muscle in paths]
    weights = [max(0, sign * r * muscle.capacity_n)
               for (_, r), muscle in zip(geo, paths)]
    frac = [0.0] * len(paths)
    active = [i for i, w in enumerate(weights) if w > 0]
    remaining = abs(required_nm)
    while active and remaining > 0:
        scale = remaining / sum(weights[i] ** 2 for i in active)
        limited = [i for i in active if scale * weights[i] > 1]
        if not limited:
            for i in active:
                frac[i] = scale * weights[i]
            break
        for i in limited:
            frac[i] = 1.0
            remaining -= weights[i]
            active.remove(i)
    allocation = []
    for muscle, (length, radius), part in zip(paths, geo, frac):
        force = muscle.capacity_n * part
        allocation.append({"name": muscle.name, "length_m": length, "moment_arm_m": radius,
                           "fraction": part, "model_force_n": force, "torque_nm": force * radius})
    residual = required_nm - sum(p["torque_nm"] for p in allocation)
    ok = abs(residual) <= 1e-8
    return {"balanced": ok, "residual_nm": residual, "paths": allocation if ok else None}


def scenario(arm, q, payload_kg, support_m, support_n):
    """Downward payload at hand COM, upward support at the indicated point."""
    angle(q)
    if min(number(payload_kg, "payload_kg"), number(support_n, "support_n")) < 0:
        raise ValueError("payload and upward support must be nonnegative")
    if not 0 <= number(support_m, "support_m") <= arm.length_m:
        raise ValueError("support must act on the forearm")
    return [{"along_m": arm.reach_m, "fx_n": 0, "fy_n": -payload_kg * G},
            {"along_m": support_m, "fx_n": 0, "fy_n": support_n}]
