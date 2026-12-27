"""Cross-module experiments with shared timestamps and live state."""

from emg import synthetic, fit_fixture, stream
from mechanism import Machine
from trial import Trial


def x01(fault="", baseline=False, seed=1):
    r = synthetic(seed, (1, 1 if fault == "rest" else 2, 1), 1000)
    if fault == "loss":
        r.x[1430] = float("nan")
    m = Machine()
    tr = Trial("X01", "door", condition=fault or "normal")
    for k, (i, o) in enumerate(stream(r, fit_fixture(), not baseline)):
        u = dict(
            part="panel" if i < 1050 else "handle",
            grip=o["closure"] >= 0.50 and o.get("action") == "fist",
            rotate=12 if 1400 <= i < 1550 else 0,
            pull=0.1 if 1550 <= i < 1850 else 0,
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
    return tr


def x02(fault="", baseline=False, seed=1):
    from dexterity import Palm, drive
    from mechanism import commands

    p = Palm("key", [-60, 45, 90][seed % 3])
    tr = Trial("X02", "regrasp", condition=fault or "normal")
    mode = "manual" if baseline else "plan"
    for k in range(32):
        ev = drive(p, k, mode, "no_thumb" if fault == "drop" else "", 0.12)
        tr.log(k * 20, p.state(), ev, p.stop, action=ev, assist=mode, obj=p.obj.id)
        if p.stop:
            return tr
    if not p.score():
        tr.frames[-1]["outcome"] = "failed"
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
        if m.stop:
            break
    return tr


def x03(fault="", baseline=False, seed=1):
    from soft import Net
    from dexterity import Palm, drive
    from mechanism import commands

    m = Machine("scissors")
    page = Net("page")
    cloth = Net("towel")
    p = Palm("button", 0)
    tr = Trial("X03", "cut_button", condition=fault or "normal")
    for i, u in enumerate(commands("scissors")):
        if fault == "back":
            u["edge"] = "back"
        ev = m.step(i, **u)
        row = tr.log(i * 20, m.state(), ev, m.stop, action=m.owner, obj="strip1")
        page.cut(row)
    if len(page.cuts) != 1:
        tr.frames[-1]["outcome"] = "failed"
        return tr
    cloth.grip("L", 0, cloth.x[0])
    for k in range(24):
        valid = not (fault == "support" and k == 10)
        if not baseline:
            cloth.step({"L": cloth.base[0] + [0, 0.005, 0]}, valid=valid)
        support = valid if baseline else "L" in cloth.pins
        offset = 0 if baseline else float(cloth.x[0, 0] - cloth.base[0, 0])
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
            outcome="success" if p.score() else "running",
        )
        if p.stop:
            break
    return tr
