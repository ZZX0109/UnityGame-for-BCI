import inspect
import unittest

from Tools.R3C.interface import OfflineCandidate, examples
from Tools.R3C.state_machine import (
    ACTIVE, CLOSE, OPEN, REST, REJECT, CausalController, Policy)
from Tools.R3C.synthetic import run_selftest, transitions
from Tools.R3A.contract import check


class StateMachineTests(unittest.TestCase):
    def setUp(self):
        self.policy = Policy(enter_threshold=.6, hold_threshold=.4,
                             enter_streak=2, exit_streak=2, direction_streak=2)

    def test_eight_required_scenarios(self):
        result = run_selftest()
        self.assertEqual(8, result["passed"])
        self.assertEqual(0, result["failed"])

    def test_causality_future_changes_do_not_change_prefix(self):
        raw = [REST, CLOSE, CLOSE, OPEN, OPEN, REST]
        first = CausalController(self.policy).run([128, 256, 384, 512, 640, 768], raw, [.9] * 6)
        modified = [REST, CLOSE, CLOSE, CLOSE, REST, CLOSE]
        second = CausalController(self.policy).run([128, 256, 384, 512, 640, 768], modified, [.9] * 6)
        self.assertEqual(first[:3], second[:3])
        self.assertNotEqual(first[3:], second[3:])

    def test_missing_resets_and_rejects(self):
        controller = CausalController(self.policy)
        self.assertEqual(REJECT, controller.step(128, CLOSE, .9))
        self.assertEqual(REJECT, controller.step(256, CLOSE, float("nan"), valid=False))
        self.assertEqual(REJECT, controller.step(384, CLOSE, .9))
        self.assertEqual(CLOSE, controller.step(512, CLOSE, .9))

    def test_rollback_rejects_then_reaccumulates(self):
        controller = CausalController(self.policy)
        controller.step(128, CLOSE, .9)
        controller.step(256, CLOSE, .9)
        self.assertEqual(REJECT, controller.step(128, OPEN, .9))
        self.assertEqual(REJECT, controller.step(256, OPEN, .9))
        self.assertEqual(OPEN, controller.step(384, OPEN, .9))

    def test_gap_requires_new_evidence(self):
        controller = CausalController(self.policy)
        controller.run([128, 256], [CLOSE, CLOSE], [.9, .9])
        self.assertEqual(REJECT, controller.step(640, OPEN, .9))
        self.assertEqual(OPEN, controller.step(768, OPEN, .9))

    def test_short_reject_can_bridge_without_new_onset(self):
        raw = [CLOSE, CLOSE, REJECT, CLOSE]
        output = CausalController(self.policy).run([128, 256, 384, 512], raw, [.9] * 4)
        self.assertEqual(1, transitions(output)["onsets"])
        self.assertEqual([REJECT, CLOSE, CLOSE, CLOSE], output)

    def test_true_release_permits_same_direction_repeat(self):
        raw = [CLOSE, CLOSE, REST, REST, CLOSE, CLOSE]
        output = CausalController(self.policy).run([128 * (i + 1) for i in range(6)], raw, [.9] * 6)
        self.assertEqual(2, transitions(output)["onsets"])

    def test_single_trigger_waits_for_real_rest(self):
        policy = Policy(enter_streak=1, exit_streak=1, mode="single")
        controller = CausalController(policy)
        raw = [CLOSE, REJECT, CLOSE, REST, CLOSE]
        output = controller.run([128 * (i + 1) for i in range(5)], raw, [.9] * 5)
        self.assertEqual([CLOSE, REJECT, REJECT, REST, CLOSE], output)

    def test_fast_switch_requires_direction_evidence(self):
        output = CausalController(self.policy).run(
            [128, 256, 384, 512], [CLOSE, CLOSE, OPEN, OPEN], [.9] * 4)
        self.assertEqual([REJECT, CLOSE, CLOSE, OPEN], output)

    def test_invalid_policy_fails_closed(self):
        with self.assertRaises(ValueError):
            Policy(enter_threshold=.3, hold_threshold=.4).validate()
        with self.assertRaises(ValueError):
            Policy(enter_streak=0).validate()

    def test_inference_signature_has_no_truth_or_future(self):
        signature = inspect.signature(CausalController.step)
        self.assertEqual(["self", "sample", "raw_command", "confidence", "valid", "expected_hop"],
                         list(signature.parameters))

    def test_preview_adapter_contract(self):
        for value in examples().values():
            for row in value if isinstance(value, list) else [value]:
                check(row)
                self.assertTrue(row["preview_only"])
                self.assertEqual(["gaze", "hand_motion"], row["missing"])

    def test_adapter_reset_clears_sequence_and_evidence(self):
        adapter = OfflineCandidate(self.policy, run_id="test")
        adapter.step(128, CLOSE, .9)
        adapter.reset("test_reset")
        row = adapter.step(128, CLOSE, .9)
        self.assertEqual(0, row["seq"])
        self.assertEqual("REJECT", row["command"])


if __name__ == "__main__":
    unittest.main()
