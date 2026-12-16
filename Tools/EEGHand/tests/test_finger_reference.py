"""Causal finger targets, independent of the user's data and training environment."""
import json
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_reference as fr


NAMES = [f"channel_{i}" for i in range(96)]
for i, pair in enumerate(fr.SENSORS):
    NAMES[64+3*i:66+3*i] = list(pair)


def training():
    events = [((4*i+1)*512, 1540+i % 3) for i in range(18)]
    base = np.full(18*4*64, .5)
    for cue, code in events:
        first = cue // 8
        base[first:first+192] = {1540: .7, 1541: .3, 1542: .5}[code]
    signals = {name: base.copy() for pair in fr.SENSORS for name in pair}
    for name in fr.SENSORS[0]:
        signals[name] = 1 - base
    signals["middle_far"].fill(np.nan)
    signals["litte_near"] = .5 + np.abs(base - .5)
    for cue, code in events[3:]:
        if code == 1541:
            first = cue // 8
            signals["litte_far"][first+112:first+192] = .9996
    return [(signals, events) for _ in fr.grip.TRAIN]


def window(target=128):
    return dict(cue_sample=512, glove_sample=target, stop_sample_exclusive=target*8)


class TestFingerReference(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with patch.object(fr.grip, "_training_data", return_value=(training(), {})) as read:
            cal = fr.fit_reference(Path("."))
        read.assert_called_once_with(Path("."))
        cls.cal = json.loads(json.dumps(cal, allow_nan=False))

    def setUp(self):
        self.x = np.full((32, 320), .5)

    def test_direction_and_incomplete_open(self):
        self.assertEqual(self.cal["fit_runs"], [1, 2, 3, 4, 5, 6])
        self.assertEqual(self.cal["channels"]["thumb_near"]["direction"], -1)
        self.assertEqual(self.cal["digits"]["middle"]["accepted"], ["middle_near"])
        self.assertFalse(self.cal["digits"]["little"]["evaluable"])
        audit = self.cal["little_audit"]
        self.assertEqual(audit["causal_current_minus_neutral"]["direction_counts"]["OPEN"]["observed"], 6)
        self.assertTrue(audit["proxy"]["accepted"])
        self.assertGreater(audit["proxy"]["training_hold_frames"]["OPEN"]["valid"], 6*96)
        self.assertAlmostEqual(audit["proxy"]["q05"], -.2)
        self.assertAlmostEqual(audit["proxy"]["q95"], .2)

    def test_per_cue_drift_and_opposite_sensor(self):
        self.x[:, 16:56] = .2
        self.x[:, 128] = .3
        self.x[:, 144:184] = .6
        self.x[:, 256] = .7
        windows = [window(), dict(window(256), cue_sample=192*8)]
        estimates = fr.apply_reference(self.cal, NAMES, self.x, windows)
        np.testing.assert_allclose(estimates, [[.25, .75, .75, .75, np.nan]]*2)
        np.testing.assert_allclose(fr.little_proxy(self.cal, NAMES, self.x, windows), [.75, .75])

    def test_only_baseline_and_current_matter(self):
        for method in (fr.apply_reference, fr.little_proxy):
            x = self.x.copy()
            w = dict(window(), cue_sample=505)  # first included tick is 64
            before = method(self.cal, NAMES, x, [w])
            x[:, :16] = np.nan
            x[:, 56:128] = .9
            x[:, 129:] = .9999
            after = method(self.cal, NAMES, x, [dict(w, action="CLOSE", slot=20, trial_id="x")])
            np.testing.assert_equal(before, after)
            x[:, 16:20] = np.nan
            np.testing.assert_equal(before, method(self.cal, NAMES, x, [w]))
            x[:, 20] = np.nan
            self.assertTrue(np.isnan(method(self.cal, NAMES, x, [w])).all())

    def test_missing_sensor_and_artifacts_never_filled(self):
        self.x[6, 128] = np.nan
        self.x[7, 128] = .3
        self.x[9:11, 128] = .7
        result = fr.apply_reference(self.cal, NAMES, self.x, [window()])
        np.testing.assert_allclose(result, [[.5, .5, np.nan, 1., np.nan]])
        self.x[13, 128:135] = [.3, .95, .91, np.nan, -1., 1.1, .7]
        proxy = fr.little_proxy(self.cal, NAMES, self.x, [window(i) for i in range(128, 135)])
        np.testing.assert_allclose(proxy, [0., np.nan, np.nan, np.nan, np.nan, np.nan, 1.])
        self.x[13, 16:21] = .95
        self.assertTrue(np.isnan(fr.little_proxy(self.cal, NAMES, self.x, [window()])).all())

    def test_disabled_proxy_and_empty_input(self):
        audit = self.cal["little_audit"]
        disabled = dict(self.cal, little_audit=dict(audit, proxy=dict(audit["proxy"], accepted=False)))
        self.assertTrue(np.isnan(fr.little_proxy(disabled, NAMES, self.x, [window()])).all())
        self.assertEqual(fr.apply_reference(self.cal, NAMES, self.x, []).shape, (0, 5))
        self.assertEqual(fr.little_proxy(self.cal, NAMES, self.x, []).shape, (0,))

    def test_schedule_and_metadata_guard(self):
        for method in (fr.apply_reference, fr.little_proxy):
            for w in (window(63), window(256), window(128.5), dict(window(), cue_sample=-1),
                      dict(window(), stop_sample_exclusive=1025),
                      dict(window(320), cue_sample=1600)):
                with self.assertRaises(ValueError):
                    method(self.cal, NAMES, self.x, [w])
            for change in (dict(session="MI"), dict(fit_runs=[1, 7]), dict(subject="S01")):
                with self.assertRaises(ValueError):
                    method(dict(self.cal, **change), NAMES, self.x, [window()])
            with self.assertRaises(ValueError):
                method(self.cal, ["unknown"]*96, self.x, [window()])
            self.assertTrue(np.isnan(method(self.cal, NAMES, self.x, [dict(window(8), cue_sample=0)])).all())

    def test_no_response_cannot_establish_direction(self):
        records = training()
        for signals, _ in records:
            signals["litte_far"].fill(.5)
        audit = fr._little_audit(records)
        self.assertFalse(audit["proxy"]["accepted"])
        self.assertIsNone(audit["proxy"]["q05"])
        json.dumps(audit, allow_nan=False)
