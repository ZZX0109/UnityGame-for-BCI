"""Single-clock seated reach and key sequence. No hand attachment or object reset."""

import random, math
from functools import lru_cache
import numpy as np
from body import Profile
from exo import Plant, TARGETS, schedule
from rigid import Rigid, pads, plan, norm, clamp
from socket6 import Gauge, Guide, pose
from emg import synthetic, fit_fixture, stream

AT = 20
POLICIES = ["none", "exo", "plan", "both"]


def scenario(seed):
    r = random.Random(seed + 91751)
    return dict(
        scale=r.uniform(0.96, 1.04),
        strength=r.uniform(0.76, 1.0),
        bias=r.uniform(-0.009, 0.009),
        slot=r.uniform(-0.012, 0.012),
        onset=r.randrange(101, 121),
        rate=r.uniform(0.72, 1.18),
        impulse=r.uniform(-0.04, 0.04),
    )


@lru_cache(None)
def evidence():
    r = synthetic(61, (1, 2, 1), 600)
    return next(
        int(r.t[i]) - 600
        for i, o in stream(r, fit_fixture(), True)
        if o.get("action") == "fist" and o["closure"] >= 0.5
    )


def reach(s, mode="need", fault="", limit=150):
    p = Plant(Profile.size(s["scale"]), mode, offset=0.03 if fault == "axis" else 0)
    target = p.geometry(np.deg2rad(TARGETS["mid"]))[1]
    if fault == "far":
        target[2] += 0.85
    ready = None
    rows = []
    for t in range(limit + 1):
        for i in (t * 2, t * 2 + 1):
            q, u = schedule(p, "mid", i, s["strength"])
            p.step(i, q, u, cancel_at=1200 if fault == "cancel" else None)
        wrist = p.geometry(p.q)[1] + np.array([s["bias"], 0.0, 0.0])
        err = norm(wrist - target)
        if ready is None and err <= 0.035:
            ready = t * AT
        rows.append(
            dict(
                wrist=wrist,
                error_mm=1000 * err,
                work=p.work[0],
                tau=p.aid.copy(),
                trunk_m=0.0,
                chest="estimated" if fault == "chest" else "fixed model",
            )
        )
        if p.stop:
            break
    reason = p.stop or (
        "missing_chest"
        if fault == "chest"
        else (
            "unreachable"
            if fault in ("far", "behind")
            else "endpoint" if err > 0.035 else "work" if p.work[0] > 10 else ""
        )
    )
    return (
        dict(
            ok=not reason,
            reason=reason,
            aid=p.work[0],
            error_mm=err * 1000,
            steps=t + 1,
            ready=ready,
        ),
        rows,
    )


def transfer_step(step):
    # Endpoint easing, preserving total displacement, peak <3 mm, and all 27 samples.
    a = min(step, 28 - step)
    return 0.074 * (0.2 if a == 1 else 0.8 if a == 2 else 1.0) / 25.0 if a > 0 else 0.0


def ramp_step(step):
    # Include the unused transition sample. Four-step ramps, symmetric on both ends.
    return 0.074 * max(0, min(4, step, 29 - step)) / 100


