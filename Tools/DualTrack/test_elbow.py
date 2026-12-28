import unittest
from .elbow import exercise


class ElbowTests(unittest.TestCase):
    def test_signals(self):
        for side in 'LR':
            before=[]
            for mode in ('none','fixed','need'):
                x,log=exercise(mode,side,1.,'match')
                before.append(x['scheduled'])
                self.assertIsNone(x['reason'])
                self.assertAlmostEqual(sum(max(0,r['work_j']) for r in log),x['positive_j'])
                self.assertTrue(all(t['arrived_ms']<=t['ms'] for t in log))
                self.assertNotEqual(log[100]['actual_model_rad'],log[100]['goal_rad'])
            self.assertEqual(len(set(before)),1)

    def test_fault_priority(self):
        for fault,reason in [('jam','jam'),('loss','loss'),('cancel','cancel'),('stale','stale'),
                             ('disconnect','watchdog'),('feedback','sensor'),('wrong_side','side')]:
            data,logs=exercise('need','L',.86,fault=fault)
            self.assertEqual(data['reason'],reason)
            self.assertTrue(1000<=data['detected_ms']<=1060)
            self.assertFalse(any(r['assist_nm'] or r['active_nm'] for r in logs if r['ms']>=1000))
            if fault=='stale':
                self.assertEqual(data['feedback_age_ms'],60)
                self.assertFalse(logs[-2]['stop'])
            self.assertEqual(sum(bool(r['stop']) for r in logs),1)

    def test_no_intent_and_reversal(self):
        for mode in ('none','fixed','need'):
            x,log=exercise(mode,'R',1.16,signal='zero')
            self.assertEqual(x['positive_j'],0.)
            self.assertFalse(any(r['assist_nm'] or r['active_nm'] for r in log))
            x,log=exercise(mode,'R',1.16,signal='reverse')
            self.assertEqual((x['reason'],x['detected_ms']),('reverse',1000))
            self.assertEqual(log[-1]['assist_nm'],0.)
