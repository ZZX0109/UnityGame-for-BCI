"""No substitution of another digit or an unmeasured glove frame."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import little_decode as ld


class LittleDecodeTests(unittest.TestCase):
    def test_mask_preserves_time_and_unclipped_predictions(self):
        model = dict(family="example", center=[0], scale=[1], coefficients=[1],
                     intercept=0., mean=.5, template=[.3]*ld.SLOTS)
        windows = [dict(trial_id=1, stop_sample_exclusive=512+i*ld.STEP,
                        glove_sample=64+i*8) for i in range(3)]
        batch = ld.Run({"example": np.array([[.2], [.9], [1.2]])}, np.array([0., np.nan, 1.]),
                       None, dict(run=9, windows=windows))
        with TemporaryDirectory() as work, patch("builtins.print"):
            folder = Path(work)
            ld.measure(folder, [batch], dict(model=model, baseline=model))
            frames = [json.loads(line) for line in (folder/"frames.jsonl").read_bytes().splitlines()]
            scores = ld.cm.load(folder/"scores.json")
            self.assertIsNone(frames[1]["reference"])
            self.assertEqual([f["native_sample"] for f in frames], [64, 72, 80])
            self.assertEqual(frames[2]["time_s"], 1.25)
            self.assertEqual(frames[2]["raw"], 1.2)
            for metric in scores["pooled"].values():
                self.assertEqual((metric["valid"], metric["total"]), (2, 3))
            self.assertAlmostEqual(scores["R09"]["raw"]["mae"], .2)

    def test_never_replace_missing_sensor_with_ring(self):
        with patch.object(ld.cohort, "read", return_value=([], [])), \
             patch.object(ld.cm, "load", return_value={"files": []}):
            for selected in ([], ["ring_far"], ["litte_far", "ring_far"]):
                with self.subTest(selected=selected), self.assertRaisesRegex(ValueError, "Missing little"):
                    ld.load_stage(Path("."), None, Path("."), 7, "test",
                                  {"selected": {"little": selected}})
