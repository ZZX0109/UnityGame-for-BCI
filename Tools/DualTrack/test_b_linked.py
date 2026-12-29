from pathlib import Path
import csv
import tempfile
import unittest
from .b_seated import linked
from .b_intent import study


class LinkedTests(unittest.TestCase):
    def test_same_fixed_scene(self):
        plain,_,a=linked('M',.24,0,False)
        aided,_,b=linked('M',.24,0,True)
        far,_,_=linked('M',.60,0,True)
        self.assertEqual(plain['hash'],aided['hash'])
        self.assertEqual(plain['hash'],far['hash'])
        self.assertTrue(aided['complete'])
        self.assertFalse(far['complete'])
        self.assertIsNotNone(far['first_limit'])
        self.assertTrue(all(not any(x['requested']) for x in a))
        self.assertTrue(all(x['applied'] is None for x in b))

    def test_unparked(self):
        for issue in ('unpark','stale','focus'):
            result,_,events=linked('M',.24,0,True,issue)
            self.assertEqual(result['first_ms'],2250)
            self.assertLess(events[-1]['receivedMs'],2250)
            self.assertFalse(result['complete'])

    def test_motor_decisions_are_not_task_credit(self):
        with tempfile.TemporaryDirectory() as d:
            out=Path(d)/'fixture'
            study(out)
            with (out/'stages.csv').open(encoding='utf-8-sig') as f:
                rows=list(csv.DictReader(f))
            self.assertEqual(len(rows),12)
            self.assertEqual(sum(r['withdrawn_before_stop']=='True' for r in rows),2)
            self.assertTrue(all(r['task_complete']=='False' and r['terminal']=='STOP' for r in rows))
            conflict=[r for r in rows if r['case']=='conflict']
            self.assertTrue(all(int(r['received_close_decisions']) and r['authorized_commands']=='0' for r in conflict))
