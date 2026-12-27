"""Compare independently exported, clock-aligned Unity and MuJoCo pad trials."""
from math import dist, isclose

from elbow import G, number
from pinch_drive import COUNT, SHA256, decode, drive_bytes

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


def _count(value):
    if type(value) is not int or value not in (0, 1, 2):
        raise ValueError("contact count must count distinct pads")
    return value


def metrics(samples):
    lifted, first, loss, dropped = False, None, None, None
    first_pad = bilateral_at_start = regained = None
    nondual_steps = 0
    slip, dual_slip = 0, None
    for i, r in enumerate(samples):
        t = number(r["t_s"], "t_s")
        if not isclose(t, i * SCENE["step_s"], abs_tol=1e-8):
            raise ValueError("trace has gaps or a noncanonical clock")
        # Use the validated tick for phase boundaries even after JSON float rounding.
        tick = i * SCENE["step_s"]
        count = _count(r["pad_count"])
        lift = number(r["lift_m"], "lift_m")
        delta = number(r["pad_lift_m"], "pad_lift_m") - lift
        if count and first_pad is None:
            first_pad = t
        if count == 2 and first is None:
            first = t
        if tick == SCENE["lift_start_s"]:
            bilateral_at_start = count == 2
        if tick >= SCENE["lift_start_s"] and first is not None and count < 2 and loss is None:
            loss = t
        if loss is not None and count == 2 and regained is None:
            regained = t
        if tick < SCENE["release_s"]:
            if tick >= SCENE["lift_start_s"] and count < 2:
                nondual_steps += 1
            if lift >= 0.025:
                lifted = True
            if lifted and lift < 0.005 and dropped is None:
                dropped = t
            if tick >= 0.6:
                slip = max(slip, abs(delta))
                if count == 2:
                    dual_slip = max(dual_slip or 0, abs(delta))
    return dict(
        first_pad_contact_s=first_pad,
        first_dual_contact_s=first,
        bilateral_at_lift_start=bilateral_at_start,
        first_loss_after_lift_start_s=loss,
        first_dual_recontact_s=regained,
        nondual_steps_lift_to_release=nondual_steps,
        loss_before_release=None if loss is None else round(loss, 3) < SCENE["release_s"],
        raised_25mm=lifted,
        drop_before_release=dropped is not None,
        drop_time_s=dropped,
        peak_hold_slip_m=slip,
        peak_dual_hold_slip_m=dual_slip,
        end_lift_m=samples[-1]["lift_m"],
    )


def _snapshots(trial):
    """Cross-check every 20 ms manifold snapshot against independent pad counts."""
    seen = {}
    for point in trial["contacts"]:
        t = number(point["t_s"], "contact time")
        i = round(t*1000)
        pad = point["pad"]
        if not 0 <= i < COUNT or i % 20 or abs(t-i/1000) > 1e-8:
            raise ValueError("off-grid contact")
        if type(pad) is not int or pad not in (1, 2):
            raise ValueError("unexpected pad")
        for name in ("xyz_m", "normal_to_object"):
            v = point[name]
            if not isinstance(v, list) or len(v) != 3:
                raise ValueError("missing contact coordinates")
            for x in v:
                number(x, name)
        if not isclose(dist((0, 0, 0), point["normal_to_object"]), 1., abs_tol=1e-4):
            raise ValueError("expected unit contact normal")
        number(point["distance_m"], "contact separation")
        seen.setdefault(i, set()).add(pad)
    for i in range(0, COUNT, 20):
        if len(seen.get(i, ())) != trial["samples"][i]["pad_count"]:
            raise ValueError("contact snapshots disagree with pad counts")


def _aligned(a, b, drive):
    if len(a) != COUNT or len(b) != COUNT:
        return False
    for x, y, command in zip(a, b, drive):
        for k, expected in zip(("t_s", "x_cmd_m", "z_cmd_m"), command):
            left, right = number(x[k], k), number(y[k], k)
            if any(abs(d) > 1e-8 for d in (left-right, left-expected, right-expected)):
                return False
    return True


def _versions(sim, other):
    # Reject a copied export with just engine renamed. These checks cannot certify
    # which binary was actually run. Retain the original files for inspection.
    if not (sim.get("mujoco_version") and other.get("version")) or "mujoco_version" in other:
        return "missing_or_conflicting_engine_metadata"
    if sim.get("drive_sha256") != SHA256 or other.get("drive_sha256") != SHA256:
        return "drive_mismatch_or_legacy_export"
    if sim.get("pad_observation") != "MuJoCo contact list" or other.get("pad_observation") != "Physics.ContactEvent":
        return "different_contact_observation"
    return None


def compare(sim, other, *, require_exports=False):
    """CLI entry points require original output fields. Unpinned mode is for fixtures."""
    if sim["engine"] != "MuJoCo" or other["engine"] != "Unity":
        raise ValueError("one export per engine required")
    if sim["scene"] != SCENE or other["scene"] != SCENE:
        return [{"excluded": "scene_or_timebase_mismatch"}]
    if any(
        sorted(number(t["friction"], "friction") for t in run["pinch"]) != [0.1, 0.4, 0.8]
        for run in (sim, other)
    ):
        return [{"excluded": "missing_or_duplicate_trial"}]
    if require_exports:
        error = _versions(sim, other)
        if error:
            return [{"excluded": error}]
    drive = decode(drive_bytes())
    rows = []
    for trial in sim["pinch"]:
        mu = trial["friction"]
        match = next(r for r in other["pinch"] if r["friction"] == mu)
        try:
            a, b = trial["samples"], match["samples"]
            if not _aligned(a, b, drive):
                rows.append({"friction": mu, "excluded": "time_or_command_mismatch"})
                continue
            left, right = metrics(a), metrics(b)
            if require_exports:
                _snapshots(trial)
                _snapshots(match)
                right["overlap_disagreement_steps"] = sum(
                    _count(r["overlap_pad_count"]) != r["pad_count"] for r in b)
        except (KeyError, ValueError, TypeError, ArithmeticError) as err:
            rows.append({"friction": mu, "excluded": "invalid_measurement", "reason": str(err)})
            continue

        def delta(k):
            if left[k] is None or right[k] is None:
                return None
            return right[k] - left[k]

        changed = [key for key in ("raised_25mm", "drop_before_release", "loss_before_release",
                                   "bilateral_at_lift_start") if left[key] != right[key]]
        for key in ("first_pad_contact_s", "first_dual_contact_s", "first_loss_after_lift_start_s"):
            if (left[key] is None) != (right[key] is None):
                changed.append(key)
        unequal = [i for i, (x, y) in enumerate(zip(a, b)) if x["pad_count"] != y["pad_count"]]
        rows.append(
            {
                "friction": mu,
                "mujoco": left,
                "unity": right,
                "delta_first_pad_s": delta("first_pad_contact_s"),
                "delta_first_contact_s": delta("first_dual_contact_s"),
                "delta_first_loss_s": delta("first_loss_after_lift_start_s"),
                "event_discrepancies": changed,
                "delta_peak_slip_m": delta("peak_hold_slip_m"),
                "delta_peak_dual_slip_m": delta("peak_dual_hold_slip_m"),
                "first_pad_count_difference_step": unequal[0] if unequal else None,
                "pad_count_difference_steps": len(unequal),
                "max_lift_difference_m": max(abs(x["lift_m"]-y["lift_m"]) for x, y in zip(a, b)),
            }
        )
    return rows
