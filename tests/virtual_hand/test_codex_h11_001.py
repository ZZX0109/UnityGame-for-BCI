from pathlib import Path
from random import Random
import unittest

from Tools.virtual_hand.check_bimanual_concurrency import audit, check_handover, read_case


TRACES = Path(__file__).resolve().parents[2] / "evidence/R19/traces"


class BimanualGateTests(unittest.TestCase):
    def test_actual_trace_and_two_directions(self):
        result = audit(TRACES)
        self.assertTrue(result["passed"], result)
        self.assertEqual(result["scenarios"]["LeftToRightHandover"]["transfers"], [(101, "Left", "Right")])
        self.assertEqual(result["scenarios"]["RightToLeftHandover"]["transfers"], [(303, "Right", "Left")])

    def test_seeded_arrival_order_invariance(self):
        name = "LeftToRightHandover"
        rows = read_case(TRACES, name)
        expected = check_handover(name, *rows)
        for seed in range(10):
            rng = Random(seed)
            for stream in rows:
                rng.shuffle(stream)
            self.assertEqual(check_handover(name, *rows), expected)

    def test_owner_loss_is_not_handover_up(self):
        name = "LeftToRightHandover"
        main, contacts, executor = read_case(TRACES, name)
        edge = next(r for r in contacts if r["grasp_transition"] == "HandoverCompleted")["triggering_event_sequence"]
        next(r for r in contacts if r["record_kind"] == "contact_event" and r["event_sequence"] == edge)[
            "contact_event"] = "Cancel"
        self.assertIn("transfer_without_owner_up_and_receiver", check_handover(name, main, contacts, executor)["issues"])

    def test_duplicate_physical_transfer(self):
        name = "RightToLeftHandover"
        main, contacts, executor = read_case(TRACES, name)
        executor.append(next(r for r in executor if r["event_type"] == "command" and r["command_type"] == "Transfer"))
        self.assertIn("duplicate_executor_record", check_handover(name, main, contacts, executor)["issues"])

    def test_loss_requires_fresh_epoch(self):
        name = "TrackingLossRecovery"
        main, contacts, executor = read_case(TRACES, name)
        attaches = [r for r in executor if r["event_type"] == "command" and r["command_type"] == "Attach"]
        attaches[-1]["source_epoch"] = attaches[0]["source_epoch"]
        self.assertIn("loss_or_recovery_authority_mismatch", check_handover(name, main, contacts, executor)["issues"])

    def test_cannot_keep_two_owners_for_one_body(self):
        name = "IndependentObjects"
        main, contacts, executor = read_case(TRACES, name)
        row = next(r for r in main if r["constraint_active"] and r["owner_hand"] == "Left")
        main.append(dict(row, owner_hand="Right"))
        self.assertIn("multiple_physical_owners", check_handover(name, main, contacts, executor)["issues"])


if __name__ == "__main__":
    unittest.main()
