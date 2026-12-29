"""Synthetic protocol fixtures only. No access to the application's log directory."""

import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from station_audit import audit, render


def fixture(epoch=1, *, level=3, source="Synthetic", abort="", retry="", pause=False):
    layout, task = {5: ("Clear", "cup"), 2: ("Blocked", "blocked_cup"), 3: ("Side", "cup_toast")}[level]
    goal = 2 if level == 3 else 1
    key = dict(session="session", epoch=epoch)
    order = dict(**key, runId=f"r{epoch}", layout=layout, seed=74, retryOf=retry, level=level, goal=goal)
    events = []
    done = attempt = errors = elapsed = active = 0

    def event(action, item, reason=""):
        nonlocal elapsed, active, errors, attempt, done
        elapsed += 100 if events else 0
        active += 100 if events and action != "resume" else 0
        errors += action in ("cancel", "reject")
        attempt += action in ("contact", "reject")
        events.append(dict(**order, version="breakfast/1", clock="monotonic-ms", source=source, hand=1,
                           permission="linked", platform="editor", build="test", assistance="none",
                           action=action, objectId=item, seq=len(events)+1, ticket=attempt, attempt=attempt,
                           ms=elapsed, activeMs=active, reason=reason, slot=done, errorCount=errors, boxMm=150))
        done += action == "confirm"

    event("start", 601)
    if level == 2:
        event("reject", 601, "blocked")
        for step in ("touch_box", "push", "cleared"):
            event(step, 603)
    for item in range(601, 601 + goal):
        if item == 602 and abort:
            event("contact", item)
            event("cancel", item, abort)
            event("recover", item, abort)
            break
        if item == 602 and pause:
            event("pause", item)
            event("resume", item)
        for step in ("contact", "stable", "lift", "enter", "release", "settling", "rest", "confirm"):
            event(step, item)
    event("aborted" if abort else "complete", item, abort)
    hold_id = "hand-hold" if source == "External" else str(attempt)
    result = dict(**order, source="D", kind="result", mode="linked", simulated=False, seq=1,
                  status="aborted" if abort else "ended", task=task, reason=abort or "placed", attempt=attempt,
                  objectId=item, holdId=hold_id, handsFree=True, pending=False, durationMs=elapsed,
                  activeMs=active, confirmed=done, input=source, errorCount=errors)
    station = [dict(**key, source="C", sequence=(epoch-1)*3+i, kind=kind, reason=why, phase="table",
                    vehicleId="E50", docked=True, driveLocked=True, fresh=True, axle={"x": 2}, heading=90)
               for i, (kind, why) in enumerate([("enter", "D"), ("locked", ""),
                                                ("cancel" if abort else "exit", abort or "complete")], 1)]
    if not abort:
        station[-1]["result"] = dict(**key, status="completed", reason="placed", task="breakfast",
                                     layout=layout, seed=74, hand="Right", attempt=attempt, holdId=hold_id,
                                     objectId=str(item), handsFree=True, pending=False)
    return events, result, station


def write(path, rows):
    path.write_text("\n".join(json.dumps(row) for row in reversed(rows)), encoding="utf-8-sig")


class StationTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.log = self.root / "session"
        self.log.mkdir()

    def save(self, *orders):
        for i, (events, result, _) in enumerate(orders):
            write(self.log / f"order-{i}.jsonl", events)
            write(self.log / f"order-{i}.result.json", [result])
        write(self.log / "station-index.ndjson", [row for _, _, rows in orders for row in rows])

    def read(self, strict=True):
        return audit(self.root, self.root, all_stations=True, require_metrics=strict)

    def test_half_cancel_late_rejected_retry_and_pause(self):
        self.save(fixture(abort="interrupted"), fixture(2, retry="r1", pause=True))
        write(self.log / "scenario.jsonl", [dict(runId="r2", scenario="<retry>", lateRejected=True)])
        report = self.read()
        self.assertTrue(report["ok"], report["issues"])
        stopped, retried = report["runs"]
        self.assertEqual((stopped["confirmed"], stopped["errorCount"]), (1, 1))
        self.assertEqual((retried["confirmed"], retried["errorCount"]), (2, 0))
        self.assertEqual(retried["durationMs"] - retried["activeMs"], 100)
        self.assertEqual(report["groups"][0]["lateRejected"], 1)
        page = render(report)
        for marker in ("1/2", "2/2", "原单恢复", "重开自 r1", "已拒绝迟到输入", "&lt;retry&gt;"):
            self.assertIn(marker, page)

    def test_grouping_and_external_hold_id(self):
        self.save(fixture(level=5), fixture(2, level=5, source="Mouse"),
                  fixture(3, level=2, source="External"))
        report = self.read()
        self.assertTrue(report["ok"], report["issues"])
        self.assertEqual([g["source"] for g in report["groups"]], ["Synthetic", "Mouse", "External"])
        self.assertEqual(report["runs"][-1]["errorCount"], 1)

    def test_corruption(self):
        for idx, patch in [
            (0, {"permission": "simulated"}), (1, {"session": "wrong"}), (1, {"source": "Mouse"}),
            (1, {"epoch": 9}), (1, {"runId": "other"}), (1, {"seq": 2}), (1, {"errorCount": 1}),
            (1, {"activeMs": 801}), (1, {"confirmed": 1}), (1, {"reason": "interrupted"}),
            (1, {"status": "aborted"}), (1, {"retryOf": "r1"}), (1, {"input": "Mouse"}),
            (2, {"driveLocked": False}), (2, {"docked": False}), (2, {"fresh": False}),
            (2, {"sequence": 1}), (2, {"source": "D"}), (2, {"epoch": 2}), (2, {"heading": 0}),
            (2, {"kind": "exit"}), (2, {"kind": "first_motion"}),
        ]:
            with self.subTest(idx=idx, patch=patch):
                order = fixture()
                (order[0][1], order[1], order[2][1])[idx].update(patch)
                self.save(order)
                self.assertFalse(self.read()["ok"])

    def test_order_invariants(self):
        for action, patch in [("confirm", {"objectId": 602}), ("confirm", {"slot": 1}),
                              ("confirm", {"action": "complete"}), ("lift", {"action": "slide"}),
                              ("contact", {"seq": 1}), ("pause", {"errorCount": 1}),
                              ("resume", {"action": "start"}), ("resume", {"activeMs": 1000})]:
            with self.subTest(action=action, patch=patch):
                events, result, rows = fixture(pause=True)
                next(e for e in events if e["action"] == action).update(patch)
                self.save((events, result, rows))
                self.assertFalse(self.read()["ok"])

    def test_crossed_epochs_and_extra_result(self):
        a, b = fixture(), fixture(2)
        a[2][-1]["sequence"], b[2][0]["sequence"] = 4, 3
        self.save(a, b)
        self.assertFalse(self.read()["ok"])
        a, b = fixture(), fixture(2)
        b[2][1]["result"] = a[2][-1]["result"]
        self.save(a, b)
        self.assertFalse(self.read()["ok"])

    def test_ten_reentries_same_session(self):
        self.save(*(fixture(i, abort="interrupted") for i in range(1, 11)))
        write(self.log / "scenario.jsonl", [dict(runId=f"r{i}", scenario=f"reentry_{i}", lateRejected=i>1)
                                           for i in range(1, 11)])
        report = self.read()
        self.assertTrue(report["ok"], report["issues"])
        counts = report["groups"][0]
        self.assertEqual((counts["aborted"], counts["lateRejected"], counts["errorCount"]), (10, 9, 10))

    def test_cancel_from_c_and_d(self):
        events, result, rows = fixture(abort="tracking_lost")
        rows[-1].update(reason="aborted")
        self.save((events, result, rows))
        self.assertFalse(self.read()["ok"])
        detail = fixture()[2][-1]["result"]
        detail.update(status="aborted", reason="tracking_lost")
        rows[-1]["result"] = detail
        self.save((events, result, rows))
        self.assertTrue(self.read()["ok"])
        for field, value in (("session", "other"), ("epoch", 3), ("reason", "timeout"), ("holdId", "1")):
            with self.subTest(field=field):
                rows[-1]["result"] = {**detail, field: value}
                self.save((events, result, rows))
                self.assertFalse(self.read()["ok"])

    def test_orphans_and_reused_ticket(self):
        self.save(fixture(), fixture())
        self.assertFalse(self.read()["ok"])
        self.save(fixture(), fixture(2))
        (self.log / "order-0.jsonl").unlink()
        self.assertFalse(self.read()["ok"])
        (self.log / "order-0.result.json").unlink()
        self.assertFalse(self.read()["ok"])
        self.save(fixture(), fixture(2))
        (self.log / "order-1.result.json").unlink()
        self.assertFalse(self.read()["ok"])

    def test_old_format_and_damaged_file(self):
        events, result, rows = fixture()
        for row in events:
            del row["errorCount"]
        for key in ("durationMs", "activeMs", "goal", "confirmed", "errorCount", "level", "input"):
            del result[key]
        self.save((events, result, rows))
        self.assertTrue(self.read(strict=False)["ok"])
        self.assertFalse(self.read()["ok"])
        (self.log / "order-0.jsonl").write_text("{", encoding="utf-8")
        self.assertFalse(self.read(strict=False)["ok"])


if __name__ == "__main__":
    unittest.main()
