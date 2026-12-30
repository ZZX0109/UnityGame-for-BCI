"""Synthetic contract tests. Never load private files or require network access."""

from copy import deepcopy
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

if importlib.util.find_spec("numpy"):
    from history_probe import m0_table
    from motion import checksum
    from validation import digest, review, verify_plan
    from validation_demo import create


@unittest.skipUnless(importlib.util.find_spec("numpy"), "needs NumPy")
class FrozenReview(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.elbow = Path(tmp.name) / "elbow"
        cls.cup = Path(tmp.name) / "cup"
        cls.p, cls.elbow_ledger = create(cls.elbow, "elbow")
        cls.q, cls.m = create(cls.cup, "cup")

    def run_review(self, plan, ledger):
        folder = self.cup if plan["task"] == "cup" else self.elbow
        return review(plan, ledger, folder, digest(plan), digest(ledger))

    def patch_session(self, ledger, n, callback):
        e = ledger["records"][n]
        spec = e["file_ref"]
        data = json.loads((self.cup / spec["file"]).read_text())
        callback(data)
        path = self.cup / f"altered-{n}.json"
        path.write_text(json.dumps(data))
        spec.update(file=path.name, sha256=checksum(path))

    def test_frozen_digest_changes(self):
        changed = dict(self.p, mae_limit_nm=0.27)
        with self.assertRaises(ValueError):
            review(changed, self.elbow_ledger, self.elbow, digest(self.p), digest(self.elbow_ledger))
        edited = deepcopy(self.elbow_ledger)
        edited["records"][0]["session"] = "substitution"
        with self.assertRaises(ValueError):
            review(self.p, edited, self.elbow, digest(self.p), digest(self.elbow_ledger))
        changed = deepcopy(self.elbow_ledger)
        changed["records"][0]["motion"]["sha256"] = "0" * 64
        with self.assertRaises(ValueError):
            self.run_review(self.p, changed)

    def test_freeze_rejects_overlap_alias_and_budget(self):
        for changes in (
            dict(frozen_on=self.p["train_day"]),
            dict(test_kg=[0, 0.7]),
            dict(force_error_n=10),
            dict(origin="deidentified"),
            dict(instruments=dict(self.p["instruments"], reference="emg")),
            dict(methods=dict(self.p["methods"], rest_per_min=50)),
        ):
            with self.assertRaises(ValueError):
                verify_plan(dict(self.p, **changes))
        elbow_ledger = deepcopy(self.elbow_ledger)
        elbow_ledger["records"][0]["uncertainty"]["reference_error_nm"] = 1.0
        with self.assertRaises(ValueError):
            self.run_review(self.p, elbow_ledger)

    def test_unmatched_schedule(self):
        for p, elbow_ledger in [(self.p, self.elbow_ledger), (self.q, self.m)]:
            for records in [
                elbow_ledger["records"][:-1],
                elbow_ledger["records"] + [elbow_ledger["records"][0]],
            ]:
                with self.assertRaises(ValueError):
                    self.run_review(p, dict(elbow_ledger, records=records))

    def test_elbow_fit_never_uses_test_target(self):
        before = self.run_review(self.p, self.elbow_ledger)["people"][0]
        ledger = deepcopy(self.elbow_ledger)
        spec = ledger["records"][4]["loads"]
        records = [json.loads(s) for s in (self.elbow / spec["file"]).read_text().splitlines()]
        for row in records:
            row["reference"]["torque_nm"] += 100
        path = self.elbow / "changed.ndjson"
        path.write_text("".join(json.dumps(r) + "\n" for r in records))
        spec.update(file=path.name, sha256=checksum(path))
        after = self.run_review(self.p, ledger)["people"][0]
        self.assertEqual(before["predictions_nm"], after["predictions_nm"])
        self.assertFalse(after["unfitted_passes_budget"])
        self.assertTrue(after["failed_budget_kg"])
        self.assertEqual(after["decision"], "retain_baseline")
        records[1]["reference"]["instrument"] = "emg"
        path.write_text("".join(json.dumps(r) + "\n" for r in records))
        spec["sha256"] = checksum(path)
        with self.assertRaises(ValueError):
            self.run_review(self.p, ledger)

    def test_cup_unpaired_streams_fail_closed(self):
        for update in (
            lambda s: s["streams"]["gaze"].update(batch="other"),
            lambda s: s["streams"]["eeg"].update(role="label"),
            lambda s: s["streams"]["emg"]["packets"].pop(5),
            lambda s: s["streams"]["motion"].update(side=1),
            lambda s: s.update(origin="deidentified"),
            lambda s: s.update(labels="prediction"),
        ):
            ledger = deepcopy(self.m)
            self.patch_session(ledger, 1, update)
            with self.assertRaises(ValueError):
                self.run_review(self.q, ledger)

    def test_external_arm_schema_only_and_load_mismatch(self):
        # Transient mock of the local sensor schema. No actual sensor data.
        plan = dict(self.p, origin="deidentified", approval="unit-test-only")
        ledger = deepcopy(self.elbow_ledger)
        ledger.update(origin=plan["origin"], protocol_pin=verify_plan(plan))
        with self.assertRaises(ValueError):
            self.run_review(plan, ledger)
        for n, entry in enumerate(ledger["records"]):
            for kind in ("motion", "loads"):
                spec = entry[kind]
                rows = [json.loads(s) for s in (self.elbow / spec["file"]).read_text().splitlines()]
                for row in rows:
                    if kind == "motion":
                        row["provenance"] = 6
                    else:
                        row.update(origin="sensor", motion_sha256=entry["motion"]["sha256"])
                path = self.elbow / f"mock-{n}-{kind}.ndjson"
                path.write_text("".join(json.dumps(r) + "\n" for r in rows))
                spec.update(file=path.name, sha256=checksum(path))
        out = self.run_review(plan, ledger)
        self.assertEqual(len(out["people"]), 3)
        self.assertFalse(out["control_enabled"])
        rows[-1]["forces"][0]["fy_n"] += 2
        path.write_text("".join(json.dumps(r) + "\n" for r in rows))
        spec["sha256"] = checksum(path)
        with self.assertRaisesRegex(ValueError, "load outside"):
            self.run_review(plan, ledger)

    def test_budget_overrun_blocks_gain(self):
        ledger = deepcopy(self.m)

        def high_false_start(s):
            for i in (4, 5, 10, 11):
                s["streams"]["eeg"]["packets"][i][-1] = 1.0

        self.patch_session(ledger, 2, high_false_start)
        with self.assertRaisesRegex(ValueError, "false-start"):
            self.run_review(self.q, ledger)

    def test_sensor_contract_with_simulated_feature_records_only(self):
        # Exercise the de-identified schema in a transient mock. No device evidence.
        plan = dict(self.q, origin="deidentified", approval="unit-test-only")
        ledger = deepcopy(self.m)
        ledger.update(origin=plan["origin"], protocol_pin=verify_plan(plan))

        def mock_source(s):
            s["origin"] = plan["origin"]
            for stream in s["streams"].values():
                stream["origin"] = plan["origin"]

        for n in range(len(ledger["records"])):
            self.patch_session(ledger, n, mock_source)
        data = self.run_review(plan, ledger)
        self.assertFalse(data["control_enabled"])
        self.assertEqual(len(data["people"]), 6)
        for p in data["people"]:
            self.assertEqual(len(p["paired_recall_ci95"]), 2)
            self.assertGreaterEqual(p["paired_hits"], 2)
        for g in data["groups"]:
            self.assertEqual(len(g["latency_ci95_s"]), 2)
            self.assertEqual(g["decision"], "retain_baseline")

    def test_archive_duplicates_and_roles(self):
        row = json.dumps(
            dict(subject="fixture", run=0, time=0, duration=1, intent="rest", source="labels")
        )
        with self.assertRaises(ValueError):
            m0_table(row, "prediction")
        with self.assertRaises(ValueError):
            m0_table(row + "\n" + row, "labels")
