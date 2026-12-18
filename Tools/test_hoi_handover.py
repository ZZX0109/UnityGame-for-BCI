import unittest
from hoi_handover import audit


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
    def test_continuity_requires_both_hands(self):
        self.assertTrue(audit(exchange())["continuous_exchange"])
        for index in (7, 8, 10):
            rows = exchange()
            rows[index]["held"] = not rows[index]["held"]
            self.assertFalse(audit(rows)["continuous_exchange"])
        rows = exchange()
        rows.pop(5)
        self.assertEqual(audit(rows)["missing_steps"],1)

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
