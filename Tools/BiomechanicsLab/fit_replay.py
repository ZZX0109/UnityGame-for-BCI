"""Synthetic dimensions, symmetric pinch fixtures and pelvis-frame posture import."""

from copy import deepcopy
from itertools import product
from math import cos, sin

from arm_chain import vector
from elbow import G, number
from motion import BODY, angles, key as sample_key

FINGERS = ("thumb", "index", "middle", "ring", "little")
POSTURES = {"open": (0.0, 0.0), "fist": (1.3, 0.0), "flex": (0.1, 0.8), "extend": (0.1, -0.7)}


def fit_geometry(master, avatar):
    """B02. Independent hand and glove geometry, in mm. No rendered mesh scaling."""
    if (
        master["origin"] != "synthetic"
        or avatar["origin"] != "synthetic"
        or master["side"] not in (1, 2)
        or master["side"] != avatar["side"]
    ):
        raise ValueError("need matching synthetic side")
    hand, glove = [vector(x["lengths_mm"], 5, "finger lengths") for x in (avatar, master)]
    if min(hand) <= 0 or min(glove) <= 0:
        raise ValueError("expected positive lengths")
    for key in ("width_mm", "wrist_mm"):
        if min(number(obj[key], key) for obj in (master, avatar)) <= 0:
            raise ValueError("check dimensions")
    rows = []
    for posture, (bend, wrist) in POSTURES.items():

        def add(joint, free, occupied, axis):
            rows.append(
                dict(
                    side=master["side"],
                    size=master["size"],
                    prototype=master["revision"],
                    joint=joint,
                    pose=posture,
                    geometry_id=master["geometry_id"] + "-" + avatar["shape"],
                    source="synthetic",
                    glove_clearance_mm=float(free),
                    hand_extent_mm=float(occupied),
                    repeat_extent_mm=None,
                    axis_offset_mm=float(axis),
                )
            )

        for i, name in enumerate(FINGERS):
            offset = abs(master["width_mm"] - avatar["width_mm"]) * abs(i - 2) / 5
            # Simplified bending clearance penalty from axis displacement.
            add(name, glove[i], hand[i] + offset * (1.0 - cos(bend)), offset)
        add("strap", master["wrist_mm"], avatar["wrist_mm"] + 5 * abs(sin(wrist)), 0.0)
    return rows


def try_on():
    masters, rows = [], []
    for side, (size, slack) in product((1, 2), (("S", 0), ("M", 6))):
        master = dict(
            origin="synthetic",
            size=size,
            revision="sample-01",
            side=side,
            geometry_id=f"master-{side}-{size}",
            width_mm=81 + slack,
            wrist_mm=59 + slack,
            lengths_mm=[d + slack for d in (55, 70, 76, 70, 57)],
        )
        masters.append(master)
        for i in range(2):
            avatar = dict(
                origin="synthetic",
                side=side,
                shape=f"shape{i}",
                width_mm=78 + 9 * i,
                wrist_mm=56 + 5 * i,
                lengths_mm=[d + 4 * i for d in (52, 69, 74, 68, 55)],
            )
            rows.extend(fit_geometry(master, avatar))
    return dict(masters=masters, rows=rows)


# Generic jaw geometry in mm. No vendor geometry, estimated ROM or hardware readings.
FIXTURES = {"independent": (54.0, 33.5), "coupled": (52.0, 35.0), "glove_proxy": (60.0, 39.0)}


