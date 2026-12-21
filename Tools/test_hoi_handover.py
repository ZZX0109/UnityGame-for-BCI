import json
from pathlib import Path
import tempfile
import unittest
from hoi_handover import audit, read_file, solve_depths


def exchange():
    rows = []
    for step, (hand, phase, command) in enumerate([
        (1, "GraspAcquired", "Attach"), (1, "HandoverPending", ""),
        (0, "HandoverCompleted", "Transfer"), (0, "GraspReleased", "Release")
    ]):
        rows.append(dict(RecordKind="grasp_transition", ObjectId=404, Hand=hand, FixedStepIndex=step,
                         HasOwner=step!=3, OwnerHand=("Left","Right")[hand],
                         GraspTransition=phase, PreviewCommand=command))
        for h in (0, 1):
            rows.append(dict(kind="skin", digit=0, id=404, step=step, hand=h,
                             held=h==hand and step!=3, mask=3 if step==1 or h==hand else 0))
    return rows


class ExchangeTests(unittest.TestCase):
    def test_solve_gap_evidence_is_paired_by_physics_step(self):
        row=dict(step='9',beforeMm='-.89',afterMm='-.2',anchorMm='-.22')
        trial=dict(acquire=8,transfer=10)
        def check(rows): return solve_depths(rows,trial,{8:-.65,9:-.89})
        report=check([row])
        self.assertEqual(report['missing_steps'],1)
        self.assertEqual(report['beforeMm']['below_minus_035'],1)
        self.assertEqual(report['afterMm']['below_minus_035'],0)
        for invalid in ([],[row,row],[dict(row,step='10')],[dict(row,beforeMm='-.65')],[dict(row,afterMm='nan')]):
            with self.assertRaises(ValueError): check(invalid)

    def test_optional_solve_trace_does_not_depend_on_json_spacing(self):
        rows = exchange()
        for row in rows:
            if row.get("kind") == "skin":
                row.update(valid=True, state="Held", minimumFullSkinM=-0.0008)
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "events.ndjson"
            path.write_text("\n".join(map(json.dumps, rows)), encoding="utf8")
            self.assertNotIn("solve", read_file(path))
            path.with_name("solve.csv").write_text(
                "step,beforeMm,afterMm,anchorMm\n0,-0.8,-0.25,-0.3\n", encoding="utf8")
            result = read_file(path)["solve"]
            self.assertEqual((result["paired_steps"], result["missing_steps"]), (1, 1))

    def test_continuity_requires_both_hands(self):
        self.assertTrue(audit(exchange())["continuous_exchange"])
        for index in (7, 8, 10):
            rows = exchange()
            rows[index]["held"] = not rows[index]["held"]
            self.assertFalse(audit(rows)["continuous_exchange"])
        rows = exchange()
        rows.pop(5)
        self.assertEqual(audit(rows)["missing_steps"],1)

    def test_free_body_depth_is_separate_from_continuity(self):
        rows = exchange()
        self.assertIsNone(audit(rows)["post_release"])
        rows[2]["mask"] = 1
        rows[10]["minimumFullSkinM"] = .002
        rows[11]["minimumFullSkinM"] = .003
        rows.append(dict(rows[10], step=5, minimumFullSkinM=-.0012))
        rows.append(dict(rows[11], step=5, minimumFullSkinM=-.0001))
        result = audit(rows)
        self.assertTrue(result["continuous_exchange"])
        self.assertEqual(result["weak_steps"],[0])
        self.assertEqual(result["post_release"],dict(paired_steps=2,missing_steps=1,
                         first_negative=2,negative_steps=1,min_mm=-1.2,worst_offset=2,worst_hand=0))
        rows[-1]["minimumFullSkinM"] = float("nan")
        with self.assertRaises(ValueError):
            audit(rows)

    def test_debounced_owner_can_be_physically_separated(self):
        rows = exchange()
        giver = rows[2]
        giver.update(mask=0, minimumFullSkinM=.003)
        self.assertEqual(audit(rows)["zero_mask"]["unknown"], [0])
        giver["state"] = "Lifted"
        self.assertEqual(audit(rows)["zero_mask"]["unmarked_air_gap"], [0])
        giver["state"] = "Separating"
        info = audit(rows)
        self.assertEqual(info["zero_mask"], dict(separating=[0], unmarked_air_gap=[], unknown=[]))
        self.assertEqual(info["weak_steps"], [0])
        giver.update(minimumFullSkinM=.001, state="Holding")
        self.assertEqual(audit(rows)["zero_mask"]["unmarked_air_gap"], [])

    def test_multidigit_update_requires_the_same_owner(self):
        rows = exchange()
        rows.insert(1,dict(rows[0], GraspTransition="GraspMaintained", PreviewCommand="Update"))
        self.assertTrue(audit(rows)["continuous_exchange"])
        rows[1]["OwnerHand"] = "Left"
        with self.assertRaises(ValueError):
            audit(rows)

    def test_commands_alone_do_not_prove_contact(self):
        rows = exchange()
        rows[4]["mask"] = 1
        self.assertFalse(audit(rows)["continuous_exchange"])
        rows = exchange()
        rows[7]["mask"] = 1
        self.assertFalse(audit(rows)["continuous_exchange"])
        rows = exchange()
        rows[6]["PreviewCommand"] = "Attach"
        with self.assertRaises(ValueError):
            audit(rows)
        with self.assertRaises(ValueError):
            audit(exchange()*2)
