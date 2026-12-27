"""Run with a local repository holding the pinned R4 commit. Builds in a temporary directory."""

import json
import subprocess
import sys
import tempfile
import unittest
from dataclasses import replace
from pathlib import Path

import experiment
import report

REPO = None


class Study(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        global np, c, e
        if REPO is None:
            raise unittest.SkipTest("run test_study.py with a repository containing R4")
        cls.workspace = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.workspace.cleanup)
        cls.work = Path(cls.workspace.name)
        experiment.setup(REPO, cls.work)
        import cohorts as c
        import estimator as e
        import numpy as np

        cls.weights = e.fit()
        cls.trial = c.paired(5000)[0]

    def stream(self, case, mode="filtered", chunk=100):
        return e.predict(self.weights, mode, case.samples, case.valid, chunk=chunk)

    def run_gate(self, packets):
        proc = subprocess.run(
            ["dotnet", str(self.work / "bin/Debug/net8.0/Bench.dll")],
            input="5000\t" + json.dumps(packets) + "\n",
            text=True,
            capture_output=True,
            check=True,
        )
        return json.loads(proc.stdout)["fixed50"]

    def test_seed_partitions(self):
        sets = [
            set(ids)
            for ids in (
                c.TRAIN,
                c.TUNE,
                c.FRESH,
                c.OLD,
                c.SHIFT,
                c.CONTROL,
                range(1000, 1012),
            )
        ]
        self.assertEqual(sum(map(len, sets)), len(set.union(*sets)))
        self.assertEqual((len(c.TRAIN), len(c.TUNE), len(c.FRESH)), (128, 128, 1024))
        self.assertEqual(tuple(e.MODES), report.METHODS)

    def test_reference_and_controls(self):
        for i in (12000, 12019, 12053, 12255):
            grip, idle = c.paired(i, True)
            np.testing.assert_array_equal(grip.samples[:250], idle.samples[:250])
            self.assertEqual(grip.truth(grip.close[0]), "REST")
            self.assertEqual(grip.truth(grip.close[1]), "CLOSE")
            self.assertEqual(grip.truth(grip.opened[0] + 4), "OPEN")
            with self.assertRaises(ValueError):
                c.nuisance(grip, i)
            for case, base in zip(c.paired(i, True, drift_source=True), (grip, idle)):
                np.testing.assert_array_equal(case.samples[:1550], base.samples)
                self.assertEqual(c.nuisance(case, i).samples.shape, (1525, 32))
        controls = dict(c.negative(13001))
        self.assertEqual(controls["close_only"].opened, (0, 0))
        self.assertEqual(controls["open_only"].close, (0, 0))
        self.assertGreater(
            controls["reversed"].close[0], controls["reversed"].opened[1]
        )

    def test_fast_forward_matches_training_libraries(self):
        windows = np.lib.stride_tricks.sliding_window_view(
            self.trial.samples[:, e.ELECTRODES], 250, axis=0
        )[::50]
        x = e.features(windows)
        self.assertEqual(x.shape, (27, 40))
        for name, expected in [
            (
                "network",
                self.weights.net.predict_proba(self.weights.scaler.transform(x)),
            ),
            ("spatial", self.weights.linear.predict_proba(x)),
        ]:
            m = self.weights.stream(name)
            np.testing.assert_allclose(
                [m.probabilities(v) for v in x], expected, rtol=1e-10, atol=1e-12
            )
        np.testing.assert_allclose(e.TRANSITION.sum(axis=1), np.ones(3))
        np.testing.assert_array_equal(
            e.TRANSITION, e.TRANSITION[[1, 0, 2]][:, [1, 0, 2]]
        )

    def test_reset_chunking_and_no_annotations(self):
        for mode in e.MODES[1:]:
            stream = self.stream(self.trial, mode)
            self.stream(c.paired(5001)[0], mode)
            swapped = replace(
                self.trial, close=self.trial.opened, opened=self.trial.close
            )
            self.assertEqual(stream, self.stream(swapped, mode, chunk=37))
            for p in stream[0]:
                self.assertFalse(set(p) & {"label", "truth", "target", "cue", "seed"})
                if p["decision"]:
                    self.assertEqual(
                        p["command"], "REJECT" if p["score"] < 0.60 else p["prediction"]
                    )

    def test_no_future(self):
        for cut in (250, 651, 1000, 1338):
            after = self.trial.samples.copy()
            after[cut:] *= -0.1
            original = self.stream(self.trial)[0]
            newer = self.stream(replace(self.trial, samples=after))[0]

            def prefix(rows, cut=cut):
                return [p for p in rows if p["tMs"] <= cut * 4]

            self.assertEqual(prefix(original), prefix(newer))
            self.assertNotEqual(original, newer)

    def test_shape_and_montage(self):
        for bad in [
            np.zeros((2, 3, 250)),
            np.zeros((0, 6, 250)),
            np.full((1, 6, 250), np.nan),
        ]:
            with self.assertRaises(ValueError):
                e.features(bad)
        for hz, montage, origin in [
            (256, c.NAMES, "synthetic"),
            (250, c.NAMES[::-1], "synthetic"),
            (250, c.NAMES, "live"),
        ]:
            block = next(
                iter(
                    e.sources.arrays(
                        self.trial.samples, self.trial.valid, hz, montage, origin
                    )
                )
            )
            with self.assertRaises(ValueError):
                self.weights.stream("filtered").check(block)

    def test_signal_loss_flat_and_invalid(self):
        for kind in ("invalid", "flat", "nan"):
            x, mask = self.trial.samples.copy(), self.trial.valid.copy()
            if kind == "flat":
                x[500:, e.ELECTRODES[0]] = 0.0
            elif kind == "invalid":
                mask[500] = False
            else:
                x[500, 5] = np.nan
            packets, _ = self.stream(replace(self.trial, samples=x, valid=mask))
            self.assertEqual([p["command"] for p in packets].count("STOP"), 1)
            stop = packets[-1]
            self.assertEqual((stop["command"], stop["quality"]), ("STOP", "lost"))
            self.assertEqual(stop["tMs"], 3000 if kind == "flat" else 2004)
            result = self.run_gate(packets)
            self.assertEqual(result["halt"], stop["tMs"])
            self.assertIsNotNone(result["firstContact"])
            self.assertIsNone(result["firstRelease"])

    def test_grip_reject_and_stop_have_priority(self):
        packets, _ = self.stream(self.trial)
        normal = self.run_gate(packets)
        self.assertEqual(normal["status"], "placed")
        when = normal["firstContact"] + 200
        for p in packets:
            if when <= p["tMs"] < when + 200:
                p.update(command="REJECT", score=0.599999, reason="low_score")
        stopped = self.run_gate(packets)
        self.assertEqual(stopped["status"], "rejected_during_grip")
        self.assertEqual(stopped["halt"], when)
        self.assertEqual(stopped["actions"], [normal["firstContact"]])
        stop = dict(
            packets[when // 100], decision=False, command="STOP", reason="manual_stop"
        )
        override = self.run_gate(packets[: when // 100] + [stop])
        self.assertEqual(override["status"], "manual_stop")
        self.assertEqual(override["halt"], when)
        self.assertIsNone(override["firstRelease"])

    def test_negative_controls_and_denominators(self):
        with self.assertRaises(ValueError):
            report.check([], {})
        for kind, t in c.negative(13001):
            info = {
                "kind": kind,
                "close_start": t.close[0],
                "close_end": t.close[1],
                "open_start": t.opened[0],
                "open_end": t.opened[1],
            }
            out = {
                "status": "placed",
                "actions": [1600, 4400],
                "firstContact": 1600,
                "firstRelease": 4400,
                "halt": None,
                "decisions": 26,
                "rejects": 0,
            }
            result = experiment.score(info, "fixed50", out, 5)
            self.assertEqual(result["strict"], 0)
            self.assertEqual(result["outcome"], "placed_wrong")
            self.assertGreaterEqual(result["wrong_actions"], 1)

    def test_independent_generator_and_estimator(self):
        import transfer

        for group in [transfer.BRIDGE, transfer.VARIABLE]:
            self.assertTrue(
                set(group).isdisjoint(c.FRESH + c.TUNE + c.TRAIN + c.SHIFT + c.CONTROL)
            )
        one, two = transfer.variable(16005)
        self.assertTrue(np.array_equal(one.samples[:250], two.samples[:250]))
        self.assertFalse(np.array_equal(one.samples[250:], two.samples[250:]))
        t = np.arange(250) / 250
        sine = np.sin(2 * np.pi * 9.5 * t) + np.sin(2 * np.pi * 21.5 * t)
        np.testing.assert_allclose(
            transfer.estimate_bands(np.tile(sine, (3, 1))), [9.5, 21.5], atol=0.11
        )
        weights = transfer.Transfer(self.weights, None)

        def decoded(trial, chunk):
            return e.predict(
                weights, "tuned_bands", trial.samples, trial.valid, chunk=chunk
            )[0]

        packets = decoded(one, 100)
        self.assertEqual(packets, decoded(one, 37))
        self.assertEqual(packets[:11], decoded(two, 100)[:11])
        self.assertEqual(packets[-1]["command"], "STOP")

    def test_interpolation_mask_and_factor_controls(self):
        import factors

        self.assertEqual(tuple(factors.CELLS), report.FACTORS)
        trial, _ = c.paired(17000, True, drift_source=True)
        clean, interference, compressed, both = [
            c.nuisance(trial, 17000, compress=a, interfere=b)
            for a, b in factors.CELLS.values()
        ]
        np.testing.assert_array_equal(clean.samples, trial.samples[:1525])
        np.testing.assert_allclose(
            both.samples - compressed.samples,
            interference.samples - clean.samples,
            atol=1e-12,
        )
        self.assertEqual(clean.close, interference.close)
        self.assertEqual(compressed.close, both.close)
        mask = trial.valid.copy()
        mask[1555] = False
        self.assertFalse(c.nuisance(replace(trial, valid=mask), 17000).valid[-1])

    def test_compiled_batch_and_replay(self):
        import csv

        experiment.WEIGHTS = self.weights
        filename = self.work / "canary.csv"
        jobs = [
            ("old", 5000),
            ("new", 10000),
            ("jitter", 12019),
            ("drift", 12019),
            ("negative", 13000),
        ]
        experiment.batches(jobs, self.work, 1, filename)
        with filename.open(encoding="utf8") as f:
            rows = list(csv.DictReader(f))
        self.assertEqual(len(rows), 110)
        for r in rows:
            report.verify(r)
        self.assertEqual(
            sum(int(r["strict"]) for r in rows if r["cohort"] == "negative"), 0
        )
        self.assertEqual(
            [
                r["actions_ms"]
                for r in rows
                if r["cohort"] == "old"
                and r["model"] == "filtered"
                and r["kind"] == "grip"
            ],
            ["1400|4400"] * 2,
        )

    def test_log_tamper_detection(self):
        experiment.WEIGHTS = self.weights
        meta, packets = experiment.decode_job(("old", 5000))[4]
        result = experiment.score(
            meta, "fixed50", self.run_gate(json.loads(packets)), 18
        )
        result = {k: str(v) if v is not None else "" for k, v in result.items()}
        report.verify(result)
        for k, v in [
            ("actions_ms", "1600"),
            ("strict", "0"),
            ("decisions", "4"),
            ("reference", "O" * 27),
            ("commands", "R" * 27),
            ("offset_mm", "23"),
        ]:
            with self.assertRaises(ValueError):
                report.verify(dict(result, **{k: v}))


if __name__ == "__main__":
    REPO = Path(sys.argv.pop(1))
    unittest.main()
