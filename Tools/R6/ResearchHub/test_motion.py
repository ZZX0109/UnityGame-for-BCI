import json
import math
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


class SpectralTests(unittest.TestCase):
    def test_author_example_and_scale(self):
        speed = [math.exp(-5 * (i / 100)**2) for i in range(-100, 100)]
        s = motion.sparc(speed, 100)
        self.assertAlmostEqual(s, -1.41403, places=5)
        self.assertAlmostEqual(s, motion.sparc((v * 1000 for v in speed), 100))
        self.assertLess(motion.sparc(speed + speed, 100), s)

    def test_against_direct_dft(self):
        import cmath
        speed = [1, 2, 8, 4, 3, 9, 0.1, 4, 3]
        n = 256
        def norm(k):
            return abs(sum(v * cmath.exp(-2j * math.pi * i * k / n)
                           for i, v in enumerate(speed))) / sum(speed)
        mag = [norm(k) for k in range(65)]  # 40 Hz sampling, 10 Hz cutoff
        last = max(i for i, a in enumerate(mag) if a >= 0.3)
        expected = -sum(math.dist((i / last, mag[i]), ((i-1) / last, mag[i-1]))
                        for i in range(1, last+1))
        self.assertAlmostEqual(motion.sparc(speed, 40, threshold=0.3), expected)

    def test_spectral_edges(self):
        self.assertIsNone(motion.sparc([0] * 10, 100))
        self.assertIsNone(motion.sparc([2] * 7, 100))
        self.assertIsNone(motion.sparc([1] * 80, 100, cutoff_hz=0.001))
        with self.assertRaises(ValueError):
            motion.sparc([1, -1], 100)
        with self.assertRaises(ValueError):
            motion.sparc([1] * 10, 0)
        with self.assertRaises(ValueError):
            motion.sparc([1, float("nan")], 100)


class ResamplingTests(unittest.TestCase):
    @staticmethod
    def frames(times):
        return [dict(t_ms=t, x_mm=t, y_mm=0, z_mm=0) for t in times]

    def test_jitter_and_optional_channel(self):
        samples = self.frames([0, 8, 17, 30, 43, 49, 60, 71, 79, 90, 102])
        samples[1]["trunk_mm"] = 3.0
        result = motion.segmented_metrics(samples, (102, 0, 0))
        self.assertEqual(result["scored_pct"], 100)
        entry, = result["segments"]
        self.assertEqual(entry["step_ms"], 10.2)
        self.assertEqual(entry["resampled_frames"], 11)
        self.assertEqual(entry["omitted_channels"], ["trunk_mm"])
        self.assertEqual(entry["metrics"]["峰速 (mm/s)"], 1000)
        self.assertEqual(entry["metrics"]["右手终点误差 (mm)"], 0)
        self.assertIn("SPARC (无量纲)", entry["metrics"])

    def test_invalid_and_gap_do_not_bridge(self):
        for update in (dict(valid=False), dict(x_mm=None), dict(z_mm=float("inf"))):
            with self.subTest(update=update):
                rows = self.frames([0, 10, 20, 30, 40, 50, 60, 70, 80, 190, 200])
                rows[4].update(update)
                rows[3]["x_mm"] = 30
                for r in rows[5:]:
                    r["x_mm"] += 500
                result = motion.segmented_metrics(rows, (700, 0, 0))
                self.assertEqual(result["coverage_pct"], 35)
                self.assertEqual(result["scored_pct"], 30)
                a, b, c = result["segments"]
                self.assertEqual((a["end_ms"], b["start_ms"]), (30, 50))
                self.assertEqual(c["reason"], "too_short")
                for segment in [a, b]:
                    self.assertEqual(segment["metrics"]["路径长度 (mm)"], 30)
                    self.assertNotIn("右手终点误差 (mm)", segment["metrics"])
                json.dumps(result, allow_nan=False)

    def test_bad_clock_and_dropout(self):
        with self.assertRaises(ValueError):
            motion.segmented_metrics(self.frames([1, 1]))
        rows = [dict(valid=False, t_ms=i) for i in range(10)]
        result = motion.segmented_metrics(rows)
        self.assertEqual((result["coverage_pct"], result["scored_pct"]), (0, 0))
        self.assertEqual(result["segments"], [])
        self.assertEqual(result["invalid_frames"], 10)

    def test_uniform_roundtrip(self):
        for case in motion.demo_cases():
            m = motion.segmented_metrics(case["series"], motion.TARGET)
            self.assertEqual(m["segments"][0]["metrics"], case["metrics"])


if __name__ == "__main__":
    unittest.main()
