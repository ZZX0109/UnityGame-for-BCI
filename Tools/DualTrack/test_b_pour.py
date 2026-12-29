import unittest
from .b_pour import audit


def frames():
    for step, (left, right) in enumerate([(True,False),(False,False),(False,True)],1):
        yield dict(kind='task',step=step,task='PourMilk',poured=step==3,receivedL=.201,spillL=.185)
        yield dict(kind='input',step=step,session='s',source='SyntheticDesktop',
                   schema='hoi/2',left=left,right=right)


class TestPourAudit(unittest.TestCase):
    def test_recorded_score_is_distinct_from_concurrent_intent(self):
        r = audit(frames())
        self.assertTrue(r['no_concurrent_input'] and r['over_30ml'])
        self.assertEqual(r['recorded_scored_steps'], 1)
        data = list(frames())
        data[1]['right'] = True
        self.assertEqual(audit(data)['both_intent'], 1)
        self.assertEqual(audit(data)['explicit_both_supported'], 0)

    def test_malformed(self):
        for i, key, value in [
                (3,'session','other'),(4,'receivedL',float('nan')),(1,'left',1),
                (1,'source','Replay'),(2,'step',1),(3,'step',4)]:
            data = list(frames())
            data[i][key] = value
            with self.subTest(key=key,i=i), self.assertRaises(ValueError):
                audit(data)

    def test_truncation(self):
        for rows in ([],list(frames())[:-1],list(frames())[1:]):
            with self.assertRaises(ValueError):
                audit(rows)
