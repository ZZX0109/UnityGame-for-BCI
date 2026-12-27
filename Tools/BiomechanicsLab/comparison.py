"""Compare independently exported, already aligned Unity and MuJoCo pad trials."""

from math import isclose

from elbow import G, number

SCENE = dict(
    schema="pinch/1",
    frame="pad-outward-lift-up",
    cylinder_radius_m=0.03,
    cylinder_height_m=0.10,
    mass_kg=0.035,
    pad_halfsize_m=[0.007, 0.014, 0.019],
    step_s=0.001,
    gravity_m_s2=G,
    lift_start_s=0.3,
    release_s=0.85,
)


def metrics(samples):
    lifted, abort, first, loss = False, False, None, None
    slip = 0
    for i, r in enumerate(samples):
        t = number(r["t_s"], "t_s")
        if not isclose(t, i * SCENE["step_s"], abs_tol=1e-8):
            raise ValueError("trace has gaps or a noncanonical clock")
        if type(r["pad_count"]) is not int or r["pad_count"] not in (0, 1, 2):
            raise ValueError("pad_count must count distinct pads")
        lift = number(r["lift_m"], "lift_m")
        delta = number(r["pad_lift_m"], "pad_lift_m") - lift
        if r["pad_count"] == 2 and first is None:
            first = t
        if t >= SCENE["lift_start_s"] and first is not None and r["pad_count"] < 2 and loss is None:
            loss = t
        if t < SCENE["release_s"]:
            if lift >= 0.025:
                lifted = True
            if lifted and lift < 0.005:
                abort = True
            if t >= 0.6:
                slip = max(slip, abs(delta))
    return dict(
        first_dual_contact_s=first,
        first_loss_after_lift_start_s=loss,
        raised_25mm=lifted,
        drop_before_release=abort,
        peak_hold_slip_m=slip,
        end_lift_m=samples[-1]["lift_m"],
    )


def compare(sim, other):
    """Reject unit/geometry/sample discrepancies instead of interpolating success."""
    if sim["engine"] != "MuJoCo" or other["engine"] != "Unity":
        raise ValueError("one export per engine required")
    if sim["scene"] != SCENE or other["scene"] != SCENE:
        return [{"excluded": "scene_or_timebase_mismatch"}]
    if any(
        sorted(number(t["friction"], "friction") for t in run["pinch"]) != [0.1, 0.4, 0.8]
        for run in (sim, other)
    ):
        return [{"excluded": "missing_or_duplicate_trial"}]
    rows = []
    for trial in sim["pinch"]:
        mu = trial["friction"]
        pairs = [r for r in other["pinch"] if r["friction"] == mu]
        if len(pairs) != 1:
            rows.append({"friction": mu, "excluded": "missing_or_duplicate_trial"})
            continue
        a, b = trial["samples"], pairs[0]["samples"]
        if (
            len(a) != len(b)
            or len(a) != 1200
            or any(
                not isclose(number(x[k], k), number(y[k], k), abs_tol=1e-8)
                for x, y in zip(a, b)
                for k in ("t_s", "x_cmd_m", "z_cmd_m")
            )
        ):
            rows.append({"friction": mu, "excluded": "time_or_command_mismatch"})
            continue
        try:
            left, right = metrics(a), metrics(b)
        except (KeyError, ValueError, TypeError) as err:
            rows.append({"friction": mu, "excluded": "invalid_measurement", "reason": str(err)})
            continue

        def delta(k):
            if left[k] is None or right[k] is None:
                return None
            return right[k] - left[k]

        changed = [key for key in ("raised_25mm", "drop_before_release") if left[key] != right[key]]
        for key in ("first_dual_contact_s", "first_loss_after_lift_start_s"):
            if (left[key] is None) != (right[key] is None):
                changed.append(key)
        rows.append(
            {
                "friction": mu,
                "mujoco": left,
                "unity": right,
                "delta_first_contact_s": delta("first_dual_contact_s"),
                "delta_first_loss_s": delta("first_loss_after_lift_start_s"),
                "event_discrepancies": changed,
                "delta_peak_slip_m": delta("peak_hold_slip_m"),
            }
        )
    return rows
