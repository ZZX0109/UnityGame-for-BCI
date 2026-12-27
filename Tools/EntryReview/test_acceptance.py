"""Synthetic evidence only. Temporary isolated folders are discarded after each test."""
from hashlib import sha256
import json
from pathlib import Path
import tempfile
import unittest

from acceptance import audit, checked
from entry import GAMES


def release_case(root):
    for folder in ("baseline", "candidate", "installed", "restored"):
        tree = root/folder/"data"
        tree.mkdir(parents=True)
        (tree/"dummy.txt").write_text("v1" if folder in ("baseline", "restored") else "v2")
    events = [dict(event="install", ok=True)]
    for game in GAMES:
        for kind in ("load","pause","resume","stop","exit"):
            events.append(dict(event=kind, game=game, ok=True, dependencies=True, graphics=True, audio=True))
    events.append(dict(event="rollback", ok=True))
    for i, e in enumerate(events):
        e["ms"] = i*100
    return dict(schema="release-review/1", revision="1"*40, source="fixture", events=events)


def puzzle_case(root):
    reference, runs = {}, []
    for game in ("hanoi", "london", "luban"):
        specs = reference[game] = []
        for stage in range(1,6):
            image = f"{game}{stage}.svg"
            data = f'<svg xmlns="http://www.w3.org/2000/svg"><text>{game} {stage}</text></svg>'.encode()
            (root/image).write_bytes(data)
            spec = dict(level=stage, image=image, sha256=sha256(data).hexdigest())
            if game=="luban":
                spec.update(initial="start", goal="reassembled",
                            edges=[["start","slide","free"], ["free","fit","reassembled"]])
            else:
                spec.update(initial=[[stage+1, stage], [], []], goal=[[stage+1], [stage], []],
                            capacities=[2,1,2])
            specs.append(spec)
        for channel in ("mouse", "keyboard"):
            levels = []
            for spec in specs:
                steps = []
                def add(event, a, b, **extra):
                    steps.append(dict(event=event, before=a, after=b, complete=b==spec["goal"], input=channel, **extra))
                start, end = spec["initial"], spec["goal"]
                add("misclick", start, start)
                if game=="luban":
                    add("move", start, start, action="fit")
                    add("move", start, "free", action="slide")
                    add("reload", "free", "free")
                    add("undo", "free", start)
                    add("move", start, "free", action="slide")
                    add("move", "free", end, action="fit")
                else:
                    add("move", start, start, **{"from": 2, "to": 0})
                    add("move", start, end, **{"from": 0, "to": 1})
                levels.append(dict(level=spec["level"], goal_sha256=spec["sha256"], steps=steps))
            runs.append(dict(game=game, input=channel, levels=levels))
    return dict(schema="puzzle-review/1", source="fixture", revision="2"*40, alternate="keyboard",
                alternate_authorized=True, reference=reference, runs=runs)


class AcceptanceTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def run_doc(self, doc):
        (self.root/"audit.json").write_text(json.dumps(doc), encoding="utf-8")
        result = audit(self.root)
        self.assertEqual(result["device_acceptance"], "NOT_TESTED")
        return result

    def test_thirty_level_combinations(self):
        doc = puzzle_case(self.root)
        result = self.run_doc(doc)
        self.assertEqual(len(result["reviews"]), 30)
        self.assertEqual(result["issues"], [])
        doc["runs"].pop()
        self.assertIn("luban_keyboard_incomplete", self.run_doc(doc)["issues"])

    def test_order_goal_and_illegal_advance(self):
        doc = puzzle_case(self.root)
        row = doc["runs"][0]["levels"][0]
        row.update(level=3, goal_sha256="0"*64)
        row["steps"][1].update(legal=True, complete=True, after=[[], [1], [2]])
        row["steps"][2].update(input="host")
        report = self.run_doc(doc)["reviews"][0]
        self.assertEqual(report["issues"], ["wrong_order_or_goal","step_2_illegal_progress_or_state",
                                           "step_3_input_changed"])

    def test_lock_reload_and_target_integrity(self):
        doc = puzzle_case(self.root)
        doc["runs"][-1]["levels"][4]["steps"][3]["after"] = "start"
        self.assertIn("step_4_illegal_progress_or_state", self.run_doc(doc)["reviews"][-1]["issues"])
        (self.root/"luban5.svg").write_text("tampered")
        with self.assertRaises(ValueError):
            self.run_doc(doc)

    def test_disk_rule_and_london_capacity(self):
        from acceptance import move
        state = [[3], [2], [1]]
        command = {"from":0, "to":1}
        self.assertIsNone(move("hanoi", dict(capacities=[3,3,3]), state, command))
        self.assertIsNone(move("london", dict(capacities=[3,1,2]), state, command))
        self.assertEqual(move("london", dict(capacities=[3,2,1]), state, command), [[], [2,3], [1]])

    def test_all_seven_and_restore_diff(self):
        doc = release_case(self.root)
        result = self.run_doc(doc)
        self.assertEqual(result["issues"], [])
        self.assertEqual(len(result["entry_steps"]), 7)
        (self.root/"restored/data/dummy.txt").write_text("wrong")
        (self.root/"restored/extra").write_text("unexpected")
        (self.root/"installed/data/dummy.txt").unlink()
        result = self.run_doc(doc)
        self.assertEqual(result["rollback"]["added"], ["extra"])
        self.assertEqual(result["rollback"]["modified"], ["data/dummy.txt"])
        self.assertEqual(result["installed"]["removed"], ["data/dummy.txt"])
        self.assertEqual(result["offline"], "ISSUES")

    def test_lifecycle_and_media(self):
        doc = release_case(self.root)
        next(e for e in doc["events"] if e.get("game")=="luban" and e["event"]=="load")["audio"]=False
        del doc["events"][2]
        issues = self.run_doc(doc)["issues"]
        self.assertIn("luban_media_unconfirmed", issues)
        self.assertIn("pointer_incomplete_or_repeated", issues)

    def test_path_boundaries(self):
        doc = release_case(self.root)
        for unsafe in ("/etc/hosts", "../host", "baseline/../x", "X:/windows", "a\\b", "data//a", "x:stream"):
            with self.assertRaises(ValueError):
                checked(self.root, unsafe)
        (self.root/"baseline"/"redirect").symlink_to(self.root.parent, target_is_directory=True)
        with self.assertRaises(ValueError):
            self.run_doc(doc)

    def test_reference_and_channel_constraints(self):
        doc = puzzle_case(self.root)
        with self.assertRaises(ValueError):
            self.run_doc(dict(doc, alternate_authorized=False))
        doc["reference"]["hanoi"][0]["image"]="../../secret"
        with self.assertRaises(ValueError):
            self.run_doc(doc)
        doc = puzzle_case(self.root)
        doc["reference"]["london"].reverse()
        with self.assertRaises(ValueError):
            self.run_doc(doc)

    def test_missing_lifecycle_evidence(self):
        doc = release_case(self.root)
        doc.update(source="export", events=[])
        result = self.run_doc(doc)
        self.assertIn("missing_install_or_rollback", result["issues"])
        self.assertIn("claw_incomplete_or_repeated", result["issues"])
        self.assertEqual(result["offline"], "ISSUES")

    def test_missing_test_evidence(self):
        doc = release_case(self.root)
        (self.root/"restored").rename(self.root/"unknown")
        self.assertEqual(self.run_doc(doc)["offline"], "INCOMPLETE")
