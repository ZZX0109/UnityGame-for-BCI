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
