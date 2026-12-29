import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from breakfast_report import files, report


class Stream:
    def __init__(self, key="a", source="Mouse", level=1, layout="Clear", hand=0):
        self.rows = []
        self.row = dict(version="breakfast/1", runId=key, seq=0, ms=0, activeMs=0, source=source,
                        level=level, layout=layout, hand=hand, seed=1229, attempt=0, slot=0,
                        objectId=601, ticket=0, boxMm=0, x=-200, y=0, z=80)
        self.add("start", dt=0)

    def add(self, action, reason=None, dt=100, active=None, **updates):
        self.row.update(action=action, reason=reason, seq=self.row["seq"] + 1,
                        ms=self.row["ms"] + dt, activeMs=self.row["activeMs"] +
                        (dt if active is None else active), **updates)
        if action in ("contact", "reject") and reason != "wrong_hand":
            self.row["attempt"] += 1
            self.row["ticket"] += 2
        self.rows.append(self.row.copy())
        return self

    def success(self, final=True, slot=0):
        self.add("contact", slot=slot, objectId=601 + slot)
        for action in ("stable", "lift", "enter", "release", "settling", "rest", "confirm"):
            self.add(action, dt=240 if action == "confirm" else 100)
        if final:
            self.add("complete", dt=0, slot=slot + 1)
        return self

    def lines(self):
        return [json.dumps(r) for r in self.rows]


