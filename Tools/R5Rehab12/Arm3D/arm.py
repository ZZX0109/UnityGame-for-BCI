"""Original generic 6R arm model. Metres, radians, world Z up, column vectors."""
from dataclasses import dataclass
from math import acos, atan2, cos, pi, sin, sqrt

import numpy as np

H, UPPER, FORE, TOOL = .180, .300, .280, .120
SHOULDER = np.array([0., 0., H])
LOW = np.array([-2.50, -.50, -2.75, -2.30, -1.42, -2.90])
HIGH = np.array([2.50, 2.25, -.12, 2.30, 1.42, 2.90])
EFFORT = np.array([35., 42., 24., 9., 6., 5.])
VELOCITY = np.array([1.35, 1.25, 1.40, 1.50, 1.50, 1.70])
AXES = ((0, 0, 1), (0, -1, 0), (0, -1, 0), (0, -1, 0), (1, 0, 0), (0, 0, 1))
OPEN = .050  # opening / 2
JAW_W = .012
PAD = np.array([JAW_W, .050, .074])
PALM = np.array([.128, .048, .032])
PALM_Z = -.047
PAYLOAD_HEIGHT = .10
VERSION = "generic-6r/1"


def rx(a):
    c, s = cos(a), sin(a)
    return np.array([[1., 0., 0.], [0., c, -s], [0., s, c]])


def ry(a):
    c, s = cos(a), sin(a)
    return np.array([[c, 0., s], [0., 1., 0.], [-s, 0., c]])


def rz(a):
    c, s = cos(a), sin(a)
    return np.array([[c, -s, 0.], [s, c, 0.], [0., 0., 1.]])


def log_rotation(r):
    """SO(3) logarithm, including the antipodal case with a vanishing skew part."""
    skew = np.array([r[2, 1]-r[1, 2], r[0, 2]-r[2, 0], r[1, 0]-r[0, 1]])*.5
    angle = atan2(np.linalg.norm(skew), np.clip((np.trace(r)-1.)*.5, -1., 1.))
    if angle < 1e-8:
        return skew
    if pi-angle < 1e-5:
        axis = np.linalg.eigh((r+r.T)*.5)[1][:, -1]
        return angle*axis*(-1 if np.dot(axis, skew) < 0 else 1)
    return skew*(angle/sin(angle))


def fk(q, jacobian=False):
    yaw, shoulder, elbow, pitch, roll, spin = q
    base = rz(yaw)
    e = SHOULDER + UPPER*(base @ ry(-shoulder))[:, 0]
    w = e + FORE*(base @ ry(-shoulder-elbow))[:, 0]
    frame = base @ ry(-shoulder-elbow-pitch)
    tilted = frame @ rx(roll)
    rotation = tilted @ rz(spin)
    tcp = w-TOOL*rotation[:, 2]
    if not jacobian:
        return tcp, rotation
    origins = np.array([SHOULDER, SHOULDER, e, w, w, w])
    y = -base[:, 1]
    axes = np.array([base[:, 2], y, y, y, frame[:, 0], tilted[:, 2]])
    return tcp, rotation, np.column_stack((np.cross(axes, tcp-origins), axes)).T


def seed_pose(p, r):
    """Elbow-up seed for the wrist centre. Roll and pitch are refined by IK."""
    x, y, z = p+TOOL*r[:, 2]-SHOULDER
    radius = sqrt(x*x+y*y)
    yaw = atan2(y, x)
    elbow = -acos(np.clip((radius*radius+z*z-UPPER**2-FORE**2)/(2*UPPER*FORE), -1., 1.))
    shoulder = atan2(z, radius)-atan2(FORE*sin(elbow), UPPER+FORE*cos(elbow))
    spin = atan2(r[1, 0], r[0, 0])-yaw
    return np.array([yaw, shoulder, elbow, -shoulder-elbow, 0., atan2(sin(spin), cos(spin))])


@dataclass
class Solution:
    reason: str
    q: np.ndarray | None = None
    iterations: int = 0
    position_mm: float | None = None
    angle_deg: float | None = None


