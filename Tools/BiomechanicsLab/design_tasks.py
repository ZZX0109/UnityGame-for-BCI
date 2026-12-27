"""B15 and D01–D04. Parameterized, headless task and mechanism comparisons."""

from dataclasses import replace
from itertools import combinations, product
from math import dist, radians
from pathlib import Path

import numpy as np

from arm_chain import Profile, pose, solve_position, vector
from comparison import SCENE, compare
from elbow import Arm, number, scenario


def target_matrix(arm, targets, support_fractions, reactions_n, payload_kg):
    """Same perturbation for each design in a pair. Lower absolute net torque only."""
    if number(payload_kg, "payload_kg") < 0:
        raise ValueError("need nonnegative known payload")
    if (
        not targets
        or len(support_fractions) < 2
        or not reactions_n
        or len(set(support_fractions)) != len(support_fractions)
        or any(
            not 0.01 < number(f, "fraction") * arm.length_m < arm.length_m - 0.01
            for f in support_fractions
        )
        or any(number(force, "reaction_n") < 0 for force in reactions_n)
    ):
        raise ValueError("bad grid or perturbed support point outside forearm")
    comparisons = []
    for target in targets:
        point = vector(target, 2, "wrist target").tolist()
        try:
            q = arm.ik(*point)
        except ValueError:
            comparisons.append(dict(target_m=point, reachable=False, required_nm=None))
            continue
        for force in reactions_n:

            def torque(model, fraction, offset=0.0):
                loads = scenario(model, q, payload_kg, fraction * model.length_m + offset, force)
                return model.demand(q, loads)["required_nm"]

            nominal = [torque(arm, f) for f in support_fractions]
            pairs = []
            for a, b in combinations(support_fractions, 2):
                cases = []
                for m, c, da, db in product((0.9, 1.1), (0.95, 1.05), (-0.01, 0.01), (-0.01, 0.01)):
                    model = replace(
                        arm,
                        forearm_kg=m * arm.forearm_kg,
                        hand_kg=m * arm.hand_kg,
                        forearm_com_fraction=c * arm.forearm_com_fraction,
                    )
                    cases.append(
                        (
                            abs(torque(model, b, db)) - abs(torque(model, a, da)),
                            dict(mass_scale=m, com_scale=c, offsets_m=[da, db]),
                        )
                    )
                low, high = min(cases, key=lambda c: c[0]), max(cases, key=lambda c: c[0])
                # Each demand also varies continuously inside the box. Check the
                # interval hull to avoid hiding a zero crossing between corners.
                ranges = []
                for f in (a, b):
                    values = [
                        torque(
                            replace(
                                arm,
                                forearm_kg=m * arm.forearm_kg,
                                hand_kg=m * arm.hand_kg,
                                forearm_com_fraction=c * arm.forearm_com_fraction,
                            ),
                            f,
                            d,
                        )
                        for m, c, d in product((0.9, 1.1), (0.95, 1.05), (-0.01, 0.01))
                    ]
                    ranges.append(
                        (
                            0.0 if min(values) <= 0 <= max(values) else min(map(abs, values)),
                            max(map(abs, values)),
                        )
                    )
                hull = [ranges[1][0] - ranges[0][1], ranges[1][1] - ranges[0][0]]
                lower = b if hull[1] < -1e-10 else a if hull[0] > 1e-10 else None
                pairs.append(
                    dict(
                        a_fraction=a,
                        b_fraction=b,
                        corner_delta_nm=[low[0], high[0]],
                        extreme_cases=[low[1], high[1]],
                        conservative_delta_nm=hull,
                        observed_reversal=low[0] < -1e-10 and high[0] > 1e-10,
                        lower_abs_torque_fraction=lower,
                    )
                )
            comparisons.append(
                dict(
                    target_m=point,
                    reachable=True,
                    elbow_rad=q,
                    reaction_n=force,
                    fractions=support_fractions,
                    required_nm=nominal,
                    pairs=pairs,
                )
            )
    return comparisons


def seat_map(profile, config):
    """Compute endpoint reach only on a parked synthetic seat, no collision verdict."""
    if config.get("parked") is not True:
        raise ValueError("parked simulation required")
    points = config["targets_m"]
    if set(points) != {"joystick", "armrest", "cup1", "cup2", "cup3"}:
        raise ValueError("need joystick, armrest and exactly three cups")
    reports = []
    for side in (1, 2):
        shoulder = vector(config["shoulders_m"][str(side)], 3, "shoulder")
        home = np.radians([15.0, 10.0, 0.0, 85.0, 0.0, 0.0, 0.0])
        fallback = pose(profile, side, home)[0][-1] + shoulder
        for name, coords in points.items():
            point = vector(coords, 3, "target")
            delta = point - shoulder
            s = float(np.linalg.norm(delta))
            if s > sum(profile.lengths_m) + 1e-8:
                state, error = "outside_radius", None
            else:
                candidates = [
                    solve_position(profile, side, delta, seed)
                    for seed in (
                        home,
                        np.radians([40, 30, 0, 20, 0, 0, 0]),
                        np.radians([-10, 30, 40, 110, 0, 0, 0]),
                    )
                ]
                best = min(candidates, key=lambda r: r["error_m"])
                state = "reachable" if best["converged"] else "solver_unresolved"
                error = best["error_m"]
            selected = config.get("selected", {}).get(str(side), {}).get(name)
            if selected is not None and type(selected) is not bool:
                raise ValueError("unknown selection must be null")
            reports.append(
                dict(
                    side=side,
                    name=name,
                    shoulder_m=shoulder.tolist(),
                    target_m=point.tolist(),
                    distance_m=s,
                    state=state,
                    error_m=error,
                    missed=not selected if state == "reachable" and selected is not None else None,
                    fallback_m=fallback.tolist() if state != "reachable" else None,
                )
            )
    return reports


def geometry_check(arm):
    errors = []
    for deg in range(5, 145, 5):
        q = radians(deg)
        h = 1e-6
        numeric = [(a - b) / (2 * h) for a, b in zip(arm.fk(q + h), arm.fk(q - h))]
        q_next = arm.damped_step(q, *(np.array(arm.fk(q + 0.01)) - arm.fk(q)).tolist())
        errors.append(
            dict(
                q_rad=q,
                jacobian_error_m_rad=dist(numeric, arm.jacobian(q)),
                roundtrip_rad=abs(q - arm.ik(*arm.fk(q))),
                damped_error_m=dist(arm.fk(q_next), arm.fk(q + 0.01)),
            )
        )
    if max(r["jacobian_error_m_rad"] for r in errors) > 1e-8:
        raise ValueError("Jacobian mismatch")
    return errors


def physics_cases(folder, unity=None):
    from physics import run
    import json

    result = run(Arm(), Path(folder))
    raw = json.dumps(result, allow_nan=False)
    (Path(folder) / "simulation.json").write_text(raw, encoding="utf-8")
    paired = compare(result, unity, require_exports=True) if unity is not None else None
    return dict(
        engine=result["engine"],
        version=result["mujoco_version"],
        scene=SCENE,
        contacts=[
            {k: v for k, v in trial.items() if k not in ("samples", "contacts")}
            for trial in result["pinch"]
        ],
        pd=result["pd"],
        paired=paired,
    )


def design(doc):
    elbow, profile = Arm(**doc["elbow"]), Profile(**doc["profile"])
    return dict(
        matrix=target_matrix(elbow, **doc["grid"]),
        seats=[seat_map(profile, session) for session in doc["seats"]],
        error_curve=geometry_check(elbow),
    )