class BreakfastReportTests(unittest.TestCase):
    def test_files_with_overlap_and_pauses(self):
        log = Stream().add("pause").add("resume", dt=500, active=0).success()
        with tempfile.TemporaryDirectory() as folder:
            a, b = [Path(folder) / f"{name}.jsonl" for name in ("a", "b")]
            a.write_text("\n".join(log.lines()[:6]), encoding="utf-8-sig")
            b.write_text("\n".join(log.lines()[4:]), encoding="utf-8")
            data = report(files([a, b, a]))
        group, = data["groups"]
        self.assertEqual((group["started"], group["completed"], group["attempts"]), (1, 1, 1))
        self.assertEqual(group["ms"] - group["activeMs"], 500)
        attempt, = data["attempts"]
        self.assertEqual(attempt["eventsMs"]["contact"], 700)
        self.assertEqual(attempt["outcome"], "confirm")
        self.assertEqual(attempt["ms"], 840)

    def test_sources_hands_levels_and_layouts_stay_separate(self):
        logs = [Stream("m").success(), Stream("s", "Synthetic").success(),
                Stream("e", "External").success(), Stream("r", hand=1).success(),
                Stream("o", level=0).success(), Stream("t", layout="Side").success()]
        data = report(line for log in logs for line in log.lines())
        self.assertEqual(len(data["groups"]), 6)
        self.assertTrue(all(g["completed"] == g["valid"] == 1 for g in data["groups"]))

    def test_denominator_and_incomplete_evidence(self):
        logs = [Stream("won").success(), Stream("withdrew").add("aborted", "quit"),
                Stream("quit").add("reject", "wrong_item").add("aborted", "quit"),
                Stream("lost").add("contact").add("cancel", "tracking_lost")
                .add("recover", "tracking_lost").success(),
                Stream("truncated").add("contact")]
        data = report(line for log in logs for line in log.lines())
        g, = data["groups"]
        self.assertEqual((g["started"], g["valid"], g["invalid"], g["completed"]), (5, 2, 3, 1))
        self.assertEqual(g["completionPerValidRun"], .5)
        self.assertEqual((g["timed"], g["tracking_lost"], g["recover"]), (4, 1, 1))
        self.assertIsNone(data["runs"][-1]["ms"])
        self.assertIsNone(data["attempts"][-1]["eventsMs"]["release"])

    def test_interruption_never_disappears_on_retry(self):
        for reason in ("tracking_lost", "timeout", "dock_lost", "stale", "focus_lost", "invalid_pose",
                       "interrupted", "camera_lost"):
            log = Stream().add("contact").add("cancel", reason).add("recover", reason).success()
            data = report(log.lines())
            self.assertIn(reason, data["runs"][0]["issues"])
            self.assertIsNone(data["groups"][0]["completionPerValidRun"])

    def test_linked_interruption_excluded_from_completion_denominator(self):
        logs = [Stream("done", level=5).success()]
        for reason in ("interrupted", "dock_lost"):
            logs.append(Stream(reason, level=5).add("contact").add("cancel", reason)
                        .add("recover", reason).add("aborted", reason))
        g, = report(line for log in logs for line in log.lines())["groups"]
        self.assertEqual((g["started"], g["valid"], g["invalid"], g["completed"]), (3, 1, 2, 1))

    def test_context_is_not_pooled_or_changed_during_play(self):
        variants = [{"permission": "linked"}, {"permission": "simulated"}, {"seed": 74},
                    {"platform": "WindowsPlayer"}, {"build": "other"}, {"assistance": "fixed"},
                    {"clock": "monotonic-ms"}, {}]
        lines = []
        for i, fields in enumerate(variants):
            log = Stream(str(i), level=5).success()
            for row in log.rows:
                row.update(fields)
            lines.extend(log.lines())
        self.assertEqual(len(report(lines)["groups"]), len(variants))
        log.rows[-1]["permission"] = "linked"
        self.assertIn("changed_settings", report(log.lines())["runs"][0]["issues"])

    def test_two_slots_and_attempt_counters(self):
        log = Stream(level=3).add("reject", "wrong_hand").add("reject", "wrong_item", objectId=604)
        log.add("hint").add("contact", objectId=601).add("cancel", "collision")
        log.add("recover", "collision").success(final=False)
        log.add("reject", "duplicate", slot=1).success(slot=1)
        data = report(log.lines())
        g, = data["groups"]
        self.assertEqual((g["completed"], g["attempts"], g["confirmed"]), (1, 5, 2))
        for name in ("wrong_item", "duplicate", "collision", "hint", "recover"):
            self.assertEqual(g[name], 1, name)
        self.assertEqual([a["outcome"] for a in data["attempts"]],
                         ["reject", "cancel", "confirm", "reject", "confirm"])

    def test_duplicate_confirmation_is_invalid(self):
        log = Stream().success(final=False).add("confirm").add("complete")
        group, = report(log.lines())["groups"]
        self.assertEqual((group["completed"], group["duplicate_confirm"]), (0, 1))

    def test_same_timestamp_still_requires_order(self):
        log = Stream().success()
        log.rows[2].update(action="lift")
        log.rows[3].update(action="stable", ms=200, activeMs=200)
        self.assertIn("incomplete_transfer", report(log.lines())["runs"][0]["issues"])

    def test_sequence_clock_configuration_and_transfer(self):
        for changed in ({"seq": 20}, {"ms": -1}, {"activeMs": 301}, {"hand": 1},
                        {"ticket": 3}, {"action": "hint"}, {"slot": 1}, {"source": "External"}):
            log = Stream().success()
            log.rows[3].update(changed)
            self.assertFalse(report(log.lines())["runs"][0]["valid"], changed)
        lines = Stream().success().lines()
        for bad in (lines[1:], lines[:-1], lines[:2] + lines[3:],
                    lines + [lines[1].replace("contact", "hint")],
                    lines + [lines[-1].replace('"seq": 10', '"seq": 11')]):
            self.assertFalse(report(bad)["runs"][0]["valid"])

    def test_malformed_data_does_not_get_silently_dropped(self):
        for raw in ("{", "[]", '{"runId":"missing"}', Stream().lines()[0].replace('"hand": 0', '"hand": true')):
            with self.assertRaises(ValueError):
                report([raw])


if __name__ == "__main__":
    unittest.main()
