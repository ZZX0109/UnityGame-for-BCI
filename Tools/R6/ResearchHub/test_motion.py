import json
import unittest
import motion


def line():
    return [dict(t_ms=100 * i, x_mm=3 * i, y_mm=4 * i, z_mm=0) for i in range(5)]


class MotionTests(unittest.TestCase):
    def test_independent_metrics(self):
        m = motion.metrics(line(), (12, 16, 1))
        self.assertEqual(m["峰速 (mm/s)"], 50)
        self.assertEqual(m["路径长度 (mm)"], 20)
        self.assertEqual(m["右手终点误差 (mm)"], 1)
        self.assertEqual(m["路径效率 (%)"], 100)
        self.assertEqual(m["平滑度 (无量纲)"], 0)
        self.assertNotIn("躯干前移 (mm)", m)

    def test_zero_distance_is_not_perfect_efficiency(self):
        m = motion.metrics([dict(row, x_mm=0, y_mm=0) for row in line()])
        self.assertNotIn("路径效率 (%)", m)
        self.assertNotIn("平滑度 (无量纲)", m)
        self.assertEqual(m["峰速 (mm/s)"], 0)

    def test_invalid_frames(self):
        for update in [dict(t_ms=100), dict(t_ms=205), dict(x_mm=float("nan")),
                       dict(z_mm=True), dict(valid=False), dict(trunk_mm=20)]:
            frames = line()
            frames[2].update(update)
            with self.subTest(update=update), self.assertRaises(ValueError):
                motion.metrics(frames)
        with self.assertRaises(ValueError):
            motion.metrics(line()[:3])

    def test_synthetic_and_reproducible(self):
        cases = motion.demo_cases()
        self.assertEqual(len({r["id"] for r in cases}), 9)
        self.assertTrue(all(r["source"] == "synthetic" for r in cases))
        self.assertEqual(json.loads(json.dumps(cases, allow_nan=False)), motion.demo_cases(42))
        self.assertNotEqual(motion.simulate("tremor", 1), motion.simulate("tremor", 2))
        self.assertNotEqual(motion.simulate("tremor", 1)["series"], motion.simulate("tremor", 2)["series"])

    def test_controlled_contrasts(self):
        m = {r["id"]: r["metrics"] for r in motion.demo_cases()}
        ref = m["baseline"]
        self.assertEqual(m["trunk"]["右手终点误差 (mm)"], ref["右手终点误差 (mm)"])
        self.assertEqual(m["trunk"]["手臂净前伸 (mm)"], 230)
        self.assertEqual(m["asymmetry"]["左右前伸最大差 (mm)"], 112)
        self.assertEqual(m["coupling"]["中指活动幅度 (°)"], 36)
        self.assertLess(m["tremor"]["平滑度 (无量纲)"], ref["平滑度 (无量纲)"])
        self.assertLess(m["tremor"]["路径效率 (%)"], ref["路径效率 (%)"])
        self.assertLess(m["slow"]["峰速 (mm/s)"], ref["峰速 (mm/s)"])
        self.assertEqual(m["limited"]["前伸量 (mm)"], 210)
        self.assertEqual(m["weakness"]["前伸量 (mm)"], 230.4)
        self.assertEqual(m["fatigue"]["前伸量 (mm)"], 240)
        a = motion.simulate("fatigue")["series"]
        self.assertGreater(a[80]["z_mm"], (a[-1]["z_mm"] - a[80]["z_mm"]))


if __name__ == "__main__":
    unittest.main()
