import importlib.util
import unittest

if importlib.util.find_spec("numpy"):
    from glove_channels import audit, fixture, template, replay, fault_fixture


@unittest.skipUnless(importlib.util.find_spec("numpy"), "glove geometry requires NumPy")
class GloveTest(unittest.TestCase):
    def test_template_and_repeat(self):
        blank = audit(template())
        self.assertTrue(all(not r["ready"] for r in blank["sizes"]))
        self.assertEqual(len(blank["channels"]), 10)
        self.assertTrue(all(r["calibration"] is None for r in blank["channels"]))
        sample = fixture()
        self.assertEqual(audit(sample)["sizes"][1]["repeat_review"], ["palm_width"])
        sample["hands"][0]["dimensions_mm"]["index"]["source"] = None
        with self.assertRaises(ValueError):
            audit(sample)

    def test_roles_and_clock(self):
        doc = fixture()
        rows = audit(doc)["channels"]
        self.assertEqual(
            {r["role"] for r in rows if r["calibration"] is None},
            {"target", "echo", "estimated", "missing"},
        )
        for change in (dict(role="echo"), dict(clock="remote"), dict(side=2), dict(quality="bad")):
            d = fixture()
            d["channels"][0]["samples"][2].update(change)
            self.assertIsNone(audit(d)["channels"][0]["calibration"])

    def test_independent_reference_and_holdout(self):
        for change in (
            dict(instrument="mock"),
            dict(time_s=9.0),
            dict(independent=False),
            dict(deg=None),
        ):
            d = fixture()
            d["channels"][0]["samples"][2]["reference"].update(change)
            self.assertIsNone(audit(d)["channels"][0]["calibration"])
        d = fixture()
        d["channels"][0]["samples"][2]["pose"] = "A"
        with self.assertRaises(ValueError):
            audit(d)

    def test_redon_does_not_refit(self):
        d = fixture()
        a = audit(d)["channels"][0]["calibration"]
        self.assertAlmostEqual(a["redon_mae_deg"], 2.4)
        d["channels"][0]["samples"][-1]["deg"] += 10
        b = audit(d)["channels"][0]["calibration"]
        self.assertEqual(a["slope"], b["slope"])
        self.assertEqual(a["offset_deg"], b["offset_deg"])
        self.assertAlmostEqual(b["max_abs_drift_deg"], 14.4)

    def test_faults_and_fresh_binding(self):
        events = fault_fixture()
        observations = replay(events, 1)
        self.assertEqual([i for i, r in enumerate(observations) if r["eligible"]], [2, 15])
        self.assertTrue(all(r["readback_deg"] is None for r in observations if not r["eligible"]))
        self.assertTrue(
            {"reordered", "wrong_side", "disconnected", "stale"}.issubset(
                {r["reason"] for r in observations}
            )
        )
        # A stale sample from before the new confirmation must not resurrect an old result.
        events[-1]["captured_s"] = 1.59
        self.assertFalse(replay(events, 1)[-1]["eligible"])
        events[-1].update(captured_s=1.69, epoch=1)
        self.assertEqual(replay(events, 1)[-1]["reason"], "invalid_epoch")

    def test_reset_after_wrong_source(self):
        events = fault_fixture()[:3]
        result = replay(events[:2] + [dict(events[2], role="target"), events[2]], 1)
        self.assertEqual([r["reason"] for r in result][-2:], ["no_readback", "invalid_epoch"])
        self.assertFalse(any(r["eligible"] for r in result))
