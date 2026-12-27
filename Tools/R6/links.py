"""Cross-module experiments with shared timestamps and live state."""

from emg import synthetic, fit_fixture, stream
from mechanism import Machine
from trial import Trial


def x01(fault="", baseline=False, seed=1, offset=0.0):
    r = synthetic(seed, (1, 1 if fault == "rest" else 2, 1), 1000)
    if fault == "loss":
        r.x[1430] = float("nan")
    m = Machine()
    tr = Trial("X01", "door", condition=fault or "normal")
    for k, (i, o) in enumerate(stream(r, fit_fixture(), not baseline)):
        u = dict(
            offset=offset,
            part="panel" if r.t[i] < 1050 else "handle",
            grip=o["closure"] >= 0.50 and o.get("action") == "fist",
            rotate=12 if 1400 <= r.t[i] < 1550 else 0,
            pull=0.1 if 1550 <= r.t[i] < 1850 else 0,
            valid="stop" not in o,
        )
        event = m.step(k, **u)
        tr.log(
            int(r.t[i]),
            dict(**m.state(), emg=o, input=u),
            event,
            m.stop,
            o.get("prediction"),
            o.get("action"),
            "preset wrist",
            obj="door",
            outcome="success" if m.done else "running",
        )
        if m.stop or m.done:
            break
    if not m.stop and not m.done:
        tr.finish(
            "failed",
            (
                "closure_not_confirmed"
                if not any(f["state"]["input"]["grip"] for f in tr.frames)
                else (
                    "handle_offset"
                    if not any(f["state"]["owner"] for f in tr.frames)
                    else "turn_incomplete"
                )
            ),
            "door",
        )
    return tr


def x02(fault="", baseline=False, seed=1, offset=0.0, error=0.12):
    from dexterity import Palm, drive
    from mechanism import commands

    p = Palm("key", [-60, 45, 90][seed % 3])
    p.obj.x = offset
    tr = Trial("X02", "regrasp", condition=fault or "normal")
    mode = "manual" if baseline else "plan"
    for k in range(32):
        ev = drive(p, k, mode, "no_thumb" if fault == "drop" else "", error)
        tr.log(k * 20, p.state(), ev, p.stop, action=ev, assist=mode, obj=p.obj.id)
        if p.stop:
            return tr
    if not p.score():
        tr.finish("failed", "orientation_or_slip", "roll")
        return tr
    if fault == "offset":
        p.obj.x += 0.02
    m = Machine("key", key=p.obj)
    for i, u in enumerate(commands("key"), 32):
        ev = m.step(i, **u)
        tr.log(
            i * 20,
            dict(**m.state(), regrasp=True),
            ev,
            m.stop,
            action=m.owner,
            obj=p.obj.id,
            outcome="success" if m.done else "running",
        )
        if m.stop or m.done:
            break
    if not m.stop and not m.done:
        tr.finish(
            "failed",
            "entry_offset" if abs(p.obj.x) > 0.001 else "turn_incomplete",
            "insert",
        )
    return tr


