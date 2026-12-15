"""Timing, scalp isolation, causal transforms and command routing on generated fixtures."""
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import uhd_decode as core
import uhd_filterbank as spatial
import uhd_commands as command
import uhd_trace as trace
import uhd_check
import replay_audit
import uhd_score


def events():
    onset = np.arange(25)*8*600 + 10*600
    markers = np.zeros(onset[-1]+6*600)
    markers[600:3600] = 1
    for i, t in enumerate(onset):
        markers[t:t+3000] = i%5 + 2
    markers[onset[-1]+3000:] = 7
    return onset, np.arange(len(markers))/600, markers


class TestUhdDecode(unittest.TestCase):
    def test_perturbation_stops_at_next_history_boundary(self):
        t, clock, codes = events()
        _, labels = core.schedule(clock, codes)
        x = np.ones((2, len(clock)))
        np.testing.assert_array_equal(uhd_check.perturb(x, t, labels), t)
        for start in t:
            self.assertTrue(np.isfinite(x[:, start-1800:start+1800]).all())
            self.assertTrue(np.isnan(x[:, start+1800:start+3000]).all())

    def test_ignore_rest_and_final_transition_to_seven(self):
        t, clock, codes = events()
        starts, labels = core.schedule(clock, codes)
        np.testing.assert_array_equal(t, starts)
        np.testing.assert_array_equal(labels, np.tile(np.arange(5), 5))
        with self.assertRaisesRegex(ValueError, "600 Hz"):
            core.schedule(clock+.1, codes)
        codes[t[2]] = 0
        with self.assertRaisesRegex(ValueError, "five full"):
            core.schedule(clock, codes)

    def test_cue_permutation_and_future_samples_cannot_change_feature_vectors(self):
        t, clock, codes = events()
        mask = (codes >= 2) & (codes <= 6)
        codes[mask] = (codes[mask]-1) % 5 + 2
        starts, y = core.schedule(clock, codes)
        np.testing.assert_array_equal(t, starts)
        self.assertEqual(y[0], 1)
        rng = np.random.default_rng(67)
        eeg = rng.normal(size=(256, t[0]+2100))
        xyz = rng.uniform([-55, -35, 30], [-5, 35, 60], size=(256, 3))
        matrix, keep = spatial.projection(xyz)
        self.assertEqual(len(set(keep)), 32)
        np.testing.assert_allclose(matrix.sum(axis=1), 0, atol=1e-12)
        with threadpool_limits(limits=1):
            def extract():
                result = core.compute(eeg, starts[:1], np.eye(256))
                extras = spatial.regional(eeg, starts[:1], matrix)
                return dict(result, **{f"regional{i}": v for i, v in enumerate(extras)})
            src = extract()
            eeg[:, starts[0]+1800:] *= -1
            eeg[:, :starts[0]-1800] *= -1
            change = extract()
            for k in src:
                np.testing.assert_array_equal(src[k], change[k])
            eeg[0, starts[0]:] *= -1
            cue = extract()
            np.testing.assert_allclose(src["precue"], cue["precue"], atol=1e-11, rtol=0)
            self.assertFalse(np.array_equal(src["broadband"], cue["broadband"]))
        with self.assertRaisesRegex(ValueError, "Truncated"):
            core.compute(eeg, [1799], np.eye(256))

    def test_csp_positive_and_nested_selection_excludes_negative_control(self):
        rng = np.random.default_rng(51)
        x = np.stack([[spatial.covariance(rng.normal(size=(8, 50))) for _ in range(3)]
                      for _ in range(25)])
        y = np.tile(np.arange(5), 5)
        f = spatial.spatial_filters(x, y)
        self.assertEqual(f.shape, (3, 20, 8))
        self.assertTrue(np.isfinite(spatial.csp_power(x, f)).all())
        self.assertTrue(np.isfinite(spatial.logmap(x)).all())
        self.assertNotIn("precue", spatial.CANDIDATES)
        with self.assertRaisesRegex(ValueError, "Missing training class"):
            spatial.spatial_filters(x, y*0)

    def test_command_export_uses_no_reference_or_measured_glove(self):
        t, _, _ = events()
        clocks = [dict(subject="S2", run=2, seq=i, trial_id=f"S2-R02-{i:03}",
                       cue_sample=int(s), stop_sample_exclusive=int(s+1800)) for i, s in enumerate(t, 1)]
        # Force all 25 guesses to be wrong and require those errors in the replay.
        y = np.tile(np.arange(5), 5)
        prob = np.eye(5)[(y+1) % 5]
        with TemporaryDirectory() as work:
            root = Path(work)
            core.write(root/"pilot", clocks, dict(broadband=prob, precue=prob), "broadband", y)
            self.assertEqual(uhd_score.evaluate(root, "pilot")[0]["models"]["selected"]["correct"], 0)
            (root/"pilot/reference.jsonl").unlink()
            command.export(root, "pilot")
            wire = (root/"pilot/playback/predictions/R02.jsonl").read_bytes()
            session = dict(dataset="LeeUHD", subject="S2", mode="fingers", session="ME",
                           run="R02", available=75)
            rows = replay_audit.expected(wire, session)
            inventory = root/"pilot/playback/inventory.json"
            index = replay_audit.windows(inventory, session, rows)
            self.assertEqual(len(index), 75)
            for i in range(25):
                self.assertEqual(rows[3*i+2]["values"].index(0), (i+1) % 5)
                self.assertNotIn("glove_sample", index[3*i+2])
                self.assertNotIn("cue", rows[3*i+2])
            rows[2]["values"][0] = 0.
            with self.assertRaisesRegex(ValueError, "wrong finger"):
                replay_audit.windows(inventory, session, rows)

    def test_trace_rejects_transient_motion_of_other_fingers(self):
        finger = [.5]*20
        finger[4:7] = [0.]*3
        poses = [dict(applied20=finger.copy()), dict(applied20=finger.copy())]
        self.assertEqual(trace.measure(poses, 1)["minimum_final_extension"], .5)
        poses[0]["applied20"][16] = .6
        with self.assertRaisesRegex(ValueError, "Unexpected motion"):
            trace.measure(poses, 1)
