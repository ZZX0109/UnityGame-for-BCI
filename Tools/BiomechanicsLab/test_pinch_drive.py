"""Synthetic protocol probes. No Unity measurements are represented here."""
from contextlib import redirect_stdout
from copy import deepcopy
import io
import json
from pathlib import Path
import tempfile
import unittest

from comparison import SCENE, compare, metrics
from lab import main
from pinch_drive import SHA256, decode, drive_bytes, save


def fixtures():
    drive = decode(drive_bytes())
    template = [
        dict(t_s=t, x_cmd_m=x, z_cmd_m=z, pad_count=int(i >= 180) + int(i >= 190),
             pad_lift_m=z, lift_m=z)
        for i, (t, x, z) in enumerate(drive)
    ]
    contacts = [dict(t_s=t, pad=p, xyz_m=[.03*(2*p-3), 0, .05+z],
                     normal_to_object=[3-2*p, 0, 0], distance_m=-.00005)
                for i, (t, _, z) in enumerate(drive) if i % 20 == 0
                for p in range(1, template[i]["pad_count"]+1)]
    trials = [dict(friction=mu, samples=deepcopy(template), contacts=deepcopy(contacts))
              for mu in (.1, .4, .8)]
    mj = dict(engine="MuJoCo", scene=SCENE.copy(), pinch=trials, mujoco_version="fixture",
              pad_observation="MuJoCo contact list", drive_sha256=SHA256)
    unity = dict(engine="Unity", scene=SCENE.copy(), pinch=deepcopy(trials), version="fixture",
                 pad_observation="Physics.ContactEvent", drive_sha256=SHA256)
    for row in unity["pinch"]:
        for r in row["samples"]:
            r["overlap_pad_count"] = r["pad_count"]
    return mj, unity


class PairTests(unittest.TestCase):
    def test_shared_drive(self):
        raw = drive_bytes()
        self.assertEqual(decode(raw)[600], (.6, -.004, .035))
        self.assertEqual(decode(raw)[1199], (1.199, 0, .035))
        for broken in (raw[:-1], raw.replace(b"nm", b"mm"), raw + raw, raw.replace(b"1000,", b"999,")):
            with self.assertRaises(ValueError):
                decode(broken)
        with tempfile.TemporaryDirectory() as d:
            self.assertEqual(save(Path(d)), decode(raw))
            with self.assertRaises(FileExistsError):
                save(Path(d))

    def test_aligned_comparison_and_partial_measurement(self):
        mj, unity = fixtures()
        rows = unity["pinch"][0]["samples"]
        rows[201]["overlap_pad_count"] = 0
        rows[685]["pad_count"] = 0
        rows[685]["lift_m"] = 0.
        data = compare(mj, unity, require_exports=True)
        self.assertEqual(len(data), 3)
        a = data[0]
        self.assertEqual(a["first_pad_count_difference_step"], 685)
        self.assertEqual(a["pad_count_difference_steps"], 1)
        self.assertEqual(a["unity"]["overlap_disagreement_steps"], 2)
        self.assertEqual(a["unity"]["first_pad_contact_s"], .18)
        self.assertEqual(a["unity"]["first_dual_contact_s"], .19)
        self.assertEqual(a["unity"]["drop_time_s"], .685)
        self.assertEqual(a["unity"]["first_dual_recontact_s"], .686)
        self.assertEqual(a["unity"]["nondual_steps_lift_to_release"], 1)
        self.assertAlmostEqual(a["delta_peak_slip_m"], .035)
        self.assertEqual(a["delta_peak_dual_slip_m"], 0.)
        self.assertIn("loss_before_release", a["event_discrepancies"])
        self.assertIsNone(a["delta_first_loss_s"])
        del rows[1]["t_s"]
        result = compare(mj, unity, require_exports=True)
        self.assertEqual(result[0]["excluded"], "invalid_measurement")
        self.assertNotIn("excluded", result[1])

    def test_loss_at_release_and_absent_grasp(self):
        rows = fixtures()[0]["pinch"][0]["samples"]
        rows[850]["pad_count"] = 1
        self.assertFalse(metrics(rows)["loss_before_release"])
        rows[849]["pad_count"] = 1
        self.assertTrue(metrics(rows)["loss_before_release"])
        for r in rows:
            r["pad_count"] = 0
            r["lift_m"] = 0.
        result = metrics(rows)
        self.assertIsNone(result["first_loss_after_lift_start_s"])
        self.assertIsNone(result["peak_dual_hold_slip_m"])
        self.assertEqual(result["nondual_steps_lift_to_release"], 550)
        self.assertIsNone(result["first_dual_recontact_s"])
        self.assertFalse(result["drop_before_release"])
        self.assertFalse(result["raised_25mm"])

    def test_strict_pair_rejects_bad_evidence(self):
        mj, unity = fixtures()
        def reason(alt):
            return compare(mj, alt, require_exports=True)[0]["excluded"]
        self.assertEqual(reason(dict(mj, engine="Unity")), "missing_or_conflicting_engine_metadata")
        self.assertEqual(reason(dict(unity, pad_observation="overlap")), "different_contact_observation")
        self.assertEqual(reason(dict(unity, drive_sha256="0"*64)), "drive_mismatch_or_legacy_export")
        bad = dict(unity, scene=dict(SCENE, step_s=.01))
        self.assertEqual(reason(bad), "scene_or_timebase_mismatch")
        for doc in (mj, unity):
            doc["pinch"][0]["samples"][1]["x_cmd_m"] = -.02
        self.assertEqual(reason(unity), "time_or_command_mismatch")

    def test_snapshots(self):
        mj, unity = fixtures()
        trial = unity["pinch"][0]
        contact = trial["contacts"][0]
        for key, value in (("pad", 3), ("t_s", .012), ("normal_to_object", [0, 0, 0]),
                           ("distance_m", float("nan")), ("xyz_m", [0])):
            previous, contact[key] = contact[key], value
            rows = compare(mj, unity, require_exports=True)
            self.assertEqual(rows[0]["excluded"], "invalid_measurement")
            contact[key] = previous
        trial["contacts"].pop()
        self.assertEqual(compare(mj, unity, require_exports=True)[0]["excluded"], "invalid_measurement")

    def test_cli_evidence_hash_and_exit(self):
        mj, unity = fixtures()
        with tempfile.TemporaryDirectory() as d, redirect_stdout(io.StringIO()):
            root = Path(d)
            left, right = root/"m.json", root/"u.json"
            left.write_text(json.dumps(mj))
            right.write_text(json.dumps(unity))
            main(["--out", str(root/"ok"), "compare", str(left), str(right)])
            good = json.loads((root/"ok"/"results.json").read_bytes())
            self.assertEqual(good["drive_sha256"], SHA256)
            self.assertNotEqual(good["mujoco_sha256"], good["unity_sha256"])
            del unity["drive_sha256"]
            right.write_text(json.dumps(unity))
            with self.assertRaises(SystemExit) as exitcode:
                main(["--out", str(root/"bad"), "compare", str(left), str(right)])
            self.assertEqual(exitcode.exception.code, 2)
            bad = json.loads((root/"bad"/"results.json").read_bytes())
            self.assertEqual(bad["paired"][0]["excluded"], "drive_mismatch_or_legacy_export")
