"""Small exhaustive and adversarial tests. No external packages or device calls."""

import itertools
import unittest
from dataclasses import replace

from guard import clock, replay, validate
from study import aggregate, analyze, score


def log(segment):
    return ("RR" + segment).ljust(26, "R")


def example():
    # Author a known positive record without reading IntentStudy or the replay implementation.
    return {
        "cohort": "new",
        "seed": "10000",
        "kind": "grip",
        "model": "filtered",
        "arm": "fixed50",
        "commands": "RRCC" + "R" * 12 + "OO" + "R" * 9,
        "offset_mm": "20",
        "reference": "R" + "C" * 10 + "R" * 5 + "O" * 8 + "---",
        "close_start": "1000",
        "close_end": "3000",
        "open_start": "4000",
        "open_end": "6000",
        "actions_ms": "1400|4200",
        "contact_ms": "1400",
        "release_ms": "4200",
        "halt_ms": "",
        "placed": "1",
        "strict": "1",
        "wrong_actions": "0",
        "outcome": "strict",
        "decisions": "26",
        "rejects": "0",
    }


class GuardTests(unittest.TestCase):
    def test_every_five_symbol_sequence(self):
        for symbols in itertools.product("COR?", repeat=5):
            commands = log("".join(symbols))
            for off in (20, -21):
                for paired in (False, True):
                    run = replay(commands, off, "fixed50", paired)
                    validate(commands, off, "fixed50", paired, run)

    def test_no_evidence_across_boundary(self):
        for t in (1, 23):
            source = "R" * t + "CC" + "R" * (24 - t)
            self.assertEqual(replay(source, 0, "off", True).actions, ())
        self.assertEqual(replay("R" * 22 + "CC" + "RR", 0, "off", True).actions, (23,))

    def test_first_opposite_does_not_overrule_rejection(self):
        source = log("CCO?OO")
        one = replay(source, 0, "off", False)
        two = replay(source, 0, "off", True)
        self.assertTrue(one.placed)
        self.assertEqual(
            (two.held_reject, two.decisions, two.actions, two.rejects),
            (True, 6, (3,), 1),
        )
        with self.assertRaisesRegex(ValueError, "holding rejection"):
            validate(source, 0, "off", True, replace(two, held_reject=False))

    def test_rejection_during_final_rest(self):
        for i in (24, 25):
            source = "RRCC" + "R" * (i - 4) + "?" + "R" * (25 - i)
            result = replay(source, 0, "off", True)
            self.assertEqual((result.decisions, result.held_reject), (i + 1, True))

    def test_interrupted_confirmation(self):
        for separator in ("O", "R", "?"):
            r = replay(log("C" + separator + "C"), 10, "off", True)
            self.assertFalse(r.actions)
            self.assertEqual(r.rejects, int(separator == "?"))

    def test_offset_inclusive_and_paired(self):
        for offset in (-20, 20):
            self.assertTrue(replay(log("CCOO"), offset, "fixed50", True).placed)
            self.assertFalse(replay(log("CCOO"), offset, "off", True).placed)
        self.assertFalse(replay(log("CCOO"), -21, "fixed50", True).placed)

    def test_accepted_pair_does_not_repeat(self):
        run = replay(log("CCCCOOOO"), 0, "off", True)
        self.assertEqual([clock(i) for i in run.actions], [1600, 2400])
        self.assertEqual(run.releases, (7,))

    def test_distinct_censored_prefix(self):
        commands = log("C?CCOO")
        one = replay(commands, 0, "off", False)
        two = replay(commands, 0, "off", True)
        self.assertTrue(one.held_reject)
        self.assertTrue(two.placed and two.actions[0] >= one.decisions)

    def test_invalid_and_missing_records(self):
        for source in (log("CC!OO"), "R" * 25, "C" * 28, "R" * 25 + "X"):
            with self.assertRaises(ValueError):
                replay(source, 0, "off", True)
        with self.assertRaisesRegex(ValueError, "incomplete study"):
            aggregate([example()])
        with self.assertRaisesRegex(ValueError, "duplicate row"):
            aggregate([example(), example()])

    def test_reference_used_only_for_scoring(self):
        original = example()
        counts, delays, _, two = analyze(original)
        self.assertEqual((delays, counts["strict_both"]), ((200, 200), 1))
        changed = dict(
            original, close_end="1400", reference="RCC" + "R" * 13 + "O" * 8 + "---"
        )
        self.assertFalse(score(changed, two)["strict"])
        self.assertEqual(analyze(changed)[3], two)

    def test_detect_baseline_drift(self):
        for field in (
            "actions_ms",
            "halt_ms",
            "outcome",
            "decisions",
            "rejects",
            "strict",
            "contact_ms",
            "wrong_actions",
        ):
            with self.assertRaisesRegex(ValueError, "baseline mismatch"):
                analyze(dict(example(), **{field: "corrupt"}))


if __name__ == "__main__":
    unittest.main()