def pinch_replay(model, preset, assist, offset_mm, task="cylinder"):
    """Quasi-1D Coulomb model. Fixed cylinder x, independent vertical translation."""
    number(offset_mm, "offset_mm")
    if model not in FIXTURES or type(preset) is not bool or type(assist) is not bool:
        raise ValueError("invalid fixture")
    if task != "cylinder":
        return dict(model=model, task=task, supported=False, success=None)
    opened, closed = FIXTURES[model]
    aperture = closed - (2.0 if preset else 0.0) - (1.25 if assist else 0.0)
    dt, mass, mu = 0.002, 0.035, 0.4
    height = velocity = previous_pad = 0.0
    contact = stable = lifted = released = dropped = None
    streak, peak = 0, 0.0
    for i in range(501):
        t = i * dt
        opening = min(1.0, max(0.0, t / 0.20)) * min(1.0, max(0.0, (0.9 - t) / 0.1))
        gap = opened - (opened - aperture) * opening
        compression = (38.0 - gap) / 2 - abs(offset_mm)
        bilateral = compression > 0
        capacity = 2 * mu * max(0.0, compression) * 1.2  # 1.2 N/mm per pad
        if bilateral and contact is None:
            contact = t
        streak = streak + 1 if bilateral and capacity >= mass * G else 0
        if streak >= 25 and stable is None:
            stable = t
        z = 0.04 * min(1.0, max(0.0, (t - 0.3) / 0.3))
        pad_speed = (z - previous_pad) / dt
        previous_pad = z
        free_speed = velocity - G * dt
        change = min(capacity * dt / mass, max(-capacity * dt / mass, pad_speed - free_speed))
        velocity = free_speed + change
        height += dt * velocity
        if height < 0:
            height = velocity = 0.0
        peak = max(peak, height)
        if stable is not None and bilateral and height >= 0.025 and lifted is None:
            lifted = t
        if lifted is not None and height < 0.005 and t < 0.8 and dropped is None:
            dropped = t
        if t >= 0.8 and lifted is not None and not bilateral and released is None:
            released = t
    return dict(
        model=model,
        supported=True,
        preset=preset,
        assist=assist,
        offset_mm=offset_mm,
        diameter_mm=38,
        contact_s=contact,
        stable_s=stable,
        lifted_s=lifted,
        released_s=released,
        dropped_s=dropped,
        peak_m=peak,
        success=released is not None and dropped is None,
    )


def cylinder_matrix():
    return [
        pinch_replay(*p) for p in product(FIXTURES, (False, True), (False, True), (-1, -0.5, 0, 0.5, 1))
    ]


def posture(row):
    """D08. Pass established upper-limb frames through intact. No invented joints."""
    if row["bodyFrame"] != BODY or row["positionUnit"] != "m":
        raise ValueError("pelvis body coordinates and metres required")
    sample_key(row)
    if row["recordType"] == "upper_limb_motion_frame":
        angles(row)
        return deepcopy(row)
    if (
        row["recordType"] != "lower_limb_pose"
        or type(row["schemaVersion"]) is not int
        or row["schemaVersion"] != 1
        or row["origin"] != "synthetic"
        or row["angleUnit"] != "rad"
        or row["isValid"] is not True
    ):
        raise ValueError("unsupported lower-limb pose")
    pelvis = vector(row["pelvis_m"], 3, "pelvis")
    if any(pelvis):
        raise ValueError("pelvis must be the origin")
    result = {
        k: row[k]
        for k in (
            "recordType",
            "schemaVersion",
            "side",
            "epoch",
            "revision",
            "timestampS",
            "bodyFrame",
            "positionUnit",
            "angleUnit",
            "origin",
            "isValid",
        )
    }
    result["pelvis_m"] = pelvis.tolist()
    for name in ("hip_m", "knee_m", "ankle_m"):
        value = row.get(name)
        result[name] = vector(value, 3, name).tolist() if value is not None else None
    for name in ("hipFlexionRad", "kneeFlexionRad", "ankleFlexionRad"):
        value = row.get(name)
        result[name] = number(value, name) if value is not None else None
    return result


def lower_demo():
    return [
        posture(
            dict(
                recordType="lower_limb_pose",
                schemaVersion=1,
                origin="synthetic",
                side=side,
                epoch=1,
                revision=1,
                timestampS=0.1,
                bodyFrame=BODY,
                positionUnit="m",
                angleUnit="rad",
                isValid=True,
                pelvis_m=[0, 0, 0],
                hip_m=[x, 0, 0],
                knee_m=[x, -0.4, 0.01],
                hipFlexionRad=0.1,
            )
        )
        for side, x in ((1, -0.09), (2, 0.09))
    ]
