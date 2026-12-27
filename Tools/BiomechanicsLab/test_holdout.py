import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

from elbow import Arm, VERSION
from motion import analyze
from test_motion import frame, write_samples


@unittest.skipUnless(importlib.util.find_spec("numpy"), "optional NumPy unavailable")
class Holdout(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.manifest = root/"plan.json"
        self.entries = []
        for i in range(4):
            def signals(sample):
                tag = {k: sample[k] for k in ("clock", "timestampS", "side", "revision", "epoch")}
                sample["emg"] = dict(tag, quality="ok", instrument="emg", electrode_site="fixture",
                                     flexor_rms_uv=10+i, extensor_rms_uv=4)
                sample["reference"] = dict(tag, quality="ok", instrument="dynamometer",
                                           torque_nm=i, independent=True)
                sample["forces"] = [{"along_m": .2, "fx_n": 0, "fy_n": -i}]
            paths = write_samples(root, [frame(i+1), frame(i+2)], signals)
            result = analyze(*paths, Arm())
            name = f"session{i}.json"
            (root/name).write_text(json.dumps(dict(result, model=VERSION, origin="trace")))
            self.entries.append(dict(file=name, subject="synthetic", side=2, origin="synthetic",
                                     assisted=False, date=f"2026-03-0{i+1}", payload_kg=i*.1,
                                     split="train" if i < 2 else "test"))
        self.save()

    def save(self):
        self.manifest.write_text(json.dumps({"trials": self.entries}))

    def test_no_test_target_leakage(self):
        from holdout import score
        before = score(self.manifest)[0]
        path = self.manifest.parent / self.entries[-1]["file"]
        sample = json.loads(path.read_text())
        sample["rows"][1]["channels"]["reference"]["torque_nm"] += 100
        path.write_text(json.dumps(sample))
        after = score(self.manifest)[0]
        self.assertEqual(before["predictions_nm"], after["predictions_nm"])
        self.assertNotEqual(before["mae_nm"], after["mae_nm"])

    def test_overlap(self):
        from holdout import score
        for col in ("date", "payload_kg", "file"):
            keep = self.entries[3][col]
            self.entries[3][col] = self.entries[0][col]
            self.save()
            with self.assertRaises(ValueError):
                score(self.manifest)
            self.entries[3][col] = keep

    def test_muscle_ablation_holds_torque_constant(self):
        from holdout import score
        before = score(self.manifest)[0]
        self.assertEqual(set(before["mae_nm"]),
                         {"kinematics", "plus_external_emg", "plus_net_torque", "plus_model"})
        mean = sum(before["paired_muscle_delta_nm"])/before["test"]
        self.assertAlmostEqual(mean, before["mae_nm"]["plus_model"] -
                               before["mae_nm"]["plus_net_torque"])
        path = self.manifest.parent / self.entries[-1]["file"]
        sample = json.loads(path.read_text())
        sample["rows"][1]["allocation"]["paths"][0]["fraction"] = .99
        path.write_text(json.dumps(sample))
        after = score(self.manifest)[0]
        for name in ("kinematics", "plus_external_emg", "plus_net_torque"):
            self.assertEqual(before["predictions_nm"][name], after["predictions_nm"][name])
        self.assertNotEqual(before["predictions_nm"]["plus_model"],
                            after["predictions_nm"]["plus_model"])


if __name__ == "__main__":
    unittest.main()
