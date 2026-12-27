"""Artificial identity and mismatch tests for the comparator, never runtime evidence."""

import unittest
from rail_compare import compare


def pair():
    rows = []
    trace = []
    for k in range(264):
        row = dict.fromkeys(
            "x y z qx qy qz leftX rightX leftY rightY thumb_N opposing_N table_N passed dx_m dz_m Lx_N Ly_N Rx_N Ry_N".split(),
            0.0,
        )
        row.update(
            tick=k,
            time_s=(k + 1) / 240,
            release=-1,
            qw=-1,
            abort="slip",
            mass_kg=0.2,
            mu=0.18,
            width_m=0.05,
            compensated=1,
        )
        rows.append(row)
        trace.append(
            dict(
                k=k,
                x=0,
                y=0,
                h=0,
                rotation=[1, 0, 0, 0],
                left=[0, 0],
                right=[0, 0],
                loads=[0, 0, 0],
                release=-1,
            )
        )
    return rows, dict(
        case=dict(
            seed=0,
            mass=0.2,
            mu=0.18,
            width=0.05,
            dx=0,
            dy=0,
            mode="new",
            passed=0,
            reason="slip",
        ),
        trace=trace,
    )


class RailCompareTests(unittest.TestCase):
    def test_mismatch_and_failure(self):
        rows, record = pair()
        result = compare(rows, record)
        self.assertTrue(result["match"])
        self.assertFalse(result["completed"])
        rows[18]["z"] = 0.00101
        self.assertEqual(compare(rows, record)["first_pose_mismatch"], 18)
        rows[18]["z"] = 0
        rows[18]["thumb_N"] = 0.01
        self.assertFalse(compare(rows, record)["match"])

    def test_inputs(self):
        rows, record = pair()
        with self.assertRaises(ValueError):
            compare(rows[:-1], record)
        rows[2]["mu"] = 0.04
        with self.assertRaises(ValueError):
            compare(rows, record)
        rows[2]["mu"] = 0.18
        rows[22]["y"] = float("nan")
        with self.assertRaises(ValueError):
            compare(rows, record)
