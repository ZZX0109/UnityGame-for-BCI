import unittest
from .selection import follow, evaluate, MODES


class TestSelection(unittest.TestCase):
    def test_answer_independent(self):
        d=follow('A','nominal','direct',93000)
        a,b=(evaluate(d,answer) for answer in ('A','B'))
        self.assertEqual(a['command_hash'],b['command_hash'])
        self.assertTrue(a['completed'])
        self.assertFalse(b['completed'])
        self.assertEqual(0,a['peak_correction_m'])

    def test_two_cup_faults(self):
        for mode in MODES:
            for issue in ('ambiguous','unconfirmed','wrong_gaze','obstacle','late_packet','removed'):
                row=evaluate(follow('B',issue,mode,93999),'B')
                self.assertFalse(row['completed'])
                self.assertFalse(row['wrong_aid'])
                if issue=='late_packet': self.assertEqual(row['rejected'],1)
                if issue in ('ambiguous','unconfirmed','wrong_gaze'): self.assertEqual(row['commands'],0)

    def test_conflicting_confirmed_candidate(self):
        for lane in 'AB':
            a,b=(evaluate(follow(lane,'wrong_confirmed',m,93999),lane) for m in ('shared','checked'))
            self.assertTrue(a['wrong_aid'])
            self.assertEqual(a['input_hash'],b['input_hash'])
            self.assertFalse(b['wrong_aid'])
            self.assertEqual(0,b['commands'])
            self.assertEqual('operator_conflict',b['reason'])

    def test_takeover(self):
        d=follow('A','takeover','checked',93999)
        self.assertTrue(d['trace'][205]['takeover'])
        self.assertTrue(all(abs(x['correction_m'])<1e-9 for x in d['trace'][240:]))
        self.assertLessEqual(max(abs(x['correction_m']) for x in d['trace']),.01200001)
