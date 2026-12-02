from copy import deepcopy
from pathlib import Path
import unittest

from Tools.virtual_hand.check_grasp_episodes import audit, check_episode, read_trace


TRACES = Path(__file__).resolve().parents[2] / "evidence/R19/traces"


class GraspEpisodeGateTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.source = tuple(read_trace(TRACES / f"FinePinch{suffix}.ndjson")[0]
                           for suffix in ("", ".contacts", ".executor"))

    def test_pinned_r19_three_streams(self):
        result = audit(TRACES)
        self.assertTrue(result["passed"], {k: v["issues"] for k, v in result["scenarios"].items()
                                          if v["issues"]})
        self.assertEqual(len(result["scenarios"]), 12)
        self.assertEqual(result["scenarios"]["InsufficientContactRefusal"]["commands"], {})
        self.assertEqual(result["scenarios"]["FinePinch"]["terminals"], {"Released": 1})
        self.assertTrue(all(p["closed"] for p in result["scenarios"]["MassFrictionComparison"]["profiles"].values()))

    def test_deleted_terminal(self):
        main, contacts, executor = self.source
        self.assertIn("unclosed_binding_episode", check_episode(main, contacts, executor[:-1])["issues"])

    def test_reordered_initial_edges(self):
        main, contacts, executor = self.source
        self.assertIn("executor_order_or_gap",
                      check_episode(main, contacts, [executor[1], executor[0], *executor[2:]])["issues"])

    def test_duplicate_binding(self):
        main, contacts, executor = self.source
        self.assertIn("attach_without_unique_owner",
                      check_episode(main, contacts, [executor[0], *executor])["issues"])

    def test_identity_swap(self):
        main, contacts, executor = deepcopy(self.source)
        executor[0]["object_id"] += 1
        self.assertIn("unmatched_or_duplicate_executor_command", check_episode(main, contacts, executor)["issues"])

    def test_cancel_cannot_masquerade_as_release(self):
        main, contacts, executor = deepcopy(self.source)
        executor[-1]["terminal"] = "Cancelled"
        self.assertIn("terminal_reason_mismatch", check_episode(main, contacts, executor)["issues"])

    def test_active_sample_must_join_authorized_command(self):
        main, contacts, executor = deepcopy(self.source)
        next(r for r in main if r["constraint_active"])["command_sequence"] += 100
        self.assertIn("unmatched_active_body_sample", check_episode(main, contacts, executor)["issues"])


if __name__ == "__main__":
    unittest.main()
