"""Opt-in Python 3.11 / PyBullet regressions, independent of the 3.12 test suite."""

from carriage import Brake, Traction, Sensors, lift, p, LIMIT


def verify():
    # A single supported sample or a dropout must not latch the stall detector.
    ctl = Traction()
    ctl.start, ctl.weight, ctl.contact_run = 39, 2.0, 4
    contact = Sensors(0.0015, 0.0, 9.0, 9.0, 0.8)
    for k, sample in enumerate(
        [contact, contact._replace(support=0.4), contact, contact._replace(thumb=0),
         contact, contact._replace(z=0.0005), contact, contact], 40
    ):
        ctl.step(k, sample, [0.02] * 5)
        if bool(ctl.stop) != (k == 47):
            raise AssertionError((k, ctl.stop))
    if ctl.stop != "traction_shortfall":
        raise AssertionError(ctl.stop)
    p.connect(p.DIRECT)
    try:
        for seed, mode, cond, expected in [
            (109000, "pinch", "reduced", (True, True)),
            (109002, "wrap", "slick", (False, False)),
            (109010, "tripod", "reduced", (False, True)),
            (109000, "pinch", "reduced", (True, True)),
        ]:
            for cls, ok in zip((Brake, Traction), expected):
                trace = []
                row = lift(seed, mode, cond, cls, trace)
                if row["strict"] != ok or len(trace) != 264 or row["false_hold"]:
                    raise AssertionError(row)
                if seed == 109002 and cls is Traction and (
                    row["stop"] != "traction_shortfall" or not row["refuse"]
                    or any(t["stop"] != row["stop"] for t in trace[row["abort_tick"]:])
                ):
                    raise AssertionError(row)
                if any(
                    t["load"] > 9.6 or t["target"][2] > 0.064 or
                    (t["release"] == t["k"] and prev["sensors"]["support"] <= LIMIT)
                    for prev, t in zip(trace, trace[1:])
                ):
                    raise AssertionError("budget or airborne release")
                print(seed, mode, cond, cls.__name__, row["stop"] or row["outcome"])
    finally:
        p.disconnect()


if __name__ == "__main__":
    verify()