def x03(fault="", baseline=False, seed=1, offset=0.0, grip_shift=0.0):
    from soft import Net
    from dexterity import Palm, drive
    from mechanism import commands

    m = Machine("scissors")
    page = Net("page")
    cloth = Net("towel")
    p = Palm("button", 0)
    tr = Trial("X03", "cut_button", condition=fault or "normal")
    for i, u in enumerate(commands("scissors")):
        u["offset"] = offset
        if fault == "back":
            u["edge"] = "back"
        ev = m.step(i, **u)
        row = tr.log(i * 20, m.state(), ev, m.stop, action=m.owner, obj="strip1")
        page.cut(row)
    if len(page.cuts) != 1:
        tr.finish(
            "failed",
            (
                "back_edge"
                if fault == "back"
                else "cut_offset" if offset else "cut_incomplete"
            ),
            "cut",
        )
        return tr
    cloth.grip("L", 0, cloth.x[0])
    for k in range(24):
        valid = not (fault == "support" and k == 10)
        if not baseline:
            for _ in range(k * 60 // 50, (k + 1) * 60 // 50):
                cloth.step({"L": cloth.base[0] + [grip_shift, 0.005, 0]}, valid=valid)
        support = valid if baseline else "L" in cloth.pins
        offset = grip_shift if baseline else float(cloth.x[0, 0] - cloth.base[0, 0])
        ev = drive(
            p,
            k,
            fault="cross" if fault == "cross" else "",
            support=support,
            offset=offset,
        )
        tr.log(
            (i + 1 + k) * 20,
            dict(**p.state(), cloth_pins=list(cloth.pins), cut=len(page.cuts)),
            ev,
            p.stop,
            action=ev,
            assist="rigid hole proxy" if baseline else "cloth supported hole proxy",
            obj="button",
            outcome="success" if p.score() and k == 23 else "running",
        )
        if p.stop:
            break
    if not tr.terminal:
        tr.finish("failed", "button_not_through", "button")
    return tr


def x04(fault="", baseline=False, seed=1, mode=None, strength=0.88):
    from exo import Plant, schedule, TARGETS
    from body import Solver, Profile, MASKS
    import numpy as np

    mode = mode or ("none" if baseline else "need")
    tr = Trial("X04", "seated", condition=fault or mode)
    p = Plant(
        Profile.size(0.96 + seed % 5 * 0.02),
        mode,
        offset=0.04 if fault == "axis" else 0,
    )
    solver = Solver(p.profile)
    target = p.geometry(np.deg2rad(TARGETS["mid"]))[1]
    for k in range(301):
        goal, intent = schedule(p, "mid", k, strength)
        if fault == "far" and k == 50:
            goal += 3
        p.step(k, goal, intent)
        if k % 5 and not p.stop:
            continue
        frame = p.state(target)
        obs = {j: frame["joints"][j] for j in MASKS[1]}
        if fault != "chest":
            obs["chest"] = frame["joints"]["chest"]
        solved = solver.solve(obs)
        frame.update(
            estimated_wrist=solved["joints"]["Rwrist"],
            trunk=solved["trunk"],
            chest_source="estimated" if fault == "chest" else "simulation",
        )
        tr.log(
            k * 10,
            frame,
            "STOP" if p.stop else "step",
            p.stop,
            assist=mode,
            observed=list(obs),
            estimated=sorted(solved["joints"].keys() - obs.keys()),
        )
        if p.stop:
            break
    if not p.stop:
        why = (
            "missing_chest"
            if fault == "chest"
            else (
                "work_limit"
                if p.work[0] > 10
                else "wrist_outside" if frame["error"] > 0.035 else ""
            )
        )
        tr.finish(
            "degraded" if fault == "chest" else "failed" if why else "success",
            why,
            "reach",
        )
    return tr


def x05(fault="", baseline=False, seed=1, mode=None, strength=0.88, error=0.09):
    import numpy as np
    from exo import Plant, schedule, TARGETS
    from body import Solver, Profile, MASKS, length
    from dexterity import Palm, drive

    mode = mode or ("none" if baseline else "need")
    tr = Trial("X05", "seated_key", condition=fault or mode)
    r = synthetic(seed, (2 if fault == "early" else 1, 1, 2, 2, 1), 1200)
    if fault == "loss":
        r.x[2850] = np.nan
    outputs = iter(stream(r, fit_fixture()))
    packet = next(outputs, None)
    p = Plant(Profile.size(1.0), mode)
    solver = Solver(p.profile)
    target = p.geometry(np.deg2rad(TARGETS["mid"]))[1]
    palm = Palm("key", -60)
    phase = "reach"
    tick = 0
    decision = {}
    key_pos = target.copy()
    for k in range(601):
        ms = k * 10
        cancel = fault == "cancel_" + phase
        while packet and r.t[packet[0]] <= ms:
            decision = packet[1]
            packet = next(outputs, None)
        goal, u = schedule(p, "mid", k, strength)
        wrist_ok = not (fault == "lost_wrist" and k == 285)
        p.step(
            k,
            goal,
            u,
            valid="stop" not in decision and wrist_ok,
            cancel_at=ms - 4 if cancel else None,
        )
        state = p.state(target)
        obs = {j: state["joints"][j] for j in MASKS[1]}
        if not wrist_ok:
            obs.pop("Rwrist")
        pose = solver.solve(obs)
        if pose is None:
            p.freeze("wrist")
        closed = decision.get("action") == "fist" and decision["closure"] >= 0.5
        if not p.stop:
            if phase == "reach":
                if closed:
                    p.freeze("early_closure")
                elif (
                    state["error"] <= 0.035
                    and length(pose["joints"]["Rwrist"] - target) <= 0.035
                ):
                    phase = "grip"
            elif phase == "grip":
                if state["error"] > 0.035:
                    phase = "reach"
                elif closed:
                    phase = "roll"
                    local = key_pos - state["wrist"]
            elif phase == "roll":
                key_pos = state["wrist"] + local
                if decision.get("closure", 0) < 0.45:
                    p.freeze("dropped")
                elif k % 2 == 0:
                    drive(palm, tick, "manual" if baseline else "plan", error=error)
                    tick += 1
                    if palm.stop:
                        p.freeze(palm.stop)
                    if tick >= 32:
                        if palm.score():
                            phase = "release"
                        else:
                            p.freeze("roll_failure")
            elif phase == "release":
                key_pos = state["wrist"] + local
                if (
                    decision.get("action") == "rest_release"
                    and decision["closure"] <= 0.1
                ):
                    phase = "done"
        if p.work[0] > 10 and not p.stop:
            p.freeze("work_limit")
        if k % 5 == 0 or p.stop or phase == "done":
            state = p.state(target)
            state.update(
                phase=phase,
                emg=decision,
                palm=palm.state() if tick else None,
                key_position=key_pos,
            )
            tr.log(
                ms,
                state,
                "STOP" if p.stop else phase,
                p.stop,
                decision.get("prediction"),
                decision.get("action"),
                dict(
                    exo=mode,
                    hand="manual script" if baseline else "assisted reorientation",
                ),
                obj=palm.obj.id,
                observed=list(obs),
                estimated=sorted(pose["joints"].keys() - obs.keys()) if pose else [],
                outcome="success" if phase == "done" and not p.stop else "running",
            )
        if p.stop or phase == "done":
            break
    if not p.stop and phase != "done":
        tr.finish("failed", "timeout", phase)
    return tr
