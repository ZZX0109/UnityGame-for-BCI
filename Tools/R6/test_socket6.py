import unittest
from socket6 import Gauge, run, scene
from mechanism import Machine, commands


class Tools(unittest.TestCase):
    def test_no_retreat_on_rotated_key(self):
        import numpy as np
        from socket6 import Guide

        ctl = Guide("bounded")
        ctl.stage = "turn"
        cmd, rot = ctl.step(
            "blocked", dict(depth=0.021, roll=53.0, xy=np.array([0.0051, 0.0])), 53.0
        )
        self.assertTrue(ctl.reason)
        self.assertFalse(cmd.any() or rot.any())

    def test_limits(self):
        for kind in ("key", "driver"):
            a = dict(scene(71000, kind), offset=0.022)
            self.assertFalse(run(kind, a, "manual")["ok"])
            self.assertEqual(run(kind, a, "hint")["aid"], 0)
            r = run(kind, a, "bounded")
            self.assertTrue(r["ok"] and r["retries"] <= 3 and r["aid"] <= 24.001)
            for f in ("profile", "unloaded", "reverse", "occlusion"):
                self.assertFalse(run(kind, a, "bounded", f)["ok"])
            self.assertFalse(run(kind, dict(a, offset=0.08), "bounded")["ok"])
        self.assertTrue(run("driver", dict(a, offset=0), "bounded", "camout")["ok"])

    def test_drawer(self):
        for x in (0, 0.4):
            m = Machine("drawer")
            for k, u in enumerate(commands("drawer")):
                if u.get("place"):
                    u["parcel"][0] = x
                m.step(k, **u)
            self.assertEqual(m.done, x == 0)
