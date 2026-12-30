"""All samples here are generated tests, not Unity captures."""
import hashlib
import json
import math
import tempfile
import unittest
from pathlib import Path

from elbow import Arm
from motion import analyze, BODY, PLANE


def frame(n, version=6):
    tag = "Rad" if version >= 5 else "Deg"
    angles = {f"elbowFlexion{tag}": math.pi/2 if version >= 5 else 90,
              f"shoulderFlexion{tag}": 0, f"shoulderAbduction{tag}": 0,
              f"shoulderRotation{tag}": 0}
    return dict(recordType="upper_limb_motion_frame", side=2, epoch=1, revision=n,
                timestampS=n*.02, isValid=True, hasPose=True, sourceId="synthetic",
                provenance=2, hasAssistance=False, inputFrameStatus=0,
                elbowFlexionConventionVersion=1, schemaVersion=version,
                bodyFrame=BODY, positionUnit="m", angleUnit=tag.lower(),
                canonicalAngleUnit="rad" if version >= 5 else "",
                jointVelocityRadS={"elbowFlexionRad": 0},
                jointAccelerationRadS2={"elbowFlexionRad": 0},
                **{"finalOutputAnglesRad" if version >= 5 else "finalOutputAngles": angles})


def write_samples(folder, frames, mutate=None):
    motion, loads = Path(folder)/"motion.ndjson", Path(folder)/"loads.ndjson"
    motion.write_text('{"recordType":"upper_limb_control_event"}\n'
                      + "".join(json.dumps(r) + "\n" for r in frames), encoding="utf-8")
    sha = hashlib.sha256(motion.read_bytes()).hexdigest()
    with loads.open("w", encoding="utf-8") as out:
        for r in frames:
            sample = {k: r[k] for k in ("side", "epoch", "revision", "timestampS")}
            sample.update({"schema": "elbow-loads/1", "frame": PLANE, "origin": "synthetic",
                           "force_instrument": "synthetic-force", "motion_sha256": sha,
                           "clock": "unity.timestampS", "forces": []})
            if mutate:
                mutate(sample)
            out.write(json.dumps(sample) + "\n")
    return motion, loads


class Trace(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = tmp.name

    def test_legacy_and_canonical(self):
        for version in (4, 5, 6):
            paths = write_samples(self.folder, [frame(1, version), frame(2, version)])
            first, second = analyze(*paths, Arm())["rows"]
            self.assertIsNone(first["required_nm"])
            self.assertAlmostEqual(second["required_nm"], Arm().gravity_nm(math.pi/2))
            self.assertTrue(second["allocation"]["balanced"])
            self.assertEqual(second["channels"], {})

    def test_missing_and_motion(self):
        frames = [frame(1), frame(2), frame(9), frame(10), frame(11), frame(12)]
        frames[1]["inputFrameStatus"] = 2
        frames[3]["jointVelocityRadS"]["elbowFlexionRad"] = 1
        frames[4]["finalOutputAnglesRad"]["shoulderFlexionRad"] = .1
        frames[5]["epoch"] = 2
        paths = write_samples(self.folder, frames)
        data = analyze(*paths, Arm())
        self.assertTrue(all(row["required_nm"] is None for row in data["rows"]))
        self.assertEqual(set(data["exclusions"]), {"stale", "segment_start", "time_gap",
                                                    "dynamic", "shoulder_out_of_plane",
                                                    "segment_boundary"})
        self.assertEqual(analyze(paths[0], None, Arm())["exclusions"]["unknown_load"], 6)

    def test_invalid_unit_or_order(self):
        for change in ({"angleUnit": "deg"}, {"positionUnit": "mm"}, {"timestampS": .01},
                       {"elbowFlexionConventionVersion": 0}, {"schemaVersion": 3}):
            paths = write_samples(self.folder, [frame(1), {**frame(2), **change}])
            with self.assertRaises(ValueError):
                analyze(*paths, Arm())

    def test_side_signature_and_channels(self):
        for change in ({"motion_sha256": "wrong"}, {"side": 1},
                       {"clock": "other"}, {"emg": {"side": 1, "epoch": 1,
                                                      "revision": 1, "timestampS": .02}}):
            paths = write_samples(self.folder, [frame(1), frame(2)], lambda s: s.update(change))
            with self.assertRaises(ValueError):
                analyze(*paths, Arm())

    def test_independent_reference_and_channel(self):
        def with_signals(s):
            common = {k: s[k] for k in ("clock", "timestampS", "side", "revision", "epoch")}
            s["emg"] = dict(common, quality="ok", instrument="test", electrode_site="fixture",
                            flexor_rms_uv=4, extensor_rms_uv=2)
            s["reference"] = dict(common, quality="ok", instrument="test2", independent=True,
                                  torque_nm=1000)
        paths = write_samples(self.folder, [frame(1), frame(2)], with_signals)
        result = analyze(*paths, Arm())["rows"][1]
        self.assertEqual(result["channels"]["reference"]["torque_nm"], 1000)
        self.assertLess(result["required_nm"], 10)  # Target never enters the model.
        def same_input(s):
            with_signals(s)
            s["reference"]["instrument"] = s["force_instrument"]
        paths = write_samples(self.folder, [frame(1)], same_input)
        with self.assertRaises(ValueError):
            analyze(*paths, Arm())


if __name__ == "__main__":
    unittest.main()
