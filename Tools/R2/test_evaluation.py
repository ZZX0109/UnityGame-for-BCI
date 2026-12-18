import unittest
from validate_labels import score

def frame(step, owner=0, **changes):
    row=dict(schema='tracked-training/1',attempt=1,mode=4,step=step,id=610,owner=owner,
             secondHolder=1 if owner==0 else -1,leftPairs=1,rightPairs=1,support=3 if owner==0 else 0,
             observedAt=step*.02,scorePaused=False,fresh=True,trackedLeft=True,trackedRight=True)
    return {**row,**changes}

def label(step, held=1, **changes):
    return dict(attempt=1,mode=4,step=step,id=610,holder=2 if held else -1,held=held,**changes)

class Evaluation(unittest.TestCase):
    def test_second_holder(self):
        for missing in (dict(secondHolder=-1),dict(rightPairs=0),dict(secondHolder=0)):
            r=score([frame(1,**missing)],[label(1)])
            self.assertEqual(r['counts']['fn'],1)
            self.assertEqual(r['counts']['tp'],0)

    def test_latency(self):
        r=score([frame(1,-1),frame(2),frame(3),frame(4,-1)],
                [label(2,visible_contact_step='1'),label(4,0,visible_release_step='3')])
        self.assertEqual((r['acquire_p95_ms'],r['release_p95_ms']),(20,20))

    def test_loss_is_not_active_release(self):
        for loss in (dict(trackedRight=False),dict(releaseReason='tracking_lost'),dict(fresh=False)):
            r=score([frame(1),frame(2,-1,**loss)],[label(2,0,visible_release_step='2')])
            self.assertEqual(r['missed_releases'],1)
            self.assertIsNone(r['release_p95_ms'])

    def test_interval_samples(self):
        from audit_task import audit
        rows=[frame(i,anchorDriftMm=0) for i in range(4)]
        self.assertIsNone(audit(rows[:1])['trials'][0]['fresh_interval_p95_ms'])
        self.assertEqual(audit(rows)['trials'][0]['fresh_interval_p95_ms'],20)

    def test_clock(self):
        with self.assertRaises(ValueError):
            score([frame(1),frame(2,observedAt=0.)],[label(2,visible_contact_step='1')])
