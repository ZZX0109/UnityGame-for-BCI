"""Regression for W02's observational contract, not Unity or PICO execution."""
from copy import deepcopy
import json
import tempfile
from pathlib import Path
import unittest

from test_grip_review import frame, synthetic, write
from w02 import (DEFAULT, acquisition, audit, by_hand, config, cup_candidate, cup_report,
                 depth, geometry, manifest)


class Diagnostics(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.file = Path(tmp.name) / "input"
        self.cfg = config(DEFAULT)
        self.rules = self.cfg["scenes"]["training"]
        self.cup = self.cfg["scenes"]["cup"]

    def test_anonymous_checkout_manifest(self):
        self.assertIsNone(manifest(self.file.parent)["installedBuild"])
        settings = self.file.parent / "ProjectSettings"
        settings.mkdir()
        (settings / "EditorBuildSettings.asset").write_text(
            "- enabled: 0\n  path: A.unity\n- enabled: 1\n  path: B.unity\n")
        self.assertEqual(manifest(self.file.parent)["enabledScenes"], ["B.unity"])

    def test_bad_configuration(self):
        for k, v in (("staleMs", 0), ("driftMm", False), ("schema", "cup-motion/1"),
                     ("penetrationToleranceMm", -1)):
            cfg = deepcopy(self.cfg)
            cfg["scenes"]["training"][k] = v
            self.file.write_text(json.dumps(cfg))
            with self.assertRaises(ValueError):
                config(self.file)

    def test_synthetic_entry_screen(self):
        a = [42, 0, 0, .8]
        self.assertFalse(cup_candidate(a, None, self.cup))
        self.assertFalse(cup_candidate(a, a, self.cup))
        self.assertFalse(cup_candidate(a, [-42, 0, 0, .81], self.cup))
        self.assertFalse(cup_candidate(a, [-42, 0, 0, -3.1], self.cup))
        self.assertTrue(cup_candidate(a, [-42, 0, 0, .8], self.cup))

    def test_cup_phase(self):
        phases = [(-1, .2, .1, "free"), (0, .009, .3, "held"),
                  (0, .01, .049, "lifted"), (1, .01, .05, "transported")]
        rows = [dict(schema="cup-motion/1", step=i, left=3, right=3, owner=owner,
                     lift=lift, travel=travel, state=state)
                for i, (owner, lift, travel, state) in enumerate(phases)]
        results = cup_report(rows, self.cup)
        self.assertTrue(all(r["matches"] for r in results))
        rows[-1].update(state="held", right=1)
        last = cup_report(rows, self.cup)[-1]
        self.assertFalse(last["matches"])
        self.assertFalse(last["ownerPinchMask"])
        with self.assertRaises(ValueError):
            cup_report(synthetic(), self.cup)

    def test_negative_support_cases(self):
        r = frame(2, 0, leftPairs=1, support=3)
        self.assertEqual(acquisition(r, 0), "confirmed_pair")
        r.update(leftPairs=0)
        self.assertEqual(acquisition(r, 0), "no_confirmed_pair")
        r.update(leftPairs=1, support=2)
        self.assertEqual(acquisition(r, 0), "pair_not_supported")
        r.update(leftPairs=2, support=5)
        self.assertEqual(acquisition(r, 0), "confirmed_pair")
        r.update(crossLeft=4)
        self.assertEqual(acquisition(r, 0), "crossed_solid")
        r.update(trackedLeft=False)
        self.assertEqual(acquisition(r, 0), "invalid_tracking")

    def test_three_proxy_channels_and_missingness(self):
        write(self.file, [frame(1, -1, leftGapMm=-1, rightGapMm=9999, physicsDt=.02),
                          frame(2, 0, leftGapMm=-4, rightGapMm=-2, stale=True),
                          dict(schema="bare-check/2", phase="FixedUpdate", step=1, epoch=0,
                               valid=True, crossGap=-.002),
                          dict(schema="bare-check/2", phase="FixedUpdate", step=1, epoch=0,
                               valid=True, crossGap=-.001),
                          dict(schema="bare-check/2", phase="FixedUpdate", step=2, epoch=0,
                               valid=True, crossGap=-1),
                          dict(schema="grip-table-probe/1", step=1, epoch=0, id=601,
                               attempt=1, mode=0, gapMm=-.5, valid=True)])
        data = audit(self.file, "training", self.cfg)
        obj = data["objects"][0]["handPropProxy"]
        self.assertEqual(obj["Left"]["depthP95Mm"], 1)
        self.assertIsNone(obj["Right"]["fraction"])
        self.assertEqual(data["handHandTipProxy"]["depthP95Mm"], 2)
        self.assertEqual(data["handHandTipProxy"]["measured"], 1)
        self.assertEqual(data["objectTableProbe"][0]["depthP95Mm"], .5)
        self.assertIsNone(geometry([], 0)["objectTableProbe"])

    def test_depth_episode(self):
        samples = [(1, 0, -2, .02), (2, 0, -4, .02), (4, 0, -6, .02),
                   (5, 1, -8, .02), (6, 1, -1, .02)]
        result = depth(samples, 1)
        self.assertEqual(result["fraction"], 4 / 5)
        self.assertEqual(result["longestObservedMs"], 40)
        self.assertEqual(result["depthP95Mm"], 8)

    def test_timing(self):
        rows = [frame(i, -1, physicsDt=.02, trackedLeft=i not in (2,3), leftSequence=i,
                      dynamicAt=i*.02-.01) for i in range(1, 6)]
        rows[1].update(leftSequence=1)
        rows[4].update(epoch=2)
        result = by_hand(rows, "Left", self.rules)
        self.assertEqual(result["sequencePairs"], 3)
        self.assertAlmostEqual(result["repeatedSequenceFraction"], 1/3)
        # Epoch changes invalidate the boundary step for both hands.
        self.assertAlmostEqual(result["validTimeFraction"], .4)
        self.assertEqual(result["longestObservedOutageMs"], 40)
        self.assertEqual(result["counts"]["epochChanged"], 1)
        self.assertEqual(by_hand(rows, "Right", self.rules)["validTimeFraction"], .8)
        rows[3].update(observedAt=0)
        self.assertEqual(by_hand(rows, "Left", self.rules)["firstWarningStep"]["observedAtBackwards"], 4)
        rows[0].pop("physicsDt")
        self.assertIsNone(by_hand(rows, "Left", self.rules)["validTimeFraction"])

    def test_training_events(self):
        write(self.file, synthetic())
        data = audit(self.file, "training", self.cfg)
        self.assertEqual(data["objects"][0]["events"][1]["event"], "recovering")
        self.assertEqual(data["objects"][0]["maxRecordedDriftMm"], 28)
        self.assertFalse(data["objects"][-1]["events"])
        self.assertIsNone(data["installedBuild"])


if __name__ == "__main__":
    unittest.main()
