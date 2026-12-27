import unittest
import itertools
from mechanism import Machine, run, JOINTS, commands


class Mechanisms(unittest.TestCase):
    def test_sweep(self):
        for name, size, mirror, bias in itertools.product(
            JOINTS, [0.85, 1.2], [-1, 1], [0, 0.002, 0.06]
        ):
            with self.subTest(name=name, size=size, mirror=mirror, bias=bias):
                tr = run(name, scale=size, mirror=mirror, bias=bias)
                self.assertEqual(tr.frames[-1]["outcome"] == "success", bias < 0.06)
                self.assertFalse(run(name, True).frames[-1]["outcome"] == "success")

    def held(self, kind="door"):
        m = Machine(kind)
        for i in range(3):
            m.step(i, grip=True)
        return m

    def test_gate(self):
        m = self.held()
        m.step(3, grip=True, pull=1)
        self.assertEqual(m.q, 0)
        m.step(4, grip=True, rotate=-50)
        self.assertFalse(m.unlock)
        m.step(5, grip=True, rotate=100, pull=0.15)
        self.assertTrue(m.unlock and m.limit > 0)
        q = m.q
        m.step(6)
        m.step(7)
        self.assertTrue(m.q == q and not m.owner)
        self.assertFalse(Machine().step(1, rotate=40) == "drive")

    def test_exchange(self):
        for n in [1, 3]:
            for kind in JOINTS:
                m = self.held(kind)
                self.assertEqual(m.step(3, grip=True, side="L"), "support_only")
                self.assertEqual(m.owner, "R")
                m.step(4, grip=True, side="L", transfer=True, giver_open=True)
                self.assertEqual(m.owner, "L")
                m.step(5, side="L")
                self.assertEqual(m.step(6 + n, side="L"), "STOP")
                self.assertEqual(m.step(9, grip=True), "STOP")
                self.assertEqual(run(kind).frames[-1]["outcome"], "success")
        self.assertEqual(self.held().step(3, slip=True), "STOP")

    def test_key(self):
        m = self.held("key")
        self.assertEqual(m.step(3, grip=True, rotate=90), "shallow")
        m.step(4, grip=True, pull=0.023, rotate=-80)
        self.assertEqual(m.turn, 0)
        m.step(5, grip=True, rotate=80)
        self.assertEqual(m.step(6, grip=True, pull=-0.023), "blocked_extraction")
        self.assertFalse(m.done)

    def test_tools(self):
        m = self.held("driver")
        for i, a in enumerate([170, -170, 160]):
            m.step(i + 3, grip=True, press=0.004, angle=a, bit="cross")
        self.assertEqual(m.turn, -10)
        m.step(6, grip=True, angle=0)
        self.assertIsNone(m.prev)
        for edge in ["both", "back", "handle", None]:
            m = Machine("scissors")
            for i, c in enumerate(commands("scissors") * 2):
                m.step(i, **dict(c, edge=edge))
            self.assertEqual(len(m.cuts), int(edge == "both"))

    def test_jam(self):
        m = self.held("drawer")
        self.assertEqual(m.step(3, grip=True, pull=0.1, offset=0.07), "jam")
        m.step(4, grip=True, pull=0.1)
        self.assertAlmostEqual(m.q, 0.1)

    def test_stop_drops_drive(self):
        for kind in JOINTS:
            m = self.held(kind)
            self.assertEqual(m.step(3, valid=False), "STOP")
            self.assertEqual(m.drive, 0)
            self.assertEqual(m.step(4, grip=True), "STOP")
            self.assertIsNone(m.owner)

    def test_no_unlock_by_alignment_after_bad_twist(self):
        m = self.held()
        m.step(3, grip=True, offset=0.08, rotate=40)
        m.step(4, grip=True, pull=0.6)
        self.assertFalse(m.unlock)

    def test_shaft_cannot_bank_reverse(self):
        m = self.held("driver")
        for i, a in enumerate([0, -90, 0]):
            m.step(i + 3, grip=True, press=0.004, angle=a, bit="cross")
        self.assertAlmostEqual(m.q, 0.0005)

    def test_support_is_not_carried_into_new_grip(self):
        m = self.held("drawer")
        m.step(3, grip=True, side="L")
        self.assertEqual(m.support, "L")
        for k in [4, 5]:
            m.step(k, grip=False)
        self.assertIsNone(m.support)
        for k in range(6, 10):
            m.step(k, grip=True, pull=0.085, place=True)
        self.assertNotEqual(m.phase, "loaded")