def ik(target, rotation, initial=None, max_iter=72):
    """Bounded weighted DLS with backtracking and explicit failure reasons."""
    p, r = np.asarray(target, float), np.asarray(rotation, float)
    if (p.shape != (3,) or r.shape != (3, 3) or not np.isfinite(p).all()
            or not np.isfinite(r).all() or np.linalg.norm(r.T@r-np.eye(3)) > 1e-6
            or abs(np.linalg.det(r)-1) > 1e-6):
        return Solution("invalid_pose")
    radius = np.linalg.norm(p+TOOL*r[:, 2]-SHOULDER)
    if radius > UPPER+FORE+1e-7 or radius < abs(UPPER-FORE)-1e-7:
        return Solution("unreachable")
    q = seed_pose(p, r) if initial is None else np.asarray(initial, float)
    if q.shape != (6,) or not np.isfinite(q).all():
        return Solution("invalid_seed")
    q = np.clip(q, LOW, HIGH)
    orientation_weight = .16
    for step in range(max_iter+1):
        xyz, frame, j = fk(q, True)
        dv, dr = p-xyz, log_rotation(r@frame.T)
        mm, deg = np.linalg.norm(dv)*1000., np.degrees(np.linalg.norm(dr))
        if mm < .08 and deg < .025:
            return Solution("ok", q, step, mm, deg)
        if step == max_iter:
            return Solution("iteration_limit", None, step, mm, deg)
        error = np.concatenate((dv, orientation_weight*dr))
        j[3:] *= orientation_weight
        smallest = np.linalg.svd(j, compute_uv=False)[-1]
        damping = .002 + max(.0, .018-smallest)
        dq = np.linalg.solve(j.T@j+damping**2*np.eye(6), j.T@error)
        dq *= min(1., .18/max(np.linalg.norm(dq), 1e-12))
        for alpha in (1., .5, .25, .125, .0625):
            candidate = np.clip(q+alpha*dq, LOW, HIGH)
            x, f = fk(candidate)
            cost = np.linalg.norm(x-p)**2+(orientation_weight*np.linalg.norm(log_rotation(r@f.T)))**2
            if cost < np.dot(error, error)-1e-16:
                q = candidate
                break
        else:
            limited = np.any(np.minimum(q-LOW, HIGH-q) < 1e-7)
            reason = "joint_limit" if limited else "singular" if smallest < .002 else "no_descent"
            return Solution(reason, None, step, mm, deg)


def batch_fk(values):
    """Vectorized elbow, wrist, tool rotation and TCP used by the swept tests."""
    a, b, c, d, e, f = np.asarray(values).T
    x = np.column_stack((np.cos(a), np.sin(a), np.zeros_like(a)))
    y = np.column_stack((-np.sin(a), np.cos(a), np.zeros_like(a)))
    z = np.array([0., 0., 1.])

    def scale(vec, amp):
        return vec*amp[:, None]

    def direction(ang):
        return scale(x, np.cos(ang))+scale(z, np.sin(ang))

    elbow = SHOULDER+UPPER*direction(b)
    wrist = elbow+FORE*direction(b+c)
    ux = direction(b+c+d)
    uz = direction(b+c+d+np.pi/2)
    vy = scale(y, np.cos(e))+scale(uz, np.sin(e))
    vz = scale(uz, np.cos(e))-scale(y, np.sin(e))
    r = np.stack([scale(ux, np.cos(f))+scale(vy, np.sin(f)),
                  scale(vy, np.cos(f))-scale(ux, np.sin(f)), vz], axis=2)
    return elbow, wrist, r, wrist-TOOL*vz


def analytic_ik(target, rotation, previous):
    """Closed-form cross-check for this specific Z-YYY-X-Z wrist architecture.

    Enumerate positive and negative signed radial distances. The elbow-down
    solution is outside this model's negative-only elbow interval.
    """
    p, r, q0 = map(lambda a: np.asarray(a, float), (target, rotation, previous))
    if (p.shape != (3,) or r.shape != (3, 3) or q0.shape != (6,)
            or any(not np.isfinite(x).all() for x in (p, r, q0))
            or np.linalg.norm(r.T@r-np.eye(3)) > 1e-6 or abs(np.linalg.det(r)-1.) > 1e-6):
        return Solution("invalid_pose")
    x, y, z = p+TOOL*r[:, 2]-SHOULDER
    radius = sqrt(x*x+y*y)
    cosine = (radius**2+z*z-UPPER**2-FORE**2)/(2*UPPER*FORE)
    if abs(cosine) > 1.+1e-10:
        return Solution("unreachable")
    if radius < 1e-8:
        return Solution("singular")
    elbow = -acos(np.clip(cosine, -1., 1.))
    candidates = []
    for sign in (1., -1.):
        yaw = atan2(sign*y, sign*x)
        shoulder = atan2(z, sign*radius)-atan2(FORE*sin(elbow), UPPER+FORE*cos(elbow))
        # W = Ry(-shoulder-elbow-pitch) Rx(roll) Rz(spin)
        w = rz(-yaw)@r
        roll = np.arcsin(np.clip(-w[1, 2], -1., 1.))
        if abs(cos(roll)) < 1e-8:
            continue
        pitch = atan2(-w[0, 2], w[2, 2])-shoulder-elbow
        spin = atan2(w[1, 0], w[1, 1])
        angles = np.array([yaw, shoulder, elbow, pitch, roll, spin])
        q = (angles+pi) % (2*pi)-pi
        if np.any(q < LOW-1e-10) or np.any(q > HIGH+1e-10):
            continue
        q = np.clip(q, LOW, HIGH)
        xyz, frame = fk(q)
        mm = float(np.linalg.norm(xyz-p)*1000.)
        degrees = float(np.degrees(np.linalg.norm(log_rotation(r@frame.T))))
        if mm <= .08 and degrees <= .025:
            candidates.append((np.linalg.norm(q-q0), Solution("ok", q, 0, mm, degrees)))
    return min(candidates, key=lambda entry: entry[0])[1] if candidates else Solution("joint_limit")
