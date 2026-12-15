"""Controls for new-person evaluation of the frozen covariance feature method."""
import json
from pathlib import Path
import sys
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_confirm as confirm


class TestFingerConfirm(unittest.TestCase):
    def test_groups_are_disjoint_and_plan_roundtrips(self):
        cohorts = [*confirm.fs.DEV, *confirm.fs.NEW[:8], *confirm.GROUPS[3], *confirm.GROUPS[4]]
        self.assertEqual(cohorts, [f"sub-{i:02}" for i in range(1, 21)])
        self.assertEqual(json.loads(json.dumps(confirm.PROTOCOL)), confirm.PROTOCOL)
        self.assertEqual(confirm.PROTOCOL["primary"], "spatial")
        self.assertIn("broadband", confirm.COMPARATORS)

    def test_only_prespecified_methods_and_complete_random_trials(self):
        y = np.tile(np.arange(5), (2, 15))
        choices = {k: (y+1)%5 for k in confirm.COMPARATORS}
        with self.assertRaisesRegex(ValueError, "Unexpected analyses"):
            confirm.summary(["a", "b"], y, choices, draws=19)
        choices[confirm.SELECTED] = y
        result = confirm.summary(["a", "b"], y, choices, draws=19)
        self.assertEqual(result["methods"]["spatial"]["correct"], 150)
        self.assertEqual(result["methods"]["spatial"]["p_greater"], .05)
        self.assertEqual(result["comparisons"]["broadband"]["difference"]["delta"], 1.)
        with self.assertRaisesRegex(ValueError, "Invalid cohort"):
            confirm.summary(["a", "a"], y, choices, draws=19)
        y[0, 3] = y[0, 2]
        with self.assertRaisesRegex(ValueError, "Unbalanced"):
            confirm.summary(["a", "b"], y, choices, draws=19)
