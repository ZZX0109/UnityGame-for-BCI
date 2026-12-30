"""Run with python -B test_check_cylinders.py in the extracted Sync directory."""
import unittest
from check_cylinders import audit, expected_keys


class OutcomeTest(unittest.TestCase):
    def setUp(self):
        self.rows = [
            dict(hand=hand, diameter=diameter, repeat=rep, success="True",
                 interrupted="False", observedLift="True", ikRejected="False",
                 result="Placed", steps="100")
            for _, hand, diameter, rep in sorted(expected_keys(["BCyl3"]))
        ]

    def test_complete(self):
        self.assertEqual(len(self.rows), 30)
        self.assertEqual(audit(self.rows, True)["status"], 0)
        self.assertEqual(audit(self.rows)["status"], 2)

    def test_slip(self):
        self.rows[0].update(success="False", interrupted="True", result="Slip")
        check = audit(self.rows, True)
        self.assertEqual((check["status"], check["placed"]), (1, 29))
        self.assertEqual(check["failed"][0]["result"], "Slip")

    def test_false_positive(self):
        for k, v in (("interrupted", "True"), ("observedLift", "False"),
                     ("ikRejected", "True"), ("steps", "0"), ("result", "Slip")):
            r = [dict(row) for row in self.rows]
            r[1][k] = v
            self.assertEqual(audit(r, True)["status"], 1, k)

    def test_duplicate_and_missing(self):
        self.rows[-1] = self.rows[0]
        check = audit(self.rows, True)
        self.assertEqual(check["status"], 2)
        self.assertEqual(len(check["missing"]), 1)
        self.assertEqual(len(check["invalid"]), 1)

    def test_missing_field(self):
        del self.rows[2]["interrupted"]
        self.assertEqual(audit(self.rows, True)["status"], 2)


if __name__ == "__main__":
    unittest.main()