def trial(
    s,
    policy="both",
    centering=True,
    task="X05_key_unlock",
    fault="",
    trace=None,
    cancel=-1,
    signals=None,
    guided=False,
    stream_id="synthetic",
    force_open=-1,
    *,
    approach=None,
    regrasp=False,
    brake=False,
    track_axis=False,
    smooth_move=False,
    ramp=False,
    relief=False,
    loss_tick=162,
):
    mode = "need" if policy in ("exo", "both") else "none"
    planner = policy in ("plan", "both")
    r, wr = approach if approach is not None else reach(s, mode, fault)
    # Key centre is the origin of a translated task frame with a horizontal supporting table.
    key = Rigid(angle=-36)
    center = key.p.copy()
    port = Gauge("key")
    controller = Guide("bounded" if centering else "manual")
    fixture = center + np.array([0.074 - s["slot"], 0.084, 0.098])
    phase = "reach"
    reason = ""
    entries = {phase: 0}
    times = dict(reachable=0, wrist=None, contact=None, decision=None, accepted=None)
    if fault in ("behind", "axis", "far", "chest"):
        reason = r["reason"]
        times["reachable"] = None
    angle = 0.0
    u = 0
    held = False
    released = False
    pending = False
    queue = np.zeros(3)
    actual = 0.0
    trim_m = 0.0
    extension = np.zeros(26)
    peak_extension = 0.0
    since_open = None
    elapsed = 0
    assist = 0.0
    travel = 0
    work = 0.0
    missing = False
    retry_pad = 0
    onset = 10 if fault == "early" else s["onset"]
    if signals is None:
        signals = {onset + math.ceil(evidence() / AT): "close", 414: "open"}
        if guided:
            signals.update({145: "neutral", 152: "close"})
    grip_active = False
    guide_wait = False
    neutral = False
    opened = False

    def enter(name, k):
        nonlocal phase, u
        phase = name
        entries.setdefault(name, k * AT)
        u = 0

    for k in range(441):
        elapsed = k * AT
        event = signals.get(k, "")
        curr = wr[min(k, len(wr) - 1)]
        if (
            k == cancel
            or fault == "loss"
            and k == 165
            or event in ("invalid", "cancel")
        ):
            reason = (
                "cancel" if k == cancel or event == "cancel" else "wrist_or_signal_loss"
            )
        if reason:
            key.stop(reason)
            if trace is not None:
                trace.append(
                    dict(
                        ms=elapsed,
                        stage=phase,
                        state=key.snapshot(),
                        action=None,
                        reason=reason,
                    )
                )
            break
        action = None
        if phase == "reach":
            work = curr["work"]
            if curr["error_mm"] <= 35:
                if times["wrist"] is None:
                    times["wrist"] = elapsed
                # Seated wrist within finger workspace. Model a separate finger approach.
                if k >= max(85, times["wrist"] // AT + 6):
                    enter("contact", k)
            if k > 155:
                reason = "wrist_outside"
        if event == "neutral":
            neutral = True
        if event == "close":
            if times["decision"] is None:
                times["decision"] = elapsed
            if phase != "contact" or times["contact"] is None:
                if guided:
                    guide_wait = True
                    neutral = False
                else:
                    reason = "early_closure"
            elif not guide_wait or neutral:
                pending = True
                action = "close"
                grip_active = True
                guide_wait = False
        if k == force_open or event == "open" or fault == "air" and k == 164:
            opened = True
            grip_active = False
            action = "open"
        shift = np.zeros(3)
        spin = 0.0
        measured = None
        contact = None
        if phase == "contact" and k > 175:
            reason = "insufficient_contact" if pending else "no_fresh_close"
        if opened and phase != "place":
            enter("fall", k) if phase != "fall" else None
        pad_correction = 0.0
        if regrasp and retry_pad and not opened:
            # Hold the prescribed trajectory, not the object. Observe load and settle
            # the fingers through a bounded impedance move before resuming.
            if (
                any(":thumb:" in q["source"] for q in key.graph)
                and len(key.graph) >= 2
                and all(q["confidence"] >= 0.7 for q in key.graph)
            ):
                # Quantized simulated tactile location. No use of the target pose.
                residual = np.round((key.p - center) * 1000) / 1000
                shift[:] = clamp(residual * 0.25, 0.0008)
                pad_correction = norm(shift)
            u -= 1
            retry_pad -= 1
        elif phase == "lift":
            shift[1] = 0.084 / 28
            if u > 28:
                enter("move", k)
                shift[:] = 0
        elif phase == "move":
            shift[0] = (
                ramp_step(u)
                if ramp
                else transfer_step(u) if smooth_move else 0.074 / 27
            )
            if u > 27:
                if not ramp:
                    shift[:] = 0
                if task == "X05":
                    enter("lower", k)
                else:
                    enter("roll", k)
        elif phase == "roll":
            manual = 1.12 * s["rate"] if u < 30 else 0.0
            name, delta = plan(
                -key.angle - manual,
                "plan" if planner and key.owner else "manual",
                key.slip,
            )
            delta = float(np.clip(delta, -2, 2)) if u >= 20 else 0.0
            spin = manual + delta
            assist += abs(delta)
            if u >= 46:
                if abs(key.angle) > 5:
                    reason = "roll_error"
                else:
                    enter("align", k)
        elif phase in ("align", "insert", "turn", "return", "withdraw"):
            measured = pose(key.p, key.R, 0.078, fixture, np.eye(3))
            contact = port.sense(k, measured, fault != "profile", bool(key.owner))
            if norm(queue) > 1.0e-9:
                cmd = queue.copy()
                da = np.zeros(3)
            else:
                cmd, da = controller.step(
                    contact,
                    {**measured, "xy": measured["xy"] + np.array([0.0002, -0.0001])},
                    port.angle,
                )
            if controller.reason:
                reason = controller.reason
            if controller.stage == "done":
                if not port.passed():
                    reason = "not_unlocked"
                else:
                    enter("lower", k)
            elif (
                controller.stage in ("insert", "turn", "return", "withdraw")
                and phase != controller.stage
            ):
                enter(controller.stage, k)
            shift = clamp(cmd, 0.002)
            queue = cmd - shift
            # During engagement, correct lateral drift in measured tip coordinates.
            # Never issue axial retreat or rotate a blocked key. Motion goes to pads only.
            if (
                track_axis
                and centering
                and contact == "engaged"
                and key.owner
                and not controller.reason
                and phase in ("turn", "return")
                and norm(cmd) < 1e-9
                and trim_m < 0.004
                and actual < 0.024
            ):
                sensed = (
                    np.round((measured["xy"] + np.array([0.0002, -0.0001])) * 4000)
                    / 4000
                )
                if norm(sensed) > 0.001:
                    shift[:2] = clamp(
                        -0.18 * sensed, min(0.00035, 0.004 - trim_m, 0.024 - actual)
                    )
                    trim_m += norm(shift[:2])
            actual += norm(shift[:2])
            spin = float(np.clip(np.degrees(da[2]), -2, 2))
        elif phase == "lower":
            # Return to the physical table using pad velocity. Wait for support before open.
            if key.support:
                enter("place", k)
            elif brake:
                # A virtual clearance sensor at 0.25 mm resolution, sampled at step start.
                # Brake the pads before first support, never constrain the falling body.
                clearance = max(0.0, round((key.p[1] - key.rest) * 4000.0) / 4000.0)
                shift[1] = -min(0.003, max(0.00012, clearance * 0.48))
            else:
                shift[1] = -min(0.003, max(0.0001, center[1] - key.rest + 0.0001))
        if reason:
            key.stop(reason)
            if trace is not None:
                trace.append(
                    dict(
                        ms=elapsed,
                        stage=phase,
                        state=key.snapshot(),
                        action=None,
                        reason=reason,
                    )
                )
            break
        angle += spin * key.r / (key.r + 0.007)
        center += shift
        j = pads(center, angle, key.r, "key")
        if relief:
            # Quantized previous tactile indentations only. Relax the compressed
            # pad by up to 0.05 mm per step without advancing the other pads.
            if (
                key.owner
                and grip_active
                and planner
                and phase
                in ("roll", "align", "insert", "turn", "return", "withdraw", "lower")
            ):
                for point in key.graph:
                    idx = {"R:thumb:pad": 4, "R:index:pad": 9, "R:middle:pad": 14}.get(
                        point["source"]
                    )
                    if idx is None or point["confidence"] < 0.7:
                        continue
                    depth = round(-point["gap"] * 10000) / 10000.0
                    if depth > 0.0026:
                        extension[idx] = min(0.0006, extension[idx] + 0.00005)
                peak_extension = max(peak_extension, max(extension))
            if opened or not grip_active:
                extension.fill(0.0)
            for i in (4, 9, 14):
                j[i, :2] += extension[i] * (j[i, :2] - center[:2]) / (key.r + 0.007)
        if (fault == "thumb" and k >= 165) or fault == "single":
            j[4, 0] += 1
        if fault == "recover" and k == loss_tick:
            j[4, 0] += 1
        push = (s["impulse"] + (0.55 if fault == "push" else 0)) if k == 164 else 0
        frames = {} if phase == "reach" or opened else {"R": (j, 1.0)}
        key.step(frames, grip_active, planner, (push, 0, 0))
        if key.graph and times["contact"] is None:
            times["contact"] = elapsed
        if regrasp and held and not opened and not key.owner and not missing:
            retry_pad = 7
        if key.reason:
            reason = key.reason
        elif pending and key.owner:
            held = True
            pending = False
            times["accepted"] = elapsed
            action = "hold"
            enter("lift", k)
        elif opened and phase != "place":
            if held and key.support:
                reason = "air_drop"
            elif not held:
                reason = "open_before_hold"
        elif held and not key.owner and not opened:
            missing = True
            if key.support or key.bad >= 0.08:
                reason = "lost_support"
        if phase == "place" and opened and key.support:
            if not released:
                released = True
                travel = key.p.copy()
                since_open = k
            if k - since_open >= 3 and not key.graph and norm(travel - key.p) < 0.001:
                enter("done", k)
        if key.slip > 0.008 and not reason:
            reason = "slip"
        if trace is not None:
            trace.append(
                dict(
                    ms=elapsed,
                    stage=phase,
                    state=key.snapshot(),
                    wrist=curr if phase == "reach" else None,
                    observation=measured,
                    fixture=contact,
                    grip_source=stream_id,
                    space="preset pads",
                    event=event,
                    action=action,
                    aid_deg=assist,
                    pad_correction_mm=pad_correction * 1000,
                    axis_trim_mm=1000 * trim_m,
                    peak_relief_mm=1000 * peak_extension,
                    retries=controller.retries,
                    reason=reason,
                )
            )
        if reason or phase == "done":
            break
        u += 1
    ok = (
        phase == "done" and released and (task == "X05" or port.passed()) and not reason
    )
    return dict(
        ok=bool(ok),
        reason=reason or ("" if ok else "timeout"),
        stage=phase,
        entries=entries,
        times=times,
        steps=k + 1,
        aid=work,
        plan_deg=assist,
        center_mm=1000 * actual,
        axis_trim_mm=1000 * trim_m,
        peak_relief_mm=1000 * peak_extension,
        retries=controller.retries,
        slip_mm=1000 * key.slip,
        angle=key.angle,
        depth=port.peak,
        turned=port.turned,
        returned=port.returned,
        recovered=missing and ok,
        object_id=key.id,
        source=stream_id,
    )
