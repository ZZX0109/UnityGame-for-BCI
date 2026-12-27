"""Explicit Python 3.11 / PyBullet checks outside the primary Python 3.12 suite."""

from rim_study import run_one
from pad_geometry import verify, p


def run():
    p.connect(p.DIRECT)
    try:
        for seed, mode, cond, arm in [
            (110231, "pinch", "reduced", "flat"),
            (110231, "pinch", "reduced", "compact"),
            (104248, "wrap", "reduced", "compact"),
            (111013, "pinch", "reduced", "flat"),
            (116000, "wrap", "slick", "compact"),
            (116000, "wrap", "slick", "rim"),
            (116000, "wrap", "slick", "misaligned"),
            (116000, "wrap", "slick", "registered"),
            (116001, "pinch", "reduced", "launch"),
            (116000, "wrap", "slick", "compact"),
        ]:
            t = []
            r = run_one(seed, mode, cond, arm, t)
            assert len(t) == 264 and not p.getNumConstraints()
            if seed == 110231:
                assert r["strict"] == (arm == "compact")
            assert abs(r["preposition_mm"]) <= 1.5
            if arm == "registered":
                assert abs(r["preposition_mm"] - (r["rim_z_mm"] - 21.4)) <= 0.30001
            if seed == 111013:
                assert r["drop"] and not r["inactive_hits"]
            assert not r["floor_hits"]
            assert all(
                max(q["motor_limits"][0], sum(q["motor_limits"][1:])) <= 9.6000001
                for q in t
            )
            assert all(q["target"][2] <= 0.064 for q in t)
            if r["strict"]:
                for key, bad in [
                    ("lag_mm", 8.0001),
                    ("slip_mm", 8.0001),
                    ("moved_mm", 24.9999),
                    ("supported", 0),
                    ("opened", 7),
                    ("inactive_hits", 1),
                ]:
                    try:
                        verify(dict(r, **{key: bad}))
                    except ValueError:
                        pass
                    else:
                        raise AssertionError(key)
            print(
                seed,
                mode,
                arm,
                r["strict"],
                r["stop"] or r["outcome"],
                round(r["slip_mm"], 3),
            )
    finally:
        p.disconnect()


if __name__ == "__main__":
    run()
