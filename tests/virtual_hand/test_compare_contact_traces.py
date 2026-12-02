from __future__ import annotations

import dataclasses
import importlib.util
import json
import math
import sys
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
MODULE_PATH = ROOT / "Tools" / "virtual_hand" / "compare_contact_traces.py"
SPEC = importlib.util.spec_from_file_location("compare_contact_traces", MODULE_PATH)
if SPEC is None or SPEC.loader is None:
    raise RuntimeError(f"cannot import {MODULE_PATH}")
gate = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = gate
SPEC.loader.exec_module(gate)


class ContactDifferentialGateTests(unittest.TestCase):
    def setUp(self) -> None:
        self.fixture_dir = ROOT / "Assets" / "VirtualHand" / "Tests" / "DifferentialFixtures"
        self.reference_path = self.fixture_dir / "CODEX-H08-002-ds-trace.json"
        self.accepted_path = (
            ROOT
            / "Assets"
            / "VirtualHand"
            / "evidence"
            / "GLM-H08-023-unity-trace-press-hold-release.json"
        )
        self.legacy_path = self.fixture_dir / "CODEX-H08-002-glm-trace.json"

    def test_accepted_unity_trace_matches_frozen_ds_oracle_full_and_edge(self) -> None:
        expected = gate.load_trace(self.reference_path)
        actual = gate.load_trace(self.accepted_path)
        full = gate.compare_documents(expected, actual)
        edge = gate.compare_documents(expected, actual, edge_only=True)
        self.assertTrue(full["passed"], full["divergences"])
        self.assertTrue(edge["passed"], edge["divergences"])
        self.assertEqual(7, full["actual"]["event_count"])
        self.assertIsNone(full["minimal_counterexample"])

    def test_legacy_divergence_is_detected_and_minimized(self) -> None:
        expected = gate.load_trace(self.reference_path)
        legacy = gate.load_trace(self.legacy_path)
        result = gate.compare_documents(expected, legacy)
        self.assertFalse(result["passed"])
        self.assertGreater(len(result["divergences"]), 0)
        minimal = result["minimal_counterexample"]
        self.assertIsNotNone(minimal)
        self.assertEqual(1, minimal["prefix_length"])
        self.assertEqual("kind", minimal["divergences"][0]["field"])

    def test_reorder_duplicate_delete_and_identity_mutations_are_detected(self) -> None:
        expected = gate.load_trace(self.reference_path)
        original = list(expected.events)
        mutations = {
            "reorder": [original[1], original[0], *original[2:]],
            "duplicate": [original[0], original[0], *original[1:]],
            "delete_terminal": original[:-1],
            "object_identity": [
                dataclasses.replace(original[0], object_id="202"), *original[1:]
            ],
            "terminal_semantics": [
                *original[:-1],
                dataclasses.replace(
                    original[-1], kind="Cancel", reason="OBJECT_SWITCH"
                ),
            ],
            "truth_grade": [
                dataclasses.replace(original[0], truth_grade="MEASURED"),
                *original[1:],
            ],
            "timestamp": [
                dataclasses.replace(original[0], timestamp_s=2.25),
                *original[1:],
            ],
        }
        for name, actual in mutations.items():
            with self.subTest(name=name):
                divergences = gate.compare_events(expected.events, actual)
                self.assertTrue(divergences)
                minimal = gate.minimal_failing_prefix(expected.events, actual)
                self.assertIsNotNone(minimal)

    def test_same_timestamp_preserves_source_order(self) -> None:
        expected = gate.load_trace(self.reference_path)
        actual = list(expected.events)
        actual[0], actual[1] = actual[1], actual[0]
        self.assertEqual(actual[0].timestamp_s, actual[1].timestamp_s)
        divergences = gate.compare_events(expected.events, actual)
        self.assertTrue(any(item.field == "kind" for item in divergences))

    def test_grammar_accepts_object_switch_and_tracking_loss(self) -> None:
        def event(
            kind: str,
            sequence: int,
            timestamp: float,
            object_id: str,
            reason: str | None = None,
        ) -> gate.CanonicalEvent:
            return gate.CanonicalEvent(
                kind=kind,
                hand="right",
                finger="index",
                object_id=object_id,
                timestamp_s=timestamp,
                sequence=sequence,
                truth_grade="SYNTHETIC",
                reason=reason,
            )

        events = [
            event("Down", 1, 1.0, "101"),
            event("Contact", 2, 1.0, "101"),
            event("Held", 3, 2.0, "101"),
            event("Contact", 4, 2.0, "101"),
            event("Cancel", 5, 3.0, "101", "OBJECT_SWITCH"),
            event("Down", 6, 4.0, "202"),
            event("Contact", 7, 4.0, "202"),
            event("Cancel", 8, 5.0, "202", None),
        ]
        self.assertEqual([], gate.validate_grammar(events))

    def test_grammar_rejects_duplicate_down_orphan_contact_and_duplicate_terminal(self) -> None:
        def event(kind: str, sequence: int) -> gate.CanonicalEvent:
            return gate.CanonicalEvent(
                kind=kind,
                hand="left",
                finger="thumb",
                object_id="101",
                timestamp_s=float(sequence),
                sequence=sequence,
                truth_grade="SYNTHETIC",
            )

        events = [
            event("Down", 1),
            event("Down", 2),
            event("Contact", 3),
            event("Up", 4),
            event("Up", 5),
        ]
        codes = {issue.code for issue in gate.validate_grammar(events)}
        self.assertIn("duplicate_down", codes)
        self.assertIn("orphan_contact_mirror", codes)
        self.assertIn("terminal_without_matching_down", codes)

    def test_grammar_rejects_truth_mismatch_and_unterminated_contact(self) -> None:
        down = gate.CanonicalEvent(
            kind="Down",
            hand="left",
            finger="index",
            object_id="101",
            timestamp_s=1.0,
            sequence=1,
            truth_grade="SYNTHETIC",
        )
        contact = dataclasses.replace(
            down,
            kind="Contact",
            sequence=2,
            truth_grade="INFERREDCONTACT",
        )
        codes = {issue.code for issue in gate.validate_grammar([down, contact])}
        self.assertIn("contact_truth_mismatch", codes)
        self.assertIn("unterminated_contact", codes)

    def test_nonfinite_timestamp_is_refused_at_input_boundary(self) -> None:
        payload = {
            "schema": gate.TRACE_SCHEMA,
            "source": "test",
            "scenario": "nonfinite",
            "events": [
                {
                    "kind": "Down",
                    "hand": "left",
                    "finger": "thumb",
                    "object_id": "101",
                    "timestamp_s": math.nan,
                    "sequence": 1,
                    "truth_grade": "SYNTHETIC",
                    "reason": None,
                }
            ],
        }
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "bad.json"
            path.write_text(json.dumps(payload), encoding="utf-8")
            with self.assertRaises(gate.TraceInputError):
                gate.load_trace(path)

    def test_coordinates_compare_only_when_both_frames_are_declared(self) -> None:
        base = gate.CanonicalEvent(
            kind="Down",
            hand="left",
            finger="thumb",
            object_id="101",
            timestamp_s=1.0,
            sequence=1,
            truth_grade="SYNTHETIC",
            coordinate_frame="unity_world_m",
            contact_position=(0.0, 0.0, 0.0),
            contact_normal=(0.0, 1.0, 0.0),
        )
        mismatched_frame = dataclasses.replace(base, coordinate_frame="palm_local_m")
        self.assertTrue(
            any(
                item.field == "coordinate_frame"
                for item in gate.compare_events([base], [mismatched_frame])
            )
        )
        undeclared = dataclasses.replace(
            base,
            coordinate_frame=None,
            contact_position=(1.0, 1.0, 1.0),
        )
        self.assertEqual([], gate.compare_events([base], [undeclared]))
        missing_vector = dataclasses.replace(base, contact_position=None)
        self.assertTrue(
            any(
                item.field == "contact_position"
                for item in gate.compare_events([base], [missing_vector])
            )
        )

    def test_r19_actual_contact_streams_report_unmirrored_held_events(self) -> None:
        result = gate.audit_r19(ROOT / "evidence" / "R19" / "traces")
        self.assertFalse(result["passed"], result)
        self.assertEqual(12, result["trace_count"])
        self.assertGreater(result["event_count"], 0)
        self.assertEqual(3, result["grammar_issue_count"])
        failing = [item for item in result["traces"] if item["grammar_issue_count"]]
        self.assertEqual(1, len(failing))
        self.assertTrue(failing[0]["path"].endswith("MassFrictionComparison.contacts.ndjson"))
        self.assertEqual(
            ["missing_contact_mirror"] * 3,
            [item["code"] for item in failing[0]["grammar_issues"]],
        )

    def test_audit_result_serialization_is_byte_stable(self) -> None:
        result = gate.audit_r19(ROOT / "evidence" / "R19" / "traces")
        first = json.dumps(result, ensure_ascii=False, indent=2, sort_keys=True) + "\n"
        second = json.dumps(
            gate.audit_r19(ROOT / "evidence" / "R19" / "traces"),
            ensure_ascii=False,
            indent=2,
            sort_keys=True,
        ) + "\n"
        self.assertEqual(first, second)

    def test_cli_compare_and_audit_write_machine_readable_receipts(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            compare_output = Path(directory) / "compare.json"
            audit_output = Path(directory) / "audit.json"
            compare_code = gate.main(
                [
                    "compare",
                    "--expected",
                    str(self.reference_path),
                    "--actual",
                    str(self.accepted_path),
                    "--output",
                    str(compare_output),
                ]
            )
            audit_code = gate.main(
                [
                    "audit-r19",
                    "--trace-dir",
                    str(ROOT / "evidence" / "R19" / "traces"),
                    "--output",
                    str(audit_output),
                ]
            )
            self.assertEqual(0, compare_code)
            self.assertEqual(1, audit_code)
            self.assertTrue(json.loads(compare_output.read_text())["passed"])
            self.assertFalse(json.loads(audit_output.read_text())["passed"])


if __name__ == "__main__":
    unittest.main()
